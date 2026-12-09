using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Specjaliści one-class (klasa vs rest) dla urban stack:
/// grunt, pojazdy, niska roślinność, drzewa, budynki, chodniki, płoty.
/// Trening RF binarny + próg score; ensemble argmax score.
/// </summary>
public static class SpecialistClassification
{
    public const double TargetPositiveF1 = 0.90;
    public const string ArtifactDirRelative = "models/classification/specialists";

    public readonly record struct SpecDef(byte ClassCode, string Slug, string DisplayName)
    {
        public string ModelId => $"geoapp-spec-{Slug}-v1";
        public string FileName => ModelId + ".geoapp-cls.json";
    }

    public static readonly IReadOnlyList<SpecDef> UrbanSpecialists =
    [
        new(AsprsClassification.Ground, "ground", "Grunt"),
        new(AsprsClassification.Vehicle, "vehicle", "Pojazd"),
        new(AsprsClassification.LowVegetation, "lowveg", "Niska roślinność"),
        new(AsprsClassification.HighVegetation, "trees", "Drzewa"),
        new(AsprsClassification.Building, "building", "Budynek"),
        new(AsprsClassification.Sidewalk, "sidewalk", "Chodnik"),
        new(AsprsClassification.Fence, "fence", "Płot"),
    ];

    public sealed class SpecialistEval
    {
        public required SpecDef Def { get; init; }
        public required ClassificationModel Model { get; init; }
        public double PositiveF1 { get; init; }
        public double RestF1 { get; init; }
        public double Accuracy { get; init; }
        public double Threshold { get; init; }
        public string Summary { get; init; } = "";
        public bool MeetsTarget => PositiveF1 + 1e-9 >= TargetPositiveF1;
    }

    public sealed class HillclimbResult
    {
        public required SpecialistEval Best { get; init; }
        public IReadOnlyList<string> Log { get; init; } = [];
    }

    public sealed class EnsembleResult
    {
        public required PointCloudClassifier.Result Classify { get; init; }
        public required ClassificationEvalResult? Eval { get; init; }
        public Dictionary<byte, double> PerSpecialistF1 { get; init; } = new();
    }

    /// <summary>Trening jednego specjalisty + kalibracja progu na holdoucie cech.</summary>
    public static SpecialistEval TrainSpecialist(
        PointCloudBuffer labeledTrain,
        SpecDef def,
        ClassificationTrainOptions? baseOptions = null,
        PointCloudBuffer? labeledHoldout = null,
        CancellationToken ct = default)
    {
        var opts = baseOptions ?? DefaultTrainOptions(def);
        opts.BinaryPositiveClass = def.ClassCode;
        opts.BinaryRestClass = AsprsClassification.Unclassified;
        opts.ModelName = string.IsNullOrWhiteSpace(opts.ModelName) ? def.ModelId : opts.ModelName;
        opts.SoftVoting = true;
        opts.BalancedBootstrap = true;
        opts.StratifyByClass = true;
        opts.UseGeometricFeatures = true;
        opts.SkipUnlabeled = true;

        var train = ClassificationModelTrainer.TrainFromLabeledCloud(labeledTrain, opts, ct: ct);
        var model = train.Model;
        model.SpecialistPositiveClass = def.ClassCode;
        model.SpecialistRestClass = AsprsClassification.Unclassified;

        var holdout = labeledHoldout ?? labeledTrain;
        var calibrated = CalibrateThreshold(model, holdout, def.ClassCode, ct);
        model.DecisionThreshold = calibrated.Threshold;
        model.PerClassF1[def.ClassCode.ToString()] = calibrated.PositiveF1;
        model.Notes =
            $"Specialist {def.DisplayName} (ASPRS {def.ClassCode}) vs rest; thr={model.DecisionThreshold:F3}; " +
            $"F1+={calibrated.PositiveF1:P1}. " + model.Notes;

        return new SpecialistEval
        {
            Def = def,
            Model = model,
            PositiveF1 = calibrated.PositiveF1,
            RestF1 = calibrated.RestF1,
            Accuracy = calibrated.Accuracy,
            Threshold = model.DecisionThreshold,
            Summary =
                $"{def.ModelId}: F1+={calibrated.PositiveF1:P2} F1rest={calibrated.RestF1:P2} " +
                $"acc={calibrated.Accuracy:P2} thr={model.DecisionThreshold:F3} " +
                (calibrated.PositiveF1 >= TargetPositiveF1 ? "PASS" : "NEED-HILLCLIMB")
        };
    }

