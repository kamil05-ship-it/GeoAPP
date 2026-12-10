namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Polityka zamykania pętli MLS na punkcie charakterystycznym (zalecane: koniec = start / osnowa).
/// Domyślnie <see cref="CharacteristicPoint"/> — nie hardcoduj pojedynczych skanów.
/// Znane XYH końca = georef PO składaniu (nie seed odometrii).
/// TLS/ALS: tarczki / tarcze kalibracyjne / łącznik przy nalocie.
/// </summary>
public enum ClosedLoopPolicy
{
    /// <summary>Otwarta trasa — bez return-pin first↔last.</summary>
    Off = 0,

    /// <summary>Wykryj powrót (start≈end względem L) → miękki pin pozycji.</summary>
    Auto = 1,

    /// <summary>
    /// ★ Zalecane MLS: zakładaj zamknięcie na punkcie charakterystycznym
    /// (ten sam punkt osnowy / start≈end). Pin pozycji, yaw słaby.
    /// </summary>
    CharacteristicPoint = 2
}
