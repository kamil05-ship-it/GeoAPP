using System.Collections.Generic;

namespace GeoAPP.Models.Modeling;

/// <summary>
/// Krok 10 — dodatkowe ~30 narzędzi CAD/Revit as-built poza pulą fazy 5
/// (<c>AsBuiltToolId</c> / <c>phase5-asbuilt-tool-list.md</c>). Własna implementacja C#.
/// </summary>
public enum ExtraCadToolId
{
    // Snap (1–6)
    SnapEndpoint = 1,
    SnapMidpoint = 2,
    SnapIntersection = 3,
    SnapPerpendicular = 4,
    SnapCenter = 5,
    SnapNearestEntity = 6,

    // Dimensions (7–12)
    AlignedDimension = 7,
    LinearDimension = 8,
    AngularDimension = 9,
    OrdinateDimension = 10,
    ContinuousDimension = 11,
    DimensionStyleLite = 12,

    // Solids (13–17)
    RevolveSolidLite = 13,
    SweepSolidLite = 14,
    BooleanUnionLite = 15,
    BooleanSubtractLite = 16,
    SliceSolidByPlane = 17,

    // Edit (18–20)
    OffsetPolylineCad = 18,
    ScaleUniform = 19,
    HatchFillLite = 20,

    // Layers (21–23)
    LayerStateSaveRestore = 21,
    LayerMatchProps = 22,
    LayerOffByAttribute = 23,

    // Blocks-lite (24–26)
    BlockRedefine = 24,
    BlockAttributeEdit = 25,
    BlockCountSchedule = 26,

    // Anchors / floorplan / takeoff (27–30)
    SharedCoordsPublish = 27,
    FloorPlanFromLevel = 28,
    ElevationViewLite = 29,
    QuantityTakeoffLite = 30
}

public static class ExtraCadToolCatalog
{
    public sealed record Entry(ExtraCadToolId Id, string Name, string Pattern, string Focus);

    public static IReadOnlyList<Entry> All { get; } =
    [
        new(ExtraCadToolId.SnapEndpoint, "Snap END", "AutoCAD", "endpoint osnap"),
        new(ExtraCadToolId.SnapMidpoint, "Snap MID", "AutoCAD", "midpoint osnap"),
        new(ExtraCadToolId.SnapIntersection, "Snap INT", "AutoCAD", "intersection osnap"),
        new(ExtraCadToolId.SnapPerpendicular, "Snap PERP", "AutoCAD", "perpendicular osnap"),
        new(ExtraCadToolId.SnapCenter, "Snap CEN", "AutoCAD", "center circle/arc"),
        new(ExtraCadToolId.SnapNearestEntity, "Snap NEA entity", "AutoCAD", "nearest on entity"),
        new(ExtraCadToolId.AlignedDimension, "Wymiar ALIGNED", "AutoCAD", "wymiar ukośny"),
        new(ExtraCadToolId.LinearDimension, "Wymiar LINEAR", "AutoCAD", "wymiar H/V"),
        new(ExtraCadToolId.AngularDimension, "Wymiar ANGULAR", "AutoCAD", "kąt między odcinkami"),
        new(ExtraCadToolId.OrdinateDimension, "Wymiar ORDINATE", "AutoCAD/Revit", "rzędne N/E"),
        new(ExtraCadToolId.ContinuousDimension, "DIMCONTINUE", "AutoCAD", "łańcuch wymiarów"),
        new(ExtraCadToolId.DimensionStyleLite, "DIMSTYLE lite", "AutoCAD", "styl wymiarów"),
        new(ExtraCadToolId.RevolveSolidLite, "REVOLVE lite", "AutoCAD/Revit", "bryła przez obrót"),
        new(ExtraCadToolId.SweepSolidLite, "SWEEP lite", "AutoCAD/Revit", "wyciągnięcie po ścieżce"),
        new(ExtraCadToolId.BooleanUnionLite, "UNION lite", "AutoCAD", "suma brył"),
        new(ExtraCadToolId.BooleanSubtractLite, "SUBTRACT lite", "AutoCAD", "różnica brył"),
        new(ExtraCadToolId.SliceSolidByPlane, "SLICE lite", "AutoCAD", "cięcie płaszczyzną"),
        new(ExtraCadToolId.OffsetPolylineCad, "OFFSET polilinii", "AutoCAD", "równoległa"),
        new(ExtraCadToolId.ScaleUniform, "SCALE jednolity", "AutoCAD", "skalowanie XY"),
        new(ExtraCadToolId.HatchFillLite, "HATCH lite", "AutoCAD", "wypełnienie room/działka"),
        new(ExtraCadToolId.LayerStateSaveRestore, "LAYERSTATE", "AutoCAD", "zapis/odtwórz warstwy"),
        new(ExtraCadToolId.LayerMatchProps, "MATCHPROP warstw", "AutoCAD", "kopiuj właściwości"),
        new(ExtraCadToolId.LayerOffByAttribute, "Warstwa OFF wg atrybutu", "AutoCAD", "filtr ObjectCode"),
        new(ExtraCadToolId.BlockRedefine, "BLOCK redefine", "AutoCAD", "przedefiniuj blok"),
        new(ExtraCadToolId.BlockAttributeEdit, "ATTEDIT lite", "AutoCAD/Revit", "edycja atrybutów"),
        new(ExtraCadToolId.BlockCountSchedule, "BCOUNT / schedule", "AutoCAD/Revit", "zestawienie wstawek"),
        new(ExtraCadToolId.SharedCoordsPublish, "Shared coords publish", "Revit", "kotwa CRS publikacja"),
        new(ExtraCadToolId.FloorPlanFromLevel, "Floor plan lite", "Revit", "rzut z poziomu Z"),
        new(ExtraCadToolId.ElevationViewLite, "Elevation view lite", "Revit", "elewacja z osi"),
        new(ExtraCadToolId.QuantityTakeoffLite, "Quantity takeoff lite", "Revit", "zestawienie brył/pól")
    ];

    public static int Count => All.Count;
}
