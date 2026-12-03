using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GeoAPP.Models.Geoportale;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Geoportale;

/// <summary>
/// Katalog geoportali powiatowych — wpisy wbudowane + nadpisania użytkownika
/// (%LocalAppData%/GeoAPP/powiat-geoportals.json). Bez hardcode sekretów.
/// Mapa = WMS/WMTS; zgłoszenia/materiały = Portal Geodety (URL), nie fikcyjne REST.
/// </summary>
public static class PowiatGeoportalCatalog
{
    private static readonly Lazy<List<PowiatGeoportalEntry>> LazyBuiltIn = new(BuildBuiltIn);
    private static readonly object UserLock = new();
    private static List<PowiatGeoportalEntry>? _userCache;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string UserCatalogPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoAPP", "powiat-geoportals.json");

    public static IReadOnlyList<PowiatGeoportalEntry> BuiltIn => LazyBuiltIn.Value;

    public static IReadOnlyList<PowiatGeoportalEntry> All()
    {
        var map = new Dictionary<string, PowiatGeoportalEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in BuiltIn)
            map[e.Id] = Clone(e);
        foreach (var e in LoadUserEntries())
            map[e.Id] = Clone(e);
        return map.Values
            .OrderBy(e => e.Wojewodztwo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static PowiatGeoportalEntry? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null :
        All().FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<PowiatGeoportalEntry> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return All();
        string q = query.Trim();
        return All().Where(e =>
            e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            e.City.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            e.Wojewodztwo.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            e.TerytPowiat.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            e.Id.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            e.PortalGeodetyUrl.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static void SaveUserEntry(PowiatGeoportalEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Id))
            throw new ArgumentException("Id portalu jest wymagane.", nameof(entry));
        entry.IsUserDefined = true;
        lock (UserLock)
        {
            var list = LoadUserEntries().ToList();
            int idx = list.FindIndex(e => e.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) list[idx] = Clone(entry);
            else list.Add(Clone(entry));
            PersistUser(list);
        }
    }

