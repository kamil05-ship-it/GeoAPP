using System;
using System.Collections.Generic;
using System.Globalization;
using GeoAPP.Models.Analysis;

namespace GeoAPP.Services.Analysis;

/// <summary>TPI / Roughness (wzór QGIS Terrain analysis) na HeightGrid.</summary>
public static class TerrainMorphometryService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct MorphometryResult(
        HeightGrid Tpi,
        HeightGrid Roughness,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static MorphometryResult Compute(HeightGrid dem, int windowRadiusCells = 1)
    {
        if (dem.Columns < 3 || dem.Rows < 3)
            throw new InvalidOperationException("TPI/Roughness wymaga siatki ≥3×3.");
        int rad = Math.Max(1, windowRadiusCells);

        var tpiVals = new double[dem.Rows, dem.Columns];
        var roughVals = new double[dem.Rows, dem.Columns];
        var tpiHas = new bool[dem.Rows, dem.Columns];
        var roughHas = new bool[dem.Rows, dem.Columns];

        double tpiMin = double.PositiveInfinity, tpiMax = double.NegativeInfinity;
        double roughMin = double.PositiveInfinity, roughMax = double.NegativeInfinity;
        int count = 0;

        for (int r = 0; r < dem.Rows; r++)
        for (int c = 0; c < dem.Columns; c++)
        {
            if (!dem.HasValue[r, c]) continue;

            double center = dem.Values[r, c];
            double sum = 0;
            int n = 0;
            double minN = double.PositiveInfinity, maxN = double.NegativeInfinity;

            for (int dr = -rad; dr <= rad; dr++)
            for (int dc = -rad; dc <= rad; dc++)
            {
                if (dr == 0 && dc == 0) continue;
                int rr = r + dr, cc = c + dc;
                if (rr < 0 || cc < 0 || rr >= dem.Rows || cc >= dem.Columns) continue;
                if (!dem.HasValue[rr, cc]) continue;
                double v = dem.Values[rr, cc];
                sum += v;
                n++;
                if (v < minN) minN = v;
                if (v > maxN) maxN = v;
            }

            if (n == 0) continue;

            double mean = sum / n;
            double tpi = center - mean;
            double rough = maxN - minN;

            tpiVals[r, c] = tpi;
            tpiHas[r, c] = true;
            roughVals[r, c] = rough;
            roughHas[r, c] = true;
            count++;

            if (tpi < tpiMin) tpiMin = tpi;
            if (tpi > tpiMax) tpiMax = tpi;
            if (rough < roughMin) roughMin = rough;
            if (rough > roughMax) roughMax = rough;
        }

        if (count == 0)
            throw new InvalidOperationException("Brak komórek z sąsiadami do TPI/Roughness.");

        var tpiGrid = new HeightGrid
        {
            OriginX = dem.OriginX,
            OriginY = dem.OriginY,
            CellSize = dem.CellSize,
            Columns = dem.Columns,
            Rows = dem.Rows,
            Values = tpiVals,
            HasValue = tpiHas,
            MinH = tpiMin,
            MaxH = tpiMax,
            Source = $"TPI window={rad}; from {dem.Source}"
        };
        var roughGrid = new HeightGrid
        {
            OriginX = dem.OriginX,
            OriginY = dem.OriginY,
            CellSize = dem.CellSize,
            Columns = dem.Columns,
            Rows = dem.Rows,
            Values = roughVals,
            HasValue = roughHas,
            MinH = roughMin,
            MaxH = roughMax,
            Source = $"Roughness window={rad}; from {dem.Source}"
        };

        var rows = new List<AnalysisResultRow>
        {
            Row("TPI", "Min", tpiMin),
            Row("TPI", "Max", tpiMax),
            Row("Roughness", "Min", roughMin),
            Row("Roughness", "Max", roughMax),
            new()
            {
                Category = "Morphometry",
                Name = "Cells",
                Value = count.ToString(Inv),
                Unit = "",
                NumericValue = count
            }
        };

        string summary =
            $"TPI [{tpiMin:F3}…{tpiMax:F3}] · Roughness [{roughMin:F3}…{roughMax:F3}] (n={count}).";
        return new MorphometryResult(tpiGrid, roughGrid, rows, summary);
    }

    private static AnalysisResultRow Row(string cat, string name, double v) => new()
    {
        Category = cat,
        Name = name,
        Value = v.ToString("F3", Inv),
        Unit = "m",
        NumericValue = v
    };
}
