using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Operaty;

/// <summary>Typ operatu technicznego (kreator).</summary>
public enum OperatType
{
    Osnowa = 0,
    MapaSytuacyjna = 1,
    Inwentaryzacja = 2,
    Fotogrametria = 3,
    Custom = 4,
    /// <summary>Mapa wywiadu / wywiad terenowy (PODGiK zakres 2+).</summary>
    Wywiad = 5
}

/// <summary>Status obiegu dokumentu.</summary>
public enum OperatStatus
{
    Szkic = 0,
    DoPodpisu = 1,
    Archiwum = 2
}

/// <summary>Jedna sekcja spisu treści (tekst + opcjonalna tabela).</summary>
public sealed class OperatSection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    /// <summary>Tabela: wiersze CSV (pierwszy = nagłówek opcjonalnie).</summary>
    public List<string> TableRows { get; set; } = new();
    public int Order { get; set; }
}

/// <summary>Załącznik do operatu (ścieżka lub wpis w archiwum).</summary>
public sealed class OperatAttachment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string FileName { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public string Kind { get; set; } = "file"; // csv / xlsx / pdf / image / other
    public int Number { get; set; }
    public string Caption { get; set; } = "";
}

/// <summary>Wpis historii wersji operatu.</summary>
public sealed class OperatVersionEntry
{
    public int Version { get; set; }
    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.Now;
    public string Note { get; set; } = "";
    public OperatStatus Status { get; set; }
}

/// <summary>Dokument operatu technicznego w archiwum projektu.</summary>
public sealed class OperatDocument
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "Operat techniczny";
    public OperatType Type { get; set; } = OperatType.Osnowa;
    public OperatStatus Status { get; set; } = OperatStatus.Szkic;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public int Version { get; set; } = 1;

    // Metadane
    public string ObjectName { get; set; } = "";
    public string ClientName { get; set; } = "";
    public string ContractorName { get; set; } = "";
    public string SurveyDate { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public string CrsName { get; set; } = "PL-2000";
    public string HeightSystem { get; set; } = "PL-EVRF2007-NH";
    public string LinearUnit { get; set; } = "m";
    public string Notes { get; set; } = "";

    /// <summary>Profil zakresu PODGiK (1 / 2 / 4) — paczka ośrodkowa.</summary>
    public PodgikZakres Zakres { get; set; } = PodgikZakres.None;
    /// <summary>Numer zgłoszenia pracy geodezyjnej (opcjonalnie).</summary>
    public string WorkNoticeNumber { get; set; } = "";
    /// <summary>Kody obecnych elementów paczki (z walidacji / generatora).</summary>
    public List<string> PackageItemCodes { get; set; } = new();

    /// <summary>Wybrany ośrodek PODGiK (katalog lokalny).</summary>
    public string PodgikOfficeId { get; set; } = "";
    public string PodgikOfficeName { get; set; } = "";

    /// <summary>Dane ewidencyjne fill-in (obręb / działka / KW / …).</summary>
    public OperatEwidencjaIds Ewidencja { get; set; } = new();

    // Mapa / kompozycja (metadane z Rysowania)
    public string MapScale { get; set; } = "1:500";
    public string MapFrameNote { get; set; } = "";
    public string MapLegendNote { get; set; } = "";

    public List<OperatSection> Sections { get; set; } = new();
    public List<OperatAttachment> Attachments { get; set; } = new();
    public List<OperatVersionEntry> VersionHistory { get; set; } = new();
}

/// <summary>Indeks operatów w projekcie.</summary>
public sealed class OperatIndex
{
    public const int CurrentSchemaVersion = 1;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public List<OperatIndexEntry> Items { get; set; } = new();
}

public sealed class OperatIndexEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public OperatType Type { get; set; }
    public OperatStatus Status { get; set; }
    public string EntryName { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public int Version { get; set; } = 1;
}
