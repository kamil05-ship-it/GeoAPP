using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>Statystyki warstwy wektorowej (jak Basic statistics / Vector analysis w QGIS).</summary>
public static class LayerStatisticsService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static IReadOnlyList<AnalysisResultRow> ComputeLayerStats(
        DrawingDocument document,
        string layerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        DrawingLayer? layer = document.FindLayer(layerId);
        string layerName = layer?.Name ?? layerId;
        var rows = new List<AnalysisResultRow>();

        var lengths = new List<double>();
        var areas = new List<double>();
        int points = 0, lines = 0, polys = 0, parcels = 0;
        var verts = new List<MapVertex>();

        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                points++;
                verts.Add(v);
            }
        }
        else
        {
            foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
            {
                verts.AddRange(e.Vertices);
                switch (e.Kind)
                {
                    case DrawingEntityKind.Point:
                        points++;
                        break;
                    case DrawingEntityKind.Line:
                    case DrawingEntityKind.Polyline:
                    case DrawingEntityKind.Dimension:
                    case DrawingEntityKind.Arc:
                        lines++;
                        if (e.Vertices.Count >= 2)
                            lengths.Add(DrawingGeometry.PolylineLength(e.Vertices));
                        break;
                    case DrawingEntityKind.Polygon:
                    case DrawingEntityKind.Rectangle:
                    case DrawingEntityKind.Circle:
                        polys++;
                        if (e.Kind == DrawingEntityKind.Circle && e.Radius is double r && e.Vertices.Count >= 1)
                        {
                            areas.Add(Math.PI * r * r);
                            lengths.Add(2 * Math.PI * r);
                        }
                        else if (e.Vertices.Count >= 3)
                        {
                            areas.Add(DrawingGeometry.PolygonArea(e.Vertices));
                            lengths.Add(DrawingGeometry.PolygonPerimeter(e.Vertices));
                        }
                        break;
                }
            }

            foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId))
            {
                parcels++;
                polys++;
                verts.AddRange(p.Vertices);
                if (p.Vertices.Count >= 3)
                {
                    areas.Add(DrawingGeometry.PolygonArea(p.Vertices));
                    lengths.Add(DrawingGeometry.PolygonPerimeter(p.Vertices));
                }
            }
        }

        void Add(string name, string value, string unit, string details, double? num = null) =>
            rows.Add(new AnalysisResultRow
            {
                Category = "Statystyki",
                Name = $"{layerName}: {name}",
                Value = value,
                Unit = unit,
                Details = details,
                NumericValue = num
            });

        Add("Obiekty łącznie", (points + lines + polys).ToString(Inv), "", $"punkty={points}, linie={lines}, poligony={polys}, działki={parcels}");
        Add("Punkty", points.ToString(Inv), "", layerName, points);
        Add("Linie", lines.ToString(Inv), "", layerName, lines);
        Add("Poligony", polys.ToString(Inv), "", layerName, polys);

        if (lengths.Count > 0)
        {
            Add("Suma długości/obwodów", lengths.Sum().ToString("F3", Inv), "m", $"n={lengths.Count}", lengths.Sum());
            Add("Śr. długość", lengths.Average().ToString("F3", Inv), "m", $"min={lengths.Min():F3}; max={lengths.Max():F3}", lengths.Average());
        }

        if (areas.Count > 0)
        {
            Add("Suma powierzchni", areas.Sum().ToString("F3", Inv), "m²", $"n={areas.Count}; ha={areas.Sum() / 10000.0:F4}", areas.Sum());
            Add("Śr. powierzchnia", areas.Average().ToString("F3", Inv), "m²", $"min={areas.Min():F3}; max={areas.Max():F3}", areas.Average());
        }

        if (DrawingGeometry.TryGetExtent(verts, out double minX, out double minY, out double maxX, out double maxY))
        {
            Add("Zasięg X", $"{minX:F3} … {maxX:F3}", "m", $"ΔX={maxX - minX:F3}");
            Add("Zasięg Y", $"{minY:F3} … {maxY:F3}", "m", $"ΔY={maxY - minY:F3}");
            Add("BBox powierzchnia", ((maxX - minX) * (maxY - minY)).ToString("F3", Inv), "m²", "prostokąt opisujący", (maxX - minX) * (maxY - minY));
        }

        if (projectPoints is not null && layer?.IsProjectPointsLayer == true)
        {
            var heights = new List<double>();
            foreach (SurveyPoint sp in projectPoints)
            {
                if (double.TryParse(sp.H.Replace(',', '.'), NumberStyles.Float, Inv, out double h) && double.IsFinite(h))
                    heights.Add(h);
            }

            if (heights.Count > 0)
            {
                Add("H min", heights.Min().ToString("F3", Inv), "m", $"n={heights.Count}", heights.Min());
                Add("H max", heights.Max().ToString("F3", Inv), "m", $"n={heights.Count}", heights.Max());
                Add("H średnia", heights.Average().ToString("F3", Inv), "m", $"ΔH={heights.Max() - heights.Min():F3}", heights.Average());
            }
        }

        return rows;
    }

    public static IReadOnlyList<AnalysisResultRow> ComputeAllLayers(
        DrawingDocument document,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        var rows = new List<AnalysisResultRow>();
        foreach (DrawingLayer layer in document.Layers.OrderBy(l => l.DrawOrder))
            rows.AddRange(ComputeLayerStats(document, layer.Id, projectPoints));
        return rows;
    }
}
