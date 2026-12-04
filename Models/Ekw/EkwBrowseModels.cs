using System;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Models.Ekw;

/// <summary>Opcja widoku e-KW do wyboru w dialogu.</summary>
public sealed class EkwViewOption
{
    public EkwViewMode Mode { get; init; }
    public string Label { get; init; } = "";
    public string Description { get; init; } = "";
}

/// <summary>Wiersz działki na liście wydruku / e-KW.</summary>
public sealed class ParcelPrintRow
{
    public string ParcelId { get; init; } = "";
    public string Number { get; init; } = "";
    public string KwNumber { get; init; } = "";
    public ParcelLegalStatus LegalStatus { get; init; }
    public string LegalStatusLabel { get; init; } = "";
    public bool CanBrowseEkw { get; init; }
    public double AreaSquareMeters { get; init; }
    public string Details { get; init; } = "";
}

/// <summary>Tryb wydruku listy działek ewidencyjnych.</summary>
public enum ParcelPrintLayout
{
    /// <summary>Wszystkie działki w jednym dokumencie (wiele stron).</summary>
    Continuous = 0,

    /// <summary>Jedna działka = osobna sekcja/strona.</summary>
    SinglePages = 1
}

/// <summary>Wynik otwarcia / sesji e-KW (bez scrapingu).</summary>
public sealed class EkwBrowseResult
{
    public bool Success { get; init; }
    public bool OpenedBrowser { get; init; }
    public string KwNumber { get; init; } = "";
    public EkwViewMode ViewMode { get; init; }
    public string SearchUrl { get; init; } = "";
    public string Message { get; init; } = "";
    public string SessionSheetText { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
}
