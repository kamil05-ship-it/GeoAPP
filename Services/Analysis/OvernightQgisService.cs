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
/// Overnight fala A — dodatkowe narzędzia QGIS-parity (nie duplikuje Phase2/6/Wrap-up/Phase9).
/// Własna implementacja C# + OGR.
/// </summary>
public static class OvernightQgisService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const int HexSegments = 6;

    public readonly record struct ToolboxResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public readonly record struct MorphResult(
        HeightGrid Tri,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    // ── 1. Hex grid ────────────────────────────────────────────────────────

    public static ToolboxResult CreateHexGrid(
        double minX, double minY, double maxX, double maxY,
        double hexSizeMeters,
        string resultLayerId)
    {
        if (hexSizeMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(hexSizeMeters));
        if (maxX <= minX || maxY <= minY)
            throw new InvalidOperationException("Zasięg siatki heksagonalnej jest pusty.");

        // Flat-top hex: width = 2*r, height = √3*r, horizontal step = 1.5*r, vertical = √3*r
        double r = hexSizeMeters;
        double h = Math.Sqrt(3.0) * r;
        double stepX = 1.5 * r;
        double stepY = h;

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int col = 0;
        for (double cx = minX; cx <= maxX + r; cx += stepX, col++)
        {
            double y0 = minY + ((col & 1) == 0 ? 0 : stepY * 0.5);
            int row = 0;
            for (double cy = y0; cy <= maxY + h; cy += stepY, row++)
            {
                var ring = new List<MapVertex>(7);
                for (int i = 0; i < HexSegments; i++)
                {
                    double a = Math.PI / 180.0 * (60.0 * i);
                    ring.Add(new MapVertex(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
                }

                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = ring,
                    Text = $"H{col}_{row}",
                    ObjectCode = "HEX_GRID",
                    Attributes =
                    {
                        ["analysis"] = "HexGrid",
                        ["col"] = col.ToString(Inv),
                        ["row"] = row.ToString(Inv),
                        ["size_m"] = r.ToString("F3", Inv)
                    }
                };
                entities.Add(e);
                double area = DrawingGeometry.PolygonArea(ring);
                rows.Add(new AnalysisResultRow
                {
                    Category = "Siatka hex",
                    Name = e.Text,
                    Value = area.ToString("F3", Inv),
                    Unit = "m²",
                    EntityId = e.Id,
                    NumericValue = area
                });
            }
        }

        string summary = $"Siatka heksagonalna: {entities.Count} komórek (r={r:F2} m).";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult CreateHexGridFromLayer(
        DrawingDocument document,
        string sourceLayerId,
        double hexSizeMeters,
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
            throw new InvalidOperationException("Brak zasięgu warstwy do siatki heksagonalnej.");

        return CreateHexGrid(minX, minY, maxX, maxY, hexSizeMeters, resultLayerId);
    }

    // ── 2. TRI ─────────────────────────────────────────────────────────────

    /// <summary>Terrain Ruggedness Index (Riley) — RMS różnic sąsiadów w oknie 3×3.</summary>
    public static MorphResult ComputeTri(HeightGrid dem)
    {
        if (dem.Columns < 3 || dem.Rows < 3)
            throw new InvalidOperationException("TRI wymaga siatki ≥3×3.");

        var vals = new double[dem.Rows, dem.Columns];
        var has = new bool[dem.Rows, dem.Columns];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        int count = 0;

        for (int r = 0; r < dem.Rows; r++)
        for (int c = 0; c < dem.Columns; c++)
        {
            if (!dem.HasValue[r, c]) continue;
            double center = dem.Values[r, c];
            double sumSq = 0;
            int n = 0;
            for (int dr = -1; dr <= 1; dr++)
            for (int dc = -1; dc <= 1; dc++)
            {
                if (dr == 0 && dc == 0) continue;
                int rr = r + dr, cc = c + dc;
                if (rr < 0 || cc < 0 || rr >= dem.Rows || cc >= dem.Columns) continue;
                if (!dem.HasValue[rr, cc]) continue;
                double d = dem.Values[rr, cc] - center;
                sumSq += d * d;
                n++;
            }

            if (n == 0) continue;
            double tri = Math.Sqrt(sumSq);
            vals[r, c] = tri;
            has[r, c] = true;
            count++;
            if (tri < min) min = tri;
            if (tri > max) max = tri;
        }

        if (count == 0)
            throw new InvalidOperationException("TRI: brak komórek z sąsiadami.");

        var grid = new HeightGrid
        {
            OriginX = dem.OriginX,
            OriginY = dem.OriginY,
            CellSize = dem.CellSize,
            Columns = dem.Columns,
            Rows = dem.Rows,
            Values = vals,
            HasValue = has,
            MinH = min,
            MaxH = max,
            Source = $"TRI from {dem.Source}"
        };

        var rows = new List<AnalysisResultRow>
        {
            Row("TRI", "Min", min),
            Row("TRI", "Max", max),
            new()
            {
                Category = "TRI",
                Name = "Komórki",
                Value = count.ToString(Inv),
                NumericValue = count
            }
        };

        string summary = $"TRI [{min:F3}…{max:F3}] (n={count}).";
        return new MorphResult(grid, rows, summary);
    }

    // ── 3. Hub lines ───────────────────────────────────────────────────────

    public static ToolboxResult HubLines(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;

        var hubs = new List<(string Label, MapVertex Hub, string FeatureLabel)>();
        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                using Geometry? c = geom.Centroid();
                if (c is null || c.IsEmpty()) continue;
                hubs.Add((label, new MapVertex(c.GetX(0), c.GetY(0)), label));
            }
        }

        if (hubs.Count == 0)
            return new ToolboxResult([], [], $"Linie hub: brak obiektów na „{sourceName}”.");

        double meanX = hubs.Average(h => h.Hub.X);
        double meanY = hubs.Average(h => h.Hub.Y);
        var center = new MapVertex(meanX, meanY);

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach ((string label, MapVertex hub, _) in hubs)
        {
            double dx = hub.X - center.X, dy = hub.Y - center.Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [center.Clone(), hub.Clone()],
                Text = label,
                ObjectCode = "HUB_LINE",
                Attributes =
                {
                    ["analysis"] = "HubLines",
                    ["dist_m"] = dist.ToString("F3", Inv),
                    ["source"] = sourceName
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "Hub",
                Name = label,
                Value = dist.ToString("F3", Inv),
                Unit = "m",
                Details = $"→ ({hub.X:F2},{hub.Y:F2})",
                EntityId = e.Id,
                NumericValue = dist
            });
        }

        // Punkt środka jako hub
        entities.Add(new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Point,
            Vertices = [center.Clone()],
            Text = "HUB",
            ObjectCode = "HUB_CENTER",
            Attributes = { ["analysis"] = "HubLines" }
        });

        string summary =
            $"Linie hub: {hubs.Count} połączeń do środka ({meanX:F2},{meanY:F2}) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── 4. Split with lines ────────────────────────────────────────────────

    public static ToolboxResult SplitWithLines(
        DrawingDocument document,
        string inputLayerId,
        string bladeLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string inName = document.FindLayer(inputLayerId)?.Name ?? inputLayerId;
        string bladeName = document.FindLayer(bladeLayerId)?.Name ?? bladeLayerId;

        var blades = new List<Geometry>();
        foreach ((_, Geometry g) in AnalysisGeometry.EnumerateLayerFeatures(document, bladeLayerId, projectPoints))
        {
            wkbGeometryType t = Flatten(g.GetGeometryType());
            if (t is wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString)
                blades.Add(g);
            else
                g.Dispose();
        }

        if (blades.Count == 0)
        {
            foreach (Geometry b in blades) b.Dispose();
            throw new InvalidOperationException($"Warstwa ostrzy „{bladeName}” nie zawiera linii.");
        }

        Geometry? bladeUnion = null;
        try
        {
            foreach (Geometry b in blades)
            {
                if (bladeUnion is null) bladeUnion = b.Clone();
                else
                {
                    Geometry? next = bladeUnion.Union(b);
                    bladeUnion.Dispose();
                    bladeUnion = next;
                }
            }
        }
        finally
        {
            foreach (Geometry b in blades) b.Dispose();
        }

        if (bladeUnion is null || bladeUnion.IsEmpty())
            throw new InvalidOperationException("Brak geometrii ostrzy do podziału.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        using (bladeUnion)
        {
            foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                         document, inputLayerId, projectPoints))
            {
                using (geom)
                {
                    wkbGeometryType t = Flatten(geom.GetGeometryType());
                    if (t is wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString)
                        SplitLineFeature(geom, bladeUnion, resultLayerId, label, entities, rows);
                    else if (t is wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon)
                        SplitPolygonFeature(geom, bladeUnion, resultLayerId, label, entities, rows);
                }
            }
        }

        string summary = entities.Count == 0
            ? $"Podział liniami: brak wyniku („{inName}” × „{bladeName}”)."
            : $"Podział liniami: {entities.Count} części („{inName}” × „{bladeName}”).";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── 5. Affine ──────────────────────────────────────────────────────────

    public static ToolboxResult AffineTransform(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        double dx, double dy,
        double angleDeg,
        double scale,
        double? pivotX = null,
        double? pivotY = null,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        if (scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double rad = angleDeg * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);

        var srcPts = new List<MapVertex>();
        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == sourceLayerId))
            srcPts.AddRange(e.Vertices);
        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == sourceLayerId))
            srcPts.AddRange(p.Vertices);

        double px = pivotX ?? (srcPts.Count == 0 ? 0 : srcPts.Average(v => v.X));
        double py = pivotY ?? (srcPts.Count == 0 ? 0 : srcPts.Average(v => v.Y));

        MapVertex Xform(MapVertex v)
        {
            double x = v.X - px, y = v.Y - py;
            double xr = scale * (x * cos - y * sin);
            double yr = scale * (x * sin + y * cos);
            return new MapVertex(xr + px + dx, yr + py + dy);
        }

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count == 0) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(Xform).ToList();
            if (clone.Radius is double r)
                clone.Radius = r * scale;
            clone.Attributes["analysis"] = "Affine";
            clone.Attributes["dx"] = dx.ToString("F3", Inv);
            clone.Attributes["dy"] = dy.ToString("F3", Inv);
            clone.Attributes["angle_deg"] = angleDeg.ToString("F3", Inv);
            clone.Attributes["scale"] = scale.ToString("F6", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "Affine",
                Name = src.Text ?? src.Kind.ToString(),
                Value = scale.ToString("F3", Inv),
                Unit = "×",
                Details = $"Δ=({dx:F2},{dy:F2}) θ={angleDeg:F1}°",
                EntityId = clone.Id,
                NumericValue = scale
            });
        }

        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == sourceLayerId))
        {
            if (p.Vertices.Count < 3) continue;
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = p.Vertices.Select(Xform).ToList(),
                Text = p.Number,
                ObjectCode = "AFFINE_PARCEL",
                Attributes = { ["analysis"] = "Affine", ["parcel"] = p.Number }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "Affine",
                Name = p.Number,
                Value = DrawingGeometry.PolygonArea(e.Vertices).ToString("F3", Inv),
                Unit = "m²",
                EntityId = e.Id
            });
        }

        // Punkty projektu na warstwie punktów
        if (document.FindLayer(sourceLayerId)?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                MapVertex t = Xform(v);
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [t],
                    Text = sp.Number,
                    ObjectCode = "AFFINE_PT",
                    Attributes = { ["analysis"] = "Affine" }
                };
                entities.Add(e);
            }
        }

        string summary = entities.Count == 0
            ? $"Affine: brak obiektów na „{sourceName}”."
            : $"Affine: {entities.Count} obiekt(ów) Δ=({dx:F2},{dy:F2}) θ={angleDeg:F1}° s={scale:F3}.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── 6. Convex hull ─────────────────────────────────────────────────────

    public static ToolboxResult ConvexHull(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        using Geometry? collected = AnalysisGeometry.CollectLayerGeometries(document, sourceLayerId, projectPoints);
        if (collected is null || collected.IsEmpty())
            return new ToolboxResult([], [], $"Otoczka wypukła: brak geometrii na „{sourceName}”.");

        using Geometry? hull = collected.ConvexHull();
        if (hull is null || hull.IsEmpty())
            return new ToolboxResult([], [], "Otoczka wypukła: wynik pusty.");

        List<DrawingEntity> entities = AnalysisGeometry.ToPolygonEntities(hull, resultLayerId, "ConvexHull", sourceName);
        var rows = entities.Select(e => new AnalysisResultRow
        {
            Category = "ConvexHull",
            Name = e.Text ?? "hull",
            Value = DrawingGeometry.PolygonArea(e.Vertices).ToString("F3", Inv),
            Unit = "m²",
            EntityId = e.Id,
            NumericValue = DrawingGeometry.PolygonArea(e.Vertices)
        }).ToList();

        string summary = $"Otoczka wypukła: {entities.Count} poligon(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── 7. Minimum enclosing circle ────────────────────────────────────────

    public static ToolboxResult MinimumEnclosingCircle(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                List<MapVertex> pts = CollectVertices(geom);
                if (pts.Count == 0) continue;
                var (center, radius) = SmallestCircle(pts);
                if (radius < 0) continue;

                var ring = new List<MapVertex>();
                const int segs = 64;
                for (int i = 0; i < segs; i++)
                {
                    double a = 2 * Math.PI * i / segs;
                    ring.Add(new MapVertex(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a)));
                }

                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = ring,
                    Text = label,
                    ObjectCode = "MIN_CIRCLE",
                    Attributes =
                    {
                        ["analysis"] = "MinCircle",
                        ["radius_m"] = radius.ToString("F3", Inv),
                        ["cx"] = center.X.ToString("F3", Inv),
                        ["cy"] = center.Y.ToString("F3", Inv)
                    }
                };
                entities.Add(e);
                entities.Add(new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [center.Clone()],
                    Text = label + "_C",
                    ObjectCode = "MIN_CIRCLE_C",
                    Attributes = { ["analysis"] = "MinCircle" }
                });
                rows.Add(new AnalysisResultRow
                {
                    Category = "MinCircle",
                    Name = label,
                    Value = radius.ToString("F3", Inv),
                    Unit = "m",
                    Details = $"śr=({center.X:F2},{center.Y:F2})",
                    EntityId = e.Id,
                    NumericValue = radius
                });
            }
        }

        string summary = entities.Count == 0
            ? "Min. okrąg: brak obiektów."
            : $"Min. okrąg opisany: {rows.Count} obiekt(ów).";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── 8. Polygon → lines ─────────────────────────────────────────────────

    public static ToolboxResult PolygonToLines(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                wkbGeometryType t = Flatten(geom.GetGeometryType());
                if (t is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
                    continue;

                using Geometry? boundary = geom.GetBoundary();
                if (boundary is null || boundary.IsEmpty()) continue;
                AppendLineGeometries(boundary, resultLayerId, "PolygonToLines", label, entities, rows);
            }
        }

        string summary = entities.Count == 0
            ? $"Poligon→linie: brak poligonów na „{sourceName}”."
            : $"Poligon→linie: {entities.Count} linii z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── 9. Lines → polygons ────────────────────────────────────────────────

    public static ToolboxResult LinesToPolygons(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                wkbGeometryType t = Flatten(geom.GetGeometryType());
                if (t is not (wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString))
                    continue;

                List<MapVertex> pts = CollectLinePoints(geom);
                if (pts.Count < 3) continue;

                // Zamknij pierścień jeśli końce blisko
                if (Dist(pts[0], pts[^1]) > 1e-6)
                    pts.Add(pts[0].Clone());
                if (pts.Count < 4) continue;

                var ring = pts.Take(pts.Count - 1).Select(v => v.Clone()).ToList();
                if (ring.Count < 3) continue;
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = ring,
                    Text = label,
                    ObjectCode = "LINES_TO_POLY",
                    Attributes = { ["analysis"] = "LinesToPolygons", ["source"] = sourceName }
                };
                entities.Add(e);
                double area = DrawingGeometry.PolygonArea(ring);
                rows.Add(new AnalysisResultRow
                {
                    Category = "LinesToPolygons",
                    Name = label,
                    Value = area.ToString("F3", Inv),
                    Unit = "m²",
                    EntityId = e.Id,
                    NumericValue = area
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Linie→poligony: brak zamkniętych linii na „{sourceName}”."
            : $"Linie→poligony: {entities.Count} poligon(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── 10. Line intersections ─────────────────────────────────────────────

    public static ToolboxResult LineIntersections(
        DrawingDocument document,
        string layerAId,
        string layerBId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string nameA = document.FindLayer(layerAId)?.Name ?? layerAId;
        string nameB = document.FindLayer(layerBId)?.Name ?? layerBId;

        var linesA = CollectLineGeoms(document, layerAId, projectPoints);
        var linesB = CollectLineGeoms(document, layerBId, projectPoints);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        var seen = new HashSet<string>();

        try
        {
            for (int i = 0; i < linesA.Count; i++)
            for (int j = 0; j < linesB.Count; j++)
            {
                using Geometry? inter = linesA[i].Intersection(linesB[j]);
                if (inter is null || inter.IsEmpty()) continue;
                AppendPointGeometries(inter, resultLayerId, "LineIntersect", $"{nameA}∩{nameB}", entities, rows, seen);
            }
        }
        finally
        {
            foreach (Geometry g in linesA) g.Dispose();
            foreach (Geometry g in linesB) g.Dispose();
        }

        string summary = entities.Count == 0
            ? $"Skrzyżowania: brak („{nameA}” × „{nameB}”)."
            : $"Skrzyżowania linii: {entities.Count} punkt(ów) („{nameA}” × „{nameB}”).";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── 11. Boundary ───────────────────────────────────────────────────────

    public static ToolboxResult Boundary(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                using Geometry? b = geom.GetBoundary();
                if (b is null || b.IsEmpty()) continue;
                wkbGeometryType t = Flatten(b.GetGeometryType());
                if (t is wkbGeometryType.wkbPoint or wkbGeometryType.wkbMultiPoint)
                    AppendPointGeometries(b, resultLayerId, "Boundary", label, entities, rows, null);
                else
                    AppendLineGeometries(b, resultLayerId, "Boundary", label, entities, rows);
            }
        }

        string summary = entities.Count == 0
            ? $"Granica: brak wyniku na „{sourceName}”."
            : $"Granica geometrii: {entities.Count} obiekt(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── 12. Reverse lines ──────────────────────────────────────────────────

    public static ToolboxResult ReverseLines(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension))
                continue;
            if (src.Vertices.Count < 2) continue;

            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.AsEnumerable().Reverse().Select(v => v.Clone()).ToList();
            clone.Attributes["analysis"] = "ReverseLines";
            entities.Add(clone);
            double len = DrawingGeometry.PolylineLength(clone.Vertices);
            rows.Add(new AnalysisResultRow
            {
                Category = "ReverseLines",
                Name = src.Text ?? src.Kind.ToString(),
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = len
            });
        }

        string summary = entities.Count == 0
            ? $"Odwróć linie: brak linii na „{sourceName}”."
            : $"Odwróć kierunek: {entities.Count} linii z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala C: 13. Densify by count ───────────────────────────────────────

    public static ToolboxResult DensifyByCount(
        DrawingDocument document,
        string sourceLayerId,
        int verticesPerSegment,
        string resultLayerId)
    {
        if (verticesPerSegment < 1)
            throw new ArgumentOutOfRangeException(nameof(verticesPerSegment), "Liczba wierzchołków ≥ 1.");

        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 2) continue;
            bool closed = src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle;
            List<MapVertex> densified = DensifyVerticesByCount(src.Vertices, verticesPerSegment, closed);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = densified;
            clone.Attributes["analysis"] = "DensifyByCount";
            clone.Attributes["n_per_seg"] = verticesPerSegment.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "DensifyByCount",
                Name = src.Text ?? src.Kind.ToString(),
                Value = densified.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = densified.Count
            });
        }

        string summary = entities.Count == 0
            ? $"Densify by count: brak geometrii na „{sourceName}”."
            : $"Densify by count (+{verticesPerSegment}/odcinek): {entities.Count} obiekt(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala C: 14. Rectangularize ─────────────────────────────────────────

    public static ToolboxResult Rectangularize(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                wkbGeometryType t = Flatten(geom.GetGeometryType());
                if (t is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon
                    or wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString
                    or wkbGeometryType.wkbPoint or wkbGeometryType.wkbMultiPoint))
                    continue;

                List<MapVertex> pts = CollectVertices(geom);
                if (pts.Count < 2) continue;
                if (!DrawingGeometry.TryGetExtent(pts, out double minX, out double minY, out double maxX, out double maxY))
                    continue;

                List<MapVertex> rect =
                [
                    new MapVertex(minX, minY),
                    new MapVertex(maxX, minY),
                    new MapVertex(maxX, maxY),
                    new MapVertex(minX, maxY)
                ];
                double area = DrawingGeometry.PolygonArea(rect);
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = rect,
                    Text = label,
                    ObjectCode = "RECTANGULARIZE",
                    Attributes =
                    {
                        ["analysis"] = "Rectangularize",
                        ["source"] = label,
                        ["area_m2"] = area.ToString("F3", Inv),
                        ["w_m"] = (maxX - minX).ToString("F3", Inv),
                        ["h_m"] = (maxY - minY).ToString("F3", Inv)
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "Rectangularize",
                    Name = label,
                    Value = area.ToString("F3", Inv),
                    Unit = "m²",
                    EntityId = e.Id,
                    NumericValue = area
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Rectangularize: brak geometrii na „{sourceName}”."
            : $"Rectangularize (AABB): {entities.Count} prostokąt(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala C: 15. Delete holes ───────────────────────────────────────────

    public static ToolboxResult DeleteHoles(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int removed = 0;

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                wkbGeometryType t = Flatten(geom.GetGeometryType());
                if (t is wkbGeometryType.wkbPolygon)
                {
                    int rings = geom.GetGeometryCount();
                    if (rings > 1) removed += rings - 1;
                    Geometry? outer = geom.GetGeometryRef(0);
                    if (outer is null) continue;
                    using var poly = new Geometry(wkbGeometryType.wkbPolygon);
                    using Geometry outerClone = outer.Clone();
                    poly.AddGeometry(outerClone);
                    foreach (DrawingEntity e in AnalysisGeometry.ToPolygonEntities(
                                 poly, resultLayerId, "DeleteHoles", label))
                    {
                        entities.Add(e);
                        double area = DrawingGeometry.PolygonArea(e.Vertices);
                        rows.Add(new AnalysisResultRow
                        {
                            Category = "DeleteHoles",
                            Name = label,
                            Value = area.ToString("F3", Inv),
                            Unit = "m²",
                            EntityId = e.Id,
                            NumericValue = area,
                            Details = rings > 1 ? $"usunięto dziur={rings - 1}" : "bez dziur"
                        });
                    }
                }
                else if (t is wkbGeometryType.wkbMultiPolygon)
                {
                    for (int i = 0; i < geom.GetGeometryCount(); i++)
                    {
                        Geometry? part = geom.GetGeometryRef(i);
                        if (part is null) continue;
                        int rings = part.GetGeometryCount();
                        if (rings > 1) removed += rings - 1;
                        Geometry? outer = part.GetGeometryRef(0);
                        if (outer is null) continue;
                        using var poly = new Geometry(wkbGeometryType.wkbPolygon);
                        using Geometry outerClone = outer.Clone();
                        poly.AddGeometry(outerClone);
                        foreach (DrawingEntity e in AnalysisGeometry.ToPolygonEntities(
                                     poly, resultLayerId, "DeleteHoles", $"{label}:{i + 1}"))
                        {
                            entities.Add(e);
                            double area = DrawingGeometry.PolygonArea(e.Vertices);
                            rows.Add(new AnalysisResultRow
                            {
                                Category = "DeleteHoles",
                                Name = $"{label}:{i + 1}",
                                Value = area.ToString("F3", Inv),
                                Unit = "m²",
                                EntityId = e.Id,
                                NumericValue = area
                            });
                        }
                    }
                }
            }
        }

        string summary = entities.Count == 0
            ? $"Delete holes: brak poligonów na „{sourceName}”."
            : $"Delete holes: {entities.Count} poligon(ów), usunięto dziur={removed} („{sourceName}”).";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala C: 16. Keep N largest ─────────────────────────────────────────

    public static ToolboxResult KeepNLargest(
        DrawingDocument document,
        string sourceLayerId,
        int n,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        if (n < 1)
            throw new ArgumentOutOfRangeException(nameof(n), "N ≥ 1.");

        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var scored = new List<(double Area, DrawingEntity Entity, AnalysisResultRow Row)>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                foreach (DrawingEntity e in AnalysisGeometry.ToPolygonEntities(
                             geom, resultLayerId, "KeepNLargest", label))
                {
                    double area = DrawingGeometry.PolygonArea(e.Vertices);
                    scored.Add((area, e, new AnalysisResultRow
                    {
                        Category = "KeepNLargest",
                        Name = label,
                        Value = area.ToString("F3", Inv),
                        Unit = "m²",
                        EntityId = e.Id,
                        NumericValue = area
                    }));
                }
            }
        }

        var kept = scored.OrderByDescending(s => s.Area).Take(n).ToList();
        var entities = kept.Select(k => k.Entity).ToList();
        var rows = kept.Select(k => k.Row).ToList();
        string summary = entities.Count == 0
            ? $"Keep N largest: brak poligonów na „{sourceName}”."
            : $"Keep {n} largest: zachowano {entities.Count}/{scored.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala C: 17. Sample raster values (batch) ───────────────────────────

    public static ToolboxResult SampleRasterBatch(
        DrawingDocument document,
        string sourceLayerId,
        HeightGrid dem,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int miss = 0;

        void AddSample(string label, MapVertex v)
        {
            if (!dem.TrySample(v.X, v.Y, out double h) || !double.IsFinite(h))
            {
                miss++;
                return;
            }

            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [v.Clone()],
                Text = label,
                ObjectCode = "RASTER_SAMPLE",
                Attributes =
                {
                    ["analysis"] = "SampleRasterBatch",
                    ["H"] = h.ToString("F3", Inv),
                    ["source"] = label
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "SampleRasterBatch",
                Name = label,
                Value = h.ToString("F3", Inv),
                Unit = "m",
                EntityId = e.Id,
                NumericValue = h,
                Details = $"X={v.X:F3}; Y={v.Y:F3}"
            });
        }

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            string baseLabel = string.IsNullOrWhiteSpace(src.Text) ? src.Kind.ToString() : src.Text;
            if (src.Kind == DrawingEntityKind.Point && src.Vertices.Count >= 1)
            {
                AddSample(baseLabel, src.Vertices[0]);
                continue;
            }

            for (int i = 0; i < src.Vertices.Count; i++)
                AddSample($"{baseLabel}:{i + 1}", src.Vertices[i]);
        }

        DrawingLayer? layer = document.FindLayer(sourceLayerId);
        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                AddSample(sp.Number, v);
            }
        }

        string summary = entities.Count == 0
            ? $"Sample raster batch: brak próbek z „{sourceName}” (miss={miss})."
            : $"Sample raster batch: {entities.Count} próbek z „{sourceName}” (miss={miss}).";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala D: 18. Orthogonalize ──────────────────────────────────────────

    public static ToolboxResult Orthogonalize(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle or DrawingEntityKind.Polyline))
                continue;
            if (src.Vertices.Count < 3) continue;

            List<MapVertex> ortho = OrthogonalizeRing(src.Vertices);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = ortho;
            clone.Attributes["analysis"] = "Orthogonalize";
            entities.Add(clone);
            double area = src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle
                ? DrawingGeometry.PolygonArea(ortho)
                : DrawingGeometry.PolylineLength(ortho);
            rows.Add(new AnalysisResultRow
            {
                Category = "Orthogonalize",
                Name = src.Text ?? src.Kind.ToString(),
                Value = area.ToString("F3", Inv),
                Unit = src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle ? "m²" : "m",
                EntityId = clone.Id,
                NumericValue = area
            });
        }

        string summary = entities.Count == 0
            ? $"Orthogonalize: brak geometrii na „{sourceName}”."
            : $"Orthogonalize: {entities.Count} obiekt(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala D: 19. Smooth (Chaikin) ───────────────────────────────────────

    public static ToolboxResult SmoothChaikin(
        DrawingDocument document,
        string sourceLayerId,
        int iterations,
        string resultLayerId)
    {
        if (iterations < 1)
            throw new ArgumentOutOfRangeException(nameof(iterations), "Iteracje ≥ 1.");

        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 2) continue;
            bool closed = src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle;
            List<MapVertex> smooth = Chaikin(src.Vertices, iterations, closed);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = smooth;
            clone.Attributes["analysis"] = "SmoothChaikin";
            clone.Attributes["iters"] = iterations.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "SmoothChaikin",
                Name = src.Text ?? src.Kind.ToString(),
                Value = smooth.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = smooth.Count
            });
        }

        string summary = entities.Count == 0
            ? $"Smooth Chaikin: brak geometrii na „{sourceName}”."
            : $"Smooth Chaikin (×{iterations}): {entities.Count} obiekt(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala D: 20. Extend lines ───────────────────────────────────────────

    public static ToolboxResult ExtendLines(
        DrawingDocument document,
        string sourceLayerId,
        double extendMeters,
        string resultLayerId)
    {
        if (extendMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(extendMeters), "Wydłużenie > 0.");

        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension))
                continue;
            if (src.Vertices.Count < 2) continue;

            List<MapVertex> verts = src.Vertices.Select(v => v.Clone()).ToList();
            // start
            {
                MapVertex a = verts[0], b = verts[1];
                double dx = a.X - b.X, dy = a.Y - b.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len > 1e-12)
                {
                    dx /= len; dy /= len;
                    verts[0] = new MapVertex(a.X + dx * extendMeters, a.Y + dy * extendMeters);
                }
            }
            // end
            {
                MapVertex a = verts[^2], b = verts[^1];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len > 1e-12)
                {
                    dx /= len; dy /= len;
                    verts[^1] = new MapVertex(b.X + dx * extendMeters, b.Y + dy * extendMeters);
                }
            }

            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = verts;
            clone.Attributes["analysis"] = "ExtendLines";
            clone.Attributes["extend_m"] = extendMeters.ToString("F3", Inv);
            entities.Add(clone);
            double newLen = DrawingGeometry.PolylineLength(verts);
            rows.Add(new AnalysisResultRow
            {
                Category = "ExtendLines",
                Name = src.Text ?? src.Kind.ToString(),
                Value = newLen.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = newLen
            });
        }

        string summary = entities.Count == 0
            ? $"Extend lines: brak linii na „{sourceName}”."
            : $"Extend lines (+{extendMeters:F2} m ×2): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala D: 21. Points to path ─────────────────────────────────────────

    public static ToolboxResult PointsToPath(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var pts = new List<(string Label, MapVertex V)>();

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (e.Kind == DrawingEntityKind.Point && e.Vertices.Count >= 1)
                pts.Add((e.Text ?? e.Id[..Math.Min(6, e.Id.Length)], e.Vertices[0].Clone()));
            else
            {
                foreach (MapVertex v in e.Vertices)
                    pts.Add((e.Text ?? "vt", v.Clone()));
            }
        }

        DrawingLayer? layer = document.FindLayer(sourceLayerId);
        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                pts.Add((sp.Number, v));
            }
        }

        if (pts.Count < 2)
            return new ToolboxResult([], [], $"Points to path: za mało punktów na „{sourceName}”.");

        // sort by X then Y (stable path)
        var ordered = pts.OrderBy(p => p.V.X).ThenBy(p => p.V.Y).ToList();
        var path = ordered.Select(p => p.V).ToList();
        double len = DrawingGeometry.PolylineLength(path);
        var entity = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Polyline,
            Vertices = path,
            Text = "PATH",
            ObjectCode = "POINTS_TO_PATH",
            Attributes =
            {
                ["analysis"] = "PointsToPath",
                ["n"] = path.Count.ToString(Inv),
                ["length_m"] = len.ToString("F3", Inv)
            }
        };
        var rows = new List<AnalysisResultRow>
        {
            new()
            {
                Category = "PointsToPath",
                Name = sourceName,
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = entity.Id,
                NumericValue = len,
                Details = $"n={path.Count}"
            }
        };
        return new ToolboxResult([entity], rows, $"Points to path: {path.Count} punktów → L={len:F2} m („{sourceName}”).");
    }

    private static List<MapVertex> OrthogonalizeRing(IReadOnlyList<MapVertex> ring)
    {
        if (ring.Count < 3) return ring.Select(v => v.Clone()).ToList();
        // Project successive edges onto nearest axis-aligned or previous-edge-orthogonal direction
        var result = new List<MapVertex> { ring[0].Clone() };
        for (int i = 1; i < ring.Count; i++)
        {
            MapVertex prev = result[^1];
            MapVertex cur = ring[i];
            double dx = cur.X - prev.X, dy = cur.Y - prev.Y;
            if (Math.Abs(dx) >= Math.Abs(dy))
                result.Add(new MapVertex(cur.X, prev.Y)); // horizontal
            else
                result.Add(new MapVertex(prev.X, cur.Y)); // vertical
        }

        // close if original nearly closed
        if (Dist(ring[0], ring[^1]) < 1e-6 && result.Count >= 3)
        {
            // force last ≈ first along ortho
            result[^1] = result[0].Clone();
        }

        return result;
    }

    private static List<MapVertex> Chaikin(IReadOnlyList<MapVertex> verts, int iterations, bool closed)
    {
        var pts = verts.Select(v => v.Clone()).ToList();
        if (closed && pts.Count >= 3 && Dist(pts[0], pts[^1]) > 1e-9)
            pts.Add(pts[0].Clone());

        for (int iter = 0; iter < iterations; iter++)
        {
            var next = new List<MapVertex>();
            int n = pts.Count;
            int last = closed ? n - 1 : n - 1;
            for (int i = 0; i < last; i++)
            {
                MapVertex a = pts[i], b = pts[(i + 1) % n];
                next.Add(new MapVertex(0.75 * a.X + 0.25 * b.X, 0.75 * a.Y + 0.25 * b.Y));
                next.Add(new MapVertex(0.25 * a.X + 0.75 * b.X, 0.25 * a.Y + 0.75 * b.Y));
            }

            if (!closed && pts.Count >= 2)
            {
                // keep endpoints by replacing first/last
                if (next.Count >= 2)
                {
                    next[0] = pts[0].Clone();
                    next[^1] = pts[^1].Clone();
                }
            }

            pts = next;
            if (closed && pts.Count >= 2)
                pts.Add(pts[0].Clone());
        }

        if (closed && pts.Count >= 2 && Dist(pts[0], pts[^1]) <= 1e-9)
            pts.RemoveAt(pts.Count - 1);
        return pts;
    }

    // ── Fala E: 22. Drape on DEM ───────────────────────────────────────────

    public static ToolboxResult DrapeOnDem(
        DrawingDocument document,
        string sourceLayerId,
        HeightGrid dem,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int miss = 0;

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count == 0) continue;
            var draped = new List<MapVertex>();
            var hs = new List<double>();
            foreach (MapVertex v in src.Vertices)
            {
                if (!dem.TrySample(v.X, v.Y, out double h) || !double.IsFinite(h))
                {
                    miss++;
                    draped.Add(v.Clone());
                    continue;
                }

                draped.Add(v.Clone());
                hs.Add(h);
            }

            if (draped.Count == 0) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = draped;
            clone.Attributes["analysis"] = "DrapeOnDem";
            if (hs.Count > 0)
            {
                clone.Attributes["H_min"] = hs.Min().ToString("F3", Inv);
                clone.Attributes["H_max"] = hs.Max().ToString("F3", Inv);
                clone.Attributes["H_mean"] = hs.Average().ToString("F3", Inv);
            }

            entities.Add(clone);
            double mean = hs.Count > 0 ? hs.Average() : double.NaN;
            rows.Add(new AnalysisResultRow
            {
                Category = "DrapeOnDem",
                Name = src.Text ?? src.Kind.ToString(),
                Value = hs.Count > 0 ? mean.ToString("F3", Inv) : "—",
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = hs.Count > 0 ? mean : 0,
                Details = $"samples={hs.Count}"
            });
        }

        DrawingLayer? layer = document.FindLayer(sourceLayerId);
        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                if (!dem.TrySample(v.X, v.Y, out double h) || !double.IsFinite(h)) { miss++; continue; }
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [v.Clone()],
                    Text = sp.Number,
                    ObjectCode = "DRAPE",
                    Attributes = { ["analysis"] = "DrapeOnDem", ["H"] = h.ToString("F3", Inv) }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "DrapeOnDem",
                    Name = sp.Number,
                    Value = h.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = e.Id,
                    NumericValue = h
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Drape on DEM: brak obiektów na „{sourceName}” (miss={miss})."
            : $"Drape on DEM: {entities.Count} obiekt(ów) z „{sourceName}” (miss={miss}).";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala E: 23. Shorten lines ──────────────────────────────────────────

    public static ToolboxResult ShortenLines(
        DrawingDocument document,
        string sourceLayerId,
        double shortenMeters,
        string resultLayerId)
    {
        if (shortenMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(shortenMeters), "Skrócenie > 0.");

        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension))
                continue;
            if (src.Vertices.Count < 2) continue;
            double total = DrawingGeometry.PolylineLength(src.Vertices);
            if (total <= 2 * shortenMeters + 1e-6) continue;

            List<MapVertex> verts = ExtractSubpolyline(src.Vertices, shortenMeters, total - shortenMeters);
            if (verts.Count < 2) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = verts;
            clone.Attributes["analysis"] = "ShortenLines";
            clone.Attributes["shorten_m"] = shortenMeters.ToString("F3", Inv);
            entities.Add(clone);
            double newLen = DrawingGeometry.PolylineLength(verts);
            rows.Add(new AnalysisResultRow
            {
                Category = "ShortenLines",
                Name = src.Text ?? src.Kind.ToString(),
                Value = newLen.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = newLen
            });
        }

        string summary = entities.Count == 0
            ? $"Shorten lines: brak linii na „{sourceName}”."
            : $"Shorten lines (−{shortenMeters:F2} m ×2): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala E: 24. Rotate around centroid ─────────────────────────────────

    public static ToolboxResult RotateAroundCentroid(
        DrawingDocument document,
        string sourceLayerId,
        double angleDeg,
        string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double rad = angleDeg * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count == 0) continue;
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var rotated = src.Vertices.Select(v =>
            {
                double dx = v.X - cx, dy = v.Y - cy;
                return new MapVertex(cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
            }).ToList();
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = rotated;
            clone.Attributes["analysis"] = "RotateAroundCentroid";
            clone.Attributes["angle_deg"] = angleDeg.ToString("F2", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "RotateAroundCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = angleDeg.ToString("F1", Inv),
                Unit = "°",
                EntityId = clone.Id,
                NumericValue = angleDeg
            });
        }

        string summary = entities.Count == 0
            ? $"Rotate around centroid: brak obiektów na „{sourceName}”."
            : $"Rotate around centroid ({angleDeg:F1}°): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala E: 25. Merge adjacent lines ───────────────────────────────────

    public static ToolboxResult MergeAdjacentLines(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        double snapTolMeters = 0.05)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var segs = new List<List<MapVertex>>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline))
                continue;
            if (src.Vertices.Count < 2) continue;
            segs.Add(src.Vertices.Select(v => v.Clone()).ToList());
        }

        if (segs.Count == 0)
            return new ToolboxResult([], [], $"Merge adjacent lines: brak linii na „{sourceName}”.");

        var used = new bool[segs.Count];
        var chains = new List<List<MapVertex>>();
        for (int i = 0; i < segs.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            var chain = new List<MapVertex>(segs[i]);
            bool grew;
            do
            {
                grew = false;
                for (int j = 0; j < segs.Count; j++)
                {
                    if (used[j]) continue;
                    var s = segs[j];
                    if (Dist(chain[^1], s[0]) <= snapTolMeters)
                    {
                        chain.AddRange(s.Skip(1));
                        used[j] = true; grew = true;
                    }
                    else if (Dist(chain[^1], s[^1]) <= snapTolMeters)
                    {
                        chain.AddRange(s.AsEnumerable().Reverse().Skip(1));
                        used[j] = true; grew = true;
                    }
                    else if (Dist(chain[0], s[^1]) <= snapTolMeters)
                    {
                        var prefix = s.Take(s.Count - 1).ToList();
                        prefix.AddRange(chain);
                        chain = prefix;
                        used[j] = true; grew = true;
                    }
                    else if (Dist(chain[0], s[0]) <= snapTolMeters)
                    {
                        var prefix = s.AsEnumerable().Reverse().Skip(1).ToList();
                        prefix.AddRange(chain);
                        chain = prefix;
                        used[j] = true; grew = true;
                    }
                }
            } while (grew);

            chains.Add(chain);
        }

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        for (int i = 0; i < chains.Count; i++)
        {
            double len = DrawingGeometry.PolylineLength(chains[i]);
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polyline,
                Vertices = chains[i],
                Text = $"M{i + 1}",
                ObjectCode = "MERGE_LINES",
                Attributes =
                {
                    ["analysis"] = "MergeAdjacentLines",
                    ["length_m"] = len.ToString("F3", Inv)
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "MergeAdjacentLines",
                Name = e.Text,
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = e.Id,
                NumericValue = len
            });
        }

        return new ToolboxResult(entities, rows,
            $"Merge adjacent lines: {segs.Count} → {entities.Count} łańcuch(ów) („{sourceName}”).");
    }

    // ── Fala F: 26. Scale around centroid ──────────────────────────────────

    public static ToolboxResult ScaleAroundCentroid(
        DrawingDocument document,
        string sourceLayerId,
        double scale,
        string resultLayerId)
    {
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), "Skala > 0.");

        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count == 0) continue;
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var scaled = src.Vertices.Select(v => new MapVertex(
                cx + (v.X - cx) * scale,
                cy + (v.Y - cy) * scale)).ToList();
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = scaled;
            clone.Attributes["analysis"] = "ScaleAroundCentroid";
            clone.Attributes["scale"] = scale.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ScaleAroundCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = scale.ToString("F3", Inv),
                Unit = "×",
                EntityId = clone.Id,
                NumericValue = scale
            });
        }

        string summary = entities.Count == 0
            ? $"Scale around centroid: brak obiektów na „{sourceName}”."
            : $"Scale around centroid (×{scale:F3}): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala F: 27. Translate by bearing ────────────────────────────────────

    public static ToolboxResult TranslateByBearing(
        DrawingDocument document,
        string sourceLayerId,
        double distanceMeters,
        double bearingDeg,
        string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        // bearing: 0=N, 90=E (geodetic-like in local XY where Y=N, X=E)
        double rad = bearingDeg * Math.PI / 180.0;
        double dx = distanceMeters * Math.Sin(rad);
        double dy = distanceMeters * Math.Cos(rad);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count == 0) continue;
            var moved = src.Vertices.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList();
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = moved;
            clone.Attributes["analysis"] = "TranslateByBearing";
            clone.Attributes["dist_m"] = distanceMeters.ToString("F3", Inv);
            clone.Attributes["bearing_deg"] = bearingDeg.ToString("F2", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "TranslateByBearing",
                Name = src.Text ?? src.Kind.ToString(),
                Value = distanceMeters.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = distanceMeters,
                Details = $"az={bearingDeg:F1}°"
            });
        }

        string summary = entities.Count == 0
            ? $"Translate by bearing: brak obiektów na „{sourceName}”."
            : $"Translate by bearing ({distanceMeters:F2} m @ {bearingDeg:F1}°): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala F: 28. Filter by min area ─────────────────────────────────────

    public static ToolboxResult FilterByMinArea(
        DrawingDocument document,
        string sourceLayerId,
        double minAreaM2,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        if (minAreaM2 < 0)
            throw new ArgumentOutOfRangeException(nameof(minAreaM2));

        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                foreach (DrawingEntity e in AnalysisGeometry.ToPolygonEntities(
                             geom, resultLayerId, "FilterByMinArea", label))
                {
                    double area = DrawingGeometry.PolygonArea(e.Vertices);
                    if (area < minAreaM2) { dropped++; continue; }
                    entities.Add(e);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "FilterByMinArea",
                        Name = label,
                        Value = area.ToString("F3", Inv),
                        Unit = "m²",
                        EntityId = e.Id,
                        NumericValue = area
                    });
                }
            }
        }

        string summary =
            $"Filter by min area (≥{minAreaM2:F1} m²): zachowano {entities.Count}, odrzucono {dropped} („{sourceName}”).";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala F: 29. Segment angles ─────────────────────────────────────────

    public static ToolboxResult SegmentAngles(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 2) continue;
            for (int i = 0; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i], b = src.Vertices[i + 1];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-12) continue;
                double bearing = Math.Atan2(dx, dy) * 180.0 / Math.PI;
                if (bearing < 0) bearing += 360;
                MapVertex mid = new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [mid],
                    Text = $"{bearing:F1}°",
                    ObjectCode = "SEG_ANGLE",
                    Attributes =
                    {
                        ["analysis"] = "SegmentAngles",
                        ["bearing_deg"] = bearing.ToString("F2", Inv),
                        ["length_m"] = len.ToString("F3", Inv),
                        ["source"] = src.Text ?? src.Kind.ToString()
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "SegmentAngles",
                    Name = e.Text,
                    Value = bearing.ToString("F2", Inv),
                    Unit = "°",
                    EntityId = e.Id,
                    NumericValue = bearing,
                    Details = $"L={len:F2} m"
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Segment angles: brak odcinków na „{sourceName}”."
            : $"Segment angles: {entities.Count} odcink(ów) z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala G: 30–33 ──────────────────────────────────────────────────────

    public static ToolboxResult MirrorHorizontal(
        DrawingDocument document, string sourceLayerId, string resultLayerId) =>
        MirrorAxis(document, sourceLayerId, resultLayerId, horizontal: true);

    public static ToolboxResult MirrorVertical(
        DrawingDocument document, string sourceLayerId, string resultLayerId) =>
        MirrorAxis(document, sourceLayerId, resultLayerId, horizontal: false);

    private static ToolboxResult MirrorAxis(
        DrawingDocument document, string sourceLayerId, string resultLayerId, bool horizontal)
    {
        string op = horizontal ? "MirrorHorizontal" : "MirrorVertical";
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count == 0) continue;
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var mirrored = src.Vertices.Select(v => horizontal
                ? new MapVertex(v.X, 2 * cy - v.Y)
                : new MapVertex(2 * cx - v.X, v.Y)).ToList();
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = mirrored;
            clone.Attributes["analysis"] = op;
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = op,
                Name = src.Text ?? src.Kind.ToString(),
                Value = "1",
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        string summary = entities.Count == 0
            ? $"{op}: brak obiektów na „{sourceName}”."
            : $"{op}: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult RemoveCollinearVertices(
        DrawingDocument document,
        string sourceLayerId,
        double angleTolDeg,
        string resultLayerId)
    {
        if (angleTolDeg < 0)
            throw new ArgumentOutOfRangeException(nameof(angleTolDeg));

        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        double cosTol = Math.Cos(angleTolDeg * Math.PI / 180.0);

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 3) continue;
            bool closed = src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle;
            List<MapVertex> cleaned = RemoveCollinear(src.Vertices, cosTol, closed);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = cleaned;
            clone.Attributes["analysis"] = "RemoveCollinear";
            clone.Attributes["before"] = src.Vertices.Count.ToString(Inv);
            clone.Attributes["after"] = cleaned.Count.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "RemoveCollinear",
                Name = src.Text ?? src.Kind.ToString(),
                Value = $"{src.Vertices.Count}→{cleaned.Count}",
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = cleaned.Count
            });
        }

        string summary = entities.Count == 0
            ? $"Remove collinear: brak geometrii na „{sourceName}”."
            : $"Remove collinear (tol={angleTolDeg:F1}°): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult OverlapCentroids(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var polys = new List<(string Label, Geometry Geom)>();
        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            wkbGeometryType t = Flatten(geom.GetGeometryType());
            if (t is wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon)
                polys.Add((label, geom.Clone()));
            else
                geom.Dispose();
        }

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        for (int i = 0; i < polys.Count; i++)
        for (int j = i + 1; j < polys.Count; j++)
        {
            using Geometry? inter = polys[i].Geom.Intersection(polys[j].Geom);
            if (inter is null || inter.IsEmpty()) continue;
            double area = inter.GetArea();
            if (area < 1e-6) continue;
            using Geometry? c = inter.Centroid();
            if (c is null || c.IsEmpty()) continue;
            var pt = new MapVertex(c.GetX(0), c.GetY(0));
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [pt],
                Text = $"{polys[i].Label}∩{polys[j].Label}",
                ObjectCode = "OVERLAP",
                Attributes =
                {
                    ["analysis"] = "OverlapCentroids",
                    ["area_m2"] = area.ToString("F3", Inv),
                    ["a"] = polys[i].Label,
                    ["b"] = polys[j].Label
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "OverlapCentroids",
                Name = e.Text,
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = e.Id,
                NumericValue = area
            });
        }

        foreach (var (_, g) in polys) g.Dispose();
        string summary = entities.Count == 0
            ? $"Overlap centroids: brak nakładań na „{sourceName}”."
            : $"Overlap centroids: {entities.Count} par(y) na „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    private static List<MapVertex> RemoveCollinear(IReadOnlyList<MapVertex> verts, double cosTol, bool closed)
    {
        var pts = verts.Select(v => v.Clone()).ToList();
        if (closed && pts.Count >= 3 && Dist(pts[0], pts[^1]) > 1e-9)
            pts.Add(pts[0].Clone());
        if (pts.Count < 3) return pts;

        var keep = new List<MapVertex> { pts[0] };
        for (int i = 1; i + 1 < pts.Count; i++)
        {
            MapVertex a = keep[^1], b = pts[i], c = pts[i + 1];
            double abx = b.X - a.X, aby = b.Y - a.Y;
            double bcx = c.X - b.X, bcy = c.Y - b.Y;
            double lab = Math.Sqrt(abx * abx + aby * aby);
            double lbc = Math.Sqrt(bcx * bcx + bcy * bcy);
            if (lab < 1e-12 || lbc < 1e-12) continue;
            double cos = (abx * bcx + aby * bcy) / (lab * lbc);
            if (cos >= cosTol) continue; // nearly collinear → drop b
            keep.Add(b.Clone());
        }

        keep.Add(pts[^1].Clone());
        if (closed && keep.Count >= 2 && Dist(keep[0], keep[^1]) <= 1e-9)
            keep.RemoveAt(keep.Count - 1);
        return keep.Count >= 2 ? keep : pts;
    }

    // ── Fala H: 34–37 ──────────────────────────────────────────────────────

    public static ToolboxResult ClipToExtent(
        DrawingDocument document,
        string sourceLayerId,
        double minX, double minY, double maxX, double maxY,
        string resultLayerId)
    {
        if (maxX <= minX || maxY <= minY)
            throw new InvalidOperationException("Zasięg clip jest pusty.");

        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        var box = new List<MapVertex>
        {
            new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)
        };

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count == 0) continue;
            var inside = src.Vertices.Where(v =>
                v.X >= minX && v.X <= maxX && v.Y >= minY && v.Y <= maxY).Select(v => v.Clone()).ToList();
            if (src.Kind is DrawingEntityKind.Point)
            {
                if (inside.Count == 0) continue;
            }
            else if (src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle)
            {
                if (inside.Count < 3) continue;
            }
            else if (inside.Count < 2) continue;

            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = inside;
            clone.Attributes["analysis"] = "ClipToExtent";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ClipToExtent",
                Name = src.Text ?? src.Kind.ToString(),
                Value = inside.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = inside.Count
            });
        }

        _ = box;
        string summary = entities.Count == 0
            ? $"Clip to extent: brak obiektów w zasięgu („{sourceName}”)."
            : $"Clip to extent: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult AddGeometryAttributes(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count == 0) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            clone.Attributes["analysis"] = "AddGeometryAttributes";
            clone.Attributes["centroid_x"] = cx.ToString("F3", Inv);
            clone.Attributes["centroid_y"] = cy.ToString("F3", Inv);
            double metric;
            string unit;
            if (src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle)
            {
                metric = DrawingGeometry.PolygonArea(src.Vertices);
                unit = "m²";
                clone.Attributes["area_m2"] = metric.ToString("F3", Inv);
                clone.Attributes["perimeter_m"] = DrawingGeometry.PolygonPerimeter(src.Vertices).ToString("F3", Inv);
            }
            else if (src.Kind == DrawingEntityKind.Point)
            {
                metric = 0;
                unit = "";
            }
            else
            {
                metric = DrawingGeometry.PolylineLength(src.Vertices);
                unit = "m";
                clone.Attributes["length_m"] = metric.ToString("F3", Inv);
            }

            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "AddGeometryAttributes",
                Name = src.Text ?? src.Kind.ToString(),
                Value = metric.ToString("F3", Inv),
                Unit = unit,
                EntityId = clone.Id,
                NumericValue = metric,
                Details = $"c=({cx:F2},{cy:F2})"
            });
        }

        string summary = entities.Count == 0
            ? $"Add geometry attrs: brak obiektów na „{sourceName}”."
            : $"Add geometry attrs: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult SortByArea(
        DrawingDocument document,
        string sourceLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var scored = new List<(double Area, DrawingEntity Entity)>();
        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                foreach (DrawingEntity e in AnalysisGeometry.ToPolygonEntities(
                             geom, resultLayerId, "SortByArea", label))
                {
                    double area = DrawingGeometry.PolygonArea(e.Vertices);
                    scored.Add((area, e));
                }
            }
        }

        var ordered = scored.OrderByDescending(s => s.Area).ToList();
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        for (int i = 0; i < ordered.Count; i++)
        {
            var e = ordered[i].Entity;
            e.Text = $"#{i + 1}";
            e.Attributes["rank"] = (i + 1).ToString(Inv);
            e.Attributes["area_m2"] = ordered[i].Area.ToString("F3", Inv);
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "SortByArea",
                Name = e.Text,
                Value = ordered[i].Area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = e.Id,
                NumericValue = ordered[i].Area
            });
        }

        return new ToolboxResult(entities, rows,
            $"Sort by area: {entities.Count} poligon(ów) z „{sourceName}” (malejąco).");
    }

    public static ToolboxResult FixedWidthBuffer(
        DrawingDocument document,
        string sourceLayerId,
        double widthMeters,
        string resultLayerId)
    {
        if (widthMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(widthMeters));

        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 2) continue;
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension))
                continue;

            List<MapVertex>? left = OffsetPolyline(src.Vertices, widthMeters);
            List<MapVertex>? right = OffsetPolyline(src.Vertices, -widthMeters);
            if (left is null || right is null) continue;
            var ring = new List<MapVertex>();
            ring.AddRange(left);
            ring.AddRange(right.AsEnumerable().Reverse());
            double area = DrawingGeometry.PolygonArea(ring);
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = ring,
                Text = src.Text ?? "BUF",
                ObjectCode = "FIXED_BUFFER",
                Attributes =
                {
                    ["analysis"] = "FixedWidthBuffer",
                    ["width_m"] = widthMeters.ToString("F3", Inv),
                    ["area_m2"] = area.ToString("F3", Inv)
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "FixedWidthBuffer",
                Name = e.Text,
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = e.Id,
                NumericValue = area
            });
        }

        string summary = entities.Count == 0
            ? $"Fixed width buffer: brak linii na „{sourceName}”."
            : $"Fixed width buffer (±{widthMeters:F2} m): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    private static List<MapVertex>? OffsetPolyline(IReadOnlyList<MapVertex> pts, double dist)
    {
        if (pts.Count < 2) return null;
        var result = new List<MapVertex>(pts.Count);
        for (int i = 0; i < pts.Count; i++)
        {
            MapVertex a = pts[Math.Max(0, i - 1)];
            MapVertex b = pts[i];
            MapVertex c = pts[Math.Min(pts.Count - 1, i + 1)];
            double dx1 = b.X - a.X, dy1 = b.Y - a.Y;
            double dx2 = c.X - b.X, dy2 = c.Y - b.Y;
            if (i == 0) { dx1 = dx2; dy1 = dy2; }
            if (i == pts.Count - 1) { dx2 = dx1; dy2 = dy1; }
            double l1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1);
            double l2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);
            if (l1 < 1e-12 && l2 < 1e-12) { result.Add(b.Clone()); continue; }
            if (l1 < 1e-12) { l1 = l2; dx1 = dx2; dy1 = dy2; }
            if (l2 < 1e-12) { l2 = l1; dx2 = dx1; dy2 = dy1; }
            dx1 /= l1; dy1 /= l1; dx2 /= l2; dy2 /= l2;
            // normals
            double nx1 = -dy1, ny1 = dx1;
            double nx2 = -dy2, ny2 = dx2;
            double nx = nx1 + nx2, ny = ny1 + ny2;
            double nl = Math.Sqrt(nx * nx + ny * ny);
            if (nl < 1e-12) { nx = nx1; ny = ny1; nl = 1; }
            nx /= nl; ny /= nl;
            result.Add(new MapVertex(b.X + nx * dist, b.Y + ny * dist));
        }

        return result;
    }

    // ── Fala I: 38–41 ──────────────────────────────────────────────────────

    public static ToolboxResult ExtractMidpoints(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 2) continue;
            for (int i = 0; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i], b = src.Vertices[i + 1];
                var mid = new MapVertex((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
                double len = Dist(a, b);
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [mid],
                    Text = $"M{i + 1}",
                    ObjectCode = "MIDPOINT",
                    Attributes =
                    {
                        ["analysis"] = "ExtractMidpoints",
                        ["length_m"] = len.ToString("F3", Inv),
                        ["source"] = src.Text ?? src.Kind.ToString()
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "ExtractMidpoints",
                    Name = e.Text,
                    Value = len.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = e.Id,
                    NumericValue = len
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Extract midpoints: brak odcinków na „{sourceName}”."
            : $"Extract midpoints: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult ExtractEndpoints(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 2) continue;
            if (src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) continue;
            void Add(string tag, MapVertex v)
            {
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [v.Clone()],
                    Text = tag,
                    ObjectCode = "ENDPOINT",
                    Attributes = { ["analysis"] = "ExtractEndpoints", ["end"] = tag, ["source"] = src.Text ?? "" }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "ExtractEndpoints",
                    Name = $"{(string.IsNullOrWhiteSpace(src.Text) ? src.Kind.ToString() : src.Text)}:{tag}",
                    Value = "1",
                    Unit = "",
                    EntityId = e.Id,
                    NumericValue = 1
                });
            }

            Add("start", src.Vertices[0]);
            Add("end", src.Vertices[^1]);
        }

        string summary = entities.Count == 0
            ? $"Extract endpoints: brak linii na „{sourceName}”."
            : $"Extract endpoints: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult DuplicateWithOffset(
        DrawingDocument document, string sourceLayerId, double dx, double dy, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count == 0) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList();
            clone.Attributes["analysis"] = "DuplicateWithOffset";
            clone.Attributes["dx"] = dx.ToString("F3", Inv);
            clone.Attributes["dy"] = dy.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "DuplicateWithOffset",
                Name = src.Text ?? src.Kind.ToString(),
                Value = Math.Sqrt(dx * dx + dy * dy).ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = Math.Sqrt(dx * dx + dy * dy)
            });
        }

        string summary = entities.Count == 0
            ? $"Duplicate offset: brak obiektów na „{sourceName}”."
            : $"Duplicate offset (Δ={dx:F2},{dy:F2}): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult CountVertices(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "CountVertices";
            clone.Attributes["vertex_count"] = src.Vertices.Count.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "CountVertices",
                Name = src.Text ?? src.Kind.ToString(),
                Value = src.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = src.Vertices.Count
            });
        }

        string summary = entities.Count == 0
            ? $"Count vertices: brak obiektów na „{sourceName}”."
            : $"Count vertices: {entities.Count} obiekt(ów), Σ={entities.Sum(e => e.Vertices.Count)} vt („{sourceName}”).";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala J: 42–45 ──────────────────────────────────────────────────────

    public static ToolboxResult RandomSubset(
        DrawingDocument document, string sourceLayerId, int count, string resultLayerId, int seed = 42)
    {
        if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var src = document.Entities.Where(e => e.LayerId == sourceLayerId).ToList();
        if (src.Count == 0)
            return new ToolboxResult([], [], $"Random subset: brak obiektów na „{sourceName}”.");

        var rnd = new Random(seed);
        var picked = src.OrderBy(_ => rnd.Next()).Take(Math.Min(count, src.Count)).ToList();
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity s in picked)
        {
            var clone = s.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "RandomSubset";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "RandomSubset",
                Name = s.Text ?? s.Kind.ToString(),
                Value = "1",
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        return new ToolboxResult(entities, rows,
            $"Random subset: {entities.Count}/{src.Count} z „{sourceName}” (seed={seed}).");
    }

    public static ToolboxResult SpatialJoinCount(
        DrawingDocument document,
        string polygonLayerId,
        string pointLayerId,
        double distanceMeters,
        string resultLayerId)
    {
        string polyName = document.FindLayer(polygonLayerId)?.Name ?? polygonLayerId;
        var points = document.Entities
            .Where(e => e.LayerId == pointLayerId && e.Vertices.Count >= 1)
            .Select(e => e.Vertices[0])
            .ToList();
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity poly in document.Entities.Where(e =>
                     e.LayerId == polygonLayerId &&
                     (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) &&
                     e.Vertices.Count >= 3))
        {
            int n = 0;
            foreach (MapVertex p in points)
            {
                if (DrawingGeometry.PointInPolygon(p, poly.Vertices)) { n++; continue; }
                if (distanceMeters > 0)
                {
                    double best = double.PositiveInfinity;
                    foreach (MapVertex v in poly.Vertices)
                        best = Math.Min(best, Dist(p, v));
                    if (best <= distanceMeters) n++;
                }
            }

            var clone = poly.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "SpatialJoinCount";
            clone.Attributes["join_count"] = n.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "SpatialJoinCount",
                Name = poly.Text ?? "poly",
                Value = n.ToString(Inv),
                Unit = "pkt",
                EntityId = clone.Id,
                NumericValue = n
            });
        }

        string summary = entities.Count == 0
            ? $"Spatial join count: brak poligonów na „{polyName}”."
            : $"Spatial join count: {entities.Count} poligon(ów), punkty={points.Count} („{polyName}”).";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult LineBearingStats(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var bearings = new List<double>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 2) continue;
            for (int i = 0; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i], b = src.Vertices[i + 1];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12) continue;
                double bearing = Math.Atan2(dx, dy) * 180.0 / Math.PI;
                if (bearing < 0) bearing += 360;
                bearings.Add(bearing);
            }
        }

        if (bearings.Count == 0)
            return new ToolboxResult([], [], $"Line bearing stats: brak odcinków na „{sourceName}”.");

        double mean = bearings.Average(), min = bearings.Min(), max = bearings.Max();
        var rows = new List<AnalysisResultRow>
        {
            new() { Category = "LineBearingStats", Name = "n", Value = bearings.Count.ToString(Inv), Unit = "", NumericValue = bearings.Count },
            new() { Category = "LineBearingStats", Name = "mean", Value = mean.ToString("F2", Inv), Unit = "°", NumericValue = mean },
            new() { Category = "LineBearingStats", Name = "min", Value = min.ToString("F2", Inv), Unit = "°", NumericValue = min },
            new() { Category = "LineBearingStats", Name = "max", Value = max.ToString("F2", Inv), Unit = "°", NumericValue = max }
        };
        var marker = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Point,
            Vertices = [new MapVertex(0, 0)],
            Text = $"θ̄={mean:F1}°",
            ObjectCode = "BEARING_STATS",
            Attributes =
            {
                ["analysis"] = "LineBearingStats",
                ["mean"] = mean.ToString("F3", Inv),
                ["min"] = min.ToString("F3", Inv),
                ["max"] = max.ToString("F3", Inv),
                ["n"] = bearings.Count.ToString(Inv)
            }
        };
        return new ToolboxResult([marker], rows,
            $"Line bearing stats: n={bearings.Count}, mean={mean:F1}°, min={min:F1}°, max={max:F1}° („{sourceName}”).");
    }

    public static ToolboxResult CloseRings(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle or DrawingEntityKind.Polyline))
                continue;
            if (src.Vertices.Count < 3) continue;
            var verts = src.Vertices.Select(v => v.Clone()).ToList();
            bool closed = Dist(verts[0], verts[^1]) <= 1e-9;
            if (!closed) verts.Add(verts[0].Clone());
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Kind = DrawingEntityKind.Polygon;
            clone.Vertices = verts;
            clone.Attributes["analysis"] = "CloseRings";
            clone.Attributes["was_closed"] = closed ? "1" : "0";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "CloseRings",
                Name = src.Text ?? src.Kind.ToString(),
                Value = closed ? "ok" : "closed",
                Unit = "",
                EntityId = clone.Id,
                NumericValue = closed ? 0 : 1
            });
        }

        string summary = entities.Count == 0
            ? $"Close rings: brak poligonów/polilinii na „{sourceName}”."
            : $"Close rings: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala K: 46–49 ──────────────────────────────────────────────────────

    public static ToolboxResult PolygonsToCentroids(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e =>
                     e.LayerId == sourceLayerId &&
                     (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) &&
                     e.Vertices.Count >= 3))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            double area = DrawingGeometry.PolygonArea(src.Vertices);
            double perim = 0;
            for (int i = 0; i < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i];
                MapVertex b = src.Vertices[(i + 1) % src.Vertices.Count];
                perim += Dist(a, b);
            }

            var pt = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = src.Text ?? "centroid",
                ObjectCode = "POLY_CENTROID",
                Attributes =
                {
                    ["analysis"] = "PolygonsToCentroids",
                    ["area_m2"] = area.ToString("F3", Inv),
                    ["perimeter_m"] = perim.ToString("F3", Inv),
                    ["source"] = src.Text ?? src.Kind.ToString()
                }
            };
            entities.Add(pt);
            rows.Add(new AnalysisResultRow
            {
                Category = "PolygonsToCentroids",
                Name = pt.Text ?? "centroid",
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = pt.Id,
                NumericValue = area,
                Details = $"P={perim:F2} m"
            });
        }

        string summary = entities.Count == 0
            ? $"Polygons→centroids: brak poligonów na „{sourceName}”."
            : $"Polygons→centroids: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult AngleBetweenLines(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double minAngleDeg = 0)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline)) continue;
            if (src.Vertices.Count < 3) continue;
            for (int i = 1; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i - 1], b = src.Vertices[i], c = src.Vertices[i + 1];
                double v1x = a.X - b.X, v1y = a.Y - b.Y;
                double v2x = c.X - b.X, v2y = c.Y - b.Y;
                double l1 = Math.Sqrt(v1x * v1x + v1y * v1y);
                double l2 = Math.Sqrt(v2x * v2x + v2y * v2y);
                if (l1 < 1e-12 || l2 < 1e-12) continue;
                double cos = Math.Clamp((v1x * v2x + v1y * v2y) / (l1 * l2), -1, 1);
                double ang = Math.Acos(cos) * 180.0 / Math.PI;
                if (ang < minAngleDeg) continue;
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [b.Clone()],
                    Text = $"{ang:F1}°",
                    ObjectCode = "LINE_ANGLE",
                    Attributes =
                    {
                        ["analysis"] = "AngleBetweenLines",
                        ["angle_deg"] = ang.ToString("F2", Inv),
                        ["source"] = src.Text ?? src.Kind.ToString()
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "AngleBetweenLines",
                    Name = e.Text,
                    Value = ang.ToString("F2", Inv),
                    Unit = "°",
                    EntityId = e.Id,
                    NumericValue = ang
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Angle between lines: brak kątów ≥{minAngleDeg:F0}° na „{sourceName}”."
            : $"Angle between lines: {entities.Count} kąt(ów) ≥{minAngleDeg:F0}° („{sourceName}”).";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult OrientedBoundingBoxes(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double padMeters = 0)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 2) continue;
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            double sxx = 0, sxy = 0, syy = 0;
            foreach (MapVertex v in src.Vertices)
            {
                double dx = v.X - cx, dy = v.Y - cy;
                sxx += dx * dx;
                sxy += dx * dy;
                syy += dy * dy;
            }

            double n = src.Vertices.Count;
            sxx /= n; sxy /= n; syy /= n;
            double trace = sxx + syy;
            double det = sxx * syy - sxy * sxy;
            double disc = Math.Max(0, trace * trace * 0.25 - det);
            double l1 = trace * 0.5 + Math.Sqrt(disc);
            double ax = 1, ay = 0;
            if (Math.Abs(sxy) > 1e-12 || Math.Abs(sxx - l1) > 1e-12)
            {
                ax = sxy;
                ay = l1 - sxx;
                double len = Math.Sqrt(ax * ax + ay * ay);
                if (len > 1e-12) { ax /= len; ay /= len; }
                else { ax = 1; ay = 0; }
            }

            double bx = -ay, by = ax;
            double minA = double.PositiveInfinity, maxA = double.NegativeInfinity;
            double minB = double.PositiveInfinity, maxB = double.NegativeInfinity;
            foreach (MapVertex v in src.Vertices)
            {
                double dx = v.X - cx, dy = v.Y - cy;
                double pa = dx * ax + dy * ay;
                double pb = dx * bx + dy * by;
                minA = Math.Min(minA, pa); maxA = Math.Max(maxA, pa);
                minB = Math.Min(minB, pb); maxB = Math.Max(maxB, pb);
            }

            minA -= padMeters; maxA += padMeters;
            minB -= padMeters; maxB += padMeters;
            List<MapVertex> rect =
            [
                new MapVertex(cx + minA * ax + minB * bx, cy + minA * ay + minB * by),
                new MapVertex(cx + maxA * ax + minB * bx, cy + maxA * ay + minB * by),
                new MapVertex(cx + maxA * ax + maxB * bx, cy + maxA * ay + maxB * by),
                new MapVertex(cx + minA * ax + maxB * bx, cy + minA * ay + maxB * by)
            ];
            double area = DrawingGeometry.PolygonArea(rect);
            double w = maxA - minA, h = maxB - minB;
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = rect,
                Text = src.Text ?? "OBB",
                ObjectCode = "ORIENTED_BBOX",
                Attributes =
                {
                    ["analysis"] = "OrientedBoundingBoxes",
                    ["area_m2"] = area.ToString("F3", Inv),
                    ["w_m"] = w.ToString("F3", Inv),
                    ["h_m"] = h.ToString("F3", Inv),
                    ["pad_m"] = padMeters.ToString("F3", Inv)
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "OrientedBoundingBoxes",
                Name = e.Text ?? "OBB",
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = e.Id,
                NumericValue = area
            });
        }

        string summary = entities.Count == 0
            ? $"Oriented BBOX: brak obiektów na „{sourceName}”."
            : $"Oriented BBOX: {entities.Count} z „{sourceName}” (pad={padMeters:F2} m).";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult PolylineToBbox(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline)) continue;
            if (src.Vertices.Count < 2) continue;
            if (!DrawingGeometry.TryGetExtent(src.Vertices, out double minX, out double minY, out double maxX, out double maxY))
                continue;
            List<MapVertex> rect =
            [
                new MapVertex(minX, minY),
                new MapVertex(maxX, minY),
                new MapVertex(maxX, maxY),
                new MapVertex(minX, maxY)
            ];
            double area = DrawingGeometry.PolygonArea(rect);
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = rect,
                Text = src.Text ?? "bbox",
                ObjectCode = "POLYLINE_BBOX",
                Attributes =
                {
                    ["analysis"] = "PolylineToBbox",
                    ["area_m2"] = area.ToString("F3", Inv),
                    ["w_m"] = (maxX - minX).ToString("F3", Inv),
                    ["h_m"] = (maxY - minY).ToString("F3", Inv)
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "PolylineToBbox",
                Name = e.Text ?? "bbox",
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = e.Id,
                NumericValue = area
            });
        }

        string summary = entities.Count == 0
            ? $"Polyline→BBOX: brak linii na „{sourceName}”."
            : $"Polyline→BBOX: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala L: 50–53 ──────────────────────────────────────────────────────

    public static ToolboxResult ExplodeToSegments(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            foreach (var (a, b) in DrawingGeometry.EnumerateSegments(src))
            {
                if (Dist(a, b) < 1e-12) continue;
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [a.Clone(), b.Clone()],
                    Text = src.Text ?? "seg",
                    ObjectCode = "EXPLODE_SEG",
                    Attributes =
                    {
                        ["analysis"] = "ExplodeToSegments",
                        ["length_m"] = Dist(a, b).ToString("F3", Inv),
                        ["source"] = src.Text ?? src.Kind.ToString()
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "ExplodeToSegments",
                    Name = e.Text ?? "seg",
                    Value = Dist(a, b).ToString("F3", Inv),
                    Unit = "m",
                    EntityId = e.Id,
                    NumericValue = Dist(a, b)
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Explode→segments: brak odcinków na „{sourceName}”."
            : $"Explode→segments: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult SnapVertices(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double tolMeters = 0.05)
    {
        if (tolMeters < 0) throw new ArgumentOutOfRangeException(nameof(tolMeters));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var srcList = document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0).ToList();
        if (srcList.Count == 0)
            return new ToolboxResult([], [], $"Snap vertices: brak obiektów na „{sourceName}”.");

        var anchors = srcList.SelectMany(e => e.Vertices).Select(v => v.Clone()).ToList();
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int snapped = 0;
        foreach (DrawingEntity src in srcList)
        {
            var verts = new List<MapVertex>();
            foreach (MapVertex v in src.Vertices)
            {
                MapVertex best = v;
                double bestD = double.PositiveInfinity;
                foreach (MapVertex a in anchors)
                {
                    double d = Dist(v, a);
                    if (d < bestD) { bestD = d; best = a; }
                }

                if (bestD > 0 && bestD <= tolMeters)
                {
                    verts.Add(best.Clone());
                    snapped++;
                }
                else verts.Add(v.Clone());
            }

            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = verts;
            clone.Attributes["analysis"] = "SnapVertices";
            clone.Attributes["tol_m"] = tolMeters.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "SnapVertices",
                Name = src.Text ?? src.Kind.ToString(),
                Value = snapped.ToString(Inv),
                Unit = "snap",
                EntityId = clone.Id,
                NumericValue = snapped
            });
        }

        return new ToolboxResult(entities, rows,
            $"Snap vertices: {entities.Count} obiekt(ów), Σsnap≈{snapped} (tol={tolMeters:F3} m) „{sourceName}”.");
    }

    public static ToolboxResult FilterByMinLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double minLengthMeters = 1)
    {
        if (minLengthMeters < 0) throw new ArgumentOutOfRangeException(nameof(minLengthMeters));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline)) continue;
            if (src.Vertices.Count < 2) continue;
            double len = DrawingGeometry.PolylineLength(src.Vertices);
            if (len < minLengthMeters) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMinLength";
            clone.Attributes["length_m"] = len.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMinLength",
                Name = src.Text ?? src.Kind.ToString(),
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = len
            });
        }

        string summary = entities.Count == 0
            ? $"Filter by min length (≥{minLengthMeters:F2} m): brak na „{sourceName}”."
            : $"Filter by min length (≥{minLengthMeters:F2} m): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult PointsAlongLines(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double stepMeters = 5)
    {
        if (stepMeters <= 0) throw new ArgumentOutOfRangeException(nameof(stepMeters));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline)) continue;
            if (src.Vertices.Count < 2) continue;
            double total = DrawingGeometry.PolylineLength(src.Vertices);
            for (double d = 0; d <= total + 1e-9; d += stepMeters)
            {
                MapVertex p = PointAt(src.Vertices, Math.Min(d, total));
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [p],
                    Text = $"s={d:F1}",
                    ObjectCode = "PTS_ALONG",
                    Attributes =
                    {
                        ["analysis"] = "PointsAlongLines",
                        ["station_m"] = d.ToString("F3", Inv),
                        ["source"] = src.Text ?? src.Kind.ToString()
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "PointsAlongLines",
                    Name = e.Text,
                    Value = d.ToString("F2", Inv),
                    Unit = "m",
                    EntityId = e.Id,
                    NumericValue = d
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Points along lines: brak linii na „{sourceName}”."
            : $"Points along lines (Δ={stepMeters:F2} m): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala M: 54–57 ──────────────────────────────────────────────────────

    public static ToolboxResult OffsetLines(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double offsetMeters = 1)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline)) continue;
            if (src.Vertices.Count < 2) continue;
            List<MapVertex>? off = OffsetPolyline(src.Vertices, offsetMeters);
            if (off is null || off.Count < 2) continue;
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polyline,
                Vertices = off,
                Text = src.Text ?? "offset",
                ObjectCode = "OFFSET_LINE",
                Attributes =
                {
                    ["analysis"] = "OffsetLines",
                    ["offset_m"] = offsetMeters.ToString("F3", Inv),
                    ["source"] = src.Text ?? src.Kind.ToString()
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "OffsetLines",
                Name = e.Text ?? "offset",
                Value = offsetMeters.ToString("F2", Inv),
                Unit = "m",
                EntityId = e.Id,
                NumericValue = offsetMeters
            });
        }

        string summary = entities.Count == 0
            ? $"Offset lines: brak linii na „{sourceName}”."
            : $"Offset lines ({offsetMeters:F2} m): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult DeleteDuplicateGeometries(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double tolMeters = 0.01)
    {
        if (tolMeters < 0) throw new ArgumentOutOfRangeException(nameof(tolMeters));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var srcList = document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0).ToList();
        var kept = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in srcList)
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            bool dup = kept.Any(k =>
            {
                double kx = k.Vertices.Average(v => v.X);
                double ky = k.Vertices.Average(v => v.Y);
                return Dist(new MapVertex(cx, cy), new MapVertex(kx, ky)) <= tolMeters &&
                       k.Vertices.Count == src.Vertices.Count &&
                       k.Kind == src.Kind;
            });
            if (dup) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "DeleteDuplicateGeometries";
            kept.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "DeleteDuplicateGeometries",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "keep",
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        return new ToolboxResult(kept, rows,
            $"Delete duplicates: {kept.Count} keep / {dropped} drop (tol={tolMeters:F3} m) „{sourceName}”.");
    }

    public static ToolboxResult AddSequentialIds(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int startId = 1)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int id = startId;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "AddSequentialIds";
            clone.Attributes["seq_id"] = id.ToString(Inv);
            if (string.IsNullOrWhiteSpace(clone.Text))
                clone.Text = id.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "AddSequentialIds",
                Name = clone.Text ?? id.ToString(Inv),
                Value = id.ToString(Inv),
                Unit = "",
                EntityId = clone.Id,
                NumericValue = id
            });
            id++;
        }

        string summary = entities.Count == 0
            ? $"Add sequential IDs: brak obiektów na „{sourceName}”."
            : $"Add sequential IDs: {entities.Count} ({startId}…{id - 1}) „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult SimplifyByVertexBudget(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int maxVertices = 8)
    {
        if (maxVertices < 2) throw new ArgumentOutOfRangeException(nameof(maxVertices));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count <= maxVertices)
            {
                var passthrough = src.Clone();
                passthrough.Id = Guid.NewGuid().ToString("N");
                passthrough.LayerId = resultLayerId;
                passthrough.Attributes["analysis"] = "SimplifyByVertexBudget";
                passthrough.Attributes["before"] = src.Vertices.Count.ToString(Inv);
                passthrough.Attributes["after"] = src.Vertices.Count.ToString(Inv);
                entities.Add(passthrough);
                rows.Add(new AnalysisResultRow
                {
                    Category = "SimplifyByVertexBudget",
                    Name = src.Text ?? src.Kind.ToString(),
                    Value = src.Vertices.Count.ToString(Inv),
                    Unit = "vt",
                    EntityId = passthrough.Id,
                    NumericValue = src.Vertices.Count
                });
                continue;
            }

            // keep endpoints + evenly spaced samples
            int keep = maxVertices;
            bool closed = src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle;
            var simplified = new List<MapVertex>();
            for (int i = 0; i < keep; i++)
            {
                double t = (double)i / (keep - (closed ? 0 : 1));
                if (!closed && i == keep - 1) t = 1;
                int idx = (int)Math.Round(t * (src.Vertices.Count - 1));
                idx = Math.Clamp(idx, 0, src.Vertices.Count - 1);
                simplified.Add(src.Vertices[idx].Clone());
            }

            // dedupe consecutive
            for (int i = simplified.Count - 1; i > 0; i--)
            {
                if (Dist(simplified[i], simplified[i - 1]) < 1e-12)
                    simplified.RemoveAt(i);
            }

            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = simplified;
            clone.Attributes["analysis"] = "SimplifyByVertexBudget";
            clone.Attributes["before"] = src.Vertices.Count.ToString(Inv);
            clone.Attributes["after"] = simplified.Count.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "SimplifyByVertexBudget",
                Name = src.Text ?? src.Kind.ToString(),
                Value = $"{src.Vertices.Count}→{simplified.Count}",
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = simplified.Count
            });
        }

        string summary = entities.Count == 0
            ? $"Simplify (max {maxVertices} vt): brak obiektów na „{sourceName}”."
            : $"Simplify (max {maxVertices} vt): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala N: 58–61 ──────────────────────────────────────────────────────

    public static ToolboxResult SplitLinesByMaxLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double maxLengthMeters = 10)
    {
        if (maxLengthMeters <= 0) throw new ArgumentOutOfRangeException(nameof(maxLengthMeters));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline)) continue;
            if (src.Vertices.Count < 2) continue;
            double total = DrawingGeometry.PolylineLength(src.Vertices);
            for (double start = 0; start < total - 1e-9; start += maxLengthMeters)
            {
                double end = Math.Min(total, start + maxLengthMeters);
                MapVertex a = PointAt(src.Vertices, start);
                MapVertex b = PointAt(src.Vertices, end);
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [a, b],
                    Text = src.Text ?? "chunk",
                    ObjectCode = "SPLIT_MAXLEN",
                    Attributes =
                    {
                        ["analysis"] = "SplitLinesByMaxLength",
                        ["from_m"] = start.ToString("F3", Inv),
                        ["to_m"] = end.ToString("F3", Inv),
                        ["length_m"] = (end - start).ToString("F3", Inv)
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "SplitLinesByMaxLength",
                    Name = e.Text ?? "chunk",
                    Value = (end - start).ToString("F2", Inv),
                    Unit = "m",
                    EntityId = e.Id,
                    NumericValue = end - start
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Split by max length: brak linii na „{sourceName}”."
            : $"Split by max length (≤{maxLengthMeters:F1} m): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult MeanCoordinates(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var pts = document.Entities
            .Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0)
            .Select(e => new MapVertex(e.Vertices.Average(v => v.X), e.Vertices.Average(v => v.Y)))
            .ToList();
        if (pts.Count == 0)
            return new ToolboxResult([], [], $"Mean coordinates: brak obiektów na „{sourceName}”.");

        double mx = pts.Average(p => p.X), my = pts.Average(p => p.Y);
        var marker = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Point,
            Vertices = [new MapVertex(mx, my)],
            Text = "μ",
            ObjectCode = "MEAN_XY",
            Attributes =
            {
                ["analysis"] = "MeanCoordinates",
                ["n"] = pts.Count.ToString(Inv),
                ["x"] = mx.ToString("F3", Inv),
                ["y"] = my.ToString("F3", Inv)
            }
        };
        var rows = new List<AnalysisResultRow>
        {
            new() { Category = "MeanCoordinates", Name = "n", Value = pts.Count.ToString(Inv), Unit = "", NumericValue = pts.Count },
            new() { Category = "MeanCoordinates", Name = "x", Value = mx.ToString("F3", Inv), Unit = "m", NumericValue = mx, EntityId = marker.Id },
            new() { Category = "MeanCoordinates", Name = "y", Value = my.ToString("F3", Inv), Unit = "m", NumericValue = my, EntityId = marker.Id }
        };
        return new ToolboxResult([marker], rows,
            $"Mean coordinates: n={pts.Count}, μ=({mx:F2},{my:F2}) „{sourceName}”.");
    }

    public static ToolboxResult RectGridFromExtent(
        DrawingDocument document, string sourceLayerId, string resultLayerId,
        double cellWidth = 10, double cellHeight = 10)
    {
        if (cellWidth <= 0 || cellHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(cellWidth));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var all = document.Entities.Where(e => e.LayerId == sourceLayerId).SelectMany(e => e.Vertices).ToList();
        if (!DrawingGeometry.TryGetExtent(all, out double minX, out double minY, out double maxX, out double maxY))
            return new ToolboxResult([], [], $"Rect grid: brak zasięgu na „{sourceName}”.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int col = 0;
        for (double x = minX; x < maxX - 1e-9; x += cellWidth, col++)
        {
            int row = 0;
            for (double y = minY; y < maxY - 1e-9; y += cellHeight, row++)
            {
                double x2 = Math.Min(x + cellWidth, maxX);
                double y2 = Math.Min(y + cellHeight, maxY);
                List<MapVertex> rect =
                [
                    new MapVertex(x, y), new MapVertex(x2, y), new MapVertex(x2, y2), new MapVertex(x, y2)
                ];
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = rect,
                    Text = $"c{col}r{row}",
                    ObjectCode = "RECT_GRID",
                    Attributes =
                    {
                        ["analysis"] = "RectGridFromExtent",
                        ["col"] = col.ToString(Inv),
                        ["row"] = row.ToString(Inv)
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "RectGridFromExtent",
                    Name = e.Text,
                    Value = DrawingGeometry.PolygonArea(rect).ToString("F2", Inv),
                    Unit = "m²",
                    EntityId = e.Id,
                    NumericValue = DrawingGeometry.PolygonArea(rect)
                });
            }
        }

        return new ToolboxResult(entities, rows,
            $"Rect grid ({cellWidth:F1}×{cellHeight:F1} m): {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByAspectRatio(
        DrawingDocument document, string sourceLayerId, string resultLayerId,
        double minAspect = 0.25, double maxAspect = 4)
    {
        if (minAspect < 0 || maxAspect < minAspect)
            throw new ArgumentOutOfRangeException(nameof(minAspect));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e =>
                     e.LayerId == sourceLayerId &&
                     (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) &&
                     e.Vertices.Count >= 3))
        {
            if (!DrawingGeometry.TryGetExtent(src.Vertices, out double minX, out double minY, out double maxX, out double maxY))
                continue;
            double w = Math.Max(1e-12, maxX - minX);
            double h = Math.Max(1e-12, maxY - minY);
            double aspect = w / h;
            if (aspect < minAspect || aspect > maxAspect) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByAspectRatio";
            clone.Attributes["aspect"] = aspect.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByAspectRatio",
                Name = src.Text ?? src.Kind.ToString(),
                Value = aspect.ToString("F3", Inv),
                Unit = "w/h",
                EntityId = clone.Id,
                NumericValue = aspect
            });
        }

        string summary = entities.Count == 0
            ? $"Filter by aspect [{minAspect:F2}…{maxAspect:F2}]: brak na „{sourceName}”."
            : $"Filter by aspect [{minAspect:F2}…{maxAspect:F2}]: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    // ── Fala O: 62–65 ──────────────────────────────────────────────────────

    public static ToolboxResult SortByLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId, bool descending = true)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var scored = document.Entities
            .Where(e => e.LayerId == sourceLayerId &&
                        e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline &&
                        e.Vertices.Count >= 2)
            .Select(e => (Entity: e, Len: DrawingGeometry.PolylineLength(e.Vertices)))
            .ToList();
        scored = descending
            ? scored.OrderByDescending(s => s.Len).ToList()
            : scored.OrderBy(s => s.Len).ToList();

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int rank = 1;
        foreach (var (src, len) in scored)
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "SortByLength";
            clone.Attributes["rank"] = rank.ToString(Inv);
            clone.Attributes["length_m"] = len.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "SortByLength",
                Name = $"#{rank} {src.Text ?? src.Kind.ToString()}",
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = len
            });
            rank++;
        }

        string summary = entities.Count == 0
            ? $"Sort by length: brak linii na „{sourceName}”."
            : $"Sort by length ({(descending ? "desc" : "asc")}): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult NearestNeighborConnect(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var centers = document.Entities
            .Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0)
            .Select(e => (Id: e.Id, Label: e.Text ?? e.Kind.ToString(),
                C: new MapVertex(e.Vertices.Average(v => v.X), e.Vertices.Average(v => v.Y))))
            .ToList();
        if (centers.Count < 2)
            return new ToolboxResult([], [], $"Nearest neighbor: za mało obiektów na „{sourceName}”.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        for (int i = 0; i < centers.Count; i++)
        {
            int bestJ = -1;
            double bestD = double.PositiveInfinity;
            for (int j = 0; j < centers.Count; j++)
            {
                if (i == j) continue;
                double d = Dist(centers[i].C, centers[j].C);
                if (d < bestD) { bestD = d; bestJ = j; }
            }

            if (bestJ < 0) continue;
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [centers[i].C.Clone(), centers[bestJ].C.Clone()],
                Text = $"{centers[i].Label}→{centers[bestJ].Label}",
                ObjectCode = "NN_CONNECT",
                Attributes =
                {
                    ["analysis"] = "NearestNeighborConnect",
                    ["dist_m"] = bestD.ToString("F3", Inv)
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "NearestNeighborConnect",
                Name = e.Text,
                Value = bestD.ToString("F3", Inv),
                Unit = "m",
                EntityId = e.Id,
                NumericValue = bestD
            });
        }

        return new ToolboxResult(entities, rows,
            $"Nearest neighbor: {entities.Count} połączeń z „{sourceName}”.");
    }

    public static ToolboxResult RandomPointsInPolygons(
        DrawingDocument document, string sourceLayerId, string resultLayerId,
        int pointsPerPolygon = 3, int seed = 7)
    {
        if (pointsPerPolygon < 1) throw new ArgumentOutOfRangeException(nameof(pointsPerPolygon));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var rnd = new Random(seed);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e =>
                     e.LayerId == sourceLayerId &&
                     (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) &&
                     e.Vertices.Count >= 3))
        {
            if (!DrawingGeometry.TryGetExtent(src.Vertices, out double minX, out double minY, out double maxX, out double maxY))
                continue;
            int added = 0, attempts = 0;
            while (added < pointsPerPolygon && attempts < pointsPerPolygon * 200)
            {
                attempts++;
                double x = minX + rnd.NextDouble() * (maxX - minX);
                double y = minY + rnd.NextDouble() * (maxY - minY);
                var p = new MapVertex(x, y);
                if (!DrawingGeometry.PointInPolygon(p, src.Vertices)) continue;
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [p],
                    Text = $"{src.Text ?? "poly"}#{added + 1}",
                    ObjectCode = "RND_IN_POLY",
                    Attributes =
                    {
                        ["analysis"] = "RandomPointsInPolygons",
                        ["source"] = src.Text ?? src.Kind.ToString()
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "RandomPointsInPolygons",
                    Name = e.Text,
                    Value = "1",
                    Unit = "",
                    EntityId = e.Id,
                    NumericValue = 1
                });
                added++;
            }
        }

        string summary = entities.Count == 0
            ? $"Random points in polygons: brak punktów z „{sourceName}”."
            : $"Random points in polygons: {entities.Count} (≤{pointsPerPolygon}/poly, seed={seed}) „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult CentroidsConvexHull(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var cents = document.Entities
            .Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0)
            .Select(e => new MapVertex(e.Vertices.Average(v => v.X), e.Vertices.Average(v => v.Y)))
            .ToList();
        if (cents.Count < 3)
            return new ToolboxResult([], [], $"Centroids hull: za mało centroidów na „{sourceName}”.");

        // monotone chain
        var pts = cents.OrderBy(p => p.X).ThenBy(p => p.Y).Select(p => p.Clone()).ToList();
        List<MapVertex> lower = [];
        foreach (MapVertex p in pts)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0) lower.RemoveAt(lower.Count - 1);
            lower.Add(p.Clone());
        }
        List<MapVertex> upper = [];
        for (int i = pts.Count - 1; i >= 0; i--)
        {
            MapVertex p = pts[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0) upper.RemoveAt(upper.Count - 1);
            upper.Add(p.Clone());
        }

        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        var hull = lower.Concat(upper).ToList();
        if (hull.Count < 3)
            return new ToolboxResult([], [], $"Centroids hull: zdegenerowane z „{sourceName}”.");

        double area = DrawingGeometry.PolygonArea(hull);
        var e = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Polygon,
            Vertices = hull,
            Text = "cent_hull",
            ObjectCode = "CENT_HULL",
            Attributes =
            {
                ["analysis"] = "CentroidsConvexHull",
                ["n"] = cents.Count.ToString(Inv),
                ["area_m2"] = area.ToString("F3", Inv)
            }
        };
        return new ToolboxResult(
            [e],
            [new AnalysisResultRow
            {
                Category = "CentroidsConvexHull",
                Name = "hull",
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = e.Id,
                NumericValue = area
            }],
            $"Centroids hull: n={cents.Count}, A={area:F2} m² („{sourceName}”).");
    }

    // ── Fala P: 66–69 ──────────────────────────────────────────────────────

    public static ToolboxResult FilterByVertexCount(
        DrawingDocument document, string sourceLayerId, string resultLayerId,
        int minVertices = 3, int maxVertices = 1000)
    {
        if (minVertices < 0 || maxVertices < minVertices)
            throw new ArgumentOutOfRangeException(nameof(minVertices));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int n = src.Vertices.Count;
            if (n < minVertices || n > maxVertices) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByVertexCount";
            clone.Attributes["vtx"] = n.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByVertexCount",
                Name = src.Text ?? src.Kind.ToString(),
                Value = n.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = n
            });
        }

        string summary = entities.Count == 0
            ? $"Filter by vertex count [{minVertices}…{maxVertices}]: brak na „{sourceName}”."
            : $"Filter by vertex count [{minVertices}…{maxVertices}]: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult SegmentLengthStats(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var lens = new List<double>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            foreach (var (a, b) in DrawingGeometry.EnumerateSegments(src))
            {
                double d = Dist(a, b);
                if (d > 1e-12) lens.Add(d);
            }
        }

        if (lens.Count == 0)
            return new ToolboxResult([], [], $"Segment length stats: brak odcinków na „{sourceName}”.");

        double mean = lens.Average(), min = lens.Min(), max = lens.Max(), sum = lens.Sum();
        var rows = new List<AnalysisResultRow>
        {
            new() { Category = "SegmentLengthStats", Name = "n", Value = lens.Count.ToString(Inv), Unit = "", NumericValue = lens.Count },
            new() { Category = "SegmentLengthStats", Name = "sum", Value = sum.ToString("F3", Inv), Unit = "m", NumericValue = sum },
            new() { Category = "SegmentLengthStats", Name = "mean", Value = mean.ToString("F3", Inv), Unit = "m", NumericValue = mean },
            new() { Category = "SegmentLengthStats", Name = "min", Value = min.ToString("F3", Inv), Unit = "m", NumericValue = min },
            new() { Category = "SegmentLengthStats", Name = "max", Value = max.ToString("F3", Inv), Unit = "m", NumericValue = max }
        };
        var marker = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Point,
            Vertices = [new MapVertex(0, 0)],
            Text = $"L̄={mean:F2}",
            ObjectCode = "SEG_LEN_STATS",
            Attributes =
            {
                ["analysis"] = "SegmentLengthStats",
                ["n"] = lens.Count.ToString(Inv),
                ["mean"] = mean.ToString("F3", Inv),
                ["min"] = min.ToString("F3", Inv),
                ["max"] = max.ToString("F3", Inv)
            }
        };
        return new ToolboxResult([marker], rows,
            $"Segment length stats: n={lens.Count}, mean={mean:F2} m, min={min:F2}, max={max:F2} („{sourceName}”).");
    }

    public static ToolboxResult ConcentricBuffers(
        DrawingDocument document, string sourceLayerId, string resultLayerId,
        int rings = 3, double stepMeters = 2)
    {
        if (rings < 1 || stepMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(rings));
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            for (int i = 1; i <= rings; i++)
            {
                double r = stepMeters * i;
                List<MapVertex> ring = CircleRing(new MapVertex(cx, cy), r, 24);
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = ring,
                    Text = $"r{i}",
                    ObjectCode = "CONC_BUF",
                    Attributes =
                    {
                        ["analysis"] = "ConcentricBuffers",
                        ["ring"] = i.ToString(Inv),
                        ["radius_m"] = r.ToString("F3", Inv),
                        ["source"] = src.Text ?? src.Kind.ToString()
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "ConcentricBuffers",
                    Name = e.Text,
                    Value = r.ToString("F2", Inv),
                    Unit = "m",
                    EntityId = e.Id,
                    NumericValue = r
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Concentric buffers: brak obiektów na „{sourceName}”."
            : $"Concentric buffers ({rings}×{stepMeters:F1} m): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult ExtractByCentroidExtent(
        DrawingDocument document, string sourceLayerId, string resultLayerId,
        double minX, double minY, double maxX, double maxY)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            if (cx < minX || cx > maxX || cy < minY || cy > maxY) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "ExtractByCentroidExtent";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ExtractByCentroidExtent",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "in",
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        string summary = entities.Count == 0
            ? $"Extract by centroid extent: brak w oknie z „{sourceName}”."
            : $"Extract by centroid extent: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    private static List<MapVertex> CircleRing(MapVertex c, double r, int segs)
    {
        var ring = new List<MapVertex>(segs);
        for (int i = 0; i < segs; i++)
        {
            double a = 2 * Math.PI * i / segs;
            ring.Add(new MapVertex(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)));
        }

        return ring;
    }

    // ── Fala Q: 70–73 ──────────────────────────────────────────────────────

    public static ToolboxResult FilterEmptyGeometries(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            bool empty = src.Vertices.Count == 0 ||
                         (src.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline && src.Vertices.Count < 2) ||
                         (src.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle && src.Vertices.Count < 3);
            if (empty) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterEmptyGeometries";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterEmptyGeometries",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "keep",
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter empty: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult EdgeLengthLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            foreach (var (a, b) in DrawingGeometry.EnumerateSegments(src))
            {
                double len = Dist(a, b);
                if (len < 1e-12) continue;
                MapVertex mid = new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
                var e = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [mid],
                    Text = $"{len:F2} m",
                    ObjectCode = "EDGE_LEN",
                    Attributes =
                    {
                        ["analysis"] = "EdgeLengthLabels",
                        ["length_m"] = len.ToString("F3", Inv),
                        ["source"] = src.Text ?? src.Kind.ToString()
                    }
                };
                entities.Add(e);
                rows.Add(new AnalysisResultRow
                {
                    Category = "EdgeLengthLabels",
                    Name = e.Text,
                    Value = len.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = e.Id,
                    NumericValue = len
                });
            }
        }

        string summary = entities.Count == 0
            ? $"Edge length labels: brak krawędzi na „{sourceName}”."
            : $"Edge length labels: {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult TranslateVerticesAlong(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double shiftMeters = 1)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count < 2) continue;
            var verts = new List<MapVertex>();
            for (int i = 0; i < src.Vertices.Count; i++)
            {
                MapVertex cur = src.Vertices[i];
                MapVertex nxt = i + 1 < src.Vertices.Count ? src.Vertices[i + 1] : src.Vertices[i - 1];
                double dx = nxt.X - cur.X, dy = nxt.Y - cur.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-12) { verts.Add(cur.Clone()); continue; }
                dx /= len; dy /= len;
                // if last vertex, use previous direction
                if (i + 1 >= src.Vertices.Count)
                {
                    MapVertex prev = src.Vertices[i - 1];
                    dx = cur.X - prev.X; dy = cur.Y - prev.Y;
                    len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 1e-12) { verts.Add(cur.Clone()); continue; }
                    dx /= len; dy /= len;
                }

                verts.Add(new MapVertex(cur.X + dx * shiftMeters, cur.Y + dy * shiftMeters));
            }

            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = verts;
            clone.Attributes["analysis"] = "TranslateVerticesAlong";
            clone.Attributes["shift_m"] = shiftMeters.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "TranslateVerticesAlong",
                Name = src.Text ?? src.Kind.ToString(),
                Value = shiftMeters.ToString("F2", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = shiftMeters
            });
        }

        string summary = entities.Count == 0
            ? $"Translate vertices along: brak obiektów na „{sourceName}”."
            : $"Translate vertices along ({shiftMeters:F2} m): {entities.Count} z „{sourceName}”.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult PairwiseDistanceMatrix(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var cents = document.Entities
            .Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0)
            .Select(e => (Label: e.Text ?? e.Kind.ToString(),
                C: new MapVertex(e.Vertices.Average(v => v.X), e.Vertices.Average(v => v.Y))))
            .ToList();
        if (cents.Count < 2)
            return new ToolboxResult([], [], $"Pairwise distances: za mało obiektów na „{sourceName}”.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        for (int i = 0; i < cents.Count; i++)
        for (int j = i + 1; j < cents.Count; j++)
        {
            double d = Dist(cents[i].C, cents[j].C);
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [cents[i].C.Clone(), cents[j].C.Clone()],
                Text = $"{cents[i].Label}–{cents[j].Label}",
                ObjectCode = "PAIR_DIST",
                Attributes =
                {
                    ["analysis"] = "PairwiseDistanceMatrix",
                    ["dist_m"] = d.ToString("F3", Inv)
                }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = "PairwiseDistanceMatrix",
                Name = e.Text,
                Value = d.ToString("F3", Inv),
                Unit = "m",
                EntityId = e.Id,
                NumericValue = d
            });
        }

        return new ToolboxResult(entities, rows,
            $"Pairwise distances: {entities.Count} par z „{sourceName}”.");
    }

    // ── Fala R: 74–77 ──────────────────────────────────────────────────────

    public static ToolboxResult CreateStarSpokes(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            var c = new MapVertex(src.Vertices.Average(v => v.X), src.Vertices.Average(v => v.Y));
            int i = 0;
            foreach (MapVertex v in src.Vertices)
            {
                if (Dist(c, v) < 1e-12) continue;
                var spoke = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [c.Clone(), v.Clone()],
                    Text = $"{src.Text ?? src.Kind.ToString()}#{i}",
                    ObjectCode = "STAR_SPOKE",
                    Attributes =
                    {
                        ["analysis"] = "CreateStarSpokes",
                        ["src"] = src.Id
                    }
                };
                entities.Add(spoke);
                rows.Add(new AnalysisResultRow
                {
                    Category = "CreateStarSpokes",
                    Name = spoke.Text,
                    Value = Dist(c, v).ToString("F3", Inv),
                    Unit = "m",
                    EntityId = spoke.Id,
                    NumericValue = Dist(c, v)
                });
                i++;
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Star spokes: brak obiektów na „{sourceName}”."
                : $"Star spokes: {entities.Count} promieni z „{sourceName}”.");
    }

    public static ToolboxResult FilterByEntityKind(
        DrawingDocument document, string sourceLayerId, string resultLayerId, string kindName)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        if (!Enum.TryParse<DrawingEntityKind>(kindName?.Trim() ?? "", true, out DrawingEntityKind want))
            return new ToolboxResult([], [], $"Filter by kind: nieznany kind „{kindName}”.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind != want) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByEntityKind";
            clone.Attributes["kind"] = want.ToString();
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByEntityKind",
                Name = src.Text ?? src.Kind.ToString(),
                Value = want.ToString(),
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter by kind={want}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ExtractUniqueVertices(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var seen = new HashSet<string>();
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            foreach (MapVertex v in src.Vertices)
            {
                string key = $"{Math.Round(v.X, 6).ToString(Inv)}|{Math.Round(v.Y, 6).ToString(Inv)}";
                if (!seen.Add(key)) continue;
                var pt = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [v.Clone()],
                    Text = $"V{entities.Count + 1}",
                    ObjectCode = "UNIQ_VTX",
                    Attributes = { ["analysis"] = "ExtractUniqueVertices" }
                };
                entities.Add(pt);
                rows.Add(new AnalysisResultRow
                {
                    Category = "ExtractUniqueVertices",
                    Name = pt.Text,
                    Value = $"{v.X.ToString("F3", Inv)},{v.Y.ToString("F3", Inv)}",
                    Unit = "",
                    EntityId = pt.Id,
                    NumericValue = entities.Count
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Unique vertices: brak wierzchołków na „{sourceName}”."
                : $"Unique vertices: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult ReverseVertexOrder(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.AsEnumerable().Reverse().Select(v => v.Clone()).ToList();
            clone.Attributes["analysis"] = "ReverseVertexOrder";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ReverseVertexOrder",
                Name = src.Text ?? src.Kind.ToString(),
                Value = clone.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = clone.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Reverse vertices: brak obiektów na „{sourceName}”."
                : $"Reverse vertices: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala S: 78–81 ──────────────────────────────────────────────────────

    public static ToolboxResult SegmentMidpoints(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int i = 0;
            foreach (var (a, b) in DrawingGeometry.EnumerateSegments(src))
            {
                var mid = new MapVertex((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
                double len = Dist(a, b);
                var pt = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [mid],
                    Text = $"{src.Text ?? src.Kind.ToString()}#{i}",
                    ObjectCode = "SEG_MID",
                    Attributes =
                    {
                        ["analysis"] = "SegmentMidpoints",
                        ["len_m"] = len.ToString("F3", Inv)
                    }
                };
                entities.Add(pt);
                rows.Add(new AnalysisResultRow
                {
                    Category = "SegmentMidpoints",
                    Name = pt.Text,
                    Value = len.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = pt.Id,
                    NumericValue = len
                });
                i++;
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Segment midpoints: brak segmentów na „{sourceName}”."
                : $"Segment midpoints: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByBboxDiagonal(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double minDiagonalM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double minD = Math.Max(0, minDiagonalM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double diag = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY));
            if (diag < minD) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByBboxDiagonal";
            clone.Attributes["bbox_diag_m"] = diag.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByBboxDiagonal",
                Name = src.Text ?? src.Kind.ToString(),
                Value = diag.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = diag
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter bbox diag≥{minD:F2} m: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult CloseOpenRings(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            var verts = src.Vertices.Select(v => v.Clone()).ToList();
            bool closed = Dist(verts[0], verts[^1]) <= 1e-9;
            if (!closed && verts.Count >= 2)
                verts.Add(verts[0].Clone());
            clone.Vertices = verts;
            if (clone.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline)
                clone.Kind = DrawingEntityKind.Polygon;
            clone.Attributes["analysis"] = "CloseOpenRings";
            clone.Attributes["was_closed"] = closed ? "1" : "0";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "CloseOpenRings",
                Name = src.Text ?? src.Kind.ToString(),
                Value = closed ? "already" : "closed",
                Unit = "",
                EntityId = clone.Id,
                NumericValue = closed ? 0 : 1
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Close rings: brak obiektów na „{sourceName}”."
                : $"Close rings: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult BearingLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int i = 0;
            foreach (var (a, b) in DrawingGeometry.EnumerateSegments(src))
            {
                double dx = b.X - a.X, dy = b.Y - a.Y;
                if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12) continue;
                double az = Math.Atan2(dx, dy) * 180.0 / Math.PI; // from north, clockwise-ish: atan2(E,N)
                if (az < 0) az += 360;
                var mid = new MapVertex((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
                var label = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Text,
                    Vertices = [mid],
                    Text = $"{az:F1}°",
                    ObjectCode = "BEARING",
                    Attributes =
                    {
                        ["analysis"] = "BearingLabels",
                        ["az_deg"] = az.ToString("F3", Inv)
                    }
                };
                entities.Add(label);
                rows.Add(new AnalysisResultRow
                {
                    Category = "BearingLabels",
                    Name = $"{src.Text ?? src.Kind.ToString()}#{i}",
                    Value = az.ToString("F1", Inv),
                    Unit = "°",
                    EntityId = label.Id,
                    NumericValue = az
                });
                i++;
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Bearing labels: brak segmentów na „{sourceName}”."
                : $"Bearing labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala T: 82–85 ──────────────────────────────────────────────────────

    public static ToolboxResult ChordLines(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            MapVertex a = src.Vertices[0], b = src.Vertices[^1];
            double len = Dist(a, b);
            var chord = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [a.Clone(), b.Clone()],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "CHORD",
                Attributes =
                {
                    ["analysis"] = "ChordLines",
                    ["chord_m"] = len.ToString("F3", Inv)
                }
            };
            entities.Add(chord);
            rows.Add(new AnalysisResultRow
            {
                Category = "ChordLines",
                Name = chord.Text,
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = chord.Id,
                NumericValue = len
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Chord lines: brak obiektów na „{sourceName}”."
                : $"Chord lines: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMinPerimeter(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double minPerimeterM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double minP = Math.Max(0, minPerimeterM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            double peri = 0;
            foreach (var (a, b) in DrawingGeometry.EnumerateSegments(src))
                peri += Dist(a, b);
            if (peri < minP) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMinPerimeter";
            clone.Attributes["peri_m"] = peri.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMinPerimeter",
                Name = src.Text ?? src.Kind.ToString(),
                Value = peri.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = peri
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter peri≥{minP:F2} m: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult KeepEveryNthVertex(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int step)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int n = Math.Max(2, step);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            var kept = new List<MapVertex>();
            for (int i = 0; i < src.Vertices.Count; i++)
            {
                if (i == 0 || i == src.Vertices.Count - 1 || i % n == 0)
                    kept.Add(src.Vertices[i].Clone());
            }
            if (kept.Count < 2) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = kept;
            clone.Attributes["analysis"] = "KeepEveryNthVertex";
            clone.Attributes["step"] = n.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "KeepEveryNthVertex",
                Name = src.Text ?? src.Kind.ToString(),
                Value = $"{src.Vertices.Count}→{kept.Count}",
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = kept.Count
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Keep every {n}th vertex: brak obiektów na „{sourceName}”."
                : $"Keep every {n}th vertex: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult VertexIndexLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            for (int i = 0; i < src.Vertices.Count; i++)
            {
                MapVertex v = src.Vertices[i];
                var label = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Text,
                    Vertices = [v.Clone()],
                    Text = i.ToString(Inv),
                    ObjectCode = "VTX_IDX",
                    Attributes =
                    {
                        ["analysis"] = "VertexIndexLabels",
                        ["i"] = i.ToString(Inv),
                        ["src"] = src.Id
                    }
                };
                entities.Add(label);
                rows.Add(new AnalysisResultRow
                {
                    Category = "VertexIndexLabels",
                    Name = $"{src.Text ?? src.Kind.ToString()}[{i}]",
                    Value = i.ToString(Inv),
                    Unit = "",
                    EntityId = label.Id,
                    NumericValue = i
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Vertex index labels: brak wierzchołków na „{sourceName}”."
                : $"Vertex index labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala U: 86–89 ──────────────────────────────────────────────────────

    public static ToolboxResult AxisAlignedBboxes(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double area = Math.Max(0, maxX - minX) * Math.Max(0, maxY - minY);
            var box = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Rectangle,
                Vertices =
                [
                    new MapVertex(minX, minY), new MapVertex(maxX, minY),
                    new MapVertex(maxX, maxY), new MapVertex(minX, maxY)
                ],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "AABB",
                Attributes =
                {
                    ["analysis"] = "AxisAlignedBboxes",
                    ["area_m2"] = area.ToString("F3", Inv)
                }
            };
            entities.Add(box);
            rows.Add(new AnalysisResultRow
            {
                Category = "AxisAlignedBboxes",
                Name = box.Text,
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = box.Id,
                NumericValue = area
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"AABB: brak obiektów na „{sourceName}”."
                : $"AABB: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMaxPerimeter(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double maxPerimeterM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double maxP = Math.Max(0, maxPerimeterM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            double peri = 0;
            foreach (var (a, b) in DrawingGeometry.EnumerateSegments(src))
                peri += Dist(a, b);
            if (peri > maxP) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMaxPerimeter";
            clone.Attributes["peri_m"] = peri.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMaxPerimeter",
                Name = src.Text ?? src.Kind.ToString(),
                Value = peri.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = peri
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter peri≤{maxP:F2} m: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult DropDegenerateVertices(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double tolMeters)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double tol = Math.Max(1e-9, tolMeters);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 1))
        {
            var cleaned = new List<MapVertex>();
            foreach (MapVertex v in src.Vertices)
            {
                if (cleaned.Count == 0 || Dist(cleaned[^1], v) > tol)
                    cleaned.Add(v.Clone());
            }
            if (cleaned.Count == 0) continue;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = cleaned;
            clone.Attributes["analysis"] = "DropDegenerateVertices";
            clone.Attributes["dropped"] = (src.Vertices.Count - cleaned.Count).ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "DropDegenerateVertices",
                Name = src.Text ?? src.Kind.ToString(),
                Value = $"{src.Vertices.Count}→{cleaned.Count}",
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = cleaned.Count
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Drop degenerate: brak obiektów na „{sourceName}”."
                : $"Drop degenerate (tol={tol:F3} m): {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult CentroidPath(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var cents = document.Entities
            .Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0)
            .Select(e => new MapVertex(e.Vertices.Average(v => v.X), e.Vertices.Average(v => v.Y)))
            .ToList();
        if (cents.Count < 2)
            return new ToolboxResult([], [], $"Centroid path: za mało obiektów na „{sourceName}”.");

        double len = 0;
        for (int i = 0; i + 1 < cents.Count; i++)
            len += Dist(cents[i], cents[i + 1]);
        var path = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Polyline,
            Vertices = cents.Select(c => c.Clone()).ToList(),
            Text = "CentroidPath",
            ObjectCode = "CENT_PATH",
            Attributes =
            {
                ["analysis"] = "CentroidPath",
                ["len_m"] = len.ToString("F3", Inv),
                ["n"] = cents.Count.ToString(Inv)
            }
        };
        var rows = new List<AnalysisResultRow>
        {
            new()
            {
                Category = "CentroidPath",
                Name = path.Text,
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = path.Id,
                NumericValue = len
            }
        };
        return new ToolboxResult([path], rows,
            $"Centroid path: {cents.Count} punktów, L={len:F2} m z „{sourceName}”.");
    }

    // ── Fala V: 90–93 ──────────────────────────────────────────────────────

    public static ToolboxResult SquareBuffers(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double halfSideM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double h = Math.Max(0.01, halfSideM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var box = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Rectangle,
                Vertices =
                [
                    new MapVertex(cx - h, cy - h), new MapVertex(cx + h, cy - h),
                    new MapVertex(cx + h, cy + h), new MapVertex(cx - h, cy + h)
                ],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "SQ_BUF",
                Attributes =
                {
                    ["analysis"] = "SquareBuffers",
                    ["half_m"] = h.ToString("F3", Inv)
                }
            };
            entities.Add(box);
            rows.Add(new AnalysisResultRow
            {
                Category = "SquareBuffers",
                Name = box.Text,
                Value = (4 * h * h).ToString("F3", Inv),
                Unit = "m²",
                EntityId = box.Id,
                NumericValue = 4 * h * h
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Square buffers: brak obiektów na „{sourceName}”."
                : $"Square buffers (±{h:F2} m): {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult SwapXY(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.Y, v.X)).ToList();
            clone.Attributes["analysis"] = "SwapXY";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "SwapXY",
                Name = src.Text ?? src.Kind.ToString(),
                Value = clone.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = clone.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Swap XY: brak obiektów na „{sourceName}”."
                : $"Swap XY: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult LayerExtentPolygon(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var verts = document.Entities
            .Where(e => e.LayerId == sourceLayerId)
            .SelectMany(e => e.Vertices)
            .ToList();
        if (verts.Count == 0)
            return new ToolboxResult([], [], $"Layer extent: brak wierzchołków na „{sourceName}”.");

        double minX = verts.Min(v => v.X), maxX = verts.Max(v => v.X);
        double minY = verts.Min(v => v.Y), maxY = verts.Max(v => v.Y);
        double area = Math.Max(0, maxX - minX) * Math.Max(0, maxY - minY);
        var box = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Rectangle,
            Vertices =
            [
                new MapVertex(minX, minY), new MapVertex(maxX, minY),
                new MapVertex(maxX, maxY), new MapVertex(minX, maxY)
            ],
            Text = $"Extent:{sourceName}",
            ObjectCode = "LYR_EXT",
            Attributes =
            {
                ["analysis"] = "LayerExtentPolygon",
                ["area_m2"] = area.ToString("F3", Inv)
            }
        };
        return new ToolboxResult([box],
        [
            new AnalysisResultRow
            {
                Category = "LayerExtentPolygon",
                Name = box.Text,
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = box.Id,
                NumericValue = area
            }
        ], $"Layer extent: A={area:F2} m² z „{sourceName}”.");
    }

    public static ToolboxResult FeatureCountLabel(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var feats = document.Entities.Where(e => e.LayerId == sourceLayerId).ToList();
        if (feats.Count == 0)
            return new ToolboxResult([], [], $"Feature count: brak obiektów na „{sourceName}”.");

        var withVerts = feats.Where(e => e.Vertices.Count > 0).ToList();
        double cx = withVerts.Count > 0 ? withVerts.SelectMany(e => e.Vertices).Average(v => v.X) : 0;
        double cy = withVerts.Count > 0 ? withVerts.SelectMany(e => e.Vertices).Average(v => v.Y) : 0;
        var label = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Text,
            Vertices = [new MapVertex(cx, cy)],
            Text = $"n={feats.Count}",
            ObjectCode = "FEAT_N",
            Attributes =
            {
                ["analysis"] = "FeatureCountLabel",
                ["n"] = feats.Count.ToString(Inv)
            }
        };
        return new ToolboxResult([label],
        [
            new AnalysisResultRow
            {
                Category = "FeatureCountLabel",
                Name = sourceName,
                Value = feats.Count.ToString(Inv),
                Unit = "obj",
                EntityId = label.Id,
                NumericValue = feats.Count
            }
        ], $"Feature count: n={feats.Count} na „{sourceName}”.");
    }

    // ── Fala W: 94–97 ──────────────────────────────────────────────────────

    public static ToolboxResult CircleBuffers(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double radiusM, int segments = 24)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double r = Math.Max(0.01, radiusM);
        int segs = Math.Clamp(segments, 8, 128);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var ring = new List<MapVertex>(segs);
            for (int i = 0; i < segs; i++)
            {
                double a = 2 * Math.PI * i / segs;
                ring.Add(new MapVertex(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
            }
            var circ = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = ring,
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "CIRC_BUF",
                Attributes =
                {
                    ["analysis"] = "CircleBuffers",
                    ["r_m"] = r.ToString("F3", Inv)
                }
            };
            entities.Add(circ);
            rows.Add(new AnalysisResultRow
            {
                Category = "CircleBuffers",
                Name = circ.Text,
                Value = (Math.PI * r * r).ToString("F3", Inv),
                Unit = "m²",
                EntityId = circ.Id,
                NumericValue = Math.PI * r * r
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Circle buffers: brak obiektów na „{sourceName}”."
                : $"Circle buffers (r={r:F2} m): {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult ClampCoordinates(
        DrawingDocument document, string sourceLayerId, string resultLayerId,
        double minX, double minY, double maxX, double maxY)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        if (maxX < minX) (minX, maxX) = (maxX, minX);
        if (maxY < minY) (minY, maxY) = (maxY, minY);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(
                Math.Clamp(v.X, minX, maxX), Math.Clamp(v.Y, minY, maxY))).ToList();
            clone.Attributes["analysis"] = "ClampCoordinates";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ClampCoordinates",
                Name = src.Text ?? src.Kind.ToString(),
                Value = clone.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = clone.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Clamp coords: brak obiektów na „{sourceName}”."
                : $"Clamp coords [{minX:F1},{minY:F1}]–[{maxX:F1},{maxY:F1}]: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult BboxDiagonals(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            var a = new MapVertex(minX, minY);
            var b = new MapVertex(maxX, maxY);
            double len = Dist(a, b);
            var diag = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [a, b],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "BBOX_DIAG",
                Attributes =
                {
                    ["analysis"] = "BboxDiagonals",
                    ["len_m"] = len.ToString("F3", Inv)
                }
            };
            entities.Add(diag);
            rows.Add(new AnalysisResultRow
            {
                Category = "BboxDiagonals",
                Name = diag.Text,
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = diag.Id,
                NumericValue = len
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox diagonals: brak obiektów na „{sourceName}”."
                : $"BBox diagonals: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult ExcludeByEntityKind(
        DrawingDocument document, string sourceLayerId, string resultLayerId, string kindName)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        if (!Enum.TryParse<DrawingEntityKind>(kindName?.Trim() ?? "", true, out DrawingEntityKind drop))
            return new ToolboxResult([], [], $"Exclude by kind: nieznany kind „{kindName}”.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Kind == drop) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "ExcludeByEntityKind";
            clone.Attributes["excluded"] = drop.ToString();
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ExcludeByEntityKind",
                Name = src.Text ?? src.Kind.ToString(),
                Value = src.Kind.ToString(),
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        return new ToolboxResult(entities, rows,
            $"Exclude kind={drop}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    // ── Fala X: 98–101 ─────────────────────────────────────────────────────

    public static ToolboxResult TriangleMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double halfSideM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double h = Math.Max(0.01, halfSideM);
        double hh = h * Math.Sqrt(3) / 2.0;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var tri = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices =
                [
                    new MapVertex(cx, cy + hh * 2.0 / 3.0),
                    new MapVertex(cx - h, cy - hh / 3.0),
                    new MapVertex(cx + h, cy - hh / 3.0)
                ],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "TRI_MARK",
                Attributes = { ["analysis"] = "TriangleMarkers" }
            };
            entities.Add(tri);
            rows.Add(new AnalysisResultRow
            {
                Category = "TriangleMarkers",
                Name = tri.Text,
                Value = h.ToString("F3", Inv),
                Unit = "m",
                EntityId = tri.Id,
                NumericValue = h
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Triangle markers: brak obiektów na „{sourceName}”."
                : $"Triangle markers: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByTextContains(
        DrawingDocument document, string sourceLayerId, string resultLayerId, string needle)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        string n = needle ?? "";
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            string t = src.Text ?? "";
            if (n.Length > 0 && t.IndexOf(n, StringComparison.OrdinalIgnoreCase) < 0)
            {
                dropped++;
                continue;
            }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByTextContains";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByTextContains",
                Name = t.Length == 0 ? src.Kind.ToString() : t,
                Value = "keep",
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter text contains „{n}”: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ScaleFromOrigin(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double scale)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double s = Math.Abs(scale) < 1e-12 ? 1 : scale;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X * s, v.Y * s)).ToList();
            clone.Attributes["analysis"] = "ScaleFromOrigin";
            clone.Attributes["scale"] = s.ToString("F6", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ScaleFromOrigin",
                Name = src.Text ?? src.Kind.ToString(),
                Value = s.ToString("F3", Inv),
                Unit = "×",
                EntityId = clone.Id,
                NumericValue = s
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Scale from origin: brak obiektów na „{sourceName}”."
                : $"Scale from origin ×{s:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult SegmentCountLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            int segs = DrawingGeometry.EnumerateSegments(src).Count();
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Text,
                Vertices = [new MapVertex(cx, cy)],
                Text = segs.ToString(Inv),
                ObjectCode = "SEG_N",
                Attributes =
                {
                    ["analysis"] = "SegmentCountLabels",
                    ["segs"] = segs.ToString(Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "SegmentCountLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = segs.ToString(Inv),
                Unit = "seg",
                EntityId = label.Id,
                NumericValue = segs
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Segment count labels: brak obiektów na „{sourceName}”."
                : $"Segment count labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala Y: 102–105 ────────────────────────────────────────────────────

    public static ToolboxResult CrossMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double halfLenM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double h = Math.Max(0.01, halfLenM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var hLine = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [new MapVertex(cx - h, cy), new MapVertex(cx + h, cy)],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "X_MARK",
                Attributes = { ["analysis"] = "CrossMarkers", ["arm"] = "h" }
            };
            var vLine = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [new MapVertex(cx, cy - h), new MapVertex(cx, cy + h)],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "X_MARK",
                Attributes = { ["analysis"] = "CrossMarkers", ["arm"] = "v" }
            };
            entities.Add(hLine);
            entities.Add(vLine);
            rows.Add(new AnalysisResultRow
            {
                Category = "CrossMarkers",
                Name = hLine.Text,
                Value = h.ToString("F3", Inv),
                Unit = "m",
                EntityId = hLine.Id,
                NumericValue = h
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Cross markers: brak obiektów na „{sourceName}”."
                : $"Cross markers: {entities.Count / 2} × z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMaxVertexCount(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int maxVertices)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int maxV = Math.Max(0, maxVertices);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count > maxV) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMaxVertexCount";
            clone.Attributes["vt"] = src.Vertices.Count.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMaxVertexCount",
                Name = src.Text ?? src.Kind.ToString(),
                Value = src.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = src.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter vt≤{maxV}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ShearXY(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double shearK)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X + shearK * v.Y, v.Y)).ToList();
            clone.Attributes["analysis"] = "ShearXY";
            clone.Attributes["k"] = shearK.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ShearXY",
                Name = src.Text ?? src.Kind.ToString(),
                Value = shearK.ToString("F3", Inv),
                Unit = "k",
                EntityId = clone.Id,
                NumericValue = shearK
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Shear XY: brak obiektów na „{sourceName}”."
                : $"Shear XY k={shearK:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult AreaLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e =>
                     e.LayerId == sourceLayerId &&
                     (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) &&
                     e.Vertices.Count >= 3))
        {
            double area = Math.Abs(DrawingGeometry.PolygonArea(src.Vertices));
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Text,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"{area:F1} m²",
                ObjectCode = "AREA_LBL",
                Attributes =
                {
                    ["analysis"] = "AreaLabels",
                    ["area_m2"] = area.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "AreaLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = label.Id,
                NumericValue = area
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Area labels: brak poligonów na „{sourceName}”."
                : $"Area labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala Z: 106–109 ────────────────────────────────────────────────────

    public static ToolboxResult ZigZagOffset(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double offsetM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double off = offsetM;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            var verts = new List<MapVertex>();
            for (int i = 0; i < src.Vertices.Count; i++)
            {
                MapVertex cur = src.Vertices[i];
                MapVertex prev = src.Vertices[Math.Max(0, i - 1)];
                MapVertex next = src.Vertices[Math.Min(src.Vertices.Count - 1, i + 1)];
                double dx = next.X - prev.X, dy = next.Y - prev.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-12) { verts.Add(cur.Clone()); continue; }
                double nx = -dy / len, ny = dx / len;
                double s = (i % 2 == 0) ? off : -off;
                verts.Add(new MapVertex(cur.X + nx * s, cur.Y + ny * s));
            }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = verts;
            clone.Attributes["analysis"] = "ZigZagOffset";
            clone.Attributes["off_m"] = off.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ZigZagOffset",
                Name = src.Text ?? src.Kind.ToString(),
                Value = off.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = off
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Zig-zag offset: brak obiektów na „{sourceName}”."
                : $"Zig-zag offset (±{off:F2} m): {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterNonZeroLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double minLengthM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double minL = Math.Max(0, minLengthM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            double len = 0;
            foreach (var (a, b) in DrawingGeometry.EnumerateSegments(src))
                len += Dist(a, b);
            if (len < minL) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterNonZeroLength";
            clone.Attributes["len_m"] = len.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterNonZeroLength",
                Name = src.Text ?? src.Kind.ToString(),
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = len
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter L≥{minL:F3} m: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult NormalizeToUnitBox(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var all = document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0).ToList();
        if (all.Count == 0)
            return new ToolboxResult([], [], $"Normalize unit box: brak obiektów na „{sourceName}”.");

        double minX = all.SelectMany(e => e.Vertices).Min(v => v.X);
        double maxX = all.SelectMany(e => e.Vertices).Max(v => v.X);
        double minY = all.SelectMany(e => e.Vertices).Min(v => v.Y);
        double maxY = all.SelectMany(e => e.Vertices).Max(v => v.Y);
        double w = Math.Max(1e-9, maxX - minX);
        double h = Math.Max(1e-9, maxY - minY);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in all)
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v =>
                new MapVertex((v.X - minX) / w, (v.Y - minY) / h)).ToList();
            clone.Attributes["analysis"] = "NormalizeToUnitBox";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "NormalizeToUnitBox",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "0–1",
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        return new ToolboxResult(entities, rows,
            $"Normalize unit box: {entities.Count} z „{sourceName}” (W={w:F2}, H={h:F2}).");
    }

    public static ToolboxResult PerimeterLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            double peri = 0;
            foreach (var (a, b) in DrawingGeometry.EnumerateSegments(src))
                peri += Dist(a, b);
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Text,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"{peri:F1} m",
                ObjectCode = "PERI_LBL",
                Attributes =
                {
                    ["analysis"] = "PerimeterLabels",
                    ["peri_m"] = peri.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "PerimeterLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = peri.ToString("F3", Inv),
                Unit = "m",
                EntityId = label.Id,
                NumericValue = peri
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Perimeter labels: brak obiektów na „{sourceName}”."
                : $"Perimeter labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AA: 110–113 ───────────────────────────────────────────────────

    public static ToolboxResult ArrowHeads(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double headLenM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double hl = Math.Max(0.01, headLenM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            MapVertex a = src.Vertices[^2], b = src.Vertices[^1];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-12) continue;
            dx /= len; dy /= len;
            double px = -dy, py = dx;
            double wing = hl * 0.45;
            var tip = b.Clone();
            var left = new MapVertex(b.X - dx * hl + px * wing, b.Y - dy * hl + py * wing);
            var right = new MapVertex(b.X - dx * hl - px * wing, b.Y - dy * hl - py * wing);
            foreach (var (p, q, arm) in new[] { (tip, left, "L"), (tip, right, "R") })
            {
                var line = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [p.Clone(), q.Clone()],
                    Text = src.Text ?? src.Kind.ToString(),
                    ObjectCode = "ARROW",
                    Attributes = { ["analysis"] = "ArrowHeads", ["arm"] = arm }
                };
                entities.Add(line);
            }
            rows.Add(new AnalysisResultRow
            {
                Category = "ArrowHeads",
                Name = src.Text ?? src.Kind.ToString(),
                Value = hl.ToString("F3", Inv),
                Unit = "m",
                EntityId = entities[^1].Id,
                NumericValue = hl
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Arrow heads: brak obiektów na „{sourceName}”."
                : $"Arrow heads: {entities.Count / 2} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByObjectCode(
        DrawingDocument document, string sourceLayerId, string resultLayerId, string codeNeedle)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        string n = codeNeedle ?? "";
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            string code = src.ObjectCode ?? "";
            if (n.Length > 0 && code.IndexOf(n, StringComparison.OrdinalIgnoreCase) < 0)
            {
                dropped++;
                continue;
            }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByObjectCode";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByObjectCode",
                Name = src.Text ?? code,
                Value = code,
                Unit = "",
                EntityId = clone.Id,
                NumericValue = 1
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter ObjectCode „{n}”: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult FlipYAboutZero(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X, -v.Y)).ToList();
            clone.Attributes["analysis"] = "FlipYAboutZero";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FlipYAboutZero",
                Name = src.Text ?? src.Kind.ToString(),
                Value = clone.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = clone.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Flip Y: brak obiektów na „{sourceName}”."
                : $"Flip Y about 0: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult BoundingCircles(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int segments = 32)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int segs = Math.Clamp(segments, 12, 128);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var c = new MapVertex(cx, cy);
            double r = src.Vertices.Max(v => Dist(c, v));
            if (r < 1e-12) r = 0.01;
            var ring = new List<MapVertex>(segs);
            for (int i = 0; i < segs; i++)
            {
                double a = 2 * Math.PI * i / segs;
                ring.Add(new MapVertex(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
            }
            var circ = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = ring,
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "BND_CIRC",
                Attributes =
                {
                    ["analysis"] = "BoundingCircles",
                    ["r_m"] = r.ToString("F3", Inv)
                }
            };
            entities.Add(circ);
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingCircles",
                Name = circ.Text,
                Value = r.ToString("F3", Inv),
                Unit = "m",
                EntityId = circ.Id,
                NumericValue = r
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Bounding circles: brak obiektów na „{sourceName}”."
                : $"Bounding circles: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AB: 114–117 ───────────────────────────────────────────────────

    public static ToolboxResult BisectorRays(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double rayLenM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double rl = Math.Max(0.01, rayLenM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 3))
        {
            for (int i = 1; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i - 1], b = src.Vertices[i], c = src.Vertices[i + 1];
                double dx1 = a.X - b.X, dy1 = a.Y - b.Y;
                double dx2 = c.X - b.X, dy2 = c.Y - b.Y;
                double l1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1);
                double l2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);
                if (l1 < 1e-12 || l2 < 1e-12) continue;
                dx1 /= l1; dy1 /= l1;
                dx2 /= l2; dy2 /= l2;
                double bx = dx1 + dx2, by = dy1 + dy2;
                double bl = Math.Sqrt(bx * bx + by * by);
                if (bl < 1e-12) continue;
                bx /= bl; by /= bl;
                var tip = new MapVertex(b.X + bx * rl, b.Y + by * rl);
                var ray = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [b.Clone(), tip],
                    Text = src.Text ?? src.Kind.ToString(),
                    ObjectCode = "BISECT",
                    Attributes = { ["analysis"] = "BisectorRays", ["vi"] = i.ToString(Inv) }
                };
                entities.Add(ray);
                rows.Add(new AnalysisResultRow
                {
                    Category = "BisectorRays",
                    Name = $"{ray.Text}@{i}",
                    Value = rl.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = ray.Id,
                    NumericValue = rl
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Bisector rays: brak wierzchołków kątowych na „{sourceName}”."
                : $"Bisector rays: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMaxArea(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double maxAreaM2)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double maxA = Math.Max(0, maxAreaM2);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 3))
        {
            double area = Math.Abs(DrawingGeometry.PolygonArea(src.Vertices));
            if (area > maxA) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMaxArea";
            clone.Attributes["area_m2"] = area.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMaxArea",
                Name = src.Text ?? src.Kind.ToString(),
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = clone.Id,
                NumericValue = area
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter area≤{maxA:F2} m²: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult FlipXAboutZero(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(-v.X, v.Y)).ToList();
            clone.Attributes["analysis"] = "FlipXAboutZero";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FlipXAboutZero",
                Name = src.Text ?? src.Kind.ToString(),
                Value = clone.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = clone.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Flip X: brak obiektów na „{sourceName}”."
                : $"Flip X about 0: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult AspectRatioLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double w = Math.Max(1e-12, maxX - minX);
            double h = Math.Max(1e-12, maxY - minY);
            double ratio = w / h;
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex((minX + maxX) * 0.5, (minY + maxY) * 0.5)],
                Text = $"W/H={ratio:F2}",
                ObjectCode = "ASPECT",
                Attributes =
                {
                    ["analysis"] = "AspectRatioLabels",
                    ["w_m"] = w.ToString("F3", Inv),
                    ["h_m"] = h.ToString("F3", Inv),
                    ["ratio"] = ratio.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "AspectRatioLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = ratio.ToString("F3", Inv),
                Unit = "W/H",
                EntityId = label.Id,
                NumericValue = ratio
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Aspect ratio labels: brak obiektów na „{sourceName}”."
                : $"Aspect ratio labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AC: 118–121 ───────────────────────────────────────────────────

    public static ToolboxResult InteriorAngleLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 3))
        {
            for (int i = 1; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i - 1], b = src.Vertices[i], c = src.Vertices[i + 1];
                double dx1 = a.X - b.X, dy1 = a.Y - b.Y;
                double dx2 = c.X - b.X, dy2 = c.Y - b.Y;
                double l1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1);
                double l2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);
                if (l1 < 1e-12 || l2 < 1e-12) continue;
                double cos = Math.Clamp((dx1 * dx2 + dy1 * dy2) / (l1 * l2), -1, 1);
                double deg = Math.Acos(cos) * 180.0 / Math.PI;
                var label = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [b.Clone()],
                    Text = $"{deg:F1}°",
                    ObjectCode = "ANGLE",
                    Attributes =
                    {
                        ["analysis"] = "InteriorAngleLabels",
                        ["vi"] = i.ToString(Inv),
                        ["deg"] = deg.ToString("F2", Inv)
                    }
                };
                entities.Add(label);
                rows.Add(new AnalysisResultRow
                {
                    Category = "InteriorAngleLabels",
                    Name = $"{src.Text ?? src.Kind.ToString()}@{i}",
                    Value = deg.ToString("F2", Inv),
                    Unit = "°",
                    EntityId = label.Id,
                    NumericValue = deg
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Interior angle labels: brak kątów na „{sourceName}”."
                : $"Interior angle labels: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMinBboxArea(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double minBboxAreaM2)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double minA = Math.Max(0, minBboxAreaM2);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double w = src.Vertices.Max(v => v.X) - src.Vertices.Min(v => v.X);
            double h = src.Vertices.Max(v => v.Y) - src.Vertices.Min(v => v.Y);
            double area = Math.Abs(w * h);
            if (area < minA) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMinBboxArea";
            clone.Attributes["bbox_m2"] = area.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMinBboxArea",
                Name = src.Text ?? src.Kind.ToString(),
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = clone.Id,
                NumericValue = area
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter bbox≥{minA:F2} m²: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult Rotate90CwAboutOrigin(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            // (x,y) → (y, -x)
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.Y, -v.X)).ToList();
            clone.Attributes["analysis"] = "Rotate90CwAboutOrigin";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "Rotate90CwAboutOrigin",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "90",
                Unit = "°CW",
                EntityId = clone.Id,
                NumericValue = 90
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Rotate 90° CW: brak obiektów na „{sourceName}”."
                : $"Rotate 90° CW about origin: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult DiagonalLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double diag = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY));
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex((minX + maxX) * 0.5, (minY + maxY) * 0.5)],
                Text = $"D={diag:F2}",
                ObjectCode = "DIAG",
                Attributes =
                {
                    ["analysis"] = "DiagonalLabels",
                    ["diag_m"] = diag.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "DiagonalLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = diag.ToString("F3", Inv),
                Unit = "m",
                EntityId = label.Id,
                NumericValue = diag
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Diagonal labels: brak obiektów na „{sourceName}”."
                : $"Diagonal labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AD: 122–125 ───────────────────────────────────────────────────

    public static ToolboxResult SegmentTickMarks(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double tickHalfLenM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double half = Math.Max(0.01, tickHalfLenM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            for (int i = 0; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i], b = src.Vertices[i + 1];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-12) continue;
                dx /= len; dy /= len;
                double px = -dy, py = dx;
                var mid = new MapVertex((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
                var tick = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices =
                    [
                        new MapVertex(mid.X - px * half, mid.Y - py * half),
                        new MapVertex(mid.X + px * half, mid.Y + py * half)
                    ],
                    Text = src.Text ?? src.Kind.ToString(),
                    ObjectCode = "TICK",
                    Attributes = { ["analysis"] = "SegmentTickMarks", ["si"] = i.ToString(Inv) }
                };
                entities.Add(tick);
                rows.Add(new AnalysisResultRow
                {
                    Category = "SegmentTickMarks",
                    Name = $"{tick.Text}@{i}",
                    Value = (half * 2).ToString("F3", Inv),
                    Unit = "m",
                    EntityId = tick.Id,
                    NumericValue = half * 2
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Segment ticks: brak segmentów na „{sourceName}”."
                : $"Segment ticks: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMaxBboxArea(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double maxBboxAreaM2)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double maxA = Math.Max(0, maxBboxAreaM2);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double w = src.Vertices.Max(v => v.X) - src.Vertices.Min(v => v.X);
            double h = src.Vertices.Max(v => v.Y) - src.Vertices.Min(v => v.Y);
            double area = Math.Abs(w * h);
            if (area > maxA) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMaxBboxArea";
            clone.Attributes["bbox_m2"] = area.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMaxBboxArea",
                Name = src.Text ?? src.Kind.ToString(),
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = clone.Id,
                NumericValue = area
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter bbox≤{maxA:F2} m²: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult Rotate90CcwAboutOrigin(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            // (x,y) → (-y, x)
            clone.Vertices = src.Vertices.Select(v => new MapVertex(-v.Y, v.X)).ToList();
            clone.Attributes["analysis"] = "Rotate90CcwAboutOrigin";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "Rotate90CcwAboutOrigin",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "90",
                Unit = "°CCW",
                EntityId = clone.Id,
                NumericValue = 90
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Rotate 90° CCW: brak obiektów na „{sourceName}”."
                : $"Rotate 90° CCW about origin: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult ExtentWidthLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double w = maxX - minX;
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex((minX + maxX) * 0.5, (minY + maxY) * 0.5)],
                Text = $"W={w:F2}",
                ObjectCode = "WIDTH",
                Attributes =
                {
                    ["analysis"] = "ExtentWidthLabels",
                    ["w_m"] = w.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "ExtentWidthLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = w.ToString("F3", Inv),
                Unit = "m",
                EntityId = label.Id,
                NumericValue = w
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Extent width labels: brak obiektów na „{sourceName}”."
                : $"Extent width labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AE: 126–129 ───────────────────────────────────────────────────

    public static ToolboxResult VertexDotMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double halfSizeM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double hs = Math.Max(0.01, halfSizeM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            for (int i = 0; i < src.Vertices.Count; i++)
            {
                MapVertex v = src.Vertices[i];
                var diamond = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices =
                    [
                        new MapVertex(v.X, v.Y + hs),
                        new MapVertex(v.X + hs, v.Y),
                        new MapVertex(v.X, v.Y - hs),
                        new MapVertex(v.X - hs, v.Y)
                    ],
                    Text = src.Text ?? src.Kind.ToString(),
                    ObjectCode = "VDOT",
                    Attributes = { ["analysis"] = "VertexDotMarkers", ["vi"] = i.ToString(Inv) }
                };
                entities.Add(diamond);
                rows.Add(new AnalysisResultRow
                {
                    Category = "VertexDotMarkers",
                    Name = $"{diamond.Text}@{i}",
                    Value = hs.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = diamond.Id,
                    NumericValue = hs
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Vertex dots: brak wierzchołków na „{sourceName}”."
                : $"Vertex dots: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterClosedRingsOnly(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double closeTolM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double tol = Math.Max(1e-9, closeTolM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 3))
        {
            bool closed = Dist(src.Vertices[0], src.Vertices[^1]) <= tol;
            if (!closed) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterClosedRingsOnly";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterClosedRingsOnly",
                Name = src.Text ?? src.Kind.ToString(),
                Value = src.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = src.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter closed rings: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult TranslateCentroidToOrigin(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X - cx, v.Y - cy)).ToList();
            clone.Attributes["analysis"] = "TranslateCentroidToOrigin";
            clone.Attributes["dx"] = (-cx).ToString("F3", Inv);
            clone.Attributes["dy"] = (-cy).ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "TranslateCentroidToOrigin",
                Name = src.Text ?? src.Kind.ToString(),
                Value = $"{-cx:F2},{-cy:F2}",
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = Math.Sqrt(cx * cx + cy * cy)
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Translate→origin: brak obiektów na „{sourceName}”."
                : $"Translate centroid→origin: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult ExtentHeightLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double h = maxY - minY;
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex((minX + maxX) * 0.5, (minY + maxY) * 0.5)],
                Text = $"H={h:F2}",
                ObjectCode = "HEIGHT",
                Attributes =
                {
                    ["analysis"] = "ExtentHeightLabels",
                    ["h_m"] = h.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "ExtentHeightLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = h.ToString("F3", Inv),
                Unit = "m",
                EntityId = label.Id,
                NumericValue = h
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Extent height labels: brak obiektów na „{sourceName}”."
                : $"Extent height labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AF: 130–133 ───────────────────────────────────────────────────

    public static ToolboxResult MidSegmentArrows(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double headLenM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double hl = Math.Max(0.01, headLenM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            for (int i = 0; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i], b = src.Vertices[i + 1];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-12) continue;
                dx /= len; dy /= len;
                double px = -dy, py = dx;
                var mid = new MapVertex((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
                var tip = new MapVertex(mid.X + dx * hl, mid.Y + dy * hl);
                double wing = hl * 0.4;
                var left = new MapVertex(tip.X - dx * hl * 0.6 + px * wing, tip.Y - dy * hl * 0.6 + py * wing);
                var right = new MapVertex(tip.X - dx * hl * 0.6 - px * wing, tip.Y - dy * hl * 0.6 - py * wing);
                foreach (var (p, q) in new[] { (mid, tip), (tip, left), (tip, right) })
                {
                    entities.Add(new DrawingEntity
                    {
                        LayerId = resultLayerId,
                        Kind = DrawingEntityKind.Line,
                        Vertices = [p.Clone(), q.Clone()],
                        Text = src.Text ?? src.Kind.ToString(),
                        ObjectCode = "MIDARR",
                        Attributes = { ["analysis"] = "MidSegmentArrows", ["si"] = i.ToString(Inv) }
                    });
                }
                rows.Add(new AnalysisResultRow
                {
                    Category = "MidSegmentArrows",
                    Name = $"{src.Text ?? src.Kind.ToString()}@{i}",
                    Value = hl.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = entities[^1].Id,
                    NumericValue = hl
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Mid-segment arrows: brak segmentów na „{sourceName}”."
                : $"Mid-segment arrows: {rows.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByOddVertexCount(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if ((src.Vertices.Count & 1) == 0) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByOddVertexCount";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByOddVertexCount",
                Name = src.Text ?? src.Kind.ToString(),
                Value = src.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = src.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter odd vertices: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ScaleUniformAboutOrigin(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double scale)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double k = Math.Abs(scale) < 1e-12 ? 1 : scale;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X * k, v.Y * k)).ToList();
            clone.Attributes["analysis"] = "ScaleUniformAboutOrigin";
            clone.Attributes["k"] = k.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ScaleUniformAboutOrigin",
                Name = src.Text ?? src.Kind.ToString(),
                Value = k.ToString("F4", Inv),
                Unit = "×",
                EntityId = clone.Id,
                NumericValue = k
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Scale @0: brak obiektów na „{sourceName}”."
                : $"Scale @0 ×{k:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult CentroidDistanceLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            double d = Math.Sqrt(cx * cx + cy * cy);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"r={d:F2}",
                ObjectCode = "CDIST",
                Attributes =
                {
                    ["analysis"] = "CentroidDistanceLabels",
                    ["d_m"] = d.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "CentroidDistanceLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = d.ToString("F3", Inv),
                Unit = "m",
                EntityId = label.Id,
                NumericValue = d
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Centroid distance labels: brak obiektów na „{sourceName}”."
                : $"Centroid distance labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AG: 134–137 ───────────────────────────────────────────────────

    public static ToolboxResult CornerFilletChords(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double cutDistM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double cut = Math.Max(0.01, cutDistM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 3))
        {
            for (int i = 1; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i - 1], b = src.Vertices[i], c = src.Vertices[i + 1];
                double dx1 = a.X - b.X, dy1 = a.Y - b.Y;
                double dx2 = c.X - b.X, dy2 = c.Y - b.Y;
                double l1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1);
                double l2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);
                if (l1 < 1e-12 || l2 < 1e-12) continue;
                double t1 = Math.Min(cut, l1 * 0.45);
                double t2 = Math.Min(cut, l2 * 0.45);
                var p1 = new MapVertex(b.X + dx1 / l1 * t1, b.Y + dy1 / l1 * t1);
                var p2 = new MapVertex(b.X + dx2 / l2 * t2, b.Y + dy2 / l2 * t2);
                var chord = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [p1, p2],
                    Text = src.Text ?? src.Kind.ToString(),
                    ObjectCode = "FILLET",
                    Attributes = { ["analysis"] = "CornerFilletChords", ["vi"] = i.ToString(Inv) }
                };
                entities.Add(chord);
                rows.Add(new AnalysisResultRow
                {
                    Category = "CornerFilletChords",
                    Name = $"{chord.Text}@{i}",
                    Value = cut.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = chord.Id,
                    NumericValue = cut
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Fillet chords: brak kątów na „{sourceName}”."
                : $"Fillet chords: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByEvenVertexCount(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if ((src.Vertices.Count & 1) != 0) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByEvenVertexCount";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByEvenVertexCount",
                Name = src.Text ?? src.Kind.ToString(),
                Value = src.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = src.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter even vertices: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ReflectAboutYEqualsX(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.Y, v.X)).ToList();
            clone.Attributes["analysis"] = "ReflectAboutYEqualsX";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ReflectAboutYEqualsX",
                Name = src.Text ?? src.Kind.ToString(),
                Value = clone.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = clone.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Reflect y=x: brak obiektów na „{sourceName}”."
                : $"Reflect about y=x: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult BoundingBoxAreaLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double area = Math.Abs((maxX - minX) * (maxY - minY));
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex((minX + maxX) * 0.5, (minY + maxY) * 0.5)],
                Text = $"A={area:F1}",
                ObjectCode = "BBAREA",
                Attributes =
                {
                    ["analysis"] = "BoundingBoxAreaLabels",
                    ["area_m2"] = area.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxAreaLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = label.Id,
                NumericValue = area
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox area labels: brak obiektów na „{sourceName}”."
                : $"BBox area labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AH: 138–141 ───────────────────────────────────────────────────

    public static ToolboxResult DualSideOffsets(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double offsetM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double off = Math.Max(0.01, offsetM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var verts = new List<MapVertex>();
                for (int i = 0; i + 1 < src.Vertices.Count; i++)
                {
                    MapVertex a = src.Vertices[i], b = src.Vertices[i + 1];
                    double dx = b.X - a.X, dy = b.Y - a.Y;
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 1e-12) continue;
                    dx /= len; dy /= len;
                    double px = -dy * side * off, py = dx * side * off;
                    if (verts.Count == 0)
                        verts.Add(new MapVertex(a.X + px, a.Y + py));
                    verts.Add(new MapVertex(b.X + px, b.Y + py));
                }
                if (verts.Count < 2) continue;
                var clone = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polyline,
                    Vertices = verts,
                    Text = src.Text ?? src.Kind.ToString(),
                    ObjectCode = "DUALOFF",
                    Attributes =
                    {
                        ["analysis"] = "DualSideOffsets",
                        ["side"] = side.ToString(Inv),
                        ["off_m"] = off.ToString("F3", Inv)
                    }
                };
                entities.Add(clone);
                rows.Add(new AnalysisResultRow
                {
                    Category = "DualSideOffsets",
                    Name = $"{clone.Text}:{(side < 0 ? "L" : "R")}",
                    Value = off.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = clone.Id,
                    NumericValue = off * side
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Dual offsets: brak linii na „{sourceName}”."
                : $"Dual offsets ±{off:F2} m: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterOpenRingsOnly(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double closeTolM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double tol = Math.Max(1e-9, closeTolM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            bool closed = src.Vertices.Count >= 3 && Dist(src.Vertices[0], src.Vertices[^1]) <= tol;
            if (closed) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterOpenRingsOnly";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterOpenRingsOnly",
                Name = src.Text ?? src.Kind.ToString(),
                Value = src.Vertices.Count.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = src.Vertices.Count
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter open rings: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult NormalizeByDiagonal(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double diag = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY));
            if (diag < 1e-12) diag = 1;
            double cx = (minX + maxX) * 0.5, cy = (minY + maxY) * 0.5;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex((v.X - cx) / diag, (v.Y - cy) / diag)).ToList();
            clone.Attributes["analysis"] = "NormalizeByDiagonal";
            clone.Attributes["diag_m"] = diag.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "NormalizeByDiagonal",
                Name = src.Text ?? src.Kind.ToString(),
                Value = diag.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = diag
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Normalize by diagonal: brak obiektów na „{sourceName}”."
                : $"Normalize by diagonal: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult LayerMeanCentroidLabel(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var pts = document.Entities
            .Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0)
            .Select(e => new MapVertex(e.Vertices.Average(v => v.X), e.Vertices.Average(v => v.Y)))
            .ToList();
        if (pts.Count == 0)
            return new ToolboxResult([], [], $"Layer mean centroid: brak obiektów na „{sourceName}”.");

        double cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y);
        var label = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Point,
            Vertices = [new MapVertex(cx, cy)],
            Text = $"μ n={pts.Count}",
            ObjectCode = "MEANC",
            Attributes =
            {
                ["analysis"] = "LayerMeanCentroidLabel",
                ["n"] = pts.Count.ToString(Inv)
            }
        };
        var row = new AnalysisResultRow
        {
            Category = "LayerMeanCentroidLabel",
            Name = sourceName,
            Value = $"{cx:F3},{cy:F3}",
            Unit = "m",
            EntityId = label.Id,
            NumericValue = pts.Count
        };
        return new ToolboxResult([label], [row],
            $"Layer mean centroid: n={pts.Count} @ ({cx:F2},{cy:F2}) „{sourceName}”.");
    }

    // ── Fala AI: 142–145 ───────────────────────────────────────────────────

    public static ToolboxResult HashMarksAlong(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double spacingM, double halfLenM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double sp = Math.Max(0.05, spacingM);
        double half = Math.Max(0.01, halfLenM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            double traveled = 0;
            double nextAt = 0;
            for (int i = 0; i + 1 < src.Vertices.Count; i++)
            {
                MapVertex a = src.Vertices[i], b = src.Vertices[i + 1];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double seg = Math.Sqrt(dx * dx + dy * dy);
                if (seg < 1e-12) continue;
                double ux = dx / seg, uy = dy / seg;
                double px = -uy, py = ux;
                while (nextAt <= traveled + seg + 1e-9)
                {
                    double t = (nextAt - traveled) / seg;
                    if (t < 0) t = 0;
                    if (t > 1) break;
                    var mid = new MapVertex(a.X + ux * seg * t, a.Y + uy * seg * t);
                    var mark = new DrawingEntity
                    {
                        LayerId = resultLayerId,
                        Kind = DrawingEntityKind.Line,
                        Vertices =
                        [
                            new MapVertex(mid.X - px * half, mid.Y - py * half),
                            new MapVertex(mid.X + px * half, mid.Y + py * half)
                        ],
                        Text = src.Text ?? src.Kind.ToString(),
                        ObjectCode = "HASH",
                        Attributes = { ["analysis"] = "HashMarksAlong", ["s_m"] = nextAt.ToString("F3", Inv) }
                    };
                    entities.Add(mark);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "HashMarksAlong",
                        Name = $"{mark.Text}@{nextAt:F1}",
                        Value = nextAt.ToString("F3", Inv),
                        Unit = "m",
                        EntityId = mark.Id,
                        NumericValue = nextAt
                    });
                    nextAt += sp;
                }
                traveled += seg;
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Hash marks: brak linii na „{sourceName}”."
                : $"Hash marks: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMinSegmentCount(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int minSegments)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int minSeg = Math.Max(1, minSegments);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int segs = Math.Max(0, src.Vertices.Count - 1);
            if (segs < minSeg) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMinSegmentCount";
            clone.Attributes["segs"] = segs.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMinSegmentCount",
                Name = src.Text ?? src.Kind.ToString(),
                Value = segs.ToString(Inv),
                Unit = "seg",
                EntityId = clone.Id,
                NumericValue = segs
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter segs≥{minSeg}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult InvertThroughOrigin(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(-v.X, -v.Y)).ToList();
            clone.Attributes["analysis"] = "InvertThroughOrigin";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "InvertThroughOrigin",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "180",
                Unit = "°",
                EntityId = clone.Id,
                NumericValue = 180
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Invert @0: brak obiektów na „{sourceName}”."
                : $"Invert through origin: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FeatureIndexLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int idx = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            idx++;
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"#{idx}",
                ObjectCode = "IDX",
                Attributes =
                {
                    ["analysis"] = "FeatureIndexLabels",
                    ["i"] = idx.ToString(Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "FeatureIndexLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = idx.ToString(Inv),
                Unit = "#",
                EntityId = label.Id,
                NumericValue = idx
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Feature index labels: brak obiektów na „{sourceName}”."
                : $"Feature index labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AJ: 146–149 ───────────────────────────────────────────────────

    public static ToolboxResult StartEndSquareMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double halfSizeM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double hs = Math.Max(0.01, halfSizeM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 1))
        {
            foreach (var (v, tag) in new[] { (src.Vertices[0], "S"), (src.Vertices[^1], "E") })
            {
                var sq = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices =
                    [
                        new MapVertex(v.X - hs, v.Y - hs),
                        new MapVertex(v.X + hs, v.Y - hs),
                        new MapVertex(v.X + hs, v.Y + hs),
                        new MapVertex(v.X - hs, v.Y + hs)
                    ],
                    Text = src.Text ?? src.Kind.ToString(),
                    ObjectCode = "SE_SQ",
                    Attributes = { ["analysis"] = "StartEndSquareMarkers", ["end"] = tag }
                };
                entities.Add(sq);
                rows.Add(new AnalysisResultRow
                {
                    Category = "StartEndSquareMarkers",
                    Name = $"{sq.Text}:{tag}",
                    Value = hs.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = sq.Id,
                    NumericValue = hs
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Start/end squares: brak obiektów na „{sourceName}”."
                : $"Start/end squares: {entities.Count / 2} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByExactVertexCount(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int exactCount)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int n = Math.Max(0, exactCount);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (src.Vertices.Count != n) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByExactVertexCount";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByExactVertexCount",
                Name = src.Text ?? src.Kind.ToString(),
                Value = n.ToString(Inv),
                Unit = "vt",
                EntityId = clone.Id,
                NumericValue = n
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter verts={n}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult TranslateByFixedDelta(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double dx, double dy)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList();
            clone.Attributes["analysis"] = "TranslateByFixedDelta";
            clone.Attributes["dx"] = dx.ToString("F3", Inv);
            clone.Attributes["dy"] = dy.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "TranslateByFixedDelta",
                Name = src.Text ?? src.Kind.ToString(),
                Value = $"{dx:F2},{dy:F2}",
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = Math.Sqrt(dx * dx + dy * dy)
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Translate Δ: brak obiektów na „{sourceName}”."
                : $"Translate Δ=({dx:F2},{dy:F2}): {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult BoundingBoxPerimeterLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double peri = 2 * (Math.Abs(maxX - minX) + Math.Abs(maxY - minY));
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex((minX + maxX) * 0.5, (minY + maxY) * 0.5)],
                Text = $"P={peri:F1}",
                ObjectCode = "BBPERI",
                Attributes =
                {
                    ["analysis"] = "BoundingBoxPerimeterLabels",
                    ["peri_m"] = peri.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxPerimeterLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = peri.ToString("F3", Inv),
                Unit = "m",
                EntityId = label.Id,
                NumericValue = peri
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox perimeter labels: brak obiektów na „{sourceName}”."
                : $"BBox perimeter labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AK: 150–153 ───────────────────────────────────────────────────

    public static ToolboxResult SpokesFromFirstVertex(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            MapVertex origin = src.Vertices[0];
            for (int i = 1; i < src.Vertices.Count; i++)
            {
                var spoke = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [origin.Clone(), src.Vertices[i].Clone()],
                    Text = src.Text ?? src.Kind.ToString(),
                    ObjectCode = "SPOKE0",
                    Attributes = { ["analysis"] = "SpokesFromFirstVertex", ["vi"] = i.ToString(Inv) }
                };
                entities.Add(spoke);
                rows.Add(new AnalysisResultRow
                {
                    Category = "SpokesFromFirstVertex",
                    Name = $"{spoke.Text}@{i}",
                    Value = Dist(origin, src.Vertices[i]).ToString("F3", Inv),
                    Unit = "m",
                    EntityId = spoke.Id,
                    NumericValue = Dist(origin, src.Vertices[i])
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Spokes from first: brak obiektów na „{sourceName}”."
                : $"Spokes from first: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMaxSegmentCount(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int maxSegments)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int maxSeg = Math.Max(0, maxSegments);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int segs = Math.Max(0, src.Vertices.Count - 1);
            if (segs > maxSeg) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMaxSegmentCount";
            clone.Attributes["segs"] = segs.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMaxSegmentCount",
                Name = src.Text ?? src.Kind.ToString(),
                Value = segs.ToString(Inv),
                Unit = "seg",
                EntityId = clone.Id,
                NumericValue = segs
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter segs≤{maxSeg}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ScaleAboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double scale)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double k = Math.Abs(scale) < 1e-12 ? 1 : scale;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(cx + (v.X - cx) * k, cy + (v.Y - cy) * k)).ToList();
            clone.Attributes["analysis"] = "ScaleAboutOwnCentroid";
            clone.Attributes["k"] = k.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ScaleAboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = k.ToString("F4", Inv),
                Unit = "×",
                EntityId = clone.Id,
                NumericValue = k
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Scale @centroid: brak obiektów na „{sourceName}”."
                : $"Scale @centroid ×{k:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult BearingFromOriginLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            double deg = Math.Atan2(cx, cy) * 180.0 / Math.PI; // bearing from N: atan2(E,N)
            if (deg < 0) deg += 360;
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"{deg:F0}°",
                ObjectCode = "BRG0",
                Attributes =
                {
                    ["analysis"] = "BearingFromOriginLabels",
                    ["deg"] = deg.ToString("F2", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "BearingFromOriginLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = deg.ToString("F2", Inv),
                Unit = "°",
                EntityId = label.Id,
                NumericValue = deg
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Bearing from origin: brak obiektów na „{sourceName}”."
                : $"Bearing from origin: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AL: 154–157 ───────────────────────────────────────────────────

    public static ToolboxResult SpokesToLastVertex(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            MapVertex tip = src.Vertices[^1];
            for (int i = 0; i < src.Vertices.Count - 1; i++)
            {
                var spoke = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [src.Vertices[i].Clone(), tip.Clone()],
                    Text = src.Text ?? src.Kind.ToString(),
                    ObjectCode = "SPOKE_N",
                    Attributes = { ["analysis"] = "SpokesToLastVertex", ["vi"] = i.ToString(Inv) }
                };
                entities.Add(spoke);
                double d = Dist(src.Vertices[i], tip);
                rows.Add(new AnalysisResultRow
                {
                    Category = "SpokesToLastVertex",
                    Name = $"{spoke.Text}@{i}",
                    Value = d.ToString("F3", Inv),
                    Unit = "m",
                    EntityId = spoke.Id,
                    NumericValue = d
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Spokes to last: brak obiektów na „{sourceName}”."
                : $"Spokes to last: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByExactSegmentCount(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int exactSegments)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int want = Math.Max(0, exactSegments);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int segs = Math.Max(0, src.Vertices.Count - 1);
            if (segs != want) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByExactSegmentCount";
            clone.Attributes["segs"] = segs.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByExactSegmentCount",
                Name = src.Text ?? src.Kind.ToString(),
                Value = segs.ToString(Inv),
                Unit = "seg",
                EntityId = clone.Id,
                NumericValue = segs
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter segs={want}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ShearXAboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double shearK)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double k = shearK;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X + k * (v.Y - cy), v.Y)).ToList();
            clone.Attributes["analysis"] = "ShearXAboutOwnCentroid";
            clone.Attributes["k"] = k.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ShearXAboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = k.ToString("F4", Inv),
                Unit = "k",
                EntityId = clone.Id,
                NumericValue = k
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Shear X @centroid: brak obiektów na „{sourceName}”."
                : $"Shear X @centroid k={k:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult DistanceFromOriginLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            double d = Math.Sqrt(cx * cx + cy * cy);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"{d:F1} m",
                ObjectCode = "D0",
                Attributes =
                {
                    ["analysis"] = "DistanceFromOriginLabels",
                    ["d"] = d.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "DistanceFromOriginLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = d.ToString("F3", Inv),
                Unit = "m",
                EntityId = label.Id,
                NumericValue = d
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Distance from origin: brak obiektów na „{sourceName}”."
                : $"Distance from origin: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AM: 158–161 ───────────────────────────────────────────────────

    public static ToolboxResult FirstLastChordLines(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            MapVertex a = src.Vertices[0], b = src.Vertices[^1];
            double d = Dist(a, b);
            var chord = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [a.Clone(), b.Clone()],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "FLCHORD",
                Attributes = { ["analysis"] = "FirstLastChordLines", ["len"] = d.ToString("F3", Inv) }
            };
            entities.Add(chord);
            rows.Add(new AnalysisResultRow
            {
                Category = "FirstLastChordLines",
                Name = chord.Text,
                Value = d.ToString("F3", Inv),
                Unit = "m",
                EntityId = chord.Id,
                NumericValue = d
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"First–last chord: brak obiektów na „{sourceName}”."
                : $"First–last chord: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMaxExtentWidth(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double maxWidthM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double maxW = Math.Max(0, maxWidthM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double w = src.Vertices.Max(v => v.X) - src.Vertices.Min(v => v.X);
            if (w > maxW) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMaxExtentWidth";
            clone.Attributes["w"] = w.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMaxExtentWidth",
                Name = src.Text ?? src.Kind.ToString(),
                Value = w.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = w
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter width≤{maxW:F1}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult RotateAboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double degrees)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double rad = degrees * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v =>
            {
                double x = v.X - cx, y = v.Y - cy;
                return new MapVertex(cx + x * cos - y * sin, cy + x * sin + y * cos);
            }).ToList();
            clone.Attributes["analysis"] = "RotateAboutOwnCentroid";
            clone.Attributes["deg"] = degrees.ToString("F2", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "RotateAboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = degrees.ToString("F2", Inv),
                Unit = "°",
                EntityId = clone.Id,
                NumericValue = degrees
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Rotate @centroid: brak obiektów na „{sourceName}”."
                : $"Rotate @centroid {degrees:F1}°: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult VertexCountLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            int n = src.Vertices.Count;
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"V={n}",
                ObjectCode = "VTXN",
                Attributes =
                {
                    ["analysis"] = "VertexCountLabels",
                    ["n"] = n.ToString(Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "VertexCountLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = n.ToString(Inv),
                Unit = "vtx",
                EntityId = label.Id,
                NumericValue = n
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Vertex count labels: brak obiektów na „{sourceName}”."
                : $"Vertex count labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AN: 162–165 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxCornerMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            var corners = new (string Tag, MapVertex P)[]
            {
                ("SW", new MapVertex(minX, minY)),
                ("SE", new MapVertex(maxX, minY)),
                ("NE", new MapVertex(maxX, maxY)),
                ("NW", new MapVertex(minX, maxY))
            };
            foreach (var (tag, p) in corners)
            {
                var pt = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [p],
                    Text = $"{src.Text ?? src.Kind.ToString()}:{tag}",
                    ObjectCode = "BBCRN",
                    Attributes = { ["analysis"] = "BoundingBoxCornerMarkers", ["corner"] = tag }
                };
                entities.Add(pt);
                rows.Add(new AnalysisResultRow
                {
                    Category = "BoundingBoxCornerMarkers",
                    Name = pt.Text,
                    Value = tag,
                    Unit = "",
                    EntityId = pt.Id,
                    NumericValue = 0
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox corners: brak obiektów na „{sourceName}”."
                : $"BBox corners: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMaxExtentHeight(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double maxHeightM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double maxH = Math.Max(0, maxHeightM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double h = src.Vertices.Max(v => v.Y) - src.Vertices.Min(v => v.Y);
            if (h > maxH) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMaxExtentHeight";
            clone.Attributes["h"] = h.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMaxExtentHeight",
                Name = src.Text ?? src.Kind.ToString(),
                Value = h.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = h
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter height≤{maxH:F1}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult MirrorAboutOwnCentroidVertical(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(2 * cx - v.X, v.Y)).ToList();
            clone.Attributes["analysis"] = "MirrorAboutOwnCentroidVertical";
            clone.Attributes["cx"] = cx.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "MirrorAboutOwnCentroidVertical",
                Name = src.Text ?? src.Kind.ToString(),
                Value = cx.ToString("F3", Inv),
                Unit = "cx",
                EntityId = clone.Id,
                NumericValue = cx
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Mirror |centroid: brak obiektów na „{sourceName}”."
                : $"Mirror |centroid: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult MeanSegmentLengthLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            double sum = 0;
            int n = 0;
            for (int i = 0; i + 1 < src.Vertices.Count; i++)
            {
                sum += Dist(src.Vertices[i], src.Vertices[i + 1]);
                n++;
            }
            double mean = n == 0 ? 0 : sum / n;
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"L̄={mean:F2}",
                ObjectCode = "MEANSEG",
                Attributes =
                {
                    ["analysis"] = "MeanSegmentLengthLabels",
                    ["mean"] = mean.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "MeanSegmentLengthLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = mean.ToString("F3", Inv),
                Unit = "m",
                EntityId = label.Id,
                NumericValue = mean
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Mean segment labels: brak obiektów na „{sourceName}”."
                : $"Mean segment labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AO: 166–169 ───────────────────────────────────────────────────

    public static ToolboxResult CentroidCrosshairMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double halfLenM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double half = Math.Max(0.01, halfLenM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var hBar = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [new MapVertex(cx - half, cy), new MapVertex(cx + half, cy)],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "CROSS_H",
                Attributes = { ["analysis"] = "CentroidCrosshairMarkers", ["axis"] = "H" }
            };
            var vBar = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [new MapVertex(cx, cy - half), new MapVertex(cx, cy + half)],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "CROSS_V",
                Attributes = { ["analysis"] = "CentroidCrosshairMarkers", ["axis"] = "V" }
            };
            entities.Add(hBar);
            entities.Add(vBar);
            rows.Add(new AnalysisResultRow
            {
                Category = "CentroidCrosshairMarkers",
                Name = hBar.Text,
                Value = half.ToString("F3", Inv),
                Unit = "½m",
                EntityId = hBar.Id,
                NumericValue = half
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Centroid crosshair: brak obiektów na „{sourceName}”."
                : $"Centroid crosshair: {entities.Count / 2} × + z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMinExtentWidth(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double minWidthM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double minW = Math.Max(0, minWidthM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double w = src.Vertices.Max(v => v.X) - src.Vertices.Min(v => v.X);
            if (w < minW) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMinExtentWidth";
            clone.Attributes["w"] = w.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMinExtentWidth",
                Name = src.Text ?? src.Kind.ToString(),
                Value = w.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = w
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter width≥{minW:F1}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult MirrorAboutOwnCentroidHorizontal(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X, 2 * cy - v.Y)).ToList();
            clone.Attributes["analysis"] = "MirrorAboutOwnCentroidHorizontal";
            clone.Attributes["cy"] = cy.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "MirrorAboutOwnCentroidHorizontal",
                Name = src.Text ?? src.Kind.ToString(),
                Value = cy.ToString("F3", Inv),
                Unit = "cy",
                EntityId = clone.Id,
                NumericValue = cy
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Mirror —centroid: brak obiektów na „{sourceName}”."
                : $"Mirror —centroid: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult ExtentAreaLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double area = Math.Abs((maxX - minX) * (maxY - minY));
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex((minX + maxX) * 0.5, (minY + maxY) * 0.5)],
                Text = $"A□={area:F1}",
                ObjectCode = "EXT_A",
                Attributes =
                {
                    ["analysis"] = "ExtentAreaLabels",
                    ["area"] = area.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "ExtentAreaLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                EntityId = label.Id,
                NumericValue = area
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Extent area labels: brak obiektów na „{sourceName}”."
                : $"Extent area labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AP: 170–173 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxDiagonalCross(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double diag = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY));
            var d1 = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [new MapVertex(minX, minY), new MapVertex(maxX, maxY)],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "BBDIAG1",
                Attributes = { ["analysis"] = "BoundingBoxDiagonalCross", ["leg"] = "SW-NE" }
            };
            var d2 = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [new MapVertex(minX, maxY), new MapVertex(maxX, minY)],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "BBDIAG2",
                Attributes = { ["analysis"] = "BoundingBoxDiagonalCross", ["leg"] = "NW-SE" }
            };
            entities.Add(d1);
            entities.Add(d2);
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxDiagonalCross",
                Name = d1.Text,
                Value = diag.ToString("F3", Inv),
                Unit = "m",
                EntityId = d1.Id,
                NumericValue = diag
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox diagonal ×: brak obiektów na „{sourceName}”."
                : $"BBox diagonal ×: {entities.Count / 2} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMinExtentHeight(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double minHeightM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double minH = Math.Max(0, minHeightM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double h = src.Vertices.Max(v => v.Y) - src.Vertices.Min(v => v.Y);
            if (h < minH) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMinExtentHeight";
            clone.Attributes["h"] = h.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMinExtentHeight",
                Name = src.Text ?? src.Kind.ToString(),
                Value = h.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = h
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter height≥{minH:F1}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult InflateFromOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double inflateM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double d = inflateM;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v =>
            {
                double dx = v.X - cx, dy = v.Y - cy;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-12) return new MapVertex(v.X, v.Y);
                double s = (len + d) / len;
                return new MapVertex(cx + dx * s, cy + dy * s);
            }).ToList();
            clone.Attributes["analysis"] = "InflateFromOwnCentroid";
            clone.Attributes["d"] = d.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "InflateFromOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = d.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = d
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Inflate @centroid: brak obiektów na „{sourceName}”."
                : $"Inflate @centroid Δ={d:F2}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult ExtentPerimeterLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double peri = 2.0 * ((maxX - minX) + (maxY - minY));
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex((minX + maxX) * 0.5, (minY + maxY) * 0.5)],
                Text = $"P□={peri:F1}",
                ObjectCode = "EXT_P",
                Attributes =
                {
                    ["analysis"] = "ExtentPerimeterLabels",
                    ["peri"] = peri.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "ExtentPerimeterLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = peri.ToString("F3", Inv),
                Unit = "m",
                EntityId = label.Id,
                NumericValue = peri
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Extent perimeter labels: brak obiektów na „{sourceName}”."
                : $"Extent perimeter labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AQ: 174–177 ───────────────────────────────────────────────────

    public static ToolboxResult VertexIndexMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            for (int i = 0; i < src.Vertices.Count; i++)
            {
                var pt = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [src.Vertices[i].Clone()],
                    Text = i.ToString(Inv),
                    ObjectCode = "VTX_I",
                    Attributes = { ["analysis"] = "VertexIndexMarkers", ["i"] = i.ToString(Inv) }
                };
                entities.Add(pt);
                rows.Add(new AnalysisResultRow
                {
                    Category = "VertexIndexMarkers",
                    Name = $"{src.Text ?? src.Kind.ToString()}#{i}",
                    Value = i.ToString(Inv),
                    Unit = "idx",
                    EntityId = pt.Id,
                    NumericValue = i
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Vertex index markers: brak obiektów na „{sourceName}”."
                : $"Vertex index markers: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMaxSegmentLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double maxSegLenM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double maxL = Math.Max(0, maxSegLenM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            double maxSeg = 0;
            for (int i = 0; i + 1 < src.Vertices.Count; i++)
                maxSeg = Math.Max(maxSeg, Dist(src.Vertices[i], src.Vertices[i + 1]));
            if (maxSeg > maxL) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMaxSegmentLength";
            clone.Attributes["maxSeg"] = maxSeg.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMaxSegmentLength",
                Name = src.Text ?? src.Kind.ToString(),
                Value = maxSeg.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = maxSeg
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter maxSeg≤{maxL:F1}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult DeflateFromOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double deflateM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double d = Math.Abs(deflateM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v =>
            {
                double dx = v.X - cx, dy = v.Y - cy;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-12) return new MapVertex(v.X, v.Y);
                double newLen = Math.Max(0, len - d);
                double s = newLen / len;
                return new MapVertex(cx + dx * s, cy + dy * s);
            }).ToList();
            clone.Attributes["analysis"] = "DeflateFromOwnCentroid";
            clone.Attributes["d"] = d.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "DeflateFromOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = d.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = d
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Deflate @centroid: brak obiektów na „{sourceName}”."
                : $"Deflate @centroid Δ={d:F2}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult CentroidCoordinateLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"{cx:F1},{cy:F1}",
                ObjectCode = "CXY",
                Attributes =
                {
                    ["analysis"] = "CentroidCoordinateLabels",
                    ["x"] = cx.ToString("F3", Inv),
                    ["y"] = cy.ToString("F3", Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "CentroidCoordinateLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = $"{cx:F3},{cy:F3}",
                Unit = "xy",
                EntityId = label.Id,
                NumericValue = Math.Sqrt(cx * cx + cy * cy)
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Centroid XY labels: brak obiektów na „{sourceName}”."
                : $"Centroid XY labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AR: 178–181 ───────────────────────────────────────────────────

    public static ToolboxResult FirstVertexMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            var pt = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [src.Vertices[0].Clone()],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "VTX0",
                Attributes = { ["analysis"] = "FirstVertexMarkers" }
            };
            entities.Add(pt);
            rows.Add(new AnalysisResultRow
            {
                Category = "FirstVertexMarkers",
                Name = pt.Text,
                Value = "0",
                Unit = "idx",
                EntityId = pt.Id,
                NumericValue = 0
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"First vertex markers: brak obiektów na „{sourceName}”."
                : $"First vertex markers: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMinSegmentLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double minSegLenM)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double minL = Math.Max(0, minSegLenM);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count >= 2))
        {
            double minSeg = double.PositiveInfinity;
            for (int i = 0; i + 1 < src.Vertices.Count; i++)
                minSeg = Math.Min(minSeg, Dist(src.Vertices[i], src.Vertices[i + 1]));
            if (double.IsInfinity(minSeg) || minSeg < minL) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMinSegmentLength";
            clone.Attributes["minSeg"] = minSeg.ToString("F3", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMinSegmentLength",
                Name = src.Text ?? src.Kind.ToString(),
                Value = minSeg.ToString("F3", Inv),
                Unit = "m",
                EntityId = clone.Id,
                NumericValue = minSeg
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter minSeg≥{minL:F1}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult Rotate180AboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(2 * cx - v.X, 2 * cy - v.Y)).ToList();
            clone.Attributes["analysis"] = "Rotate180AboutOwnCentroid";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "Rotate180AboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "180",
                Unit = "°",
                EntityId = clone.Id,
                NumericValue = 180
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Rotate 180° @centroid: brak obiektów na „{sourceName}”."
                : $"Rotate 180° @centroid: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult ObjectCodeLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            string code = string.IsNullOrWhiteSpace(src.ObjectCode) ? "—" : src.ObjectCode;
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = code,
                ObjectCode = "CODE_LBL",
                Attributes =
                {
                    ["analysis"] = "ObjectCodeLabels",
                    ["code"] = code
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "ObjectCodeLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = code,
                Unit = "",
                EntityId = label.Id,
                NumericValue = 0
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Object code labels: brak obiektów na „{sourceName}”."
                : $"Object code labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AS: 182–185 ───────────────────────────────────────────────────

    public static ToolboxResult LastVertexMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            var pt = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [src.Vertices[^1].Clone()],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "VTX_N",
                Attributes = { ["analysis"] = "LastVertexMarkers" }
            };
            entities.Add(pt);
            rows.Add(new AnalysisResultRow
            {
                Category = "LastVertexMarkers",
                Name = pt.Text,
                Value = (src.Vertices.Count - 1).ToString(Inv),
                Unit = "idx",
                EntityId = pt.Id,
                NumericValue = src.Vertices.Count - 1
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Last vertex markers: brak obiektów na „{sourceName}”."
                : $"Last vertex markers: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByNonEmptyText(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            if (string.IsNullOrWhiteSpace(src.Text)) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByNonEmptyText";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByNonEmptyText",
                Name = src.Text,
                Value = src.Text.Length.ToString(Inv),
                Unit = "ch",
                EntityId = clone.Id,
                NumericValue = src.Text.Length
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter non-empty text: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ScaleYAboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double scaleY)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double ky = Math.Abs(scaleY) < 1e-12 ? 1 : scaleY;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X, cy + (v.Y - cy) * ky)).ToList();
            clone.Attributes["analysis"] = "ScaleYAboutOwnCentroid";
            clone.Attributes["ky"] = ky.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ScaleYAboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = ky.ToString("F4", Inv),
                Unit = "×Y",
                EntityId = clone.Id,
                NumericValue = ky
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Scale Y @centroid: brak obiektów na „{sourceName}”."
                : $"Scale Y @centroid ×{ky:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult TextLengthLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            int n = src.Text?.Length ?? 0;
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = $"T={n}",
                ObjectCode = "TXTLEN",
                Attributes =
                {
                    ["analysis"] = "TextLengthLabels",
                    ["n"] = n.ToString(Inv)
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "TextLengthLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = n.ToString(Inv),
                Unit = "ch",
                EntityId = label.Id,
                NumericValue = n
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Text length labels: brak obiektów na „{sourceName}”."
                : $"Text length labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AT: 186–189 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxEdgeMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            var edges = new (string Tag, MapVertex A, MapVertex B)[]
            {
                ("S", new MapVertex(minX, minY), new MapVertex(maxX, minY)),
                ("E", new MapVertex(maxX, minY), new MapVertex(maxX, maxY)),
                ("N", new MapVertex(maxX, maxY), new MapVertex(minX, maxY)),
                ("W", new MapVertex(minX, maxY), new MapVertex(minX, minY))
            };
            foreach (var (tag, a, b) in edges)
            {
                var edge = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices = [a, b],
                    Text = $"{src.Text ?? src.Kind.ToString()}:{tag}",
                    ObjectCode = "BBEDGE",
                    Attributes = { ["analysis"] = "BoundingBoxEdgeMarkers", ["edge"] = tag }
                };
                entities.Add(edge);
                rows.Add(new AnalysisResultRow
                {
                    Category = "BoundingBoxEdgeMarkers",
                    Name = edge.Text,
                    Value = tag,
                    Unit = "",
                    EntityId = edge.Id,
                    NumericValue = Dist(a, b)
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox edges: brak obiektów na „{sourceName}”."
                : $"BBox edges: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMaxTextLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int maxLen)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int max = Math.Max(0, maxLen);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int n = src.Text?.Length ?? 0;
            if (n > max) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMaxTextLength";
            clone.Attributes["n"] = n.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMaxTextLength",
                Name = src.Text ?? src.Kind.ToString(),
                Value = n.ToString(Inv),
                Unit = "ch",
                EntityId = clone.Id,
                NumericValue = n
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter |T|≤{max}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ScaleXAboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double scaleX)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double kx = Math.Abs(scaleX) < 1e-12 ? 1 : scaleX;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(cx + (v.X - cx) * kx, v.Y)).ToList();
            clone.Attributes["analysis"] = "ScaleXAboutOwnCentroid";
            clone.Attributes["kx"] = kx.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ScaleXAboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = kx.ToString("F4", Inv),
                Unit = "×X",
                EntityId = clone.Id,
                NumericValue = kx
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Scale X @centroid: brak obiektów na „{sourceName}”."
                : $"Scale X @centroid ×{kx:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult EntityKindLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            string kind = src.Kind.ToString();
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = kind,
                ObjectCode = "KIND_LBL",
                Attributes =
                {
                    ["analysis"] = "EntityKindLabels",
                    ["kind"] = kind
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "EntityKindLabels",
                Name = src.Text ?? kind,
                Value = kind,
                Unit = "",
                EntityId = label.Id,
                NumericValue = 0
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Entity kind labels: brak obiektów na „{sourceName}”."
                : $"Entity kind labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AU: 190–193 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxCenterMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double cx = (minX + maxX) * 0.5, cy = (minY + maxY) * 0.5;
            var pt = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "BBCENTER",
                Attributes =
                {
                    ["analysis"] = "BoundingBoxCenterMarkers",
                    ["cx"] = cx.ToString("F3", Inv),
                    ["cy"] = cy.ToString("F3", Inv)
                }
            };
            entities.Add(pt);
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxCenterMarkers",
                Name = pt.Text,
                Value = $"({cx:F3},{cy:F3})",
                Unit = "m",
                EntityId = pt.Id,
                NumericValue = cx
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox center: brak obiektów na „{sourceName}”."
                : $"BBox center: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByMinTextLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int minLen)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int min = Math.Max(0, minLen);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int n = src.Text?.Length ?? 0;
            if (n < min) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByMinTextLength";
            clone.Attributes["n"] = n.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByMinTextLength",
                Name = src.Text ?? src.Kind.ToString(),
                Value = n.ToString(Inv),
                Unit = "ch",
                EntityId = clone.Id,
                NumericValue = n
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter |T|≥{min}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult Rotate90CwAboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            // CW 90° about (cx,cy): (x,y) → (cx+(y-cy), cy-(x-cx))
            clone.Vertices = src.Vertices
                .Select(v => new MapVertex(cx + (v.Y - cy), cy - (v.X - cx)))
                .ToList();
            clone.Attributes["analysis"] = "Rotate90CwAboutOwnCentroid";
            clone.Attributes["deg"] = "90";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "Rotate90CwAboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "90",
                Unit = "°CW",
                EntityId = clone.Id,
                NumericValue = 90
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Rotate 90° CW @centroid: brak obiektów na „{sourceName}”."
                : $"Rotate 90° CW @centroid: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult BoundingBoxDiagonalLengthLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double diag = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY));
            double cx = (minX + maxX) * 0.5, cy = (minY + maxY) * 0.5;
            string txt = diag.ToString("F2", Inv);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = txt,
                ObjectCode = "BBDIAG_LBL",
                Attributes =
                {
                    ["analysis"] = "BoundingBoxDiagonalLengthLabels",
                    ["diag"] = txt
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxDiagonalLengthLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = txt,
                Unit = "m",
                EntityId = label.Id,
                NumericValue = diag
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox diagonal labels: brak obiektów na „{sourceName}”."
                : $"BBox diagonal labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AV: 194–197 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxMidEdgeMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            var mids = new (string Tag, MapVertex P)[]
            {
                ("S", new MapVertex((minX + maxX) * 0.5, minY)),
                ("E", new MapVertex(maxX, (minY + maxY) * 0.5)),
                ("N", new MapVertex((minX + maxX) * 0.5, maxY)),
                ("W", new MapVertex(minX, (minY + maxY) * 0.5))
            };
            foreach (var (tag, p) in mids)
            {
                var pt = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [p],
                    Text = $"{src.Text ?? src.Kind.ToString()}:{tag}",
                    ObjectCode = "BBMID",
                    Attributes = { ["analysis"] = "BoundingBoxMidEdgeMarkers", ["edge"] = tag }
                };
                entities.Add(pt);
                rows.Add(new AnalysisResultRow
                {
                    Category = "BoundingBoxMidEdgeMarkers",
                    Name = pt.Text,
                    Value = tag,
                    Unit = "",
                    EntityId = pt.Id,
                    NumericValue = p.X
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox mid-edges: brak obiektów na „{sourceName}”."
                : $"BBox mid-edges: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByExactTextLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId, int exactLen)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        int nExact = Math.Max(0, exactLen);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int n = src.Text?.Length ?? 0;
            if (n != nExact) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByExactTextLength";
            clone.Attributes["n"] = n.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByExactTextLength",
                Name = src.Text ?? src.Kind.ToString(),
                Value = n.ToString(Inv),
                Unit = "ch",
                EntityId = clone.Id,
                NumericValue = n
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter |T|={nExact}: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult Rotate90CcwAboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            // CCW 90° about (cx,cy): (x,y) → (cx-(y-cy), cy+(x-cx))
            clone.Vertices = src.Vertices
                .Select(v => new MapVertex(cx - (v.Y - cy), cy + (v.X - cx)))
                .ToList();
            clone.Attributes["analysis"] = "Rotate90CcwAboutOwnCentroid";
            clone.Attributes["deg"] = "-90";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "Rotate90CcwAboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = "90",
                Unit = "°CCW",
                EntityId = clone.Id,
                NumericValue = -90
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Rotate 90° CCW @centroid: brak obiektów na „{sourceName}”."
                : $"Rotate 90° CCW @centroid: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult EntityIdShortLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            string id = src.Id ?? "";
            string shortId = id.Length <= 8 ? id : id[..8];
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = shortId,
                ObjectCode = "ID_LBL",
                Attributes =
                {
                    ["analysis"] = "EntityIdShortLabels",
                    ["id"] = id
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "EntityIdShortLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = shortId,
                Unit = "",
                EntityId = label.Id,
                NumericValue = shortId.Length
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Entity id labels: brak obiektów na „{sourceName}”."
                : $"Entity id labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AW: 198–201 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxWidthHeightCross(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double cx = (minX + maxX) * 0.5, cy = (minY + maxY) * 0.5;
            var hLine = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [new MapVertex(minX, cy), new MapVertex(maxX, cy)],
                Text = $"{src.Text ?? src.Kind.ToString()}:W",
                ObjectCode = "BBWH",
                Attributes = { ["analysis"] = "BoundingBoxWidthHeightCross", ["axis"] = "W" }
            };
            var vLine = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = [new MapVertex(cx, minY), new MapVertex(cx, maxY)],
                Text = $"{src.Text ?? src.Kind.ToString()}:H",
                ObjectCode = "BBWH",
                Attributes = { ["analysis"] = "BoundingBoxWidthHeightCross", ["axis"] = "H" }
            };
            entities.Add(hLine);
            entities.Add(vLine);
            double w = maxX - minX, h = maxY - minY;
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxWidthHeightCross",
                Name = hLine.Text,
                Value = w.ToString("F3", Inv),
                Unit = "m",
                EntityId = hLine.Id,
                NumericValue = w
            });
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxWidthHeightCross",
                Name = vLine.Text,
                Value = h.ToString("F3", Inv),
                Unit = "m",
                EntityId = vLine.Id,
                NumericValue = h
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox W×H cross: brak obiektów na „{sourceName}”."
                : $"BBox W×H cross: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByOddTextLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int n = src.Text?.Length ?? 0;
            if ((n & 1) == 0) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByOddTextLength";
            clone.Attributes["n"] = n.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByOddTextLength",
                Name = src.Text ?? src.Kind.ToString(),
                Value = n.ToString(Inv),
                Unit = "ch",
                EntityId = clone.Id,
                NumericValue = n
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter |T| odd: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ShearYAboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double shearK)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double k = shearK;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X, v.Y + k * (v.X - cx))).ToList();
            clone.Attributes["analysis"] = "ShearYAboutOwnCentroid";
            clone.Attributes["k"] = k.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ShearYAboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = k.ToString("F4", Inv),
                Unit = "k",
                EntityId = clone.Id,
                NumericValue = k
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Shear Y @centroid: brak obiektów na „{sourceName}”."
                : $"Shear Y @centroid k={k:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult KindAndTextLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            string txt = string.IsNullOrEmpty(src.Text)
                ? src.Kind.ToString()
                : $"{src.Kind}:{src.Text}";
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = txt,
                ObjectCode = "KINDTXT_LBL",
                Attributes =
                {
                    ["analysis"] = "KindAndTextLabels",
                    ["kind"] = src.Kind.ToString()
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "KindAndTextLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = txt,
                Unit = "",
                EntityId = label.Id,
                NumericValue = 0
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Kind+text labels: brak obiektów na „{sourceName}”."
                : $"Kind+text labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AX: 202–205 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxMinCornerMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), minY = src.Vertices.Min(v => v.Y);
            var pt = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(minX, minY)],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "BBMIN",
                Attributes =
                {
                    ["analysis"] = "BoundingBoxMinCornerMarkers",
                    ["x"] = minX.ToString("F3", Inv),
                    ["y"] = minY.ToString("F3", Inv)
                }
            };
            entities.Add(pt);
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxMinCornerMarkers",
                Name = pt.Text,
                Value = $"({minX:F3},{minY:F3})",
                Unit = "m",
                EntityId = pt.Id,
                NumericValue = minX
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox min corner: brak obiektów na „{sourceName}”."
                : $"BBox min corner: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByEvenTextLength(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            int n = src.Text?.Length ?? 0;
            if ((n & 1) != 0) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByEvenTextLength";
            clone.Attributes["n"] = n.ToString(Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByEvenTextLength",
                Name = src.Text ?? src.Kind.ToString(),
                Value = n.ToString(Inv),
                Unit = "ch",
                EntityId = clone.Id,
                NumericValue = n
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter |T| even: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult TranslateByExtentFraction(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double fraction)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double f = fraction;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double w = src.Vertices.Max(v => v.X) - src.Vertices.Min(v => v.X);
            double h = src.Vertices.Max(v => v.Y) - src.Vertices.Min(v => v.Y);
            double dx = f * w, dy = f * h;
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList();
            clone.Attributes["analysis"] = "TranslateByExtentFraction";
            clone.Attributes["f"] = f.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "TranslateByExtentFraction",
                Name = src.Text ?? src.Kind.ToString(),
                Value = f.ToString("F4", Inv),
                Unit = "f",
                EntityId = clone.Id,
                NumericValue = f
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Translate by extent×f: brak obiektów na „{sourceName}”."
                : $"Translate by extent×{f:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult ObjectCodeOrKindLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            string txt = string.IsNullOrWhiteSpace(src.ObjectCode) ? src.Kind.ToString() : src.ObjectCode!;
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = txt,
                ObjectCode = "CODEKIND_LBL",
                Attributes =
                {
                    ["analysis"] = "ObjectCodeOrKindLabels",
                    ["label"] = txt
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "ObjectCodeOrKindLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = txt,
                Unit = "",
                EntityId = label.Id,
                NumericValue = 0
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Code/kind labels: brak obiektów na „{sourceName}”."
                : $"Code/kind labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AY: 206–209 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxMaxCornerMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double maxX = src.Vertices.Max(v => v.X), maxY = src.Vertices.Max(v => v.Y);
            var pt = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(maxX, maxY)],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "BBMAX",
                Attributes =
                {
                    ["analysis"] = "BoundingBoxMaxCornerMarkers",
                    ["x"] = maxX.ToString("F3", Inv),
                    ["y"] = maxY.ToString("F3", Inv)
                }
            };
            entities.Add(pt);
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxMaxCornerMarkers",
                Name = pt.Text,
                Value = $"({maxX:F3},{maxY:F3})",
                Unit = "m",
                EntityId = pt.Id,
                NumericValue = maxX
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox max corner: brak obiektów na „{sourceName}”."
                : $"BBox max corner: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByTextStartsWith(
        DrawingDocument document, string sourceLayerId, string resultLayerId, string prefix)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        string pfx = prefix ?? "";
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            string t = src.Text ?? "";
            if (!t.StartsWith(pfx, StringComparison.Ordinal)) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByTextStartsWith";
            clone.Attributes["prefix"] = pfx;
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByTextStartsWith",
                Name = t.Length == 0 ? src.Kind.ToString() : t,
                Value = pfx,
                Unit = "",
                EntityId = clone.Id,
                NumericValue = t.Length
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter T starts „{pfx}”: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ScaleXYAboutOwnCentroid(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double scaleX, double scaleY)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double kx = Math.Abs(scaleX) < 1e-12 ? 1 : scaleX;
        double ky = Math.Abs(scaleY) < 1e-12 ? 1 : scaleY;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices
                .Select(v => new MapVertex(cx + (v.X - cx) * kx, cy + (v.Y - cy) * ky))
                .ToList();
            clone.Attributes["analysis"] = "ScaleXYAboutOwnCentroid";
            clone.Attributes["kx"] = kx.ToString("F4", Inv);
            clone.Attributes["ky"] = ky.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ScaleXYAboutOwnCentroid",
                Name = src.Text ?? src.Kind.ToString(),
                Value = $"{kx:F3}×{ky:F3}",
                Unit = "×XY",
                EntityId = clone.Id,
                NumericValue = kx
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Scale XY @centroid: brak obiektów na „{sourceName}”."
                : $"Scale XY @centroid ×{kx:F3}/×{ky:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult AttributeKeyCountLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            int n = src.Attributes?.Count ?? 0;
            string txt = n.ToString(Inv);
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = txt,
                ObjectCode = "ATTRN_LBL",
                Attributes =
                {
                    ["analysis"] = "AttributeKeyCountLabels",
                    ["n"] = txt
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "AttributeKeyCountLabels",
                Name = src.Text ?? src.Kind.ToString(),
                Value = txt,
                Unit = "keys",
                EntityId = label.Id,
                NumericValue = n
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Attribute key count labels: brak obiektów na „{sourceName}”."
                : $"Attribute key count labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala AZ: 210–213 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxDiagonalMidMarkers(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            // Quarters along both diagonals (true midpoints coincide at center).
            var mids = new (string Tag, MapVertex P)[]
            {
                ("D1a", new MapVertex(minX + (maxX - minX) * 0.25, minY + (maxY - minY) * 0.25)),
                ("D1b", new MapVertex(minX + (maxX - minX) * 0.75, minY + (maxY - minY) * 0.75)),
                ("D2a", new MapVertex(minX + (maxX - minX) * 0.25, maxY - (maxY - minY) * 0.25)),
                ("D2b", new MapVertex(minX + (maxX - minX) * 0.75, maxY - (maxY - minY) * 0.75))
            };
            foreach (var (tag, p) in mids)
            {
                var pt = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [p],
                    Text = $"{src.Text ?? src.Kind.ToString()}:{tag}",
                    ObjectCode = "BBDIAGMID",
                    Attributes = { ["analysis"] = "BoundingBoxDiagonalMidMarkers", ["tag"] = tag }
                };
                entities.Add(pt);
                rows.Add(new AnalysisResultRow
                {
                    Category = "BoundingBoxDiagonalMidMarkers",
                    Name = pt.Text,
                    Value = tag,
                    Unit = "",
                    EntityId = pt.Id,
                    NumericValue = p.X
                });
            }
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox diagonal mids: brak obiektów na „{sourceName}”."
                : $"BBox diagonal mids: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByTextEndsWith(
        DrawingDocument document, string sourceLayerId, string resultLayerId, string suffix)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        string sfx = suffix ?? "";
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            string t = src.Text ?? "";
            if (!t.EndsWith(sfx, StringComparison.Ordinal)) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByTextEndsWith";
            clone.Attributes["suffix"] = sfx;
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByTextEndsWith",
                Name = t.Length == 0 ? src.Kind.ToString() : t,
                Value = sfx,
                Unit = "",
                EntityId = clone.Id,
                NumericValue = t.Length
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter T ends „{sfx}”: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ExpandFromMinCorner(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double scale)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double k = Math.Abs(scale) < 1e-12 ? 1 : scale;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double ox = src.Vertices.Min(v => v.X), oy = src.Vertices.Min(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(ox + (v.X - ox) * k, oy + (v.Y - oy) * k)).ToList();
            clone.Attributes["analysis"] = "ExpandFromMinCorner";
            clone.Attributes["k"] = k.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ExpandFromMinCorner",
                Name = src.Text ?? src.Kind.ToString(),
                Value = k.ToString("F4", Inv),
                Unit = "×",
                EntityId = clone.Id,
                NumericValue = k
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Expand from min corner: brak obiektów na „{sourceName}”."
                : $"Expand from min corner ×{k:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FirstCharLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            string t = src.Text ?? "";
            string ch = t.Length == 0 ? "?" : t[..1];
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = ch,
                ObjectCode = "FCHAR_LBL",
                Attributes =
                {
                    ["analysis"] = "FirstCharLabels",
                    ["ch"] = ch
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "FirstCharLabels",
                Name = t.Length == 0 ? src.Kind.ToString() : t,
                Value = ch,
                Unit = "",
                EntityId = label.Id,
                NumericValue = ch[0]
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"First-char labels: brak obiektów na „{sourceName}”."
                : $"First-char labels: {entities.Count} z „{sourceName}”.");
    }

    // ── Fala BA: 214–217 ───────────────────────────────────────────────────

    public static ToolboxResult BoundingBoxInsetRing(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double inset)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double d = Math.Max(0, inset);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double minX = src.Vertices.Min(v => v.X), maxX = src.Vertices.Max(v => v.X);
            double minY = src.Vertices.Min(v => v.Y), maxY = src.Vertices.Max(v => v.Y);
            double w = maxX - minX, h = maxY - minY;
            double dx = Math.Min(d, w * 0.45), dy = Math.Min(d, h * 0.45);
            var ring = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices =
                [
                    new MapVertex(minX + dx, minY + dy),
                    new MapVertex(maxX - dx, minY + dy),
                    new MapVertex(maxX - dx, maxY - dy),
                    new MapVertex(minX + dx, maxY - dy)
                ],
                Text = src.Text ?? src.Kind.ToString(),
                ObjectCode = "BBINSET",
                Attributes =
                {
                    ["analysis"] = "BoundingBoxInsetRing",
                    ["inset"] = d.ToString("F3", Inv)
                }
            };
            entities.Add(ring);
            rows.Add(new AnalysisResultRow
            {
                Category = "BoundingBoxInsetRing",
                Name = ring.Text,
                Value = d.ToString("F3", Inv),
                Unit = "m",
                EntityId = ring.Id,
                NumericValue = d
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"BBox inset ring: brak obiektów na „{sourceName}”."
                : $"BBox inset ring Δ={d:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult FilterByTextEquals(
        DrawingDocument document, string sourceLayerId, string resultLayerId, string exact)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        string want = exact ?? "";
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int dropped = 0;
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId))
        {
            string t = src.Text ?? "";
            if (!string.Equals(t, want, StringComparison.Ordinal)) { dropped++; continue; }
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Attributes["analysis"] = "FilterByTextEquals";
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "FilterByTextEquals",
                Name = t.Length == 0 ? src.Kind.ToString() : t,
                Value = want,
                Unit = "",
                EntityId = clone.Id,
                NumericValue = t.Length
            });
        }

        return new ToolboxResult(entities, rows,
            $"Filter T=„{want}”: keep={entities.Count}, drop={dropped} („{sourceName}”).");
    }

    public static ToolboxResult ContractToMaxCorner(
        DrawingDocument document, string sourceLayerId, string resultLayerId, double scale)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        double k = Math.Abs(scale) < 1e-12 ? 1 : scale;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double ox = src.Vertices.Max(v => v.X), oy = src.Vertices.Max(v => v.Y);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.LayerId = resultLayerId;
            clone.Vertices = src.Vertices.Select(v => new MapVertex(ox + (v.X - ox) * k, oy + (v.Y - oy) * k)).ToList();
            clone.Attributes["analysis"] = "ContractToMaxCorner";
            clone.Attributes["k"] = k.ToString("F4", Inv);
            entities.Add(clone);
            rows.Add(new AnalysisResultRow
            {
                Category = "ContractToMaxCorner",
                Name = src.Text ?? src.Kind.ToString(),
                Value = k.ToString("F4", Inv),
                Unit = "×",
                EntityId = clone.Id,
                NumericValue = k
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Contract to max corner: brak obiektów na „{sourceName}”."
                : $"Contract to max corner ×{k:F3}: {entities.Count} z „{sourceName}”.");
    }

    public static ToolboxResult LastCharLabels(
        DrawingDocument document, string sourceLayerId, string resultLayerId)
    {
        string sourceName = document.FindLayer(sourceLayerId)?.Name ?? sourceLayerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == sourceLayerId && e.Vertices.Count > 0))
        {
            double cx = src.Vertices.Average(v => v.X);
            double cy = src.Vertices.Average(v => v.Y);
            string t = src.Text ?? "";
            string ch = t.Length == 0 ? "?" : t[^1..];
            var label = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(cx, cy)],
                Text = ch,
                ObjectCode = "LCHAR_LBL",
                Attributes =
                {
                    ["analysis"] = "LastCharLabels",
                    ["ch"] = ch
                }
            };
            entities.Add(label);
            rows.Add(new AnalysisResultRow
            {
                Category = "LastCharLabels",
                Name = t.Length == 0 ? src.Kind.ToString() : t,
                Value = ch,
                Unit = "",
                EntityId = label.Id,
                NumericValue = ch[0]
            });
        }

        return new ToolboxResult(entities, rows,
            entities.Count == 0
                ? $"Last-char labels: brak obiektów na „{sourceName}”."
                : $"Last-char labels: {entities.Count} z „{sourceName}”.");
    }

    private static double Cross(MapVertex o, MapVertex a, MapVertex b) =>
        (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    private static List<MapVertex> DensifyVerticesByCount(
        IReadOnlyList<MapVertex> vertices, int nPerSeg, bool closed)
    {
        var pts = vertices.Select(v => v.Clone()).ToList();
        if (closed && pts.Count >= 3 && Dist(pts[0], pts[^1]) > 1e-9)
            pts.Add(pts[0].Clone());

        var result = new List<MapVertex>();
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            MapVertex a = pts[i], b = pts[i + 1];
            result.Add(a.Clone());
            for (int k = 1; k <= nPerSeg; k++)
            {
                double t = (double)k / (nPerSeg + 1);
                result.Add(new MapVertex(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y)));
            }
        }

        result.Add(pts[^1].Clone());
        if (closed && result.Count >= 2 && Dist(result[0], result[^1]) <= 1e-9)
            result.RemoveAt(result.Count - 1);
        return result;
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static void SplitLineFeature(
        Geometry geom, Geometry blades, string resultLayerId, string label,
        List<DrawingEntity> entities, List<AnalysisResultRow> rows)
    {
        List<MapVertex> pts = CollectLinePoints(geom);
        if (pts.Count < 2) return;

        using Geometry? inter = geom.Intersection(blades);
        var cuts = new List<double> { 0, PolyLen(pts) };
        if (inter is not null && !inter.IsEmpty())
        {
            foreach (MapVertex p in CollectVertices(inter))
            {
                double d = ProjectOnPolyline(pts, p);
                if (d > 1e-6 && d < PolyLen(pts) - 1e-6)
                    cuts.Add(d);
            }
        }

        cuts = cuts.Distinct().OrderBy(x => x).ToList();
        for (int i = 0; i < cuts.Count - 1; i++)
        {
            List<MapVertex> seg = ExtractSubpolyline(pts, cuts[i], cuts[i + 1]);
            if (seg.Count < 2) continue;
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polyline,
                Vertices = seg,
                Text = $"{label}:{i + 1}",
                ObjectCode = "SPLIT_LINE",
                Attributes = { ["analysis"] = "SplitWithLines", ["part"] = (i + 1).ToString(Inv) }
            };
            entities.Add(e);
            double len = DrawingGeometry.PolylineLength(seg);
            rows.Add(new AnalysisResultRow
            {
                Category = "SplitWithLines",
                Name = e.Text,
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = e.Id,
                NumericValue = len
            });
        }
    }

    private static void SplitPolygonFeature(
        Geometry geom, Geometry blades, string resultLayerId, string label,
        List<DrawingEntity> entities, List<AnalysisResultRow> rows)
    {
        // Cięcie półpłaszczyznami wzdłuż segmentów ostrza przecinających poligon.
        var parts = new List<Geometry> { geom.Clone() };
        foreach ((MapVertex a, MapVertex b) in EnumerateLineSegments(blades))
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9) continue;
            dx /= len; dy /= len;
            double nx = -dy, ny = dx;
            const double big = 1e6;
            var halfRing = new List<MapVertex>
            {
                new(a.X - dx * big, a.Y - dy * big),
                new(b.X + dx * big, b.Y + dy * big),
                new(b.X + dx * big + nx * big, b.Y + dy * big + ny * big),
                new(a.X - dx * big + nx * big, a.Y - dy * big + ny * big)
            };
            using Geometry half = AnalysisGeometry.PolygonFromRing(halfRing);

            var next = new List<Geometry>();
            foreach (Geometry part in parts)
            {
                using Geometry? left = part.Intersection(half);
                using Geometry? right = part.Difference(half);
                if (left is not null && !left.IsEmpty())
                    next.Add(left.Clone());
                if (right is not null && !right.IsEmpty())
                    next.Add(right.Clone());
                part.Dispose();
            }

            parts = next;
            if (parts.Count > 64) break;
        }

        int idx = 0;
        foreach (Geometry part in parts)
        {
            using (part)
            {
                foreach (DrawingEntity e in AnalysisGeometry.ToPolygonEntities(
                             part, resultLayerId, "SplitWithLines", $"{label}:{++idx}"))
                {
                    entities.Add(e);
                    double area = DrawingGeometry.PolygonArea(e.Vertices);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "SplitWithLines",
                        Name = e.Attributes.TryGetValue("source", out string? s) ? s : label,
                        Value = area.ToString("F3", Inv),
                        Unit = "m²",
                        EntityId = e.Id,
                        NumericValue = area
                    });
                }
            }
        }
    }

    private static IEnumerable<(MapVertex A, MapVertex B)> EnumerateLineSegments(Geometry geom)
    {
        wkbGeometryType t = Flatten(geom.GetGeometryType());
        if (t is wkbGeometryType.wkbLineString or wkbGeometryType.wkbLinearRing)
        {
            int n = geom.GetPointCount();
            for (int i = 0; i + 1 < n; i++)
                yield return (new MapVertex(geom.GetX(i), geom.GetY(i)), new MapVertex(geom.GetX(i + 1), geom.GetY(i + 1)));
        }
        else
        {
            for (int i = 0; i < geom.GetGeometryCount(); i++)
            {
                foreach (var seg in EnumerateLineSegments(geom.GetGeometryRef(i)))
                    yield return seg;
            }
        }
    }

    private static void AppendLineGeometries(
        Geometry geom, string layerId, string op, string label,
        List<DrawingEntity> entities, List<AnalysisResultRow> rows)
    {
        wkbGeometryType t = Flatten(geom.GetGeometryType());
        if (t == wkbGeometryType.wkbLineString)
        {
            List<MapVertex> pts = CollectLinePoints(geom);
            if (pts.Count < 2) return;
            var e = new DrawingEntity
            {
                LayerId = layerId,
                Kind = DrawingEntityKind.Polyline,
                Vertices = pts,
                Text = label,
                ObjectCode = "ANALIZA_" + op.ToUpperInvariant(),
                Attributes = { ["analysis"] = op, ["source"] = label }
            };
            entities.Add(e);
            double len = DrawingGeometry.PolylineLength(pts);
            rows.Add(new AnalysisResultRow
            {
                Category = op,
                Name = label,
                Value = len.ToString("F3", Inv),
                Unit = "m",
                EntityId = e.Id,
                NumericValue = len
            });
        }
        else if (t is wkbGeometryType.wkbMultiLineString or wkbGeometryType.wkbGeometryCollection)
        {
            for (int i = 0; i < geom.GetGeometryCount(); i++)
                AppendLineGeometries(geom.GetGeometryRef(i), layerId, op, $"{label}:{i + 1}", entities, rows);
        }
    }

    private static void AppendPointGeometries(
        Geometry geom, string layerId, string op, string label,
        List<DrawingEntity> entities, List<AnalysisResultRow> rows, HashSet<string>? seen)
    {
        wkbGeometryType t = Flatten(geom.GetGeometryType());
        if (t == wkbGeometryType.wkbPoint)
        {
            double x = geom.GetX(0), y = geom.GetY(0);
            string key = $"{x:F4}:{y:F4}";
            if (seen is not null && !seen.Add(key)) return;
            var e = new DrawingEntity
            {
                LayerId = layerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(x, y)],
                Text = label,
                ObjectCode = "ANALIZA_" + op.ToUpperInvariant(),
                Attributes = { ["analysis"] = op }
            };
            entities.Add(e);
            rows.Add(new AnalysisResultRow
            {
                Category = op,
                Name = label,
                Value = $"({x:F3},{y:F3})",
                Unit = "m",
                EntityId = e.Id,
                NumericValue = x
            });
        }
        else if (t is wkbGeometryType.wkbMultiPoint or wkbGeometryType.wkbGeometryCollection
                 or wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString)
        {
            // Intersection of lines can return MultiPoint or even short lines — extract points
            if (t is wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString)
            {
                foreach (MapVertex p in CollectVertices(geom))
                {
                    using var pt = new Geometry(wkbGeometryType.wkbPoint);
                    pt.AddPoint_2D(p.X, p.Y);
                    AppendPointGeometries(pt, layerId, op, label, entities, rows, seen);
                }
            }
            else
            {
                for (int i = 0; i < geom.GetGeometryCount(); i++)
                    AppendPointGeometries(geom.GetGeometryRef(i), layerId, op, label, entities, rows, seen);
            }
        }
    }

    private static List<Geometry> CollectLineGeoms(
        DrawingDocument document, string layerId, IReadOnlyList<SurveyPoint>? projectPoints)
    {
        var list = new List<Geometry>();
        foreach ((_, Geometry g) in AnalysisGeometry.EnumerateLayerFeatures(document, layerId, projectPoints))
        {
            wkbGeometryType t = Flatten(g.GetGeometryType());
            if (t is wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString)
                list.Add(g);
            else
                g.Dispose();
        }

        return list;
    }

    private static List<MapVertex> CollectVertices(Geometry geom)
    {
        var pts = new List<MapVertex>();
        wkbGeometryType t = Flatten(geom.GetGeometryType());
        if (t == wkbGeometryType.wkbPoint)
        {
            pts.Add(new MapVertex(geom.GetX(0), geom.GetY(0)));
        }
        else if (t is wkbGeometryType.wkbLineString or wkbGeometryType.wkbLinearRing)
        {
            pts.AddRange(CollectLinePoints(geom));
        }
        else if (t == wkbGeometryType.wkbPolygon)
        {
            if (geom.GetGeometryCount() > 0)
                pts.AddRange(CollectLinePoints(geom.GetGeometryRef(0)));
        }
        else
        {
            for (int i = 0; i < geom.GetGeometryCount(); i++)
                pts.AddRange(CollectVertices(geom.GetGeometryRef(i)));
        }

        return pts;
    }

    private static List<MapVertex> CollectLinePoints(Geometry line)
    {
        wkbGeometryType t = Flatten(line.GetGeometryType());
        if (t is wkbGeometryType.wkbMultiLineString or wkbGeometryType.wkbGeometryCollection)
        {
            var all = new List<MapVertex>();
            for (int i = 0; i < line.GetGeometryCount(); i++)
                all.AddRange(CollectLinePoints(line.GetGeometryRef(i)));
            return all;
        }

        int n = line.GetPointCount();
        var pts = new List<MapVertex>(n);
        for (int i = 0; i < n; i++)
            pts.Add(new MapVertex(line.GetX(i), line.GetY(i)));
        return pts;
    }

    private static double PolyLen(IReadOnlyList<MapVertex> pts) => DrawingGeometry.PolylineLength(pts);

    private static double ProjectOnPolyline(IReadOnlyList<MapVertex> pts, MapVertex p)
    {
        double best = 0, bestD = double.PositiveInfinity, acc = 0;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            MapVertex a = pts[i], b = pts[i + 1];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len2 = dx * dx + dy * dy;
            double t = len2 < 1e-18 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
            double qx = a.X + t * dx, qy = a.Y + t * dy;
            double d = (p.X - qx) * (p.X - qx) + (p.Y - qy) * (p.Y - qy);
            double along = acc + Math.Sqrt(len2) * t;
            if (d < bestD) { bestD = d; best = along; }
            acc += Math.Sqrt(len2);
        }

        return best;
    }

    private static List<MapVertex> ExtractSubpolyline(IReadOnlyList<MapVertex> pts, double from, double to)
    {
        var result = new List<MapVertex>();
        if (to <= from) return result;
        result.Add(PointAt(pts, from));
        double acc = 0;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            MapVertex a = pts[i], b = pts[i + 1];
            double seg = Dist(a, b);
            double next = acc + seg;
            if (next > from + 1e-9 && acc < to - 1e-9)
            {
                if (acc >= from - 1e-9 && next <= to + 1e-9)
                {
                    if (result.Count == 0 || Dist(result[^1], b) > 1e-9)
                        result.Add(b.Clone());
                }
                else if (acc < from && next > from && next < to)
                {
                    if (Dist(result[^1], b) > 1e-9)
                        result.Add(b.Clone());
                }
                else if (acc > from && acc < to && next > to)
                {
                    // end handled below
                }
            }

            acc = next;
        }

        MapVertex end = PointAt(pts, to);
        if (result.Count == 0 || Dist(result[^1], end) > 1e-9)
            result.Add(end);
        return result;
    }

    private static MapVertex PointAt(IReadOnlyList<MapVertex> pts, double dist)
    {
        if (pts.Count == 0) return new MapVertex(0, 0);
        if (dist <= 0) return pts[0].Clone();
        double acc = 0;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            MapVertex a = pts[i], b = pts[i + 1];
            double seg = Dist(a, b);
            if (acc + seg >= dist - 1e-12)
            {
                double t = seg < 1e-12 ? 0 : (dist - acc) / seg;
                return new MapVertex(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y));
            }

            acc += seg;
        }

        return pts[^1].Clone();
    }

    private static (MapVertex Center, double Radius) SmallestCircle(List<MapVertex> pts)
    {
        // Welzl-lite: shuffle + incremental (n small in CAD/GIS features)
        var rnd = new Random(7);
        var shuffled = pts.OrderBy(_ => rnd.Next()).ToList();
        MapVertex c = shuffled[0];
        double r = 0;
        for (int i = 1; i < shuffled.Count; i++)
        {
            if (Dist(c, shuffled[i]) <= r + 1e-9) continue;
            c = shuffled[i];
            r = 0;
            for (int j = 0; j < i; j++)
            {
                if (Dist(c, shuffled[j]) <= r + 1e-9) continue;
                c = Mid(shuffled[i], shuffled[j]);
                r = Dist(c, shuffled[i]);
                for (int k = 0; k < j; k++)
                {
                    if (Dist(c, shuffled[k]) <= r + 1e-9) continue;
                    var circ = Circumcircle(shuffled[i], shuffled[j], shuffled[k]);
                    c = circ.Center;
                    r = circ.Radius;
                }
            }
        }

        return (c, r);
    }

    private static (MapVertex Center, double Radius) Circumcircle(MapVertex a, MapVertex b, MapVertex c)
    {
        double d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        if (Math.Abs(d) < 1e-12)
        {
            MapVertex mid = Mid(a, b);
            return (mid, Dist(mid, a));
        }

        double a2 = a.X * a.X + a.Y * a.Y;
        double b2 = b.X * b.X + b.Y * b.Y;
        double c2 = c.X * c.X + c.Y * c.Y;
        double ux = (a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d;
        double uy = (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d;
        var center = new MapVertex(ux, uy);
        return (center, Dist(center, a));
    }

    private static MapVertex Mid(MapVertex a, MapVertex b) =>
        new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);

    private static double Dist(MapVertex a, MapVertex b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static wkbGeometryType Flatten(wkbGeometryType t) =>
        (wkbGeometryType)((int)t % 1000);

    private static AnalysisResultRow Row(string cat, string name, double v) => new()
    {
        Category = cat,
        Name = name,
        Value = v.ToString("F3", Inv),
        Unit = "",
        NumericValue = v
    };
}
