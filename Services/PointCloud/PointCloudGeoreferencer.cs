using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Nadanie georeferencji chmurze MLS / TLS / ALS przez GCP (i opcjonalnie pozy GNSS).
/// Strategie per typ skanera (ulepszenie względem „jednego Helmerta na wszystko”):
/// - MLS: Umeyama 3D na GCP + opcjonalne kotwice trajektorii GNSS-RTK (pozy absolutne),
/// - TLS: Umeyama na GCP / tarczach z kontrolą; preferencja rigid gdy skala ≈ 1,
/// - ALS: Umeyama z naciskiem na ΔXY + ΔZ (większy footprint); s≈1 domyślnie.
/// </summary>
public static class PointCloudGeoreferencer
{
    public sealed class Result
    {
        public required PointCloudBuffer GeoreferencedCloud { get; init; }
        public required SimilarityTransform3D Transform { get; init; }
        public required ScannerKind ScannerKind { get; init; }
        public IReadOnlyList<TrajectoryPose> Trajectory { get; init; } = [];
        public string Summary { get; init; } = "";
        public IReadOnlyList<string> LogLines { get; init; } = [];
        public IReadOnlyList<(string Id, double ResidualMeters)> Residuals { get; init; } = [];
        public double MeanResidualMeters { get; init; }
        public double MaxResidualMeters { get; init; }
        /// <summary>
        /// True gdy RMSE/residua wyglądają sensownie (&lt; 0.15 m typowo dla RTK/GCP).
        /// Brak EPSG/CRS na chmurze — osobny tor CRS (nie ustawiane tutaj).
        /// </summary>
        public bool ResidualsOk { get; init; }
        public string QualityNote { get; init; } = "";
        /// <summary>Luka: brak znacznika EPSG/CRS na bufferze po georef (świat geo bez metadanych układu).</summary>
        public string CrsGapNote { get; init; } =
            "Brak EPSG/CRS na chmurze po georef — współrzędne geo bez tagu układu (tor CRS).";
    }

    /// <summary>
    /// Znane XYH punktów osnowy (start/koniec pętli, GCP) — wyłącznie <b>po składaniu</b>.
    /// Nie mieszać z IMU prior / odometrią continuousScanning; to osobny krok georef.
    /// </summary>
    public static Result ApplyKnownXyHAfterAssemble(
        PointCloudBuffer assembledCloud,
        IReadOnlyList<GroundControlPoint> knownXyH,
        ScannerKind kind = ScannerKind.Mls,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (assembledCloud.Count == 0)
            throw new ArgumentException("Pusta chmura assembled — najpierw Składaj, potem znane XYH.");
        if (knownXyH.Count < 3)
            throw new ArgumentException("Znane XYH: ≥ 3 punkty (local↔geo) po składaniu.");

        PointCloudProgress.Report(progress, "Georef znane XYH (po składaniu)…", 0.04, "georef");
        var result = Apply(assembledCloud, knownXyH, kind, gnssAnchors: null, allowScale: true, progress, ct);
        var log = result.LogLines.ToList();
        log.Insert(0, "Znane XYH: georef PO składaniu (nie seed odometrii / IMU).");
        return new Result
        {
            GeoreferencedCloud = result.GeoreferencedCloud,
            Transform = result.Transform,
            ScannerKind = result.ScannerKind,
            Trajectory = result.Trajectory,
            Summary = "Po składaniu · " + result.Summary,
            LogLines = log,
            Residuals = result.Residuals,
            MeanResidualMeters = result.MeanResidualMeters,
            MaxResidualMeters = result.MaxResidualMeters,
            ResidualsOk = result.ResidualsOk,
            QualityNote = result.QualityNote,
            CrsGapNote = result.CrsGapNote
        };
    }

