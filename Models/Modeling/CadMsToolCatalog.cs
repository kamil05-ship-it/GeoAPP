using System.Collections.Generic;

namespace GeoAPP.Models.Modeling;

/// <summary>
/// Overnight fala B — CAD / MicroStation / Revit / AutoCAD tools
/// poza pulą AsBuilt (faza 5) i ExtraCad (krok 10). Własna implementacja C#.
/// </summary>
public enum CadMsToolId
{
    FenceClip = 1,
    FenceCopy = 2,
    FilletLite = 3,
    ChamferLite = 4,
    BreakAtPoint = 5,
    PolarArray = 6,
    PathArray = 7,
    ConstructPerp = 8,
    ConstructParallel = 9,
    BoxSolid = 10,
    CylinderSolid = 11,
    ConeSolid = 12,
    PipeFromCenterline = 13,
    AlignmentStations = 14,
    CrossSectionAlign = 15,
    SpotCoordinate = 16,
    AcsLite = 17,
    DropComplex = 18,
    LevelSymbology = 19,
    StretchLite = 20,
    // Fala C
    LoftLite = 21,
    Helix = 22,
    UcsSaveRestore = 23,
    ReferenceAttachLite = 24,
    // Fala D
    TaperExtrudeLite = 25,
    WedgeSolid = 26,
    LevelFilterSet = 27,
    SphereSolid = 28,
    // Fala E
    TorusSolid = 29,
    PyramidSolid = 30,
    ArrayAlong3dPath = 31,
    MirrorSolidLite = 32,
    // Fala F
    EllipsoidSolid = 33,
    FrustumSolid = 34,
    RectArraySolid = 35,
    AlignFootprintAxis = 36,
    // Fala G
    DomeSolid = 37,
    StairSolidLite = 38,
    SolidsVolumeReport = 39,
    NamedFenceSave = 40,
    // Fala H
    RampSolid = 41,
    ColumnGridSolid = 42,
    SolidColorTag = 43,
    FenceFromSolids = 44,
    // Fala I
    BalconySolid = 45,
    SlabOpeningLite = 46,
    SolidFacesExport = 47,
    LevelElevationSet = 48,
    // Fala J
    ParapetSolid = 49,
    FoundationPad = 50,
    SolidRenameBatch = 51,
    ClearEmptyLevels = 52,
    // Fala K
    RoofHipLite = 53,
    CurtainWallGridLite = 54,
    SolidSectionCutLite = 55,
    AlignSolidsToSurface = 56,
    // Fala L
    GableRoofLite = 57,
    RetainingWallLite = 58,
    SolidBooleanUnionLite = 59,
    SolidsCsvReport = 60,
    // Fala M
    ChimneySolidLite = 61,
    CanopySolidLite = 62,
    SolidPolarArrayLite = 63,
    LevelsFromSolids = 64,
    // Fala N
    ElevatorShaftLite = 65,
    ParkingStallGridLite = 66,
    SolidUniformScale = 67,
    NamedFenceRecall = 68,
    // Fala O
    GuardRailLite = 69,
    LoadingDockLite = 70,
    SolidMoveByDelta = 71,
    SolidsCountByKind = 72,
    // Fala P
    HandrailLite = 73,
    BikeRackLite = 74,
    SolidCloneOffset = 75,
    PurgeZeroVolumeSolids = 76,
    // Fala Q
    BollardRowLite = 77,
    PlanterBoxLite = 78,
    SolidRotateZ = 79,
    SolidsBoundingBox = 80
}

public static class CadMsToolCatalog
{
    public sealed record Entry(CadMsToolId Id, string Name, string Pattern, string Focus);

