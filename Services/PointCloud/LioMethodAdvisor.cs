using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Dobór LIO/SLAM do skanera + opcjonalny <b>probe → apply</b>:
/// na reprezentatywnym podzbiorze (pierwsze klatki / okna) ocenia kandydatów metryką
/// mean ICP residual (RMSE), wybiera zwycięzcę, potem pełne przetwarzanie tą metodą.
/// Nie iteruje „aż będzie dobrze” na każdym skanie osobno.
/// </summary>
public static class LioMethodAdvisor
{
    /// <summary>Próg „dobry” mean ICP RMSE [m] — early-stop probe gdy osiągnięty.</summary>
    public const double GoodRmseMeters = 0.08;

    /// <summary>Powyżej tego RMSE wynik probe uznajemy za słaby (nadal bierzemy minimum spośród kandydatów).</summary>
    public const double MediocreRmseMeters = 0.35;

    public sealed class MethodPair
    {
        public LioMethodId Lio { get; init; }
        public SlamMethodId Slam { get; init; }
        public string Label =>
            $"{PipelineMethodCatalog.FindLio(Lio).ShortLabel}+{PipelineMethodCatalog.FindSlam(Slam).ShortLabel}";
    }

    public sealed class Recommendation
    {
        public required MethodPair Pair { get; init; }
        public ScannerDevicePreset? Device { get; init; }
        public ScannerKind Kind { get; init; }
        public string Reason { get; init; } = "";
        public bool FromAutoDetect { get; init; }
    }

    public sealed class ProbeTrial
    {
        public required MethodPair Pair { get; init; }
        public double ScoreRmse { get; init; }
        public int StationsOrFrames { get; init; }
        public string Summary { get; init; } = "";
        public bool Failed { get; init; }
    }

    public sealed class ProbeResult
    {
        public required MethodPair Winner { get; init; }
        public required IReadOnlyList<ProbeTrial> Trials { get; init; }
        public string MetricName { get; init; } = "mean_icp_rmse_m";
        public double WinnerScore { get; init; }
        public string Summary { get; init; } = "";
        public int ProbeFramesUsed { get; init; }
        public bool EarlyStopped { get; init; }
    }

    public static Recommendation Recommend(
        ScannerDeviceHit? hit,
        ScannerKind selectedKind = ScannerKind.Auto)
    {
        if (hit is not null)
        {
            var kind = selectedKind != ScannerKind.Auto
                ? selectedKind
                : (hit.InferredKind != ScannerKind.Auto ? hit.InferredKind : hit.Preset.Kind);
            return new Recommendation
            {
                Pair = new MethodPair
                {
                    Lio = hit.Preset.RecommendedLio,
                    Slam = hit.Preset.RecommendedSlam
                },
                Device = hit.Preset,
                Kind = kind == ScannerKind.Auto ? ScannerKind.Mls : kind,
                Reason =
                    $"Auto: {hit.Preset.DisplayName} (score={hit.Score}) · {hit.Evidence}" +
                    (string.IsNullOrWhiteSpace(hit.Preset.Notes) ? "" : " — " + hit.Preset.Notes),
                FromAutoDetect = true
            };
        }

        var kindFallback = selectedKind == ScannerKind.Auto ? ScannerKind.Mls : selectedKind;
        var (lio, slam) = kindFallback switch
        {
            ScannerKind.Tls => (LioMethodId.GicpPointToPlane, SlamMethodId.GlobalIcpRefine),
            ScannerKind.Als => (LioMethodId.NdtLite, SlamMethodId.GlobalIcpRefine),
            _ => (LioMethodId.GeoAppHybrid, SlamMethodId.PoseGraphBatch)
        };
        return new Recommendation
        {
            Pair = new MethodPair { Lio = lio, Slam = slam },
            Device = ScannerDeviceCatalog.GenericAuto,
            Kind = kindFallback,
            Reason = $"Brak detekcji urządzenia — domyślnie dla {kindFallback}: {PipelineMethodCatalog.FindLio(lio).ShortLabel}+{PipelineMethodCatalog.FindSlam(slam).ShortLabel}",
            FromAutoDetect = false
        };
    }

