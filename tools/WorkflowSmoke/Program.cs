using GeoAPP.Models;
using GeoAPP.Models.Automation;
using GeoAPP.Models.Drawing;
using GeoAPP.Services;
using GeoAPP.Services.Automation;
using System.Linq;

static void Log(string m) => Console.WriteLine(m);

// args: --workflow=path optional
string? workflowPath = null;
foreach (string arg in args)
{
    if (arg.StartsWith("--workflow=", StringComparison.OrdinalIgnoreCase))
        workflowPath = arg["--workflow=".Length..].Trim('"');
}

Log($"GeoAPP Workflow 0.7.3 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

string dir = Path.Combine(Path.GetTempPath(), "geoapp_wf_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
string prj = Path.Combine(dir, "smoke.prj");
ProjectArchiveStore.Create(prj, "WorkflowSmoke");

var points = new SurveyPoint[]
{
    new("1", "0", "0", "10", "G"),
    new("2", "40", "0", "12", "G"),
    new("3", "40", "30", "11", "G"),
    new("4", "0", "30", "9", "G"),
};
ProjectArchiveStore.SavePoints(prj, points);

var drawing = DrawingDocument.CreateDefault();
drawing.Parcels.Add(new DrawingParcel
{
    Number = "123/4",
    Vertices = [new(0, 0), new(20, 0), new(20, 15), new(0, 15)]
});
ProjectArchiveStore.SaveDrawing(prj, drawing);

WorkflowTemplate template;
if (!string.IsNullOrWhiteSpace(workflowPath) && File.Exists(workflowPath))
{
    template = WorkflowRunner.ImportTemplateJson(workflowPath);
    Log($"Loaded workflow from {workflowPath}");
}
else
{
    template = WorkflowCatalog.FindByName("Raport działek")
        ?? throw new Exception("Built-in workflow missing");
    string jsonPath = Path.Combine(dir, "builtin.json");
    File.WriteAllText(jsonPath, WorkflowRunner.ExportTemplateJson(template));
    Log("Built-in template JSON: " + jsonPath);
}

var runner = new WorkflowRunner(prj);
var result = await runner.RunAsync(template, new Progress<double>(p => Log($"Progress {p:P0}")));
foreach (var line in result.Logs)
    Log($"  [{line.StepId}] {line.Message}");
if (!result.Success)
    throw new Exception(result.Summary);
Log(result.Summary);

// invalid step must fail validate
try
{
    var bad = new WorkflowTemplate
    {
        Steps = [new WorkflowStep { StepId = "RunArbitraryCode" }]
    };
    bad.Validate();
    throw new Exception("Expected validation failure");
}
catch (InvalidOperationException)
{
    Log("Whitelist validation OK");
}

// Faza 2 hooks template
var phase2 = WorkflowCatalog.FindByName("Faza2 Analizy/BIM-lite")
    ?? throw new Exception("Faza2 workflow missing");
drawing.Parcels[0].LayerId = drawing.Layers.First(l =>
    l.GeometryKind == DrawingGeometryKind.Area ||
    l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase)).Id;
ProjectArchiveStore.SaveDrawing(prj, drawing);
var runner2 = new WorkflowRunner(prj);
var result2 = await runner2.RunAsync(phase2, new Progress<double>(_ => { }));
foreach (var line in result2.Logs)
    Log($"  [P2 {line.StepId}] {line.Message}");
if (!result2.Success)
    throw new Exception(result2.Summary);
Log(result2.Summary);

// Drony workflow: optional SKIP + demo align/dense
var droneTpl = WorkflowCatalog.FindByName("Drony: align→dense→QA (opcjonalne GCP)")
    ?? throw new Exception("Drone workflow missing");
if (droneTpl.Steps.Count < 5)
    throw new Exception("Drone workflow too short");
// Force demo align (no photos on disk in smoke project)
foreach (var s in droneTpl.Steps)
{
    if (s.StepId == WorkflowStepIds.DroneAlignPhotos)
        s.Parameters["demo"] = "1";
    if (s.StepId == WorkflowStepIds.DroneDenseProducts)
        s.Parameters["quality"] = "preview";
}
var runner3 = new WorkflowRunner(prj);
var result3 = await runner3.RunAsync(droneTpl, new Progress<double>(p => Log($"DroneWF {p:P0}")));
foreach (var line in result3.Logs)
    Log($"  [DRONE {line.StepId}] {line.Message}");
if (!result3.Success)
    throw new Exception(result3.Summary);
int skips = result3.Logs.Count(l => l.Message.StartsWith("SKIP", StringComparison.OrdinalIgnoreCase));
Log($"Drone workflow skips (optional): {skips}");
if (skips < 1)
    throw new Exception("Expected at least one optional SKIP (no GCP).");
// Harden: optional failure must not abort
var soft = new WorkflowTemplate
{
    Name = "soft-optional",
    Steps =
    [
        new WorkflowStep { StepId = WorkflowStepIds.DroneApplyGcpBundle, Optional = true },
        new WorkflowStep { StepId = WorkflowStepIds.ImportPointsCsv }
    ]
};
var resultSoft = await new WorkflowRunner(prj).RunAsync(soft);
if (!resultSoft.Success)
    throw new Exception("Optional GCP should soft-skip, not fail workflow");
Log(resultSoft.Summary);

// OPTIONAL folder watcher: enqueue + debounce + settle → template (no auto-run)
string watchDir = Path.Combine(dir, "watch_in");
Directory.CreateDirectory(watchDir);
static byte[] StubJpeg(int minLen)
{
    var b = new byte[Math.Max(minLen, 4)];
    b[0] = 0xFF; b[1] = 0xD8; b[2] = 0xFF; b[^1] = 0xD9;
    return b;
}
File.WriteAllBytes(Path.Combine(watchDir, "a.jpg"), StubJpeg(128));
File.WriteAllBytes(Path.Combine(watchDir, "b.jpg"), StubJpeg(128));
File.WriteAllBytes(Path.Combine(watchDir, "tiny.jpg"), StubJpeg(8)); // undersize
using (var watcher = new WorkflowFolderWatcher())
{
    watcher.Debounce = TimeSpan.FromMilliseconds(200);
    watcher.Settle = TimeSpan.FromMilliseconds(50); // stubs already stable
    watcher.MinBytes = 64;
    int n = WorkflowFolderWatcher.EnqueueExisting(watcher, watchDir);
    Log($"Watcher enqueue existing: {n} · undersizeDrops={watcher.UndersizeDrops}");
    if (n < 2) throw new Exception("Watcher enqueue failed");
    if (watcher.UndersizeDrops < 1)
        throw new Exception("Expected undersize drop for tiny.jpg");

    // Debounce: rapid re-enqueue of same path should drop
    string aPath = Path.Combine(watchDir, "a.jpg");
    watcher.TryEnqueuePath(aPath);
    watcher.TryEnqueuePath(aPath);
    Log($"Watcher debounced drops: {watcher.DebouncedDrops}");
    if (watcher.DebouncedDrops < 1)
        throw new Exception("Expected debounce drops on duplicate enqueue");

    var settled = watcher.DequeueSettled(10);
    Log($"Watcher settled: {settled.Count}");
    if (settled.Count < 2) throw new Exception("Settle dequeue too small");
    // Rebuild queue for template path
    watcher.ClearPending();
    WorkflowFolderWatcher.EnqueueExisting(watcher, watchDir);
    var built = watcher.TryBuildDroneTemplate(minFiles: 2)
        ?? throw new Exception("Watcher failed to build drone template");
    Log($"Watcher template: {built.Name} · steps={built.Steps.Count} · {built.Description}");
    if (!built.Steps.Any(s => s.Parameters.ContainsKey("photosDir")))
        throw new Exception("Watcher template missing photosDir");
    if (built.Description.IndexOf("settle", StringComparison.OrdinalIgnoreCase) < 0)
        throw new Exception("Watcher template description missing settle note");

    // WaitSettledAsync should return quickly for already-stable stubs
    watcher.ClearPending();
    WorkflowFolderWatcher.EnqueueExisting(watcher, watchDir);
    string dry = watcher.DryRunScheduleNote(2);
    Log(dry);
    if (dry.IndexOf("minBytes=", StringComparison.OrdinalIgnoreCase) < 0)
        throw new Exception("DryRunScheduleNote missing minBytes");
    if (dry.IndexOf("READY", StringComparison.OrdinalIgnoreCase) < 0 &&
        dry.IndexOf("WAITING", StringComparison.OrdinalIgnoreCase) < 0)
        throw new Exception("DryRunScheduleNote missing status");
    var waited = await watcher.WaitSettledAsync(2, TimeSpan.FromSeconds(2));
    Log($"Watcher WaitSettledAsync: {waited.Count}");
    if (waited.Count < 2)
        throw new Exception("WaitSettledAsync undershot");
}

// Soft SKIP: optional DroneAlign with missing photosDir must not abort workflow
{
    var softAlign = new WorkflowTemplate
    {
        Name = "soft-align-missing-dir",
        Steps =
        [
            new WorkflowStep
            {
                StepId = WorkflowStepIds.DroneAlignPhotos,
                Optional = true,
                Parameters = new Dictionary<string, string>
                {
                    ["photosDir"] = Path.Combine(dir, "no_such_photos"),
                    ["demo"] = "0"
                }
            }
        ]
    };
    var softAlignResult = await new WorkflowRunner(prj).RunAsync(softAlign);
    if (!softAlignResult.Success)
        throw new Exception("Optional align with missing photosDir should soft-SKIP");
    if (!softAlignResult.Logs.Any(l => l.Message.Contains("SKIP", StringComparison.OrdinalIgnoreCase)))
        throw new Exception("Expected SKIP log for missing photosDir");
    Log($"Soft align SKIP: {softAlignResult.Logs[0].Message}");
}
Log("Watcher OPTIONAL smoke OK (debounce+settle+wait+dry-run+minBytes+soft-align)");

Log("Workflow smoke PASSED");