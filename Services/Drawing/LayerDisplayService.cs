using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>Wyświetlanie warstw: jeden symbol, kategorie, klasy liczbowe i legenda.</summary>
public static class LayerDisplayService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly string[] Palette =
    [
        "#4FC3F7", "#81C784", "#FFB74D", "#E57373", "#BA68C8",
        "#4DB6AC", "#FFF176", "#90A4AE", "#F06292", "#AED581",
        "#7986CB", "#FF8A65", "#A1887F", "#4DD0E1", "#DCE775"
    ];

    public static DrawingStyle ResolveStyle(DrawingLayer layer, DrawingEntity? entity)
    {
        DrawingStyle baseStyle = layer.Style;
        if (entity is null || layer.RendererMode == LayerRendererMode.SingleSymbol)
            return baseStyle;

        string field = layer.RendererField?.Trim() ?? "";
        if (field.Length == 0)
            return baseStyle;

        if (!TryReadField(entity, field, out string raw))
            return baseStyle;

        DrawingStyle styled = baseStyle.Clone();
        if (layer.RendererMode == LayerRendererMode.Categorized)
        {
            styled.StrokeColor = ColorForCategory(raw);
            styled.FillColor = WithAlpha(styled.StrokeColor, 0x55);
            styled.FillEnabled = baseStyle.FillEnabled || entity.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle;
            return styled;
        }

        if (!TryParseNumber(raw, out double value))
            return baseStyle;

        styled.StrokeColor = ColorForGraduated(value, layer);
        styled.FillColor = WithAlpha(styled.StrokeColor, 0x55);
        styled.FillEnabled = baseStyle.FillEnabled || entity.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle;
        return styled;
    }

    public static IReadOnlyList<LayerLegendItem> BuildLegend(DrawingDocument document, DrawingLayer layer)
    {
        var items = new List<LayerLegendItem>();
        if (layer.RendererMode == LayerRendererMode.SingleSymbol || string.IsNullOrWhiteSpace(layer.RendererField))
        {
            items.Add(new LayerLegendItem
            {
                LayerName = layer.Name,
                Label = layer.Name,
                Color = layer.Style.StrokeColor
            });
            return items;
        }

        var entities = document.Entities.Where(e => e.LayerId == layer.Id).ToList();
        if (layer.RendererMode == LayerRendererMode.Categorized)
        {
            foreach (string value in entities
                         .Select(e => TryReadField(e, layer.RendererField, out string raw) ? raw : "")
                         .Where(v => v.Length > 0)
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
                         .Take(24))
            {
                items.Add(new LayerLegendItem
                {
                    LayerName = layer.Name,
                    Label = value,
                    Color = ColorForCategory(value)
                });
            }

            return items;
        }

        var numbers = new List<double>();
        foreach (DrawingEntity e in entities)
        {
            if (TryReadField(e, layer.RendererField, out string raw) && TryParseNumber(raw, out double n))
                numbers.Add(n);
        }

        if (numbers.Count == 0)
        {
            items.Add(new LayerLegendItem { LayerName = layer.Name, Label = layer.Name, Color = layer.Style.StrokeColor });
            return items;
        }

        int classes = Math.Clamp(layer.GraduatedClasses, 2, 12);
        double min = numbers.Min();
        double max = numbers.Max();
        double span = Math.Max(max - min, 1e-9);
        for (int i = 0; i < classes; i++)
        {
            double a = min + span * i / classes;
            double b = min + span * (i + 1) / classes;
            items.Add(new LayerLegendItem
            {
                LayerName = layer.Name,
                Label = $"{a.ToString("0.###", Inv)} – {b.ToString("0.###", Inv)}",
                Color = Ramp((i + 0.5) / classes)
            });
        }

        return items;
    }

    public static string? LabelFor(DrawingLayer layer, DrawingEntity entity)
    {
        if (!layer.ShowLabels) return null;
        if (!string.IsNullOrWhiteSpace(layer.RendererField) &&
            TryReadField(entity, layer.RendererField, out string raw) &&
            raw.Length > 0)
            return raw;
        if (!string.IsNullOrWhiteSpace(entity.Text)) return entity.Text;
        if (!string.IsNullOrWhiteSpace(entity.ObjectCode)) return entity.ObjectCode;
        return null;
    }

    public static bool TryReadField(DrawingEntity entity, string field, out string value)
    {
        value = "";
        if (string.IsNullOrWhiteSpace(field)) return false;
        if (entity.Attributes.TryGetValue(field, out string? attr) && !string.IsNullOrWhiteSpace(attr))
        {
            value = attr;
            return true;
        }

        if (field.Equals("ObjectCode", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(entity.ObjectCode))
        {
            value = entity.ObjectCode!;
            return true;
        }

        if (field.Equals("Text", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(entity.Text))
        {
            value = entity.Text!;
            return true;
        }

        if (field.Equals("Kind", StringComparison.OrdinalIgnoreCase))
        {
            value = entity.Kind.ToString();
            return true;
        }

        return false;
    }

    private static string ColorForCategory(string value)
    {
        int hash = StringComparer.OrdinalIgnoreCase.GetHashCode(value);
        int idx = Math.Abs(hash) % Palette.Length;
        return Palette[idx];
    }

    private static string ColorForGraduated(double value, DrawingLayer layer)
    {
        // Local min/max is resolved per legend; for live draw use a stable hash ramp on the value itself
        // after a cheap logistic so neighbouring numbers stay close in colour.
        double t = 1.0 / (1.0 + Math.Exp(-value / 50.0));
        _ = layer;
        return Ramp(t);
    }

    public static string ColorForGraduated(double value, double min, double max)
    {
        double span = Math.Max(max - min, 1e-9);
        double t = Math.Clamp((value - min) / span, 0, 1);
        return Ramp(t);
    }

    private static string Ramp(double t)
    {
        t = Math.Clamp(t, 0, 1);
        // blue → cyan → yellow → red
        byte r, g, b;
        if (t < 0.33)
        {
            double u = t / 0.33;
            r = (byte)(20 + 20 * u);
            g = (byte)(80 + 140 * u);
            b = (byte)(180 - 20 * u);
        }
        else if (t < 0.66)
        {
            double u = (t - 0.33) / 0.33;
            r = (byte)(40 + 200 * u);
            g = (byte)(220 - 20 * u);
            b = (byte)(160 - 140 * u);
        }
        else
        {
            double u = (t - 0.66) / 0.34;
            r = (byte)(240);
            g = (byte)(200 - 160 * u);
            b = (byte)(20);
        }

        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static string WithAlpha(string rgb, byte alpha)
    {
        if (rgb.StartsWith('#') && rgb.Length == 7)
            return $"#{alpha:X2}{rgb[1..]}";
        return rgb;
    }

    private static bool TryParseNumber(string raw, out double value) =>
        double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, Inv, out value);
}
