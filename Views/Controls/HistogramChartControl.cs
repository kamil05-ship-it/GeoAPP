using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GeoAPP.Models.Analysis;

namespace GeoAPP.Views.Controls;

/// <summary>Wykres słupkowy histogramu rastra albo pola warstwy.</summary>
public sealed class HistogramChartControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<HistogramBin>?> BinsProperty =
        AvaloniaProperty.Register<HistogramChartControl, IReadOnlyList<HistogramBin>?>(nameof(Bins));

    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<HistogramChartControl, string>(nameof(Title), "Histogram");

    public IReadOnlyList<HistogramBin>? Bins
    {
        get => GetValue(BinsProperty);
        set => SetValue(BinsProperty, value);
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    static HistogramChartControl()
    {
        AffectsRender<HistogramChartControl>(BinsProperty, TitleProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#12141A")), bounds);
        var title = new FormattedText(Title ?? "Histogram", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Brushes.Gainsboro);
        context.DrawText(title, new Point(8, 4));

        IReadOnlyList<HistogramBin>? bins = Bins;
        if (bins is null || bins.Count == 0)
        {
            var empty = new FormattedText("Brak danych", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, Brushes.Gray);
            context.DrawText(empty, new Point(8, 24));
            return;
        }

        int max = Math.Max(1, bins.Max(b => b.Count));
        double left = 8, top = 22, right = Math.Max(16, Bounds.Width - 8), bottom = Math.Max(36, Bounds.Height - 16);
        double w = Math.Max(1, right - left);
        double h = Math.Max(1, bottom - top);
        double barW = w / bins.Count;
        var fill = new SolidColorBrush(Color.Parse("#4FC3F7"));
        for (int i = 0; i < bins.Count; i++)
        {
            double bh = h * bins[i].Count / max;
            var rect = new Rect(left + i * barW + 1, bottom - bh, Math.Max(1, barW - 2), bh);
            context.FillRectangle(fill, rect);
        }

        var axis = new FormattedText($"n={bins.Sum(b => b.Count)}  max={max}", CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, Brushes.Gray);
        context.DrawText(axis, new Point(8, Bounds.Height - 14));
    }
}
