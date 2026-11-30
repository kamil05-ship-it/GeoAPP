namespace GeoAPP.Models.PointCloud;

/// <summary>Sposób rejestracji stanowisk TLS.</summary>
public enum TlsRegistrationMode
{
    /// <summary>Klasyczny multi-view ICP (kotwica + poprzednie).</summary>
    IcpMultiView = 0,
    /// <summary>Wyrównanie wyłącznie na wspólne tarcze / sfery.</summary>
    Targets = 1,
    /// <summary>Tarcze jako grube + ICP polish.</summary>
    TargetsThenIcp = 2
}
