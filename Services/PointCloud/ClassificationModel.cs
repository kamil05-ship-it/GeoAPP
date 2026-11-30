using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Cechy punktu do treningu/inference modelu użytkownika.
/// Indeksy 0–3: klasyczne (HAG/intensity); 4–6: PCA sąsiedztwa (Weinmann/Hackel-style).
/// Modele v1 (FeatureCount≤4) pozostają kompatybilne wstecz.
/// </summary>
public readonly record struct ClassificationFeatures(
    float Hag,
    float Intensity,
    float IntensityRatio,
    float ZNorm,
    float Planarity = 0.33f,
    float Linearity = 0.33f,
    float Scattering = 0.33f)
{
    public const int ClassicCount = 4;
    public const int GeometricCount = 7;

    public static ClassificationFeatures FromPoint(
        double hag, float intensity, float medianIntensity, double z,
        float planarity = 0.33f, float linearity = 0.33f, float scattering = 0.33f)
    {
        float med = Math.Max(1e-3f, medianIntensity);
        return new ClassificationFeatures(
            (float)hag,
            intensity,
            intensity / med,
            (float)z,
            planarity,
            linearity,
            scattering);
    }

    public float Get(int featureIndex) => featureIndex switch
    {
        0 => Hag,
        1 => Intensity,
        2 => IntensityRatio,
        3 => ZNorm,
        4 => Planarity,
        5 => Linearity,
        6 => Scattering,
        _ => 0
    };
}

/// <summary>
/// Lekki ensemble drzew decyzyjnych (bez ML.NET) — trenowalny na oznaczonych LAZ użytkownika.
/// Inspiracja: Random Forest na cechach geometrycznych (CloudCompare / Weinmann) — własna implementacja C#.
/// </summary>
public sealed class ClassificationModel
{
    public string Name { get; set; } = "user-model";
    public DateTime TrainedUtc { get; set; } = DateTime.UtcNow;
    public int SampleCount { get; set; }
    public double TrainAccuracy { get; set; }
    public double ValidationAccuracy { get; set; }
    /// <summary>4 = klasyczne cechy; 7 = +planarity/linearity/scattering.</summary>
    public int FeatureCount { get; set; } = ClassificationFeatures.ClassicCount;
    public string Notes { get; set; } = "";
    public Dictionary<string, int> ClassHistogram { get; set; } = new();
    public List<DecisionStump> Trees { get; set; } = new();

    public bool UsesGeometricFeatures => FeatureCount > ClassificationFeatures.ClassicCount;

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
        var dto = ToDto();
        await using var fs = File.Create(path);
        await JsonSerializer.SerializeAsync(fs, dto, new JsonSerializerOptions { WriteIndented = true }, ct)
            .ConfigureAwait(false);
    }

    public static async Task<ClassificationModel> LoadAsync(string path, CancellationToken ct = default)
    {
        await using var fs = File.OpenRead(path);
        var dto = await JsonSerializer.DeserializeAsync<ModelDto>(fs, cancellationToken: ct).ConfigureAwait(false)
                  ?? throw new InvalidDataException("Pusty model.");
        return FromDto(dto, Path.GetFileNameWithoutExtension(path));
    }

    internal ModelDto ToDto() => new()
    {
        Name = Name,
        TrainedUtc = TrainedUtc,
        SampleCount = SampleCount,
        TrainAccuracy = TrainAccuracy,
        ValidationAccuracy = ValidationAccuracy,
        FeatureCount = FeatureCount,
        Notes = Notes,
        ClassHistogram = ClassHistogram,
        Trees = Trees.Select(t => new StumpDto
        {
            Feature = t.FeatureIndex,
            Threshold = t.Threshold,
            Left = t.LeftClass,
            Right = t.RightClass
        }).ToList()
    };

    internal static ClassificationModel FromDto(ModelDto dto, string fallbackName) => new()
    {
        Name = dto.Name ?? fallbackName,
        TrainedUtc = dto.TrainedUtc,
        SampleCount = dto.SampleCount,
        TrainAccuracy = dto.TrainAccuracy,
        ValidationAccuracy = dto.ValidationAccuracy,
        FeatureCount = dto.FeatureCount <= 0 ? ClassificationFeatures.ClassicCount : dto.FeatureCount,
        Notes = dto.Notes ?? "",
        ClassHistogram = dto.ClassHistogram ?? new Dictionary<string, int>(),
        Trees = (dto.Trees ?? []).Select(t => new DecisionStump(t.Feature, t.Threshold, t.Left, t.Right)).ToList()
    };

    internal sealed class ModelDto
    {
        public string? Name { get; set; }
        public DateTime TrainedUtc { get; set; }
        public int SampleCount { get; set; }
        public double TrainAccuracy { get; set; }
        public double ValidationAccuracy { get; set; }
        public int FeatureCount { get; set; }
        public string? Notes { get; set; }
        public Dictionary<string, int>? ClassHistogram { get; set; }
        public List<StumpDto>? Trees { get; set; }
    }

    internal sealed class StumpDto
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