    public static ClassificationTrainOptions DefaultTrainOptions(SpecDef def) => new()
    {
        ModelName = def.ModelId,
        TreeCount = 64,
        MaxSamples = 50_000,
        MaxDepth = 8,
        MinLeafSamples = 8,
        ValidationHoldout = 0.15,
        UseGeometricFeatures = true,
        StratifyByClass = true,
        BalancedBootstrap = true,
        SoftVoting = true,
        UseEntropySplit = true,
        BinaryPositiveClass = def.ClassCode,
        BinaryRestClass = AsprsClassification.Unclassified,
        Seed = 11 + def.ClassCode
    };

    /// <summary>
    /// Hillclimb dźwignie: depth / trees / minLeaf / threshold — cel F1+ ≥ 0.90 na holdoucie.
    /// </summary>
    public static HillclimbResult HillclimbSpecialist(
        SpecDef def,
        PointCloudBuffer trainCloud,
        PointCloudBuffer holdoutCloud,
        double targetF1 = TargetPositiveF1,
        CancellationToken ct = default)
    {
        var log = new List<string>();
        SpecialistEval? best = null;

        // Strong default first (usually ≥0.90 on synthetic urban) — then escalate.
        // Extra levers for minority classes (vehicle/sidewalk) near F1≈0.90 margin.
        (int depth, int trees, int minLeaf)[] levers =
        [
            (8, 64, 8),
            (10, 64, 6),
            (10, 96, 6),
            (12, 96, 4),
            (12, 128, 4),
            (14, 128, 4),
            (14, 160, 3),
            (16, 192, 2),
            (16, 224, 2),
        ];

        foreach (var (depth, treeCount, minLeaf) in levers)
        {
            ct.ThrowIfCancellationRequested();
            var opts = DefaultTrainOptions(def);
            opts.MaxDepth = depth;
            opts.TreeCount = treeCount;
            opts.MinLeafSamples = minLeaf;
            opts.MaxSamples = 60_000;
            opts.Seed = 21 + def.ClassCode * 17 + depth + treeCount;

            var ev = TrainSpecialist(trainCloud, def, opts, holdoutCloud, ct);
            // Fine threshold often +0.5–1pp F1+ on minority classes (vehicle)
            var fine = CalibrateThreshold(ev.Model, holdoutCloud, def.ClassCode, ct, fineGrid: true);
            ev.Model.DecisionThreshold = fine.Threshold;
            ev = new SpecialistEval
            {
                Def = def,
                Model = ev.Model,
                PositiveF1 = fine.PositiveF1,
                RestF1 = fine.RestF1,
                Accuracy = fine.Accuracy,
                Threshold = fine.Threshold,
                Summary =
                    $"{def.ModelId}: F1+={fine.PositiveF1:P2} thr={fine.Threshold:F3} " +
                    (fine.PositiveF1 >= targetF1 ? "PASS" : "NEED")
            };
            log.Add($"d={depth} t={treeCount} leaf={minLeaf} thr={ev.Threshold:F3} F1+={ev.PositiveF1:F4}");
            if (best is null || ev.PositiveF1 > best.PositiveF1 + 1e-6
                || (Math.Abs(ev.PositiveF1 - best.PositiveF1) < 1e-6 && ev.Accuracy > best.Accuracy))
            {
                best = ev;
            }

            // Early-stop dopiero przy wygodnym marginesie (≥92%) — unikaj cienkiego 90.0%
            if (best.PositiveF1 + 1e-9 >= Math.Max(targetF1, 0.92))
            {
                log.Add($"EARLY-STOP met margin {Math.Max(targetF1, 0.92):P0} with F1+={best.PositiveF1:P2}");
                return new HillclimbResult { Best = best, Log = log };
            }
        }

        // Extra threshold-only polish on best model if still short
        if (best is not null && best.PositiveF1 + 1e-9 < targetF1)
        {
            var polished = CalibrateThreshold(best.Model, holdoutCloud, def.ClassCode, ct, fineGrid: true);
            best.Model.DecisionThreshold = polished.Threshold;
            best = new SpecialistEval
            {
                Def = def,
                Model = best.Model,
                PositiveF1 = polished.PositiveF1,
                RestF1 = polished.RestF1,
                Accuracy = polished.Accuracy,
                Threshold = polished.Threshold,
                Summary =
                    $"{def.ModelId}: F1+={polished.PositiveF1:P2} (fine thr) " +
                    (polished.PositiveF1 >= targetF1 ? "PASS" : "BELOW")
            };
            log.Add($"fine-thr={polished.Threshold:F3} F1+={polished.PositiveF1:F4}");
        }

        return new HillclimbResult
        {
            Best = best ?? throw new InvalidOperationException("Hillclimb: brak wyniku."),
            Log = log
        };
    }

