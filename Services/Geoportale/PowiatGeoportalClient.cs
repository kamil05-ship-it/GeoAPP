using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Geoportale;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Geoportale;

/// <summary>
/// Klient geoportalu powiatowego: Connect/Discover (WFS/WMS), pobranie GML,
/// paczki operatów i zgłoszenie zmiany obszaru — live gdy endpoint znany, inaczej jasny stub.
/// Odseparowany od Differential GML / TurboMAP (hooki tylko).
/// </summary>
public static class PowiatGeoportalClient
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP/0.7.83 (PowiatGeoportal)");
        return c;
    }

    public static async Task<PowiatConnectResult> ConnectAndDiscoverAsync(
        PowiatGeoportalEntry entry,
        CancellationToken ct = default)
    {
        if (entry is null)
            return Fail("Brak wpisu geoportalu.", PowiatDiscoverStatus.Failed);

        // Offline demo / smoke — nie wołaj sieci dla example.local
        if (IsDemoHost(entry.WfsEndpoint) || IsDemoHost(entry.PortalUrl))
        {
            return new PowiatConnectResult
            {
                Success = true,
                Status = PowiatDiscoverStatus.StubOnly,
                Message = "DEMO: połączenie mock (example.local) — bez sieci. Uzupełnij prawdziwy WFS w katalogu.",
                WfsTitle = "Mock WFS DEMO",
                WfsTypeNames = new[] { "dzialki", "budynki", "gesut:przewod" },
                WmsReachable = false,
                RawFingerprint = "demo-mock"
            };
        }

        var types = new List<string>();
        string title = "";
        string? fingerprint = null;
        bool wfsOk = false;
        string wfsMsg = "";

        if (!string.IsNullOrWhiteSpace(entry.WfsEndpoint))
        {
            ApplyAuthToWfs(entry);
            try
            {
                WfsCapabilitiesInfo caps = await DrawingWfsService
                    .GetCapabilitiesAsync(entry.WfsEndpoint, ct).ConfigureAwait(false);
                title = caps.Title;
                fingerprint = caps.RawFingerprint;
                types.AddRange(caps.TypeNames);
                wfsOk = caps.TypeNames.Count > 0
                        || !caps.Message.Contains("Błąd", StringComparison.OrdinalIgnoreCase);
                wfsMsg = caps.Message;
            }
            catch (Exception ex)
            {
                wfsMsg = "WFS: " + ex.Message;
            }
        }
        else
        {
            wfsMsg = "Brak URL WFS — podaj endpoint w katalogu (edycja użytkownika) lub Discover po WMS.";
        }

        bool wmsOk = false;
        if (!string.IsNullOrWhiteSpace(entry.WmsEndpoint) && !IsDemoHost(entry.WmsEndpoint))
        {
            try
            {
                string url = AppendQuery(entry.WmsEndpoint, "SERVICE=WMS&REQUEST=GetCapabilities");
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                ApplyBasicAuth(req, entry);
                using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                wmsOk = resp.IsSuccessStatusCode;
            }
            catch
            {
                wmsOk = false;
            }
        }

        if (wfsOk)
        {
            return new PowiatConnectResult
            {
                Success = true,
                Status = wmsOk ? PowiatDiscoverStatus.Ok : PowiatDiscoverStatus.Partial,
                Message = $"Połączono · WFS OK · {wfsMsg}" + (wmsOk ? " · WMS OK" : " · WMS niedostępny/pominięty"),
                WfsTitle = title,
                WfsTypeNames = types,
                WmsReachable = wmsOk,
                RawFingerprint = fingerprint
            };
        }

        if (!string.IsNullOrWhiteSpace(entry.PortalUrl) && !IsDemoHost(entry.PortalUrl))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, entry.PortalUrl);
                ApplyBasicAuth(req, entry);
                using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode || (int)resp.StatusCode is >= 300 and < 500)
                {
                    return new PowiatConnectResult
                    {
                        Success = true,
                        Status = PowiatDiscoverStatus.Partial,
                        Message = $"Portal WWW osiągalny, ale WFS nieodkryty ({wfsMsg}). Uzupełnij WFS ręcznie.",
                        WfsTitle = title,
                        WfsTypeNames = types,
                        WmsReachable = wmsOk,
                        RawFingerprint = fingerprint
                    };
                }
            }
            catch
            {
                // fall through
            }
        }

        return new PowiatConnectResult
        {
            Success = false,
            Status = string.IsNullOrWhiteSpace(entry.WfsEndpoint)
                ? PowiatDiscoverStatus.StubOnly
                : PowiatDiscoverStatus.Failed,
            Message = string.IsNullOrWhiteSpace(entry.WfsEndpoint)
                ? "Brak WFS — dodaj endpoint w katalogu użytkownika (Połącz = discover)."
                : "Nie udało się połączyć: " + wfsMsg,
            WfsTitle = title,
            WfsTypeNames = types,
            WmsReachable = wmsOk,
            RawFingerprint = fingerprint
        };
    }

    /// <summary>
    /// Pobranie GML przez WFS GetFeature (live). Zostawia hint pod późniejszy GML różnicowy.
    /// </summary>
    public static async Task<PowiatActionResult> DownloadGmlAsync(
        PowiatGeoportalEntry entry,
        double minX, double minY, double maxX, double maxY,
        string? typeNames = null,
        string? outputDirectory = null,
        CancellationToken ct = default)
    {
        string? gate = PowiatProtectedSessionService.GateMessage(entry);
        if (!string.IsNullOrEmpty(gate))
            return new PowiatActionResult { Success = false, Message = gate };

        if (!entry.SupportsGmlDownload)
            return new PowiatActionResult { Success = false, Message = "Portal nie obsługuje pobierania GML w katalogu." };

        if (IsDemoHost(entry.WfsEndpoint) || string.IsNullOrWhiteSpace(entry.WfsEndpoint))
        {
            string dir = outputDirectory ?? Path.Combine(Path.GetTempPath(), "geoapp_geoportale");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"stub_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}.gml");
            const string stubGml = """
<?xml version="1.0"?>
<wfs:FeatureCollection xmlns:wfs="http://www.opengis.net/wfs/2.0" xmlns:gml="http://www.opengis.net/gml/3.2">
  <!-- STUB GeoAPP: brak live WFS — podmień endpoint w katalogu geoportali -->
  <wfs:member>
    <dzialka gml:id="STUB1" xmlns:gml="http://www.opengis.net/gml/3.2">
      <idDzialki>0/0</idDzialki>
      <gml:Polygon><gml:exterior><gml:LinearRing>
        <gml:posList>0 0 1 0 1 1 0 1 0 0</gml:posList>
      </gml:LinearRing></gml:exterior></gml:Polygon>
    </dzialka>
  </wfs:member>
</wfs:FeatureCollection>
""";
            await File.WriteAllTextAsync(path, stubGml, ct).ConfigureAwait(false);
            return new PowiatActionResult
            {
                Success = true,
                IsStub = true,
                Message = "STUB: zapisano przykładowy GML (brak live WFS). Hook różnicowy gotowy na kolejny etap.",
                OutputPath = path,
                FeatureCount = 1,
                GmlPayload = stubGml,
                DifferentialGmlHookHint = BuildDifferentialHookHint(entry.Id, path)
            };
        }

        ApplyAuthToWfs(entry);
        string types = string.IsNullOrWhiteSpace(typeNames) ? entry.DefaultWfsTypeNames : typeNames!;
        WfsFetchResult fetch = await DrawingWfsService.GetFeatureAsync(
            entry.WfsEndpoint, types, entry.Crs,
            minX, minY, maxX, maxY,
            attributeFilter: null, maxFeatures: 500, useCache: true, ct).ConfigureAwait(false);

        if (!fetch.Success || string.IsNullOrWhiteSpace(fetch.GmlPayload))
        {
            return new PowiatActionResult
            {
                Success = false,
                Message = "Pobranie GML nieudane: " + fetch.Message,
                GmlPayload = fetch.GmlPayload
            };
        }

        string outDir = outputDirectory ?? Path.Combine(Path.GetTempPath(), "geoapp_geoportale");
        Directory.CreateDirectory(outDir);
        string outPath = Path.Combine(outDir, $"gml_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}.gml");
        DrawingWfsService.ExportFetchedGml(outPath, fetch.GmlPayload);
        return new PowiatActionResult
        {
            Success = true,
            IsStub = false,
            Message = fetch.Message + " · zapisano GML.",
            OutputPath = outPath,
            FeatureCount = fetch.FeatureCount,
            GmlPayload = fetch.GmlPayload,
            DifferentialGmlHookHint = BuildDifferentialHookHint(entry.Id, outPath)
        };
    }

    /// <summary>Paczka operatów — LIVE GET gdy OperatyApiUrl; inaczej jasny stub lokalny.</summary>
    public static async Task<PowiatActionResult> DownloadOperatPackageAsync(
        PowiatGeoportalEntry entry,
        string? workNoticeNumber = null,
        string? outputDirectory = null,
        CancellationToken ct = default)
    {
        string? gate = PowiatProtectedSessionService.GateMessage(entry);
        if (!string.IsNullOrEmpty(gate))
            return new PowiatActionResult { Success = false, Message = gate };

        string dir = outputDirectory ?? Path.Combine(Path.GetTempPath(), "geoapp_geoportale", "operaty");
        Directory.CreateDirectory(dir);

        if (entry.SupportsOperatyLive && !string.IsNullOrWhiteSpace(entry.OperatyApiUrl))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, entry.OperatyApiUrl);
                ApplyBasicAuth(req, entry);
                string? apiKey = PowiatGeoportalCredentialStore.ResolveApiKey(entry);
                if (!string.IsNullOrWhiteSpace(apiKey))
                    req.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);
                using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    return new PowiatActionResult
                    {
                        Success = false,
                        Message = $"Operaty API HTTP {(int)resp.StatusCode}: {Truncate(Encoding.UTF8.GetString(bytes), 200)}"
                    };
                }
                string ext = GuessExt(resp.Content.Headers.ContentType?.MediaType) ?? ".bin";
                string path = Path.Combine(dir, $"operaty_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}");
                await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
                return new PowiatActionResult
                {
                    Success = true,
                    IsStub = false,
                    Message = "LIVE: pobrano paczkę operatów z API ośrodka.",
                    OutputPath = path
                };
            }
            catch (Exception ex)
            {
                return new PowiatActionResult { Success = false, Message = "Operaty API: " + ex.Message };
            }
        }

        string stubPath = Path.Combine(dir, $"operaty_STUB_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        var sb = new StringBuilder();
        sb.AppendLine("STUB — paczka operatów z geoportalu powiatowego");
        sb.AppendLine($"Portal: {entry.Name} ({entry.Id})");
        sb.AppendLine($"TERYT: {entry.TerytPowiat}");
        sb.AppendLine($"Zgłoszenie/praca: {workNoticeNumber ?? "(brak)"}");
        sb.AppendLine($"Czas: {DateTimeOffset.Now:O}");
        sb.AppendLine();
        sb.AppendLine("Endpoint OperatyApiUrl nie jest znany dla tego ośrodka.");
        sb.AppendLine("Ustaw SupportsOperatyLive + OperatyApiUrl w katalogu użytkownika,");
        sb.AppendLine("albo pobierz paczkę z e-usług PODGiK i zaimportuj w module Operaty.");
        sb.AppendLine($"Portal WWW: {entry.PortalUrl}");
        await File.WriteAllTextAsync(stubPath, sb.ToString(), ct).ConfigureAwait(false);
        return new PowiatActionResult
        {
            Success = true,
            IsStub = true,
            Message = "STUB: brak znanego API operatów — zapisano instrukcję lokalną. Ustaw OperatyApiUrl gdy znane.",
            OutputPath = stubPath
        };
    }

    /// <summary>Zgłoszenie zmiany obszaru — LIVE POST gdy API; inaczej draft JSON/TXT.</summary>
    public static async Task<PowiatActionResult> SubmitZgloszenieZmianyObszaruAsync(
        PowiatGeoportalEntry entry,
        ZgloszenieZmianyObszaruDraft draft,
        string? outputDirectory = null,
        CancellationToken ct = default)
    {
        string? gate = PowiatProtectedSessionService.GateMessage(entry);
        if (!string.IsNullOrEmpty(gate))
            return new PowiatActionResult { Success = false, Message = gate };

        draft.PortalId = entry.Id;
        draft.PortalName = entry.Name;
        draft.TerytPowiat = entry.TerytPowiat;
        if (string.IsNullOrWhiteSpace(draft.DataOd))
            draft.DataOd = DateTime.Now.ToString("yyyy-MM-dd");
        draft.CreatedAt = DateTimeOffset.Now;

        string dir = outputDirectory ?? Path.Combine(Path.GetTempPath(), "geoapp_geoportale", "zgloszenia");
        Directory.CreateDirectory(dir);

        if (entry.SupportsZgloszenieLive && !string.IsNullOrWhiteSpace(entry.ZgloszenieApiUrl))
        {
            try
            {
                string json = JsonSerializer.Serialize(draft, JsonOpts);
                using var req = new HttpRequestMessage(HttpMethod.Post, entry.ZgloszenieApiUrl)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
                ApplyBasicAuth(req, entry);
                string? apiKey = PowiatGeoportalCredentialStore.ResolveApiKey(entry);
                if (!string.IsNullOrWhiteSpace(apiKey))
                    req.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);
                using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                string path = Path.Combine(dir, $"zgloszenie_LIVE_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}.json");
                await File.WriteAllTextAsync(path, body, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    return new PowiatActionResult
                    {
                        Success = false,
                        Message = $"Zgłoszenie API HTTP {(int)resp.StatusCode}: {Truncate(body, 240)}",
                        OutputPath = path
                    };
                }
                return new PowiatActionResult
                {
                    Success = true,
                    IsStub = false,
                    Message = "LIVE: wysłano zgłoszenie zmiany obszaru.",
                    OutputPath = path
                };
            }
            catch (Exception ex)
            {
                return new PowiatActionResult { Success = false, Message = "Zgłoszenie API: " + ex.Message };
            }
        }

        string draftPath = Path.Combine(dir, $"zgloszenie_STUB_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}.json");
        string draftJson = JsonSerializer.Serialize(draft, JsonOpts);
        await File.WriteAllTextAsync(draftPath, draftJson, ct).ConfigureAwait(false);
        string readme = Path.Combine(dir, Path.GetFileNameWithoutExtension(draftPath) + ".txt");
        await File.WriteAllTextAsync(readme, """
STUB — zgłoszenie zmiany obszaru / prac geodezyjnych
====================================================
Brak znanego publicznego API e-usług dla tego powiatu.
Zapisano lokalny draft JSON do ręcznego złożenia w portalu PODGiK / e-usługach.
Ustaw SupportsZgloszenieLive + ZgloszenieApiUrl w katalogu użytkownika, gdy ośrodek udostępni endpoint.
""", ct).ConfigureAwait(false);

        return new PowiatActionResult
        {
            Success = true,
            IsStub = true,
            Message = "STUB: zapisano draft zgłoszenia zmiany obszaru (JSON). Wyślij w e-usługach ośrodka lub podaj ZgloszenieApiUrl.",
            OutputPath = draftPath
        };
    }

    public static string BuildDifferentialHookHint(string portalId, string gmlPath) =>
        $"differential-gml:v1|portal={portalId}|baseline={gmlPath}|note=hook-for-worker-bc-0bfea18c";

    private static void ApplyAuthToWfs(PowiatGeoportalEntry entry)
    {
        string? key = PowiatGeoportalCredentialStore.ResolveApiKey(entry);
        DrawingWfsService.ApiKey = key;
        // Basic auth dla HttpClient DrawingWfsService nie jest eksponowane — klucz API jest głównym wzorcem Usług.
        // Login/hasło stosujemy przy bezpośrednich żądaniach (WMS HEAD, operaty, zgłoszenie).
    }

    private static void ApplyBasicAuth(HttpRequestMessage req, PowiatGeoportalEntry entry)
    {
        if (entry.AuthMode != PowiatAuthMode.BasicLogin) return;
        var cred = PowiatGeoportalCredentialStore.Get(entry.Id);
        if (string.IsNullOrWhiteSpace(cred.Username) || string.IsNullOrWhiteSpace(cred.PasswordOrToken))
            return;
        string token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{cred.Username}:{cred.PasswordOrToken}"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
    }

    private static PowiatConnectResult Fail(string msg, PowiatDiscoverStatus st) => new()
    {
        Success = false,
        Message = msg,
        Status = st
    };

    private static bool IsDemoHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        return url.Contains("example.local", StringComparison.OrdinalIgnoreCase)
               || url.Contains("example.com", StringComparison.OrdinalIgnoreCase);
    }

    private static string AppendQuery(string endpoint, string query)
    {
        string baseUrl = endpoint.Trim();
        char join = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return baseUrl + join + query;
    }

    private static string Sanitize(string id)
    {
        var sb = new StringBuilder();
        foreach (char c in id)
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        return sb.Length == 0 ? "portal" : sb.ToString();
    }

    private static string? GuessExt(string? media) => media switch
    {
        "application/zip" => ".zip",
        "application/pdf" => ".pdf",
        "application/json" => ".json",
        "text/plain" => ".txt",
        "application/gml+xml" or "text/xml" or "application/xml" => ".gml",
        _ => null
    };

    private static string Truncate(string s, int max) =>
        string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max] + "…";
}
