using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;
using OSGeo.OGR;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Faza 6 — advanced vector (P1/P2 spoza #58/#60): buffer-by-attr, split, snap batch,
/// stats/aggregate, offset, eliminate, mean/random points, OMBB, concave hull,
/// extend/shorten, explode/collect.
/// </summary>
public static class Phase6AdvancedVectorService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const int DefaultQuadrantSegments = SpatialBufferService.DefaultQuadrantSegments;

    public readonly record struct ToolboxResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static ToolboxResult BufferByAttribute(
        DrawingDocument document,
        string sourceLayerId,
        string distanceAttribute,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null,
        int quadrantSegments = DefaultQuadrantSegments)
    {
        if (string.IsNullOrWhiteSpace(distanceAttribute))
            throw new ArgumentException("Podaj nazwę atrybutu odległości.");

        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (!TryGetNumericAttr(src, distanceAttribute, out double dist) || dist <= 0)
                continue;
            using Geometry? geom = AnalysisGeometry.EntityToOgr(src);
            if (geom is null) continue;
            Geometry? buf = SpatialBufferService.BufferGeometry(
                geom, dist, quadrantSegments, SpatialBufferService.BufferSide.Both, out _);
            if (buf is null) continue;
            using (buf)
            {
                string label = src.Text ?? src.Kind.ToString();
                foreach (DrawingEntity part in AnalysisGeometry.ToPolygonEntities(
                             buf, resultLayerId, "BufferByAttr", label))
                {
                    part.Attributes["buffer_m"] = dist.ToString("F3", Inv);
                    part.Attributes["attr"] = distanceAttribute;
                    entities.Add(part);
                    double area = DrawingGeometry.PolygonArea(part.Vertices);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "BufferByAttr",
                        Name = label,
                        Value = area.ToString("F3", Inv),
                        Unit = "m²",
                        Details = $"{distanceAttribute}={dist:F2}",
                        EntityId = part.Id,
                        NumericValue = area
                    });
                }
            }
        }

        string summary = entities.Count == 0
            ? $"Buffer-by-attr: brak obiektów z „{distanceAttribute}” > 0 na „{sourceName}”."
            : $"Buffer-by-attr ({distanceAttribute}): {entities.Count} poligon(ów).";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult SplitByField(
        DrawingDocument document,
        string sourceLayerId,
        string fieldName,
        string resultLayerIdPrefix,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        if (string.IsNullOrWhiteSpace(fieldName))
            throw new ArgumentException("Podaj pole do podziału.");

        var groups = new Dictionary<string, List<DrawingEntity>>(StringComparer.OrdinalIgnoreCase);
        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            string key = ResolveField(e, fieldName);
            if (!groups.TryGetValue(key, out List<DrawingEntity>? list))
            {
                list = [];
                groups[key] = list;
            }

            DrawingEntity copy = e.Clone();
            copy.Id = Guid.NewGuid().ToString("N");
            copy.Attributes["split_field"] = fieldName;
            copy.Attributes["split_value"] = key;
            list.Add(copy);
        }

        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == sourceLayerId && p.Vertices.Count >= 3))
        {
            string key = string.IsNullOrWhiteSpace(p.Number) ? "(brak)" : p.Number!;
            if (!string.Equals(fieldName, "number", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(fieldName, "text", StringComparison.OrdinalIgnoreCase))
                key = "(parcel)";
            if (!groups.TryGetValue(key, out List<DrawingEntity>? list))
            {
                list = [];
                groups[key] = list;
            }

            list.Add(new DrawingEntity
            {
                LayerId = "",
                Kind = DrawingEntityKind.Polygon,
                Vertices = p.Vertices.Select(v => v.Clone()).ToList(),
                Text = p.Number,
                Attributes =
                {
                    ["split_field"] = fieldName,
                    ["split_value"] = key
                }
            });
        }

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int gi = 0;
        foreach ((string key, List<DrawingEntity> list) in groups.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            gi++;
            string layerHint = $"{resultLayerIdPrefix}:{Sanitize(key)}";
            foreach (DrawingEntity e in list)
            {
                e.LayerId = resultLayerIdPrefix; // caller assigns one result layer; tag in attrs
                e.Attributes["split_group"] = key;
                e.Attributes["split_layer_hint"] = layerHint;
                entities.Add(e);
            }

            rows.Add(new AnalysisResultRow
            {
                Category = "SplitByField",
                Name = key,
                Value = list.Count.ToString(Inv),
                Unit = "ob.",
                Details = layerHint,
                NumericValue = list.Count
            });
        }

        string summary = $"Split by „{fieldName}”: {groups.Count} grup, {entities.Count} obiektów.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult SnapGeometriesToLayer(
        DrawingDocument document,
        string sourceLayerId,
        string referenceLayerId,
        double toleranceMeters,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        if (!(toleranceMeters > 0))
            throw new ArgumentOutOfRangeException(nameof(toleranceMeters));

        var anchors = new List<MapVertex>();
        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == referenceLayerId))
            anchors.AddRange(e.Vertices);
        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == referenceLayerId))
            anchors.AddRange(p.Vertices);
        if (document.FindLayer(referenceLayerId)?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v))
                    anchors.Add(v);
            }
        }

        if (anchors.Count == 0)
            return new ToolboxResult([], [], "Snap: warstwa referencyjna bez wierzchołków.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int snappedTotal = 0;

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            DrawingEntity copy = src.Clone();
            copy.Id = Guid.NewGuid().ToString("N");
            copy.LayerId = resultLayerId;
            int snapped = 0;
            for (int i = 0; i < copy.Vertices.Count; i++)
            {
                MapVertex c = copy.Vertices[i];
                MapVertex best = c;
                double bestD = toleranceMeters;
                bool hit = false;
                foreach (MapVertex a in anchors)
                {
                    double d = DrawingGeometry.Distance(c, a);
                    if (d <= bestD)
                    {
                        bestD = d;
                        best = a;
                        hit = true;
                    }
                }

                if (hit)
                {
                    copy.Vertices[i] = best.Clone();
                    snapped++;
                }
            }

            snappedTotal += snapped;
            copy.Attributes["snapped"] = snapped.ToString(Inv);
            entities.Add(copy);
            rows.Add(new AnalysisResultRow
            {
                Category = "Snap",
                Name = src.Text ?? src.Kind.ToString(),
                Value = snapped.ToString(Inv),
                Unit = "wierzch.",
                Details = $"tol={toleranceMeters:F3} m",
                EntityId = copy.Id,
                NumericValue = snapped
            });
        }

        string summary = $"Snap batch: {snappedTotal} wierzchołków (tol={toleranceMeters:F3} m), {entities.Count} obiektów.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static IReadOnlyList<AnalysisResultRow> StatisticsByCategories(
        DrawingDocument document,
        string sourceLayerId,
        string categoryField)
    {
        if (string.IsNullOrWhiteSpace(categoryField))
            throw new ArgumentException("Podaj pole kategorii.");

        var groups = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);
        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            string cat = ResolveField(e, categoryField);
            double metric = e.Kind switch
            {
                DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle or DrawingEntityKind.Circle
                    => DrawingGeometry.PolygonArea(e.Vertices),
                DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension
                    => DrawingGeometry.PolylineLength(e.Vertices),
                _ => 1.0
            };
            if (!groups.TryGetValue(cat, out List<double>? list))
            {
                list = [];
                groups[cat] = list;
            }

            list.Add(metric);
        }

        var rows = new List<AnalysisResultRow>();
        foreach ((string cat, List<double> vals) in groups.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            double sum = vals.Sum();
            double mean = vals.Average();
            double min = vals.Min();
            double max = vals.Max();
            rows.Add(new AnalysisResultRow
            {
                Category = "StatsByCat",
                Name = cat,
                Value = sum.ToString("F3", Inv),
                Unit = "Σ",
                Details = $"n={vals.Count}; mean={mean:F3}; min={min:F3}; max={max:F3}",
                NumericValue = sum
            });
        }

        return rows;
    }

    public static ToolboxResult AggregateByField(
        DrawingDocument document,
        string sourceLayerId,
        string groupField,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        var groups = new Dictionary<string, Geometry?>(StringComparer.OrdinalIgnoreCase);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            using Geometry? g = AnalysisGeometry.EntityToOgr(e);
            if (g is null) continue;
            wkbGeometryType kind = Flatten(g.GetGeometryType());
            if (kind is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
                continue;

            string key = ResolveField(e, groupField);
            counts[key] = counts.GetValueOrDefault(key) + 1;
            if (!groups.TryGetValue(key, out Geometry? united) || united is null)
                groups[key] = g.Clone();
            else
            {
                Geometry? next = united.Union(g);
                united.Dispose();
                groups[key] = next;
            }
        }

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach ((string key, Geometry? geom) in groups)
        {
            if (geom is null) continue;
            using (geom)
            {
                foreach (DrawingEntity part in AnalysisGeometry.ToPolygonEntities(
                             geom, resultLayerId, "Aggregate", key))
                {
                    part.Attributes["group"] = key;
                    part.Attributes["count"] = counts.GetValueOrDefault(key).ToString(Inv);
                    entities.Add(part);
                    double area = DrawingGeometry.PolygonArea(part.Vertices);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "Aggregate",
                        Name = key,
                        Value = area.ToString("F3", Inv),
                        Unit = "m²",
                        Details = $"n={counts.GetValueOrDefault(key)}",
                        EntityId = part.Id,
                        NumericValue = area
                    });
                }
            }
        }

        return new ToolboxResult(entities, rows,
            $"Aggregate by „{groupField}”: {groups.Count} grup, {entities.Count} geom.");
    }

    public static ToolboxResult OffsetLines(
        DrawingDocument document,
        string sourceLayerId,
        double distanceMeters,
        string resultLayerId)
    {
        if (!double.IsFinite(distanceMeters) || Math.Abs(distanceMeters) < 1e-12)
            throw new ArgumentOutOfRangeException(nameof(distanceMeters));

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e =>
                     e.LayerId == sourceLayerId &&
                     e.Vertices.Count >= 2 &&
                     e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline))
        {
            List<MapVertex> offset = DrawingGeometry.OffsetPolyline(src.Vertices, distanceMeters);
            if (offset.Count < 2) continue;
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polyline,
                Vertices = offset,
                Text = src.Text,
                ObjectCode = "OFFSET",
                Attributes =
                {
                    ["offset_m"] = distanceMeters.ToString("F3", Inv),
                    ["source"] = src.Text ?? src.Id
                }
            };
            entities.Add(e);
            double len = DrawingGeometry.PolylineLength(offset);
            rows.Add(new AnalysisResultRow
            {
                Category = "Offset",
                Name = src.Text ?? "line",
                Value = len.ToString("F3", Inv),
                Unit = "m",
                Details = $"offset={distanceMeters:F2} m",
                EntityId = e.Id,
                NumericValue = len
            });
        }

        return new ToolboxResult(entities, rows,
            $"Offset {distanceMeters:F2} m: {entities.Count} linii.");
    }

    public static ToolboxResult EliminatePolygons(
        DrawingDocument document,
        string sourceLayerId,
        double maxAreaMeters2,
        string resultLayerId)
    {
        if (!(maxAreaMeters2 > 0))
            throw new ArgumentOutOfRangeException(nameof(maxAreaMeters2));

        AnalysisGeometry.EnsureGdal();
        var keepers = new List<(string Label, Geometry Geom, double Area)>();
        var small = new List<(string Label, Geometry Geom, double Area)>();

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            Geometry? g = AnalysisGeometry.EntityToOgr(e);
            if (g is null) continue;
            wkbGeometryType t = Flatten(g.GetGeometryType());
            if (t is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
            {
                g.Dispose();
                continue;
            }

            double area = Math.Abs(g.GetArea());
            string label = e.Text ?? e.Id;
            if (area <= maxAreaMeters2) small.Add((label, g, area));
            else keepers.Add((label, g, area));
        }

        try
        {
            foreach (var sm in small)
            {
                int best = -1;
                double bestShared = 0;
                for (int i = 0; i < keepers.Count; i++)
                {
                    try
                    {
                        if (!sm.Geom.Touches(keepers[i].Geom) && !sm.Geom.Intersects(keepers[i].Geom))
                            continue;
                        using Geometry? inter = sm.Geom.Intersection(keepers[i].Geom);
                        // wspólna granica — użyj długości wspólnej krawędzi proxy: perimeter overlap via buffer
                        using Geometry? b = sm.Geom.Buffer(0.01, 4);
                        if (b is null) continue;
                        using Geometry? shared = b.Intersection(keepers[i].Geom);
                        double sharedLen = shared is null || shared.IsEmpty() ? 0 : Math.Abs(shared.GetArea());
                        if (sharedLen > bestShared)
                        {
                            bestShared = sharedLen;
                            best = i;
                        }
                    }
                    catch
                    {
                        // ignore pairwise failures
                    }
                }

                if (best < 0) continue;
                Geometry? merged = keepers[best].Geom.Union(sm.Geom);
                keepers[best].Geom.Dispose();
                keepers[best] = (keepers[best].Label, merged!, Math.Abs(merged!.GetArea()));
            }
        }
        finally
        {
            foreach (var sm in small) sm.Geom.Dispose();
        }

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (var k in keepers)
        {
            using (k.Geom)
            {
                foreach (DrawingEntity part in AnalysisGeometry.ToPolygonEntities(
                             k.Geom, resultLayerId, "Eliminate", k.Label))
                {
                    entities.Add(part);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "Eliminate",
                        Name = k.Label,
                        Value = k.Area.ToString("F3", Inv),
                        Unit = "m²",
                        EntityId = part.Id,
                        NumericValue = k.Area
                    });
                }
            }
        }

        return new ToolboxResult(entities, rows,
            $"Eliminate ≤{maxAreaMeters2:F2} m²: scalono {small.Count}, wynik {entities.Count}.");
    }

    public static ToolboxResult MeanCoordinates(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        var pts = new List<MapVertex>();
        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (e.Kind == DrawingEntityKind.Point && e.Vertices.Count >= 1)
                pts.Add(e.Vertices[0]);
            else if (e.Vertices.Count > 0)
            {
                pts.Add(new MapVertex(e.Vertices.Average(v => v.X), e.Vertices.Average(v => v.Y)));
            }
        }

        if (document.FindLayer(sourceLayerId)?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v))
                    pts.Add(v);
            }
        }

        if (pts.Count == 0)
            return new ToolboxResult([], [], "Mean coordinates: brak punktów.");

        var mean = new MapVertex(pts.Average(p => p.X), pts.Average(p => p.Y));
        var entity = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Point,
            Vertices = [mean],
            Text = "mean",
            ObjectCode = "MEAN_XY",
            Attributes =
            {
                ["n"] = pts.Count.ToString(Inv),
                ["x"] = mean.X.ToString("G17", Inv),
                ["y"] = mean.Y.ToString("G17", Inv)
            }
        };
        var row = new AnalysisResultRow
        {
            Category = "MeanXY",
            Name = "Hub",
            Value = $"{mean.X:F3};{mean.Y:F3}",
            Unit = "m",
            Details = $"n={pts.Count}",
            EntityId = entity.Id,
            NumericValue = pts.Count
        };
        return new ToolboxResult([entity], [row], $"Mean coordinates: n={pts.Count} → {mean.X:F2};{mean.Y:F2}");
    }

    public static ToolboxResult RegularPoints(
        double minX, double minY, double maxX, double maxY,
        double spacingMeters,
        string resultLayerId)
    {
        if (!(spacingMeters > 0))
            throw new ArgumentOutOfRangeException(nameof(spacingMeters));
        if (maxX <= minX || maxY <= minY)
            throw new ArgumentException("Zasięg regular points niepoprawny.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int idx = 0;
        for (double y = minY; y <= maxY + 1e-9; y += spacingMeters)
        for (double x = minX; x <= maxX + 1e-9; x += spacingMeters)
        {
            idx++;
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(x, y)],
                Text = $"r{idx}",
                ObjectCode = "REG_PT",
                Attributes = { ["i"] = idx.ToString(Inv) }
            };
            entities.Add(e);
        }

        rows.Add(new AnalysisResultRow
        {
            Category = "RegularPoints",
            Name = "Grid",
            Value = entities.Count.ToString(Inv),
            Unit = "pkt",
            Details = $"spacing={spacingMeters:F2}",
            NumericValue = entities.Count
        });
        return new ToolboxResult(entities, rows, $"Regular points: {entities.Count} (Δ={spacingMeters:F2} m).");
    }

    public static ToolboxResult RandomPoints(
        double minX, double minY, double maxX, double maxY,
        int count,
        string resultLayerId,
        int? seed = null)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (maxX <= minX || maxY <= minY)
            throw new ArgumentException("Zasięg random points niepoprawny.");

        var rng = seed is int s ? new Random(s) : new Random(42);
        var entities = new List<DrawingEntity>();
        for (int i = 0; i < count; i++)
        {
            double x = minX + rng.NextDouble() * (maxX - minX);
            double y = minY + rng.NextDouble() * (maxY - minY);
            entities.Add(new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(x, y)],
                Text = $"rnd{i + 1}",
                ObjectCode = "RND_PT"
            });
        }

        var rows = new List<AnalysisResultRow>
        {
            new()
            {
                Category = "RandomPoints",
                Name = "Sample",
                Value = count.ToString(Inv),
                Unit = "pkt",
                NumericValue = count
            }
        };
        return new ToolboxResult(entities, rows, $"Random points: {count}.");
    }

    public static ToolboxResult OrientedMinimumBoundingBox(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                List<MapVertex> pts = CollectAllPoints(geom);
                if (pts.Count < 2) continue;
                var (box, area, angleDeg) = ComputeOmbb(pts);
                if (box.Count < 3) continue;
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = box,
                    Text = label,
                    ObjectCode = "OMBB",
                    Attributes =
                    {
                        ["area_m2"] = area.ToString("F3", Inv),
                        ["angle_deg"] = angleDeg.ToString("F2", Inv)
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "OMBB",
                    Name = label,
                    Value = area.ToString("F3", Inv),
                    Unit = "m²",
                    Details = $"θ={angleDeg:F1}°",
                    EntityId = e.Id,
                    NumericValue = area
                });
            }
        }

        return new ToolboxResult(entities, rows, $"Oriented min bbox: {entities.Count}.");
    }

    public static ToolboxResult ConcaveHull(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        double concavity = 0.35,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        // Concavity 0..1: 0 ≈ convex, 1 ≈ bardzo „wcięty” (k-NN hull lite).
        concavity = Math.Clamp(concavity, 0.0, 1.0);
        var pts = new List<MapVertex>();
        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (e.Kind == DrawingEntityKind.Point && e.Vertices.Count >= 1)
                pts.Add(e.Vertices[0].Clone());
            else
                pts.AddRange(e.Vertices.Select(v => v.Clone()));
        }

        if (document.FindLayer(sourceLayerId)?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v))
                    pts.Add(v);
            }
        }

        pts = DedupPoints(pts, 1e-6);
        if (pts.Count < 3)
            return new ToolboxResult([], [], "Concave hull: potrzeba ≥3 punktów.");

        AnalysisGeometry.EnsureGdal();
        // Start from convex hull, then dig edges longer than threshold by inserting nearest interior points.
        using Geometry collection = new(wkbGeometryType.wkbMultiPoint);
        foreach (MapVertex p in pts)
        {
            var g = new Geometry(wkbGeometryType.wkbPoint);
            g.AddPoint_2D(p.X, p.Y);
            collection.AddGeometryDirectly(g);
        }

        using Geometry? convex = collection.ConvexHull();
        if (convex is null || convex.IsEmpty())
            return new ToolboxResult([], [], "Concave hull: convex hull pusty.");

        List<MapVertex> hull = AnalysisGeometry.ExtractPolygonRings(convex).FirstOrDefault() ?? [];
        if (hull.Count < 3)
            return new ToolboxResult([], [], "Concave hull: za mało wierzchołków hull.");

        double maxEdge = 0;
        for (int i = 0; i < hull.Count; i++)
        {
            MapVertex a = hull[i];
            MapVertex b = hull[(i + 1) % hull.Count];
            maxEdge = Math.Max(maxEdge, DrawingGeometry.Distance(a, b));
        }

        double threshold = maxEdge * (1.0 - 0.85 * concavity);
        // jedna iteracja wcięć na zbyt długich krawędziach
        var refined = new List<MapVertex>(hull);
        for (int pass = 0; pass < 3; pass++)
        {
            bool changed = false;
            var next = new List<MapVertex>();
            for (int i = 0; i < refined.Count; i++)
            {
                MapVertex a = refined[i];
                MapVertex b = refined[(i + 1) % refined.Count];
                next.Add(a);
                double len = DrawingGeometry.Distance(a, b);
                if (len <= threshold) continue;
                MapVertex mid = new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                MapVertex? best = null;
                double bestD = len * 0.5;
                foreach (MapVertex p in pts)
                {
                    if (refined.Any(h => DrawingGeometry.Distance(h, p) < 1e-6)) continue;
                    double d = DrawingGeometry.Distance(mid, p);
                    // punkt po „zewnętrznej” stronie nie — uproszczenie: bierz najbliższy do mid
                    if (d < bestD)
                    {
                        bestD = d;
                        best = p;
                    }
                }

                if (best is MapVertex ins)
                {
                    next.Add(ins.Clone());
                    changed = true;
                }
            }

            refined = DedupPoints(next, 1e-6);
            if (!changed) break;
            threshold *= 0.92;
        }

        if (refined.Count < 3)
            refined = hull;

        double area = DrawingGeometry.PolygonArea(refined);
        var entity = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Polygon,
            Vertices = refined,
            Text = "concave",
            ObjectCode = "CONCAVE",
            Attributes =
            {
                ["concavity"] = concavity.ToString("F2", Inv),
                ["area_m2"] = area.ToString("F3", Inv),
                ["n"] = refined.Count.ToString(Inv)
            }
        };
        var row = new AnalysisResultRow
        {
            Category = "ConcaveHull",
            Name = "Hull",
            Value = area.ToString("F3", Inv),
            Unit = "m²",
            Details = $"concavity={concavity:F2}; n={refined.Count}",
            EntityId = entity.Id,
            NumericValue = area
        };
        return new ToolboxResult([entity], [row],
            $"Concave hull (c={concavity:F2}): {refined.Count} wierzch., {area:F2} m².");
    }

    public static ToolboxResult ExtendShortenLines(
        DrawingDocument document,
        string sourceLayerId,
        double deltaMeters,
        string resultLayerId)
    {
        if (!double.IsFinite(deltaMeters) || Math.Abs(deltaMeters) < 1e-12)
            throw new ArgumentOutOfRangeException(nameof(deltaMeters));

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e =>
                     e.LayerId == sourceLayerId &&
                     e.Vertices.Count >= 2 &&
                     e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline))
        {
            var verts = src.Vertices.Select(v => v.Clone()).ToList();
            ExtendEnd(verts, deltaMeters, atStart: false);
            ExtendEnd(verts, deltaMeters, atStart: true);
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polyline,
                Vertices = verts,
                Text = src.Text,
                ObjectCode = "EXTEND",
                Attributes = { ["delta_m"] = deltaMeters.ToString("F3", Inv) }
            };
            entities.Add(e);
            double len = DrawingGeometry.PolylineLength(verts);
            rows.Add(new AnalysisResultRow
            {
                Category = "ExtendShorten",
                Name = src.Text ?? "line",
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = e.Id,
                NumericValue = len
            });
        }

        return new ToolboxResult(entities, rows,
            $"Extend/shorten {deltaMeters:F2} m: {entities.Count} linii.");
    }

    public static ToolboxResult ExplodeLines(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId)
    {
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int seg = 0;
        foreach (DrawingEntity src in document.Entities.Where(e =>
                     e.LayerId == sourceLayerId &&
                     e.Vertices.Count >= 2 &&
                     e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline))
        {
            for (int i = 0; i < src.Vertices.Count - 1; i++)
            {
                seg++;
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [src.Vertices[i].Clone(), src.Vertices[i + 1].Clone()],
                    Text = $"{src.Text ?? "L"}:{i}",
                    ObjectCode = "EXPLODE",
                    Attributes =
                    {
                        ["source"] = src.Text ?? src.Id,
                        ["seg"] = i.ToString(Inv)
                    }
                };
                entities.Add(e);
            }
        }

        rows.Add(new AnalysisResultRow
        {
            Category = "Explode",
            Name = "Segments",
            Value = seg.ToString(Inv),
            Unit = "seg",
            NumericValue = seg
        });
        return new ToolboxResult(entities, rows, $"Explode lines: {seg} segmentów.");
    }

    public static ToolboxResult CollectLines(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId)
    {
        var verts = new List<MapVertex>();
        int parts = 0;
        foreach (DrawingEntity src in document.Entities.Where(e =>
                     e.LayerId == sourceLayerId &&
                     e.Vertices.Count >= 2 &&
                     e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline))
        {
            parts++;
            if (verts.Count > 0)
            {
                // łącz jeśli końce blisko, inaczej nowy „gap” marker — MVP: kontynuuj polilinię z jumpem
                if (DrawingGeometry.Distance(verts[^1], src.Vertices[0]) > 1e-3)
                    verts.Add(src.Vertices[0].Clone());
                verts.AddRange(src.Vertices.Skip(1).Select(v => v.Clone()));
            }
            else
            {
                verts.AddRange(src.Vertices.Select(v => v.Clone()));
            }
        }

        if (verts.Count < 2)
            return new ToolboxResult([], [], "Collect lines: brak linii.");

        var e = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Polyline,
            Vertices = verts,
            Text = "collected",
            ObjectCode = "COLLECT",
            Attributes = { ["parts"] = parts.ToString(Inv) }
        };
        double len = DrawingGeometry.PolylineLength(verts);
        var row = new AnalysisResultRow
        {
            Category = "Collect",
            Name = "Lines",
            Value = len.ToString("F3", Inv),
            Unit = "m",
            Details = $"parts={parts}",
            EntityId = e.Id,
            NumericValue = len
        };
        return new ToolboxResult([e], [row], $"Collect lines: {parts} → 1 polilinia ({len:F2} m).");
    }

    private static void ExtendEnd(List<MapVertex> verts, double delta, bool atStart)
    {
        if (verts.Count < 2) return;
        MapVertex a = atStart ? verts[1] : verts[^2];
        MapVertex b = atStart ? verts[0] : verts[^1];
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-12) return;
        double ux = dx / len;
        double uy = dy / len;
        // dodatnie delta = wydłużenie, ujemne = skrócenie
        var nb = new MapVertex(b.X + ux * delta, b.Y + uy * delta);
        if (atStart) verts[0] = nb;
        else verts[^1] = nb;
    }

    private static (List<MapVertex> Box, double Area, double AngleDeg) ComputeOmbb(List<MapVertex> pts)
    {
        // rotating calipers lite: sample angles 0..180
        double bestArea = double.PositiveInfinity;
        double bestAngle = 0;
        List<MapVertex> best = [];
        for (int i = 0; i < 180; i++)
        {
            double ang = i * Math.PI / 180.0;
            double c = Math.Cos(ang), s = Math.Sin(ang);
            double minU = double.PositiveInfinity, maxU = double.NegativeInfinity;
            double minV = double.PositiveInfinity, maxV = double.NegativeInfinity;
            foreach (MapVertex p in pts)
            {
                double u = p.X * c + p.Y * s;
                double v = -p.X * s + p.Y * c;
                minU = Math.Min(minU, u); maxU = Math.Max(maxU, u);
                minV = Math.Min(minV, v); maxV = Math.Max(maxV, v);
            }

            double area = (maxU - minU) * (maxV - minV);
            if (area >= bestArea) continue;
            bestArea = area;
            bestAngle = i;
            // corners in XY
            best =
            [
                Rot(minU, minV, c, s),
                Rot(maxU, minV, c, s),
                Rot(maxU, maxV, c, s),
                Rot(minU, maxV, c, s)
            ];
        }

        return (best, bestArea, bestAngle);

        static MapVertex Rot(double u, double v, double c, double s) =>
            new(u * c - v * s, u * s + v * c);
    }

    private static List<MapVertex> CollectAllPoints(Geometry geom)
    {
        var pts = new List<MapVertex>();
        wkbGeometryType t = Flatten(geom.GetGeometryType());
        if (t is wkbGeometryType.wkbPoint or wkbGeometryType.wkbLineString or wkbGeometryType.wkbLinearRing)
        {
            for (int i = 0; i < geom.GetPointCount(); i++)
                pts.Add(new MapVertex(geom.GetX(i), geom.GetY(i)));
        }
        else
        {
            for (int i = 0; i < geom.GetGeometryCount(); i++)
                pts.AddRange(CollectAllPoints(geom.GetGeometryRef(i)));
        }

        return pts;
    }

    private static List<MapVertex> DedupPoints(List<MapVertex> pts, double tol)
    {
        var r = new List<MapVertex>();
        foreach (MapVertex p in pts)
        {
            if (r.Any(x => DrawingGeometry.Distance(x, p) <= tol)) continue;
            r.Add(p);
        }

        return r;
    }

    private static bool TryGetNumericAttr(DrawingEntity e, string name, out double value)
    {
        value = 0;
        if (e.Attributes.TryGetValue(name, out string? s) &&
            double.TryParse(s.Replace(',', '.'), NumberStyles.Float, Inv, out value))
            return true;
        return false;
    }

    private static string ResolveField(DrawingEntity e, string field)
    {
        if (string.Equals(field, "text", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(e.Text) ? "(brak)" : e.Text!;
        if (string.Equals(field, "objectcode", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(field, "code", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(e.ObjectCode) ? "(brak)" : e.ObjectCode!;
        if (string.Equals(field, "kind", StringComparison.OrdinalIgnoreCase))
            return e.Kind.ToString();
        if (e.Attributes.TryGetValue(field, out string? v) && !string.IsNullOrWhiteSpace(v))
            return v;
        return "(brak)";
    }

    private static string Sanitize(string key)
    {
        var chars = key.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray();
        string s = new(chars);
        return string.IsNullOrWhiteSpace(s) ? "grp" : s;
    }

    private static wkbGeometryType Flatten(wkbGeometryType type) =>
        (wkbGeometryType)((int)type & 0xFF);
}
