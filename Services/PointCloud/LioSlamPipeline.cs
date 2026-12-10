using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Wspólny runner LIO + SLAM dla MLS (i opcjonalnie TLS/ALS).
/// Wybór metody zmienia profil ICP / mapę / pętle — bez wpinania zewnętrznych binarek 1:1.
/// </summary>
public static class LioSlamPipeline
{
    public static PointCloudProcessingResult RunMls(
        PointCloudBuffer cloud,
        LioMethodId lioId,
        SlamMethodId slamId,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null)
    {
        var lioOpt = PipelineMethodCatalog.FindLio(lioId);
        var slamOpt = PipelineMethodCatalog.FindSlam(slamId);
        var profile = LioOdometryProfile.For(lioId);
        var log = new List<string>
        {
            $"LIO: {lioOpt.DisplayName}",
            $"SLAM: {slamOpt.DisplayName}"
        };
        PointCloudProgress.Report(progress, log[0], 0.03, "mls");
        PointCloudProgress.Report(progress, log[1], 0.04, "mls");

        var chunks = PointCloudProcessingPipeline.SplitStationsPublic(cloud, preferTime: true, profile.TargetChunkPoints);
        log.Add($"Okna odometrii: {chunks.Count}");
        PointCloudProgress.Report(progress, log[^1], 0.06, "mls");

        var trajectory = new List<TrajectoryPose>(chunks.Count);
        var world = new PointCloudBuffer { Name = cloud.Name + "_mls", ScannerKind = ScannerKind.Mls };
        PointCloudBuffer? localMap = null;
        PointCloudBuffer? prevChunk = null;
        var abs = PointCloudIcp.RigidTransform.Identity;
        var poseList = new List<PointCloudIcp.RigidTransform>(chunks.Count);
        double rmseSum = 0;
        int rmseN = 0;
        int rmseFailN = 0;

        for (int i = 0; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double frac = 0.08 + 0.62 * ((i + 1) / (double)Math.Max(1, chunks.Count));
            double rem = JobEtaManual.Assemble.RemainingOdom(i + 1, chunks.Count)
                         + JobEtaManual.Assemble.RemainingAfterOdom(chunks.Count, slamId);
            PointCloudProgress.Report(progress, $"LIO {lioOpt.ShortLabel}: okno {i + 1}/{chunks.Count}…", frac, "mls", rem);

            var chunk = chunks[i];
            var delta = EstimateDelta(chunk, prevChunk, localMap, profile, abs, i);
            bool deltaOk = i == 0 || double.IsFinite(delta.Rmse);

            if (i > 0)
            {
                if (!deltaOk)
                {
                    // Inf/NaN = brak korespondencji. Nie wliczaj do średniej i nie aplikuj „refine”
                    // (ContinuousTimeSplit potrafił złożyć Inf+finite → ruch z etykietą Inf).
                    rmseFailN++;
                    log.Add($"LIO okno {i}: ICP FAIL (RMSE non-finite) — Identity, bez LC.");
                    delta = PointCloudIcp.RigidTransform.Identity;
                }
                else
                {
                    rmseSum += delta.Rmse;
                    rmseN++;
                }
            }

            abs = PointCloudProcessingPipeline.ComposePublic(abs, delta);
            poseList.Add(abs);
            double time = cloud.HasTime && chunk.HasTime && chunk.Count > 0 ? chunk.Time![0] : i;
            trajectory.Add(abs.ToPose(time, $"mls_{i}_{lioOpt.ShortLabel}"));

            if (profile.ScanToMap || localMap is null)
                localMap = PointCloudProcessingPipeline.MergeLocalMapPublic(localMap, chunk, abs, profile.LocalMapMaxPoints, profile.LocalMapVoxel);
            prevChunk = chunk;

            // Online LC tylko przy zdrowym kroku — Inf→Identity zbija pozycje w (0,0) i LC warpuje mapę.
            int tried = rmseN + rmseFailN;
            bool odomHealthyEnough = rmseFailN == 0 || (tried >= 3 && rmseFailN * 3 < tried);
            if (i > 8 && deltaOk && odomHealthyEnough && UsesOnlineLoops(slamId))
            {
                PointCloudProcessingPipeline.TryLoopClosurePublic(trajectory, i, chunks, ref abs, log, radiusMeters: 5);
                poseList[^1] = abs;
            }
        }

        int odomTried = rmseN + rmseFailN;
        // ≥1/3 FAIL albo same FAIL → nie ruszaj global refine / hierarchii / Laplace (Hybrid★, HDM*, Leica*).
        bool odomBroken = odomTried > 0 && (rmseN == 0 || rmseFailN * 3 >= odomTried);
        if (odomBroken)
        {
            log.Add(
                $"SLAM pominięty: odometria ICP FAIL {rmseFailN}/{odomTried} (Inf/NaN) — " +
                "bez global refine / LC batch (zachowuję trajektorię odometrii).");
        }
        else
        {
            ApplySlam(slamId, chunks, poseList, trajectory, log, progress, ct, gpsTrack);
        }

        PointCloudProgress.Report(progress, "MLS: składanie chmury (CPU Parallel)…", 0.92, "mls");
        world = new PointCloudBuffer { Name = cloud.Name + "_mls", ScannerKind = ScannerKind.Mls };
        for (int i = 0; i < chunks.Count; i++)
            PointCloudProcessingPipeline.AppendTransformedPublic(world, chunks[i], poseList[i], ct);
        world.Trim();
        world.RecalculateBounds();

        // synchronizuj trajectory z finalnymi pozami
        for (int i = 0; i < poseList.Count; i++)
        {
            var t = trajectory[i];
            trajectory[i] = poseList[i].ToPose(t.Time, t.Label);
        }

        // Nigdy nie raportuj RMSE=∞ / pustego „RMSE= m” — tylko skończona średnia albo FAIL.
        double rmse = rmseN > 0 ? rmseSum / rmseN : double.NaN;
        string rmseText = FormatRmseText(rmse, rmseFailN, odomTried);
        string summary =
            $"MLS · {lioOpt.ShortLabel} + {slamOpt.ShortLabel}: {chunks.Count} pose, RMSE={rmseText}, pkt={world.Count}" +
            (odomBroken ? " · refine OFF" : "") +
            (lioOpt.IsRecommended && slamOpt.IsRecommended ? " · ★ zestaw zalecany" : "");
        log.Add(summary);
        PointCloudProgress.Report(progress, summary, 1, "mls");

        return new PointCloudProcessingResult
        {
            AlignedCloud = world,
            Trajectory = trajectory,
            ScannerKind = ScannerKind.Mls,
            Summary = summary,
            Rmse = rmse,
            StationCount = chunks.Count,
            LogLines = log,
            LioMethod = lioId,
            SlamMethod = slamId,
            LioDisplayName = lioOpt.DisplayName,
            SlamDisplayName = slamOpt.DisplayName,
            RefineRejected = odomBroken
        };
    }

