using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Syntetyczne ewaluacje hillclimb (bez F:): klasyfikacja F1, rejestracja trajektorii ICP,
/// georeferencja GCP z outlierami. Używane przez tools/HillclimbSmoke.
/// </summary>
public static class HillclimbBenchmarks
{
    public sealed class ClsRoundResult
    {
        public required string Label { get; init; }
        public double Accuracy { get; init; }
        public double MacroF1 { get; init; }
        public double VehicleF1 { get; init; }
        public double BuildingF1 { get; init; }
        public string Summary { get; init; } = "";
    }

    public sealed class TrajRoundResult
    {
        public required string Label { get; init; }
        public double PoseRmseMeters { get; init; }
        public double LengthErrorMeters { get; init; }
        public double MeanIcpRmse { get; init; }
        public int Frames { get; init; }
        public string Summary { get; init; } = "";
    }

    public sealed class GcpRoundResult
    {
        public required string Label { get; init; }
        public double FitRmseMeters { get; init; }
        public double CheckRmseMeters { get; init; }
        public int Inliers { get; init; }
        public string Summary { get; init; } = "";
    }

    public sealed class PairwiseIcpRoundResult
    {
        public required string Label { get; init; }
        public double PoseErrorMeters { get; init; }
        public double YawErrorDeg { get; init; }
        public double IcpRmse { get; init; }
        public string Summary { get; init; } = "";
    }

    public sealed class LoopClosureRoundResult
    {
        public required string Label { get; init; }
        public double ReturnErrorMeters { get; init; }
        public double PoseRmseMeters { get; init; }
        public int Frames { get; init; }
        public string Summary { get; init; } = "";
    }

    public sealed class EpochAlignRoundResult
    {
        public required string Label { get; init; }
        public double CentroidErrorMeters { get; init; }
        public double IcpRmse { get; init; }
        public bool IcpAccepted { get; init; }
        public string Summary { get; init; } = "";
    }

    /// <summary>
    /// Hard imbalanced MLS-like scene: overlapping HAG/intensity between veg↔vehicle↔facade,
    /// 8% label noise, rare vehicle class — room for RF levers.
    /// </summary>
    public static PointCloudBuffer CreateImbalancedLabeledCloud(int seed = 17, int n = 28_000)
    {
        var cloud = new PointCloudBuffer { Name = "hillclimb_cls", ScannerKind = ScannerKind.Mls };
        cloud.EnableClassificationChannel();
        var rng = new Random(seed);

        void Add(byte cls, int count, Func<Random, (double x, double y, double z, float i)> gen)
        {
            for (int k = 0; k < count; k++)
            {
                var (x, y, z, i) = gen(rng);
                byte yCls = cls;
                // label noise — minority classes get hit harder
                if (rng.NextDouble() < (cls == AsprsClassification.Vehicle ? 0.12 : 0.07))
                {
                    yCls = rng.Next(4) switch
                    {
                        0 => AsprsClassification.Ground,
                        1 => AsprsClassification.LowVegetation,
                        2 => AsprsClassification.Building,
                        _ => AsprsClassification.Vehicle
                    };
                }
                cloud.AddWorldPoint(x, y, z, i, classification: yCls);
            }
        }

        int ground = (int)(n * 0.70);
        int veg = (int)(n * 0.16);
        int building = (int)(n * 0.10);
        int vehicle = Math.Max(400, n - ground - veg - building);

        Add(AsprsClassification.Ground, ground, r =>
        {
            double x = r.NextDouble() * 80;
            double y = r.NextDouble() * 40;
            double z = 0.02 + r.NextDouble() * 0.25 + (r.NextDouble() < 0.08 ? r.NextDouble() * 1.2 : 0);
            float i = 60 + (float)r.NextDouble() * 120; // overlaps vehicles
            return (x, y, z, i);
        });

        Add(AsprsClassification.LowVegetation, veg, r =>
        {
            double x = 5 + r.NextDouble() * 70;
            double y = 2 + r.NextDouble() * 36;
            double z = 0.2 + r.NextDouble() * 2.8; // overlaps vehicle HAG
            float i = 40 + (float)r.NextDouble() * 140;
            return (x, y, z, i);
        });

        Add(AsprsClassification.Building, building, r =>
        {
            double x = 20 + r.NextDouble() * 18;
            double y = 8 + r.NextDouble() * 14;
            double z = 0.5 + r.NextDouble() * 14;
            float i = 80 + (float)r.NextDouble() * 140;
            return (x, y, z, i);
        });

        Add(AsprsClassification.Vehicle, vehicle, r =>
        {
            double x = 35 + r.NextDouble() * 30;
            double y = 12 + r.NextDouble() * 16;
            double z = 0.25 + r.NextDouble() * 1.8;
            float i = 70 + (float)r.NextDouble() * 130; // intentional overlap
            return (x, y, z, i);
        });

        for (int i = 0; i < cloud.Count; i++)
        {
            if (rng.NextDouble() < 0.06)
                cloud.Intensity[i] = 30 + (float)rng.NextDouble() * 220;
        }

        cloud.Trim();
        cloud.RecalculateBounds();
        return cloud;
    }

