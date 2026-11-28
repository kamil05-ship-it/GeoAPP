using System;
using Avalonia;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Rzut mapowy: oś pozioma = Y (wschód), oś pionowa = X (północ w górę).
/// </summary>
public sealed class MapViewport
{
    public double CenterX { get; private set; } = 500000;
    public double CenterY { get; private set; } = 650000;
    public double MetersPerPixel { get; private set; } = 1.0;
    public double PixelWidth { get; private set; } = 800;
    public double PixelHeight { get; private set; } = 600;

    public void SetPixelSize(double width, double height)
    {
        PixelWidth = Math.Max(1, width);
        PixelHeight = Math.Max(1, height);
    }

    public void SetView(double centerX, double centerY, double metersPerPixel)
    {
        CenterX = centerX;
        CenterY = centerY;
        MetersPerPixel = Math.Clamp(metersPerPixel, 0.001, 1e6);
    }

    public Point WorldToScreen(double x, double y)
    {
        double sx = PixelWidth * 0.5 + (y - CenterY) / MetersPerPixel;
        double sy = PixelHeight * 0.5 - (x - CenterX) / MetersPerPixel;
        return new Point(sx, sy);
    }

    public Point WorldToScreen(MapVertex v) => WorldToScreen(v.X, v.Y);

    public MapVertex ScreenToWorld(double sx, double sy)
    {
        double y = CenterY + (sx - PixelWidth * 0.5) * MetersPerPixel;
        double x = CenterX - (sy - PixelHeight * 0.5) * MetersPerPixel;
        return new MapVertex(x, y);
    }

    public MapVertex ScreenToWorld(Point p) => ScreenToWorld(p.X, p.Y);

    public void PanPixels(double dx, double dy)
    {
        CenterY -= dx * MetersPerPixel;
        CenterX += dy * MetersPerPixel;
    }

    public void ZoomAt(double factor, double focusSx, double focusSy)
    {
        MapVertex before = ScreenToWorld(focusSx, focusSy);
        MetersPerPixel = Math.Clamp(MetersPerPixel * factor, 0.001, 1e6);
        MapVertex after = ScreenToWorld(focusSx, focusSy);
        CenterX += before.X - after.X;
        CenterY += before.Y - after.Y;
    }

    public void FitToExtent(double minX, double minY, double maxX, double maxY, double paddingFraction = 0.08)
    {
        if (!double.IsFinite(minX) || !double.IsFinite(minY) || !double.IsFinite(maxX) || !double.IsFinite(maxY))
            return;

        if (Math.Abs(maxX - minX) < 1e-9 && Math.Abs(maxY - minY) < 1e-9)
        {
            CenterX = minX;
            CenterY = minY;
            MetersPerPixel = 0.5;
            return;
        }

        double width = Math.Max(1e-6, maxY - minY);
        double height = Math.Max(1e-6, maxX - minX);
        double pad = 1.0 + Math.Max(0, paddingFraction) * 2;
        double mppX = (height * pad) / PixelHeight;
        double mppY = (width * pad) / PixelWidth;
        MetersPerPixel = Math.Max(mppX, mppY);
        CenterX = (minX + maxX) * 0.5;
        CenterY = (minY + maxY) * 0.5;
    }

    public double ScreenScaleDenominator(double dpi = 96)
    {
        // 1" = 0.0254 m → meters on ground for 1 screen meter ≈ MetersPerPixel * dpi / 0.0254
        return MetersPerPixel * dpi / 0.0254;
    }

    public (double MinX, double MinY, double MaxX, double MaxY) GetWorldExtent()
    {
        MapVertex tl = ScreenToWorld(0, 0);
        MapVertex br = ScreenToWorld(PixelWidth, PixelHeight);
        return (
            Math.Min(tl.X, br.X),
            Math.Min(tl.Y, br.Y),
            Math.Max(tl.X, br.X),
            Math.Max(tl.Y, br.Y));
    }
}
