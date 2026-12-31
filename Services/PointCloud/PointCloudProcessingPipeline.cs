using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Pipeline surowych skanów → trajektoria / wspólny układ.
/// Wzorowany na workflow sesja FOSS (LIO step → pose-graph / multi-view → georef),
/// ale zaimplementowany od nowa w C# z uproszczonym LIO/ICP i osobnymi torami MLS/ALS/TLS.
/// Ulepszenia względem „gołego” ICP:
/// - voxel deskew mapy lokalnej,
/// - pose-graph z pętlami po bliskości stacji,
/// - strip matching ALS,
/// - multi-station TLS z kotwicą pierwszej stacji.
/// </summary>
public static class PointCloudProcessingPipeline
{
    public static async Task<PointCloudProcessingResult> ProcessAsync(
        PointCloudBuffer cloud,
        ScannerKind kind,
        LioMethodId lioMethod = LioMethodId.GeoAppHybrid,
        SlamMethodId slamMethod = SlamMethodId.PoseGraphBatch,
        TlsRegistrationMode tlsMode = TlsRegistrationMode.IcpMultiView,
        IReadOnlyList<TlsSurveyTarget>? tlsTargets = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null)
    {
        return await Task.Run(
                () => Process(cloud, kind, lioMethod, slamMethod, tlsMode, tlsTargets, progress, ct, gpsTrack), ct)
            .ConfigureAwait(false);
    }

    public static PointCloudProcessingResult Process(
        PointCloudBuffer cloud,
        ScannerKind kind,
        LioMethodId lioMethod = LioMethodId.GeoAppHybrid,
        SlamMethodId slamMethod = SlamMethodId.PoseGraphBatch,
        TlsRegistrationMode tlsMode = TlsRegistrationMode.IcpMultiView,
        IReadOnlyList<TlsSurveyTarget>? tlsTargets = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null)
    {
        if (kind == ScannerKind.Auto)
            kind = DetectKind(cloud);

        PointCloudProgress.Report(progress, $"Tryb przetwarzania: {kind} · {PointCloudCompute.BackendName}", 0.02, "pipeline");
        var result = kind switch
        {
            ScannerKind.Tls => ProcessTls(cloud, slamMethod, tlsMode, tlsTargets, progress, ct),
            ScannerKind.Als => ProcessAls(cloud, slamMethod, progress, ct),
            _ => LioSlamPipeline.RunMls(cloud, lioMethod, slamMethod, progress, ct, gpsTrack)
        };
        return PublicationQaAttach.WithReports(result, cloud);
    }

    // --- public wrappers for LioSlamPipeline (same assembly helpers) ---

    public static List<PointCloudBuffer> SplitStationsPublic(PointCloudBuffer cloud, bool preferTime, int targetPoints) =>
        SplitIntoStations(cloud, preferTime, targetPoints);

    public static PointCloudIcp.RigidTransform ComposePublic(PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b) =>
        Compose(a, b);

    public static PointCloudBuffer MergeLocalMapPublic(
        PointCloudBuffer? map, PointCloudBuffer chunk, PointCloudIcp.RigidTransform pose, int keepMax, double voxel = 0.3) =>
        MergeLocalMap(map, chunk, pose, keepMax, voxel);

    public static void AppendTransformedPublic(PointCloudBuffer dest, PointCloudBuffer src, PointCloudIcp.RigidTransform pose, CancellationToken ct = default) =>
        AppendTransformed(dest, src, pose, ct);

    public static PointCloudBuffer TransformCopyPublic(PointCloudBuffer src, PointCloudIcp.RigidTransform pose) =>
        TransformCopy(src, pose);

    public static void TryLoopClosurePublic(
        List<TrajectoryPose> trajectory,
        int currentIndex,
        List<PointCloudBuffer> chunks,
        ref PointCloudIcp.RigidTransform abs,
        List<string> log,
        double radiusMeters = 5,
        bool allowReturnToStart = false) =>
        TryLoopClosure(trajectory, currentIndex, chunks, ref abs, log, radiusMeters, allowReturnToStart);

    public static ScannerKind DetectKind(PointCloudBuffer cloud)
    {
        if (cloud.HasTime && cloud.Count > 1000)
            return ScannerKind.Mls;

        var b = cloud.Bounds;
        if (!b.IsValid) return ScannerKind.Mls;
        double footprint = Math.Max(b.SizeX, b.SizeY);
        double height = b.SizeZ;
        // ALS: bardzo duży footprint i mała wysokość. TLS terenowy bywa > 200 m.
        if (footprint > 500 && height < footprint * 0.12)
            return ScannerKind.Als;
        // TLS: brak czasu GPS — także stanowiska terenowe o footprint > 80 m.
        if (height > 2)
            return ScannerKind.Tls;
        return ScannerKind.Mls;
    }

