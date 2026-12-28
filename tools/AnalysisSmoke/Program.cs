using System.Globalization;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;
using GeoAPP.Services.Modeling;

static void Assert(bool cond, string msg)
{
    if (!cond) throw new Exception("FAIL: " + msg);
    Console.WriteLine("OK  " + msg);
}

var square = new List<MapVertex>
{
    new(0, 0), new(10, 0), new(10, 10), new(0, 10)
};
Assert(Math.Abs(DrawingGeometry.PolygonArea(square) - 100) < 1e-9, "area 10x10 = 100");
Assert(Math.Abs(DrawingGeometry.PolygonPerimeter(square) - 40) < 1e-9, "perimeter = 40");
Assert(DrawingGeometry.PointInPolygon(new MapVertex(5, 5), square), "point inside");
Assert(!DrawingGeometry.PointInPolygon(new MapVertex(15, 5), square), "point outside");

var line = new List<MapVertex> { new(0, 0), new(3, 4) };
Assert(Math.Abs(DrawingGeometry.PolylineLength(line) - 5) < 1e-9, "3-4-5 length");

var doc = DrawingDocument.CreateDefault();
string areaLayer = doc.Layers.First(l => l.GeometryKind == DrawingGeometryKind.Area || l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase)).Id;
doc.Parcels.Add(new DrawingParcel
{
    Number = "123/4",
    LayerId = areaLayer,
    Vertices = square.Select(v => v.Clone()).ToList()
});
doc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Line,
    LayerId = doc.Layers[0].Id,
    Vertices = [new MapVertex(0, 0), new MapVertex(100, 0)]
});

var parcelRows = SpatialAnalysisEngine.ParcelReport(doc);
Assert(parcelRows.Count == 1, "parcel report count");
Assert(parcelRows[0].Name == "123/4", "parcel number");
Assert(parcelRows[0].Value == 100.ToString("F3", CultureInfo.InvariantCulture), "parcel area value");

var lenRows = SpatialAnalysisEngine.MeasureLineLengths(doc);
Assert(lenRows.Any(r => Math.Abs((r.NumericValue ?? 0) - 100) < 1e-9), "line length 100");

var points = new[]
{
    new SurveyPoint("A", "1", "1", "0", ""),
    new SurveyPoint("B", "50", "50", "0", ""),
    new SurveyPoint("C", "9", "9", "0", "")
};
var nearest = SpatialAnalysisEngine.NearestProjectPoint(new MapVertex(0, 0), points, _ => true);
Assert(nearest.Count == 1 && nearest[0].Name == "A", "nearest is A");

var inside = SpatialAnalysisEngine.SelectPointsInPolygon(square, points, "sq");
Assert(inside.Any(r => r.PointNumber == "A") && inside.Any(r => r.PointNumber == "C") &&
       inside.All(r => r.PointNumber != "B"), "select in polygon A+C");

var range = SpatialAnalysisEngine.SelectWithinDistance(new MapVertex(0, 0), 2, points, doc, "origin");
Assert(range.Any(r => r.PointNumber == "A"), "A within 2m");

string csv = Path.Combine(Path.GetTempPath(), "analizy-smoke.csv");
string xlsx = Path.Combine(Path.GetTempPath(), "analizy-smoke.xlsx");
AnalysisTableExporter.ExportCsv(csv, parcelRows);
AnalysisTableExporter.ExportXlsx(xlsx, parcelRows);
Assert(File.Exists(csv) && new FileInfo(csv).Length > 10, "csv written");
Assert(File.Exists(xlsx) && new FileInfo(xlsx).Length > 100, "xlsx written");

Console.WriteLine("ALL ANALYSIS SMOKE PASSED");

// --- 0.2.1 / 0.2.2 geoprocessing ---
AnalysisGeometry.EnsureGdal();
var geoDoc = DrawingDocument.CreateDefault();
DrawingLayer sketch = geoDoc.Layers.First(l => l.Name == "Szkic");
DrawingLayer parcelsLayer = geoDoc.Layers.First(l => l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase));
geoDoc.Entities.Add(new DrawingEntity
{
    LayerId = sketch.Id,
    Kind = DrawingEntityKind.Polygon,
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 10), new MapVertex(0, 10)]
});
geoDoc.Parcels.Add(new DrawingParcel
{
    LayerId = parcelsLayer.Id,
    Number = "overlap",
    Vertices = [new MapVertex(5, 5), new MapVertex(15, 5), new MapVertex(15, 15), new MapVertex(5, 15)]
});

DrawingLayer bufLayer = AnalysisResultStore.EnsureResultLayer(geoDoc, "Bufor_smoke", GeoprocessingOp.Buffer);
var buf = SpatialBufferService.BufferLayer(geoDoc, sketch.Id, 2.0, bufLayer.Id);
Assert(buf.Entities.Count >= 1, "buffer entities");
Assert(buf.Rows.Count >= 1 && buf.Rows[0].Category == "Bufor", "buffer rows");
double bufArea = DrawingGeometry.PolygonArea(buf.Entities[0].Vertices);
Assert(bufArea > 100, $"buffer area {bufArea}");

DrawingLayer interLayer = AnalysisResultStore.EnsureResultLayer(geoDoc, "Przeciecie_smoke", GeoprocessingOp.Intersection);
var inter = SpatialOverlayService.Intersect(geoDoc, sketch.Id, parcelsLayer.Id, interLayer.Id);
Assert(inter.Entities.Count >= 1, "intersection entities");
double interArea = DrawingGeometry.PolygonArea(inter.Entities[0].Vertices);
Assert(Math.Abs(interArea - 25) < 0.5, $"intersection area={interArea}");

DrawingLayer clipLayer = AnalysisResultStore.EnsureResultLayer(geoDoc, "Clip_smoke", GeoprocessingOp.Clip);
var clip = SpatialOverlayService.Clip(geoDoc, sketch.Id, parcelsLayer.Id, clipLayer.Id);
Assert(clip.Entities.Count >= 1, "clip entities");

DrawingLayer unionLayer = AnalysisResultStore.EnsureResultLayer(geoDoc, "Suma_smoke", GeoprocessingOp.Union);
var uni = SpatialOverlayService.Union(geoDoc, sketch.Id, parcelsLayer.Id, unionLayer.Id);
double unionArea = uni.Entities.Sum(e => DrawingGeometry.PolygonArea(e.Vertices));
Assert(Math.Abs(unionArea - 175) < 1.0, $"union area={unionArea}");

DrawingLayer diffLayer = AnalysisResultStore.EnsureResultLayer(geoDoc, "Roznica_smoke", GeoprocessingOp.Difference);
var diff = SpatialOverlayService.Difference(geoDoc, sketch.Id, parcelsLayer.Id, diffLayer.Id);
double diffArea = diff.Entities.Sum(e => DrawingGeometry.PolygonArea(e.Vertices));
Assert(Math.Abs(diffArea - 75) < 1.0, $"difference area={diffArea}");

var pts = new[] { new SurveyPoint("P1", "0", "0", "0", ""), new SurveyPoint("P2", "20", "0", "0", "") };
DrawingLayer ptsLayer = geoDoc.Layers.First(l => l.IsProjectPointsLayer);
DrawingLayer ptsBuf = AnalysisResultStore.EnsureResultLayer(geoDoc, "Bufor_pkt", GeoprocessingOp.Buffer);
var ptsResult = SpatialBufferService.BufferLayer(geoDoc, ptsLayer.Id, 1.0, ptsBuf.Id, pts);
Assert(ptsResult.Entities.Count == 2, $"point buffers={ptsResult.Entities.Count}");

Console.WriteLine("GEOPROCESSING SMOKE PASSED");

// --- 0.2.3 stats + contours ---
var statsDoc = DrawingDocument.CreateDefault();
DrawingLayer sk = statsDoc.Layers.First(l => l.Name == "Szkic");
statsDoc.Entities.Add(new DrawingEntity
{
    LayerId = sk.Id,
    Kind = DrawingEntityKind.Polygon,
    Vertices = [new MapVertex(0,0), new MapVertex(10,0), new MapVertex(10,10), new MapVertex(0,10)]
});
statsDoc.Entities.Add(new DrawingEntity
{
    LayerId = sk.Id,
    Kind = DrawingEntityKind.Line,
    Vertices = [new MapVertex(0,0), new MapVertex(5,0)]
});
var stats = LayerStatisticsService.ComputeLayerStats(statsDoc, sk.Id);
Assert(stats.Any(r => r.Name.Contains("Poligony") && r.Value == "1"), "stats polygons");
Assert(stats.Any(r => r.Name.Contains("Suma powierzchni")), "stats area sum");

var contourPts = new[]
{
    new SurveyPoint("1", "0", "0", "0", ""),
    new SurveyPoint("2", "10", "0", "0", ""),
    new SurveyPoint("3", "10", "10", "5", ""),
    new SurveyPoint("4", "0", "10", "5", ""),
    new SurveyPoint("5", "5", "5", "10", "")
};
DrawingLayer contLayer = AnalysisResultStore.EnsureResultLayer(statsDoc, "Warstwice", GeoprocessingOp.Buffer);
var contours = ContourService.GenerateFromProjectPoints(contourPts, contLayer.Id, 2.0);
Assert(contours.Polylines.Count >= 1, $"contours count={contours.Polylines.Count}");
Assert(contours.Rows.All(r => r.Category == "Warstwica"), "contour rows");
Console.WriteLine("STATS/CONTOURS SMOKE PASSED");

// --- 0.2.3 DEM + zonal ---
var demPts = new[]
{
    new SurveyPoint("1", "0", "0", "0", ""),
    new SurveyPoint("2", "20", "0", "0", ""),
    new SurveyPoint("3", "20", "20", "10", ""),
    new SurveyPoint("4", "0", "20", "10", ""),
    new SurveyPoint("5", "10", "10", "20", "")
};
var dem = DemHeightService.BuildIdwGrid(demPts, cellSizeMeters: 2.0);
Assert(dem.Columns >= 2 && dem.Rows >= 2, "dem grid size");
Assert(dem.TrySample(10, 10, out double hC) && hC > 5, $"dem center H={hC}");
var demRows = DemHeightService.GridSummary(dem);
Assert(demRows.Any(r => r.Category == "DEM"), "dem summary rows");
var slopeRows = DemHeightService.SlopeAspectSummary(dem);
Assert(slopeRows.Count >= 1, "slope rows");

var zonalDoc = DrawingDocument.CreateDefault();
DrawingLayer dz = zonalDoc.Layers.First(l => l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase));
zonalDoc.Parcels.Add(new DrawingParcel
{
    Number = "Z1",
    LayerId = dz.Id,
    Vertices = [new MapVertex(0,0), new MapVertex(20,0), new MapVertex(20,20), new MapVertex(0,20)]
});
var zonal = ZonalStatisticsService.ComputeForZones(zonalDoc, dz.Id, dem, demPts);
Assert(zonal.Count == 1 && zonal[0].Category == "Zonal", "zonal row");
Assert(zonal[0].NumericValue is double zm && zm > 0, $"zonal mean={zonal[0].NumericValue}");
Console.WriteLine("DEM/ZONAL SMOKE PASSED");

// --- 0.2.4 volume / profile / DEM I/O ---
var vol = SurfaceVolumeService.Compute(dem, baseLevel: 5.0);
Assert(vol.CellCount > 0, "volume cells");
Assert(vol.VolumeAboveM3 >= 0 && vol.VolumeBelowM3 >= 0, "cut/fill non-negative");
Assert(vol.SurfaceArea3dM2 >= vol.PlanarAreaM2 - 1e-6, "3D area ≥ planar");
var volRows = SurfaceVolumeService.ToResultRows(vol);
Assert(volRows.Any(r => r.Name.Contains("Nasyp")), "volume rows");

var profile = ElevationProfileService.SamplePolyline(
    [new MapVertex(0, 10), new MapVertex(20, 10)], dem, stepMeters: 2.0);
Assert(profile.Samples.Count >= 3, $"profile samples={profile.Samples.Count}");
Assert(profile.Rows.Any(r => r.Category == "Profil"), "profile rows");

var shade = SurfaceVolumeService.ComputeHillshade(dem);
Assert(shade.Columns == dem.Columns && shade.HasValue[1, 1], "hillshade grid");

string tmpDir = Path.Combine(Path.GetTempPath(), "geoapp-dem-smoke-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(tmpDir);
try
{
    string asc = Path.Combine(tmpDir, "dem.asc");
    string xyz = Path.Combine(tmpDir, "dem.xyz");
    string tif = Path.Combine(tmpDir, "dem.tif");
    DemRasterIo.ExportAsc(dem, asc);
    DemRasterIo.ExportXyz(dem, xyz);
    DemRasterIo.ExportGeoTiff(dem, tif);
    Assert(File.Exists(asc) && new FileInfo(asc).Length > 50, "asc written");
    Assert(File.Exists(xyz) && new FileInfo(xyz).Length > 50, "xyz written");
    Assert(File.Exists(tif) && new FileInfo(tif).Length > 50, "tif written");

    HeightGrid ascIn = DemRasterIo.ImportAsc(asc);
    Assert(ascIn.Columns == dem.Columns && ascIn.Rows == dem.Rows, "asc round-trip size");
    Assert(Math.Abs(ascIn.Values[ascIn.Rows / 2, ascIn.Columns / 2] -
                    dem.Values[dem.Rows / 2, dem.Columns / 2]) < 1e-3, "asc values");

    HeightGrid tifIn = DemRasterIo.ImportGeoTiff(tif);
    Assert(tifIn.Columns == dem.Columns && tifIn.Rows == dem.Rows, "tif round-trip size");
    Assert(Math.Abs(tifIn.CellSize - dem.CellSize) < 1e-6, "tif cell");
}
finally
{
    try { Directory.Delete(tmpDir, recursive: true); } catch { /* ignore */ }
}

Console.WriteLine("VOLUME/PROFILE/DEM-IO SMOKE PASSED");

// --- 0.2.5 TIN / contour polygons / isolines from raster / simplify ---
var tin = TinInterpolationService.BuildGrid(demPts, TinInterpolationService.Method.Tin, cellSizeMeters: 2.0);
Assert(tin.Columns >= 2, "tin grid size");
Assert(tin.TrySample(10, 10, out double tinH), "tin sample");
Assert(tinH > 5, $"tin H={tinH}");
var nn = TinInterpolationService.BuildGrid(demPts, TinInterpolationService.Method.NaturalNeighborLite, cellSizeMeters: 2.0);
Assert(nn.TrySample(10, 10, out double nnH), "nn sample");
Assert(double.IsFinite(nnH), $"nn H={nnH}");

DrawingLayer isoLayer = AnalysisResultStore.EnsureResultLayer(statsDoc, "IsolinesDEM", GeoprocessingOp.Buffer);
var iso = ContourService.GenerateFromGrid(dem, isoLayer.Id, 2.0, simplifyTolerance: 0.1);
Assert(iso.Polylines.Count >= 1, $"isolines from dem={iso.Polylines.Count}");

var cpoly = ContourPolygonService.GenerateFromGrid(dem, isoLayer.Id, 5.0);
Assert(cpoly.Polygons.Count >= 1, $"contour polygons={cpoly.Polygons.Count}");

var dense = GeometrySimplify.Densify([new MapVertex(0, 0), new MapVertex(10, 0)], 2.5);
Assert(dense.Count >= 4, $"densify count={dense.Count}");
var simp = GeometrySimplify.Simplify(dense, 0.5);
Assert(simp.Count <= dense.Count && simp.Count >= 2, $"simplify {dense.Count}→{simp.Count}");
var smoothed = ContourService.SmoothPolylines(iso.Polylines, isoLayer.Id, 0.5);
Assert(smoothed.Polylines.Count == iso.Polylines.Count, "smooth count");
Console.WriteLine("TIN/CONTOUR-POLY/SMOOTH SMOKE PASSED");

// --- 0.2.6 vector toolbox + select by location ---
var vtDoc = DrawingDocument.CreateDefault();
DrawingLayer va = vtDoc.Layers.First(l => l.GeometryKind == DrawingGeometryKind.Area || l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase));
vtDoc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Polygon, LayerId = va.Id,
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 10), new MapVertex(0, 10)]
});
vtDoc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Polygon, LayerId = va.Id,
    Vertices = [new MapVertex(8, 8), new MapVertex(18, 8), new MapVertex(18, 18), new MapVertex(8, 18)]
});
DrawingLayer outL = AnalysisResultStore.EnsureResultLayer(vtDoc, "DissolveOut", GeoprocessingOp.Union);
var dissolved = VectorToolboxService.DissolveLayer(vtDoc, va.Id, outL.Id);
Assert(dissolved.Entities.Count >= 1, "dissolve entities");
var cents = VectorToolboxService.Centroids(vtDoc, va.Id, outL.Id);
Assert(cents.Entities.Count == 2, $"centroids={cents.Entities.Count}");
var bufDis = VectorToolboxService.BufferDissolved(vtDoc, va.Id, 1.0, outL.Id);
Assert(bufDis.Entities.Count >= 1, "buffer dissolved");