    public static bool RemoveUserEntry(string id)
    {
        lock (UserLock)
        {
            var list = LoadUserEntries().ToList();
            int removed = list.RemoveAll(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (removed == 0) return false;
            PersistUser(list);
            return true;
        }
    }

    public static void ReloadUserCatalog()
    {
        lock (UserLock) _userCache = null;
    }

    private static IReadOnlyList<PowiatGeoportalEntry> LoadUserEntries()
    {
        lock (UserLock)
        {
            if (_userCache is not null) return _userCache;
            try
            {
                if (!File.Exists(UserCatalogPath))
                {
                    _userCache = new List<PowiatGeoportalEntry>();
                    return _userCache;
                }
                string json = File.ReadAllText(UserCatalogPath);
                _userCache = JsonSerializer.Deserialize<List<PowiatGeoportalEntry>>(json, JsonOpts)
                             ?? new List<PowiatGeoportalEntry>();
                foreach (var e in _userCache)
                    e.IsUserDefined = true;
            }
            catch
            {
                _userCache = new List<PowiatGeoportalEntry>();
            }
            return _userCache;
        }
    }

    private static void PersistUser(List<PowiatGeoportalEntry> list)
    {
        string? dir = Path.GetDirectoryName(UserCatalogPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(UserCatalogPath, JsonSerializer.Serialize(list, JsonOpts));
        _userCache = list;
    }

    private static PowiatGeoportalEntry Clone(PowiatGeoportalEntry e) => new()
    {
        Id = e.Id,
        Name = e.Name,
        TerytPowiat = e.TerytPowiat,
        Wojewodztwo = e.Wojewodztwo,
        City = e.City,
        PortalUrl = e.PortalUrl,
        PortalGeodetyUrl = e.PortalGeodetyUrl,
        PortalGeodetyVendor = e.PortalGeodetyVendor,
        WfsEndpoint = e.WfsEndpoint,
        WmsEndpoint = e.WmsEndpoint,
        WmtsEndpoint = e.WmtsEndpoint,
        DefaultWfsTypeNames = e.DefaultWfsTypeNames,
        DefaultWmsLayers = e.DefaultWmsLayers,
        Crs = e.Crs,
        AuthMode = e.AuthMode,
        RequiresProtectedMode = e.RequiresProtectedMode,
        SupportsGmlDownload = e.SupportsGmlDownload,
        SupportsOperatyLive = e.SupportsOperatyLive,
        SupportsZgloszenieLive = e.SupportsZgloszenieLive,
        OperatyApiUrl = e.OperatyApiUrl,
        ZgloszenieApiUrl = e.ZgloszenieApiUrl,
        Notes = e.Notes,
        IsUserDefined = e.IsUserDefined
    };

    private static List<PowiatGeoportalEntry> BuildBuiltIn()
    {
        string osnowaWfs = NetworkServiceCatalog.Find("osnowa-poz-wfs")?.Endpoint
                           ?? GeoportalOsnowaService.PoziomaEndpoint;
        string ortoWms = NetworkServiceCatalog.Find("orto-wms")?.Endpoint
                         ?? "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMS/StandardResolution";
        string ortoWmts = NetworkServiceCatalog.Find("orto-wmts")?.Endpoint
                          ?? "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMTS/StandardResolution";

        return
        [
            new PowiatGeoportalEntry
            {
                Id = "gugik-krajowy",
                Name = "GUGiK / Geoportal krajowy (publiczny)",
                TerytPowiat = "0000",
                Wojewodztwo = "kraj",
                City = "Polska",
                PortalUrl = "https://www.geoportal.gov.pl/",
                PortalGeodetyUrl = "",
                PortalGeodetyVendor = PortalGeodetyVendor.Unknown,
                WfsEndpoint = osnowaWfs,
                WmsEndpoint = ortoWms,
                WmtsEndpoint = ortoWmts,
                DefaultWfsTypeNames = "ms:Fundamentalna_pozioma,ms:Bazowa_pozioma",
                DefaultWmsLayers = "Raster",
                Crs = "EPSG:2180",
                AuthMode = PowiatAuthMode.None,
                RequiresProtectedMode = false,
                SupportsGmlDownload = true,
                SupportsOperatyLive = false,
                SupportsZgloszenieLive = false,
                Notes = "LIVE WMS/WMTS/WFS (osnowa/orto). Brak Portalu Geodety — to usługa krajowa, nie powiatowe zgłoszenia."
            },
            new PowiatGeoportalEntry
            {
                Id = "egib-integracja",
                Name = "Krajowa Integracja EGiB (WFS konfiguracyjny)",
                TerytPowiat = "0000",
                Wojewodztwo = "kraj",
                City = "Polska",
                PortalUrl = "https://www.geoportal.gov.pl/",
                WfsEndpoint = NetworkServiceCatalog.Find("egib-dzialki-wfs")?.Endpoint
                              ?? "https://integracja.gugik.gov.pl/cgi-bin/KrajowaIntegracjaEGiB",
                WmsEndpoint = ortoWms,
                WmtsEndpoint = ortoWmts,
                DefaultWfsTypeNames = "dzialki",
                DefaultWmsLayers = "Raster",
                AuthMode = PowiatAuthMode.ApiKey,
                RequiresProtectedMode = true,
                SupportsGmlDownload = true,
                Notes = "WFS gdy typeName OK; klucz API w ustawieniach. Zgłoszenia → lokalny Portal Geodety powiatu."
            },
            // WebEWID Portal Geodety — znane publiczne URL (praktyka PL)
            Entry("pow-koszalinski", "Geoportal / Portal Geodety Powiat Koszaliński", "3209", "zachodniopomorskie", "Koszalin",
                "https://koszalinski.webewid.pl/",
                "https://koszalinski.webewid.pl/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true,
                "WebEWID Portal Geodety (zgłoszenia w przeglądarce). Mapa: uzupełnij lokalny WMS ośrodka."),
            Entry("pow-gliwicki", "Geoportal / Portal Geodety Powiat Gliwicki", "2406", "śląskie", "Gliwice",
                "https://gliwicki.e-mapa.net/",
                "https://gliwicki.webewid.pl/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true,
                "WebEWID Portal Geodety LIVE URL."),
            Entry("pow-chrzanowski", "Portal Geodety Powiat Chrzanowski", "1203", "małopolskie", "Chrzanów",
                "https://www.powiat-chrzanowski.pl/podgik/",
                "https://chrzanowski.webewid.pl:20443/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true,
                "WebEWID :20443 — login po wniosku do PODGiK."),
            Entry("pow-bierunsko-ledzinski", "Portal Geodety Powiat Bieruńsko-Lędziński", "2414", "śląskie", "Bieruń",
                "https://www.powiatbl.pl/",
                "https://sbl.webewid.pl:9443/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, "WebEWID :9443"),
            Entry("pow-tarnogorski", "Portal Geodety Powiat Tarnogórski", "2417", "śląskie", "Tarnowskie Góry",
                "https://gis.tarnogorski.pl/e-uslugi/portal-mapowy",
                "https://gis.tarnogorski.pl/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, ""),
            Entry("miasto-zabrze", "Portal Geodety Zabrze", "2478", "śląskie", "Zabrze",
                "https://webewid.miastozabrze.pl/e-uslugi/portal-mapowy",
                "https://webewid.miastozabrze.pl/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, ""),
            Entry("miasto-tychy", "Portal Geodety Tychy", "2477", "śląskie", "Tychy",
                "http://sit.umtychy.pl/gpt4/",
                "https://geodezja.umtychy.pl/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, ""),
            Entry("miasto-sosnowiec", "Portal Geodety Sosnowiec", "2475", "śląskie", "Sosnowiec",
                "http://www.zsip.sosnowiec.pl:18080/gpt4/",
                "https://sosnowiec.webewid.pl:7443/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, ""),
            Entry("miasto-jaworzno", "Portal Geodety Jaworzno", "2467", "śląskie", "Jaworzno",
                "http://msiot.um.jaworzno.pl/msiot/",
                "https://webewid.um.jaworzno.pl/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, ""),
            Entry("miasto-dabrowa", "Portal Geodety Dąbrowa Górnicza", "2463", "śląskie", "Dąbrowa Górnicza",
                "https://geoportal.dg.pl/",
                "https://geoportal.dg.pl/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, ""),
            Entry("pow-rzeszowski", "Portal Geodety Powiat Rzeszowski", "1816", "podkarpackie", "Rzeszów",
                "https://geodezja.powiat.rzeszowski.pl/",
                "https://geodezja.powiat.rzeszowski.pl/e-uslugi/portal-geodety/", PortalGeodetyVendor.Other,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, "Własny portal powiatowy (nie zawsze WebEWID)."),
            Entry("pow-olesnicki", "Portal Geodety Powiat Oleśnicki", "0214", "dolnośląskie", "Oleśnica",
                "https://olesnicki.webewid.pl/",
                "https://olesnicki.webewid.pl/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true,
                "WebEWID; publiczne WMS/WFS ośrodka osobno (np. iip/ows)."),
            Entry("miasto-krosno", "Portal Geodety Krosno (WebEWID)", "1861", "podkarpackie", "Krosno",
                "https://krosno.webewid.pl/",
                "https://krosno.webewid.pl/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, "Konto po wniosku — instrukcja na webewid."),
            // Duże miasta — Portal Geodety często własny; URL do uzupełnienia
            Entry("pow-warszawa", "Geoportal m.st. Warszawy (MODGiK)", "1465", "mazowieckie", "Warszawa",
                "https://mapa.um.warszawa.pl/",
                "", PortalGeodetyVendor.Unknown,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true,
                "Mapa miejska. Portal Geodety — uzupełnij URL e-usług MODGiK w katalogu użytkownika."),
            Entry("pow-krakow", "Geoportal Krakowa (MSIP)", "1261", "małopolskie", "Kraków",
                "https://msip.krakow.pl/",
                "", PortalGeodetyVendor.Unknown,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true,
                "Uzupełnij Portal Geodety / WMS lokalny w katalogu użytkownika."),
            Entry("pow-wroclaw", "Geoportal Wrocławia", "0264", "dolnośląskie", "Wrocław",
                "https://geoportal.wroclaw.pl/",
                "", PortalGeodetyVendor.Unknown,
                "", ortoWms, ortoWmts, PowiatAuthMode.ApiKey, true, ""),
            Entry("pow-poznan", "Geoportal Poznania / GEOPOZ Portal Geodety", "3064", "wielkopolskie", "Poznań",
                "https://www.geopoz.poznan.pl/",
                "https://www.geopoz.poznan.pl/geo/e-uslugi/dla-geodety/1502,Portal-Geodety.html",
                PortalGeodetyVendor.Geopoz,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true,
                "GEOPOZ: dostęp po wniosku (login/hasło). Właściwy URL aplikacji e-usług — po przyznaniu konta."),
            Entry("pow-gdansk", "Geoportal Gdańska", "2261", "pomorskie", "Gdańsk",
                "https://geoportal.gdansk.pl/",
                "", PortalGeodetyVendor.Unknown,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true, ""),
            Entry("pow-warszawski-zach", "Geoportal Powiat Warszawski Zachodni", "1432", "mazowieckie", "Ożarów Mazowiecki",
                "", "", PortalGeodetyVendor.Unknown,
                "", ortoWms, ortoWmts, PowiatAuthMode.BasicLogin, true,
                "Dodaj WMS + PortalGeodetyUrl (WebEWID/iKonto) w katalogu użytkownika."),
            Entry("pow-demo", "Geoportal DEMO (smoke / lokalny mock)", "0000", "demo", "Demo",
                "https://example.local/geoportal",
                "https://example.local/e-uslugi/portal-geodety", PortalGeodetyVendor.WebEwid,
                "https://example.local/wfs", "https://example.local/wms", "https://example.local/wmts",
                PowiatAuthMode.ApiKey, true,
                "Tylko offline smoke — Connect używa mock gdy endpoint example.local.")
        ];
    }

    private static PowiatGeoportalEntry Entry(
        string id, string name, string teryt, string woj, string city,
        string portal, string portalGeodety, PortalGeodetyVendor vendor,
        string wfs, string wms, string wmts,
        PowiatAuthMode auth, bool protectedMode, string notes) => new()
    {
        Id = id,
        Name = name,
        TerytPowiat = teryt,
        Wojewodztwo = woj,
        City = city,
        PortalUrl = portal,
        PortalGeodetyUrl = portalGeodety,
        PortalGeodetyVendor = vendor != PortalGeodetyVendor.Unknown
            ? vendor
            : PortalGeodetyService.DetectVendor(portalGeodety),
        WfsEndpoint = wfs,
        WmsEndpoint = wms,
        WmtsEndpoint = wmts,
        DefaultWfsTypeNames = "dzialki",
        DefaultWmsLayers = "",
        Crs = "EPSG:2180",
        AuthMode = auth,
        RequiresProtectedMode = protectedMode,
        SupportsGmlDownload = true,
        SupportsOperatyLive = false,
        SupportsZgloszenieLive = false,
        Notes = notes
    };
}
