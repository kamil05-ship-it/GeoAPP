using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Mapa powykonawcza (+ szafury) — kompozycja z Rysowania do Operatu.
/// </summary>
public static class OperatAsBuiltMapComposer
{
    public sealed class Result
    {
        public bool Success { get; set; }
        public string Summary { get; set; } = "";
        public string SvgPath { get; set; } = "";
        public string SectionBody { get; set; } = "";
        public int ParcelCount { get; set; }
        public int HatchCount { get; set; }
        public int EntityCount { get; set; }
    }

    public static Result Compose(
        DrawingDocument drawing,
        IReadOnlyList<SurveyPoint> points,
        string outputDirectory,
        string title,
        string crsCode,
        string scale,
        SzafurPattern defaultSzafur = SzafurPattern.Building)
    {
        Directory.CreateDirectory(outputDirectory);
        string safe = Sanitize(title);
        string svgPath = Path.Combine(outputDirectory, $"{safe}_mapa_powykonawcza.svg");

        // Apply szafury to as-built / inventory polygons if missing
        var hatch = DrawingSzafurService.ApplyToPolygons(drawing, defaultSzafur, layerNameContains: null);
        int hatchFromAttr = drawing.Entities.Count(e =>
            e.Attributes.ContainsKey("szafur") || e.Attributes.ContainsKey("szafurPatternId"));

        double minX = 0, minY = 0, maxX = 100, maxY = 100;
        var xs = new List<double>();
        var ys = new List<double>();
        foreach (var p in points)
        {
            if (TryParse(p.X, out double x) && TryParse(p.Y, out double y))
            {
                xs.Add(x); ys.Add(y);
            }
        }
        foreach (var e in drawing.Entities)
        foreach (var v in e.Vertices)
        {
            xs.Add(v.X); ys.Add(v.Y);
        }
        foreach (var parcel in drawing.Parcels)
        foreach (var v in parcel.Vertices)
        {
            xs.Add(v.X); ys.Add(v.Y);
        }
        if (xs.Count > 0)
        {
            minX = xs.Min(); maxX = xs.Max();
            minY = ys.Min(); maxY = ys.Max();
        }
        double pad = Math.Max(5, Math.Max(maxX - minX, maxY - minY) * 0.08);
        minX -= pad; maxX += pad; minY -= pad; maxY += pad;

        string svg = BuildSvg(title, crsCode, scale, drawing, points, minX, minY, maxX, maxY, defaultSzafur);
        File.WriteAllText(svgPath, svg, Encoding.UTF8);

        var body = new StringBuilder();
        body.AppendLine($"Mapa powykonawcza — {title}");
        body.AppendLine("[code:powykonawcza]");
        body.AppendLine($"CRS: {crsCode}");
        body.AppendLine($"Skala: {scale}");
        body.AppendLine($"Obiekty: {drawing.Entities.Count}");
        body.AppendLine($"Działki: {drawing.Parcels.Count}");
        body.AppendLine($"Punkty: {points.Count}");
        body.AppendLine($"Szafury: {hatch.AppliedCount} (attr={hatchFromAttr}) · wzorzec domyślny: {defaultSzafur}");
        body.AppendLine("Legenda: szafury budynków/nawierzchni · granice działek · punkty pomiarowe");

        return new Result
        {
            Success = true,
            Summary = $"Mapa powykonawcza: obj={drawing.Entities.Count}, działki={drawing.Parcels.Count}, szafury={hatch.AppliedCount}",
            SvgPath = svgPath,
            SectionBody = body.ToString(),
            ParcelCount = drawing.Parcels.Count,
            HatchCount = hatch.AppliedCount,
            EntityCount = drawing.Entities.Count
        };
    }

    public static Result ComposeAndAttach(
        OperatDocument doc,
        DrawingDocument drawing,
        IReadOnlyList<SurveyPoint> points,
        string outputDirectory,
        SzafurPattern defaultSzafur = SzafurPattern.Building)
    {
        var result = Compose(
            drawing, points, outputDirectory, doc.Title, doc.CrsName, doc.MapScale, defaultSzafur);
        var section = doc.Sections.FirstOrDefault(s =>
            s.Title.Contains("powykonawcz", StringComparison.OrdinalIgnoreCase));
        if (section is null)
        {
            section = new OperatSection
            {
                Title = "Mapa powykonawcza (+ szafury)",
                Body = result.SectionBody,
                Order = doc.Sections.Count + 1
            };
            doc.Sections.Add(section);
        }
        else section.Body = result.SectionBody;

        if (File.Exists(result.SvgPath))
            OperatComposer.AddAttachment(doc, result.SvgPath, "Mapa powykonawcza (SVG)");
        doc.UpdatedAt = DateTimeOffset.Now;
        return result;
    }

