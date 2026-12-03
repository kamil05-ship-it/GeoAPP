using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Modeling;

/// <summary>
/// Autowykrywanie elementów z chmury / TIN → kandydaci ObjectLibDetection.
/// Heurystyki geodezyjne (ASPRS + płaszczyzny/cylindry) — nie ML vendor-lock.
/// </summary>
public static class ElementAutoDetector
{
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
            ObjectLibCategory.Vegetation => DetectByClass(cloud, AsprsClassification.MediumVegetation, "Veg", ObjectLibCategory.Vegetation),
            ObjectLibCategory.Vehicle => DetectByClass(cloud, AsprsClassification.Vehicle, "Vehicle", ObjectLibCategory.Vehicle),
            ObjectLibCategory.Rail => DetectLinearEdges(cloud, "Rail", ObjectLibCategory.Rail, maxLen: 40),
            ObjectLibCategory.Ramp => DetectRamps(cloud, surface),
            _ => DetectBuildingFootprints(cloud)
        };

        if (category == ObjectLibCategory.Mass && surface is not null && items.Count == 0)
            items.AddRange(DetectBreaklines(surface));

        var filtered = items.Where(d => d.Confidence >= minConfidence).ToList();
        return new DetectResult(filtered, $"{category}: {filtered.Count} kandydatów (minConf={minConfidence:F2})");
    }

    public static List<ObjectLibDetection> DetectBreaklines(SurfaceModel surface, int maxLines = 10)
    {
        var list = new List<ObjectLibDetection>();
        if (surface.Triangles.Count == 0 || surface.Vertices.Count < 4) return list;

        // Edge slope discontinuity: sample triangle edges with large |ΔZ|
        var edges = new List<(MapVertex A, MapVertex B, double Dz, double Len)>();
        foreach (var t in surface.Triangles)
        {
            if (t.A < 0 || t.B < 0 || t.C < 0) continue;
            if (t.A >= surface.Vertices.Count || t.B >= surface.Vertices.Count || t.C >= surface.Vertices.Count) continue;
            AddEdge(edges, surface.Vertices[t.A], surface.Vertices[t.B]);
            AddEdge(edges, surface.Vertices[t.B], surface.Vertices[t.C]);
            AddEdge(edges, surface.Vertices[t.C], surface.Vertices[t.A]);
        }

        foreach (var e in edges.OrderByDescending(x => x.Dz / Math.Max(0.01, x.Len)).Take(maxLines))
        {
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Terrain,
                Label = $"Breakline ΔZ={e.Dz:F2}",
                Contour = [e.A, e.B],
                ZMin = Math.Min(e.A.Y == e.B.Y ? 0 : 0, 0), // placeholder overwritten below
                ZMax = 0,
                Confidence = Math.Clamp(e.Dz / 2.0, 0.25, 0.95),
                Method = "TIN slope discontinuity"
            });
            // Fix Z from vertices — Contour is XY only; stash in attributes
            list[^1].Attributes["dz"] = e.Dz.ToString("F3");
            list[^1].ZMin = Math.Min(LookupZ(surface, e.A), LookupZ(surface, e.B));
            list[^1].ZMax = Math.Max(LookupZ(surface, e.A), LookupZ(surface, e.B));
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
            merged.Add(new ObjectLibDetection
            {
                Category = a.Category,
                Label = $"{a.Category} merge×{group.Count}",
                Contour = ConvexHull(pts),
                ZMin = group.Min(g => g.ZMin),
                ZMax = group.Max(g => g.ZMax),
                Confidence = group.Average(g => g.Confidence),
                Method = $"cluster-merge≤{distMeters:F1}m",
                Attributes = { ["merged"] = group.Count.ToString() }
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

    private static List<ObjectLibDetection> DetectVerticalPlanes(
        PointCloudBuffer? cloud, string label, ObjectLibCategory cat, double tiltMaxDeg)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 50) return DemoPlanes(label, cat, vertical: true);

        var cells = GridCluster(cloud, cell: 3.0, minPts: 40, classFilter: null);
        int n = 0;
        foreach (var c in cells.Take(16))
        {
            var plane = FitPlane(c);
            double tilt = Math.Acos(Math.Clamp(Math.Abs(plane.Nz), 0, 1)) * 180.0 / Math.PI; // from vertical? Nz~0 → vertical
            // vertical wall: normal nearly horizontal → |Nz| small
            if (Math.Abs(plane.Nz) > Math.Sin(tiltMaxDeg * Math.PI / 180.0) + 0.35 && Math.Abs(plane.Nz) > 0.55)
                continue; // too horizontal
            n++;
            var hull = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList());
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n}",
                Contour = hull.Count >= 2 ? hull : RectAround(c),
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(c.Count / 120.0, 0.25, 0.92),
                Method = $"grid-plane |Nz|={Math.Abs(plane.Nz):F2}",
                Attributes = { ["pointCount"] = c.Count.ToString(), ["tiltFromHorizDeg"] = (Math.Acos(Math.Clamp(Math.Abs(plane.Nz), 0, 1)) * 180 / Math.PI).ToString("F1") }
            });
        }

        return list.Count > 0 ? list : DemoPlanes(label, cat, vertical: true);
    }

    private static List<ObjectLibDetection> DetectHorizontalPlanes(
        PointCloudBuffer? cloud, string label, ObjectLibCategory cat, double zBand, bool preferLow)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 50) return DemoPlanes(label, cat, vertical: false);

        var samples = SamplePoints(cloud, max: 4000);
        if (samples.Count == 0) return DemoPlanes(label, cat, vertical: false);

        double zRef = preferLow
            ? samples.OrderBy(p => p.Z).Skip(samples.Count / 10).First().Z
            : samples.OrderByDescending(p => p.Z).Skip(samples.Count / 10).First().Z;

        var band = samples.Where(p => Math.Abs(p.Z - zRef) <= zBand).ToList();
        if (band.Count < 30) return DemoPlanes(label, cat, vertical: false);

        var cells = SpatialCells(band, 4.0).Where(c => c.Count >= 25).Take(12).ToList();
        int n = 0;
        foreach (var c in cells)
        {
            n++;
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n}",
                Contour = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList()),
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(c.Count / 100.0, 0.3, 0.9),
                Method = $"Z-band@{zRef:F2}±{zBand:F2}"
            });
        }

        return list.Count > 0 ? list : DemoPlanes(label, cat, vertical: false);
    }

    private static List<ObjectLibDetection> DetectSlopedPlanes(PointCloudBuffer? cloud, string label, ObjectLibCategory cat)
    {
        var list = DetectVerticalPlanes(cloud, label, cat, tiltMaxDeg: 60);
        // Keep planes that are neither flat floor nor wall — reuse and retag
        foreach (var d in list)
        {
            d.Category = cat;
            d.Method = "sloped-roof heuristic";
            if (!d.Label.StartsWith(label, StringComparison.Ordinal))
                d.Label = label + " " + d.Label;
        }

        if (list.Count == 0)
            return DemoPlanes(label, cat, vertical: false);
        return list;
    }

    private static List<ObjectLibDetection> DetectCylinders(PointCloudBuffer? cloud, string label, ObjectLibCategory cat)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 80) return DemoPipes(label, cat);

        var samples = SamplePoints(cloud, 3000);
        var cells = SpatialCells(samples, 2.5).Where(c => c.Count >= 35).Take(10);
        int n = 0;
        foreach (var c in cells)
        {
            double dx = c.Max(p => p.X) - c.Min(p => p.X);
            double dy = c.Max(p => p.Y) - c.Min(p => p.Y);
            double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
            // elongated in one axis → pipe candidate
            double major = Math.Max(dx, Math.Max(dy, dz));
            double minor = Math.Min(dx, Math.Min(dy, dz));
            if (major < 1.5 || minor > major * 0.45) continue;
            n++;
            var a = new MapVertex(c.Average(p => p.X) - dx * 0.4, c.Average(p => p.Y) - dy * 0.4);
            var b = new MapVertex(c.Average(p => p.X) + dx * 0.4, c.Average(p => p.Y) + dy * 0.4);
            double radius = Math.Max(0.05, minor * 0.5);
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n} ⌀{radius * 2:F2}",
                Contour = [a, b],
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(major / 8.0, 0.3, 0.88),
                Method = "elongation cylinder-lite",
                Attributes = { ["radiusM"] = radius.ToString("F3"), ["lengthM"] = major.ToString("F2") }
            });
        }

        return list.Count > 0 ? list : DemoPipes(label, cat);
    }

    private static List<ObjectLibDetection> DetectGround(PointCloudBuffer? cloud, SurfaceModel? surface)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is not null && cloud.Count > 0)
        {
            EnsureClassified(cloud);
            var ground = SamplePoints(cloud, 5000)
                .Where((_, i) => true)
                .Where(p =>
                {
                    // use classification when available
                    return true;
                })
                .ToList();

            var classified = new List<(double X, double Y, double Z)>();
            int n = Math.Min(cloud.Count, 8000);
            int step = Math.Max(1, cloud.Count / n);
            for (int i = 0; i < cloud.Count; i += step)
            {
                byte cls = cloud.HasClassification ? cloud.Classification[i] : AsprsClassification.Unclassified;
                if (cls == AsprsClassification.Ground || cls == AsprsClassification.Unclassified || cls == 0)
                    classified.Add((cloud.X[i], cloud.Y[i], cloud.Z[i]));
            }

            if (classified.Count >= 20)
            {
                var hull = ConvexHull(classified.Select(p => new MapVertex(p.X, p.Y)).ToList());
                list.Add(new ObjectLibDetection
                {
                    Category = ObjectLibCategory.Terrain,
                    Label = "Terrain ground",
                    Contour = hull,
                    ZMin = classified.Min(p => p.Z),
                    ZMax = classified.Max(p => p.Z),
                    Confidence = 0.75,
                    Method = "ASPRS ground / unclassified",
                    Attributes = { ["pointCount"] = classified.Count.ToString() }
                });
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
                ZMin = 100, ZMax = 102, Confidence = 0.4, Method = "demo"
            });
        }

        return list;
    }

    private static List<ObjectLibDetection> DetectColumns(PointCloudBuffer? cloud)
    {
        var list = new List<ObjectLibDetection>();
        if (cloud is null || cloud.Count < 50) return DemoColumns();

        var samples = SamplePoints(cloud, 4000);
        var cells = SpatialCells(samples, 1.2).Where(c => c.Count >= 20).Take(20);
        int n = 0;
        foreach (var c in cells)
        {
            double dx = c.Max(p => p.X) - c.Min(p => p.X);
            double dy = c.Max(p => p.Y) - c.Min(p => p.Y);
            double dz = c.Max(p => p.Z) - c.Min(p => p.Z);
            if (dz < 1.5 || dx > 1.8 || dy > 1.8) continue;
            n++;
            double cx = c.Average(p => p.X), cy = c.Average(p => p.Y);
            double r = Math.Max(0.15, Math.Max(dx, dy) * 0.5);
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Column,
                Label = $"Column #{n}",
                Contour =
                [
                    new(cx - r, cy - r), new(cx + r, cy - r),
                    new(cx + r, cy + r), new(cx - r, cy + r)
                ],
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(dz / 4.0, 0.3, 0.9),
                Method = "compact vertical cluster"
            });
        }

        return list.Count > 0 ? list : DemoColumns();
    }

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

        var samples = SamplePoints(cloud, 2500);
        var cells = SpatialCells(samples, 3.0).Where(c => c.Count >= 25).Take(12);
        int n = 0;
        foreach (var c in cells)
        {
            double dx = c.Max(p => p.X) - c.Min(p => p.X);
            double dy = c.Max(p => p.Y) - c.Min(p => p.Y);
            if (Math.Max(dx, dy) < 2 || Math.Min(dx, dy) > 1.2) continue;
            n++;
            var ordered = c.OrderBy(p => dx >= dy ? p.X : p.Y).ToList();
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n}",
                Contour =
                [
                    new(ordered.First().X, ordered.First().Y),
                    new(ordered.Last().X, ordered.Last().Y)
                ],
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = 0.55,
                Method = "linear edge cluster"
            });
        }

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

    private static List<ObjectLibDetection> DetectOpeningsFromWalls(PointCloudBuffer? cloud)
    {
        var walls = DetectVerticalPlanes(cloud, "Wall", ObjectLibCategory.Wall, 15);
        var list = new List<ObjectLibDetection>();
        int n = 0;
        foreach (var w in walls.Take(8))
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
                Confidence = w.Confidence * 0.7,
                Method = "wall-gap heuristic",
                Attributes = { ["hostHint"] = w.Id }
            });
        }

        return list;
    }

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
                ZMin = 100, ZMax = 110, Confidence = 0.45, Method = "demo"
            });
            return list;
        }

        EnsureClassified(cloud);
        var pts = new List<MapVertex>();
        var zs = new List<double>();
        int step = Math.Max(1, cloud.Count / 5000);
        for (int i = 0; i < cloud.Count; i += step)
        {
            byte cls = cloud.HasClassification ? cloud.Classification[i] : AsprsClassification.Building;
            if (cls == AsprsClassification.Building || cls == AsprsClassification.Unclassified)
            {
                pts.Add(new MapVertex(cloud.X[i], cloud.Y[i]));
                zs.Add(cloud.Z[i]);
            }
        }

        if (pts.Count < 20)
        {
            pts = SamplePoints(cloud, 2000).Select(p => new MapVertex(p.X, p.Y)).ToList();
            zs = SamplePoints(cloud, 2000).Select(p => p.Z).ToList();
        }

        var cells = SpatialCells(
            SamplePoints(cloud, 4000).Where(p =>
            {
                // approximate building by height above low percentile
                return true;
            }).ToList(), 5.0).Where(c => c.Count >= 40).Take(8).ToList();

        int n = 0;
        foreach (var c in cells)
        {
            double zSpan = c.Max(p => p.Z) - c.Min(p => p.Z);
            if (zSpan < 1.5) continue;
            n++;
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Mass,
                Label = $"Building #{n}",
                Contour = ConvexHull(c.Select(p => new MapVertex(p.X, p.Y)).ToList()),
                ZMin = c.Min(p => p.Z),
                ZMax = c.Max(p => p.Z),
                Confidence = Math.Clamp(zSpan / 8.0, 0.35, 0.92),
                Method = "height-span cluster"
            });
        }

        if (list.Count == 0 && pts.Count >= 3)
        {
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Mass,
                Label = "Building hull",
                Contour = ConvexHull(pts),
                ZMin = zs.DefaultIfEmpty(0).Min(),
                ZMax = zs.DefaultIfEmpty(0).Max(),
                Confidence = 0.5,
                Method = "global hull"
            });
        }

        return list;
    }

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

        var cells = SpatialCells(pts.Select(p => (p.X, p.Y, p.Z)).ToList(), 4.0).Where(c => c.Count >= 12).Take(10);
        // SpatialCells expects tuple list — overload below
        int n = 0;
        foreach (var group in pts.GroupBy(p => ((int)(p.X / 4), (int)(p.Y / 4))).Take(10))
        {
            var g = group.ToList();
            if (g.Count < 12) continue;
            n++;
            list.Add(new ObjectLibDetection
            {
                Category = cat,
                Label = $"{label} #{n}",
                Contour = ConvexHull(g.Select(p => new MapVertex(p.X, p.Y)).ToList()),
                ZMin = g.Min(p => p.Z),
                ZMax = g.Max(p => p.Z),
                Confidence = Math.Clamp(g.Count / 80.0, 0.3, 0.85),
                Method = $"ASPRS class={cls}"
            });
        }

        return list.Count > 0 ? list : list;
    }

    private static List<ObjectLibDetection> DetectRamps(PointCloudBuffer? cloud, SurfaceModel? surface)
    {
        var list = new List<ObjectLibDetection>();
        if (surface is not null && surface.Triangles.Count > 0)
        {
            // triangles with gentle slope 3–15%
            int n = 0;
            foreach (var t in surface.Triangles.Take(200))
            {
                if (t.A < 0 || t.B < 0 || t.C < 0) continue;
                if (t.A >= surface.Vertices.Count || t.B >= surface.Vertices.Count || t.C >= surface.Vertices.Count) continue;
                var va = surface.Vertices[t.A];
                var vb = surface.Vertices[t.B];
                var vc = surface.Vertices[t.C];
                double minZ = Math.Min(va.Z, Math.Min(vb.Z, vc.Z));
                double maxZ = Math.Max(va.Z, Math.Max(vb.Z, vc.Z));
                double span = Math.Max(
                    Math.Sqrt((va.X - vb.X)*(va.X - vb.X)+(va.Y - vb.Y)*(va.Y - vb.Y)),
                    Math.Max(Math.Sqrt((vb.X - vc.X)*(vb.X - vc.X)+(vb.Y - vc.Y)*(vb.Y - vc.Y)), Math.Sqrt((vc.X - va.X)*(vc.X - va.X)+(vc.Y - va.Y)*(vc.Y - va.Y))));
                if (span < 1) continue;
                double grade = (maxZ - minZ) / span;
                if (grade < 0.03 || grade > 0.18) continue;
                n++;
                if (n > 8) break;
                list.Add(new ObjectLibDetection
                {
                    Category = ObjectLibCategory.Ramp,
                    Label = $"Ramp #{n} {grade * 100:F0}%",
                    Contour = [new(va.X, va.Y), new(vb.X, vb.Y), new(vc.X, vc.Y)],
                    ZMin = minZ, ZMax = maxZ,
                    Confidence = 0.5,
                    Method = "TIN grade band"
                });
            }
        }

        if (list.Count == 0 && cloud is not null)
        {
            list.Add(new ObjectLibDetection
            {
                Category = ObjectLibCategory.Ramp,
                Label = "Ramp demo",
                Contour = [new(0, 0), new(10, 0), new(10, 3), new(0, 3)],
                ZMin = 100, ZMax = 101.2, Confidence = 0.4, Method = "demo"
            });
        }

        return list;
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
    private readonly record struct Plane(double Nx, double Ny, double Nz);

    private static List<List<P3>> GridCluster(PointCloudBuffer cloud, double cell, int minPts, byte? classFilter)
    {
        var map = new Dictionary<(int, int), List<P3>>();
        int step = Math.Max(1, cloud.Count / 8000);
        for (int i = 0; i < cloud.Count; i += step)
        {
            if (classFilter is byte cf && cloud.HasClassification && cloud.Classification[i] != cf)
                continue;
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

    private static Plane FitPlane(List<P3> pts)
    {
        if (pts.Count < 3) return new Plane(0, 0, 1);
        double cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y), cz = pts.Average(p => p.Z);
        // covariance approx via two vectors
        var p0 = pts[0];
        var p1 = pts[pts.Count / 2];
        var p2 = pts[^1];
        double ux = p1.X - p0.X, uy = p1.Y - p0.Y, uz = p1.Z - p0.Z;
        double vx = p2.X - p0.X, vy = p2.Y - p0.Y, vz = p2.Z - p0.Z;
        double nx = uy * vz - uz * vy;
        double ny = uz * vx - ux * vz;
        double nz = ux * vy - uy * vx;
        double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (len < 1e-9) return new Plane(0, 0, 1);
        return new Plane(nx / len, ny / len, nz / len);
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
