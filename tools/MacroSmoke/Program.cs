using GeoAPP.Models;
using GeoAPP.Models.Automation;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;
using GeoAPP.Services.Automation;
using GeoAPP.Services.Drone;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.PointCloud;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Macro + detection smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

if (MacroCatalog.BuiltIn.Count < 20)
    throw new Exception($"Expected ≥20 built-in macros, got {MacroCatalog.BuiltIn.Count}");
Log($"Macros built-in: {MacroCatalog.BuiltIn.Count}");

foreach (var m in MacroCatalog.BuiltIn)
    m.Validate();

// ForModule: module macros first (alpha), then Shared
var forMod = MacroCatalog.ForModule(MacroModule.Modelowanie).ToList();
if (forMod.Count < 10)
    throw new Exception($"ForModule(Modelowanie) too small: {forMod.Count}");
int firstShared = forMod.FindIndex(m => m.Module == MacroModule.Shared);
int lastModule = forMod.FindLastIndex(m => m.Module == MacroModule.Modelowanie);
if (firstShared >= 0 && lastModule > firstShared)
    throw new Exception("ForModule: Shared macros must follow module macros");
var moduleOnly = forMod.Where(m => m.Module == MacroModule.Modelowanie).Select(m => m.Name).ToList();
var sorted = moduleOnly.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
if (!moduleOnly.SequenceEqual(sorted))
    throw new Exception("ForModule(Modelowanie) not alphabetically sorted");
Log($"ForModule(Modelowanie) sorted OK ({moduleOnly.Count}+Shared)");

if (MacroActionIds.Whitelist.Count < 11)
    throw new Exception($"MacroActionIds.Whitelist too small: {MacroActionIds.Whitelist.Count}");
foreach (MacroModule mod in Enum.GetValues<MacroModule>())
{
    if (mod == MacroModule.Shared) continue;
    int n = MacroCatalog.BuiltIn.Count(m => m.Module == mod);
    if (n < 1)
        throw new Exception($"No macros for module {mod}");
}
var sample = MacroCatalog.BuiltIn[0];
if (MacroCatalog.FindById(sample.Id)?.Name != sample.Name
    || MacroCatalog.FindByName(sample.Name)?.Id != sample.Id)
    throw new Exception("MacroCatalog FindById/FindByName roundtrip failed");
Log($"Whitelist={MacroActionIds.Whitelist.Count}; modules OK; FindById/Name OK");

// Whitelist rejects arbitrary actions
try
{
    var bad = new MacroDefinition
    {
        Steps = [new MacroStep { ActionId = "RunArbitraryCode" }]
    };
    bad.Validate();
    throw new Exception("Expected macro whitelist failure");
}
catch (InvalidOperationException)
{
    Log("Macro whitelist OK");
}