var ptDoc = DrawingDocument.CreateDefault();
DrawingLayer ptLayer = ptDoc.Layers.First(l => l.GeometryKind == DrawingGeometryKind.Point || l.Name.Contains("Punkt", StringComparison.OrdinalIgnoreCase));
foreach (var (x, y) in new[] { (0.0, 0.0), (10.0, 0.0), (5.0, 8.0), (2.0, 4.0) })
{
    ptDoc.Entities.Add(new DrawingEntity
    {
        Kind = DrawingEntityKind.Point, LayerId = ptLayer.Id,
        Vertices = [new MapVertex(x, y)]
    });
}
DrawingLayer meshL = AnalysisResultStore.EnsureResultLayer(ptDoc, "Mesh", GeoprocessingOp.Buffer);
var del = VoronoiDelaunayService.DelaunayEdges(ptDoc, ptLayer.Id, meshL.Id);
Assert(del.Entities.Count >= 3, $"delaunay edges={del.Entities.Count}");
var vor = VoronoiDelaunayService.VoronoiCells(ptDoc, ptLayer.Id, meshL.Id);
Assert(vor.Entities.Count >= 3, $"voronoi cells={vor.Entities.Count}");

DrawingLayer lineL = AnalysisResultStore.EnsureResultLayer(vtDoc, "Lines", GeoprocessingOp.Buffer);
vtDoc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Polyline, LayerId = lineL.Id,
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 10)]
});
var dens = VectorToolboxService.DensifyLayer(vtDoc, lineL.Id, 2.0, outL.Id);
Assert(dens.Entities.Count == 1 && dens.Entities[0].Vertices.Count > 3, "densify");
var sel = SpatialSelectService.SelectByLocation(
    vtDoc, va.Id, va.Id, SpatialSelectService.SelectMode.Intersect);
Assert(sel.Rows.Count >= 1, "select intersect");
Console.WriteLine("VECTOR-TOOLBOX/SELECT SMOKE PASSED");

// --- 0.2.7–0.2.9 expression / field / join / zonal++ / raster / QA ---
var fc = FieldCalculatorService.ComputeAndStore(vtDoc, va.Id);
Assert(fc.UpdatedCount >= 2, $"field calc n={fc.UpdatedCount}");
var expr = ExpressionSelectService.Select(vtDoc, va.Id, "area_m2 > 50");
Assert(expr.Rows.Count >= 1, "expression select");

vtDoc.Entities[0].Attributes["tag"] = "A";
var join = JoinByLocationService.Join(vtDoc, va.Id, va.Id);
Assert(join.JoinedCount >= 1, "join by location");

var zadv = ZonalAdvancedService.Compute(zonalDoc, dz.Id, dem);
Assert(zadv.Any(r => r.Name.Contains("stdev")), "zonal++ stdev");
Assert(zadv.Any(r => r.Name.Contains("majority")), "zonal++ majority");

var calc = RasterCalcService.Evaluate(dem, "A+1");
Assert(calc.TrySample(10, 10, out double ch) && Math.Abs(ch - (hC + 1)) < 1e-6, $"raster calc={ch}");
var re = RasterCalcService.Reclassify(dem, "0:1,10:2,15:3");
Assert(re.TrySample(10, 10, out double rc) && rc >= 1, $"reclass={rc}");

var qa = DemQaReportService.Build(dem);
Assert(qa.Rows.Any(r => r.Name.Contains("Pokrycie")), "qa coverage");
Assert(qa.Histogram.Count >= 1, "qa histogram");
string qaDir = Path.Combine(Path.GetTempPath(), "geoapp-qa-" + Guid.NewGuid().ToString("N")[..8]);
try
{
    DemQaReportService.ExportCsvPack(qaDir, qa, dem);
    Assert(File.Exists(Path.Combine(qaDir, "dem-qa.csv")), "qa csv");
    DemQaReportService.ExportProtocolPdf(Path.Combine(qaDir, "qa.pdf"), qa);
    Assert(File.Exists(Path.Combine(qaDir, "qa.pdf")), "qa pdf");
}
finally
{
    try { Directory.Delete(qaDir, true); } catch { /* ignore */ }
}
Console.WriteLine("EXPRESSION/RASTER/QA SMOKE PASSED");

// --- 0.2.10 sided buffer + poles + parcel topology ---
var sideDoc = DrawingDocument.CreateDefault();
DrawingLayer sideLine = AnalysisResultStore.EnsureResultLayer(sideDoc, "Linie_buf", GeoprocessingOp.Buffer);
sideDoc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Line,
    LayerId = sideLine.Id,
    Vertices = [new MapVertex(0, 0), new MapVertex(20, 0)]
});
DrawingLayer leftOut = AnalysisResultStore.EnsureResultLayer(sideDoc, "Buf_L", GeoprocessingOp.Buffer);
var leftBuf = SpatialBufferService.BufferLayer(
    sideDoc, sideLine.Id, 2.0, leftOut.Id, side: SpatialBufferService.BufferSide.Left);
Assert(leftBuf.Entities.Count >= 1, "left buffer entities");
double leftCy = leftBuf.Entities[0].Vertices.Average(v => v.Y);
Assert(leftCy > 0.2, $"left buffer centroid Y={leftCy} (oczekiwane >0)");

DrawingLayer rightOut = AnalysisResultStore.EnsureResultLayer(sideDoc, "Buf_R", GeoprocessingOp.Buffer);
var rightBuf = SpatialBufferService.BufferLayer(
    sideDoc, sideLine.Id, 2.0, rightOut.Id, side: SpatialBufferService.BufferSide.Right);
Assert(rightBuf.Entities.Count >= 1, "right buffer entities");
double rightCy = rightBuf.Entities[0].Vertices.Average(v => v.Y);
Assert(rightCy < -0.2, $"right buffer centroid Y={rightCy} (oczekiwane <0)");

var bufDisSide = VectorToolboxService.BufferDissolved(
    sideDoc, sideLine.Id, 1.5, leftOut.Id, side: SpatialBufferService.BufferSide.Left);
Assert(bufDisSide.Entities.Count >= 1, "buffer dissolve one-sided");

DrawingLayer polyL = sideDoc.Layers.First(l =>
    l.GeometryKind == DrawingGeometryKind.Area || l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase));
sideDoc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Polygon,
    LayerId = polyL.Id,
    Vertices = [new MapVertex(0, 0), new MapVertex(30, 0), new MapVertex(30, 20), new MapVertex(0, 20)]
});
DrawingLayer polesOut = AnalysisResultStore.EnsureResultLayer(sideDoc, "Poles", GeoprocessingOp.Buffer);
var poles = VectorToolboxService.PolesOfInaccessibility(sideDoc, polyL.Id, polesOut.Id);
Assert(poles.Entities.Count >= 1, "poles of inaccessibility");
Assert(poles.Rows[0].NumericValue is double pr && pr > 1.0, $"pole radius={poles.Rows[0].NumericValue}");

var ringA = new List<MapVertex> { new(0, 0), new(10, 0), new(10, 10), new(0, 10) };
sideDoc.Parcels.Add(new DrawingParcel { Number = "A", LayerId = polyL.Id, Vertices = ringA });
var near = new List<MapVertex> { new(10.05, 0.02), new(20, 0), new(20, 10), new(10.04, 10.01) };
var snap = ParcelTopology.SnapSharedVertices(near, sideDoc.Parcels, 0.2);
Assert(snap.SnappedCount >= 2, $"shared vertices snapped={snap.SnappedCount}");
Assert(ParcelTopology.TryValidateParcelRing(snap.Vertices, out _), "snapped ring valid");
Assert(!ParcelTopology.TryValidateParcelRing(
    [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(0, 10), new MapVertex(10, 10)], out _),
    "bowtie rejected");
Console.WriteLine("SIDED-BUFFER/POLES/TOPOLOGY SMOKE PASSED");

// --- Faza 6 GIS deep (P1/P2 spoza #58/#60) ---
var p6 = DrawingDocument.CreateDefault();
DrawingLayer p6Sketch = p6.Layers.First(l => l.Name == "Szkic");
DrawingLayer p6Parcels = p6.Layers.First(l =>
    l.GeometryKind == DrawingGeometryKind.Area || l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase));

p6.Entities.Add(new DrawingEntity
{
    LayerId = p6Sketch.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "A",
    ObjectCode = "GRP1",
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 10), new MapVertex(0, 10)],
    Attributes = { ["buffer_m"] = "2", ["code"] = "GRP1" }
});
p6.Entities.Add(new DrawingEntity
{
    LayerId = p6Sketch.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "B",
    ObjectCode = "GRP1",
    Vertices = [new MapVertex(8, 8), new MapVertex(18, 8), new MapVertex(18, 18), new MapVertex(8, 18)],
    Attributes = { ["buffer_m"] = "1.5", ["code"] = "GRP1" }
});
p6.Entities.Add(new DrawingEntity
{
    LayerId = p6Sketch.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "tiny",
    ObjectCode = "GRP2",
    Vertices = [new MapVertex(10, 10), new MapVertex(10.5, 10), new MapVertex(10.5, 10.5), new MapVertex(10, 10.5)],
    Attributes = { ["code"] = "GRP2" }
});
p6.Entities.Add(new DrawingEntity
{
    LayerId = p6Sketch.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "n1",
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 10)]
});
p6.Entities.Add(new DrawingEntity
{
    LayerId = p6Sketch.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "n2",
    Vertices = [new MapVertex(10, 10), new MapVertex(20, 10), new MapVertex(20, 0)]
});
p6.Entities.Add(new DrawingEntity
{
    LayerId = p6Sketch.Id,
    Kind = DrawingEntityKind.Point,
    Text = "P",
    Vertices = [new MapVertex(1, 1)],
    Attributes = { ["code"] = "OSN" }
});
p6.Parcels.Add(new DrawingParcel
{
    LayerId = p6Parcels.Id,
    Number = "ref",
    Vertices = [new MapVertex(0, 0), new MapVertex(20, 0), new MapVertex(20, 20), new MapVertex(0, 20)]
});

DrawingLayer topoOut = AnalysisResultStore.EnsureResultLayer(p6, "Topo", GeoprocessingOp.Buffer);
var topo = TopologyCheckerService.Run(
    p6, p6Sketch.Id,
    [TopologyCheckerService.Rule.MustBeValid, TopologyCheckerService.Rule.MustNotOverlap],
    topoOut.Id);
Assert(topo.ErrorCount >= 1, $"topology overlaps errors={topo.ErrorCount}");

DrawingLayer pathOut = AnalysisResultStore.EnsureResultLayer(p6, "Path", GeoprocessingOp.Clip);
var path = NetworkPathService.ShortestPath(
    p6, p6Sketch.Id, new MapVertex(0, 0), new MapVertex(20, 0), pathOut.Id, snapToleranceMeters: 1);
Assert(path.Entities.Count == 1, "shortest path entity");
Assert(path.Rows[0].NumericValue is double plen && plen > 19, $"path length={path.Rows[0].NumericValue}");

DrawingLayer areaOut = AnalysisResultStore.EnsureResultLayer(p6, "Svc", GeoprocessingOp.Buffer);
var svc = NetworkPathService.ServiceArea(
    p6, p6Sketch.Id, new MapVertex(0, 0), 25, areaOut.Id, snapToleranceMeters: 1);
Assert(svc.Entities.Count >= 1, $"service area entities={svc.Entities.Count}");

DrawingLayer bufAOut = AnalysisResultStore.EnsureResultLayer(p6, "BufA", GeoprocessingOp.Buffer);
var bufA = Phase6AdvancedVectorService.BufferByAttribute(p6, p6Sketch.Id, "buffer_m", bufAOut.Id);
Assert(bufA.Entities.Count >= 2, $"buffer-by-attr={bufA.Entities.Count}");

DrawingLayer splitOut = AnalysisResultStore.EnsureResultLayer(p6, "Split", GeoprocessingOp.Union);
var split = Phase6AdvancedVectorService.SplitByField(p6, p6Sketch.Id, "code", splitOut.Id);
Assert(split.Rows.Count >= 2, $"split groups={split.Rows.Count}");

DrawingLayer snapOut = AnalysisResultStore.EnsureResultLayer(p6, "Snap", GeoprocessingOp.Clip);
var snapBatch = Phase6AdvancedVectorService.SnapGeometriesToLayer(
    p6, p6Sketch.Id, p6Parcels.Id, 0.2, snapOut.Id);
Assert(snapBatch.Entities.Count >= 1, "snap batch");

var statsCat = Phase6AdvancedVectorService.StatisticsByCategories(p6, p6Sketch.Id, "code");
Assert(statsCat.Count >= 1, "stats by categories");

DrawingLayer aggOut = AnalysisResultStore.EnsureResultLayer(p6, "Agg", GeoprocessingOp.Union);
var agg = Phase6AdvancedVectorService.AggregateByField(p6, p6Sketch.Id, "code", aggOut.Id);
Assert(agg.Entities.Count >= 1, "aggregate");

DrawingLayer offOut = AnalysisResultStore.EnsureResultLayer(p6, "Off", GeoprocessingOp.Buffer);
var off = Phase6AdvancedVectorService.OffsetLines(p6, p6Sketch.Id, 1.0, offOut.Id);
Assert(off.Entities.Count >= 1, "offset lines");

DrawingLayer elimOut = AnalysisResultStore.EnsureResultLayer(p6, "Elim", GeoprocessingOp.Union);
var elim = Phase6AdvancedVectorService.EliminatePolygons(p6, p6Sketch.Id, 1.0, elimOut.Id);
Assert(elim.Entities.Count >= 1, "eliminate");

DrawingLayer meanOut = AnalysisResultStore.EnsureResultLayer(p6, "Mean", GeoprocessingOp.Buffer);
var mean = Phase6AdvancedVectorService.MeanCoordinates(p6, p6Sketch.Id, meanOut.Id);
Assert(mean.Entities.Count == 1, "mean coordinates");

DrawingLayer regOut = AnalysisResultStore.EnsureResultLayer(p6, "Reg", GeoprocessingOp.Buffer);
var reg = Phase6AdvancedVectorService.RegularPoints(0, 0, 10, 10, 5, regOut.Id);
Assert(reg.Entities.Count == 9, $"regular points={reg.Entities.Count}");

DrawingLayer rndOut = AnalysisResultStore.EnsureResultLayer(p6, "Rnd", GeoprocessingOp.Buffer);
var rnd = Phase6AdvancedVectorService.RandomPoints(0, 0, 10, 10, 15, rndOut.Id, seed: 7);
Assert(rnd.Entities.Count == 15, "random points");

DrawingLayer ombbOut = AnalysisResultStore.EnsureResultLayer(p6, "OMBB", GeoprocessingOp.Union);
var ombb = Phase6AdvancedVectorService.OrientedMinimumBoundingBox(p6, p6Sketch.Id, ombbOut.Id);
Assert(ombb.Entities.Count >= 1, "OMBB");

DrawingLayer concOut = AnalysisResultStore.EnsureResultLayer(p6, "Conc", GeoprocessingOp.Union);
var conc = Phase6AdvancedVectorService.ConcaveHull(p6, p6Sketch.Id, concOut.Id, 0.4);
Assert(conc.Entities.Count == 1, "concave hull");