    /// <summary>Tekst RMSE do UI — bez ∞ / Inf (Avalonia czasem renderuje „RMSE= m”).</summary>
    public static string FormatRmseText(double rmse, int failN = 0, int triedN = 0)
    {
        if (double.IsFinite(rmse))
            return failN > 0 ? $"{rmse:F3} m ({failN}/{Math.Max(triedN, failN)} FAIL)" : $"{rmse:F3} m";
        return failN > 0 || triedN > 0 ? $"FAIL ({failN}/{Math.Max(triedN, failN)})" : "FAIL";
    }

    private static PointCloudIcp.RigidTransform EstimateDelta(
        PointCloudBuffer chunk,
        PointCloudBuffer? prevChunk,
        PointCloudBuffer? localMap,
        LioOdometryProfile profile,
        PointCloudIcp.RigidTransform currentAbs,
        int index)
    {
        if (index == 0)
            return PointCloudIcp.RigidTransform.Identity;

        double voxel = profile.VoxelSize;
        if (profile.AdaptiveVoxel && prevChunk is not null)
        {
            // większy ruch → nieco grubszy voxel (stabilność), mały ruch → gęstszy
            double motion = Math.Abs(currentAbs.Tx) + Math.Abs(currentAbs.Ty); // rough scale
            voxel = Math.Clamp(profile.VoxelSize * (0.85 + Math.Min(0.5, motion * 0.002)), 0.15, 1.2);
        }

        PointCloudIcp.RigidTransform raw;
        if (profile.ContinuousTimeSplit && chunk.Count > 400)
        {
            var (a, b) = SplitChunkInHalf(chunk);
            PointCloudBuffer target = profile.ScanToMap && localMap is not null ? localMap : prevChunk!;
            var d1 = PointCloudIcp.Align(a, target, profile.MaxIterations / 2 + 1, voxel, profile.PointToPlane, profile.MaxSamples / 2,
                multiScale: true, trimmed: true, huber: true);
            // Pół-okno Inf: nie Compose(Inf, finite) — Max(Rmse)=Inf + ruch z drugiej połowy psuł mapę (HDM LI0*).
            if (!double.IsFinite(d1.Rmse))
                return PointCloudIcp.RigidTransform.Identity with { Rmse = double.PositiveInfinity, Iterations = d1.Iterations };
            var mid = PointCloudProcessingPipeline.ComposePublic(PointCloudIcp.RigidTransform.Identity, d1);
            var bMoved = PointCloudProcessingPipeline.TransformCopyPublic(b, mid);
            var d2 = PointCloudIcp.Align(bMoved, target, profile.MaxIterations / 2 + 1, voxel, profile.PointToPlane, profile.MaxSamples / 2,
                multiScale: true, trimmed: true, huber: true);
            if (!double.IsFinite(d2.Rmse))
                return PointCloudIcp.RigidTransform.Identity with { Rmse = double.PositiveInfinity, Iterations = d1.Iterations + d2.Iterations };
            raw = PointCloudProcessingPipeline.ComposePublic(d1, d2);
        }
        else
        {
            PointCloudBuffer refCloud;
            if (profile.ScanToMap && localMap is not null)
                refCloud = localMap;
            else if (prevChunk is not null)
                refCloud = prevChunk;
            else
                return PointCloudIcp.RigidTransform.Identity;

            raw = PointCloudIcp.Align(chunk, refCloud, profile.MaxIterations, voxel, profile.PointToPlane, profile.MaxSamples,
                multiScale: true, trimmed: true, huber: true);
        }

        if (!double.IsFinite(raw.Rmse))
            return PointCloudIcp.RigidTransform.Identity with { Rmse = double.PositiveInfinity, Iterations = raw.Iterations };

        return DampMotion(raw, profile.MotionDamping);
    }

