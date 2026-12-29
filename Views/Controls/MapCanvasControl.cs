using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services.Drawing;
using GeoAPP.ViewModels;

namespace GeoAPP.Views.Controls;

public sealed class MapCanvasControl : Control
{
    private Point? _panStart;
    private Point? _boxStart;
    private bool _panning;
    private bool _boxing;
    private bool _shapeEditing;

    public MapCanvasControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    private RysowanieViewModel? Vm => DataContext as RysowanieViewModel;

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
            (props.IsLeftButtonPressed && Vm.ToolMode == MapToolMode.Pan))
        {
            _panning = true;
            _panStart = p;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (props.IsRightButtonPressed)
        {
            // PPM: przy wystarczającej liczbie wierzchołków → zakończ / zapisz (jak Enter);
            // inaczej anuluj bieżący rubber-band.
            if (Vm.CanFinishCurrentTool())
                _ = Vm.FinishCurrentToolAsync();
            else
                Vm.CancelCurrentTool();
            e.Handled = true;
            InvalidateVisual();
            return;
        }

        if (props.IsLeftButtonPressed)
        {
            if (Vm.ToolMode == MapToolMode.EditSzafurShape)
            {
                _shapeEditing = Vm.BeginSzafurShapeEdit(p.X, p.Y);
                e.Pointer.Capture(this);
                e.Handled = true;
                InvalidateVisual();
                return;
            }

            if (Vm.ToolMode == MapToolMode.Select && e.KeyModifiers.HasFlag(KeyModifiers.Control) == false)
            {
                // possible box select if drag
                _boxing = true;
                _boxStart = p;
                e.Pointer.Capture(this);
            }

            Vm.HandleCanvasClick(p.X, p.Y, e.KeyModifiers.HasFlag(KeyModifiers.Control),
                e.KeyModifiers.HasFlag(KeyModifiers.Shift));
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

        if (_shapeEditing && Vm.ToolMode == MapToolMode.EditSzafurShape)
        {
            Vm.UpdateSzafurShapeEdit(p.X, p.Y);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_boxing && _boxStart is Point box0 && Vm.ToolMode == MapToolMode.Select)
        {
            Vm.SetSelectionBox(box0.X, box0.Y, p.X, p.Y);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        Vm.HandleCanvasMove(p.X, p.Y);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (Vm is null) return;
        if (_panning)
        {
            _panning = false;
            _panStart = null;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (_shapeEditing)
        {
            Vm.EndSzafurShapeEdit();
            _shapeEditing = false;
            e.Pointer.Capture(null);
            e.Handled = true;
            InvalidateVisual();
            return;
        }

        if (_boxing && _boxStart is Point box0)
        {
            Point p = e.GetPosition(this);
            Vm.FinishSelectionBox(box0.X, box0.Y, p.X, p.Y, e.KeyModifiers.HasFlag(KeyModifiers.Control));
            _boxing = false;
            _boxStart = null;
            e.Pointer.Capture(null);
            e.Handled = true;
            InvalidateVisual();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Vm is null) return;
        if (e.Key == Key.Escape)
        {
            Vm.CancelCurrentTool();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete || e.Key == Key.Back)
        {
            Vm.DeleteSelected();
            e.Handled = true;
        }
        else if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Vm.Redo();
            else Vm.Undo();
            e.Handled = true;
        }
        else if (e.Key == Key.Y && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Vm.Redo();
            e.Handled = true;
        }
        else if (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Vm.CopySelected();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            _ = Vm.FinishCurrentToolAsync();
            e.Handled = true;
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var vm = Vm;
        if (vm is null)
        {
            context.FillRectangle(new SolidColorBrush(Color.Parse("#1E2D24")), Bounds);
            return;
        }

        MapViewport vp = vm.Viewport;
        vp.SetPixelSize(Bounds.Width, Bounds.Height);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#1E2D24")), new Rect(Bounds.Size));

        // Raster underlay
        if (vm.RasterBitmap is Bitmap raster && vm.Document.Raster.Enabled)
        {
            Point tl = vp.WorldToScreen(vm.Document.Raster.MaxX, vm.Document.Raster.MinY);
            Point br = vp.WorldToScreen(vm.Document.Raster.MinX, vm.Document.Raster.MaxY);
            // maxX is north top; minY west — compute corners properly
            Point pMin = vp.WorldToScreen(vm.Document.Raster.MinX, vm.Document.Raster.MinY);
            Point pMax = vp.WorldToScreen(vm.Document.Raster.MaxX, vm.Document.Raster.MaxY);
            double x = Math.Min(pMin.X, pMax.X);
            double y = Math.Min(pMin.Y, pMax.Y);
            double w = Math.Abs(pMax.X - pMin.X);
            double h = Math.Abs(pMax.Y - pMin.Y);
            using (context.PushOpacity(vm.Document.Raster.Opacity))
                context.DrawImage(raster, new Rect(x, y, Math.Max(1, w), Math.Max(1, h)));
            _ = tl; _ = br;
        }

        // WMS
        if (vm.WmsBitmap is Bitmap wms && vm.Document.Wms.Enabled)
        {
            using (context.PushOpacity(vm.Document.Wms.Opacity))
                context.DrawImage(wms, new Rect(Bounds.Size));
        }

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

                if (vm.Document.PreviewPointsOnly)
                    continue;

                foreach (DrawingEntity entity in vm.Document.Entities)
                {
                    if (entity.LayerId != layer.Id) continue;
                    DrawingStyle style = LayerDisplayService.ResolveStyle(layer, entity);
                    // Punkty projektu (linked) pokazuj także w pełnym CAD
                    DrawEntity(context, vp, entity, style, entity.IsSelected);
                    string? label = LayerDisplayService.LabelFor(layer, entity);
                    if (!string.IsNullOrWhiteSpace(label) && entity.Vertices.Count > 0)
                    {
                        Point s = vp.WorldToScreen(entity.Vertices[0]);
                        var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                            new Typeface("Segoe UI"), 10, Brushes.White);
                        context.DrawText(ft, new Point(s.X + 4, s.Y - 12));
                    }
                }

                foreach (DrawingParcel parcel in vm.Document.Parcels)
                {
                    if (parcel.LayerId != layer.Id) continue;
                    DrawParcel(context, vp, parcel, layer.Style);
                }
            }
        }

        DrawRubberBand(context, vp, vm);
        DrawSzafurGrips(context, vp, vm);
        DrawSnapIndicator(context, vp, vm);
        DrawSelectionBox(context, vm);
        DrawScaleBar(context, vp, vm);
        DrawHud(context, vm);
    }

    private static void DrawGrid(DrawingContext context, MapViewport vp, double spacing)
    {
        if (spacing <= 0) return;
        var (minX, minY, maxX, maxY) = vp.GetWorldExtent();
        double startX = Math.Floor(minX / spacing) * spacing;
        double startY = Math.Floor(minY / spacing) * spacing;
        var pen = new Pen(new SolidColorBrush(Color.Parse("#2A3D33")), 1);
        for (double x = startX; x <= maxX; x += spacing)
        {
            Point a = vp.WorldToScreen(x, minY);
            Point b = vp.WorldToScreen(x, maxY);
            context.DrawLine(pen, a, b);
        }

        for (double y = startY; y <= maxY; y += spacing)
        {
            Point a = vp.WorldToScreen(minX, y);
            Point b = vp.WorldToScreen(maxX, y);
            context.DrawLine(pen, a, b);
        }
    }

    private static void DrawAxes(DrawingContext context, MapViewport vp)
    {
        var penX = new Pen(new SolidColorBrush(Color.Parse("#81C784")), 1.5);
        var penY = new Pen(new SolidColorBrush(Color.Parse("#64B5F6")), 1.5);
        Point o = vp.WorldToScreen(0, 0);
        context.DrawLine(penX, new Point(o.X, 0), new Point(o.X, vp.PixelHeight));
        context.DrawLine(penY, new Point(0, o.Y), new Point(vp.PixelWidth, o.Y));
        var tb = new FormattedText("X↑", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Brushes.LightGreen);
        context.DrawText(tb, new Point(o.X + 4, 8));
        var tbY = new FormattedText("Y→", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Brushes.LightSkyBlue);
        context.DrawText(tbY, new Point(vp.PixelWidth - 28, o.Y - 16));
    }

    private static void DrawProjectPoints(DrawingContext context, MapViewport vp, DrawingLayer layer, RysowanieViewModel vm)
    {
        IBrush stroke = BrushFrom(layer.Style.StrokeColor);
        double size = layer.Style.SymbolSize;
        foreach ((string number, MapVertex pt, bool selected) in vm.GetProjectPointMarkers())
        {
            Point s = vp.WorldToScreen(pt);
            var pen = new Pen(selected ? Brushes.Orange : stroke, selected ? 2 : 1.5);
            context.DrawLine(pen, new Point(s.X - size, s.Y), new Point(s.X + size, s.Y));
            context.DrawLine(pen, new Point(s.X, s.Y - size), new Point(s.X, s.Y + size));
            var label = new FormattedText(number, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 10, selected ? Brushes.Orange : Brushes.LightYellow);
            context.DrawText(label, new Point(s.X + 6, s.Y - 12));
        }
    }

    private static void DrawEntity(DrawingContext context, MapViewport vp, DrawingEntity entity, DrawingStyle style, bool selected)
    {
        IBrush strokeBrush = BrushFrom(style.StrokeColor);
        var pen = new Pen(selected ? Brushes.Orange : strokeBrush, selected ? style.StrokeWidth + 1 : style.StrokeWidth);
        switch (entity.Kind)
        {
            case DrawingEntityKind.Point when entity.Vertices.Count >= 1:
            {
                Point s = vp.WorldToScreen(entity.Vertices[0]);
                double r = style.SymbolSize;
                context.DrawEllipse(null, pen, s, r, r);
                break;
            }
            case DrawingEntityKind.Symbol when entity.Vertices.Count >= 1:
            {
                Point s = vp.WorldToScreen(entity.Vertices[0]);
                string glyph = entity.Attributes.GetValueOrDefault("glyph")
                               ?? MapSymbolCatalog.Find(entity.SymbolCode)?.Glyph
                               ?? style.Symbol;
                double sizePx = Math.Max(6, (entity.TextHeight > 0 ? entity.TextHeight : style.SymbolSize) /
                                            Math.Max(1e-9, vp.MetersPerPixel));
                DrawSymbolGlyph(context, s, glyph, pen, strokeBrush, sizePx, entity.RotationDeg);
                if (!string.IsNullOrWhiteSpace(entity.SymbolCode))
                {
                    var ft = new FormattedText(entity.SymbolCode!, CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, strokeBrush);
                    context.DrawText(ft, new Point(s.X + sizePx + 2, s.Y - 6));
                }
                break;
            }
            case DrawingEntityKind.Line when entity.Vertices.Count >= 2:
                context.DrawLine(pen, vp.WorldToScreen(entity.Vertices[0]), vp.WorldToScreen(entity.Vertices[1]));
                break;
            case DrawingEntityKind.Polyline:
            case DrawingEntityKind.Dimension:
                if (entity.Kind == DrawingEntityKind.Dimension &&
                    string.Equals(entity.DimensionKind, "Angle", StringComparison.OrdinalIgnoreCase) &&
                    entity.Vertices.Count >= 3)
                {
                    Point a = vp.WorldToScreen(entity.Vertices[0]);
                    Point v = vp.WorldToScreen(entity.Vertices[1]);
                    Point b = vp.WorldToScreen(entity.Vertices[2]);
                    context.DrawLine(pen, v, a);
                    context.DrawLine(pen, v, b);
                    string atxt = entity.Text ?? "";
                    var aft = new FormattedText(atxt, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"), 11, Brushes.White);
                    context.DrawText(aft, new Point(v.X + 6, v.Y - 16));
                }
                else
                {
                    DrawPolyline(context, vp, entity.Vertices, pen, false);
                    if (entity.Kind == DrawingEntityKind.Dimension && entity.Vertices.Count >= 2)
                    {
                        double len = DrawingGeometry.Distance(entity.Vertices[0], entity.Vertices[1]);
                        Point mid = vp.WorldToScreen(DrawingGeometry.Midpoint(entity.Vertices[0], entity.Vertices[1]));
                        string txt = entity.Text ?? $"{len:0.000} m";
                        var ft = new FormattedText(txt, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                            new Typeface("Segoe UI"), 11, Brushes.White);
                        context.DrawText(ft, new Point(mid.X + 4, mid.Y - 14));
                    }
                }
                break;
            case DrawingEntityKind.Polygon:
            case DrawingEntityKind.Rectangle:
                DrawPolygon(context, vp, entity.Vertices, pen, style);
                if (DrawingSzafurService.IsSzafur(entity))
                    DrawSzafurHatch(context, vp, entity, selected);
                break;
            case DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double radius:
            {
                Point c = vp.WorldToScreen(entity.Vertices[0]);
                double pr = radius / vp.MetersPerPixel;
                IBrush? fill = style.FillEnabled ? BrushFrom(style.FillColor) : null;
                context.DrawEllipse(fill, pen, c, pr, pr);
                break;
            }
            case DrawingEntityKind.Arc when entity.Vertices.Count >= 1 && entity.Radius is double ar:
                DrawArc(context, vp, entity.Vertices[0], ar, entity.StartAngleDeg ?? 0, entity.EndAngleDeg ?? 90, pen);
                break;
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

    private static void DrawSymbolGlyph(
        DrawingContext context, Point s, string glyph, IPen pen, IBrush brush, double sizePx, double rotationDeg)
    {
        double half = sizePx / 2;
        switch (glyph)
        {
            case "NorthArrow":
            {
                var tip = new Point(s.X, s.Y - sizePx);
                var left = new Point(s.X - half * 0.6, s.Y + half * 0.3);
                var right = new Point(s.X + half * 0.6, s.Y + half * 0.3);
                context.DrawLine(pen, tip, left);
                context.DrawLine(pen, tip, right);
                context.DrawLine(pen, left, right);
                context.DrawLine(pen, new Point(s.X, s.Y + half * 0.3), new Point(s.X, s.Y + sizePx * 0.7));
                var n = new FormattedText("N", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), Math.Max(9, sizePx * 0.35), brush);
                context.DrawText(n, new Point(s.X - n.Width / 2, tip.Y - n.Height - 2));
                break;
            }
            case "Cross":
                context.DrawLine(pen, new Point(s.X - half, s.Y), new Point(s.X + half, s.Y));
                context.DrawLine(pen, new Point(s.X, s.Y - half), new Point(s.X, s.Y + half));
                break;
            case "Triangle":
            {
                var tip = new Point(s.X, s.Y - half);
                var left = new Point(s.X - half, s.Y + half);
                var right = new Point(s.X + half, s.Y + half);
                context.DrawLine(pen, tip, left);
                context.DrawLine(pen, left, right);
                context.DrawLine(pen, right, tip);
                break;
            }
            case "Square":
                context.DrawRectangle(null, pen, new Rect(s.X - half, s.Y - half, sizePx, sizePx));
                break;
            case "Diamond":
            {
                var top = new Point(s.X, s.Y - half);
                var right = new Point(s.X + half, s.Y);
                var bottom = new Point(s.X, s.Y + half);
                var left = new Point(s.X - half, s.Y);
                context.DrawLine(pen, top, right);
                context.DrawLine(pen, right, bottom);
                context.DrawLine(pen, bottom, left);
                context.DrawLine(pen, left, top);
                break;
            }
            default:
                context.DrawEllipse(null, pen, s, half, half);
                break;
        }

        _ = rotationDeg; // reserved for future oriented symbols
    }

    private static void DrawParcel(DrawingContext context, MapViewport vp, DrawingParcel parcel, DrawingStyle style)
    {
        var pen = new Pen(BrushFrom(style.StrokeColor), style.StrokeWidth);
        DrawPolygon(context, vp, parcel.Vertices, pen, style);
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
            new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), 12, Brushes.White);
        context.DrawText(ft, new Point(s.X - ft.Width / 2, s.Y - ft.Height / 2));
    }

    private static void DrawPolyline(DrawingContext context, MapViewport vp, IReadOnlyList<MapVertex> verts, IPen pen, bool closed)
    {
        if (verts.Count < 2) return;
        for (int i = 1; i < verts.Count; i++)
            context.DrawLine(pen, vp.WorldToScreen(verts[i - 1]), vp.WorldToScreen(verts[i]));
        if (closed && verts.Count >= 3)
            context.DrawLine(pen, vp.WorldToScreen(verts[^1]), vp.WorldToScreen(verts[0]));
    }

    private static void DrawPolygon(DrawingContext context, MapViewport vp, IReadOnlyList<MapVertex> verts, IPen pen, DrawingStyle style)
    {
        if (verts.Count < 2) return;
        var geo = new StreamGeometry();
        using (StreamGeometryContext ctx = geo.Open())
        {
            ctx.BeginFigure(vp.WorldToScreen(verts[0]), style.FillEnabled);
            for (int i = 1; i < verts.Count; i++)
                ctx.LineTo(vp.WorldToScreen(verts[i]));
            ctx.EndFigure(true);
        }

        context.DrawGeometry(style.FillEnabled ? BrushFrom(style.FillColor) : null, pen, geo);
    }

    private static void DrawSzafurHatch(
        DrawingContext context, MapViewport vp, DrawingEntity entity, bool selected)
    {
        SzafurPattern pattern = DrawingSzafurService.GetPattern(entity);
        if (pattern == SzafurPattern.Solid)
        {
            var geo = new StreamGeometry();
            using (StreamGeometryContext ctx = geo.Open())
            {
                ctx.BeginFigure(vp.WorldToScreen(entity.Vertices[0]), true);
                for (int i = 1; i < entity.Vertices.Count; i++)
                    ctx.LineTo(vp.WorldToScreen(entity.Vertices[i]));
                ctx.EndFigure(true);
            }

            context.DrawGeometry(
                new SolidColorBrush(Color.FromArgb(90, 176, 190, 197)),
                null,
                geo);
            return;
        }

        double spacing = Math.Max(1.2, vp.MetersPerPixel * 10);
        var hatchPen = new Pen(
            selected ? Brushes.Orange : new SolidColorBrush(Color.Parse("#90A4AE")),
            selected ? 1.4 : 1.0);
        foreach ((MapVertex a, MapVertex b) in DrawingSzafurService.EnumerateHatchSegments(
                     entity.Vertices, pattern, spacing))
            context.DrawLine(hatchPen, vp.WorldToScreen(a), vp.WorldToScreen(b));
    }

    private static void DrawSzafurGrips(DrawingContext context, MapViewport vp, RysowanieViewModel vm)
    {
        if (vm.ToolMode is not (MapToolMode.EditSzafurShape or MapToolMode.Select))
            return;

        bool editMode = vm.ToolMode == MapToolMode.EditSzafurShape;
        foreach (MapVertex grip in vm.GetShapeEditGrips())
        {
            Point s = vp.WorldToScreen(grip);
            double r = editMode ? 5 : 3.5;
            context.DrawEllipse(
                editMode ? Brushes.Orange : new SolidColorBrush(Color.Parse("#FFB74D")),
                new Pen(Brushes.White, 1),
                s, r, r);
        }
    }

    private static void DrawArc(DrawingContext context, MapViewport vp, MapVertex center, double radius,
        double startDeg, double endDeg, IPen pen)
    {
        double start = startDeg;
        double end = endDeg;
        if (end < start) end += 360;
        int steps = Math.Max(16, (int)((end - start) / 4));
        Point? prev = null;
        for (int i = 0; i <= steps; i++)
        {
            double a = (start + (end - start) * i / steps) * Math.PI / 180.0;
            var w = new MapVertex(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a));
            Point s = vp.WorldToScreen(w);
            if (prev is Point p)
                context.DrawLine(pen, p, s);
            prev = s;
        }
    }

    private static void DrawRubberBand(DrawingContext context, MapViewport vp, RysowanieViewModel vm)
    {
        if (vm.RubberBandVertices.Count == 0) return;
        var pen = new Pen(Brushes.Yellow, 1) { DashStyle = DashStyle.Dash };
        var verts = new List<MapVertex>(vm.RubberBandVertices);
        if (vm.CursorWorld is MapVertex cursor)
            verts.Add(cursor);
        DrawPolyline(context, vp, verts, pen, vm.RubberBandClosed);
        if (vm.RubberBandRadius is double r && verts.Count >= 1)
        {
            Point c = vp.WorldToScreen(verts[0]);
            double pr = r / vp.MetersPerPixel;
            context.DrawEllipse(null, pen, c, pr, pr);
        }
    }

    private static void DrawSnapIndicator(DrawingContext context, MapViewport vp, RysowanieViewModel vm)
    {
        if (vm.LastSnap is not { Hit: true } snap) return;
        Point s = vp.WorldToScreen(snap.World);
        var pen = new Pen(Brushes.Cyan, 1.5);
        context.DrawRectangle(null, pen, new Rect(s.X - 6, s.Y - 6, 12, 12));
        var ft = new FormattedText(snap.Kind, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 10, Brushes.Cyan);
        context.DrawText(ft, new Point(s.X + 8, s.Y - 8));
    }

    private static void DrawSelectionBox(DrawingContext context, RysowanieViewModel vm)
    {
        if (vm.SelectionBox is not Rect r) return;
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 100, 180, 255)),
            new Pen(Brushes.DeepSkyBlue, 1), r);
    }

    private static void DrawScaleBar(DrawingContext context, MapViewport vp, RysowanieViewModel vm)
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
        _ = vm;
    }

    private static void DrawHud(DrawingContext context, RysowanieViewModel vm)
    {
        string crs = vm.Document.CrsCode;
        string tool = vm.ToolMode.ToString();
        string coords = vm.CursorWorld is MapVertex c
            ? $"X={c.X:0.000}  Y={c.Y:0.000}"
            : "";
        var ft = new FormattedText($"{crs}  |  {tool}  |  {coords}", CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.Gainsboro);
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

    private static IBrush BrushFrom(string color)
    {
        try { return new SolidColorBrush(Color.Parse(color)); }
        catch { return Brushes.White; }
    }
}
