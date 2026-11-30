using System.Globalization;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Analysis;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;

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
