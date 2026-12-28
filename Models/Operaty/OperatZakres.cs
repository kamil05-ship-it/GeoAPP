using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Operaty;

/// <summary>
/// Zakres prac geodezyjnych typowy dla zgłoszenia / przekazania do PODGiK
/// (wzorce układy współrzędnych — nie pełny generator ośrodka).
/// </summary>
public enum PodgikZakres
{
    None = 0,
    /// <summary>Zakres 1 — osnowa geodezyjna (pozioma / wysokościowa).</summary>
    Zakres1 = 1,
    /// <summary>Zakres 2 — pomiary sytuacyjno-wysokościowe / mapa.</summary>
    Zakres2 = 2,
    /// <summary>Zakres 4 — inwentaryzacja powykonawcza.</summary>
    Zakres4 = 4
}

/// <summary>Wymagany element paczki ośrodkowej (sekcja lub załącznik).</summary>
public sealed class OperatRequiredItem
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>section | attachment | either</summary>
    public string Kind { get; set; } = "section";
    /// <summary>Czy brak blokuje status „Do podpisu”.</summary>
    public bool Mandatory { get; set; } = true;
    /// <summary>Kolejność w spisie paczki.</summary>
    public int Order { get; set; }
    /// <summary>Sugerowana nazwa pliku w eksportowanej paczce.</summary>
    public string SuggestedFileName { get; set; } = "";
}

/// <summary>Profil zakresu PODGiK: metadane + wymagane elementy + kolejność.</summary>
public sealed class OperatZakresProfile
{
    public PodgikZakres Zakres { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public OperatType PreferredOperatType { get; set; } = OperatType.Osnowa;
    public List<OperatRequiredItem> RequiredItems { get; set; } = new();
}

/// <summary>Wynik walidacji kompletności paczki.</summary>
public sealed class OperatCompletenessReport
{
    public PodgikZakres Zakres { get; set; }
    public bool IsComplete { get; set; }
    public List<string> MissingMandatory { get; set; } = new();
    public List<string> MissingOptional { get; set; } = new();
    public List<string> Present { get; set; } = new();
    public string Summary { get; set; } = "";
}

/// <summary>Warstwa mapy wywiadu (istniejące / projektowane / kolizje).</summary>
public enum InterviewLayerRole
{
    Existing = 0,
    Designed = 1,
    Collision = 2,
    Other = 3
}

/// <summary>Podsumowanie kompozycji mapy wywiadu.</summary>
public sealed class InterviewMapComposition
{
    public string Title { get; set; } = "Mapa wywiadu";
    public string CrsCode { get; set; } = "";
    public string Scale { get; set; } = "1:500";
    public int ExistingCount { get; set; }
    public int DesignedCount { get; set; }
    public int CollisionCount { get; set; }
    public int ParcelCount { get; set; }
    public int PointCount { get; set; }
    public List<string> LayerNotes { get; set; } = new();
    public string BodyText { get; set; } = "";
    public string SvgContent { get; set; } = "";
}
