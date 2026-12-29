using System.Collections.Generic;

namespace GeoAPP.Models.Modeling;

/// <summary>
/// Fala ObjectLib / BIM / autowykrywanie / automodelowanie — 76 narzędzi Modelowanie 3D
/// (70 baza + 6 tory/stal/podesty estradowe).
/// Własna implementacja C# (inspiracja BIM/fotogrametria/GIS — nie port 1:1).
/// </summary>
public enum ObjectLibToolId
{
    // ── Biblioteki obiektów (1–18) ──────────────────────────────────────────
    LibBrowseBuiltIn = 1,
    LibSearchByName = 2,
    LibFilterByCategory = 3,
    LibFilterByTag = 4,
    LibAddCustomTemplate = 5,
    LibEditTemplateParams = 6,
    LibDeleteTemplate = 7,
    LibDuplicateTemplate = 8,
    LibFavoriteToggle = 9,
    LibExportJson = 10,
    LibImportJson = 11,
    LibPlaceInstance = 12,
    LibPlaceArray = 13,
    LibReplaceInstance = 14,
    LibScheduleFromLibrary = 15,
    LibVersionBump = 16,
    LibValidateParams = 17,
    LibSeedDefaults = 18,

    // ── Obiekty BIM / IFC-lite (19–36) ─────────────────────────────────────
    BimAssignSemanticType = 19,
    BimSetPropertySet = 20,
    BimGenerateGlobalId = 21,
    BimLinkToLevel = 22,
    BimIfcExportLite = 23,
    BimIfcImportLite = 24,
    BimIfcExportWalls = 25,
    BimIfcExportRoofs = 26,
    BimIfcExportPipes = 27,
    BimIfcExportTerrain = 28,
    BimQuantityByType = 29,
    BimClassifyExistingSolids = 30,
    BimSpaceFromFootprint = 31,
    BimOpeningHost = 32,
    BimMaterialLayerSet = 33,
    BimTypeCatalogSync = 34,
    BimValidateSemantics = 35,
    BimRelAggregates = 36,

    // ── Autowykrywanie z chmury / TIN (37–54) ──────────────────────────────
    DetectWallPlanes = 37,
    DetectFloorPlanes = 38,
    DetectRoofPlanes = 39,
    DetectPipeCylinders = 40,
    DetectTerrainGround = 41,
    DetectColumns = 42,
    DetectCurbs = 43,
    DetectOpenings = 44,
    DetectBuildingFootprint = 45,
    DetectBreaklinesTin = 46,
    DetectVegetationClusters = 47,
    DetectVehicleBoxes = 48,
    DetectEdgeRails = 49,
    DetectCeilingPlanes = 50,
    DetectRampSlopes = 51,
    DetectClusterMerge = 52,
    DetectConfidenceFilter = 53,
    DetectExportCandidatesCsv = 54,

    // ── Automatyczne modelowanie wg rodzaju (55–70) ───────────────────────
    AutoModelWalls = 55,
    AutoModelFloors = 56,
    AutoModelRoofsFlat = 57,
    AutoModelRoofsGable = 58,
    AutoModelRoofsHip = 59,
    AutoModelPipes = 60,
    AutoModelTerrainTin = 61,
    AutoModelColumns = 62,
    AutoModelCurbs = 63,
    AutoModelBuildingMass = 64,
    AutoModelByTypeBatch = 65,
    AutoModelLodSet = 66,
    AutoModelAcceptAll = 67,
    AutoModelRejectLowConf = 68,
    AutoModelCommitToBim = 69,
    AutoModelReportProvenance = 70,

    // ── Tory / stal / podesty estradowe (71–76) ────────────────────────────
    DetectTrackRails = 71,
    DetectSteelElements = 72,
    DetectSteelPlatforms = 73,
    AutoModelTracks = 74,
    AutoModelSteel = 75,
    AutoModelSteelPlatforms = 76
}

public static class ObjectLibToolCatalog
{
    public sealed record Entry(ObjectLibToolId Id, string Name, string Group, string Focus);

