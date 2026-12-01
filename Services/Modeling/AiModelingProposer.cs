using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Modeling;

/// <summary>
/// Auto-propozycje AI-lite: footprinty budynków, breaklines, bryły, poziomy.
/// Reuse Hybrid★ — bez drugiego silnika / vendor-lock.
/// </summary>
public static class AiModelingProposer
{
    public sealed class ProposeResult
    {
        public required AiProposalSet Set { get; init; }
        public string Summary { get; init; } = "";
    }

    public static ProposeResult ProposeFromCloud(
        PointCloudBuffer cloud,
        SurfaceModel? surface = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report(0.05);
        ct.ThrowIfCancellationRequested();

        if (!cloud.HasClassification)
            PointCloudClassifier.Classify(cloud, ClassificationMethodId.GeoAppHybrid, ct: ct);

        progress?.Report(0.35);

        var set = new AiProposalSet
        {
            SurfaceId = surface?.Id ?? "",
            GeneratedAt = DateTimeOffset.Now
        };

        var buildingCells = ClusterByClass(cloud, AsprsClassification.Building, cellSize: 2.0, ct);
        progress?.Report(0.55);

        int i = 0;
        foreach (var cluster in buildingCells.Take(24))
        {
            ct.ThrowIfCancellationRequested();
            i++;
            var hull = ConvexHull(cluster.Points.Select(p => new MapVertex(p.X, p.Y)).ToList());
            if (hull.Count < 3) continue;

            double zMin = cluster.Points.Min(p => p.Z);
            double zMax = cluster.Points.Max(p => p.Z);
            double conf = Math.Clamp(cluster.Points.Count / 80.0, 0.2, 0.95);

            set.Items.Add(new AiModelingProposal
            {
                Kind = AiProposalKind.BuildingFootprint,
                Label = $"Budynek #{i}",
                Contour = hull,
                ZMin = zMin,
                ZMax = zMax,
                Confidence = conf,
                SourceNote = "Hybrid★ building cluster → convex hull",
                Attributes = { ["pointCount"] = cluster.Points.Count.ToString() }
            });

            set.Items.Add(new AiModelingProposal
            {
                Kind = AiProposalKind.BoxSolid,
                Label = $"Bryła budynku #{i}",
                Contour = RectFromHull(hull),
                ZMin = zMin,
                ZMax = Math.Max(zMin + 2.5, zMax),
                Confidence = conf * 0.9,
                SourceNote = "AABB extruded from footprint",
                Attributes = { ["heightM"] = (Math.Max(zMin + 2.5, zMax) - zMin).ToString("F2") }
            });
        }

        progress?.Report(0.7);

        // Poziomy z histogramu Z budynków
        var buildingZ = CollectClassZ(cloud, AsprsClassification.Building);
        foreach (var level in ProposeLevels(buildingZ).Take(6))
        {
            set.Items.Add(new AiModelingProposal
            {
                Kind = AiProposalKind.LevelPlane,
                Label = level.Name,
                Contour = [],
                ZMin = level.Elevation,
                ZMax = level.Elevation,
                Confidence = level.Confidence,
                SourceNote = "Z-histogram peaks (building class)",
                Attributes = { ["elevation"] = level.Elevation.ToString("F3") }
            });
        }

        progress?.Report(0.85);

        if (surface is not null && surface.Triangles.Count > 0)
        {
            foreach (var bl in ProposeBreaklinesFromTin(surface, maxLines: 8))
            {
                set.Items.Add(new AiModelingProposal
                {
                    Kind = AiProposalKind.Breakline,
                    Label = bl.Label,
                    Contour = bl.Line,
                    ZMin = bl.ZMin,
                    ZMax = bl.ZMax,
                    Confidence = bl.Confidence,
                    SourceNote = "TIN slope discontinuity"
                });
            }
        }

        // Segment class summary
        var classCounts = CountClasses(cloud);
        foreach (var kv in classCounts.OrderByDescending(k => k.Value).Take(5))
        {
            set.Items.Add(new AiModelingProposal
            {
                Kind = AiProposalKind.SegmentClass,
                Label = $"Klasa {kv.Key}",
                Confidence = kv.Value / (double)Math.Max(1, cloud.Count),
                SourceNote = "ASPRS class fraction",
                Attributes =
                {
                    ["class"] = kv.Key.ToString(),
                    ["count"] = kv.Value.ToString()
                }
            });
        }

        set.GeneratorSummary =
            $"AI-lite: {set.Items.Count} propozycji (footprint/bryła/poziom/breakline/klasa) · Hybrid★ reuse";
        progress?.Report(1.0);
        return new ProposeResult { Set = set, Summary = set.GeneratorSummary };
    }