    /// <summary>
    /// Kandydaci do probe: rekomendacja skanera + kilka alternatyw (unikalne pary).
    /// </summary>
    public static IReadOnlyList<MethodPair> BuildProbeCandidates(Recommendation rec, int maxCandidates = 5)
    {
        var list = new List<MethodPair> { rec.Pair };
        void Add(LioMethodId lio, SlamMethodId slam)
        {
            if (list.Any(p => p.Lio == lio && p.Slam == slam)) return;
            list.Add(new MethodPair { Lio = lio, Slam = slam });
        }

        // Zawsze ★ Hybrid jako punkt odniesienia
        Add(LioMethodId.GeoAppHybrid, SlamMethodId.PoseGraphBatch);

        switch (rec.Kind)
        {
            case ScannerKind.Tls:
                Add(LioMethodId.SurveyMls, SlamMethodId.SurveyPairwiseStyle);
                Add(LioMethodId.GicpPointToPlane, SlamMethodId.HierarchicalMultiView);
                Add(LioMethodId.AdaptiveP2pIcpStyle, SlamMethodId.GlobalIcpRefine);
                break;
            case ScannerKind.Als:
                Add(LioMethodId.NdtLite, SlamMethodId.GlobalIcpRefine);
                Add(LioMethodId.VoxelIcpStyle, SlamMethodId.SoftProximityLoops);
                Add(LioMethodId.AdaptiveScanToMapStyle, SlamMethodId.None);
                break;
            default:
                Add(LioMethodId.Li0ContinuousStyle, SlamMethodId.MultiSessionStyle);
                Add(LioMethodId.DenseLocalMapLioStyle, SlamMethodId.PoseGraphBatch);
                Add(LioMethodId.CoarseVoxelMapStyle, SlamMethodId.SoftProximityLoops);
                Add(LioMethodId.SurveyMls, SlamMethodId.SurveyPairwiseStyle);
                break;
        }

        if (list.Count > maxCandidates)
            list = list.Take(maxCandidates).ToList();
        return list;
    }

    /// <summary>
    /// Probe na continuousScanning: MaxFrames=probeFrames dla każdej metody, wybór min mean ICP RMSE,
    /// potem wołający odpala pełne składanie ze zwycięzcą.
    /// </summary>
    public static async Task<ProbeResult> ProbeContinuousAsync(
        string folder,
        Recommendation rec,
        int probeFrames = 6,
        int everyNth = 40,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null)
    {
        probeFrames = Math.Clamp(probeFrames, 3, 16);
        var candidates = BuildProbeCandidates(rec);
        var trials = new List<ProbeTrial>();
        MethodPair? winner = null;
        double best = double.PositiveInfinity;
        bool early = false;

        progress?.Report(
            $"Probe LIO ({candidates.Count} metod × {probeFrames} klatek) — metryka: mean ICP RMSE [m]; " +
            $"good≤{GoodRmseMeters:F2}, mediocre≤{MediocreRmseMeters:F2}. Zwycięzca → pełne skany.");

        foreach (var pair in candidates)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Probe: {pair.Label}…");
            try
            {
                var opts = new ContinuousScanAssembler.AssembleOptions
                {
                    MaxFrames = probeFrames,
                    EveryNthPoint = Math.Max(1, everyNth),
                    MaxPointsPerFrame = 25_000,
                    Lio = pair.Lio,
                    Slam = pair.Slam,
                    UseImuPrior = true,
                    GpsTrack = pair.Slam == SlamMethodId.PoseGraphGnssAware ? gpsTrack : null
                };
                var res = progress is null
                    ? await ContinuousScanAssembler.AssembleAsync(folder, opts, ct).ConfigureAwait(false)
                    : await ContinuousScanAssembler.AssembleAsync(folder, opts, progress, ct).ConfigureAwait(false);
                double score = res.MeanIcpRmse;
                // Kara za degenerację
                if (res.FramesUsed < 2 || res.Cloud.Count < 100)
                    score = double.PositiveInfinity;
                trials.Add(new ProbeTrial
                {
                    Pair = pair,
                    ScoreRmse = score,
                    StationsOrFrames = res.FramesUsed,
                    Summary = res.Summary
                });
                if (score < best)
                {
                    best = score;
                    winner = pair;
                }
                // Early-stop dopiero po ≥2 próbach (porównanie rekomendacji vs alternatywa)
                if (trials.Count >= 2 && best <= GoodRmseMeters)
                {
                    early = true;
                    progress?.Report($"Probe early-stop: best={winner?.Label} RMSE={best:F4} ≤ {GoodRmseMeters:F2} m (po {trials.Count} próbach)");
                    break;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                trials.Add(new ProbeTrial
                {
                    Pair = pair,
                    ScoreRmse = double.PositiveInfinity,
                    Failed = true,
                    Summary = ex.Message
                });
            }
        }

        winner ??= candidates[0];
        if (double.IsInfinity(best))
            best = trials.Where(t => !t.Failed).Select(t => t.ScoreRmse).DefaultIfEmpty(999).Min();

        string quality = best <= GoodRmseMeters ? "dobry"
            : best <= MediocreRmseMeters ? "średni"
            : "słaby";
        string summary =
            $"Probe→apply: zwycięzca {winner.Label} (mean ICP RMSE={best:F4} m, jakość={quality}, " +
            $"próby={trials.Count}, earlyStop={early}). Metryka: mean_icp_rmse_m. " +
            "Pełne skany składane wybraną metodą (bez ponownego probe per skan).";
        progress?.Report(summary);

        return new ProbeResult
        {
            Winner = winner,
            Trials = trials,
            WinnerScore = best,
            Summary = summary,
            ProbeFramesUsed = probeFrames,
            EarlyStopped = early
        };
    }

