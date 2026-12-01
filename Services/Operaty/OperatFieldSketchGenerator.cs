using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using SkiaSharp;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Automatyczny szkic polowy z punktów projektu + działek / poligonów.
/// Ramka, opis, siatka, etykiety, legenda minimalna → SVG (+ opcjonalnie PNG).
/// </summary>
public static class OperatFieldSketchGenerator
{
    public sealed class SketchResult
    {
        public string SvgPath { get; set; } = "";
        public string? PngPath { get; set; }
        public string SectionBody { get; set; } = "";
        public int PointCount { get; set; }
        public int ParcelCount { get; set; }
        public double ScaleDenominator { get; set; }
        public string CrsCode { get; set; } = "";
    }

    public static SketchResult Generate(
        IReadOnlyList<SurveyPoint> points,
        DrawingDocument drawing,
        string outputDirectory,
        string title,
        string crsCode,
        double? preferredScaleDenom = null)
    {
        Directory.CreateDirectory(outputDirectory);
        string safe = Sanitize(title);
        string svgPath = Path.Combine(outputDirectory, $"{safe}_szkic_polowy.svg");
        string pngPath = Path.Combine(outputDirectory, $"{safe}_szkic_polowy.png");

        var coords = new List<(string Label, double X, double Y, string Code)>();
        foreach (SurveyPoint p in points)
        {
            if (!TryParse(p.X, out double x) || !TryParse(p.Y, out double y))
                continue;
            coords.Add((p.Number ?? "?", x, y, p.Code ?? ""));
        }

        var parcels = new List<(string Label, List<(double X, double Y)> Ring)>();
        foreach (DrawingParcel parcel in drawing.Parcels)
        {
            if (parcel.Vertices.Count < 3) continue;
            parcels.Add((parcel.Number ?? "dz", parcel.Vertices.Select(v => (v.X, v.Y)).ToList()));
        }

        foreach (DrawingEntity e in drawing.Entities.Where(x =>
                     x.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle))
        {
            if (e.Vertices.Count < 3) continue;
            string layer = drawing.Layers.FirstOrDefault(l => l.Id == e.LayerId)?.Name ?? "poligon";
            parcels.Add((e.Text ?? layer, e.Vertices.Select(v => (v.X, v.Y)).ToList()));
        }

        if (coords.Count == 0 && parcels.Count == 0)
        {
            // Minimal empty sketch frame
            string emptySvg = BuildSvg(title, crsCode, 500, Array.Empty<(string, double, double, string)>(),
                Array.Empty<(string, List<(double, double)>)>(), 500, 0, 0, 100, 100);
            File.WriteAllText(svgPath, emptySvg, Encoding.UTF8);
            return new SketchResult
            {
                SvgPath = svgPath,
                SectionBody = "Szkic polowy: brak punktów i działek w projekcie — wygenerowano pustą ramkę.",
                ScaleDenominator = 500,
                CrsCode = crsCode
            };
        }

        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        void Acc(double x, double y)
        {
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }
        foreach (var c in coords) Acc(c.X, c.Y);
        foreach (var p in parcels)
            foreach (var v in p.Ring) Acc(v.X, v.Y);

        double spanX = Math.Max(maxX - minX, 1);
        double spanY = Math.Max(maxY - minY, 1);
        double pad = Math.Max(spanX, spanY) * 0.12;
        minX -= pad; minY -= pad; maxX += pad; maxY += pad;
        spanX = maxX - minX;
        spanY = maxY - minY;

        double scaleDenom = preferredScaleDenom ?? NiceScale(Math.Max(spanX, spanY), paperMeters: 0.18);
        string svg = BuildSvg(title, crsCode, scaleDenom, coords, parcels, drawing.GridSpacingMeters,
            minX, minY, spanX, spanY);
        File.WriteAllText(svgPath, svg, Encoding.UTF8);

        string? writtenPng = null;
        try
        {
            RenderPng(pngPath, title, crsCode, scaleDenom, coords, parcels, drawing.GridSpacingMeters,
                minX, minY, spanX, spanY);
            writtenPng = pngPath;
        }
        catch
        {
            // PNG opcjonalny — SVG wystarczy jako załącznik
        }

        var body = new StringBuilder();
        body.AppendLine($"Szkic polowy (auto) — {title}");
        body.AppendLine($"[code:szkic]");
        body.AppendLine($"CRS: {crsCode}");
        body.AppendLine($"Skala orientacyjna: 1:{scaleDenom:0}");
        body.AppendLine($"Punkty: {coords.Count}");
        body.AppendLine($"Działki/poligony: {parcels.Count}");
        body.AppendLine($"Zakres: X={minX:F2}…{maxX:F2}  Y={minY:F2}…{maxY:F2}");
        body.AppendLine($"Plik: {Path.GetFileName(svgPath)}");
        body.AppendLine("Edycja ręczna: dołącz poprawiony SVG/PDF jako załącznik.");

        return new SketchResult
        {
            SvgPath = svgPath,
            PngPath = writtenPng,
            SectionBody = body.ToString(),
            PointCount = coords.Count,
            ParcelCount = parcels.Count,
            ScaleDenominator = scaleDenom,
            CrsCode = crsCode
        };
    }

