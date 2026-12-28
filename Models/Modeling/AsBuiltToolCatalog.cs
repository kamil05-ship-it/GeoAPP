using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Modeling;

/// <summary>
/// Katalog ≤30 narzędzi wzorowanych na BIM/CAD pod geodezję / as-built.
/// Własna implementacja C# — nie port BIM/DWG.
/// </summary>
public enum AsBuiltToolId
{
    // BIM-inspired (1–15)
    Levels = 1,
    ProjectBasePoint = 2,
    SurveyPoint = 3,
    ConstructionGrid = 4,
    ReferencePlane = 5,
    ExtrudeSolid = 6,
    WallSlab = 7,
    FloorSlab = 8,
    MassBoxFromCloud = 9,
    RoomFootprint = 10,
    ComponentInsert = 11,
    AlignToLevel = 12,
    SpotElevation = 13,
    SectionBox = 14,
    ExportIfcLiteLevels = 15,

    // CAD-inspired (16–30)
    SnapNearestOnTin = 16,
    SnapSurveyNode = 17,
    LayerFreezeByCode = 18,
    LayerIsolate = 19,
    BlockDefine = 20,
    BlockInsert = 21,
    BlockExplode = 22,
    ArrayRect = 23,
    MoveBasePoint = 24,
    CopyBasePoint = 25,
    RotateZ = 26,
    Mirror = 27,
    JoinPolylines = 28,
    TrimExtendLite = 29,
    MeasureTinArea = 30
}

public static class AsBuiltToolCatalog
{
    public sealed record Entry(AsBuiltToolId Id, string Name, string Pattern, string Focus);

    public static IReadOnlyList<Entry> All { get; } =
    [
        new(AsBuiltToolId.Levels, "Poziomy (Levels)", "BIM", "rzędne kondygnacji as-built"),
        new(AsBuiltToolId.ProjectBasePoint, "Project Base Point", "BIM", "kotwa lokalna projektu"),
        new(AsBuiltToolId.SurveyPoint, "Survey Point / CRS", "BIM", "kotwa geodezyjna CRS"),
        new(AsBuiltToolId.ConstructionGrid, "Siatka konstrukcyjna", "BIM", "osie A/1…"),
        new(AsBuiltToolId.ReferencePlane, "Płaszczyzna referencyjna", "BIM", "orientacja lokalna"),
        new(AsBuiltToolId.ExtrudeSolid, "Wyciągnięcie footprint→bryła", "BIM", "prosta bryła LOD niskie"),
        new(AsBuiltToolId.WallSlab, "Ściana/płyta wzdłuż polilinii", "BIM", "ściana as-built lite"),
        new(AsBuiltToolId.FloorSlab, "Płyta stropu/podłogi", "BIM", "slab z poligonu"),
        new(AsBuiltToolId.MassBoxFromCloud, "Mass box z segmentu chmury", "BIM", "AABB budynku"),
        new(AsBuiltToolId.RoomFootprint, "Kontur pomieszczenia lite", "BIM", "room footprint"),
        new(AsBuiltToolId.ComponentInsert, "Wstaw komponent (block+atr.)", "BIM", "family-lite"),
        new(AsBuiltToolId.AlignToLevel, "Przypnij do poziomu", "BIM", "align Z do Level"),
        new(AsBuiltToolId.SpotElevation, "Rzędna punktowa na TIN", "BIM", "spot elevation"),
        new(AsBuiltToolId.SectionBox, "Section box / clip", "BIM", "przycięcie widoku 3D"),
        new(AsBuiltToolId.ExportIfcLiteLevels, "Eksport IFC-lite poziomy+bryły", "BIM", "wymiana as-built"),
        new(AsBuiltToolId.SnapNearestOnTin, "Snap: nearest na TIN", "CAD", "osnap surface"),
        new(AsBuiltToolId.SnapSurveyNode, "Snap: węzeł punktu osnowy", "CAD", "NODE"),
        new(AsBuiltToolId.LayerFreezeByCode, "Warstwa freeze wg ObjectCode", "CAD", "warstwy CAD"),
        new(AsBuiltToolId.LayerIsolate, "Izoluj warstwę", "CAD", "LAYISO lite"),
        new(AsBuiltToolId.BlockDefine, "BLOCK DEFINE lite", "CAD", "definicja bloku"),
        new(AsBuiltToolId.BlockInsert, "BLOCK INSERT lite", "CAD", "wstawienie bloku"),
        new(AsBuiltToolId.BlockExplode, "EXPLODE bloku", "CAD", "rozbicie"),
        new(AsBuiltToolId.ArrayRect, "ARRAY prostokątny", "CAD", "szyk prostokątny"),
        new(AsBuiltToolId.MoveBasePoint, "MOVE z punktem bazowym", "CAD", "przesunięcie"),
        new(AsBuiltToolId.CopyBasePoint, "COPY z punktem bazowym", "CAD", "kopia"),
        new(AsBuiltToolId.RotateZ, "ROTATE wokół Z", "CAD", "obrót w planie"),
        new(AsBuiltToolId.Mirror, "MIRROR", "CAD", "odbicia"),
        new(AsBuiltToolId.JoinPolylines, "JOIN polilinii", "CAD", "łączenie"),
        new(AsBuiltToolId.TrimExtendLite, "TRIM/EXTEND lite", "CAD", "przycinanie"),
        new(AsBuiltToolId.MeasureTinArea, "MEASURE pole na TIN", "CAD", "powierzchnia 3D/proj.")
    ];

    public static int Count => All.Count;
}
