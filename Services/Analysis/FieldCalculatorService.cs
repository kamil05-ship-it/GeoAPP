using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>Field calculator lite — P, L, $x, $y (jak Field calculator QGIS MVP).</summary>
public static class FieldCalculatorService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct FieldCalcResult(
        IReadOnlyList<AnalysisResultRow> Rows,
        int UpdatedCount,
        string Summary);

    /// <summary>
    /// Wylicza i zapisuje atrybuty: area_m2, length_m, centroid_x, centroid_y
    /// dla obiektów warstwy (oraz działek).
    /// </summary>
    public static FieldCalcResult ComputeAndStore(DrawingDocument document, string layerId)
    {
        string layerName = document.FindLayer(layerId)?.Name ?? layerId;
        var rows = new List<AnalysisResultRow>();
        int n = 0;

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
        {
            if (TryCompute(e.Kind, e.Vertices, e.Radius, out double? area, out double? len, out double cx, out double cy))
            {
                if (area is double a) e.Attributes["area_m2"] = a.ToString("F3", Inv);
                if (len is double l) e.Attributes["length_m"] = l.ToString("F3", Inv);
                e.Attributes["centroid_x"] = cx.ToString("F3", Inv);
                e.Attributes["centroid_y"] = cy.ToString("F3", Inv);
                n++;
                rows.Add(Row(e.Text ?? e.Kind.ToString(), e.Id, null, area, len, cx, cy));
            }
        }

        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId))
        {
            if (TryCompute(DrawingEntityKind.Polygon, p.Vertices, null, out double? area, out double? len, out double cx, out double cy))
            {
                // parcels have no Attributes dict — report only
                n++;
                rows.Add(Row(p.Number, null, p.Id, area, len, cx, cy));
            }
        }

        string summary = n == 0
            ? $"Field calc: brak obiektów na „{layerName}”."
            : $"Field calc: zaktualizowano {n} obiekt(ów) na „{layerName}” (P/L/$x/$y).";
        return new FieldCalcResult(rows, n, summary);
    }

    private static bool TryCompute(
        DrawingEntityKind kind,
        IReadOnlyList<MapVertex> verts,
        double? radius,
        out double? area,
        out double? length,
        out double cx,
        out double cy)
    {
        area = null;
        length = null;
        cx = 0;
        cy = 0;
        if (verts.Count == 0 && kind != DrawingEntityKind.Circle) return false;

        if ((kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) && verts.Count >= 3)
        {
            area = DrawingGeometry.PolygonArea(verts);
            length = DrawingGeometry.PolygonPerimeter(verts);
            Centroid(verts, out cx, out cy);
            return true;
        }

        if ((kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension) && verts.Count >= 2)
        {
            length = DrawingGeometry.PolylineLength(verts);
            Centroid(verts, out cx, out cy);
            return true;
        }

        if (kind == DrawingEntityKind.Point && verts.Count >= 1)
        {
            cx = verts[0].X;
            cy = verts[0].Y;
            return true;
        }

        if (kind == DrawingEntityKind.Circle && verts.Count >= 1 && radius is double r && r > 0)
        {
            cx = verts[0].X;
            cy = verts[0].Y;
            area = Math.PI * r * r;
            length = 2 * Math.PI * r;
            return true;
        }

        return false;
    }

    private static void Centroid(IReadOnlyList<MapVertex> verts, out double cx, out double cy)
    {
        cx = verts.Average(v => v.X);
        cy = verts.Average(v => v.Y);
    }

    private static AnalysisResultRow Row(
        string name, string? entityId, string? parcelId,
        double? area, double? len, double cx, double cy) =>
        new()
        {
            Category = "Field calc",
            Name = name,
            Value = area is double a
                ? a.ToString("F3", Inv)
                : len is double l ? l.ToString("F3", Inv) : $"{cx:F3},{cy:F3}",
            Unit = area is not null ? "m²" : len is not null ? "m" : "",
            Details = $"$x={cx.ToString("F3", Inv)}; $y={cy.ToString("F3", Inv)}" +
                      (len is double ll ? $"; L={ll.ToString("F3", Inv)}" : "") +
                      (area is double aa ? $"; P={aa.ToString("F3", Inv)}" : ""),
            EntityId = entityId,
            ParcelId = parcelId,
            NumericValue = area ?? len ?? cx
        };
}
