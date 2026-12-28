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
/// Inspiracja: Random Forest na cechach geometrycznych (chmura punktów / Weinmann) — własna implementacja C#.
/// v0.7.78+: głębokie drzewa (nie tylko stumpy), kompatybilne wstecz z modelami stump-only.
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
    public int MaxDepth { get; set; }
    public string Notes { get; set; } = "";
    public Dictionary<string, int> ClassHistogram { get; set; } = new();
    public Dictionary<string, double> PerClassF1 { get; set; } = new();
    public List<DecisionTreeNode> Trees { get; set; } = new();

    public bool UsesGeometricFeatures => FeatureCount > ClassificationFeatures.ClassicCount;
    /// <summary>Gdy true — Predict uśrednia rozkłady liści (soft voting).</summary>
    public bool SoftVoting { get; set; }

    /// <summary>One-class specialist: klasa pozytywna (null = multi-class).</summary>
    public byte? SpecialistPositiveClass { get; set; }
    /// <summary>Etykieta „reszta” w modelu binarnym (domyślnie Unclassified).</summary>
    public byte SpecialistRestClass { get; set; } = AsprsClassification.Unclassified;
    /// <summary>Próg score pozytywnej (soft) dla decyzji one-class.</summary>
    public double DecisionThreshold { get; set; } = 0.5;
    public bool IsSpecialist => SpecialistPositiveClass.HasValue;

    public byte Predict(ClassificationFeatures f)
    {
        if (Trees.Count == 0) return AsprsClassification.Unclassified;
        if (IsSpecialist && SpecialistPositiveClass is byte pos)
            return PositiveScore(f) >= DecisionThreshold ? pos : SpecialistRestClass;

        if (SoftVoting)
        {
            var soft = SoftScores(f);
            return soft.Count == 0
                ? AsprsClassification.Unclassified
                : soft.OrderByDescending(kv => kv.Value).First().Key;
        }

        var votes = new Dictionary<byte, int>();
        foreach (var t in Trees)
        {
            byte c = t.Predict(f);
            votes[c] = votes.GetValueOrDefault(c) + 1;
        }
        return votes.OrderByDescending(kv => kv.Value).First().Key;
    }

    /// <summary>Znormalizowany score klasy pozytywnej (0–1) — soft voting / majority.</summary>
    public double PositiveScore(ClassificationFeatures f)
    {
        if (!IsSpecialist || SpecialistPositiveClass is not byte pos || Trees.Count == 0)
            return 0;
        var soft = SoftScores(f);
        double tot = soft.Values.Sum();
        if (tot <= 1e-12) return 0;
        return soft.GetValueOrDefault(pos) / tot;
    }

    public Dictionary<byte, double> SoftScores(ClassificationFeatures f)
    {
        var soft = new Dictionary<byte, double>();
        if (Trees.Count == 0) return soft;
        if (SoftVoting)
        {
            foreach (var t in Trees)
                t.AccumulateSoftVotes(f, soft);
            return soft;
        }

        foreach (var t in Trees)
        {
            byte c = t.Predict(f);
            soft[c] = soft.GetValueOrDefault(c) + 1.0;
        }
        return soft;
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
        MaxDepth = MaxDepth,
        SoftVoting = SoftVoting,
        SpecialistPositiveClass = SpecialistPositiveClass,
        SpecialistRestClass = SpecialistRestClass,
        DecisionThreshold = DecisionThreshold,
        Notes = Notes,
        ClassHistogram = ClassHistogram,
        PerClassF1 = PerClassF1,
        Trees = Trees.Select(NodeToDto).ToList()
    };

    internal static ClassificationModel FromDto(ModelDto dto, string fallbackName) => new()
    {
        Name = dto.Name ?? fallbackName,
        TrainedUtc = dto.TrainedUtc,
        SampleCount = dto.SampleCount,
        TrainAccuracy = dto.TrainAccuracy,
        ValidationAccuracy = dto.ValidationAccuracy,
        FeatureCount = dto.FeatureCount <= 0 ? ClassificationFeatures.ClassicCount : dto.FeatureCount,
        MaxDepth = dto.MaxDepth,
        SoftVoting = dto.SoftVoting,
        SpecialistPositiveClass = dto.SpecialistPositiveClass,
        SpecialistRestClass = dto.SpecialistRestClass == 0 && dto.SpecialistPositiveClass is null
            ? AsprsClassification.Unclassified
            : dto.SpecialistRestClass,
        DecisionThreshold = dto.DecisionThreshold <= 0 ? 0.5 : dto.DecisionThreshold,
        Notes = dto.Notes ?? "",
        ClassHistogram = dto.ClassHistogram ?? new Dictionary<string, int>(),
        PerClassF1 = dto.PerClassF1 ?? new Dictionary<string, double>(),
        Trees = (dto.Trees ?? []).Select(DtoToNode).ToList()
    };

    private static NodeDto NodeToDto(DecisionTreeNode n)
    {
        if (n.IsLeaf)
        {
            return new NodeDto
            {
                IsLeaf = true,
                LeafClass = n.LeafClass,
                LeafDistribution = n.LeafDistribution,
                // stump-compat fields (leaf both sides)
                Feature = 0,
                Threshold = 0,
                Left = n.LeafClass,
                Right = n.LeafClass
            };
        }

        // Depth-1 stump without children → emit classic stump DTO
        if (n.LeftChild is { IsLeaf: true } leftLeaf && n.RightChild is { IsLeaf: true } rightLeaf
            && leftLeaf.IsLeaf && rightLeaf.IsLeaf)
        {
            return new NodeDto
            {
                Feature = n.FeatureIndex,
                Threshold = n.Threshold,
                Left = leftLeaf.LeafClass,
                Right = rightLeaf.LeafClass
            };
        }

        return new NodeDto
        {
            Feature = n.FeatureIndex,
            Threshold = n.Threshold,
            Left = n.LeftChild?.LeafClass ?? AsprsClassification.Unclassified,
            Right = n.RightChild?.LeafClass ?? AsprsClassification.Unclassified,
            LeftChild = n.LeftChild is null ? null : NodeToDto(n.LeftChild),
            RightChild = n.RightChild is null ? null : NodeToDto(n.RightChild)
        };
    }

    private static DecisionTreeNode DtoToNode(NodeDto dto)
    {
        if (dto.IsLeaf)
        {
            return new DecisionTreeNode
            {
                IsLeaf = true,
                LeafClass = dto.LeafClass,
                LeafDistribution = dto.LeafDistribution
            };
        }

        if (dto.LeftChild is null && dto.RightChild is null)
        {
            // Classic stump JSON (0.3.x–0.7.17)
            return new DecisionTreeNode
            {
                FeatureIndex = dto.Feature,
                Threshold = dto.Threshold,
                LeftChild = DecisionTreeNode.Leaf(dto.Left),
                RightChild = DecisionTreeNode.Leaf(dto.Right)
            };
        }

        return new DecisionTreeNode
        {
            FeatureIndex = dto.Feature,
            Threshold = dto.Threshold,
            LeftChild = dto.LeftChild is null ? DecisionTreeNode.Leaf(dto.Left) : DtoToNode(dto.LeftChild),
            RightChild = dto.RightChild is null ? DecisionTreeNode.Leaf(dto.Right) : DtoToNode(dto.RightChild)
        };
    }

    internal sealed class ModelDto
    {
        public string? Name { get; set; }
        public DateTime TrainedUtc { get; set; }
        public int SampleCount { get; set; }
        public double TrainAccuracy { get; set; }
        public double ValidationAccuracy { get; set; }
        public int FeatureCount { get; set; }
        public int MaxDepth { get; set; }
        public bool SoftVoting { get; set; }
        public byte? SpecialistPositiveClass { get; set; }
        public byte SpecialistRestClass { get; set; } = AsprsClassification.Unclassified;
        public double DecisionThreshold { get; set; } = 0.5;
        public string? Notes { get; set; }
        public Dictionary<string, int>? ClassHistogram { get; set; }
        public Dictionary<string, double>? PerClassF1 { get; set; }
        public List<NodeDto>? Trees { get; set; }
    }

    internal sealed class NodeDto
    {
        public int Feature { get; set; }
        public float Threshold { get; set; }
        public byte Left { get; set; }
        public byte Right { get; set; }
        public bool IsLeaf { get; set; }
        public byte LeafClass { get; set; }
        public Dictionary<byte, float>? LeafDistribution { get; set; }
        public NodeDto? LeftChild { get; set; }
        public NodeDto? RightChild { get; set; }
    }
}