/// <summary>Parametry treningu modelu użytkownika.</summary>
public sealed class ClassificationTrainOptions
{
    public string ModelName { get; set; } = "user-model";
    public int TreeCount { get; set; } = 64;
    public int MaxSamples { get; set; } = 80_000;
    public int? Seed { get; set; } = 42;
    public double DemCellMeters { get; set; } = 2.0;
    /// <summary>Ułamek holdout do walidacji (0–0.5).</summary>
    public double ValidationHoldout { get; set; } = 0.2;
    /// <summary>Cechy PCA sąsiedztwa (planarity/linearity/scattering).</summary>
    public bool UseGeometricFeatures { get; set; } = true;
    /// <summary>Próbkowanie proporcjonalne do klas (z capem per klasa).</summary>
    public bool StratifyByClass { get; set; } = true;
    /// <summary>Pomiń Created(0) / Unclassified(1) przy treningu.</summary>
    public bool SkipUnlabeled { get; set; } = true;
    /// <summary>Opcjonalny filtr klas ASPRS (null = wszystkie poza unlabeled).</summary>
    public HashSet<byte>? IncludeClasses { get; set; }
}

public static class ClassificationModelTrainer
{
    public sealed class TrainResult
    {
        public required ClassificationModel Model { get; init; }
        public required string Summary { get; init; }
        public IReadOnlyDictionary<byte, int> TrainClassCounts { get; init; } = new Dictionary<byte, int>();
        public IReadOnlyDictionary<byte, int> ValidationClassCounts { get; init; } = new Dictionary<byte, int>();
    }

    /// <summary>Kompatybilne API (smoke / stare wywołania).</summary>
    public static TrainResult TrainFromLabeledCloud(
        PointCloudBuffer labeled,
        string modelName = "user-model",
        int treeCount = 48,
        int maxSamples = 80_000,
        int? seed = 42,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        IProgress<PointCloudJobProgress>? job = progress is null
            ? null
            : new Progress<PointCloudJobProgress>(p => progress.Report(p.Message));
        return TrainFromLabeledCloud(
            labeled,
            new ClassificationTrainOptions
            {
                ModelName = modelName,
                TreeCount = treeCount,
                MaxSamples = maxSamples,
                Seed = seed
            },
            job,
            ct);
    }

    public static TrainResult TrainFromLabeledCloud(
        PointCloudBuffer labeled,
        ClassificationTrainOptions options,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labeled);
        ArgumentNullException.ThrowIfNull(options);
        if (!labeled.HasClassification || labeled.Count < 100)
            throw new InvalidOperationException("Do treningu potrzeba oznaczonej chmury (≥100 pkt z klasą).");

        int treeCount = Math.Clamp(options.TreeCount, 8, 256);
        int maxSamples = Math.Clamp(options.MaxSamples, 500, 500_000);
        double holdout = Math.Clamp(options.ValidationHoldout, 0, 0.5);
        int featureDim = options.UseGeometricFeatures
            ? ClassificationFeatures.GeometricCount
            : ClassificationFeatures.ClassicCount;

        progress?.Report(PointCloudJobProgress.Of("Przygotowanie cech treningowych…", 0.05, "train"));

        float medI = MedianIntensity(labeled);
        var demMin = BuildQuickMinZ(labeled, Math.Max(0.5, options.DemCellMeters));

        float[]? plan = null, lin = null, scat = null;
        if (options.UseGeometricFeatures)
        {
            progress?.Report(PointCloudJobProgress.Of("Cechy geometryczne PCA…", 0.12, "train"));
            var eigen = PointCloudClassifier.ComputeEigenFeaturesPublic(labeled, Math.Max(1.0, options.DemCellMeters * 0.75), ct);
            plan = eigen.Planarity;
            lin = eigen.Linearity;
            scat = eigen.Scattering;
        }

        // zbierz kandydatów per klasa
        var byClass = new Dictionary<byte, List<(ClassificationFeatures F, byte Y)>>();
        int step = Math.Max(1, labeled.Count / Math.Max(1, maxSamples * 3));
        for (int i = 0; i < labeled.Count; i += step)
        {
            ct.ThrowIfCancellationRequested();
            byte y = labeled.Classification[i];
            if (options.SkipUnlabeled && y is AsprsClassification.Created or AsprsClassification.Unclassified)
                continue;
            if (options.IncludeClasses is { Count: > 0 } && !options.IncludeClasses.Contains(y))
                continue;

            double x = labeled.OriginX + labeled.X[i];
            double yW = labeled.OriginY + labeled.Y[i];
            double z = labeled.OriginZ + labeled.Z[i];
            double gz = SampleMinZ(demMin, x, yW, z);
            var f = ClassificationFeatures.FromPoint(
                z - gz, labeled.Intensity[i], medI, z,
                plan?[i] ?? 0.33f, lin?[i] ?? 0.33f, scat?[i] ?? 0.33f);

            if (!byClass.TryGetValue(y, out var list))
            {
                list = new List<(ClassificationFeatures, byte)>();
                byClass[y] = list;
            }
            list.Add((f, y));
        }

