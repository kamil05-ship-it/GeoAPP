using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Geoportale;

/// <summary>Tryb uwierzytelniania do geoportalu powiatowego / e-usług.</summary>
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

/// <summary>Wpis katalogu geoportalu powiatowego (wbudowany lub użytkownika).</summary>
public sealed class PowiatGeoportalEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string TerytPowiat { get; set; } = "";
    public string Wojewodztwo { get; set; } = "";
    public string City { get; set; } = "";
    /// <summary>Strona portalu / przeglądarki map.</summary>
    public string PortalUrl { get; set; } = "";
    public string WfsEndpoint { get; set; } = "";
    public string WmsEndpoint { get; set; } = "";
    /// <summary>Domyślne typeNames WFS (działki / EGiB / GESUT).</summary>
    public string DefaultWfsTypeNames { get; set; } = "dzialki";
    public string Crs { get; set; } = "EPSG:2180";
    public PowiatAuthMode AuthMode { get; set; } = PowiatAuthMode.None;
    public bool RequiresProtectedMode { get; set; } = true;
    public bool SupportsGmlDownload { get; set; } = true;
    /// <summary>True gdy znany jest realny endpoint paczek operatów; false = stub.</summary>
    public bool SupportsOperatyLive { get; set; }
    /// <summary>True gdy znany jest realny API zgłoszenia zmiany obszaru; false = stub draft.</summary>
    public bool SupportsZgloszenieLive { get; set; }
    public string? OperatyApiUrl { get; set; }
    public string? ZgloszenieApiUrl { get; set; }
    public string Notes { get; set; } = "";
    public bool IsUserDefined { get; set; }
}

/// <summary>Poświadczenia per portal — zapisywane w AppSettings (bez hardcode).</summary>
public sealed class PowiatPortalCredential
{
    public string PortalId { get; set; } = "";
    public string Username { get; set; } = "";
    /// <summary>Hasło / token sesji — tylko lokalnie w ustawieniach użytkownika.</summary>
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

/// <summary>Wynik odkrycia / połączenia.</summary>
public sealed class PowiatConnectResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public PowiatDiscoverStatus Status { get; init; }
    public string WfsTitle { get; init; } = "";
    public IReadOnlyList<string> WfsTypeNames { get; init; } = Array.Empty<string>();
    public bool WmsReachable { get; init; }
    public string? RawFingerprint { get; init; }
}

/// <summary>Wynik akcji (GML / operaty / zgłoszenie) — live lub stub.</summary>
public sealed class PowiatActionResult
{
    public bool Success { get; init; }
    public bool IsStub { get; init; }
    public string Message { get; init; } = "";
    public string? OutputPath { get; init; }
    public int FeatureCount { get; init; }
    /// <summary>Hook pod późniejszy GML różnicowy (worker Differential GML).</summary>
    public string? DifferentialGmlHookHint { get; init; }
    public string? GmlPayload { get; init; }
}

/// <summary>Szkic zgłoszenia zmiany obszaru / prac geodezyjnych.</summary>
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
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
}
