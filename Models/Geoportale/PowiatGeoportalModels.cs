using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Geoportale;

/// <summary>Tryb uwierzytelniania do WMS/WFS chronionych / wskazówki loginu Portal Geodety.</summary>
public enum PowiatAuthMode
{
    None = 0,
    ApiKey = 1,
    BasicLogin = 2
}

/// <summary>Status odkrycia usług po Connect / GetCapabilities.</summary>
public enum PowiatDiscoverStatus
{
    Unknown = 0,
    Ok = 1,
    Partial = 2,
    Failed = 3,
    StubOnly = 4
}

/// <summary>
/// Rodzina e-usług „Portal Geodety” (praktyka PL) — nie REST powiatowy.
/// WebEWID: …/e-uslugi/portal-geodety; iKonto/IKERG; GEOPOZ i inne własne.
/// </summary>
public enum PortalGeodetyVendor
{
    Unknown = 0,
    /// <summary>Geo-System / WebEWID — typowy URL …/e-uslugi/portal-geodety</summary>
    WebEwid = 1,
    /// <summary>iKonto / IKERG (login SPA)</summary>
    IKonto = 2,
    /// <summary>GEOPOZ Poznań i podobne własne wdrożenia</summary>
    Geopoz = 3,
    Other = 9
}

/// <summary>Kanał zgłoszeń / chronionych akcji geodety — WMS nie składa zgłoszeń.</summary>
public enum ZgloszenieChannel
{
    /// <summary>Otwórz Portal Geodety w przeglądarce (login PODGiK) + lokalna paczka pól.</summary>
    PortalGeodetyBrowser = 0,
    /// <summary>Tylko paczka formularza / WKT do ręcznego wklejenia (gdy brak URL Portalu).</summary>
    FormPackageOnly = 1,
    /// <summary>Rzadkie własne API ośrodka — nie typowe; nie mylić z WMS.</summary>
    RareCustomApi = 2
}

/// <summary>Wpis katalogu geoportalu powiatowego (wbudowany lub użytkownika).</summary>
public sealed class PowiatGeoportalEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string TerytPowiat { get; set; } = "";
    public string Wojewodztwo { get; set; } = "";
    public string City { get; set; } = "";
    /// <summary>Strona portalu mapowego / WWW ośrodka.</summary>
    public string PortalUrl { get; set; } = "";
    /// <summary>Portal Geodety (e-usługi: zgłoszenia, materiały, opłaty) — przeglądarka + login PODGiK.</summary>
    public string PortalGeodetyUrl { get; set; } = "";
    public PortalGeodetyVendor PortalGeodetyVendor { get; set; } = PortalGeodetyVendor.Unknown;
    public string WfsEndpoint { get; set; } = "";
    public string WmsEndpoint { get; set; } = "";
    public string WmtsEndpoint { get; set; } = "";
    /// <summary>Domyślne typeNames WFS (działki / EGiB / GESUT) — gdy WFS dostępne.</summary>
    public string DefaultWfsTypeNames { get; set; } = "dzialki";
    /// <summary>Domyślne warstwy WMS/WMTS do podkładu.</summary>
    public string DefaultWmsLayers { get; set; } = "";
    public string Crs { get; set; } = "EPSG:2180";
    public PowiatAuthMode AuthMode { get; set; } = PowiatAuthMode.None;
    public bool RequiresProtectedMode { get; set; } = true;
    public bool SupportsGmlDownload { get; set; } = true;
    /// <summary>True tylko gdy znany jest realny rzadki endpoint paczek — nie Portal Geodety REST.</summary>
    public bool SupportsOperatyLive { get; set; }
    /// <summary>True tylko gdy ośrodek udostępnił własne API zgłoszeń (rzadkie).</summary>
    public bool SupportsZgloszenieLive { get; set; }
    /// <summary>Rzadkie własne API operatów — nie mylić z WMS ani Portal Geodety.</summary>
    public string? OperatyApiUrl { get; set; }
    /// <summary>Rzadkie własne API zgłoszeń — preferowany kanał to PortalGeodetyUrl.</summary>
    public string? ZgloszenieApiUrl { get; set; }
    public string Notes { get; set; } = "";
    public bool IsUserDefined { get; set; }
}