    /// <summary>Miesza delta ICP z Identity — większe damping = mniej skoków (ścieżka survey / Leica-like).</summary>
    internal static PointCloudIcp.RigidTransform DampMotion(PointCloudIcp.RigidTransform delta, double damping)
    {
        double d = Math.Clamp(damping, 0, 0.95);
        if (d <= 1e-9) return delta;
        double keep = 1.0 - d;
        return new PointCloudIcp.RigidTransform
        {
            Tx = delta.Tx * keep,
            Ty = delta.Ty * keep,
            Tz = delta.Tz * keep,
            Yaw = delta.Yaw * keep,
            Pitch = delta.Pitch * keep,
            Roll = delta.Roll * keep,
            Rmse = delta.Rmse,
            Iterations = delta.Iterations
        };
    }

    internal static bool UsesOnlineLoops(SlamMethodId slamId) => slamId is
        SlamMethodId.SoftProximityLoops or
        SlamMethodId.PoseGraphBatch or
        SlamMethodId.SessionHdMappingStyle or
        SlamMethodId.MultiSessionHdmStyle or
        SlamMethodId.LeicaRegisterStyle or
        SlamMethodId.PoseGraphGnssAware;

    public static (PointCloudBuffer A, PointCloudBuffer B) SplitChunkInHalfPublic(PointCloudBuffer chunk) =>
        SplitChunkInHalf(chunk);

    private static (PointCloudBuffer A, PointCloudBuffer B) SplitChunkInHalf(PointCloudBuffer chunk)
    {
        var a = new PointCloudBuffer { Name = chunk.Name + "_a", ScannerKind = chunk.ScannerKind };
        var b = new PointCloudBuffer { Name = chunk.Name + "_b", ScannerKind = chunk.ScannerKind };
        a.SetOrigin(chunk.OriginX, chunk.OriginY, chunk.OriginZ);
        b.SetOrigin(chunk.OriginX, chunk.OriginY, chunk.OriginZ);
        int mid = chunk.Count / 2;
        for (int i = 0; i < chunk.Count; i++)
        {
            var dest = i < mid ? a : b;
            dest.AddLocalPoint(chunk.X[i], chunk.Y[i], chunk.Z[i], chunk.Intensity[i], chunk.R[i], chunk.G[i], chunk.B[i],
                chunk.HasTime ? chunk.Time![i] : null);
        }
        a.Trim();
        b.Trim();
        return (a, b);
    }

    public static void ApplySlamPublic(
        SlamMethodId slamId,
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        IProgress<string> progress,
        CancellationToken ct,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null,
        ClosedLoopPolicy closedLoop = ClosedLoopPolicy.CharacteristicPoint) =>
        ApplySlamPublic(slamId, chunks, poses, trajectory, log,
            PointCloudProgress.FromString(progress), ct, gpsTrack, closedLoop);

    public static void ApplySlamPublic(
        SlamMethodId slamId,
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null,
        ClosedLoopPolicy closedLoop = ClosedLoopPolicy.CharacteristicPoint) =>
        ApplySlam(slamId, chunks, poses, trajectory, log, progress, ct, gpsTrack, closedLoop);