    private static string BuildSvg(
        string title, string crs, string scale,
        DrawingDocument drawing,
        IReadOnlyList<SurveyPoint> points,
        double minX, double minY, double maxX, double maxY,
        SzafurPattern defaultSzafur)
    {
        const int W = 1000, H = 750, M = 55;
        double sx = (W - 2.0 * M) / Math.Max(1e-6, maxX - minX);
        double sy = (H - 2.0 * M) / Math.Max(1e-6, maxY - minY);
        double s = Math.Min(sx, sy);
        double Tx(double x) => (x - minX) * s + M;
        double Ty(double y) => H - ((y - minY) * s + M);

        var sb = new StringBuilder();
        sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{W}\" height=\"{H}\" viewBox=\"0 0 {W} {H}\">");
        sb.AppendLine("<rect width=\"100%\" height=\"100%\" fill=\"#fafafa\"/>");
        sb.Append(DrawingSzafurService.BuildSvgPatternDefs());
        sb.AppendLine($"<text x=\"{M}\" y=\"24\" font-family=\"sans-serif\" font-size=\"16\" font-weight=\"bold\">Mapa powykonawcza — {Esc(title)}</text>");
        sb.AppendLine($"<text x=\"{M}\" y=\"42\" font-family=\"sans-serif\" font-size=\"11\" fill=\"#555\">CRS: {Esc(crs)} · {Esc(scale)}</text>");
        sb.AppendLine($"<rect x=\"{M}\" y=\"{M}\" width=\"{W - 2 * M}\" height=\"{H - 2 * M}\" fill=\"none\" stroke=\"#222\"/>");

        foreach (var parcel in drawing.Parcels.Where(p => p.Vertices.Count >= 3))
        {
            sb.AppendLine(DrawingSzafurService.PolygonFillSvg(
                parcel.Vertices, SzafurPattern.Diagonal45, Tx, Ty, "#1b5e20", 1.4));
            double cx = parcel.Vertices.Average(v => v.X);
            double cy = parcel.Vertices.Average(v => v.Y);
            sb.AppendLine($"<text x=\"{Inv(Tx(cx))}\" y=\"{Inv(Ty(cy))}\" text-anchor=\"middle\" font-size=\"11\" fill=\"#1b5e20\">{Esc(parcel.Number)}</text>");
        }

        foreach (var e in drawing.Entities.Where(x =>
                     x.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle && x.Vertices.Count >= 3))
        {
            SzafurPattern pat = defaultSzafur;
            if (e.Attributes.TryGetValue("szafur", out var sn))
                pat = DrawingSzafurService.ParsePattern(sn);
            sb.AppendLine(DrawingSzafurService.PolygonFillSvg(e.Vertices, pat, Tx, Ty));
        }

        foreach (var e in drawing.Entities.Where(x =>
                     x.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline && x.Vertices.Count >= 2))
        {
            var d = new StringBuilder("M");
            for (int i = 0; i < e.Vertices.Count; i++)
            {
                d.Append(i == 0 ? "" : " L");
                d.Append($"{Inv(Tx(e.Vertices[i].X))} {Inv(Ty(e.Vertices[i].Y))}");
            }
            sb.AppendLine($"<path d=\"{d}\" fill=\"none\" stroke=\"#e65100\" stroke-width=\"1.5\"/>");
        }

        foreach (var p in points)
        {
            if (!TryParse(p.X, out double x) || !TryParse(p.Y, out double y)) continue;
            sb.AppendLine($"<circle cx=\"{Inv(Tx(x))}\" cy=\"{Inv(Ty(y))}\" r=\"3.5\" fill=\"#0d47a1\"/>");
            sb.AppendLine($"<text x=\"{Inv(Tx(x) + 5)}\" y=\"{Inv(Ty(y) - 5)}\" font-size=\"10\" fill=\"#0d47a1\">{Esc(p.Number ?? "")}</text>");
        }

        sb.AppendLine("<text x=\"55\" y=\"735\" font-size=\"11\" fill=\"#444\">szafury · działki · sieci · punkty (ewMAPA-like lite)</text>");
        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static bool TryParse(string? s, out double v) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ||
        double.TryParse(s, NumberStyles.Float, CultureInfo.GetCultureInfo("pl-PL"), out v);

    private static string Inv(double v) => v.ToString("F2", CultureInfo.InvariantCulture);
    private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string Sanitize(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name)
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        return sb.Length == 0 ? "powykonawcza" : sb.ToString();
    }
}
