using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;
using GeoAPP.ViewModels;

namespace GeoAPP.Views.Controls;

/// <summary>Podgląd mapy w module Analiz (pan/zoom + klik narzędzi, bez edycji CAD).</summary>
public sealed class AnalysisMapCanvasControl : Control
{
    private Point? _panStart;
    private bool _panning;

    public AnalysisMapCanvasControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    private AnalizyPrzestrzenneViewModel? Vm => DataContext as AnalizyPrzestrzenneViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Vm is not null)
            Vm.MapInvalidated += (_, _) => InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Vm?.SetPixelSize(Bounds.Width, Bounds.Height);
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (Vm is null) return;
        double factor = e.Delta.Y > 0 ? 0.85 : 1.18;
        Point p = e.GetPosition(this);
        Vm.ZoomAt(factor, p.X, p.Y);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Vm is null) return;
        Focus();
        Point p = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;

        if (props.IsMiddleButtonPressed ||
            (props.IsLeftButtonPressed && Vm.ToolMode == AnalysisToolMode.Pan))
        {
            _panning = true;
            _panStart = p;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (props.IsLeftButtonPressed)
        {
            Vm.HandleCanvasClick(p.X, p.Y);
            e.Handled = true;
            InvalidateVisual();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (Vm is null) return;
        Point p = e.GetPosition(this);
        if (_panning && _panStart is Point start)
        {
            Vm.PanPixels(p.X - start.X, p.Y - start.Y);
            _panStart = p;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        Vm.HandleCursorMove(p.X, p.Y);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (!_panning) return;
        _panning = false;
        _panStart = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var vm = Vm;
        context.FillRectangle(new SolidColorBrush(Color.Parse("#1A2430")), new Rect(Bounds.Size));
        if (vm is null) return;

        MapViewport vp = vm.Viewport;
        vp.SetPixelSize(Bounds.Width, Bounds.Height);

        if (vm.ShowDemOverlay && vm.LastDem is HeightGrid dem)
            DrawDemOverlay(context, vp, dem, vm.DemOverlayMode);

        if (vm.Document.ShowGrid)
            DrawGrid(context, vp, vm.Document.GridSpacingMeters);
        if (vm.Document.ShowAxes)
            DrawAxes(context, vp);

        foreach (DrawingLayer layer in vm.OrderedVisibleLayers())
        {
            using (context.PushOpacity(Math.Clamp(layer.Opacity, 0, 1)))
            {
                if (layer.IsProjectPointsLayer)
                {
                    DrawProjectPoints(context, vp, layer, vm);
                    continue;
                }

                foreach (DrawingEntity entity in vm.Document.Entities)
                {
                    if (entity.LayerId != layer.Id) continue;
                    bool hl = vm.HighlightedEntityIds.Contains(entity.Id);
                    DrawingStyle style = LayerDisplayService.ResolveStyle(layer, entity);
                    DrawEntity(context, vp, entity, style, hl);
                    DrawLabel(context, vp, layer, entity);
                }

                foreach (DrawingParcel parcel in vm.Document.Parcels)
                {
                    if (parcel.LayerId != layer.Id) continue;
                    bool hl = vm.HighlightedParcelIds.Contains(parcel.Id);
                    DrawParcel(context, vp, parcel, layer.Style, hl);
                }
            }
        }

        DrawScaleBar(context, vp);
        DrawHud(context, vm);
    }

    private static void DrawGrid(DrawingContext context, MapViewport vp, double spacing)
    {
        if (spacing <= 0) return;
        var (minX, minY, maxX, maxY) = vp.GetWorldExtent();
        double startX = Math.Floor(minX / spacing) * spacing;
        double startY = Math.Floor(minY / spacing) * spacing;
        var pen = new Pen(new SolidColorBrush(Color.Parse("#243040")), 1);
        for (double x = startX; x <= maxX; x += spacing)
            context.DrawLine(pen, vp.WorldToScreen(x, minY), vp.WorldToScreen(x, maxY));
        for (double y = startY; y <= maxY; y += spacing)
            context.DrawLine(pen, vp.WorldToScreen(minX, y), vp.WorldToScreen(maxX, y));
    }

    private static void DrawAxes(DrawingContext context, MapViewport vp)
    {
        var penX = new Pen(new SolidColorBrush(Color.Parse("#81C784")), 1.5);
        var penY = new Pen(new SolidColorBrush(Color.Parse("#64B5F6")), 1.5);
        Point o = vp.WorldToScreen(0, 0);
        context.DrawLine(penX, new Point(o.X, 0), new Point(o.X, vp.PixelHeight));
        context.DrawLine(penY, new Point(0, o.Y), new Point(vp.PixelWidth, o.Y));
    }

    private static void DrawProjectPoints(
        DrawingContext context, MapViewport vp, DrawingLayer layer, AnalizyPrzestrzenneViewModel vm)
    {
        IBrush stroke = BrushFrom(layer.Style.StrokeColor);
        double size = layer.Style.SymbolSize;
        foreach ((string number, MapVertex pt, bool highlighted) in vm.GetProjectPointMarkers())
        {
            Point s = vp.WorldToScreen(pt);
            var pen = new Pen(highlighted ? Brushes.Orange : stroke, highlighted ? 2.5 : 1.5);
            context.DrawLine(pen, new Point(s.X - size, s.Y), new Point(s.X + size, s.Y));
            context.DrawLine(pen, new Point(s.X, s.Y - size), new Point(s.X, s.Y + size));
            if (highlighted)
                context.DrawEllipse(null, new Pen(Brushes.Orange, 1.5), s, size + 4, size + 4);
            var label = new FormattedText(number, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 10, highlighted ? Brushes.Orange : Brushes.LightYellow);
            context.DrawText(label, new Point(s.X + 6, s.Y - 12));
        }
    }

    private static void DrawEntity(
        DrawingContext context, MapViewport vp, DrawingEntity entity, DrawingStyle style, bool highlighted)
    {
        IBrush strokeBrush = BrushFrom(style.StrokeColor);
        var pen = new Pen(highlighted ? Brushes.Orange : strokeBrush,
            highlighted ? style.StrokeWidth + 1.5 : style.StrokeWidth);
        switch (entity.Kind)
        {
            case DrawingEntityKind.Point when entity.Vertices.Count >= 1:
            case DrawingEntityKind.Symbol when entity.Vertices.Count >= 1:
            {
                Point s = vp.WorldToScreen(entity.Vertices[0]);
                double r = style.SymbolSize;
                context.DrawEllipse(null, pen, s, r, r);
                break;
            }
            case DrawingEntityKind.Line when entity.Vertices.Count >= 2:
                context.DrawLine(pen, vp.WorldToScreen(entity.Vertices[0]), vp.WorldToScreen(entity.Vertices[1]));
                break;
            case DrawingEntityKind.Polyline:
            case DrawingEntityKind.Dimension:
                DrawPolyline(context, vp, entity.Vertices, pen, false);
                break;
            case DrawingEntityKind.Polygon:
            case DrawingEntityKind.Rectangle:
                DrawPolygon(context, vp, entity.Vertices, pen, style, highlighted);
                break;
            case DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double radius:
            {
                Point c = vp.WorldToScreen(entity.Vertices[0]);
                double pr = radius / vp.MetersPerPixel;
                context.DrawEllipse(style.FillEnabled ? BrushFrom(style.FillColor) : null, pen, c, pr, pr);
                break;
            }
            case DrawingEntityKind.Text when entity.Vertices.Count >= 1:
            {
                Point s = vp.WorldToScreen(entity.Vertices[0]);
                double fs = Math.Max(8, entity.TextHeight / vp.MetersPerPixel);
                var ft = new FormattedText(entity.Text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), fs, strokeBrush);
                context.DrawText(ft, s);
                break;
            }
        }
    }

    private static void DrawParcel(
        DrawingContext context, MapViewport vp, DrawingParcel parcel, DrawingStyle style, bool highlighted)
    {
        var pen = new Pen(highlighted ? Brushes.Orange : BrushFrom(style.StrokeColor),
            highlighted ? style.StrokeWidth + 1.5 : style.StrokeWidth);
        DrawPolygon(context, vp, parcel.Vertices, pen, style, highlighted);
        if (parcel.Vertices.Count == 0) return;
        double cx = 0, cy = 0;
        foreach (MapVertex v in parcel.Vertices)
        {
            cx += v.X;
            cy += v.Y;
        }

        cx /= parcel.Vertices.Count;
        cy /= parcel.Vertices.Count;
        Point s = vp.WorldToScreen(cx, cy);
        var ft = new FormattedText(parcel.Number, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), 12,
            highlighted ? Brushes.Orange : Brushes.White);
        context.DrawText(ft, new Point(s.X - ft.Width / 2, s.Y - ft.Height / 2));
    }

    private static void DrawPolyline(
        DrawingContext context, MapViewport vp, IReadOnlyList<MapVertex> verts, IPen pen, bool closed)
    {
        if (verts.Count < 2) return;
        for (int i = 1; i < verts.Count; i++)
            context.DrawLine(pen, vp.WorldToScreen(verts[i - 1]), vp.WorldToScreen(verts[i]));
        if (closed && verts.Count >= 3)
            context.DrawLine(pen, vp.WorldToScreen(verts[^1]), vp.WorldToScreen(verts[0]));
    }

    private static void DrawPolygon(
        DrawingContext context, MapViewport vp, IReadOnlyList<MapVertex> verts, IPen pen, DrawingStyle style,
        bool highlighted)
    {
        if (verts.Count < 2) return;
        var geo = new StreamGeometry();
        using (StreamGeometryContext ctx = geo.Open())
        {
            ctx.BeginFigure(vp.WorldToScreen(verts[0]), style.FillEnabled || highlighted);
            for (int i = 1; i < verts.Count; i++)
                ctx.LineTo(vp.WorldToScreen(verts[i]));
            ctx.EndFigure(true);
        }

        IBrush? fill = highlighted
            ? new SolidColorBrush(Color.FromArgb(90, 255, 152, 0))
            : style.FillEnabled ? BrushFrom(style.FillColor) : null;
        context.DrawGeometry(fill, pen, geo);
    }

    private static void DrawScaleBar(DrawingContext context, MapViewport vp)
    {
        double targetPx = 120;
        double meters = NiceLength(targetPx * vp.MetersPerPixel);
        double px = meters / vp.MetersPerPixel;
        double x0 = 16;
        double y0 = vp.PixelHeight - 28;
        var pen = new Pen(Brushes.White, 2);
        context.DrawLine(pen, new Point(x0, y0), new Point(x0 + px, y0));
        context.DrawLine(pen, new Point(x0, y0 - 5), new Point(x0, y0 + 5));
        context.DrawLine(pen, new Point(x0 + px, y0 - 5), new Point(x0 + px, y0 + 5));
        string label = meters >= 1000 ? $"{meters / 1000:0.###} km" : $"{meters:0.###} m";
        var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Brushes.White);
        context.DrawText(ft, new Point(x0, y0 - 20));
        double scale = vp.ScreenScaleDenominator();
        var sc = new FormattedText($"1:{scale:0}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Brushes.Gainsboro);
        context.DrawText(sc, new Point(x0 + px + 10, y0 - 8));
    }

    private static void DrawHud(DrawingContext context, AnalizyPrzestrzenneViewModel vm)
    {
        string coords = vm.CursorWorld is MapVertex c
            ? $"X={c.X:0.000}  Y={c.Y:0.000}"
            : "";
        var ft = new FormattedText($"{vm.Document.CrsCode}  |  {vm.ToolMode}  |  {coords}",
            CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.Gainsboro);
        context.DrawText(ft, new Point(16, 10));
        if (!string.IsNullOrWhiteSpace(vm.StatusMessage))
        {
            var st = new FormattedText(vm.StatusMessage, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, Brushes.Khaki);
            context.DrawText(st, new Point(16, 28));
        }
    }

    private static double NiceLength(double raw)
    {
        double exp = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(raw, 1e-6))));
        double n = raw / exp;
        double nice = n < 1.5 ? 1 : n < 3 ? 2 : n < 7 ? 5 : 10;
        return nice * exp;
    }

    private static void DrawDemOverlay(DrawingContext context, MapViewport vp, HeightGrid dem, string mode)
    {
        int step = Math.Max(1, Math.Max(dem.Columns, dem.Rows) / 180);
        for (int r = 0; r < dem.Rows; r += step)
        for (int c = 0; c < dem.Columns; c += step)
        {
            if (!dem.HasValue[r, c]) continue;
            double x = dem.OriginX + c * dem.CellSize;
            double y = dem.OriginY + r * dem.CellSize;
            Point p0 = vp.WorldToScreen(x, y);
            Point p1 = vp.WorldToScreen(x + dem.CellSize * step, y + dem.CellSize * step);
            double w = Math.Max(1, Math.Abs(p1.X - p0.X));
            double h = Math.Max(1, Math.Abs(p1.Y - p0.Y));
            string hex;
            if (string.Equals(mode, "hillshade", StringComparison.OrdinalIgnoreCase))
            {
                int g = (int)Math.Clamp(dem.Values[r, c], 0, 255);
                hex = $"#{g:X2}{g:X2}{g:X2}";
            }
            else
            {
                hex = LayerDisplayService.ColorForGraduated(dem.Values[r, c], dem.MinH, dem.MaxH);
            }

            using (context.PushOpacity(0.72))
                context.FillRectangle(BrushFrom(hex), new Rect(Math.Min(p0.X, p1.X), Math.Min(p0.Y, p1.Y), w, h));
        }
    }

    private static void DrawLabel(DrawingContext context, MapViewport vp, DrawingLayer layer, DrawingEntity entity)
    {
        string? label = LayerDisplayService.LabelFor(layer, entity);
        if (string.IsNullOrWhiteSpace(label) || entity.Vertices.Count == 0) return;
        Point s = vp.WorldToScreen(entity.Vertices[0]);
        var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 10, Brushes.White);
        context.DrawText(ft, new Point(s.X + 4, s.Y - 12));
    }

    private static IBrush BrushFrom(string color)
    {
        try { return new SolidColorBrush(Color.Parse(color)); }
        catch { return Brushes.White; }
    }
}