DrawingLayer extOut = AnalysisResultStore.EnsureResultLayer(p6, "Ext", GeoprocessingOp.Buffer);
var ext = Phase6AdvancedVectorService.ExtendShortenLines(p6, p6Sketch.Id, 2.0, extOut.Id);
Assert(ext.Entities.Count >= 1, "extend/shorten");

DrawingLayer explOut = AnalysisResultStore.EnsureResultLayer(p6, "Expl", GeoprocessingOp.Buffer);
var expl = Phase6AdvancedVectorService.ExplodeLines(p6, p6Sketch.Id, explOut.Id);
Assert(expl.Entities.Count >= 4, $"explode={expl.Entities.Count}");

DrawingLayer collOut = AnalysisResultStore.EnsureResultLayer(p6, "Coll", GeoprocessingOp.Buffer);
var coll = Phase6AdvancedVectorService.CollectLines(p6, p6Sketch.Id, collOut.Id);
Assert(coll.Entities.Count == 1, "collect lines");

var p6DemPts = new[]
{
    new SurveyPoint("1", "0", "0", "10", ""),
    new SurveyPoint("2", "20", "0", "12", ""),
    new SurveyPoint("3", "0", "20", "11", ""),
    new SurveyPoint("4", "20", "20", "13", ""),
    new SurveyPoint("5", "10", "10", "15", "")
};
var demA = DemHeightService.BuildIdwGrid(p6DemPts, cellSizeMeters: 2);
var demB = new HeightGrid
{
    OriginX = demA.OriginX + 2,
    OriginY = demA.OriginY + 2,
    CellSize = demA.CellSize,
    Columns = demA.Columns,
    Rows = demA.Rows,
    Values = demA.Values,
    HasValue = demA.HasValue,
    MinH = demA.MinH,
    MaxH = demA.MaxH,
    Source = "B"
};
var merged = Phase6RasterDeepService.MergeRasters([demA, demB], Phase6RasterDeepService.MosaicMode.Mean);
Assert(merged.Columns >= 2 && merged.Rows >= 2, "merge rasters");

var clipped = Phase6RasterDeepService.ClipByExtent(
    demA, demA.OriginX + 2, demA.OriginY + 2,
    demA.OriginX + demA.CellSize * 5, demA.OriginY + demA.CellSize * 5);
Assert(clipped.Columns < demA.Columns || clipped.Rows < demA.Rows, "clip by extent");

DrawingLayer pixOut = AnalysisResultStore.EnsureResultLayer(p6, "Pix", GeoprocessingOp.Buffer);
var pix = Phase6RasterDeepService.RasterPixelsToPoints(demA, pixOut.Id, stride: 3);
Assert(pix.Entities.Count >= 5, $"raster pts={pix.Entities.Count}");

var absGrid = Phase6RasterDeepService.EvaluateExtended(demA, "abs(A)");
Assert(absGrid.MinH >= 0, "abs(A)");
var powGrid = Phase6RasterDeepService.EvaluateExtended(demA, "A^2");
Assert(powGrid.MaxH >= demA.MaxH, "A^2");
var minGrid = Phase6RasterDeepService.EvaluateExtended(demA, "min(A,B)", demB);
Assert(minGrid.Columns == demA.Columns, "min(A,B)");

DrawingLayer ctrOut = AnalysisResultStore.EnsureResultLayer(p6, "CtrH", GeoprocessingOp.Buffer);
var labeled = Phase6InterpolationService.ContoursFromDemLabeled(demA, 1.0, ctrOut.Id);
Assert(labeled.Entities.Count >= 1, "labeled contours");
Assert(labeled.Entities[0].Attributes.ContainsKey("h") || labeled.Entities[0].Attributes.ContainsKey("contour"),
    "contour H attr");

// reverse: contours with H → DEM
foreach (DrawingEntity e in labeled.Entities.Take(5))
{
    e.LayerId = p6Sketch.Id;
    if (!e.Attributes.ContainsKey("h") && e.Attributes.TryGetValue("contour", out string? c))
        e.Attributes["h"] = c;
    p6.Entities.Add(e);
}
var reverse = Phase6InterpolationService.ContoursToDem(p6, p6Sketch.Id, cellSizeMeters: 2, heightAttribute: "h");
Assert(reverse.Grid is not null && reverse.Grid.Columns >= 2, "contours→DEM");

Console.WriteLine("PHASE6 GIS DEEP SMOKE PASSED");

// --- Wrap-up P0 (krok 9) ---
var wrapDoc = DrawingDocument.CreateDefault();
DrawingLayer wrapSketch = wrapDoc.Layers.First(l => l.Name == "Szkic");
DrawingLayer wrapParcels = wrapDoc.Layers.First(l =>
    l.GeometryKind == DrawingGeometryKind.Area || l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase));
wrapDoc.Entities.Add(new DrawingEntity
{
    LayerId = wrapSketch.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "A",
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 10), new MapVertex(0, 10)]
});
wrapDoc.Parcels.Add(new DrawingParcel
{
    LayerId = wrapParcels.Id,
    Number = "B",
    Vertices = [new MapVertex(5, 5), new MapVertex(15, 5), new MapVertex(15, 15), new MapVertex(5, 15)]
});
wrapDoc.Entities.Add(new DrawingEntity
{
    LayerId = wrapSketch.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "axis",
    Vertices = [new MapVertex(0, 0), new MapVertex(20, 0)]
});
wrapDoc.Entities.Add(new DrawingEntity
{
    LayerId = wrapSketch.Id,
    Kind = DrawingEntityKind.Point,
    Text = "P1",
    Vertices = [new MapVertex(1, 1)],
    Attributes = { ["code"] = "OSN" }
});

DrawingLayer multiOut = AnalysisResultStore.EnsureResultLayer(wrapDoc, "MultiRing", GeoprocessingOp.Buffer);
var multi = WrapUpVectorToolsService.MultiRingBuffer(wrapDoc, wrapSketch.Id, [2, 5], multiOut.Id);
Assert(multi.Entities.Count >= 2, $"multi-ring count={multi.Entities.Count}");

DrawingLayer symOut = AnalysisResultStore.EnsureResultLayer(wrapDoc, "Sym", GeoprocessingOp.Difference);
var sym = SpatialOverlayService.SymmetricalDifference(wrapDoc, wrapSketch.Id, wrapParcels.Id, symOut.Id);
Assert(sym.Entities.Count >= 1, "symmetrical difference");

DrawingLayer vertOut = AnalysisResultStore.EnsureResultLayer(wrapDoc, "Verts", GeoprocessingOp.Buffer);
var verts = WrapUpVectorToolsService.ExtractVertices(wrapDoc, wrapSketch.Id, vertOut.Id);
Assert(verts.Entities.Count >= 4, $"extract vertices={verts.Entities.Count}");

DrawingLayer alongOut = AnalysisResultStore.EnsureResultLayer(wrapDoc, "Along", GeoprocessingOp.Buffer);
var along = WrapUpVectorToolsService.PointsAlongGeometry(wrapDoc, wrapSketch.Id, 5, alongOut.Id);
Assert(along.Entities.Count >= 3, $"points along={along.Entities.Count}");

DrawingLayer gridOut = AnalysisResultStore.EnsureResultLayer(wrapDoc, "Grid", GeoprocessingOp.Union);
var grid = WrapUpVectorToolsService.CreateRectGrid(0, 0, 20, 10, 5, 5, gridOut.Id);
Assert(grid.Entities.Count == 8, $"grid cells={grid.Entities.Count}");

var wrapPts = new[]
{
    new SurveyPoint("1", "0", "0", "100", ""),
    new SurveyPoint("2", "10", "0", "101", ""),
    new SurveyPoint("3", "0", "10", "102", "")
};
var dmat = WrapUpVectorToolsService.DistanceMatrix(wrapPts);
Assert(dmat.Count == 3, $"distance matrix pairs={dmat.Count}");
Assert(Math.Abs((dmat[0].NumericValue ?? 0) - 10) < 1e-6 ||
       dmat.Any(r => Math.Abs((r.NumericValue ?? 0) - 10) < 1e-6), "distance 10 present");

DrawingLayer nearOut = AnalysisResultStore.EnsureResultLayer(wrapDoc, "Near", GeoprocessingOp.Clip);
var nearJoin = WrapUpVectorToolsService.JoinByNearest(wrapDoc, wrapSketch.Id, wrapSketch.Id, nearOut.Id);
Assert(nearJoin.Entities.Count >= 1, "join nearest");

var heat = HeatmapService.BuildFromProjectPoints(wrapPts, 8);
Assert(heat.Grid.MaxH > 0, $"heatmap peak={heat.Grid.MaxH}");

var morphPts = new[]
{
    new SurveyPoint("A", "0", "0", "10", ""),
    new SurveyPoint("B", "20", "0", "12", ""),
    new SurveyPoint("C", "0", "20", "11", ""),
    new SurveyPoint("D", "20", "20", "13", ""),
    new SurveyPoint("E", "10", "10", "15", "")
};
var morphDem = DemHeightService.BuildIdwGrid(morphPts, cellSizeMeters: 2);
var morph = TerrainMorphometryService.Compute(morphDem);
Assert(morph.Tpi.MaxH >= morph.Tpi.MinH, "TPI range");
Assert(morph.Roughness.MaxH >= 0, "roughness >= 0");

string wmtsUrl = DrawingWmtsService.BuildGetTileUrl(
    "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMTS/StandardResolution",
    "Raster", "EPSG:2180", "8", 10, 20);
Assert(wmtsUrl.Contains("REQUEST=GetTile", StringComparison.OrdinalIgnoreCase), "WMTS GetTile URL");
Assert(DrawingWmtsService.LooksLikeWmts(wmtsUrl), "LooksLikeWmts");

Console.WriteLine("WRAP-UP P0 SMOKE PASSED");

// --- Faza 2 P0: merge / fix / join field / count / aspect / rasterize / polygonize / hole fill ---
var p2Doc = DrawingDocument.CreateDefault();
DrawingLayer p2a = AnalysisResultStore.EnsureResultLayer(p2Doc, "P2_A", GeoprocessingOp.Buffer);
DrawingLayer p2b = AnalysisResultStore.EnsureResultLayer(p2Doc, "P2_B", GeoprocessingOp.Union);
p2Doc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Polygon, LayerId = p2a.Id, Text = "A",
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 10), new MapVertex(0, 10)],
    Attributes = { ["nr"] = "1", ["kod"] = "X" }
});
p2Doc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Polygon, LayerId = p2b.Id, Text = "B",
    Vertices = [new MapVertex(5, 5), new MapVertex(15, 5), new MapVertex(15, 15), new MapVertex(5, 15)],
    Attributes = { ["nr"] = "1", ["kod"] = "Y" }
});
DrawingLayer p2pts = AnalysisResultStore.EnsureResultLayer(p2Doc, "P2_Pts", GeoprocessingOp.Buffer);
p2Doc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Point, LayerId = p2pts.Id, Text = "P1",
    Vertices = [new MapVertex(2, 2)]
});
p2Doc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Point, LayerId = p2pts.Id, Text = "P2",
    Vertices = [new MapVertex(12, 12)]
});
DrawingLayer mergeOut = AnalysisResultStore.EnsureResultLayer(p2Doc, "P2_Merge", GeoprocessingOp.Union);
var merge = Phase2VectorToolsService.MergeLayers(p2Doc, [p2a.Id, p2b.Id], mergeOut.Id);
Assert(merge.Entities.Count == 2, $"merge n={merge.Entities.Count}");

DrawingLayer fixOut = AnalysisResultStore.EnsureResultLayer(p2Doc, "P2_Fix", GeoprocessingOp.Clip);
var fix = Phase2VectorToolsService.FixGeometries(p2Doc, p2a.Id, fixOut.Id);
Assert(fix.Entities.Count >= 1, "fix geometries");

var joinF = Phase2VectorToolsService.JoinByField(p2Doc, p2a.Id, p2b.Id, "nr");
Assert(joinF.JoinedCount >= 1, $"join by field n={joinF.JoinedCount}");
Assert(p2Doc.Entities.First(e => e.LayerId == p2a.Id).Attributes.ContainsKey("j_kod"), "join field attr");

var cnt = Phase2VectorToolsService.CountPointsInPolygon(p2Doc, p2a.Id, p2pts.Id);
Assert(cnt.Any(r => r.Name == "SUMA" && (r.NumericValue ?? 0) >= 1), "count points in polygon");

var aspect = SurfaceVolumeService.ComputeAspect(dem);
Assert(aspect.Columns == dem.Columns, "aspect grid size");
Assert(SurfaceVolumeService.AspectSummary(aspect).Count >= 2, "aspect summary");

var rast = RasterConvertService.Rasterize(p2Doc, p2a.Id, cellSizeMeters: 1.0);
Assert(rast.HasValue[rast.Rows / 2, rast.Columns / 2], "rasterize center");
DrawingLayer polyOut = AnalysisResultStore.EnsureResultLayer(p2Doc, "P2_PolyR", GeoprocessingOp.Union);
var polyz = RasterConvertService.Polygonize(rast, polyOut.Id);
Assert(polyz.Entities.Count >= 1, "polygonize");

// punch a hole then fill
var punchedVals = (double[,])dem.Values.Clone();
var punchedHas = (bool[,])dem.HasValue.Clone();
punchedHas[dem.Rows / 2, dem.Columns / 2] = false;
var punched = new HeightGrid
{
    OriginX = dem.OriginX, OriginY = dem.OriginY, CellSize = dem.CellSize,
    Columns = dem.Columns, Rows = dem.Rows, Values = punchedVals, HasValue = punchedHas,
    MinH = dem.MinH, MaxH = dem.MaxH, Source = "punched"
};
var filled = RasterConvertService.FillHoles(punched, iterations: 2);
Assert(filled.HasValue[dem.Rows / 2, dem.Columns / 2], "hole fill");

var repr = Phase2VectorToolsService.ReprojectLayer(p2Doc, p2a.Id, 2180, 2180, mergeOut.Id);
Assert(repr.Entities.Count >= 1, "reproject identity");
Console.WriteLine("PHASE2 P0 GAP TOOLS SMOKE PASSED");

// --- Faza 9 / Krok 9 wrap-up remaining P1 ---
var p9DemVals = new double[12, 12];
var p9DemHas = new bool[12, 12];
for (int r = 0; r < 12; r++)
for (int c = 0; c < 12; c++)
{
    p9DemHas[r, c] = true;
    p9DemVals[r, c] = 10 + 0.15 * c + 0.08 * r + ((r > 4 && r < 9 && c > 4 && c < 9) ? 2.5 : 0);
}
var p9Dem = new HeightGrid
{
    OriginX = 0, OriginY = 0, CellSize = 1,
    Columns = 12, Rows = 12, Values = p9DemVals, HasValue = p9DemHas,
    MinH = 10, MaxH = 15, Source = "p9"
};
var stock = Phase9WrapUpService.StockpileVolume(p9Dem, "min");
Assert(stock.Volume.VolumeAboveM3 > 0, "stockpile above");

var padPoly = new List<MapVertex>
{
    new(3, 3), new(9, 3), new(9, 9), new(3, 9)
};
var pad = Phase9WrapUpService.BuildingPadCutFill(p9Dem, padPoly, padElevation: 11.0);
Assert(pad.AreaM2 > 0, "pad area");

var p9Bim = new BimLiteModel { Name = "p9" };
p9Bim.Solids.Add(new BimLiteSolid
{
    Name = "A", Kind = "box", BottomZ = 0, TopZ = 5,
    Footprint = [new MapVertex(0, 0), new MapVertex(5, 0), new MapVertex(5, 5), new MapVertex(0, 5)]
});
p9Bim.Solids.Add(new BimLiteSolid
{
    Name = "B", Kind = "box", BottomZ = 1, TopZ = 6,
    Footprint = [new MapVertex(3, 3), new MapVertex(8, 3), new MapVertex(8, 8), new MapVertex(3, 8)]
});
var clashS = Phase9WrapUpService.ClashSolids(p9Bim);
Assert(clashS.Hits.Count >= 1, "solid clash");

var cloud = new PointCloudBuffer { Name = "p9cloud" };
cloud.SetOrigin(0, 0, 0);
for (int i = 0; i < 200; i++)
    cloud.AddWorldPoint(4 + (i % 10) * 0.05, 4 + (i / 10) * 0.05, 2);
