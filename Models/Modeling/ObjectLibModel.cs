using System;
using System.Collections.Generic;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Models.Modeling;

/// <summary>
/// Stan bibliotek obiektów + BIM semantyczny + detekcja + automodelowanie.
/// Archiwum: modeling/object-lib.json
/// </summary>
public sealed class ObjectLibModel
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "ObjectLib / BIM / Auto";
    public string CrsCode { get; set; } = "EPSG:2180";
    public int LibraryVersion { get; set; } = 1;
    public string LodTarget { get; set; } = "LOD200";
    public double ConfidenceThreshold { get; set; } = 0.35;
    public string LastTool { get; set; } = "";
    public string LastFilterCategory { get; set; } = "";
    public string LastFilterTag { get; set; } = "";
    public string LastSearchQuery { get; set; } = "";
    public string Notes { get; set; } = "";

    public List<ObjectLibTemplate> Templates { get; set; } = new();
    public List<ObjectLibInstance> Instances { get; set; } = new();
    public List<ObjectLibDetection> Detections { get; set; } = new();
    public List<ObjectLibSemanticSolid> Solids { get; set; } = new();
    public List<ObjectLibLevel> Levels { get; set; } = new();
    public List<ObjectLibSpace> Spaces { get; set; } = new();
    public List<ObjectLibOpening> Openings { get; set; } = new();
    public List<ObjectLibMaterialLayerSet> MaterialSets { get; set; } = new();
    public List<ObjectLibAggregate> Aggregates { get; set; } = new();
    public List<string> FavoriteTemplateIds { get; set; } = new();
    public string LastIfcExportPath { get; set; } = "";
    public string LastIfcImportPath { get; set; } = "";
    public string LastCsvExportPath { get; set; } = "";
    public string LastProvenanceReport { get; set; } = "";
}

public enum ObjectLibCategory
{
    Wall = 1,
    Floor = 2,
    Roof = 3,
    Pipe = 4,
    Terrain = 5,
    Column = 6,
    Curb = 7,
    Opening = 8,
    Space = 9,
    Mass = 10,
    Rail = 11,
    Vegetation = 12,
    Vehicle = 13,
    Ceiling = 14,
    Ramp = 15,
    /// <summary>Tory kolejowe / tramwajowe (para szyn + rozstaw).</summary>
    Track = 16,
    /// <summary>Elementy stalowe (belki, profile, kratownice).</summary>
    Steel = 17,
    /// <summary>Podesty / podpory estradowe (stage platforms).</summary>
    SteelPlatform = 18,
    Generic = 99
}

public sealed class ObjectLibTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Template";
    public ObjectLibCategory Category { get; set; } = ObjectLibCategory.Generic;
    public string IfcType { get; set; } = "IfcBuildingElementProxy";
    public Dictionary<string, double> Params { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Tags { get; set; } = new();
    public bool IsBuiltIn { get; set; }
    public int Revision { get; set; } = 1;
}

public sealed class ObjectLibInstance
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TemplateId { get; set; } = "";
    public string TemplateName { get; set; } = "";
    public ObjectLibCategory Category { get; set; } = ObjectLibCategory.Generic;
    public MapVertex Insertion { get; set; } = new();
    public double RotationDeg { get; set; }
    public double Scale { get; set; } = 1;
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string Source { get; set; } = "library"; // library / detect / auto / ifc
}

public sealed class ObjectLibDetection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ObjectLibCategory Category { get; set; } = ObjectLibCategory.Generic;
    public string Label { get; set; } = "";
    public List<MapVertex> Contour { get; set; } = new();
    public double ZMin { get; set; }
    public double ZMax { get; set; }
    public double Confidence { get; set; }
    public string Method { get; set; } = "";
    public string Status { get; set; } = "proposed"; // proposed / accepted / rejected / committed
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ObjectLibSemanticSolid
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Solid";
    public ObjectLibCategory Category { get; set; } = ObjectLibCategory.Generic;
    public string IfcType { get; set; } = "IfcBuildingElementProxy";
    public string? GlobalId { get; set; }
    public string? LevelId { get; set; }
    public string? TemplateId { get; set; }
    public string? DetectionId { get; set; }
    public List<MapVertex> Footprint { get; set; } = new();
    public double BottomZ { get; set; }
    public double TopZ { get; set; }
    public double VolumeM3 { get; set; }
    public double AreaM2 { get; set; }
    public string Source { get; set; } = "manual";
    public Dictionary<string, string> PropertySet { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ObjectLibLevel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Level";
    public double Elevation { get; set; }
    public string? GlobalId { get; set; }
}

public sealed class ObjectLibSpace
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Space";
    public string? LevelId { get; set; }
    public string? GlobalId { get; set; }
    public List<MapVertex> Outline { get; set; } = new();
    public double AreaM2 { get; set; }
}

public sealed class ObjectLibOpening
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string HostSolidId { get; set; } = "";
    public string Kind { get; set; } = "window"; // window / door / void
    public List<MapVertex> Outline { get; set; } = new();
    public double WidthM { get; set; }
    public double HeightM { get; set; }
    public string? GlobalId { get; set; }
}

public sealed class ObjectLibMaterialLayerSet
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "LayerSet";
    public ObjectLibCategory Category { get; set; } = ObjectLibCategory.Wall;
    public List<ObjectLibMaterialLayer> Layers { get; set; } = new();
}

public sealed class ObjectLibMaterialLayer
{
    public string Name { get; set; } = "Layer";
    public double ThicknessM { get; set; } = 0.1;
    public string Material { get; set; } = "Generic";
}

public sealed class ObjectLibAggregate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Aggregate";
    public string ParentId { get; set; } = "";
    public List<string> ChildIds { get; set; } = new();
    public string Relation { get; set; } = "IfcRelAggregates";
}
