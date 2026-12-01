using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using SkiaSharp;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Trening lekkiego modelu scene AI (.geoapp-v2c.json) z oznaczonych chmur / klatek.
/// Pełny trening sieci NN (ONNX export) — poza procesem; tu RF stumpów C# + import ONNX osobno.
/// </summary>
public static class SceneAiCustomModelTrainer
{
    public sealed class TrainResult
    {
        public required SceneAiCustomModel Model { get; init; }
        public required string Summary { get; init; }
    }

    /// <summary>
    /// Trening z oznaczonej chmury: cechy koloru przybliżone z RGB punktu + HAG-lite (Z norm) + losowy edge.
    /// Semantyka z klas ASPRS → cue GeoAPP.
    /// </summary>
    public static TrainResult TrainFromLabeledCloud(
        PointCloudBuffer labeled,
        string modelName = "scene-user",
        int treeCount = 48,
        int maxSamples = 40_000,
        int? seed = 7,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labeled);
        if (!labeled.HasClassification || labeled.Count < 50)
            throw new InvalidOperationException("Do treningu scene AI potrzeba oznaczonej chmury (≥50 pkt).");

        progress?.Report(PointCloudJobProgress.Of("Scene AI: próbkowanie etykiet…", 0.1, "scene-train"));
        var rng = new Random(seed ?? 7);
        int step = Math.Max(1, labeled.Count / Math.Clamp(maxSamples, 200, 200_000));
        var samples = new List<(float R, float G, float B, float V, float E, byte Cue)>();
        float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
        for (int i = 0; i < labeled.Count; i += step)
        {
            float z = labeled.Z[i];
            if (z < zMin) zMin = z;
            if (z > zMax) zMax = z;
        }
        float zSpan = Math.Max(1e-3f, zMax - zMin);

        for (int i = 0; i < labeled.Count; i += step)
        {
            ct.ThrowIfCancellationRequested();
            byte asp = labeled.Classification[i];
            if (asp is AsprsClassification.Created or AsprsClassification.Unclassified) continue;
            byte cue = AsprsToCue(asp);
            float v = (labeled.Z[i] - zMin) / zSpan;
            float edge = rng.NextSingle() * 0.05f;
            samples.Add((labeled.R[i] / 255f, labeled.G[i] / 255f, labeled.B[i] / 255f, v, edge, cue));
            if (samples.Count >= maxSamples) break;
        }
        if (samples.Count < 40)
            throw new InvalidOperationException("Za mało etykietowanych próbek scene AI.");

