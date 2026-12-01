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
/// Wrap-up P0: multi-ring buffer, extract vertices, points along, create grid,
/// distance matrix, join by nearest — wzorce QGIS, własna implementacja.
/// </summary>
public static class WrapUpVectorToolsService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const int DefaultQuadrantSegments = SpatialBufferService.DefaultQuadrantSegments;

    public readonly record struct ToolboxResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    /// <summary>Bufory koncentryczne (jak QGIS multi-distance / multi-ring).</summary>
    public static ToolboxResult MultiRingBuffer(
        DrawingDocument document,
        string sourceLayerId,
        IReadOnlyList<double> distancesMeters,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null,
        int quadrantSegments = DefaultQuadrantSegments)
    {
        if (distancesMeters is null || distancesMeters.Count == 0)
            throw new ArgumentException("Podaj co najmniej jedną odległość bufora.");

        var distances = distancesMeters
            .Where(d => d > 0 && double.IsFinite(d))
            .Distinct()
            .OrderBy(d => d)
            .ToList();
        if (distances.Count == 0)
            throw new ArgumentException("Odległości bufora muszą być > 0.");

        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                Geometry? previous = null;
                try
                {
                    foreach (double dist in distances)
                    {
                        Geometry? ringBuf = SpatialBufferService.BufferGeometry(
                            geom, dist, quadrantSegments, SpatialBufferService.BufferSide.Both, out _);
                        if (ringBuf is null) continue;

                        Geometry? ringOnly;
                        if (previous is null)
                        {
                            ringOnly = ringBuf;
                        }
                        else
                        {
                            ringOnly = ringBuf.Difference(previous);
                            ringBuf.Dispose();
                        }

                        if (ringOnly is null || ringOnly.IsEmpty())
                        {
                            ringOnly?.Dispose();
                            continue;
                        }

                        previous?.Dispose();
                        previous = ringOnly.Clone();

                        using (ringOnly)
                        {
                            List<DrawingEntity> parts = AnalysisGeometry.ToPolygonEntities(
                                ringOnly, resultLayerId, "MultiRingBuffer", $"{sourceName}:{label}:{dist:F2}");
                            foreach (DrawingEntity part in parts)
                            {
                                part.Attributes["buffer_m"] = dist.ToString("F3", Inv);
                                part.Attributes["ring"] = distances.IndexOf(dist).ToString(Inv);
                                entities.Add(part);
                                double area = DrawingGeometry.PolygonArea(part.Vertices);
                                rows.Add(new AnalysisResultRow
                                {
                                    Category = "Multi-ring",
                                    Name = $"{label} r={dist:F2}",
                                    Value = area.ToString("F3", Inv),
                                    Unit = "m²",
                                    Details = $"pierścień {dist:F2} m",
                                    EntityId = part.Id,
                                    NumericValue = area
                                });
                            }
                        }
                    }
                }
                finally
                {
                    previous?.Dispose();
                }
            }
        }

        string summary = entities.Count == 0
            ? $"Multi-ring: brak geometrii na „{sourceName}”."
            : $"Multi-ring ({string.Join("/", distances.Select(d => d.ToString("F1", Inv)))} m): {entities.Count} poligon(ów).";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult ExtractVertices(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int idx = 0;

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                foreach (MapVertex v in CollectVertices(geom))
                {
                    var e = new DrawingEntity
                    {
                        Kind = DrawingEntityKind.Point,
                        LayerId = resultLayerId,
                        Text = $"{label}:{idx}",
                        Vertices = [v],
                        Attributes =
                        {
                            ["source"] = label,
                            ["vertex"] = idx.ToString(Inv),
                            ["x"] = v.X.ToString("G17", Inv),
                            ["y"] = v.Y.ToString("G17", Inv)
                        }
                    };
                    entities.Add(e);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "Wierzchołki",
                        Name = e.Text ?? "",
                        Value = $"{v.X:F3};{v.Y:F3}",
                        Unit = "m",
                        Details = sourceName,
                        EntityId = e.Id,
                        NumericValue = idx
                    });
                    idx++;
                }
            }
        }

        string summary = $"Extract vertices: {entities.Count} punktów z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult PointsAlongGeometry(
        DrawingDocument document,
        string sourceLayerId,
        double stepMeters,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        if (!(stepMeters > 0) || !double.IsFinite(stepMeters))
            throw new ArgumentOutOfRangeException(nameof(stepMeters), "Krok musi być > 0.");

        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            if (src.Kind is DrawingEntityKind.Point or DrawingEntityKind.Text or DrawingEntityKind.Symbol)
                continue;

            List<MapVertex> samples = SamplePolyline(src.Vertices, stepMeters);
            string label = src.Text ?? src.Kind.ToString();
            for (int i = 0; i < samples.Count; i++)
            {
                MapVertex v = samples[i];
                var e = new DrawingEntity
                {
                    Kind = DrawingEntityKind.Point,
                    LayerId = resultLayerId,
                    Text = $"{label}@{i * stepMeters:F1}",
                    Vertices = [v],
                    Attributes =
                    {
                        ["chainage_m"] = (i * stepMeters).ToString("F3", Inv),
                        ["source"] = label
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "Punkty wzdłuż",
                    Name = e.Text ?? "",
                    Value = (i * stepMeters).ToString("F3", Inv),
                    Unit = "m",
                    Details = $"{v.X:F3};{v.Y:F3}",
                    EntityId = e.Id,
                    NumericValue = i * stepMeters
                });
            }
        }

        // linie z działek / ogr features bez entity polyline
        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                wkbGeometryType flat = Flatten(geom.GetGeometryType());
                if (flat is not (wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString))
                    continue;
                // already covered by entities if same layer; skip duplicates by checking empty entity match
            }
        }

        string summary = entities.Count == 0
            ? $"Points along: brak polilinii na „{sourceName}”."
            : $"Points along (krok {stepMeters:F2} m): {entities.Count} punktów.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult CreateRectGrid(
        double minX, double minY, double maxX, double maxY,
        double cellWidth, double cellHeight,
        string resultLayerId)
    {
        if (!(cellWidth > 0) || !(cellHeight > 0))
            throw new ArgumentOutOfRangeException(nameof(cellWidth), "Rozmiar komórki musi być > 0.");
        if (maxX <= minX || maxY <= minY)
            throw new ArgumentException("Zasięg siatki jest pusty.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int col = 0;
        for (double x = minX; x < maxX - 1e-9; x += cellWidth, col++)
        {
            int row = 0;
            for (double y = minY; y < maxY - 1e-9; y += cellHeight, row++)
            {
                double x1 = Math.Min(x + cellWidth, maxX);
                double y1 = Math.Min(y + cellHeight, maxY);
                var ring = new List<MapVertex>
                {
                    new(x, y), new(x1, y), new(x1, y1), new(x, y1)
                };
                var e = new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polygon,
                    LayerId = resultLayerId,
                    Text = $"C{col}R{row}",
                    Vertices = ring,
                    Attributes =
                    {
                        ["col"] = col.ToString(Inv),
                        ["row"] = row.ToString(Inv)
                    }
                };
                entities.Add(e);
                double area = DrawingGeometry.PolygonArea(ring);
                rows.Add(new AnalysisResultRow
                {
                    Category = "Siatka",
                    Name = e.Text,
                    Value = area.ToString("F3", Inv),
                    Unit = "m²",
                    EntityId = e.Id,
                    NumericValue = area
                });
            }
        }

        string summary = $"Create grid: {entities.Count} komórek ({cellWidth:F1}×{cellHeight:F1} m).";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult CreateGridFromLayer(
        DrawingDocument document,
        string sourceLayerId,
        double cellWidth,
        double cellHeight,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        var verts = new List<MapVertex>();
        foreach ((_, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(document, sourceLayerId, projectPoints))
        {
            using (geom)
                verts.AddRange(CollectVertices(geom));
        }

        if (!DrawingGeometry.TryGetExtent(verts, out double minX, out double minY, out double maxX, out double maxY))
            throw new InvalidOperationException("Brak zasięgu warstwy do siatki.");

        return CreateRectGrid(minX, minY, maxX, maxY, cellWidth, cellHeight, resultLayerId);
    }

    public static IReadOnlyList<AnalysisResultRow> DistanceMatrix(
        IReadOnlyList<SurveyPoint> points,
        int maxPoints = 200)
    {
        var parsed = new List<(string Nr, MapVertex V)>();
        foreach (SurveyPoint sp in points)
        {
            if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
            parsed.Add((sp.Number, v));
            if (parsed.Count >= maxPoints) break;
        }

        if (parsed.Count < 2)
            throw new InvalidOperationException("Distance matrix wymaga ≥2 punktów projektu.");

        var rows = new List<AnalysisResultRow>();
        for (int i = 0; i < parsed.Count; i++)
        for (int j = i + 1; j < parsed.Count; j++)
        {
            double dx = parsed[j].V.X - parsed[i].V.X;
            double dy = parsed[j].V.Y - parsed[i].V.Y;
            double d = Math.Sqrt(dx * dx + dy * dy);
            rows.Add(new AnalysisResultRow
            {
                Category = "Distance matrix",
                Name = $"{parsed[i].Nr}–{parsed[j].Nr}",
                Value = d.ToString("F3", Inv),
                Unit = "m",
                PointNumber = parsed[i].Nr,
                NumericValue = d
            });
        }

        return rows;
    }

    public static ToolboxResult JoinByNearest(
        DrawingDocument document,
        string targetLayerId,
        string joinLayerId,
        string resultLayerId,
        double maxDistanceMeters = double.PositiveInfinity,
        string attributePrefix = "near_")
    {
        AnalysisGeometry.EnsureGdal();
        string targetName = document.FindLayer(targetLayerId)?.Name ?? targetLayerId;
        string joinName = document.FindLayer(joinLayerId)?.Name ?? joinLayerId;

        var joinPts = new List<(MapVertex V, Dictionary<string, string> Attrs, string Label)>();
        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == joinLayerId))
        {
            if (e.Vertices.Count == 0) continue;
            MapVertex c = CentroidOf(e.Vertices);
            joinPts.Add((c, new Dictionary<string, string>(e.Attributes, StringComparer.OrdinalIgnoreCase),
                e.Text ?? e.Kind.ToString()));
        }

        if (joinPts.Count == 0)
            throw new InvalidOperationException($"Warstwa join „{joinName}” nie zawiera geometrii.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int joined = 0;

        foreach (DrawingEntity target in document.Entities.Where(e => e.LayerId == targetLayerId))
        {
            if (target.Vertices.Count == 0) continue;
            MapVertex tc = CentroidOf(target.Vertices);
            double best = double.PositiveInfinity;
            int bestIdx = -1;
            for (int i = 0; i < joinPts.Count; i++)
            {
                double dx = joinPts[i].V.X - tc.X;
                double dy = joinPts[i].V.Y - tc.Y;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d < best)
                {
                    best = d;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0 || best > maxDistanceMeters) continue;

            var clone = new DrawingEntity
            {
                Kind = target.Kind,
                LayerId = resultLayerId,
                Text = target.Text,
                Vertices = target.Vertices.Select(v => v.Clone()).ToList(),
                ObjectCode = target.ObjectCode
            };
            foreach (var kv in target.Attributes)
                clone.Attributes[kv.Key] = kv.Value;
            foreach (var kv in joinPts[bestIdx].Attrs)
                clone.Attributes[attributePrefix + kv.Key] = kv.Value;
            clone.Attributes[attributePrefix + "label"] = joinPts[bestIdx].Label;
            clone.Attributes[attributePrefix + "dist_m"] = best.ToString("F3", Inv);
            entities.Add(clone);
            joined++;
            rows.Add(new AnalysisResultRow
            {
                Category = "Join nearest",
                Name = target.Text ?? target.Kind.ToString(),
                Value = best.ToString("F3", Inv),
                Unit = "m",
                Details = $"→ {joinPts[bestIdx].Label}",
                EntityId = clone.Id,
                NumericValue = best
            });
        }

        string summary =
            $"Join by nearest („{targetName}”←„{joinName}”): {joined} obiekt(ów).";
        return new ToolboxResult(entities, rows, summary);
    }

    private static List<MapVertex> SamplePolyline(IReadOnlyList<MapVertex> verts, double step)
    {
        var result = new List<MapVertex>();
        if (verts.Count == 0) return result;
        result.Add(verts[0]);
        double remaining = step;
        for (int i = 1; i < verts.Count; i++)
        {
            double x0 = verts[i - 1].X, y0 = verts[i - 1].Y;
            double x1 = verts[i].X, y1 = verts[i].Y;
            double seg = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            if (seg < 1e-12) continue;
            double t = 0;
            while (remaining <= seg - t + 1e-12)
            {
                double u = (t + remaining) / seg;
                result.Add(new MapVertex(x0 + u * (x1 - x0), y0 + u * (y1 - y0)));
                t += remaining;
                remaining = step;
            }

            remaining -= (seg - t);
        }

        MapVertex last = verts[^1];
        if (result.Count == 0 ||
            Math.Abs(result[^1].X - last.X) > 1e-6 ||
            Math.Abs(result[^1].Y - last.Y) > 1e-6)
            result.Add(last);
        return result;
    }

    private static List<MapVertex> CollectVertices(Geometry geom)
    {
        var list = new List<MapVertex>();
        wkbGeometryType flat = Flatten(geom.GetGeometryType());
        if (flat is wkbGeometryType.wkbPoint)
        {
            list.Add(new MapVertex(geom.GetX(0), geom.GetY(0)));
            return list;
        }

        if (geom.GetGeometryCount() > 0 &&
            flat is not (wkbGeometryType.wkbLineString or wkbGeometryType.wkbLinearRing))
        {
            for (int i = 0; i < geom.GetGeometryCount(); i++)
                list.AddRange(CollectVertices(geom.GetGeometryRef(i)));
            return list;
        }

        int n = geom.GetPointCount();
        for (int i = 0; i < n; i++)
            list.Add(new MapVertex(geom.GetX(i), geom.GetY(i)));
        return list;
    }

    private static MapVertex CentroidOf(IReadOnlyList<MapVertex> verts)
    {
        double sx = 0, sy = 0;
        foreach (MapVertex v in verts)
        {
            sx += v.X;
            sy += v.Y;
        }

        return new MapVertex(sx / verts.Count, sy / verts.Count);
    }

    private static wkbGeometryType Flatten(wkbGeometryType type) =>
        (wkbGeometryType)((int)type & 0xFF);
}