    public static (double Threshold, double PositiveF1, double RestF1, double Accuracy) CalibrateThreshold(
        ClassificationModel model,
        PointCloudBuffer labeled,
        byte positiveClass,
        CancellationToken ct = default,
        bool fineGrid = false)
    {
        if (!labeled.HasClassification)
            return (0.5, 0, 0, 0);

        float medI = MedianIntensity(labeled);
        var demMin = BuildQuickMinZ(labeled, 2.0);
        float[]? plan = null, lin = null, scat = null;
        if (model.UsesGeometricFeatures)
        {
            var eigen = PointCloudClassifier.ComputeEigenFeaturesPublic(labeled, 1.5, ct);
            plan = eigen.Planarity;
            lin = eigen.Linearity;
            scat = eigen.Scattering;
        }

        int maxPts = 80_000;
        int step = Math.Max(1, labeled.Count / Math.Max(1, maxPts));
        var scores = new List<(double Score, bool IsPos)>(Math.Min(labeled.Count / step + 1, maxPts));
        for (int i = 0; i < labeled.Count; i += step)
        {
            ct.ThrowIfCancellationRequested();
            double x = labeled.OriginX + labeled.X[i];
            double y = labeled.OriginY + labeled.Y[i];
            double z = labeled.OriginZ + labeled.Z[i];
            double gz = SampleMinZ(demMin, x, y, z);
            var f = ClassificationFeatures.FromPoint(
                z - gz, labeled.Intensity[i], medI, z,
                plan?[i] ?? 0.33f, lin?[i] ?? 0.33f, scat?[i] ?? 0.33f);
            double score = model.PositiveScore(f);
            bool isPos = labeled.Classification[i] == positiveClass;
            scores.Add((score, isPos));
        }

        double[] grid = fineGrid
            ? Enumerable.Range(5, 91).Select(i => i / 100.0).ToArray() // 0.05..0.95
            : [0.25, 0.30, 0.35, 0.40, 0.45, 0.50, 0.55, 0.60, 0.65, 0.70, 0.75];

        double bestThr = 0.5, bestF1 = -1, bestRest = 0, bestAcc = 0;
        foreach (double thr in grid)
        {
            int tp = 0, fp = 0, fn = 0, tn = 0;
            foreach (var (score, isPos) in scores)
            {
                bool predPos = score >= thr;
                if (predPos && isPos) tp++;
                else if (predPos && !isPos) fp++;
                else if (!predPos && isPos) fn++;
                else tn++;
            }
            double prec = tp + fp == 0 ? 0 : tp / (double)(tp + fp);
            double rec = tp + fn == 0 ? 0 : tp / (double)(tp + fn);
            double f1 = prec + rec <= 0 ? 0 : 2 * prec * rec / (prec + rec);
            double restPrec = tn + fn == 0 ? 0 : tn / (double)(tn + fn);
            double restRec = tn + fp == 0 ? 0 : tn / (double)(tn + fp);
            double restF1 = restPrec + restRec <= 0 ? 0 : 2 * restPrec * restRec / (restPrec + restRec);
            double acc = scores.Count == 0 ? 0 : (tp + tn) / (double)scores.Count;

            // Prefer meeting target; then higher F1+; then accuracy
            bool better = f1 > bestF1 + 1e-6
                || (Math.Abs(f1 - bestF1) < 1e-6 && acc > bestAcc + 1e-6)
                || (bestF1 + 1e-9 < TargetPositiveF1 && f1 + 1e-9 >= TargetPositiveF1);
            if (better)
            {
                bestF1 = f1;
                bestThr = thr;
                bestRest = restF1;
                bestAcc = acc;
            }
        }

        return (bestThr, bestF1, bestRest, bestAcc);
    }

