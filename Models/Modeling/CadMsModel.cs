using System;
using System.Collections.Generic;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Models.Modeling;

/// <summary>Stan narzędzi CAD/MS overnight (niezależny od ExtraCad / BIM-lite).</summary>
public sealed class CadMsModel
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "CAD/MS overnight";
    public string CrsCode { get; set; } = "EPSG:2180";

    public List<MapVertex> Fence { get; set; } = new();
    public List<CadMsNamedFence> NamedFences { get; set; } = new();
    public List<ExtraCadSolid> Solids { get; set; } = new();
    public List<CadMsStation> Stations { get; set; } = new();
    public List<CadMsCrossSection> CrossSections { get; set; } = new();
    public List<CadMsSpot> Spots { get; set; } = new();
    public CadMsAcs? Acs { get; set; }
    public List<CadMsAcs> SavedUcs { get; set; } = new();
    public List<CadMsReference> References { get; set; } = new();
    public List<CadMsLevelStyle> LevelStyles { get; set; } = new();
    public List<string> LevelFilterActive { get; set; } = new();
    public List<CadMsLevelElevation> LevelElevations { get; set; } = new();
    public List<string> DroppedComplexIds { get; set; } = new();
    public string LastTool { get; set; } = "";
    public string Notes { get; set; } = "";
}

public sealed class CadMsLevelElevation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "L0";
    public double ElevationM { get; set; }
}

public sealed class CadMsReference
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "REF";
    public MapVertex Origin { get; set; } = new();
    public double RotationDeg { get; set; }
    public int EntityCount { get; set; }
    public List<string> EntityIds { get; set; } = new();
}

public sealed class CadMsNamedFence
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "FENCE1";
    public List<MapVertex> Vertices { get; set; } = new();
}

public sealed class CadMsStation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double StationM { get; set; }
    public MapVertex Point { get; set; } = new();
    public string Label { get; set; } = "";
}

public sealed class CadMsCrossSection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double StationM { get; set; }
    public MapVertex Left { get; set; } = new();
    public MapVertex Right { get; set; } = new();
    public double WidthM { get; set; }
}

public sealed class CadMsSpot
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public MapVertex Point { get; set; } = new();
    public double H { get; set; }
    public string Text { get; set; } = "";
}

public sealed class CadMsAcs
{
    public string Name { get; set; } = "ACS1";
    public MapVertex Origin { get; set; } = new();
    public double AngleDeg { get; set; }
}

public sealed class CadMsLevelStyle
{
    public string LayerId { get; set; } = "";
    public string Name { get; set; } = "";
    public string StrokeColor { get; set; } = "#B0BEC5";
    public double Weight { get; set; } = 0.25;
    public string LineStyle { get; set; } = "Continuous";
}
