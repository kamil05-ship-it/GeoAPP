using System;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Strona tytułowa sprawozdania + spis treści + miejsca pieczątek / wstawek.
/// </summary>
public static class OperatTitlePageComposer
{
    public static OperatTitlePageResult Compose(OperatDocument doc, string? outputDirectory = null)
    {
        var title = new StringBuilder();
        title.AppendLine("══════════════════════════════════════════════════");
        title.AppendLine("              SPRAWOZDANIE TECHNICZNE");
        title.AppendLine("══════════════════════════════════════════════════");
        title.AppendLine();
        title.AppendLine(doc.Title.ToUpperInvariant());
        title.AppendLine();
        title.AppendLine($"Obiekt:           {Or(doc.ObjectName, "……………………………………")}");
        title.AppendLine($"Zleceniodawca:    {Or(doc.ClientName, "……………………………………")}");
        title.AppendLine($"Wykonawca:        {Or(doc.ContractorName, "……………………………………")}");
        title.AppendLine($"Data pomiaru:     {Or(doc.SurveyDate, "…………-…………-…………")}");
        title.AppendLine($"CRS / H:          {doc.CrsName} / {doc.HeightSystem}");
        title.AppendLine($"Skala:            {doc.MapScale}");
        if (doc.Zakres != PodgikZakres.None)
            title.AppendLine($"Zakres PODGiK:    {OperatZakresCatalog.Label(doc.Zakres)}");
        if (!string.IsNullOrWhiteSpace(doc.WorkNoticeNumber))
            title.AppendLine($"Nr zgłoszenia:    {doc.WorkNoticeNumber}");
        title.AppendLine();
        title.AppendLine($"Wersja dokumentu: v{doc.Version} · status: {OperatDocumentStore.StatusLabel(doc.Status)}");
        title.AppendLine($"Wygenerowano:     {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");

        var toc = new StringBuilder();
        toc.AppendLine("SPIS TREŚCI");
        toc.AppendLine("──────────");
        var ordered = doc.Sections.OrderBy(s => s.Order).ThenBy(s => s.Title).ToList();
        int i = 1;
        foreach (var s in ordered)
        {
            toc.AppendLine($"{i,2}. {s.Title}");
            i++;
        }
        if (doc.Attachments.Count > 0)
        {
            toc.AppendLine();
            toc.AppendLine("Załączniki:");
            foreach (var a in doc.Attachments.OrderBy(x => x.Number))
                toc.AppendLine($"  Zał. {a.Number}. {a.Caption} ({a.FileName})");
        }

        var stamps = new StringBuilder();
        stamps.AppendLine("MIEJSCA PIECZĄTEK / PODPISÓW / WSTAWEK");
        stamps.AppendLine("─────────────────────────────────────");
        stamps.AppendLine();
        stamps.AppendLine("[PIECZĄTKA WYKONAWCY]          [PODPIS WYKONAWCY]");
        stamps.AppendLine("  ................................    ........................");
        stamps.AppendLine("  Data: ........................    Imię i nazwisko: ........");
        stamps.AppendLine();
        stamps.AppendLine("[PIECZĄTKA KONTROLI]           [PODPIS KONTROLUJĄCEGO]");
        stamps.AppendLine("  ................................    ........................");
        stamps.AppendLine("  Data: ........................");
        stamps.AppendLine();
        stamps.AppendLine("[PIECZĄTKA OŚRODKA PODGiK]     [PRZYJĘCIE DO ZASOBU]");
        stamps.AppendLine("  ................................    Nr: ....................");
        stamps.AppendLine("  Data wpływu: .................");
        stamps.AppendLine();
        stamps.AppendLine("Wstawki (placeholdery):");
        stamps.AppendLine("  {{MAPA}}  {{SZKIC}}  {{TABELA_PKT}}  {{G7}}  {{WYWIAD}}  {{POWYKONAWCZA}}");

        string combined = title + "\n" + toc + "\n" + stamps;
        string? svgPath = null;
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
            svgPath = Path.Combine(outputDirectory, Sanitize(doc.Title) + "_strona_tytulowa.svg");
            File.WriteAllText(svgPath, BuildTitleSvg(doc), Encoding.UTF8);
        }