var clashC = Phase9WrapUpService.ClashCloudVsSolids(cloud, p9Bim, maxSamples: 200, minHits: 5);
Assert(clashC.Hits.Count >= 1, "cloud clash");

var densCloud = Phase9WrapUpService.FilterByLocalDensity(cloud, cellMeters: 1, minNeighbors: 2);
Assert(densCloud.Count > 0 && densCloud.Count <= cloud.Count, "density filter");

var p9Tin = TinSurfaceBuilder.FromPointCloud(cloud, "p9tin", maxSamples: 200);
var lod = Phase9WrapUpService.ApplyMeshLodPreset(p9Tin.Model, "low");
Assert(lod.Model.Triangles.Count <= p9Tin.Model.Triangles.Count, "mesh lod");

DrawingLayer p9Iso = AnalysisResultStore.EnsureResultLayer(p2Doc, "P9_Iso", GeoprocessingOp.Buffer);
var p9Contours = Phase9WrapUpService.ContoursFromDsm(p9Dem, 0.5, p9Iso.Id);
Assert(p9Contours.Polylines.Count >= 1, "contours dsm");
foreach (var pl in p9Contours.Polylines)
{
    pl.LayerId = p9Iso.Id;
    p2Doc.Entities.Add(pl);
}
DrawingLayer p9Lab = AnalysisResultStore.EnsureResultLayer(p2Doc, "P9_Lab", GeoprocessingOp.Buffer);
int labels = Phase9WrapUpService.AddContourLabels(p2Doc, p9Iso.Id, p9Lab.Id, everyNthVertex: 2);
Assert(labels >= 0, "contour labels");

var atlasDoc = DrawingDocument.CreateDefault();
DrawingLayer atlasL = AnalysisResultStore.EnsureResultLayer(atlasDoc, "AtlasParcels", GeoprocessingOp.Buffer);
atlasDoc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Polygon, LayerId = atlasL.Id, Text = "dz1",
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 10), new MapVertex(0, 10)]
});
var atlas = Phase9WrapUpService.BuildMapAtlasFromPolygons(atlasDoc, atlasL.Id, marginMeters: 2);
Assert(atlas.Pages.Count == 1, "atlas page");

var rgb = new byte[16]; // 2x2 RGB
for (int i = 0; i < 16; i++) rgb[i] = (byte)(40 + i * 10);
var bal = Phase9WrapUpService.OrthoColorBalanceRgb(rgb, 2, 2, hasAlpha: true);
Assert(bal.Length == 16, "ortho balance");

string colmapDir = Path.Combine(Path.GetTempPath(), "geoapp-p9-colmap-" + Guid.NewGuid().ToString("N"));
var colMsg = Phase9WrapUpService.ExportColmapCamerasLite(colmapDir,
[
    ("img001.jpg", 1000, 1000, 640, 360, 1280, 720, 1, 0, 0, 0, 0, 0, 1.5)
]);
Assert(File.Exists(Path.Combine(colmapDir, "cameras.txt")), "colmap cameras");
Assert(File.Exists(Path.Combine(colmapDir, "images.txt")), "colmap images");
Console.WriteLine(colMsg);
Console.WriteLine("PHASE9 WRAP-UP REMAINING SMOKE PASSED");

// --- Overnight analizy (0.7.22) ---
var onDoc = DrawingDocument.CreateDefault();
DrawingLayer onSketch = onDoc.Layers.First(l => l.Name == "Szkic");
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = onSketch.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "P",
    Vertices = [new MapVertex(0, 0), new MapVertex(20, 0), new MapVertex(20, 10), new MapVertex(0, 10)]
});
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = onSketch.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "L1",
    Vertices = [new MapVertex(0, 0), new MapVertex(20, 10)]
});
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = onSketch.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "L2",
    Vertices = [new MapVertex(0, 10), new MapVertex(20, 0)]
});
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = onSketch.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "closed",
    Vertices = [new MapVertex(30, 0), new MapVertex(40, 0), new MapVertex(40, 10), new MapVertex(30, 10), new MapVertex(30, 0)]
});

DrawingLayer hexOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Hex", GeoprocessingOp.Union);
var hex = OvernightAnalysisService.CreateHexGrid(0, 0, 20, 10, 5, hexOut.Id);
Assert(hex.Entities.Count >= 4, $"hex cells={hex.Entities.Count}");

DrawingLayer hubOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Hub", GeoprocessingOp.Buffer);
var hub = OvernightAnalysisService.HubLines(onDoc, onSketch.Id, hubOut.Id);
Assert(hub.Entities.Count >= 2, $"hub entities={hub.Entities.Count}");

DrawingLayer blade = AnalysisResultStore.EnsureResultLayer(onDoc, "Blade", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = blade.Id,
    Kind = DrawingEntityKind.Line,
    Text = "cut",
    Vertices = [new MapVertex(10, -1), new MapVertex(10, 11)]
});
DrawingLayer onSplitOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSplit", GeoprocessingOp.Clip);
var splitOn = OvernightAnalysisService.SplitWithLines(onDoc, onSketch.Id, blade.Id, onSplitOut.Id);
Assert(splitOn.Entities.Count >= 2, $"split parts={splitOn.Entities.Count}");

DrawingLayer affOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Aff", GeoprocessingOp.Union);
var aff = OvernightAnalysisService.AffineTransform(onDoc, onSketch.Id, affOut.Id, dx: 1, dy: 2, angleDeg: 90, scale: 1);
Assert(aff.Entities.Count >= 1, "affine");

DrawingLayer convOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Conv", GeoprocessingOp.Union);
var conv = OvernightAnalysisService.ConvexHull(onDoc, onSketch.Id, convOut.Id);
Assert(conv.Entities.Count >= 1, "convex hull");

DrawingLayer circOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Circ", GeoprocessingOp.Buffer);
var circ = OvernightAnalysisService.MinimumEnclosingCircle(onDoc, onSketch.Id, circOut.Id);
Assert(circ.Rows.Count >= 1, "min circle");

DrawingLayer p2lOut = AnalysisResultStore.EnsureResultLayer(onDoc, "P2L", GeoprocessingOp.Buffer);
var p2l = OvernightAnalysisService.PolygonToLines(onDoc, onSketch.Id, p2lOut.Id);
Assert(p2l.Entities.Count >= 1, "polygon to lines");

DrawingLayer l2pOut = AnalysisResultStore.EnsureResultLayer(onDoc, "L2P", GeoprocessingOp.Union);
var l2p = OvernightAnalysisService.LinesToPolygons(onDoc, onSketch.Id, l2pOut.Id);
Assert(l2p.Entities.Count >= 1, "lines to polygons");

DrawingLayer lxOut = AnalysisResultStore.EnsureResultLayer(onDoc, "LX", GeoprocessingOp.Buffer);
var lx = OvernightAnalysisService.LineIntersections(onDoc, onSketch.Id, onSketch.Id, lxOut.Id);
Assert(lx.Entities.Count >= 1, $"line intersections={lx.Entities.Count}");

DrawingLayer bndOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Bnd", GeoprocessingOp.Buffer);
var bnd = OvernightAnalysisService.Boundary(onDoc, onSketch.Id, bndOut.Id);
Assert(bnd.Entities.Count >= 1, "boundary");

DrawingLayer revOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Rev", GeoprocessingOp.Buffer);
var rev = OvernightAnalysisService.ReverseLines(onDoc, onSketch.Id, revOut.Id);
Assert(rev.Entities.Count >= 1, "reverse lines");

var triPts = new[]
{
    new SurveyPoint("A", "0", "0", "10", ""),
    new SurveyPoint("B", "20", "0", "12", ""),
    new SurveyPoint("C", "0", "20", "11", ""),
    new SurveyPoint("D", "20", "20", "13", ""),
    new SurveyPoint("E", "10", "10", "18", "")
};
var triDem = DemHeightService.BuildIdwGrid(triPts, cellSizeMeters: 2);
var tri = OvernightAnalysisService.ComputeTri(triDem);
Assert(tri.Tri.MaxH >= tri.Tri.MinH, "TRI range");
Assert(tri.Tri.MaxH > 0, "TRI has relief");

// Fala C
DrawingLayer denNOut = AnalysisResultStore.EnsureResultLayer(onDoc, "DenN", GeoprocessingOp.Buffer);
var denN = OvernightAnalysisService.DensifyByCount(onDoc, onSketch.Id, 2, denNOut.Id);
Assert(denN.Entities.Count >= 1, "densify by count");
Assert(denN.Entities.Any(e => e.Vertices.Count > 2), "densify added vertices");

DrawingLayer rectOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Rect", GeoprocessingOp.Union);
var rect = OvernightAnalysisService.Rectangularize(onDoc, onSketch.Id, rectOut.Id);
Assert(rect.Entities.Count >= 1, "rectangularize");

DrawingLayer holesSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "HolesSrc", GeoprocessingOp.Union);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = holesSrc.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "with-hole-outer",
    Vertices = [new MapVertex(0, 0), new MapVertex(20, 0), new MapVertex(20, 20), new MapVertex(0, 20)]
});
DrawingLayer holesOut = AnalysisResultStore.EnsureResultLayer(onDoc, "HolesOut", GeoprocessingOp.Union);
var holes = OvernightAnalysisService.DeleteHoles(onDoc, holesSrc.Id, holesOut.Id);
Assert(holes.Entities.Count >= 1, "delete holes");

DrawingLayer keepSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "KeepSrc", GeoprocessingOp.Union);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = keepSrc.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "big",
    Vertices = [new MapVertex(0, 0), new MapVertex(30, 0), new MapVertex(30, 20), new MapVertex(0, 20)]
});
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = keepSrc.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "small",
    Vertices = [new MapVertex(40, 0), new MapVertex(45, 0), new MapVertex(45, 5), new MapVertex(40, 5)]
});
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = keepSrc.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "mid",
    Vertices = [new MapVertex(50, 0), new MapVertex(60, 0), new MapVertex(60, 10), new MapVertex(50, 10)]
});
DrawingLayer keepOut = AnalysisResultStore.EnsureResultLayer(onDoc, "KeepOut", GeoprocessingOp.Union);
var keep = OvernightAnalysisService.KeepNLargest(onDoc, keepSrc.Id, 2, keepOut.Id);
Assert(keep.Entities.Count == 2, $"keep n largest count={keep.Entities.Count}");

DrawingLayer smplOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Smpl", GeoprocessingOp.Buffer);
var smpl = OvernightAnalysisService.SampleRasterBatch(onDoc, onSketch.Id, triDem, smplOut.Id);
Assert(smpl.Entities.Count >= 1, $"sample raster batch={smpl.Entities.Count}");

// Fala D
DrawingLayer orthoOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Ortho", GeoprocessingOp.Union);
var ortho = OvernightAnalysisService.Orthogonalize(onDoc, holesSrc.Id, orthoOut.Id);
Assert(ortho.Entities.Count >= 1, "orthogonalize");

DrawingLayer smthOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Smth", GeoprocessingOp.Buffer);
var smth = OvernightAnalysisService.SmoothChaikin(onDoc, onSketch.Id, 2, smthOut.Id);
Assert(smth.Entities.Count >= 1, "smooth chaikin");
Assert(smth.Entities.Any(e => e.Vertices.Count > 2), "smooth grew vertices");

DrawingLayer onExtOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnExt", GeoprocessingOp.Buffer);
var onExt = OvernightAnalysisService.ExtendLines(onDoc, onSketch.Id, 2.0, onExtOut.Id);
Assert(onExt.Entities.Count >= 1, "extend lines");

DrawingLayer ptsSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "PtsSrc", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity { LayerId = ptsSrc.Id, Kind = DrawingEntityKind.Point, Text = "P1", Vertices = [new MapVertex(0, 0)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = ptsSrc.Id, Kind = DrawingEntityKind.Point, Text = "P2", Vertices = [new MapVertex(10, 5)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = ptsSrc.Id, Kind = DrawingEntityKind.Point, Text = "P3", Vertices = [new MapVertex(5, 12)] });
DrawingLayer onPathOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnPathOut", GeoprocessingOp.Buffer);
var onPath = OvernightAnalysisService.PointsToPath(onDoc, ptsSrc.Id, onPathOut.Id);
Assert(onPath.Entities.Count == 1 && onPath.Entities[0].Vertices.Count == 3, "points to path");

// Fala E
DrawingLayer drapeOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Drape", GeoprocessingOp.Buffer);
var drape = OvernightAnalysisService.DrapeOnDem(onDoc, onSketch.Id, triDem, drapeOut.Id);
Assert(drape.Entities.Count >= 1, "drape on dem");

DrawingLayer shortOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Short", GeoprocessingOp.Buffer);
var shortened = OvernightAnalysisService.ShortenLines(onDoc, onSketch.Id, 1.0, shortOut.Id);
Assert(shortened.Entities.Count >= 1, "shorten lines");

DrawingLayer rotOut = AnalysisResultStore.EnsureResultLayer(onDoc, "RotC", GeoprocessingOp.Union);
var rot = OvernightAnalysisService.RotateAroundCentroid(onDoc, holesSrc.Id, 45, rotOut.Id);
Assert(rot.Entities.Count >= 1, "rotate around centroid");

DrawingLayer adjSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "AdjSrc", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity { LayerId = adjSrc.Id, Kind = DrawingEntityKind.Line, Vertices = [new MapVertex(0, 0), new MapVertex(5, 0)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = adjSrc.Id, Kind = DrawingEntityKind.Line, Vertices = [new MapVertex(5, 0), new MapVertex(10, 2)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = adjSrc.Id, Kind = DrawingEntityKind.Line, Vertices = [new MapVertex(20, 0), new MapVertex(25, 0)] });
DrawingLayer adjOut = AnalysisResultStore.EnsureResultLayer(onDoc, "AdjOut", GeoprocessingOp.Buffer);
var adjMerged = OvernightAnalysisService.MergeAdjacentLines(onDoc, adjSrc.Id, adjOut.Id);
Assert(adjMerged.Entities.Count == 2, $"merge adjacent lines count={adjMerged.Entities.Count}");

// Fala F
DrawingLayer sclOut = AnalysisResultStore.EnsureResultLayer(onDoc, "SclC", GeoprocessingOp.Union);
var scl = OvernightAnalysisService.ScaleAroundCentroid(onDoc, holesSrc.Id, 1.5, sclOut.Id);
Assert(scl.Entities.Count >= 1, "scale around centroid");

DrawingLayer trOut = AnalysisResultStore.EnsureResultLayer(onDoc, "TrAz", GeoprocessingOp.Buffer);
var tr = OvernightAnalysisService.TranslateByBearing(onDoc, onSketch.Id, 5, 45, trOut.Id);
Assert(tr.Entities.Count >= 1, "translate by bearing");

DrawingLayer minAOut = AnalysisResultStore.EnsureResultLayer(onDoc, "MinA", GeoprocessingOp.Union);
var minA = OvernightAnalysisService.FilterByMinArea(onDoc, keepSrc.Id, 50, minAOut.Id);
Assert(minA.Entities.Count >= 1, "filter by min area");

DrawingLayer angOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Ang", GeoprocessingOp.Buffer);
var ang = OvernightAnalysisService.SegmentAngles(onDoc, onSketch.Id, angOut.Id);
Assert(ang.Entities.Count >= 1, "segment angles");

// Fala G
DrawingLayer mirHOut = AnalysisResultStore.EnsureResultLayer(onDoc, "MirH", GeoprocessingOp.Union);
var mirH = OvernightAnalysisService.MirrorHorizontal(onDoc, holesSrc.Id, mirHOut.Id);
Assert(mirH.Entities.Count >= 1, "mirror horizontal");

DrawingLayer mirVOut = AnalysisResultStore.EnsureResultLayer(onDoc, "MirV", GeoprocessingOp.Union);
var mirV = OvernightAnalysisService.MirrorVertical(onDoc, holesSrc.Id, mirVOut.Id);
Assert(mirV.Entities.Count >= 1, "mirror vertical");

DrawingLayer colOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Col", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = colOut.Id + "_src",
    Kind = DrawingEntityKind.Polyline,
    Vertices = [new MapVertex(0, 0), new MapVertex(5, 0), new MapVertex(10, 0.01), new MapVertex(15, 0)]
});
// put collinear source on its own layer
DrawingLayer colSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "ColSrc", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = colSrc.Id,
    Kind = DrawingEntityKind.Polyline,
    Vertices = [new MapVertex(0, 0), new MapVertex(5, 0), new MapVertex(10, 0.01), new MapVertex(15, 0)]
});
var col = OvernightAnalysisService.RemoveCollinearVertices(onDoc, colSrc.Id, 5, colOut.Id);
Assert(col.Entities.Count >= 1, "remove collinear");