    public static AiModelingProposal Accept(AiModelingProposal p, string note = "")
    {
        p.Status = AiProposalStatus.Accepted;
        p.ReviewedAt = DateTimeOffset.Now;
        p.ReviewNote = string.IsNullOrWhiteSpace(note) ? "accepted" : note;
        return p;
    }

    public static AiModelingProposal Reject(AiModelingProposal p, string note = "")
    {
        p.Status = AiProposalStatus.Rejected;
        p.ReviewedAt = DateTimeOffset.Now;
        p.ReviewNote = string.IsNullOrWhiteSpace(note) ? "rejected" : note;
        return p;
    }

    public static AiModelingProposal EditContour(
        AiModelingProposal p,
        IReadOnlyList<MapVertex> contour,
        string note = "manual contour edit")
    {
        p.Contour = contour.Select(v => v.Clone()).ToList();
        p.Status = AiProposalStatus.Edited;
        p.ReviewedAt = DateTimeOffset.Now;
        p.ReviewNote = note;
        return p;
    }

    public static AiModelingProposal PinToProjectPoints(
        AiModelingProposal p,
        IReadOnlyList<SurveyPoint> points,
        double tolMeters = 1.5)
    {
        p.PinnedPointNumbers.Clear();
        foreach (MapVertex v in p.Contour)
        {
            SurveyPoint? best = null;
            double bestD = tolMeters;
            foreach (SurveyPoint sp in points)
            {
                if (!TryParse(sp.X, out double x) || !TryParse(sp.Y, out double y)) continue;
                double d = Math.Sqrt((v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y));
                if (d <= bestD)
                {
                    bestD = d;
                    best = sp;
                }
            }
            if (best is not null && !p.PinnedPointNumbers.Contains(best.Number))
                p.PinnedPointNumbers.Add(best.Number);
        }
        p.Status = p.Status == AiProposalStatus.Pending ? AiProposalStatus.Edited : p.Status;
        p.ReviewedAt = DateTimeOffset.Now;
        p.ReviewNote = $"pinned→{string.Join(',', p.PinnedPointNumbers)}";
        return p;
    }

    public static string BuildProvenanceReport(AiProposalSet set)
    {
        int pending = set.Items.Count(i => i.Status == AiProposalStatus.Pending);
        int accepted = set.Items.Count(i => i.Status == AiProposalStatus.Accepted);
        int rejected = set.Items.Count(i => i.Status == AiProposalStatus.Rejected);
        int edited = set.Items.Count(i => i.Status == AiProposalStatus.Edited);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("GeoAPP — raport provenance AI modelowania");
        sb.AppendLine($"Wygenerowano: {set.GeneratedAt:yyyy-MM-dd HH:mm}");
        sb.AppendLine(set.GeneratorSummary);
        sb.AppendLine($"Razem={set.Items.Count} · Pending={pending} · Accepted={accepted} · Rejected={rejected} · Edited={edited}");
        sb.AppendLine("---");
        foreach (var p in set.Items)
        {
            sb.AppendLine(
                $"{p.Status,-9} | {p.Kind,-18} | {p.Label} | conf={p.Confidence:F2} | {p.SourceNote}" +
                (string.IsNullOrWhiteSpace(p.ReviewNote) ? "" : $" | review={p.ReviewNote}"));
        }
        return sb.ToString();
    }