string dir = Path.Combine(Path.GetTempPath(), "geoapp_macro_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
string prj = Path.Combine(dir, "smoke.prj");
ProjectArchiveStore.Create(prj, "MacroSmoke");
ProjectArchiveStore.SavePoints(prj,
[
    new SurveyPoint("1", "0", "0", "10", "G"),
    new SurveyPoint("2", "40", "0", "12", "G"),
    new SurveyPoint("3", "40", "30", "11", "G"),
    new SurveyPoint("4", "0", "30", "9", "G"),
]);
var drawing = DrawingDocument.CreateDefault();
drawing.Parcels.Add(new DrawingParcel
{
    Number = "1/1",
    Vertices = [new(0, 0), new(20, 0), new(20, 15), new(0, 15)]
});
ProjectArchiveStore.SaveDrawing(prj, drawing);

// Shared smoke macro (tracks/openings/chessboard)
var smoke = MacroCatalog.FindByName("Shared: Smoke detekcji (tory/otwory/szachownica)")
    ?? throw new Exception("Shared detect smoke macro missing");
var runner = new MacroRunner(new MacroRunner.Context { ProjectPath = prj, WorkDir = dir });
var r0 = await runner.RunAsync(smoke);
foreach (var line in r0.Logs)
    Log($"  [{line.ActionId}] {line.Message}");
if (!r0.Success)
    throw new Exception(r0.Summary);
Log(r0.Summary);

// Chessboard macro
var chess = MacroCatalog.FindByName("Drony: Szachownica → Zhang-lite")
    ?? throw new Exception("Chessboard macro missing");
var r1 = await runner.RunAsync(chess);
if (!r1.Success)
    throw new Exception(r1.Summary);
Log(r1.Summary);
foreach (var line in r1.Logs)
    Log($"  [chess {line.ActionId}] {line.Message}");
var zhangLog = r1.Logs.FirstOrDefault(l => l.Success && l.Message.Contains("views=", StringComparison.Ordinal));
if (zhangLog is null)
    throw new Exception("Zhang-lite demo should report multi-view (views=) in step log.");
// Umeyama residual should be tight on synthetic boards
var rmsIdx = zhangLog.Message.IndexOf("RMS=", StringComparison.Ordinal);
if (rmsIdx >= 0)
{
    var rmsTok = zhangLog.Message[(rmsIdx + 4)..].Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
    if (double.TryParse(rmsTok, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double rms) && rms > 3.0)
        throw new Exception($"Zhang-lite RMS too high on synth: {rms:F2} px (expect ≤3)");
}

// Modelowanie batch detect
var batch = MacroCatalog.FindByName("Modelowanie: BIM batch detect")
    ?? throw new Exception("BIM batch macro missing");
var objectLib = new ObjectLibModel { Name = "macro-smoke" };
var r2 = await new MacroRunner(new MacroRunner.Context
{
    ProjectPath = prj,
    ObjectLib = objectLib,
    WorkDir = dir
}).RunAsync(batch);
if (!r2.Success)
    throw new Exception(r2.Summary);
Log(r2.Summary + $" · detections={objectLib.Detections.Count}");
if (objectLib.Detections.Count == 0)
    throw new Exception("Batch detect produced 0 candidates");

// Tracks + steel macro
var trackMacro = MacroCatalog.FindByName("Modelowanie: Tory + stal + podesty")
    ?? throw new Exception("Track/steel macro missing");
var synth = new PointCloudBuffer();
for (double x = 0; x <= 40; x += 0.15)
{
    synth.AddWorldPoint(x, 5.0, 100.10, intensity: 210f, classification: AsprsClassification.Rail);
    synth.AddWorldPoint(x, 5.0 + ElementAutoDetector.StandardTrackGaugeM, 100.12, intensity: 220f,
        classification: AsprsClassification.Rail);
}
for (double x = 0; x <= 8; x += 0.08)
{
    synth.AddWorldPoint(x, 12.0, 103.0, intensity: 240f, classification: AsprsClassification.Building);
    synth.AddWorldPoint(x, 12.05, 103.05, intensity: 235f, classification: AsprsClassification.Building);
}
for (int ix = 0; ix < 12; ix++)
for (int iy = 0; iy < 8; iy++)
    synth.AddWorldPoint(20 + ix * 0.25, 20 + iy * 0.25, 101.2, intensity: 180f, classification: AsprsClassification.Building);
for (int k = 0; k < 24; k++)
    synth.AddWorldPoint(22.0, 22.0, 100.0 + k * 0.05, intensity: 210f, classification: AsprsClassification.Building);

var steelLib = new ObjectLibModel { Name = "macro-steel" };
var r3 = await new MacroRunner(new MacroRunner.Context
{
    ProjectPath = prj,
    Cloud = synth,
    ObjectLib = steelLib,
    WorkDir = dir
}).RunAsync(trackMacro);
foreach (var line in r3.Logs)
    Log($"  [track {line.ActionId}] {line.Message}");
if (!r3.Success)
    throw new Exception(r3.Summary);

// Direct detector regressions
var tracks = ElementAutoDetector.Detect(ObjectLibCategory.Track, synth, minConfidence: 0.2);
if (tracks.Items.Count == 0)
    throw new Exception("Track detect empty");
using var board = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40, noise: 6);
var det = DroneChessboardCalibration.DetectFromBitmap(board, 9, 6, 0.05);
Log($"Chessboard noisy: {det.Summary} score={det.DetectionScore:F2}");
if (!det.Success)
{
    using var clean = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40);
    det = DroneChessboardCalibration.DetectFromBitmap(clean, 9, 6, 0.05);
}
if (!det.Success)
    throw new Exception("Chessboard v3 failed on synthetic board");
