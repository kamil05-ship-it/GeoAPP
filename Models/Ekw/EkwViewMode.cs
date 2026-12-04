namespace GeoAPP.Models.Ekw;

/// <summary>
/// Widoki treści KW udostępniane przez oficjalną przeglądarkę e-KW (MS).
/// </summary>
public enum EkwViewMode
{
    /// <summary>Przeglądanie aktualnej treści KW (odpis zwykły).</summary>
    StanAktualny = 0,

    /// <summary>Przeglądanie zupełnej treści KW (odpis zupełny / historia wpisów).</summary>
    StanZupelny = 1,

    /// <summary>Aktualna treść w dotychczasowej postaci (legacy UI e-KW).</summary>
    StanAktualnyDotychczasowaPostac = 2
}
