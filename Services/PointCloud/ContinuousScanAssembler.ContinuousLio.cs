using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

public static partial class ContinuousScanAssembler
{
    private const double ContinuousMatchStepSeconds = 0.10;
    private const double GravityMs2 = 9.80665;

    private sealed class ImuPoseTrack
    {
        public required double[] Time { get; init; }
        public required PointCloudIcp.RigidTransform[] Pose { get; init; }
        public required double[] Vx { get; init; }
        public required double[] Vy { get; init; }
        public required double[] Vz { get; init; }
    }

    /// <summary>
    /// Raw Mandeye path: IMU-rate poses, per-point deskew/merge by lidar time,
    /// short scan-to-map steps. Returns false when IMU or lidar time cannot run.
    /// </summary>
    private static bool TryAssembleContinuousRaw(
        PointCloudBuffer[] frames,
        List<ImuSample>?[] imuPerFrame,
        AssembleOptions options,
        LioOdometryProfile profile,
        Action<string> msg,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        List<string> log,
        string? folder,
        out AssembleResult? result)
    {
        result = null;
        if (!options.UseImuPrior) return false;
        var imu = ConcatImuSamples(imuPerFrame);
        if (imu.Count < 8) return false;
        if (!TryLidarTimeRange(frames, out double lidarMin, out double lidarMax))
            return false;

        double imuScale = DetectImuTimeScaleToSeconds(imu);
        double imuMin = imu[0].T * imuScale;
        double imuMax = imu[^1].T * imuScale;
        if (imuMax < lidarMin - 0.5 || imuMin > lidarMax + 0.5)
        {
            msg($"Continuous LIO skip: IMU [{imuMin:F3},{imuMax:F3}] s poza czasem lidaru [{lidarMin:F3},{lidarMax:F3}] s.");
            return false;
        }

        msg($"Continuous LIO: poza na próbce IMU ({ScannerSensorProfiles.ActiveContinuous.ImuRateHz} Hz), " +
            $"deskew/merge po czasie punktu, krok mapy {ContinuousMatchStepSeconds:0.00} s.");

        var track = IntegrateImuTrack(imu, imuScale, lidarMin, lidarMax, msg);
        if (track.Time.Length < 8) return false;

        var steps = BuildTimedSteps(frames, ContinuousMatchStepSeconds);
        if (steps.Count == 0) return false;

        var stepChunks = new List<PointCloudBuffer>(steps.Count);
        var stepPoses = new List<PointCloudIcp.RigidTransform>(steps.Count);
        var stepTraj = new List<TrajectoryPose>(steps.Count);
        var stepTimes = new List<double>(steps.Count);
        PointCloudBuffer? localMap = null;
        double rmseSum = 0;
        int rmseN = 0;
        int imuFallback = 0;

        for (int s = 0; s < steps.Count; s++)
        {
            ct.ThrowIfCancellationRequested();
            var (cloud, t0, t1) = steps[s];
            double tMid = 0.5 * (t0 + t1);
            var predicted = InterpolateTrack(track, tMid);
            var placed = PlaceCloudByTrack(cloud, track);

            PointCloudIcp.RigidTransform accepted = predicted;
            if (s == 0 || localMap is null || placed.Count < 40)
            {
                accepted = predicted;
            }
            else
            {
                var corr = AlignWorldCentered(
                    placed, localMap, predicted,
                    profile.MaxIterations, profile.VoxelSize, profile.PointToPlane, profile.MaxSamples,
                    options.MultiScaleIcp, options.TrimmedIcp, options.HuberIcp,
                    options.NormalConsistencyIcp, options.PlanarMotionIcp);
                if (double.IsFinite(corr.Rmse))
                {
                    accepted = PointCloudProcessingPipeline.ComposePublic(AsMatrix(corr), predicted);
                    rmseSum += corr.Rmse;
                    rmseN++;
                    ApplyWorldCorrectionToTrack(track, t0, t1, predicted, accepted);
                }
                else
                {
                    imuFallback++;
                    accepted = predicted;
                }
            }

            stepChunks.Add(cloud);
            stepPoses.Add(accepted);
            stepTimes.Add(tMid);
            stepTraj.Add(accepted.ToPose(tMid, $"clio_{s}"));
            localMap = PointCloudProcessingPipeline.MergeLocalMapPublic(
                localMap, cloud, accepted, profile.LocalMapMaxPoints, profile.LocalMapVoxel);

            if ((s % 8) == 0 || s + 1 == steps.Count)
            {
                msg($"Continuous LIO krok {s + 1}/{steps.Count}…");
                PointCloudProgress.Report(progress,
                    $"Continuous LIO {s + 1}/{steps.Count}…",
                    0.15 + 0.55 * ((s + 1) / (double)steps.Count),
                    "assemble",
                    JobEtaManual.Assemble.RemainingOdom(s + 1, steps.Count)
                    + JobEtaManual.Assemble.RemainingAfterOdom(steps.Count, options.Slam));
            }
        }

        if (imuFallback > 0)
            msg($"Continuous LIO: mapa bez ruchu, zostaje predykcja IMU na {imuFallback}/{Math.Max(1, steps.Count - 1)} krokach.");

        var odomStepPoses = stepPoses.Select(p => p).ToList();
        LioSlamPipeline.ApplySlamPublic(
            options.Slam, stepChunks, stepPoses, stepTraj, log, progress, ct, options.GpsTrack,
            options.ClosedLoop);
        TrySurveyCloseBeforeMerge(folder, stepPoses, stepTraj, options.ClosedLoop, log, msg);
        WarpTrackByStepCorrections(track, stepTimes, odomStepPoses, stepPoses);

        var traj = TrackToTrajectory(track, lidarMin, lidarMax);
        var merged = MergeFramesByTrack(frames, track, "continuous_assembled");
        NoteCloudTrajBound(stepPoses, log, msg);

        TryCompareToHdMapping(folder ?? "", traj, out double? refLen, out double? poseRmse, log);
        double pathLen = TrajectoryLength(traj);
        double firstLastGap = LioSlamPipeline.FirstLastGapMeters(stepPoses);
        double avgRmse = rmseN > 0 ? rmseSum / rmseN : 0;
        var lioOpt = PipelineMethodCatalog.FindLio(options.Lio);
        var slamOpt = PipelineMethodCatalog.FindSlam(options.Slam);
        string summary =
            $"GeoAPP continuous LIO ({lioOpt.ShortLabel}+{slamOpt.ShortLabel}): pliki={frames.Length}, " +
            $"kroki={steps.Count}, IMU poz={traj.Count}, pkt={merged.Count:N0}, L≈{pathLen:F1} m, " +
            $"ICP RMSE≈{avgRmse:F3} m, first↔last≈{firstLastGap:F3} m, pętla={options.ClosedLoop}" +
            (refLen is double rl ? $", HDMapping L≈{rl:F1} m" : "") +
            (poseRmse is double pr ? $", ΔL-step RMSE≈{pr:F3} m" : "");
        msg(summary);
        PointCloudProgress.Report(progress, summary, 1, "assemble", 0);

        result = new AssembleResult
        {
            Cloud = merged,
            Trajectory = traj,
            Summary = summary,
            Log = log,
            TrajectoryLengthMeters = pathLen,
            FramesUsed = frames.Length,
            MeanIcpRmse = avgRmse,
            FirstLastGapMeters = firstLastGap,
            ReferenceLengthMeters = refLen,
            PoseRmseVsReferenceMeters = poseRmse
        };
        return true;
    }