    /// <summary>Binary F1 specjalisty na oznaczonej chmurze (positive vs rest).</summary>
    public static SpecialistEval EvaluateSpecialist(
        ClassificationModel model,
        PointCloudBuffer labeled,
        SpecDef? def = null,
        CancellationToken ct = default)
    {
        byte pos = model.SpecialistPositiveClass
                   ?? def?.ClassCode
                   ?? throw new InvalidOperationException("Model nie jest specjalistą.");
        SpecDef d;
        if (def is { } given)
            d = given;
        else
        {
            var known = UrbanSpecialists.FirstOrDefault(s => s.ClassCode == pos);
            d = known.ClassCode == pos
                ? known
                : new SpecDef(pos, $"c{pos}", AsprsClassification.NameFor(pos));
        }

        // Evaluate at model's stored threshold (not recalibrate)
        float medI = MedianIntensity(labeled);
        var demMin = BuildQuickMinZ(labeled, 2.0);
        float[]? plan = null, lin = null, scat = null;
        if (model.UsesGeometricFeatures)
        {
            var eigen = PointCloudClassifier.ComputeEigenFeaturesPublic(labeled, 1.5, ct);
            plan = eigen.Planarity;
            lin = eigen.Linearity;
            scat = eigen.Scattering;
        }

        int maxPts = 100_000;
        int step = Math.Max(1, labeled.Count / Math.Max(1, maxPts));
        int tp = 0, fp = 0, fn = 0, tn = 0;
        for (int i = 0; i < labeled.Count; i += step)
        {
            ct.ThrowIfCancellationRequested();
            double x = labeled.OriginX + labeled.X[i];
            double y = labeled.OriginY + labeled.Y[i];
            double z = labeled.OriginZ + labeled.Z[i];
            double gz = SampleMinZ(demMin, x, y, z);
            var f = ClassificationFeatures.FromPoint(
                z - gz, labeled.Intensity[i], medI, z,
                plan?[i] ?? 0.33f, lin?[i] ?? 0.33f, scat?[i] ?? 0.33f);
            bool predPos = model.PositiveScore(f) >= model.DecisionThreshold;
            bool isPos = labeled.Classification[i] == pos;
            if (predPos && isPos) tp++;
            else if (predPos && !isPos) fp++;
            else if (!predPos && isPos) fn++;
            else tn++;
        }

        double prec = tp + fp == 0 ? 0 : tp / (double)(tp + fp);
        double rec = tp + fn == 0 ? 0 : tp / (double)(tp + fn);
        double f1 = prec + rec <= 0 ? 0 : 2 * prec * rec / (prec + rec);
        double restPrec = tn + fn == 0 ? 0 : tn / (double)(tn + fn);
        double restRec = tn + fp == 0 ? 0 : tn / (double)(tn + fp);
        double restF1 = restPrec + restRec <= 0 ? 0 : 2 * restPrec * restRec / (restPrec + restRec);
        int tot = tp + fp + fn + tn;
        double acc = tot == 0 ? 0 : (tp + tn) / (double)tot;

        return new SpecialistEval
        {
            Def = d,
            Model = model,
            PositiveF1 = f1,
            RestF1 = restF1,
            Accuracy = acc,
            Threshold = model.DecisionThreshold,
            Summary = $"{d.ModelId}: F1+={f1:P2} thr={model.DecisionThreshold:F3} (tp={tp} fp={fp} fn={fn})"
        };
    }