/// <summary>Węzeł drzewa (liść lub split). Stumpy 0.7.17 = split z dwoma liśćmi.</summary>
public sealed class DecisionTreeNode
{
    public bool IsLeaf { get; init; }
    public byte LeafClass { get; init; }
    public int FeatureIndex { get; init; }
    public float Threshold { get; init; }
    public DecisionTreeNode? LeftChild { get; init; }
    public DecisionTreeNode? RightChild { get; init; }
    /// <summary>Znormalizowany rozkład klas w liściu (soft voting). Null = hard leaf.</summary>
    public Dictionary<byte, float>? LeafDistribution { get; init; }

    public static DecisionTreeNode Leaf(byte c) => new() { IsLeaf = true, LeafClass = c };

    public static DecisionTreeNode LeafFromBag(IReadOnlyList<(ClassificationFeatures F, byte Y)> bag)
    {
        var votes = new Dictionary<byte, int>();
        foreach (var s in bag)
            votes[s.Y] = votes.GetValueOrDefault(s.Y) + 1;
        byte maj = votes.Count == 0
            ? AsprsClassification.Unclassified
            : votes.OrderByDescending(kv => kv.Value).First().Key;
        double n = Math.Max(1, bag.Count);
        var dist = votes.ToDictionary(kv => kv.Key, kv => (float)(kv.Value / n));
        return new DecisionTreeNode { IsLeaf = true, LeafClass = maj, LeafDistribution = dist };
    }

