using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

public static partial class ContinuousScanAssembler
{
    private const double ContinuousMatchStepSeconds = 0.20;
    private const double GravityMs2 = 9.80665;
    private const double ContinuousIcpRmseMax = 0.40;
    private const double ContinuousIcpJumpMaxM = 1.25;
    private const double ContinuousIcpRotMaxDeg = 20.0;
    private const int ContinuousIcpMaxSamples = 40_000;

    /// <summary>
    /// Scan-to-map target for the whole walk. VoxelDownsample stops at its point limit and
    /// keeps the oldest voxels, so a capped map matched every later scan to the start area.
    /// This map has no cap; ICP gets only the part around the current scan.
    /// </summary>
    private sealed class LioVoxelMap(double voxel)
    {
        private const double BlockM = 2.0;
        private readonly HashSet<(int, int, int)> _voxels = new();
        private readonly Dictionary<(int, int, int), List<(double X, double Y, double Z)>> _blocks = new();

        public int Count => _voxels.Count;

        public void Add(PointCloudBuffer world)
        {
            for (int i = 0; i < world.Count; i++)
            {
                double x = world.OriginX + world.X[i], y = world.OriginY + world.Y[i], z = world.OriginZ + world.Z[i];
                if (!_voxels.Add(Key(x, y, z, voxel))) continue;
                var block = Key(x, y, z, BlockM);
                if (!_blocks.TryGetValue(block, out var list))
                    _blocks[block] = list = new List<(double, double, double)>(16);
                list.Add((x, y, z));
            }
        }

        public PointCloudBuffer Around(PointCloudBuffer world)
        {
            var dst = new PointCloudBuffer { Name = "local_map", ScannerKind = world.ScannerKind };
            var seen = new HashSet<(int, int, int)>();
            for (int i = 0; i < world.Count; i++)
            {
                var (bx, by, bz) = Key(
                    world.OriginX + world.X[i], world.OriginY + world.Y[i], world.OriginZ + world.Z[i], BlockM);
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    var block = (bx + dx, by + dy, bz + dz);
                    if (!seen.Add(block) || !_blocks.TryGetValue(block, out var list)) continue;
                    foreach (var p in list) dst.AddWorldPoint(p.X, p.Y, p.Z, 0);
                }
            }
            dst.Trim();
            return dst;
        }

