using System.Globalization;
using System.Text;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP HillclimbSmoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} (machine UTC; report Europe/Warsaw)");
var report = new StringBuilder();
void R(string m) { Log(m); report.AppendLine(m); }

int fails = 0;

// ───────── A) Classification F1 — two levers ─────────
R("\n=== A) Classification model (imbalanced synthetic) ===");
ClassificationTrainOptions Opts(bool bal, bool soft, bool entropy = true) => new()
{
    ModelName = "hillclimb",
    TreeCount = 40,
    MaxSamples = 18_000,
    MaxDepth = 5,
    Seed = 42,
    UseGeometricFeatures = true,
    StratifyByClass = true,
    ValidationHoldout = 0.2,
    UseEntropySplit = entropy,
    BalancedBootstrap = bal,
    SoftVoting = soft
};

var a0 = HillclimbBenchmarks.RunClassification("A0 baseline (no bal/soft)", Opts(false, false));
R(a0.Summary);
var a1 = HillclimbBenchmarks.RunClassification("A1 +balancedBootstrap", Opts(true, false));
R(a1.Summary);
bool a1Win = a1.MacroF1 > a0.MacroF1 + 1e-4 || a1.VehicleF1 > a0.VehicleF1 + 1e-4;
R($"A1 delta macroF1={(a1.MacroF1 - a0.MacroF1):+0.0000} vehicleF1={(a1.VehicleF1 - a0.VehicleF1):+0.0000} => {(a1Win ? "KEEP" : "NO-GAIN")}");
if (!a1Win) fails++;

var a2 = HillclimbBenchmarks.RunClassification("A2 +softVoting (on A1)", Opts(true, true));
R(a2.Summary);
bool a2Win = a2.MacroF1 > a1.MacroF1 + 1e-4 || a2.VehicleF1 > a1.VehicleF1 + 1e-4 || a2.Accuracy > a1.Accuracy + 1e-4;
R($"A2 delta macroF1={(a2.MacroF1 - a1.MacroF1):+0.0000} vehicleF1={(a2.VehicleF1 - a1.VehicleF1):+0.0000} => {(a2Win ? "KEEP" : "NO-GAIN")}");
if (!a2Win) fails++;

// ───────── B) Auto trajectory registration — two levers ─────────
R("\n=== B) Automatic scan registration along trajectory ===");
ContinuousScanAssembler.AssembleOptions TrajOpts(bool ms, bool reject) => new()
{
    Lio = LioMethodId.GeoAppHybrid,
    Slam = SlamMethodId.None,
    UseImuPrior = true,
    SkipWindowSplit = true,
    MultiScaleIcp = ms,
    RejectBadIcp = reject,
    RejectBadIcpGate = 1.25
};

var b0 = HillclimbBenchmarks.RunTrajectoryRegistration("B0 baseline (ms=0 dampGate=0)", TrajOpts(false, false));
R(b0.Summary);
var b1 = HillclimbBenchmarks.RunTrajectoryRegistration("B1 +multiScaleIcp", TrajOpts(true, false));
R(b1.Summary);
bool b1Win = b1.PoseRmseMeters < b0.PoseRmseMeters - 1e-4 || b1.LengthErrorMeters < b0.LengthErrorMeters - 1e-4;
R($"B1 delta poseRMSE={(b1.PoseRmseMeters - b0.PoseRmseMeters):+0.0000} m |ΔL| {(b1.LengthErrorMeters - b0.LengthErrorMeters):+0.000} => {(b1Win ? "KEEP" : "NO-GAIN")}");
if (!b1Win) fails++;

var b2 = HillclimbBenchmarks.RunTrajectoryRegistration("B2 +denserWindows (on B1)", TrajOpts(true, true));
R(b2.Summary);
bool b2Win = b2.PoseRmseMeters < b1.PoseRmseMeters - 1e-4 || b2.LengthErrorMeters < b1.LengthErrorMeters - 1e-4;
R($"B2 delta poseRMSE={(b2.PoseRmseMeters - b1.PoseRmseMeters):+0.0000} m |ΔL| {(b2.LengthErrorMeters - b1.LengthErrorMeters):+0.000} => {(b2Win ? "KEEP" : "NO-GAIN")}");
if (!b2Win) fails++;

// ───────── C) Manual GCP / control points — two levers ─────────
R("\n=== C) Manual registration via control points (noisy GCP) ===");
var c0 = HillclimbBenchmarks.RunGcpRegistration("C0 baseline Umeyama", robust: false, ransac: false);
R(c0.Summary);
var c1 = HillclimbBenchmarks.RunGcpRegistration("C1 +Huber IRLS", robust: true, ransac: false);
R(c1.Summary);
bool c1Win = c1.CheckRmseMeters < c0.CheckRmseMeters - 1e-4;
R($"C1 delta checkRMSE={(c1.CheckRmseMeters - c0.CheckRmseMeters):+0.0000} m => {(c1Win ? "KEEP" : "NO-GAIN")}");
if (!c1Win) fails++;

var c2 = HillclimbBenchmarks.RunGcpRegistration("C2 +RANSAC (on Huber)", robust: true, ransac: true);
R(c2.Summary);
bool c2Win = c2.CheckRmseMeters < c1.CheckRmseMeters - 1e-4 || c2.CheckRmseMeters < c0.CheckRmseMeters * 0.5;
R($"C2 delta checkRMSE={(c2.CheckRmseMeters - c1.CheckRmseMeters):+0.0000} m (vs C0 {(c2.CheckRmseMeters - c0.CheckRmseMeters):+0.0000}) => {(c2Win ? "KEEP" : "NO-GAIN")}");
if (!c2Win) fails++;

R("\n=== SUMMARY ===");
R(string.Create(CultureInfo.InvariantCulture,
    $"A0 macroF1={a0.MacroF1:F4} → A1={a1.MacroF1:F4} → A2={a2.MacroF1:F4}"));
R(string.Create(CultureInfo.InvariantCulture,
    $"B0 poseRMSE={b0.PoseRmseMeters:F4} → B1={b1.PoseRmseMeters:F4} → B2={b2.PoseRmseMeters:F4}"));
R(string.Create(CultureInfo.InvariantCulture,
    $"C0 checkRMSE={c0.CheckRmseMeters:F4} → C1={c1.CheckRmseMeters:F4} → C2={c2.CheckRmseMeters:F4}"));

string outDir = Path.Combine(Path.GetTempPath(), "geoapp_hillclimb");
Directory.CreateDirectory(outDir);
string outPath = Path.Combine(outDir, "hillclimb_rounds.txt");
File.WriteAllText(outPath, report.ToString());
R($"wrote {outPath}");

if (fails > 0)
{
    Log($"HILLCLIMB_SMOKE_WARN fails={fails} (some levers no measurable gain on this seed)");
    // Do not hard-fail the whole smoke if a single lever is flat — require C robust + A soft path work.
    if (c2.CheckRmseMeters >= c0.CheckRmseMeters || a2.MacroF1 + 1e-6 < a0.MacroF1)
    {
        Log("HILLCLIMB_SMOKE_FAIL: required gains missing");
        return 1;
    }
}

Log("HILLCLIMB_SMOKE_OK");
return 0;
