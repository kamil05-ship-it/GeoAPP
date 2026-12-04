using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Ekw;
using GeoAPP.Services;
using GeoAPP.Services.Ekw;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Wydruk listy działek ewidencyjnych (ciągły / strony) z kolumną KW — pod workflow geoportalu.
/// </summary>
public static class ParcelPrintService
{
    public static string BuildPrintText(
        IReadOnlyList<ParcelPrintRow> rows,
        ParcelPrintLayout layout,
        string? title = null,
        string? noticeNumber = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine(title ?? "GeoAPP — wydruk działek ewidencyjnych");
        sb.AppendLine($"Data: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        if (!string.IsNullOrWhiteSpace(noticeNumber))
            sb.AppendLine($"Zgłoszenie / obszar: {noticeNumber.Trim()}");
        sb.AppendLine(layout == ParcelPrintLayout.Continuous
            ? "Układ: ciągły (wszystkie działki)"
            : "Układ: strony (jedna działka na sekcję)");
        sb.AppendLine($"Liczba działek: {rows.Count}");
        sb.AppendLine(new string('-', 72));

        if (layout == ParcelPrintLayout.Continuous)
        {
            sb.AppendLine($"{"Nr",-16} {"KW",-22} {"Stan prawny",-28} {"Pow. m2",10}");
            sb.AppendLine(new string('-', 72));
            foreach (ParcelPrintRow r in rows)
            {
                sb.AppendLine(
                    $"{Truncate(r.Number, 16),-16} {Truncate(r.KwNumber, 22),-22} " +
                    $"{Truncate(r.LegalStatusLabel, 28),-28} " +
                    $"{r.AreaSquareMeters.ToString("F2", CultureInfo.InvariantCulture),10}");
                if (r.CanBrowseEkw)
                    sb.AppendLine($"  → e-KW dostępne ({r.KwNumber})");
                else if (r.LegalStatus == ParcelLegalStatus.Unregulated)
                    sb.AppendLine("  → e-KW niedostępne (nieuregulowany stan prawny)");
            }
        }
        else
        {
            int i = 0;
            foreach (ParcelPrintRow r in rows)
            {
                i++;
                if (i > 1) sb.AppendLine().AppendLine(new string('=', 72));
                sb.AppendLine($"Strona / działka {i}/{rows.Count}");
                sb.AppendLine($"Numer działki: {r.Number}");
                sb.AppendLine($"KW: {r.KwNumber}");
                sb.AppendLine($"Stan prawny: {r.LegalStatusLabel}");
                if (r.AreaSquareMeters > 0)
                    sb.AppendLine($"Powierzchnia: {r.AreaSquareMeters:F2} m²");
                sb.AppendLine(r.CanBrowseEkw
                    ? "e-KW: dostępne — przycisk obok numeru KW"
                    : r.LegalStatus == ParcelLegalStatus.Unregulated
                        ? "e-KW: brak (nieuregulowany stan prawny)"
                        : "e-KW: brak numeru KW / podstawy");
            }
        }

        sb.AppendLine(new string('-', 72));
        sb.AppendLine("e-KW: oficjalna przeglądarka https://ekw.ms.gov.pl (CAPTCHA użytkownika).");
        return sb.ToString();
    }

    public static string ExportPdf(
        string path,
        IReadOnlyList<ParcelPrintRow> rows,
        ParcelPrintLayout layout,
        string? title = null,
        string? noticeNumber = null)
    {
        string text = BuildPrintText(rows, layout, title, noticeNumber);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllBytes(path, ProtocolDocumentExporter.BuildPdfBytes(text));
        return path;
    }

    public static IReadOnlyList<ParcelPrintRow> FromDrawing(DrawingDocument document) =>
        ParcelEkwHelpers.BuildPrintRows(document.Parcels);

    private static string Truncate(string s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