    /// <summary>Generuje szkic i wstawia do operatu (sekcja + załączniki).</summary>
    public static SketchResult GenerateAndAttach(
        OperatDocument doc,
        IReadOnlyList<SurveyPoint> points,
        DrawingDocument drawing,
        string outputDirectory)
    {
        string crs = !string.IsNullOrWhiteSpace(doc.CrsName) ? doc.CrsName :
            (!string.IsNullOrWhiteSpace(drawing.CrsCode) ? drawing.CrsCode : "PL-2000");
        SketchResult sketch = Generate(points, drawing, outputDirectory, doc.Title, crs);

        UpsertSketchSection(doc, sketch.SectionBody);
        if (!doc.PackageItemCodes.Contains("SZKIC", StringComparer.OrdinalIgnoreCase))
            doc.PackageItemCodes.Add("SZKIC");

        OperatComposer.AddAttachment(doc, sketch.SvgPath, "Szkic polowy (SVG auto)");
        if (!string.IsNullOrWhiteSpace(sketch.PngPath) && File.Exists(sketch.PngPath))
            OperatComposer.AddAttachment(doc, sketch.PngPath, "Szkic polowy (PNG auto)");

        if (!string.IsNullOrWhiteSpace(doc.MapScale) && doc.MapScale.Contains(':'))
        {
            // keep
        }
        else
        {
            doc.MapScale = $"1:{sketch.ScaleDenominator:0}";
        }

        return sketch;
    }

    private static void UpsertSketchSection(OperatDocument doc, string body)
    {
        OperatSection? s = doc.Sections.FirstOrDefault(x =>
            x.Title.Contains("szkic", StringComparison.OrdinalIgnoreCase));
        if (s is null)
        {
            s = new OperatSection
            {
                Title = "Szkic polowy (auto)",
                Order = doc.Sections.Count + 1
            };
            doc.Sections.Add(s);
        }
        s.Body = body;
    }

    private static string BuildSvg(
        string title,
        string crs,
        double scaleDenom,
        IReadOnlyList<(string Label, double X, double Y, string Code)> points,
        IReadOnlyList<(string Label, List<(double X, double Y)> Ring)> parcels,
        double gridSpacing,
        double minX, double minY, double spanX, double spanY)
    {
        const int W = 900;
        const int H = 700;
        const int margin = 50;
        const int footer = 70;
        int mapW = W - margin * 2;
        int mapH = H - margin - footer;

        double ScaleX(double x) => margin + (x - minX) / spanX * mapW;
        // Y geodezyjne rośnie w górę mapy; SVG Y w dół
        double ScaleY(double y) => margin + mapH - (y - minY) / spanY * mapH;

        var sb = new StringBuilder();
        sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{W}\" height=\"{H}\" viewBox=\"0 0 {W} {H}\">");
        sb.AppendLine("<rect width=\"100%\" height=\"100%\" fill=\"#FAFAFA\"/>");
        sb.AppendLine($"<rect x=\"{margin}\" y=\"{margin}\" width=\"{mapW}\" height=\"{mapH}\" fill=\"#FFFFFF\" stroke=\"#212121\" stroke-width=\"2\"/>");

        // Siatka
        double step = gridSpacing > 0 ? gridSpacing : NiceGrid(Math.Max(spanX, spanY));
        sb.AppendLine($"<!-- grid {step:0.##} m -->");
        for (double gx = Math.Ceiling(minX / step) * step; gx <= maxBound(minX, spanX); gx += step)
        {
            double sx = ScaleX(gx);
            sb.AppendLine($"<line x1=\"{F(sx)}\" y1=\"{margin}\" x2=\"{F(sx)}\" y2=\"{margin + mapH}\" stroke=\"#E0E0E0\" stroke-width=\"1\"/>");
        }
        for (double gy = Math.Ceiling(minY / step) * step; gy <= maxBound(minY, spanY); gy += step)
        {
            double sy = ScaleY(gy);
            sb.AppendLine($"<line x1=\"{margin}\" y1=\"{F(sy)}\" x2=\"{margin + mapW}\" y2=\"{F(sy)}\" stroke=\"#E0E0E0\" stroke-width=\"1\"/>");
        }