    private static List<ImuSample> ConcatImuSamples(List<ImuSample>?[] imuPerFrame)
    {
        var all = new List<ImuSample>();
        foreach (var frame in imuPerFrame)
        {
            if (frame is null) continue;
            all.AddRange(frame);
        }
        all.Sort((a, b) => a.T.CompareTo(b.T));
        return all;
    }

    private static bool TryLidarTimeRange(IReadOnlyList<PointCloudBuffer> frames, out double tMin, out double tMax)
    {
        tMin = double.PositiveInfinity;
        tMax = double.NegativeInfinity;
        bool any = false;
        foreach (var cloud in frames)
        {
            if (cloud is null || !cloud.HasTime || cloud.Time is null || cloud.Count == 0)
                continue;
            for (int i = 0; i < cloud.Count; i++)
            {
                double t = cloud.Time[i];
                if (!double.IsFinite(t)) continue;
                if (t < tMin) tMin = t;
                if (t > tMax) tMax = t;
                any = true;
            }
        }
        return any && tMax > tMin;
    }

    private static ImuPoseTrack IntegrateImuTrack(
        List<ImuSample> imu,
        double imuScale,
        double lidarMin,
        double lidarMax,
        Action<string> msg)
    {
        int biasN = Math.Clamp(imu.Count / 20, 4, 40);
        double bGx = 0, bGy = 0, bGz = 0, gAx = 0, gAy = 0, gAz = 0;
        for (int i = 0; i < biasN; i++)
        {
            bGx += imu[i].Gx; bGy += imu[i].Gy; bGz += imu[i].Gz;
            gAx += imu[i].Ax; gAy += imu[i].Ay; gAz += imu[i].Az;
        }
        bGx /= biasN; bGy /= biasN; bGz /= biasN;
        gAx /= biasN; gAy /= biasN; gAz /= biasN;
        double gMag = Math.Sqrt(gAx * gAx + gAy * gAy + gAz * gAz);
        double accelToG = gMag > 3.0 ? 1.0 / GravityMs2 : 1.0;
        bool negZ = gAz < 0;
        var biasWindow = imu.GetRange(0, Math.Min(imu.Count, Math.Max(biasN, 8)));
        if (!TryEstimateImuPitchRoll(biasWindow, negZ, out double pitch0, out double roll0))
        {
            pitch0 = 0;
            roll0 = 0;
        }

        msg($"Continuous LIO attitude: gravity {(negZ ? "−Z" : "+Z")}, " +
            $"start pitch={pitch0 * 180.0 / Math.PI:F1}° roll={roll0 * 180.0 / Math.PI:F1}° (bez zerowania).");

        var q = DeskewAhrs.FromRigid(PointCloudIcp.RigidTransform.FromYawPitchRoll(0, pitch0, roll0, 0, 0, 0));
        var pose0 = DeskewAhrs.ToRigid(q, 0, 0, 0);
        double gWx = (pose0.R00 * gAx + pose0.R01 * gAy + pose0.R02 * gAz) * accelToG * GravityMs2;
        double gWy = (pose0.R10 * gAx + pose0.R11 * gAy + pose0.R12 * gAz) * accelToG * GravityMs2;
        double gWz = (pose0.R20 * gAx + pose0.R21 * gAy + pose0.R22 * gAz) * accelToG * GravityMs2;

        var times = new List<double>(imu.Count);
        var poses = new List<PointCloudIcp.RigidTransform>(imu.Count);
        var vxL = new List<double>(imu.Count);
        var vyL = new List<double>(imu.Count);
        var vzL = new List<double>(imu.Count);
        double vx = 0, vy = 0, vz = 0, x = 0, y = 0, z = 0;
        double prevT = imu[0].T * imuScale;
        double dtDefault = ScannerSensorProfiles.ActiveContinuous.ImuDtSeconds;

        for (int i = 0; i < imu.Count; i++)
        {
            double t = imu[i].T * imuScale;
            if (i > 0)
            {
                double dt = t - prevT;
                if (dt <= 0 || dt > 0.05) dt = dtDefault;
                double gx = imu[i].Gx - bGx;
                double gy = imu[i].Gy - bGy;
                double gz = imu[i].Gz - bGz;
                q = DeskewAhrs.MadgwickUpdate(q, gx, gy, gz, 0, 0, 0, dt, 0);
                var gyroPose = DeskewAhrs.ToRigid(q, x, y, z);
                var sample = new List<ImuSample> { imu[i] };
                if (TryEstimateImuPitchRoll(sample, negZ, out double pA, out double rA)
                    || TryEstimateImuPitchRoll(biasWindow, negZ, out pA, out rA))
                {
                    double pitch = 0.98 * gyroPose.Pitch + 0.02 * pA;
                    double roll = 0.98 * gyroPose.Roll + 0.02 * rA;
                    gyroPose = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                        gyroPose.Yaw, pitch, roll, x, y, z);
                    q = DeskewAhrs.FromRigid(gyroPose);
                }

                double ax = imu[i].Ax * accelToG;
                double ay = imu[i].Ay * accelToG;
                double az = imu[i].Az * accelToG;
                double awx = (gyroPose.R00 * ax + gyroPose.R01 * ay + gyroPose.R02 * az) * GravityMs2;
                double awy = (gyroPose.R10 * ax + gyroPose.R11 * ay + gyroPose.R12 * az) * GravityMs2;
                double awz = (gyroPose.R20 * ax + gyroPose.R21 * ay + gyroPose.R22 * az) * GravityMs2;
                vx += (awx - gWx) * dt;
                vy += (awy - gWy) * dt;
                vz += (awz - gWz) * dt;
                x += vx * dt;
                y += vy * dt;
                z += vz * dt;
            }
            prevT = t;
            if (t < lidarMin - 0.25 || t > lidarMax + 0.25) continue;
            var pose = DeskewAhrs.ToRigid(q, x, y, z);
            times.Add(t);
            poses.Add(pose);
            vxL.Add(vx);
            vyL.Add(vy);
            vzL.Add(vz);
        }

