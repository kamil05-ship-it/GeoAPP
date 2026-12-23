using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.Services.Modeling;

/// <summary>
/// Autowykrywanie elementów z chmury / TIN → kandydaci ObjectLibDetection.
/// Heurystyki geodezyjne v3 (ASPRS + PCA płaszczyzny/cylindry + gauge torów + wall-gap openings + stal/estrady) — nie ML vendor-lock.
/// </summary>
public static class ElementAutoDetector
{
    /// <summary>Nominalny rozstaw torów normalnych [m].</summary>
    public const double StandardTrackGaugeM = 1.435;
    /// <summary>Tolerancja rozstawu torów [m].</summary>
    public const double TrackGaugeToleranceM = 0.18;

    public sealed record DetectResult(IReadOnlyList<ObjectLibDetection> Items, string Summary);

    public static DetectResult Detect(
        ObjectLibCategory category,
        PointCloudBuffer? cloud,
        SurfaceModel? surface = null,
        double minConfidence = 0.2)
    {
        EnsureClassified(cloud);
        var items = category switch
        {
            ObjectLibCategory.Wall => DetectVerticalPlanes(cloud, "Wall", ObjectLibCategory.Wall, tiltMaxDeg: 15),
            ObjectLibCategory.Floor => DetectHorizontalPlanes(cloud, "Floor", ObjectLibCategory.Floor, zBand: 0.35, preferLow: true),
            ObjectLibCategory.Roof => DetectSlopedPlanes(cloud, "Roof", ObjectLibCategory.Roof),
            ObjectLibCategory.Ceiling => DetectHorizontalPlanes(cloud, "Ceiling", ObjectLibCategory.Ceiling, zBand: 0.4, preferLow: false),
            ObjectLibCategory.Pipe => DetectCylinders(cloud, "Pipe", ObjectLibCategory.Pipe),
            ObjectLibCategory.Terrain => DetectGround(cloud, surface),
            ObjectLibCategory.Column => DetectColumns(cloud),
            ObjectLibCategory.Curb => DetectLinearEdges(cloud, "Curb", ObjectLibCategory.Curb, maxLen: 25),
            ObjectLibCategory.Opening => DetectOpeningsFromWalls(cloud),
            ObjectLibCategory.Mass => DetectBuildingFootprints(cloud),
            ObjectLibCategory.Space => DetectSpaces(cloud),
            ObjectLibCategory.Vegetation => DetectByClass(cloud, AsprsClassification.MediumVegetation, "Veg", ObjectLibCategory.Vegetation),
            ObjectLibCategory.Vehicle => DetectByClass(cloud, AsprsClassification.Vehicle, "Vehicle", ObjectLibCategory.Vehicle),
            ObjectLibCategory.Rail => DetectRails(cloud),
            ObjectLibCategory.Ramp => DetectRamps(cloud, surface),
            ObjectLibCategory.Track => DetectTracks(cloud),
            ObjectLibCategory.Steel => DetectSteelElements(cloud),
            ObjectLibCategory.SteelPlatform => DetectSteelPlatforms(cloud),
            _ => DetectBuildingFootprints(cloud)
        };

        if (category == ObjectLibCategory.Mass && surface is not null && items.Count == 0)
            items.AddRange(DetectBreaklines(surface));

        var filtered = items.Where(d => d.Confidence >= minConfidence).ToList();
        return new DetectResult(filtered, $"{category}: {filtered.Count} kandydatów (minConf={minConfidence:F2})");
    }

    /// <summary>Batch detekcji wielu kategorii (makra / workflow).</summary>
    public static DetectResult DetectMany(
        IEnumerable<ObjectLibCategory> categories,
        PointCloudBuffer? cloud,
        SurfaceModel? surface = null,
        double minConfidence = 0.2)
    {
        EnsureClassified(cloud);
        var all = new List<ObjectLibDetection>();
        var parts = new List<string>();
        foreach (var cat in categories.Distinct())
        {
            var r = Detect(cat, cloud, surface, minConfidence);
            all.AddRange(r.Items);
            parts.Add($"{cat}:{r.Items.Count}");
        }
        return new DetectResult(all, $"batch {all.Count} [{string.Join(",", parts)}]");
    }

