using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Modeling;

/// <summary>
/// Katalog ≤30 narzędzi wzorowanych na Revit/AutoCAD pod geodezję / as-built.
/// Własna implementacja C# — nie port BIM/DWG.
/// </summary>
public enum AsBuiltToolId
{
    // Revit-inspired (1–15)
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

    // AutoCAD-inspired (16–30)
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
        new(AsBuiltToolId.Levels, "Poziomy (Levels)", "Revit", "rzędne kondygnacji as-built"),
        new(AsBuiltToolId.ProjectBasePoint, "Project Base Point", "Revit", "kotwa lokalna projektu"),
        new(AsBuiltToolId.SurveyPoint, "Survey Point / CRS", "Revit", "kotwa geodezyjna CRS"),
        new(AsBuiltToolId.ConstructionGrid, "Siatka konstrukcyjna", "Revit", "osie A/1…"),
        new(AsBuiltToolId.ReferencePlane, "Płaszczyzna referencyjna", "Revit", "orientacja lokalna"),
        new(AsBuiltToolId.ExtrudeSolid, "Wyciągnięcie footprint→bryła", "Revit", "prosta bryła LOD niskie"),
        new(AsBuiltToolId.WallSlab, "Ściana/płyta wzdłuż polilinii", "Revit", "ściana as-built lite"),
        new(AsBuiltToolId.FloorSlab, "Płyta stropu/podłogi", "Revit", "slab z poligonu"),
        new(AsBuiltToolId.MassBoxFromCloud, "Mass box z segmentu chmury", "Revit", "AABB budynku"),
        new(AsBuiltToolId.RoomFootprint, "Kontur pomieszczenia lite", "Revit", "room footprint"),
        new(AsBuiltToolId.ComponentInsert, "Wstaw komponent (block+atr.)", "Revit", "family-lite"),
        new(AsBuiltToolId.AlignToLevel, "Przypnij do poziomu", "Revit", "align Z do Level"),
        new(AsBuiltToolId.SpotElevation, "Rzędna punktowa na TIN", "Revit", "spot elevation"),
        new(AsBuiltToolId.SectionBox, "Section box / clip", "Revit", "przycięcie widoku 3D"),
        new(AsBuiltToolId.ExportIfcLiteLevels, "Eksport IFC-lite poziomy+bryły", "Revit", "wymiana as-built"),
        new(AsBuiltToolId.SnapNearestOnTin, "Snap: nearest na TIN", "AutoCAD", "osnap surface"),
        new(AsBuiltToolId.SnapSurveyNode, "Snap: węzeł punktu osnowy", "AutoCAD", "NODE"),
        new(AsBuiltToolId.LayerFreezeByCode, "Warstwa freeze wg ObjectCode", "AutoCAD", "warstwy CAD"),
        new(AsBuiltToolId.LayerIsolate, "Izoluj warstwę", "AutoCAD", "LAYISO lite"),
        new(AsBuiltToolId.BlockDefine, "BLOCK DEFINE lite", "AutoCAD", "definicja bloku"),
        new(AsBuiltToolId.BlockInsert, "BLOCK INSERT lite", "AutoCAD", "wstawienie bloku"),
        new(AsBuiltToolId.BlockExplode, "EXPLODE bloku", "AutoCAD", "rozbicie"),
        new(AsBuiltToolId.ArrayRect, "ARRAY prostokątny", "AutoCAD", "szyk prostokątny"),
        new(AsBuiltToolId.MoveBasePoint, "MOVE z punktem bazowym", "AutoCAD", "przesunięcie"),
        new(AsBuiltToolId.CopyBasePoint, "COPY z punktem bazowym", "AutoCAD", "kopia"),
        new(AsBuiltToolId.RotateZ, "ROTATE wokół Z", "AutoCAD", "obrót w planie"),
        new(AsBuiltToolId.Mirror, "MIRROR", "AutoCAD", "odbicia"),
        new(AsBuiltToolId.JoinPolylines, "JOIN polilinii", "AutoCAD", "łączenie"),
        new(AsBuiltToolId.TrimExtendLite, "TRIM/EXTEND lite", "AutoCAD", "przycinanie"),
        new(AsBuiltToolId.MeasureTinArea, "MEASURE pole na TIN", "AutoCAD", "powierzchnia 3D/proj.")
    ];

    public static int Count => All.Count;
}
