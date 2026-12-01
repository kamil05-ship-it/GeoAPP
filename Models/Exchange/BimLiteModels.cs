using System;
using System.Collections.Generic;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Models.Exchange;

/// <summary>Poziom / kondygnacja BIM-lite (rzędna Z).</summary>
public sealed class BimLevel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Level 0";
    public double Elevation { get; set; }
    public string? IfcGlobalId { get; set; }
    public string Notes { get; set; } = "";
}

/// <summary>Kotwy CRS: Survey Point + Project Base Point (wzorzec Revit, nie port).</summary>
public sealed class CrsAnchorSet
{
    public string CrsCode { get; set; } = "EPSG:2180";
    public string HeightSystem { get; set; } = "PL-EVRF2007-NH";

    /// <summary>Survey Point — kotwa geodezyjna w CRS projektu.</summary>
    public double SurveyEast { get; set; }
    public double SurveyNorth { get; set; }
    public double SurveyHeight { get; set; }

    /// <summary>Project Base Point — lokalny zero projektu (E/N/H w CRS).</summary>
    public double ProjectBaseEast { get; set; }
    public double ProjectBaseNorth { get; set; }
    public double ProjectBaseHeight { get; set; }
    public double ProjectBaseAngleDeg { get; set; }

    public bool HasSurveyPoint { get; set; }
    public bool HasProjectBase { get; set; }
}

public enum BimSolidKind
{
    Proxy,
    Wall,
    Slab,
    Extrusion,
    Room
}

/// <summary>Prosta bryła LOD niskie (footprint + Z bottom/top).</summary>
public sealed class BimSolid
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Solid";
    public BimSolidKind Kind { get; set; } = BimSolidKind.Extrusion;
    public string? LevelId { get; set; }
    public string? IfcGlobalId { get; set; }
    public List<MapVertex> Footprint { get; set; } = [];
    public double BottomZ { get; set; }
    public double TopZ { get; set; }
    public double Thickness { get; set; }
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public double Height => Math.Abs(TopZ - BottomZ);

    public double PlanArea()
    {
        if (Footprint.Count < 3) return 0;
        double sum = 0;
        for (int i = 0; i < Footprint.Count; i++)
        {
            MapVertex a = Footprint[i];
            MapVertex b = Footprint[(i + 1) % Footprint.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) * 0.5;
    }

    public double Volume() => PlanArea() * Height;
}

/// <summary>Pomieszczenie / room z zamkniętego poligonu.</summary>
public sealed class BimRoom
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Room";
    public string? LevelId { get; set; }
    public string? IfcGlobalId { get; set; }
    public List<MapVertex> Outline { get; set; } = [];
    public double Elevation { get; set; }
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public double Area()
    {
        if (Outline.Count < 3) return 0;
        double sum = 0;
        for (int i = 0; i < Outline.Count; i++)
        {
            MapVertex a = Outline[i];
            MapVertex b = Outline[(i + 1) % Outline.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) * 0.5;
    }
}

/// <summary>Stan linku IFC (re-import / refresh).</summary>
public sealed class IfcLinkState
{
    public string SourcePath { get; set; } = "";
    public string SourceHash { get; set; } = "";
    public DateTimeOffset LastImportAt { get; set; } = DateTimeOffset.Now;
    public int EntityCount { get; set; }
    public int LevelCount { get; set; }
    public int SolidCount { get; set; }
    public string Notes { get; set; } = "";
}

/// <summary>Dokument BIM-lite w archiwum projektu (exchange/bim-lite.json).</summary>
public sealed class BimLiteDocument
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string SchemaLabel { get; set; } = "0.7.8";
    public List<BimLevel> Levels { get; set; } = [];
    public CrsAnchorSet Anchors { get; set; } = new();
    public List<BimSolid> Solids { get; set; } = [];
    public List<BimRoom> Rooms { get; set; } = [];
    public IfcLinkState? IfcLink { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}