    /// <summary>
    /// TLS: stacje (klastrowe) → ICP multi-view i/lub wyrównanie na tarcze + opcjonalny SLAM.
    /// </summary>
    private static PointCloudProcessingResult ProcessTls(
        PointCloudBuffer cloud,
        SlamMethodId slamMethod,
        TlsRegistrationMode tlsMode,
        IReadOnlyList<TlsSurveyTarget>? tlsTargets,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct)
    {
        var log = new List<string>();
        var imported = NdtAndTlsRegistration.SplitStationsByImport(cloud);
        List<PointCloudBuffer> stations;
        if (imported.Count >= 2)
        {
            stations = imported;
            log.Add($"TLS: import wielu stanowisk po kanale Station ({stations.Count}) — bez cięcia klastrami.");
        }
        else
        {
            stations = SplitIntoStations(cloud, preferTime: false, targetPoints: 40_000);
            log.Add($"TLS: {stations.Count} stanowisk (klastry jednej chmury), tryb={tlsMode}");
        }
        log.Add(NdtAndTlsRegistration.HonestMetricName("GICP / point-to-plane"));
        log.Add("Kolejność TLS: zgrubne złożenie → ICP / point-to-plane.");
        PointCloudProgress.Report(progress, log[^1], 0.05, "tls");

        string identityNote = "";
        double identityNn = double.NaN;
        if (imported.Count >= 2 &&
            NdtAndTlsRegistration.StationsAlreadyAligned(stations, out identityNn, out identityNote))
        {
            log.Add(identityNote);
            var kept = MergeStationsIdentity(stations, cloud.Name, ct);
            var slamKeep = PipelineMethodCatalog.FindSlam(slamMethod);
            string summaryKeep =
                $"TLS identity: {stations.Count} stacji już w jednym układzie, NN≈{identityNn:F4} m · SLAM {slamKeep.ShortLabel}";
            log.Add(summaryKeep);
            PointCloudProgress.Report(progress, summaryKeep, 1, "tls");
            return new PointCloudProcessingResult
            {
                AlignedCloud = kept.Cloud,
                Trajectory = kept.Poses,
                ScannerKind = ScannerKind.Tls,
                Summary = summaryKeep,
                Rmse = identityNn,
                StationCount = stations.Count,
                LogLines = log,
                SlamMethod = slamMethod,
                SlamDisplayName = slamKeep.DisplayName
            };
        }
        if (!string.IsNullOrEmpty(identityNote))
            log.Add(identityNote);

        if (tlsMode is TlsRegistrationMode.Targets or TlsRegistrationMode.TargetsThenIcp)
        {
            if (tlsTargets is null || tlsTargets.Count < 3)
            {
                var detected = TlsDiskTargetDetector.DetectStations(stations);
                if (detected.Count >= 3)
                {
                    tlsTargets = detected;
                    log.Add($"TLS tarcze: wykryto {detected.Count} pomiarów tarcz na chmurze.");
                }
            }
            if (tlsTargets is null || tlsTargets.Count < 3)
            {
                log.Add("TLS tarcze: brak listy tarcz (≥3) — fallback ICP multi-view.");
            }
            else
            {
                bool polish = tlsMode == TlsRegistrationMode.TargetsThenIcp;
                var tgt = TlsTargetAligner.Align(stations, tlsTargets, polishWithIcp: polish, progress, ct);
                log.AddRange(tgt.LogLines);
                var slamOptT = PipelineMethodCatalog.FindSlam(slamMethod);
                string summaryT = $"{tgt.Summary} · SLAM {slamOptT.ShortLabel}";
                PointCloudProgress.Report(progress, summaryT, 1, "tls");
                return new PointCloudProcessingResult
                {
                    AlignedCloud = tgt.AlignedCloud,
                    Trajectory = tgt.StationPoses,
                    ScannerKind = ScannerKind.Tls,
                    Summary = summaryT,
                    Rmse = tgt.MeanTargetRmse,
                    StationCount = tgt.StationCount,
                    LogLines = log,
                    SlamMethod = slamMethod,
                    SlamDisplayName = slamOptT.DisplayName
                };
            }
        }

        var poses = new PointCloudIcp.RigidTransform[stations.Count];
        poses[0] = PointCloudIcp.RigidTransform.Identity;
        var trajectory = new List<TrajectoryPose> { poses[0].ToPose(0, "tls_0") };
        double rmseSum = 0;
        int rmseN = 0;

        for (int i = 1; i < stations.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double frac = 0.08 + 0.75 * (i / (double)Math.Max(1, stations.Count - 1));
            PointCloudProgress.Report(progress, $"TLS rejestracja stanowiska {i + 1}/{stations.Count}…", frac, "tls");
            // rejestruj do poprzedniego + do kotwicy (multi-view lite)
            PointCloudIcp.RigidTransform toPrev;
            if (tlsTargets is null || tlsTargets.Count < 3)
            {
                // Brak tarcz i ręcznego ustawienia: NDT / start globalny, potem ICP.
                toPrev = NdtAndTlsRegistration.AlignNdtThenIcp(stations[i], stations[i - 1]);
                log.Add($"TLS {i}: NDT→ICP start (brak tarcz).");
            }
            else
            {
                toPrev = PointCloudIcp.Align(stations[i], stations[i - 1], maxIterations: 25, voxelSize: 0.25,
                    multiScale: true, trimmed: true, huber: true);
            }
            var composed = Compose(poses[i - 1], toPrev);
            if (i > 1)
            {
                var toAnchorCloud = TransformCopy(stations[0], poses[0]);
                var toAnchor = PointCloudIcp.Align(TransformCopy(stations[i], composed), toAnchorCloud,
                    maxIterations: 10, voxelSize: 0.3,
                    multiScale: true, trimmed: true, huber: true);
                composed = Compose(composed, toAnchor);
            }

            // Fine + ultra polish vs previous station (Hillclimb E3/E4).
            if (toPrev.Rmse < 0.45)
            {
                var movedFine = TransformCopy(stations[i], composed);
                var prevCloud = TransformCopy(stations[i - 1], poses[i - 1]);
                var fine = PointCloudIcp.Align(movedFine, prevCloud, maxIterations: 12, voxelSize: 0.15,
                    multiScale: false, trimmed: true, huber: true);
                if (fine.Rmse <= toPrev.Rmse * 1.08)
                {
                    composed = Compose(composed, fine);
                    log.Add($"TLS {i}: fine polish RMSE={fine.Rmse:F3} m");
                    var movedUltra = TransformCopy(stations[i], composed);
                    var ultra = PointCloudIcp.Align(movedUltra, prevCloud, maxIterations: 8, voxelSize: 0.10,
                        multiScale: false, trimmed: true, huber: true, normalConsistency: true);
                    if (ultra.Rmse <= fine.Rmse * 1.05)
                    {
                        composed = Compose(composed, ultra);
                        log.Add($"TLS {i}: ultra polish RMSE={ultra.Rmse:F3} m");
                        var movedMicro = TransformCopy(stations[i], composed);
                        var micro = PointCloudIcp.Align(movedMicro, prevCloud, maxIterations: 6, voxelSize: 0.08,
                            multiScale: false, trimmed: true, huber: true, normalConsistency: true);
                        if (micro.Rmse <= ultra.Rmse * 1.04)
                        {
                            composed = Compose(composed, micro);
                            log.Add($"TLS {i}: micro polish RMSE={micro.Rmse:F3} m");
                        }
                    }
                }
            }

            poses[i] = composed;
            trajectory.Add(composed.ToPose(i, $"tls_{i}"));
            if (double.IsFinite(toPrev.Rmse))
            {
                rmseSum += toPrev.Rmse;
                rmseN++;
            }
            log.Add($"TLS {i}: ICP RMSE={(double.IsFinite(toPrev.Rmse) ? toPrev.Rmse.ToString("F3") : "FAIL")} m, iter={toPrev.Iterations}");
        }

        var slamOpt = PipelineMethodCatalog.FindSlam(slamMethod);
        log.Add($"SLAM (TLS): {slamOpt.DisplayName}");
        if (slamMethod is not SlamMethodId.None and not SlamMethodId.SoftProximityLoops)
        {
            var poseList = poses.ToList();
            // reuse MLS slam helpers on TLS stations
            if (slamMethod == SlamMethodId.GlobalIcpRefine ||
                slamMethod == SlamMethodId.PoseGraphBatch ||
                slamMethod == SlamMethodId.SessionRefineStyle ||
                slamMethod == SlamMethodId.HierarchicalMultiView)
            {
                PointCloudProgress.Report(progress, "TLS: dopracowanie SLAM…", 0.88, "tls");
                for (int i = 0; i < poseList.Count; i++)
                {
                    var abs = poseList[i];
                    TryLoopClosure(trajectory, i, stations, ref abs, log, 8);
                    poseList[i] = abs;
                    poses[i] = abs;
                }
            }
        }

        var refined = NdtAndTlsRegistration.MultiViewRefine(stations, poses);
        for (int i = 0; i < refined.Count; i++)
        {
            poses[i] = refined[i];
            if (i < trajectory.Count)
                trajectory[i] = poses[i].ToPose(i, $"tls_{i}");
        }
        log.Add("TLS: wyrównanie wielowidokowe po łańcuchu par (błąd pierwszej pary nie kumuluje się w ciemno).");

        PointCloudProgress.Report(progress, "TLS: składanie chmury (CPU Parallel)…", 0.92, "tls");
        var world = new PointCloudBuffer { Name = cloud.Name + "_tls", ScannerKind = ScannerKind.Tls };
        for (int i = 0; i < stations.Count; i++)
        {
            int start = world.Count;
            AppendTransformed(world, stations[i], poses[i], ct);
            world.FillStationRange(start, world.Count, (ushort)i);
        }
        world.Trim();
        world.RecalculateBounds();

        string rmseText = rmseN > 0 ? (rmseSum / rmseN).ToString("F3") : "FAIL";
        string summary =
            $"TLS multi-view + {slamOpt.ShortLabel}: {stations.Count} stacji, RMSE≈{rmseText} m";
        log.Add(summary);
        PointCloudProgress.Report(progress, summary, 1, "tls");
        return new PointCloudProcessingResult
        {
            AlignedCloud = world,
            Trajectory = trajectory,
            ScannerKind = ScannerKind.Tls,
            Summary = summary,
            Rmse = rmseN > 0 ? rmseSum / rmseN : double.NaN,
            StationCount = stations.Count,
            LogLines = log,
            SlamMethod = slamMethod,
            SlamDisplayName = slamOpt.DisplayName
        };
    }

