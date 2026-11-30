using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

public readonly record struct ClassificationFeatures(float Hag, float Intensity, float IntensityRatio, float ZNorm)
{
    public static ClassificationFeatures FromPoint(double hag, float intensity, float medianIntensity, double z)
    {
        float med = Math.Max(1e-3f, medianIntensity);
        return new ClassificationFeatures(
            (float)hag,
            intensity,
            intensity / med,
            (float)z);
    }

    public float Get(int featureIndex) => featureIndex switch
    {
        0 => Hag,
        1 => Intensity,
        2 => IntensityRatio,
        3 => ZNorm,
        _ => 0
    };
}

/// <summary>
/// Lekki ensemble drzew decyzyjnych (bez ML.NET) — trenowalny na oznaczonych LAZ użytkownika.
/// </summary>
public sealed class ClassificationModel
{
    public string Name { get; set; } = "user-model";
    public DateTime TrainedUtc { get; set; } = DateTime.UtcNow;
    public int SampleCount { get; set; }
    public double TrainAccuracy { get; set; }
    public List<DecisionStump> Trees { get; set; } = new();

    public byte Predict(ClassificationFeatures f)
    {
        if (Trees.Count == 0) return AsprsClassification.Unclassified;
        var votes = new Dictionary<byte, int>();
        foreach (var t in Trees)
        {
            byte c = t.Predict(f);
            votes[c] = votes.GetValueOrDefault(c) + 1;
        }
        return votes.OrderByDescending(kv => kv.Value).First().Key;
    }

    public async Task SaveAsync(string path, CancellationToken ct = default)
    {
        var dto = new ModelDto
        {
            Name = Name,
            TrainedUtc = TrainedUtc,
            SampleCount = SampleCount,
            TrainAccuracy = TrainAccuracy,
            Trees = Trees.Select(t => new StumpDto
            {
                Feature = t.FeatureIndex,
                Threshold = t.Threshold,
                Left = t.LeftClass,
                Right = t.RightClass
            }).ToList()
        };
        await using var fs = File.Create(path);
        await JsonSerializer.SerializeAsync(fs, dto, new JsonSerializerOptions { WriteIndented = true }, ct).ConfigureAwait(false);
    }

    public static async Task<ClassificationModel> LoadAsync(string path, CancellationToken ct = default)
    {
        await using var fs = File.OpenRead(path);
        var dto = await JsonSerializer.DeserializeAsync<ModelDto>(fs, cancellationToken: ct).ConfigureAwait(false)
                  ?? throw new InvalidDataException("Pusty model.");
        return new ClassificationModel
        {
            Name = dto.Name ?? Path.GetFileNameWithoutExtension(path),
            TrainedUtc = dto.TrainedUtc,
            SampleCount = dto.SampleCount,
            TrainAccuracy = dto.TrainAccuracy,
            Trees = (dto.Trees ?? []).Select(t => new DecisionStump(t.Feature, t.Threshold, t.Left, t.Right)).ToList()
        };
    }

    private sealed class ModelDto
    {
        public string? Name { get; set; }
        public DateTime TrainedUtc { get; set; }
        public int SampleCount { get; set; }
        public double TrainAccuracy { get; set; }
        public List<StumpDto>? Trees { get; set; }
    }

    private sealed class StumpDto
    {
        public int Feature { get; set; }
        public float Threshold { get; set; }
        public byte Left { get; set; }
        public byte Right { get; set; }
    }
}

public readonly record struct DecisionStump(int FeatureIndex, float Threshold, byte LeftClass, byte RightClass)
{
    public byte Predict(ClassificationFeatures f) =>
        f.Get(FeatureIndex) <= Threshold ? LeftClass : RightClass;
}

public static class ClassificationModelTrainer
{
    public sealed class TrainResult
    {
        public required ClassificationModel Model { get; init; }
        public required string Summary { get; init; }
    }

