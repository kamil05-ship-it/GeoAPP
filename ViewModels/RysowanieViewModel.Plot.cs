using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media.Imaging;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    public Bitmap RenderMapBitmap(int width, int height)
    {
        double oldW = Viewport.PixelWidth;
        double oldH = Viewport.PixelHeight;
        Viewport.SetPixelSize(width, height);
        var pixelSize = new PixelSize(width, height);
        var dpi = new Vector(96, 96);
        var rtb = new RenderTargetBitmap(pixelSize, dpi);
        // Rendering is done by MapCanvasControl; for export we draw a simplified bitmap via a temporary visual size.
        // Caller should prefer capturing from the live control when available.
        using (var ctx = rtb.CreateDrawingContext(true))
        {
            // green background fallback
            ctx.FillRectangle(new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#1E2D24")),
                new Rect(0, 0, width, height));
        }

        Viewport.SetPixelSize(oldW, oldH);
        return rtb;
    }

    public void ExportMapPngFromBitmap(string path, Bitmap bitmap)
    {
        MapPlotExporter.ExportPng(path, bitmap);
        StatusMessage = $"Eksport PNG: {path}";
    }

    public void ExportMapSvg(string path, int width, int height)
    {
        MapPlotExporter.ExportSvg(
            path, width, height, PlotTitle, Viewport.ScreenScaleDenominator(),
            Document, Viewport, ProjectPointVertices());
        StatusMessage = $"Eksport SVG: {path}";
    }

    public void ExportMapPdfFromPng(string path, byte[] pngBytes)
    {
        var legend = Document.Layers.Where(l => l.IsVisible && !l.IsProjectPointsLayer)
            .Select(l => (l.Name, l.Style.StrokeColor))
            .ToList();
        MapPlotExporter.ExportPdf(path, pngBytes, new MapPlotExporter.PlotOptions(
            PlotPaper,
            PlotOrientation,
            PlotTitle,
            Document.CrsCode,
            Viewport.ScreenScaleDenominator(),
            ShowLegend: true,
            ShowNorthArrow: true,
            ShowScaleBar: true,
            legend));
        StatusMessage = $"Eksport PDF: {path}";
    }

    public Func<Bitmap?>? CaptureMapBitmap { get; set; }

    public void ExportUsingCapture(string path, string format)
    {
        Bitmap? bmp = CaptureMapBitmap?.Invoke();
        if (bmp is null)
            throw new InvalidOperationException("Brak podglądu mapy do eksportu.");

        string ext = format.ToUpperInvariant();
        if (ext == "PNG")
        {
            ExportMapPngFromBitmap(path, bmp);
            return;
        }

        if (ext == "SVG")
        {
            ExportMapSvg(path, bmp.PixelSize.Width, bmp.PixelSize.Height);
            return;
        }

        if (ext == "PDF")
        {
            using var ms = new MemoryStream();
            bmp.Save(ms);
            ExportMapPdfFromPng(path, ms.ToArray());
            return;
        }

        throw new NotSupportedException($"Format {format} nieobsługiwany.");
    }
}