    /// <summary>
    /// Probe na chmurze MLS: podzbiór okien czasowych (reprezentatywny początek),
    /// potem pełny RunMls ze zwycięzcą.
    /// </summary>
    public static ProbeResult ProbeMlsCloud(
        PointCloudBuffer cloud,
        Recommendation rec,
        int maxProbePoints = 24_000,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null)
    {
        var probeCloud = BuildProbeCloud(cloud, maxProbePoints);
        var candidates = BuildProbeCandidates(rec);
        var trials = new List<ProbeTrial>();
        MethodPair? winner = null;
        double best = double.PositiveInfinity;
        bool early = false;

        PointCloudProgress.Report(progress,
            $"Probe MLS ({candidates.Count} metod, {probeCloud.Count:N0} pkt) — mean ICP RMSE + ostrość (osobno)", 0.05, "probe");

        foreach (var pair in candidates)
        {
            ct.ThrowIfCancellationRequested();
            PointCloudProgress.Report(progress, $"Probe: {pair.Label}", 0.1, "probe");
            try
            {
                var res = LioSlamPipeline.RunMls(
                    probeCloud, pair.Lio, pair.Slam, progress, ct,
                    pair.Slam == SlamMethodId.PoseGraphGnssAware ? gpsTrack : null);
                double score = res.Rmse;
                if (res.StationCount < 2 || res.AlignedCloud.Count < 50)
                    score = double.PositiveInfinity;
                trials.Add(new ProbeTrial
                {
                    Pair = pair,
                    ScoreRmse = score,
                    StationsOrFrames = res.StationCount,
                    Summary = res.Summary
                });
                if (score < best)
                {
                    best = score;
                    winner = pair;
                }
                if (trials.Count >= 2 && best <= GoodRmseMeters)
                {
                    early = true;
                    break;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                trials.Add(new ProbeTrial
                {
                    Pair = pair,
                    ScoreRmse = double.PositiveInfinity,
                    Failed = true,
                    Summary = ex.Message
                });
            }
        }

        winner ??= candidates[0];
        if (double.IsInfinity(best))
            best = trials.Where(t => !t.Failed).Select(t => t.ScoreRmse).DefaultIfEmpty(999).Min();

        string quality = best <= GoodRmseMeters ? "dobry"
            : best <= MediocreRmseMeters ? "średni"
            : "słaby";
        string summary =
            $"Probe→apply MLS: {winner.Label} (RMSE={best:F4} m, {quality}, próby={trials.Count}, early={early}). " +
            "Zwycięzca stosowany do pełnej chmury. Ranking nie z jednej sceny; ostrość osobno od RMSE. " +
            SlamLioPublicationQa.LocalizeToMapNote();

        return new ProbeResult
        {
            Winner = winner,
            Trials = trials,
            WinnerScore = best,
            Summary = summary,
            ProbeFramesUsed = trials.FirstOrDefault()?.StationsOrFrames ?? 0,
            EarlyStopped = early
        };
    }

    /// <summary>Podzbiór reprezentatywny: początek trajektorii czasowej / pierwsze punkty.</summary>
    public static PointCloudBuffer BuildProbeCloud(PointCloudBuffer src, int maxPoints)
    {
        maxPoints = Math.Clamp(maxPoints, 4_000, 80_000);
        if (src.Count <= maxPoints)
            return src;

        var dest = new PointCloudBuffer
        {
            Name = src.Name + "_probe",
            SourcePath = src.SourcePath,
            ScannerKind = src.ScannerKind == ScannerKind.Auto ? ScannerKind.Mls : src.ScannerKind
        };
        if (src.HasOrigin)
            dest.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);

        int step = Math.Max(1, src.Count / maxPoints);
        // Preferuj pierwszą ~60% chmury (reprezentatywny początek skanu), potem równomiernie
        int limit = (int)(src.Count * 0.6);
        limit = Math.Max(limit, maxPoints * step);
        limit = Math.Min(limit, src.Count);

        for (int i = 0; i < limit && dest.Count < maxPoints; i += step)
        {
            dest.AddLocalPoint(
                src.X[i], src.Y[i], src.Z[i],
                src.Intensity[i], src.R[i], src.G[i], src.B[i],
                src.HasTime ? src.Time![i] : null,
                src.HasClassification ? src.Classification[i] : null);
        }

        // Jeśli mało punktów (rzadki step) — dobierz z drugiej połowy
        if (dest.Count < maxPoints / 2)
        {
            for (int i = limit; i < src.Count && dest.Count < maxPoints; i += step * 2)
            {
                dest.AddLocalPoint(
                    src.X[i], src.Y[i], src.Z[i],
                    src.Intensity[i], src.R[i], src.G[i], src.B[i],
                    src.HasTime ? src.Time![i] : null,
                    src.HasClassification ? src.Classification[i] : null);
            }
        }

        dest.Trim();
        dest.RecalculateBounds();
        return dest;
    }
}
