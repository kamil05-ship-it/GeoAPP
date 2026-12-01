using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Faza 6 — raster algebra / mosaic / clip by extent / pixels→points (P1/P2 spoza #58/#60).
/// </summary>
public static class Phase6RasterDeepService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public enum MosaicMode
    {
        First,
        Last,
        Mean,
        Min,
        Max
    }

    public readonly record struct ToolboxResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    /// <summary>Scalanie kilku DEM na wspólnej siatce (VRT-lite / mosaic).</summary>
    public static HeightGrid MergeRasters(
        IReadOnlyList<HeightGrid> grids,
        MosaicMode mode = MosaicMode.Mean,
        double? cellSizeMeters = null)
    {
        if (grids is null || grids.Count == 0)
            throw new ArgumentException("Podaj co najmniej jeden raster.");
        if (grids.Count == 1) return grids[0];

        double minX = grids.Min(g => g.OriginX);
        double minY = grids.Min(g => g.OriginY);
        double maxX = grids.Max(g => g.OriginX + (g.Columns - 1) * g.CellSize);
        double maxY = grids.Max(g => g.OriginY + (g.Rows - 1) * g.CellSize);
        double cell = cellSizeMeters ?? grids.Average(g => g.CellSize);
        if (!(cell > 0)) cell = grids[0].CellSize;

        int cols = Math.Clamp((int)Math.Ceiling((maxX - minX) / cell) + 1, 2, 800);
        int rows = Math.Clamp((int)Math.Ceiling((maxY - minY) / cell) + 1, 2, 800);
        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        var acc = mode == MosaicMode.Mean ? new double[rows, cols] : null;
        var cnt = mode == MosaicMode.Mean ? new int[rows, cols] : null;
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;

        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            double x = minX + c * cell;
            double y = minY + r * cell;
            bool any = false;
            double v = 0;

            foreach (HeightGrid g in grids)
            {
                if (!g.TrySample(x, y, out double s)) continue;
                if (!any)
                {
                    v = s;
                    any = true;
                    if (mode == MosaicMode.Mean)
                    {
                        acc![r, c] = s;
                        cnt![r, c] = 1;
                    }
                    continue;
                }

                switch (mode)
                {
                    case MosaicMode.First:
                        break;
                    case MosaicMode.Last:
                        v = s;
                        break;
                    case MosaicMode.Min:
                        v = Math.Min(v, s);
                        break;
                    case MosaicMode.Max:
                        v = Math.Max(v, s);
                        break;
                    case MosaicMode.Mean:
                        acc![r, c] += s;
                        cnt![r, c]++;
                        break;
                }
            }

            if (!any) continue;
            if (mode == MosaicMode.Mean && cnt![r, c] > 0)
                v = acc![r, c] / cnt[r, c];

            values[r, c] = v;
            has[r, c] = true;
            minH = Math.Min(minH, v);
            maxH = Math.Max(maxH, v);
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
            MinH = double.IsFinite(minH) ? minH : 0,
            MaxH = double.IsFinite(maxH) ? maxH : 0,
            Source = $"Merge/{mode} n={grids.Count}"
        };
    }

    public static HeightGrid ClipByExtent(
        HeightGrid source,
        double minX, double minY, double maxX, double maxY)
    {
        if (maxX <= minX || maxY <= minY)
            throw new ArgumentException("Zasięg clip niepoprawny.");

        double cell = source.CellSize;
        int c0 = Math.Max(0, (int)Math.Floor((minX - source.OriginX) / cell));
        int r0 = Math.Max(0, (int)Math.Floor((minY - source.OriginY) / cell));
        int c1 = Math.Min(source.Columns - 1, (int)Math.Ceiling((maxX - source.OriginX) / cell));
        int r1 = Math.Min(source.Rows - 1, (int)Math.Ceiling((maxY - source.OriginY) / cell));
        if (c1 < c0 || r1 < r0)
            throw new InvalidOperationException("Clip by extent: brak pokrycia z rastrem.");

        int cols = c1 - c0 + 1;
        int rows = r1 - r0 + 1;
        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            int sr = r0 + r;
            int sc = c0 + c;
            if (!source.HasValue[sr, sc]) continue;
            double v = source.Values[sr, sc];
            values[r, c] = v;
            has[r, c] = true;
            minH = Math.Min(minH, v);
            maxH = Math.Max(maxH, v);
        }

        return new HeightGrid
        {
            OriginX = source.OriginX + c0 * cell,
            OriginY = source.OriginY + r0 * cell,
            CellSize = cell,
            Columns = cols,
            Rows = rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(minH) ? minH : 0,
            MaxH = double.IsFinite(maxH) ? maxH : 0,
            Source = $"ClipExtent({source.Source})"
        };
    }

    public static ToolboxResult RasterPixelsToPoints(
        HeightGrid grid,
        string resultLayerId,
        int stride = 1,
        double? minValue = null,
        double? maxValue = null)
    {
        stride = Math.Max(1, stride);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int idx = 0;
        for (int r = 0; r < grid.Rows; r += stride)
        for (int c = 0; c < grid.Columns; c += stride)
        {
            if (!grid.HasValue[r, c]) continue;
            double v = grid.Values[r, c];
            if (minValue is double mn && v < mn) continue;
            if (maxValue is double mx && v > mx) continue;
            idx++;
            double x = grid.OriginX + c * grid.CellSize;
            double y = grid.OriginY + r * grid.CellSize;
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(x, y)],
                Text = $"p{idx}",
                ObjectCode = "PIX_PT",
                Attributes =
                {
                    ["h"] = v.ToString("G17", Inv),
                    ["r"] = r.ToString(Inv),
                    ["c"] = c.ToString(Inv)
                }
            };
            entities.Add(e);
            if (rows.Count < 500)
            {
                rows.Add(new AnalysisResultRow
                {
                    Category = "RasterPts",
                    Name = e.Text ?? "",
                    Value = v.ToString("F3", Inv),
                    Unit = "H",
                    Details = $"{x:F2};{y:F2}",
                    EntityId = e.Id,
                    NumericValue = v
                });
            }
        }

        rows.Insert(0, new AnalysisResultRow
        {
            Category = "RasterPts",
            Name = "Count",
            Value = idx.ToString(Inv),
            Unit = "pkt",
            Details = $"stride={stride}",
            NumericValue = idx
        });

        return new ToolboxResult(entities, rows,
            $"Raster→points: {idx} (stride={stride}).");
    }

    /// <summary>
    /// Rozszerzona algebra: A±*/B (drugi raster), min/max/abs/sqrt/pow.
    /// Wyrażenia: <c>A+B</c>, <c>A*B</c>, <c>min(A,B)</c>, <c>max(A,B)</c>, <c>abs(A)</c>, <c>sqrt(A)</c>, <c>A^2</c>.
    /// </summary>
    public static HeightGrid EvaluateExtended(HeightGrid a, string expression, HeightGrid? b = null)
    {
        string expr = expression.Trim().Replace(" ", "", StringComparison.Ordinal);

        if (Regex.IsMatch(expr, @"^abs\(A\)$", RegexOptions.IgnoreCase))
            return MapUnary(a, v => Math.Abs(v), expr);
        if (Regex.IsMatch(expr, @"^sqrt\(A\)$", RegexOptions.IgnoreCase))
            return MapUnary(a, v => v < 0 ? double.NaN : Math.Sqrt(v), expr);

        Match pow = Regex.Match(expr, @"^A\^([-+]?[0-9]*\.?[0-9]+)$", RegexOptions.IgnoreCase);
        if (pow.Success)
        {
            double k = double.Parse(pow.Groups[1].Value, Inv);
            return MapUnary(a, v => Math.Pow(v, k), expr);
        }

        // fallback do starego A±*/const
        if (b is null && Regex.IsMatch(expr, @"^A([+\-*/])([-+]?[0-9]*\.?[0-9]+)$", RegexOptions.IgnoreCase))
            return RasterCalcService.Evaluate(a, expression);

        if (b is null)
            throw new InvalidOperationException(
                "Raster deep: użyj A+B / min(A,B) / abs(A) / A^2 albo podaj drugi raster.");

        if (Regex.IsMatch(expr, @"^min\(A,B\)$", RegexOptions.IgnoreCase))
            return MapBinary(a, b, Math.Min, expr);
        if (Regex.IsMatch(expr, @"^max\(A,B\)$", RegexOptions.IgnoreCase))
            return MapBinary(a, b, Math.Max, expr);

        Match bin = Regex.Match(expr, @"^A([+\-*/])B$", RegexOptions.IgnoreCase);
        if (!bin.Success)
            throw new InvalidOperationException("Raster deep: nieznane wyrażenie „" + expression + "”.");

        char op = bin.Groups[1].Value[0];
        return MapBinary(a, b, (va, vb) => op switch
        {
            '+' => va + vb,
            '-' => va - vb,
            '*' => va * vb,
            '/' => Math.Abs(vb) < 1e-15 ? double.NaN : va / vb,
            _ => double.NaN
        }, expr);
    }

    private static HeightGrid MapUnary(HeightGrid a, Func<double, double> f, string label)
    {
        var values = new double[a.Rows, a.Columns];
        var has = new bool[a.Rows, a.Columns];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < a.Rows; r++)
        for (int c = 0; c < a.Columns; c++)
        {
            if (!a.HasValue[r, c]) continue;
            double outV = f(a.Values[r, c]);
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
            Source = $"DeepCalc({label})"
        };
    }

    private static HeightGrid MapBinary(
        HeightGrid a, HeightGrid b, Func<double, double, double> f, string label)
    {
        // próbka B w węzłach A
        var values = new double[a.Rows, a.Columns];
        var has = new bool[a.Rows, a.Columns];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < a.Rows; r++)
        for (int c = 0; c < a.Columns; c++)
        {
            if (!a.HasValue[r, c]) continue;
            double x = a.OriginX + c * a.CellSize;
            double y = a.OriginY + r * a.CellSize;
            if (!b.TrySample(x, y, out double vb)) continue;
            double outV = f(a.Values[r, c], vb);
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
            Source = $"DeepCalc({label})"
        };
    }
}
