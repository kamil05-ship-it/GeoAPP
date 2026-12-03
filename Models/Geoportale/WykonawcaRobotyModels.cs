using System;

namespace GeoAPP.Models.Geoportale;

/// <summary>
/// Status lokalnej roboty u wykonawcy — odzwierciedla cykl Portalu Geodety
/// (szkic → paczka → oczekująca → przyjęta → materiały → ΔGML → zakończona).
/// Brak publicznego REST: statusy utrzymuje GeoAPP lokalnie + użytkownik.
/// </summary>
public enum RobotyStatus
{
    /// <summary>Szkic lokalny — jeszcze bez paczki / Portalu.</summary>
    Szkic = 0,
    /// <summary>Paczka pól+WKT przygotowana pod Portal Geodety.</summary>
    PaczkaPrzygotowana = 1,
    /// <summary>Zgłoszenie złożone / czeka w Portalu (Prace oczekujące).</summary>
    OczekujacaWPortalu = 2,
    /// <summary>Praca przyjęta w Portalu Geodety.</summary>
    Przyjeta = 3,
    /// <summary>Materiały dostępne po opłacie — do pobrania w Portalu.</summary>
    MaterialyDostepne = 4,
    /// <summary>GML / GML różnicowe w toku (Rysowanie ΔGML).</summary>
    GmlWToku = 5,
    /// <summary>Zakończona u wykonawcy.</summary>
    Zakonczona = 6,
    /// <summary>Anulowana / odrzucona.</summary>
    Anulowana = 7
}

/// <summary>Lokalna robota / zgłoszenie prac geodezyjnych u wykonawcy (nie rekord REST PODGiK).</summary>
public sealed class WykonawcaRobota
{
    public string Id { get; set; } = "";
    public string Tytul { get; set; } = "";
    /// <summary>Nr zgłoszenia / KERG u wykonawcy.</summary>
    public string NumerZgloszenia { get; set; } = "";
    public string PortalId { get; set; } = "";
    public string PortalName { get; set; } = "";
    public string TerytPowiat { get; set; } = "";
    public RobotyStatus Status { get; set; } = RobotyStatus.Szkic;
    public string Obiekt { get; set; } = "";
    public string ZakresPrac { get; set; } = "";
    public string Wykonawca { get; set; } = "";
    public string BboxOrPolygonWkt { get; set; } = "";
    public string Uwagi { get; set; } = "";
    public string? LastPackagePath { get; set; }
    public string? LastMaterialsGuidePath { get; set; }
    public string? LastGmlPath { get; set; }
    public string? DifferentialGmlHookHint { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public string StatusLabel => StatusToPolish(Status);

    public static string StatusToPolish(RobotyStatus s) => s switch
    {
        RobotyStatus.Szkic => "Szkic",
        RobotyStatus.PaczkaPrzygotowana => "Paczka przygotowana",
        RobotyStatus.OczekujacaWPortalu => "Oczekująca w Portalu",
        RobotyStatus.Przyjeta => "Przyjęta",
        RobotyStatus.MaterialyDostepne => "Materiały dostępne",
        RobotyStatus.GmlWToku => "GML / ΔGML w toku",
        RobotyStatus.Zakonczona => "Zakończona",
        RobotyStatus.Anulowana => "Anulowana",
        _ => s.ToString()
    };

    public override string ToString()
    {
        string nr = string.IsNullOrWhiteSpace(NumerZgloszenia) ? "(bez nr)" : NumerZgloszenia;
        string title = string.IsNullOrWhiteSpace(Tytul) ? Obiekt : Tytul;
        if (string.IsNullOrWhiteSpace(title)) title = "Robota";
        return $"[{StatusLabel}] {nr} — {title}";
    }
}