    public static TrainResult TrainFromLabeledCloud(
        PointCloudBuffer labeled,
        string modelName = "user-model",
        int treeCount = 48,
        int maxSamples = 80_000,
        int? seed = 42,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (!labeled.HasClassification || labeled.Count < 100)
            throw new InvalidOperationException("Do treningu potrzeba oznaczonej chmury (≥100 pkt z klasą).");

        progress?.Report("Przygotowanie cech treningowych…");
        // lokalny DEM do HAG
        // reuse classifier DEM via height above min-Z cell
        var features = new List<(ClassificationFeatures F, byte Y)>(Math.Min(labeled.Count, maxSamples));
        float medI = MedianIntensity(labeled);
        var demMin = BuildQuickMinZ(labeled, 2.0);

        int step = Math.Max(1, labeled.Count / Math.Max(1, maxSamples));
        for (int i = 0; i < labeled.Count; i += step)
        {
            ct.ThrowIfCancellationRequested();
            byte y = labeled.Classification[i];
            // TerraScan często używa kodów poza ASPRS (np. 19) — nie odrzucamy klasy 0/Created.
            double x = labeled.OriginX + labeled.X[i];
            double yW = labeled.OriginY + labeled.Y[i];
            double z = labeled.OriginZ + labeled.Z[i];
            double gz = SampleMinZ(demMin, x, yW, z);
            var f = ClassificationFeatures.FromPoint(z - gz, labeled.Intensity[i], medI, z);
            features.Add((f, y));
            if (features.Count >= maxSamples) break;
        }

        if (features.Count < 50)
            throw new InvalidOperationException("Za mało próbek treningowych po filtracji.");

        var rng = new Random(seed ?? Environment.TickCount);
        var trees = new List<DecisionStump>(treeCount);
        progress?.Report($"Trening ensemble ({treeCount} drzew, {features.Count} próbek)…");

        for (int t = 0; t < treeCount; t++)
        {
            ct.ThrowIfCancellationRequested();
            // bootstrap
            var bag = new List<(ClassificationFeatures F, byte Y)>(features.Count);
            for (int i = 0; i < features.Count; i++)
                bag.Add(features[rng.Next(features.Count)]);

            int feat = rng.Next(4);
            // candidate thresholds from quantiles
            var vals = bag.Select(s => s.F.Get(feat)).OrderBy(v => v).ToArray();
            float thr = vals[Math.Clamp(vals.Length / 3 + rng.Next(vals.Length / 3), 0, vals.Length - 1)];

            // majority left/right
            var leftVotes = new Dictionary<byte, int>();
            var rightVotes = new Dictionary<byte, int>();
            foreach (var s in bag)
            {
                if (s.F.Get(feat) <= thr)
                    leftVotes[s.Y] = leftVotes.GetValueOrDefault(s.Y) + 1;
                else
                    rightVotes[s.Y] = rightVotes.GetValueOrDefault(s.Y) + 1;
            }
            byte left = Majority(leftVotes, AsprsClassification.Unclassified);
            byte right = Majority(rightVotes, AsprsClassification.Unclassified);
            trees.Add(new DecisionStump(feat, thr, left, right));
        }

        var model = new ClassificationModel
        {
            Name = modelName,
            TrainedUtc = DateTime.UtcNow,
            SampleCount = features.Count,
            Trees = trees
        };

        int ok = 0;
        foreach (var s in features)
            if (model.Predict(s.F) == s.Y) ok++;
        model.TrainAccuracy = ok / (double)features.Count;

        string summary = $"Model „{model.Name}”: próbki={features.Count:N0}, drzewa={trees.Count}, acc≈{model.TrainAccuracy:P1}";
        progress?.Report(summary);
        return new TrainResult { Model = model, Summary = summary };
    }

    private static byte Majority(Dictionary<byte, int> votes, byte fallback) =>
        votes.Count == 0 ? fallback : votes.OrderByDescending(kv => kv.Value).First().Key;

    private static float MedianIntensity(PointCloudBuffer cloud)
    {
        if (!cloud.HasIntensity || cloud.Count == 0) return 100f;
        int step = Math.Max(1, cloud.Count / 40_000);
        var s = new List<float>();
        for (int i = 0; i < cloud.Count; i += step) s.Add(cloud.Intensity[i]);
        s.Sort();
        return s[s.Count / 2];
    }

    private static (double Ox, double Oy, double Cell, int W, int H, double[] Z, bool[] Has) BuildQuickMinZ(PointCloudBuffer cloud, double cell)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        while (w * h > 2_000_000)
        {
            cell *= 1.5;
            w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
            h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        }
        var z = new double[w * h];
        var has = new bool[w * h];
        Array.Fill(z, double.PositiveInfinity);
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double zz = cloud.OriginZ + cloud.Z[i];
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (zz < z[idx]) { z[idx] = zz; has[idx] = true; }
        }
        return (b.MinX, b.MinY, cell, w, h, z, has);
    }

    private static double SampleMinZ((double Ox, double Oy, double Cell, int W, int H, double[] Z, bool[] Has) dem, double x, double y, double fallback)
    {
        int ix = (int)((x - dem.Ox) / dem.Cell);
        int iy = (int)((y - dem.Oy) / dem.Cell);
        if ((uint)ix >= (uint)dem.W || (uint)iy >= (uint)dem.H || !dem.Has[iy * dem.W + ix])
            return fallback;
        return dem.Z[iy * dem.W + ix];
    }
}
