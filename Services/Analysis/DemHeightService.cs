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
/// Podstawowe narzędzia wysokościowe: DEM/DSM lite z punktów (IDW),
/// sampling H, H min/max/Δ, nachylenie lokalne — jak Raster / Interpolation w QGIS (MVP).
/// </summary>
public static class DemHeightService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static HeightGrid BuildIdwGrid(
        IReadOnlyList<SurveyPoint> points,
        double? cellSizeMeters = null,
        int idwPower = 2,
        int idwNeighbors = 8,
        int maxDim = 200)
    {
        var samples = ParseHeights(points);
        if (samples.Count < 3)
            throw new InvalidOperationException("DEM wymaga ≥3 punktów projektu z wysokością H.");

        double minX = samples.Min(s => s.X), maxX = samples.Max(s => s.X);
        double minY = samples.Min(s => s.Y), maxY = samples.Max(s => s.Y);
        double minH = samples.Min(s => s.H), maxH = samples.Max(s => s.H);
        double span = Math.Max(maxX - minX, maxY - minY);
        double cell = cellSizeMeters ?? Math.Max(span / 60.0, 0.5);
        if (span < 1e-6) cell = 1.0;

        minX -= cell; maxX += cell; minY -= cell; maxY += cell;
        int cols = Math.Clamp((int)Math.Ceiling((maxX - minX) / cell) + 1, 2, maxDim);
        int rows = Math.Clamp((int)Math.Ceiling((maxY - minY) / cell) + 1, 2, maxDim);

        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            double x = minX + c * cell;
            double y = minY + r * cell;
            values[r, c] = Idw(x, y, samples, idwPower, idwNeighbors);
            has[r, c] = true;
        }

        return new HeightGrid
        {
            OriginX = minX,
            OriginY = minY,
            CellSize = cell,
            Columns = cols,
            Rows = rows,
            Values = values,
            HasValue = has,
            MinH = minH,
            MaxH = maxH,
            Source = $"IDW power={idwPower}, n={samples.Count}"
        };
    }

    public static IReadOnlyList<AnalysisResultRow> GridSummary(HeightGrid grid)
    {
        double sum = 0;
        int n = 0;
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c]) continue;
            double v = grid.Values[r, c];
            if (!double.IsFinite(v)) continue;
            n++;
            sum += v;
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }

        var rows = new List<AnalysisResultRow>
        {
            Row("DEM", "Komórki", n.ToString(Inv), "", $"{grid.Columns}×{grid.Rows}; cell={grid.CellSize:F2} m", n),
            Row("DEM", "H min (siatka)", min.ToString("F3", Inv), "m", grid.Source, min),
            Row("DEM", "H max (siatka)", max.ToString("F3", Inv), "m", grid.Source, max),
            Row("DEM", "H średnia (siatka)", (n > 0 ? sum / n : 0).ToString("F3", Inv), "m", $"ΔH={max - min:F3}", n > 0 ? sum / n : 0),
            Row("DEM", "Źródło H", $"{grid.MinH:F3}…{grid.MaxH:F3}", "m", "z punktów wejściowych")
        };
        return rows;
    }

    public static IReadOnlyList<AnalysisResultRow> SamplePointsOnGrid(
        HeightGrid grid,
        IReadOnlyList<SurveyPoint> points)
    {
        var rows = new List<AnalysisResultRow>();
        foreach (SurveyPoint sp in points)
        {
            if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
            if (!grid.TrySample(v.X, v.Y, out double hDem)) continue;
            double? hObs = null;
            if (double.TryParse(sp.H.Replace(',', '.'), NumberStyles.Float, Inv, out double ho) && double.IsFinite(ho))
                hObs = ho;
            double? dh = hObs is double o ? hDem - o : null;
            rows.Add(new AnalysisResultRow
            {
                Category = "DEM sample",
                Name = sp.Number,
                Value = hDem.ToString("F3", Inv),
                Unit = "m",
                Details = hObs is double obs
                    ? $"H_obs={obs:F3}; Δ={dh:+0.000;-0.000}"
                    : "brak H_obs",
                PointNumber = sp.Number,
                NumericValue = hDem
            });
        }

        return rows;
    }

    /// <summary>Przybliżone nachylenie [%] i azymut spadku w punktach siatki (centralne różnice).</summary>
    public static IReadOnlyList<AnalysisResultRow> SlopeAspectSummary(HeightGrid grid)
    {
        var slopes = new List<double>();
        for (int r = 1; r < grid.Rows - 1; r++)
        for (int c = 1; c < grid.Columns - 1; c++)
        {
            if (!grid.HasValue[r, c] || !grid.HasValue[r, c - 1] || !grid.HasValue[r, c + 1] ||
                !grid.HasValue[r - 1, c] || !grid.HasValue[r + 1, c])
                continue;
            double dzdx = (grid.Values[r, c + 1] - grid.Values[r, c - 1]) / (2 * grid.CellSize);
            double dzdy = (grid.Values[r + 1, c] - grid.Values[r - 1, c]) / (2 * grid.CellSize);
            double slopeRad = Math.Atan(Math.Sqrt(dzdx * dzdx + dzdy * dzdy));
            slopes.Add(slopeRad * 100.0); // % grade ≈ tan*100; use % of rise
            // better: percent = 100 * tan(slope)
            slopes[^1] = 100.0 * Math.Tan(slopeRad);
        }

        if (slopes.Count == 0)
            return [Row("Nachylenie", "brak", "—", "", "za mała siatka")];

        return
        [
            Row("Nachylenie", "Średnie", slopes.Average().ToString("F2", Inv), "%", $"n={slopes.Count}", slopes.Average()),
            Row("Nachylenie", "Min", slopes.Min().ToString("F2", Inv), "%", "", slopes.Min()),
            Row("Nachylenie", "Max", slopes.Max().ToString("F2", Inv), "%", "", slopes.Max())
        ];
    }

    public static List<(double X, double Y, double H)> ParseHeights(IReadOnlyList<SurveyPoint> points)
    {
        var list = new List<(double X, double Y, double H)>();
        foreach (SurveyPoint sp in points)
        {
            if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
            if (!double.TryParse(sp.H.Replace(',', '.'), NumberStyles.Float, Inv, out double h)) continue;
            if (!double.IsFinite(h)) continue;
            list.Add((v.X, v.Y, h));
        }

        return list;
    }

    public static double Idw(
        double x, double y,
        List<(double X, double Y, double H)> samples,
        int power,
        int neighbors)
    {
        var dists = samples
            .Select(s =>
            {
                double dx = s.X - x, dy = s.Y - y;
                return (s.H, D2: dx * dx + dy * dy);
            })
            .OrderBy(t => t.D2)
            .Take(Math.Min(neighbors, samples.Count))
            .ToList();

        if (dists[0].D2 < 1e-18)
            return dists[0].H;

        double num = 0, den = 0;
        foreach (var (h, d2) in dists)
        {
            double w = 1.0 / Math.Pow(Math.Sqrt(d2), power);
            num += w * h;
            den += w;
        }

        return den > 0 ? num / den : dists[0].H;
    }

    private static AnalysisResultRow Row(
        string cat, string name, string value, string unit, string details, double? num = null) =>
        new()
        {
            Category = cat,
            Name = name,
            Value = value,
            Unit = unit,
            Details = details,
            NumericValue = num
        };
}