    public static IReadOnlyList<Entry> All { get; } =
    [
        // Biblioteki
        new(ObjectLibToolId.LibBrowseBuiltIn, "Biblioteka: przegląd wbudowana", "Biblioteka", "katalog typów"),
        new(ObjectLibToolId.LibSearchByName, "Biblioteka: szukaj po nazwie", "Biblioteka", "wyszukiwanie"),
        new(ObjectLibToolId.LibFilterByCategory, "Biblioteka: filtr kategorii", "Biblioteka", "ściana/dach/rura/teren"),
        new(ObjectLibToolId.LibFilterByTag, "Biblioteka: filtr tagów", "Biblioteka", "metadane"),
        new(ObjectLibToolId.LibAddCustomTemplate, "Biblioteka: dodaj szablon", "Biblioteka", "custom template"),
        new(ObjectLibToolId.LibEditTemplateParams, "Biblioteka: edytuj parametry", "Biblioteka", "grubość/wys./⌀"),
        new(ObjectLibToolId.LibDeleteTemplate, "Biblioteka: usuń szablon", "Biblioteka", "cleanup"),
        new(ObjectLibToolId.LibDuplicateTemplate, "Biblioteka: duplikuj szablon", "Biblioteka", "klon"),
        new(ObjectLibToolId.LibFavoriteToggle, "Biblioteka: ulubione", "Biblioteka", "favorites"),
        new(ObjectLibToolId.LibExportJson, "Biblioteka: eksport JSON", "Biblioteka", "wymiana"),
        new(ObjectLibToolId.LibImportJson, "Biblioteka: import JSON", "Biblioteka", "wymiana"),
        new(ObjectLibToolId.LibPlaceInstance, "Biblioteka: wstaw instancję", "Biblioteka", "place"),
        new(ObjectLibToolId.LibPlaceArray, "Biblioteka: szyk instancji", "Biblioteka", "array place"),
        new(ObjectLibToolId.LibReplaceInstance, "Biblioteka: zamień typ", "Biblioteka", "swap type"),
        new(ObjectLibToolId.LibScheduleFromLibrary, "Biblioteka: zestawienie", "Biblioteka", "schedule"),
        new(ObjectLibToolId.LibVersionBump, "Biblioteka: bump wersji", "Biblioteka", "versioning"),
        new(ObjectLibToolId.LibValidateParams, "Biblioteka: walidacja parametrów", "Biblioteka", "QA"),
        new(ObjectLibToolId.LibSeedDefaults, "Biblioteka: seed domyślne typy", "Biblioteka", "ściany/dachy/rury/teren"),

        // BIM / IFC
        new(ObjectLibToolId.BimAssignSemanticType, "BIM: przypisz typ semantyczny", "BIM", "IfcWall/Roof/Pipe…"),
        new(ObjectLibToolId.BimSetPropertySet, "BIM: Property Set", "BIM", "Pset_*"),
        new(ObjectLibToolId.BimGenerateGlobalId, "BIM: generuj GlobalId", "BIM", "GUID IFC"),
        new(ObjectLibToolId.BimLinkToLevel, "BIM: link do kondygnacji", "BIM", "IfcBuildingStorey"),
        new(ObjectLibToolId.BimIfcExportLite, "BIM: eksport IFC-lite", "BIM", "XML as-built"),
        new(ObjectLibToolId.BimIfcImportLite, "BIM: import IFC-lite", "BIM", "XML → semantic"),
        new(ObjectLibToolId.BimIfcExportWalls, "BIM: IFC ściany", "BIM", "IfcWall"),
        new(ObjectLibToolId.BimIfcExportRoofs, "BIM: IFC dachy", "BIM", "IfcRoof"),
        new(ObjectLibToolId.BimIfcExportPipes, "BIM: IFC rury", "BIM", "IfcPipeSegment"),
        new(ObjectLibToolId.BimIfcExportTerrain, "BIM: IFC teren", "BIM", "IfcGeographicElement"),
        new(ObjectLibToolId.BimQuantityByType, "BIM: ilości wg typu", "BIM", "QTO"),
        new(ObjectLibToolId.BimClassifyExistingSolids, "BIM: klasyfikuj bryły", "BIM", "semantic tag"),
        new(ObjectLibToolId.BimSpaceFromFootprint, "BIM: IfcSpace z footprint", "BIM", "pomieszczenie"),
        new(ObjectLibToolId.BimOpeningHost, "BIM: otwór w hoście", "BIM", "IfcOpeningElement"),
        new(ObjectLibToolId.BimMaterialLayerSet, "BIM: warstwy materiału", "BIM", "LayerSet"),
        new(ObjectLibToolId.BimTypeCatalogSync, "BIM: sync typów z biblioteką", "BIM", "TypeObject"),
        new(ObjectLibToolId.BimValidateSemantics, "BIM: walidacja semantyki", "BIM", "QA IFC"),
        new(ObjectLibToolId.BimRelAggregates, "BIM: RelAggregates", "BIM", "hierarchia"),

        // Autowykrywanie
        new(ObjectLibToolId.DetectWallPlanes, "Wykryj: płaszczyzny ścian", "Detekcja", "RANSAC vertical"),
        new(ObjectLibToolId.DetectFloorPlanes, "Wykryj: posadzki", "Detekcja", "horizontal planes"),
        new(ObjectLibToolId.DetectRoofPlanes, "Wykryj: płaszczyzny dachu", "Detekcja", "sloped planes"),
        new(ObjectLibToolId.DetectPipeCylinders, "Wykryj: rury (cylindry)", "Detekcja", "cylinder fit"),
        new(ObjectLibToolId.DetectTerrainGround, "Wykryj: teren / grunt", "Detekcja", "ASPRS ground"),
        new(ObjectLibToolId.DetectColumns, "Wykryj: słupy", "Detekcja", "vertical clusters"),
        new(ObjectLibToolId.DetectCurbs, "Wykryj: krawężniki", "Detekcja", "edge lines"),
        new(ObjectLibToolId.DetectOpenings, "Wykryj: otwory", "Detekcja", "wall gaps"),
        new(ObjectLibToolId.DetectBuildingFootprint, "Wykryj: footprint budynku", "Detekcja", "hull building"),
        new(ObjectLibToolId.DetectBreaklinesTin, "Wykryj: breaklines z TIN", "Detekcja", "slope break"),
        new(ObjectLibToolId.DetectVegetationClusters, "Wykryj: roślinność", "Detekcja", "ASPRS veg"),
        new(ObjectLibToolId.DetectVehicleBoxes, "Wykryj: pojazdy (AABB)", "Detekcja", "ASPRS vehicle"),
        new(ObjectLibToolId.DetectEdgeRails, "Wykryj: balustrady / krawędzie", "Detekcja", "linear rails"),
        new(ObjectLibToolId.DetectCeilingPlanes, "Wykryj: stropy / sufity", "Detekcja", "ceiling Z"),
        new(ObjectLibToolId.DetectRampSlopes, "Wykryj: rampy", "Detekcja", "gentle slope"),
        new(ObjectLibToolId.DetectClusterMerge, "Wykryj: scal klastry", "Detekcja", "merge close"),
        new(ObjectLibToolId.DetectConfidenceFilter, "Wykryj: filtr ufności", "Detekcja", "conf threshold"),
        new(ObjectLibToolId.DetectExportCandidatesCsv, "Wykryj: eksport CSV kandydatów", "Detekcja", "report"),

        // Automodelowanie
        new(ObjectLibToolId.AutoModelWalls, "Auto: modeluj ściany", "Automodel", "z detekcji → wall"),
        new(ObjectLibToolId.AutoModelFloors, "Auto: modeluj posadzki", "Automodel", "slab"),
        new(ObjectLibToolId.AutoModelRoofsFlat, "Auto: dach płaski", "Automodel", "flat roof"),
        new(ObjectLibToolId.AutoModelRoofsGable, "Auto: dach dwuspadowy", "Automodel", "gable"),
        new(ObjectLibToolId.AutoModelRoofsHip, "Auto: dach czterospadowy", "Automodel", "hip"),
        new(ObjectLibToolId.AutoModelPipes, "Auto: modeluj rury", "Automodel", "pipe segments"),
        new(ObjectLibToolId.AutoModelTerrainTin, "Auto: modeluj teren TIN", "Automodel", "ground surface"),
        new(ObjectLibToolId.AutoModelColumns, "Auto: modeluj słupy", "Automodel", "column solids"),
        new(ObjectLibToolId.AutoModelCurbs, "Auto: modeluj krawężniki", "Automodel", "curb extrude"),
        new(ObjectLibToolId.AutoModelBuildingMass, "Auto: bryła budynku", "Automodel", "mass box"),
        new(ObjectLibToolId.AutoModelByTypeBatch, "Auto: batch wg typów", "Automodel", "all kinds"),
        new(ObjectLibToolId.AutoModelLodSet, "Auto: ustaw LOD", "Automodel", "LOD100–300"),
        new(ObjectLibToolId.AutoModelAcceptAll, "Auto: accept wszystkich", "Automodel", "commit proposals"),
        new(ObjectLibToolId.AutoModelRejectLowConf, "Auto: reject niskiej ufności", "Automodel", "QA"),
        new(ObjectLibToolId.AutoModelCommitToBim, "Auto: commit → BIM-lite", "Automodel", "archive"),
        new(ObjectLibToolId.AutoModelReportProvenance, "Auto: raport provenance", "Automodel", "AI vs auto vs lib"),

        // Tory / stal / estrady
        new(ObjectLibToolId.DetectTrackRails, "Wykryj: tory (szyny)", "Detekcja", "gauge + ASPRS rail"),
        new(ObjectLibToolId.DetectSteelElements, "Wykryj: elementy stalowe", "Detekcja", "belki/profile"),
        new(ObjectLibToolId.DetectSteelPlatforms, "Wykryj: podesty estradowe", "Detekcja", "deck + nogi"),
        new(ObjectLibToolId.AutoModelTracks, "Auto: modeluj tory", "Automodel", "track solids"),
        new(ObjectLibToolId.AutoModelSteel, "Auto: modeluj stal", "Automodel", "steel beams"),
        new(ObjectLibToolId.AutoModelSteelPlatforms, "Auto: modeluj podesty", "Automodel", "stage platforms")
    ];

    public static int Count => All.Count;
}