    public static Task<Result> ApplyKnownXyHAfterAssembleAsync(
        PointCloudBuffer assembledCloud,
        IReadOnlyList<GroundControlPoint> knownXyH,
        ScannerKind kind = ScannerKind.Mls,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default) =>
        Task.Run(() => ApplyKnownXyHAfterAssemble(assembledCloud, knownXyH, kind, progress, ct), ct);

    public static async Task<Result> ApplyAsync(
        PointCloudBuffer cloud,
        IReadOnlyList<GroundControlPoint> gcps,
        ScannerKind kind = ScannerKind.Auto,
        IReadOnlyList<GroundControlPoint>? gnssAnchors = null,
        bool allowScale = true,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default,
        bool robust = true,
        bool ransac = true,
        bool adaptiveThreshold = true)
    {
        return await Task.Run(() => Apply(cloud, gcps, kind, gnssAnchors, allowScale, progress, ct, robust, ransac, adaptiveThreshold), ct)
            .ConfigureAwait(false);
    }

    public static Result Apply(
        PointCloudBuffer cloud,
        IReadOnlyList<GroundControlPoint> gcps,
        ScannerKind kind = ScannerKind.Auto,
        IReadOnlyList<GroundControlPoint>? gnssAnchors = null,
        bool allowScale = true,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default,
        bool robust = true,
        bool ransac = true,
        bool adaptiveThreshold = true)
    {
        if (cloud.Count == 0)
            throw new ArgumentException("Pusta chmura — brak georeferencji.");
        int anchorCount = gcps.Count + (gnssAnchors?.Count ?? 0);
        if (anchorCount < 3)
            throw new ArgumentException("Georeferencja wymaga ≥ 3 GCP (lub GCP + kotwice GNSS-RTK).");

        if (kind == ScannerKind.Auto)
            kind = PointCloudProcessingPipeline.DetectKind(cloud);

        var log = new List<string>();
        PointCloudProgress.Report(progress, $"Georef {kind}: przygotowanie…", 0.05, "georef");

        // strategiczne domyślne skalowanie
        bool scale = kind switch
        {
            ScannerKind.Als => false, // ALS zwykle w metrach projektu — rigid
            ScannerKind.Tls => allowScale,
            _ => allowScale
        };

        var pairs = new List<UmeyamaSimilarity3D.Pair>();
        foreach (var g in gcps)
            pairs.Add(new UmeyamaSimilarity3D.Pair(g.LocalX, g.LocalY, g.LocalZ, g.GeoX, g.GeoY, g.GeoZ, g.Weight));

        // MLS: kotwice GNSS-RTK jako dodatkowe GCP z niższą wagą (lokal↔geo)
        if (kind == ScannerKind.Mls && gnssAnchors is { Count: > 0 })
        {
            foreach (var a in gnssAnchors)
            {
                double w = a.Weight > 0 ? a.Weight : 0.35;
                pairs.Add(new UmeyamaSimilarity3D.Pair(a.LocalX, a.LocalY, a.LocalZ, a.GeoX, a.GeoY, a.GeoZ, w));
            }
            log.Add($"MLS: dodano {gnssAnchors.Count} kotwic GNSS-RTK.");
        }
        else if (gnssAnchors is { Count: > 0 })
        {
            foreach (var a in gnssAnchors)
                pairs.Add(new UmeyamaSimilarity3D.Pair(a.LocalX, a.LocalY, a.LocalZ, a.GeoX, a.GeoY, a.GeoZ,
                    a.Weight > 0 ? a.Weight : 0.5));
            log.Add($"{kind}: dodano {gnssAnchors.Count} kotwic GNSS.");
        }

        if (pairs.Count < 3)
            throw new InvalidOperationException("Za mało par do Umeyama 3D.");

        // ALS: zwiększ wagę GCP (duży footprint, ΔZ istotne)
        if (kind == ScannerKind.Als)
        {
            pairs = pairs.Select(p => p with { Weight = p.Weight * 1.25 }).ToList();
            log.Add("ALS: georef rigid (s=1) z podbitą wagą GCP.");
        }

        ct.ThrowIfCancellationRequested();
        SimilarityTransform3D xf;
        if (robust || ransac)
        {
            var fit = UmeyamaSimilarity3D.FitRobust(
                pairs,
                allowScale: scale,
                useRansac: ransac,
                useHuber: robust,
                adaptiveThreshold: adaptiveThreshold);
            xf = fit.Transform;
            log.Add($"Robust GCP: inliers={fit.InlierCount}/{pairs.Count}, ransacIters={fit.RansacIterations}, huber={(robust ? 1 : 0)}, adapt={(adaptiveThreshold ? 1 : 0)}");
        }
        else
        {
            xf = UmeyamaSimilarity3D.Fit(pairs, allowScale: scale);
        }
        log.Add(xf.Summary);
        PointCloudProgress.Report(progress, xf.Summary, 0.25, "georef");

        // residua per GCP
        var residuals = new List<(string Id, double ResidualMeters)>();
        foreach (var g in gcps)
        {
            xf.Apply(g.LocalX, g.LocalY, g.LocalZ, out double ox, out double oy, out double oz);
            double d = Math.Sqrt(
                (ox - g.GeoX) * (ox - g.GeoX) +
                (oy - g.GeoY) * (oy - g.GeoY) +
                (oz - g.GeoZ) * (oz - g.GeoZ));
            residuals.Add((g.Id, d));
            log.Add($"GCP {g.Id}: residual={d:F4} m");
        }

        PointCloudProgress.Report(progress, $"Georef {kind}: transformacja {cloud.Count:N0} pkt…", 0.3, "georef");
        var geoCloud = PointCloudCompute.TransformParallel(cloud, (x, y, z) =>
        {
            xf.Apply(x, y, z, out double ox, out double oy, out double oz);
            return (ox, oy, oz);
        }, progress, ct);
        geoCloud.Name = cloud.Name + "_georef";
        geoCloud.ScannerKind = kind;

        double meanRes = residuals.Count == 0 ? xf.Rmse : residuals.Average(r => r.ResidualMeters);
        double maxRes = residuals.Count == 0 ? xf.Rmse : residuals.Max(r => r.ResidualMeters);
        bool ok = xf.Rmse <= 0.15 && maxRes <= 0.35;
        string quality = ok
            ? "Residua OK (RMSE≤0.15 m)."
            : $"Uwaga residua: RMSE={xf.Rmse:F3} m, max={maxRes:F3} m — sprawdź GCP / układ.";
        log.Add(quality);
        log.Add("Luka CRS: brak EPSG na chmurze po georef (osobny tor CRS).");
        if (kind == ScannerKind.Mls)
            log.Add("Luka: ślad GPS lat/lon nie jest kotwicą GCP bez konwersji CRS → ENU/projekt.");

        var traj = new List<TrajectoryPose> { xf.ToApproximatePose($"georef_{kind}") };
        string summary =
            $"Georef {kind}: {gcps.Count} GCP, RMSE={xf.Rmse:F4} m, meanΔ={meanRes:F4} m, maxΔ={maxRes:F4} m, s={xf.Scale:F8}" +
            (ok ? "" : " ⚠");
        log.Add(summary);
        PointCloudProgress.Report(progress, summary, 1, "georef");

        return new Result
        {
            GeoreferencedCloud = geoCloud,
            Transform = xf,
            ScannerKind = kind,
            Trajectory = traj,
            Summary = summary,
            LogLines = log,
            Residuals = residuals,
            MeanResidualMeters = meanRes,
            MaxResidualMeters = maxRes,
            ResidualsOk = ok,
            QualityNote = quality
        };
    }