        // Działki
        foreach (var p in parcels)
        {
            if (p.Ring.Count < 2) continue;
            var pts = string.Join(" ", p.Ring.Select(v => $"{F(ScaleX(v.X))},{F(ScaleY(v.Y))}"));
            sb.AppendLine($"<polygon points=\"{pts}\" fill=\"#FFECB3\" fill-opacity=\"0.35\" stroke=\"#E65100\" stroke-width=\"1.5\"/>");
            double cx = p.Ring.Average(v => v.X);
            double cy = p.Ring.Average(v => v.Y);
            sb.AppendLine($"<text x=\"{F(ScaleX(cx))}\" y=\"{F(ScaleY(cy))}\" fill=\"#BF360C\" font-size=\"11\" text-anchor=\"middle\">{Esc(p.Label)}</text>");
        }

        // Punkty
        foreach (var p in points)
        {
            double sx = ScaleX(p.X);
            double sy = ScaleY(p.Y);
            sb.AppendLine($"<circle cx=\"{F(sx)}\" cy=\"{F(sy)}\" r=\"3.5\" fill=\"#1565C0\" stroke=\"#0D47A1\" stroke-width=\"1\"/>");
            sb.AppendLine($"<text x=\"{F(sx + 6)}\" y=\"{F(sy - 4)}\" fill=\"#0D47A1\" font-size=\"11\" font-family=\"sans-serif\">{Esc(p.Label)}</text>");
        }

        // North arrow
        double nx = margin + mapW - 28;
        double ny = margin + 36;
        sb.AppendLine($"<line x1=\"{F(nx)}\" y1=\"{F(ny + 18)}\" x2=\"{F(nx)}\" y2=\"{F(ny - 18)}\" stroke=\"#212121\" stroke-width=\"1.5\"/>");
        sb.AppendLine($"<polygon points=\"{F(nx)},{F(ny - 22)} {F(nx - 6)},{F(ny - 8)} {F(nx + 6)},{F(ny - 8)}\" fill=\"#212121\"/>");
        sb.AppendLine($"<text x=\"{F(nx)}\" y=\"{F(ny - 26)}\" text-anchor=\"middle\" font-size=\"12\" fill=\"#212121\">N</text>");

