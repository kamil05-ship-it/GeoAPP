using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Oktree z wbudowanymi poziomami LOD (preindeksowane podzbiory).
/// Ulepszenie względem naiwnego „wszystkie punkty w liściu”: każdy węzeł trzyma
/// reprezentatywne indeksy dla LOD 0..MaxLod, budowane równolegle.
/// </summary>
public sealed class PointCloudOctree
{
    public const int MaxLod = 6;
    private const int MaxPointsPerLeaf = 2048;
    private const int MaxDepth = 12;

    private readonly PointCloudBuffer _cloud;
    private OctreeNode _root = null!;
    private int[] _allIndices = Array.Empty<int>();

    public PointCloudOctree(PointCloudBuffer cloud)
    {
        _cloud = cloud;
    }

    public OctreeNode Root => _root;
    public int NodeCount { get; private set; }

    public async Task BuildAsync(CancellationToken ct = default)
    {
        await Task.Run(() => Build(ct), ct).ConfigureAwait(false);
    }

    public void Build(CancellationToken ct = default)
    {
        int n = _cloud.Count;
        _allIndices = new int[n];
        for (int i = 0; i < n; i++)
            _allIndices[i] = i;

        var b = _cloud.Bounds;
        if (!b.IsValid)
        {
            _root = new OctreeNode(0, 0, 0, 1, 0);
            return;
        }

        double cx = b.CenterX - _cloud.OriginX;
        double cy = b.CenterY - _cloud.OriginY;
        double cz = b.CenterZ - _cloud.OriginZ;
        double half = Math.Max(b.SizeX, Math.Max(b.SizeY, b.SizeZ)) * 0.5 + 0.01;
        NodeCount = 0;
        _root = BuildNode(cx, cy, cz, half, _allIndices.AsSpan(), 0, ct);
    }

    private OctreeNode BuildNode(double cx, double cy, double cz, double half, Span<int> indices, int depth, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _nodeCountScratch);
        NodeCount++;

        var node = new OctreeNode(cx, cy, cz, half, depth);
        if (indices.Length <= MaxPointsPerLeaf || depth >= MaxDepth || half < 0.05)
        {
            node.PointIndices = indices.ToArray();
            BuildLodBuckets(node);
            return node;
        }

        Span<int> counts = stackalloc int[8];
        counts.Clear();
        for (int i = 0; i < indices.Length; i++)
        {
            int idx = indices[i];
            int oct = Octant(_cloud.X[idx], _cloud.Y[idx], _cloud.Z[idx], cx, cy, cz);
            counts[oct]++;
        }

        var buckets = new int[8][];
        var cursors = new int[8];
        for (int o = 0; o < 8; o++)
            buckets[o] = counts[o] > 0 ? new int[counts[o]] : Array.Empty<int>();

        for (int i = 0; i < indices.Length; i++)
        {
            int idx = indices[i];
            int oct = Octant(_cloud.X[idx], _cloud.Y[idx], _cloud.Z[idx], cx, cy, cz);
            buckets[oct][cursors[oct]++] = idx;
        }

        node.Children = new OctreeNode?[8];
        double q = half * 0.5;
        for (int o = 0; o < 8; o++)
        {
            if (buckets[o].Length == 0) continue;
            double ocx = cx + ((o & 1) != 0 ? q : -q);
            double ocy = cy + ((o & 2) != 0 ? q : -q);
            double ocz = cz + ((o & 4) != 0 ? q : -q);
            node.Children[o] = BuildNode(ocx, ocy, ocz, q, buckets[o], depth + 1, ct);
        }