using var boardHard = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40, noise: 12);
var detHard = DroneChessboardCalibration.DetectFromBitmap(boardHard, 9, 6, 0.05);
Log($"Chessboard heavy-noise: {detHard.Summary} score={detHard.DetectionScore:F2}");
if (!detHard.Success || detHard.DetectionScore < 0.75)
    throw new Exception($"Chessboard v3.1 weak under noise=12: {detHard.Summary}");
using var boardRot = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40, noise: 4, rotationDeg: 6);
var detRot = DroneChessboardCalibration.DetectFromBitmap(boardRot, 9, 6, 0.05);
Log($"Chessboard rotated 6°: {detRot.Summary} score={detRot.DetectionScore:F2}");
if (!detRot.Success || detRot.DetectionScore < 0.80)
    throw new Exception($"Chessboard v3.1 weak under 6° rotation: {detRot.Summary}");
using var boardRot12 = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40, noise: 3, rotationDeg: 12);
var detRot12 = DroneChessboardCalibration.DetectFromBitmap(boardRot12, 9, 6, 0.05);
Log($"Chessboard rotated 12°: {detRot12.Summary} score={detRot12.DetectionScore:F2}");
if (!detRot12.Success || detRot12.DetectionScore < 0.75)
    throw new Exception($"Chessboard v3.1 weak under 12° rotation: {detRot12.Summary}");
using var boardRot15 = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40, noise: 2, rotationDeg: 15);
var detRot15 = DroneChessboardCalibration.DetectFromBitmap(boardRot15, 9, 6, 0.05);
Log($"Chessboard rotated 15°: {detRot15.Summary} score={detRot15.DetectionScore:F2}");
if (!detRot15.Success || detRot15.DetectionScore < 0.70)
    throw new Exception($"Chessboard v3.1 weak under 15° rotation: {detRot15.Summary}");
using var boardRot18 = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40, noise: 2, rotationDeg: 18);
var detRot18 = DroneChessboardCalibration.DetectFromBitmap(boardRot18, 9, 6, 0.05);
Log($"Chessboard rotated 18°: {detRot18.Summary} score={detRot18.DetectionScore:F2}");
if (!detRot18.Success || detRot18.DetectionScore < 0.65)
    throw new Exception($"Chessboard v3.1 weak under 18° rotation: {detRot18.Summary}");

var many = ElementAutoDetector.DetectMany(
    [ObjectLibCategory.Wall, ObjectLibCategory.Opening, ObjectLibCategory.Pipe],
    synth, minConfidence: 0.15);
Log(many.Summary);
if (many.Items.Count == 0)
    throw new Exception("DetectMany empty");

// Walls+openings + MEP lite macros (catalog wiring)
var wallsMacro = MacroCatalog.FindByName("Modelowanie: Ściany + otwory")
    ?? throw new Exception("Ściany+otwory macro missing");
var rWalls = await new MacroRunner(new MacroRunner.Context
{
    Cloud = synth, ObjectLib = new ObjectLibModel { Name = "macro-walls" }, WorkDir = dir
}).RunAsync(wallsMacro);
if (!rWalls.Success)
    throw new Exception(rWalls.Summary);
Log(rWalls.Summary);

var mepMacro = MacroCatalog.FindByName("Modelowanie: MEP lite (rury+stal+słupy)")
    ?? throw new Exception("MEP lite macro missing");
var rMep = await new MacroRunner(new MacroRunner.Context
{
    Cloud = synth, ObjectLib = new ObjectLibModel { Name = "macro-mep" }, WorkDir = dir
}).RunAsync(mepMacro);
if (!rMep.Success)
    throw new Exception(rMep.Summary);
Log(rMep.Summary);

// Run every Modelowanie-module macro (idempotent coverage; Shared skipped here).
var already = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    wallsMacro.Name, mepMacro.Name
};
int modelMacros = 0;
foreach (var m in MacroCatalog.ForModule(MacroModule.Modelowanie)
             .Where(x => x.Module == MacroModule.Modelowanie))
{
    if (!already.Add(m.Name)) continue;
    var rr = await new MacroRunner(new MacroRunner.Context
    {
        Cloud = synth, ObjectLib = new ObjectLibModel { Name = "macro-" + m.Id[..8] }, WorkDir = dir
    }).RunAsync(m);
    if (!rr.Success)
        throw new Exception($"{m.Name}: {rr.Summary}");
    Log(rr.Summary);
    modelMacros++;
}
if (modelMacros < 8)
    throw new Exception($"Expected ≥8 remaining Modelowanie macros, got {modelMacros}");
