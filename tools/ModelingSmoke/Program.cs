using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;
using GeoAPP.Services.Modeling;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Modelowanie 0.6.0 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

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

// 5) Mesh export
string obj = Path.Combine(dir, "surf.obj");
string ply = Path.Combine(dir, "surf.ply");
MeshExport.WriteObj(obj, loaded);
MeshExport.WritePly(ply, loaded);
if (new FileInfo(obj).Length < 50 || new FileInfo(ply).Length < 50)
    throw new Exception("Mesh export failed");
Log($"OBJ/PLY OK ({new FileInfo(obj).Length}/{new FileInfo(ply).Length} B)");

// 6) From synthetic cloud
var cloud = PointCloudBuffer.CreateSynthetic(40_000, kind: ScannerKind.Tls);
var tinCloud = TinSurfaceBuilder.FromPointCloud(cloud, "TIN cloud", maxSamples: 1500);
Log(tinCloud.Summary);
if (tinCloud.Model.Triangles.Count < 10)
    throw new Exception("Cloud TIN failed");

Log("Modelowanie smoke PASSED");