        if (byClass.Count == 0)
            throw new InvalidOperationException("Brak oznaczonych klas po filtracji etykiet.");

        progress?.Report(PointCloudJobProgress.Of($"Próbkowanie ({byClass.Count} klas)…", 0.22, "train"));

        var rng = new Random(options.Seed ?? Environment.TickCount);
        var features = SampleTrainingSet(byClass, maxSamples, options.StratifyByClass, rng);
        if (features.Count < 50)
            throw new InvalidOperationException("Za mało próbek treningowych po filtracji.");

        // holdout split
        Shuffle(features, rng);
        int valCount = holdout <= 0 ? 0 : Math.Max(1, (int)(features.Count * holdout));
        if (valCount >= features.Count - 20) valCount = Math.Max(0, features.Count / 5);
        var trainSet = features.Skip(valCount).ToList();
        var valSet = features.Take(valCount).ToList();
        if (trainSet.Count < 40)
        {
            trainSet = features;
            valSet = new List<(ClassificationFeatures F, byte Y)>();
        }

        var trees = new List<DecisionStump>(treeCount);
        progress?.Report(PointCloudJobProgress.Of(
            $"Trening RF ({treeCount} drzew, {trainSet.Count:N0} próbek, feat={featureDim})…", 0.30, "train"));

        for (int t = 0; t < treeCount; t++)
        {
            ct.ThrowIfCancellationRequested();
            var bag = Bootstrap(trainSet, rng);
            trees.Add(FitBestStump(bag, featureDim, rng));
            if (t % 8 == 0 || t == treeCount - 1)
            {
                double frac = 0.30 + 0.55 * ((t + 1) / (double)treeCount);
                progress?.Report(PointCloudJobProgress.Of($"Drzewo {t + 1}/{treeCount}…", frac, "train"));
            }
        }

        var model = new ClassificationModel
        {
            Name = string.IsNullOrWhiteSpace(options.ModelName) ? "user-model" : options.ModelName.Trim(),
            TrainedUtc = DateTime.UtcNow,
            SampleCount = trainSet.Count,
            FeatureCount = featureDim,
            Trees = trees,
            ClassHistogram = trainSet.GroupBy(s => s.Y)
                .ToDictionary(g => g.Key.ToString(), g => g.Count()),
            Notes = options.UseGeometricFeatures
                ? "GeoAPP RF + cechy geometryczne PCA (udoskonalenie vs stumpy HAG/intensity)."
                : "GeoAPP RF na cechach HAG/intensity."
        };

        int okTrain = 0;
        foreach (var s in trainSet)
            if (model.Predict(s.F) == s.Y) okTrain++;
        model.TrainAccuracy = okTrain / (double)trainSet.Count;

        int okVal = 0;
        if (valSet.Count > 0)
        {
            foreach (var s in valSet)
                if (model.Predict(s.F) == s.Y) okVal++;
            model.ValidationAccuracy = okVal / (double)valSet.Count;
        }