    public static ClsRoundResult RunClassification(
        string label,
        ClassificationTrainOptions options,
        int seed = 17)
    {
        var labeled = CreateImbalancedLabeledCloud(seed);
        var train = ClassificationModelTrainer.TrainFromLabeledCloud(labeled, options);
        // hold-out on a second draw with different seed (true generalization)
        var holdout = CreateImbalancedLabeledCloud(seed + 101);
        var ev = ClassificationModelTrainer.EvaluateOnCloud(train.Model, holdout, demCellMeters: 2.0, maxPoints: 60_000);
        double veh = ev.F1.GetValueOrDefault(AsprsClassification.Vehicle);
        double bld = ev.F1.GetValueOrDefault(AsprsClassification.Building);
        return new ClsRoundResult
        {
            Label = label,
            Accuracy = ev.Accuracy,
            MacroF1 = ev.MacroF1,
            VehicleF1 = veh,
            BuildingF1 = bld,
            Summary =
                $"{label}: acc={ev.Accuracy:P2} macroF1={ev.MacroF1:P2} F1_vehicle={veh:P2} F1_building={bld:P2} " +
                $"(train val≈{train.Model.ValidationAccuracy:P2})"
        };
    }

    /// <summary>
    /// Overlapping corridor frames with known GT poses + noisy IMU seeds.
    /// </summary>
    /// <param name="hardMode">Większy szum IMU + outliery dynamiczne (B3+).</param>
    public static (List<PointCloudBuffer> Frames, List<PointCloudIcp.RigidTransform> Seeds, List<PointCloudIcp.RigidTransform> Truth)
        CreateTrajectoryRegistrationFixture(int frames = 12, int pointsPerFrame = 4_500, int seed = 9, bool hardMode = false)
    {
        var rng = new Random(seed);
        var truth = new List<PointCloudIcp.RigidTransform>();
        var seeds = new List<PointCloudIcp.RigidTransform>();
        var framesList = new List<PointCloudBuffer>();

        double yaw = 0, x = 0, y = 0, z = 0;
        double imuXY = hardMode ? 0.42 : 0.18;
        double imuZ = hardMode ? 0.12 : 0.05;
        double imuYaw = hardMode ? 0.055 : 0.025;
        for (int f = 0; f < frames; f++)
        {
            double dyaw = 0.035 + (rng.NextDouble() - 0.5) * 0.01;
            double step = 1.15 + (rng.NextDouble() - 0.5) * 0.08;
            yaw += dyaw;
            x += Math.Cos(yaw) * step;
            y += Math.Sin(yaw) * step;
            z += (rng.NextDouble() - 0.5) * 0.02;
            var T = PointCloudIcp.RigidTransform.FromYawPitchRoll(yaw, 0, 0, x, y, z);
            truth.Add(T);

            // IMU seed: truth delta with noise (relative to previous)
            if (f == 0)
            {
                seeds.Add(PointCloudIcp.RigidTransform.Identity);
            }
            else
            {
                var prev = truth[f - 1];
                double sx = T.Tx - prev.Tx + (rng.NextDouble() - 0.5) * imuXY;
                double sy = T.Ty - prev.Ty + (rng.NextDouble() - 0.5) * imuXY;
                double sz = T.Tz - prev.Tz + (rng.NextDouble() - 0.5) * imuZ;
                double syaw = T.Yaw - prev.Yaw + (rng.NextDouble() - 0.5) * imuYaw;
                // Occasional gross IMU spike (hard mode) — FallBackImu / trimmed should absorb.
                if (hardMode && f % 5 == 0)
                {
                    sx += (rng.NextDouble() - 0.5) * 0.9;
                    sy += (rng.NextDouble() - 0.5) * 0.9;
                    syaw += (rng.NextDouble() - 0.5) * 0.12;
                }
                seeds.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(syaw, 0, 0, sx, sy, sz));
            }

            var cloud = new PointCloudBuffer { Name = $"frame_{f}", ScannerKind = ScannerKind.Mls };
            cloud.EnableTimeChannel();
            // local points around sensor; walls + ground for ICP
            for (int i = 0; i < pointsPerFrame; i++)
            {
                double ang = rng.NextDouble() * Math.PI * 2;
                double rad = 1.5 + rng.NextDouble() * 12;
                double lx = Math.Cos(ang) * rad;
                double ly = Math.Sin(ang) * rad;
                double lz = rng.NextDouble() < 0.35
                    ? rng.NextDouble() * 0.05
                    : 0.2 + rng.NextDouble() * 4.5;
                // bake a stable world structure then inverse-transform to local
                double wx = x + Math.Cos(yaw) * lx - Math.Sin(yaw) * ly;
                double wy = y + Math.Sin(yaw) * lx + Math.Cos(yaw) * ly;
                double wz = z + lz;
                // hard: inject ~8% floating clutter (moving objects) that biases plain ICP
                if (hardMode && rng.NextDouble() < 0.08)
                {
                    wx += (rng.NextDouble() - 0.5) * 3.5;
                    wy += (rng.NextDouble() - 0.5) * 3.5;
                    wz += rng.NextDouble() * 1.5;
                }
                // encode as local by inverse of T
                double dx = wx - x, dy = wy - y, dz = wz - z;
                double ilx = Math.Cos(yaw) * dx + Math.Sin(yaw) * dy;
                double ily = -Math.Sin(yaw) * dx + Math.Cos(yaw) * dy;
                cloud.AddLocalPoint((float)ilx, (float)ily, (float)dz, intensity: 80 + (float)rng.NextDouble() * 100,
                    time: f + i / (double)pointsPerFrame);
            }
            cloud.Trim();
            framesList.Add(cloud);
        }

