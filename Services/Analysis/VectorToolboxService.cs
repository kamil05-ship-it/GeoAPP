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

/// <summary>Dissolve, centroids, densify/simplify, multipart — narzędzia wektorowe (GIS Vector / Geometry).</summary>
public static class VectorToolboxService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const int DefaultQuadrantSegments = SpatialBufferService.DefaultQuadrantSegments;

    public readonly record struct ToolboxResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static ToolboxResult DissolveLayer(
        DrawingDocument document,
        string layerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;

        Geometry? united = null;
        int partCount = 0;
        foreach ((_, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(document, layerId, projectPoints))
        {
            using (geom)
            {
                wkbGeometryType flat = Flatten(geom.GetGeometryType());
                if (flat is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
                    continue;
                partCount++;
                if (united is null)
                    united = geom.Clone();
                else
                {
                    Geometry? next = united.Union(geom);
                    united.Dispose();
                    united = next;
                }
            }
        }

        if (united is null || united.IsEmpty())
        {
            string empty = $"Dissolve: brak poligonów na warstwie „{sourceName}”.";
            return new ToolboxResult([], [], empty);
        }

        using (united)
            return FinishPolygonOp(united, resultLayerId, "Dissolve", sourceName,
                $"Dissolve: 1 poligon z {partCount} części („{sourceName}”).", "Dissolve",
                $"scalał {partCount} obiekt(ów)");
    }

    public static ToolboxResult BufferDissolved(
        DrawingDocument document,
        string layerId,
        double distanceMeters,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null,
        int quadrantSegments = DefaultQuadrantSegments,
        SpatialBufferService.BufferSide side = SpatialBufferService.BufferSide.Both)
    {
        if (distanceMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(distanceMeters), "Odległość bufora musi być > 0.");

        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;

        Geometry? united = null;
        int buffered = 0;
        foreach ((_, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(document, layerId, projectPoints))
        {
            using (geom)
            {
                Geometry? bufferedGeom = SpatialBufferService.BufferGeometry(
                    geom, distanceMeters, quadrantSegments, side, out _);
                if (bufferedGeom is null || bufferedGeom.IsEmpty())
                {
                    bufferedGeom?.Dispose();
                    continue;
                }

                buffered++;
                if (united is null)
                    united = bufferedGeom;
                else
                {
                    Geometry? next = united.Union(bufferedGeom);
                    united.Dispose();
                    bufferedGeom.Dispose();
                    united = next;
                }
            }
        }

        string sideLabel = side switch
        {
            SpatialBufferService.BufferSide.Left => "lewa",
            SpatialBufferService.BufferSide.Right => "prawa",
            _ => "dwustronny"
        };

        if (united is null || united.IsEmpty())
        {
            string empty =
                $"Bufor rozpuszczony ({distanceMeters:F2} m, {sideLabel}): brak geometrii na „{sourceName}”.";
            united?.Dispose();
            return new ToolboxResult([], [], empty);
        }

        using (united)
            return FinishPolygonOp(united, resultLayerId, "BufferDissolve", sourceName,
                $"Bufor rozpuszczony {distanceMeters:F2} m ({sideLabel}): 1 poligon z {buffered} buforów („{sourceName}”).",
                "Bufor dissolve",
                $"r={distanceMeters:F2} m; strona={sideLabel}; źródeł={buffered}");
    }

    public static ToolboxResult Centroids(
        DrawingDocument document,
        string layerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(document, layerId, projectPoints))
        {
            using (geom)
            {
                using Geometry? c = geom.Centroid();
                if (c is null || c.IsEmpty()) continue;
                DrawingEntity? pt = PointEntityFromOgr(c, resultLayerId, "Centroid", $"{sourceName}:{label}");
                if (pt is null) continue;
                entities.Add(pt);
                double x = c.GetX(0), y = c.GetY(0);
                rows.Add(new AnalysisResultRow
                {
                    Category = "Centroid",
                    Name = label,
                    Value = $"({x:F3}, {y:F3})",
                    Unit = "m",
                    Details = $"źródło: {sourceName}",
                    EntityId = pt.Id,
                    NumericValue = x
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Centroidy: brak obiektów na „{sourceName}”."
            : $"Centroidy: {entities.Count} punkt(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    /// <summary>
    /// Pole niedostępności ( / pole niedostępności — wzorzec funkcji): punkt w poligonie
    /// maksymalizujący min. odległość do granicy. Własna siatka + lokalne doprecyzowanie, nie port 1:1.
    /// </summary>
    public static ToolboxResult PolesOfInaccessibility(
        DrawingDocument document,
        string layerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null,
        int gridResolution = 24)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        int res = Math.Clamp(gridResolution, 8, 64);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(document, layerId, projectPoints))
        {
            using (geom)
            {
                wkbGeometryType flat = Flatten(geom.GetGeometryType());
                if (flat is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
                    continue;

                if (!TryPoleOfInaccessibility(geom, res, out double px, out double py, out double radius))
                    continue;

                var pt = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [new MapVertex(px, py)],
                    ObjectCode = "ANALIZA_POLE",
                    Attributes =
                    {
                        ["analysis"] = "PoleNiedostepnosci",
                        ["source"] = $"{sourceName}:{label}",
                        ["radius_m"] = radius.ToString("F3", Inv)
                    }
                };
                entities.Add(pt);
                rows.Add(new AnalysisResultRow
                {
                    Category = "Pole niedostępności",
                    Name = label,
                    Value = $"({px:F3}, {py:F3})",
                    Unit = "m",
                    Details = $"r_max={radius:F3} m; siatka={res}",
                    EntityId = pt.Id,
                    NumericValue = radius
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Pola niedostępności: brak poligonów na „{sourceName}”."
            : $"Pola niedostępności: {entities.Count} punkt(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    private static bool TryPoleOfInaccessibility(
        Geometry geom, int resolution, out double bestX, out double bestY, out double bestR)
    {
        bestX = bestY = bestR = 0;
        List<List<MapVertex>> rings = AnalysisGeometry.ExtractPolygonRings(geom);
        if (rings.Count == 0) return false;
        double minX = rings.SelectMany(r => r).Min(v => v.X);
        double maxX = rings.SelectMany(r => r).Max(v => v.X);
        double minY = rings.SelectMany(r => r).Min(v => v.Y);
        double maxY = rings.SelectMany(r => r).Max(v => v.Y);
        double w = maxX - minX, h = maxY - minY;
        if (w < 1e-9 || h < 1e-9) return false;

        double stepX = w / resolution;
        double stepY = h / resolution;
        bool found = false;

        for (int iy = 0; iy <= resolution; iy++)
        for (int ix = 0; ix <= resolution; ix++)
        {
            double x = minX + ix * stepX;
            double y = minY + iy * stepY;
            using var probe = new Geometry(wkbGeometryType.wkbPoint);
            probe.AddPoint_2D(x, y);
            if (!geom.Contains(probe)) continue;

            double dist = DistanceToBoundary(geom, x, y);
            if (!found || dist > bestR)
            {
                found = true;
                bestR = dist;
                bestX = x;
                bestY = y;
            }
        }

        if (!found) return false;

        // Lokalne doprecyzowanie wokół najlepszego węzła.
        double fine = Math.Min(stepX, stepY) * 0.5;
        for (int pass = 0; pass < 3; pass++)
        {
            double cx = bestX, cy = bestY;
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                double x = cx + dx * fine;
                double y = cy + dy * fine;
                using var probe = new Geometry(wkbGeometryType.wkbPoint);
                probe.AddPoint_2D(x, y);
                if (!geom.Contains(probe)) continue;
                double dist = DistanceToBoundary(geom, x, y);
                if (dist > bestR)
                {
                    bestR = dist;
                    bestX = x;
                    bestY = y;
                }
            }

            fine *= 0.5;
        }

        return bestR > 0;
    }

    /// <summary>Min. odległość punktu wewnętrznego do zewnętrznego pierścienia poligonu.</summary>
    private static double DistanceToBoundary(Geometry polygon, double x, double y)
    {
        double best = double.PositiveInfinity;
        wkbGeometryType flat = Flatten(polygon.GetGeometryType());
        if (flat == wkbGeometryType.wkbMultiPolygon)
        {
            for (int i = 0; i < polygon.GetGeometryCount(); i++)
                best = Math.Min(best, DistanceToBoundary(polygon.GetGeometryRef(i), x, y));
            return double.IsInfinity(best) ? 0 : best;
        }

        if (flat != wkbGeometryType.wkbPolygon || polygon.GetGeometryCount() < 1)
            return 0;

        Geometry ring = polygon.GetGeometryRef(0);
        int n = ring.GetPointCount();
        if (n < 2) return 0;

        var p = new MapVertex(x, y);
        for (int i = 0; i < n - 1; i++)
        {
            var a = new MapVertex(ring.GetX(i), ring.GetY(i));
            var b = new MapVertex(ring.GetX(i + 1), ring.GetY(i + 1));
            MapVertex proj = DrawingGeometry.ProjectPointOntoSegment(p, a, b);
            best = Math.Min(best, DrawingGeometry.Distance(p, proj));
        }

        return double.IsInfinity(best) ? 0 : best;
    }

    public static ToolboxResult DensifyLayer(
        DrawingDocument document,
        string layerId,
        double maxSegmentMeters,
        string resultLayerId)
    {
        if (maxSegmentMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxSegmentMeters), "Maks. odcinek musi być > 0.");

        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        return TransformLinearEntities(document, layerId, resultLayerId, sourceName, "Densify",
            e => DensifyEntity(e, maxSegmentMeters),
            (_, verts) => $"max_seg={maxSegmentMeters:F3} m; wierzchołki={verts.Count}");
    }

    public static ToolboxResult SimplifyLayer(
        DrawingDocument document,
        string layerId,
        double toleranceMeters,
        string resultLayerId)
    {
        if (toleranceMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(toleranceMeters), "Tolerancja musi być > 0.");

        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        return TransformLinearEntities(document, layerId, resultLayerId, sourceName, "Simplify",
            e => GeometrySimplify.SimplifyEntity(e, toleranceMeters),
            (_, verts) => $"tol={toleranceMeters:F3} m; wierzchołki={verts.Count}");
    }

    public static ToolboxResult MultipartToSingleparts(
        DrawingDocument document,
        string layerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int sourceFeatures = 0;
        int parts = 0;

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
        {
            if (!TryExplodeEntity(e, resultLayerId, "Singlepart", entities, rows, ref parts)) continue;
            sourceFeatures++;
        }

        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId))
        {
            sourceFeatures++;
            using Geometry? g = AnalysisGeometry.ParcelToOgr(p);
            string label = string.IsNullOrWhiteSpace(p.Number) ? "działka" : p.Number;
            parts += AppendRingsAsEntities(g, resultLayerId, "Singlepart", label, entities, rows,
                $"parcel={p.Number}");
        }

        _ = projectPoints;

        string summary = parts == 0
            ? $"Rozbicie multipart: brak geometrii na „{sourceName}”."
            : $"Rozbicie multipart: {parts} części z {sourceFeatures} obiektów („{sourceName}”).";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult SinglepartsToMultipart(
        DrawingDocument document,
        string layerId,
        string resultLayerId)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;

        var polygonEntities = document.Entities
            .Where(e => e.LayerId == layerId &&
                        e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle &&
                        e.Vertices.Count >= 3)
            .ToList();

        var groups = polygonEntities.GroupBy(e => e.ObjectCode ?? e.Id);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (IGrouping<string, DrawingEntity> group in groups)
        {
            Geometry? united = null;
            string key = group.Key;
            foreach (DrawingEntity e in group)
            {
                using Geometry? g = AnalysisGeometry.EntityToOgr(e);
                if (g is null) continue;
                if (united is null)
                    united = g.Clone();
                else
                {
                    Geometry? next = united.Union(g);
                    united.Dispose();
                    united = next;
                }
            }

            if (united is null || united.IsEmpty())
                continue;

            using (united)
            {
                List<DrawingEntity> parts = AnalysisGeometry.ToPolygonEntities(
                    united, resultLayerId, "Multipart", $"{sourceName}:{key}");
                foreach (DrawingEntity part in parts)
                {
                    DrawingEntity first = group.First();
                    part.ObjectCode = first.ObjectCode ?? part.ObjectCode;
                    part.Attributes["object_code"] = key;
                    part.Attributes["multipart"] = "true";
                    entities.Add(part);
                    double area = DrawingGeometry.PolygonArea(part.Vertices);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "Multipart",
                        Name = key,
                        Value = area.ToString("F3", Inv),
                        Unit = "m²",
                        Details = $"grupa={group.Count()}; wierzchołki={part.Vertices.Count}",
                        EntityId = part.Id,
                        NumericValue = area
                    });
                }
            }
        }

        string summary = entities.Count == 0
            ? $"Scalanie multipart: brak poligonów na „{sourceName}”."
            : $"Scalanie multipart: {entities.Count} poligon(ów) z {groups.Count()} grup („{sourceName}”).";
        return new ToolboxResult(entities, rows, summary);
    }

    private static ToolboxResult TransformLinearEntities(
        DrawingDocument document,
        string layerId,
        string resultLayerId,
        string sourceName,
        string operation,
        Func<DrawingEntity, DrawingEntity> transform,
        Func<string, IReadOnlyList<MapVertex>, string> detailsFor)
    {
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
        {
            if (e.Vertices.Count < 2) continue;
            if (e.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Polygon
                or DrawingEntityKind.Rectangle or DrawingEntityKind.Dimension))
                continue;

            DrawingEntity outEntity = transform(e);
            outEntity.LayerId = resultLayerId;
            outEntity.ObjectCode ??= "ANALIZA_" + operation.ToUpperInvariant();
            outEntity.Attributes["analysis"] = operation;
            outEntity.Attributes["source"] = e.Text ?? e.ObjectCode ?? e.Kind.ToString();
            entities.Add(outEntity);

            double len = e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle
                ? DrawingGeometry.PolygonPerimeter(outEntity.Vertices)
                : DrawingGeometry.PolylineLength(outEntity.Vertices);
            string label = e.Text ?? e.ObjectCode ?? e.Kind.ToString();
            rows.Add(new AnalysisResultRow
            {
                Category = operation,
                Name = label,
                Value = len.ToString("F3", Inv),
                Unit = "m",
                Details = detailsFor(label, outEntity.Vertices),
                EntityId = outEntity.Id,
                NumericValue = len
            });
        }

        string summary = entities.Count == 0
            ? $"{operation}: brak geometrii liniowej na „{sourceName}”."
            : $"{operation}: {entities.Count} obiekt(ów) na „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    private static DrawingEntity DensifyEntity(DrawingEntity entity, double maxSegmentMeters)
    {
        DrawingEntity clone = entity.Clone();
        clone.Id = Guid.NewGuid().ToString("N");
        bool closed = entity.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle;
        if (closed && clone.Vertices.Count >= 3)
        {
            var ring = clone.Vertices.ToList();
            if (DrawingGeometry.Distance(ring[0], ring[^1]) > 1e-6)
                ring.Add(ring[0].Clone());
            clone.Vertices = GeometrySimplify.Densify(ring, maxSegmentMeters);
            if (clone.Vertices.Count > 1 &&
                DrawingGeometry.Distance(clone.Vertices[0], clone.Vertices[^1]) < 1e-6)
                clone.Vertices.RemoveAt(clone.Vertices.Count - 1);
        }
        else if (clone.Vertices.Count >= 2)
            clone.Vertices = GeometrySimplify.Densify(clone.Vertices, maxSegmentMeters);
        return clone;
    }

    private static bool TryExplodeEntity(
        DrawingEntity source,
        string resultLayerId,
        string operation,
        List<DrawingEntity> entities,
        List<AnalysisResultRow> rows,
        ref int partCount)
    {
        using Geometry? g = AnalysisGeometry.EntityToOgr(source);
        if (g is null) return false;
        string label = source.Text ?? source.ObjectCode ?? source.Kind.ToString();
        int added = AppendRingsAsEntities(g, resultLayerId, operation, label, entities, rows,
            $"kind={source.Kind}");
        if (added == 0 && source.Vertices.Count >= 2)
        {
            partCount++;
            var clone = source.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["part"] = "1";
            entities.Add(clone);
            rows.Add(ResultRowForEntity(operation, label, clone));
            return true;
        }

        partCount += added;
        return added > 0;
    }

    private static int AppendRingsAsEntities(
        Geometry? geometry,
        string resultLayerId,
        string operation,
        string label,
        List<DrawingEntity> entities,
        List<AnalysisResultRow> rows,
        string extraDetails)
    {
        if (geometry is null || geometry.IsEmpty()) return 0;
        wkbGeometryType flat = Flatten(geometry.GetGeometryType());
        if (flat is wkbGeometryType.wkbPoint or wkbGeometryType.wkbMultiPoint or
            wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString)
        {
            return 0;
        }

        int count = 0;
        foreach (List<MapVertex> ring in AnalysisGeometry.ExtractPolygonRings(geometry))
        {
            count++;
            double area = DrawingGeometry.PolygonArea(ring);
            var entity = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = ring.Select(v => v.Clone()).ToList(),
                ObjectCode = "ANALIZA_" + operation.ToUpperInvariant(),
                Attributes =
                {
                    ["analysis"] = operation,
                    ["source"] = label,
                    ["part"] = count.ToString(Inv),
                    ["area_m2"] = area.ToString("F3", Inv)
                }
            };
            entities.Add(entity);
            rows.Add(new AnalysisResultRow
            {
                Category = operation,
                Name = $"{label} [{count}]",
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                Details = $"{extraDetails}; wierzchołki={ring.Count}",
                EntityId = entity.Id,
                NumericValue = area
            });
        }

        return count;
    }

    private static ToolboxResult FinishPolygonOp(
        Geometry united,
        string resultLayerId,
        string operation,
        string sourceName,
        string summary,
        string category,
        string detailsSuffix)
    {
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        List<DrawingEntity> parts = AnalysisGeometry.ToPolygonEntities(united, resultLayerId, operation, sourceName);
        foreach (DrawingEntity part in parts)
        {
            entities.Add(part);
            double area = DrawingGeometry.PolygonArea(part.Vertices);
            rows.Add(new AnalysisResultRow
            {
                Category = category,
                Name = sourceName,
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                Details = $"{detailsSuffix}; wierzchołki={part.Vertices.Count}",
                EntityId = part.Id,
                NumericValue = area
            });
        }

        if (entities.Count == 0)
            summary = $"{category}: brak wyniku.";
        return new ToolboxResult(entities, rows, summary);
    }

    private static DrawingEntity? PointEntityFromOgr(Geometry point, string layerId, string operation, string source)
    {
        if (point.GetPointCount() < 1) return null;
        double x = point.GetX(0), y = point.GetY(0);
        return new DrawingEntity
        {
            LayerId = layerId,
            Kind = DrawingEntityKind.Point,
            Vertices = [new MapVertex(x, y)],
            ObjectCode = "ANALIZA_" + operation.ToUpperInvariant(),
            Attributes =
            {
                ["analysis"] = operation,
                ["source"] = source,
                ["x"] = x.ToString("F3", Inv),
                ["y"] = y.ToString("F3", Inv)
            }
        };
    }

    private static AnalysisResultRow ResultRowForEntity(string operation, string label, DrawingEntity entity) =>
        new()
        {
            Category = operation,
            Name = label,
            Value = entity.Kind.ToString(),
            Unit = "",
            Details = $"wierzchołki={entity.Vertices.Count}",
            EntityId = entity.Id
        };

    private static wkbGeometryType Flatten(wkbGeometryType type) =>
        (wkbGeometryType)((int)type & 0xFF);
}