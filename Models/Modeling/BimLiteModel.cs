using System;
using System.Collections.Generic;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Models.Modeling;

/// <summary>BIM-lite as-built: poziomy, bryły, siatka, bloki — nie pełny Revit.</summary>
public sealed class BimLiteModel
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "As-built BIM-lite";
    public string CrsCode { get; set; } = "EPSG:2180";
    public BimLitePoint? ProjectBasePoint { get; set; }
    public BimLitePoint? SurveyPoint { get; set; }
    public List<BimLiteLevel> Levels { get; set; } = new();
    public List<BimLiteSolid> Solids { get; set; } = new();
    public List<BimLiteGridLine> GridLines { get; set; } = new();
    public List<BimLiteRefPlane> RefPlanes { get; set; } = new();
    public List<BimLiteBlockDef> BlockDefs { get; set; } = new();
    public List<BimLiteBlockInsert> BlockInserts { get; set; } = new();
    public BimLiteSectionBox? SectionBox { get; set; }
    public string Notes { get; set; } = "";
}

public sealed class BimLitePoint
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public string Label { get; set; } = "";
}

public sealed class BimLiteLevel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Level";
    public double Elevation { get; set; }
}

public sealed class BimLiteSolid
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Solid";
    /// <summary>box / extrude / slab / wall / mass</summary>
    public string Kind { get; set; } = "box";
    public string? LevelId { get; set; }
    public List<MapVertex> Footprint { get; set; } = new();
    public double BottomZ { get; set; }
    public double TopZ { get; set; }
    public string Source { get; set; } = "manual"; // ai / manual
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class BimLiteGridLine
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "A";
    public MapVertex A { get; set; } = new();
    public MapVertex B { get; set; } = new();
}

public sealed class BimLiteRefPlane
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Ref";
    public MapVertex Origin { get; set; } = new();
    public double AzimuthDeg { get; set; }
}

public sealed class BimLiteBlockDef
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "BLOCK";
    public List<DrawingEntity> Entities { get; set; } = new();
}

public sealed class BimLiteBlockInsert
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string BlockDefId { get; set; } = "";
    public MapVertex Insertion { get; set; } = new();
    public double RotationDeg { get; set; }
    public double Scale { get; set; } = 1;
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class BimLiteSectionBox
{
    public double MinX { get; set; }
    public double MinY { get; set; }
    public double MinZ { get; set; }
    public double MaxX { get; set; }
    public double MaxY { get; set; }
    public double MaxZ { get; set; }
}
