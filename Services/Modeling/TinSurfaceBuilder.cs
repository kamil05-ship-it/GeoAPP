using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.Modeling;

/// <summary>
/// Budowa TIN / siatki powierzchni z chmury, punktów lub DEM.
/// Inspiracja fotogrametria/GIS TIN — własna Delaunay lite, nie port.
/// </summary>
public static class TinSurfaceBuilder
{
    public sealed class BuildResult
    {
        public required SurfaceModel Model { get; init; }
        public string Summary { get; init; } = "";
    }

    public static BuildResult FromPointCloud(
        PointCloudBuffer cloud,
        string name = "TIN z chmury",
        int maxSamples = 4000,
        IReadOnlyList<IReadOnlyList<MapVertex>>? breaklines = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report(0.05);
        ct.ThrowIfCancellationRequested();
        var samples = new List<(double X, double Y, double Z)>(Math.Min(maxSamples, cloud.Count));
        int step = Math.Max(1, cloud.Count / Math.Max(1, maxSamples));
        double ox = cloud.OriginX, oy = cloud.OriginY, oz = cloud.OriginZ;
        for (int i = 0; i < cloud.Count; i += step)
        {
            ct.ThrowIfCancellationRequested();
            samples.Add((ox + cloud.X[i], oy + cloud.Y[i], oz + cloud.Z[i]));
            if (samples.Count >= maxSamples) break;
        }
        progress?.Report(0.35);
        return Build(samples, name, "cloud", cloud.Count, breaklines, progress, ct);
    }

    public static BuildResult FromSurveyPoints(
        IReadOnlyList<SurveyPoint> points,
        string name = "TIN z punktów",
        IReadOnlyList<IReadOnlyList<MapVertex>>? breaklines = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var samples = new List<(double X, double Y, double Z)>();
        foreach (SurveyPoint p in points)
        {
            if (!TryParse(p.X, out double x) || !TryParse(p.Y, out double y) || !TryParse(p.H, out double z))
                continue;
            samples.Add((x, y, z));
        }
        return Build(samples, name, "points", points.Count, breaklines, progress, ct);
    }

    public static BuildResult FromHeightGrid(
        HeightGrid grid,
        string name = "TIN z DEM",
        int stride = 2,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var samples = new List<(double X, double Y, double Z)>();
        stride = Math.Max(1, stride);
        for (int r = 0; r < grid.Rows; r += stride)
        for (int c = 0; c < grid.Columns; c += stride)
        {
            ct.ThrowIfCancellationRequested();
            if (!grid.HasValue[r, c]) continue;
            double x = grid.OriginX + c * grid.CellSize;
            double y = grid.OriginY + r * grid.CellSize;
            samples.Add((x, y, grid.Values[r, c]));
        }
        progress?.Report(0.3);
        return Build(samples, name, "dem", samples.Count, null, progress, ct);
    }

    public static SurfaceModel Decimate(SurfaceModel source, double keepRatio, string? newName = null)
    {
        keepRatio = Math.Clamp(keepRatio, 0.05, 1.0);
        if (keepRatio >= 0.999 || source.Triangles.Count < 10)
        {
            var clone = Clone(source);
            if (!string.IsNullOrWhiteSpace(newName)) clone.Name = newName;
            return clone;
        }

        int keepTris = Math.Max(4, (int)(source.Triangles.Count * keepRatio));
        int step = Math.Max(1, source.Triangles.Count / keepTris);
        var used = new HashSet<int>();
        var newTris = new List<TinTriangle>();
        for (int i = 0; i < source.Triangles.Count; i += step)
        {
            TinTriangle t = source.Triangles[i];
            newTris.Add(t);
            used.Add(t.A); used.Add(t.B); used.Add(t.C);
            if (newTris.Count >= keepTris) break;
        }

        var map = new Dictionary<int, int>();
        var verts = new List<TinVertex>();
        foreach (int idx in used.OrderBy(x => x))
        {
            map[idx] = verts.Count;
            TinVertex v = source.Vertices[idx];
            verts.Add(new TinVertex { X = v.X, Y = v.Y, Z = v.Z });
        }

        var remapped = newTris.Select(t => new TinTriangle
        {
            A = map[t.A], B = map[t.B], C = map[t.C]
        }).ToList();

        return new SurfaceModel
        {
            Name = newName ?? (source.Name + " (decimate)"),
            SourceKind = source.SourceKind,
            Vertices = verts,
            Triangles = remapped,
            SourcePointCount = source.SourcePointCount,
            Notes = $"Decimate keep≈{keepRatio:P0} z {source.Triangles.Count} → {remapped.Count} tris"
        };
    }

