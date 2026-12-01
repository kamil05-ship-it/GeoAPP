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
/// Kompozycja mapy wywiadu (istniejące / projektowane / kolizje) z Rysowania → wstawka do Operatu.
/// </summary>
public static class OperatInterviewMapComposer
{
    public static InterviewMapComposition Compose(
        DrawingDocument drawing,
        IReadOnlyList<SurveyPoint> points,
        string title,
        string scale,
        string? crsOverride = null)
    {
        string crs = !string.IsNullOrWhiteSpace(crsOverride) ? crsOverride! :
            (!string.IsNullOrWhiteSpace(drawing.CrsCode) ? drawing.CrsCode : "PL-2000");

        var existing = new List<DrawingEntity>();
        var designed = new List<DrawingEntity>();
        var collisions = new List<DrawingEntity>();
        var other = new List<DrawingEntity>();
        var layerNotes = new List<string>();

        foreach (DrawingLayer layer in drawing.Layers.OrderBy(l => l.DrawOrder))
        {
            InterviewLayerRole role = ClassifyLayer(layer);
            var ents = drawing.Entities.Where(e => e.LayerId == layer.Id).ToList();
            foreach (DrawingEntity e in ents)
            {
                InterviewLayerRole er = ClassifyEntity(e, role);
                switch (er)
                {
                    case InterviewLayerRole.Existing: existing.Add(e); break;
                    case InterviewLayerRole.Designed: designed.Add(e); break;
                    case InterviewLayerRole.Collision: collisions.Add(e); break;
                    default: other.Add(e); break;
                }
            }
            layerNotes.Add($"{layer.Name}: {RoleLabel(role)} ({ents.Count} obj.)");
        }

        int parcelCount = drawing.Parcels.Count;
        int pointCount = points.Count;

        var body = new StringBuilder();
        body.AppendLine($"Mapa wywiadu — {title}");
        body.AppendLine("[code:wywiad]");
        body.AppendLine($"CRS: {crs}");
        body.AppendLine($"Skala: {scale}");
        body.AppendLine($"Warstwy istniejące: {existing.Count} obiektów");
        body.AppendLine($"Warstwy projektowane: {designed.Count} obiektów");
        body.AppendLine($"Kolizje: {collisions.Count} obiektów");
        body.AppendLine($"Działki: {parcelCount}");
        body.AppendLine($"Punkty projektu: {pointCount}");
        body.AppendLine();
        body.AppendLine("Klasyfikacja warstw:");
        foreach (string n in layerNotes)
            body.AppendLine("  · " + n);
        body.AppendLine();
        body.AppendLine("Legenda wywiadu:");
        body.AppendLine("  — istniejące (EGiB/BDOT/GESUT/działki): stan w terenie / zasób");
        body.AppendLine("  — projektowane (szkic / atrybut projekt): zamierzenie");
        body.AppendLine("  — kolizje (warstwa/atrybut kolizja): konflikty do wyjaśnienia");
        body.AppendLine();
        body.AppendLine("Spójność CRS i skali z projektem Rysowania.");

        string svg = BuildSvg(title, crs, scale, drawing, points, existing, designed, collisions);

        return new InterviewMapComposition
        {
            Title = "Mapa wywiadu — " + title,
            CrsCode = crs,
            Scale = scale,
            ExistingCount = existing.Count,
            DesignedCount = designed.Count,
            CollisionCount = collisions.Count,
            ParcelCount = parcelCount,
            PointCount = pointCount,
            LayerNotes = layerNotes,
            BodyText = body.ToString(),
            SvgContent = svg
        };
    }

    /// <summary>Kompozycja + zapis SVG + sekcja/załącznik w operacie.</summary>
    public static InterviewMapComposition ComposeAndAttach(
        OperatDocument doc,
        DrawingDocument drawing,
        IReadOnlyList<SurveyPoint> points,
        string outputDirectory)
    {
        string scale = string.IsNullOrWhiteSpace(doc.MapScale) ? "1:500" : doc.MapScale;
        InterviewMapComposition comp = Compose(drawing, points, doc.Title, scale, doc.CrsName);

        Directory.CreateDirectory(outputDirectory);
        string svgPath = Path.Combine(outputDirectory,
            Sanitize(doc.Title) + "_mapa_wywiadu.svg");
        File.WriteAllText(svgPath, comp.SvgContent, Encoding.UTF8);

        UpsertSection(doc, "Mapa wywiadu", comp.BodyText);
        if (!doc.PackageItemCodes.Contains("WYWIAD", StringComparer.OrdinalIgnoreCase))
            doc.PackageItemCodes.Add("WYWIAD");

        OperatComposer.AddAttachment(doc, svgPath, "Mapa wywiadu (SVG)");
        doc.MapLegendNote = string.Join("; ",
            $"istniejące={comp.ExistingCount}",
            $"projektowane={comp.DesignedCount}",
            $"kolizje={comp.CollisionCount}");
        doc.MapFrameNote = $"Mapa wywiadu · CRS {comp.CrsCode} · {comp.Scale}";

        return comp;
    }