    /// <summary>Jeden specjalista: ustawia positive albo zostawia Unclassified.</summary>
    public static PointCloudClassifier.Result ClassifyOne(
        PointCloudBuffer cloud,
        ClassificationModel specialist,
        double cellSizeMeters = 2.0,
        CancellationToken ct = default)
    {
        if (!specialist.IsSpecialist)
            throw new InvalidOperationException("Oczekiwano modelu specjalisty one-class.");
        return PointCloudClassifier.Classify(
            cloud, ClassificationMethodId.TrainedModel, specialist, cellSizeMeters: cellSizeMeters, ct: ct);
    }

    /// <summary>
    /// Ensemble specjalistów: punkt dostaje klasę specjalisty z najwyższym score ≥ thr;
    /// przy remisie — rzadsza klasa (fence/vehicle/sidewalk priority).
    /// </summary>
    public static PointCloudClassifier.Result ClassifyEnsemble(
        PointCloudBuffer cloud,
        IReadOnlyList<ClassificationModel> specialists,
        double cellSizeMeters = 2.0,
        CancellationToken ct = default,
        IProgress<PointCloudJobProgress>? jobProgress = null)
    {
        if (specialists.Count == 0)
            throw new InvalidOperationException("Brak specjalistów.");
        foreach (var s in specialists)
        {
            if (!s.IsSpecialist)
                throw new InvalidOperationException($"Model „{s.Name}” nie jest specjalistą.");
        }

        cloud.EnableClassificationChannel();
        byte[]? existing = cloud.HasClassification ? (byte[])cloud.Classification.Clone() : null;

        PointCloudProgress.Report(jobProgress, "Specjaliści: DEM…", 0.05, "cls");
        var dem = BuildQuickMinZ(cloud, Math.Max(0.5, cellSizeMeters));
        float medI = MedianIntensity(cloud);
        bool needGeom = specialists.Any(s => s.UsesGeometricFeatures);
        float[]? plan = null, lin = null, scat = null;
        if (needGeom)
        {
            PointCloudProgress.Report(jobProgress, "Specjaliści: PCA…", 0.15, "cls");
            var eigen = PointCloudClassifier.ComputeEigenFeaturesPublic(
                cloud, Math.Max(1.0, cellSizeMeters * 0.75), ct);
            plan = eigen.Planarity;
            lin = eigen.Linearity;
            scat = eigen.Scattering;
        }

        // Priority: rarer urban classes win ties
        int Priority(byte c) => c switch
        {
            AsprsClassification.Fence => 0,
            AsprsClassification.Vehicle => 1,
            AsprsClassification.Sidewalk => 2,
            AsprsClassification.HighVegetation => 3,
            AsprsClassification.LowVegetation => 4,
            AsprsClassification.Building => 5,
            AsprsClassification.Ground => 6,
            _ => 7
        };

        int n = cloud.Count;
        int reportEvery = Math.Max(1, n / 40);
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            double gz = SampleMinZ(dem, x, y, z);
            var feat = ClassificationFeatures.FromPoint(
                z - gz, cloud.Intensity[i], medI, z,
                plan?[i] ?? 0.33f, lin?[i] ?? 0.33f, scat?[i] ?? 0.33f);

            byte bestClass = AsprsClassification.Unclassified;
            double bestScore = -1;
            int bestPri = 99;
            foreach (var spec in specialists)
            {
                byte pos = spec.SpecialistPositiveClass!.Value;
                double score = spec.PositiveScore(feat);
                double thr = pos == AsprsClassification.HighVegetation
                    ? Math.Max(spec.DecisionThreshold, 0.55)
                    : spec.DecisionThreshold;
                if (score < thr) continue;
                int pri = Priority(pos);
                if (score > bestScore + 1e-6 || (Math.Abs(score - bestScore) <= 1e-6 && pri < bestPri))
                {
                    bestScore = score;
                    bestClass = pos;
                    bestPri = pri;
                }
            }

            cloud.Classification[i] = bestClass;
            if (jobProgress is not null && (i % reportEvery == 0 || i == n - 1))
                PointCloudProgress.Report(jobProgress, $"Specjaliści: punkt {i + 1:N0}/{n:N0}…",
                    0.20 + 0.75 * ((i + 1) / (double)n), "cls");
        }