    /// <summary>
    /// ALS: paski lotu (wzdłuż X lub Y) → dopasowanie overlapów (przesunięcie + ICP).
    /// </summary>
    private static PointCloudProcessingResult ProcessAls(
        PointCloudBuffer cloud, SlamMethodId slamMethod, IProgress<PointCloudJobProgress>? progress, CancellationToken ct)
    {
        var log = new List<string>();
        List<PointCloudBuffer> strips;
        var byMeta = NdtAndTlsRegistration.SplitStationsByImport(cloud);
        if (byMeta.Count >= 2)
        {
            strips = byMeta;
            log.Add($"ALS: {strips.Count} pasów z metadanych (id pasa) — bez zgadywania.");
            log.Add(VehicleAlsUasQa.AlsModeNote(hasStripsAndTrajectory: true));
        }
        else
        {
            strips = SplitAlsStrips(cloud, stripCount: Math.Clamp(cloud.Count / 30_000, 2, 12));
            log.Add($"ALS: {strips.Count} pasów wyciętych geometrycznie (tryb B — chmura złożona).");
            log.Add(VehicleAlsUasQa.AlsModeNote(hasStripsAndTrajectory: false));
        }
        PointCloudProgress.Report(progress, log[^1], 0.05, "als");

        var poses = new PointCloudIcp.RigidTransform[strips.Count];
        poses[0] = PointCloudIcp.RigidTransform.Identity;
        var trajectory = new List<TrajectoryPose> { poses[0].ToPose(0, "als_0") };
        double rmseSum = 0;
        int rmseN = 0;

        for (int i = 1; i < strips.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double frac = 0.08 + 0.75 * (i / (double)Math.Max(1, strips.Count - 1));
            PointCloudProgress.Report(progress, $"ALS strip matching {i + 1}/{strips.Count}…", frac, "als");
            // gruby offset wysokości z mediany Z w overlapie
            double dz = EstimateVerticalOffset(strips[i - 1], strips[i]);
            var pre = new PointCloudIcp.RigidTransform { Tz = dz };
            var moved = TransformCopy(strips[i], pre);
            var refine = PointCloudIcp.Align(moved, strips[i - 1], maxIterations: 12, voxelSize: 1.0, pointToPlane: true, maxSamples: 3000,
                multiScale: true, trimmed: true, huber: true);
            // Fine-voxel catch-up then ground ΔZ polish (Hillclimb G2 path).
            var midPose = Compose(pre, refine);
            var movedFine = TransformCopy(strips[i], midPose);
            var fine = PointCloudIcp.Align(movedFine, strips[i - 1], maxIterations: 10, voxelSize: 0.55, pointToPlane: true, maxSamples: 3500,
                multiScale: false, trimmed: true, huber: true, normalConsistency: true);
            if (fine.Rmse <= refine.Rmse * 1.10)
            {
                refine = Compose(refine, fine);
                log.Add($"ALS pas {i}: fine polish RMSE={fine.Rmse:F3} m");
            }
            var afterIcp = TransformCopy(moved, refine);
            afterIcp.RecalculateBounds();
            strips[i - 1].RecalculateBounds();
            double dzGround = EstimateGroundVerticalOffset(strips[i - 1], afterIcp);
            if (Math.Abs(dzGround) > 0.02 && refine.Rmse > 0.08)
            {
                // Soft-damp after clamp — raw ground ΔZ often saturates ±1.25 and overshoots (G2).
                dzGround = Math.Clamp(dzGround, -1.25, 1.25) * 0.76;
                refine = Compose(refine, new PointCloudIcp.RigidTransform { Tz = dzGround });
                log.Add($"ALS pas {i}: ground ΔZ polish {dzGround:+0.00;-0.00} m");
            }
            poses[i] = Compose(Compose(poses[i - 1], pre), refine);
            trajectory.Add(poses[i].ToPose(i, $"als_{i}"));
            if (double.IsFinite(refine.Rmse))
            {
                rmseSum += refine.Rmse;
                rmseN++;
            }
            log.Add($"ALS pas {i}: ΔZ≈{dz:F2} m, RMSE={(double.IsFinite(refine.Rmse) ? refine.Rmse.ToString("F3") : "FAIL")} m");
            var ov = VehicleAlsUasQa.OverlapStats(strips[i - 1], afterIcp);
            log.Add(ov.Summary);
            log.Add(VehicleAlsUasQa.DensityMapBeforeDsm(strips[i]));
        }

        var slamOpt = PipelineMethodCatalog.FindSlam(slamMethod);
        log.Add($"SLAM (ALS): {slamOpt.DisplayName}");
        if (slamMethod is SlamMethodId.PoseGraphBatch or SlamMethodId.SessionRefineStyle or SlamMethodId.GlobalIcpRefine)
        {
            PointCloudProgress.Report(progress, "ALS: dopracowanie pasów (SLAM)…", 0.88, "als");
            for (int i = 0; i < strips.Count; i++)
            {
                var abs = poses[i];
                TryLoopClosure(trajectory, i, strips, ref abs, log, 15);
                poses[i] = abs;
            }
        }

        PointCloudProgress.Report(progress, "ALS: składanie chmury (CPU Parallel)…", 0.92, "als");
        var world = new PointCloudBuffer { Name = cloud.Name + "_als", ScannerKind = ScannerKind.Als };
        for (int i = 0; i < strips.Count; i++)
            AppendTransformed(world, strips[i], poses[i], ct);
        world.Trim();
        world.RecalculateBounds();

        string summary =
            $"ALS strip match + {slamOpt.ShortLabel}: {strips.Count} pasów, RMSE≈{(rmseN > 0 ? rmseSum / rmseN : 0):F3} m";
        log.Add(summary);
        PointCloudProgress.Report(progress, summary, 1, "als");
        return new PointCloudProcessingResult
        {
            AlignedCloud = world,
            Trajectory = trajectory,
            ScannerKind = ScannerKind.Als,
            Summary = summary,
            Rmse = rmseN > 0 ? rmseSum / rmseN : 0,
            StationCount = strips.Count,
            LogLines = log,
            SlamMethod = slamMethod,
            SlamDisplayName = slamOpt.DisplayName
        };
    }