    /// <summary>
    /// Heurystyka powrotu: start≈end względem długości trasy (nie hard-pin globalnie).
    /// </summary>
    public static bool LooksLikeClosedLoop(
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        out double gapMeters,
        out double pathLenMeters)
    {
        gapMeters = 0;
        pathLenMeters = 0;
        if (poses.Count < 8) return false;
        for (int i = 1; i < poses.Count; i++)
        {
            double dx = poses[i].Tx - poses[i - 1].Tx;
            double dy = poses[i].Ty - poses[i - 1].Ty;
            double dz = poses[i].Tz - poses[i - 1].Tz;
            pathLenMeters += Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        var a = poses[0];
        var b = poses[^1];
        double gx = b.Tx - a.Tx, gy = b.Ty - a.Ty, gz = b.Tz - a.Tz;
        gapMeters = Math.Sqrt(gx * gx + gy * gy + gz * gz);
        if (pathLenMeters < 20) return false;
        // Powrót: mały gap absolutny LUB gap ≪ długość (out-and-back / pętla).
        if (gapMeters <= 8.0) return true;
        if (gapMeters <= 18.0 && gapMeters / pathLenMeters <= 0.12) return true;
        return false;
    }

    private static bool ResolveClosedLoop(
        ClosedLoopPolicy policy,
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        List<string> log)
    {
        if (policy == ClosedLoopPolicy.Off)
        {
            log.Add("ClosedLoop=Off — bez return-pin first↔last.");
            return false;
        }
        if (policy == ClosedLoopPolicy.CharacteristicPoint)
        {
            log.Add("ClosedLoop=★ CharacteristicPoint — zakładaj zamknięcie (pin pozycji, yaw słaby).");
            return true;
        }
        bool hit = LooksLikeClosedLoop(poses, out double gap, out double len);
        log.Add(hit
            ? $"ClosedLoop=Auto: wykryty powrót |Δ|={gap:F2} m / L≈{len:F1} m → pin pozycji."
            : $"ClosedLoop=Auto: brak powrotu (|Δ|={gap:F2} m / L≈{len:F1} m) — otwarta trasa.");
        return hit;
    }

    private static void ApplySlam(
        SlamMethodId slamId,
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null,
        ClosedLoopPolicy closedLoop = ClosedLoopPolicy.CharacteristicPoint)
    {
        bool closeLoop = ResolveClosedLoop(closedLoop, poses, log);
        switch (slamId)
        {
            case SlamMethodId.None:
                log.Add("SLAM: pominięty (sama odometria).");
                if (closeLoop)
                    TryReturnPin(poses, trajectory, log, "OdomOnly", maxPasses: 8, positionPriority: true);
                return;

            case SlamMethodId.SoftProximityLoops:
                // Online already ran; second pass wider radius from mid-trajectory,
                // then a closing pass on the last poses (out-and-back return).
                PointCloudProgress.Report(progress, "SLAM: soft proximity loops…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                int mid = Math.Max(6, poses.Count / 3);
                for (int i = mid; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 18, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                PointCloudProgress.Report(progress, "SLAM: soft proximity close…", 0.82, "slam",
                    JobEtaManual.Assemble.SlamFinishSec * 2);
                int closeFrom = Math.Max(mid, poses.Count - 5);
                for (int i = closeFrom; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 24, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                int ultraFrom = Math.Max(closeFrom, poses.Count - 3);
                for (int i = ultraFrom; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 30, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                if (closeLoop)
                    TryReturnPin(poses, trajectory, log, "SoftProximity", maxPasses: 6, positionPriority: true);
                log.Add(closeLoop
                    ? "SLAM: soft proximity loops + closed-loop position pin."
                    : "SLAM: soft proximity loops (online + wide second; bez return-pin first≠last).");
                PointCloudProgress.Report(progress, "SLAM: soft proximity gotowy", 0.915, "slam",
                    poses.Count * JobEtaManual.Assemble.MergePerWindowSec);
                return;

            case SlamMethodId.GlobalIcpRefine:
                PointCloudProgress.Report(progress, "SLAM: global ICP refine…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: true, progress: progress);
                break;

            case SlamMethodId.HierarchicalMultiView:
                PointCloudProgress.Report(progress, "SLAM: hierarchiczny multi-view…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                HierarchicalRefine(chunks, poses, trajectory, log, ct, progress);
                break;

            case SlamMethodId.SessionHdMappingStyle:
                PointCloudProgress.Report(progress, "SLAM: session HDMapping-style…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                ReportSlamLoops(progress, poses.Count, 0.72, 0.78, "session loops");
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 8, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    if ((i % 8) == 0 || i + 1 == poses.Count)
                        ReportSlamLoopTick(progress, i + 1, poses.Count, 0.72, 0.78, slamId);
                }
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false, progress: progress);
                if (closeLoop)
                    TryReturnPin(poses, trajectory, log, "HDM-Session", maxPasses: 6, positionPriority: true);
                break;

            case SlamMethodId.MultiSessionHdmStyle:
                PointCloudProgress.Report(progress, "SLAM: multi-session HDMapping-style…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                HierarchicalRefine(chunks, poses, trajectory, log, ct, progress);
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 10, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                }
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false, progress: progress);
                if (closeLoop)
                    TryReturnPin(poses, trajectory, log, "HDM-Multi", maxPasses: 8, positionPriority: true);
                log.Add("Multi-session: hierarchia + soft loops + global (bez Laplace).");
                break;

            case SlamMethodId.LeicaRegisterStyle:
                PointCloudProgress.Report(progress, "SLAM: Leica REGISTER-like…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                HighOverlapPairwise(chunks, poses, trajectory, log, ct, progress);
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false, maxRmseAccept: 0.35, progress: progress);
                if (closeLoop)
                    TryReturnPin(poses, trajectory, log, "LeicaREGISTER", maxPasses: 8, positionPriority: true);
                log.Add("Leica REGISTER-like: pairwise overlap + strict global (bez Laplace).");
                break;

            case SlamMethodId.PoseGraphGnssAware:
                PointCloudProgress.Report(progress, "SLAM: pose-graph + GNSS-aware…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 6, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    if ((i % 8) == 0 || i + 1 == poses.Count)
                        ReportSlamLoopTick(progress, i + 1, poses.Count, 0.72, 0.78, slamId);
                }
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false, progress: progress);
                ApplyGnssAnchors(poses, trajectory, log, gpsTrack);
                PointCloudProgress.Report(progress, "SLAM: batch smooth + GNSS…", 0.90, "slam",
                    JobEtaManual.Assemble.SlamFinishSec);
                BatchSmooth(poses, log);
                if (closeLoop)
                    TryReturnPin(poses, trajectory, log, "PG+GNSS", maxPasses: 8, positionPriority: true);
                break;

            default: // PoseGraphBatch ★
                PointCloudProgress.Report(progress, "SLAM: pose-graph + batch…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 10, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                    if ((i % 8) == 0 || i + 1 == poses.Count)
                        ReportSlamLoopTick(progress, i + 1, poses.Count, 0.72, 0.78, slamId, "pętle");
                }
                // Mid + closing passes (SoftProximity-style) before global refine.
                int pgMid = Math.Max(6, poses.Count / 3);
                PointCloudProgress.Report(progress, "SLAM: pose-graph mid loops…", 0.78, "slam",
                    JobEtaManual.Assemble.RemainingGlobalRefine(1, poses.Count)
                    + (poses.Count - pgMid) * JobEtaManual.Assemble.SlamLoopPerPoseSec);
                for (int i = pgMid; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 16, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                int pgClose = Math.Max(pgMid, poses.Count - 5);
                PointCloudProgress.Report(progress, "SLAM: pose-graph close loops…", 0.80, "slam",
                    JobEtaManual.Assemble.RemainingGlobalRefine(1, poses.Count));
                for (int i = pgClose; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 22, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                // Global refine = główny koszt przy ~85% — raportuj co pozę.
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false, progress: progress,
                    fracFrom: 0.81, fracTo: 0.90);
                // Re-close after global: Laplace can re-open the return gap slightly.
                PointCloudProgress.Report(progress, "SLAM: pose-graph re-close…", 0.90, "slam",
                    JobEtaManual.Assemble.SlamFinishSec);
                for (int i = pgClose; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 24, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                BatchSmooth(poses, log);
                if (closeLoop)
                {
                    // Pin po Laplace — pozycja first≈last; yaw tylko lekko (delikatny obrót OK).
                    TryReturnPin(poses, trajectory, log, "PoseGraph", maxPasses: 12, positionPriority: true);
                    log.Add("PoseGraph: closed-loop position pin (Auto/★ CharacteristicPoint).");
                }
                else
                {
                    log.Add("PoseGraph: bez return-pin (założenie: first≠last / trajektoria otwarta).");
                }
                PointCloudProgress.Report(progress, "SLAM: pose-graph gotowy", 0.915, "slam",
                    poses.Count * JobEtaManual.Assemble.MergePerWindowSec);
                break;
        }
    }

    private static void ReportSlamLoops(
        IProgress<PointCloudJobProgress>? progress, int poses, double from, double to, string label) =>
        PointCloudProgress.Report(progress, $"SLAM: {label}…", from, "slam",
            JobEtaManual.Assemble.RemainingGlobalRefine(1, poses));

    private static void ReportSlamLoopTick(
        IProgress<PointCloudJobProgress>? progress,
        int done,
        int total,
        double fracFrom,
        double fracTo,
        SlamMethodId _,
        string label = "loops")
    {
        double t = done / (double)Math.Max(1, total);
        double frac = fracFrom + (fracTo - fracFrom) * t;
        double remLoops = Math.Max(0, total - done) * JobEtaManual.Assemble.SlamLoopPerPoseSec;
        double rem = remLoops + JobEtaManual.Assemble.RemainingGlobalRefine(1, total);
        PointCloudProgress.Report(progress, $"SLAM: {label} {done}/{total}…", frac, "slam", rem);
    }

    private static void GlobalRefine(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        CancellationToken ct,
        bool toAnchorOnly,
        double maxRmseAccept = 0.6,
        IProgress<PointCloudJobProgress>? progress = null,
        double fracFrom = 0.81,
        double fracTo = 0.90)
    {
        if (chunks.Count < 2) return;
        var anchorCloud = PointCloudProcessingPipeline.TransformCopyPublic(chunks[0], poses[0]);
        PointCloudBuffer? globalMap = PointCloudIcp.VoxelDownsample(anchorCloud, 0.35, 80_000);
        int n = chunks.Count;

        for (int i = 1; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double t = i / (double)Math.Max(1, n - 1);
            double frac = fracFrom + (fracTo - fracFrom) * t;
            double rem = JobEtaManual.Assemble.RemainingGlobalRefine(i, n);
            if ((i % 4) == 0 || i + 1 == chunks.Count || i == 1)
            {
                PointCloudProgress.Report(progress,
                    $"SLAM: global refine {i}/{n - 1}…", frac, "slam", rem);
            }
            var current = PointCloudProcessingPipeline.TransformCopyPublic(chunks[i], poses[i]);
            var target = toAnchorOnly || globalMap is null ? anchorCloud : globalMap;
            var corr = PointCloudIcp.Align(current, target, maxIterations: 10, voxelSize: 0.35, pointToPlane: true, maxSamples: 3000,
                multiScale: true, trimmed: true, huber: true, normalConsistency: true);
            if (!double.IsFinite(corr.Rmse) || corr.Rmse > maxRmseAccept) continue;
            if (corr.Rmse < 1e-6
                && Math.Abs(corr.Tx) + Math.Abs(corr.Ty) + Math.Abs(corr.Tz) < 1e-6)
                continue; // degeneracja Align (brak matchy → kiedyś RMSE=0)
            // Soft-α by RMSE so a noisy global pull doesn't undo loop closures.
            double a = Math.Clamp(0.90 - 0.85 * corr.Rmse, 0.35, 0.85);
            var soft = new PointCloudIcp.RigidTransform
            {
                Tx = corr.Tx * a, Ty = corr.Ty * a, Tz = corr.Tz * a,
                Yaw = corr.Yaw * a, Pitch = corr.Pitch * a, Roll = corr.Roll * a,
                Rmse = corr.Rmse, Iterations = corr.Iterations
            };
            poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], soft);
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_gr");
            log.Add($"Global refine {i}: RMSE={corr.Rmse:F3} α={a:F2}");
            if (!toAnchorOnly)
                globalMap = PointCloudProcessingPipeline.MergeLocalMapPublic(globalMap, chunks[i], poses[i], 90_000, 0.35);
        }
    }

    private static void HighOverlapPairwise(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        CancellationToken ct,
        IProgress<PointCloudJobProgress>? progress = null)
    {
        for (int i = 1; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if ((i % 5) == 0 || i + 1 == chunks.Count)
            {
                double frac = 0.72 + 0.08 * (i / (double)Math.Max(1, chunks.Count - 1));
                double rem = Math.Max(0, chunks.Count - i) * JobEtaManual.Assemble.PairwisePerPoseSec
                             + JobEtaManual.Assemble.RemainingGlobalRefine(1, chunks.Count);
                PointCloudProgress.Report(progress, $"SLAM: REGISTER pairwise {i}/{chunks.Count - 1}…", frac, "slam", rem);
            }
            var moved = PointCloudProcessingPipeline.TransformCopyPublic(chunks[i], poses[i]);
            var prev = PointCloudProcessingPipeline.TransformCopyPublic(chunks[i - 1], poses[i - 1]);
            var corr = PointCloudIcp.Align(moved, prev, maxIterations: 16, voxelSize: 0.22, pointToPlane: true, maxSamples: 5000,
                multiScale: true, trimmed: true, huber: true);
            if (!double.IsFinite(corr.Rmse) || corr.Rmse > 0.45) continue;
            poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], corr);
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_reg");
            log.Add($"REGISTER pairwise {i - 1}→{i}: RMSE={corr.Rmse:F3}");
        }
    }

    /// <summary>
    /// Kotwice GNSS: (1) ślad GPS → ENU → Umeyama do układu LIO → soft-pull XY;
    /// (2) fallback: etykiety gps/gnss/rtk w trajektorii (pull sąsiadów).
    /// Inspiracja: HDMapping hd_mapper odo+GNSS fusion — własne C#, nie port.
    /// </summary>
    private static void ApplyGnssAnchors(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null)
    {
        if (gpsTrack is { Count: >= 2 } && poses.Count >= 2)
        {
            if (TryApplyGpsTrackAnchors(poses, trajectory, gpsTrack, log))
                return;
        }

        var anchors = new List<int>();
        for (int i = 0; i < trajectory.Count; i++)
        {
            string lab = trajectory[i].Label ?? "";
            if (lab.Contains("gps", StringComparison.OrdinalIgnoreCase) ||
                lab.Contains("gnss", StringComparison.OrdinalIgnoreCase) ||
                lab.Contains("rtk", StringComparison.OrdinalIgnoreCase))
                anchors.Add(i);
        }
        if (anchors.Count == 0)
        {
            log.Add("GNSS-aware: brak śladu GPS / kotwic w etykietach — sam pose-graph.");
            return;
        }

        foreach (int a in anchors)
        {
            var pa = poses[a];
            for (int j = Math.Max(0, a - 2); j <= Math.Min(poses.Count - 1, a + 2); j++)
            {
                if (j == a) continue;
                var p = poses[j];
                double w = 0.15 / (1 + Math.Abs(j - a));
                poses[j] = new PointCloudIcp.RigidTransform
                {
                    Tx = p.Tx * (1 - w) + pa.Tx * w,
                    Ty = p.Ty * (1 - w) + pa.Ty * w,
                    Tz = p.Tz,
                    Yaw = p.Yaw,
                    Pitch = p.Pitch,
                    Roll = p.Roll,
                    Rmse = p.Rmse,
                    Iterations = p.Iterations
                };
                trajectory[j] = poses[j].ToPose(trajectory[j].Time, trajectory[j].Label + "_gnss");
            }
        }
        log.Add($"GNSS-aware (etykiety): {anchors.Count} kotwic, pull sąsiadów XY.");
    }

    /// <summary>
    /// Mapuje GPS→ENU, dopasowuje czasowo do poz LIO, Umeyama (GPS→LIO), soft-pull translacji.
    /// </summary>
    internal static bool TryApplyGpsTrackAnchors(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        IReadOnlyList<GpsTrackSample> gpsTrack,
        List<string> log,
        double pullWeight = 0.35)
    {
        try
        {
            var frame = new GnssLocalFrame(
                gpsTrack[0].LatitudeDeg, gpsTrack[0].LongitudeDeg, gpsTrack[0].AltitudeM);
            var gpsEnu = GpsTrajectoryAligner.ToEnuTrajectory(gpsTrack, frame);
            if (gpsEnu.Count < 3) return false;

            var pairs = new List<UmeyamaSimilarity3D.Pair>();
            var matchedLocalIdx = new List<int>();
            var matchedGps = new List<TrajectoryPose>();

            for (int i = 0; i < trajectory.Count; i++)
            {
                double t = trajectory[i].Time;
                int best = 0;
                double bestDt = double.PositiveInfinity;
                for (int g = 0; g < gpsEnu.Count; g++)
                {
                    double dt = Math.Abs(gpsEnu[g].Time - t);
                    if (dt < bestDt) { bestDt = dt; best = g; }
                }
                // odrzuć skrajnie złe dopasowanie czasu (poza zakresem toru)
                if (bestDt > 30) continue;
                var lp = poses[i];
                var gp = gpsEnu[best];
                pairs.Add(new UmeyamaSimilarity3D.Pair(gp.X, gp.Y, gp.Z, lp.Tx, lp.Ty, lp.Tz));
                matchedLocalIdx.Add(i);
                matchedGps.Add(gp);
            }

            if (pairs.Count < 2)
            {
                // fallback arc-length: równomierne próbki
                pairs.Clear();
                matchedLocalIdx.Clear();
                matchedGps.Clear();
                int take = Math.Min(Math.Max(2, poses.Count), Math.Min(gpsEnu.Count, 24));
                for (int k = 0; k < take; k++)
                {
                    double f = take == 1 ? 0 : k / (double)(take - 1);
                    int li = (int)Math.Round(f * (poses.Count - 1));
                    int gi = (int)Math.Round(f * (gpsEnu.Count - 1));
                    var lp = poses[li];
                    var gp = gpsEnu[gi];
                    pairs.Add(new UmeyamaSimilarity3D.Pair(gp.X, gp.Y, gp.Z, lp.Tx, lp.Ty, lp.Tz));
                    matchedLocalIdx.Add(li);
                    matchedGps.Add(gp);
                }
                log.Add($"GNSS-aware: pairing=arc ({pairs.Count} par) — czasy nie pokrywały się.");
            }
            else
            {
                log.Add($"GNSS-aware: pairing=time ({pairs.Count} par GPS↔LIO).");
            }

            if (pairs.Count < 2) return false;

            SimilarityTransform3D xf;
            if (pairs.Count >= 3)
            {
                xf = UmeyamaSimilarity3D.Fit(pairs, allowScale: true);
                log.Add("GNSS-aware Umeyama GPS→LIO: " + xf.Summary);
            }
            else
            {
                // 2 pary: sam offset translacji (średnia GPS→LIO), s=1, R=I
                double dtx = 0, dty = 0, dtz = 0;
                foreach (var p in pairs)
                {
                    dtx += p.Tx - p.Sx;
                    dty += p.Ty - p.Sy;
                    dtz += p.Tz - p.Sz;
                }
                dtx /= pairs.Count; dty /= pairs.Count; dtz /= pairs.Count;
                xf = new SimilarityTransform3D
                {
                    Scale = 1, Tx = dtx, Ty = dty, Tz = dtz,
                    R00 = 1, R11 = 1, R22 = 1,
                    PairCount = pairs.Count, AllowScale = false
                };
                log.Add($"GNSS-aware translate-only GPS→LIO: Δ=({dtx:F2},{dty:F2},{dtz:F2}) n={pairs.Count}");
            }

            double w = Math.Clamp(pullWeight, 0.05, 0.85);
            int pulled = 0;
            for (int k = 0; k < matchedLocalIdx.Count; k++)
            {
                int i = matchedLocalIdx[k];
                var gp = matchedGps[k];
                xf.Apply(gp.X, gp.Y, gp.Z, out double tx, out double ty, out double tz);
                var p = poses[i];
                poses[i] = new PointCloudIcp.RigidTransform
                {
                    Tx = p.Tx * (1 - w) + tx * w,
                    Ty = p.Ty * (1 - w) + ty * w,
                    Tz = p.Tz * (1 - w * 0.5) + tz * (w * 0.5),
                    Yaw = p.Yaw,
                    Pitch = p.Pitch,
                    Roll = p.Roll,
                    Rmse = p.Rmse,
                    Iterations = p.Iterations
                };
                trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_gps");
                pulled++;
            }
            log.Add($"GNSS-aware: soft-pull {pulled} poz (w={w:F2}) ze śladu GPS ({gpsTrack.Count} próbek).");
            return pulled > 0;
        }
        catch (Exception ex)
        {
            log.Add("GNSS-aware: ślad GPS pominięty (" + ex.Message + ").");
            return false;
        }
    }

    private static void HierarchicalRefine(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        CancellationToken ct,
        IProgress<PointCloudJobProgress>? progress = null)
    {
        int block = Math.Max(2, chunks.Count / 4);
        int blockIdx = 0;
        int blockCount = Math.Max(1, (chunks.Count + block - 1) / block);
        for (int start = 0; start < chunks.Count; start += block)
        {
            ct.ThrowIfCancellationRequested();
            int end = Math.Min(chunks.Count, start + block);
            blockIdx++;
            double frac = 0.72 + 0.08 * (blockIdx / (double)blockCount);
            double rem = Math.Max(0, blockCount - blockIdx) * block * JobEtaManual.Assemble.PairwisePerPoseSec
                         + JobEtaManual.Assemble.RemainingGlobalRefine(1, chunks.Count);
            PointCloudProgress.Report(progress,
                $"SLAM: hierarchia blok {start}–{end - 1}…", frac, "slam", rem);
            // lokalne pętle w bloku
            for (int i = start + 1; i < end; i++)
            {
                var abs = poses[i];
                PointCloudProcessingPipeline.TryLoopClosurePublic(trajectory, i, chunks, ref abs, log, radiusMeters: 4);
                poses[i] = abs;
            }
            if (start == 0) continue;
            // dopnij blok do poprzedniego
            var corr = PointCloudIcp.Align(
                PointCloudProcessingPipeline.TransformCopyPublic(chunks[start], poses[start]),
                PointCloudProcessingPipeline.TransformCopyPublic(chunks[start - 1], poses[start - 1]),
                maxIterations: 12, voxelSize: 0.4, pointToPlane: true, maxSamples: 3500,
                multiScale: true, trimmed: true, huber: true);
            if (!double.IsFinite(corr.Rmse) || corr.Rmse > 0.7) continue;
            for (int i = start; i < end; i++)
            {
                poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], corr);
                trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_hier");
            }
            log.Add($"Hierarchia blok {start}–{end - 1}: RMSE={corr.Rmse:F3}");
        }
    }

