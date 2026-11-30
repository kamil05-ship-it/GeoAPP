using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Select by expression — MVP: porównania atrybutów / P / L / $x / $y
/// (np. <c>area_m2 &gt; 100</c>, <c>$x &gt;= 10</c>, <c>length_m &lt; 50</c>).
/// </summary>
public static class ExpressionSelectService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Regex ExprRe = new(
        @"^\s*([A-Za-z_$][\w$]*)\s*(<=|>=|!=|=|<|>)\s*([-+]?[0-9]*\.?[0-9]+)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public readonly record struct ExpressionSelectResult(
        IReadOnlyList<string> EntityIds,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static ExpressionSelectResult Select(
        DrawingDocument document,
        string layerId,
        string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
            throw new ArgumentException("Wyrażenie jest puste.");

        Match m = ExprRe.Match(expression);
        if (!m.Success)
            throw new InvalidOperationException(
                "Wyrażenie: oczekiwano formy „pole op wartość” (np. area_m2 > 100, $x >= 0).");

        string field = m.Groups[1].Value;
        string op = m.Groups[2].Value;
        double rhs = double.Parse(m.Groups[3].Value, Inv);
        string layerName = document.FindLayer(layerId)?.Name ?? layerId;

        // Ensure geometric fields exist
        FieldCalculatorService.ComputeAndStore(document, layerId);

        var ids = new List<string>();
        var rows = new List<AnalysisResultRow>();

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
        {
            if (!TryGetValue(e, field, out double lhs)) continue;
            if (!Compare(lhs, op, rhs)) continue;
            ids.Add(e.Id);
            rows.Add(new AnalysisResultRow
            {
                Category = "Expression",
                Name = e.Text ?? e.Kind.ToString(),
                Value = lhs.ToString("F3", Inv),
                Unit = "",
                Details = $"{field} {op} {rhs.ToString(Inv)}",
                EntityId = e.Id,
                NumericValue = lhs
            });
        }

        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId))
        {
            double? area = p.Vertices.Count >= 3 ? DrawingGeometry.PolygonArea(p.Vertices) : null;
            double? peri = p.Vertices.Count >= 3 ? DrawingGeometry.PolygonPerimeter(p.Vertices) : null;
            double cx = p.Vertices.Count > 0 ? p.Vertices.Average(v => v.X) : 0;
            double cy = p.Vertices.Count > 0 ? p.Vertices.Average(v => v.Y) : 0;
            double lhs = field.ToLowerInvariant() switch
            {
                "area_m2" or "p" or "$area" => area ?? double.NaN,
                "length_m" or "l" or "$length" or "perimeter_m" => peri ?? double.NaN,
                "$x" or "centroid_x" or "x" => cx,
                "$y" or "centroid_y" or "y" => cy,
                _ => double.NaN
            };
            if (!double.IsFinite(lhs) || !Compare(lhs, op, rhs)) continue;
            rows.Add(new AnalysisResultRow
            {
                Category = "Expression",
                Name = p.Number,
                Value = lhs.ToString("F3", Inv),
                Unit = "",
                Details = $"{field} {op} {rhs.ToString(Inv)}",
                ParcelId = p.Id,
                NumericValue = lhs
            });
        }

        string summary = $"Select by expression „{expression}”: {rows.Count} na „{layerName}”.";
        return new ExpressionSelectResult(ids, rows, summary);
    }

    private static bool TryGetValue(DrawingEntity e, string field, out double value)
    {
        value = 0;
        string key = field.ToLowerInvariant();
        if (key is "$x" or "x" or "centroid_x")
        {
            if (e.Attributes.TryGetValue("centroid_x", out string? sx) &&
                double.TryParse(sx.Replace(',', '.'), NumberStyles.Float, Inv, out value))
                return true;
            if (e.Vertices.Count > 0) { value = e.Vertices.Average(v => v.X); return true; }
            return false;
        }

        if (key is "$y" or "y" or "centroid_y")
        {
            if (e.Attributes.TryGetValue("centroid_y", out string? sy) &&
                double.TryParse(sy.Replace(',', '.'), NumberStyles.Float, Inv, out value))
                return true;
            if (e.Vertices.Count > 0) { value = e.Vertices.Average(v => v.Y); return true; }
            return false;
        }

        string attrKey = key switch
        {
            "p" or "$area" or "area" => "area_m2",
            "l" or "$length" or "length" or "perimeter" => key is "perimeter" or "perimeter_m"
                ? "perimeter_m"
                : "length_m",
            _ => field
        };
        if (attrKey is "perimeter" or "perimeter_m")
        {
            if (e.Attributes.TryGetValue("perimeter_m", out string? pm) &&
                double.TryParse(pm.Replace(',', '.'), NumberStyles.Float, Inv, out value))
                return true;
            if (e.Attributes.TryGetValue("length_m", out string? lm) &&
                double.TryParse(lm.Replace(',', '.'), NumberStyles.Float, Inv, out value))
                return true;
        }

        if (e.Attributes.TryGetValue(attrKey, out string? raw) &&
            double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, Inv, out value))
            return true;

        // also try exact case-insensitive key
        foreach (var kv in e.Attributes)
        {
            if (!kv.Key.Equals(field, StringComparison.OrdinalIgnoreCase)) continue;
            return double.TryParse(kv.Value.Replace(',', '.'), NumberStyles.Float, Inv, out value);
        }

        return false;
    }

    private static bool Compare(double lhs, string op, double rhs) => op switch
    {
        "=" or "==" => Math.Abs(lhs - rhs) < 1e-9,
        "!=" => Math.Abs(lhs - rhs) >= 1e-9,
        "<" => lhs < rhs,
        "<=" => lhs <= rhs,
        ">" => lhs > rhs,
        ">=" => lhs >= rhs,
        _ => false
    };
}