    public byte Predict(ClassificationFeatures f)
    {
        DecisionTreeNode node = this;
        while (!node.IsLeaf)
        {
            bool goLeft = f.Get(node.FeatureIndex) <= node.Threshold;
            var next = goLeft ? node.LeftChild : node.RightChild;
            if (next is null)
                return goLeft
                    ? (node.LeftChild?.LeafClass ?? AsprsClassification.Unclassified)
                    : (node.RightChild?.LeafClass ?? AsprsClassification.Unclassified);
            node = next;
        }
        return node.LeafClass;
    }

    public void AccumulateSoftVotes(ClassificationFeatures f, Dictionary<byte, double> acc, double weight = 1.0)
    {
        DecisionTreeNode node = this;
        while (!node.IsLeaf)
        {
            bool goLeft = f.Get(node.FeatureIndex) <= node.Threshold;
            var next = goLeft ? node.LeftChild : node.RightChild;
            if (next is null) break;
            node = next;
        }

        if (node.LeafDistribution is { Count: > 0 } dist)
        {
            foreach (var kv in dist)
                acc[kv.Key] = acc.GetValueOrDefault(kv.Key) + weight * kv.Value;
        }
        else
        {
            acc[node.LeafClass] = acc.GetValueOrDefault(node.LeafClass) + weight;
        }
    }
}

/// <summary>Alias kompatybilności — głębokość 1.</summary>
public readonly record struct DecisionStump(int FeatureIndex, float Threshold, byte LeftClass, byte RightClass)
{
    public byte Predict(ClassificationFeatures f) =>
        f.Get(FeatureIndex) <= Threshold ? LeftClass : RightClass;

    public DecisionTreeNode ToNode() => new()
    {
        FeatureIndex = FeatureIndex,
        Threshold = Threshold,
        LeftChild = DecisionTreeNode.Leaf(LeftClass),
        RightChild = DecisionTreeNode.Leaf(RightClass)
    };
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
    /// <summary>
    /// null = auto: jeśli SkipUnlabeled zostawiłoby 1 klasę, a Created(0) jest liczne obok innej klasy
    /// (np. CAR referencja klas 0 vs 19), zachowaj 0 jako tło. true/false = wymuś.
    /// </summary>
    public bool? KeepCreatedAsBackground { get; set; }
    /// <summary>Głębokość drzew (1 = stumpy jak wcześniej). 4–10 typowo.</summary>
    public int MaxDepth { get; set; } = 6;
    /// <summary>Min. próbek w liściu.</summary>
    public int MinLeafSamples { get; set; } = 12;
    /// <summary>Opcjonalny filtr klas ASPRS (null = wszystkie poza unlabeled).</summary>
    public HashSet<byte>? IncludeClasses { get; set; }
    /// <summary>Hillclimb A1: bootstrap zbalansowany klasowo (wspiera minority F1).</summary>
    public bool BalancedBootstrap { get; set; } = true;
    /// <summary>Hillclimb A2: miękkie głosowanie (rozkład w liściach zamiast hard majority).</summary>
    public bool SoftVoting { get; set; } = true;
    /// <summary>Hillclimb A1b: kryterium podziału entropy (information gain) zamiast Gini.</summary>
    public bool UseEntropySplit { get; set; } = true;
    /// <summary>
    /// One-class: remap etykiet → positive vs rest podczas próbkowania.
    /// null = trening multi-class (domyślnie).
    /// </summary>
    public byte? BinaryPositiveClass { get; set; }
    /// <summary>Klasa „reszta” przy BinaryPositiveClass (domyślnie Unclassified).</summary>
    public byte BinaryRestClass { get; set; } = AsprsClassification.Unclassified;
}