    /// <summary>
    /// Soft-pull last pose toward pose[0] when return is near start.
    /// Gated to |Δ| ∈ (0.001, maxGap) m so open trajectories stay untouched.
    /// <paramref name="positionPriority"/>: mocny pin XY/Z, bardzo słaby yaw (delikatny obrót start/end OK).
    /// </summary>
    private static void TryReturnPin(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        string tag,
        int maxPasses = 1,
        bool positionPriority = false,
        double maxGapMeters = 0)
    {
        if (poses.Count < 8) return;
        // CharacteristicPoint: większy próg (dryf odometrii zanim pin domknie osnowę).
        if (maxGapMeters <= 0)
            maxGapMeters = positionPriority ? 35.0 : 18.0;
        maxPasses = Math.Clamp(maxPasses, 1, 12);
        for (int pass = 0; pass < maxPasses; pass++)
        {
            var start = poses[0];
            int last = poses.Count - 1;
            var end = poses[last];
            double edx = end.Tx - start.Tx, edy = end.Ty - start.Ty, edz = end.Tz - start.Tz;
            double er = Math.Sqrt(edx * edx + edy * edy + edz * edz);
            if (er <= 0.001 || er >= maxGapMeters) return;
            double pin = Math.Clamp(0.99 - 0.014 * er, 0.40, 0.99);
            if (er < 0.80) pin = Math.Min(1.0, pin + 0.02); // near-return: snap harder
            // Survey closed-loop: pozycja musi się stykać; yaw tylko lekko (start/end może mieć obrót).
            double yawPin = positionPriority ? pin * 0.12 : pin * 0.65;
            double zPin = positionPriority ? pin * 0.85 : pin * 0.35;
            double dyaw = start.Yaw - end.Yaw;
            while (dyaw > Math.PI) dyaw -= 2 * Math.PI;
            while (dyaw < -Math.PI) dyaw += 2 * Math.PI;
            poses[last] = new PointCloudIcp.RigidTransform
            {
                Tx = end.Tx * (1 - pin) + start.Tx * pin,
                Ty = end.Ty * (1 - pin) + start.Ty * pin,
                Tz = end.Tz * (1 - zPin) + start.Tz * zPin,
                Yaw = end.Yaw + yawPin * dyaw,
                Pitch = end.Pitch, Roll = end.Roll,
                Rmse = end.Rmse, Iterations = end.Iterations
            };
            trajectory[last] = poses[last].ToPose(trajectory[last].Time, trajectory[last].Label + "_pin");
            log.Add($"{tag} return pin[{pass}]: |Δ|={er:F2} m → pin={pin:F2} yawPin={yawPin:F2} posPri={positionPriority}");
        }
    }

