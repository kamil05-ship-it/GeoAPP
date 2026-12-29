using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>Histogram rastra DEM albo pola liczbowego warstwy wektorowej.</summary>
public static class HistogramService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static IReadOnlyList<HistogramBin> FromValues(IReadOnlyList<double> values, int bins = 12)
    {
        bins = Math.Clamp(bins, 2, 64);
        var finite = values.Where(double.IsFinite).ToList();
        if (finite.Count == 0)
            return [];

        double min = finite.Min();
        double max = finite.Max();
        if (Math.Abs(max - min) < 1e-12)
        {
            return
            [
                new HistogramBin
                {
                    Start = min,
                    End = max,
                    Count = finite.Count,
                    Label = min.ToString("0.###", Inv)
                }
            ];
        }

        var counts = new int[bins];
        double span = max - min;
        foreach (double v in finite)
        {
            int i = (int)Math.Floor((v - min) / span * bins);
            if (i >= bins) i = bins - 1;
            if (i < 0) i = 0;
            counts[i]++;
        }

        var result = new List<HistogramBin>(bins);
        for (int i = 0; i < bins; i++)
        {
            double a = min + span * i / bins;
            double b = min + span * (i + 1) / bins;
            result.Add(new HistogramBin
            {
                Start = a,
                End = b,
                Count = counts[i],
                Label = $"{a.ToString("0.##", Inv)}"
            });
        }

        return result;
    }

    public static IReadOnlyList<HistogramBin> FromDem(HeightGrid grid, int bins = 12)
    {
        var values = new List<double>();
        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (grid.HasValue[r, c] && double.IsFinite(grid.Values[r, c]))
                values.Add(grid.Values[r, c]);
        }

        return FromValues(values, bins);
    }

    public static IReadOnlyList<HistogramBin> FromLayerField(
        DrawingDocument document,
        string layerId,
        string field,
        int bins = 12)
    {
        var values = new List<double>();
        foreach (DrawingEntity e in document.Entities.Where(x => x.LayerId == layerId))
        {
            if (!LayerDisplayService.TryReadField(e, field, out string raw)) continue;
            if (double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, Inv, out double n) && double.IsFinite(n))
                values.Add(n);
        }

        return FromValues(values, bins);
    }
}