        return new OperatTitlePageResult
        {
            Success = true,
            Summary = $"Strona tytułowa + TOC ({ordered.Count} sekcji) + pieczątki",
            TitlePageText = title.ToString(),
            TocText = toc.ToString(),
            StampPlacesText = stamps.ToString(),
            CombinedBody = combined,
            SvgPath = svgPath
        };
    }

    /// <summary>Wstawia / odświeża sekcje tytuł / TOC / pieczątki w dokumencie.</summary>
    public static OperatTitlePageResult ComposeAndInsert(OperatDocument doc, string? outputDirectory = null)
    {
        var result = Compose(doc, outputDirectory);
        UpsertFront(doc, "0. Strona tytułowa", result.TitlePageText);
        UpsertFront(doc, "0a. Spis treści", result.TocText);
        UpsertEnd(doc, "Z. Miejsca pieczątek i podpisów", result.StampPlacesText);
        if (!string.IsNullOrWhiteSpace(result.SvgPath) && File.Exists(result.SvgPath))
            OperatComposer.AddAttachment(doc, result.SvgPath, "Strona tytułowa (SVG)");
        doc.UpdatedAt = DateTimeOffset.Now;
        return result;
    }

    private static void UpsertFront(OperatDocument doc, string title, string body)
    {
        var s = doc.Sections.FirstOrDefault(x =>
            string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase));
        if (s is null)
        {
            s = new OperatSection { Title = title, Body = body, Order = 0 };
            doc.Sections.Insert(0, s);
        }
        else s.Body = body;
        OperatEwidencjaHelpers.Renumber(doc);
    }

    private static void UpsertEnd(OperatDocument doc, string title, string body)
    {
        var s = doc.Sections.FirstOrDefault(x =>
            string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase) ||
            x.Title.Contains("piecząt", StringComparison.OrdinalIgnoreCase));
        if (s is null)
        {
            s = new OperatSection { Title = title, Body = body, Order = doc.Sections.Count + 1 };
            doc.Sections.Add(s);
        }
        else s.Body = body;
        OperatEwidencjaHelpers.Renumber(doc);
    }

    private static string BuildTitleSvg(OperatDocument doc)
    {
        string t = Esc(doc.Title);
        string obj = Esc(Or(doc.ObjectName, "—"));
        return $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="794" height="1123" viewBox="0 0 794 1123">
              <rect width="794" height="1123" fill="#fafafa"/>
              <rect x="40" y="40" width="714" height="1043" fill="none" stroke="#222" stroke-width="2"/>
              <text x="397" y="160" text-anchor="middle" font-family="serif" font-size="22" font-weight="bold">SPRAWOZDANIE TECHNICZNE</text>
              <text x="397" y="220" text-anchor="middle" font-family="serif" font-size="18">{t}</text>
              <text x="80" y="320" font-family="sans-serif" font-size="14">Obiekt: {obj}</text>
              <text x="80" y="360" font-family="sans-serif" font-size="14">Wykonawca: {Esc(Or(doc.ContractorName, "—"))}</text>
              <text x="80" y="400" font-family="sans-serif" font-size="14">CRS: {Esc(doc.CrsName)} · {Esc(doc.MapScale)}</text>
              <rect x="80" y="900" width="200" height="100" fill="none" stroke="#666" stroke-dasharray="4 3"/>
              <text x="180" y="955" text-anchor="middle" font-family="sans-serif" font-size="11" fill="#666">pieczęć wykonawcy</text>
              <rect x="500" y="900" width="200" height="100" fill="none" stroke="#666" stroke-dasharray="4 3"/>
              <text x="600" y="955" text-anchor="middle" font-family="sans-serif" font-size="11" fill="#666">pieczęć ośrodka</text>
            </svg>
            """;
    }

    private static string Or(string? v, string ph) => string.IsNullOrWhiteSpace(v) ? ph : v!;
    private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string Sanitize(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name)
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        return sb.Length == 0 ? "operat" : sb.ToString();
    }
}
