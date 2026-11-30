using GeoAPP.Models;
using GeoAPP.Models.Automation;
using GeoAPP.Models.Drawing;
using GeoAPP.Services;
using GeoAPP.Services.Automation;

static void Log(string m) => Console.WriteLine(m);

// args: --workflow=path optional
string? workflowPath = null;
foreach (string arg in args)
{
    if (arg.StartsWith("--workflow=", StringComparison.OrdinalIgnoreCase))
        workflowPath = arg["--workflow=".Length..].Trim('"');
}

Log($"GeoAPP Workflow 0.7.1 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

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

Log("Workflow smoke PASSED");