/// <summary>Metryki zgodności predykcji vs etykiety.</summary>
public sealed class ClassificationEvalResult
{
    public int Total { get; init; }
    public int Correct { get; init; }
    public double Accuracy => Total == 0 ? 0 : Correct / (double)Total;
    public Dictionary<byte, int> ConfusionDiag { get; init; } = new();
    public Dictionary<byte, (int Tp, int Fp, int Fn)> PerClass { get; init; } = new();
    public Dictionary<byte, double> F1 { get; init; } = new();
    /// <summary>Średnia F1 po klasach obecnych w ewaluacji (macro).</summary>
    public double MacroF1 { get; init; }
    public string Summary { get; init; } = "";
}

public static class ClassificationModelTrainer
{
    public sealed class TrainResult
    {
        public required ClassificationModel Model { get; init; }
        public required string Summary { get; init; }
        public IReadOnlyDictionary<byte, int> TrainClassCounts { get; init; } = new Dictionary<byte, int>();
        public IReadOnlyDictionary<byte, int> ValidationClassCounts { get; init; } = new Dictionary<byte, int>();
        public ClassificationEvalResult? ValidationEval { get; init; }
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
        => TrainFromLabeledClouds([labeled], options, progress, ct);

    /// <summary>Trening z wielu oznaczonych chmur (np. nocny przebieg CAR Politechnika).</summary>
    public static TrainResult TrainFromLabeledClouds(
        IReadOnlyList<PointCloudBuffer> clouds,
        ClassificationTrainOptions options,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(clouds);
        ArgumentNullException.ThrowIfNull(options);
        if (clouds.Count == 0 || clouds.Sum(c => c.Count) < 100)
            throw new InvalidOperationException("Do treningu potrzeba oznaczonej chmury (≥100 pkt z klasą).");
        if (clouds.Any(c => !c.HasClassification))
            throw new InvalidOperationException("Wszystkie chmury treningowe muszą mieć kanał klasyfikacji.");

        int treeCount = Math.Clamp(options.TreeCount, 8, 256);
        int maxSamples = Math.Clamp(options.MaxSamples, 500, 500_000);
        double holdout = Math.Clamp(options.ValidationHoldout, 0, 0.5);
        int maxDepth = Math.Clamp(options.MaxDepth, 1, 16);
        int minLeaf = Math.Clamp(options.MinLeafSamples, 4, 500);
        int featureDim = options.UseGeometricFeatures
            ? ClassificationFeatures.GeometricCount
            : ClassificationFeatures.ClassicCount;

        progress?.Report(PointCloudJobProgress.Of(
            $"Przygotowanie cech ({clouds.Count} chmur)…", 0.05, "train"));

        bool skipUnlabeled = options.SkipUnlabeled;
        bool keepCreated = ResolveKeepCreated(clouds, options, skipUnlabeled);

        var byClass = new Dictionary<byte, List<(ClassificationFeatures F, byte Y)>>();
        int cloudIdx = 0;
        foreach (var labeled in clouds)
        {
            ct.ThrowIfCancellationRequested();
            cloudIdx++;
            float medI = MedianIntensity(labeled);
            var demMin = BuildQuickMinZ(labeled, Math.Max(0.5, options.DemCellMeters));

            float[]? plan = null, lin = null, scat = null;
            if (options.UseGeometricFeatures)
            {
                progress?.Report(PointCloudJobProgress.Of(
                    $"PCA chmura {cloudIdx}/{clouds.Count}…",
                    0.08 + 0.12 * (cloudIdx / (double)clouds.Count), "train"));
                var eigen = PointCloudClassifier.ComputeEigenFeaturesPublic(
                    labeled, Math.Max(1.0, options.DemCellMeters * 0.75), ct);
                plan = eigen.Planarity;
                lin = eigen.Linearity;
                scat = eigen.Scattering;
            }

            int step = Math.Max(1, labeled.Count / Math.Max(1, maxSamples * 3 / Math.Max(1, clouds.Count)));
            for (int i = 0; i < labeled.Count; i += step)
            {
                ct.ThrowIfCancellationRequested();
                byte yRaw = labeled.Classification[i];
                byte y;
                if (options.BinaryPositiveClass is byte posCls)
                {
                    // One-class: keep all points; remap to positive vs rest (skip only empty Created unless keep).
                    if (yRaw == AsprsClassification.Created && !keepCreated && skipUnlabeled)
                        continue;
                    y = yRaw == posCls ? posCls : options.BinaryRestClass;
                }
                else
                {
                    y = yRaw;
                    if (skipUnlabeled)
                    {
                        if (y == AsprsClassification.Unclassified)
                            continue;
                        if (y == AsprsClassification.Created && !keepCreated)
                            continue;
                    }
                    if (options.IncludeClasses is { Count: > 0 } && !options.IncludeClasses.Contains(y))
                        continue;
                }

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
        }

        if (byClass.Count == 0)
            throw new InvalidOperationException("Brak oznaczonych klas po filtracji etykiet.");

        progress?.Report(PointCloudJobProgress.Of($"Próbkowanie ({byClass.Count} klas)…", 0.22, "train"));

        var rng = new Random(options.Seed ?? Environment.TickCount);
        var features = SampleTrainingSet(byClass, maxSamples, options.StratifyByClass, rng);
        if (features.Count < 50)
            throw new InvalidOperationException("Za mało próbek treningowych po filtracji.");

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

        var trees = new List<DecisionTreeNode>(treeCount);
        bool balancedBag = options.BalancedBootstrap;
        bool softVoting = options.SoftVoting;
        bool entropySplit = options.UseEntropySplit;
        progress?.Report(PointCloudJobProgress.Of(
            $"Trening RF ({treeCount} drzew depth≤{maxDepth}, {trainSet.Count:N0} próbek, feat={featureDim}" +
            $", balBag={(balancedBag ? 1 : 0)}, soft={(softVoting ? 1 : 0)}, entropy={(entropySplit ? 1 : 0)})…",
            0.30, "train"));

        for (int t = 0; t < treeCount; t++)
        {
            ct.ThrowIfCancellationRequested();
            var bag = balancedBag ? BalancedBootstrap(trainSet, rng) : Bootstrap(trainSet, rng);
            trees.Add(FitTree(bag, featureDim, rng, maxDepth, minLeaf, depth: 0, softVoting, entropySplit));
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
            MaxDepth = maxDepth,
            SoftVoting = softVoting,
            SpecialistPositiveClass = options.BinaryPositiveClass,
            SpecialistRestClass = options.BinaryRestClass,
            DecisionThreshold = 0.5,
            Trees = trees,
            ClassHistogram = trainSet.GroupBy(s => s.Y)
                .ToDictionary(g => g.Key.ToString(), g => g.Count()),
            Notes = (options.BinaryPositiveClass is byte bp
                    ? $"Specialist one-class ASPRS {bp} vs rest; "
                    : "")
                + (options.UseGeometricFeatures
                ? $"GeoAPP RF depth≤{maxDepth} + PCA; balBag={(balancedBag ? 1 : 0)} soft={(softVoting ? 1 : 0)} ent={(entropySplit ? 1 : 0)}."
                : $"GeoAPP RF depth≤{maxDepth}; balBag={(balancedBag ? 1 : 0)} soft={(softVoting ? 1 : 0)} ent={(entropySplit ? 1 : 0)}.")
        };

        int okTrain = 0;
        foreach (var s in trainSet)
            if (model.Predict(s.F) == s.Y) okTrain++;
        model.TrainAccuracy = okTrain / (double)trainSet.Count;

        ClassificationEvalResult? valEval = null;
        if (valSet.Count > 0)
        {
            valEval = Evaluate(model, valSet);
            model.ValidationAccuracy = valEval.Accuracy;
            model.PerClassF1 = valEval.F1.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
        }

        string valPart = valSet.Count > 0 ? $", val≈{model.ValidationAccuracy:P1} (n={valSet.Count:N0})" : "";
        string f1Part = "";
        if (model.PerClassF1.Count > 0)
        {
            var top = model.PerClassF1.OrderByDescending(kv => kv.Value).Take(3)
                .Select(kv => $"c{kv.Key}:{kv.Value:P0}");
            f1Part = ", F1[" + string.Join(',', top) + "]";
        }
        string summary =
            $"Model „{model.Name}”: train={trainSet.Count:N0}, drzewa={trees.Count}, depth≤{maxDepth}, feat={featureDim}, " +
            $"acc≈{model.TrainAccuracy:P1}{valPart}{f1Part}, klasy={byClass.Count}, chmury={clouds.Count}" +
            (keepCreated ? ", keepCreated=1" : "");
        progress?.Report(PointCloudJobProgress.Of(summary, 1.0, "train"));
        return new TrainResult
        {
            Model = model,
            Summary = summary,
            TrainClassCounts = trainSet.GroupBy(s => s.Y).ToDictionary(g => g.Key, g => g.Count()),
            ValidationClassCounts = valSet.GroupBy(s => s.Y).ToDictionary(g => g.Key, g => g.Count()),
            ValidationEval = valEval
        };
    }

    public static ClassificationEvalResult Evaluate(
        ClassificationModel model,
        IReadOnlyList<(ClassificationFeatures F, byte Y)> samples)
    {
        var per = new Dictionary<byte, (int Tp, int Fp, int Fn)>();
        int ok = 0;
        foreach (var s in samples)
        {
            byte pred = model.Predict(s.F);
            if (pred == s.Y) ok++;
            Ensure(per, s.Y);
            Ensure(per, pred);
            if (pred == s.Y)
            {
                var t = per[s.Y];
                per[s.Y] = (t.Tp + 1, t.Fp, t.Fn);
            }
            else
            {
                var tp = per[s.Y];
                per[s.Y] = (tp.Tp, tp.Fp, tp.Fn + 1);
                var fp = per[pred];
                per[pred] = (fp.Tp, fp.Fp + 1, fp.Fn);
            }
        }

        var f1 = new Dictionary<byte, double>();
        foreach (var kv in per)
        {
            double prec = kv.Value.Tp + kv.Value.Fp == 0 ? 0 : kv.Value.Tp / (double)(kv.Value.Tp + kv.Value.Fp);
            double rec = kv.Value.Tp + kv.Value.Fn == 0 ? 0 : kv.Value.Tp / (double)(kv.Value.Tp + kv.Value.Fn);
            f1[kv.Key] = prec + rec <= 0 ? 0 : 2 * prec * rec / (prec + rec);
        }

        double macro = f1.Count == 0 ? 0 : f1.Values.Average();
        return new ClassificationEvalResult
        {
            Total = samples.Count,
            Correct = ok,
            PerClass = per,
            F1 = f1,
            MacroF1 = macro,
            ConfusionDiag = per.ToDictionary(kv => kv.Key, kv => kv.Value.Tp),
            Summary =
                $"eval acc={ok / (double)Math.Max(1, samples.Count):P2} macroF1={macro:P2} " +
                $"n={samples.Count:N0} classes={per.Count}"
        };

        static void Ensure(Dictionary<byte, (int Tp, int Fp, int Fn)> d, byte c)
        {
            if (!d.ContainsKey(c)) d[c] = (0, 0, 0);
        }
    }

    /// <summary>Ocena modelu na oznaczonej chmurze (pełny przebieg cech + Predict).</summary>
    public static ClassificationEvalResult EvaluateOnCloud(
        ClassificationModel model,
        PointCloudBuffer labeled,
        double demCellMeters = 2.0,
        int maxPoints = 120_000,
        CancellationToken ct = default)
    {
        if (!labeled.HasClassification || labeled.Count == 0)
            return new ClassificationEvalResult { Summary = "brak etykiet" };

        float medI = MedianIntensity(labeled);
        var demMin = BuildQuickMinZ(labeled, Math.Max(0.5, demCellMeters));
        float[]? plan = null, lin = null, scat = null;
        if (model.UsesGeometricFeatures)
        {
            var eigen = PointCloudClassifier.ComputeEigenFeaturesPublic(
                labeled, Math.Max(1.0, demCellMeters * 0.75), ct);
            plan = eigen.Planarity;
            lin = eigen.Linearity;
            scat = eigen.Scattering;
        }

        int step = Math.Max(1, labeled.Count / Math.Max(1, maxPoints));
        var samples = new List<(ClassificationFeatures F, byte Y)>();
        for (int i = 0; i < labeled.Count; i += step)
        {
            ct.ThrowIfCancellationRequested();
            byte y = labeled.Classification[i];
            double x = labeled.OriginX + labeled.X[i];
            double yW = labeled.OriginY + labeled.Y[i];
            double z = labeled.OriginZ + labeled.Z[i];
            double gz = SampleMinZ(demMin, x, yW, z);
            var f = ClassificationFeatures.FromPoint(
                z - gz, labeled.Intensity[i], medI, z,
                plan?[i] ?? 0.33f, lin?[i] ?? 0.33f, scat?[i] ?? 0.33f);
            samples.Add((f, y));
        }
        return Evaluate(model, samples);
    }

    private static bool ResolveKeepCreated(
        IReadOnlyList<PointCloudBuffer> clouds,
        ClassificationTrainOptions options,
        bool skipUnlabeled)
    {
        if (options.KeepCreatedAsBackground.HasValue)
            return options.KeepCreatedAsBackground.Value;
        if (!skipUnlabeled) return false;

        var hist = new Dictionary<byte, int>();
        foreach (var c in clouds)
        {
            int step = Math.Max(1, c.Count / 50_000);
            for (int i = 0; i < c.Count; i += step)
            {
                byte y = c.Classification[i];
                hist[y] = hist.GetValueOrDefault(y) + 1;
            }
        }

        int created = hist.GetValueOrDefault(AsprsClassification.Created);
        int unlabeled = hist.GetValueOrDefault(AsprsClassification.Unclassified);
        int other = hist.Where(kv => kv.Key is not (AsprsClassification.Created or AsprsClassification.Unclassified))
            .Sum(kv => kv.Value);
        // CAR referencja klas: 0 vs 19 (lub podobne) — bez keepCreated trening ma 1 klasę
        return created > 100 && other > 100 && created >= unlabeled;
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

    /// <summary>Bootstrap z równą liczbą próbek na klasę (z replacement) — hillclimb A1.</summary>
    private static List<(ClassificationFeatures F, byte Y)> BalancedBootstrap(
        List<(ClassificationFeatures F, byte Y)> train, Random rng)
    {
        var byClass = train.GroupBy(s => s.Y).ToDictionary(g => g.Key, g => g.ToList());
        if (byClass.Count <= 1) return Bootstrap(train, rng);

        int perClass = Math.Max(8, train.Count / byClass.Count);
        var bag = new List<(ClassificationFeatures F, byte Y)>(perClass * byClass.Count);
        foreach (var kv in byClass)
        {
            var list = kv.Value;
            for (int i = 0; i < perClass; i++)
                bag.Add(list[rng.Next(list.Count)]);
        }
        Shuffle(bag, rng);
        return bag;
    }

    private static DecisionTreeNode FitTree(
        List<(ClassificationFeatures F, byte Y)> bag,
        int featureDim,
        Random rng,
        int maxDepth,
        int minLeaf,
        int depth,
        bool softLeaves,
        bool entropySplit)
    {
        if (depth >= maxDepth || bag.Count < minLeaf * 2 || IsPure(bag))
            return softLeaves ? DecisionTreeNode.LeafFromBag(bag) : DecisionTreeNode.Leaf(Majority(bag));

        if (!TryBestSplit(bag, featureDim, rng, entropySplit, out int feat, out float thr, out var left, out var right))
            return softLeaves ? DecisionTreeNode.LeafFromBag(bag) : DecisionTreeNode.Leaf(Majority(bag));

        if (left.Count < minLeaf || right.Count < minLeaf)
            return softLeaves ? DecisionTreeNode.LeafFromBag(bag) : DecisionTreeNode.Leaf(Majority(bag));

        return new DecisionTreeNode
        {
            FeatureIndex = feat,
            Threshold = thr,
            LeftChild = FitTree(left, featureDim, rng, maxDepth, minLeaf, depth + 1, softLeaves, entropySplit),
            RightChild = FitTree(right, featureDim, rng, maxDepth, minLeaf, depth + 1, softLeaves, entropySplit)
        };
    }

    private static bool TryBestSplit(
        List<(ClassificationFeatures F, byte Y)> bag,
        int featureDim,
        Random rng,
        bool useEntropy,
        out int bestFeat,
        out float bestThr,
        out List<(ClassificationFeatures F, byte Y)> bestLeft,
        out List<(ClassificationFeatures F, byte Y)> bestRight)
    {
        bestFeat = 0;
        bestThr = 0;
        bestLeft = new List<(ClassificationFeatures F, byte Y)>();
        bestRight = new List<(ClassificationFeatures F, byte Y)>();
        double bestScore = useEntropy ? double.NegativeInfinity : double.PositiveInfinity;
        bool any = false;

        int featTries = Math.Min(featureDim, Math.Max(3, 2 + (int)Math.Sqrt(featureDim) + rng.Next(2)));
        var tried = new HashSet<int>();
        for (int attempt = 0; attempt < featTries; attempt++)
        {
            int feat;
            do { feat = rng.Next(featureDim); } while (!tried.Add(feat) && tried.Count < featureDim);

            var vals = bag.Select(s => s.F.Get(feat)).OrderBy(v => v).ToArray();
            int[] qs =
            [
                vals.Length / 8, vals.Length / 5, vals.Length / 4, vals.Length / 3,
                vals.Length / 2, (2 * vals.Length) / 3, (3 * vals.Length) / 4, (7 * vals.Length) / 8
            ];
            foreach (int qi in qs.Distinct())
            {
                int idx = Math.Clamp(qi, 0, vals.Length - 1);
                float thr = vals[idx];
                var left = new List<(ClassificationFeatures F, byte Y)>();
                var right = new List<(ClassificationFeatures F, byte Y)>();
                var leftVotes = new Dictionary<byte, int>();
                var rightVotes = new Dictionary<byte, int>();
                foreach (var s in bag)
                {
                    if (s.F.Get(feat) <= thr)
                    {
                        left.Add(s);
                        leftVotes[s.Y] = leftVotes.GetValueOrDefault(s.Y) + 1;
                    }
                    else
                    {
                        right.Add(s);
                        rightVotes[s.Y] = rightVotes.GetValueOrDefault(s.Y) + 1;
                    }
                }
                if (left.Count == 0 || right.Count == 0) continue;

                if (useEntropy)
                {
                    // information gain = H(parent) − weighted H(children); maximize
                    double parentH = Entropy(bag.GroupBy(s => s.Y).ToDictionary(g => g.Key, g => g.Count()), bag.Count);
                    double total = left.Count + right.Count;
                    double gain = parentH
                        - (left.Count / total) * Entropy(leftVotes, left.Count)
                        - (right.Count / total) * Entropy(rightVotes, right.Count);
                    if (gain > bestScore)
                    {
                        bestScore = gain;
                        bestFeat = feat;
                        bestThr = thr;
                        bestLeft = left;
                        bestRight = right;
                        any = true;
                    }
                }
                else
                {
                    double g = WeightedGini(leftVotes, left.Count, rightVotes, right.Count);
                    if (g < bestScore)
                    {
                        bestScore = g;
                        bestFeat = feat;
                        bestThr = thr;
                        bestLeft = left;
                        bestRight = right;
                        any = true;
                    }
                }
            }
        }
        return any;
    }

    private static double Entropy(Dictionary<byte, int> votes, int n)
    {
        if (n <= 0) return 0;
        double h = 0;
        foreach (var kv in votes)
        {
            double p = kv.Value / (double)n;
            if (p > 0) h -= p * Math.Log(p, 2);
        }
        return h;
    }

    private static bool IsPure(List<(ClassificationFeatures F, byte Y)> bag)
    {
        if (bag.Count == 0) return true;
        byte y0 = bag[0].Y;
        for (int i = 1; i < bag.Count; i++)
            if (bag[i].Y != y0) return false;
        return true;
    }

    private static byte Majority(List<(ClassificationFeatures F, byte Y)> bag)
    {
        var votes = new Dictionary<byte, int>();
        foreach (var s in bag)
            votes[s.Y] = votes.GetValueOrDefault(s.Y) + 1;
        return Majority(votes, AsprsClassification.Unclassified);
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
        double spanX = Math.Max(0, b.MaxX - b.MinX);
        double spanY = Math.Max(0, b.MaxY - b.MinY);
        // Guard: mixed CRS / outlier world coords can make w*h overflow int before the area check.
        cell = Math.Max(0.25, cell);
        int w = Math.Max(1, (int)Math.Min(int.MaxValue / 4.0, Math.Ceiling(spanX / cell) + 1));
        int h = Math.Max(1, (int)Math.Min(int.MaxValue / 4.0, Math.Ceiling(spanY / cell) + 1));
        long area = (long)w * h;
        int guard = 0;
        while (area > 2_000_000 && guard++ < 64)
        {
            cell *= 1.5;
            w = Math.Max(1, (int)Math.Min(int.MaxValue / 4.0, Math.Ceiling(spanX / cell) + 1));
            h = Math.Max(1, (int)Math.Min(int.MaxValue / 4.0, Math.Ceiling(spanY / cell) + 1));
            area = (long)w * h;
        }
        if (area > 2_000_000 || area <= 0)
        {
            // Last resort: coarse DEM so training never crashes on absolute CS2000 + synth mix.
            cell = Math.Max(cell, Math.Max(spanX, spanY) / 500.0 + 1.0);
            w = Math.Max(1, (int)Math.Ceiling(spanX / cell) + 1);
            h = Math.Max(1, (int)Math.Ceiling(spanY / cell) + 1);
            area = (long)w * h;
            if (area > 2_000_000 || area <= 0)
            {
                w = 512;
                h = 512;
                cell = Math.Max(spanX, spanY) / 511.0 + 1e-3;
            }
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