    /// <summary>Eksport macierzy podobieństwa + residua GCP (sidecar po georef).</summary>
    public static async Task SaveTransformReportAsync(
        Result result, string path, CancellationToken ct = default)
    {
        await using var w = new StreamWriter(path, false, System.Text.Encoding.UTF8);
        await w.WriteLineAsync("# GeoAPP georef transform report").ConfigureAwait(false);
        await w.WriteLineAsync($"scanner={result.ScannerKind}").ConfigureAwait(false);
        await w.WriteLineAsync($"summary={result.Summary}").ConfigureAwait(false);
        await w.WriteLineAsync($"quality={result.QualityNote}").ConfigureAwait(false);
        await w.WriteLineAsync($"crs_gap={result.CrsGapNote}").ConfigureAwait(false);
        var xf = result.Transform;
        await w.WriteLineAsync(
                $"scale={xf.Scale:G17}; tx={xf.Tx:G17}; ty={xf.Ty:G17}; tz={xf.Tz:G17}; rmse={xf.Rmse:G17}")
            .ConfigureAwait(false);
        await w.WriteLineAsync(
                $"R=[{xf.R00:G17},{xf.R01:G17},{xf.R02:G17}; {xf.R10:G17},{xf.R11:G17},{xf.R12:G17}; {xf.R20:G17},{xf.R21:G17},{xf.R22:G17}]")
            .ConfigureAwait(false);
        await w.WriteLineAsync("id,residual_m").ConfigureAwait(false);
        foreach (var (id, res) in result.Residuals)
        {
            ct.ThrowIfCancellationRequested();
            await w.WriteLineAsync($"{id},{res:G17}").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Buduje syntetyczne GCP z chmury (demo): 4–6 narożników bbox przesuniętych znanym Helmertem.
    /// </summary>
    public static (PointCloudBuffer LocalCloud, List<GroundControlPoint> Gcps, SimilarityTransform3D Truth)
        CreateSyntheticGeorefDemo(ScannerKind kind, int pointCount = 40_000)
    {
        var local = PointCloudBuffer.CreateSynthetic(pointCount, seed: 3.1, kind: kind);
        // prawda: obrót ~2.5°, skala ~1.0002, translacja do „EPSG-like”
        double yaw = 2.5 * Math.PI / 180.0;
        double c = Math.Cos(yaw), s = Math.Sin(yaw);
        double scale = kind == ScannerKind.Als ? 1.0 : 1.00015;
        var truth = new SimilarityTransform3D
        {
            Scale = scale,
            Tx = 6_500_120.5, Ty = 5_550_340.2, Tz = 145.8,
            R00 = c, R01 = -s, R02 = 0,
            R10 = s, R11 = c, R12 = 0,
            R20 = 0, R21 = 0, R22 = 1,
            AllowScale = true,
            PairCount = 0
        };

        var b = local.Bounds;
        double mx = (b.MinX + b.MaxX) * 0.5, my = (b.MinY + b.MaxY) * 0.5, mz = (b.MinZ + b.MaxZ) * 0.5;
        var corners = new (double X, double Y, double Z, string Id)[]
        {
            (b.MinX, b.MinY, b.MinZ, "GCP1"),
            (b.MaxX, b.MinY, b.MinZ + 0.5, "GCP2"),
            (b.MaxX, b.MaxY, b.MaxZ, "GCP3"),
            (b.MinX, b.MaxY, b.MinZ + 0.2, "GCP4"),
            (mx, my, b.MaxZ, "GCP5"),
            (mx, b.MinY, mz, "GCP6"),
            (b.MaxX, my, mz + 0.3, "GCP7"),
            (b.MinX, my, mz - 0.2, "GCP8"),
            (mx, b.MaxY, b.MinZ + 0.4, "GCP9")
        };

        var gcps = new List<GroundControlPoint>();
        foreach (var (x, y, z, id) in corners)
        {
            truth.Apply(x, y, z, out double gx, out double gy, out double gz);
            gcps.Add(new GroundControlPoint
            {
                Id = id,
                LocalX = x, LocalY = y, LocalZ = z,
                GeoX = gx, GeoY = gy, GeoZ = gz
            });
        }

        return (local, gcps, truth);
    }
}
