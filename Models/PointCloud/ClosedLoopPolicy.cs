namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Polityka zamykania pętli MLS (first↔last). Domyślnie Auto — nie spinaj otwartych tras.
/// Force tylko gdy użytkownik wie, że start i koniec to ten sam punkt osnowy.
/// </summary>
public enum ClosedLoopPolicy
{
    /// <summary>Nigdy return-pin / first↔last (założenie: trajektoria otwarta).</summary>
    Off = 0,
    /// <summary>Wykryj powrót (start≈end względem długości trasy) → miękki pin pozycji.</summary>
    Auto = 1,
    /// <summary>Wymuś pin pozycji first↔last (yaw słaby — delikatny obrót OK).</summary>
    Force = 2
}
