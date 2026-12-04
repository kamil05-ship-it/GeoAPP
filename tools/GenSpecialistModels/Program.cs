using System.Security.Cryptography;
using System.Text.Json;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

string outDir = args.Length > 0
    ? Path.GetFullPath(args[0])
    : Path.GetFullPath(Path.Combine("models", "classification", "specialists"));
Directory.CreateDirectory(outDir);

Console.WriteLine($"GenSpecialistModels → {outDir}");
var progress = new Progress<string>(m => Console.WriteLine("  " + m));
var models = await SpecialistClassification.TrainExportUrbanPackAsync(
    outDir, hillclimb: true, progress: progress);

var holdout = PointCloudClassifier.CreateUrbanLabeledScene(seed: 99);
var catalogEntries = new List<object>();
Console.WriteLine();
Console.WriteLine("=== Holdout F1 (seed=99) ===");
bool allPass = true;
foreach (var def in SpecialistClassification.UrbanSpecialists)
{
    string path = Path.Combine(outDir, def.FileName);
    var model = await ClassificationModel.LoadAsync(path);
    var ev = SpecialistClassification.EvaluateSpecialist(model, holdout, def);
    Console.WriteLine(ev.Summary + (ev.MeetsTarget ? " ✓" : " ✗"));
    if (!ev.MeetsTarget) allPass = false;

    await using var fs = File.OpenRead(path);
    byte[] hash = await SHA256.HashDataAsync(fs);
    string sha = Convert.ToHexString(hash).ToLowerInvariant();
    long size = new FileInfo(path).Length;
    catalogEntries.Add(new
    {
        id = def.ModelId,
        name = $"GeoAPP Specialist {def.DisplayName} v1",
        description =
            $"One-class specialist: {def.DisplayName} (ASPRS {def.ClassCode}) vs rest. " +
            $"Binary RF + score threshold; target F1+≥90% (holdout F1+={ev.PositiveF1:P1}).",
        license = "MIT",
        source = "GeoAPP synthetic MLS urban one-class open weights",
        downloadUrl =
            $"https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/specialists/{def.FileName}",
        sha256 = sha,
        sizeBytes = size,
        format = "geoapp-cls-json",
        version = "1",
        specialistClass = def.ClassCode,
        decisionThreshold = model.DecisionThreshold,
        positiveF1Holdout = Math.Round(ev.PositiveF1, 4),
        tags = new[] { "specialist", "one-class", "urban", def.Slug, "f1", "open-weights" }
    });
}

// Ensemble macro on holdout
var pack = await SpecialistClassification.LoadPackAsync(outDir);
var ensCloud = PointCloudClassifier.CreateUrbanLabeledScene(seed: 99);
var ens = SpecialistClassification.ClassifyAndEvalEnsemble(ensCloud, pack);
Console.WriteLine("Ensemble: " + ens.Eval?.Summary);
Console.WriteLine($"Ensemble macroF1={ens.Eval?.MacroF1:P2}");

var catalog = new
{
    catalogVersion = "1.0",
    updatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
    notes =
        "GeoAPP one-class specialists (binary RF vs rest). Target F1+≥0.90 per class on synthetic urban GT. " +
        "Classes: ground, vehicle, low veg, trees, building, sidewalk, fence.",
    targetPositiveF1 = SpecialistClassification.TargetPositiveF1,
    ensembleMacroF1 = ens.Eval?.MacroF1,
    models = catalogEntries
};
string catalogPath = Path.Combine(outDir, "catalog.json");
await File.WriteAllTextAsync(
    catalogPath,
    JsonSerializer.Serialize(catalog, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine("Wrote " + catalogPath);

if (!allPass)
{
    Console.Error.WriteLine("SPECIALIST_F1_BELOW_TARGET");
    return 2;
}

Console.WriteLine("SPECIALIST_MODELS_OK");
return 0;