    public static BimLiteSolid? ToSolid(AiModelingProposal p)
    {
        if (p.Kind is not (AiProposalKind.BoxSolid or AiProposalKind.BuildingFootprint))
            return null;
        if (p.Contour.Count < 3) return null;
        return new BimLiteSolid
        {
            Name = p.Label,
            Kind = "extrude",
            Footprint = p.Contour.Select(v => v.Clone()).ToList(),
            BottomZ = p.ZMin,
            TopZ = p.ZMax,
            Source = "ai",
            Attributes = new Dictionary<string, string>(p.Attributes)
            {
                ["proposalId"] = p.Id,
                ["confidence"] = p.Confidence.ToString("F2")
            }
        };
    }

    // ── internals ──────────────────────────────────────────────────────────

    private sealed class Cluster
    {
        public List<(double X, double Y, double Z)> Points { get; } = new();
    }

    private static List<Cluster> ClusterByClass(
        PointCloudBuffer cloud, byte cls, double cellSize, CancellationToken ct)
    {
        var cells = new Dictionary<(int, int), Cluster>();
        double ox = cloud.OriginX, oy = cloud.OriginY, oz = cloud.OriginZ;
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!cloud.HasClassification || cloud.Classification[i] != cls) continue;
            double x = ox + cloud.X[i], y = oy + cloud.Y[i], z = oz + cloud.Z[i];
            int cx = (int)Math.Floor(x / cellSize);
            int cy = (int)Math.Floor(y / cellSize);
            if (!cells.TryGetValue((cx, cy), out Cluster? c))
            {
                c = new Cluster();
                cells[(cx, cy)] = c;
            }
            c.Points.Add((x, y, z));
        }

        // merge adjacent cells into larger clusters (4-neigh flood)
        var visited = new HashSet<(int, int)>();
        var result = new List<Cluster>();
        foreach (var key in cells.Keys)
        {
            if (!visited.Add(key)) continue;
            var merged = new Cluster();
            var q = new Queue<(int, int)>();
            q.Enqueue(key);
            while (q.Count > 0)
            {
                var k = q.Dequeue();
                if (!cells.TryGetValue(k, out Cluster? c)) continue;
                merged.Points.AddRange(c.Points);
                foreach (var n in new[] { (k.Item1 + 1, k.Item2), (k.Item1 - 1, k.Item2), (k.Item1, k.Item2 + 1), (k.Item1, k.Item2 - 1) })
                {
                    if (cells.ContainsKey(n) && visited.Add(n))
                        q.Enqueue(n);
                }
            }
            if (merged.Points.Count >= 12)
                result.Add(merged);
        }
        return result.OrderByDescending(c => c.Points.Count).ToList();
    }

    private static List<double> CollectClassZ(PointCloudBuffer cloud, byte cls)
    {
        var zs = new List<double>();
        double oz = cloud.OriginZ;
        if (!cloud.HasClassification) return zs;
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] != cls) continue;
            zs.Add(oz + cloud.Z[i]);
        }
        return zs;
    }

    private sealed record LevelPeak(string Name, double Elevation, double Confidence);

    private static List<LevelPeak> ProposeLevels(List<double> zs)
    {
        if (zs.Count < 20) return [];
        double min = zs.Min(), max = zs.Max();
        if (max - min < 0.5) return [new LevelPeak("L0", min, 0.4)];

        int bins = Math.Clamp((int)((max - min) / 0.5), 4, 40);
        var hist = new int[bins];
        double w = (max - min) / bins;
        foreach (double z in zs)
        {
            int b = Math.Clamp((int)((z - min) / w), 0, bins - 1);
            hist[b]++;
        }

        var peaks = new List<LevelPeak>();
        int maxBin = hist.Max();
        for (int i = 1; i + 1 < bins; i++)
        {
            if (hist[i] >= hist[i - 1] && hist[i] >= hist[i + 1] && hist[i] >= maxBin * 0.25)
            {
                double elev = min + (i + 0.5) * w;
                peaks.Add(new LevelPeak($"L{peaks.Count}", elev, Math.Clamp(hist[i] / (double)maxBin, 0.25, 0.95)));
            }
        }
        if (peaks.Count == 0)
            peaks.Add(new LevelPeak("L0", min, 0.35));
        return peaks;
    }

    private sealed record BreaklineCand(string Label, List<MapVertex> Line, double ZMin, double ZMax, double Confidence);

    private static List<BreaklineCand> ProposeBreaklinesFromTin(SurfaceModel surface, int maxLines)
    {
        var edges = new Dictionary<(int, int), (double Slope, TinVertex A, TinVertex B)>();
        foreach (TinTriangle t in surface.Triangles)
        {
            Consider(t.A, t.B);
            Consider(t.B, t.C);
            Consider(t.C, t.A);
        }

        void Consider(int i, int j)
        {
            int a = Math.Min(i, j), b = Math.Max(i, j);
            TinVertex va = surface.Vertices[a], vb = surface.Vertices[b];
            double len = Math.Sqrt((va.X - vb.X) * (va.X - vb.X) + (va.Y - vb.Y) * (va.Y - vb.Y));
            if (len < 1e-6) return;
            double slope = Math.Abs(va.Z - vb.Z) / len;
            var key = (a, b);
            if (!edges.TryGetValue(key, out var prev) || slope > prev.Slope)
                edges[key] = (slope, va, vb);
        }

        double thr = edges.Count == 0 ? 1 : edges.Values.Select(e => e.Slope).OrderByDescending(s => s)
            .Skip(Math.Max(0, edges.Count / 20)).FirstOrDefault();
        thr = Math.Max(thr, 0.15);

        var result = new List<BreaklineCand>();
        foreach (var e in edges.Values.OrderByDescending(x => x.Slope).Take(maxLines))
        {
            if (e.Slope < thr) break;
            result.Add(new BreaklineCand(
                $"BL slope={e.Slope:F2}",
                [new MapVertex(e.A.X, e.A.Y), new MapVertex(e.B.X, e.B.Y)],
                Math.Min(e.A.Z, e.B.Z),
                Math.Max(e.A.Z, e.B.Z),
                Math.Clamp(e.Slope / 2.0, 0.2, 0.9)));
        }
        return result;
    }

    private static Dictionary<byte, int> CountClasses(PointCloudBuffer cloud)
    {
        var d = new Dictionary<byte, int>();
        if (!cloud.HasClassification) return d;
        for (int i = 0; i < cloud.Count; i++)
        {
            byte c = cloud.Classification[i];
            d[c] = d.TryGetValue(c, out int n) ? n + 1 : 1;
        }
        return d;
    }

    private static List<MapVertex> RectFromHull(List<MapVertex> hull)
    {
        double minX = hull.Min(v => v.X), maxX = hull.Max(v => v.X);
        double minY = hull.Min(v => v.Y), maxY = hull.Max(v => v.Y);
        return
        [
            new MapVertex(minX, minY),
            new MapVertex(maxX, minY),
            new MapVertex(maxX, maxY),
            new MapVertex(minX, maxY)
        ];
    }

    private static List<MapVertex> ConvexHull(List<MapVertex> pts)
    {
        if (pts.Count <= 3) return pts.Select(p => p.Clone()).ToList();
        var sorted = pts.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        var lower = new List<MapVertex>();
        foreach (var p in sorted)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0) lower.RemoveAt(lower.Count - 1);
            lower.Add(p);
        }
        var upper = new List<MapVertex>();
        for (int i = sorted.Count - 1; i >= 0; i--)
        {
            var p = sorted[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0) upper.RemoveAt(upper.Count - 1);
            upper.Add(p);
        }
        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower.Select(p => p.Clone()).ToList();
    }

    private static double Cross(MapVertex o, MapVertex a, MapVertex b) =>
        (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    private static bool TryParse(string s, out double v) =>
        double.TryParse((s ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out v);
}