    private static List<PointCloudBuffer> SplitIntoStations(PointCloudBuffer cloud, bool preferTime, int targetPoints)
    {
        var list = new List<PointCloudBuffer>();
        int n = cloud.Count;
        if (n == 0) return list;

        if (preferTime && cloud.HasTime && cloud.Time is not null)
        {
            double t0 = cloud.Time[0];
            double t1 = cloud.Time[n - 1];
            if (t1 > t0)
            {
                int windows = Math.Max(2, n / Math.Max(1, targetPoints));
                double dt = (t1 - t0) / windows;
                for (int w = 0; w < windows; w++)
                {
                    double a = t0 + w * dt;
                    double b = t0 + (w + 1) * dt + 1e-9;
                    var part = new PointCloudBuffer { Name = $"{cloud.Name}_t{w}", ScannerKind = cloud.ScannerKind };
                    part.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
                    for (int i = 0; i < n; i++)
                    {
                        double t = cloud.Time[i];
                        if (t < a || t >= b) continue;
                        part.AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i], t);
                    }
                    if (part.Count > 50)
                    {
                        part.Trim();
                        list.Add(part);
                    }
                }
                if (list.Count >= 2) return list;
            }
        }

        // przestrzennie wzdłuż najdłuższej osi XY
        bool alongX = cloud.Bounds.SizeX >= cloud.Bounds.SizeY;
        var order = Enumerable.Range(0, n).ToArray();
        Array.Sort(order, (ia, ib) =>
        {
            float va = alongX ? cloud.X[ia] : cloud.Y[ia];
            float vb = alongX ? cloud.X[ib] : cloud.Y[ib];
            return va.CompareTo(vb);
        });

        int stations = Math.Max(2, n / Math.Max(1, targetPoints));
        int per = (n + stations - 1) / stations;
        for (int s = 0; s < stations; s++)
        {
            var part = new PointCloudBuffer { Name = $"{cloud.Name}_s{s}", ScannerKind = cloud.ScannerKind };
            part.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
            int start = s * per;
            int end = Math.Min(n, start + per);
            for (int k = start; k < end; k++)
            {
                int i = order[k];
                part.AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i],
                    cloud.HasTime ? cloud.Time![i] : null);
            }
            if (part.Count > 50)
            {
                part.Trim();
                list.Add(part);
            }
        }

        return list.Count > 0 ? list : [cloud];
    }

    private static List<PointCloudBuffer> SplitAlsStrips(PointCloudBuffer cloud, int stripCount)
    {
        stripCount = Math.Max(2, stripCount);
        bool alongX = cloud.Bounds.SizeX >= cloud.Bounds.SizeY;
        float min = alongX ? (float)(cloud.Bounds.MinX - cloud.OriginX) : (float)(cloud.Bounds.MinY - cloud.OriginY);
        float max = alongX ? (float)(cloud.Bounds.MaxX - cloud.OriginX) : (float)(cloud.Bounds.MaxY - cloud.OriginY);
        float span = Math.Max(1e-3f, max - min);
        var strips = new List<PointCloudBuffer>();
        for (int s = 0; s < stripCount; s++)
            strips.Add(new PointCloudBuffer
            {
                Name = $"{cloud.Name}_strip{s}",
                ScannerKind = ScannerKind.Als
            });
        foreach (var s in strips)
            s.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);

        for (int i = 0; i < cloud.Count; i++)
        {
            float v = alongX ? cloud.X[i] : cloud.Y[i];
            int idx = Math.Clamp((int)((v - min) / span * stripCount), 0, stripCount - 1);
            strips[idx].AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i]);
        }

        return strips.Where(s => s.Count > 100).Select(s => { s.Trim(); return s; }).ToList();
    }

    private static double EstimateVerticalOffset(PointCloudBuffer a, PointCloudBuffer b)
    {
        // mediana Z w overlapie AABB
        var ba = a.Bounds;
        var bb = b.Bounds;
        if (!ba.Intersects(bb)) return 0;
        var za = new List<float>();
        var zb = new List<float>();
        for (int i = 0; i < a.Count; i += Math.Max(1, a.Count / 5000))
        {
            double x = a.OriginX + a.X[i], y = a.OriginY + a.Y[i];
            if (x >= bb.MinX && x <= bb.MaxX && y >= bb.MinY && y <= bb.MaxY)
                za.Add(a.Z[i]);
        }
        for (int i = 0; i < b.Count; i += Math.Max(1, b.Count / 5000))
        {
            double x = b.OriginX + b.X[i], y = b.OriginY + b.Y[i];
            if (x >= ba.MinX && x <= ba.MaxX && y >= ba.MinY && y <= ba.MaxY)
                zb.Add(b.Z[i]);
        }
        if (za.Count < 10 || zb.Count < 10) return 0;
        za.Sort();
        zb.Sort();
        return za[za.Count / 2] - zb[zb.Count / 2];
    }

    /// <summary>
    /// Mediana ΔZ tylko na dolnych ~35% punktów (grunt) w overlapie XY — mniej wrażliwe na canopy.
    /// </summary>
    public static double EstimateGroundVerticalOffset(PointCloudBuffer reference, PointCloudBuffer moving) =>
        EstimateGroundAxisOffset(reference, moving, axis: 2);

    /// <summary>
    /// Mediana offsetu na gruncie: axis 0=X, 1=Y, 2=Z. Grunt = dolne 35% Z w overlapie.
    /// </summary>
    public static double EstimateGroundAxisOffset(PointCloudBuffer reference, PointCloudBuffer moving, int axis)
    {
        var br = reference.Bounds;
        var bm = moving.Bounds;
        if (!br.Intersects(bm)) return 0;

        var zrAll = new List<float>(2048);
        var zmAll = new List<float>(2048);
        var xr = new List<(float x, float y, float z)>(2048);
        var xm = new List<(float x, float y, float z)>(2048);
        int stepR = Math.Max(1, reference.Count / 6000);
        int stepM = Math.Max(1, moving.Count / 6000);
        for (int i = 0; i < reference.Count; i += stepR)
        {
            float x = (float)(reference.OriginX + reference.X[i]);
            float y = (float)(reference.OriginY + reference.Y[i]);
            float z = reference.Z[i];
            if (x >= bm.MinX && x <= bm.MaxX && y >= bm.MinY && y <= bm.MaxY)
            {
                zrAll.Add(z);
                xr.Add((x, y, z));
            }
        }
        for (int i = 0; i < moving.Count; i += stepM)
        {
            float x = (float)(moving.OriginX + moving.X[i]);
            float y = (float)(moving.OriginY + moving.Y[i]);
            float z = moving.Z[i];
            if (x >= br.MinX && x <= br.MaxX && y >= br.MinY && y <= br.MaxY)
            {
                zmAll.Add(z);
                xm.Add((x, y, z));
            }
        }
        if (zrAll.Count < 20 || zmAll.Count < 20) return 0;
        zrAll.Sort();
        zmAll.Sort();
        float zCutR = zrAll[(int)(zrAll.Count * 0.35)];
        float zCutM = zmAll[(int)(zmAll.Count * 0.35)];

        var vr = new List<float>(xr.Count / 2);
        var vm = new List<float>(xm.Count / 2);
        foreach (var p in xr)
        {
            if (p.z > zCutR) continue;
            vr.Add(axis == 0 ? p.x : axis == 1 ? p.y : p.z);
        }
        foreach (var p in xm)
        {
            if (p.z > zCutM) continue;
            vm.Add(axis == 0 ? p.x : axis == 1 ? p.y : p.z);
        }
        if (vr.Count < 10 || vm.Count < 10) return 0;
        vr.Sort();
        vm.Sort();
        return vr[vr.Count / 2] - vm[vm.Count / 2];
    }

    private static void TryLoopClosure(
        List<TrajectoryPose> trajectory,
        int currentIndex,
        List<PointCloudBuffer> chunks,
        ref PointCloudIcp.RigidTransform abs,
        List<string> log,
        double radiusMeters = 5,
        bool allowReturnToStart = false)
    {
        if (currentIndex < 0 || currentIndex >= trajectory.Count || currentIndex >= chunks.Count) return;
        var cur = trajectory[currentIndex];
        double r2 = radiusMeters * radiusMeters;
        int n = trajectory.Count;
        // GEO-227: return-to-start ONLY in the last quarter when ★/Auto asks for it.
        // Mid-route allowReturnToStart was soft-pulling outbound poses toward pose 0
        // whenever |Δ| < radius (12–22 m) → L capped ~275 m blob on 0193.
        bool returnWindow = allowReturnToStart && LioSlamPipeline.IsReturnToStartWindow(currentIndex, n);
        int jMin;
        if (returnWindow)
        {
            jMin = 0; // may close first↔last
        }
        else
        {
            // Outbound / open: never match the opening segment; prefer recent history + mid loops.
            int startGuard = Math.Max(8, n / 12);
            int recentFloor = Math.Max(0, currentIndex - Math.Clamp(Math.Max(currentIndex / 2, 24), 24, 96));
            jMin = Math.Max(startGuard, recentFloor);
            if (jMin >= currentIndex - 5)
                jMin = Math.Max(0, currentIndex - 6);
        }
        for (int j = jMin; j < currentIndex - 5; j++)
        {
            var prev = trajectory[j];
            double dx = cur.X - prev.X, dy = cur.Y - prev.Y, dz = cur.Z - prev.Z;
            if (dx * dx + dy * dy + dz * dz > r2) continue;
            // A nearby pose a few windows back is the same corridor, not a revisit.
            double pathBetween = 0;
            for (int k = j + 1; k <= currentIndex; k++)
            {
                double px = trajectory[k].X - trajectory[k - 1].X;
                double py = trajectory[k].Y - trajectory[k - 1].Y;
                double pz = trajectory[k].Z - trajectory[k - 1].Z;
                pathBetween += Math.Sqrt(px * px + py * py + pz * pz);
            }
            double gap = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (pathBetween < Math.Max(16.0, gap * 2.2)) continue;
            // Duży skok ΔZ przy LC zwykle = degeneracja / zły match (warstwy w pionie).
            if (Math.Abs(dz) > Math.Max(2.5, radiusMeters * 0.35)) continue;

            // World-frame ICP: transform both chunks by their poses, then refine current → past.
            var curWorld = TransformCopy(chunks[currentIndex], abs);
            var pastWorld = TransformCopy(chunks[j],
                PointCloudIcp.RigidTransform.FromYawPitchRoll(prev.Yaw, prev.Pitch, prev.Roll, prev.X, prev.Y, prev.Z));
            var corr = PointCloudIcp.Align(
                curWorld, pastWorld,
                maxIterations: 14, voxelSize: 0.40, pointToPlane: true, maxSamples: 3200,
                multiScale: true, trimmed: true, huber: true, normalConsistency: true);
            // Inf/NaN = brak korespondencji; ~0 + zerowy Δ = degeneracja (wcześniej mylone z perfect match).
            // Próg 0.50 zabijał LC przy typowym mean ICP ≈0.51 m (0193-like) — pętla nigdy nie domykała.
            // Zamknięta pętla (tylko w oknie powrotu): luźniej (0.85); outbound: 0.68.
            double maxLcRmse = returnWindow ? 0.85 : 0.68;
            if (!double.IsFinite(corr.Rmse) || corr.Rmse > maxLcRmse) continue;

            double jump = Math.Abs(corr.Tx) + Math.Abs(corr.Ty) + Math.Abs(corr.Tz)
                          + 2.0 * (Math.Abs(corr.Yaw) + Math.Abs(corr.Pitch) + Math.Abs(corr.Roll));
            double maxJump = returnWindow ? 5.0 : 3.5;
            if (jump > maxJump) continue;
            if (jump < 1e-6 && corr.Rmse < 1e-6) continue;

            // Soft-pull toward matched past pose: stronger when ICP RMSE is low; also blend yaw.
            // Outbound: weaker position pull (ICP refine only) — avoid sucking traj into a blob.
            double pull = returnWindow
                ? Math.Clamp(0.55 - 0.35 * corr.Rmse, 0.22, 0.52)
                : Math.Clamp(0.28 - 0.22 * corr.Rmse, 0.08, 0.22);
            double alpha = Math.Clamp(0.42 - 0.25 * corr.Rmse, 0.20, 0.40);
            double yawPull = pull * (returnWindow ? 0.45 : 0.25);
            var softIcp = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                corr.Yaw * alpha, corr.Pitch * alpha, corr.Roll * alpha,
                corr.Tx * alpha, corr.Ty * alpha, corr.Tz * alpha);
            // Chunks are already in the world frame, so the ICP correction is a left multiplier.
            abs = Compose(softIcp, abs);
            abs = new PointCloudIcp.RigidTransform
            {
                Tx = abs.Tx * (1 - pull) + prev.X * pull,
                Ty = abs.Ty * (1 - pull) + prev.Y * pull,
                Tz = abs.Tz * (1 - pull) + prev.Z * pull,
                Yaw = abs.Yaw * (1 - yawPull) + prev.Yaw * yawPull,
                Pitch = abs.Pitch,
                Roll = abs.Roll,
                Rmse = corr.Rmse,
                Iterations = corr.Iterations
            };
            trajectory[currentIndex] = abs.ToPose(cur.Time, cur.Label + "_lc");
            log.Add($"Loop closure: pose {currentIndex} ↔ {j}, RMSE={corr.Rmse:F3}, |Δicp|={jump:F3}" +
                    (returnWindow ? " (return-window)" : ""));
            break;
        }
    }

    private static PointCloudBuffer MergeLocalMap(
        PointCloudBuffer? map, PointCloudBuffer chunk, PointCloudIcp.RigidTransform pose, int keepMax, double voxel = 0.3)
    {
        var transformed = TransformCopy(chunk, pose);
        if (map is null) return PointCloudIcp.VoxelDownsample(transformed, Math.Max(0.1, voxel * 0.85), keepMax);
        var merged = new PointCloudBuffer { Name = "local_map", ScannerKind = chunk.ScannerKind };
        merged.SetOrigin(map.OriginX, map.OriginY, map.OriginZ);
        for (int i = 0; i < map.Count; i++)
            merged.AddWorldPoint(map.OriginX + map.X[i], map.OriginY + map.Y[i], map.OriginZ + map.Z[i], map.Intensity[i], map.R[i], map.G[i], map.B[i]);
        for (int i = 0; i < transformed.Count; i++)
            merged.AddWorldPoint(transformed.OriginX + transformed.X[i], transformed.OriginY + transformed.Y[i], transformed.OriginZ + transformed.Z[i],
                transformed.Intensity[i], transformed.R[i], transformed.G[i], transformed.B[i]);
        return PointCloudIcp.VoxelDownsample(merged, Math.Max(0.1, voxel), keepMax);
    }

    private static (PointCloudBuffer Cloud, List<TrajectoryPose> Poses) MergeStationsIdentity(
        IReadOnlyList<PointCloudBuffer> stations, string name, CancellationToken ct)
    {
        var world = new PointCloudBuffer { Name = name + "_tls", ScannerKind = ScannerKind.Tls };
        var poses = new List<TrajectoryPose>(stations.Count);
        var identity = PointCloudIcp.RigidTransform.Identity;
        for (int i = 0; i < stations.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            int start = world.Count;
            AppendTransformed(world, stations[i], identity, ct);
            world.FillStationRange(start, world.Count, (ushort)i);
            poses.Add(identity.ToPose(i, $"tls_id_{i}"));
        }
        world.Trim();
        world.RecalculateBounds();
        return (world, poses);
    }

    private static void AppendTransformed(
        PointCloudBuffer dest, PointCloudBuffer src, PointCloudIcp.RigidTransform pose, CancellationToken ct = default)
    {
        // CPU Parallel — patrz PointCloudCompute (GPU odłożone celowo); zachowuje klasyfikację.
        PointCloudCompute.AppendTransformedParallel(dest, src, pose, ct);
    }

    private static PointCloudBuffer TransformCopy(PointCloudBuffer src, PointCloudIcp.RigidTransform pose, CancellationToken ct = default)
    {
        var dest = new PointCloudBuffer { Name = src.Name + "_tf", ScannerKind = src.ScannerKind };
        AppendTransformed(dest, src, pose, ct);
        dest.Trim();
        return dest;
    }

    private static PointCloudIcp.RigidTransform Compose(PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b)
    {
        // Result = a ∘ b  (apply b first in local, then a). Prefer exact R when available.
        if (a.HasMatrix || b.HasMatrix)
        {
            var am = a.HasMatrix ? a : PointCloudIcp.RigidTransform.FromYawPitchRoll(
                a.Yaw, a.Pitch, a.Roll, a.Tx, a.Ty, a.Tz);
            var bm = b.HasMatrix ? b : PointCloudIcp.RigidTransform.FromYawPitchRoll(
                b.Yaw, b.Pitch, b.Roll, b.Tx, b.Ty, b.Tz);
            // R = Ra * Rb, t = Ra * tb + ta
            double r00 = am.R00 * bm.R00 + am.R01 * bm.R10 + am.R02 * bm.R20;
            double r01 = am.R00 * bm.R01 + am.R01 * bm.R11 + am.R02 * bm.R21;
            double r02 = am.R00 * bm.R02 + am.R01 * bm.R12 + am.R02 * bm.R22;
            double r10 = am.R10 * bm.R00 + am.R11 * bm.R10 + am.R12 * bm.R20;
            double r11 = am.R10 * bm.R01 + am.R11 * bm.R11 + am.R12 * bm.R21;
            double r12 = am.R10 * bm.R02 + am.R11 * bm.R12 + am.R12 * bm.R22;
            double r20 = am.R20 * bm.R00 + am.R21 * bm.R10 + am.R22 * bm.R20;
            double r21 = am.R20 * bm.R01 + am.R21 * bm.R11 + am.R22 * bm.R21;
            double r22 = am.R20 * bm.R02 + am.R21 * bm.R12 + am.R22 * bm.R22;
            double tx = am.R00 * bm.Tx + am.R01 * bm.Ty + am.R02 * bm.Tz + am.Tx;
            double ty = am.R10 * bm.Tx + am.R11 * bm.Ty + am.R12 * bm.Tz + am.Ty;
            double tz = am.R20 * bm.Tx + am.R21 * bm.Ty + am.R22 * bm.Tz + am.Tz;
            return PointCloudIcp.RigidTransform.FromMatrixRows(
                new[] { r00, r01, r02, tx },
                new[] { r10, r11, r12, ty },
                new[] { r20, r21, r22, tz }) with
            {
                Rmse = Math.Max(a.Rmse, b.Rmse),
                Iterations = a.Iterations + b.Iterations
            };
        }

        // Euler fallback (small-angle LIO deltas)
        a.Apply(b.Tx, b.Ty, b.Tz, out double etx, out double ety, out double etz);
        return PointCloudIcp.RigidTransform.FromYawPitchRoll(
            a.Yaw + b.Yaw, a.Pitch + b.Pitch, a.Roll + b.Roll, etx, ety, etz) with
        {
            Rmse = Math.Max(a.Rmse, b.Rmse),
            Iterations = a.Iterations + b.Iterations
        };
    }
}
