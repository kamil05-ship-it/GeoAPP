using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Ekw;
using GeoAPP.Services;

namespace GeoAPP.Services.Ekw;

/// <summary>
/// Oficjalny dostęp do e-KW (przeglądarka MS) — bez scrapingu / omijania CAPTCHA.
/// Otwiera wyszukiwarkę KW; wybór aktualny/zupełny użytkownik kończy w przeglądarce po CAPTCHA.
/// </summary>
public static class EkwBrowseService
{
    public const string OfficialPortalUrl = "https://ekw.ms.gov.pl";
    public const string SearchUrl =
        "https://przegladarka-ekw.ms.gov.pl/eukw_prz/KsiegiWieczyste/wyszukiwanieKW?komunikaty=true&kontakt=true&okienkoSerwisowe=false";

    private static readonly Regex KwParts =
        new(@"^(?:KW[/\-])?(?<court>[A-Z]{2}\d[A-Z])[/\-](?<num>\d{1,8})[/\-](?<chk>\d)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<EkwViewOption> AvailableViewOptions { get; } =
    [
        new EkwViewOption
        {
            Mode = EkwViewMode.StanAktualny,
            Label = "Stan aktualny",
            Description = "Przeglądanie aktualnej treści KW (odpis zwykły)."
        },
        new EkwViewOption
        {
            Mode = EkwViewMode.StanZupelny,
            Label = "Stan zupełny",
            Description = "Przeglądanie zupełnej treści KW (historia / odpis zupełny)."
        },
        new EkwViewOption
        {
            Mode = EkwViewMode.StanAktualnyDotychczasowaPostac,
            Label = "Aktualny — dotychczasowa postać",
            Description = "Aktualna treść KW w dotychczasowej postaci (legacy UI e-KW)."
        }
    ];

    public static string ViewModeLabel(EkwViewMode mode) => mode switch
    {
        EkwViewMode.StanAktualny => "Stan aktualny",
        EkwViewMode.StanZupelny => "Stan zupełny",
        EkwViewMode.StanAktualnyDotychczasowaPostac => "Aktualny — dotychczasowa postać",
        _ => mode.ToString()
    };

    /// <summary>Normalizuje numer KW do COURT/00000000/C lub pusty string gdy nieprawidłowy.</summary>
    public static string NormalizeKw(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.Trim().ToUpperInvariant().Replace(' ', '/');
        s = Regex.Replace(s, @"\s+", "");
        if (s.StartsWith('[') || s.Contains("…", StringComparison.Ordinal) ||
            s.Contains("...", StringComparison.Ordinal))
            return "";

        Match m = KwParts.Match(s);
        if (!m.Success)
        {
            // luźny zapis: WA1P000123456
            m = Regex.Match(s, @"^(?:KW[/\-]?)?(?<court>[A-Z]{2}\d[A-Z])(?<num>\d{1,8})(?<chk>\d)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!m.Success) return s.Length >= 8 ? s : "";
        }

        string court = m.Groups["court"].Value.ToUpperInvariant();
        string num = m.Groups["num"].Value.PadLeft(8, '0');
        string chk = m.Groups["chk"].Value;
        return $"{court}/{num}/{chk}";
    }

    public static bool TryParseKw(string? raw, out string court, out string number8, out string checkDigit)
    {
        court = number8 = checkDigit = "";
        string norm = NormalizeKw(raw);
        if (string.IsNullOrWhiteSpace(norm)) return false;
        Match m = KwParts.Match(norm);
        if (!m.Success) return false;
        court = m.Groups["court"].Value.ToUpperInvariant();
        number8 = m.Groups["num"].Value.PadLeft(8, '0');
        checkDigit = m.Groups["chk"].Value;
        return true;
    }

    public static bool CanBrowse(string? kwNumber, ParcelLegalStatus status)
    {
        if (status == ParcelLegalStatus.Unregulated) return false;
        string norm = NormalizeKw(kwNumber);
        return !string.IsNullOrWhiteSpace(norm) && TryParseKw(norm, out _, out _, out _);
    }

    public static bool CanBrowse(DrawingParcel parcel) =>
        CanBrowse(parcel.KwNumber, parcel.LegalStatus);

    /// <summary>
    /// Otwiera oficjalną wyszukiwarkę e-KW w przeglądarce systemowej.
    /// Po CAPTCHA użytkownik wybiera przycisk aktualny/zupełny na stronie MS.
    /// </summary>
    public static EkwBrowseResult OpenInBrowser(
        string? kwNumber,
        EkwViewMode viewMode,
        string? parcelNumber = null,
        bool openBrowser = true)
    {
        string norm = NormalizeKw(kwNumber);
        if (!TryParseKw(norm, out string court, out string number8, out string chk))
        {
            return new EkwBrowseResult
            {
                Success = false,
                KwNumber = kwNumber ?? "",
                ViewMode = viewMode,
                SearchUrl = SearchUrl,
                Message = "Brak poprawnego numeru KW — nie można otworzyć e-KW."
            };
        }

        string sheet = BuildSessionSheet(norm, court, number8, chk, viewMode, parcelNumber);
        bool opened = false;
        string message;

        if (!openBrowser)
        {
            message = "Sesja e-KW przygotowana (bez otwarcia przeglądarki — tryb smoke/demo).";
        }
        else
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = SearchUrl, UseShellExecute = true });
                opened = true;
                message =
                    $"Otwarto e-KW ({ViewModeLabel(viewMode)}) w przeglądarce. " +
                    $"Wpisz KW {norm} (wydział {court}, nr {number8}, ck {chk}), " +
                    "przejdź CAPTCHA, potem wybierz przycisk odpowiadający wybranemu widokowi. " +
                    "GeoAPP nie scrapuje treści KW.";
            }
            catch (Exception ex)
            {
                return new EkwBrowseResult
                {
                    Success = false,
                    KwNumber = norm,
                    ViewMode = viewMode,
                    SearchUrl = SearchUrl,
                    SessionSheetText = sheet,
                    Message = "Nie udało się otworzyć przeglądarki: " + ex.Message
                };
            }
        }

        return new EkwBrowseResult
        {
            Success = true,
            OpenedBrowser = opened,
            KwNumber = norm,
            ViewMode = viewMode,
            SearchUrl = SearchUrl,
            SessionSheetText = sheet,
            Message = message
        };
    }

    public static string BuildSessionSheet(
        string kwNormalized,
        string court,
        string number8,
        string checkDigit,
        EkwViewMode viewMode,
        string? parcelNumber)
    {
        var sb = new StringBuilder();
        sb.AppendLine("GeoAPP — karta sesji e-KW");
        sb.AppendLine("========================================");
        sb.AppendLine($"Data: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"Portal: {OfficialPortalUrl}");
        sb.AppendLine($"Wyszukiwanie: {SearchUrl}");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(parcelNumber))
            sb.AppendLine($"Działka ewidencyjna: {parcelNumber.Trim()}");
        sb.AppendLine($"Numer KW: {kwNormalized}");
        sb.AppendLine($"  Kod wydziału: {court}");
        sb.AppendLine($"  Numer księgi: {number8}");
        sb.AppendLine($"  Cyfra kontrolna: {checkDigit}");
        sb.AppendLine($"Wybrany widok: {ViewModeLabel(viewMode)}");
        sb.AppendLine();
        sb.AppendLine("Instrukcja (oficjalny przepływ MS):");
        sb.AppendLine("1. Na stronie wyszukiwania uzupełnij kod wydziału / numer / cyfrę kontrolną.");
        sb.AppendLine("2. Potwierdź CAPTCHA „Nie jestem robotem”.");
        sb.AppendLine("3. Kliknij „Wyszukaj księgę”.");
        sb.AppendLine($"4. Wybierz przycisk: {BrowserButtonHint(viewMode)}.");
        sb.AppendLine("5. Przeglądaj działy I-O / I-Sp / II / III / IV; PDF przez druk przeglądarki lub „Zapisz PDF” poniżej.");
        sb.AppendLine();
        sb.AppendLine("Uwaga: GeoAPP nie loguje się automatycznie i nie pobiera treści KW poza przeglądarką użytkownika.");
        return sb.ToString();
    }

    public static string BrowserButtonHint(EkwViewMode mode) => mode switch
    {
        EkwViewMode.StanZupelny => "„Przeglądanie zupełnej treści KW”",
        EkwViewMode.StanAktualnyDotychczasowaPostac =>
            "„Przeglądanie aktualnej treści KW — dotychczasowa postać”",
        _ => "„Przeglądanie aktualnej treści KW”"
    };

    /// <summary>Zapisuje kartę sesji / treści jako PDF (ten sam silnik co protokoły/operaty).</summary>
    public static string SaveSessionPdf(string path, EkwBrowseResult session, string? extraContent = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.IsNullOrWhiteSpace(session.SessionSheetText)
            ? BuildSessionSheet(
                session.KwNumber,
                TryParseKw(session.KwNumber, out string c, out string n, out string d) ? c : "????",
                n.Length == 0 ? "00000000" : n,
                d.Length == 0 ? "?" : d,
                session.ViewMode,
                null)
            : session.SessionSheetText);
        if (!string.IsNullOrWhiteSpace(extraContent))
        {
            sb.AppendLine();
            sb.AppendLine("—— Treść / notatki użytkownika ——");
            sb.AppendLine(extraContent.Trim());
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllBytes(path, ProtocolDocumentExporter.BuildPdfBytes(sb.ToString()));
        return path;
    }
}
