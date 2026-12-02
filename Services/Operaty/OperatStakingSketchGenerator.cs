using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Szkic tyczenia: punkty projektowane + wektory tyczenia / osie → SVG + sekcja operatu.
/// </summary>
public static class OperatStakingSketchGenerator
{
    public sealed class Result
    {
        public bool Success { get; set; }
        public string Summary { get; set; } = "";
        public string SvgPath { get; set; } = "";
        public string SectionBody { get; set; } = "";
        public int DesignPointCount { get; set; }
        public int AxisCount { get; set; }
    }

    public static Result Generate(
        IReadOnlyList<SurveyPoint> points,
        DrawingDocument drawing,
        string outputDirectory,
        string title,
        string crsCode)
    {
        Directory.CreateDirectory(outputDirectory);
        string safe = Sanitize(title);
        string svgPath = Path.Combine(outputDirectory, $"{safe}_szkic_tyczenia.svg");

        var design = new List<(string Label, double X, double Y)>();
        foreach (var p in points)
        {
            if (!TryParse(p.X, out double x) || !TryParse(p.Y, out double y)) continue;
            string code = (p.Code ?? "").ToUpperInvariant();
            if (code.Contains("TYCZ") || code.Contains("PROJ") || code.Contains("OSN") ||
                code.Contains("PKT") || string.IsNullOrWhiteSpace(code))
                design.Add((p.Number ?? "?", x, y));
        }

        var axes = new List<(string Label, List<(double X, double Y)> Poly)>();
        foreach (var e in drawing.Entities.Where(x =>
                     x.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline))
        {
            if (e.Vertices.Count < 2) continue;
            string layer = drawing.Layers.FirstOrDefault(l => l.Id == e.LayerId)?.Name ?? "";
            bool isAxis = layer.Contains("tycz", StringComparison.OrdinalIgnoreCase) ||
                          layer.Contains("oś", StringComparison.OrdinalIgnoreCase) ||
                          layer.Contains("os ", StringComparison.OrdinalIgnoreCase) ||
                          (e.Text?.Contains("tycz", StringComparison.OrdinalIgnoreCase) ?? false) ||
                          (e.Attributes.TryGetValue("tyczenie", out var t) && t == "1");
            if (!isAxis && axes.Count >= 2) continue;
            if (!isAxis && design.Count > 0 && axes.Count == 0)
                isAxis = true; // first lines as axes for sparse drawings
            if (!isAxis) continue;
            axes.Add((e.Text ?? layer ?? "oś", e.Vertices.Select(v => (v.X, v.Y)).ToList()));
        }

        if (design.Count == 0 && drawing.Parcels.Count > 0)
        {
            // corners as staking targets
            foreach (var parcel in drawing.Parcels)
            {
                int i = 1;
                foreach (var v in parcel.Vertices)
                    design.Add(($"T{i++}", v.X, v.Y));
            }
        }

        double minX = 0, minY = 0, maxX = 100, maxY = 100;
        var all = design.Select(d => (d.X, d.Y))
            .Concat(axes.SelectMany(a => a.Poly))
            .ToList();
        if (all.Count > 0)
        {
            minX = all.Min(p => p.X); maxX = all.Max(p => p.X);
            minY = all.Min(p => p.Y); maxY = all.Max(p => p.Y);
        }
        double pad = Math.Max(5, Math.Max(maxX - minX, maxY - minY) * 0.08);
        minX -= pad; maxX += pad; minY -= pad; maxY += pad;

        string svg = BuildSvg(title, crsCode, design, axes, minX, minY, maxX, maxY);
        File.WriteAllText(svgPath, svg, Encoding.UTF8);

        var body = new StringBuilder();
        body.AppendLine($"Szkic tyczenia — {title}");
        body.AppendLine("[code:tyczenie]");
        body.AppendLine($"CRS: {crsCode}");
        body.AppendLine($"Punkty tyczone: {design.Count}");
        body.AppendLine($"Osie / polilinie: {axes.Count}");
        body.AppendLine("Legenda: ● punkt tyczony · — oś / kierunek tyczenia");

        return new Result
        {
            Success = true,
            Summary = $"Szkic tyczenia: pkt={design.Count}, osie={axes.Count}",
            SvgPath = svgPath,
            SectionBody = body.ToString(),
            DesignPointCount = design.Count,
            AxisCount = axes.Count
        };
    }

