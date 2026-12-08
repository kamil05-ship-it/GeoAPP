using System.Security.Cryptography;
using System.Text.Json;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

string outDir = args.Length > 0 ? args[0] : Path.GetFullPath(Path.Combine("models", "classification"));
Directory.CreateDirectory(outDir);

var specs = new (string Id, string Name, Action<PointCloudBuffer, Random> Fill)[]
{
    ("geoapp-als-hag-v1", "GeoAPP ALS HAG v1", FillAls),
    ("geoapp-mls-urban-v1", "GeoAPP MLS Urban v1", FillMls),
    ("geoapp-mls-urban-v2", "GeoAPP MLS Urban v2 (semantic F1)", FillMlsUrbanV2),
    ("geoapp-tls-scene-v1", "GeoAPP TLS Scene v1", FillTls),
};

var catalogModels = new List<object>();
foreach (var (id, name, fill) in specs)
{
    var cloud = new PointCloudBuffer { Name = id };
    // Stały seed per id (nie GetHashCode — niedeterministyczny między procesami .NET)
    int fillSeed = id switch
    {
        "geoapp-als-hag-v1" => 101,
        "geoapp-mls-urban-v1" => 202,
        "geoapp-mls-urban-v2" => 303,
        _ => 404
    };
    var rng = new Random(fillSeed);
    fill(cloud, rng);
    var train = ClassificationModelTrainer.TrainFromLabeledCloud(
        cloud,
        new ClassificationTrainOptions
        {
            ModelName = name,
            TreeCount = 64,
            MaxSamples = 60_000,
            MaxDepth = id.Contains("urban-v2") ? 8 : 6,
            UseGeometricFeatures = true,
            StratifyByClass = true,
            BalancedBootstrap = id.Contains("urban-v2"),
            SoftVoting = id.Contains("urban-v2"),
            UseEntropySplit = id.Contains("urban-v2"),
            Seed = 7
        });
    string path = Path.Combine(outDir, id + ".geoapp-cls.json");
    await train.Model.SaveAsync(path);
    await using var fs = File.OpenRead(path);
    byte[] hash = await SHA256.HashDataAsync(fs);
    string sha = Convert.ToHexString(hash).ToLowerInvariant();
    long size = new FileInfo(path).Length;
    Console.WriteLine($"{id}: {train.Summary} sha256={sha} size={size}");
    catalogModels.Add(new
    {
        id,
        name,
        description = id switch
        {
            "geoapp-als-hag-v1" => "Open weights: ALS / lotnicze — warstwy HAG + intensywność (grunt, roślinność, budynek). Ensemble drzew na cechach GeoAPP.",
            "geoapp-mls-urban-v1" => "Open weights: MLS miejski v1 — nawierzchnia / grunt / fasady / roślinność. Ensemble + cechy intensywność/HAG.",
            "geoapp-mls-urban-v2" => "Open weights: MLS miejski v2 — grunt, chodnik, pojazd, płot, roślinność, drzewa, budynek (F1 urban). PCA + RF depth≤8.",
            _ => "Open weights: TLS scena (teren + obiekty) — klasy ASPRS z cech HAG/intensywność. Udoskonalenie GeoAPP."
        },
        license = "MIT",
        source = id switch
        {
            "geoapp-als-hag-v1" => "GeoAPP synthetic ALS open weights",
            "geoapp-mls-urban-v1" => "GeoAPP synthetic MLS open weights",
            "geoapp-mls-urban-v2" => "GeoAPP synthetic MLS urban semantic open weights",
            _ => "GeoAPP synthetic TLS open weights"
        },
        downloadUrl = $"https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/{id}.geoapp-cls.json",
        sha256 = sha,
        sizeBytes = size,
        format = "geoapp-cls-json",
        version = id.Contains("urban-v2") ? "2" : "1",
        tags = id.StartsWith("geoapp-als") ? new[] { "als", "hag", "open-weights" }
            : id.Contains("urban-v2") ? new[] { "mls", "urban", "vehicle", "fence", "sidewalk", "tree", "f1", "open-weights" }
            : id.StartsWith("geoapp-mls") ? new[] { "mls", "urban", "open-weights" }
            : new[] { "tls", "scene", "open-weights" }
    });
}