    /// <summary>Breakline-v3.1: TIN edges with steep grade; NMS; kind soft/moderate/hard.</summary>
    public static List<ObjectLibDetection> DetectBreaklines(SurfaceModel surface, int maxLines = 10)
    {
        var list = new List<ObjectLibDetection>();
        if (surface.Triangles.Count == 0 || surface.Vertices.Count < 4) return list;

        var edges = new List<(MapVertex A, MapVertex B, double Dz, double Len)>();
        foreach (var t in surface.Triangles)
        {
            if (t.A < 0 || t.B < 0 || t.C < 0) continue;
            if (t.A >= surface.Vertices.Count || t.B >= surface.Vertices.Count || t.C >= surface.Vertices.Count) continue;
            AddEdge(edges, surface.Vertices[t.A], surface.Vertices[t.B]);
            AddEdge(edges, surface.Vertices[t.B], surface.Vertices[t.C]);
            AddEdge(edges, surface.Vertices[t.C], surface.Vertices[t.A]);
        }

        var ranked = edges
            .Where(e => e.Len >= 0.8)
            .Select(e => (e.A, e.B, e.Dz, e.Len, Grade: e.Dz / Math.Max(0.01, e.Len)))
            .Where(e => e.Grade >= 0.08) // ≥8% slope discontinuity
            .OrderByDescending(e => e.Grade)
            .ToList();

        var kept = new List<(MapVertex A, MapVertex B, double Dz, double Len, double Grade)>();
        foreach (var e in ranked)
        {
            bool nearDup = kept.Any(k =>
            {
                double midAx = 0.5 * (e.A.X + e.B.X), midAy = 0.5 * (e.A.Y + e.B.Y);
                double midKx = 0.5 * (k.A.X + k.B.X), midKy = 0.5 * (k.A.Y + k.B.Y);
                double d = Math.Sqrt((midAx - midKx) * (midAx - midKx) + (midAy - midKy) * (midAy - midKy));
                return d < 1.2;
            });
            if (nearDup) continue;
            kept.Add(e);
            if (kept.Count >= maxLines) break;
        }

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int n = 0;
        foreach (var e in kept)
        {
            n++;
            double zA = LookupZ(surface, e.A), zB = LookupZ(surface, e.B);
            double gradePct = e.Grade * 100.0;
            string kind = gradePct switch
            {
                < 15.0 => "soft",
                < 35.0 => "moderate",
                _ => "hard"
            };
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Terrain,
                Label = $"Breakline #{n} ΔZ={e.Dz.ToString("F2", inv)} ({kind})",
                Contour = [e.A, e.B],
                ZMin = Math.Min(zA, zB),
                ZMax = Math.Max(zA, zB),
                Confidence = Math.Clamp(0.3 + Math.Min(0.5, e.Grade) + Math.Min(0.15, e.Len / 20.0), 0.3, 0.95),
                Method = $"breakline-v3.1 {kind} grade={gradePct.ToString("F0", inv)}%",
                Attributes =
                {
                    ["dz"] = e.Dz.ToString("F3", inv),
                    ["lengthM"] = e.Len.ToString("F2", inv),
                    ["gradePct"] = gradePct.ToString("F1", inv),
                    ["kind"] = kind
                }
            });
        }

        return list;
    }

    public static List<ObjectLibDetection> MergeClose(IEnumerable<ObjectLibDetection> source, double distMeters = 2.0)
    {
        var items = source.ToList();
        var used = new bool[items.Count];
        var merged = new List<ObjectLibDetection>();
        for (int i = 0; i < items.Count; i++)
        {
            if (used[i]) continue;
            var a = items[i];
            var group = new List<ObjectLibDetection> { a };
            used[i] = true;
            var ca = Centroid(a.Contour);
            for (int j = i + 1; j < items.Count; j++)
            {
                if (used[j] || items[j].Category != a.Category) continue;
                var cb = Centroid(items[j].Contour);
                double d = Math.Sqrt((ca.X - cb.X)*(ca.X - cb.X)+(ca.Y - cb.Y)*(ca.Y - cb.Y));
                if (d <= distMeters)
                {
                    used[j] = true;
                    group.Add(items[j]);
                }
            }

            if (group.Count == 1)
            {
                merged.Add(a);
                continue;
            }

            var pts = group.SelectMany(g => g.Contour).ToList();
            // Preserve primary attributes (orientation/kind/etc.) + merge metadata
            var attrs = new Dictionary<string, string>(a.Attributes, StringComparer.OrdinalIgnoreCase)
            {
                ["merged"] = group.Count.ToString()
            };
            merged.Add(new ObjectLibDetection
            {
                Category = a.Category,
                Label = $"{a.Category} merge×{group.Count}",
                Contour = ConvexHull(pts),
                ZMin = group.Min(g => g.ZMin),
                ZMax = group.Max(g => g.ZMax),
                Confidence = group.Average(g => g.Confidence),
                Method = string.IsNullOrWhiteSpace(a.Method)
                    ? $"cluster-merge≤{distMeters:F1}m"
                    : $"{a.Method} + merge≤{distMeters:F1}m",
                Attributes = attrs
            });
        }

        return merged;
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static void EnsureClassified(PointCloudBuffer? cloud)
    {
        if (cloud is null) return;
        if (!cloud.HasClassification)
            PointCloudClassifier.Classify(cloud, ClassificationMethodId.GeoAppHybrid);
    }

    /// <summary>Ściany v3: PCA vertical + min wysokość + odrzut „grubych” blobów.</summary>
    private static List<ObjectLibDetection> DetectVerticalPlanes(
        PointCloudBuffer? cloud, string label, ObjectLibCategory cat, double tiltMaxDeg)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 50) return DemoPlanes(label, cat, vertical: true);

        bool usedBuilding = cloud.HasClassification;
        // Prefer long thin façade strips first (full run for wall-gap), then PCA grid clusters.
        var cells = new List<List<P3>>();
        var samples = SamplePoints(cloud, 6000);
        foreach (var strip in samples.GroupBy(p => (int)Math.Floor(p.X / 0.35))
                     .Where(g =>
                     {
                         var pts = g.ToList();
                         double dy = pts.Max(p => p.Y) - pts.Min(p => p.Y);
                         double dx = pts.Max(p => p.X) - pts.Min(p => p.X);
                         return pts.Count >= 40 && dy >= 2.0 && dx <= 0.5;
                     })
                     .Select(g => g.ToList())
                     .OrderByDescending(g => g.Count)
                     .Take(12))
            cells.Add(strip);
        foreach (var strip in samples.GroupBy(p => (int)Math.Floor(p.Y / 0.35))
                     .Where(g =>
                     {
                         var pts = g.ToList();
                         double dx = pts.Max(p => p.X) - pts.Min(p => p.X);
                         double dy = pts.Max(p => p.Y) - pts.Min(p => p.Y);
                         return pts.Count >= 40 && dx >= 2.0 && dy <= 0.5;
                     })
                     .Select(g => g.ToList())
                     .OrderByDescending(g => g.Count)
                     .Take(12))
            cells.Add(strip);

        var grid = GridCluster(cloud, cell: 2.5, minPts: 28, classFilter: AsprsClassification.Building);
        if (grid.Count == 0)
            grid = GridCluster(cloud, cell: 2.5, minPts: 28, classFilter: null);
        cells.AddRange(grid);

        int n = 0;
        var seen = new HashSet<(int, int)>();
        foreach (var c in cells.Take(40))
        {
            double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
            if (dz < 1.2) continue; // wall needs height
            double dx = c.Max(p => p.X) - c.Min(p => p.X);
            double dy = c.Max(p => p.Y) - c.Min(p => p.Y);
            double planarSpan = Math.Max(dx, dy);
            double thickness = Math.Min(dx, dy);
            if (planarSpan < 1.0) continue;
            // reject fat outdoor blobs unless clearly a thin strip
            bool thinStrip = thickness <= 0.45 && planarSpan >= 2.0 && dz >= 1.5;
            if (!thinStrip && thickness > planarSpan * 0.65 && dz < planarSpan) continue;

            var fit = FitPlanePca(c);
            double nzLim = Math.Sin(tiltMaxDeg * Math.PI / 180.0) + 0.28;
            if (!thinStrip)
            {
                if (Math.Abs(fit.Nz) > nzLim && Math.Abs(fit.Nz) > 0.5)
                    continue;
                if (fit.ResidualRms > 0.38) continue;
            }
            else if (fit.ResidualRms > 0.55 && Math.Abs(fit.Nz) > 0.75)
                continue; // strip but not vertical-ish

            var key = ((int)Math.Floor(c.Average(p => p.X)), (int)Math.Floor(c.Average(p => p.Y)));
            if (!seen.Add(key)) continue;

            n++;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var hull = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList());
            string kind = thinStrip ? "strip" : "plane";
            double conf = Math.Clamp(
                0.32 + (usedBuilding ? 0.08 : 0) + (thinStrip ? 0.1 : 0)
                + (1.0 - Math.Min(1.0, fit.ResidualRms / 0.45)) * 0.3
                + Math.Min(0.2, dz / 5.0) + Math.Min(0.15, c.Count / 180.0),
                0.3, 0.95);
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n} ({kind})",
                Contour = hull.Count >= 2 ? hull : RectAround(c),
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = conf,
                Method = thinStrip
                    ? $"wall-v3.2 strip H={dz.ToString("F1", inv)} t={thickness.ToString("F2", inv)}"
                    : $"wall-v3.2 plane H={dz.ToString("F1", inv)}",
                Attributes =
                {
                    ["pointCount"] = c.Count.ToString(inv),
                    ["tiltFromHorizDeg"] = (Math.Acos(Math.Clamp(Math.Abs(fit.Nz), 0, 1)) * 180 / Math.PI).ToString("F1", inv),
                    ["residualRms"] = fit.ResidualRms.ToString("F3", inv),
                    ["heightM"] = dz.ToString("F2", inv),
                    ["thicknessM"] = thickness.ToString("F2", inv),
                    ["lengthM"] = planarSpan.ToString("F2", inv),
                    ["kind"] = kind,
                    ["classPref"] = usedBuilding ? "Building" : "all"
                }
            });
            if (n >= 14) break;
        }

        return list.Count > 0 ? list : DemoPlanes(label, cat, vertical: true);
    }

    /// <summary>Podłogi/sufity v3: Z-band + PCA płaszczyzna (|Nz|≈1, niski RMS).</summary>
    private static List<ObjectLibDetection> DetectHorizontalPlanes(
        PointCloudBuffer? cloud, string label, ObjectLibCategory cat, double zBand, bool preferLow)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 50) return DemoPlanes(label, cat, vertical: false);

        var samples = SamplePoints(cloud, max: 5000);
        if (samples.Count == 0) return DemoPlanes(label, cat, vertical: false);

        // Ceiling: prefer Building-class highs; Floor: Ground / low unclassified.
        List<P3> pool = samples;
        if (!preferLow && cloud.HasClassification)
        {
            var bld = GridCluster(cloud, cell: 3.5, minPts: 18, classFilter: AsprsClassification.Building)
                .SelectMany(c => c).ToList();
            if (bld.Count >= 40) pool = bld;
        }
        else if (preferLow && cloud.HasClassification)
        {
            var gr = GridCluster(cloud, cell: 3.5, minPts: 18, classFilter: AsprsClassification.Ground)
                .SelectMany(c => c).ToList();
            if (gr.Count >= 40) pool = gr;
        }

        double zRef = preferLow
            ? pool.OrderBy(p => p.Z).Skip(Math.Max(0, pool.Count / 10)).First().Z
            : pool.OrderByDescending(p => p.Z).Skip(Math.Max(0, pool.Count / 10)).First().Z;

        var band = pool.Where(p => Math.Abs(p.Z - zRef) <= zBand).ToList();
        if (band.Count < 30) return DemoPlanes(label, cat, vertical: false);

        var cells = SpatialCells(band, 3.5).Where(c => c.Count >= 22).Take(14).ToList();
        int n = 0;
        foreach (var c in cells)
        {
            var fit = FitPlanePca(c);
            double tiltFromHoriz = Math.Acos(Math.Clamp(Math.Abs(fit.Nz), 0, 1)) * 180.0 / Math.PI;
            if (tiltFromHoriz > 12 || fit.ResidualRms > 0.22) continue;
            var hull = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList());
            double area = PolygonArea(hull);
            if (area < 1.0) continue;

            n++;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string planeTag = preferLow ? "floor" : "ceiling";
            string size = area switch
            {
                < 8 => "patch",
                < 40 => "room",
                < 200 => "hall",
                _ => "plate"
            };
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n} ({size})",
                Contour = hull,
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(
                    0.38 + (1.0 - Math.Min(1.0, fit.ResidualRms / 0.22)) * 0.35 + Math.Min(0.2, area / 40.0),
                    0.35, 0.94),
                Method = $"horiz-plane-v3.1 {planeTag} {size} tilt={tiltFromHoriz.ToString("F1", inv)}°",
                Attributes =
                {
                    ["tiltDeg"] = tiltFromHoriz.ToString("F1", inv),
                    ["residualRms"] = fit.ResidualRms.ToString("F3", inv),
                    ["areaM2"] = area.ToString("F1", inv),
                    ["zRef"] = zRef.ToString("F2", inv),
                    ["plane"] = planeTag,
                    ["size"] = size
                }
            });
            if (n >= 12) break;
        }

        return list.Count > 0 ? list : DemoPlanes(label, cat, vertical: false);
    }

    private static List<ObjectLibDetection> DetectSlopedPlanes(PointCloudBuffer? cloud, string label, ObjectLibCategory cat)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 50) return DemoPlanes(label, cat, vertical: false);

        // Prefer Building-class cells; fall back to all points (roof-v3).
        // Elevate high-Z patches first so dense low Mass volumes don't starve pitch planes.
        var cells = GridCluster(cloud, cell: 3.0, minPts: 28, classFilter: AsprsClassification.Building);
        if (cells.Count == 0)
            cells = GridCluster(cloud, cell: 3.0, minPts: 32, classFilter: null);
        cells = cells.OrderByDescending(c => c.Max(p => p.Z)).ThenByDescending(c => c.Count).ToList();

        int n = 0;
        foreach (var c in cells.Take(36))
        {
            var fit = FitPlanePca(c);
            // roof: normal tilt from horizontal 10°–60°
            double tiltFromHoriz = Math.Acos(Math.Clamp(Math.Abs(fit.Nz), 0, 1)) * 180.0 / Math.PI;
            if (tiltFromHoriz < 10 || tiltFromHoriz > 60) continue;
            if (fit.ResidualRms > 0.32) continue;

            var hull = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList());
            double area = PolygonArea(hull);
            if (area < 2.0 || area > 2500) continue;

            double zMin = c.Min(p => p.Z), zMax = c.Max(p => p.Z);
            double dz = zMax - zMin;
            // pitched roof should show measurable rise across footprint
            double pitchRise = Math.Tan(tiltFromHoriz * Math.PI / 180.0) * Math.Sqrt(area);
            if (dz < 0.25 && tiltFromHoriz > 18) continue; // too flat for claimed tilt
            if (dz > pitchRise * 2.8 + 1.5) continue; // chaotic height (tree/facade mix)

            double pitchPct = Math.Tan(tiltFromHoriz * Math.PI / 180.0) * 100.0;
            string kind = tiltFromHoriz switch
            {
                < 18 => "low-pitch",
                < 35 => "medium-pitch",
                < 50 => "steep",
                _ => "very-steep"
            };

            n++;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            double conf = Math.Clamp(
                0.40
                + (1.0 - Math.Min(1.0, fit.ResidualRms / 0.32)) * 0.32
                + Math.Min(0.18, area / 80.0)
                + Math.Min(0.1, Math.Abs(tiltFromHoriz - 30) < 20 ? 0.1 : 0),
                0.35, 0.95);
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n} {tiltFromHoriz.ToString("F0", inv)}° ({kind})",
                Contour = hull,
                ZMin = zMin,
                ZMax = zMax,
                Confidence = conf,
                Method = $"roof-v3.1 tilt={tiltFromHoriz.ToString("F0", inv)}° {kind}",
                Attributes =
                {
                    ["tiltDeg"] = tiltFromHoriz.ToString("F1", inv),
                    ["pitchPct"] = pitchPct.ToString("F1", inv),
                    ["residualRms"] = fit.ResidualRms.ToString("F3", inv),
                    ["areaM2"] = area.ToString("F1", inv),
                    ["pointCount"] = c.Count.ToString(inv),
                    ["riseM"] = dz.ToString("F2", inv),
                    ["kind"] = kind
                }
            });
            if (n >= 12) break;
        }

        if (list.Count > 1)
            list = MergeClose(list, distMeters: 2.5);
        return list.Count > 0 ? list : DemoPlanes(label, cat, vertical: false);
    }

    /// <summary>Pipe cylinder-v3.2: score elongated cells; reject fat wall/column blobs (r≤0.40).</summary>
    private static List<ObjectLibDetection> DetectCylinders(PointCloudBuffer? cloud, string label, ObjectLibCategory cat)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 80) return DemoPipes(label, cat);

        var samples = SamplePoints(cloud, 7000);
        // Seed long elevated tubes (horizontal pipes) before generic cells.
        var seeded = new List<List<P3>>();
        double zLoPipe = Percentile(samples.Select(p => p.Z).OrderBy(z => z).ToList(), 0.35);
        var elevated = samples.Where(p => p.Z >= zLoPipe + 0.4).ToList();
        foreach (var strip in elevated.GroupBy(p => ((int)Math.Floor(p.Y / 0.4), (int)Math.Floor(p.Z / 0.35)))
                     .Where(g =>
                     {
                         var pts = g.ToList();
                         double dx = pts.Max(p => p.X) - pts.Min(p => p.X);
                         double dy = pts.Max(p => p.Y) - pts.Min(p => p.Y);
                         return pts.Count >= 20 && dx >= 2.5 && dy <= 0.55;
                     })
                     .Select(g => g.ToList())
                     .OrderByDescending(g => g.Max(p => p.X) - g.Min(p => p.X))
                     .Take(10))
            seeded.Add(strip);

        // Prefer elongated cells over densest cubes so thin pipes aren't starved by façades.
        var cells = seeded
            .Concat(SpatialCells(samples, 2.5).Where(c => c.Count >= 16))
            .Select(c =>
            {
                double dx = c.Max(p => p.X) - c.Min(p => p.X);
                double dy = c.Max(p => p.Y) - c.Min(p => p.Y);
                double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
                double major = Math.Max(dx, Math.Max(dy, dz));
                double mid = Math.Max(Math.Min(dx, dy), Math.Min(Math.Max(dx, dy), dz));
                double minor = Math.Min(dx, Math.Min(dy, dz));
                double score = major / Math.Max(0.05, minor) + Math.Min(2.0, major / 6.0)
                               - (mid > 1.2 ? 1.5 : 0); // penalize thick blobs
                return (c, dx, dy, dz, major, mid, minor, score);
            })
            .OrderByDescending(t => t.score)
            .Take(40)
            .ToList();
        int n = 0;
        foreach (var (c, dx, dy, dz, major, mid, minor, _) in cells)
        {
            // elongated tube: long axis dominates; mid≈minor for circular section
            if (major < 1.2 || minor > major * 0.55) continue;
            if (mid > 0 && minor / mid < 0.30) continue; // too flat (slab)

            var axis = FitCylinderAxis(c);
            // Keep MEP pipe radii — reject fat column/façade false positives.
            if (axis.LengthM < 1.0 || axis.RadiusM is < 0.03 or > 0.45) continue;
            // circularity: residual of radial distances
            if (axis.RadialRms > axis.RadiusM * 0.50 + 0.07) continue;

            bool vertical = dz >= Math.Max(dx, dy) * 1.15;
            string orient = vertical ? "vertical" : "horizontal";
            // Nominal pipe size band for BIM tagging (approx DN from outer radius).
            string sizeBand = axis.RadiusM switch
            {
                < 0.06 => "small",
                < 0.15 => "medium",
                < 0.28 => "large",
                _ => "duct"
            };

            n++;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n} ⌀{(axis.RadiusM * 2).ToString("F2", inv)} {orient[0]}",
                Contour = [axis.A, axis.B],
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(
                    0.36 + Math.Min(0.35, major / 10.0) + Math.Min(0.22, 1.0 - axis.RadialRms / Math.Max(0.05, axis.RadiusM)),
                    0.3, 0.94),
                Method = $"cylinder-v3.2 {orient} {sizeBand} r={axis.RadiusM.ToString("F3", inv)}",
                Attributes =
                {
                    ["radiusM"] = axis.RadiusM.ToString("F3", inv),
                    ["diameterM"] = (axis.RadiusM * 2).ToString("F3", inv),
                    ["lengthM"] = axis.LengthM.ToString("F2", inv),
                    ["radialRms"] = axis.RadialRms.ToString("F3", inv),
                    ["orientation"] = orient,
                    ["size"] = sizeBand
                }
            });
            if (n >= 12) break;
        }

        if (list.Count >= 2)
            list = MergeClose(list, distMeters: 1.2);

        return list.Count > 0 ? list : DemoPipes(label, cat);
    }

    /// <summary>
    /// Terrain-v3: płatki gruntu (prefer ASPRS Ground) z PCA-płaskością + opcjonalne breaklines TIN.
    /// </summary>
    private static List<ObjectLibDetection> DetectGround(PointCloudBuffer? cloud, SurfaceModel? surface)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is not null && cloud.Count > 0)
        {
            EnsureClassified(cloud);
            var cells = GridCluster(cloud, cell: 5.0, minPts: 20, classFilter: AsprsClassification.Ground);
            bool usedGroundClass = cells.Count > 0;
            if (cells.Count == 0)
            {
                // fall back: low-Z unclassified / road / sidewalk
                var pts = new List<P3>();
                int step = Math.Max(1, cloud.Count / 8000);
                for (int i = 0; i < cloud.Count; i += step)
                {
                    byte cls = cloud.HasClassification ? cloud.Classification[i] : AsprsClassification.Unclassified;
                    if (cls is AsprsClassification.Ground or AsprsClassification.Unclassified or AsprsClassification.Created
                        or AsprsClassification.RoadSurface or AsprsClassification.Sidewalk)
                        pts.Add(new P3(cloud.X[i], cloud.Y[i], cloud.Z[i]));
                }
                if (pts.Count >= 20)
                    cells = SpatialCells(pts, 5.0).Where(c => c.Count >= 18).OrderByDescending(c => c.Count).ToList();
            }

            int n = 0;
            foreach (var c in cells.Take(16))
            {
                var fit = FitPlanePca(c);
                double tiltFromHoriz = Math.Acos(Math.Clamp(Math.Abs(fit.Nz), 0, 1)) * 180.0 / Math.PI;
                if (tiltFromHoriz > 18 || fit.ResidualRms > 0.28) continue;
                var hull = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList());
                double area = PolygonArea(hull);
                if (area < 8.0) continue;

                string flatness = tiltFromHoriz switch
                {
                    <= 3.0 => "flat",
                    <= 8.0 => "gentle",
                    _ => "sloped"
                };
                n++;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                list.Add(new ObjectLibDetection
                {
                    Category = ObjectLibCategory.Terrain,
                    Label = $"Terrain #{n} ({flatness})",
                    Contour = hull,
                    ZMin = c.Min(p => p.Z),
                    ZMax = c.Max(p => p.Z),
                    Confidence = Math.Clamp(
                        0.46
                        + (usedGroundClass ? 0.15 : 0)
                        + (1.0 - Math.Min(1.0, fit.ResidualRms / 0.28)) * 0.25
                        + Math.Min(0.12, area / 400.0),
                        0.4, 0.94),
                    Method = $"terrain-v3.1 {flatness} tilt={tiltFromHoriz.ToString("F1", inv)}°",
                    Attributes =
                    {
                        ["tiltDeg"] = tiltFromHoriz.ToString("F1", inv),
                        ["residualRms"] = fit.ResidualRms.ToString("F3", inv),
                        ["areaM2"] = area.ToString("F1", inv),
                        ["pointCount"] = c.Count.ToString(inv),
                        ["flatness"] = flatness,
                        ["classPref"] = usedGroundClass ? "Ground" : "mixed-low"
                    }
                });
                if (n >= 10) break;
            }

            // also emit a global ground hull when we have many patches
            if (list.Count >= 3)
            {
                var allHullPts = list.SelectMany(d => d.Contour).ToList();
                if (allHullPts.Count >= 3)
                {
                    list.Insert(0, new ObjectLibDetection
                    {
                        Category = ObjectLibCategory.Terrain,
                        Label = "Terrain union",
                        Contour = ConvexHull(allHullPts),
                        ZMin = list.Min(d => d.ZMin),
                        ZMax = list.Max(d => d.ZMax),
                        Confidence = Math.Clamp(0.55 + list.Count * 0.03, 0.55, 0.85),
                        Method = "terrain-v3 union",
                        Attributes = { ["patchCount"] = n.ToString() }
                    });
                }
            }
        }

        if (surface is not null)
            list.AddRange(DetectBreaklines(surface, maxLines: 6));

        if (list.Count == 0)
        {
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Terrain,
                Label = "Terrain demo",
                Contour = [new(0, 0), new(40, 0), new(40, 30), new(0, 30)],
                ZMin = 100,
                ZMax = 102,
                Confidence = 0.4,
                Method = "demo"
            });
        }

        return list;
    }

    /// <summary>Słupy v3.1: wysoki wąski klaster + kołowość XY; preferencja ASPRS Building.</summary>
    private static List<ObjectLibDetection> DetectColumns(PointCloudBuffer? cloud)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 50) return DemoColumns();

        var buildingCells = GridCluster(cloud, cell: 1.0, minPts: 14, classFilter: AsprsClassification.Building);
        bool usedBuilding = buildingCells.Count > 0;
        var cells = usedBuilding
            ? buildingCells.Take(32)
            : SpatialCells(SamplePoints(cloud, 5000), 1.0).Where(c => c.Count >= 16).Take(28);
        int n = 0;
        foreach (var c in cells)
        {
            double dx = c.Max(p => p.X) - c.Min(p => p.X);
            double dy = c.Max(p => p.Y) - c.Min(p => p.Y);
            double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
            if (dz < 1.4 || dx > 1.6 || dy > 1.6) continue;
            if (dz < Math.Max(dx, dy) * 1.8) continue;

            double cx = c.Average(p => p.X), cy = c.Average(p => p.Y);
            var radii = c.Select(p => Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy))).OrderBy(r => r).ToList();
            double rMed = Median(radii);
            if (rMed is < 0.08 or > 0.85) continue;
            double rss = radii.Sum(r => (r - rMed) * (r - rMed));
            double radialRms = Math.Sqrt(rss / Math.Max(1, radii.Count));
            if (radialRms > rMed * 0.55 + 0.08) continue;

            n++;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            double r = Math.Max(0.12, rMed);
            double diam = r * 2.0;
            string size = diam switch
            {
                < 0.28 => "slim",
                <= 0.55 => "standard",
                _ => "wide"
            };
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Column,
                Label = $"Column #{n} ⌀{diam.ToString("F2", inv)} ({size})",
                Contour =
                [
                    new(cx - r, cy - r), new(cx + r, cy - r),
                    new(cx + r, cy + r), new(cx - r, cy + r)
                ],
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(
                    0.35 + (usedBuilding ? 0.06 : 0)
                    + Math.Min(0.35, dz / 6.0) + Math.Min(0.2, 1.0 - radialRms / Math.Max(0.05, rMed)),
                    0.35, 0.94),
                Method = $"column-v3.2 {size} r={r.ToString("F3", inv)} rms={radialRms.ToString("F3", inv)}",
                Attributes =
                {
                    ["radiusM"] = r.ToString("F3", inv),
                    ["diameterM"] = diam.ToString("F3", inv),
                    ["heightM"] = dz.ToString("F2", inv),
                    ["radialRms"] = radialRms.ToString("F3", inv),
                    ["size"] = size,
                    ["classPref"] = usedBuilding ? "Building" : "all"
                }
            });
            if (n >= 16) break;
        }

        return list.Count > 0 ? list : DemoColumns();
    }

    /// <summary>
    /// Krawężniki / linie v3.2: prefer Road+Sidewalk interface, score by linearity×ΔZ (nie gęstość floor).
    /// </summary>
    private static List<ObjectLibDetection> DetectLinearEdges(
        PointCloudBuffer? cloud, string label, ObjectLibCategory cat, double maxLen)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 40)
        {
            list.Add(new ObjectLibDetection
            {
                Category = cat, Label = $"{label} demo",
                Contour = [new(0, 0), new(Math.Min(20, maxLen), 0.2)],
                ZMin = 100, ZMax = 100.3, Confidence = 0.4, Method = "demo"
            });
            return list;
        }

        EnsureClassified(cloud);
        List<P3> samples;
        bool usedUrbanLow = false;
        string classPref = "near-ground";
        if (cat == ObjectLibCategory.Curb && cloud.HasClassification)
        {
            // Prefer sidewalk↔road interface; Ground alone is too dense (floors/ramps starve curbs).
            var curbIface = new List<P3>();
            var urban = new List<P3>();
            int step = Math.Max(1, cloud.Count / 12000);
            for (int i = 0; i < cloud.Count; i += step)
            {
                byte cls = cloud.Classification[i];
                var p = new P3(cloud.X[i], cloud.Y[i], cloud.Z[i]);
                if (cls is AsprsClassification.Sidewalk or AsprsClassification.RoadSurface)
                    curbIface.Add(p);
                if (cls is AsprsClassification.Sidewalk or AsprsClassification.Ground
                    or AsprsClassification.RoadSurface or AsprsClassification.Unclassified)
                    urban.Add(p);
            }
            if (curbIface.Count >= 30)
            {
                samples = curbIface;
                usedUrbanLow = true;
                classPref = "road-sidewalk";
            }
            else if (urban.Count >= 40)
            {
                samples = urban;
                usedUrbanLow = true;
                classPref = "urban-low";
            }
            else
                samples = SamplePoints(cloud, 4000);
        }
        else
            samples = SamplePoints(cloud, 4000);

        // Prefer near-ground band for curbs
        double zLo = Percentile(samples.Select(p => p.Z).OrderBy(z => z).ToList(), 0.08);
        double zHi = zLo + (cat == ObjectLibCategory.Curb ? 0.55 : 1.2);
        var band = samples.Where(p => p.Z >= zLo - 0.05 && p.Z <= zHi).ToList();
        if (band.Count < 40) band = samples;

        double cellSize = cat == ObjectLibCategory.Curb ? 2.5 : 3.0;
        int minPts = cat == ObjectLibCategory.Curb ? 12 : 25;
        var rawCells = SpatialCells(band, cellSize).Where(c => c.Count >= minPts).ToList();

        // Score curb cells by thin+linear+step profile so floor slabs don't monopolize Take().
        IEnumerable<List<P3>> cellsEnum = rawCells;
        if (cat == ObjectLibCategory.Curb)
        {
            cellsEnum = rawCells
                .Select(c =>
                {
                    var lin = LinearityXy(c);
                    double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
                    double score = lin.Linearity * 2.0
                                   + Math.Min(1.0, lin.LengthM / 8.0)
                                   - Math.Min(1.5, lin.WidthM)
                                   + (dz is >= 0.04 and <= 0.45 ? 1.2 : -0.8);
                    return (c, score);
                })
                .OrderByDescending(t => t.score)
                .Select(t => t.c)
                .Take(28);
        }
        else
            cellsEnum = rawCells.Take(18);

        int n = 0;
        foreach (var c in cellsEnum)
        {
            var lin = LinearityXy(c);
            if (lin.LengthM < 1.5 || lin.LengthM > maxLen + 5) continue;
            double maxWidth = cat == ObjectLibCategory.Curb ? 0.85 : 1.4;
            double minLin = cat == ObjectLibCategory.Curb ? 0.58 : 0.55;
            if (lin.Linearity < minLin || lin.WidthM > maxWidth) continue;
            double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
            if (cat == ObjectLibCategory.Curb && (dz < 0.04 || dz > 0.45)) continue;

            n++;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string? curbKind = null;
            if (cat == ObjectLibCategory.Curb)
            {
                curbKind = dz switch
                {
                    < 0.10 => "low",
                    <= 0.22 => "standard",
                    _ => "high"
                };
            }
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = curbKind is null ? $"{label} #{n}" : $"{label} #{n} ({curbKind})",
                Contour = [lin.A, lin.B],
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(
                    0.38 + lin.Linearity * 0.4
                    + (cat == ObjectLibCategory.Curb ? Math.Min(0.15, dz / 0.3) : 0)
                    + (usedUrbanLow ? 0.06 : 0),
                    0.35, 0.94),
                Method = cat == ObjectLibCategory.Curb
                    ? $"curb-v3.3 {curbKind} L={lin.LengthM.ToString("F1", inv)}m ΔZ={dz.ToString("F2", inv)}"
                    : $"linear-v3 L={lin.LengthM.ToString("F1", inv)}m lin={lin.Linearity.ToString("F2", inv)} ΔZ={dz.ToString("F2", inv)}",
                Attributes =
                {
                    ["lengthM"] = lin.LengthM.ToString("F2", inv),
                    ["widthM"] = lin.WidthM.ToString("F2", inv),
                    ["linearity"] = lin.Linearity.ToString("F3", inv),
                    ["dzM"] = dz.ToString("F3", inv),
                    ["classPref"] = classPref
                }
            });
            if (curbKind is not null)
                list[^1].Attributes["kind"] = curbKind;
            if (n >= 14) break;
        }

        if (list.Count >= 2)
            list = MergeClose(list, distMeters: cat == ObjectLibCategory.Curb ? 1.5 : 2.5);

        return list.Count > 0 ? list : new List<ObjectLibDetection>
        {
            new()
            {
                Category = cat, Label = $"{label} demo",
                Contour = [new(0, 0), new(15, 0)],
                ZMin = 100, ZMax = 100.25, Confidence = 0.4, Method = "demo"
            }
        };
    }

    /// <summary>
    /// Rail-v3: preferencja klasy ASPRS Rail, wąski profil, wysoka linearność; bez gauge pairing (→ Track).
    /// </summary>
    private static List<ObjectLibDetection> DetectRails(PointCloudBuffer? cloud)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 40)
        {
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Rail,
                Label = "Rail demo",
                Contour = [new(0, 0), new(20, 0.05)],
                ZMin = 100,
                ZMax = 100.18,
                Confidence = 0.4,
                Method = "demo"
            });
            return list;
        }

        EnsureClassified(cloud);
        var railPts = new List<P3>();
        int step = Math.Max(1, cloud.Count / 8000);
        for (int i = 0; i < cloud.Count; i += step)
        {
            byte cls = cloud.HasClassification ? cloud.Classification[i] : AsprsClassification.Unclassified;
            if (cls == AsprsClassification.Rail)
                railPts.Add(new P3(cloud.X[i], cloud.Y[i], cloud.Z[i]));
        }

        bool usedRailClass = railPts.Count >= 24;
        var source = usedRailClass ? railPts : SamplePoints(cloud, 4500);
        // near-ground band for non-classified fallback
        if (!usedRailClass)
        {
            double zLo = Percentile(source.Select(p => p.Z).OrderBy(z => z).ToList(), 0.1);
            source = source.Where(p => p.Z >= zLo - 0.05 && p.Z <= zLo + 0.45).ToList();
        }

        int minPts = usedRailClass ? 12 : 22;
        // Large cells keep long rail runs intact (4 m tiles split a 40 m synth rail).
        var cells = SpatialCells(source, 12.0)
            .Where(c => c.Count >= minPts)
            .Select(c =>
            {
                var lin = LinearityXy(c);
                double score = lin.Linearity * 2.0 + Math.Min(1.5, lin.LengthM / 20.0) - Math.Min(1.0, lin.WidthM);
                return (c, lin, score);
            })
            .OrderByDescending(t => t.score)
            .Take(24)
            .ToList();
        int n = 0;
        foreach (var (c, lin0, _) in cells)
        {
            var lin = lin0;
            if (lin.LengthM < 2.0 || lin.LengthM > 80) continue;
            if (lin.Linearity < (usedRailClass ? 0.58 : 0.68)) continue;
            if (lin.WidthM > (usedRailClass ? 0.55 : 0.35)) continue;
            double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
            if (dz > 0.55) continue;

            string span = lin.LengthM switch
            {
                < 8 => "segment",
                < 25 => "run",
                _ => "long-run"
            };

            n++;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Rail,
                Label = $"Rail #{n} ({span})",
                Contour = [lin.A, lin.B],
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(
                    0.42 + lin.Linearity * 0.35 + (usedRailClass ? 0.12 : 0) + Math.Min(0.1, lin.LengthM / 40.0),
                    0.4, 0.94),
                Method = $"rail-v3.1 {span} L={lin.LengthM.ToString("F1", inv)}m",
                Attributes =
                {
                    ["lengthM"] = lin.LengthM.ToString("F2", inv),
                    ["widthM"] = lin.WidthM.ToString("F2", inv),
                    ["linearity"] = lin.Linearity.ToString("F3", inv),
                    ["span"] = span,
                    ["classPref"] = usedRailClass ? "Rail" : "near-ground"
                }
            });
            if (n >= 12) break;
        }

        if (list.Count >= 2)
            list = MergeClose(list, distMeters: 3.5);

        if (list.Count == 0)
        {
            // fall back to generic linear edge detector
            return DetectLinearEdges(cloud, "Rail", ObjectLibCategory.Rail, maxLen: 40);
        }

        return list;
    }

    /// <summary>
    /// Tory: ASPRS Rail + pary równoległych linii o rozstawie ~1435 mm (lub wąskotorowy).
    /// </summary>
    public static List<ObjectLibDetection> DetectTracks(PointCloudBuffer? cloud)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 40)
            return DemoTracks();

        _ = RailHydroTlsQa.RailInputGate(cloud, requireSharp: false);
        EnsureClassified(cloud);
        var railPts = new List<P3>();
        int step = Math.Max(1, cloud.Count / 8000);
        for (int i = 0; i < cloud.Count; i += step)
        {
            byte cls = cloud.HasClassification ? cloud.Classification[i] : AsprsClassification.Unclassified;
            bool railClass = cls == AsprsClassification.Rail;
            // fallback: near-ground thin linear candidates later if few rail points
            if (railClass)
                railPts.Add(new P3(cloud.X[i], cloud.Y[i], cloud.Z[i]));
        }

        var source = railPts.Count >= 30 ? railPts : SamplePoints(cloud, 5000)
            .Where(p =>
            {
                // prefer low Z-band relative to local — thin elevated strips near ground
                return true;
            }).ToList();

        // Prefer ASPRS rail; if sparse, still try linearity on samples near median Z
        if (railPts.Count < 30)
        {
            double zMed = Median(source.Select(p => p.Z).OrderBy(z => z).ToList());
            source = source.Where(p => Math.Abs(p.Z - zMed) <= 0.55).ToList();
        }
        else
        {
            source = railPts;
        }

        // Small XY cells so left/right rails (~1.435 m apart) stay separable for gauge pairing.
        var cells = SpatialCells(source, 1.25).Where(c => c.Count >= 12).Take(40).ToList();
        var rails = new List<(MapVertex A, MapVertex B, double ZMin, double ZMax, double DirX, double DirY, double Conf, int Pts)>();
        foreach (var c in cells)
        {
            var lin = LinearityXy(c);
            if (lin.LengthM < 3 || lin.Linearity < 0.6 || lin.WidthM > 0.55) continue;
            double len = Math.Sqrt(lin.DirX * lin.DirX + lin.DirY * lin.DirY);
            if (len < 1e-9) continue;
            rails.Add((lin.A, lin.B, c.Min(p => p.Z), c.Max(p => p.Z), lin.DirX / len, lin.DirY / len,
                Math.Clamp(0.4 + lin.Linearity * 0.4 + (railPts.Count >= 30 ? 0.1 : 0), 0.4, 0.95), c.Count));
        }

        var used = new bool[rails.Count];
        int n = 0;
        for (int i = 0; i < rails.Count; i++)
        {
            if (used[i]) continue;
            var a = rails[i];
            var ca = Mid(a.A, a.B);
            int bestJ = -1;
            double bestGaugeErr = double.MaxValue;
            for (int j = i + 1; j < rails.Count; j++)
            {
                if (used[j]) continue;
                var b = rails[j];
                double parallel = Math.Abs(a.DirX * b.DirX + a.DirY * b.DirY);
                if (parallel < 0.92) continue;
                var cb = Mid(b.A, b.B);
                double dx = cb.X - ca.X, dy = cb.Y - ca.Y;
                // lateral distance (perpendicular to rail dir)
                double lat = Math.Abs(dx * (-a.DirY) + dy * a.DirX);
                double err = Math.Abs(lat - StandardTrackGaugeM);
                // also allow metre-gauge / industrial ~1.0 m
                double errNarrow = Math.Abs(lat - 1.00);
                double errUse = Math.Min(err, errNarrow);
                if (errUse <= TrackGaugeToleranceM && errUse < bestGaugeErr)
                {
                    bestGaugeErr = errUse;
                    bestJ = j;
                }
            }

            if (bestJ < 0) continue;
            used[i] = used[bestJ] = true;
            var mate = rails[bestJ];
            var c1 = Mid(a.A, a.B);
            var c2 = Mid(mate.A, mate.B);
            double gauge = Math.Sqrt((c1.X - c2.X) * (c1.X - c2.X) + (c1.Y - c2.Y) * (c1.Y - c2.Y));
            // centerline
            var clA = new MapVertex((a.A.X + mate.A.X) * 0.5, (a.A.Y + mate.A.Y) * 0.5);
            var clB = new MapVertex((a.B.X + mate.B.X) * 0.5, (a.B.Y + mate.B.Y) * 0.5);
            n++;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            bool isStd = Math.Abs(gauge - StandardTrackGaugeM) <= TrackGaugeToleranceM;
            bool isMetre = Math.Abs(gauge - 1.00) <= TrackGaugeToleranceM;
            string gaugeKind = isStd ? "standard"
                : isMetre ? "metre"
                : gauge < 1.20 ? "narrow"
                : gauge > 1.55 ? "broad"
                : "other";
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Track,
                Label = $"Track #{n} gauge={gauge.ToString("F3", inv)}m ({gaugeKind})",
                Contour = [clA, clB],
                ZMin = Math.Min(a.ZMin, mate.ZMin),
                ZMax = Math.Max(a.ZMax, mate.ZMax),
                Confidence = Math.Clamp((a.Conf + mate.Conf) * 0.5 + (1.0 - bestGaugeErr / TrackGaugeToleranceM) * 0.1, 0.45, 0.96),
                Method = railPts.Count >= 30
                    ? $"gauge-v3.1 ASPRS {gaugeKind}"
                    : $"gauge-v3.1 linear {gaugeKind}",
                Attributes =
                {
                    ["gaugeM"] = gauge.ToString("F3", inv),
                    ["railPoints"] = (a.Pts + mate.Pts).ToString(inv),
                    ["standardGauge"] = isStd.ToString(),
                    ["kind"] = gaugeKind
                }
            });
        }

        // unpaired long rail class → single-rail proposal (still useful)
        if (list.Count == 0)
        {
            foreach (var r in rails.OrderByDescending(x => x.Conf).Take(4))
            {
                n++;
                list.Add(new ObjectLibDetection
                {
                    Category = ObjectLibCategory.Track,
                    Label = $"Track rail #{n}",
                    Contour = [r.A, r.B],
                    ZMin = r.ZMin, ZMax = r.ZMax,
                    Confidence = r.Conf * 0.75,
                    Method = "single-rail candidate",
                    Attributes = { ["gaugeM"] = StandardTrackGaugeM.ToString("F3"), ["pair"] = "false" }
                });
            }
        }

        // v3: chain collinear track centerlines into longer runs
        if (list.Count >= 2)
            list = ChainCollinearTracks(list);

        return list.Count > 0 ? list : DemoTracks();
    }

    private static List<ObjectLibDetection> ChainCollinearTracks(List<ObjectLibDetection> tracks)
    {
        var used = new bool[tracks.Count];
        var chained = new List<ObjectLibDetection>();
        for (int i = 0; i < tracks.Count; i++)
        {
            if (used[i]) continue;
            var group = new List<ObjectLibDetection> { tracks[i] };
            used[i] = true;
            bool grew;
            do
            {
                grew = false;
                var a = group[0].Contour[0];
                var b = group[^1].Contour.Count > 1 ? group[^1].Contour[^1] : group[^1].Contour[0];
                double gdx = b.X - a.X, gdy = b.Y - a.Y;
                double gl = Math.Sqrt(gdx * gdx + gdy * gdy);
                if (gl < 1e-6) break;
                gdx /= gl; gdy /= gl;
                for (int j = 0; j < tracks.Count; j++)
                {
                    if (used[j] || tracks[j].Category != ObjectLibCategory.Track) continue;
                    var c = tracks[j].Contour;
                    if (c.Count < 2) continue;
                    double dx = c[^1].X - c[0].X, dy = c[^1].Y - c[0].Y;
                    double cl = Math.Sqrt(dx * dx + dy * dy);
                    if (cl < 1e-6) continue;
                    dx /= cl; dy /= cl;
                    if (Math.Abs(gdx * dx + gdy * dy) < 0.92) continue;
                    double dEnd = Math.Min(
                        Math.Min(Dist(b, c[0]), Dist(b, c[^1])),
                        Math.Min(Dist(a, c[0]), Dist(a, c[^1])));
                    if (dEnd > 3.5) continue;
                    used[j] = true;
                    group.Add(tracks[j]);
                    grew = true;
                }
            } while (grew);

            if (group.Count == 1)
            {
                chained.Add(group[0]);
                continue;
            }

            var pts = group.SelectMany(g => g.Contour).ToList();
            var lin = LinearityXy(pts.Select(p => new P3(p.X, p.Y, group.Average(g => 0.5 * (g.ZMin + g.ZMax)))).ToList());
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["segments"] = group.Count.ToString(inv),
                ["chained"] = "true"
            };
            // Only propagate gauge attrs that were actually measured — never invent standardGauge=True.
            if (group[0].Attributes.TryGetValue("gaugeM", out var g0) && !string.IsNullOrWhiteSpace(g0))
                attrs["gaugeM"] = g0;
            if (group[0].Attributes.TryGetValue("standardGauge", out var sg) && !string.IsNullOrWhiteSpace(sg))
                attrs["standardGauge"] = sg;
            if (group[0].Attributes.TryGetValue("kind", out var gk) && !string.IsNullOrWhiteSpace(gk))
                attrs["kind"] = gk;
            if (group[0].Attributes.TryGetValue("pair", out var pair) && !string.IsNullOrWhiteSpace(pair))
                attrs["pair"] = pair;
            chained.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Track,
                Label = $"Track chain×{group.Count} L={lin.LengthM.ToString("F1", inv)}m",
                Contour = [lin.A, lin.B],
                ZMin = group.Min(g => g.ZMin),
                ZMax = group.Max(g => g.ZMax),
                Confidence = Math.Clamp(group.Average(g => g.Confidence) + 0.05, 0.45, 0.97),
                Method = "gauge-pair + collinear-chain-v3.1",
                Attributes = attrs
            });
        }
        return chained;
    }

    private static double Dist(MapVertex a, MapVertex b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// Steel-v3.1: score by brightness×elongation so dense façades don't starve MLS steel returns.
    /// </summary>
    public static List<ObjectLibDetection> DetectSteelElements(PointCloudBuffer? cloud)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 50) return DemoSteel();

        var samples = SamplePointsWithIntensity(cloud, 8000);
        // Prefer bright returns (MLS steel) when available.
        var brightPts = samples.Where(s => s.I >= 200).ToList();
        List<P3I> pool;
        if (brightPts.Count >= 40)
            pool = brightPts;
        else
        {
            var midBright = samples.Where(s => s.I >= 160).ToList();
            pool = midBright.Count >= 40 ? midBright : samples;
        }

        var cells = SpatialCells(pool.Select(p => new P3(p.X, p.Y, p.Z)).ToList(), 2.0)
            .Where(c => c.Count >= 10)
            .Select(c =>
            {
                double dx = c.Max(p => p.X) - c.Min(p => p.X);
                double dy = c.Max(p => p.Y) - c.Min(p => p.Y);
                double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
                double major = Math.Max(dx, Math.Max(dy, dz));
                double minor = Math.Min(dx, Math.Min(dy, dz));
                double score = major / Math.Max(0.05, minor) + Math.Min(2.0, major / 8.0);
                return (c, score);
            })
            .OrderByDescending(t => t.score)
            .Take(40)
            .Select(t => t.c)
            .ToList();

        int n = 0;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var c in cells)
        {
            double minX = c.Min(p => p.X), maxX = c.Max(p => p.X);
            double minY = c.Min(p => p.Y), maxY = c.Max(p => p.Y);
            double minZ = c.Min(p => p.Z), maxZ = c.Max(p => p.Z);
            double dx = maxX - minX, dy = maxY - minY, dz = maxZ - minZ;
            double major = Math.Max(dx, Math.Max(dy, dz));
            double mid = Math.Max(Math.Min(dx, dy), Math.Min(Math.Max(dx, dy), dz));
            double minor = Math.Min(dx, Math.Min(dy, dz));
            // steel beam / profile: long + thin cross-section
            if (major < 1.2 || minor > 0.55 || major / Math.Max(0.05, minor) < 4.0) continue;
            if (mid > major * 0.5 && dz < 1.2) continue; // blob-like

            var lin = LinearityXy(c);
            bool vertical = dz >= Math.Max(dx, dy) * 1.15;
            if (!vertical && lin.Linearity < 0.55) continue;
            if (vertical && major < 1.5) continue;

            double meanI = 0;
            int iCount = 0;
            foreach (var s in samples)
            {
                if (s.X < minX - 0.05 || s.X > maxX + 0.05) continue;
                if (s.Y < minY - 0.05 || s.Y > maxY + 0.05) continue;
                if (s.Z < minZ - 0.05 || s.Z > maxZ + 0.05) continue;
                meanI += s.I;
                iCount++;
            }
            if (iCount > 0) meanI /= iCount;
            // MLS steel is typically very bright; pipes/façades at ~200 still slip through at 175.
            bool bright = meanI >= 220;
            bool midBright = meanI >= 180;
            // Horizontal beams need strong MLS brightness; columns accept mid-bright.
            if (!vertical && !bright) continue;
            if (vertical && !midBright) continue;

            n++;
            string kind = vertical ? "column" : "beam";
            var contour = vertical
                ? RectAround(c)
                : (lin.LengthM >= 1
                    ? ExpandSegment(lin.A, lin.B, Math.Max(0.05, minor * 0.5))
                    : RectAround(c));

            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Steel,
                Label = $"Steel {kind} #{n}",
                Contour = contour,
                ZMin = minZ,
                ZMax = maxZ,
                Confidence = Math.Clamp(
                    0.42 + Math.Min(0.32, major / 12.0) + (bright ? 0.14 : 0) + lin.Linearity * 0.18,
                    0.38, 0.95),
                Method = $"steel-v3.1 {kind} L={major.ToString("F1", inv)} I={meanI.ToString("F0", inv)}",
                Attributes =
                {
                    ["kind"] = kind,
                    ["lengthM"] = major.ToString("F2", inv),
                    ["sectionM"] = minor.ToString("F3", inv),
                    ["linearity"] = lin.Linearity.ToString("F3", inv),
                    ["meanIntensity"] = meanI.ToString("F0", inv),
                    ["bright"] = bright.ToString(),
                    ["material"] = "steel"
                }
            });
            if (n >= 12) break;
        }

        if (list.Count >= 2)
            list = MergeClose(list, distMeters: 2.0);

        return list.Count > 0 ? list : DemoSteel();
    }

    /// <summary>
    /// Podesty/podpory estradowe: podniesiony poziomy deck + pobliskie pionowe nogi.
    /// </summary>
    public static List<ObjectLibDetection> DetectSteelPlatforms(PointCloudBuffer? cloud)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 80) return DemoSteelPlatforms();

        var samples = SamplePoints(cloud, 7000);
        if (samples.Count < 40) return DemoSteelPlatforms();

        double zGround = Percentile(samples.Select(p => p.Z).OrderBy(z => z).ToList(), 0.12);
        // candidate deck bands: elevated horizontal slabs 0.4–4.5 m above ground
        var elevated = samples.Where(p => p.Z >= zGround + 0.4 && p.Z <= zGround + 4.5).ToList();
        if (elevated.Count < 25) return DemoSteelPlatforms();

        var deckCells = SpatialCells(elevated, 2.5).Where(c => c.Count >= 20).Take(20);
        var legs = SpatialCells(samples, 1.0)
            .Where(c =>
            {
                double dx = c.Max(p => p.X) - c.Min(p => p.X);
                double dy = c.Max(p => p.Y) - c.Min(p => p.Y);
                double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
                return dz >= 0.6 && dx <= 0.9 && dy <= 0.9;
            }).ToList();

        int n = 0;
        foreach (var c in deckCells)
        {
            var fit = FitPlanePca(c);
            double tilt = Math.Acos(Math.Clamp(Math.Abs(fit.Nz), 0, 1)) * 180.0 / Math.PI;
            if (tilt > 12 || fit.ResidualRms > 0.25) continue; // need flat deck
            double zDeck = c.Average(p => p.Z);
            double elev = zDeck - zGround;
            if (elev < 0.45 || elev > 4.5) continue;

            double minX = c.Min(p => p.X), maxX = c.Max(p => p.X);
            double minY = c.Min(p => p.Y), maxY = c.Max(p => p.Y);
            double area = Math.Max(0.5, (maxX - minX) * (maxY - minY));
            if (area < 1.5 || area > 400) continue;

            int supportLegs = legs.Count(leg =>
            {
                double cx = leg.Average(p => p.X), cy = leg.Average(p => p.Y);
                return cx >= minX - 0.4 && cx <= maxX + 0.4 && cy >= minY - 0.4 && cy <= maxY + 0.4
                       && leg.Max(p => p.Z) >= zDeck - 0.35;
            });

            // stage platforms usually have ≥2 supports; still accept large flat decks
            if (supportLegs < 2 && area < 6) continue;

            var hull = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList());
            double hullArea = PolygonArea(hull);
            if (hullArea < 1.2) continue;

            n++;
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.SteelPlatform,
                Label = $"Platform #{n} +{elev:F1}m legs={supportLegs}",
                Contour = hull.Count >= 3 ? hull : [new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)],
                ZMin = zGround,
                ZMax = zDeck + 0.08,
                Confidence = Math.Clamp(
                    0.42
                    + Math.Min(0.25, supportLegs * 0.06)
                    + Math.Min(0.18, hullArea / 40.0)
                    + (1.0 - Math.Min(1.0, fit.ResidualRms / 0.25)) * 0.1,
                    0.4, 0.94),
                Method = $"platform-v3.1 elev={elev.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)} legs={supportLegs}",
                Attributes =
                {
                    ["elevationM"] = elev.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                    ["legs"] = supportLegs.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["areaM2"] = hullArea.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                    ["deckZ"] = zDeck.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                    ["tiltDeg"] = tilt.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                    ["residualRms"] = fit.ResidualRms.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
                    ["kind"] = "stage-platform"
                }
            });
            if (n >= 12) break;
        }

        if (list.Count >= 2)
            list = MergeClose(list, distMeters: 2.0);

        return list.Count > 0 ? list : DemoSteelPlatforms();
    }

    /// <summary>
    /// Otwory v3.1: profil gęstości wzdłuż ściany — minima = drzwi/okna; kind z pasma Z.
    /// </summary>
    private static List<ObjectLibDetection> DetectOpeningsFromWalls(PointCloudBuffer? cloud)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 80)
            return list;

        var walls = DetectVerticalPlanes(cloud, "Wall", ObjectLibCategory.Wall, 15)
            .Where(w => w.Method is null || !w.Method.Equals("demo", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (walls.Count == 0)
            walls = DetectVerticalPlanes(cloud, "Wall", ObjectLibCategory.Wall, 15);

        var samples = SamplePoints(cloud, 9000);
        int n = 0;

        foreach (var w in walls.Take(12))
        {
            if (w.Contour.Count < 2) continue;
            var lin = LinearityXy(w.Contour.Select(v => new P3(v.X, v.Y, 0.5 * (w.ZMin + w.ZMax))).ToList());
            double wallLen = lin.LengthM;
            double dx = lin.DirX, dy = lin.DirY;
            var origin = lin.A;
            // Thin façade strips: prefer AABB major axis (Linearity on a flat hull can under-estimate).
            if (w.Method.Contains("strip", StringComparison.OrdinalIgnoreCase) || wallLen < 1.5)
            {
                double minX = w.Contour.Min(v => v.X), maxX = w.Contour.Max(v => v.X);
                double minY = w.Contour.Min(v => v.Y), maxY = w.Contour.Max(v => v.Y);
                double spanX = maxX - minX, spanY = maxY - minY;
                if (Math.Max(spanX, spanY) < 1.5) continue;
                if (spanY >= spanX)
                {
                    dx = 0; dy = 1; wallLen = spanY;
                    origin = new MapVertex(0.5 * (minX + maxX), minY);
                }
                else
                {
                    dx = 1; dy = 0; wallLen = spanX;
                    origin = new MapVertex(minX, 0.5 * (minY + maxY));
                }
            }
            else if (wallLen < 1.5) continue;

            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9) continue;
            dx /= len; dy /= len;
            double nx = -dy, ny = dx;

            int bins = Math.Clamp((int)(wallLen / 0.35), 16, 48);
            var dens = new int[bins];
            // door band (near floor) + window band (elevated) — combine for gap, classify later
            double zDoorLo = w.ZMin + 0.15;
            double zDoorHi = w.ZMin + 2.2;
            double zWinLo = w.ZMin + 0.9;
            double zWinHi = Math.Min(w.ZMax - 0.15, w.ZMin + 2.6);
            double zLo = zDoorLo;
            double zHi = Math.Max(zDoorHi, zWinHi);
            if (zHi <= zLo + 0.4) { zLo = w.ZMin; zHi = w.ZMax; }

            var densDoor = new int[bins];
            var densWin = new int[bins];
            // Gap finding uses mid-façade band (avoids sill/header leftovers in partial openings).
            double zGapLo = w.ZMin + 0.85;
            double zGapHi = Math.Min(w.ZMax - 0.25, w.ZMin + 2.15);
            if (zGapHi <= zGapLo + 0.3) { zGapLo = zLo; zGapHi = zHi; }
            double latMax = w.Method.Contains("strip", StringComparison.OrdinalIgnoreCase) ? 0.85 : 0.55;
            foreach (var p in samples)
            {
                double tx = p.X - origin.X, ty = p.Y - origin.Y;
                double along = tx * dx + ty * dy;
                double lat = Math.Abs(tx * nx + ty * ny);
                if (along < -0.3 || along > wallLen + 0.3 || lat > latMax) continue;
                int b = (int)Math.Clamp(along / Math.Max(0.2, wallLen) * bins, 0, bins - 1);
                if (p.Z >= zGapLo && p.Z <= zGapHi) dens[b]++;
                if (p.Z >= zDoorLo && p.Z <= zDoorHi) densDoor[b]++;
                if (p.Z >= zWinLo && p.Z <= zWinHi) densWin[b]++;
            }

            double mean = dens.Average();
            if (mean < 2) continue;
            double thr = mean * 0.42;

            int i = 0;
            while (i < bins)
            {
                if (dens[i] > thr) { i++; continue; }
                int j = i;
                while (j < bins && dens[j] <= thr) j++;
                int widthBins = j - i;
                if (widthBins >= 2 && widthBins <= bins * 0.55)
                {
                    double t0 = (i / (double)bins) * wallLen;
                    double t1 = (j / (double)bins) * wallLen;
                    double gapW = t1 - t0;
                    if (gapW >= 0.6 && gapW <= 3.5)
                    {
                        double mid = 0.5 * (t0 + t1);
                        double cx = origin.X + dx * mid;
                        double cy = origin.Y + dy * mid;
                        double half = gapW * 0.5;
                        n++;
                        double gapMean = dens.Skip(i).Take(widthBins).Average();
                        double doorMean = densDoor.Skip(i).Take(widthBins).Average();
                        double winMean = densWin.Skip(i).Take(widthBins).Average();
                        // door: gap also empty near floor; window: floor band denser than mid
                        // door: low density also in near-floor band; window: floor denser than mid
                        string kind = doorMean <= mean * 0.58 && gapW is >= 0.7 and <= 1.55 ? "door"
                            : doorMean > mean * 0.5 && winMean <= mean * 0.5 && gapW <= 2.2 ? "window"
                            : "opening";
                        double ozLo = kind == "window" ? zWinLo : zDoorLo;
                        double ozHi = kind == "door" ? zDoorHi : zWinHi;
                        double conf = Math.Clamp(
                            0.38 + (1.0 - gapMean / Math.Max(1.0, mean)) * 0.4 + w.Confidence * 0.2,
                            0.3, 0.92);
                        double openingH = Math.Max(0.4, ozHi - ozLo);
                        var inv = System.Globalization.CultureInfo.InvariantCulture;
                        list.Add(new ObjectLibDetection
                        {
                            Category = ObjectLibCategory.Opening,
                            Label = $"{kind} #{n} w={gapW.ToString("F1", inv)}m",
                            Contour =
                            [
                                new(cx - dx * half - nx * 0.15, cy - dy * half - ny * 0.15),
                                new(cx + dx * half - nx * 0.15, cy + dy * half - ny * 0.15),
                                new(cx + dx * half + nx * 0.15, cy + dy * half + ny * 0.15),
                                new(cx - dx * half + nx * 0.15, cy - dy * half + ny * 0.15)
                            ],
                            ZMin = ozLo,
                            ZMax = ozHi,
                            Confidence = conf,
                            Method = $"wall-gap-v3.2 {kind}",
                            Attributes =
                            {
                                ["hostHint"] = w.Id,
                                ["widthM"] = gapW.ToString("F2", inv),
                                ["heightM"] = openingH.ToString("F2", inv),
                                ["densityRatio"] = (gapMean / Math.Max(1.0, mean)).ToString("F2", inv),
                                ["kind"] = kind,
                                ["hostKind"] = w.Attributes.GetValueOrDefault("kind", "wall")
                            }
                        });
                        if (n >= 16) return list;
                    }
                }
                i = Math.Max(j, i + 1);
            }
        }

        if (list.Count == 0)
        {
            foreach (var w in walls.Take(4))
            {
                if (w.Contour.Count < 2) continue;
                var c = Centroid(w.Contour);
                n++;
                list.Add(new ObjectLibDetection
                {
                    Category = ObjectLibCategory.Opening,
                    Label = $"Opening #{n}",
                    Contour =
                    [
                        new(c.X - 0.6, c.Y - 0.1), new(c.X + 0.6, c.Y - 0.1),
                        new(c.X + 0.6, c.Y + 0.1), new(c.X - 0.6, c.Y + 0.1)
                    ],
                    ZMin = w.ZMin + 0.9,
                    ZMax = w.ZMin + 2.1,
                    Confidence = w.Confidence * 0.55,
                    Method = "wall-gap fallback-centroid",
                    Attributes = { ["hostHint"] = w.Id }
                });
            }
        }

        return list;
    }

    /// <summary>
    /// Mass-v3: footprint budynków — preferencja ASPRS Building, ΔH≥1.8 m, area≥12 m², merge.
    /// </summary>
    private static List<ObjectLibDetection> DetectBuildingFootprints(PointCloudBuffer? cloud)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 30)
        {
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Mass,
                Label = "Building demo",
                Contour = [new(0, 0), new(20, 0), new(20, 12), new(0, 12)],
                ZMin = 100,
                ZMax = 110,
                Confidence = 0.45,
                Method = "demo"
            });
            return list;
        }

        EnsureClassified(cloud);
        var buildingCells = GridCluster(cloud, cell: 4.5, minPts: 28, classFilter: AsprsClassification.Building);
        bool usedBuilding = buildingCells.Count > 0;
        List<List<P3>> cells;
        if (usedBuilding)
        {
            cells = buildingCells;
        }
        else
        {
            // height-above-ground fallback: cells with vertical span
            var samples = SamplePoints(cloud, 5000);
            double zGround = Percentile(samples.Select(p => p.Z).OrderBy(z => z).ToList(), 0.12);
            cells = SpatialCells(samples.Where(p => p.Z >= zGround + 0.8).ToList(), 4.5)
                .Where(c => c.Count >= 35)
                .Take(14)
                .ToList();
        }

        int n = 0;
        foreach (var c in cells.Take(14))
        {
            double zMin = c.Min(p => p.Z), zMax = c.Max(p => p.Z);
            double zSpan = zMax - zMin;
            if (zSpan < 1.8) continue;
            var hull = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList());
            double area = PolygonArea(hull);
            if (area < 12.0 || area > 20000) continue;

            // rough footprint aspect — reject ultra-thin facade strips
            double w = hull.Max(v => v.X) - hull.Min(v => v.X);
            double l = hull.Max(v => v.Y) - hull.Min(v => v.Y);
            double major = Math.Max(w, l), minor = Math.Min(w, l);
            if (minor < 2.0 && major / Math.Max(0.1, minor) > 8) continue;

            // Rough storey count assuming ~3.0 m floor-to-floor (BIM mass metadata).
            int storeys = Math.Max(1, (int)Math.Round(zSpan / 3.0));
            string sizeBand = area switch
            {
                < 40 => "small",
                < 250 => "medium",
                < 1500 => "large",
                _ => "campus"
            };

            n++;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Mass,
                Label = $"Building #{n} ~{storeys}F",
                Contour = hull,
                ZMin = zMin,
                ZMax = zMax,
                Confidence = Math.Clamp(
                    0.42
                    + (usedBuilding ? 0.15 : 0)
                    + Math.Min(0.25, zSpan / 12.0)
                    + Math.Min(0.12, area / 400.0),
                    0.4, 0.94),
                Method = $"mass-v3.1 H={zSpan.ToString("F1", inv)} A={area.ToString("F0", inv)} {sizeBand}",
                Attributes =
                {
                    ["heightM"] = zSpan.ToString("F2", inv),
                    ["areaM2"] = area.ToString("F1", inv),
                    ["pointCount"] = c.Count.ToString(inv),
                    ["storeys"] = storeys.ToString(inv),
                    ["size"] = sizeBand,
                    ["classPref"] = usedBuilding ? "Building" : "height-above-ground"
                }
            });
            if (n >= 10) break;
        }

        if (list.Count >= 2)
            list = MergeClose(list, distMeters: 3.0);

        if (list.Count == 0)
        {
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Mass,
                Label = "Building demo",
                Contour = [new(0, 0), new(20, 0), new(20, 12), new(0, 12)],
                ZMin = 100,
                ZMax = 110,
                Confidence = 0.45,
                Method = "demo"
            });
        }

        return list;
    }

    /// <summary>
    /// Klasy ASPRS v3: clustering + filtry rozmiaru (pojazd: box 1.5–7 m / H≤2.8; roślinność: H≥0.4).
    /// </summary>
    private static List<ObjectLibDetection> DetectByClass(
        PointCloudBuffer? cloud, byte cls, string label, ObjectLibCategory cat, byte? fallbackClass = null)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null) return list;
        EnsureClassified(cloud);
        var pts = new List<(double X, double Y, double Z)>();
        int step = Math.Max(1, cloud.Count / 6000);
        for (int i = 0; i < cloud.Count; i += step)
        {
            byte c = cloud.Classification[i];
            if (c == cls || (fallbackClass is byte fb && c == fb) ||
                (cls == AsprsClassification.MediumVegetation &&
                 (c == AsprsClassification.LowVegetation || c == AsprsClassification.HighVegetation)))
                pts.Add((cloud.X[i], cloud.Y[i], cloud.Z[i]));
        }

        if (pts.Count < 15)
        {
            list.Add(new ObjectLibDetection
            {
                Category = cat, Label = $"{label} demo",
                Contour = [new(5, 5), new(8, 5), new(8, 8), new(5, 8)],
                ZMin = 100, ZMax = 103, Confidence = 0.35, Method = "demo"
            });
            return list;
        }

        // Vehicles need larger cells so a ~4–5 m car isn't split across tiles.
        double cell = cat == ObjectLibCategory.Vehicle ? 4.0 : 4.0;
        int minPts = cat == ObjectLibCategory.Vehicle ? 12 : 12;
        int n = 0;
        // densest cells first (GroupBy order is otherwise undefined)
        foreach (var group in pts
            .GroupBy(p => ((int)Math.Floor(p.X / cell), (int)Math.Floor(p.Y / cell)))
            .OrderByDescending(g => g.Count())
            .Take(24))
        {
            var g = group.ToList();
            if (g.Count < minPts) continue;
            double minX = g.Min(p => p.X), maxX = g.Max(p => p.X);
            double minY = g.Min(p => p.Y), maxY = g.Max(p => p.Y);
            double zMin = g.Min(p => p.Z), zMax = g.Max(p => p.Z);
            double w = maxX - minX, l = maxY - minY, h = zMax - zMin;
            double major = Math.Max(w, l), minor = Math.Min(w, l);

            if (cat == ObjectLibCategory.Vehicle)
            {
                // car/van-ish footprint; reject tiny noise and building slabs
                if (major < 1.4 || major > 7.5 || minor < 0.8 || minor > 3.2) continue;
                if (h < 0.6 || h > 2.9) continue;
                if (major / Math.Max(0.1, minor) > 5.5) continue; // wall strip
            }
            else if (cat == ObjectLibCategory.Vegetation)
            {
                if (h < 0.35 || major < 0.6) continue;
                if (major > 40) continue;
            }

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string kind;
            string method;
            double conf;
            if (cat == ObjectLibCategory.Vehicle)
            {
                // Length×height heuristic: passenger car vs van/truck-ish
                kind = major >= 5.0 || h >= 2.2 ? "van" : "car";
                method = $"vehicle-v3.1 {kind} {major.ToString("F1", inv)}×{minor.ToString("F1", inv)}×{h.ToString("F1", inv)}";
                conf = Math.Clamp(0.42 + Math.Min(0.25, g.Count / 60.0) + Math.Min(0.2, h / 2.5), 0.4, 0.92);
            }
            else
            {
                kind = h < 1.5 ? "shrub" : h < 4.0 ? "tree" : "canopy";
                method = $"veg-v3.1 {kind} H={h.ToString("F1", inv)}";
                conf = Math.Clamp(0.32 + Math.Min(0.35, g.Count / 80.0) + Math.Min(0.2, h / 8.0), 0.3, 0.90);
            }

            n++;
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n} ({kind})",
                Contour = ConvexHull(g.Select(p => new MapVertex(p.X, p.Y)).ToList()),
                ZMin = zMin,
                ZMax = zMax,
                Confidence = conf,
                Method = method,
                Attributes =
                {
                    ["pointCount"] = g.Count.ToString(inv),
                    ["lengthM"] = major.ToString("F2", inv),
                    ["widthM"] = minor.ToString("F2", inv),
                    ["heightM"] = h.ToString("F2", inv),
                    ["kind"] = kind
                }
            });
            if (n >= 12) break;
        }

        if (list.Count >= 2 && cat == ObjectLibCategory.Vehicle)
            list = MergeClose(list, distMeters: 2.0);

        return list.Count > 0 ? list : list;
    }

    /// <summary>
    /// Ramp-v3: chmura — komórki z nachyleniem 3–18% wzdłuż osi PCA; TIN — trójkąty w paśmie spadku.
    /// </summary>
    private static List<ObjectLibDetection> DetectRamps(PointCloudBuffer? cloud, SurfaceModel? surface)
    {
        var list = new List<ObjectLibDetection>();

        if (cloud is not null && cloud.Count >= 40)
        {
            // Prefer Ground/Road cells so dense Building samples don't starve ramp patches.
            var cells = GridCluster(cloud, cell: 2.8, minPts: 18, classFilter: AsprsClassification.Ground);
            if (cells.Count < 2)
                cells = GridCluster(cloud, cell: 2.8, minPts: 18, classFilter: AsprsClassification.RoadSurface);
            if (cells.Count < 2)
                cells = GridCluster(cloud, cell: 2.8, minPts: 22, classFilter: null);
            int n = 0;
            foreach (var c in cells.Take(28))
            {
                var fit = FitPlanePca(c);
                double tiltFromHoriz = Math.Acos(Math.Clamp(Math.Abs(fit.Nz), 0, 1)) * 180.0 / Math.PI;
                // 3%≈1.7°, 18%≈10.2° — keep a bit wider for noisy clouds
                if (tiltFromHoriz < 1.5 || tiltFromHoriz > 14) continue;
                if (fit.ResidualRms > 0.18) continue;

                var lin = LinearityXy(c);
                if (lin.LengthM < 2.5 || lin.WidthM > 6.0) continue;
                if (lin.Linearity < 0.45) continue;

                double grade = Math.Tan(tiltFromHoriz * Math.PI / 180.0);
                if (grade < 0.03 || grade > 0.20) continue;

                var hull = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList());
                double area = PolygonArea(hull);
                if (area < 3.0 || area > 400) continue;

                // Accessibility band (approx. ADA 1:12 ≈ 8.33% as upper "accessible")
                string access = grade switch
                {
                    <= 0.050 => "gentle",
                    <= 0.083 => "accessible",
                    <= 0.125 => "steep",
                    _ => "very-steep"
                };

                n++;
                list.Add(new ObjectLibDetection
                {
                    Category = ObjectLibCategory.Ramp,
                    Label = $"Ramp #{n} {grade * 100:F0}% ({access})",
                    Contour = hull,
                    ZMin = c.Min(p => p.Z),
                    ZMax = c.Max(p => p.Z),
                    Confidence = Math.Clamp(
                        0.42 + lin.Linearity * 0.25 + Math.Min(0.2, lin.LengthM / 20.0),
                        0.4, 0.92),
                    Method = $"ramp-v3.1 grade={grade * 100:F0}% {access}",
                    Attributes =
                    {
                        ["gradePct"] = (grade * 100).ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                        ["tiltDeg"] = tiltFromHoriz.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                        ["lengthM"] = lin.LengthM.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                        ["widthM"] = lin.WidthM.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                        ["residualRms"] = fit.ResidualRms.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
                        ["access"] = access
                    }
                });
                if (n >= 10) break;
            }
        }

        if (list.Count == 0 && surface is not null && surface.Triangles.Count > 0)
        {
            int n = 0;
            foreach (var t in surface.Triangles.Take(400))
            {
                if (t.A < 0 || t.B < 0 || t.C < 0) continue;
                if (t.A >= surface.Vertices.Count || t.B >= surface.Vertices.Count || t.C >= surface.Vertices.Count) continue;
                var va = surface.Vertices[t.A];
                var vb = surface.Vertices[t.B];
                var vc = surface.Vertices[t.C];
                double minZ = Math.Min(va.Z, Math.Min(vb.Z, vc.Z));
                double maxZ = Math.Max(va.Z, Math.Max(vb.Z, vc.Z));
                double span = Math.Max(
                    Math.Sqrt((va.X - vb.X) * (va.X - vb.X) + (va.Y - vb.Y) * (va.Y - vb.Y)),
                    Math.Max(
                        Math.Sqrt((vb.X - vc.X) * (vb.X - vc.X) + (vb.Y - vc.Y) * (vb.Y - vc.Y)),
                        Math.Sqrt((vc.X - va.X) * (vc.X - va.X) + (vc.Y - va.Y) * (vc.Y - va.Y))));
                if (span < 1.2) continue;
                double grade = (maxZ - minZ) / span;
                if (grade < 0.03 || grade > 0.18) continue;
                string access = grade switch
                {
                    <= 0.050 => "gentle",
                    <= 0.083 => "accessible",
                    <= 0.125 => "steep",
                    _ => "very-steep"
                };
                n++;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                list.Add(new ObjectLibDetection
                {
                    Category = ObjectLibCategory.Ramp,
                    Label = $"Ramp TIN #{n} {(grade * 100).ToString("F0", inv)}% ({access})",
                    Contour = [new(va.X, va.Y), new(vb.X, vb.Y), new(vc.X, vc.Y)],
                    ZMin = minZ,
                    ZMax = maxZ,
                    Confidence = Math.Clamp(0.42 + Math.Min(0.25, span / 12.0), 0.4, 0.75),
                    Method = $"ramp-tin-v3.1 {access}",
                    Attributes =
                    {
                        ["gradePct"] = (grade * 100).ToString("F1", inv),
                        ["spanM"] = span.ToString("F2", inv),
                        ["access"] = access
                    }
                });
                if (n >= 8) break;
            }
        }

        if (list.Count == 0)
        {
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Ramp,
                Label = "Ramp demo",
                Contour = [new(0, 0), new(10, 0), new(10, 3), new(0, 3)],
                ZMin = 100,
                ZMax = 101.2,
                Confidence = 0.4,
                Method = "demo"
            });
        }

        return list;
    }

    /// <summary>
    /// Space-v3: poziome płaty (podłoga) z wolną wysokością ≥2 m w chmurze nad konturem.
    /// </summary>
    private static List<ObjectLibDetection> DetectSpaces(PointCloudBuffer? cloud)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 60)
        {
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Space,
                Label = "Space demo",
                Contour = [new(0, 0), new(6, 0), new(6, 4), new(0, 4)],
                ZMin = 100,
                ZMax = 102.7,
                Confidence = 0.4,
                Method = "demo"
            });
            return list;
        }

        var floors = DetectHorizontalPlanes(cloud, "Floor", ObjectLibCategory.Floor, zBand: 0.35, preferLow: true)
            .Where(d => d.Method is not null && !d.Method.Equals("demo", StringComparison.OrdinalIgnoreCase))
            .Take(10)
            .ToList();
        if (floors.Count == 0)
            floors = DetectHorizontalPlanes(cloud, "Floor", ObjectLibCategory.Floor, zBand: 0.5, preferLow: true).Take(6).ToList();

        var samples = SamplePoints(cloud, 5000);
        int n = 0;
        foreach (var floor in floors)
        {
            if (floor.Contour.Count < 3) continue;
            double area = PolygonArea(floor.Contour);
            if (area < 4.0) continue;

            double cx = floor.Contour.Average(v => v.X);
            double cy = floor.Contour.Average(v => v.Y);
            // Prefer points over the floor polygon AABB (more stable than radius from area).
            double minX = floor.Contour.Min(v => v.X), maxX = floor.Contour.Max(v => v.X);
            double minY = floor.Contour.Min(v => v.Y), maxY = floor.Contour.Max(v => v.Y);
            double pad = 0.35;
            var above = samples.Where(p =>
                    p.X >= minX - pad && p.X <= maxX + pad
                    && p.Y >= minY - pad && p.Y <= maxY + pad
                    && p.Z > floor.ZMax + 0.4)
                .ToList();
            if (above.Count < 8) continue;
            // P90 clear height resists sparse high outliers better than Max.
            var zs = above.Select(p => p.Z).OrderBy(z => z).ToList();
            double ceilingZ = Percentile(zs, 0.90);
            double clearH = ceilingZ - floor.ZMax;
            if (clearH < 2.0 || clearH > 12) continue;

            string kind = clearH switch
            {
                < 2.55 => "low-clearance",
                <= 3.20 => "room",
                <= 5.50 => "tall-room",
                _ => "hall"
            };

            n++;
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Space,
                Label = $"Space #{n} H={clearH:F1} ({kind})",
                Contour = floor.Contour,
                ZMin = floor.ZMin,
                ZMax = floor.ZMax + clearH,
                Confidence = Math.Clamp(0.42 + Math.Min(0.25, area / 60.0) + Math.Min(0.15, clearH / 8.0), 0.4, 0.90),
                Method = $"space-v3.1 clearH={clearH:F1} kind={kind}",
                Attributes =
                {
                    ["clearHeightM"] = clearH.ToString("F2"),
                    ["floorAreaM2"] = area.ToString("F1"),
                    ["pointCountAbove"] = above.Count.ToString(),
                    ["kind"] = kind,
                    ["ceilingZ"] = ceilingZ.ToString("F2")
                }
            });
            if (n >= 8) break;
        }

        return list.Count > 0 ? list : new List<ObjectLibDetection>
        {
            new ObjectLibDetection
            {
                Category = ObjectLibCategory.Space,
                Label = "Space demo",
                Contour = [new(0, 0), new(6, 0), new(6, 4), new(0, 4)],
                ZMin = 100,
                ZMax = 102.7,
                Confidence = 0.4,
                Method = "demo"
            }
        };
    }

    private static List<ObjectLibDetection> DemoPlanes(string label, ObjectLibCategory cat, bool vertical) =>
    [
        new ObjectLibDetection
        {
            Category = cat,
            Label = $"{label} demo",
            Contour = vertical
                ? [new(0, 0), new(12, 0), new(12, 0.3), new(0, 0.3)]
                : [new(0, 0), new(12, 0), new(12, 8), new(0, 8)],
            ZMin = 100,
            ZMax = vertical ? 103.5 : 100.2,
            Confidence = 0.4,
            Method = "demo"
        }
    ];

    private static List<ObjectLibDetection> DemoPipes(string label, ObjectLibCategory cat) =>
    [
        new ObjectLibDetection
        {
            Category = cat, Label = $"{label} demo",
            Contour = [new(0, 1), new(15, 1.5)],
            ZMin = 100.5, ZMax = 100.7, Confidence = 0.4, Method = "demo",
            Attributes = { ["radiusM"] = "0.15", ["lengthM"] = "15" }
        }
    ];

    private static List<ObjectLibDetection> DemoColumns() =>
    [
        new ObjectLibDetection
        {
            Category = ObjectLibCategory.Column, Label = "Column demo",
            Contour = [new(2, 2), new(2.4, 2), new(2.4, 2.4), new(2, 2.4)],
            ZMin = 100, ZMax = 103.2, Confidence = 0.4, Method = "demo"
        }
    ];

    private static List<ObjectLibDetection> DemoTracks() =>
    [
        new ObjectLibDetection
        {
            Category = ObjectLibCategory.Track,
            Label = $"Track demo gauge={StandardTrackGaugeM:F3}m (standard)",
            Contour = [new(0, 0), new(40, 0)],
            ZMin = 100.0, ZMax = 100.18, Confidence = 0.42, Method = "demo",
            Attributes =
            {
                ["gaugeM"] = StandardTrackGaugeM.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
                ["standardGauge"] = "True",
                ["kind"] = "standard"
            }
        }
    ];

    private static List<ObjectLibDetection> DemoSteel() =>
    [
        new ObjectLibDetection
        {
            Category = ObjectLibCategory.Steel, Label = "Steel beam demo",
            Contour = [new(0, 0), new(8, 0), new(8, 0.2), new(0, 0.2)],
            ZMin = 102, ZMax = 102.4, Confidence = 0.4, Method = "demo",
            Attributes = { ["kind"] = "beam", ["material"] = "steel", ["lengthM"] = "8" }
        }
    ];

    private static List<ObjectLibDetection> DemoSteelPlatforms() =>
    [
        new ObjectLibDetection
        {
            Category = ObjectLibCategory.SteelPlatform, Label = "Platform demo +1.2m legs=4",
            Contour = [new(0, 0), new(6, 0), new(6, 4), new(0, 4)],
            ZMin = 100, ZMax = 101.28, Confidence = 0.42, Method = "demo",
            Attributes = { ["elevationM"] = "1.20", ["legs"] = "4", ["kind"] = "stage-platform", ["areaM2"] = "24" }
        }
    ];

    private static void AddEdge(List<(MapVertex A, MapVertex B, double Dz, double Len)> edges, TinVertex a, TinVertex b)
    {
        double len = Math.Sqrt((a.X - b.X)*(a.X - b.X)+(a.Y - b.Y)*(a.Y - b.Y));
        if (len < 0.2) return;
        edges.Add((new MapVertex(a.X, a.Y), new MapVertex(b.X, b.Y), Math.Abs(a.Z - b.Z), len));
    }

    private static double LookupZ(SurfaceModel surface, MapVertex p)
    {
        TinVertex? best = null;
        double bestD = double.MaxValue;
        foreach (var v in surface.Vertices)
        {
            double d = Math.Sqrt((v.X - p.X)*(v.X - p.X)+(v.Y - p.Y)*(v.Y - p.Y));
            if (d < bestD) { bestD = d; best = v; }
        }
        return best?.Z ?? 0;
    }

    private readonly record struct P3(double X, double Y, double Z);
    private readonly record struct P3I(double X, double Y, double Z, float I);
    private readonly record struct PlaneFit(double Nx, double Ny, double Nz, double ResidualRms);
    private readonly record struct LineFit(MapVertex A, MapVertex B, double DirX, double DirY, double LengthM, double WidthM, double Linearity);
    private readonly record struct CylinderFit(MapVertex A, MapVertex B, double LengthM, double RadiusM, double RadialRms);

    /// <summary>PCA axis + median radial distance (cylinder-lite v3).</summary>
    private static CylinderFit FitCylinderAxis(List<P3> pts)
    {
        if (pts.Count < 8)
            return new CylinderFit(new(0, 0), new(1, 0), 0, 0, 999);

        var lin = LinearityXy(pts);
        // Prefer 3D elongation: if vertical tube, rebuild axis from Z
        double dx = pts.Max(p => p.X) - pts.Min(p => p.X);
        double dy = pts.Max(p => p.Y) - pts.Min(p => p.Y);
        double dz = pts.Max(p => p.Z) - pts.Min(p => p.Z);
        MapVertex a = lin.A, b = lin.B;
        double length = lin.LengthM;
        double ax = lin.DirX, ay = lin.DirY, az = 0;
        if (dz >= Math.Max(dx, dy) * 1.15)
        {
            double cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y);
            a = new MapVertex(cx, cy);
            b = new MapVertex(cx, cy);
            length = dz;
            ax = 0; ay = 0; az = 1;
        }
        else
        {
            double alen = Math.Sqrt(ax * ax + ay * ay);
            if (alen > 1e-9) { ax /= alen; ay /= alen; }
            az = 0;
        }

        var radii = new List<double>(pts.Count);
        double cx0 = pts.Average(p => p.X), cy0 = pts.Average(p => p.Y), cz0 = pts.Average(p => p.Z);
        foreach (var p in pts)
        {
            double vx = p.X - cx0, vy = p.Y - cy0, vz = p.Z - cz0;
            // component perpendicular to axis
            double t = vx * ax + vy * ay + vz * az;
            double px = vx - t * ax, py = vy - t * ay, pz = vz - t * az;
            radii.Add(Math.Sqrt(px * px + py * py + pz * pz));
        }
        radii.Sort();
        double radius = Median(radii);
        double rss = 0;
        foreach (double r in radii)
        {
            double d = r - radius;
            rss += d * d;
        }
        double rms = Math.Sqrt(rss / Math.Max(1, radii.Count));
        return new CylinderFit(a, b, length, Math.Max(0.02, radius), rms);
    }

    private static List<List<P3>> GridCluster(PointCloudBuffer cloud, double cell, int minPts, byte? classFilter)
    {
        // Class-filtered paths oversample matching points so dense "other" classes
        // (Mass/Building blobs) don't starve minority patches via a global step.
        if (classFilter is byte cf && cloud.HasClassification)
        {
            var pts = new List<P3>(Math.Min(12000, cloud.Count));
            int step = 1;
            int matched = 0;
            // First pass count
            for (int i = 0; i < cloud.Count; i++)
                if (cloud.Classification[i] == cf) matched++;
            if (matched > 12000) step = Math.Max(1, matched / 12000);
            int seen = 0;
            for (int i = 0; i < cloud.Count; i++)
            {
                if (cloud.Classification[i] != cf) continue;
                if ((seen++ % step) != 0) continue;
                pts.Add(new P3(cloud.X[i], cloud.Y[i], cloud.Z[i]));
            }
            return SpatialCells(pts, cell).Where(v => v.Count >= minPts).OrderByDescending(v => v.Count).ToList();
        }

        var map = new Dictionary<(int, int), List<P3>>();
        int allStep = Math.Max(1, cloud.Count / 8000);
        for (int i = 0; i < cloud.Count; i += allStep)
        {
            var key = ((int)Math.Floor(cloud.X[i] / cell), (int)Math.Floor(cloud.Y[i] / cell));
            if (!map.TryGetValue(key, out var list))
                map[key] = list = new List<P3>();
            list.Add(new P3(cloud.X[i], cloud.Y[i], cloud.Z[i]));
        }
        return map.Values.Where(v => v.Count >= minPts).OrderByDescending(v => v.Count).ToList();
    }

    private static List<P3> SamplePoints(PointCloudBuffer cloud, int max)
    {
        var list = new List<P3>(Math.Min(max, cloud.Count));
        int step = Math.Max(1, cloud.Count / max);
        for (int i = 0; i < cloud.Count; i += step)
            list.Add(new P3(cloud.X[i], cloud.Y[i], cloud.Z[i]));
        return list;
    }

    private static List<List<P3>> SpatialCells(List<P3> pts, double cell)
    {
        return pts.GroupBy(p => ((int)Math.Floor(p.X / cell), (int)Math.Floor(p.Y / cell)))
            .Select(g => g.ToList())
            .OrderByDescending(g => g.Count)
            .ToList();
    }

    private static List<List<P3>> SpatialCells(List<(double X, double Y, double Z)> pts, double cell) =>
        SpatialCells(pts.Select(p => new P3(p.X, p.Y, p.Z)).ToList(), cell);

    /// <summary>PCA plane: covariance → power-iter smallest eigenvector as normal + RMS residual.</summary>
    private static PlaneFit FitPlanePca(List<P3> pts)
    {
        if (pts.Count < 3) return new PlaneFit(0, 0, 1, 999);
        double cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y), cz = pts.Average(p => p.Z);
        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (var p in pts)
        {
            double dx = p.X - cx, dy = p.Y - cy, dz = p.Z - cz;
            xx += dx * dx; xy += dx * dy; xz += dx * dz;
            yy += dy * dy; yz += dy * dz; zz += dz * dz;
        }
        double inv = 1.0 / pts.Count;
        xx *= inv; xy *= inv; xz *= inv; yy *= inv; yz *= inv; zz *= inv;

        // power iteration on cov for dominant, then deflate-ish pick smallest via cross of two top dirs
        // Start with seed; iterate Cov*v for largest eigenvector, then Cov^{-1}-like via residual subspace.
        double ax = 1, ay = 0.2, az = 0.1;
        for (int i = 0; i < 12; i++)
        {
            double bx = xx * ax + xy * ay + xz * az;
            double by = xy * ax + yy * ay + yz * az;
            double bz = xz * ax + yz * ay + zz * az;
            double ln = Math.Sqrt(bx * bx + by * by + bz * bz);
            if (ln < 1e-12) break;
            ax = bx / ln; ay = by / ln; az = bz / ln;
        }
        // second direction orthogonal-ish
        double bx0 = ay, by0 = -ax, bz0 = 0;
        if (Math.Abs(bx0) + Math.Abs(by0) < 1e-9) { bx0 = 0; by0 = az; bz0 = -ay; }
        double bLen = Math.Sqrt(bx0 * bx0 + by0 * by0 + bz0 * bz0);
        bx0 /= bLen; by0 /= bLen; bz0 /= bLen;
        for (int i = 0; i < 10; i++)
        {
            double cxv = xx * bx0 + xy * by0 + xz * bz0;
            double cyv = xy * bx0 + yy * by0 + yz * bz0;
            double czv = xz * bx0 + yz * by0 + zz * bz0;
            // remove component along first
            double dot = cxv * ax + cyv * ay + czv * az;
            cxv -= dot * ax; cyv -= dot * ay; czv -= dot * az;
            double ln = Math.Sqrt(cxv * cxv + cyv * cyv + czv * czv);
            if (ln < 1e-12) break;
            bx0 = cxv / ln; by0 = cyv / ln; bz0 = czv / ln;
        }
        // normal = a × b (smallest variance axis)
        double nx = ay * bz0 - az * by0;
        double ny = az * bx0 - ax * bz0;
        double nz = ax * by0 - ay * bx0;
        double nLen = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (nLen < 1e-9)
        {
            // fallback triangle cross
            var p0 = pts[0]; var p1 = pts[pts.Count / 2]; var p2 = pts[^1];
            nx = (p1.Y - p0.Y) * (p2.Z - p0.Z) - (p1.Z - p0.Z) * (p2.Y - p0.Y);
            ny = (p1.Z - p0.Z) * (p2.X - p0.X) - (p1.X - p0.X) * (p2.Z - p0.Z);
            nz = (p1.X - p0.X) * (p2.Y - p0.Y) - (p1.Y - p0.Y) * (p2.X - p0.X);
            nLen = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nLen < 1e-9) return new PlaneFit(0, 0, 1, 999);
        }
        nx /= nLen; ny /= nLen; nz /= nLen;
        double d = -(nx * cx + ny * cy + nz * cz);
        double rss = 0;
        foreach (var p in pts)
        {
            double r = nx * p.X + ny * p.Y + nz * p.Z + d;
            rss += r * r;
        }
        return new PlaneFit(nx, ny, nz, Math.Sqrt(rss / pts.Count));
    }

    private static LineFit LinearityXy(List<P3> pts)
    {
        if (pts.Count < 2)
            return new LineFit(new(0, 0), new(1, 0), 1, 0, 0, 0, 0);
        double cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y);
        double xx = 0, xy = 0, yy = 0;
        foreach (var p in pts)
        {
            double dx = p.X - cx, dy = p.Y - cy;
            xx += dx * dx; xy += dx * dy; yy += dy * dy;
        }
        // dominant 2D eigenvector
        double trace = xx + yy;
        double det = xx * yy - xy * xy;
        double disc = Math.Max(0, trace * trace * 0.25 - det);
        double l1 = trace * 0.5 + Math.Sqrt(disc);
        double l2 = trace * 0.5 - Math.Sqrt(disc);
        double dxv = l1 - yy, dyv = xy;
        if (Math.Abs(dxv) + Math.Abs(dyv) < 1e-12) { dxv = xy; dyv = l1 - xx; }
        double vLen = Math.Sqrt(dxv * dxv + dyv * dyv);
        if (vLen < 1e-12) { dxv = 1; dyv = 0; vLen = 1; }
        dxv /= vLen; dyv /= vLen;
        double minT = double.MaxValue, maxT = double.MinValue;
        double maxW = 0;
        foreach (var p in pts)
        {
            double t = (p.X - cx) * dxv + (p.Y - cy) * dyv;
            double w = Math.Abs(-(p.X - cx) * dyv + (p.Y - cy) * dxv);
            if (t < minT) minT = t;
            if (t > maxT) maxT = t;
            if (w > maxW) maxW = w;
        }
        double length = Math.Max(0, maxT - minT);
        double linearity = (l1 + l2) > 1e-9 ? Math.Clamp((l1 - l2) / (l1 + l2), 0, 1) : 0;
        return new LineFit(
            new MapVertex(cx + dxv * minT, cy + dyv * minT),
            new MapVertex(cx + dxv * maxT, cy + dyv * maxT),
            dxv, dyv, length, maxW * 2, linearity);
    }

    private static List<P3I> SamplePointsWithIntensity(PointCloudBuffer cloud, int max)
    {
        var list = new List<P3I>(Math.Min(max, cloud.Count));
        int step = Math.Max(1, cloud.Count / max);
        for (int i = 0; i < cloud.Count; i += step)
        {
            float inten = cloud.HasIntensity ? cloud.Intensity[i] : 0f;
            list.Add(new P3I(cloud.X[i], cloud.Y[i], cloud.Z[i], inten));
        }
        return list;
    }

    private static MapVertex Mid(MapVertex a, MapVertex b) => new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);

    private static List<MapVertex> ExpandSegment(MapVertex a, MapVertex b, double halfW)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-9) return [a, new(a.X + 1, a.Y), new(a.X + 1, a.Y + halfW * 2), new(a.X, a.Y + halfW * 2)];
        double nx = -dy / len * halfW, ny = dx / len * halfW;
        return [new(a.X + nx, a.Y + ny), new(b.X + nx, b.Y + ny), new(b.X - nx, b.Y - ny), new(a.X - nx, a.Y - ny)];
    }

    private static double Median(List<double> sorted)
    {
        if (sorted.Count == 0) return 0;
        int m = sorted.Count / 2;
        return sorted.Count % 2 == 0 ? 0.5 * (sorted[m - 1] + sorted[m]) : sorted[m];
    }

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        double idx = Math.Clamp(p, 0, 1) * (sorted.Count - 1);
        int i = (int)idx;
        double f = idx - i;
        if (i + 1 >= sorted.Count) return sorted[^1];
        return sorted[i] * (1 - f) + sorted[i + 1] * f;
    }

    private static List<MapVertex> RectAround(List<P3> c)
    {
        double minX = c.Min(p => p.X), maxX = c.Max(p => p.X);
        double minY = c.Min(p => p.Y), maxY = c.Max(p => p.Y);
        return [new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)];
    }

    public static MapVertex Centroid(IReadOnlyList<MapVertex> pts)
    {
        if (pts.Count == 0) return new MapVertex(0, 0);
        return new MapVertex(pts.Average(p => p.X), pts.Average(p => p.Y));
    }

    public static List<MapVertex> ConvexHull(List<MapVertex> pts)
    {
        if (pts.Count <= 3) return pts.DistinctBy(p => (Math.Round(p.X, 3), Math.Round(p.Y, 3))).ToList();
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
        return lower;
    }

    private static double Cross(MapVertex o, MapVertex a, MapVertex b) =>
        (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    public static double PolygonArea(IReadOnlyList<MapVertex> ring)
    {
        if (ring.Count < 3) return 0;
        double sum = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) * 0.5;
    }
}
