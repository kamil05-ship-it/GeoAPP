---
name: surface-asbuilt
description: "Builds and checks GeoAPP 3D surfaces and as-built BIM-lite. Covers TIN from cloud, survey points or DEM, breaklines, sections, volumes, mesh export, scan-to-model detection, levels, survey point and IFC-lite. Use when the user works on Modelowanie 3D, TIN, przekroje, objętości, as-built or BIM-lite. Revit, Civil 3D and AutoCAD 3D are capability references only."
---

# GeoAPP 3D modeling

Revit levels, survey point, walls and slabs, and Civil 3D surfaces, breaklines, sections and cut/fill are UX references. GeoAPP modeling is its own C# module. Do not drive Revit, Civil 3D, FreeCAD, xBIM, Open3D or CloudCompare.

Stack: `Services/Modeling`, `Services/Exchange` (`IfcLiteExchange`, `LandXmlExchange`), `SurfaceModel`, `BimLiteModel`. Default CRS `EPSG:2180`. Surfaces archive under `modeling/` via `SurfaceModelStore` and `BimLiteStore`.

## Surface workflow

1. Set CRS and check one control point against project points or the cloud.
2. Build TIN:
   - cloud: `TinSurfaceBuilder.FromPointCloud`
   - survey points: `TinSurfaceBuilder.FromSurveyPoints` (optional breaklines)
   - DEM: `TinSurfaceBuilder.FromHeightGrid`
3. Decimate with `TinSurfaceBuilder.Decimate` only on a working copy.
4. Sections: `SurfaceSectionService.SampleAlongAxis`, then CSV or DXF.
5. Volumes between two surfaces: `SurfaceVolumeBetween.Compute`.
6. Export `MeshExport.WriteObj` / `WritePly`. Planar UV texture: `MeshTextureLite`.
7. Save with `SurfaceModelStore.Save`. Verify with `tools/ModelingSmoke`.

A surface without a sensible boundary or with huge triangles across gaps inflates volume. Check triangle count, Z range and one spot elevation.

## As-built and scan-to-model

1. Agree scope: which elements, idealised or as-is, LOD-lite. Hidden or unscanned parts stay flagged assumptions.
2. Coordinates first: `BimLiteModel.CrsCode`, `ProjectBasePoint`, `SurveyPoint`.
3. Levels, grid, walls/slabs, blocks and CAD edits: `AsBuiltCadToolkit.Run` (`AsBuiltToolCatalog`). Extra solids, sections and alignments: `CadMsToolkit`, `ExtraCadToolkit`.
4. Detect from cloud or TIN: `ElementAutoDetector`. AI proposals: `AiModelingProposer` accept / reject / edit contour / pin to project points. Keep a provenance report.
5. Object library and IFC-lite: `ObjectLibToolkit`, `IfcLiteExchange`. LandXML-lite surfaces: `LandXmlExchange` with `ExchangeLossReport`.

The cloud stays the survey reference. Model a straight wall only when deviation is inside the agreed threshold.

## Check before handoff

- CRS, survey point and one known survey control point match the project. Agreement among models alone does not prove the ground position.
- TIN, section and volume numbers are in metres and m³.
- Export reopens; loss report lists skipped IFC/LandXML content.
- BIM-lite is not a full Revit or IFC4 model.

## Do not

- Install Revit, Civil 3D or FreeCAD skills, or add xBIM / IfcOpenShell because an IFC skill used those libraries.
- Port scan-to-BIM steps that link RCP into Revit or run CloudCompare heat maps.
- Treat paper-space AutoCAD 3D solids or Civil 3D corridors as GeoAPP features. GeoAPP has TIN, BIM-lite solids and IFC-lite.
