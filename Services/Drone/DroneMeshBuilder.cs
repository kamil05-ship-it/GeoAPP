using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using SkiaSharp;

namespace GeoAPP.Services.Drone;

/// <summary>Mesh lite z DSM (siatka trójkątów) + cleanup + texture atlas + eksport OBJ.</summary>
public static class DroneMeshBuilder
{
    public static DroneMeshResult FromDsm(HeightGrid dsm, int stride = 1)
    {
        stride = Math.Max(1, stride);
        int cols = (dsm.Columns + stride - 1) / stride;
        int rows = (dsm.Rows + stride - 1) / stride;
        var verts = new List<(double X, double Y, double Z)>();
        var index = new int[rows, cols];
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            int sr = Math.Min(dsm.Rows - 1, r * stride);
            int sc = Math.Min(dsm.Columns - 1, c * stride);
            if (!dsm.HasValue[sr, sc])
            {
                index[r, c] = -1;
                continue;
            }
            double x = dsm.OriginX + sc * dsm.CellSize;
            double y = dsm.OriginY + sr * dsm.CellSize;
            double z = dsm.Values[sr, sc];
            index[r, c] = verts.Count;
            verts.Add((x, y, z));
        }

        var tris = new List<(int A, int B, int C)>();
        for (int r = 0; r < rows - 1; r++)
        for (int c = 0; c < cols - 1; c++)
        {
            int i00 = index[r, c];
            int i10 = index[r, c + 1];
            int i01 = index[r + 1, c];
            int i11 = index[r + 1, c + 1];
            if (i00 >= 0 && i10 >= 0 && i01 >= 0)
                tris.Add((i00, i10, i01));
            if (i10 >= 0 && i11 >= 0 && i01 >= 0)
                tris.Add((i10, i11, i01));
        }

