using System;
using System.Globalization;
using System.Text.RegularExpressions;
using GeoAPP.Models.Analysis;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Raster calculator lite + reclassify + clip to mask (MVP).
/// Wyrażenia: <c>A+1</c>, <c>A*2</c>, <c>A-B</c> (B = stała lub drugi raster nieobsługiwany — stała),
/// reclassify: lista progów <c>0:1,10:2,20:3</c>.
/// </summary>
public static class RasterCalcService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static HeightGrid ClipToMask(HeightGrid source, HeightGrid mask, double maskMin = 0.5)
    {
        var values = new double[source.Rows, source.Columns];
        var has = new bool[source.Rows, source.Columns];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < source.Rows; r++)
        for (int c = 0; c < source.Columns; c++)
        {
            if (!source.HasValue[r, c]) continue;
            double x = source.OriginX + c * source.CellSize;
            double y = source.OriginY + r * source.CellSize;
            if (!mask.TrySample(x, y, out double m) || m < maskMin) continue;
            double v = source.Values[r, c];
            values[r, c] = v;
            has[r, c] = true;
            minH = Math.Min(minH, v);
            maxH = Math.Max(maxH, v);
        }

        return new HeightGrid
        {
            OriginX = source.OriginX,
            OriginY = source.OriginY,
            CellSize = source.CellSize,
            Columns = source.Columns,
            Rows = source.Rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(minH) ? minH : 0,
            MaxH = double.IsFinite(maxH) ? maxH : 0,
            Source = $"ClipMask({source.Source})"
        };
    }

    public static HeightGrid Reclassify(HeightGrid source, string rules)
    {
        // rules: "low:class,high:class,..." ascending thresholds → class for value >= thresh
        // e.g. "0:1,5:2,10:3" → [0,5)→1, [5,10)→2, ≥10→3
        var breaks = new System.Collections.Generic.List<(double T, double C)>();
        foreach (string part in rules.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] kv = part.Split(':', StringSplitOptions.TrimEntries);
            if (kv.Length != 2) continue;
            if (!double.TryParse(kv[0].Replace(',', '.'), NumberStyles.Float, Inv, out double t)) continue;
            if (!double.TryParse(kv[1].Replace(',', '.'), NumberStyles.Float, Inv, out double c)) continue;
            breaks.Add((t, c));
        }

        if (breaks.Count == 0)
            throw new InvalidOperationException("Reclassify: podaj progi „t:class,t:class”.");
        breaks.Sort((a, b) => a.T.CompareTo(b.T));

        var values = new double[source.Rows, source.Columns];
        var has = new bool[source.Rows, source.Columns];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < source.Rows; r++)
        for (int c = 0; c < source.Columns; c++)
        {
            if (!source.HasValue[r, c] || !double.IsFinite(source.Values[r, c])) continue;
            double v = source.Values[r, c];
            double cls = breaks[0].C;
            for (int i = 0; i < breaks.Count; i++)
            {
                if (v >= breaks[i].T) cls = breaks[i].C;
                else break;
            }

            values[r, c] = cls;
            has[r, c] = true;
            minH = Math.Min(minH, cls);
            maxH = Math.Max(maxH, cls);
        }

        return new HeightGrid
        {
            OriginX = source.OriginX,
            OriginY = source.OriginY,
            CellSize = source.CellSize,
            Columns = source.Columns,
            Rows = source.Rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(minH) ? minH : 0,
            MaxH = double.IsFinite(maxH) ? maxH : 0,
            Source = $"Reclass({rules})"
        };
    }

    public static HeightGrid Evaluate(HeightGrid a, string expression)
    {
        string expr = expression.Trim().Replace(" ", "", StringComparison.Ordinal);
        // A+const | A-const | A*const | A/const
        Match m = Regex.Match(expr, @"^A([+\-*/])([-+]?[0-9]*\.?[0-9]+)$", RegexOptions.IgnoreCase);
        if (!m.Success)
            throw new InvalidOperationException("Raster calc: użyj formy A+1, A*2, A-0.5, A/2.");

        char op = m.Groups[1].Value[0];
        double k = double.Parse(m.Groups[2].Value, Inv);

        var values = new double[a.Rows, a.Columns];
        var has = new bool[a.Rows, a.Columns];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < a.Rows; r++)
        for (int c = 0; c < a.Columns; c++)
        {
            if (!a.HasValue[r, c] || !double.IsFinite(a.Values[r, c])) continue;
            double v = a.Values[r, c];
            double outV = op switch
            {
                '+' => v + k,
                '-' => v - k,
                '*' => v * k,
                '/' => Math.Abs(k) < 1e-15 ? double.NaN : v / k,
                _ => v
            };
            if (!double.IsFinite(outV)) continue;
            values[r, c] = outV;
            has[r, c] = true;
            minH = Math.Min(minH, outV);
            maxH = Math.Max(maxH, outV);
        }

        return new HeightGrid
        {
            OriginX = a.OriginX,
            OriginY = a.OriginY,
            CellSize = a.CellSize,
            Columns = a.Columns,
            Rows = a.Rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(minH) ? minH : 0,
            MaxH = double.IsFinite(maxH) ? maxH : 0,
            Source = $"Calc({expression})"
        };
    }
}
