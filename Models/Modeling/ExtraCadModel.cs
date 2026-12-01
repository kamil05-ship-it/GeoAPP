using System;
using System.Collections.Generic;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Models.Modeling;

/// <summary>
/// Stan narzędzi CAD ekstra (krok 10): wymiary, bryły boolean, warstwy, bloki-lite, kotwy, floorplan.
/// Niezależne od puli fazy 5; może współistnieć z BIM-lite.
/// </summary>
public sealed class ExtraCadModel
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Extra CAD as-built";
    public string CrsCode { get; set; } = "EPSG:2180";
    public ExtraCadSharedCoords? SharedCoords { get; set; }
    public ExtraCadDimStyle DimStyle { get; set; } = new();
    public List<ExtraCadDimension> Dimensions { get; set; } = new();
    public List<ExtraCadSolid> Solids { get; set; } = new();
    public List<ExtraCadBlockDef> BlockDefs { get; set; } = new();
    public List<ExtraCadBlockInsert> BlockInserts { get; set; } = new();
    public List<ExtraCadLayerState> LayerStates { get; set; } = new();
    public List<ExtraCadFloorPlan> FloorPlans { get; set; } = new();
    public List<ExtraCadElevation> Elevations { get; set; } = new();
    public List<ExtraCadHatch> Hatches { get; set; } = new();
    public string LastSnapKind { get; set; } = "";
    public MapVertex? LastSnapPoint { get; set; }
    public string Notes { get; set; } = "";
}

public sealed class ExtraCadSharedCoords
{
    public double SurveyX { get; set; }
    public double SurveyY { get; set; }
    public double SurveyZ { get; set; }
    public double AngleToTrueNorthDeg { get; set; }
    public string CrsCode { get; set; } = "EPSG:2180";
    public string PublishedAt { get; set; } = "";
}

public sealed class ExtraCadDimStyle
{
    public string Name { get; set; } = "GEOAPP-ASBUILT";
    public double TextHeight { get; set; } = 0.25;
    public int Precision { get; set; } = 3;
    public string UnitSuffix { get; set; } = " m";
    public bool ShowArrow { get; set; } = true;
}

public sealed class ExtraCadDimension
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>aligned / linear / angular / ordinate / continuous</summary>
    public string Kind { get; set; } = "aligned";
    public MapVertex A { get; set; } = new();
    public MapVertex B { get; set; } = new();
    public MapVertex? C { get; set; }
    public double Value { get; set; }
    public string Text { get; set; } = "";
    public string StyleName { get; set; } = "GEOAPP-ASBUILT";
}

public sealed class ExtraCadSolid
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Solid";
    /// <summary>revolve / sweep / union / subtract / slice / box</summary>
    public string Kind { get; set; } = "box";
    public List<MapVertex> Footprint { get; set; } = new();
    public double BottomZ { get; set; }
    public double TopZ { get; set; }
    public double VolumeM3 { get; set; }
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ExtraCadBlockDef
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "BLOCK";
    public int Revision { get; set; } = 1;
    public List<DrawingEntity> Entities { get; set; } = new();
    public Dictionary<string, string> DefaultAttributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ExtraCadBlockInsert
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string BlockDefId { get; set; } = "";
    public string BlockName { get; set; } = "";
    public MapVertex Insertion { get; set; } = new();
    public double RotationDeg { get; set; }
    public double Scale { get; set; } = 1;
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ExtraCadLayerState
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Default";
    public List<ExtraCadLayerSnapshot> Layers { get; set; } = new();
}

public sealed class ExtraCadLayerSnapshot
{
    public string LayerId { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsVisible { get; set; } = true;
    public bool IsFrozen { get; set; }
    public string StrokeColor { get; set; } = "#B0BEC5";
}

public sealed class ExtraCadFloorPlan
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "FP";
    public double CutZ { get; set; }
    public List<MapVertex> Outline { get; set; } = new();
    public List<MapVertex> Openings { get; set; } = new();
}

public sealed class ExtraCadElevation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "EL";
    public MapVertex AxisA { get; set; } = new();
    public MapVertex AxisB { get; set; } = new();
    public double HeightM { get; set; }
    public List<MapVertex> Profile { get; set; } = new();
}

public sealed class ExtraCadHatch
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Pattern { get; set; } = "SOLID";
    public List<MapVertex> Boundary { get; set; } = new();
    public double AreaM2 { get; set; }
    public string LayerId { get; set; } = "";
}