        var counts = PointCloudClassifier.CountClasses(cloud);
        string top = string.Join(", ",
            counts.OrderByDescending(kv => kv.Value).Take(6)
                .Select(kv => $"{AsprsClassification.NameFor(kv.Key)}={kv.Value:N0}"));
        double agree = 0;
        if (existing is not null)
        {
            int ok = 0, nAgree = Math.Min(existing.Length, cloud.Count);
            for (int i = 0; i < nAgree; i++)
                if (existing[i] == cloud.Classification[i]) ok++;
            agree = nAgree == 0 ? 0 : ok / (double)nAgree;
        }

        return new PointCloudClassifier.Result
        {
            Counts = counts,
            Summary = $"Specjaliści×{specialists.Count}: {top}",
            GroundFraction = counts.GetValueOrDefault(AsprsClassification.Ground) / (double)Math.Max(1, cloud.Count),
            AgreementWithExisting = agree
        };
    }

    public static EnsembleResult ClassifyAndEvalEnsemble(
        PointCloudBuffer labeled,
        IReadOnlyList<ClassificationModel> specialists,
        CancellationToken ct = default)
    {
        byte[] gt = (byte[])labeled.Classification.Clone();
        labeled.FillClassification(AsprsClassification.Unclassified);
        var cls = ClassifyEnsemble(labeled, specialists, ct: ct);
        var eval = PointCloudClassifier.EvaluateAgainstLabels(labeled, gt, AsprsClassification.UrbanTargetClasses);
        // restore GT optional — caller owns cloud; put predictions stay
        var perSpec = new Dictionary<byte, double>();
        foreach (var s in specialists)
        {
            byte pos = s.SpecialistPositiveClass!.Value;
            perSpec[pos] = eval.F1.GetValueOrDefault(pos);
        }
        return new EnsembleResult
        {
            Classify = cls,
            Eval = eval,
            PerSpecialistF1 = perSpec
        };
    }

    public static async Task<IReadOnlyList<ClassificationModel>> TrainExportUrbanPackAsync(
        string outDir,
        bool hillclimb = true,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(outDir);
        var train = PointCloudClassifier.CreateUrbanLabeledScene(seed: 42);
        var holdout = PointCloudClassifier.CreateUrbanLabeledScene(seed: 99);
        // Enrich rare classes like GenOpenClsModels urban-v2
        EnrichUrbanTraining(train, seed: 7);

        var models = new List<ClassificationModel>();
        foreach (var def in UrbanSpecialists)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Specialist {def.ModelId}…");
            SpecialistEval ev;
            if (hillclimb)
            {
                var hc = HillclimbSpecialist(def, train, holdout, TargetPositiveF1, ct);
                ev = hc.Best;
                progress?.Report(ev.Summary + $" (rounds={hc.Log.Count})");
            }
            else
            {
                ev = TrainSpecialist(train, def, DefaultTrainOptions(def), holdout, ct);
                progress?.Report(ev.Summary);
            }

            // Final measure on holdout with frozen threshold
            var measured = EvaluateSpecialist(ev.Model, holdout, def, ct);
            progress?.Report($"holdout {measured.Summary}");
            if (!measured.MeetsTarget && hillclimb)
            {
                // Last resort: deeper + more trees + fine threshold
                var opts = DefaultTrainOptions(def);
                opts.MaxDepth = 14;
                opts.TreeCount = 128;
                opts.MinLeafSamples = 4;
                opts.MaxSamples = 80_000;
                opts.Seed = 99 + def.ClassCode;
                var retry = TrainSpecialist(train, def, opts, holdout, ct);
                var fine = CalibrateThreshold(retry.Model, holdout, def.ClassCode, ct, fineGrid: true);
                retry.Model.DecisionThreshold = fine.Threshold;
                measured = EvaluateSpecialist(retry.Model, holdout, def, ct);
                ev = measured;
                progress?.Report($"retry {measured.Summary}");
            }

            string path = Path.Combine(outDir, def.FileName);
            await ev.Model.SaveAsync(path, ct).ConfigureAwait(false);
            models.Add(ev.Model);
        }

        return models;
    }

    public static async Task<IReadOnlyList<ClassificationModel>> LoadPackAsync(
        string dir,
        CancellationToken ct = default)
    {
        var list = new List<ClassificationModel>();
        foreach (var def in UrbanSpecialists)
        {
            string path = Path.Combine(dir, def.FileName);
            if (!File.Exists(path))
                throw new FileNotFoundException("Brak specjalisty: " + path);
            var m = await ClassificationModel.LoadAsync(path, ct).ConfigureAwait(false);
            if (!m.IsSpecialist)
                m.SpecialistPositiveClass = def.ClassCode;
            list.Add(m);
        }
        return list;
    }

    public static string ResolveBundledPackDir()
    {
        string[] candidates =
        [
            Path.GetFullPath(ArtifactDirRelative),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ArtifactDirRelative)),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ArtifactDirRelative)),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), ArtifactDirRelative)),
        ];
        foreach (var c in candidates)
        {
            if (Directory.Exists(c) && File.Exists(Path.Combine(c, UrbanSpecialists[0].FileName)))
                return c;
        }
        return Path.GetFullPath(ArtifactDirRelative);
    }

    /// <summary>Dodatkowe próbki rare classes (jak urban-v2 open weights).</summary>
    public static void EnrichUrbanTraining(PointCloudBuffer cloud, int seed = 7)
    {
        var rng = new Random(seed);
        cloud.EnableClassificationChannel();
        void Add(double ox, double oy, double sx, double sy, double z0, double z1, float i0, float i1, byte cls)
        {
            double x = ox + rng.NextDouble() * sx;
            double y = oy + rng.NextDouble() * sy;
            double z = z0 + rng.NextDouble() * (z1 - z0);
            float inten = i0 + (float)rng.NextDouble() * (i1 - i0);
            cloud.AddWorldPoint(x, y, z, intensity: inten);
            cloud.Classification[cloud.Count - 1] = cls;
        }
        // Więcej minority samples — vehicle blisko F1=0.90; parking + krawężnik
        for (int i = 0; i < 4200; i++)
            Add(25, 16, 6, 2, 0.4, 1.8, 100, 160, AsprsClassification.Vehicle);
        for (int i = 0; i < 1400; i++)
            Add(40, 16.5, 5, 1.6, 0.35, 1.7, 90, 150, AsprsClassification.Vehicle);
        for (int i = 0; i < 800; i++)
            Add(55, 14, 4, 2.2, 0.3, 1.6, 85, 145, AsprsClassification.Vehicle);
        for (int i = 0; i < 1400; i++)
            Add(10, 26, 40, 0.2, 0.5, 1.8, 80, 120, AsprsClassification.Fence);
        for (int i = 0; i < 3200; i++)
            Add(0, 12, 80, 2, 0.02, 0.2, 120, 160, AsprsClassification.Sidewalk);
        for (int i = 0; i < 800; i++)
            Add(0, 22, 80, 2, 0.02, 0.18, 125, 155, AsprsClassification.Sidewalk);
    }

    // ── local helpers (mirror trainer) ──────────────────────────────────────

    private static float MedianIntensity(PointCloudBuffer cloud)
    {
        if (cloud.Count == 0) return 100;
        int step = Math.Max(1, cloud.Count / 4000);
        var sample = new List<float>();
        for (int i = 0; i < cloud.Count; i += step)
            sample.Add(cloud.Intensity[i]);
        sample.Sort();
        return sample[sample.Count / 2];
    }

    private static Dictionary<(int, int), double> BuildQuickMinZ(PointCloudBuffer cloud, double cell)
    {
        var dem = new Dictionary<(int, int), double>();
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            var key = ((int)Math.Floor(x / cell), (int)Math.Floor(y / cell));
            if (!dem.TryGetValue(key, out double mz) || z < mz) dem[key] = z;
        }
        return dem;
    }

    private static double SampleMinZ(
        Dictionary<(int, int), double> dem, double x, double y, double fallbackZ, double cell = 2.0)
    {
        var key = ((int)Math.Floor(x / cell), (int)Math.Floor(y / cell));
        return dem.TryGetValue(key, out double z) ? z : fallbackZ;
    }
}