var catalog = new
{
    catalogVersion = "1.1",
    updatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
    notes = "GeoAPP open-weights classification models (ensemble). MIT. Urban v2: ground/cars/veg/trees/buildings/sidewalks/fences.",
    models = catalogModels
};
string catalogPath = Path.Combine(outDir, "catalog.json");
await File.WriteAllTextAsync(catalogPath, JsonSerializer.Serialize(catalog, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine("Wrote " + catalogPath);
return 0;

static void FillAls(PointCloudBuffer cloud, Random rng)
{
    // ground
    for (int i = 0; i < 12000; i++)
    {
        double x = rng.NextDouble() * 80, y = rng.NextDouble() * 80;
        cloud.AddWorldPoint(x, y, rng.NextDouble() * 0.15, intensity: 110 + (float)rng.NextDouble() * 50);
        cloud.EnableClassificationChannel();
        cloud.Classification[cloud.Count - 1] = AsprsClassification.Ground;
    }
    // low/med/high veg
    for (int i = 0; i < 4000; i++) AddLabeled(cloud, rng, 5, 5, 30, 30, 0.2, 1.2, 50, 90, AsprsClassification.LowVegetation);
    for (int i = 0; i < 5000; i++) AddLabeled(cloud, rng, 35, 10, 25, 25, 1.2, 5, 40, 80, AsprsClassification.MediumVegetation);
    for (int i = 0; i < 6000; i++) AddLabeled(cloud, rng, 10, 40, 35, 30, 5, 22, 30, 70, AsprsClassification.HighVegetation);
    // buildings
    for (int i = 0; i < 5000; i++) AddLabeled(cloud, rng, 50, 40, 15, 15, 2, 18, 140, 200, AsprsClassification.Building);
}

static void FillMls(PointCloudBuffer cloud, Random rng)
{
    for (int i = 0; i < 10000; i++)
    {
        double x = rng.NextDouble() * 60, y = rng.NextDouble() * 20;
        float inten = 150 + (float)rng.NextDouble() * 60;
        cloud.AddWorldPoint(x, y, rng.NextDouble() * 0.08, intensity: inten);
        cloud.EnableClassificationChannel();
        cloud.Classification[cloud.Count - 1] = inten > 175 ? AsprsClassification.RoadSurface : AsprsClassification.Ground;
    }
    for (int i = 0; i < 6000; i++) AddLabeled(cloud, rng, 5, 8, 40, 4, 0.5, 12, 130, 200, AsprsClassification.Building);
    for (int i = 0; i < 4000; i++) AddLabeled(cloud, rng, 20, 12, 20, 8, 0.3, 6, 35, 90, AsprsClassification.LowVegetation);
    for (int i = 0; i < 3000; i++) AddLabeled(cloud, rng, 40, 10, 15, 8, 2, 10, 30, 70, AsprsClassification.HighVegetation);
}

static void FillMlsUrbanV2(PointCloudBuffer cloud, Random rng)
{
    // Reuse geometric urban scene (deterministic) then jitter a bit for RF diversity
    var scene = PointCloudClassifier.CreateUrbanLabeledScene(seed: 11);
    for (int i = 0; i < scene.Count; i++)
    {
        cloud.AddWorldPoint(
            scene.OriginX + scene.X[i] + (rng.NextDouble() - 0.5) * 0.02,
            scene.OriginY + scene.Y[i] + (rng.NextDouble() - 0.5) * 0.02,
            scene.OriginZ + scene.Z[i] + (rng.NextDouble() - 0.5) * 0.01,
            intensity: scene.Intensity[i]);
        cloud.EnableClassificationChannel();
        cloud.Classification[cloud.Count - 1] = scene.Classification[i];
    }
    // Extra car / fence samples for rare classes
    for (int i = 0; i < 2000; i++)
        AddLabeled(cloud, rng, 25, 16, 6, 2, 0.4, 1.8, 100, 160, AsprsClassification.Vehicle);
    for (int i = 0; i < 1200; i++)
        AddLabeled(cloud, rng, 10, 26, 40, 0.2, 0.5, 1.8, 80, 120, AsprsClassification.Fence);
    for (int i = 0; i < 2500; i++)
        AddLabeled(cloud, rng, 0, 12, 80, 2, 0.02, 0.2, 120, 160, AsprsClassification.Sidewalk);
}

static void FillTls(PointCloudBuffer cloud, Random rng)
{
    for (int i = 0; i < 8000; i++)
    {
        cloud.AddWorldPoint(rng.NextDouble() * 30, rng.NextDouble() * 30, rng.NextDouble() * 0.12, intensity: 100 + (float)rng.NextDouble() * 40);
        cloud.EnableClassificationChannel();
        cloud.Classification[cloud.Count - 1] = AsprsClassification.Ground;
    }
    for (int i = 0; i < 5000; i++) AddLabeled(cloud, rng, 8, 8, 10, 10, 0.4, 8, 120, 190, AsprsClassification.Building);
    for (int i = 0; i < 4000; i++) AddLabeled(cloud, rng, 18, 5, 8, 8, 0.2, 3, 40, 100, AsprsClassification.LowVegetation);
    for (int i = 0; i < 3000; i++) AddLabeled(cloud, rng, 5, 18, 8, 8, 3, 12, 35, 80, AsprsClassification.HighVegetation);
    for (int i = 0; i < 1500; i++) AddLabeled(cloud, rng, 22, 22, 4, 4, -1.5, -0.4, 20, 60, AsprsClassification.LowPointNoise);
}

static void AddLabeled(PointCloudBuffer cloud, Random rng,
    double ox, double oy, double sx, double sy, double z0, double z1,
    float i0, float i1, byte cls)
{
    double x = ox + rng.NextDouble() * sx;
    double y = oy + rng.NextDouble() * sy;
    double z = z0 + rng.NextDouble() * (z1 - z0);
    float inten = i0 + (float)rng.NextDouble() * (i1 - i0);
    cloud.AddWorldPoint(x, y, z, intensity: inten);
    cloud.EnableClassificationChannel();
    cloud.Classification[cloud.Count - 1] = cls;
}
