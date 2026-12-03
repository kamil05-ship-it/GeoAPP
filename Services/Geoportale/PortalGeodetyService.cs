using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Geoportale;

namespace GeoAPP.Services.Geoportale;

/// <summary>
/// Integracja z <b>Portal Geodety</b> (praktyka PL) — WebEWID / iKonto / GEOPOZ.
/// Pierwszy slice: katalog URL, probe HTTP, otwarcie przeglądarki, paczka pól do formularza WWW.
/// Brak publicznego REST do zgłoszeń — nie udajemy POST API. WMS/WMTS nie składa zgłoszeń.
/// </summary>
public static class PortalGeodetyService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP/0.7.85 (PortalGeodety)");
        return c;
    }

    /// <summary>Wykrywa rodzinę z URL (ścieżka / host).</summary>
    public static PortalGeodetyVendor DetectVendor(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return PortalGeodetyVendor.Unknown;
        string u = url.Trim();
        if (u.Contains("webewid", StringComparison.OrdinalIgnoreCase)
            || u.Contains("/e-uslugi/portal-geodety", StringComparison.OrdinalIgnoreCase)
            || u.Contains("portal-geodety", StringComparison.OrdinalIgnoreCase))
            return PortalGeodetyVendor.WebEwid;
        if (u.Contains("ikonto", StringComparison.OrdinalIgnoreCase)
            || u.Contains("ikerg", StringComparison.OrdinalIgnoreCase)
            || u.Contains("origin=IKERG", StringComparison.OrdinalIgnoreCase))
            return PortalGeodetyVendor.IKonto;
        if (u.Contains("geopoz", StringComparison.OrdinalIgnoreCase))
            return PortalGeodetyVendor.Geopoz;
        return PortalGeodetyVendor.Other;
    }

    /// <summary>
    /// Buduje typowy URL WebEWID Portal Geodety z hosta (np. koszalinski.webewid.pl).
    /// Nie gwarantuje istnienia — wymaga weryfikacji / probe.
    /// </summary>
    public static string BuildWebEwidPortalGeodetyUrl(string hostOrBase, int? port = null)
    {
        string h = hostOrBase.Trim().TrimEnd('/');
        if (h.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || h.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (h.Contains("portal-geodety", StringComparison.OrdinalIgnoreCase))
                return h;
            return h.TrimEnd('/') + "/e-uslugi/portal-geodety";
        }
        string schemeHost = port is > 0 and not 443
            ? $"https://{h}:{port}"
            : $"https://{h}";
        return schemeHost + "/e-uslugi/portal-geodety";
    }

    public static string ResolveUrl(PowiatGeoportalEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.PortalGeodetyUrl))
            return entry.PortalGeodetyUrl.Trim();
        return "";
    }

    public static async Task<(bool Reachable, string Message)> ProbeAsync(
        string? url,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url))
            return (false, "Brak URL Portalu Geodety w katalogu.");
        if (url.Contains("example.local", StringComparison.OrdinalIgnoreCase)
            || url.Contains("example.com", StringComparison.OrdinalIgnoreCase))
            return (true, "DEMO: mock Portal Geodety (example.local) — bez sieci.");

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            // 200–499 często OK (login page / redirect / auth challenge)
            if (code is >= 200 and < 500)
                return (true, $"Portal Geodety osiągalny (HTTP {code}). Login w przeglądarce — konto z PODGiK.");
            return (false, $"Portal Geodety HTTP {code}.");
        }
        catch (Exception ex)
        {
            // HEAD bywa zablokowany — spróbuj GET
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                int code = (int)resp.StatusCode;
                if (code is >= 200 and < 500)
                    return (true, $"Portal Geodety osiągalny GET (HTTP {code}).");
                return (false, $"Portal Geodety GET HTTP {code}: {ex.Message}");
            }
            catch (Exception ex2)
            {
                return (false, "Portal Geodety niedostępny: " + ex2.Message);
            }
        }
    }

    /// <summary>Otwiera URL Portalu Geodety w domyślnej przeglądarce (UseShellExecute).</summary>
    public static PowiatActionResult OpenInBrowser(PowiatGeoportalEntry entry)
    {
        string url = ResolveUrl(entry);
        if (string.IsNullOrWhiteSpace(url))
        {
            return new PowiatActionResult
            {
                Success = false,
                Channel = ZgloszenieChannel.FormPackageOnly,
                Message = "Brak PortalGeodetyUrl — uzupełnij w katalogu (np. https://….webewid.pl/e-uslugi/portal-geodety)."
            };
        }

        if (url.Contains("example.local", StringComparison.OrdinalIgnoreCase))
        {
            return new PowiatActionResult
            {
                Success = true,
                IsStub = true,
                Channel = ZgloszenieChannel.PortalGeodetyBrowser,
                Message = "DEMO: pominięto otwarcie przeglądarki (example.local). W produkcji: login PODGiK w Portalu Geodety."
            };
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            var vendor = entry.PortalGeodetyVendor != PortalGeodetyVendor.Unknown
                ? entry.PortalGeodetyVendor
                : DetectVendor(url);
            return new PowiatActionResult
            {
                Success = true,
                IsStub = false,
                Channel = ZgloszenieChannel.PortalGeodetyBrowser,
                Message = $"Otwarto Portal Geodety ({vendor}) w przeglądarce. Zaloguj się kontem z PODGiK — GeoAPP nie wysyła zgłoszeń przez WMS/REST."
            };
        }
        catch (Exception ex)
        {
            return new PowiatActionResult
            {
                Success = false,
                Channel = ZgloszenieChannel.PortalGeodetyBrowser,
                Message = "Nie udało się otworzyć przeglądarki: " + ex.Message + " · URL: " + url
            };
        }
    }

    /// <summary>
    /// Paczka formularza pod Portal Geodety: manifest + draft + WKT + checklista + README luk.
    /// Nie jest to „fake REST” — to dane do wklejenia w formularz WWW po zalogowaniu.
    /// </summary>
    public static async Task<PowiatActionResult> ExportFormPackageAsync(
        PowiatGeoportalEntry entry,
        ZgloszenieZmianyObszaruDraft draft,
        string? outputDirectory = null,
        bool alsoOpenBrowser = false,
        CancellationToken ct = default)
    {
        string? gate = PowiatProtectedSessionService.GateMessage(entry);
        if (!string.IsNullOrEmpty(gate))
            return new PowiatActionResult { Success = false, Message = gate };

        draft.PortalId = entry.Id;
        draft.PortalName = entry.Name;
        draft.TerytPowiat = entry.TerytPowiat;
        draft.PortalGeodetyUrl = ResolveUrl(entry);
        draft.PortalGeodetyVendor = (entry.PortalGeodetyVendor != PortalGeodetyVendor.Unknown
            ? entry.PortalGeodetyVendor
            : DetectVendor(draft.PortalGeodetyUrl)).ToString();
        if (string.IsNullOrWhiteSpace(draft.DataOd))
            draft.DataOd = DateTime.Now.ToString("yyyy-MM-dd");
        draft.CreatedAt = DateTimeOffset.Now;

        string root = outputDirectory ?? Path.Combine(Path.GetTempPath(), "geoapp_geoportale", "portal_geodety");
        string dir = Path.Combine(root, $"pakiet_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}");
        Directory.CreateDirectory(dir);

        string draftPath = Path.Combine(dir, "draft.json");
        await File.WriteAllTextAsync(draftPath, JsonSerializer.Serialize(draft, JsonOpts), ct).ConfigureAwait(false);

        string wktPath = Path.Combine(dir, "obszar.wkt");
        await File.WriteAllTextAsync(wktPath, draft.BboxOrPolygonWkt ?? "", ct).ConfigureAwait(false);

        var manifest = new
        {
            schema = "geoapp.portal-geodety.package.v1",
            channel = string.IsNullOrWhiteSpace(draft.PortalGeodetyUrl)
                ? ZgloszenieChannel.FormPackageOnly.ToString()
                : ZgloszenieChannel.PortalGeodetyBrowser.ToString(),
            createdAt = DateTimeOffset.Now,
            portalId = entry.Id,
            portalName = entry.Name,
            teryt = entry.TerytPowiat,
            portalGeodetyUrl = draft.PortalGeodetyUrl,
            vendor = draft.PortalGeodetyVendor,
            mapServicesNote = "WMS/WMTS służą tylko do podkładów mapowych — nie składają zgłoszeń.",
            authNote = "Login/hasło wydaje PODGiK po wniosku o dostęp do Portalu Geodety (WebEWID/iKonto/…).",
            gaps = GapsDocument(),
            files = new[] { "draft.json", "obszar.wkt", "checklist.txt", "README.md", "manifest.json" }
        };
        string manifestPath = Path.Combine(dir, "manifest.json");
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, JsonOpts), ct)
            .ConfigureAwait(false);

        var checklist = new StringBuilder();
        checklist.AppendLine("CHECKLISTA pól → Portal Geodety (formularz WWW)");
        checklist.AppendLine("================================================");
        checklist.AppendLine($"Portal: {entry.Name}");
        checklist.AppendLine($"URL: {draft.PortalGeodetyUrl}");
        checklist.AppendLine($"Vendor: {draft.PortalGeodetyVendor}");
        checklist.AppendLine();
        checklist.AppendLine($"[ ] Nr u wykonawcy / zgłoszenia: {draft.NumerZgloszenia}");
        checklist.AppendLine($"[ ] Obiekt / nieruchomość: {draft.Obiekt}");
        checklist.AppendLine($"[ ] Zakres / cel prac: {draft.ZakresPrac}");
        checklist.AppendLine($"[ ] Wykonawca: {draft.Wykonawca}");
        checklist.AppendLine($"[ ] Data od: {draft.DataOd}  do: {draft.DataDo}");
        checklist.AppendLine($"[ ] Zakres WKT / bbox (obszar.wkt): {Truncate(draft.BboxOrPolygonWkt, 120)}");
        checklist.AppendLine($"[ ] Uwagi: {draft.Uwagi}");
        checklist.AppendLine();
        checklist.AppendLine("WebEWID: zakres można wczytać z pliku tekstowego WKT w formularzu zgłoszenia.");
        checklist.AppendLine("Po wysłaniu w Portalu: status w „Prace oczekujące” / „Prace przyjęte”; materiały po opłacie.");
        await File.WriteAllTextAsync(Path.Combine(dir, "checklist.txt"), checklist.ToString(), ct)
            .ConfigureAwait(false);

        await File.WriteAllTextAsync(Path.Combine(dir, "README.md"), BuildReadme(entry, draft), ct)
            .ConfigureAwait(false);

        string openMsg = "";
        if (alsoOpenBrowser && !string.IsNullOrWhiteSpace(draft.PortalGeodetyUrl))
        {
            var open = OpenInBrowser(entry);
            openMsg = " · " + open.Message;
        }

        bool hasPortal = !string.IsNullOrWhiteSpace(draft.PortalGeodetyUrl);
        return new PowiatActionResult
        {
            Success = true,
            IsStub = false,
            Channel = hasPortal ? ZgloszenieChannel.PortalGeodetyBrowser : ZgloszenieChannel.FormPackageOnly,
            Message = (hasPortal
                ? "Paczka Portalu Geodety zapisana (pola + WKT + checklista). Złóż zgłoszenie w przeglądarce po loginie PODGiK."
                : "Paczka formularza zapisana — brak URL Portalu Geodety; uzupełnij katalog i otwórz portal.")
                + openMsg,
            OutputPath = dir
        };
    }

    public static string GapsDocument() => """
Luki (świadomie — nie fake REST):
1. Brak publicznego REST API zgłoszeń w typowym Portalu Geodety (WebEWID/iKonto) — UI przeglądarkowy + sesja cookie.
2. GeoAPP nie loguje automatycznie ani nie scrapuje chronionych pobrań (materiały/operaty) — wymaga konta PODGiK w przeglądarce.
3. WMS/WMTS = wyłącznie warstwy mapowe; nie służą do zgłoszeń / zmiany obszaru.
4. Profil zaufany / ePUAP bywa wymagany przy e-usługach „dla każdego”; Portal Geodety geodety = zwykle login+hasło z wniosku.
5. Kolejny etap: opcjonalny import GML/ZIP pobrany ręcznie z Portalu → Operaty / ΔGML; deep-linki vendor-specific gdy udokumentowane.
""";

    private static string BuildReadme(PowiatGeoportalEntry entry, ZgloszenieZmianyObszaruDraft draft) => $"""
# Paczka GeoAPP → Portal Geodety

Powiat/portal: **{entry.Name}** (TERYT {entry.TerytPowiat})
Portal Geodety: {draft.PortalGeodetyUrl}
Vendor: {draft.PortalGeodetyVendor}

## Jak użyć
1. Otwórz URL Portalu Geodety (przycisk w GeoAPP lub link powyżej).
2. Zaloguj się loginem/hasłem wydanym przez PODGiK (wniosek o dostęp — nie ma uniwersalnego REST).
3. Nowe zgłoszenie pracy / zmiana obszaru — wklej pola z `checklist.txt` / `draft.json`.
4. Zakres: wczytaj `obszar.wkt` (WebEWID obsługuje WKT w formularzu zakresu).
5. Materiały i operaty pobieraj w Portalu po opłacie; w GeoAPP zaimportuj pliki (Operaty / GML).

## Czego NIE robi WMS/WMTS
Usługi mapowe (WMS/WMTS) w module Geoportale służą wyłącznie do podkładów i przeglądu warstw.
**Nie** wysyłają zgłoszeń i **nie** zastępują Portalu Geodety.

## Luki
{GapsDocument()}
""";

    private static string Sanitize(string id)
    {
        var sb = new StringBuilder();
        foreach (char c in id)
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        return sb.Length == 0 ? "portal" : sb.ToString();
    }

    private static string Truncate(string? s, int max) =>
        string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max] + "…";
}