    public static InterviewLayerRole ClassifyLayer(DrawingLayer layer)
    {
        string name = (layer.Name ?? "").ToLowerInvariant();
        string group = (layer.GroupId ?? "").ToLowerInvariant();

        if (name.Contains("koliz") || name.Contains("collision"))
            return InterviewLayerRole.Collision;
        if (name.Contains("projekt") || name.Contains("design") || name.Contains("planowan"))
            return InterviewLayerRole.Designed;

        if (layer.GmlDatabase is GmlDatabaseKind.Bdot or GmlDatabaseKind.Gesut
            or GmlDatabaseKind.Egib or GmlDatabaseKind.Dzialki)
            return InterviewLayerRole.Existing;

        if (layer.IsProjectPointsLayer)
            return InterviewLayerRole.Existing;

        if (group == "szkic" || name.Contains("szkic"))
            return InterviewLayerRole.Designed;

        return InterviewLayerRole.Other;
    }

    public static InterviewLayerRole ClassifyEntity(DrawingEntity entity, InterviewLayerRole layerRole)
    {
        if (entity.Attributes.TryGetValue("wywiad", out string? w) && !string.IsNullOrWhiteSpace(w))
        {
            string v = w.Trim().ToLowerInvariant();
            if (v.StartsWith("koliz") || v == "collision") return InterviewLayerRole.Collision;
            if (v.StartsWith("projekt") || v == "designed") return InterviewLayerRole.Designed;
            if (v.StartsWith("istniej") || v == "existing") return InterviewLayerRole.Existing;
        }
        if (entity.Attributes.TryGetValue("kolizja", out string? k) &&
            (k == "1" || k.Equals("true", StringComparison.OrdinalIgnoreCase)))
            return InterviewLayerRole.Collision;
        if (entity.Attributes.TryGetValue("projektowane", out string? p) &&
            (p == "1" || p.Equals("true", StringComparison.OrdinalIgnoreCase)))
            return InterviewLayerRole.Designed;

        string code = (entity.ObjectCode ?? "").ToLowerInvariant();
        if (code.Contains("koliz")) return InterviewLayerRole.Collision;
        if (code.Contains("projekt")) return InterviewLayerRole.Designed;

        return layerRole;
    }

    private static string RoleLabel(InterviewLayerRole r) => r switch
    {
        InterviewLayerRole.Existing => "istniejące",
        InterviewLayerRole.Designed => "projektowane",
        InterviewLayerRole.Collision => "kolizje",
        _ => "inne"
    };

    private static void UpsertSection(OperatDocument doc, string title, string body)
    {
        OperatSection? s = doc.Sections.FirstOrDefault(x =>
            x.Title.Contains("wywiad", StringComparison.OrdinalIgnoreCase));
        if (s is null)
        {
            s = new OperatSection { Title = title, Order = doc.Sections.Count + 1 };
            doc.Sections.Add(s);
        }
        else
        {
            s.Title = title;
        }
        s.Body = body;
    }

    private static string BuildSvg(
        string title,
        string crs,
        string scale,
        DrawingDocument drawing,
        IReadOnlyList<SurveyPoint> points,
        List<DrawingEntity> existing,
        List<DrawingEntity> designed,
        List<DrawingEntity> collisions)
    {
        const int W = 900;
        const int H = 700;
        const int margin = 50;
        const int footer = 80;
        int mapW = W - margin * 2;
        int mapH = H - margin - footer;

        var allVerts = new List<(double X, double Y)>();
        void AccEntity(DrawingEntity e)
        {
            foreach (MapVertex v in e.Vertices)
                allVerts.Add((v.X, v.Y));
        }
        foreach (var e in existing) AccEntity(e);
        foreach (var e in designed) AccEntity(e);
        foreach (var e in collisions) AccEntity(e);
        foreach (var p in drawing.Parcels)
            foreach (var v in p.Vertices) allVerts.Add((v.X, v.Y));
        foreach (SurveyPoint p in points)
        {
            if (TryParse(p.X, out double x) && TryParse(p.Y, out double y))
                allVerts.Add((x, y));
        }

        double minX, minY, spanX, spanY;
        if (allVerts.Count == 0)
        {
            minX = 0; minY = 0; spanX = 100; spanY = 100;
        }
        else
        {
            minX = allVerts.Min(v => v.X);
            minY = allVerts.Min(v => v.Y);
            double maxX = allVerts.Max(v => v.X);
            double maxY = allVerts.Max(v => v.Y);
            double pad = Math.Max(maxX - minX, maxY - minY) * 0.1 + 1;
            minX -= pad; minY -= pad;
            spanX = Math.Max(maxX + pad - minX, 1);
            spanY = Math.Max(maxY + pad - minY, 1);
        }

        double SX(double x) => margin + (x - minX) / spanX * mapW;
        double SY(double y) => margin + mapH - (y - minY) / spanY * mapH;

        var sb = new StringBuilder();
        sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{W}\" height=\"{H}\" viewBox=\"0 0 {W} {H}\">");
        sb.AppendLine("<rect width=\"100%\" height=\"100%\" fill=\"#F5F5F5\"/>");
        sb.AppendLine($"<rect x=\"{margin}\" y=\"{margin}\" width=\"{mapW}\" height=\"{mapH}\" fill=\"#FFFFFF\" stroke=\"#212121\" stroke-width=\"2\"/>");
        sb.AppendLine($"<text x=\"{margin}\" y=\"28\" fill=\"#212121\" font-size=\"16\" font-weight=\"bold\">{Esc(title)} — mapa wywiadu</text>");