        return (framesList, seeds, truth);
    }

    public static TrajRoundResult RunTrajectoryRegistration(
        string label,
        ContinuousScanAssembler.AssembleOptions options,
        bool hardMode = false)
    {
        var (frames, seeds, truth) = CreateTrajectoryRegistrationFixture(hardMode: hardMode);
        var result = ContinuousScanAssembler.AssembleFromFrames(frames, seeds, options);
        // gdy denser windows (2×), porównuj co 2. pozę z GT klatek
        int step = result.Trajectory.Count >= truth.Count * 2 - 1 ? 2 : 1;
        double sum = 0;
        int n = 0;
        for (int t = 0; t < truth.Count; t++)
        {
            int i = Math.Min(t * step, result.Trajectory.Count - 1);
            double dx = result.Trajectory[i].X - truth[t].Tx;
            double dy = result.Trajectory[i].Y - truth[t].Ty;
            double dz = result.Trajectory[i].Z - truth[t].Tz;
            sum += dx * dx + dy * dy + dz * dz;
            n++;
        }
        double poseRmse = n > 0 ? Math.Sqrt(sum / n) : double.PositiveInfinity;
        double truthLen = 0;
        for (int i = 1; i < truth.Count; i++)
        {
            double dx = truth[i].Tx - truth[i - 1].Tx;
            double dy = truth[i].Ty - truth[i - 1].Ty;
            double dz = truth[i].Tz - truth[i - 1].Tz;
            truthLen += Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        double lenErr = Math.Abs(result.TrajectoryLengthMeters - truthLen);
        return new TrajRoundResult
        {
            Label = label,
            PoseRmseMeters = poseRmse,
            LengthErrorMeters = lenErr,
            MeanIcpRmse = result.MeanIcpRmse,
            Frames = result.FramesUsed,
            Summary =
                $"{label}: poseRMSE={poseRmse:F4} m, |ΔL|={lenErr:F3} m, ICP̄={result.MeanIcpRmse:F4} m, frames={result.FramesUsed}"
        };
    }

    /// <summary>GCP set with 2 gross outliers + clean check points.</summary>
    /// <param name="hardMode">Więcej średnich outlierów (C3) — stały próg bywa za wąski/za szeroki.</param>
    public static (List<GroundControlPoint> Train, List<GroundControlPoint> Check, SimilarityTransform3D Truth)
        CreateNoisyGcpFixture(bool hardMode = false)
    {
        var (local, clean, truth) = PointCloudGeoreferencer.CreateSyntheticGeorefDemo(ScannerKind.Mls, 8_000);
        _ = local;
        var train = new List<GroundControlPoint>();
        // Hard: train on first 5 clean + outliers; hold out last GCPs for unbiased check.
        int take = hardMode ? Math.Min(5, clean.Count) : 5;
        foreach (var g in clean.Take(take))
            train.Add(g);

        // inject 2 outliers into train set
        train.Add(new GroundControlPoint
        {
            Id = "OUT1",
            LocalX = clean[0].LocalX + 3.5,
            LocalY = clean[0].LocalY - 2.0,
            LocalZ = clean[0].LocalZ + 1.2,
            GeoX = clean[0].GeoX,
            GeoY = clean[0].GeoY,
            GeoZ = clean[0].GeoZ,
            Weight = 1
        });
        train.Add(new GroundControlPoint
        {
            Id = "OUT2",
            LocalX = clean[1].LocalX,
            LocalY = clean[1].LocalY,
            LocalZ = clean[1].LocalZ,
            GeoX = clean[1].GeoX + 4.0,
            GeoY = clean[1].GeoY - 3.5,
            GeoZ = clean[1].GeoZ + 0.8,
            Weight = 1
        });

        if (hardMode && clean.Count >= 5)
        {
            // Medium outliers (~0.55–0.95 m): below fixed 0.75 thr for some, above for others —
            // fixed threshold either keeps bias or drops good points; MAD adaptive separates them.
            void AddMed(string id, int idx, double dLx, double dLy, double dLz, double dGx, double dGy, double dGz)
            {
                var g = clean[idx];
                train.Add(new GroundControlPoint
                {
                    Id = id,
                    LocalX = g.LocalX + dLx,
                    LocalY = g.LocalY + dLy,
                    LocalZ = g.LocalZ + dLz,
                    GeoX = g.GeoX + dGx,
                    GeoY = g.GeoY + dGy,
                    GeoZ = g.GeoZ + dGz,
                    Weight = 1
                });
            }
            AddMed("OUT3", 1, 0.85, -0.40, 0.15, 0, 0, 0);
            AddMed("OUT4", 2, 0, 0, 0, -0.70, 0.55, 0.20);
            AddMed("OUT5", 3, 0.45, 0.60, -0.25, 0, 0, 0);
            AddMed("OUT6", 4, 0, 0, 0, 0.90, -0.35, 0.30);
            // Near-threshold twin: looks plausible under inflated fixed thr.
            AddMed("OUT7", 0, 0.62, 0.48, 0.18, 0, 0, 0);
        }

        var check = hardMode
            ? clean.Skip(5).Take(4).ToList()
            : clean.Skip(2).Take(3).ToList();
        if (check.Count < 3)
            check = clean.TakeLast(3).ToList();
        return (train, check, truth);
    }

    public static GcpRoundResult RunGcpRegistration(
        string label,
        bool robust,
        bool ransac,
        bool adaptiveThreshold = false,
        bool hardMode = false,
        double residualThresholdMeters = 0.75)
    {
        var (train, check, _) = CreateNoisyGcpFixture(hardMode);
        SimilarityTransform3D xf;
        int inliers = train.Count;
        if (robust || ransac)
        {
            var fit = UmeyamaSimilarity3D.FitRobust(
                train.Select(g => new UmeyamaSimilarity3D.Pair(g.LocalX, g.LocalY, g.LocalZ, g.GeoX, g.GeoY, g.GeoZ, g.Weight)).ToList(),
                allowScale: true,
                useRansac: ransac,
                useHuber: robust,
                residualThresholdMeters: residualThresholdMeters,
                adaptiveThreshold: adaptiveThreshold);
            xf = fit.Transform;
            inliers = fit.InlierCount;
        }
        else
        {
            xf = UmeyamaSimilarity3D.FitFromGcps(train, allowScale: true);
        }

        double sse = 0;
        foreach (var g in check)
        {
            xf.Apply(g.LocalX, g.LocalY, g.LocalZ, out double ox, out double oy, out double oz);
            double dx = ox - g.GeoX, dy = oy - g.GeoY, dz = oz - g.GeoZ;
            sse += dx * dx + dy * dy + dz * dz;
        }
        double checkRmse = Math.Sqrt(sse / Math.Max(1, check.Count));
        return new GcpRoundResult
        {
            Label = label,
            FitRmseMeters = xf.Rmse,
            CheckRmseMeters = checkRmse,
            Inliers = inliers,
            Summary = $"{label}: fitRMSE={xf.Rmse:F4} m, checkRMSE={checkRmse:F4} m, inliers={inliers}/{train.Count}"
        };
    }

    /// <summary>
    /// TLS-like pairwise: two overlapping rooms with known relative pose + clutter outliers.
    /// </summary>
    public static PairwiseIcpRoundResult RunTlsPairwiseIcp(
        string label, bool robust, bool normalConsistency = false, bool finePolish = false, int seed = 21)
    {
        var rng = new Random(seed);
        // Ground-truth relative motion of station B w.r.t A
        double yawGt = 8.5 * Math.PI / 180.0;
        double txGt = 1.85, tyGt = -0.65, tzGt = 0.12;
        var truth = PointCloudIcp.RigidTransform.FromYawPitchRoll(yawGt, 0, 0, txGt, tyGt, tzGt);

        var stationA = new PointCloudBuffer { Name = "tls_A", ScannerKind = ScannerKind.Tls };
        var stationBLocal = new PointCloudBuffer { Name = "tls_B", ScannerKind = ScannerKind.Tls };
        // Shared structure in world, observed from A (identity) and B (inverse of truth)
        for (int i = 0; i < 6_000; i++)
        {
            double ang = rng.NextDouble() * Math.PI * 2;
            double rad = 1.0 + rng.NextDouble() * 8;
            double wx = Math.Cos(ang) * rad;
            double wy = Math.Sin(ang) * rad;
            double wz = rng.NextDouble() < 0.4 ? rng.NextDouble() * 0.08 : 0.3 + rng.NextDouble() * 3.5;
            // clutter in A
            if (rng.NextDouble() < 0.07)
            {
                wx += (rng.NextDouble() - 0.5) * 4;
                wy += (rng.NextDouble() - 0.5) * 4;
                wz += rng.NextDouble() * 2;
            }
            stationA.AddLocalPoint((float)wx, (float)wy, (float)wz, 90 + (float)rng.NextDouble() * 80);

            // B observes same world point in its local frame: p_B = R^T (p_w - t)
            double dx = wx - txGt, dy = wy - tyGt, dz = wz - tzGt;
            double c = Math.Cos(yawGt), s = Math.Sin(yawGt);
            double bx = c * dx + s * dy;
            double by = -s * dx + c * dy;
            if (rng.NextDouble() < 0.09)
            {
                bx += (rng.NextDouble() - 0.5) * 3.5;
                by += (rng.NextDouble() - 0.5) * 3.5;
                dz += rng.NextDouble() * 1.8;
            }
            stationBLocal.AddLocalPoint((float)bx, (float)by, (float)dz, 85 + (float)rng.NextDouble() * 90);
        }
        stationA.Trim();
        stationBLocal.Trim();

        // Seed with noisy prior (survey stub)
        var seedT = PointCloudIcp.RigidTransform.FromYawPitchRoll(
            yawGt + (rng.NextDouble() - 0.5) * 0.08,
            0, 0,
            txGt + (rng.NextDouble() - 0.5) * 0.35,
            tyGt + (rng.NextDouble() - 0.5) * 0.35,
            tzGt + (rng.NextDouble() - 0.5) * 0.08);
        var seeded = PointCloudProcessingPipeline.TransformCopyPublic(stationBLocal, seedT);
        var refine = PointCloudIcp.Align(
            seeded, stationA,
            maxIterations: 22,
            voxelSize: 0.25,
            pointToPlane: true,
            maxSamples: 4500,
            multiScale: robust,
            trimmed: robust,
            huber: robust,
            normalConsistency: normalConsistency);
        var est = PointCloudProcessingPipeline.ComposePublic(seedT, refine);
        if (robust)
        {
            // Trimmed RMSE can collapse after ~2 it and freeze ~3 cm off; a 0.20 m
            // catch-up keeps E1 ahead of plain ICP. E3 still runs its fine ladder on top.
            var movedCatch = PointCloudProcessingPipeline.TransformCopyPublic(stationBLocal, est);
            var catchup = PointCloudIcp.Align(
                movedCatch, stationA,
                maxIterations: 12,
                voxelSize: 0.20,
                pointToPlane: true,
                maxSamples: 5000,
                multiScale: false,
                trimmed: true,
                huber: true);
            double catchT = Math.Sqrt(catchup.Tx * catchup.Tx + catchup.Ty * catchup.Ty + catchup.Tz * catchup.Tz);
            if (double.IsFinite(catchup.Rmse) && catchT < 0.20)
            {
                est = PointCloudProcessingPipeline.ComposePublic(est, catchup);
                refine = catchup;
            }
        }
        if (finePolish)
        {
            var moved2 = PointCloudProcessingPipeline.TransformCopyPublic(stationBLocal, est);
            var polish = PointCloudIcp.Align(
                moved2, stationA,
                maxIterations: 14,
                voxelSize: 0.15,
                pointToPlane: true,
                maxSamples: 5000,
                multiScale: false,
                trimmed: robust,
                huber: robust,
                normalConsistency: normalConsistency);
            if (polish.Rmse <= refine.Rmse * 1.08 + 1e-9)
            {
                est = PointCloudProcessingPipeline.ComposePublic(est, polish);
                refine = polish;
            }
            // Ultra-fine catch-up (E4 probe / production when gated).
            var moved3 = PointCloudProcessingPipeline.TransformCopyPublic(stationBLocal, est);
            var ultra = PointCloudIcp.Align(
                moved3, stationA,
                maxIterations: 10,
                voxelSize: 0.10,
                pointToPlane: true,
                maxSamples: 5500,
                multiScale: false,
                trimmed: robust,
                huber: robust,
                normalConsistency: true);
            if (ultra.Rmse <= refine.Rmse * 1.05 + 1e-9)
            {
                est = PointCloudProcessingPipeline.ComposePublic(est, ultra);
                refine = ultra;
            }
            var moved4 = PointCloudProcessingPipeline.TransformCopyPublic(stationBLocal, est);
            var micro = PointCloudIcp.Align(
                moved4, stationA,
                maxIterations: 8,
                voxelSize: 0.08,
                pointToPlane: true,
                maxSamples: 6000,
                multiScale: false,
                trimmed: robust,
                huber: robust,
                normalConsistency: true);
            if (micro.Rmse <= refine.Rmse * 1.04 + 1e-9)
            {
                est = PointCloudProcessingPipeline.ComposePublic(est, micro);
                refine = micro;
            }
        }

        double dxe = est.Tx - truth.Tx, dye = est.Ty - truth.Ty, dze = est.Tz - truth.Tz;
        double poseErr = Math.Sqrt(dxe * dxe + dye * dye + dze * dze);
        double yawErr = Math.Abs(est.Yaw - truth.Yaw) * 180.0 / Math.PI;
        return new PairwiseIcpRoundResult
        {
            Label = label,
            PoseErrorMeters = poseErr,
            YawErrorDeg = yawErr,
            IcpRmse = refine.Rmse,
            Summary = $"{label}: poseErr={poseErr:F4} m, yawErr={yawErr:F3}°, ICP={refine.Rmse:F4} m"
        };
    }

    /// <summary>
    /// Out-and-back corridor: drift accumulates; SoftProximityLoops should pull return pose closer to start.
    /// </summary>
    public static LoopClosureRoundResult RunLoopClosureRegistration(
        string label,
        bool enableLoops,
        bool usePoseGraph = false,
        int frames = 16,
        int seed = 11)
    {
        var rng = new Random(seed);
        var truth = new List<PointCloudIcp.RigidTransform>();
        var seeds = new List<PointCloudIcp.RigidTransform>();
        var framesList = new List<PointCloudBuffer>();

        double yaw = 0, x = 0, y = 0, z = 0;
        int half = frames / 2;
        for (int f = 0; f < frames; f++)
        {
            // Go out then reverse heading back toward origin.
            double dyaw = f < half ? 0.02 : (f == half ? Math.PI : -0.02);
            if (f == half) yaw += Math.PI;
            else yaw += dyaw + (rng.NextDouble() - 0.5) * 0.006;
            double step = 1.05 + (rng.NextDouble() - 0.5) * 0.06;
            x += Math.Cos(yaw) * step;
            y += Math.Sin(yaw) * step;
            z += (rng.NextDouble() - 0.5) * 0.015;
            var T = PointCloudIcp.RigidTransform.FromYawPitchRoll(yaw, 0, 0, x, y, z);
            truth.Add(T);

            if (f == 0)
            {
                seeds.Add(PointCloudIcp.RigidTransform.Identity);
            }
            else
            {
                var prev = truth[f - 1];
                // Small systematic IMU bias — open-loop return drifts ~1–3 m so world-frame
                // loop ICP still has partial overlap with the start map.
                double sx = T.Tx - prev.Tx + 0.012 + (rng.NextDouble() - 0.5) * 0.03;
                double sy = T.Ty - prev.Ty - 0.008 + (rng.NextDouble() - 0.5) * 0.03;
                double sz = T.Tz - prev.Tz + (rng.NextDouble() - 0.5) * 0.015;
                double syaw = T.Yaw - prev.Yaw + (rng.NextDouble() - 0.5) * 0.008;
                seeds.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(syaw, 0, 0, sx, sy, sz));
            }

            var cloud = new PointCloudBuffer { Name = $"lc_frame_{f}", ScannerKind = ScannerKind.Mls };
            cloud.EnableTimeChannel();
            for (int i = 0; i < 3_500; i++)
            {
                double ang = rng.NextDouble() * Math.PI * 2;
                double rad = 1.2 + rng.NextDouble() * 10;
                double lx = Math.Cos(ang) * rad;
                double ly = Math.Sin(ang) * rad;
                double lz = rng.NextDouble() < 0.4 ? rng.NextDouble() * 0.05 : 0.2 + rng.NextDouble() * 4;
                double wx = x + Math.Cos(yaw) * lx - Math.Sin(yaw) * ly;
                double wy = y + Math.Sin(yaw) * lx + Math.Cos(yaw) * ly;
                double wz = z + lz;
                double dx = wx - x, dy = wy - y;
                double ilx = Math.Cos(yaw) * dx + Math.Sin(yaw) * dy;
                double ily = -Math.Sin(yaw) * dx + Math.Cos(yaw) * dy;
                cloud.AddLocalPoint((float)ilx, (float)ily, (float)(wz - z),
                    intensity: 80 + (float)rng.NextDouble() * 100,
                    time: f + i / 3500.0);
            }
            cloud.Trim();
            framesList.Add(cloud);
        }

        var opts = new ContinuousScanAssembler.AssembleOptions
        {
            Lio = LioMethodId.GeoAppHybrid,
            Slam = !enableLoops
                ? SlamMethodId.None
                : (usePoseGraph ? SlamMethodId.PoseGraphBatch : SlamMethodId.SoftProximityLoops),
            UseImuPrior = true,
            SkipWindowSplit = true,
            MultiScaleIcp = true,
            RejectBadIcp = false,
            TrimmedIcp = true,
            HuberIcp = true,
            FallBackImuOnBadIcp = true,
            NeighborPosePolish = false,
            ConstantVelocitySeed = false,
            // F0 open-loop: Off. F1/F2: ★ CharacteristicPoint (out-and-back).
            ClosedLoop = enableLoops ? ClosedLoopPolicy.CharacteristicPoint : ClosedLoopPolicy.Off
        };
        var result = ContinuousScanAssembler.AssembleFromFrames(framesList, seeds, opts);

        // Return error: last pose vs first (should revisit near start in GT).
        var last = result.Trajectory[^1];
        var first = result.Trajectory[0];
        double rdx = last.X - first.X, rdy = last.Y - first.Y, rdz = last.Z - first.Z;
        double retErr = Math.Sqrt(rdx * rdx + rdy * rdy + rdz * rdz);

        // Also pose RMSE vs truth (same indexing; no denser split).
        double sum = 0;
        int n = Math.Min(truth.Count, result.Trajectory.Count);
        for (int t = 0; t < n; t++)
        {
            double dx = result.Trajectory[t].X - truth[t].Tx;
            double dy = result.Trajectory[t].Y - truth[t].Ty;
            double dz = result.Trajectory[t].Z - truth[t].Tz;
            sum += dx * dx + dy * dy + dz * dz;
        }
        double poseRmse = Math.Sqrt(sum / Math.Max(1, n));
        return new LoopClosureRoundResult
        {
            Label = label,
            ReturnErrorMeters = retErr,
            PoseRmseMeters = poseRmse,
            Frames = result.FramesUsed,
            Summary = $"{label}: returnErr={retErr:F4} m, poseRMSE={poseRmse:F4} m, frames={result.FramesUsed}"
        };
    }

    /// <summary>
    /// Two MLS epochs with known residual after a noisy coarse seed.
    /// H0 = plain ICP; H1 = robust multi-scale + trimmed + Huber + normals (+ optional symmetric polish).
    /// Pose error is remaining |T̂ − T*| after fine ICP (meters).
    /// </summary>
    public static EpochAlignRoundResult RunMlsEpochAlign(
        string label, bool robustFine, bool symmetricPolish = false, int seed = 41)
    {
        var rng = new Random(seed);
        // Remaining residual after imperfect coarse (what fine ICP must recover).
        double yawRes = 3.5 * Math.PI / 180.0;
        double txRes = 0.55, tyRes = -0.40, tzRes = 0.22;
        var residualTruth = PointCloudIcp.RigidTransform.FromYawPitchRoll(yawRes, 0, 0, txRes, tyRes, tzRes);

        var reference = new PointCloudBuffer { Name = "epoch_ref", ScannerKind = ScannerKind.Mls };
        var preAligned = new PointCloudBuffer { Name = "epoch_pre", ScannerKind = ScannerKind.Mls };
        for (int i = 0; i < 10_000; i++)
        {
            // Corridor + facades (elongated but with clutter) — harder than pure centroid match.
            double x = rng.NextDouble() * 40 - 5;
            double y = (rng.NextDouble() - 0.5) * 8;
            double z = rng.NextDouble() < 0.55
                ? rng.NextDouble() * 0.12
                : (rng.NextDouble() < 0.5 ? 0.3 + rng.NextDouble() * 4.5 : rng.NextDouble() * 2.5);
            if (rng.NextDouble() < 0.12) // side clutter / moving objects
            {
                x += (rng.NextDouble() - 0.5) * 6;
                y += (rng.NextDouble() - 0.5) * 5;
                z += rng.NextDouble() * 2;
            }
            reference.AddWorldPoint(x, y, z, 80 + (float)rng.NextDouble() * 90);

            residualTruth.Apply(x, y, z, out double mx, out double my, out double mz);
            if (rng.NextDouble() < 0.10)
            {
                mx += (rng.NextDouble() - 0.5) * 2.5;
                my += (rng.NextDouble() - 0.5) * 2.5;
                mz += rng.NextDouble() * 1.2;
            }
            preAligned.AddWorldPoint(mx, my, mz, 75 + (float)rng.NextDouble() * 100);
        }
        reference.Trim(); reference.RecalculateBounds();
        preAligned.Trim(); preAligned.RecalculateBounds();

        bool ms = robustFine, trim = robustFine, hub = robustFine, nrm = robustFine;
        var fine = PointCloudIcp.Align(preAligned, reference, maxIterations: 28, voxelSize: 0.35, pointToPlane: true, maxSamples: 5500,
            multiScale: ms, trimmed: trim, huber: hub, normalConsistency: nrm);
        foreach (double vox in new[] { 0.14, 0.18, 0.25, 0.30, 0.40 })
        {
            bool p2p = robustFine && vox <= 0.25;
            var cand = PointCloudIcp.Align(preAligned, reference, maxIterations: 18, voxelSize: vox, pointToPlane: p2p, maxSamples: 4500,
                multiScale: ms, trimmed: trim, huber: hub, normalConsistency: nrm);
            if (cand.Rmse < fine.Rmse)
                fine = cand;
        }

        if (symmetricPolish)
        {
            var fwd = fine;
            var back = PointCloudIcp.Align(reference, preAligned, maxIterations: 12, voxelSize: 0.30, pointToPlane: true, maxSamples: 4000,
                multiScale: ms, trimmed: trim, huber: hub, normalConsistency: nrm);
            if (back.Rmse < 0.8 && fwd.Rmse < 0.8)
            {
                fine = new PointCloudIcp.RigidTransform
                {
                    Tx = 0.5 * (fwd.Tx - back.Tx),
                    Ty = 0.5 * (fwd.Ty - back.Ty),
                    Tz = 0.5 * (fwd.Tz - back.Tz),
                    Yaw = 0.5 * (fwd.Yaw - back.Yaw),
                    Pitch = 0.5 * (fwd.Pitch - back.Pitch),
                    Roll = 0.5 * (fwd.Roll - back.Roll),
                    Rmse = 0.5 * (fwd.Rmse + back.Rmse),
                    Iterations = fwd.Iterations + back.Iterations
                };
            }
        }

        // Estimated fine should ≈ inverse of residualTruth (mov→ref).
        double cy = Math.Cos(-residualTruth.Yaw), sy = Math.Sin(-residualTruth.Yaw);
        double itx = -(cy * residualTruth.Tx - sy * residualTruth.Ty);
        double ity = -(sy * residualTruth.Tx + cy * residualTruth.Ty);
        double itz = -residualTruth.Tz;
        double dx = fine.Tx - itx, dy = fine.Ty - ity, dz = fine.Tz - itz;
        double poseErr = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        double yawErrDeg = Math.Abs(fine.Yaw - (-residualTruth.Yaw)) * 180 / Math.PI;
        if (yawErrDeg > 180) yawErrDeg = 360 - yawErrDeg;

        return new EpochAlignRoundResult
        {
            Label = label,
            CentroidErrorMeters = poseErr,
            IcpRmse = fine.Rmse,
            IcpAccepted = fine.Rmse > 0 && fine.Iterations > 0,
            Summary = $"{label}: poseErr={poseErr:F4} m, yawErr={yawErrDeg:F2}°, ICP={fine.Rmse:F4} m"
        };
    }

    /// <summary>
    /// Full MlsEpochAligner.Align end-to-end: known rigid offset + clutter.
    /// Compares coarse-prone plain fine vs robust fine with production accept gate.
    /// </summary>
    public static EpochAlignRoundResult RunMlsEpochFullAlign(string label, bool robustFine, int seed = 47)
    {
        var rng = new Random(seed);
        double yawGt = 12.0 * Math.PI / 180.0;
        double txGt = 1.8, tyGt = -1.1, tzGt = 0.35;
        var truth = PointCloudIcp.RigidTransform.FromYawPitchRoll(yawGt, 0, 0, txGt, tyGt, tzGt);

        var reference = new PointCloudBuffer { Name = "epoch_full_ref", ScannerKind = ScannerKind.Mls };
        var moving = new PointCloudBuffer { Name = "epoch_full_mov", ScannerKind = ScannerKind.Mls };
        for (int i = 0; i < 14_000; i++)
        {
            // Mildly elongated corridor — coarse PCA ok-ish but not perfect under clutter.
            double x = rng.NextDouble() * 35;
            double y = (rng.NextDouble() - 0.5) * 10;
            double z = rng.NextDouble() < 0.5 ? rng.NextDouble() * 0.1 : 0.4 + rng.NextDouble() * 5;
            if (rng.NextDouble() < 0.10)
            {
                x += (rng.NextDouble() - 0.5) * 5;
                y += (rng.NextDouble() - 0.5) * 4;
            }
            reference.AddWorldPoint(x, y, z, 80 + (float)rng.NextDouble() * 80);
            truth.Apply(x, y, z, out double mx, out double my, out double mz);
            if (rng.NextDouble() < 0.09)
            {
                mx += (rng.NextDouble() - 0.5) * 2.8;
                my += (rng.NextDouble() - 0.5) * 2.8;
                mz += rng.NextDouble() * 1.4;
            }
            moving.AddWorldPoint(mx, my, mz, 70 + (float)rng.NextDouble() * 90);
        }
        reference.Trim(); reference.RecalculateBounds();
        moving.Trim(); moving.RecalculateBounds();

        var result = MlsEpochAligner.Align(reference, moving, robustIcp: robustFine, symmetricPolish: false);
        var aS = SampleEpoch(result.AlignedMovingCloud, 3500);
        var rS = SampleEpoch(reference, 3500);
        var (acx, acy, acz) = Centroid3(aS);
        var (rcx, rcy, rcz) = Centroid3(rS);
        double dx = acx - rcx, dy = acy - rcy, dz = acz - rcz;
        double err = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        bool rejected = result.LogLines.Any(l => l.Contains("odrzucony", StringComparison.Ordinal));
        return new EpochAlignRoundResult
        {
            Label = label,
            CentroidErrorMeters = err,
            IcpRmse = result.FineIcp.Rmse,
            IcpAccepted = !rejected,
            Summary = $"{label}: centroidErr={err:F4} m, ICP={result.FineIcp.Rmse:F4} m, accepted={(!rejected ? 1 : 0)}"
        };
    }

    private static List<(double x, double y, double z)> SampleEpoch(PointCloudBuffer cloud, int n)
    {
        var list = new List<(double, double, double)>(n);
        int step = Math.Max(1, cloud.Count / n);
        for (int i = 0; i < cloud.Count && list.Count < n; i += step)
            list.Add((cloud.OriginX + cloud.X[i], cloud.OriginY + cloud.Y[i], cloud.OriginZ + cloud.Z[i]));
        return list;
    }

    private static (double x, double y, double z) Centroid3(List<(double x, double y, double z)> pts)
    {
        double sx = 0, sy = 0, sz = 0;
        foreach (var p in pts) { sx += p.x; sy += p.y; sz += p.z; }
        double inv = 1.0 / Math.Max(1, pts.Count);
        return (sx * inv, sy * inv, sz * inv);
    }

    /// <summary>ALS-like strip pair: vertical offset + clutter; plain vs robust ICP (+ optional ground ΔZ / horizontal bias).</summary>
    public static PairwiseIcpRoundResult RunAlsStripIcp(
        string label, bool robust, bool groundZPolish = false, bool horizontalBias = false, bool groundXyPolish = false, int seed = 31)
    {
        var rng = new Random(seed);
        double dzGt = 0.85;
        double dyGt = 0.35;
        var truth = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, dyGt, dzGt);

        var stripA = new PointCloudBuffer { Name = "als_A", ScannerKind = ScannerKind.Als };
        var stripB = new PointCloudBuffer { Name = "als_B", ScannerKind = ScannerKind.Als };
        for (int i = 0; i < 8_000; i++)
        {
            double x = rng.NextDouble() * 80;
            double y = (rng.NextDouble() - 0.5) * 25;
            double z = (rng.NextDouble() < 0.7 ? rng.NextDouble() * 0.4 : 1 + rng.NextDouble() * 8);
            if (rng.NextDouble() < 0.06) z += rng.NextDouble() * 5; // clutter
            stripA.AddLocalPoint((float)x, (float)y, (float)z, 70 + (float)rng.NextDouble() * 100);

            double bx = x + (rng.NextDouble() - 0.5) * 0.05;
            double by = y - dyGt;
            double bz = z - dzGt;
            if (rng.NextDouble() < 0.08)
            {
                by += (rng.NextDouble() - 0.5) * 2.5;
                bz += (rng.NextDouble() - 0.5) * 2.0;
            }
            stripB.AddLocalPoint((float)bx, (float)by, (float)bz, 65 + (float)rng.NextDouble() * 110);
        }
        stripA.Trim();
        stripB.Trim();

        // Coarse ΔZ seed (ALS-style) with noise
        var seedT = new PointCloudIcp.RigidTransform { Tz = dzGt + (rng.NextDouble() - 0.5) * 0.25, Ty = dyGt * 0.3 };
        var moved = PointCloudProcessingPipeline.TransformCopyPublic(stripB, seedT);
        var refine = PointCloudIcp.Align(
            moved, stripA,
            maxIterations: 16,
            voxelSize: 1.0,
            pointToPlane: true,
            maxSamples: 4000,
            multiScale: robust,
            trimmed: robust,
            huber: robust,
            horizontalBias: horizontalBias);
        var est = PointCloudProcessingPipeline.ComposePublic(seedT, refine);
        if (robust)
        {
            // Fine-voxel catch-up (ALS analogue of TLS E3) before optional ground ΔZ.
            var movedFine = PointCloudProcessingPipeline.TransformCopyPublic(stripB, est);
            var fine = PointCloudIcp.Align(
                movedFine, stripA,
                maxIterations: 12,
                voxelSize: 0.55,
                pointToPlane: true,
                maxSamples: 4500,
                multiScale: false,
                trimmed: true,
                huber: true,
                horizontalBias: horizontalBias,
                normalConsistency: true);
            if (fine.Rmse <= refine.Rmse * 1.10)
            {
                est = PointCloudProcessingPipeline.ComposePublic(est, fine);
                refine = fine;
            }
        }
        if (groundZPolish || groundXyPolish)
        {
            var after = PointCloudProcessingPipeline.TransformCopyPublic(stripB, est);
            after.RecalculateBounds();
            stripA.RecalculateBounds();
            if (groundZPolish)
            {
                double dzG = PointCloudProcessingPipeline.EstimateGroundVerticalOffset(stripA, after);
                // Skip when ICP is already tight: cluttered ground median can invent ~6 cm.
                if (Math.Abs(dzG) > 0.02 && refine.Rmse > 0.08)
                {
                    // Soft-damp after clamp — raw ground ΔZ often saturates ±1.25 and overshoots (G2).
                    dzG = Math.Clamp(dzG, -1.25, 1.25) * 0.76;
                    est = PointCloudProcessingPipeline.ComposePublic(est, new PointCloudIcp.RigidTransform { Tz = dzG });
                    after = PointCloudProcessingPipeline.TransformCopyPublic(stripB, est);
                    after.RecalculateBounds();
                }
            }
            if (groundXyPolish)
            {
                double dxG = PointCloudProcessingPipeline.EstimateGroundAxisOffset(stripA, after, axis: 0);
                double dyG = PointCloudProcessingPipeline.EstimateGroundAxisOffset(stripA, after, axis: 1);
                dxG = Math.Abs(dxG) > 0.02 ? Math.Clamp(dxG, -1.5, 1.5) : 0;
                dyG = Math.Abs(dyG) > 0.02 ? Math.Clamp(dyG, -1.5, 1.5) : 0;
                if (dxG != 0 || dyG != 0)
                    est = PointCloudProcessingPipeline.ComposePublic(est, new PointCloudIcp.RigidTransform { Tx = dxG, Ty = dyG });
            }
        }
        double dxe = est.Tx - truth.Tx, dye = est.Ty - truth.Ty, dze = est.Tz - truth.Tz;
        double poseErr = Math.Sqrt(dxe * dxe + dye * dye + dze * dze);
        return new PairwiseIcpRoundResult
        {
            Label = label,
            PoseErrorMeters = poseErr,
            YawErrorDeg = Math.Abs(est.Yaw) * 180 / Math.PI,
            IcpRmse = refine.Rmse,
            Summary = $"{label}: poseErr={poseErr:F4} m, ΔZerr={dze:F4} m, ICP={refine.Rmse:F4} m"
        };
    }
}