Log($"Modelowanie macros exercised (extra): {modelMacros}");

// Drony + Skanery + Shared catalog wiring (Operaty/Analizy need .prj — skipped in MacroSmoke)
foreach (var mod in new[] { MacroModule.Drony, MacroModule.Skanery, MacroModule.Shared })
{
    int n = 0;
    foreach (var m in MacroCatalog.ForModule(mod).Where(x => x.Module == mod))
    {
        var rr = await new MacroRunner(new MacroRunner.Context
        {
            Cloud = synth, ObjectLib = new ObjectLibModel { Name = "macro-" + m.Id[..8] }, WorkDir = dir
        }).RunAsync(m);
        if (!rr.Success)
            throw new Exception($"{m.Name}: {rr.Summary}");
        Log(rr.Summary);
        n++;
    }
    if (n < 1)
        throw new Exception($"No macros for module {mod}");
    Log($"{mod} macros exercised: {n}");
}

var exportMacro = MacroCatalog.FindByName("Shared: Eksport katalogu makr JSON")
    ?? throw new Exception("Export macro catalog missing");
var r5 = await runner.RunAsync(exportMacro);
if (!r5.Success)
    throw new Exception(r5.Summary);
string catalogPath = Path.Combine(dir, "macros", "macros-catalog.json");
if (!File.Exists(catalogPath))
{
    // workDir may be macros under project
    catalogPath = Directory.GetFiles(dir, "macros-catalog.json", SearchOption.AllDirectories).FirstOrDefault()
                  ?? throw new Exception("macros-catalog.json missing");
}
Log($"Catalog JSON: {catalogPath} ({new FileInfo(catalogPath).Length} B)");
using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(catalogPath)))
{
    var exported = doc.RootElement.EnumerateArray()
        .Select(e => e.GetProperty("Name").GetString() ?? "")
        .Where(n => n.Length > 0)
        .ToHashSet(StringComparer.Ordinal);
    if (exported.Count != MacroCatalog.BuiltIn.Count)
        throw new Exception($"Catalog JSON count {exported.Count} ≠ BuiltIn {MacroCatalog.BuiltIn.Count}");
    var missing = MacroCatalog.BuiltIn.Select(m => m.Name).Where(n => !exported.Contains(n)).ToList();
    if (missing.Count > 0)
        throw new Exception("Catalog JSON missing: " + string.Join(", ", missing.Take(5)));
    Log($"Catalog JSON names: {exported.Count}/{MacroCatalog.BuiltIn.Count}");
}

// Top-view budynki+auta helpers (0.8.35)
var rawOnly = new PointCloudBuffer();
for (int i = 0; i < 80; i++)
    rawOnly.AddWorldPoint(i * 0.1, 0, 100, intensity: 50f, classification: AsprsClassification.Created);
if (PointCloudClassifier.HasSemanticClassification(rawOnly))
    throw new Exception("HasSemanticClassification should be false for Created-only (HDM scan_lio style)");
var urban = new PointCloudBuffer();
for (int i = 0; i < 40; i++)
    urban.AddWorldPoint(i * 0.2, 1, 102, intensity: 200f, classification: AsprsClassification.Building);
for (int i = 0; i < 40; i++)
    urban.AddWorldPoint(i * 0.2, 3, 100.4, intensity: 180f, classification: AsprsClassification.Vehicle);
for (int i = 0; i < 40; i++)
    urban.AddWorldPoint(i * 0.2, 0, 100, intensity: 40f, classification: AsprsClassification.Ground);
if (!PointCloudClassifier.HasSemanticClassification(urban))
    throw new Exception("HasSemanticClassification should be true for Building/Vehicle");
var cam = new PointCloudCamera();
cam.FitTopDown(urban.Bounds);
if (Math.Abs(cam.Yaw) > 1e-9 || cam.Pitch < 1.2)
    throw new Exception($"FitTopDown expected Yaw=0 Pitch≈1.45 (got Yaw={cam.Yaw} Pitch={cam.Pitch})");
Log($"TOP_VIEW_OK semantic + FitTopDown pitch={cam.Pitch:F2}");

Log("Macro smoke PASSED");
