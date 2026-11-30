using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

static string Arg(string[] args, string name, string fallback)
{
    for (int i = 0; i < args.Length - 1; i++)
        if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    return fallback;
}

var report = new StringBuilder();
void Log(string s)
{
    Console.WriteLine(s);
    report.AppendLine(s);
}

string classifiedLaz = Arg(args, "--classified",
    @"F:\New folder (2)\CHMURY_2000\SKLASYFIKOWANE_POLITECHNIKA\CAR_POLITECHNIKA_10.12.2025_13.20_1.laz");
string rawLaz = Arg(args, "--raw",
    @"F:\New folder (2)\CHMURY_2000\POLITECHNIKA\POLITECHNIKA_10.12.2025_6.50_1.laz");
string continuous = Arg(args, "--continuous",
    @"F:\New folder (2)\Skany poskladane\8.12.2025\6.50-8.20\continousScanning_0152");
string outDir = Arg(args, "--out",
    Path.Combine(Path.GetTempPath(), "geoapp_fdrive_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")));
Directory.CreateDirectory(outDir);

Log($"GeoAPP F: smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
Log($"out={outDir}");

var sw = Stopwatch.StartNew();

// 1) LAZ classified load + class histogram
Log("\n=== 1) LAZ sklasyfikowany (odczyt) ===");
if (!File.Exists(classifiedLaz)) { Log("MISSING: " + classifiedLaz); return 2; }
var labeled = PointCloudLazIo.LoadSync(classifiedLaz, everyNth: 15, maxPoints: 120_000);
var hist = PointCloudClassifier.CountClasses(labeled);
Log($"pkt={labeled.Count:N0} hasClass={labeled.HasClassification} bboxDiag={labeled.Bounds.Diagonal:F1}m");
foreach (var kv in hist.OrderByDescending(k => k.Value).Take(8))
    Log($"  class {kv.Key} ({AsprsClassification.NameFor(kv.Key)}): {kv.Value:N0}");

// 2) Train model on labeled
Log("\n=== 2) Trening modelu użytkownika ===");
var train = ClassificationModelTrainer.TrainFromLabeledCloud(labeled, "politechnika-car", treeCount: 40, maxSamples: 40_000);
Log(train.Summary);
string modelPath = Path.Combine(outDir, "politechnika-car.geoapp-cls.json");
await train.Model.SaveAsync(modelPath);
Log("model=" + modelPath);

// 3) Auto classify raw (or same CAR as proxy if raw huge) with CSF and with model; compare to labels if same file
Log("\n=== 3) Klasyfikacja automatyczna ===");
string classifySource = File.Exists(rawLaz) ? rawLaz : classifiedLaz;
// for agreement we also run CSF on a copy of labeled subsample
var work = PointCloudLazIo.LoadSync(classifySource, everyNth: 40, maxPoints: 80_000);
// wipe classes for auto test if coming from labeled
if (Path.GetFullPath(classifySource) == Path.GetFullPath(classifiedLaz))
{
    // keep reference
    var reference = (byte[])work.Classification.Clone();
    work.FillClassification(AsprsClassification.Unclassified);
    var csf = PointCloudClassifier.Classify(work, ClassificationMethodId.CsfHeightIntensity);
    Log("CSF: " + csf.Summary);
    // restore for model agreement vs original labels — reload
    var work2 = PointCloudLazIo.LoadSync(classifiedLaz, everyNth: 40, maxPoints: 80_000);
    var original = (byte[])work2.Classification.Clone();
    work2.FillClassification(AsprsClassification.Unclassified);
    var modelRes = PointCloudClassifier.Classify(work2, ClassificationMethodId.TrainedModel, train.Model);
    Log("Model: " + modelRes.Summary);
    int ok = 0;
    for (int i = 0; i < work2.Count; i++)
        if (work2.Classification[i] == original[i]) ok++;
    double agree = ok / (double)work2.Count;
    Log($"Zgodność model vs TerraScan (subsample): {agree:P1}");
    report.AppendLine($"agreement_model_vs_terrascan={agree:F4}");
    _ = reference;
}
else
{
    var csf = PointCloudClassifier.Classify(work, ClassificationMethodId.CsfHeightIntensity);
    Log("CSF on raw: " + csf.Summary);
    var modelRes = PointCloudClassifier.Classify(work, ClassificationMethodId.TrainedModel, train.Model);
    Log("Model on raw: " + modelRes.Summary);
}

string outLaz = Path.Combine(outDir, "classified_smoke.laz");
PointCloudLazIo.SaveLazSync(work, outLaz, compress: true);
Log("exported=" + outLaz);

// 4) Manual paint smoke
Log("\n=== 4) Ręczne malowanie ===");
int painted = PointCloudClassifier.PaintCylinder(work,
    (work.Bounds.MinX + work.Bounds.MaxX) * 0.5,
    (work.Bounds.MinY + work.Bounds.MaxY) * 0.5,
    (work.Bounds.MinZ + work.Bounds.MaxZ) * 0.5,
    5, 8, AsprsClassification.Building);
Log($"Paint cylinder building: {painted:N0} pkt");

// 5) Continuous assemble GeoAPP
Log("\n=== 5) Składanie continuousScanning (GeoAPP) ===");
if (!Directory.Exists(continuous)) { Log("MISSING: " + continuous); return 3; }
var assemble = ContinuousScanAssembler.AssembleSync(continuous, new ContinuousScanAssembler.AssembleOptions
{
    MaxFrames = 24,
    EveryNthPoint = 30,
    MaxPointsPerFrame = 25_000,
    UseImuPrior = true,
    Lio = LioMethodId.GeoAppHybrid,
    Slam = SlamMethodId.PoseGraphBatch
}, new Progress<string>(msg => Log("  " + msg)), default);
Log(assemble.Summary);
string trajPath = Path.Combine(outDir, "trajectory_geoapp.csv");
await PointCloudIo.SaveTrajectoryCsvAsync(assemble.Trajectory, trajPath);
Log($"traj={trajPath} L={assemble.TrajectoryLengthMeters:F2} refL={assemble.ReferenceLengthMeters} stepRmse={assemble.PoseRmseVsReferenceMeters}");

// 6) HDMapping poses assemble (subset)
Log("\n=== 6) Referencja HDMapping poses.reg ===");
var hdm = ContinuousScanAssembler.AssembleSync(continuous, new ContinuousScanAssembler.AssembleOptions
{
    MaxFrames = 24,
    EveryNthPoint = 30,
    MaxPointsPerFrame = 25_000,
    AssembleFromHdMappingPoses = true
}, new Progress<string>(msg => Log("  " + msg)), default);
Log(hdm.Summary);

sw.Stop();
Log($"\nDONE in {sw.Elapsed.TotalSeconds:F1}s");
string reportPath = Path.Combine(outDir, "report.txt");
await File.WriteAllTextAsync(reportPath, report.ToString());
Log("report=" + reportPath);
Console.WriteLine("REPORT_PATH=" + reportPath);
return 0;

