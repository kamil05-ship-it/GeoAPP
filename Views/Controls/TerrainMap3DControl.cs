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

/// <summary>Mapa 3D: teren z DEM, wektory na wysokości, orbita kamery.</summary>
public sealed class TerrainMap3DControl : Control
{
    private Point? _last;
    private bool _orbiting;
    private double _yaw = 0.7;
    private double _pitch = 0.85;
    private double _distance = 2.4;

    public TerrainMap3DControl()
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

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        _orbiting = true;
        _last = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (!_orbiting || _last is not Point start) return;
        Point p = e.GetPosition(this);
        _yaw += (p.X - start.X) * 0.01;
        _pitch = Math.Clamp(_pitch + (p.Y - start.Y) * 0.01, 0.15, 1.45);
        _last = p;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _orbiting = false;
        _last = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        _distance = Math.Clamp(_distance * (e.Delta.Y > 0 ? 0.9 : 1.12), 0.6, 8);
        InvalidateVisual();
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#0E1620")), new Rect(Bounds.Size));
        var vm = Vm;
        if (vm is null) return;

        HeightGrid? dem = vm.LastDem;
        if (dem is null || dem.Columns < 2 || dem.Rows < 2)
        {
            var hint = new FormattedText("Mapa 3D: zbuduj albo wczytaj DEM.", CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, Brushes.Gainsboro);
            context.DrawText(hint, new Point(16, 16));
            return;
        }

        double cx = dem.OriginX + (dem.Columns - 1) * dem.CellSize * 0.5;
        double cy = dem.OriginY + (dem.Rows - 1) * dem.CellSize * 0.5;
        double span = Math.Max((dem.Columns - 1) * dem.CellSize, (dem.Rows - 1) * dem.CellSize);
        span = Math.Max(span, 1);
        double zScale = vm.TerrainExaggeration;
        double zMid = (dem.MinH + dem.MaxH) * 0.5;

        int stepC = Math.Max(1, dem.Columns / 72);
        int stepR = Math.Max(1, dem.Rows / 72);
        var tris = new List<(Point A, Point B, Point C, double Depth, Color Color)>();

        Color Shade(int r, int c)
        {
            double h = dem.HasValue[r, c] ? dem.Values[r, c] : dem.MinH;
            string hex = LayerDisplayService.ColorForGraduated(h, dem.MinH, dem.MaxH);
            Color baseColor = Color.Parse(hex);
            double light = 0.55;
            if (r + 1 < dem.Rows && c + 1 < dem.Columns && dem.HasValue[r, c] && dem.HasValue[r, c + 1] && dem.HasValue[r + 1, c])
            {
                double dzdx = (dem.Values[r, c + 1] - dem.Values[r, c]) / Math.Max(dem.CellSize, 1e-6);
                double dzdy = (dem.Values[r + 1, c] - dem.Values[r, c]) / Math.Max(dem.CellSize, 1e-6);
                double nx = -dzdx, ny = -dzdy, nz = 1;
                double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                light = Math.Clamp(0.35 + 0.65 * ((nx * 0.4 + ny * 0.3 + nz * 0.85) / len), 0.2, 1);
            }

            return Color.FromRgb(
                (byte)Math.Clamp(baseColor.R * light, 0, 255),
                (byte)Math.Clamp(baseColor.G * light, 0, 255),
                (byte)Math.Clamp(baseColor.B * light, 0, 255));
        }

        (Point Screen, double Depth) Project(double x, double y, double z)
        {
            double px = (x - cx) / span;
            double py = (y - cy) / span;
            double pz = ((z - zMid) * zScale) / span;
            double cosY = Math.Cos(_yaw), sinY = Math.Sin(_yaw);
            double x1 = px * cosY - py * sinY;
            double y1 = px * sinY + py * cosY;
            double cosP = Math.Cos(_pitch), sinP = Math.Sin(_pitch);
            double y2 = y1 * cosP - pz * sinP;
            double z2 = y1 * sinP + pz * cosP;
            double camZ = z2 + _distance;
            double f = 1.15 / Math.Max(0.2, camZ);
            double sx = Bounds.Width * 0.5 + x1 * f * Bounds.Width * 0.9;
            double sy = Bounds.Height * 0.55 - y2 * f * Bounds.Height * 0.9;
            return (new Point(sx, sy), camZ);
        }

        double HeightAt(int r, int c) => dem.HasValue[r, c] ? dem.Values[r, c] : dem.MinH;

        for (int r = 0; r < dem.Rows - stepR; r += stepR)
        for (int c = 0; c < dem.Columns - stepC; c += stepC)
        {
            int r2 = Math.Min(dem.Rows - 1, r + stepR);
            int c2 = Math.Min(dem.Columns - 1, c + stepC);
            double x0 = dem.OriginX + c * dem.CellSize;
            double y0 = dem.OriginY + r * dem.CellSize;
            double x1 = dem.OriginX + c2 * dem.CellSize;
            double y1 = dem.OriginY + r2 * dem.CellSize;
            var p00 = Project(x0, y0, HeightAt(r, c));
            var p10 = Project(x1, y0, HeightAt(r, c2));
            var p01 = Project(x0, y1, HeightAt(r2, c));
            var p11 = Project(x1, y1, HeightAt(r2, c2));
            Color col = Shade(r, c);
            tris.Add((p00.Screen, p10.Screen, p11.Screen, (p00.Depth + p10.Depth + p11.Depth) / 3, col));
            tris.Add((p00.Screen, p11.Screen, p01.Screen, (p00.Depth + p11.Depth + p01.Depth) / 3, col));
        }

        tris.Sort((a, b) => b.Depth.CompareTo(a.Depth));
        foreach (var t in tris)
        {
            var geo = new StreamGeometry();
            using (StreamGeometryContext ctx = geo.Open())
            {
                ctx.BeginFigure(t.A, true);
                ctx.LineTo(t.B);
                ctx.LineTo(t.C);
                ctx.EndFigure(true);
            }

            context.DrawGeometry(new SolidColorBrush(t.Color), new Pen(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), 0.4), geo);
        }

        foreach (DrawingLayer layer in vm.OrderedVisibleLayers())
        {
            foreach (DrawingEntity entity in vm.Document.Entities)
            {
                if (entity.LayerId != layer.Id || entity.Vertices.Count == 0) continue;
                DrawingStyle style = LayerDisplayService.ResolveStyle(layer, entity);
                var pen = new Pen(BrushFrom(style.StrokeColor), Math.Max(1.2, style.StrokeWidth));
                Point? prev = null;
                foreach (MapVertex v in entity.Vertices)
                {
                    double h = dem.MinH;
                    if (dem.TrySample(v.X, v.Y, out double sampled)) h = sampled;
                    var pr = Project(v.X, v.Y, h + 0.4);
                    if (prev is Point pv)
                        context.DrawLine(pen, pv, pr.Screen);
                    prev = pr.Screen;
                }
            }
        }

        var hud = new FormattedText(
            $"Mapa 3D  ·  skala pionowa {zScale:0.##}×  ·  H {dem.MinH:0.##}…{dem.MaxH:0.##}",
            CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.Gainsboro);
        context.DrawText(hud, new Point(12, 10));
    }

    private static IBrush BrushFrom(string color)
    {
        try { return new SolidColorBrush(Color.Parse(color)); }
        catch { return Brushes.White; }
    }
}
