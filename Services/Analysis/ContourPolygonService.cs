using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>Contour polygons — strefy między poziomami warstwic (jak Contour polygons QGIS, MVP z DEM).</summary>
public static class ContourPolygonService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct ContourPolygonResult(
        IReadOnlyList<DrawingEntity> Polygons,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static ContourPolygonResult GenerateFromGrid(
        HeightGrid grid,
        string resultLayerId,
        double intervalMeters)
    {
        if (intervalMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(intervalMeters));
        if (grid.Columns < 2 || grid.Rows < 2)
            throw new InvalidOperationException("DEM za mały do contour polygons.");

        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c]) continue;
            double v = grid.Values[r, c];
            if (!double.IsFinite(v)) continue;
            minH = Math.Min(minH, v);
            maxH = Math.Max(maxH, v);
        }

        if (!double.IsFinite(minH))
            throw new InvalidOperationException("DEM bez wartości H.");

        double start = Math.Floor(minH / intervalMeters) * intervalMeters;
        var polygons = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        for (double lo = start; lo < maxH - 1e-9; lo += intervalMeters)
        {
            double hi = lo + intervalMeters;
            var cells = new List<MapVertex>();
            for (int r = 0; r < grid.Rows; r++)
            for (int c = 0; c < grid.Columns; c++)
            {
                if (!grid.HasValue[r, c]) continue;
                double v = grid.Values[r, c];
                if (v < lo || v >= hi) continue;
                double x = grid.OriginX + c * grid.CellSize;
                double y = grid.OriginY + r * grid.CellSize;
                cells.Add(new MapVertex(x, y));
            }

            if (cells.Count < 3) continue;

            // MVP: jeden hull / bbox-ring z komórek strefy (nie pełny dissolve)
            List<MapVertex> ring = ConvexHull(cells);
            if (ring.Count < 3) continue;

            var entity = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = ring,
                ObjectCode = "ANALIZA_CONTOUR_POLY",
                Text = $"{lo.ToString("F1", Inv)}–{hi.ToString("F1", Inv)}",
                Attributes =
                {
                    ["h_min"] = lo.ToString("F3", Inv),
                    ["h_max"] = hi.ToString("F3", Inv),
                    ["cells"] = cells.Count.ToString(Inv)
                }
            };
            polygons.Add(entity);
            double area = DrawingGeometry.PolygonArea(ring);
            rows.Add(new AnalysisResultRow
            {
                Category = "Contour poly",
                Name = $"H {lo.ToString("F2", Inv)}…{hi.ToString("F2", Inv)}",
                Value = area.ToString("F2", Inv),
                Unit = "m²",
                Details = $"komórek={cells.Count}; hull={ring.Count}",
                EntityId = entity.Id,
                NumericValue = area
            });
        }

        string summary = polygons.Count == 0
            ? $"Contour polygons: brak stref (Δ={intervalMeters:F2})."
            : $"Contour polygons: {polygons.Count} stref (H {minH:F2}…{maxH:F2}, Δ={intervalMeters:F2}).";
        return new ContourPolygonResult(polygons, rows, summary);
    }

    private static List<MapVertex> ConvexHull(List<MapVertex> pts)
    {
        var unique = pts
            .GroupBy(p => (Math.Round(p.X, 6), Math.Round(p.Y, 6)))
            .Select(g => g.First())
            .OrderBy(p => p.X).ThenBy(p => p.Y)
            .ToList();
        if (unique.Count <= 2) return unique;

        var lower = new List<MapVertex>();
        foreach (MapVertex p in unique)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0)
                lower.RemoveAt(lower.Count - 1);
            lower.Add(p);
        }

        var upper = new List<MapVertex>();
        for (int i = unique.Count - 1; i >= 0; i--)
        {
            MapVertex p = unique[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0)
                upper.RemoveAt(upper.Count - 1);
            upper.Add(p);
        }

        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower;
    }

    private static double Cross(MapVertex o, MapVertex a, MapVertex b) =>
        (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
}