    private static void BatchSmooth(List<PointCloudIcp.RigidTransform> poses, List<string> log)
    {
        if (poses.Count < 3) return;
        // lekki Laplace na translacjach + yaw (zachowaj końce)
        var smoothed = poses.ToArray();
        for (int pass = 0; pass < 3; pass++)
        {
            for (int i = 1; i < poses.Count - 1; i++)
            {
                var p = poses[i];
                var a = smoothed[i - 1];
                var b = smoothed[i + 1];
                // unwrap-ish yaw blend via shortest-arc average of neighbors
                double yawA = a.Yaw, yawB = b.Yaw;
                double dy = yawB - yawA;
                while (dy > Math.PI) dy -= 2 * Math.PI;
                while (dy < -Math.PI) dy += 2 * Math.PI;
                double yawNeigh = yawA + 0.5 * dy;
                double dyP = yawNeigh - p.Yaw;
                while (dyP > Math.PI) dyP -= 2 * Math.PI;
                while (dyP < -Math.PI) dyP += 2 * Math.PI;
                poses[i] = new PointCloudIcp.RigidTransform
                {
                    Tx = p.Tx * 0.5 + (a.Tx + b.Tx) * 0.25,
                    Ty = p.Ty * 0.5 + (a.Ty + b.Ty) * 0.25,
                    Tz = p.Tz * 0.5 + (a.Tz + b.Tz) * 0.25,
                    Yaw = p.Yaw + 0.35 * dyP,
                    Pitch = p.Pitch,
                    Roll = p.Roll,
                    Rmse = p.Rmse,
                    Iterations = p.Iterations
                };
            }
            smoothed = poses.ToArray();
        }
        log.Add("Batch smooth: Laplace translacji+yaw (3 przebiegi).");
    }
}
