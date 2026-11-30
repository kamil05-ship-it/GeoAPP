using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Wstawianie wyników z Obliczeń / Rysowania / Analiz do sekcji operatu —
/// bez kopiuj-wklej plików (dane z archiwum projektu).
/// </summary>
public static class OperatComposer
{
    public static void InsertG7Protocol(OperatDocument doc, string projectName, IReadOnlyList<SurveyPoint> points)
    {
        string text = ProtocolDocumentExporter.BuildG7Protocol(
            projectName,
            doc.ContractorName,
            "—",
            points.ToList());
        UpsertSection(doc, "4. Protokół pomiarów (G-7)", text, replaceBody: true);
        InsertPointsTable(doc, points, sectionTitle: "5. Wykaz punktów");
    }

    public static void InsertStationProtocol(
        OperatDocument doc,
        string stationNumber,
        double? x, double? y, double? orientationGon,
        IReadOnlyList<(string Target, string Kind, double Value, double? Residual)> observations)
    {
        string text = ProtocolDocumentExporter.BuildStationProtocolTemplate(
            stationNumber, x, y, orientationGon, observations);
        UpsertSection(doc, "Protokół stanowiska " + stationNumber, text, replaceBody: true);
    }

    public static void InsertPointsTable(OperatDocument doc, IReadOnlyList<SurveyPoint> points, string sectionTitle = "Wykaz punktów")
    {
        var rows = new List<string> { "Nr;X;Y;H;Kod" };
        foreach (SurveyPoint p in points)
            rows.Add($"{Esc(p.Number)};{Esc(p.X)};{Esc(p.Y)};{Esc(p.H)};{Esc(p.Code)}");

        OperatSection? existing = doc.Sections.FirstOrDefault(s =>
            s.Title.Contains(sectionTitle, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s.Title, sectionTitle, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new OperatSection
            {
                Title = sectionTitle,
                Body = $"Tabela {points.Count} punktów z projektu (CRS: {doc.CrsName}).",
                Order = doc.Sections.Count + 1
            };
            doc.Sections.Add(existing);
        }
        else
        {
            existing.Body = $"Tabela {points.Count} punktów z projektu (CRS: {doc.CrsName}).";
        }
        existing.TableRows = rows;
    }

    /// <summary>Tabela „działek” / obiektów poligonowych z rysunku (Analizy-lite).</summary>
    public static void InsertParcelTableFromDrawing(OperatDocument doc, DrawingDocument drawing)
    {
        var rows = new List<string> { "Id;Warstwa;Wierzchołki;Powierzchnia_m2;Obwod_m" };
        int n = 0;
        foreach (DrawingEntity e in drawing.Entities.Where(x =>
                     x.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle
                     || x.Kind == DrawingEntityKind.Polyline))
        {
            if (e.Vertices.Count < 3) continue;
            if (e.Kind == DrawingEntityKind.Polyline)
            {
                MapVertex a = e.Vertices[0];
                MapVertex b = e.Vertices[^1];
                if (Math.Abs(a.X - b.X) > 1e-6 || Math.Abs(a.Y - b.Y) > 1e-6)
                    continue; // otwarta polilinia
            }

            var verts = e.Vertices;
            double area = Math.Abs(PolygonArea(verts));
            double peri = PolygonPerimeter(verts);
            string layer = drawing.Layers.FirstOrDefault(l => l.Id == e.LayerId)?.Name ?? e.LayerId;
            rows.Add($"{e.Id};{Esc(layer)};{verts.Count};{area.ToString("F2", CultureInfo.InvariantCulture)};{peri.ToString("F2", CultureInfo.InvariantCulture)}");
            n++;
        }

        foreach (DrawingParcel p in drawing.Parcels)
        {
            if (p.Vertices.Count < 3) continue;
            double area = Math.Abs(PolygonArea(p.Vertices));
            double peri = PolygonPerimeter(p.Vertices);
            rows.Add($"{Esc(p.Number)};działka;{p.Vertices.Count};{area.ToString("F2", CultureInfo.InvariantCulture)};{peri.ToString("F2", CultureInfo.InvariantCulture)}");
            n++;
        }

        UpsertSection(doc, "Tabela działek / poligonów (Analizy)",
            n == 0
                ? "Brak poligonów na rysunku projektu."
                : $"Wstawiono {n} obiektów z warstw Rysowania.",
            replaceBody: true,
            tableRows: rows);
    }

    public static void InsertMapCompositionNotes(OperatDocument doc, DrawingDocument drawing)
    {
        int layerCount = drawing.Layers.Count;
        int entityCount = drawing.Entities.Count;
        int rasterCount = !string.IsNullOrWhiteSpace(drawing.Raster.FilePath) ? 1 : 0;
        string wms = drawing.Wms.Enabled
            ? $"WMS: {drawing.Wms.Layers} @ {drawing.Wms.Url}"
            : "WMS: wyłączony";

        doc.MapFrameNote = $"Warstwy: {layerCount}, obiekty: {entityCount}, rastry: {rasterCount}";
        doc.MapLegendNote = string.Join(", ", drawing.Layers.Take(12).Select(l => l.Name));
        if (string.IsNullOrWhiteSpace(doc.MapScale))
            doc.MapScale = "1:500";

        UpsertSection(doc, "2. Skala i kompozycja",
            $"Skala: {doc.MapScale}\n{doc.MapFrameNote}\nLegenda (warstwy): {doc.MapLegendNote}\n{wms}",
            replaceBody: true);
    }

    /// <summary>Sekcja porównania epok (Monitoring) — jednym kliknięciem do operatu.</summary>
    public static void InsertMonitoringSection(OperatDocument doc, string protocolText)
    {
        UpsertSection(doc, "Porównanie epok (monitoring)",
            string.IsNullOrWhiteSpace(protocolText)
                ? "(Brak protokołu — uruchom Monitoring w Modelowanie 3D.)"
                : protocolText.Trim(),
            replaceBody: true);
    }

    public static void InsertCrsConsistencyNote(OperatDocument doc, IReadOnlyList<SurveyPoint> points)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"CRS operatu: {doc.CrsName}");
        sb.AppendLine($"Układ wysokościowy: {doc.HeightSystem}");
        sb.AppendLine($"Jednostka liniowa: {doc.LinearUnit}");
        sb.AppendLine($"Liczba punktów w projekcie: {points.Count}");
        int withH = points.Count(p => !string.IsNullOrWhiteSpace(p.H));
        sb.AppendLine($"Punkty z H: {withH}");
        var codes = points.Select(p => p.Code).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().Take(20);
        sb.AppendLine("Kody: " + string.Join(", ", codes));
        UpsertSection(doc, "3. Układ współrzędnych", sb.ToString(), replaceBody: true);
    }

    public static OperatAttachment AddAttachment(OperatDocument doc, string filePath, string caption)
    {
        string name = System.IO.Path.GetFileName(filePath);
        string ext = System.IO.Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
        string kind = ext switch
        {
            "csv" or "txt" => "csv",
            "xlsx" or "xls" => "xlsx",
            "pdf" => "pdf",
            "png" or "jpg" or "jpeg" or "tif" or "tiff" => "image",
            _ => "other"
        };
        int num = doc.Attachments.Count == 0 ? 1 : doc.Attachments.Max(a => a.Number) + 1;
        var att = new OperatAttachment
        {
            FileName = name,
            RelativePath = filePath,
            Kind = kind,
            Number = num,
            Caption = string.IsNullOrWhiteSpace(caption) ? name : caption
        };
        doc.Attachments.Add(att);
        return att;
    }

    public static void BumpVersion(OperatDocument doc, string note, OperatStatus? newStatus = null)
    {
        doc.Version++;
        if (newStatus is OperatStatus st)
            doc.Status = st;
        doc.VersionHistory.Add(new OperatVersionEntry
        {
            Version = doc.Version,
            Note = note,
            Status = doc.Status,
            SavedAt = DateTimeOffset.Now
        });
        doc.UpdatedAt = DateTimeOffset.Now;
    }

    private static void UpsertSection(
        OperatDocument doc,
        string title,
        string body,
        bool replaceBody,
        List<string>? tableRows = null)
    {
        OperatSection? s = doc.Sections.FirstOrDefault(x =>
            string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase) ||
            x.Title.StartsWith(title.Split(' ')[0], StringComparison.OrdinalIgnoreCase) &&
            x.Title.Contains(title.Contains('.') ? title.Split('.')[0] + "." : "\0", StringComparison.Ordinal));

        // Prefer exact / contains match
        s ??= doc.Sections.FirstOrDefault(x =>
            x.Title.Contains(title, StringComparison.OrdinalIgnoreCase) ||
            title.Contains(x.Title, StringComparison.OrdinalIgnoreCase));

        if (s is null)
        {
            s = new OperatSection { Title = title, Order = doc.Sections.Count + 1 };
            doc.Sections.Add(s);
        }

        if (replaceBody || string.IsNullOrWhiteSpace(s.Body))
            s.Body = body;
        if (tableRows is not null)
            s.TableRows = tableRows;
    }

    private static double PolygonArea(IReadOnlyList<MapVertex> v)
    {
        double a = 0;
        for (int i = 0; i < v.Count; i++)
        {
            MapVertex p = v[i];
            MapVertex q = v[(i + 1) % v.Count];
            a += p.X * q.Y - q.X * p.Y;
        }
        return a * 0.5;
    }

    private static double PolygonPerimeter(IReadOnlyList<MapVertex> v)
    {
        double p = 0;
        for (int i = 0; i < v.Count; i++)
        {
            MapVertex a = v[i];
            MapVertex b = v[(i + 1) % v.Count];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            p += Math.Sqrt(dx * dx + dy * dy);
        }
        return p;
    }

    private static string Esc(string? s) => (s ?? "").Replace(';', ',');
}