        // Parcels as existing context
        foreach (DrawingParcel parcel in drawing.Parcels)
        {
            if (parcel.Vertices.Count < 2) continue;
            string pts = string.Join(" ", parcel.Vertices.Select(v => $"{F(SX(v.X))},{F(SY(v.Y))}"));
            sb.AppendLine($"<polygon points=\"{pts}\" fill=\"#FFF3E0\" fill-opacity=\"0.4\" stroke=\"#EF6C00\" stroke-width=\"1\" stroke-dasharray=\"4 2\"/>");
        }

        void DrawEntities(IEnumerable<DrawingEntity> list, string stroke, string fill, string dash)
        {
            foreach (DrawingEntity e in list)
            {
                if (e.Vertices.Count == 0) continue;
                if (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle ||
                    (e.Kind == DrawingEntityKind.Polyline && e.Vertices.Count >= 3))
                {
                    string pts = string.Join(" ", e.Vertices.Select(v => $"{F(SX(v.X))},{F(SY(v.Y))}"));
                    sb.AppendLine($"<polygon points=\"{pts}\" fill=\"{fill}\" fill-opacity=\"0.25\" stroke=\"{stroke}\" stroke-width=\"1.5\" stroke-dasharray=\"{dash}\"/>");
                }
                else if (e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline || e.Vertices.Count >= 2)
                {
                    for (int i = 0; i < e.Vertices.Count - 1; i++)
                    {
                        var a = e.Vertices[i];
                        var b = e.Vertices[i + 1];
                        sb.AppendLine($"<line x1=\"{F(SX(a.X))}\" y1=\"{F(SY(a.Y))}\" x2=\"{F(SX(b.X))}\" y2=\"{F(SY(b.Y))}\" stroke=\"{stroke}\" stroke-width=\"1.8\" stroke-dasharray=\"{dash}\"/>");
                    }
                }
                else
                {
                    var v = e.Vertices[0];
                    sb.AppendLine($"<circle cx=\"{F(SX(v.X))}\" cy=\"{F(SY(v.Y))}\" r=\"3\" fill=\"{stroke}\"/>");
                }
            }
        }

        DrawEntities(existing, "#2E7D32", "#A5D6A7", "0");
        DrawEntities(designed, "#1565C0", "#90CAF9", "6 3");
        DrawEntities(collisions, "#C62828", "#EF9A9A", "2 2");

        foreach (SurveyPoint p in points)
        {
            if (!TryParse(p.X, out double x) || !TryParse(p.Y, out double y)) continue;
            sb.AppendLine($"<circle cx=\"{F(SX(x))}\" cy=\"{F(SY(y))}\" r=\"2.5\" fill=\"#424242\"/>");
            sb.AppendLine($"<text x=\"{F(SX(x) + 5)}\" y=\"{F(SY(y) - 3)}\" font-size=\"9\" fill=\"#212121\">{Esc(p.Number)}</text>");
        }

        // Legend
        int ly = H - 58;
        sb.AppendLine($"<text x=\"{margin}\" y=\"{ly}\" font-size=\"11\" fill=\"#424242\">Legenda wywiadu:</text>");
        sb.AppendLine($"<rect x=\"{margin}\" y=\"{ly + 6}\" width=\"14\" height=\"8\" fill=\"#A5D6A7\" stroke=\"#2E7D32\"/>");
        sb.AppendLine($"<text x=\"{margin + 20}\" y=\"{ly + 14}\" font-size=\"10\" fill=\"#424242\">istniejące</text>");
        sb.AppendLine($"<rect x=\"{margin + 100}\" y=\"{ly + 6}\" width=\"14\" height=\"8\" fill=\"#90CAF9\" stroke=\"#1565C0\" stroke-dasharray=\"3 2\"/>");
        sb.AppendLine($"<text x=\"{margin + 120}\" y=\"{ly + 14}\" font-size=\"10\" fill=\"#424242\">projektowane</text>");
        sb.AppendLine($"<rect x=\"{margin + 230}\" y=\"{ly + 6}\" width=\"14\" height=\"8\" fill=\"#EF9A9A\" stroke=\"#C62828\" stroke-dasharray=\"2 2\"/>");
        sb.AppendLine($"<text x=\"{margin + 250}\" y=\"{ly + 14}\" font-size=\"10\" fill=\"#424242\">kolizje</text>");
        sb.AppendLine($"<text x=\"{margin}\" y=\"{H - 18}\" font-size=\"11\" fill=\"#616161\">{Esc(scale)}  |  {Esc(crs)}  |  GeoAPP mapa wywiadu</text>");
        sb.AppendLine("</svg>");
        return sb.ToString();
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
