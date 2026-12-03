using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Geoportale;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Geoportale;

/// <summary>
/// Klient geoportalu powiatowego (wsparcie panelu wykonawcy robót):
/// • Connect/Discover: WMS/WMTS (podkład) + opcjonalnie WFS (GML) + probe Portalu Geodety;
/// • Dodanie warstwy do Rysowania;
/// • GML przez WFS + hook ΔGML;
/// • Zgłoszenia / materiały: <b>Portal Geodety</b> (przeglądarka + paczka pól) — nie fake REST, nie WMS.
/// </summary>
public static class PowiatGeoportalClient
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP/0.7.85 (PowiatGeoportal)");
        return c;
    }

    public static async Task<PowiatConnectResult> ConnectAndDiscoverAsync(
        PowiatGeoportalEntry entry,
        CancellationToken ct = default)
    {
        if (entry is null)
            return Fail("Brak wpisu geoportalu.", PowiatDiscoverStatus.Failed);

        if (IsDemoHost(entry.WmsEndpoint) || IsDemoHost(entry.WmtsEndpoint)
            || IsDemoHost(entry.WfsEndpoint) || IsDemoHost(entry.PortalUrl)
            || IsDemoHost(entry.PortalGeodetyUrl))
        {
            return new PowiatConnectResult
            {
                Success = true,
                Status = PowiatDiscoverStatus.StubOnly,
                Message = "DEMO: mock (example.local) — WMS/WMTS warstwy + Portal Geodety bez sieci.",
                WmsTitle = "Mock WMS DEMO",
                WmsReachable = true,
                WmtsReachable = false,
                MapLayers =
                [
                    new PowiatMapLayerInfo
                    {
                        Name = "dzialki", Title = "Działki (mock)", Service = "WMS",
                        Endpoint = entry.WmsEndpoint, CrsHint = entry.Crs
                    },
                    new PowiatMapLayerInfo
                    {
                        Name = "budynki", Title = "Budynki (mock)", Service = "WMS",
                        Endpoint = entry.WmsEndpoint, CrsHint = entry.Crs
                    },
                    new PowiatMapLayerInfo
                    {
                        Name = "ORTOFOTOMAPA", Title = "Orto (mock WMTS)", Service = "WMTS",
                        Endpoint = entry.WmtsEndpoint, CrsHint = entry.Crs
                    }
                ],
                WfsTitle = "Mock WFS DEMO",
                WfsTypeNames = new[] { "dzialki", "budynki", "gesut:przewod" },
                PortalGeodetyReachable = !string.IsNullOrWhiteSpace(entry.PortalGeodetyUrl),
                PortalGeodetyProbeMessage = "DEMO Portal Geodety",
                RawFingerprint = "demo-mock"
            };
        }

        var layers = new List<PowiatMapLayerInfo>();
        string wmsTitle = "";
        string? fingerprint = null;
        bool wmsOk = false;
        string wmsMsg = "";

        if (!string.IsNullOrWhiteSpace(entry.WmsEndpoint))
        {
            try
            {
                WmsCapabilitiesInfo caps = await DrawingWmsService
                    .GetCapabilitiesAsync(entry.WmsEndpoint, ct).ConfigureAwait(false);
                wmsTitle = caps.Title;
                fingerprint = caps.RawFingerprint;
                wmsOk = caps.Layers.Count > 0
                        || !caps.Message.Contains("Błąd", StringComparison.OrdinalIgnoreCase)
                           && !caps.Message.Contains("HTTP", StringComparison.OrdinalIgnoreCase);
                // Soft OK: HTTP 200 with 0 layers still counts as reachable probe
                if (caps.Layers.Count > 0) wmsOk = true;
                else if (caps.Message.StartsWith("OK", StringComparison.OrdinalIgnoreCase)) wmsOk = true;
                else if (!caps.Message.Contains("HTTP", StringComparison.OrdinalIgnoreCase)
                         && !caps.Message.Contains("Błąd", StringComparison.OrdinalIgnoreCase)
                         && !caps.Message.Contains("Pusta", StringComparison.OrdinalIgnoreCase))
                    wmsOk = true;

                // Re-probe: if we got layers OR successful parse with any content
                if (caps.Layers.Count > 0)
                {
                    wmsOk = true;
                    foreach (var l in caps.Layers)
                    {
                        layers.Add(new PowiatMapLayerInfo
                        {
                            Name = l.Name,
                            Title = l.Title,
                            Service = "WMS",
                            Endpoint = entry.WmsEndpoint,
                            CrsHint = entry.Crs
                        });
                    }
                }
                else
                {
                    // Still try raw GetCapabilities reachability
                    string url = AppendQuery(entry.WmsEndpoint, "SERVICE=WMS&REQUEST=GetCapabilities");
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    ApplyBasicAuth(req, entry);
                    using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                    wmsOk = resp.IsSuccessStatusCode;
                }
                wmsMsg = caps.Message;
            }
            catch (Exception ex)
            {
                wmsMsg = "WMS: " + ex.Message;
            }
        }
        else
        {
            wmsMsg = "Brak URL WMS — podaj endpoint w katalogu.";
        }

        bool wmtsOk = false;
        string wmtsMsg = "";
        if (!string.IsNullOrWhiteSpace(entry.WmtsEndpoint))
        {
            try
            {
                WmtsCapabilitiesInfo caps = await DrawingWmtsService
                    .GetCapabilitiesAsync(entry.WmtsEndpoint, ct).ConfigureAwait(false);
                wmtsOk = caps.Layers.Count > 0;
                if (string.IsNullOrEmpty(fingerprint))
                    fingerprint = caps.RawFingerprint;
                foreach (var l in caps.Layers)
                {
                    layers.Add(new PowiatMapLayerInfo
                    {
                        Name = l.Identifier,
                        Title = l.Title,
                        Service = "WMTS",
                        Endpoint = entry.WmtsEndpoint,
                        CrsHint = entry.Crs
                    });
                }
                wmtsMsg = caps.Message;
                if (!wmtsOk && !caps.Message.Contains("HTTP", StringComparison.OrdinalIgnoreCase)
                    && !caps.Message.Contains("Błąd", StringComparison.OrdinalIgnoreCase))
                {
                    // reachable but empty layer list
                    wmtsOk = caps.Message.StartsWith("OK", StringComparison.OrdinalIgnoreCase)
                             || caps.RawFingerprint is not null;
                }
            }
            catch (Exception ex)
            {
                wmtsMsg = "WMTS: " + ex.Message;
            }
        }

        var types = new List<string>();
        string wfsTitle = "";
        bool wfsOk = false;
        string wfsMsg = "";
        if (!string.IsNullOrWhiteSpace(entry.WfsEndpoint))
        {
            ApplyAuthToWfs(entry);
            try
            {
                WfsCapabilitiesInfo caps = await DrawingWfsService
                    .GetCapabilitiesAsync(entry.WfsEndpoint, ct).ConfigureAwait(false);
                wfsTitle = caps.Title;
                if (string.IsNullOrEmpty(fingerprint))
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
            wfsMsg = "Brak WFS (opcjonalnie — GML/wektor).";
        }

        bool portalOk = false;
        string? portalMsg = null;
        string portalUrl = PortalGeodetyService.ResolveUrl(entry);
        if (!string.IsNullOrWhiteSpace(portalUrl))
        {
            var probe = await PortalGeodetyService.ProbeAsync(portalUrl, ct).ConfigureAwait(false);
            portalOk = probe.Reachable;
            portalMsg = probe.Message;
        }
        else
        {
            portalMsg = "Brak PortalGeodetyUrl — zgłoszenia: uzupełnij URL (WebEWID …/portal-geodety).";
        }

        bool mapOk = wmsOk || wmtsOk || layers.Count > 0;
        if (mapOk || wfsOk)
        {
            var parts = new List<string>();
            if (wmsOk || layers.Any(l => l.Service == "WMS"))
                parts.Add($"WMS {(wmsOk ? "OK" : "?")} ({layers.Count(l => l.Service == "WMS")} warstw)");
            else
                parts.Add("WMS —");
            if (!string.IsNullOrWhiteSpace(entry.WmtsEndpoint))
                parts.Add($"WMTS {(wmtsOk ? "OK" : "—")} ({layers.Count(l => l.Service == "WMTS")} warstw)");
            parts.Add(wfsOk ? $"WFS OK · {wfsMsg}" : $"WFS — ({wfsMsg})");
            parts.Add(portalOk ? "Portal Geodety OK" : "Portal Geodety —");

            PowiatDiscoverStatus st =
                mapOk && (wfsOk || string.IsNullOrWhiteSpace(entry.WfsEndpoint)) && (portalOk || string.IsNullOrWhiteSpace(portalUrl))
                    ? PowiatDiscoverStatus.Ok
                    : PowiatDiscoverStatus.Partial;

            return new PowiatConnectResult
            {
                Success = true,
                Status = st,
                Message = "Połączono · " + string.Join(" · ", parts)
                          + (string.IsNullOrEmpty(wmsMsg) ? "" : " · " + wmsMsg),
                WmsTitle = wmsTitle,
                WmsReachable = wmsOk,
                WmtsReachable = wmtsOk,
                MapLayers = layers,
                WfsTitle = wfsTitle,
                WfsTypeNames = types,
                PortalGeodetyReachable = portalOk,
                PortalGeodetyProbeMessage = portalMsg,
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
                        Message = $"Portal WWW osiągalny, ale WMS/WMTS/WFS nieodkryte ({wmsMsg}). Uzupełnij endpointy mapowe. · {portalMsg}",
                        MapLayers = layers,
                        WfsTypeNames = types,
                        WmsReachable = wmsOk,
                        WmtsReachable = wmtsOk,
                        PortalGeodetyReachable = portalOk,
                        PortalGeodetyProbeMessage = portalMsg,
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
            Status = string.IsNullOrWhiteSpace(entry.WmsEndpoint) && string.IsNullOrWhiteSpace(entry.WmtsEndpoint)
                ? PowiatDiscoverStatus.StubOnly
                : PowiatDiscoverStatus.Failed,
            Message = string.IsNullOrWhiteSpace(entry.WmsEndpoint) && string.IsNullOrWhiteSpace(entry.WmtsEndpoint)
                ? "Brak WMS/WMTS — dodaj endpoint mapowy w katalogu (główna ścieżka geoportalu)."
                : $"Nie udało się połączyć z usługami mapowymi: {wmsMsg} {wmtsMsg}",
            MapLayers = layers,
            WfsTitle = wfsTitle,
            WfsTypeNames = types,
            WmsReachable = wmsOk,
            WmtsReachable = wmtsOk,
            PortalGeodetyReachable = portalOk,
            PortalGeodetyProbeMessage = portalMsg,
            RawFingerprint = fingerprint
        };
    }

    /// <summary>Ustawia warstwę WMS jako podkład w dokumencie Rysowania projektu.</summary>
    public static PowiatActionResult ApplyMapLayerToDrawing(
        string? projectPath,
        PowiatGeoportalEntry entry,
        PowiatMapLayerInfo layer)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
        {
            return new PowiatActionResult
            {
                Success = false,
                Message = "Brak otwartego projektu — zapisz/otwórz projekt, aby dodać warstwę do Rysowania."
            };
        }

        if (layer.Service.Equals("WMTS", StringComparison.OrdinalIgnoreCase))
        {
            // Rysowanie używa DrawingWmsSettings; WMTS endpoint działa gdy LooksLikeWmts + GetTile path w odświeżaniu.
            // Zapisujemy URL WMTS + nazwę warstwy — ten sam panel WMS/WMTS w Usługach.
        }

        try
        {
            DrawingDocument doc = DrawingDocumentStore.LoadFromProject(projectPath);
            DrawingDocumentStore.EnsureDefaults(doc);
            doc.Wms ??= new DrawingWmsSettings();
            doc.Wms.Enabled = true;
            doc.Wms.Url = string.IsNullOrWhiteSpace(layer.Endpoint)
                ? (layer.Service.Equals("WMTS", StringComparison.OrdinalIgnoreCase)
                    ? entry.WmtsEndpoint
                    : entry.WmsEndpoint)
                : layer.Endpoint;
            doc.Wms.Layers = layer.Name;
            doc.Wms.Crs = string.IsNullOrWhiteSpace(layer.CrsHint) ? entry.Crs : layer.CrsHint;
            DrawingDocumentStore.SaveToProject(projectPath, doc);
            return new PowiatActionResult
            {
                Success = true,
                IsStub = false,
                Message = $"Dodano warstwę {layer.Service} „{layer.Name}” do Rysowania (WMS/podkład). Odśwież mapę w module Rysowanie."
            };
        }
        catch (Exception ex)
        {
            return new PowiatActionResult
            {
                Success = false,
                Message = "Nie udało się zapisać warstwy do projektu: " + ex.Message
            };
        }
    }

    /// <summary>
    /// Pobranie GML przez WFS GetFeature (live). Zostawia hint pod GML różnicowy.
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
  <!-- STUB GeoAPP: brak live WFS — GML wektorowe wymaga WFS; mapy = WMS/WMTS; zgłoszenia = Portal Geodety -->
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
                Message = "Brak live WFS — zapisano przykładowy GML. Uzupełnij WFS albo pobierz GML z Portalu Geodety po zgłoszeniu.",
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

    /// <summary>
    /// Materiały/operaty: preferuj Portal Geodety (przeglądarka). Rzadkie własne API tylko gdy SupportsOperatyLive.
    /// Nie udajemy REST powiatowego.
    /// </summary>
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
                        Message = $"Rzadkie API operatów HTTP {(int)resp.StatusCode}: {Truncate(Encoding.UTF8.GetString(bytes), 200)}"
                    };
                }
                string ext = GuessExt(resp.Content.Headers.ContentType?.MediaType) ?? ".bin";
                string path = Path.Combine(dir, $"operaty_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}");
                await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
                return new PowiatActionResult
                {
                    Success = true,
                    IsStub = false,
                    Message = "LIVE: pobrano paczkę z rzadkiego API ośrodka (nie Portal Geodety).",
                    OutputPath = path
                };
            }
            catch (Exception ex)
            {
                return new PowiatActionResult { Success = false, Message = "Operaty API: " + ex.Message };
            }
        }

        // Domyślna ścieżka: instrukcja + otwarcie Portalu Geodety
        string guidePath = Path.Combine(dir, $"operaty_PORTAL_GEODETY_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        var sb = new StringBuilder();
        sb.AppendLine("Materiały / operaty — Portal Geodety (nie REST, nie WMS)");
        sb.AppendLine("=======================================================");
        sb.AppendLine($"Portal mapowy: {entry.Name} ({entry.Id})");
        sb.AppendLine($"TERYT: {entry.TerytPowiat}");
        sb.AppendLine($"Zgłoszenie/praca: {workNoticeNumber ?? "(brak)"}");
        sb.AppendLine($"Czas: {DateTimeOffset.Now:O}");
        sb.AppendLine();
        string pg = PortalGeodetyService.ResolveUrl(entry);
        sb.AppendLine($"Portal Geodety URL: {(string.IsNullOrWhiteSpace(pg) ? "(uzupełnij w katalogu)" : pg)}");
        sb.AppendLine($"Vendor: {entry.PortalGeodetyVendor}");
        sb.AppendLine();
        sb.AppendLine("1. Otwórz Portal Geodety i zaloguj się (konto z PODGiK).");
        sb.AppendLine("2. Wybierz pracę / zgłoszenie → materiały zasobu / dokumenty.");
        sb.AppendLine("3. Pobierz ZIP/GML/PDF i zaimportuj w module Operaty lub GML w Rysowaniu.");
        sb.AppendLine();
        sb.AppendLine(PortalGeodetyService.GapsDocument());
        await File.WriteAllTextAsync(guidePath, sb.ToString(), ct).ConfigureAwait(false);

        string openExtra = "";
        if (!string.IsNullOrWhiteSpace(pg))
        {
            var open = PortalGeodetyService.OpenInBrowser(entry);
            openExtra = " · " + open.Message;
        }

        return new PowiatActionResult
        {
            Success = true,
            IsStub = false,
            Channel = string.IsNullOrWhiteSpace(pg)
                ? ZgloszenieChannel.FormPackageOnly
                : ZgloszenieChannel.PortalGeodetyBrowser,
            Message = "Brak publicznego API operatów — zapisano instrukcję Portalu Geodety; pobierz materiały po zalogowaniu."
                      + openExtra,
            OutputPath = guidePath
        };
    }

    /// <summary>
    /// Zgłoszenie / zmiana obszaru: paczka Portalu Geodety (+ opcjonalnie otwarcie przeglądarki).
    /// WMS nie składa zgłoszeń. Rzadkie ZgloszenieApiUrl tylko gdy SupportsZgloszenieLive.
    /// </summary>
    public static async Task<PowiatActionResult> SubmitZgloszenieZmianyObszaruAsync(
        PowiatGeoportalEntry entry,
        ZgloszenieZmianyObszaruDraft draft,
        string? outputDirectory = null,
        bool openPortalGeodety = true,
        CancellationToken ct = default)
    {
        // Rzadkie własne API — tylko gdy jawnie włączone (nie typowe dla powiatów)
        if (entry.SupportsZgloszenieLive && !string.IsNullOrWhiteSpace(entry.ZgloszenieApiUrl))
        {
            string? gate = PowiatProtectedSessionService.GateMessage(entry);
            if (!string.IsNullOrEmpty(gate))
                return new PowiatActionResult { Success = false, Message = gate };

            draft.PortalId = entry.Id;
            draft.PortalName = entry.Name;
            draft.TerytPowiat = entry.TerytPowiat;
            draft.CreatedAt = DateTimeOffset.Now;
            try
            {
                string json = System.Text.Json.JsonSerializer.Serialize(draft, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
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
                string dir = outputDirectory ?? Path.Combine(Path.GetTempPath(), "geoapp_geoportale", "zgloszenia");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, $"zgloszenie_RARE_API_{Sanitize(entry.Id)}_{DateTime.Now:yyyyMMdd_HHmmss}.json");
                await File.WriteAllTextAsync(path, body, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    return new PowiatActionResult
                    {
                        Success = false,
                        Channel = ZgloszenieChannel.RareCustomApi,
                        Message = $"Rzadkie API zgłoszeń HTTP {(int)resp.StatusCode}: {Truncate(body, 240)}",
                        OutputPath = path
                    };
                }
                return new PowiatActionResult
                {
                    Success = true,
                    IsStub = false,
                    Channel = ZgloszenieChannel.RareCustomApi,
                    Message = "LIVE: wysłano przez rzadkie własne API ośrodka (nie WMS, nie typowy Portal Geodety).",
                    OutputPath = path
                };
            }
            catch (Exception ex)
            {
                return new PowiatActionResult
                {
                    Success = false,
                    Channel = ZgloszenieChannel.RareCustomApi,
                    Message = "Rzadkie API zgłoszeń: " + ex.Message
                };
            }
        }

        return await PortalGeodetyService.ExportFormPackageAsync(
            entry, draft, outputDirectory, alsoOpenBrowser: openPortalGeodety, ct).ConfigureAwait(false);
    }

    public static string BuildDifferentialHookHint(string portalId, string gmlPath) =>
        $"differential-gml:v1|portal={portalId}|baseline={gmlPath}|note=hook-for-worker-bc-0bfea18c";

    private static void ApplyAuthToWfs(PowiatGeoportalEntry entry)
    {
        string? key = PowiatGeoportalCredentialStore.ResolveApiKey(entry);
        DrawingWfsService.ApiKey = key;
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