        // reprezentacja LOD z dzieci (merge co 2^lod)
        MergeChildLod(node);
        return node;
    }

    private int _nodeCountScratch;

    private void BuildLodBuckets(OctreeNode node)
    {
        var pts = node.PointIndices ?? Array.Empty<int>();
        node.LodIndices = new int[MaxLod + 1][];
        for (int lod = 0; lod <= MaxLod; lod++)
        {
            int stride = 1 << lod;
            if (stride >= pts.Length)
            {
                // zawsze zostaw przynajmniej kilka punktów
                int keep = Math.Min(pts.Length, Math.Max(1, 8));
                var small = new int[keep];
                for (int i = 0; i < keep; i++)
                    small[i] = pts[i * pts.Length / keep];
                node.LodIndices[lod] = small;
            }
            else
            {
                int count = (pts.Length + stride - 1) / stride;
                var arr = new int[count];
                for (int i = 0, j = 0; i < pts.Length; i += stride)
                    arr[j++] = pts[i];
                node.LodIndices[lod] = arr;
            }
        }
    }

    private static void MergeChildLod(OctreeNode node)
    {
        node.LodIndices = new int[MaxLod + 1][];
        var list = new List<int>(256);
        for (int lod = 0; lod <= MaxLod; lod++)
        {
            list.Clear();
            if (node.Children is null) break;
            foreach (var child in node.Children)
            {
                if (child?.LodIndices is null) continue;
                // z dzieci bierz wyższy LOD (rzadszy) o 1
                int childLod = Math.Min(MaxLod, lod + 1);
                var src = child.LodIndices[childLod];
                if (src is null) continue;
                int step = Math.Max(1, src.Length / 64);
                for (int i = 0; i < src.Length; i += step)
                    list.Add(src[i]);
            }
            node.LodIndices[lod] = list.Count == 0 ? Array.Empty<int>() : list.ToArray();
        }

        // liść syntetyczny: zbierz wszystkie indeksy z potomków (do zapytań dense)
        if (node.PointIndices is null && node.Children is not null)
        {
            list.Clear();
            CollectLeafIndices(node, list, max: 4096);
            node.PointIndices = list.ToArray();
        }
    }

    private static void CollectLeafIndices(OctreeNode node, List<int> list, int max)
    {
        if (list.Count >= max) return;
        if (node.IsLeaf && node.PointIndices is not null)
        {
            foreach (var i in node.PointIndices)
            {
                list.Add(i);
                if (list.Count >= max) return;
            }
            return;
        }

        if (node.Children is null) return;
        foreach (var c in node.Children)
        {
            if (c is null) continue;
            CollectLeafIndices(c, list, max);
            if (list.Count >= max) return;
        }
    }

    private static int Octant(float x, float y, float z, double cx, double cy, double cz)
    {
        int o = 0;
        if (x >= cx) o |= 1;
        if (y >= cy) o |= 2;
        if (z >= cz) o |= 4;
        return o;
    }

    /// <summary>
    /// Zbiera widoczne indeksy z LOD + culling (stożek FOV / near-far) z budżetem na klatkę.
    /// Ulepszenie: culling sferą wokół AABB zamiast kruchych 6 płaszczyzn
    /// (płaszczyzny boczne bywały zbyt agresywne dla wydłużonych chmur MLS).
    /// </summary>
    public int CollectVisible(
        PointCloudCamera camera,
        Span<double> frustumPlanes,
        int[] output,
        int maxPoints,
        int thinningStride,
        ref long cursorSeed)
    {
        if (_root is null || maxPoints <= 0) return 0;
        _ = frustumPlanes; // zachowane w API pod przyszły dokładny frustum
        camera.GetEye(out double ex, out double ey, out double ez);
        camera.GetBasis(out double fx, out double fy, out double fz, out _, out _, out _, out _, out _, out _);
        double ox = _cloud.OriginX, oy = _cloud.OriginY, oz = _cloud.OriginZ;
        double tanHalf = Math.Tan(camera.FovYDegrees * Math.PI / 360.0);
        double aspect = camera.ViewportHeight <= 0 ? 1 : camera.ViewportWidth / (double)camera.ViewportHeight;
        // lekki zapas kątowy, żeby nie gubić punktów na brzegach
        double fovLimit = Math.Sqrt(1.0 + aspect * aspect) * tanHalf * 1.35;

        int written = 0;
        int stride = Math.Max(1, thinningStride);
        var stack = new Stack<OctreeNode>(64);
        stack.Push(_root);

        while (stack.Count > 0 && written < maxPoints)
        {
            var node = stack.Pop();
            double ncx = ox + node.CenterX;
            double ncy = oy + node.CenterY;
            double ncz = oz + node.CenterZ;
            double radius = node.HalfSize * Math.Sqrt(3.0);
            if (!NodeInViewCone(ncx, ncy, ncz, radius, ex, ey, ez, fx, fy, fz, camera.Near, camera.Far, fovLimit))
                continue;

            double dx = ncx - ex, dy = ncy - ey, dz = ncz - ez;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            int lod = ChooseLod(node.HalfSize, dist, camera);

            bool isLeaf = node.IsLeaf || lod >= MaxLod - 1 || node.Children is null;
            if (!isLeaf)
            {
                double projected = node.HalfSize * 2 / Math.Max(0.1, dist) * camera.ViewportHeight /
                                   Math.Tan(camera.FovYDegrees * Math.PI / 360.0);
                if (projected > 40 && node.Children is not null)
                {
                    for (int i = 7; i >= 0; i--)
                    {
                        var c = node.Children[i];
                        if (c is not null) stack.Push(c);
                    }
                    continue;
                }
            }

            var indices = node.LodIndices is not null
                ? node.LodIndices[Math.Clamp(lod, 0, MaxLod)]
                : node.PointIndices;
            if (indices is null || indices.Length == 0) continue;

            int start = (int)(Math.Abs(cursorSeed) % Math.Max(1, indices.Length));
            cursorSeed += 97;
            for (int k = 0; k < indices.Length && written < maxPoints; k++)
            {
                int i = indices[(start + k) % indices.Length];
                if (stride > 1 && (i % stride) != 0) continue;
                output[written++] = i;
            }
        }

        // awaryjny fallback — nigdy nie zostawiaj pustej klatki przy niepustej chmurze
        if (written == 0 && _root.LodIndices is not null)
        {
            var fallback = _root.LodIndices[Math.Min(2, MaxLod)] ?? _root.PointIndices;
            if (fallback is not null)
            {
                for (int k = 0; k < fallback.Length && written < maxPoints; k++)
                {
                    int i = fallback[k];
                    if (stride > 1 && (i % stride) != 0) continue;
                    output[written++] = i;
                }
            }
        }

        return written;
    }

    private static bool NodeInViewCone(
        double cx, double cy, double cz, double radius,
        double ex, double ey, double ez,
        double fx, double fy, double fz,
        double near, double far, double fovLimit)
    {
        double dx = cx - ex, dy = cy - ey, dz = cz - ez;
        double depth = dx * fx + dy * fy + dz * fz;
        if (depth + radius < near || depth - radius > far)
            return false;

        double distSq = dx * dx + dy * dy + dz * dz;
        double lateralSq = Math.Max(0, distSq - depth * depth);
        double lateral = Math.Sqrt(lateralSq);
        // punkt w stożku, jeśli odległość kątowa mieści się w FOV z zapasem na promień węzła
        double allowed = Math.Abs(depth) * fovLimit + radius;
        return lateral <= allowed;
    }

    private static int ChooseLod(double halfSize, double distance, PointCloudCamera camera)
    {
        double pixels = halfSize * 2.0 / Math.Max(0.05, distance) * camera.ViewportHeight /
                        Math.Tan(camera.FovYDegrees * Math.PI / 360.0);
        if (pixels > 180) return 0;
        if (pixels > 90) return 1;
        if (pixels > 45) return 2;
        if (pixels > 22) return 3;
        if (pixels > 10) return 4;
        if (pixels > 4) return 5;
        return 6;
    }

}

public sealed class OctreeNode
{
    public double CenterX { get; }
    public double CenterY { get; }
    public double CenterZ { get; }
    public double HalfSize { get; }
    public int Depth { get; }
    public int[]? PointIndices { get; set; }
    public int[][]? LodIndices { get; set; }
    public OctreeNode?[]? Children { get; set; }
    public bool IsLeaf => Children is null;

    public OctreeNode(double cx, double cy, double cz, double half, int depth)
    {
        CenterX = cx;
        CenterY = cy;
        CenterZ = cz;
        HalfSize = half;
        Depth = depth;
    }
}
