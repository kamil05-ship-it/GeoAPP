using System.Collections.Generic;

namespace GeoAPP.Models.Operaty;

/// <summary>Rodzaj ośrodka dokumentacji geodezyjnej.</summary>
public enum PodgikOfficeKind
{
    Powiatowy = 0,
    Miejski = 1
}

/// <summary>Dokument dostępny do pobrania / zamówienia w ośrodku.</summary>
public sealed class PodgikDownloadableDocument
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Format { get; set; } = "PDF/GML";
    public string Notes { get; set; } = "";
    public bool TypicallyFeeBased { get; set; } = true;
}

/// <summary>Ośrodek PODGiK (powiatowy / miejski) — katalog lokalny GeoAPP.</summary>
public sealed class PodgikOffice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public PodgikOfficeKind Kind { get; set; }
    /// <summary>Kod TERYT powiatu (4 cyfry) lub miasta na prawach powiatu.</summary>
    public string TerytPowiat { get; set; } = "";
    public string Wojewodztwo { get; set; } = "";
    public string City { get; set; } = "";
    public string WebsiteHint { get; set; } = "";
    public string EmailHint { get; set; } = "";
    public List<PodgikDownloadableDocument> Documents { get; set; } = new();
}

/// <summary>Identyfikatory ewidencyjne PL (helper fill-in).</summary>
public sealed class OperatEwidencjaIds
{
    public string Wojewodztwo { get; set; } = "";
    public string Powiat { get; set; } = "";
    public string Gmina { get; set; } = "";
    public string JednostkaEwidencyjna { get; set; } = "";
    public string ObrebId { get; set; } = "";
    public string ObrebName { get; set; } = "";
    /// <summary>Numer ewidencyjny działki (np. 123/4).</summary>
    public string NumerDzialki { get; set; } = "";
    /// <summary>Pełny identyfikator działki TERYT.obre.b.nr (placeholder gdy brak).</summary>
    public string IdentyfikatorDzialki { get; set; } = "";
    public string KwNumber { get; set; } = "";
    public string Miejscowosc { get; set; } = "";
    public string Ulica { get; set; } = "";
    public string AdresPlaceholder { get; set; } = "";
}

/// <summary>Wynik strony tytułowej + TOC + pieczątki.</summary>
public sealed class OperatTitlePageResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string TitlePageText { get; set; } = "";
    public string TocText { get; set; } = "";
    public string StampPlacesText { get; set; } = "";
    public string CombinedBody { get; set; } = "";
    public string? SvgPath { get; set; }
}

/// <summary>Wzorzec szafury / kreskowania (ewMAPA-like lite).</summary>
public enum SzafurPattern
{
    Solid = 0,
    Diagonal45 = 1,
    Diagonal135 = 2,
    CrossHatch = 3,
    Dots = 4,
    Horizontal = 5,
    Vertical = 6,
    Building = 7,
    Pavement = 8,
    Water = 9
}