        return TrainCore(samples, modelName, treeCount, rng, progress, ct);
    }

    /// <summary>
    /// Trening z katalogu klatek + opcjonalnych masek PNG (szare: 0..4 = cue) o tej samej nazwie *_mask.png.
    /// Bez maski — classical cue pseudo-label (weak supervision).
    /// </summary>
    public static async Task<TrainResult> TrainFromFramesAsync(
        string framesOrMasksDir,
        string modelName = "scene-frames",
        int treeCount = 48,
        int maxSamples = 60_000,
        int? seed = 11,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report(PointCloudJobProgress.Of("Scene AI: klatki…", 0.05, "scene-train"));
        var files = Directory.EnumerateFiles(framesOrMasksDir)
            .Where(f =>
            {
                string e = Path.GetExtension(f).ToLowerInvariant();
                return (e is ".png" or ".jpg" or ".jpeg")
                       && !Path.GetFileNameWithoutExtension(f)
                           .EndsWith("_mask", StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Take(48)
            .ToList();
        if (files.Count == 0)
            throw new InvalidOperationException("Brak klatek w katalogu.");

        var rng = new Random(seed ?? 11);
        var samples = new List<(float R, float G, float B, float V, float E, byte Cue)>();
        foreach (string f in files)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            using var bmp = SKBitmap.Decode(f) ?? throw new InvalidDataException("Nie odczytano " + f);
            string maskPath = Path.Combine(
                Path.GetDirectoryName(f)!,
                Path.GetFileNameWithoutExtension(f) + "_mask.png");
            SKBitmap? mask = File.Exists(maskPath) ? SKBitmap.Decode(maskPath) : null;
            try
            {
                var classic = mask is null ? VideoSceneRecognition.ComputeClassical(bmp) : null;
                int stepX = Math.Max(1, bmp.Width / 64);
                int stepY = Math.Max(1, bmp.Height / 48);
                for (int y = 0; y < bmp.Height; y += stepY)
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    var c = bmp.GetPixel(x, y);
                    float v = y / (float)Math.Max(1, bmp.Height - 1);
                    float edge = classic?.Edge[y, x] ?? 0.05f;
                    byte cue;
                    if (mask is not null)
                    {
                        int mx = Math.Clamp(x * mask.Width / bmp.Width, 0, mask.Width - 1);
                        int my = Math.Clamp(y * mask.Height / bmp.Height, 0, mask.Height - 1);
                        cue = (byte)Math.Clamp(mask.GetPixel(mx, my).Red / 51, 0, 4);
                    }
                    else
                    {
                        cue = classic!.Semantic[y, x];
                    }
                    samples.Add((c.Red / 255f, c.Green / 255f, c.Blue / 255f, v, edge, cue));
                    if (samples.Count >= maxSamples) break;
                }
            }
            finally
            {
                mask?.Dispose();
            }
            if (samples.Count >= maxSamples) break;
        }

        if (samples.Count < 40)
            throw new InvalidOperationException("Za mało próbek z klatek.");
        return TrainCore(samples, modelName, treeCount, rng, progress, ct);
    }

    public static async Task SaveAsync(SceneAiCustomModel model, string path, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await using var fs = File.Create(path);
        await JsonSerializer.SerializeAsync(fs, model, new JsonSerializerOptions { WriteIndented = true }, ct)
            .ConfigureAwait(false);
    }

    public static string UserLibraryDirectory
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
            return Path.Combine(root, "GeoAPP", "UserSceneAiModels");
        }
    }

    public static async Task<string> SaveToLibraryAsync(SceneAiCustomModel model, CancellationToken ct = default)
    {
        Directory.CreateDirectory(UserLibraryDirectory);
        string safe = string.Join("_", (model.Name ?? "scene").Split(Path.GetInvalidFileNameChars()));
        string path = Path.Combine(UserLibraryDirectory, safe + ".geoapp-v2c.json");
        await SaveAsync(model, path, ct).ConfigureAwait(false);
        return path;
    }

    private static TrainResult TrainCore(
        List<(float R, float G, float B, float V, float E, byte Cue)> samples,
        string modelName,
        int treeCount,
        Random rng,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct)
    {
        treeCount = Math.Clamp(treeCount, 8, 128);
        progress?.Report(PointCloudJobProgress.Of("Scene AI: trening RF…", 0.4, "scene-train"));
        var trees = new List<SceneAiStumpDto>();
        for (int t = 0; t < treeCount; t++)
        {
            ct.ThrowIfCancellationRequested();
            int feature = rng.Next(0, 5);
            // bootstrap
            int n = Math.Min(samples.Count, 4000);
            float bestThr = 0.5f;
            double bestGini = double.PositiveInfinity;
            byte bestL = 0, bestR = 0;
            for (int trial = 0; trial < 12; trial++)
            {
                float thr = rng.NextSingle();
                var left = new Dictionary<byte, int>();
                var right = new Dictionary<byte, int>();
                for (int i = 0; i < n; i++)
                {
                    var s = samples[rng.Next(samples.Count)];
                    float f = feature switch
                    {
                        0 => s.R,
                        1 => s.G,
                        2 => s.B,
                        3 => s.V,
                        _ => s.E
                    };
                    var bag = f <= thr ? left : right;
                    bag[s.Cue] = bag.GetValueOrDefault(s.Cue) + 1;
                }
                double g = Gini(left) * Count(left) + Gini(right) * Count(right);
                if (g < bestGini && left.Count > 0 && right.Count > 0)
                {
                    bestGini = g;
                    bestThr = thr;
                    bestL = Majority(left);
                    bestR = Majority(right);
                }
            }
            trees.Add(new SceneAiStumpDto { Feature = feature, Threshold = bestThr, Left = bestL, Right = bestR });
            if ((t + 1) % 8 == 0)
                progress?.Report(PointCloudJobProgress.Of($"Scene AI: drzewo {t + 1}/{treeCount}", 0.4 + 0.5 * (t + 1) / treeCount, "scene-train"));
        }

        var model = new SceneAiCustomModel
        {
            Name = modelName,
            TrainedUtc = DateTime.UtcNow,
            SampleCount = samples.Count,
            Trees = trees,
            Notes = "GeoAPP scene AI RF (.geoapp-v2c). Pełny ONNX NN train — zewnętrznie; tu import wag ONNX osobno.",
            ClassHistogram = samples.GroupBy(s => s.Cue.ToString()).ToDictionary(g => g.Key, g => g.Count())
        };

        int ok = 0;
        foreach (var s in samples.Take(Math.Min(5000, samples.Count)))
        {
            if (model.Predict(s.R, s.G, s.B, s.V, s.E) == s.Cue) ok++;
        }
        int probed = Math.Min(5000, samples.Count);
        model.TrainAccuracy = probed == 0 ? 0 : ok / (double)probed;
        string summary = $"Scene AI model „{model.Name}”: {trees.Count} drzew, {samples.Count} próbek, acc≈{model.TrainAccuracy:P1}";
        progress?.Report(PointCloudJobProgress.Of(summary, 1, "scene-train"));
        return new TrainResult { Model = model, Summary = summary };
    }

    private static byte AsprsToCue(byte asp) => asp switch
    {
        AsprsClassification.Ground or AsprsClassification.RoadSurface =>
            (byte)VideoSceneRecognition.SemanticCue.Ground,
        AsprsClassification.LowVegetation or AsprsClassification.MediumVegetation or AsprsClassification.HighVegetation =>
            (byte)VideoSceneRecognition.SemanticCue.Vegetation,
        AsprsClassification.Building or AsprsClassification.Bridge or AsprsClassification.TransmissionTower =>
            (byte)VideoSceneRecognition.SemanticCue.Building,
        _ => (byte)VideoSceneRecognition.SemanticCue.Object
    };

    private static double Gini(Dictionary<byte, int> bag)
    {
        int n = Count(bag);
        if (n == 0) return 0;
        double sum = 0;
        foreach (var kv in bag)
        {
            double p = kv.Value / (double)n;
            sum += p * p;
        }
        return 1 - sum;
    }

    private static int Count(Dictionary<byte, int> bag)
    {
        int n = 0;
        foreach (var kv in bag) n += kv.Value;
        return n;
    }

    private static byte Majority(Dictionary<byte, int> bag)
    {
        byte best = 0;
        int bestN = -1;
        foreach (var kv in bag)
        {
            if (kv.Value > bestN) { bestN = kv.Value; best = kv.Key; }
        }
        return best;
    }
}