    public static Result GenerateAndAttach(
        OperatDocument doc,
        IReadOnlyList<SurveyPoint> points,
        DrawingDocument drawing,
        string outputDirectory)
    {
        var result = Generate(points, drawing, outputDirectory, doc.Title, doc.CrsName);
        var section = doc.Sections.FirstOrDefault(s =>
            s.Title.Contains("tycz", StringComparison.OrdinalIgnoreCase));
        if (section is null)
        {
            section = new OperatSection
            {
                Title = "Szkic tyczenia",
                Body = result.SectionBody,
                Order = doc.Sections.Count + 1
            };
            doc.Sections.Add(section);
        }
        else section.Body = result.SectionBody;

        if (File.Exists(result.SvgPath))
            OperatComposer.AddAttachment(doc, result.SvgPath, "Szkic tyczenia (SVG)");
        doc.UpdatedAt = DateTimeOffset.Now;
        return result;
    }

    private static string BuildSvg(
        string title, string crs,
        List<(string Label, double X, double Y)> pts,
        List<(string Label, List<(double X, double Y)> Poly)> axes,
        double minX, double minY, double maxX, double maxY)
    {
        const int W = 900, H = 700, M = 60;
        double sx = (W - 2.0 * M) / Math.Max(1e-6, maxX - minX);
        double sy = (H - 2.0 * M) / Math.Max(1e-6, maxY - minY);
        double s = Math.Min(sx, sy);
        string Tx(double x) => ((x - minX) * s + M).ToString("F1", CultureInfo.InvariantCulture);
        string Ty(double y) => (H - ((y - minY) * s + M)).ToString("F1", CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{W}\" height=\"{H}\" viewBox=\"0 0 {W} {H}\">");
        sb.AppendLine("<rect width=\"100%\" height=\"100%\" fill=\"#fffef8\"/>");
        sb.AppendLine($"<text x=\"{M}\" y=\"28\" font-family=\"sans-serif\" font-size=\"16\" font-weight=\"bold\">Szkic tyczenia — {Esc(title)}</text>");
        sb.AppendLine($"<text x=\"{M}\" y=\"48\" font-family=\"sans-serif\" font-size=\"11\" fill=\"#555\">CRS: {Esc(crs)}</text>");
        sb.AppendLine($"<rect x=\"{M}\" y=\"{M}\" width=\"{W - 2 * M}\" height=\"{H - 2 * M}\" fill=\"none\" stroke=\"#333\"/>");

        foreach (var ax in axes)
        {
            if (ax.Poly.Count < 2) continue;
            var d = new StringBuilder("M");
            for (int i = 0; i < ax.Poly.Count; i++)
            {
                d.Append(i == 0 ? "" : " L");
                d.Append($"{Tx(ax.Poly[i].X)} {Ty(ax.Poly[i].Y)}");
            }
            sb.AppendLine($"<path d=\"{d}\" fill=\"none\" stroke=\"#c62828\" stroke-width=\"2\" stroke-dasharray=\"8 4\"/>");
        }

        foreach (var p in pts)
        {
            sb.AppendLine($"<circle cx=\"{Tx(p.X)}\" cy=\"{Ty(p.Y)}\" r=\"5\" fill=\"#1565c0\" stroke=\"#0d47a1\"/>");
            sb.AppendLine($"<text x=\"{Tx(p.X)}\" y=\"{(double.Parse(Ty(p.Y), CultureInfo.InvariantCulture) - 8).ToString("F1", CultureInfo.InvariantCulture)}\" font-size=\"11\" text-anchor=\"middle\" fill=\"#0d47a1\">{Esc(p.Label)}</text>");
        }

        sb.AppendLine("<text x=\"60\" y=\"680\" font-size=\"11\" fill=\"#444\">● punkt tyczony · — — oś tyczenia</text>");
        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static bool TryParse(string? s, out double v) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ||
        double.TryParse(s, NumberStyles.Float, CultureInfo.GetCultureInfo("pl-PL"), out v);

    private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string Sanitize(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name)
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        return sb.Length == 0 ? "tyczenie" : sb.ToString();
    }
}