    private static BuildResult Build(
        List<(double X, double Y, double Z)> samples,
        string name,
        string sourceKind,
        int sourceCount,
        IReadOnlyList<IReadOnlyList<MapVertex>>? breaklines,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        if (samples.Count < 3)
            throw new InvalidOperationException("TIN wymaga ≥3 punktów z H.");

        // Dedup XY
        var uniq = new Dictionary<(long, long), (double X, double Y, double Z)>();
        foreach (var s in samples)
        {
            long kx = (long)Math.Round(s.X * 1000);
            long ky = (long)Math.Round(s.Y * 1000);
            uniq[(kx, ky)] = s;
        }
        samples = uniq.Values.ToList();
        if (samples.Count < 3)
            throw new InvalidOperationException("Za mało unikalnych punktów XY do TIN.");

        // Breakline vertices densify into samples (constraint lite: densify along edges)
        if (breaklines is not null)
        {
            foreach (IReadOnlyList<MapVertex> line in breaklines)
            {
                for (int i = 0; i + 1 < line.Count; i++)
                {
                    MapVertex a = line[i], b = line[i + 1];
                    int n = Math.Clamp((int)(Dist(a.X, a.Y, b.X, b.Y) / 2.0), 1, 40);
                    for (int k = 0; k <= n; k++)
                    {
                        double t = k / (double)n;
                        double x = a.X + (b.X - a.X) * t;
                        double y = a.Y + (b.Y - a.Y) * t;
                        double z = NearestZ(samples, x, y);
                        samples.Add((x, y, z));
                    }
                }
            }
        }

        progress?.Report(0.5);
        ct.ThrowIfCancellationRequested();
        List<Tri> tris = BuildDelaunay(samples);
        progress?.Report(0.85);
        if (tris.Count == 0)
            throw new InvalidOperationException("Nie udało się zbudować TIN.");

        var model = new SurfaceModel
        {
            Name = name,
            SourceKind = sourceKind,
            SourcePointCount = sourceCount,
            Vertices = samples.Select(s => new TinVertex { X = s.X, Y = s.Y, Z = s.Z }).ToList(),
            Triangles = tris.Select(t => new TinTriangle { A = t.A, B = t.B, C = t.C }).ToList(),
            Notes = $"TIN n={samples.Count} tris={tris.Count}"
        };
        progress?.Report(1.0);
        return new BuildResult
        {
            Model = model,
            Summary = $"TIN „{name}”: {model.Vertices.Count} wierzch., {model.Triangles.Count} trójkątów (źródło {sourceKind}, {sourceCount})."
        };
    }

    private static SurfaceModel Clone(SurfaceModel s) => new()
    {
        Name = s.Name,
        SourceKind = s.SourceKind,
        SourcePointCount = s.SourcePointCount,
        Notes = s.Notes,
        TexturePath = s.TexturePath,
        UvMinX = s.UvMinX,
        UvMinY = s.UvMinY,
        UvMaxX = s.UvMaxX,
        UvMaxY = s.UvMaxY,
        Vertices = s.Vertices.Select(v => new TinVertex { X = v.X, Y = v.Y, Z = v.Z }).ToList(),
        Triangles = s.Triangles.Select(t => new TinTriangle { A = t.A, B = t.B, C = t.C }).ToList()
    };

    private static double NearestZ(List<(double X, double Y, double Z)> samples, double x, double y)
    {
        double best = samples[0].Z, bestD = double.MaxValue;
        foreach (var s in samples)
        {
            double d = (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y);
            if (d < bestD) { bestD = d; best = s.Z; }
        }
        return best;
    }

    private static double Dist(double x0, double y0, double x1, double y1)
    {
        double dx = x1 - x0, dy = y1 - y0;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static bool TryParse(string? s, out double v) =>
        double.TryParse((s ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out v);

    private readonly record struct Tri(int A, int B, int C);

    // Bowyer–Watson lite (jak w TinInterpolationService)
    private static List<Tri> BuildDelaunay(List<(double X, double Y, double Z)> pts)
    {
        int n = pts.Count;
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        double dx = maxX - minX, dy = maxY - minY;
        double dmax = Math.Max(dx, dy) * 10 + 10;
        double midx = (minX + maxX) * 0.5, midy = (minY + maxY) * 0.5;

        var work = pts.ToList();
        int s0 = work.Count;
        work.Add((midx - 2 * dmax, midy - dmax, 0));
        work.Add((midx, midy + 2 * dmax, 0));
        work.Add((midx + 2 * dmax, midy - dmax, 0));

        var tris = new List<Tri> { new(s0, s0 + 1, s0 + 2) };

        for (int i = 0; i < n; i++)
        {
            var bad = new List<int>();
            for (int ti = 0; ti < tris.Count; ti++)
            {
                Tri t = tris[ti];
                if (InCircumcircle(work[i].X, work[i].Y, work[t.A], work[t.B], work[t.C]))
                    bad.Add(ti);
            }

            var edges = new List<(int A, int B)>();
            foreach (int ti in bad)
            {
                Tri t = tris[ti];
                edges.Add((t.A, t.B));
                edges.Add((t.B, t.C));
                edges.Add((t.C, t.A));
            }

            for (int k = bad.Count - 1; k >= 0; k--)
                tris.RemoveAt(bad[k]);

            var edgeCount = new Dictionary<(int, int), int>();
            foreach (var e in edges)
            {
                var key = e.A < e.B ? (e.A, e.B) : (e.B, e.A);
                edgeCount[key] = edgeCount.GetValueOrDefault(key) + 1;
            }

            foreach (var kv in edgeCount.Where(kv => kv.Value == 1))
            {
                int a = kv.Key.Item1, b = kv.Key.Item2;
                // orientacja
                double cross = (work[b].X - work[a].X) * (work[i].Y - work[a].Y)
                               - (work[b].Y - work[a].Y) * (work[i].X - work[a].X);
                tris.Add(cross >= 0 ? new Tri(a, b, i) : new Tri(a, i, b));
            }
        }

        return tris.Where(t => t.A < n && t.B < n && t.C < n).ToList();
    }

    private static bool InCircumcircle(
        double px, double py,
        (double X, double Y, double Z) a,
        (double X, double Y, double Z) b,
        (double X, double Y, double Z) c)
    {
        double ax = a.X - px, ay = a.Y - py;
        double bx = b.X - px, by = b.Y - py;
        double cx = c.X - px, cy = c.Y - py;
        double det = (ax * ax + ay * ay) * (bx * cy - cx * by)
                     - (bx * bx + by * by) * (ax * cy - cx * ay)
                     + (cx * cx + cy * cy) * (ax * by - bx * ay);
        double orient = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        return orient > 0 ? det > 0 : det < 0;
    }
}
