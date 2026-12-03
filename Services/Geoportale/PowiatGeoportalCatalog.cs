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

    /// <summary>Wbudowane + użytkownika (user nadpisuje to samo Id).</summary>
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
            e.Id.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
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
        WfsEndpoint = e.WfsEndpoint,
        WmsEndpoint = e.WmsEndpoint,
        DefaultWfsTypeNames = e.DefaultWfsTypeNames,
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
        // Publiczny WFS GUGiK — działa live bez loginu (demo / krajowy).
        string osnowaWfs = NetworkServiceCatalog.Find("osnowa-poz-wfs")?.Endpoint
                           ?? "https://mapy.geoportal.gov.pl/wss/service/PZGIK/Osnowa/WFS/Skorowidze";
        string ortoWms = NetworkServiceCatalog.Find("orto-wms")?.Endpoint
                         ?? "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMS/StandardResolution";

        return
        [
            new PowiatGeoportalEntry
            {
                Id = "gugik-krajowy",
                Name = "GUGiK / Geoportal krajowy (publiczny WFS)",
                TerytPowiat = "0000",
                Wojewodztwo = "kraj",
                City = "Polska",
                PortalUrl = "https://www.geoportal.gov.pl/",
                WfsEndpoint = osnowaWfs,
                WmsEndpoint = ortoWms,
                DefaultWfsTypeNames = "ms:Fundamentalna_pozioma,ms:Bazowa_pozioma",
                Crs = "EPSG:2180",
                AuthMode = PowiatAuthMode.None,
                RequiresProtectedMode = false,
                SupportsGmlDownload = true,
                SupportsOperatyLive = false,
                SupportsZgloszenieLive = false,
                Notes = "LIVE: GetCapabilities/GetFeature (osnowa). Operaty/zgłoszenia — tylko na portalach powiatowych."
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
                DefaultWfsTypeNames = "dzialki",
                AuthMode = PowiatAuthMode.ApiKey,
                RequiresProtectedMode = true,
                SupportsGmlDownload = true,
                SupportsOperatyLive = false,
                SupportsZgloszenieLive = false,
                Notes = "LIVE WFS gdy endpoint/typeName lokalne OK; klucz API w ustawieniach. Często wymaga auth powiatowej."
            },
            Entry("pow-warszawa", "Geoportal m.st. Warszawy (MODGiK)", "1465", "mazowieckie", "Warszawa",
                "https://mapa.um.warszawa.pl/",
                "", ortoWms, PowiatAuthMode.BasicLogin, true,
                "Portal miejski — WFS/e-usługi po discover; GML przez WFS gdy podasz endpoint; operaty/zgłoszenia stub gdy brak API."),
            Entry("pow-krakow", "Geoportal Krakowa (MODGiK)", "1261", "małopolskie", "Kraków",
                "https://msip.krakow.pl/",
                "", ortoWms, PowiatAuthMode.BasicLogin, true,
                "MSIP Kraków — uzupełnij WFS w katalogu użytkownika po discover."),
            Entry("pow-wroclaw", "Geoportal Wrocławia", "0264", "dolnośląskie", "Wrocław",
                "https://geoportal.wroclaw.pl/",
                "", ortoWms, PowiatAuthMode.ApiKey, true,
                "Uzupełnij WFS/API w katalogu użytkownika."),
            Entry("pow-poznan", "Geoportal Poznania", "3064", "wielkopolskie", "Poznań",
                "https://www.geopoz.poznan.pl/",
                "", ortoWms, PowiatAuthMode.BasicLogin, true, ""),
            Entry("pow-gdansk", "Geoportal Gdańska", "2261", "pomorskie", "Gdańsk",
                "https://geoportal.gdansk.pl/",
                "", ortoWms, PowiatAuthMode.BasicLogin, true, ""),
            Entry("pow-warszawski-zach", "Geoportal Powiat Warszawski Zachodni", "1432", "mazowieckie", "Ożarów Mazowiecki",
                "", "", ortoWms, PowiatAuthMode.BasicLogin, true,
                "Dodaj URL WFS/e-usług PODGiK w katalogu użytkownika."),
            Entry("pow-piaseczynski", "Geoportal Powiat Piaseczyński", "1418", "mazowieckie", "Piaseczno",
                "", "", ortoWms, PowiatAuthMode.BasicLogin, true, ""),
            Entry("pow-krakowski", "Geoportal Powiat Krakowski", "1206", "małopolskie", "Kraków (powiat)",
                "", "", ortoWms, PowiatAuthMode.BasicLogin, true, ""),
            Entry("pow-wroclawski", "Geoportal Powiat Wrocławski", "0223", "dolnośląskie", "Wrocław (powiat)",
                "", "", ortoWms, PowiatAuthMode.BasicLogin, true, ""),
            Entry("pow-poznanski", "Geoportal Powiat Poznański", "3021", "wielkopolskie", "Poznań (powiat)",
                "", "", ortoWms, PowiatAuthMode.BasicLogin, true, ""),
            Entry("pow-gdanski", "Geoportal Powiat Gdański", "2204", "pomorskie", "Pruszcz Gdański",
                "", "", ortoWms, PowiatAuthMode.BasicLogin, true, ""),
            Entry("pow-demo", "Geoportal DEMO (smoke / lokalny mock)", "0000", "demo", "Demo",
                "https://example.local/geoportal",
                "https://example.local/wfs", "https://example.local/wms",
                PowiatAuthMode.ApiKey, true,
                "Tylko offline smoke — Connect używa mock gdy endpoint example.local.")
        ];
    }

    private static PowiatGeoportalEntry Entry(
        string id, string name, string teryt, string woj, string city,
        string portal, string wfs, string wms, PowiatAuthMode auth, bool protectedMode, string notes) => new()
    {
        Id = id,
        Name = name,
        TerytPowiat = teryt,
        Wojewodztwo = woj,
        City = city,
        PortalUrl = portal,
        WfsEndpoint = wfs,
        WmsEndpoint = wms,
        DefaultWfsTypeNames = "dzialki",
        Crs = "EPSG:2180",
        AuthMode = auth,
        RequiresProtectedMode = protectedMode,
        SupportsGmlDownload = !string.IsNullOrWhiteSpace(wfs) || true,
        SupportsOperatyLive = false,
        SupportsZgloszenieLive = false,
        Notes = notes
    };
}
