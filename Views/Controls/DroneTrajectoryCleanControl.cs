using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GeoAPP.ViewModels;

namespace GeoAPP.Views.Controls;

/// <summary>2D trajektoria nalotu z miniaturami zdjęć (hover/klik) — tryb czyszczenia.</summary>
public sealed class DroneTrajectoryCleanControl : Control
{
    private const double HitRadiusPx = 14;

    private double _minX, _maxX, _minY, _maxY;
    private double _pad = 28;
    private Point? _hoverPoint;
    private DroneTrajectoryMarkerItem? _hoverMarker;

    public DroneTrajectoryCleanControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    private DronyViewModel? Vm => DataContext as DronyViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Vm is not null)
            Vm.TrajectoryCleanInvalidated += (_, _) => InvalidateVisual();
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (Vm is null) return;
        Point p = e.GetPosition(this);
        _hoverPoint = p;
        var hit = HitTest(p);
        if (!ReferenceEquals(hit, _hoverMarker))
        {
            if (_hoverMarker is not null) _hoverMarker.IsHovered = false;
            _hoverMarker = hit;
            if (_hoverMarker is not null)
            {
                _hoverMarker.IsHovered = true;
                _ = Vm.EnsureTrajectoryThumbnailAsync(_hoverMarker);
            }
            Vm.HoverTrajectoryMarker(_hoverMarker);
        }
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        if (_hoverMarker is not null) _hoverMarker.IsHovered = false;
        _hoverMarker = null;
        _hoverPoint = null;
        Vm?.HoverTrajectoryMarker(null);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Vm is null) return;
        Focus();
        Point p = e.GetPosition(this);
        var hit = HitTest(p);
        if (hit is null) return;
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsLeftButtonPressed)
        {
            Vm.SelectTrajectoryMarker(hit, toggleReject: e.KeyModifiers.HasFlag(KeyModifiers.Control));
            e.Handled = true;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = Bounds;
        context.FillRectangle(new SolidColorBrush(Color.Parse("#0E1114")), new Rect(bounds.Size));

        var markers = Vm?.TrajectoryMarkers;
        if (markers is null || markers.Count == 0)
        {
            var tfEmpty = new FormattedText(
                "Brak punktów trajektorii — import zdjęć z GNSS lub wyrównaj nalot.",
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 12, Brushes.Gray);
            context.DrawText(tfEmpty, new Point(16, 16));
            return;
        }

        RecomputeBounds(markers);
        double w = Math.Max(1, bounds.Width);
        double h = Math.Max(1, bounds.Height);

        // Path
        if (markers.Count > 1)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                var first = WorldToScreen(markers[0].X, markers[0].Y, w, h);
                ctx.BeginFigure(first, false);
                for (int i = 1; i < markers.Count; i++)
                {
                    var pt = WorldToScreen(markers[i].X, markers[i].Y, w, h);
                    ctx.LineTo(pt);
                }
            }
            context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.Parse("#FFD54F")), 1.5), geo);
        }

        foreach (var m in markers)
        {
            Point c = WorldToScreen(m.X, m.Y, w, h);
            Color fill = m.IsRejected
                ? Color.Parse("#EF9A9A")
                : m.IsSelected
                    ? Color.Parse("#4FC3F7")
                    : m.IsHovered
                        ? Color.Parse("#81C784")
                        : Color.Parse("#FFE082");
            double r = m.IsHovered || m.IsSelected ? 7 : 5;
            context.DrawEllipse(new SolidColorBrush(fill), new Pen(Brushes.Black, 1), c, r, r);
        }

        // Hover thumbnail + label
        if (_hoverMarker is not null && _hoverPoint is Point hp)
        {
            DrawHoverCard(context, _hoverMarker, hp, w, h);
        }

        string hint = Vm?.TrajectoryCleanHint ?? "";
        if (!string.IsNullOrWhiteSpace(hint))
        {
            var tf = new FormattedText(
                hint, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, new SolidColorBrush(Color.Parse("#90A4AE")));
            context.DrawText(tf, new Point(10, h - 22));
        }
    }

    private void DrawHoverCard(DrawingContext context, DroneTrajectoryMarkerItem marker, Point cursor, double w, double h)
    {
        const double cardW = 148;
        const double cardH = 128;
        double x = Math.Clamp(cursor.X + 14, 8, Math.Max(8, w - cardW - 8));
        double y = Math.Clamp(cursor.Y - cardH - 8, 8, Math.Max(8, h - cardH - 8));
        var card = new Rect(x, y, cardW, cardH);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#CC1A1F24")), card, 6);
        context.DrawRectangle(new Pen(new SolidColorBrush(Color.Parse("#546E7A")), 1), card, 6);

        Bitmap? bmp = marker.Thumbnail;
        if (bmp is not null)
        {
            double iw = Math.Min(cardW - 12, 120);
            double ih = Math.Min(88, bmp.Size.Height * (iw / Math.Max(1, bmp.Size.Width)));
            var dest = new Rect(x + 6, y + 6, iw, ih);
            context.DrawImage(bmp, dest);
        }
        else
        {
            var wait = new FormattedText(
                "Ładowanie…", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, Brushes.Gray);
            context.DrawText(wait, new Point(x + 10, y + 40));
        }

        var label = new FormattedText(
            marker.HoverLabel, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 10, Brushes.White);
        label.MaxTextWidth = cardW - 12;
        context.DrawText(label, new Point(x + 6, y + cardH - 22));
    }

    private DroneTrajectoryMarkerItem? HitTest(Point p)
    {
        var markers = Vm?.TrajectoryMarkers;
        if (markers is null || markers.Count == 0) return null;
        double w = Math.Max(1, Bounds.Width);
        double h = Math.Max(1, Bounds.Height);
        DroneTrajectoryMarkerItem? best = null;
        double bestD = HitRadiusPx * HitRadiusPx;
        foreach (var m in markers)
        {
            Point c = WorldToScreen(m.X, m.Y, w, h);
            double dx = c.X - p.X;
            double dy = c.Y - p.Y;
            double d2 = dx * dx + dy * dy;
            if (d2 <= bestD)
            {
                bestD = d2;
                best = m;
            }
        }
        return best;
    }

    private void RecomputeBounds(IReadOnlyList<DroneTrajectoryMarkerItem> markers)
    {
        _minX = markers[0].X;
        _maxX = markers[0].X;
        _minY = markers[0].Y;
        _maxY = markers[0].Y;
        foreach (var m in markers)
        {
            if (m.X < _minX) _minX = m.X;
            if (m.X > _maxX) _maxX = m.X;
            if (m.Y < _minY) _minY = m.Y;
            if (m.Y > _maxY) _maxY = m.Y;
        }
        if (Math.Abs(_maxX - _minX) < 1e-6) { _minX -= 1; _maxX += 1; }
        if (Math.Abs(_maxY - _minY) < 1e-6) { _minY -= 1; _maxY += 1; }
    }

    private Point WorldToScreen(double x, double y, double w, double h)
    {
        double usableW = Math.Max(1, w - 2 * _pad);
        double usableH = Math.Max(1, h - 2 * _pad);
        double sx = _pad + (x - _minX) / (_maxX - _minX) * usableW;
        // Y screen grows down; map N-up
        double sy = _pad + (1.0 - (y - _minY) / (_maxY - _minY)) * usableH;
        return new Point(sx, sy);
    }
}
