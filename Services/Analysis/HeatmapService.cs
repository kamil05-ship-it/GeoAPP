using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>Heatmap KDE lite (wzór QGIS Heatmap) — gęstość punktów → HeightGrid.</summary>
public static class HeatmapService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct HeatmapResult(
        HeightGrid Grid,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static HeatmapResult BuildFromProjectPoints(
        IReadOnlyList<SurveyPoint> points,
        double radiusMeters,
        double? cellSizeMeters = null,
        int maxDim = 200)
    {
        if (!(radiusMeters > 0) || !double.IsFinite(radiusMeters))
            throw new ArgumentOutOfRangeException(nameof(radiusMeters), "Promień KDE musi być > 0.");

        var pts = new List<MapVertex>();
        foreach (SurveyPoint sp in points)
        {
            if (SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v))
                pts.Add(v);
        }

        if (pts.Count == 0)
            throw new InvalidOperationException("Heatmap wymaga punktów projektu.");

        return Build(pts, radiusMeters, cellSizeMeters, maxDim, $"punkty projektu n={pts.Count}");
    }

    public static HeatmapResult BuildFromLayerPoints(
        DrawingDocument document,
        string layerId,
        double radiusMeters,
        IReadOnlyList<SurveyPoint>? projectPoints = null,
        double? cellSizeMeters = null,
        int maxDim = 200)
    {
        if (!(radiusMeters > 0) || !double.IsFinite(radiusMeters))
            throw new ArgumentOutOfRangeException(nameof(radiusMeters), "Promień KDE musi być > 0.");

        var pts = new List<MapVertex>();
        DrawingLayer? layer = document.FindLayer(layerId);
        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v))
                    pts.Add(v);
            }
        }
        else
        {
            foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId && e.Vertices.Count > 0))
            {
                if (e.Kind == DrawingEntityKind.Point || e.Vertices.Count == 1)
                    pts.Add(e.Vertices[0]);
                else
                {
                    double sx = e.Vertices.Average(v => v.X);
                    double sy = e.Vertices.Average(v => v.Y);
                    pts.Add(new MapVertex(sx, sy));
                }
            }
        }

        if (pts.Count == 0)
            throw new InvalidOperationException("Heatmap: brak punktów na warstwie.");

        string name = layer?.Name ?? layerId;
        return Build(pts, radiusMeters, cellSizeMeters, maxDim, $"warstwa „{name}” n={pts.Count}");
    }

    private static HeatmapResult Build(
        IReadOnlyList<MapVertex> pts,
        double radius,
        double? cellSizeMeters,
        int maxDim,
        string source)
    {
        double minX = pts.Min(p => p.X) - radius;
        double maxX = pts.Max(p => p.X) + radius;
        double minY = pts.Min(p => p.Y) - radius;
        double maxY = pts.Max(p => p.Y) + radius;
        double span = Math.Max(maxX - minX, maxY - minY);
        double cell = cellSizeMeters ?? Math.Max(span / 80.0, radius / 20.0);
        if (cell <= 0) cell = 1;

        int cols = Math.Clamp((int)Math.Ceiling((maxX - minX) / cell) + 1, 2, maxDim);
        int rows = Math.Clamp((int)Math.Ceiling((maxY - minY) / cell) + 1, 2, maxDim);

        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        double r2 = radius * radius;
        double peak = 0;

        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            double x = minX + c * cell;
            double y = minY + r * cell;
            double sum = 0;
            foreach (MapVertex p in pts)
            {
                double dx = x - p.X;
                double dy = y - p.Y;
                double d2 = dx * dx + dy * dy;
                if (d2 > r2) continue;
                // Epanechnikov-like: (1 - d²/r²)²
                double u = 1.0 - d2 / r2;
                sum += u * u;
            }

            values[r, c] = sum;
            has[r, c] = sum > 0;
            if (sum > peak) peak = sum;
        }

        var grid = new HeightGrid
        {
            OriginX = minX,
            OriginY = minY,
            CellSize = cell,
            Columns = cols,
            Rows = rows,
            Values = values,
            HasValue = has,
            MinH = 0,
            MaxH = peak,
            Source = $"KDE r={radius:F2} m; {source}"
        };

        var rowsOut = new List<AnalysisResultRow>
        {
            new()
            {
                Category = "Heatmap",
                Name = "Peak density",
                Value = peak.ToString("F4", Inv),
                Unit = "",
                Details = grid.Source,
                NumericValue = peak
            },
            new()
            {
                Category = "Heatmap",
                Name = "Grid",
                Value = $"{cols}×{rows}",
                Unit = "",
                Details = $"cell={cell:F3} m",
                NumericValue = cols * rows
            }
        };

        string summary = $"Heatmap KDE: peak={peak:F3}, siatka {cols}×{rows}, r={radius:F1} m.";
        return new HeatmapResult(grid, rowsOut, summary);
    }
}