    public static IReadOnlyList<Entry> All { get; } =
    [
        new(CadMsToolId.FenceClip, "Fence CLIP", "MicroStation", "przycięcie fence"),
        new(CadMsToolId.FenceCopy, "Fence COPY", "MicroStation", "kopia w fence"),
        new(CadMsToolId.FilletLite, "Fillet lite", "AutoCAD", "zaokrąglenie narożnika"),
        new(CadMsToolId.ChamferLite, "Chamfer lite", "AutoCAD", "fazowanie narożnika"),
        new(CadMsToolId.BreakAtPoint, "BREAK @ punkt", "AutoCAD", "przerwanie linii"),
        new(CadMsToolId.PolarArray, "ARRAY polarny", "AutoCAD", "szyk wokół środka"),
        new(CadMsToolId.PathArray, "ARRAY po ścieżce", "AutoCAD", "szyk wzdłuż polilinii"),
        new(CadMsToolId.ConstructPerp, "Konstrukcja ⊥", "CAD/MS", "prostopadła"),
        new(CadMsToolId.ConstructParallel, "Konstrukcja ∥", "CAD/MS", "równoległa"),
        new(CadMsToolId.BoxSolid, "BOX bryła", "AutoCAD/Revit", "prostopadłościan"),
        new(CadMsToolId.CylinderSolid, "CYLINDER bryła", "AutoCAD", "walec"),
        new(CadMsToolId.ConeSolid, "CONE bryła", "AutoCAD", "stożek"),
        new(CadMsToolId.PipeFromCenterline, "Rura z osi", "MS/Civil", "pipe/tube lite"),
        new(CadMsToolId.AlignmentStations, "Stacje na osi", "Civil/MS", "pikietaż"),
        new(CadMsToolId.CrossSectionAlign, "Przekrój z osi", "Civil/MS", "przekrój poprzeczny"),
        new(CadMsToolId.SpotCoordinate, "Spot N/E/H", "Revit/ACAD", "rzędna punktowa"),
        new(CadMsToolId.AcsLite, "ACS lokalny", "MicroStation", "układ pomocniczy"),
        new(CadMsToolId.DropComplex, "DROP kompleks", "MicroStation", "rozbicie złożenia"),
        new(CadMsToolId.LevelSymbology, "Symbologia level", "MicroStation", "kolor/waga warstwy"),
        new(CadMsToolId.StretchLite, "STRETCH lite", "AutoCAD", "rozciąganie wierzchołków"),
        new(CadMsToolId.LoftLite, "LOFT lite", "AutoCAD/Revit", "loft między profilami"),
        new(CadMsToolId.Helix, "HELIX", "AutoCAD", "spirala 3D lite"),
        new(CadMsToolId.UcsSaveRestore, "UCS save/restore", "AutoCAD", "zapis/przywróć UCS"),
        new(CadMsToolId.ReferenceAttachLite, "Reference attach", "MicroStation", "podkład / xref lite"),
        new(CadMsToolId.TaperExtrudeLite, "TAPER extrude", "AutoCAD/Revit", "wyciągnięcie ze stożkowaniem"),
        new(CadMsToolId.WedgeSolid, "WEDGE bryła", "AutoCAD", "klin / wedge"),
        new(CadMsToolId.LevelFilterSet, "Level filter set", "MicroStation", "filtr warstw/level"),
        new(CadMsToolId.SphereSolid, "SPHERE bryła", "AutoCAD", "kula"),
        new(CadMsToolId.TorusSolid, "TORUS bryła", "AutoCAD", "torus"),
        new(CadMsToolId.PyramidSolid, "PYRAMID bryła", "AutoCAD/Revit", "ostrosłup"),
        new(CadMsToolId.ArrayAlong3dPath, "ARRAY 3D path", "AutoCAD", "szyk wzdłuż ścieżki 3D"),
        new(CadMsToolId.MirrorSolidLite, "MIRROR solid", "AutoCAD", "odbij bryłę"),
        new(CadMsToolId.EllipsoidSolid, "ELLIPSOID bryła", "AutoCAD", "elipsoida"),
        new(CadMsToolId.FrustumSolid, "FRUSTUM bryła", "AutoCAD", "stożek ścięty"),
        new(CadMsToolId.RectArraySolid, "ARRAY prost. brył", "AutoCAD", "szyk prostokątny brył"),
        new(CadMsToolId.AlignFootprintAxis, "Align footprint", "Civil/MS", "wyrównaj footprint do osi"),
        new(CadMsToolId.DomeSolid, "DOME bryła", "AutoCAD/Revit", "kopuła / hemisphere"),
        new(CadMsToolId.StairSolidLite, "STAIR lite", "Revit", "schodki lite"),
        new(CadMsToolId.SolidsVolumeReport, "Volume report", "Revit/ACAD", "suma objętości brył"),
        new(CadMsToolId.NamedFenceSave, "Named fence", "MicroStation", "zapisz fence jako nazwany"),
        new(CadMsToolId.RampSolid, "RAMP bryła", "Revit/ACAD", "rampa / pochylnia"),
        new(CadMsToolId.ColumnGridSolid, "COLUMN grid", "Revit", "siatka słupów"),
        new(CadMsToolId.SolidColorTag, "Solid color tag", "ACAD/Revit", "tag koloru brył"),
        new(CadMsToolId.FenceFromSolids, "Fence from solids", "MicroStation", "fence z footprintów"),
        new(CadMsToolId.BalconySolid, "BALCONY bryła", "Revit", "balkon lite"),
        new(CadMsToolId.SlabOpeningLite, "SLAB opening", "Revit", "otwór w płycie"),
        new(CadMsToolId.SolidFacesExport, "Solid faces", "ACAD", "eksport ścian footprint"),
        new(CadMsToolId.LevelElevationSet, "Level elevations", "Revit/MS", "zestaw rzędnych poziomów"),
        new(CadMsToolId.ParapetSolid, "PARAPET bryła", "Revit", "parapet / attyka"),
        new(CadMsToolId.FoundationPad, "FOUNDATION pad", "Revit/Civil", "stopa fundamentowa"),
        new(CadMsToolId.SolidRenameBatch, "Rename solids", "ACAD", "wsadowa zmiana nazw"),
        new(CadMsToolId.ClearEmptyLevels, "Clear empty levels", "MS/Revit", "czyść puste poziomy"),
        new(CadMsToolId.RoofHipLite, "ROOF hip lite", "Revit", "dach czterospadowy lite"),
        new(CadMsToolId.CurtainWallGridLite, "Curtain wall grid", "Revit", "siatka ściany kurtynowej"),
        new(CadMsToolId.SolidSectionCutLite, "Section cut solid", "ACAD/Revit", "cięcie bryły płaszczyzną Z"),
        new(CadMsToolId.AlignSolidsToSurface, "Align solids→surf", "Civil/MS", "osiadaj bryły na powierzchni"),
        new(CadMsToolId.GableRoofLite, "ROOF gable lite", "Revit", "dach dwuspadowy lite"),
        new(CadMsToolId.RetainingWallLite, "Retaining wall", "Civil/Revit", "mur oporowy lite"),
        new(CadMsToolId.SolidBooleanUnionLite, "Boolean UNION solids", "ACAD", "suma footprintów brył"),
        new(CadMsToolId.SolidsCsvReport, "Solids CSV report", "ACAD/Revit", "raport brył CSV-lite"),
        new(CadMsToolId.ChimneySolidLite, "CHIMNEY bryła", "Revit", "komin lite"),
        new(CadMsToolId.CanopySolidLite, "CANOPY bryła", "Revit", "zadaszenie / canopy"),
        new(CadMsToolId.SolidPolarArrayLite, "ARRAY polar brył", "AutoCAD", "szyk polarny bryły"),
        new(CadMsToolId.LevelsFromSolids, "Levels from solids", "Revit/MS", "poziomy z rzędnych brył"),
        new(CadMsToolId.ElevatorShaftLite, "ELEVATOR shaft", "Revit", "szyb windy lite"),
        new(CadMsToolId.ParkingStallGridLite, "Parking stall grid", "Civil/Revit", "siatka miejsc postojowych"),
        new(CadMsToolId.SolidUniformScale, "SCALE solid", "AutoCAD", "jednolita skala bryły"),
        new(CadMsToolId.NamedFenceRecall, "Recall named fence", "MicroStation", "przywróć nazwany fence"),
        new(CadMsToolId.GuardRailLite, "Guard rail", "Civil/MS", "barierka ochronna lite"),
        new(CadMsToolId.LoadingDockLite, "Loading dock", "Revit", "dok załadunkowy lite"),
        new(CadMsToolId.SolidMoveByDelta, "MOVE solid Δ", "AutoCAD", "przesuń bryłę o ΔX/ΔY/ΔZ"),
        new(CadMsToolId.SolidsCountByKind, "Count by kind", "ACAD/Revit", "licznik brył wg rodzaju"),
        new(CadMsToolId.HandrailLite, "Handrail", "Revit", "poręcz lite"),
        new(CadMsToolId.BikeRackLite, "Bike rack", "Civil/Revit", "stojak rowerowy lite"),
        new(CadMsToolId.SolidCloneOffset, "Clone solid offset", "AutoCAD", "klon bryły z offsetem"),
        new(CadMsToolId.PurgeZeroVolumeSolids, "Purge zero-V solids", "ACAD", "usuń bryły V≈0"),
        new(CadMsToolId.BollardRowLite, "Bollard row", "Civil/MS", "rząd słupków lite"),
        new(CadMsToolId.PlanterBoxLite, "Planter box", "Revit", "donica / planter"),
        new(CadMsToolId.SolidRotateZ, "ROTATE Z solid", "AutoCAD", "obrót bryły wokół Z"),
        new(CadMsToolId.SolidsBoundingBox, "Solids AABB", "ACAD/Revit", "AABB wszystkich brył")
    ];

    public static int Count => All.Count;
}
