using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeoAPP.Models.PointCloud;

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
        CancellationToken ct)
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

        for (int i = 0; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double frac = 0.08 + 0.62 * ((i + 1) / (double)Math.Max(1, chunks.Count));
            PointCloudProgress.Report(progress, $"LIO {lioOpt.ShortLabel}: okno {i + 1}/{chunks.Count}…", frac, "mls");

            var chunk = chunks[i];
            var delta = EstimateDelta(chunk, prevChunk, localMap, profile, abs, i);

            if (i > 0)
            {
                rmseSum += delta.Rmse;
                rmseN++;
            }

            abs = PointCloudProcessingPipeline.ComposePublic(abs, delta);
            poseList.Add(abs);
            double time = cloud.HasTime && chunk.HasTime && chunk.Count > 0 ? chunk.Time![0] : i;
            trajectory.Add(abs.ToPose(time, $"mls_{i}_{lioOpt.ShortLabel}"));

            if (profile.ScanToMap || localMap is null)
                localMap = PointCloudProcessingPipeline.MergeLocalMapPublic(localMap, chunk, abs, profile.LocalMapMaxPoints, profile.LocalMapVoxel);
            prevChunk = chunk;

            // online soft loops podczas odometrii (tylko wybrane SLAM-y)
            if (slamId is SlamMethodId.SoftProximityLoops or SlamMethodId.PoseGraphBatch or SlamMethodId.SessionHdMappingStyle
                && i > 8)
            {
                PointCloudProcessingPipeline.TryLoopClosurePublic(trajectory, i, chunks, ref abs, log, radiusMeters: 5);
                poseList[^1] = abs;
            }
        }

        // back-end SLAM
        ApplySlam(slamId, chunks, poseList, trajectory, log, progress, ct);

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

        double rmse = rmseN > 0 ? rmseSum / rmseN : 0;
        string summary =
            $"MLS · {lioOpt.ShortLabel} + {slamOpt.ShortLabel}: {chunks.Count} pose, RMSE≈{rmse:F3} m, pkt={world.Count}" +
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
            SlamDisplayName = slamOpt.DisplayName
        };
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

        if (profile.ContinuousTimeSplit && chunk.Count > 400)
        {
            var (a, b) = SplitChunkInHalf(chunk);
            PointCloudBuffer target = profile.ScanToMap && localMap is not null ? localMap : prevChunk!;
            var d1 = PointCloudIcp.Align(a, target, profile.MaxIterations / 2 + 1, voxel, profile.PointToPlane, profile.MaxSamples / 2);
            var mid = PointCloudProcessingPipeline.ComposePublic(PointCloudIcp.RigidTransform.Identity, d1);
            var bMoved = PointCloudProcessingPipeline.TransformCopyPublic(b, mid);
            var d2 = PointCloudIcp.Align(bMoved, target, profile.MaxIterations / 2 + 1, voxel, profile.PointToPlane, profile.MaxSamples / 2);
            return PointCloudProcessingPipeline.ComposePublic(d1, d2);
        }

        PointCloudBuffer refCloud;
        if (profile.ScanToMap && localMap is not null)
            refCloud = localMap;
        else if (prevChunk is not null)
            refCloud = prevChunk;
        else
            return PointCloudIcp.RigidTransform.Identity;

        return PointCloudIcp.Align(chunk, refCloud, profile.MaxIterations, voxel, profile.PointToPlane, profile.MaxSamples);
    }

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
        IProgress<string>? progress,
        CancellationToken ct)
    {
        IProgress<PointCloudJobProgress>? adapted = progress is null
            ? null
            : new Progress<PointCloudJobProgress>(p => progress.Report(p.Message));
        ApplySlam(slamId, chunks, poses, trajectory, log, adapted, ct);
    }

    private static void ApplySlam(
        SlamMethodId slamId,
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct)
    {
        switch (slamId)
        {
            case SlamMethodId.None:
                log.Add("SLAM: pominięty (sama odometria).");
                return;

            case SlamMethodId.SoftProximityLoops:
                // już częściowo online
                log.Add("SLAM: soft proximity loops (online).");
                return;

            case SlamMethodId.GlobalIcpRefine:
                PointCloudProgress.Report(progress, "SLAM: global ICP refine…", 0.78, "slam");
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: true);
                break;

            case SlamMethodId.HierarchicalMultiView:
                PointCloudProgress.Report(progress, "SLAM: hierarchiczny multi-view…", 0.78, "slam");
                HierarchicalRefine(chunks, poses, trajectory, log, ct);
                break;

            case SlamMethodId.SessionHdMappingStyle:
                PointCloudProgress.Report(progress, "SLAM: session HDMapping-style…", 0.78, "slam");
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(trajectory, i, chunks, ref abs, log, radiusMeters: 8);
                    poses[i] = abs;
                }
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false);
                break;

            default: // PoseGraphBatch ★
                PointCloudProgress.Report(progress, "SLAM: pose-graph + batch…", 0.78, "slam");
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(trajectory, i, chunks, ref abs, log, radiusMeters: 6);
                    poses[i] = abs;
                }
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false);
                BatchSmooth(poses, log);
                break;
        }
    }

    private static void GlobalRefine(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        CancellationToken ct,
        bool toAnchorOnly)
    {
        if (chunks.Count < 2) return;
        var anchorCloud = PointCloudProcessingPipeline.TransformCopyPublic(chunks[0], poses[0]);
        PointCloudBuffer? globalMap = PointCloudIcp.VoxelDownsample(anchorCloud, 0.35, 80_000);

        for (int i = 1; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var current = PointCloudProcessingPipeline.TransformCopyPublic(chunks[i], poses[i]);
            var target = toAnchorOnly || globalMap is null ? anchorCloud : globalMap;
            var corr = PointCloudIcp.Align(current, target, maxIterations: 10, voxelSize: 0.35, pointToPlane: true, maxSamples: 3000);
            if (corr.Rmse > 0.6) continue;
            poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], corr);
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_gr");
            log.Add($"Global refine {i}: RMSE={corr.Rmse:F3}");
            if (!toAnchorOnly)
                globalMap = PointCloudProcessingPipeline.MergeLocalMapPublic(globalMap, chunks[i], poses[i], 90_000, 0.35);
        }
    }

    private static void HierarchicalRefine(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        CancellationToken ct)
    {
        int block = Math.Max(2, chunks.Count / 4);
        for (int start = 0; start < chunks.Count; start += block)
        {
            ct.ThrowIfCancellationRequested();
            int end = Math.Min(chunks.Count, start + block);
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
                maxIterations: 12, voxelSize: 0.4, pointToPlane: true, maxSamples: 3500);
            if (corr.Rmse > 0.7) continue;
            for (int i = start; i < end; i++)
            {
                poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], corr);
                trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_hier");
            }
            log.Add($"Hierarchia blok {start}–{end - 1}: RMSE={corr.Rmse:F3}");
        }
    }

    private static void BatchSmooth(List<PointCloudIcp.RigidTransform> poses, List<string> log)
    {
        if (poses.Count < 3) return;
        // lekki Laplace na translacjach (zachowaj końce)
        var smoothed = poses.ToArray();
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 1; i < poses.Count - 1; i++)
            {
                var p = poses[i];
                var a = smoothed[i - 1];
                var b = smoothed[i + 1];
                poses[i] = new PointCloudIcp.RigidTransform
                {
                    Tx = p.Tx * 0.5 + (a.Tx + b.Tx) * 0.25,
                    Ty = p.Ty * 0.5 + (a.Ty + b.Ty) * 0.25,
                    Tz = p.Tz * 0.5 + (a.Tz + b.Tz) * 0.25,
                    Yaw = p.Yaw,
                    Pitch = p.Pitch,
                    Roll = p.Roll,
                    Rmse = p.Rmse,
                    Iterations = p.Iterations
                };
            }
            smoothed = poses.ToArray();
        }
        log.Add("Batch smooth: Laplace translacji (2 przebiegi).");
    }
}