        return new DroneMeshResult
        {
            Success = verts.Count >= 3 && tris.Count > 0,
            VertexCount = verts.Count,
            TriangleCount = tris.Count,
            Vertices = verts,
            Triangles = tris,
            Summary = $"Mesh DSM: {verts.Count:N0} vtx · {tris.Count:N0} tri · stride={stride}"
        };
    }

    /// <summary>
    /// Cleanup mesh: degenerate triangles, spike vertices, tiny connected components.
    /// Wzorzec fotogrametria gradual selection / close holes lite — własna heurystyka C#.
    /// </summary>
    public static DroneMeshCleanupResult Cleanup(
        DroneMeshResult mesh,
        double minArea = 1e-6,
        double spikeSigma = 3.5,
        int minComponentTriangles = 8)
    {
        if (mesh is null || !mesh.Success || mesh.Triangles.Count == 0)
        {
            return new DroneMeshCleanupResult
            {
                Success = false,
                Summary = "Brak mesh do cleanup.",
                Mesh = mesh ?? new DroneMeshResult()
            };
        }

        int vBefore = mesh.VertexCount;
        int tBefore = mesh.TriangleCount;
        var verts = mesh.Vertices.ToList();
        var tris = mesh.Triangles.ToList();

        // 1) Degenerate / near-zero area
        int removedDeg = 0;
        var kept = new List<(int A, int B, int C)>(tris.Count);
        foreach (var (a, b, c) in tris)
        {
            if (a < 0 || b < 0 || c < 0 || a >= verts.Count || b >= verts.Count || c >= verts.Count
                || a == b || b == c || a == c)
            {
                removedDeg++;
                continue;
            }
            var va = verts[a]; var vb = verts[b]; var vc = verts[c];
            double abx = vb.X - va.X, aby = vb.Y - va.Y, abz = vb.Z - va.Z;
            double acx = vc.X - va.X, acy = vc.Y - va.Y, acz = vc.Z - va.Z;
            double cx = aby * acz - abz * acy;
            double cy = abz * acx - abx * acz;
            double cz = abx * acy - aby * acx;
            double area2 = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            if (area2 < minArea * 2)
            {
                removedDeg++;
                continue;
            }
            kept.Add((a, b, c));
        }
        tris = kept;

        // 2) Spike filter (Z vs 1-ring mean)
        var neighbors = new List<int>[verts.Count];
        for (int i = 0; i < verts.Count; i++) neighbors[i] = new List<int>();
        foreach (var (a, b, c) in tris)
        {
            Link(neighbors, a, b); Link(neighbors, b, c); Link(neighbors, c, a);
        }

        var spikeMark = new bool[verts.Count];
        int removedSpikes = 0;
        var zDiffs = new List<double>();
        for (int i = 0; i < verts.Count; i++)
        {
            var nbr = neighbors[i];
            if (nbr.Count < 3) continue;
            double mean = 0;
            foreach (int j in nbr) mean += verts[j].Z;
            mean /= nbr.Count;
            zDiffs.Add(Math.Abs(verts[i].Z - mean));
        }
        double sigma = 0;
        if (zDiffs.Count > 2)
        {
            double meanD = zDiffs.Average();
            sigma = Math.Sqrt(zDiffs.Average(d => (d - meanD) * (d - meanD)));
        }
        double spikeThresh = Math.Max(0.35, spikeSigma * Math.Max(sigma, 1e-3));
        for (int i = 0; i < verts.Count; i++)
        {
            var nbr = neighbors[i];
            if (nbr.Count < 3) continue;
            double mean = 0;
            foreach (int j in nbr) mean += verts[j].Z;
            mean /= nbr.Count;
            if (Math.Abs(verts[i].Z - mean) > spikeThresh)
            {
                spikeMark[i] = true;
                removedSpikes++;
            }
        }
        if (removedSpikes > 0)
        {
            tris = tris.Where(t => !spikeMark[t.A] && !spikeMark[t.B] && !spikeMark[t.C]).ToList();
        }

        // 3) Tiny connected components (triangle adjacency)
        int removedCompTris = 0;
        if (tris.Count > 0)
        {
            var triAdj = BuildTriangleAdjacency(tris);
            var seen = new bool[tris.Count];
            var keepTri = new bool[tris.Count];
            for (int i = 0; i < tris.Count; i++)
            {
                if (seen[i]) continue;
                var stack = new Stack<int>();
                var comp = new List<int>();
                stack.Push(i);
                seen[i] = true;
                while (stack.Count > 0)
                {
                    int cur = stack.Pop();
                    comp.Add(cur);
                    foreach (int n in triAdj[cur])
                    {
                        if (seen[n]) continue;
                        seen[n] = true;
                        stack.Push(n);
                    }
                }
                bool keep = comp.Count >= minComponentTriangles || tris.Count < minComponentTriangles * 2;
                foreach (int t in comp)
                {
                    keepTri[t] = keep;
                    if (!keep) removedCompTris++;
                }
            }
            tris = tris.Where((_, i) => keepTri[i]).ToList();
        }

        // Compact unused vertices
        var used = new bool[verts.Count];
        foreach (var (a, b, c) in tris)
        {
            used[a] = true; used[b] = true; used[c] = true;
        }
        var remap = new int[verts.Count];
        var newVerts = new List<(double X, double Y, double Z)>();
        for (int i = 0; i < verts.Count; i++)
        {
            if (!used[i]) { remap[i] = -1; continue; }
            remap[i] = newVerts.Count;
            newVerts.Add(verts[i]);
        }
        var newTris = tris
            .Select(t => (remap[t.A], remap[t.B], remap[t.C]))
            .Where(t => t.Item1 >= 0 && t.Item2 >= 0 && t.Item3 >= 0)
            .ToList();

        var cleaned = new DroneMeshResult
        {
            Success = newVerts.Count >= 3 && newTris.Count > 0,
            VertexCount = newVerts.Count,
            TriangleCount = newTris.Count,
            Vertices = newVerts,
            Triangles = newTris,
            Summary =
                $"Mesh cleanup: {newVerts.Count:N0} vtx · {newTris.Count:N0} tri " +
                $"(−deg {removedDeg}, −spike {removedSpikes}, −compTri {removedCompTris})"
        };

        return new DroneMeshCleanupResult
        {
            Success = cleaned.Success,
            Summary = cleaned.Summary,
            RemovedDegenerate = removedDeg,
            RemovedSpikes = removedSpikes,
            RemovedComponents = removedCompTris,
            VerticesBefore = vBefore,
            TrianglesBefore = tBefore,
            VerticesAfter = cleaned.VertexCount,
            TrianglesAfter = cleaned.TriangleCount,
            Mesh = cleaned
        };
    }

    /// <summary>
    /// Texture atlas lite: plan UV z orto → atlas PNG + OBJ/MTL.
    /// </summary>
    public static async Task<DroneTextureAtlasResult> BuildTextureAtlasAsync(
        DroneMeshResult mesh,
        DroneOrthoImage ortho,
        string? exportDirectory = null,
        int atlasSize = 512,
        CancellationToken ct = default)
    {
        return await Task.Run(() => BuildTextureAtlas(mesh, ortho, exportDirectory, atlasSize, ct), ct)
            .ConfigureAwait(false);
    }

    public static DroneTextureAtlasResult BuildTextureAtlas(
        DroneMeshResult mesh,
        DroneOrthoImage ortho,
        string? exportDirectory = null,
        int atlasSize = 512,
        CancellationToken ct = default)
    {
        if (mesh is null || !mesh.Success || mesh.Vertices.Count == 0 || ortho?.Rgba is null || ortho.Rgba.Length < 4)
        {
            return new DroneTextureAtlasResult
            {
                Success = false,
                Summary = "Texture atlas wymaga mesh + orto RGBA."
            };
        }

        atlasSize = Math.Clamp(atlasSize, 64, 2048);
        double minX = mesh.Vertices.Min(v => v.X);
        double maxX = mesh.Vertices.Max(v => v.X);
        double minY = mesh.Vertices.Min(v => v.Y);
        double maxY = mesh.Vertices.Max(v => v.Y);
        double spanX = Math.Max(1e-6, maxX - minX);
        double spanY = Math.Max(1e-6, maxY - minY);

        var uvs = new List<(double U, double V)>(mesh.Vertices.Count);
        foreach (var v in mesh.Vertices)
        {
            ct.ThrowIfCancellationRequested();
            double u = (v.X - minX) / spanX;
            double vv = (v.Y - minY) / spanY;
            uvs.Add((Math.Clamp(u, 0, 1), Math.Clamp(vv, 0, 1)));
        }

        // Resample ortho into square atlas (nearest)
        var atlas = new byte[atlasSize * atlasSize * 4];
        for (int ay = 0; ay < atlasSize; ay++)
        for (int ax = 0; ax < atlasSize; ax++)
        {
            double u = (ax + 0.5) / atlasSize;
            double vv = (ay + 0.5) / atlasSize;
            double wx = minX + u * spanX;
            double wy = minY + vv * spanY;
            int oc = (int)Math.Floor((wx - ortho.OriginX) / Math.Max(1e-9, ortho.PixelSizeX));
            int orow = (int)Math.Floor((wy - ortho.OriginY) / Math.Max(1e-9, Math.Abs(ortho.PixelSizeY)));
            int dst = (ay * atlasSize + ax) * 4;
            if (oc < 0 || orow < 0 || oc >= ortho.Width || orow >= ortho.Height)
            {
                atlas[dst + 3] = 0;
                continue;
            }
            int src = (orow * ortho.Width + oc) * 4;
            atlas[dst] = ortho.Rgba[src];
            atlas[dst + 1] = ortho.Rgba[src + 1];
            atlas[dst + 2] = ortho.Rgba[src + 2];
            atlas[dst + 3] = ortho.Rgba[src + 3];
        }

        var result = new DroneTextureAtlasResult
        {
            Success = true,
            AtlasWidth = atlasSize,
            AtlasHeight = atlasSize,
            UvCount = uvs.Count,
            Uvs = uvs,
            AtlasRgba = atlas,
            Summary = $"Texture atlas {atlasSize}×{atlasSize} · UV={uvs.Count:N0} · ortho→plan"
        };

        if (!string.IsNullOrWhiteSpace(exportDirectory))
        {
            Directory.CreateDirectory(exportDirectory);
            string png = Path.Combine(exportDirectory, "mesh-atlas.png");
            string mtl = Path.Combine(exportDirectory, "mesh-textured.mtl");
            string obj = Path.Combine(exportDirectory, "mesh-textured.obj");
            WriteAtlasPng(atlas, atlasSize, atlasSize, png);
            File.WriteAllText(mtl,
                "newmtl GeoAppAtlas\nKa 1 1 1\nKd 1 1 1\nmap_Kd mesh-atlas.png\n",
                Encoding.UTF8);
            ExportObjWithUv(mesh, uvs, obj, "mesh-textured.mtl");
            result.AtlasPngPath = png;
            result.MtlPath = mtl;
            result.ObjPath = obj;
            result.Summary += $" · {Path.GetFileName(obj)}";
        }

        return result;
    }

    public static async Task ExportObjAsync(DroneMeshResult mesh, string path, CancellationToken ct = default)
    {
        await using var w = new StreamWriter(path, false, Encoding.UTF8);
        await w.WriteLineAsync("# GeoAPP drone mesh").ConfigureAwait(false);
        foreach (var (x, y, z) in mesh.Vertices)
        {
            ct.ThrowIfCancellationRequested();
            await w.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"v {x:G9} {y:G9} {z:G9}"))
                .ConfigureAwait(false);
        }
        foreach (var (a, b, c) in mesh.Triangles)
        {
            ct.ThrowIfCancellationRequested();
            await w.WriteLineAsync($"f {a + 1} {b + 1} {c + 1}").ConfigureAwait(false);
        }
        mesh.ObjPath = path;
    }

    private static void ExportObjWithUv(
        DroneMeshResult mesh,
        IReadOnlyList<(double U, double V)> uvs,
        string path,
        string mtlFile)
    {
        using var w = new StreamWriter(path, false, Encoding.UTF8);
        w.WriteLine("# GeoAPP textured drone mesh");
        w.WriteLine($"mtllib {mtlFile}");
        w.WriteLine("usemtl GeoAppAtlas");
        foreach (var (x, y, z) in mesh.Vertices)
            w.WriteLine(string.Create(CultureInfo.InvariantCulture, $"v {x:G9} {y:G9} {z:G9}"));
        foreach (var (u, v) in uvs)
            w.WriteLine(string.Create(CultureInfo.InvariantCulture, $"vt {u:G9} {v:G9}"));
        foreach (var (a, b, c) in mesh.Triangles)
        {
            int a1 = a + 1, b1 = b + 1, c1 = c + 1;
            w.WriteLine($"f {a1}/{a1} {b1}/{b1} {c1}/{c1}");
        }
    }

    private static void WriteAtlasPng(byte[] rgba, int w, int h, string path)
    {
        using var bmp = new SKBitmap(w, h);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = (y * w + x) * 4;
            bmp.SetPixel(x, y, new SKColor(rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]));
        }
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var fs = File.OpenWrite(path);
        data.SaveTo(fs);
    }

    private static void Link(List<int>[] neighbors, int a, int b)
    {
        if (!neighbors[a].Contains(b)) neighbors[a].Add(b);
        if (!neighbors[b].Contains(a)) neighbors[b].Add(a);
    }

    private static List<int>[] BuildTriangleAdjacency(List<(int A, int B, int C)> tris)
    {
        var edgeMap = new Dictionary<(int, int), List<int>>();
        static (int, int) Edge(int i, int j) => i < j ? (i, j) : (j, i);
        for (int t = 0; t < tris.Count; t++)
        {
            var (a, b, c) = tris[t];
            foreach (var e in new[] { Edge(a, b), Edge(b, c), Edge(c, a) })
            {
                if (!edgeMap.TryGetValue(e, out var list))
                {
                    list = new List<int>(2);
                    edgeMap[e] = list;
                }
                list.Add(t);
            }
        }
        var adj = new List<int>[tris.Count];
        for (int i = 0; i < tris.Count; i++) adj[i] = new List<int>();
        foreach (var list in edgeMap.Values)
        {
            if (list.Count < 2) continue;
            for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
            {
                adj[list[i]].Add(list[j]);
                adj[list[j]].Add(list[i]);
            }
        }
        return adj;
    }
}
