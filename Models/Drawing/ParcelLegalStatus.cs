namespace GeoAPP.Models.Drawing;

/// <summary>
/// Stan prawny / podstawa dokumentowa działki ewidencyjnej (EGiB → KW).
/// </summary>
public enum ParcelLegalStatus
{
    /// <summary>Brak informacji o KW / podstawie.</summary>
    Unknown = 0,

    /// <summary>Jest numer KW lub inna podstawa dokumentowa — e-KW dostępne.</summary>
    DocumentBasis = 1,

    /// <summary>Nieuregulowany stan prawny — bez przycisku e-KW.</summary>
    Unregulated = 2
}
