using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Pomiary, raport działek i zapytania przestrzenne MVP (jak Measure / Select by location w QGIS).
/// </summary>
public static class SpatialAnalysisEngine
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static IReadOnlyList<AnalysisResultRow> MeasureLineLengths(DrawingDocument document)
    {
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity entity in document.Entities)
        {
            if (entity.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension))
                continue;
            if (entity.Vertices.Count < 2) continue;
            double len = DrawingGeometry.PolylineLength(entity.Vertices);
            string layer = LayerName(document, entity.LayerId);
            rows.Add(new AnalysisResultRow
            {
                Category = "Długość",
                Name = EntityLabel(entity, layer),
                Value = len.ToString("F3", Inv),
                Unit = "m",
                Details = $"{entity.Kind}; warstwa: {layer}",
                EntityId = entity.Id,
                NumericValue = len
            });
        }

        return rows;
    }

    public static IReadOnlyList<AnalysisResultRow> MeasurePolygonAreas(DrawingDocument document)
    {
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity entity in document.Entities)
        {
            if (entity.Kind is not (DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle))
                continue;
            if (entity.Vertices.Count < 3) continue;
            double area = DrawingGeometry.PolygonArea(entity.Vertices);
            double peri = DrawingGeometry.PolygonPerimeter(entity.Vertices);
            string layer = LayerName(document, entity.LayerId);
            rows.Add(new AnalysisResultRow
            {
                Category = "Powierzchnia",
                Name = EntityLabel(entity, layer),
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                Details = $"Obwód={peri:F3} m; warstwa: {layer}",
                EntityId = entity.Id,
                NumericValue = area
            });
            rows.Add(new AnalysisResultRow
            {
                Category = "Obwód",
                Name = EntityLabel(entity, layer),
                Value = peri.ToString("F3", Inv),
                Unit = "m",
                Details = $"P={area:F3} m²; warstwa: {layer}",
                EntityId = entity.Id,
                NumericValue = peri
            });
        }

        return rows;
    }

    public static IReadOnlyList<AnalysisResultRow> MeasureEntity(DrawingEntity entity, DrawingDocument document)
    {
        string layer = LayerName(document, entity.LayerId);
        return entity.Kind switch
        {
            DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension
                when entity.Vertices.Count >= 2 =>
            [
                new AnalysisResultRow
                {
                    Category = "Długość",
                    Name = EntityLabel(entity, layer),
                    Value = DrawingGeometry.PolylineLength(entity.Vertices).ToString("F3", Inv),
                    Unit = "m",
                    Details = $"{entity.Kind}; warstwa: {layer}",
                    EntityId = entity.Id,
                    NumericValue = DrawingGeometry.PolylineLength(entity.Vertices)
                }
            ],
            DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle when entity.Vertices.Count >= 3 =>
            [
                new AnalysisResultRow
                {
                    Category = "Powierzchnia",
                    Name = EntityLabel(entity, layer),
                    Value = DrawingGeometry.PolygonArea(entity.Vertices).ToString("F3", Inv),
                    Unit = "m²",
                    Details = $"Obwód={DrawingGeometry.PolygonPerimeter(entity.Vertices):F3} m",
                    EntityId = entity.Id,
                    NumericValue = DrawingGeometry.PolygonArea(entity.Vertices)
                },
                new AnalysisResultRow
                {
                    Category = "Obwód",
                    Name = EntityLabel(entity, layer),
                    Value = DrawingGeometry.PolygonPerimeter(entity.Vertices).ToString("F3", Inv),
                    Unit = "m",
                    Details = $"P={DrawingGeometry.PolygonArea(entity.Vertices):F3} m²",
                    EntityId = entity.Id,
                    NumericValue = DrawingGeometry.PolygonPerimeter(entity.Vertices)
                }
            ],
            DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double r =>
            [
                new AnalysisResultRow
                {
                    Category = "Powierzchnia",
                    Name = EntityLabel(entity, layer),
                    Value = (Math.PI * r * r).ToString("F3", Inv),
                    Unit = "m²",
                    Details = $"R={r:F3} m; Obwód={2 * Math.PI * r:F3} m",
                    EntityId = entity.Id,
                    NumericValue = Math.PI * r * r
                }
            ],
            _ => []
        };
    }

    public static IReadOnlyList<AnalysisResultRow> ParcelReport(DrawingDocument document)
    {
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingParcel parcel in document.Parcels.OrderBy(p => p.Number, StringComparer.OrdinalIgnoreCase))
        {
            if (parcel.Vertices.Count < 3) continue;
            double area = DrawingGeometry.PolygonArea(parcel.Vertices);
            double peri = DrawingGeometry.PolygonPerimeter(parcel.Vertices);
            string layer = LayerName(document, parcel.LayerId);
            rows.Add(new AnalysisResultRow
            {
                Category = "Działka",
                Name = string.IsNullOrWhiteSpace(parcel.Number) ? "(bez nr)" : parcel.Number,
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                Details = $"Obwód={peri:F3} m; {area / 10000.0:F4} ha; warstwa: {layer}; n={parcel.Vertices.Count}",
                ParcelId = parcel.Id,
                NumericValue = area
            });
        }

        return rows;
    }

    public static AnalysisResultRow? MeasureParcel(DrawingParcel parcel, DrawingDocument document)
    {
        if (parcel.Vertices.Count < 3) return null;
        double area = DrawingGeometry.PolygonArea(parcel.Vertices);
        double peri = DrawingGeometry.PolygonPerimeter(parcel.Vertices);
        return new AnalysisResultRow
        {
            Category = "Działka",
            Name = string.IsNullOrWhiteSpace(parcel.Number) ? "(bez nr)" : parcel.Number,
            Value = area.ToString("F3", Inv),
            Unit = "m²",
            Details = $"Obwód={peri:F3} m; {area / 10000.0:F4} ha",
            ParcelId = parcel.Id,
            NumericValue = area
        };
    }

    public static IReadOnlyList<AnalysisResultRow> NearestProjectPoint(
        MapVertex query,
        IEnumerable<SurveyPoint> points,
        Func<SurveyPoint, bool> tryParse)
    {
        AnalysisResultRow? best = null;
        double bestDist = double.PositiveInfinity;
        foreach (SurveyPoint sp in points)
        {
            if (!TryParsePoint(sp, out MapVertex pt)) continue;
            double d = DrawingGeometry.Distance(query, pt);
            if (d >= bestDist) continue;
            bestDist = d;
            best = new AnalysisResultRow
            {
                Category = "Najbliższy punkt",
                Name = sp.Number,
                Value = d.ToString("F3", Inv),
                Unit = "m",
                Details = $"X={pt.X:F3}; Y={pt.Y:F3}; kod={sp.Code}",
                PointNumber = sp.Number,
                NumericValue = d
            };
        }

        _ = tryParse;
        return best is null ? [] : [best];
    }

    public static IReadOnlyList<AnalysisResultRow> SelectPointsInPolygon(
        IReadOnlyList<MapVertex> polygon,
        IEnumerable<SurveyPoint> points,
        string polygonLabel)
    {
        var rows = new List<AnalysisResultRow>();
        foreach (SurveyPoint sp in points)
        {
            if (!TryParsePoint(sp, out MapVertex pt)) continue;
            if (!DrawingGeometry.PointInPolygon(pt, polygon)) continue;
            rows.Add(new AnalysisResultRow
            {
                Category = "W poligonie",
                Name = sp.Number,
                Value = "tak",
                Unit = "",
                Details = $"X={pt.X:F3}; Y={pt.Y:F3}; względem: {polygonLabel}",
                PointNumber = sp.Number
            });
        }

        return rows;
    }

    public static IReadOnlyList<AnalysisResultRow> SelectEntitiesInPolygon(
        IReadOnlyList<MapVertex> polygon,
        DrawingDocument document,
        string polygonLabel)
    {
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingEntity entity in document.Entities)
        {
            if (entity.Vertices.Count == 0) continue;
            // Punkt odniesienia: centroid / pierwszy wierzchołek
            MapVertex probe = CentroidOrFirst(entity.Vertices);
            if (!DrawingGeometry.PointInPolygon(probe, polygon)) continue;
            string layer = LayerName(document, entity.LayerId);
            rows.Add(new AnalysisResultRow
            {
                Category = "W poligonie",
                Name = EntityLabel(entity, layer),
                Value = entity.Kind.ToString(),
                Unit = "",
                Details = $"względem: {polygonLabel}; warstwa: {layer}",
                EntityId = entity.Id
            });
        }

        return rows;
    }

    public static IReadOnlyList<AnalysisResultRow> SelectWithinDistance(
        MapVertex origin,
        double distanceMeters,
        IEnumerable<SurveyPoint> points,
        DrawingDocument document,
        string originLabel)
    {
        var rows = new List<AnalysisResultRow>();
        foreach (SurveyPoint sp in points)
        {
            if (!TryParsePoint(sp, out MapVertex pt)) continue;
            double d = DrawingGeometry.Distance(origin, pt);
            if (d > distanceMeters) continue;
            rows.Add(new AnalysisResultRow
            {
                Category = "W zasięgu",
                Name = sp.Number,
                Value = d.ToString("F3", Inv),
                Unit = "m",
                Details = $"≤ {distanceMeters:F3} m od {originLabel}",
                PointNumber = sp.Number,
                NumericValue = d
            });
        }

        foreach (DrawingEntity entity in document.Entities)
        {
            double d = DrawingGeometry.DistancePointToEntity(origin, entity);
            if (d > distanceMeters) continue;
            string layer = LayerName(document, entity.LayerId);
            rows.Add(new AnalysisResultRow
            {
                Category = "W zasięgu",
                Name = EntityLabel(entity, layer),
                Value = d.ToString("F3", Inv),
                Unit = "m",
                Details = $"≤ {distanceMeters:F3} m od {originLabel}; {entity.Kind}",
                EntityId = entity.Id,
                NumericValue = d
            });
        }

        return rows.OrderBy(r => r.NumericValue ?? double.MaxValue).ToList();
    }

    public static DrawingEntity? HitEntity(DrawingDocument document, MapVertex world, double toleranceMeters)
    {
        DrawingEntity? best = null;
        double bestDist = toleranceMeters;
        foreach (DrawingEntity entity in document.Entities)
        {
            double d = DrawingGeometry.DistancePointToEntity(world, entity);
            if (d > bestDist) continue;
            bestDist = d;
            best = entity;
        }

        return best;
    }

    public static DrawingParcel? HitParcel(DrawingDocument document, MapVertex world, double toleranceMeters)
    {
        DrawingParcel? bestInside = null;
        DrawingParcel? bestEdge = null;
        double bestEdgeDist = toleranceMeters;
        foreach (DrawingParcel parcel in document.Parcels)
        {
            if (parcel.Vertices.Count < 3) continue;
            if (DrawingGeometry.PointInPolygon(world, parcel.Vertices))
            {
                bestInside = parcel;
                break;
            }

            double d = DrawingGeometry.DistanceToPolyline(world, parcel.Vertices, closed: true);
            if (d > bestEdgeDist) continue;
            bestEdgeDist = d;
            bestEdge = parcel;
        }

        return bestInside ?? bestEdge;
    }

    public static bool TryParsePoint(SurveyPoint sp, out MapVertex v)
    {
        v = new MapVertex();
        if (!double.TryParse(sp.X.Replace(',', '.'), NumberStyles.Float, Inv, out double x)) return false;
        if (!double.TryParse(sp.Y.Replace(',', '.'), NumberStyles.Float, Inv, out double y)) return false;
        if (!double.IsFinite(x) || !double.IsFinite(y)) return false;
        v = new MapVertex(x, y);
        return true;
    }

    private static string LayerName(DrawingDocument document, string layerId) =>
        document.Layers.FirstOrDefault(l => l.Id == layerId)?.Name ?? "(warstwa?)";

    private static string EntityLabel(DrawingEntity entity, string layer)
    {
        if (!string.IsNullOrWhiteSpace(entity.ObjectCode))
            return $"{entity.ObjectCode} [{layer}]";
        if (!string.IsNullOrWhiteSpace(entity.Text))
            return $"{entity.Text} [{layer}]";
        if (!string.IsNullOrWhiteSpace(entity.LinkedPointNumber))
            return $"#{entity.LinkedPointNumber} [{layer}]";
        return $"{entity.Kind} [{layer}]";
    }

    private static MapVertex CentroidOrFirst(IReadOnlyList<MapVertex> verts)
    {
        if (verts.Count == 0) return new MapVertex();
        double sx = 0, sy = 0;
        foreach (MapVertex v in verts)
        {
            sx += v.X;
            sy += v.Y;
        }

        return new MapVertex(sx / verts.Count, sy / verts.Count);
    }
}