DrawingLayer ovlSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "OvlSrc", GeoprocessingOp.Union);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = ovlSrc.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "A",
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 10), new MapVertex(0, 10)]
});
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = ovlSrc.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "B",
    Vertices = [new MapVertex(5, 5), new MapVertex(15, 5), new MapVertex(15, 15), new MapVertex(5, 15)]
});
DrawingLayer ovlOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OvlOut", GeoprocessingOp.Buffer);
var ovl = OvernightAnalysisService.OverlapCentroids(onDoc, ovlSrc.Id, ovlOut.Id);
Assert(ovl.Entities.Count >= 1, "overlap centroids");

// Fala H
DrawingLayer clipSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "ClipSrc", GeoprocessingOp.Union);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = clipSrc.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "inside",
    Vertices = [new MapVertex(2, 2), new MapVertex(8, 2), new MapVertex(8, 8), new MapVertex(2, 8)]
});
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = clipSrc.Id,
    Kind = DrawingEntityKind.Point,
    Text = "out",
    Vertices = [new MapVertex(100, 100)]
});
DrawingLayer clipOnOut = AnalysisResultStore.EnsureResultLayer(onDoc, "ClipOn", GeoprocessingOp.Clip);
var clipOn = OvernightAnalysisService.ClipToExtent(onDoc, clipSrc.Id, 0, 0, 10, 10, clipOnOut.Id);
Assert(clipOn.Entities.Count >= 1, $"clip to extent count={clipOn.Entities.Count}");

DrawingLayer gAttrOut = AnalysisResultStore.EnsureResultLayer(onDoc, "GAttr", GeoprocessingOp.Buffer);
var gAttr = OvernightAnalysisService.AddGeometryAttributes(onDoc, onSketch.Id, gAttrOut.Id);
Assert(gAttr.Entities.Count >= 1, "geometry attributes");

DrawingLayer sortAOut = AnalysisResultStore.EnsureResultLayer(onDoc, "SortA", GeoprocessingOp.Union);
var sortA = OvernightAnalysisService.SortByArea(onDoc, keepSrc.Id, sortAOut.Id);
Assert(sortA.Entities.Count >= 2, "sort by area");

DrawingLayer fBufOut = AnalysisResultStore.EnsureResultLayer(onDoc, "FBuf", GeoprocessingOp.Buffer);
var fBuf = OvernightAnalysisService.FixedWidthBuffer(onDoc, onSketch.Id, 1.5, fBufOut.Id);
Assert(fBuf.Entities.Count >= 1, "fixed width buffer");

// Fala I
DrawingLayer midOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Mid", GeoprocessingOp.Buffer);
var mid = OvernightAnalysisService.ExtractMidpoints(onDoc, onSketch.Id, midOut.Id);
Assert(mid.Entities.Count >= 1, "midpoints");

DrawingLayer endOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Ends", GeoprocessingOp.Buffer);
var ends = OvernightAnalysisService.ExtractEndpoints(onDoc, onSketch.Id, endOut.Id);
Assert(ends.Entities.Count >= 2, "endpoints");

DrawingLayer dupOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Dup", GeoprocessingOp.Union);
var dup = OvernightAnalysisService.DuplicateWithOffset(onDoc, holesSrc.Id, 5, 0, dupOut.Id);
Assert(dup.Entities.Count >= 1, "duplicate offset");

DrawingLayer vtxOut = AnalysisResultStore.EnsureResultLayer(onDoc, "VtxN", GeoprocessingOp.Buffer);
var vtx = OvernightAnalysisService.CountVertices(onDoc, onSketch.Id, vtxOut.Id);
Assert(vtx.Entities.Count >= 1, "count vertices");

// Fala J
DrawingLayer randOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Rand", GeoprocessingOp.Buffer);
var rand = OvernightAnalysisService.RandomSubset(onDoc, onSketch.Id, 2, randOut.Id);
Assert(rand.Entities.Count == 2, "random subset");

DrawingLayer ptJoin = AnalysisResultStore.EnsureResultLayer(onDoc, "PtJoin", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity { LayerId = ptJoin.Id, Kind = DrawingEntityKind.Point, Vertices = [new MapVertex(5, 5)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = ptJoin.Id, Kind = DrawingEntityKind.Point, Vertices = [new MapVertex(50, 50)] });
DrawingLayer jCntOut = AnalysisResultStore.EnsureResultLayer(onDoc, "JCnt", GeoprocessingOp.Union);
var jCnt = OvernightAnalysisService.SpatialJoinCount(onDoc, ovlSrc.Id, ptJoin.Id, 0, jCntOut.Id);
Assert(jCnt.Entities.Count >= 1, "spatial join count");

DrawingLayer bearOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Bear", GeoprocessingOp.Buffer);
var bear = OvernightAnalysisService.LineBearingStats(onDoc, onSketch.Id, bearOut.Id);
Assert(bear.Rows.Count >= 4, "bearing stats");

DrawingLayer closeOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Close", GeoprocessingOp.Union);
var close = OvernightAnalysisService.CloseRings(onDoc, holesSrc.Id, closeOut.Id);
Assert(close.Entities.Count >= 1, "close rings");

// Fala K
DrawingLayer centOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Cent", GeoprocessingOp.Buffer);
var cent = OvernightAnalysisService.PolygonsToCentroids(onDoc, holesSrc.Id, centOut.Id);
Assert(cent.Entities.Count >= 1, "polygons to centroids");

DrawingLayer angLSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "AngLSrc", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = angLSrc.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "bent",
    Vertices = [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 8)]
});
DrawingLayer angLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "AngL", GeoprocessingOp.Buffer);
var angL = OvernightAnalysisService.AngleBetweenLines(onDoc, angLSrc.Id, angLOut.Id, 0);
Assert(angL.Entities.Count >= 1, "angle between lines");

DrawingLayer obbOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OBB", GeoprocessingOp.Union);
var obb = OvernightAnalysisService.OrientedBoundingBoxes(onDoc, holesSrc.Id, obbOut.Id, 0.5);
Assert(obb.Entities.Count >= 1, "oriented bbox");

DrawingLayer lbOut = AnalysisResultStore.EnsureResultLayer(onDoc, "LBbx", GeoprocessingOp.Union);
var lb = OvernightAnalysisService.PolylineToBbox(onDoc, onSketch.Id, lbOut.Id);
Assert(lb.Entities.Count >= 1, "polyline to bbox");

// Fala L
DrawingLayer onExplOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnExpl", GeoprocessingOp.Buffer);
var onExpl = OvernightAnalysisService.ExplodeToSegments(onDoc, onSketch.Id, onExplOut.Id);
Assert(onExpl.Entities.Count >= 1, "explode to segments");

DrawingLayer onSnapSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSnapSrc", GeoprocessingOp.Union);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = onSnapSrc.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "a",
    Vertices = [new MapVertex(0, 0), new MapVertex(10.02, 0)]
});
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = onSnapSrc.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "b",
    Vertices = [new MapVertex(10, 0), new MapVertex(10, 5)]
});
DrawingLayer onSnapOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSnap", GeoprocessingOp.Union);
var onSnap = OvernightAnalysisService.SnapVertices(onDoc, onSnapSrc.Id, onSnapOut.Id, 0.05);
Assert(onSnap.Entities.Count >= 2, "snap vertices");

DrawingLayer minLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "MinL", GeoprocessingOp.Buffer);
var minL = OvernightAnalysisService.FilterByMinLength(onDoc, onSketch.Id, minLOut.Id, 1);
Assert(minL.Entities.Count >= 1, "filter by min length");

DrawingLayer ptsAlongOut = AnalysisResultStore.EnsureResultLayer(onDoc, "PtsAlong", GeoprocessingOp.Buffer);
var ptsAlong = OvernightAnalysisService.PointsAlongLines(onDoc, onSketch.Id, ptsAlongOut.Id, 5);
Assert(ptsAlong.Entities.Count >= 2, "points along lines");

// Fala M
DrawingLayer offLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OffL", GeoprocessingOp.Buffer);
var offL = OvernightAnalysisService.OffsetLines(onDoc, onSketch.Id, offLOut.Id, 1.0);
Assert(offL.Entities.Count >= 1, "offset lines");

DrawingLayer dupSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "DupSrc", GeoprocessingOp.Union);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = dupSrc.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "p1",
    Vertices = [new MapVertex(0, 0), new MapVertex(2, 0), new MapVertex(2, 2), new MapVertex(0, 2)]
});
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = dupSrc.Id,
    Kind = DrawingEntityKind.Polygon,
    Text = "p1dup",
    Vertices = [new MapVertex(0.005, 0), new MapVertex(2.005, 0), new MapVertex(2.005, 2), new MapVertex(0.005, 2)]
});
DrawingLayer noDupOut = AnalysisResultStore.EnsureResultLayer(onDoc, "NoDup", GeoprocessingOp.Union);
var noDup = OvernightAnalysisService.DeleteDuplicateGeometries(onDoc, dupSrc.Id, noDupOut.Id, 0.05);
Assert(noDup.Entities.Count == 1, $"delete duplicates count={noDup.Entities.Count}");

DrawingLayer seqOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Seq", GeoprocessingOp.Buffer);
var seq = OvernightAnalysisService.AddSequentialIds(onDoc, holesSrc.Id, seqOut.Id, 10);
Assert(seq.Entities.Count >= 1 && seq.Entities[0].Attributes.ContainsKey("seq_id"), "sequential ids");

DrawingLayer densSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "DensSrc", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity
{
    LayerId = densSrc.Id,
    Kind = DrawingEntityKind.Polyline,
    Text = "dense",
    Vertices =
    [
        new MapVertex(0, 0), new MapVertex(1, 0), new MapVertex(2, 0), new MapVertex(3, 0),
        new MapVertex(4, 0), new MapVertex(5, 0), new MapVertex(6, 0), new MapVertex(7, 0),
        new MapVertex(8, 0), new MapVertex(9, 0), new MapVertex(10, 0)
    ]
});
DrawingLayer simplOut = AnalysisResultStore.EnsureResultLayer(onDoc, "Simpl", GeoprocessingOp.Union);
var simpl = OvernightAnalysisService.SimplifyByVertexBudget(onDoc, densSrc.Id, simplOut.Id, 5);
Assert(simpl.Entities.Count >= 1 && simpl.Entities[0].Vertices.Count <= 5, "simplify vertices");

// Fala N
DrawingLayer onSplLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSplL", GeoprocessingOp.Buffer);
var onSplL = OvernightAnalysisService.SplitLinesByMaxLength(onDoc, onSketch.Id, onSplLOut.Id, 5);
Assert(onSplL.Entities.Count >= 1, "split by max length");

DrawingLayer onMeanOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMean", GeoprocessingOp.Buffer);
var onMean = OvernightAnalysisService.MeanCoordinates(onDoc, holesSrc.Id, onMeanOut.Id);
Assert(onMean.Entities.Count == 1, "mean coordinates");

DrawingLayer onRGridOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnRGrid", GeoprocessingOp.Union);
var onRGrid = OvernightAnalysisService.RectGridFromExtent(onDoc, holesSrc.Id, onRGridOut.Id, 5, 5);
Assert(onRGrid.Entities.Count >= 1, "rect grid");

DrawingLayer onAspOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnAsp", GeoprocessingOp.Buffer);
var onAsp = OvernightAnalysisService.FilterByAspectRatio(onDoc, holesSrc.Id, onAspOut.Id, 0.1, 10);
Assert(onAsp.Entities.Count >= 1, "filter by aspect");

// Fala O
DrawingLayer onSortLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSortL", GeoprocessingOp.Buffer);
var onSortL = OvernightAnalysisService.SortByLength(onDoc, onSketch.Id, onSortLOut.Id, descending: true);
Assert(onSortL.Entities.Count >= 1, "sort by length");