        string valPart = valSet.Count > 0 ? $", val≈{model.ValidationAccuracy:P1} (n={valSet.Count:N0})" : "";
        string summary =
            $"Model „{model.Name}”: train={trainSet.Count:N0}, drzewa={trees.Count}, feat={featureDim}, " +
            $"acc≈{model.TrainAccuracy:P1}{valPart}, klasy={byClass.Count}";
        progress?.Report(PointCloudJobProgress.Of(summary, 1.0, "train"));
        return new TrainResult
        {
            Model = model,
            Summary = summary,
            TrainClassCounts = trainSet.GroupBy(s => s.Y).ToDictionary(g => g.Key, g => g.Count()),
            ValidationClassCounts = valSet.GroupBy(s => s.Y).ToDictionary(g => g.Key, g => g.Count())
        };
    }

    private static List<(ClassificationFeatures F, byte Y)> SampleTrainingSet(
        Dictionary<byte, List<(ClassificationFeatures F, byte Y)>> byClass,
        int maxSamples,
        bool stratify,
        Random rng)
    {
        var result = new List<(ClassificationFeatures F, byte Y)>(Math.Min(maxSamples, byClass.Sum(kv => kv.Value.Count)));
        if (!stratify)
        {
            var flat = byClass.Values.SelectMany(v => v).ToList();
            Shuffle(flat, rng);
            int n = Math.Min(maxSamples, flat.Count);
            for (int i = 0; i < n; i++) result.Add(flat[i]);
            return result;
        }

        int classes = byClass.Count;
        int perClass = Math.Max(20, maxSamples / Math.Max(1, classes));
        foreach (var kv in byClass.OrderByDescending(k => k.Value.Count))
        {
            var list = kv.Value;
            Shuffle(list, rng);
            int take = Math.Min(perClass, list.Count);
            // nie przekraczaj maxSamples
            take = Math.Min(take, maxSamples - result.Count);
            for (int i = 0; i < take; i++)
                result.Add(list[i]);
            if (result.Count >= maxSamples) break;
        }
        return result;
    }

    private static List<(ClassificationFeatures F, byte Y)> Bootstrap(
        List<(ClassificationFeatures F, byte Y)> train, Random rng)
    {
        var bag = new List<(ClassificationFeatures F, byte Y)>(train.Count);
        for (int i = 0; i < train.Count; i++)
            bag.Add(train[rng.Next(train.Count)]);
        return bag;
    }

    /// <summary>Wybór progu i cechy wg przybliżonego Gini (lepsze niż pojedynczy kwantyl).</summary>
    private static DecisionStump FitBestStump(
        List<(ClassificationFeatures F, byte Y)> bag, int featureDim, Random rng)
    {
        int featTries = Math.Min(featureDim, 3 + rng.Next(2));
        var tried = new HashSet<int>();
        DecisionStump best = default;
        double bestGini = double.PositiveInfinity;
        bool any = false;

        for (int attempt = 0; attempt < featTries; attempt++)
        {
            int feat;
            do { feat = rng.Next(featureDim); } while (!tried.Add(feat) && tried.Count < featureDim);

            var vals = bag.Select(s => s.F.Get(feat)).OrderBy(v => v).ToArray();
            // kilka kandydatów progów (kwantyle)
            int[] qs = [vals.Length / 5, vals.Length / 3, vals.Length / 2, (2 * vals.Length) / 3, (4 * vals.Length) / 5];
            foreach (int qi in qs)
            {
                int idx = Math.Clamp(qi, 0, vals.Length - 1);
                float thr = vals[idx];
                var leftVotes = new Dictionary<byte, int>();
                var rightVotes = new Dictionary<byte, int>();
                int leftN = 0, rightN = 0;
                foreach (var s in bag)
                {
                    if (s.F.Get(feat) <= thr)
                    {
                        leftVotes[s.Y] = leftVotes.GetValueOrDefault(s.Y) + 1;
                        leftN++;
                    }
                    else
                    {
                        rightVotes[s.Y] = rightVotes.GetValueOrDefault(s.Y) + 1;
                        rightN++;
                    }
                }
                if (leftN == 0 || rightN == 0) continue;
                double g = WeightedGini(leftVotes, leftN, rightVotes, rightN);
                if (g < bestGini)
                {
                    bestGini = g;
                    best = new DecisionStump(
                        feat, thr,
                        Majority(leftVotes, AsprsClassification.Unclassified),
                        Majority(rightVotes, AsprsClassification.Unclassified));
                    any = true;
                }
            }
        }

        if (!any)
        {
            // fallback jak w 0.3.4
            int feat = rng.Next(featureDim);
            var vals = bag.Select(s => s.F.Get(feat)).OrderBy(v => v).ToArray();
            float thr = vals[Math.Clamp(vals.Length / 3 + rng.Next(Math.Max(1, vals.Length / 3)), 0, vals.Length - 1)];
            var leftVotes = new Dictionary<byte, int>();
            var rightVotes = new Dictionary<byte, int>();
            foreach (var s in bag)
            {
                if (s.F.Get(feat) <= thr)
                    leftVotes[s.Y] = leftVotes.GetValueOrDefault(s.Y) + 1;
                else
                    rightVotes[s.Y] = rightVotes.GetValueOrDefault(s.Y) + 1;
            }
            return new DecisionStump(
                feat, thr,
                Majority(leftVotes, AsprsClassification.Unclassified),
                Majority(rightVotes, AsprsClassification.Unclassified));
        }
        return best;
    }

    private static double WeightedGini(
        Dictionary<byte, int> left, int leftN,
        Dictionary<byte, int> right, int rightN)
    {
        double total = leftN + rightN;
        return (leftN / total) * Gini(left, leftN) + (rightN / total) * Gini(right, rightN);
    }

    private static double Gini(Dictionary<byte, int> votes, int n)
    {
        if (n <= 0) return 1;
        double sumSq = 0;
        foreach (var kv in votes)
        {
            double p = kv.Value / (double)n;
            sumSq += p * p;
        }
        return 1.0 - sumSq;
    }

    private static void Shuffle<T>(IList<T> list, Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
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