        return new ImuPoseTrack
        {
            Time = times.ToArray(),
            Pose = poses.ToArray(),
            Vx = vxL.ToArray(),
            Vy = vyL.ToArray(),
            Vz = vzL.ToArray()
        };
    }

    private static List<(PointCloudBuffer Cloud, double T0, double T1)> BuildTimedSteps(
        IReadOnlyList<PointCloudBuffer> frames, double stepSeconds)
    {
        var steps = new List<(PointCloudBuffer, double, double)>();
        foreach (var frame in frames)
        {
            if (frame is null || frame.Count == 0 || !frame.HasTime || frame.Time is null)
                continue;
            if (!TryTimeSpan(frame, out double tMin, out double span) || span < 1e-6)
            {
                steps.Add((frame, frame.Time[0], frame.Time[0]));
                continue;
            }
            double tMax = tMin + span;
            for (double t0 = tMin; t0 < tMax - 1e-9; t0 += stepSeconds)
            {
                double t1 = Math.Min(tMax, t0 + stepSeconds);
                var slice = SliceCloudByTime(frame, t0, t1, last: t1 >= tMax - 1e-9);
                if (slice.Count >= 20)
                    steps.Add((slice, t0, t1));
            }
        }
        return steps;
    }

    private static PointCloudBuffer SliceCloudByTime(PointCloudBuffer src, double t0, double t1, bool last)
    {
        var dst = new PointCloudBuffer { Name = src.Name, ScannerKind = src.ScannerKind, SourcePath = src.SourcePath };
        dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        if (src.HasTime) dst.EnableTimeChannel();
        if (src.HasClassification) dst.EnableClassificationChannel();
        for (int i = 0; i < src.Count; i++)
        {
            double t = src.Time![i];
            bool hit = last ? t >= t0 && t <= t1 + 1e-12 : t >= t0 && t < t1;
            if (!hit) continue;
            dst.AddLocalPoint(src.X[i], src.Y[i], src.Z[i], src.Intensity[i], src.R[i], src.G[i], src.B[i],
                t, src.HasClassification ? src.Classification[i] : null);
        }
        dst.Trim();
        return dst;
    }

    private static PointCloudIcp.RigidTransform InterpolateTrack(ImuPoseTrack track, double t)
    {
        int n = track.Time.Length;
        if (n == 0) return PointCloudIcp.RigidTransform.Identity;
        if (t <= track.Time[0]) return track.Pose[0];
        if (t >= track.Time[n - 1]) return track.Pose[n - 1];
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (track.Time[mid] <= t) lo = mid;
            else hi = mid;
        }
        double span = track.Time[hi] - track.Time[lo];
        double u = span > 1e-12 ? (t - track.Time[lo]) / span : 0;
        return DeskewAhrs.SlerpRigid(track.Pose[lo], track.Pose[hi], u);
    }

    private static PointCloudBuffer PlaceCloudByTrack(PointCloudBuffer src, ImuPoseTrack track)
    {
        var dst = new PointCloudBuffer { Name = src.Name + "_w", ScannerKind = src.ScannerKind };
        if (src.HasTime) dst.EnableTimeChannel();
        for (int i = 0; i < src.Count; i++)
        {
            double t = src.HasTime && src.Time is not null ? src.Time[i] : track.Time[0];
            var pose = InterpolateTrack(track, t);
            pose.Apply(src.OriginX + src.X[i], src.OriginY + src.Y[i], src.OriginZ + src.Z[i],
                out double wx, out double wy, out double wz);
            dst.AddWorldPoint(wx, wy, wz, src.Intensity[i], src.R[i], src.G[i], src.B[i],
                src.HasTime ? src.Time![i] : null);
        }
        dst.Trim();
        return dst;
    }

    private static void ApplyWorldCorrectionToTrack(
        ImuPoseTrack track,
        double t0,
        double t1,
        PointCloudIcp.RigidTransform predicted,
        PointCloudIcp.RigidTransform accepted)
    {
        var corr = PointCloudProcessingPipeline.ComposePublic(AsMatrix(accepted), InverseRigid(predicted));
        for (int i = 0; i < track.Time.Length; i++)
        {
            if (track.Time[i] + 1e-9 < t0) continue;
            track.Pose[i] = PointCloudProcessingPipeline.ComposePublic(corr, track.Pose[i]);
        }
        _ = t1;
    }

    private static void WarpTrackByStepCorrections(
        ImuPoseTrack track,
        List<double> stepTimes,
        List<PointCloudIcp.RigidTransform> odomPoses,
        List<PointCloudIcp.RigidTransform> slamPoses)
    {
        int n = Math.Min(stepTimes.Count, Math.Min(odomPoses.Count, slamPoses.Count));
        if (n == 0) return;
        var corr = new PointCloudIcp.RigidTransform[n];
        for (int i = 0; i < n; i++)
            corr[i] = PointCloudProcessingPipeline.ComposePublic(AsMatrix(slamPoses[i]), InverseRigid(odomPoses[i]));

        for (int k = 0; k < track.Time.Length; k++)
        {
            double t = track.Time[k];
            int i1 = 0;
            while (i1 < n - 1 && stepTimes[i1] < t) i1++;
            int i0 = Math.Max(0, i1 - (stepTimes[i1] >= t ? 1 : 0));
            if (i1 == 0) i0 = 0;
            double u = 0;
            if (i1 != i0)
            {
                double span = stepTimes[i1] - stepTimes[i0];
                u = span > 1e-12 ? Math.Clamp((t - stepTimes[i0]) / span, 0, 1) : 0;
            }
            var c = DeskewAhrs.SlerpRigid(corr[i0], corr[i1], u);
            track.Pose[k] = PointCloudProcessingPipeline.ComposePublic(c, track.Pose[k]);
        }
    }

    private static List<TrajectoryPose> TrackToTrajectory(ImuPoseTrack track, double lidarMin, double lidarMax)
    {
        var traj = new List<TrajectoryPose>(track.Time.Length);
        for (int i = 0; i < track.Time.Length; i++)
        {
            if (track.Time[i] < lidarMin - 1e-6 || track.Time[i] > lidarMax + 1e-6)
                continue;
            traj.Add(track.Pose[i].ToPose(track.Time[i], $"imu_{i}"));
        }
        return traj;
    }

    private static PointCloudBuffer MergeFramesByTrack(
        IReadOnlyList<PointCloudBuffer> frames, ImuPoseTrack track, string name)
    {
        var world = new PointCloudBuffer { Name = name, ScannerKind = ScannerKind.Mls };
        long expected = 0;
        foreach (var cloud in frames)
        {
            if (cloud is null || cloud.Count == 0) continue;
            expected += cloud.Count;
            for (int i = 0; i < cloud.Count; i++)
            {
                double t = cloud.HasTime && cloud.Time is not null ? cloud.Time[i] : track.Time[0];
                var pose = InterpolateTrack(track, t);
                pose.Apply(cloud.OriginX + cloud.X[i], cloud.OriginY + cloud.Y[i], cloud.OriginZ + cloud.Z[i],
                    out double wx, out double wy, out double wz);
                world.AddWorldPoint(wx, wy, wz, cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i],
                    cloud.HasTime ? cloud.Time![i] : null,
                    cloud.HasClassification ? cloud.Classification[i] : null);
            }
        }
        world.Trim();
        world.RecalculateBounds();
        if (world.Count != expected)
        {
            // Keep going; count mismatch is logged by the caller summary.
        }
        return world;
    }

    private static double CloudMidTimeSeconds(PointCloudBuffer cloud, double fallback)
    {
        if (cloud is null || !cloud.HasTime || cloud.Time is null || cloud.Count == 0)
            return fallback;
        if (!TryTimeSpan(cloud, out double tMin, out double span))
            return cloud.Time[0];
        return tMin + 0.5 * span;
    }

    private static PrimaryMergeResult MergeWorldByPointTimes(
        IReadOnlyList<PointCloudBuffer> primaryWindows,
        IReadOnlyList<int> primarySourceFrame,
        IReadOnlyList<int> windowPrimary,
        IReadOnlyList<PointCloudIcp.RigidTransform> windowPoses,
        IReadOnlyList<TrajectoryPose> windowTrajectory,
        string name,
        List<string> log,
        Action<string>? msg = null)
    {
        var world = new PointCloudBuffer { Name = name, ScannerKind = ScannerKind.Mls };
        var poses = new List<PointCloudIcp.RigidTransform>();
        var traj = new List<TrajectoryPose>();
        if (primaryWindows.Count == 0 || windowPoses.Count == 0)
        {
            world.Trim();
            return new PrimaryMergeResult { Cloud = world, Poses = poses, Trajectory = traj };
        }

        long expectedPts = 0;
        int merged = 0;
        for (int p = 0; p < primaryWindows.Count; p++)
        {
            var cloud = primaryWindows[p];
            if (cloud is null || cloud.Count == 0) continue;
            expectedPts += cloud.Count;
            bool perPoint = cloud.HasTime && cloud.Time is not null;
            int mid = 0;
            var midIdx = BuildPrimaryPoseIndices(windowPrimary, windowPoses.Count);
            if (p < midIdx.Length && midIdx[p] >= 0) mid = midIdx[p];

            var localTimes = new List<double>();
            var localPoses = new List<PointCloudIcp.RigidTransform>();
            for (int w = 0; w < windowPrimary.Count && w < windowPoses.Count; w++)
            {
                if (windowPrimary[w] != p) continue;
                localTimes.Add(w < windowTrajectory.Count ? windowTrajectory[w].Time : w);
                localPoses.Add(windowPoses[w]);
            }
            if (localPoses.Count == 0)
            {
                localTimes.Add(mid < windowTrajectory.Count ? windowTrajectory[mid].Time : mid);
                localPoses.Add(windowPoses[Math.Clamp(mid, 0, windowPoses.Count - 1)]);
            }

            for (int i = 0; i < cloud.Count; i++)
            {
                PointCloudIcp.RigidTransform pose;
                if (perPoint && localPoses.Count > 1 && TryTimeSpan(cloud, out double tMin, out double span) && span > 1e-12)
                {
                    double u = Math.Clamp((cloud.Time![i] - tMin) / span, 0, 1);
                    double t0 = localTimes[0], t1 = localTimes[^1];
                    pose = InterpolatePoseSeries(localTimes, localPoses, t0 + u * (t1 - t0));
                }
                else if (perPoint)
                    pose = localPoses[0];
                else
                    pose = windowPoses[Math.Clamp(mid, 0, windowPoses.Count - 1)];
                pose.Apply(cloud.OriginX + cloud.X[i], cloud.OriginY + cloud.Y[i], cloud.OriginZ + cloud.Z[i],
                    out double wx, out double wy, out double wz);
                world.AddWorldPoint(wx, wy, wz, cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i],
                    perPoint ? cloud.Time![i] : null,
                    cloud.HasClassification ? cloud.Classification[i] : null);
            }
            poses.Add(windowPoses[Math.Clamp(mid, 0, windowPoses.Count - 1)]);
            int src = p < primarySourceFrame.Count ? primarySourceFrame[p] : p;
            double tPose = mid < windowTrajectory.Count
                ? windowTrajectory[mid].Time
                : CloudMidTimeSeconds(cloud, mid);
            traj.Add(windowPoses[Math.Clamp(mid, 0, windowPoses.Count - 1)].ToPose(tPose, $"primary_{p}_f{src}"));
            merged++;
        }

        world.Trim();
        world.RecalculateBounds();
        string line =
            $"Cloud merge: {merged} primary po czasie punktu (odom {windowPoses.Count} poz; pkt={world.Count:N0}).";
        log.Add(line);
        msg?.Invoke(line);
        if (world.Count != expectedPts)
        {
            string dup = $"Cloud merge GUARD FAIL: pkt={world.Count} ≠ Σprimary={expectedPts}.";
            log.Add(dup);
            msg?.Invoke(dup);
        }
        return new PrimaryMergeResult { Cloud = world, Poses = poses, Trajectory = traj };
    }

    private static PointCloudIcp.RigidTransform InterpolatePoseSeries(
        IReadOnlyList<double> times,
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        double t)
    {
        int n = Math.Min(times.Count, poses.Count);
        if (n == 0) return PointCloudIcp.RigidTransform.Identity;
        if (t <= times[0]) return poses[0];
        if (t >= times[n - 1]) return poses[n - 1];
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (times[mid] <= t) lo = mid;
            else hi = mid;
        }
        double span = times[hi] - times[lo];
        double u = span > 1e-12 ? (t - times[lo]) / span : 0;
        return DeskewAhrs.SlerpRigid(poses[lo], poses[hi], u);
    }
}