DrawingLayer onNnSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "OnNnSrc", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity { LayerId = onNnSrc.Id, Kind = DrawingEntityKind.Point, Text = "a", Vertices = [new MapVertex(0, 0)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = onNnSrc.Id, Kind = DrawingEntityKind.Point, Text = "b", Vertices = [new MapVertex(10, 0)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = onNnSrc.Id, Kind = DrawingEntityKind.Point, Text = "c", Vertices = [new MapVertex(5, 8)] });
DrawingLayer onNnOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnNN", GeoprocessingOp.Buffer);
var onNn = OvernightAnalysisService.NearestNeighborConnect(onDoc, onNnSrc.Id, onNnOut.Id);
Assert(onNn.Entities.Count >= 2, "nearest neighbor");

DrawingLayer onRndOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnRndP", GeoprocessingOp.Buffer);
var onRnd = OvernightAnalysisService.RandomPointsInPolygons(onDoc, holesSrc.Id, onRndOut.Id, 2, seed: 11);
Assert(onRnd.Entities.Count >= 1, "random points in polygons");

DrawingLayer onCHullOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCHull", GeoprocessingOp.Union);
var onCHull = OvernightAnalysisService.CentroidsConvexHull(onDoc, onNnSrc.Id, onCHullOut.Id);
Assert(onCHull.Entities.Count == 1, "centroids hull");

// Fala P
DrawingLayer onVtxFOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnVtxF", GeoprocessingOp.Buffer);
var onVtxF = OvernightAnalysisService.FilterByVertexCount(onDoc, onSketch.Id, onVtxFOut.Id, 2, 100);
Assert(onVtxF.Entities.Count >= 1, "filter by vertex count");

DrawingLayer onSegLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSegL", GeoprocessingOp.Buffer);
var onSegL = OvernightAnalysisService.SegmentLengthStats(onDoc, onSketch.Id, onSegLOut.Id);
Assert(onSegL.Rows.Count >= 4, "segment length stats");

DrawingLayer onCBufOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCBuf", GeoprocessingOp.Union);
var onCBuf = OvernightAnalysisService.ConcentricBuffers(onDoc, onNnSrc.Id, onCBufOut.Id, 2, 3);
Assert(onCBuf.Entities.Count >= 2, "concentric buffers");

DrawingLayer onCExtOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCExt", GeoprocessingOp.Clip);
var onCExt = OvernightAnalysisService.ExtractByCentroidExtent(onDoc, onNnSrc.Id, onCExtOut.Id, -1, -1, 20, 20);
Assert(onCExt.Entities.Count >= 2, "extract by centroid extent");

// Fala Q
DrawingLayer onEmptySrc = AnalysisResultStore.EnsureResultLayer(onDoc, "OnEmptySrc", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity { LayerId = onEmptySrc.Id, Kind = DrawingEntityKind.Point, Text = "ok", Vertices = [new MapVertex(1, 1)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = onEmptySrc.Id, Kind = DrawingEntityKind.Polyline, Text = "bad", Vertices = [new MapVertex(0, 0)] });
DrawingLayer onNoEmptyOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnNoEmpty", GeoprocessingOp.Buffer);
var onNoEmpty = OvernightAnalysisService.FilterEmptyGeometries(onDoc, onEmptySrc.Id, onNoEmptyOut.Id);
Assert(onNoEmpty.Entities.Count == 1, "filter empty");

DrawingLayer onELenOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnELen", GeoprocessingOp.Buffer);
var onELen = OvernightAnalysisService.EdgeLengthLabels(onDoc, onSketch.Id, onELenOut.Id);
Assert(onELen.Entities.Count >= 1, "edge length labels");

DrawingLayer onAlongOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnAlong", GeoprocessingOp.Union);
var onAlong = OvernightAnalysisService.TranslateVerticesAlong(onDoc, onSketch.Id, onAlongOut.Id, 0.5);
Assert(onAlong.Entities.Count >= 1, "translate vertices along");

DrawingLayer onPairOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnPair", GeoprocessingOp.Buffer);
var onPair = OvernightAnalysisService.PairwiseDistanceMatrix(onDoc, onNnSrc.Id, onPairOut.Id);
Assert(onPair.Entities.Count >= 3, "pairwise distances");

// Fala R
DrawingLayer onStarOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnStar", GeoprocessingOp.Buffer);
var onStar = OvernightAnalysisService.CreateStarSpokes(onDoc, onSketch.Id, onStarOut.Id);
Assert(onStar.Entities.Count >= 1, "star spokes");

DrawingLayer onKindSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "OnKindSrc", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity { LayerId = onKindSrc.Id, Kind = DrawingEntityKind.Point, Text = "pt", Vertices = [new MapVertex(0, 0)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = onKindSrc.Id, Kind = DrawingEntityKind.Polygon, Text = "poly", Vertices = [new MapVertex(0, 0), new MapVertex(2, 0), new MapVertex(2, 2), new MapVertex(0, 2)] });
DrawingLayer onKindOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnKind", GeoprocessingOp.Buffer);
var onKind = OvernightAnalysisService.FilterByEntityKind(onDoc, onKindSrc.Id, onKindOut.Id, "Polygon");
Assert(onKind.Entities.Count == 1, "filter by kind");

DrawingLayer onUVtxOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnUVtx", GeoprocessingOp.Buffer);
var onUVtx = OvernightAnalysisService.ExtractUniqueVertices(onDoc, onSketch.Id, onUVtxOut.Id);
Assert(onUVtx.Entities.Count >= 2, "unique vertices");

DrawingLayer onRevOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnRev", GeoprocessingOp.Union);
var onRev = OvernightAnalysisService.ReverseVertexOrder(onDoc, onSketch.Id, onRevOut.Id);
Assert(onRev.Entities.Count >= 1, "reverse vertices");

// Fala S
DrawingLayer onSMidOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSMid", GeoprocessingOp.Buffer);
var onSMid = OvernightAnalysisService.SegmentMidpoints(onDoc, onSketch.Id, onSMidOut.Id);
Assert(onSMid.Entities.Count >= 1, "segment midpoints");

DrawingLayer onBDiagOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBDiag", GeoprocessingOp.Buffer);
var onBDiag = OvernightAnalysisService.FilterByBboxDiagonal(onDoc, onSketch.Id, onBDiagOut.Id, 0.5);
Assert(onBDiag.Entities.Count >= 1, "filter bbox diagonal");

DrawingLayer onCloseOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnClose", GeoprocessingOp.Union);
var onClose = OvernightAnalysisService.CloseOpenRings(onDoc, onSketch.Id, onCloseOut.Id);
Assert(onClose.Entities.Count >= 1, "close rings");

DrawingLayer onAzOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnAz", GeoprocessingOp.Buffer);
var onAz = OvernightAnalysisService.BearingLabels(onDoc, onSketch.Id, onAzOut.Id);
Assert(onAz.Entities.Count >= 1, "bearing labels");

// Fala T
DrawingLayer onChordOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnChord", GeoprocessingOp.Buffer);
var onChord = OvernightAnalysisService.ChordLines(onDoc, onSketch.Id, onChordOut.Id);
Assert(onChord.Entities.Count >= 1, "chord lines");

DrawingLayer onPeriOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnPeri", GeoprocessingOp.Buffer);
var onPeri = OvernightAnalysisService.FilterByMinPerimeter(onDoc, onSketch.Id, onPeriOut.Id, 0.1);
Assert(onPeri.Entities.Count >= 1, "filter min perimeter");

DrawingLayer onNthOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnNth", GeoprocessingOp.Union);
var onNth = OvernightAnalysisService.KeepEveryNthVertex(onDoc, onSketch.Id, onNthOut.Id, 2);
Assert(onNth.Entities.Count >= 1, "keep every Nth");

DrawingLayer onVIdxOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnVIdx", GeoprocessingOp.Buffer);
var onVIdx = OvernightAnalysisService.VertexIndexLabels(onDoc, onSketch.Id, onVIdxOut.Id);
Assert(onVIdx.Entities.Count >= 2, "vertex index labels");

// Fala U
DrawingLayer onAabbOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnAabb", GeoprocessingOp.Buffer);
var onAabb = OvernightAnalysisService.AxisAlignedBboxes(onDoc, onSketch.Id, onAabbOut.Id);
Assert(onAabb.Entities.Count >= 1, "AABB");

DrawingLayer onMaxPOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMaxP", GeoprocessingOp.Buffer);
var onMaxP = OvernightAnalysisService.FilterByMaxPerimeter(onDoc, onSketch.Id, onMaxPOut.Id, 1e9);
Assert(onMaxP.Entities.Count >= 1, "filter max perimeter");

DrawingLayer onNoDegOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnNoDeg", GeoprocessingOp.Union);
var onNoDeg = OvernightAnalysisService.DropDegenerateVertices(onDoc, onSketch.Id, onNoDegOut.Id, 0.01);
Assert(onNoDeg.Entities.Count >= 1, "drop degenerate");

DrawingLayer onCPathOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCPath", GeoprocessingOp.Buffer);
var onCPath = OvernightAnalysisService.CentroidPath(onDoc, onNnSrc.Id, onCPathOut.Id);
Assert(onCPath.Entities.Count == 1, "centroid path");

// Fala V
DrawingLayer onSqOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSq", GeoprocessingOp.Buffer);
var onSq = OvernightAnalysisService.SquareBuffers(onDoc, onSketch.Id, onSqOut.Id, 2);
Assert(onSq.Entities.Count >= 1, "square buffers");

DrawingLayer onSwapOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSwap", GeoprocessingOp.Union);
var onSwap = OvernightAnalysisService.SwapXY(onDoc, onSketch.Id, onSwapOut.Id);
Assert(onSwap.Entities.Count >= 1, "swap XY");

DrawingLayer onLExtOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnLExt", GeoprocessingOp.Buffer);
var onLExt = OvernightAnalysisService.LayerExtentPolygon(onDoc, onSketch.Id, onLExtOut.Id);
Assert(onLExt.Entities.Count == 1, "layer extent");

DrawingLayer onFeatNOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnFeatN", GeoprocessingOp.Buffer);
var onFeatN = OvernightAnalysisService.FeatureCountLabel(onDoc, onSketch.Id, onFeatNOut.Id);
Assert(onFeatN.Entities.Count == 1, "feature count label");

// Fala W
DrawingLayer onCircOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCirc", GeoprocessingOp.Buffer);
var onCirc = OvernightAnalysisService.CircleBuffers(onDoc, onSketch.Id, onCircOut.Id, 2);
Assert(onCirc.Entities.Count >= 1, "circle buffers");

DrawingLayer onClampOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnClamp", GeoprocessingOp.Union);
var onClamp = OvernightAnalysisService.ClampCoordinates(onDoc, onSketch.Id, onClampOut.Id, -100, -100, 100, 100);
Assert(onClamp.Entities.Count >= 1, "clamp coords");

DrawingLayer onBDiagLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBDiagL", GeoprocessingOp.Buffer);
var onBDiagL = OvernightAnalysisService.BboxDiagonals(onDoc, onSketch.Id, onBDiagLOut.Id);
Assert(onBDiagL.Entities.Count >= 1, "bbox diagonals");

DrawingLayer onExKindOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnExKind", GeoprocessingOp.Buffer);
var onExKind = OvernightAnalysisService.ExcludeByEntityKind(onDoc, onKindSrc.Id, onExKindOut.Id, "Point");
Assert(onExKind.Entities.Count == 1, "exclude by kind");

// Fala X
DrawingLayer onTriOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnTri", GeoprocessingOp.Buffer);
var onTri = OvernightAnalysisService.TriangleMarkers(onDoc, onSketch.Id, onTriOut.Id, 1);
Assert(onTri.Entities.Count >= 1, "triangle markers");

DrawingLayer onTxtOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnTxt", GeoprocessingOp.Buffer);
var onTxt = OvernightAnalysisService.FilterByTextContains(onDoc, onKindSrc.Id, onTxtOut.Id, "poly");
Assert(onTxt.Entities.Count == 1, "filter text contains");

DrawingLayer onSc0Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSc0", GeoprocessingOp.Union);
var onSc0 = OvernightAnalysisService.ScaleFromOrigin(onDoc, onSketch.Id, onSc0Out.Id, 1.1);
Assert(onSc0.Entities.Count >= 1, "scale from origin");

DrawingLayer onSegNOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSegN", GeoprocessingOp.Buffer);
var onSegN = OvernightAnalysisService.SegmentCountLabels(onDoc, onSketch.Id, onSegNOut.Id);
Assert(onSegN.Entities.Count >= 1, "segment count labels");

// Fala Y
DrawingLayer onXMarkOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnXMark", GeoprocessingOp.Buffer);
var onXMark = OvernightAnalysisService.CrossMarkers(onDoc, onSketch.Id, onXMarkOut.Id, 1);
Assert(onXMark.Entities.Count >= 2, "cross markers");

DrawingLayer onMaxVtOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMaxVt", GeoprocessingOp.Buffer);
var onMaxVt = OvernightAnalysisService.FilterByMaxVertexCount(onDoc, onSketch.Id, onMaxVtOut.Id, 100);
Assert(onMaxVt.Entities.Count >= 1, "filter max vertices");

DrawingLayer onShearOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnShear", GeoprocessingOp.Union);
var onShear = OvernightAnalysisService.ShearXY(onDoc, onSketch.Id, onShearOut.Id, 0.2);
Assert(onShear.Entities.Count >= 1, "shear XY");

DrawingLayer onAreaLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnAreaL", GeoprocessingOp.Buffer);
var onAreaL = OvernightAnalysisService.AreaLabels(onDoc, onKindSrc.Id, onAreaLOut.Id);
Assert(onAreaL.Entities.Count >= 1, "area labels");

// Fala Z
DrawingLayer onZigOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnZig", GeoprocessingOp.Union);
var onZig = OvernightAnalysisService.ZigZagOffset(onDoc, onSketch.Id, onZigOut.Id, 0.5);
Assert(onZig.Entities.Count >= 1, "zig-zag offset");

DrawingLayer onNon0Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnNon0", GeoprocessingOp.Buffer);
var onNon0 = OvernightAnalysisService.FilterNonZeroLength(onDoc, onSketch.Id, onNon0Out.Id, 0.01);
Assert(onNon0.Entities.Count >= 1, "filter non-zero length");

DrawingLayer onUnitOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnUnit", GeoprocessingOp.Union);
var onUnit = OvernightAnalysisService.NormalizeToUnitBox(onDoc, onSketch.Id, onUnitOut.Id);
Assert(onUnit.Entities.Count >= 1, "normalize unit box");

DrawingLayer onPeriLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnPeriL", GeoprocessingOp.Buffer);
var onPeriL = OvernightAnalysisService.PerimeterLabels(onDoc, onSketch.Id, onPeriLOut.Id);
Assert(onPeriL.Entities.Count >= 1, "perimeter labels");

// Fala AA
DrawingLayer onArrOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnArr", GeoprocessingOp.Buffer);
var onArr = OvernightAnalysisService.ArrowHeads(onDoc, onSketch.Id, onArrOut.Id, 1);
Assert(onArr.Entities.Count >= 2, "arrow heads");

DrawingLayer onCodeSrc = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCodeSrc", GeoprocessingOp.Buffer);
onDoc.Entities.Add(new DrawingEntity { LayerId = onCodeSrc.Id, Kind = DrawingEntityKind.Point, ObjectCode = "AAA", Text = "a", Vertices = [new MapVertex(0, 0)] });
onDoc.Entities.Add(new DrawingEntity { LayerId = onCodeSrc.Id, Kind = DrawingEntityKind.Point, ObjectCode = "BBB", Text = "b", Vertices = [new MapVertex(1, 1)] });
DrawingLayer onCodeOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCode", GeoprocessingOp.Buffer);
var onCode = OvernightAnalysisService.FilterByObjectCode(onDoc, onCodeSrc.Id, onCodeOut.Id, "AA");
Assert(onCode.Entities.Count == 1, "filter object code");

DrawingLayer onFlipYOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnFlipY", GeoprocessingOp.Union);
var onFlipY = OvernightAnalysisService.FlipYAboutZero(onDoc, onSketch.Id, onFlipYOut.Id);
Assert(onFlipY.Entities.Count >= 1, "flip Y");

DrawingLayer onBCircOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBCirc", GeoprocessingOp.Buffer);
var onBCirc = OvernightAnalysisService.BoundingCircles(onDoc, onSketch.Id, onBCircOut.Id);
Assert(onBCirc.Entities.Count >= 1, "bounding circles");

// Fala AB
DrawingLayer onBisOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBis", GeoprocessingOp.Buffer);
var onBis = OvernightAnalysisService.BisectorRays(onDoc, onSketch.Id, onBisOut.Id, 2);
Assert(onBis.Entities.Count >= 1, "bisector rays");

DrawingLayer onMaxAOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMaxA", GeoprocessingOp.Buffer);
var onMaxA = OvernightAnalysisService.FilterByMaxArea(onDoc, onSketch.Id, onMaxAOut.Id, 1e9);
Assert(onMaxA.Entities.Count >= 1, "filter max area");

DrawingLayer onFlipXOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnFlipX", GeoprocessingOp.Union);
var onFlipX = OvernightAnalysisService.FlipXAboutZero(onDoc, onSketch.Id, onFlipXOut.Id);
Assert(onFlipX.Entities.Count >= 1, "flip X");

DrawingLayer onAspLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnAspL", GeoprocessingOp.Buffer);
var onAspL = OvernightAnalysisService.AspectRatioLabels(onDoc, onSketch.Id, onAspLOut.Id);
Assert(onAspL.Entities.Count >= 1, "aspect ratio labels");

// Fala AC
DrawingLayer onAngOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnAng", GeoprocessingOp.Buffer);
var onAng = OvernightAnalysisService.InteriorAngleLabels(onDoc, onSketch.Id, onAngOut.Id);
Assert(onAng.Entities.Count >= 1, "interior angle labels");

DrawingLayer onMinBbOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMinBb", GeoprocessingOp.Buffer);
var onMinBb = OvernightAnalysisService.FilterByMinBboxArea(onDoc, onSketch.Id, onMinBbOut.Id, 1);
Assert(onMinBb.Entities.Count >= 1, "filter min bbox area");

DrawingLayer onR90Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnR90", GeoprocessingOp.Union);
var onR90 = OvernightAnalysisService.Rotate90CwAboutOrigin(onDoc, onSketch.Id, onR90Out.Id);
Assert(onR90.Entities.Count >= 1, "rotate 90 CW");

DrawingLayer onDiagLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnDiagL", GeoprocessingOp.Buffer);
var onDiagL = OvernightAnalysisService.DiagonalLabels(onDoc, onSketch.Id, onDiagLOut.Id);
Assert(onDiagL.Entities.Count >= 1, "diagonal labels");

// Fala AD
DrawingLayer onTickOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnTick", GeoprocessingOp.Buffer);
var onTick = OvernightAnalysisService.SegmentTickMarks(onDoc, onSketch.Id, onTickOut.Id, 0.5);
Assert(onTick.Entities.Count >= 1, "segment ticks");

DrawingLayer onMaxBbOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMaxBb", GeoprocessingOp.Buffer);
var onMaxBb = OvernightAnalysisService.FilterByMaxBboxArea(onDoc, onSketch.Id, onMaxBbOut.Id, 1e9);
Assert(onMaxBb.Entities.Count >= 1, "filter max bbox area");

DrawingLayer onR90CcwOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnR90Ccw", GeoprocessingOp.Union);
var onR90Ccw = OvernightAnalysisService.Rotate90CcwAboutOrigin(onDoc, onSketch.Id, onR90CcwOut.Id);
Assert(onR90Ccw.Entities.Count >= 1, "rotate 90 CCW");

DrawingLayer onWidLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnWidL", GeoprocessingOp.Buffer);
var onWidL = OvernightAnalysisService.ExtentWidthLabels(onDoc, onSketch.Id, onWidLOut.Id);
Assert(onWidL.Entities.Count >= 1, "extent width labels");

// Fala AE
DrawingLayer onVDotOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnVDot", GeoprocessingOp.Buffer);
var onVDot = OvernightAnalysisService.VertexDotMarkers(onDoc, onSketch.Id, onVDotOut.Id, 0.25);
Assert(onVDot.Entities.Count >= 1, "vertex dots");

DrawingLayer onClosedOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnClosed", GeoprocessingOp.Buffer);
var onClosed = OvernightAnalysisService.FilterClosedRingsOnly(onDoc, onSketch.Id, onClosedOut.Id, 0.01);
Assert(onClosed.Entities.Count >= 1, "filter closed rings");

DrawingLayer onTo0Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnTo0", GeoprocessingOp.Union);
var onTo0 = OvernightAnalysisService.TranslateCentroidToOrigin(onDoc, onSketch.Id, onTo0Out.Id);
Assert(onTo0.Entities.Count >= 1, "translate to origin");

DrawingLayer onHeiLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnHeiL", GeoprocessingOp.Buffer);
var onHeiL = OvernightAnalysisService.ExtentHeightLabels(onDoc, onSketch.Id, onHeiLOut.Id);
Assert(onHeiL.Entities.Count >= 1, "extent height labels");

// Fala AF
DrawingLayer onMidAOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMidA", GeoprocessingOp.Buffer);
var onMidA = OvernightAnalysisService.MidSegmentArrows(onDoc, onSketch.Id, onMidAOut.Id, 1);
Assert(onMidA.Entities.Count >= 3, "mid-segment arrows");

DrawingLayer onOddOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnOdd", GeoprocessingOp.Buffer);
var onOdd = OvernightAnalysisService.FilterByOddVertexCount(onDoc, onSketch.Id, onOddOut.Id);
Assert(onOdd.Entities.Count >= 1, "filter odd vertices");

DrawingLayer onSc0uOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSc0u", GeoprocessingOp.Union);
var onSc0u = OvernightAnalysisService.ScaleUniformAboutOrigin(onDoc, onSketch.Id, onSc0uOut.Id, 1.1);
Assert(onSc0u.Entities.Count >= 1, "scale about origin");

DrawingLayer onCDistOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCDist", GeoprocessingOp.Buffer);
var onCDist = OvernightAnalysisService.CentroidDistanceLabels(onDoc, onSketch.Id, onCDistOut.Id);
Assert(onCDist.Entities.Count >= 1, "centroid distance labels");

// Fala AG
DrawingLayer onFilCOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnFilC", GeoprocessingOp.Buffer);
var onFilC = OvernightAnalysisService.CornerFilletChords(onDoc, onSketch.Id, onFilCOut.Id, 0.5);
Assert(onFilC.Entities.Count >= 1, "fillet chords");

DrawingLayer onEvenOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnEven", GeoprocessingOp.Buffer);
var onEven = OvernightAnalysisService.FilterByEvenVertexCount(onDoc, onSketch.Id, onEvenOut.Id);
Assert(onEven.Entities.Count >= 1, "filter even vertices");

DrawingLayer onYeqXOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnYeqX", GeoprocessingOp.Union);
var onYeqX = OvernightAnalysisService.ReflectAboutYEqualsX(onDoc, onSketch.Id, onYeqXOut.Id);
Assert(onYeqX.Entities.Count >= 1, "reflect y=x");

DrawingLayer onBbAOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbA", GeoprocessingOp.Buffer);
var onBbA = OvernightAnalysisService.BoundingBoxAreaLabels(onDoc, onSketch.Id, onBbAOut.Id);
Assert(onBbA.Entities.Count >= 1, "bbox area labels");

// Fala AH
DrawingLayer onDualOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnDual", GeoprocessingOp.Buffer);
var onDual = OvernightAnalysisService.DualSideOffsets(onDoc, onSketch.Id, onDualOut.Id, 1);
Assert(onDual.Entities.Count >= 2, "dual side offsets");

DrawingLayer onOpenOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnOpen", GeoprocessingOp.Buffer);
var onOpen = OvernightAnalysisService.FilterOpenRingsOnly(onDoc, onSketch.Id, onOpenOut.Id, 0.01);
Assert(onOpen.Entities.Count >= 1, "filter open rings");

DrawingLayer onNDiagOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnNDiag", GeoprocessingOp.Union);
var onNDiag = OvernightAnalysisService.NormalizeByDiagonal(onDoc, onSketch.Id, onNDiagOut.Id);
Assert(onNDiag.Entities.Count >= 1, "normalize by diagonal");

DrawingLayer onMeanCOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMeanC", GeoprocessingOp.Buffer);
var onMeanC = OvernightAnalysisService.LayerMeanCentroidLabel(onDoc, onSketch.Id, onMeanCOut.Id);
Assert(onMeanC.Entities.Count == 1, "layer mean centroid");

// Fala AI
DrawingLayer onHashOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnHash", GeoprocessingOp.Buffer);
var onHash = OvernightAnalysisService.HashMarksAlong(onDoc, onSketch.Id, onHashOut.Id, 5, 0.4);
Assert(onHash.Entities.Count >= 1, "hash marks");

DrawingLayer onMinSOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMinS", GeoprocessingOp.Buffer);
var onMinS = OvernightAnalysisService.FilterByMinSegmentCount(onDoc, onSketch.Id, onMinSOut.Id, 1);
Assert(onMinS.Entities.Count >= 1, "filter min segments");

DrawingLayer onInv0Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnInv0", GeoprocessingOp.Union);
var onInv0 = OvernightAnalysisService.InvertThroughOrigin(onDoc, onSketch.Id, onInv0Out.Id);
Assert(onInv0.Entities.Count >= 1, "invert through origin");

DrawingLayer onIdxLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnIdxL", GeoprocessingOp.Buffer);
var onIdxL = OvernightAnalysisService.FeatureIndexLabels(onDoc, onSketch.Id, onIdxLOut.Id);
Assert(onIdxL.Entities.Count >= 1, "feature index labels");

// Fala AJ
DrawingLayer onSESqOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSESq", GeoprocessingOp.Buffer);
var onSESq = OvernightAnalysisService.StartEndSquareMarkers(onDoc, onSketch.Id, onSESqOut.Id, 0.3);
Assert(onSESq.Entities.Count >= 2, "start/end squares");

DrawingLayer onExactOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnExact", GeoprocessingOp.Buffer);
var onExact = OvernightAnalysisService.FilterByExactVertexCount(onDoc, onSketch.Id, onExactOut.Id, 4);
Assert(onExact.Entities.Count >= 1, "filter exact vertices");

DrawingLayer onTrDOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnTrD", GeoprocessingOp.Union);
var onTrD = OvernightAnalysisService.TranslateByFixedDelta(onDoc, onSketch.Id, onTrDOut.Id, 1, 2);
Assert(onTrD.Entities.Count >= 1, "translate delta");

DrawingLayer onBbPOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbP", GeoprocessingOp.Buffer);
var onBbP = OvernightAnalysisService.BoundingBoxPerimeterLabels(onDoc, onSketch.Id, onBbPOut.Id);
Assert(onBbP.Entities.Count >= 1, "bbox perimeter labels");

// Fala AK
DrawingLayer onSpk0Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSpk0", GeoprocessingOp.Buffer);
var onSpk0 = OvernightAnalysisService.SpokesFromFirstVertex(onDoc, onSketch.Id, onSpk0Out.Id);
Assert(onSpk0.Entities.Count >= 1, "spokes from first");

DrawingLayer onMaxSOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMaxS", GeoprocessingOp.Buffer);
var onMaxS = OvernightAnalysisService.FilterByMaxSegmentCount(onDoc, onSketch.Id, onMaxSOut.Id, 100);
Assert(onMaxS.Entities.Count >= 1, "filter max segments");

DrawingLayer onScOwnOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnScOwn", GeoprocessingOp.Union);
var onScOwn = OvernightAnalysisService.ScaleAboutOwnCentroid(onDoc, onSketch.Id, onScOwnOut.Id, 1.1);
Assert(onScOwn.Entities.Count >= 1, "scale about own centroid");

DrawingLayer onBrg0Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBrg0", GeoprocessingOp.Buffer);
var onBrg0 = OvernightAnalysisService.BearingFromOriginLabels(onDoc, onSketch.Id, onBrg0Out.Id);
Assert(onBrg0.Entities.Count >= 1, "bearing from origin");

// Fala AL
DrawingLayer onSpkNOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnSpkN", GeoprocessingOp.Buffer);
var onSpkN = OvernightAnalysisService.SpokesToLastVertex(onDoc, onSketch.Id, onSpkNOut.Id);
Assert(onSpkN.Entities.Count >= 1, "spokes to last");

DrawingLayer onExSOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnExS", GeoprocessingOp.Buffer);
var onExS = OvernightAnalysisService.FilterByExactSegmentCount(onDoc, onSketch.Id, onExSOut.Id, 3);
Assert(onExS.Entities.Count >= 1, "filter exact segments");

DrawingLayer onShOwnOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnShOwn", GeoprocessingOp.Union);
var onShOwn = OvernightAnalysisService.ShearXAboutOwnCentroid(onDoc, onSketch.Id, onShOwnOut.Id, 0.2);
Assert(onShOwn.Entities.Count >= 1, "shear X about own centroid");

DrawingLayer onD0Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnD0", GeoprocessingOp.Buffer);
var onD0 = OvernightAnalysisService.DistanceFromOriginLabels(onDoc, onSketch.Id, onD0Out.Id);
Assert(onD0.Entities.Count >= 1, "distance from origin");

// Fala AM
DrawingLayer onFlcOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnFlc", GeoprocessingOp.Buffer);
var onFlc = OvernightAnalysisService.FirstLastChordLines(onDoc, onSketch.Id, onFlcOut.Id);
Assert(onFlc.Entities.Count >= 1, "first-last chord");

DrawingLayer onMaxWOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMaxW", GeoprocessingOp.Buffer);
var onMaxW = OvernightAnalysisService.FilterByMaxExtentWidth(onDoc, onSketch.Id, onMaxWOut.Id, 100);
Assert(onMaxW.Entities.Count >= 1, "filter max extent width");

DrawingLayer onRotOwnOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnRotOwn", GeoprocessingOp.Union);
var onRotOwn = OvernightAnalysisService.RotateAboutOwnCentroid(onDoc, onSketch.Id, onRotOwnOut.Id, 15);
Assert(onRotOwn.Entities.Count >= 1, "rotate about own centroid");

DrawingLayer onVtxNOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnVtxN", GeoprocessingOp.Buffer);
var onVtxN = OvernightAnalysisService.VertexCountLabels(onDoc, onSketch.Id, onVtxNOut.Id);
Assert(onVtxN.Entities.Count >= 1, "vertex count labels");

// Fala AN
DrawingLayer onBbCrnOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbCrn", GeoprocessingOp.Buffer);
var onBbCrn = OvernightAnalysisService.BoundingBoxCornerMarkers(onDoc, onSketch.Id, onBbCrnOut.Id);
Assert(onBbCrn.Entities.Count >= 4, "bbox corner markers");

DrawingLayer onMaxHOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMaxH", GeoprocessingOp.Buffer);
var onMaxH = OvernightAnalysisService.FilterByMaxExtentHeight(onDoc, onSketch.Id, onMaxHOut.Id, 100);
Assert(onMaxH.Entities.Count >= 1, "filter max extent height");

DrawingLayer onMirVOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMirV", GeoprocessingOp.Union);
var onMirV = OvernightAnalysisService.MirrorAboutOwnCentroidVertical(onDoc, onSketch.Id, onMirVOut.Id);
Assert(onMirV.Entities.Count >= 1, "mirror about own centroid vertical");

DrawingLayer onMeanSOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMeanS", GeoprocessingOp.Buffer);
var onMeanS = OvernightAnalysisService.MeanSegmentLengthLabels(onDoc, onSketch.Id, onMeanSOut.Id);
Assert(onMeanS.Entities.Count >= 1, "mean segment length labels");

// Fala AO
DrawingLayer onCrossOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCross", GeoprocessingOp.Buffer);
var onCross = OvernightAnalysisService.CentroidCrosshairMarkers(onDoc, onSketch.Id, onCrossOut.Id, 1.0);
Assert(onCross.Entities.Count >= 2, "centroid crosshair");

DrawingLayer onMinWOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMinW", GeoprocessingOp.Buffer);
var onMinW = OvernightAnalysisService.FilterByMinExtentWidth(onDoc, onSketch.Id, onMinWOut.Id, 1.0);
Assert(onMinW.Entities.Count >= 1, "filter min extent width");

DrawingLayer onMirHOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMirH", GeoprocessingOp.Union);
var onMirH = OvernightAnalysisService.MirrorAboutOwnCentroidHorizontal(onDoc, onSketch.Id, onMirHOut.Id);
Assert(onMirH.Entities.Count >= 1, "mirror about own centroid horizontal");

DrawingLayer onExtAOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnExtA", GeoprocessingOp.Buffer);
var onExtA = OvernightAnalysisService.ExtentAreaLabels(onDoc, onSketch.Id, onExtAOut.Id);
Assert(onExtA.Entities.Count >= 1, "extent area labels");

// Fala AP
DrawingLayer onBbXOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbX", GeoprocessingOp.Buffer);
var onBbX = OvernightAnalysisService.BoundingBoxDiagonalCross(onDoc, onSketch.Id, onBbXOut.Id);
Assert(onBbX.Entities.Count >= 2, "bbox diagonal cross");

DrawingLayer onMinHOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMinH", GeoprocessingOp.Buffer);
var onMinH = OvernightAnalysisService.FilterByMinExtentHeight(onDoc, onSketch.Id, onMinHOut.Id, 1.0);
Assert(onMinH.Entities.Count >= 1, "filter min extent height");

DrawingLayer onInflOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnInfl", GeoprocessingOp.Union);
var onInfl = OvernightAnalysisService.InflateFromOwnCentroid(onDoc, onSketch.Id, onInflOut.Id, 0.5);
Assert(onInfl.Entities.Count >= 1, "inflate from own centroid");

DrawingLayer onExtPOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnExtP", GeoprocessingOp.Buffer);
var onExtP = OvernightAnalysisService.ExtentPerimeterLabels(onDoc, onSketch.Id, onExtPOut.Id);
Assert(onExtP.Entities.Count >= 1, "extent perimeter labels");

// Fala AQ
DrawingLayer onVtxIOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnVtxI", GeoprocessingOp.Buffer);
var onVtxI = OvernightAnalysisService.VertexIndexMarkers(onDoc, onSketch.Id, onVtxIOut.Id);
Assert(onVtxI.Entities.Count >= 4, "vertex index markers");

DrawingLayer onMaxSLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMaxSL", GeoprocessingOp.Buffer);
var onMaxSL = OvernightAnalysisService.FilterByMaxSegmentLength(onDoc, onSketch.Id, onMaxSLOut.Id, 100);
Assert(onMaxSL.Entities.Count >= 1, "filter max segment length");

DrawingLayer onDeflOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnDefl", GeoprocessingOp.Union);
var onDefl = OvernightAnalysisService.DeflateFromOwnCentroid(onDoc, onSketch.Id, onDeflOut.Id, 0.5);
Assert(onDefl.Entities.Count >= 1, "deflate from own centroid");

DrawingLayer onCxyOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCxy", GeoprocessingOp.Buffer);
var onCxy = OvernightAnalysisService.CentroidCoordinateLabels(onDoc, onSketch.Id, onCxyOut.Id);
Assert(onCxy.Entities.Count >= 1, "centroid coordinate labels");

// Fala AR
DrawingLayer onVtx0Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnVtx0", GeoprocessingOp.Buffer);
var onVtx0 = OvernightAnalysisService.FirstVertexMarkers(onDoc, onSketch.Id, onVtx0Out.Id);
Assert(onVtx0.Entities.Count >= 1, "first vertex markers");

DrawingLayer onMinSLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMinSL", GeoprocessingOp.Buffer);
var onMinSL = OvernightAnalysisService.FilterByMinSegmentLength(onDoc, onSketch.Id, onMinSLOut.Id, 1.0);
Assert(onMinSL.Entities.Count >= 1, "filter min segment length");

DrawingLayer onR180Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnR180", GeoprocessingOp.Union);
var onR180 = OvernightAnalysisService.Rotate180AboutOwnCentroid(onDoc, onSketch.Id, onR180Out.Id);
Assert(onR180.Entities.Count >= 1, "rotate 180 about own centroid");

DrawingLayer onCodeLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCodeL", GeoprocessingOp.Buffer);
var onCodeL = OvernightAnalysisService.ObjectCodeLabels(onDoc, onSketch.Id, onCodeLOut.Id);
Assert(onCodeL.Entities.Count >= 1, "object code labels");

// Fala AS
DrawingLayer onVtxN2Out = AnalysisResultStore.EnsureResultLayer(onDoc, "OnVtxN2", GeoprocessingOp.Buffer);
var onVtxN2 = OvernightAnalysisService.LastVertexMarkers(onDoc, onSketch.Id, onVtxN2Out.Id);
Assert(onVtxN2.Entities.Count >= 1, "last vertex markers");

DrawingLayer onHasTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnHasT", GeoprocessingOp.Buffer);
var onHasT = OvernightAnalysisService.FilterByNonEmptyText(onDoc, onSketch.Id, onHasTOut.Id);
Assert(onHasT.Entities.Count >= 1, "filter non-empty text");

DrawingLayer onScYOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnScY", GeoprocessingOp.Union);
var onScY = OvernightAnalysisService.ScaleYAboutOwnCentroid(onDoc, onSketch.Id, onScYOut.Id, 1.1);
Assert(onScY.Entities.Count >= 1, "scale Y about own centroid");

DrawingLayer onTxtLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnTxtL", GeoprocessingOp.Buffer);
var onTxtL = OvernightAnalysisService.TextLengthLabels(onDoc, onSketch.Id, onTxtLOut.Id);
Assert(onTxtL.Entities.Count >= 1, "text length labels");

// Fala AT
DrawingLayer onBbEdgOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbEdg", GeoprocessingOp.Buffer);
var onBbEdg = OvernightAnalysisService.BoundingBoxEdgeMarkers(onDoc, onSketch.Id, onBbEdgOut.Id);
Assert(onBbEdg.Entities.Count >= 4, "bbox edge markers");

DrawingLayer onMaxTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMaxT", GeoprocessingOp.Buffer);
var onMaxT = OvernightAnalysisService.FilterByMaxTextLength(onDoc, onSketch.Id, onMaxTOut.Id, 100);
Assert(onMaxT.Entities.Count >= 1, "filter max text length");

DrawingLayer onScXOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnScX", GeoprocessingOp.Union);
var onScX = OvernightAnalysisService.ScaleXAboutOwnCentroid(onDoc, onSketch.Id, onScXOut.Id, 1.1);
Assert(onScX.Entities.Count >= 1, "scale X about own centroid");

DrawingLayer onKindLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnKindL", GeoprocessingOp.Buffer);
var onKindL = OvernightAnalysisService.EntityKindLabels(onDoc, onSketch.Id, onKindLOut.Id);
Assert(onKindL.Entities.Count >= 1, "entity kind labels");

// Fala AU
DrawingLayer onBbCtrOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbCtr", GeoprocessingOp.Buffer);
var onBbCtr = OvernightAnalysisService.BoundingBoxCenterMarkers(onDoc, onSketch.Id, onBbCtrOut.Id);
Assert(onBbCtr.Entities.Count >= 1, "bbox center markers");

DrawingLayer onMinTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnMinT", GeoprocessingOp.Buffer);
var onMinT = OvernightAnalysisService.FilterByMinTextLength(onDoc, onSketch.Id, onMinTOut.Id, 1);
Assert(onMinT.Entities.Count >= 1, "filter min text length");

DrawingLayer onR90CwOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnR90Cw", GeoprocessingOp.Union);
var onR90Cw = OvernightAnalysisService.Rotate90CwAboutOwnCentroid(onDoc, onSketch.Id, onR90CwOut.Id);
Assert(onR90Cw.Entities.Count >= 1, "rotate 90 CW about own centroid");

DrawingLayer onBbDiagLOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbDiagL", GeoprocessingOp.Buffer);
var onBbDiagL = OvernightAnalysisService.BoundingBoxDiagonalLengthLabels(onDoc, onSketch.Id, onBbDiagLOut.Id);
Assert(onBbDiagL.Entities.Count >= 1, "bbox diagonal length labels");

// Fala AV
DrawingLayer onBbMidOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbMid", GeoprocessingOp.Buffer);
var onBbMid = OvernightAnalysisService.BoundingBoxMidEdgeMarkers(onDoc, onSketch.Id, onBbMidOut.Id);
Assert(onBbMid.Entities.Count >= 4, "bbox mid-edge markers");

DrawingLayer onExactTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnExactT", GeoprocessingOp.Buffer);
var onExactT = OvernightAnalysisService.FilterByExactTextLength(onDoc, onSketch.Id, onExactTOut.Id, 1);
Assert(onExactT.Entities.Count >= 1, "filter exact text length");

DrawingLayer onR90CcwOwnOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnR90CcwOwn", GeoprocessingOp.Union);
var onR90CcwOwn = OvernightAnalysisService.Rotate90CcwAboutOwnCentroid(onDoc, onSketch.Id, onR90CcwOwnOut.Id);
Assert(onR90CcwOwn.Entities.Count >= 1, "rotate 90 CCW about own centroid");

DrawingLayer onIdShortOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnIdShort", GeoprocessingOp.Buffer);
var onIdShort = OvernightAnalysisService.EntityIdShortLabels(onDoc, onSketch.Id, onIdShortOut.Id);
Assert(onIdShort.Entities.Count >= 1, "entity id short labels");

// Fala AW
DrawingLayer onBbWHOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbWH", GeoprocessingOp.Buffer);
var onBbWH = OvernightAnalysisService.BoundingBoxWidthHeightCross(onDoc, onSketch.Id, onBbWHOut.Id);
Assert(onBbWH.Entities.Count >= 2, "bbox W×H cross");

DrawingLayer onOddTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnOddT", GeoprocessingOp.Buffer);
var onOddT = OvernightAnalysisService.FilterByOddTextLength(onDoc, onSketch.Id, onOddTOut.Id);
Assert(onOddT.Entities.Count >= 1, "filter odd text length");

DrawingLayer onShYOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnShY", GeoprocessingOp.Union);
var onShY = OvernightAnalysisService.ShearYAboutOwnCentroid(onDoc, onSketch.Id, onShYOut.Id, 0.2);
Assert(onShY.Entities.Count >= 1, "shear Y about own centroid");

DrawingLayer onKindTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnKindT", GeoprocessingOp.Buffer);
var onKindT = OvernightAnalysisService.KindAndTextLabels(onDoc, onSketch.Id, onKindTOut.Id);
Assert(onKindT.Entities.Count >= 1, "kind and text labels");

// Fala AX
DrawingLayer onBbMinOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbMin", GeoprocessingOp.Buffer);
var onBbMin = OvernightAnalysisService.BoundingBoxMinCornerMarkers(onDoc, onSketch.Id, onBbMinOut.Id);
Assert(onBbMin.Entities.Count >= 1, "bbox min corner markers");

DrawingLayer onEvenTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnEvenT", GeoprocessingOp.Buffer);
var onEvenT = OvernightAnalysisService.FilterByEvenTextLength(onDoc, onSketch.Id, onEvenTOut.Id);
Assert(onEvenT.Entities.Count >= 1, "filter even text length");

DrawingLayer onTrExtOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnTrExt", GeoprocessingOp.Union);
var onTrExt = OvernightAnalysisService.TranslateByExtentFraction(onDoc, onSketch.Id, onTrExtOut.Id, 0.1);
Assert(onTrExt.Entities.Count >= 1, "translate by extent fraction");

DrawingLayer onCodeKOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCodeK", GeoprocessingOp.Buffer);
var onCodeK = OvernightAnalysisService.ObjectCodeOrKindLabels(onDoc, onSketch.Id, onCodeKOut.Id);
Assert(onCodeK.Entities.Count >= 1, "object code or kind labels");

// Fala AY
DrawingLayer onBbMaxOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbMax", GeoprocessingOp.Buffer);
var onBbMax = OvernightAnalysisService.BoundingBoxMaxCornerMarkers(onDoc, onSketch.Id, onBbMaxOut.Id);
Assert(onBbMax.Entities.Count >= 1, "bbox max corner markers");

DrawingLayer onStartsTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnStartsT", GeoprocessingOp.Buffer);
var onStartsT = OvernightAnalysisService.FilterByTextStartsWith(onDoc, onSketch.Id, onStartsTOut.Id, "L");
Assert(onStartsT.Entities.Count >= 1, "filter text starts with");

DrawingLayer onScXYOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnScXY", GeoprocessingOp.Union);
var onScXY = OvernightAnalysisService.ScaleXYAboutOwnCentroid(onDoc, onSketch.Id, onScXYOut.Id, 1.1, 0.9);
Assert(onScXY.Entities.Count >= 1, "scale XY about own centroid");

DrawingLayer onAttrNOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnAttrN", GeoprocessingOp.Buffer);
var onAttrN = OvernightAnalysisService.AttributeKeyCountLabels(onDoc, onSketch.Id, onAttrNOut.Id);
Assert(onAttrN.Entities.Count >= 1, "attribute key count labels");

// Fala AZ
DrawingLayer onBbDiagMOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbDiagM", GeoprocessingOp.Buffer);
var onBbDiagM = OvernightAnalysisService.BoundingBoxDiagonalMidMarkers(onDoc, onSketch.Id, onBbDiagMOut.Id);
Assert(onBbDiagM.Entities.Count >= 4, "bbox diagonal mid markers");

DrawingLayer onEndsTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnEndsT", GeoprocessingOp.Buffer);
var onEndsT = OvernightAnalysisService.FilterByTextEndsWith(onDoc, onSketch.Id, onEndsTOut.Id, "1");
Assert(onEndsT.Entities.Count >= 1, "filter text ends with");

DrawingLayer onExpMinOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnExpMin", GeoprocessingOp.Union);
var onExpMin = OvernightAnalysisService.ExpandFromMinCorner(onDoc, onSketch.Id, onExpMinOut.Id, 1.2);
Assert(onExpMin.Entities.Count >= 1, "expand from min corner");

DrawingLayer onFCharOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnFChar", GeoprocessingOp.Buffer);
var onFChar = OvernightAnalysisService.FirstCharLabels(onDoc, onSketch.Id, onFCharOut.Id);
Assert(onFChar.Entities.Count >= 1, "first char labels");

// Fala BA
DrawingLayer onBbInsOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnBbIns", GeoprocessingOp.Union);
var onBbIns = OvernightAnalysisService.BoundingBoxInsetRing(onDoc, onSketch.Id, onBbInsOut.Id, 1.0);
Assert(onBbIns.Entities.Count >= 1, "bbox inset ring");

DrawingLayer onEqTOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnEqT", GeoprocessingOp.Buffer);
var onEqT = OvernightAnalysisService.FilterByTextEquals(onDoc, onSketch.Id, onEqTOut.Id, "P");
Assert(onEqT.Entities.Count >= 1, "filter text equals");

DrawingLayer onCtrMaxOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnCtrMax", GeoprocessingOp.Union);
var onCtrMax = OvernightAnalysisService.ContractToMaxCorner(onDoc, onSketch.Id, onCtrMaxOut.Id, 0.8);
Assert(onCtrMax.Entities.Count >= 1, "contract to max corner");

DrawingLayer onLCharOut = AnalysisResultStore.EnsureResultLayer(onDoc, "OnLChar", GeoprocessingOp.Buffer);
var onLChar = OvernightAnalysisService.LastCharLabels(onDoc, onSketch.Id, onLCharOut.Id);
Assert(onLChar.Entities.Count >= 1, "last char labels");

Console.WriteLine("OVERNIGHT ANALIZY SMOKE PASSED (Fala A–Z…BA)");

// --- 0.8.10 ANALIZY UI AXAML REGRESSION (FormatException on 1e6) ---
{
    string? axamlPath = null;
    string[] roots =
    [
        Directory.GetCurrentDirectory(),
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")),
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")),
    ];
    foreach (string root in roots)
    {
        string cand = Path.Combine(root, "Views", "AnalizyPrzestrzenneView.axaml");
        if (File.Exists(cand)) { axamlPath = cand; break; }
    }
    Assert(axamlPath is not null, "find AnalizyPrzestrzenneView.axaml");
    var sci = System.Text.RegularExpressions.Regex.Matches(
        File.ReadAllText(axamlPath!),
        @"\b(Minimum|Maximum|Increment)=""[-+]?[0-9]*\.?[0-9]+[eE][-+]?[0-9]+""");
    Assert(sci.Count == 0, "Analizy AXAML: no scientific notation in NumericUpDown (Avalonia crash)");

    string prj = Path.Combine(Path.GetTempPath(), "analizy-axaml-reg-" + Guid.NewGuid().ToString("N") + ".prj");
    try
    {
        GeoAPP.Services.ProjectArchiveStore.Create(prj, "AnalizyAxamlReg");
        var vm = new GeoAPP.ViewModels.AnalizyPrzestrzenneViewModel(prj);
        Assert(vm.LayerOptions.Count > 0, "Analizy VM ReloadFromProject LayerOptions");
        vm.ReloadFromProject();
    }
    finally
    {
        try { if (File.Exists(prj)) File.Delete(prj); } catch { }
    }
    Console.WriteLine("ANALIZY UI AXAML REGRESSION PASSED");
}

// --- display + remaining processing ---
{
    var slopeDem = new HeightGrid
    {
        OriginX = 0, OriginY = 0, CellSize = 1, Columns = 5, Rows = 5,
        Values = new double[5, 5], HasValue = new bool[5, 5],
        MinH = 0, MaxH = 4, Source = "smoke"
    };
    for (int r = 0; r < 5; r++)
    for (int c = 0; c < 5; c++)
    {
        slopeDem.Values[r, c] = r + c;
        slopeDem.HasValue[r, c] = true;
    }

    HeightGrid slope = MapProcessingGapService.ComputeSlopeRaster(slopeDem);
    Assert(slope.HasValue[2, 2] && slope.Values[2, 2] > 1, "slope raster");

    slopeDem.Values[2, 2] = -5;
    HeightGrid sinkFilled = MapProcessingGapService.FillSinks(slopeDem);
    Assert(sinkFilled.Values[2, 2] >= 0, "fill sinks raises pit");

    HeightGrid view = MapProcessingGapService.Viewshed(sinkFilled, 0, 0, 1.7);
    Assert(view.HasValue[0, 0], "viewshed observer cell");

    var hist = HistogramService.FromDem(sinkFilled, 6);
    Assert(hist.Count >= 1 && hist.Sum(b => b.Count) > 0, "DEM histogram");

    var layer = new DrawingLayer { Name = "A", RendererMode = LayerRendererMode.Categorized, RendererField = "kod" };
    var ent = new DrawingEntity { Kind = DrawingEntityKind.Polygon, Attributes = { ["kod"] = "BUD" } };
    DrawingStyle st = LayerDisplayService.ResolveStyle(layer, ent);
    Assert(!string.IsNullOrWhiteSpace(st.StrokeColor), "categorized style");

    var pixPoly = MapProcessingGapService.RasterPixelsToPolygons(sinkFilled, "out", 2);
    Assert(pixPoly.Entities.Count >= 1, "pixels to polygons");

    var doc2 = DrawingDocument.CreateDefault();
    string lid = doc2.Layers[0].Id;
    doc2.Entities.Add(new DrawingEntity
    {
        LayerId = lid, Kind = DrawingEntityKind.Point, Vertices = [new MapVertex(0, 0)],
        Attributes = { ["kod"] = "1" }
    });
    doc2.Entities.Add(new DrawingEntity
    {
        LayerId = lid, Kind = DrawingEntityKind.Point, Vertices = [new MapVertex(0.2, 0.1)]
    });
    doc2.Entities.Add(new DrawingEntity
    {
        LayerId = lid, Kind = DrawingEntityKind.Point, Vertices = [new MapVertex(20, 20)]
    });
    var db = MapProcessingGapService.Dbscan(doc2, lid, "db", 1.0, 2);
    Assert(db.Entities.Count == 3, "dbscan keeps points");
    Assert(db.Entities.Any(e => e.Attributes["cluster"] != "noise"), "dbscan cluster");

    Console.WriteLine("DISPLAY AND PROCESSING GAP SMOKE PASSED");
}

