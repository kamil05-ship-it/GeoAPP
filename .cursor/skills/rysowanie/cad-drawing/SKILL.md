---
name: cad-drawing
description: "Edits, inspects, imports and exports GeoAPP drawings. Covers layers, snap, DXF/DWG via [ACadSharp](https://github.com/DomCR/ACadSharp), layer mapping, version save-down, unit and coordinate checks, and map plot to PDF. Use when the user works on Rysowanie, DXF, DWG, hatches, parcels, or CAD exchange."
---

# GeoAPP drawing and CAD exchange

GeoAPP drawing lives in `DrawingDocument` and C# services. Read and write DXF/DWG with [ACadSharp](https://github.com/DomCR/ACadSharp). Do not drive an external CAD desktop, CAD plugins, COM automation, or a separate DWG converter.

Stack: `Models/Drawing`, `Services/Drawing`, [ACadSharp](https://github.com/DomCR/ACadSharp) (`DxfReader`, `DwgReader`, `DxfWriter`, `DwgWriter`). Drawing entities: point, line, polyline, arc, circle, rectangle, polygon, text, dimension, symbol. Hatches import as szafury via `DrawingSzafurService`. Project CRS defaults to `EPSG:2180`. Lengths on the map are metres.

## Before editing or exchanging

Agree, then record:

- purpose: map edit, CAD round-trip, or analysis input
- format and version from `CadExportVersions` (default AC1032 / DXF/DWG 2018). DWG writer does not support AC1021; that version is DXF only
- units: GeoAPP map units are metres. A millimetre drawing that lands 1000× off is a unit error, not a scale to hide
- coordinates: `DrawingDocument.CrsCode` and one known point versus project points
- layer mapping: `DrawingLayerMapping` / import mapping UI

## Inspect

1. Inspect before describing the drawing. Open the file and call `DrawingDxfExchange.Inspect(stream, isDwg)` for source layers and hatch count. `CadToGmlOsrodekService.InspectCad` does the same from a path.
2. Import with `DrawingDxfExchange.Import` (optional mappings, hatches on by default). Coordinates are copied as-is. Import does not convert `INSUNITS`. Unsupported CAD entities are skipped (`ConvertEntity` returns null). Name the skipped types.
3. Check entity count, layer names, one known length against metres, and one known coordinate. Measure from entity coordinates. A plot PNG or PDF is not a measurement. A 1000× size mismatch is a unit error.
4. Never overwrite the source file. Write a new path.

## Convert and plot

- DWG ↔ DXF and CAD → GeoJSON/SHP: `DrawingCadFileConverter.Convert`. No external CAD install.
- Vector SHP/GeoJSON: `DrawingVectorExchange`. GML: `DrawingGmlExchange`.
- Map PDF with legend, scale bar and north arrow: `MapPlotExporter`.
- Persist the drawing with `DrawingDocumentStore` inside the project archive.

Edit on the map through `Rysowanie` tools: `SnapEngine`, `DrawingUndoStack`, layer visibility and lock. Verify with `tools/DrawingSmoke`.

## Check after exchange

1. Units and one known dimension.
2. Position of one known point.
3. Entity and layer counts versus the source, including skipped types.
4. Export version the receiver can open.

## Do not

- Load CAD plugins or vendor CAD templates.
- Convert DWG through an external CAD just because a rejected skill preferred that path.
- Rescale geometry to "fix" units without finding the unit mismatch.
