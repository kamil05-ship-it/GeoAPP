---
name: spatial-analysis
description: "Runs GeoAPP spatial analysis as an ordered workflow with a check after each step. Covers inspect, CRS, topology, reproject, buffer, overlay, join by location, zonal and DEM terrain. Use when the user asks to buffer, clip, intersect, join, measure, contour, or compute slope, hillshade or zonal statistics in Analizy przestrzenne."
---

# GeoAPP spatial analysis

Implement and run buffer, clip, overlay, zonal and related tools in GeoAPP C#. Do not drive an external GIS desktop, write a Python GIS script, or shell out to a GIS processor.

Stack: `Services/Analysis/*`, `GdalRuntime` (`MaxRev.Gdal.Universal`, OSGeo.GDAL / OGR / OSR from [GDAL](https://github.com/OSGeo/gdal)), `DrawingDocument`, project points. Default CRS is `EPSG:2180`. Survey `MapVertex.X` is northing and `MapVertex.Y` is easting. Distances and buffer widths are metres.

Call `GdalRuntime.Ensure()` (or `AnalysisGeometry.EnsureGdal()`) before OGR overlay and buffer work. On Windows ARM64, [GDAL](https://github.com/OSGeo/gdal) may be unavailable; stop with `GdalRuntime.UnavailableReason`.

## Always first

1. Inspect inputs on `DrawingDocument`: layer names, geometry kinds, entity counts, `CrsCode`, extent. Use `LayerStatisticsService.ComputeLayerStats`.
2. Frame the question: which layers, which distance, which DEM, which study polygon. If the data cannot answer, say so.
3. Confirm one projected CRS in metres. Reproject with `Phase2VectorToolsService.ReprojectLayer` / `CoordinateTransformService` before measuring. Do not buffer or compute area in a geographic CRS.
4. Run `TopologyCheckerService` (`MustBeValid`, overlaps, gaps, dangles) before overlay.

## Order

Inspect → same CRS → topology → clip early → buffer → dissolve overlaps → overlay → join / select → areas and lengths last.

| Task | GeoAPP entry |
|---|---|
| Buffer, one-sided line buffer, dissolve overlaps | `SpatialBufferService.BufferLayer`, `VectorToolboxService.BufferDissolved` |
| Clip, intersect, union, difference | `SpatialOverlayService` |
| Select / join by location, nearest | `SpatialSelectService`, `JoinByLocationService`, `WrapUpVectorToolsService.JoinByNearest` |
| DEM, slope, aspect, hillshade, contours, zonal | `DemHeightService`, `SurfaceVolumeService`, `ContourService`, `ZonalStatisticsService`, `ZonalAdvancedService`, `DemRasterIo` |
| Slope raster, fill sinks, viewshed, proximity, line density, DBSCAN, zonal histogram | `MapProcessingGapService` |
| Layer opacity, categorized/graduated display, histogram | `LayerDisplayService`, `HistogramService` |
| Heatmap, network path | `HeatmapService`, `NetworkPathService` |

Write results with `AnalysisResultStore` onto the drawing, and tables with `AnalysisTableExporter`. Reopen the result layer and check count, CRS and geometry kind. Verify with `tools/AnalysisSmoke`.

## Check after each step

- Feature count did not drop to zero without a reason.
- Extent stays in the project CRS (not near 0,0 and not in degrees).
- A 100 m point buffer has area near 31 416 m². An area near 31 400 on a geographic CRS is square degrees: reproject, then buffer again. Dissolve before quoting covered area.
- Zonal: raster and polygons share a CRS; polygons much smaller than a DEM cell need a warning.
- Report counts, CRS and one cross-check number.

## Do not

- Install or follow a skill that starts an external GIS desktop or shells out to a GIS processor.
- Prefer a Python processing script over the C# analysis services.
- Invent hydrology (watershed, flow accumulation) that GeoAPP does not implement.