        private static (int, int, int) Key(double x, double y, double z, double size) =>
            ((int)Math.Floor(x / size), (int)Math.Floor(y / size), (int)Math.Floor(z / size));
    }

    private sealed class ImuPoseTrack
    {
        public List<double> Time { get; } = new();
        public List<PointCloudIcp.RigidTransform> Pose { get; } = new();
        public List<double> Vx { get; } = new();
        public List<double> Vy { get; } = new();
        public List<double> Vz { get; } = new();
    }

    private sealed class LiveImuState
    {
        public DeskewAhrs.Quat Q;
        public double X, Y, Z, Vx, Vy, Vz;
        public double PrevT;
        public double BGx, BGy, BGz;
        public double AccelToG;
        public double GWx, GWy, GWz;
        public double BAx, BAy, BAz;
        public bool NegZ;
        public int StillCount;
        public double LastLidarStepM;
        public bool Seeded;
        public List<ImuSample> Recent { get; } = new();
    }

    /// <summary>
    /// Raw Mandeye path: IMU-rate poses, per-point deskew/merge by lidar time,
    /// short scan-to-map steps. IMU is integrated only up to the current step so
    /// the map can correct pose and velocity before the next lidar step.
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

        if (!TryInitLiveImu(imu, imuScale, msg, out var live) || live is null)
            return false;

        var track = new ImuPoseTrack();
        int imuIndex = 0;
        IntegrateLiveImuUntil(imu, imuScale, lidarMin - 0.25, live, track, ref imuIndex, lidarMin, lidarMax);

        var steps = BuildTimedSteps(frames, ContinuousMatchStepSeconds);
        if (steps.Count == 0) return false;

        var stepChunks = new List<PointCloudBuffer>(steps.Count);
        var stepPoses = new List<PointCloudIcp.RigidTransform>(steps.Count);
        var stepTraj = new List<TrajectoryPose>(steps.Count);
        var stepTimes = new List<double>(steps.Count);
        var localMap = new LioVoxelMap(profile.LocalMapVoxel);
        double rmseSum = 0;
        int rmseN = 0;
        int imuFallback = 0;
        int rejectInf = 0;
        int rejectGate = 0;
        var lastAccepted = PointCloudIcp.RigidTransform.Identity;
        bool haveAccepted = false;
        bool mergeSlice = true;

        for (int s = 0; s < steps.Count; s++)
        {
            ct.ThrowIfCancellationRequested();
            var (cloud, t0, t1) = steps[s];
            IntegrateLiveImuUntil(imu, imuScale, t1 + 0.01, live, track, ref imuIndex, lidarMin, lidarMax);
            if (track.Time.Count < 2) return false;

            double tMid = 0.5 * (t0 + t1);
            var predicted = InterpolateTrack(track, tMid);
            var placed = PlaceCloudByTrack(cloud, track);

            PointCloudIcp.RigidTransform accepted = predicted;
            mergeSlice = true;
            if (s == 0 || localMap.Count == 0 || placed.Count < 20)
            {
                accepted = predicted;
            }
            else
            {
                // No distance trim: the points it drops can be the only ones that hold the
                // scan along the walk, and the pose then slides. Huber handles the outliers.
                // No normal check or coarse pass: a 0.20 s slice has ~400 points, too few for
                // its own normals, and the coarse voxel can lock onto a slid match.
                var corr = AlignWorldCentered(
                    placed, localMap.Around(placed), predicted,
                    profile.MaxIterations, profile.VoxelSize, profile.PointToPlane, ContinuousIcpMaxSamples,
                    multiScale: false, trimmed: false, options.HuberIcp,
                    normalConsistency: false, options.PlanarMotionIcp);
                bool finite = double.IsFinite(corr.Rmse) && corr.Rmse <= ContinuousIcpRmseMax;
                var candidate = finite
                    ? PointCloudProcessingPipeline.ComposePublic(AsMatrix(corr), predicted)
                    : predicted;
                double jump = PoseJump(predicted, candidate);
                double rotDeg = DeskewAhrs.RotationAngleRad(predicted, candidate) * 180.0 / Math.PI;
                // IMU can look still during a smooth walk (|a|≈1 g, gyro≈0). Lidar must
                // still be allowed to move the pose; other LIO stacks do the same.
                // A 0.55 m gate dropped valid walk corrections (~0.6–0.8 m) and the IMU then ran away.
                if (finite && jump <= ContinuousIcpJumpMaxM && rotDeg <= ContinuousIcpRotMaxDeg)
                {
                    accepted = candidate;
                    rmseSum += corr.Rmse;
                    rmseN++;
                    ApplyWorldCorrectionToTrack(track, t0, t1, live, predicted, accepted);
                    accepted = InterpolateTrack(track, tMid);
                    placed = PlaceCloudByTrack(cloud, track);
                    ClampLiveSpeed(live, 1.2, 0.4);
                }
                else
                {
                    imuFallback++;
                    if (!finite) rejectInf++;
                    else rejectGate++;
                    accepted = predicted;
                    mergeSlice = false;
                    live.Vx *= 0.70;
                    live.Vy *= 0.70;
                    live.Vz *= 0.70;
                    ClampLiveSpeed(live, 1.2, 0.4);
                }
            }

            live.LastLidarStepM = haveAccepted ? PoseJump(lastAccepted, accepted) : 0;
            lastAccepted = accepted;
            haveAccepted = true;

            stepChunks.Add(cloud);
            stepPoses.Add(accepted);
            stepTimes.Add(tMid);
            stepTraj.Add(accepted.ToPose(tMid, $"clio_{s}"));
            if (mergeSlice)
            {
                localMap.Add(placed);
            }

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

        IntegrateLiveImuUntil(imu, imuScale, lidarMax + 0.25, live, track, ref imuIndex, lidarMin, lidarMax);

        if (imuFallback > 0)
            msg($"Continuous LIO: mapa zostawiła predykcję IMU na {imuFallback}/{Math.Max(1, steps.Count - 1)} krokach " +
                $"(RMSE niefinitywne {rejectInf}, bramka skoku {rejectGate}).");

        var odomStepPoses = stepPoses.Select(p => p).ToList();
        // Every step is already matched to the map of the whole walk. Pose-graph batch then
        // re-aligns single 0.20 s slices to each other, which overlap too little and bend the path.
        var slam = options.Slam;
        if (slam == SlamMethodId.PoseGraphBatch)
        {
            slam = SlamMethodId.None;
            msg("Continuous LIO: pose-graph batch pominięty — kroki są już dopasowane do mapy całej trasy.");
        }
        LioSlamPipeline.ApplySlamPublic(
            slam, stepChunks, stepPoses, stepTraj, log, progress, ct, options.GpsTrack,
            options.ClosedLoop);
        TrySurveyCloseBeforeMerge(folder, stepPoses, stepTraj, options.ClosedLoop, log, msg);
        WarpTrackByStepCorrections(track, stepTimes, odomStepPoses, stepPoses);
        SmoothTrackPositions(track, xyHalfWindowSeconds: 0.10, zHalfWindowSeconds: 0.10);

        var traj = TrackToTrajectory(track, lidarMin, lidarMax);
        var merged = MergeFramesByTrack(frames, track, "continuous_assembled");
        NoteCloudTrajBound(stepPoses, log, msg);

        TryCompareToSessionRef(folder ?? "", traj, out double? refLen, out double? poseRmse, log);
        double pathLen = TrajectoryLength(traj);
        double firstLastGap = LioSlamPipeline.FirstLastGapMeters(stepPoses);
        double avgRmse = rmseN > 0 ? rmseSum / rmseN : 0;
        var lioOpt = PipelineMethodCatalog.FindLio(options.Lio);
        var slamOpt = PipelineMethodCatalog.FindSlam(options.Slam);
        string summary =
            $"GeoAPP continuous LIO ({lioOpt.ShortLabel}+{slamOpt.ShortLabel}): pliki={frames.Length}, " +
            $"kroki={steps.Count}, IMU poz={traj.Count}, pkt={merged.Count:N0}, L≈{pathLen:F1} m, " +
            $"ICP RMSE≈{avgRmse:F3} m, first↔last≈{firstLastGap:F3} m, pętla={options.ClosedLoop}" +
            (refLen is double rl ? $", sesja FOSS L≈{rl:F1} m" : "") +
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

    private static bool TryInitLiveImu(
        List<ImuSample> imu, double imuScale, Action<string> msg, out LiveImuState? live)
    {
        live = null;
        int biasN = Math.Clamp(imu.Count / 20, 8, 80);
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
        live = new LiveImuState
        {
            Q = q,
            PrevT = imu[0].T * imuScale,
            BGx = bGx,
            BGy = bGy,
            BGz = bGz,
            AccelToG = accelToG,
            NegZ = negZ,
            GWx = (pose0.R00 * gAx + pose0.R01 * gAy + pose0.R02 * gAz) * accelToG * GravityMs2,
            GWy = (pose0.R10 * gAx + pose0.R11 * gAy + pose0.R12 * gAz) * accelToG * GravityMs2,
            GWz = (pose0.R20 * gAx + pose0.R21 * gAy + pose0.R22 * gAz) * accelToG * GravityMs2
        };
        return true;
    }

    private static void IntegrateLiveImuUntil(
        List<ImuSample> imu,
        double imuScale,
        double tEnd,
        LiveImuState live,
        ImuPoseTrack track,
        ref int imuIndex,
        double lidarMin,
        double lidarMax)
    {
        double dtDefault = ScannerSensorProfiles.ActiveContinuous.ImuDtSeconds;
        while (imuIndex < imu.Count)
        {
            double t = imu[imuIndex].T * imuScale;
            if (live.Seeded && t > tEnd) break;

            if (!live.Seeded)
            {
                live.PrevT = t;
                live.Seeded = true;
                AppendTrackSample(track, t, live, lidarMin, lidarMax);
                live.Recent.Add(imu[imuIndex]);
                imuIndex++;
                continue;
            }

            double dt = t - live.PrevT;
            if (dt <= 0 || dt > 0.05) dt = dtDefault;
            var sample = imu[imuIndex];
            double gx = sample.Gx - live.BGx;
            double gy = sample.Gy - live.BGy;
            double gz = sample.Gz - live.BGz;
            // Gyro only. Livox gravity is −Z; Madgwick accel assumes +Z up in world.
            live.Q = DeskewAhrs.MadgwickUpdate(live.Q, gx, gy, gz, 0, 0, 0, dt, 0);

            live.Recent.Add(sample);
            if (live.Recent.Count > 40) live.Recent.RemoveAt(0);

            double axG = sample.Ax * live.AccelToG;
            double ayG = sample.Ay * live.AccelToG;
            double azG = sample.Az * live.AccelToG;
            double aMag = Math.Sqrt(axG * axG + ayG * ayG + azG * azG);
            double gyroMag = Math.Sqrt(gx * gx + gy * gy + gz * gz);
            bool nearGravity = Math.Abs(aMag - 1.0) < 0.12;
            bool still = nearGravity && gyroMag < 0.08;
            live.StillCount = still ? live.StillCount + 1 : 0;

            // Slow blend (~12 s walking, ~3 s still at 200 Hz). A 0.25 s one read step
            // acceleration as tilt and overwrote the gyro and lidar attitude.
            // Continuous AHRS: gyro every sample, accel pitch/roll whenever |a|≈1 g.
            // Other LIO stacks (sesja FOSS Fusion/Madgwick/VQF, dense LIO) do the same;
            // they do not wait for a full stop before using the accelerometer.
            if (nearGravity && gyroMag < 0.80
                && TryEstimateImuPitchRoll(live.Recent, live.NegZ, out double pA, out double rA))
            {
                var gyroPose = DeskewAhrs.ToRigid(live.Q, live.X, live.Y, live.Z);
                double blend = live.StillCount >= 20 ? 0.0016 : 0.0004;
                double pitch = (1.0 - blend) * gyroPose.Pitch + blend * pA;
                double roll = (1.0 - blend) * gyroPose.Roll + blend * rA;
                live.Q = DeskewAhrs.FromRigid(PointCloudIcp.RigidTransform.FromYawPitchRoll(
                    gyroPose.Yaw, pitch, roll, live.X, live.Y, live.Z));
            }
            // ZUPT only when IMU looks stopped AND the last lidar step was tiny.
            // A smooth walk keeps |a|≈1 g and low gyro, same as standing.
            bool zupt = live.StillCount >= 12 && live.LastLidarStepM < 0.025;
            if (zupt)
            {
                live.Vx = 0;
                live.Vy = 0;
                live.Vz = 0;
            }

            var pose = DeskewAhrs.ToRigid(live.Q, live.X, live.Y, live.Z);
            double awx = (pose.R00 * axG + pose.R01 * ayG + pose.R02 * azG) * GravityMs2;
            double awy = (pose.R10 * axG + pose.R11 * ayG + pose.R12 * azG) * GravityMs2;
            double awz = (pose.R20 * axG + pose.R21 * ayG + pose.R22 * azG) * GravityMs2;
            if (zupt)
            {
                // Keep the gravity vector; estimate residual accel bias while stopped.
                live.BAx = 0.98 * live.BAx + 0.02 * (awx - live.GWx);
                live.BAy = 0.98 * live.BAy + 0.02 * (awy - live.GWy);
                live.BAz = 0.98 * live.BAz + 0.02 * (awz - live.GWz);
            }
            else
            {
                // 200 Hz pose: gyro/AHRS every sample, translation with the last lidar
                // velocity. Lidar resets that velocity on the next map step.
                live.X += live.Vx * dt;
                live.Y += live.Vy * dt;
                live.Z += live.Vz * dt;
            }

            live.PrevT = t;
            AppendTrackSample(track, t, live, lidarMin, lidarMax);
            imuIndex++;
        }
    }

    private static void AppendTrackSample(
        ImuPoseTrack track, double t, LiveImuState live, double lidarMin, double lidarMax)
    {
        if (t < lidarMin - 0.25 || t > lidarMax + 0.25) return;
        track.Time.Add(t);
        track.Pose.Add(DeskewAhrs.ToRigid(live.Q, live.X, live.Y, live.Z));
        track.Vx.Add(live.Vx);
        track.Vy.Add(live.Vy);
        track.Vz.Add(live.Vz);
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
            // Equal steps per file. A raw file lasts ~10.01 s; a fixed step left a ~10 ms
            // remainder whose few points gave ICP a badly constrained match.
            int count = Math.Max(1, (int)Math.Round(span / stepSeconds));
            for (int k = 0; k < count; k++)
            {
                double t0 = tMin + span * k / count;
                double t1 = k == count - 1 ? tMax : tMin + span * (k + 1) / count;
                var slice = SliceCloudByTime(frame, t0, t1, last: k == count - 1);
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
        int n = track.Time.Count;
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
        LiveImuState live,
        PointCloudIcp.RigidTransform predicted,
        PointCloudIcp.RigidTransform accepted)
    {
        var corr = PointCloudProcessingPipeline.ComposePublic(AsMatrix(accepted), InverseRigid(predicted));
        var identity = PointCloudIcp.RigidTransform.Identity;
        double span = Math.Max(1e-6, t1 - t0);
        for (int i = 0; i < track.Time.Count; i++)
        {
            // ICP measured one correction for the whole slice, so all of it moves. The blend
            // that keeps the IMU-rate polyline continuous runs over the step before t0.
            double u = Math.Clamp(1.0 - (t0 - track.Time[i]) / span, 0, 1);
            if (u <= 0) continue;
            var c = DeskewAhrs.SlerpRigid(identity, corr, u);
            track.Pose[i] = PointCloudProcessingPipeline.ComposePublic(c, track.Pose[i]);
            RotateVelocity(c, track.Vx[i], track.Vy[i], track.Vz[i],
                out double rvx, out double rvy, out double rvz);
            track.Vx[i] = rvx;
            track.Vy[i] = rvy;
            track.Vz[i] = rvz;
        }

        var livePose = DeskewAhrs.ToRigid(live.Q, live.X, live.Y, live.Z);
        var corrected = PointCloudProcessingPipeline.ComposePublic(corr, livePose);
        live.Q = DeskewAhrs.FromRigid(corrected);
        live.X = corrected.Tx;
        live.Y = corrected.Ty;
        live.Z = corrected.Tz;
        RotateVelocity(corr, live.Vx, live.Vy, live.Vz, out live.Vx, out live.Vy, out live.Vz);

        // Re-anchor speed over ~1 s so 0.20 s ICP jitter does not become a 1 m/s reverse.
        if (track.Time.Count >= 2)
        {
            int i1 = track.Time.Count - 1;
            int i0 = i1;
            while (i0 > 0 && track.Time[i1] - track.Time[i0] < 1.00)
                i0--;
            double dt = track.Time[i1] - track.Time[i0];
            if (dt > 1e-3)
            {
                double vx = (track.Pose[i1].Tx - track.Pose[i0].Tx) / dt;
                double vy = (track.Pose[i1].Ty - track.Pose[i0].Ty) / dt;
                double vz = (track.Pose[i1].Tz - track.Pose[i0].Tz) / dt;
                live.Vx = 0.65 * live.Vx + 0.35 * vx;
                live.Vy = 0.65 * live.Vy + 0.35 * vy;
                live.Vz = 0.65 * live.Vz + 0.35 * vz;
            }
        }
        _ = predicted;
    }


    private static void ClampLiveSpeed(LiveImuState live, double maxXy, double maxZ)
    {
        double vxy = Math.Sqrt(live.Vx * live.Vx + live.Vy * live.Vy);
        if (vxy > maxXy && vxy > 1e-9)
        {
            double s = maxXy / vxy;
            live.Vx *= s;
            live.Vy *= s;
        }
        if (live.Vz > maxZ) live.Vz = maxZ;
        if (live.Vz < -maxZ) live.Vz = -maxZ;
    }

    private static void SmoothTrackPositions(ImuPoseTrack track, double xyHalfWindowSeconds, double zHalfWindowSeconds)
    {
        int n = track.Time.Count;
        if (n < 3) return;
        var xs = new double[n];
        var ys = new double[n];
        var zs = new double[n];
        int j0 = 0, j1 = 0, k0 = 0, k1 = 0;
        for (int i = 0; i < n; i++)
        {
            double t = track.Time[i];
            while (j0 < n && track.Time[j0] < t - xyHalfWindowSeconds) j0++;
            while (j1 < n && track.Time[j1] <= t + xyHalfWindowSeconds) j1++;
            while (k0 < n && track.Time[k0] < t - zHalfWindowSeconds) k0++;
            while (k1 < n && track.Time[k1] <= t + zHalfWindowSeconds) k1++;
            double sx = 0, sy = 0, sz = 0;
            int nx = Math.Max(1, j1 - j0);
            int nz = Math.Max(1, k1 - k0);
            for (int j = j0; j < j1; j++)
            {
                sx += track.Pose[j].Tx;
                sy += track.Pose[j].Ty;
            }
            for (int k = k0; k < k1; k++)
                sz += track.Pose[k].Tz;
            xs[i] = sx / nx;
            ys[i] = sy / nx;
            zs[i] = sz / nz;
        }
        for (int i = 0; i < n; i++)
        {
            var p = track.Pose[i];
            track.Pose[i] = p.HasMatrix
                ? PointCloudIcp.RigidTransform.FromMatrixRows(
                    new[] { p.R00, p.R01, p.R02, xs[i] },
                    new[] { p.R10, p.R11, p.R12, ys[i] },
                    new[] { p.R20, p.R21, p.R22, zs[i] })
                : PointCloudIcp.RigidTransform.FromYawPitchRoll(p.Yaw, p.Pitch, p.Roll, xs[i], ys[i], zs[i]);
        }
    }

    private static void RotateVelocity(
        PointCloudIcp.RigidTransform corr, double vx, double vy, double vz,
        out double ox, out double oy, out double oz)
    {
        var m = AsMatrix(corr);
        ox = m.R00 * vx + m.R01 * vy + m.R02 * vz;
        oy = m.R10 * vx + m.R11 * vy + m.R12 * vz;
        oz = m.R20 * vx + m.R21 * vy + m.R22 * vz;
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

        for (int k = 0; k < track.Time.Count; k++)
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
        var traj = new List<TrajectoryPose>(track.Time.Count);
        for (int i = 0; i < track.Time.Count; i++)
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
        foreach (var cloud in frames)
        {
            if (cloud is null || cloud.Count == 0) continue;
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