        // Tytuł / legenda / skala
        sb.AppendLine($"<text x=\"{margin}\" y=\"28\" fill=\"#212121\" font-size=\"16\" font-weight=\"bold\" font-family=\"sans-serif\">{Esc(title)} — szkic polowy</text>");
        sb.AppendLine($"<text x=\"{margin}\" y=\"{H - 42}\" fill=\"#424242\" font-size=\"12\">1:{scaleDenom:0}  |  {Esc(crs)}  |  siatka {step:0.##} m</text>");
        sb.AppendLine($"<text x=\"{margin}\" y=\"{H - 22}\" fill=\"#616161\" font-size=\"11\">Legenda: ● punkt  ▭ działka/poligon  · auto GeoAPP</text>");
        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static void RenderPng(
        string path,
        string title,
        string crs,
        double scaleDenom,
        IReadOnlyList<(string Label, double X, double Y, string Code)> points,
        IReadOnlyList<(string Label, List<(double X, double Y)> Ring)> parcels,
        double gridSpacing,
        double minX, double minY, double spanX, double spanY)
    {
        const int W = 900;
        const int H = 700;
        const int margin = 50;
        const int footer = 70;
        int mapW = W - margin * 2;
        int mapH = H - margin - footer;

        double ScaleX(double x) => margin + (x - minX) / spanX * mapW;
        double ScaleY(double y) => margin + mapH - (y - minY) / spanY * mapH;

        using var bmp = new SKBitmap(W, H);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(new SKColor(250, 250, 250));

        using var mapFill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
        using var mapStroke = new SKPaint { Color = new SKColor(33, 33, 33), Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = true };
        canvas.DrawRect(margin, margin, mapW, mapH, mapFill);
        canvas.DrawRect(margin, margin, mapW, mapH, mapStroke);

        double step = gridSpacing > 0 ? gridSpacing : NiceGrid(Math.Max(spanX, spanY));
        using var gridPaint = new SKPaint { Color = new SKColor(224, 224, 224), StrokeWidth = 1, Style = SKPaintStyle.Stroke };
        for (double gx = Math.Ceiling(minX / step) * step; gx <= maxBound(minX, spanX); gx += step)
            canvas.DrawLine((float)ScaleX(gx), margin, (float)ScaleX(gx), margin + mapH, gridPaint);
        for (double gy = Math.Ceiling(minY / step) * step; gy <= maxBound(minY, spanY); gy += step)
            canvas.DrawLine(margin, (float)ScaleY(gy), margin + mapW, (float)ScaleY(gy), gridPaint);

        using var parcelFill = new SKPaint { Color = new SKColor(255, 236, 179, 90), Style = SKPaintStyle.Fill, IsAntialias = true };
        using var parcelStroke = new SKPaint { Color = new SKColor(230, 81, 0), Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, IsAntialias = true };
        using var parcelText = new SKPaint { Color = new SKColor(191, 54, 12), IsAntialias = true };
        using var parcelFont = new SKFont(SKTypeface.Default, 11);
        foreach (var p in parcels)
        {
            if (p.Ring.Count < 2) continue;
            using var pathGeom = new SKPath();
            pathGeom.MoveTo((float)ScaleX(p.Ring[0].X), (float)ScaleY(p.Ring[0].Y));
            for (int i = 1; i < p.Ring.Count; i++)
                pathGeom.LineTo((float)ScaleX(p.Ring[i].X), (float)ScaleY(p.Ring[i].Y));
            pathGeom.Close();
            canvas.DrawPath(pathGeom, parcelFill);
            canvas.DrawPath(pathGeom, parcelStroke);
            float cx = (float)ScaleX(p.Ring.Average(v => v.X));
            float cy = (float)ScaleY(p.Ring.Average(v => v.Y));
            canvas.DrawText(p.Label ?? "", cx, cy, SKTextAlign.Left, parcelFont, parcelText);
        }

        using var ptFill = new SKPaint { Color = new SKColor(21, 101, 192), Style = SKPaintStyle.Fill, IsAntialias = true };
        using var ptText = new SKPaint { Color = new SKColor(13, 71, 161), IsAntialias = true };
        using var ptFont = new SKFont(SKTypeface.Default, 11);
        foreach (var p in points)
        {
            float sx = (float)ScaleX(p.X);
            float sy = (float)ScaleY(p.Y);
            canvas.DrawCircle(sx, sy, 3.5f, ptFill);
            canvas.DrawText(p.Label ?? "", sx + 6, sy - 4, SKTextAlign.Left, ptFont, ptText);
        }

        using var titlePaint = new SKPaint { Color = new SKColor(33, 33, 33), IsAntialias = true };
        using var titleFont = new SKFont(SKTypeface.Default, 16);
        using var footerPaint = new SKPaint { Color = new SKColor(66, 66, 66), IsAntialias = true };
        using var footerFont = new SKFont(SKTypeface.Default, 12);
        canvas.DrawText($"{title} — szkic polowy", margin, 28, SKTextAlign.Left, titleFont, titlePaint);
        canvas.DrawText($"1:{scaleDenom:0}  |  {crs}  |  siatka {step:0.##} m", margin, H - 42, SKTextAlign.Left, footerFont, footerPaint);

        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var fs = File.OpenWrite(path);
        data.SaveTo(fs);
    }

    private static double maxBound(double min, double span) => min + span;

    private static double NiceScale(double spanMeters, double paperMeters)
    {
        double raw = spanMeters / Math.Max(paperMeters, 0.05);
        double[] nice = [100, 200, 250, 500, 1000, 2000, 2500, 5000, 10000];
        foreach (double n in nice)
            if (n >= raw) return n;
        return Math.Ceiling(raw / 1000) * 1000;
    }

    private static double NiceGrid(double span)
    {
        double[] candidates = [1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500];
        double target = span / 8;
        foreach (double c in candidates)
            if (c >= target) return c;
        return 1000;
    }

    private static bool TryParse(string? s, out double v) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ||
        double.TryParse(s, NumberStyles.Float, CultureInfo.GetCultureInfo("pl-PL"), out v);

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Esc(string? t) =>
        (t ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string Sanitize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "operat";
        var invalid = Path.GetInvalidFileNameChars();
        return string.Concat(name.Trim().Select(c => invalid.Contains(c) || c == ' ' ? '_' : c));
    }
}