/// <summary>Poświadczenia per portal — lokalne; login Portalu Geodety = wskazówka (otwarcie w przeglądarce).</summary>
public sealed class PowiatPortalCredential
{
    public string PortalId { get; set; } = "";
    public string Username { get; set; } = "";
    /// <summary>Hasło / token — tylko lokalnie w ustawieniach użytkownika.</summary>
    public string PasswordOrToken { get; set; } = "";
    public string ApiKey { get; set; } = "";
}

/// <summary>Sesja trybu chronionego dla wybranego powiatu.</summary>
public sealed class PowiatProtectedSession
{
    public string PortalId { get; set; } = "";
    public string PortalName { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public bool IsActive { get; set; }
    public bool AuthConfigured { get; set; }
    public string StatusMessage { get; set; } = "";
}

/// <summary>Warstwa odkryta z WMS/WMTS GetCapabilities.</summary>
public sealed class PowiatMapLayerInfo
{
    public string Name { get; init; } = "";
    public string Title { get; init; } = "";
    public string Service { get; init; } = "WMS"; // WMS | WMTS
    public string Endpoint { get; init; } = "";
    public string CrsHint { get; init; } = "EPSG:2180";
    public override string ToString() =>
        string.IsNullOrWhiteSpace(Title) || Title.Equals(Name, StringComparison.OrdinalIgnoreCase)
            ? $"[{Service}] {Name}"
            : $"[{Service}] {Name} — {Title}";
}

/// <summary>Wynik odkrycia / połączenia (WMS/WMTS podkład, WFS opcjonalnie).</summary>
public sealed class PowiatConnectResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public PowiatDiscoverStatus Status { get; init; }
    public string WfsTitle { get; init; } = "";
    public IReadOnlyList<string> WfsTypeNames { get; init; } = Array.Empty<string>();
    public bool WmsReachable { get; init; }
    public bool WmtsReachable { get; init; }
    public string WmsTitle { get; init; } = "";
    public IReadOnlyList<PowiatMapLayerInfo> MapLayers { get; init; } = Array.Empty<PowiatMapLayerInfo>();
    public bool PortalGeodetyReachable { get; init; }
    public string? PortalGeodetyProbeMessage { get; init; }
    public string? RawFingerprint { get; init; }
}

/// <summary>Wynik akcji (GML / warstwa / paczka Portalu Geodety).</summary>
public sealed class PowiatActionResult
{
    public bool Success { get; init; }
    public bool IsStub { get; init; }
    public string Message { get; init; } = "";
    public string? OutputPath { get; init; }
    public int FeatureCount { get; init; }
    /// <summary>Hook pod późniejszy GML różnicowy.</summary>
    public string? DifferentialGmlHookHint { get; init; }
    public string? GmlPayload { get; init; }
    public ZgloszenieChannel? Channel { get; init; }
}

/// <summary>Szkic zgłoszenia prac / zmiany obszaru — pola pod Portal Geodety (formularz WWW), nie POST WMS.</summary>
public sealed class ZgloszenieZmianyObszaruDraft
{
    public string PortalId { get; set; } = "";
    public string PortalName { get; set; } = "";
    public string TerytPowiat { get; set; } = "";
    public string NumerZgloszenia { get; set; } = "";
    public string Obiekt { get; set; } = "";
    public string ZakresPrac { get; set; } = "";
    public string BboxOrPolygonWkt { get; set; } = "";
    public string Wykonawca { get; set; } = "";
    public string DataOd { get; set; } = "";
    public string DataDo { get; set; } = "";
    public string Uwagi { get; set; } = "";
    public string PortalGeodetyUrl { get; set; } = "";
    public string PortalGeodetyVendor { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
}
