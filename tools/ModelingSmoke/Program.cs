using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.PointCloud;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Modelowanie 0.7.89 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

string dir = Path.Combine(Path.GetTempPath(), "geoapp_model_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
string prj = Path.Combine(dir, "smoke.prj");
ProjectArchiveStore.Create(prj, "ModelSmoke");

var points = new SurveyPoint[]
{
    new("1", "0", "0", "10", "G"),
    new("2", "40", "0", "12", "G"),
    new("3", "40", "30", "11", "G"),
    new("4", "0", "30", "9", "G"),
    new("5", "20", "15", "14", "G"),
    new("6", "10", "8", "11.5", "G"),
    new("7", "30", "22", "12.5", "G"),
};
ProjectArchiveStore.SavePoints(prj, points);

// 1) TIN from points + breakline
var breakline = new List<MapVertex> { new(0, 15), new(40, 15) };
var tin = TinSurfaceBuilder.FromSurveyPoints(points, "TIN smoke", new[] { breakline });
Log(tin.Summary);
if (tin.Model.Triangles.Count < 3)
    throw new Exception("TIN too small");

SurfaceModelStore.Save(prj, tin.Model);
var loaded = SurfaceModelStore.Read(prj, tin.Model.Id) ?? throw new Exception("reload fail");
Log($"Archive OK: {loaded.Vertices.Count} vtx");

// 1b) DEM → TIN
var dem = DemHeightService.BuildIdwGrid(points, cellSizeMeters: 2.0);
var tinDem = TinSurfaceBuilder.FromHeightGrid(dem, "TIN DEM", stride: 1);
Log(tinDem.Summary);
if (tinDem.Model.Triangles.Count < 3)
    throw new Exception("DEM TIN failed");

// 2) Decimate
var dec = TinSurfaceBuilder.Decimate(loaded, 0.6, "TIN dec");
Log($"Decimate: {loaded.Triangles.Count} → {dec.Triangles.Count}");

// 3) Section
var axis = new List<MapVertex> { new(0, 15), new(40, 15) };
var section = SurfaceSectionService.SampleAlongAxis(loaded, axis, stepMeters: 2);
Log(section.Summary);
if (section.Samples.Count < 5)
    throw new Exception("Section too short");
File.WriteAllText(Path.Combine(dir, "przekroj.csv"), SurfaceSectionService.ToCsv(section.Samples));
File.WriteAllText(Path.Combine(dir, "przekroj.dxf"), SurfaceSectionService.ToDxfLwPolyline(section.Samples));

// 4) Volume A↔B
var b = TinSurfaceBuilder.Decimate(loaded, 1.0, "B");
foreach (var v in b.Vertices) v.Z += 0.25;
var vol = SurfaceVolumeBetween.Compute(loaded, b, cellSize: 2);
Log(vol.Summary);
if (vol.VolumeAboveM3 <= 0)
    throw new Exception("Expected positive fill volume");

// 5) Mesh export + texture UV
string obj = Path.Combine(dir, "surf.obj");
string ply = Path.Combine(dir, "surf.ply");
MeshExport.WriteObj(obj, loaded);
MeshExport.WritePly(ply, loaded);
if (new FileInfo(obj).Length < 50 || new FileInfo(ply).Length < 50)
    throw new Exception("Mesh export failed");
var tex = MeshTextureLite.ExportTexturedObj(dir, loaded);
Log(tex.Summary);
if (!File.Exists(tex.ObjPath) || !File.Exists(tex.MtlPath))
    throw new Exception("Textured OBJ/MTL missing");

// 6) From synthetic cloud
var cloud = PointCloudBuffer.CreateSynthetic(40_000, kind: ScannerKind.Tls);
var tinCloud = TinSurfaceBuilder.FromPointCloud(cloud, "TIN cloud", maxSamples: 1500);
Log(tinCloud.Summary);
if (tinCloud.Model.Triangles.Count < 10)
    throw new Exception("Cloud TIN failed");

// 7) Extra CAD catalog (krok 10 — 30 tools beyond Phase 5)
if (ExtraCadToolCatalog.Count != 30)
    throw new Exception($"Expected 30 Extra CAD tools, got {ExtraCadToolCatalog.Count}");
var extraCad = new ExtraCadModel { Name = "smoke-extra-cad" };
var drawing = DrawingDocument.CreateDefault();
var extraResults = ExtraCadToolkit.RunCatalogSmoke(extraCad, drawing, loaded, points);
int okExtra = extraResults.Count(r => r.Ok);
Log($"Extra CAD tools: {okExtra}/{extraResults.Count}");
foreach (var fail in extraResults.Where(r => !r.Ok))
    Log($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
if (okExtra < 28)
    throw new Exception($"Too many Extra CAD tool failures: {okExtra}/30");
ExtraCadStore.Save(prj, extraCad);
var extraReload = ExtraCadStore.Read(prj);
if (extraReload.Solids.Count == 0 && extraReload.Dimensions.Count == 0)
    throw new Exception("Extra CAD archive empty");
Log($"Extra CAD archive: dims={extraReload.Dimensions.Count} solids={extraReload.Solids.Count} FP={extraReload.FloorPlans.Count}");

// 7) AI proposals + accept/reject + provenance
var ai = AiModelingProposer.ProposeFromCloud(cloud, tinCloud.Model);
Log(ai.Summary);
if (ai.Set.Items.Count < 3)
    throw new Exception($"AI proposals too few: {ai.Set.Items.Count}");
var first = ai.Set.Items.First(p => p.Kind is AiProposalKind.BuildingFootprint or AiProposalKind.BoxSolid or AiProposalKind.SegmentClass);
AiModelingProposer.Accept(first, "smoke-accept");
var second = ai.Set.Items.First(p => p.Id != first.Id);
AiModelingProposer.Reject(second, "smoke-reject");
if (first.Kind is AiProposalKind.BuildingFootprint or AiProposalKind.BoxSolid && first.Contour.Count >= 3)
{
    var edited = first.Contour.ToList();
    edited[0] = new MapVertex(edited[0].X + 0.1, edited[0].Y);
    AiModelingProposer.EditContour(first, edited);
}
AiModelingProposer.PinToProjectPoints(first, points, tolMeters: 50);
AiProposalStore.Save(prj, ai.Set);
var aiReload = AiProposalStore.Read(prj);
if (aiReload.Items.Count != ai.Set.Items.Count)
    throw new Exception("AI archive round-trip failed");
string provenance = AiModelingProposer.BuildProvenanceReport(ai.Set);
File.WriteAllText(Path.Combine(dir, "ai_provenance.txt"), provenance);
Log($"AI provenance chars={provenance.Length}");

// 8) As-built CAD catalog (30)
if (AsBuiltToolCatalog.Count != 30)
    throw new Exception($"Expected 30 tools, got {AsBuiltToolCatalog.Count}");
var bim = new BimLiteModel { Name = "smoke-bim" };
var drawingAsBuilt = DrawingDocument.CreateDefault();
var toolResults = AsBuiltCadToolkit.RunCatalogSmoke(bim, drawingAsBuilt, loaded, cloud, points, dir);
int okTools = toolResults.Count(r => r.Ok);
Log($"As-built tools: {okTools}/{toolResults.Count}");
foreach (var fail in toolResults.Where(r => !r.Ok))
    Log($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
if (okTools < 28)
    throw new Exception($"Too many as-built tool failures: {okTools}/30");
BimLiteStore.Save(prj, bim);
var bimReload = BimLiteStore.Read(prj);
if (bimReload.Levels.Count == 0)
    throw new Exception("BIM-lite archive empty");
Log($"BIM-lite archive: L={bimReload.Levels.Count} solids={bimReload.Solids.Count}");

// Accept AI → solid
if (AiModelingProposer.ToSolid(first) is { } aiSolid)
{
    bim.Solids.Add(aiSolid);
    BimLiteStore.Save(prj, bim);
}

// 9) CAD/MS overnight catalog (224 = B20 + C–BA ×4)
if (CadMsToolCatalog.Count != 224)
    throw new Exception($"Expected 224 CAD/MS tools, got {CadMsToolCatalog.Count}");
var cadMs = new CadMsModel { Name = "smoke-cad-ms" };
var drawingMs = DrawingDocument.CreateDefault();
var msResults = CadMsToolkit.RunCatalogSmoke(cadMs, drawingMs, loaded, points);
int okMs = msResults.Count(r => r.Ok);
Log($"CAD/MS tools: {okMs}/{msResults.Count}");
foreach (var fail in msResults.Where(r => !r.Ok))
    Log($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
if (okMs < 222)
    throw new Exception($"Too many CAD/MS tool failures: {okMs}/224");
CadMsStore.Save(prj, cadMs);
var msReload = CadMsStore.Read(prj);
if (msReload.Solids.Count == 0 && msReload.Stations.Count == 0)
    throw new Exception("CAD/MS archive empty");
Log($"CAD/MS archive: solids={msReload.Solids.Count} stations={msReload.Stations.Count} XS={msReload.CrossSections.Count} UCS={msReload.SavedUcs.Count} xref={msReload.References.Count} filter={msReload.LevelFilterActive.Count} fences={msReload.NamedFences.Count} levels={msReload.LevelElevations.Count}");

Log("Modelowanie smoke PASSED (pipeline + Extra CAD 30 + AI + as-built 30 + CAD/MS 224)");

// 10) Extrude solid (Revit-lite P0)
var footprint = new List<MapVertex> { new(0, 0), new(10, 0), new(10, 8), new(0, 8) };
var solid = SolidExtrudeService.ExtrudePolygon(footprint, baseZ: 0, heightMeters: 3, name: "Bryła smoke");
Log(solid.Summary);
if (solid.Model.Triangles.Count < 10 || solid.VolumeM3 < 200)
    throw new Exception($"Extrude unexpected V={solid.VolumeM3} tris={solid.Model.Triangles.Count}");
SurfaceModelStore.Save(prj, solid.Model);
Log("Extrude solid OK");

// 11) ObjectLib / BIM / auto-detect / auto-model (76)
if (ObjectLibToolCatalog.Count != 76)
    throw new Exception($"Expected 76 ObjectLib tools, got {ObjectLibToolCatalog.Count}");
var objectLib = new ObjectLibModel { Name = "smoke-object-lib" };
string objLibDir = Path.Combine(dir, "objectlib");
Directory.CreateDirectory(objLibDir);
var objLibResults = ObjectLibToolkit.RunCatalogSmoke(objectLib, drawingMs, loaded, cloud, points, objLibDir);
int okObjLib = objLibResults.Count(r => r.Ok);
Log($"ObjectLib tools: {okObjLib}/{objLibResults.Count}");
foreach (var fail in objLibResults.Where(r => !r.Ok))
    Log($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
if (okObjLib < 74)
    throw new Exception($"Too many ObjectLib tool failures: {okObjLib}/76");
ObjectLibStore.Save(prj, objectLib);
var objLibReload = ObjectLibStore.Read(prj);
if (objLibReload.Templates.Count == 0)
    throw new Exception("ObjectLib archive empty (templates)");
if (objLibReload.Solids.Count == 0 && objLibReload.Detections.Count == 0)
    throw new Exception("ObjectLib archive empty (solids/detections)");
Log($"ObjectLib archive: tpl={objLibReload.Templates.Count} det={objLibReload.Detections.Count} solids={objLibReload.Solids.Count} inst={objLibReload.Instances.Count}");
if (!objLibReload.Templates.Any(t => t.Category == ObjectLibCategory.Track))
    throw new Exception("Expected Track template after seed");
if (!objLibReload.Templates.Any(t => t.Category == ObjectLibCategory.Steel))
    throw new Exception("Expected Steel template after seed");
if (!objLibReload.Templates.Any(t => t.Category == ObjectLibCategory.SteelPlatform))
    throw new Exception("Expected SteelPlatform template after seed");

// 12) Synthetic retrain targets: tracks / steel / stage platforms
var synth = new PointCloudBuffer();
// ground pad
for (int i = 0; i < 400; i++)
{
    double x = (i % 40) * 0.5;
    double y = (i / 40) * 0.5;
    synth.AddWorldPoint(x, y, 100.0, intensity: 40f, classification: AsprsClassification.Ground);
}
// parallel rails @ gauge 1.435 m along X
for (int i = 0; i < 120; i++)
{
    double x = i * 0.35;
    synth.AddWorldPoint(x, 5.0, 100.12, intensity: 220f, classification: AsprsClassification.Rail);
    synth.AddWorldPoint(x, 5.0 + ElementAutoDetector.StandardTrackGaugeM, 100.12, intensity: 220f, classification: AsprsClassification.Rail);
    // slight noise around rail head
    synth.AddWorldPoint(x, 5.0 + 0.02, 100.13, intensity: 200f, classification: AsprsClassification.Rail);
    synth.AddWorldPoint(x, 5.0 + ElementAutoDetector.StandardTrackGaugeM - 0.02, 100.13, intensity: 200f, classification: AsprsClassification.Rail);
}
// steel beam along X at Z=103
for (int i = 0; i < 80; i++)
{
    double x = 2 + i * 0.1;
    synth.AddWorldPoint(x, 12.0, 103.0, intensity: 240f, classification: AsprsClassification.Building);
    synth.AddWorldPoint(x, 12.05, 103.05, intensity: 235f, classification: AsprsClassification.Building);
}
// stage platform deck + 4 legs
for (int ix = 0; ix < 20; ix++)
for (int iy = 0; iy < 12; iy++)
    synth.AddWorldPoint(20 + ix * 0.25, 20 + iy * 0.25, 101.2, intensity: 180f, classification: AsprsClassification.Building);
foreach (var (lx, ly) in new[] { (20.2, 20.2), (24.5, 20.2), (20.2, 22.7), (24.5, 22.7) })
{
    for (int k = 0; k < 25; k++)
        synth.AddWorldPoint(lx, ly, 100.0 + k * 0.05, intensity: 210f, classification: AsprsClassification.Building);
}

var trackDet = ElementAutoDetector.Detect(ObjectLibCategory.Track, synth, minConfidence: 0.2);
Log($"Synthetic Track: {trackDet.Summary}");
if (trackDet.Items.Count < 1)
    throw new Exception("Track detection returned 0 on synthetic rails");
var steelDet = ElementAutoDetector.Detect(ObjectLibCategory.Steel, synth, minConfidence: 0.2);
Log($"Synthetic Steel: {steelDet.Summary}");
if (steelDet.Items.Count < 1)
    throw new Exception("Steel detection returned 0 on synthetic beam");
var platDet = ElementAutoDetector.Detect(ObjectLibCategory.SteelPlatform, synth, minConfidence: 0.2);
Log($"Synthetic Platform: {platDet.Summary}");
if (platDet.Items.Count < 1)
    throw new Exception("SteelPlatform detection returned 0 on synthetic stage");

var steelLib = new ObjectLibModel { Name = "synth-steel" };
foreach (var id in new[]
{
    ObjectLibToolId.DetectTrackRails, ObjectLibToolId.DetectSteelElements, ObjectLibToolId.DetectSteelPlatforms,
    ObjectLibToolId.AutoModelTracks, ObjectLibToolId.AutoModelSteel, ObjectLibToolId.AutoModelSteelPlatforms
})
{
    var tr = ObjectLibToolkit.Run(id, steelLib, drawingMs, loaded, synth, points, objLibDir);
    Log($"  {(int)id} {id}: {(tr.Ok ? "OK" : "FAIL")} — {tr.Message}");
    if (!tr.Ok) throw new Exception($"Tool {id} failed: {tr.Message}");
}
if (!steelLib.Solids.Any(s => s.Category == ObjectLibCategory.Track))
    throw new Exception("AutoModelTracks produced no Track solids");
if (!steelLib.Solids.Any(s => s.Category == ObjectLibCategory.Steel))
    throw new Exception("AutoModelSteel produced no Steel solids");
if (!steelLib.Solids.Any(s => s.Category == ObjectLibCategory.SteelPlatform))
    throw new Exception("AutoModelSteelPlatforms produced no platform solids");
Log($"Synth automodel solids: track/steel/platform OK (Σ{steelLib.Solids.Count})");

Log("Modelowanie smoke PASSED (pipeline + Extra CAD 30 + CAD/MS 224 + Extrude + ObjectLib 76 + synth track/steel/platform)");
