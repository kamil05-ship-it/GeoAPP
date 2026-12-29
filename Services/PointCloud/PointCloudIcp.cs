using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Lekki ICP point-to-point + point-to-plane (normals z PCA lokalnego).
/// Wzorowany na metrykach sesja FOSS (wybór metryki ma największy wpływ),
/// uproszczony do C# / DenseLinearAlgebra bez Eigen.
///
/// Correspondence search: Parallel.For (CPU). Pełne GPU kernels (ComputeSharp/OpenCL)
/// celowo nie — patrz <see cref="PointCloudCompute"/>.
/// </summary>
public static class PointCloudIcp
{
    public readonly struct RigidTransform
    {
        public double Tx { get; init; }
        public double Ty { get; init; }
        public double Tz { get; init; }
        public double Yaw { get; init; }
        public double Pitch { get; init; }
        public double Roll { get; init; }
        public double Rmse { get; init; }
        public int Iterations { get; init; }

        /// <summary>When set, <see cref="Apply"/> uses exact 3×3 R (sesja poses.reg / MRP) — no Euler round-trip.</summary>
        public bool HasMatrix { get; init; }
        public double R00 { get; init; }
        public double R01 { get; init; }
        public double R02 { get; init; }
        public double R10 { get; init; }
        public double R11 { get; init; }
        public double R12 { get; init; }
        public double R20 { get; init; }
        public double R21 { get; init; }
        public double R22 { get; init; }

        public static RigidTransform Identity => new()
        {
            HasMatrix = true,
            R00 = 1, R11 = 1, R22 = 1
        };

        public static RigidTransform FromYawPitchRoll(double yaw, double pitch, double roll, double tx, double ty, double tz)
        {
            double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
            double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
            double cr = Math.Cos(roll), sr = Math.Sin(roll);
            // R = Rz(yaw) * Ry(pitch) * Rx(roll) — same as TrajectoryPose
            return new RigidTransform
            {
                Yaw = yaw, Pitch = pitch, Roll = roll, Tx = tx, Ty = ty, Tz = tz,
                HasMatrix = true,
                R00 = cy * cp,
                R01 = cy * sp * sr - sy * cr,
                R02 = cy * sp * cr + sy * sr,
                R10 = sy * cp,
                R11 = sy * sp * sr + cy * cr,
                R12 = sy * sp * cr - cy * sr,
                R20 = -sp,
                R21 = cp * sr,
                R22 = cp * cr
            };
        }

        /// <summary>Wiersze macierzy 3×4 [R|t] jak w poses.reg sesja FOSS — zachowuje R (bez utraty w Euler).</summary>
        public static RigidTransform FromMatrixRows(double[] r0, double[] r1, double[] r2)
        {
            // R = [[r00 r01 r02],[r10 r11 r12],[r20 r21 r22]], t = (r03,r13,r23)
            double r00 = r0[0], r01 = r0[1], r02 = r0[2], tx = r0[3];
            double r10 = r1[0], r11 = r1[1], r12 = r1[2], ty = r1[3];
            double r20 = r2[0], r21 = r2[1], r22 = r2[2], tz = r2[3];
            double pitch = Math.Asin(Math.Clamp(-r20, -1, 1));
            double yaw, roll;
            if (Math.Abs(Math.Cos(pitch)) < 1e-6)
            {
                yaw = Math.Atan2(-r01, r11);
                roll = 0;
            }
            else
            {
                yaw = Math.Atan2(r10, r00);
                roll = Math.Atan2(r21, r22);
            }
            return new RigidTransform
            {
                Tx = tx, Ty = ty, Tz = tz, Yaw = yaw, Pitch = pitch, Roll = roll,
                HasMatrix = true,
                R00 = r00, R01 = r01, R02 = r02,
                R10 = r10, R11 = r11, R12 = r12,
                R20 = r20, R21 = r21, R22 = r22
            };
        }

        public void Apply(double x, double y, double z, out double ox, out double oy, out double oz)
        {
            if (HasMatrix)
            {
                ox = R00 * x + R01 * y + R02 * z + Tx;
                oy = R10 * x + R11 * y + R12 * z + Ty;
                oz = R20 * x + R21 * y + R22 * z + Tz;
                return;
            }
            var pose = new TrajectoryPose
            {
                X = Tx, Y = Ty, Z = Tz, Yaw = Yaw, Pitch = Pitch, Roll = Roll
            };
            pose.TransformPoint(x, y, z, out ox, out oy, out oz);
        }

        public TrajectoryPose ToPose(double time = 0, string label = "") => new()
        {
            Time = time, X = Tx, Y = Ty, Z = Tz, Yaw = Yaw, Pitch = Pitch, Roll = Roll, Label = label
        };
    }

    public static RigidTransform Align(
        PointCloudBuffer source,
        PointCloudBuffer target,
        int maxIterations = 20,
        double voxelSize = 0.4,
        bool pointToPlane = true,
        int maxSamples = 4000,
        bool multiScale = false,
        bool trimmed = false,
        bool huber = false,
        bool normalConsistency = false,
        bool planarMotion = false,
        bool horizontalBias = false)
    {
        // Hillclimb B1: coarse→fine. B3 (trimmed/huber): coarse→mid→fine for cluttered scenes.
        if (multiScale && voxelSize > 0.05)
        {
            if (trimmed || huber)
            {
                var coarse3 = AlignCore(source, target,
                    maxIterations: Math.Max(4, maxIterations / 3),
                    voxelSize: voxelSize * 3.0,
                    pointToPlane: pointToPlane,
                    maxSamples: Math.Max(600, maxSamples / 3),
                    seed: RigidTransform.Identity,
                    trimmed: trimmed,
                    huber: huber,
                    normalConsistency: normalConsistency,
                    planarMotion: planarMotion,
                    horizontalBias: horizontalBias);
                var mid = AlignCore(source, target,
                    maxIterations: Math.Max(6, maxIterations / 2),
                    voxelSize: voxelSize * 1.7,
                    pointToPlane: pointToPlane,
                    maxSamples: Math.Max(1000, (maxSamples * 2) / 3),
                    seed: coarse3,
                    trimmed: trimmed,
                    huber: huber,
                    normalConsistency: normalConsistency,
                    planarMotion: planarMotion,
                    horizontalBias: horizontalBias);
                return AlignCore(source, target,
                    maxIterations: maxIterations,
                    voxelSize: voxelSize,
                    pointToPlane: pointToPlane,
                    maxSamples: maxSamples,
                    seed: mid,
                    trimmed: trimmed,
                    huber: huber,
                    normalConsistency: normalConsistency,
                    planarMotion: planarMotion,
                    horizontalBias: horizontalBias);
            }

            var coarse = AlignCore(source, target,
                maxIterations: Math.Max(4, maxIterations / 2),
                voxelSize: voxelSize * 2.2,
                pointToPlane: pointToPlane,
                maxSamples: Math.Max(800, maxSamples / 2),
                seed: RigidTransform.Identity,
                trimmed: false,
                huber: false,
                normalConsistency: false,
                planarMotion: planarMotion,
                horizontalBias: horizontalBias);
            return AlignCore(source, target,
                maxIterations: maxIterations,
                voxelSize: voxelSize,
                pointToPlane: pointToPlane,
                maxSamples: maxSamples,
                seed: coarse,
                trimmed: false,
                huber: false,
                normalConsistency: false,
                planarMotion: planarMotion,
                horizontalBias: horizontalBias);
        }

        return AlignCore(source, target, maxIterations, voxelSize, pointToPlane, maxSamples,
            RigidTransform.Identity, trimmed, huber, normalConsistency, planarMotion, horizontalBias);
    }

    private static RigidTransform AlignCore(
        PointCloudBuffer source,
        PointCloudBuffer target,
        int maxIterations,
        double voxelSize,
        bool pointToPlane,
        int maxSamples,
        RigidTransform seed,
        bool trimmed = false,
        bool huber = false,
        bool normalConsistency = false,
        bool planarMotion = false,
        bool horizontalBias = false)
    {
        var src = VoxelDownsample(source, voxelSize, maxSamples);
        var dst = VoxelDownsample(target, voxelSize, maxSamples * 2);
        if (src.Count < 10 || dst.Count < 10)
        {
            // Brak próbek ≠ idealne dopasowanie (RMSE 0). Identity+0 powodowało fałszywe loop closure.
            return seed with { Rmse = double.PositiveInfinity, Iterations = 0 };
        }

        double cell = Math.Max(voxelSize * 2, 0.5);
        var grid = BuildGrid(dst, cell);
        // Project-frame TLS sits millions of metres from 0. Rotate around the source origin,
        // then convert the pivot-frame pose back to the world R|t that Apply expects.
        double pivotX = source.OriginX, pivotY = source.OriginY, pivotZ = source.OriginZ;
        var seedM = seed.HasMatrix
            ? seed
            : RigidTransform.FromYawPitchRoll(seed.Yaw, seed.Pitch, seed.Roll, seed.Tx, seed.Ty, seed.Tz);
        double tx = seed.Tx + (seedM.R00 * pivotX + seedM.R01 * pivotY + seedM.R02 * pivotZ) - pivotX;
        double ty = seed.Ty + (seedM.R10 * pivotX + seedM.R11 * pivotY + seedM.R12 * pivotZ) - pivotY;
        double tz = seed.Tz + (seedM.R20 * pivotX + seedM.R21 * pivotY + seedM.R22 * pivotZ) - pivotZ;
        double yaw = seed.Yaw, pitch = seed.Pitch, roll = seed.Roll;
        double lastRmse = double.PositiveInfinity;
        int iters = 0;
        bool useNative = GeoAppKernelsNative.IsEnabled;

        // Cache normals once — EstimateNormal per correspondence was the ICP hotspot (cykl 2).
        var normals = new (double nx, double ny, double nz)[dst.Count];
        if (!TryFillNormalsNative(dst, cell, normals))
        {
            Parallel.For(0, dst.Count, j =>
            {
                EstimateNormal(grid, dst, cell, j, out double nx, out double ny, out double nz);
                normals[j] = (nx, ny, nz);
            });
        }

        // Optional source normals for normal-consistency rejection (reject edge/clutter mismatches).
        (double nx, double ny, double nz)[]? srcNormals = null;
        if (normalConsistency)
        {
            srcNormals = new (double nx, double ny, double nz)[src.Count];
            if (!TryFillNormalsNative(src, cell, srcNormals))
            {
                var srcGrid = BuildGrid(src, cell);
                Parallel.For(0, src.Count, i =>
                {
                    EstimateNormal(srcGrid, src, cell, i, out double nx, out double ny, out double nz);
                    srcNormals[i] = (nx, ny, nz);
                });
            }
        }

        // Slot array zamiast ConcurrentBag — mniej alokacji / kontencji przy Parallel.For.
        var sxA = new double[src.Count];
        var syA = new double[src.Count];
        var szA = new double[src.Count];
        var dxA = new double[src.Count];
        var dyA = new double[src.Count];
        var dzA = new double[src.Count];
        var nxA = new double[src.Count];
        var nyA = new double[src.Count];
        var nzA = new double[src.Count];
        var d2A = new double[src.Count];
        var hit = new byte[src.Count];
        var keep = new byte[src.Count];

        double maxDist2 = voxelSize * voxelSize * 25;
        // Trimmed ICP: keep best fraction of correspondences (reject far outliers).
        const double trimKeep = 0.80;
        const double minNormalDot = 0.2; // ~78° — reject opposite/orthogonal mismatches
        // A point without a pair is dropped. The window is not failed just because
        // fewer than 12 pairs remain — sesja FOSS / dense LIO keep going with
        // the pairs that exist, and leave the prediction if none remain.
        int minSolve = planarMotion ? 4 : 6;
        for (int iter = 0; iter < maxIterations; iter++)
        {
            iters = iter + 1;
            Array.Clear(hit, 0, hit.Length);
            Array.Clear(keep, 0, keep.Length);
            double curTx = tx, curTy = ty, curTz = tz, curYaw = yaw, curPitch = pitch, curRoll = roll;
            // Rotate source normals by current yaw/pitch/roll (small-angle approx via full Euler on basis).
            double cy = Math.Cos(curYaw), sy = Math.Sin(curYaw);
            double cp = Math.Cos(curPitch), sp = Math.Sin(curPitch);
            double cr = Math.Cos(curRoll), sr = Math.Sin(curRoll);

            // Transform source → world slots; optionally batch NN via Rust kernels.
            Parallel.For(0, src.Count, i =>
            {
                double wx = src.OriginX + src.X[i];
                double wy = src.OriginY + src.Y[i];
                double wz = src.OriginZ + src.Z[i];
                ApplyEuler(wx - pivotX, wy - pivotY, wz - pivotZ, curTx, curTy, curTz, curYaw, curPitch, curRoll,
                    out double sx, out double sy, out double sz);
                sxA[i] = sx + pivotX; syA[i] = sy + pivotY; szA[i] = sz + pivotZ;
            });

            int[]? nnIdx = null;
            double[]? nnDist2 = null;
            bool batchNn = useNative && GeoAppKernelsNative.TryFindNearestBatch(
                dst.X, dst.Y, dst.Z, dst.OriginX, dst.OriginY, dst.OriginZ, dst.Count, cell,
                sxA, syA, szA, src.Count,
                nnIdx = new int[src.Count], nnDist2 = new double[src.Count]);

            Parallel.For(0, src.Count, i =>
            {
                double sx = sxA[i], sy = syA[i], sz = szA[i];
                int j;
                double dist2;
                if (batchNn)
                {
                    j = nnIdx![i];
                    dist2 = nnDist2![i];
                    if (j < 0) return;
                }
                else if (!FindNearest(grid, dst, cell, sx, sy, sz, out j, out dist2))
                {
                    return;
                }
                if (dist2 > maxDist2) return;

                var n = normals[j];
                if (normalConsistency && srcNormals is not null)
                {
                    var sn = srcNormals[i];
                    // R * n_src (ZYX yaw-pitch-roll) — same convention as TrajectoryPose
                    double nx0 = sn.nx, ny0 = sn.ny, nz0 = sn.nz;
                    double nx1 = cy * nx0 - sy * ny0;
                    double ny1 = sy * nx0 + cy * ny0;
                    double nz1 = nz0;
                    double nx2 = cp * nx1 + sp * nz1;
                    double ny2 = ny1;
                    double nz2 = -sp * nx1 + cp * nz1;
                    double snx = nx2;
                    double sny = cr * ny2 - sr * nz2;
                    double snz = sr * ny2 + cr * nz2;
                    double dot = Math.Abs(snx * n.nx + sny * n.ny + snz * n.nz);
                    if (dot < minNormalDot) return;
                }

                dxA[i] = dst.OriginX + dst.X[j];
                dyA[i] = dst.OriginY + dst.Y[j];
                dzA[i] = dst.OriginZ + dst.Z[j];
                nxA[i] = n.nx; nyA[i] = n.ny; nzA[i] = n.nz;
                d2A[i] = dist2;
                hit[i] = 1;
            });

            int used = 0;
            double rmseAcc = 0;
            for (int i = 0; i < hit.Length; i++)
            {
                if (hit[i] == 0) continue;
                used++;
                rmseAcc += d2A[i];
            }
            if (used < 1) break;

            // Select inliers: trimmed percentile or all hits.
            if (trimmed && used >= 20)
            {
                int keepN = Math.Max(minSolve, (int)(used * trimKeep));
                var dists = new double[used];
                int k = 0;
                for (int i = 0; i < hit.Length; i++)
                {
                    if (hit[i] == 0) continue;
                    dists[k++] = d2A[i];
                }
                Array.Sort(dists);
                double cut = dists[Math.Min(keepN - 1, dists.Length - 1)];
                for (int i = 0; i < hit.Length; i++)
                {
                    if (hit[i] != 0 && d2A[i] <= cut)
                        keep[i] = 1;
                }
            }
            else
            {
                Buffer.BlockCopy(hit, 0, keep, 0, hit.Length);
            }

            int kept = 0;
            double keptSse = 0;
            for (int i = 0; i < keep.Length; i++)
            {
                if (keep[i] == 0) continue;
                kept++;
                keptSse += d2A[i];
            }
            if (kept < 1)
            {
                lastRmse = Math.Sqrt(rmseAcc / used);
                break;
            }
            double rmse = Math.Sqrt(keptSse / kept);
            lastRmse = rmse;
            if (kept < minSolve) break;
            // Adaptive correspondence gate: tighten around current RMSE.
            // When trimmed/huber (clutter), use a tighter multiplier so outliers don't re-enter.
            double adaptMul = (trimmed || huber) ? 2.5 : 3.0;
            double adapt = Math.Max(voxelSize * 1.5, rmse * adaptMul);
            maxDist2 = adapt * adapt;

            // Huber delta on point-to-plane residual (meters).
            double huberDelta = Math.Max(voxelSize * 0.35, rmse * 1.5);

            // małe kąty: 6-DOF LS, or 4-DOF planar (Tx,Ty,Tz,Yaw) for MLS ground vehicles
            if (planarMotion)
            {
                var a4 = new double[4, 4];
                var b4 = new double[4];
                for (int i = 0; i < keep.Length; i++)
                {
                    if (keep[i] == 0) continue;
                    if (pointToPlane)
                    {
                        double rx = nxA[i], ry = nyA[i], rz = nzA[i];
                        double residual = (dxA[i] - sxA[i]) * rx + (dyA[i] - syA[i]) * ry + (dzA[i] - szA[i]) * rz;
                        double w = 1.0;
                        if (huber)
                        {
                            double ar = Math.Abs(residual);
                            w = ar <= huberDelta ? 1.0 : huberDelta / ar;
                        }
                        if (horizontalBias)
                            w *= 0.25 + 0.75 * Math.Abs(rz);
                        double j0 = rx, j1 = ry, j2 = rz;
                        double j3 = ry * (sxA[i] - pivotX) - rx * (syA[i] - pivotY); // yaw
                        AccumulateWeighted4(a4, b4, j0, j1, j2, j3, residual, w);
                    }
                    else
                    {
                        double rx = dxA[i] - sxA[i], ry = dyA[i] - syA[i], rz = dzA[i] - szA[i];
                        double w = 1.0;
                        if (huber)
                        {
                            double ar = Math.Sqrt(rx * rx + ry * ry + rz * rz);
                            w = ar <= huberDelta ? 1.0 : huberDelta / Math.Max(ar, 1e-12);
                        }
                        // point-to-point planar: Tx,Ty,Tz + yaw cross terms in XY
                        AccumulateWeighted4(a4, b4, 1, 0, 0, -(syA[i] - pivotY), rx, w);
                        AccumulateWeighted4(a4, b4, 0, 1, 0, sxA[i] - pivotX, ry, w);
                        AccumulateWeighted4(a4, b4, 0, 0, 1, 0, rz, w);
                    }
                }
                for (int k = 0; k < 4; k++) a4[k, k] += 1e-6;
                double[] sol4;
                try { sol4 = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(a4, b4); }
                catch { break; }
                tx += sol4[0]; ty += sol4[1]; tz += sol4[2]; yaw += sol4[3];
                pitch = seed.Pitch; roll = seed.Roll;
                if (Math.Abs(sol4[0]) + Math.Abs(sol4[1]) + Math.Abs(sol4[2]) < 1e-4 &&
                    Math.Abs(sol4[3]) < 1e-5)
                    break;
            }
            else
            {
                var a = new double[6, 6];
                var b = new double[6];
                for (int i = 0; i < keep.Length; i++)
                {
                    if (keep[i] == 0) continue;
                    if (pointToPlane)
                    {
                        double rx = nxA[i], ry = nyA[i], rz = nzA[i];
                        double residual = (dxA[i] - sxA[i]) * rx + (dyA[i] - syA[i]) * ry + (dzA[i] - szA[i]) * rz;
                        double w = 1.0;
                        if (huber)
                        {
                            double ar = Math.Abs(residual);
                            w = ar <= huberDelta ? 1.0 : huberDelta / ar;
                        }
                        if (horizontalBias)
                            w *= 0.25 + 0.75 * Math.Abs(rz);
                        double j0 = rx, j1 = ry, j2 = rz;
                        double lx = sxA[i] - pivotX, ly = syA[i] - pivotY, lz = szA[i] - pivotZ;
                        double j3 = ry * lx - rx * ly;
                        // Pitch Jacobian: n·(∂p/∂pitch) = nx*sz − nz*sx. Swapped sign walked
                        // pitch the wrong way (Hillclimb B3 6-DOF diverge).
                        double j4 = rx * lz - rz * lx;
                        double j5 = rz * ly - ry * lz;
                        AccumulateWeighted(a, b, j0, j1, j2, j3, j4, j5, residual, w);
                    }
                    else
                    {
                        double rx = dxA[i] - sxA[i], ry = dyA[i] - syA[i], rz = dzA[i] - szA[i];
                        double w = 1.0;
                        if (huber)
                        {
                            double ar = Math.Sqrt(rx * rx + ry * ry + rz * rz);
                            w = ar <= huberDelta ? 1.0 : huberDelta / Math.Max(ar, 1e-12);
                        }
                        AddPointToPointWeighted(a, b, sxA[i] - pivotX, syA[i] - pivotY, szA[i] - pivotZ, rx, ry, rz, w);
                    }
                }

                for (int k = 0; k < 6; k++) a[k, k] += 1e-6;

                double[] sol;
                try
                {
                    sol = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(a, b);
                }
                catch
                {
                    break;
                }

                tx += sol[0];
                ty += sol[1];
                tz += sol[2];
                yaw += sol[3];
                pitch += sol[4];
                roll += sol[5];

                if (Math.Abs(sol[0]) + Math.Abs(sol[1]) + Math.Abs(sol[2]) < 1e-4 &&
                    Math.Abs(sol[3]) + Math.Abs(sol[4]) + Math.Abs(sol[5]) < 1e-5)
                    break;
            }
        }

        // Zero pairs → Inf so loop closure does not treat a miss as a perfect match.
        // A handful of pairs stays finite: unmatched points were dropped, the window continues.
        double outRmse = double.IsFinite(lastRmse) ? lastRmse : double.PositiveInfinity;
        double outPitch = planarMotion ? seed.Pitch : pitch;
        double outRoll = planarMotion ? seed.Roll : roll;
        var local = RigidTransform.FromYawPitchRoll(yaw, outPitch, outRoll, tx, ty, tz);
        double worldTx = tx + pivotX - (local.R00 * pivotX + local.R01 * pivotY + local.R02 * pivotZ);
        double worldTy = ty + pivotY - (local.R10 * pivotX + local.R11 * pivotY + local.R12 * pivotZ);
        double worldTz = tz + pivotZ - (local.R20 * pivotX + local.R21 * pivotY + local.R22 * pivotZ);
        return RigidTransform.FromMatrixRows(
            [local.R00, local.R01, local.R02, worldTx],
            [local.R10, local.R11, local.R12, worldTy],
            [local.R20, local.R21, local.R22, worldTz]) with
        {
            Rmse = outRmse,
            Iterations = iters
        };
    }

    private static void AccumulateWeighted4(
        double[,] a, double[] b,
        double j0, double j1, double j2, double j3,
        double residual, double w)
    {
        double w0 = w * j0, w1 = w * j1, w2 = w * j2, w3 = w * j3;
        a[0, 0] += w0 * j0; a[0, 1] += w0 * j1; a[0, 2] += w0 * j2; a[0, 3] += w0 * j3;
        a[1, 0] += w1 * j0; a[1, 1] += w1 * j1; a[1, 2] += w1 * j2; a[1, 3] += w1 * j3;
        a[2, 0] += w2 * j0; a[2, 1] += w2 * j1; a[2, 2] += w2 * j2; a[2, 3] += w2 * j3;
        a[3, 0] += w3 * j0; a[3, 1] += w3 * j1; a[3, 2] += w3 * j2; a[3, 3] += w3 * j3;
        b[0] -= w * residual * j0;
        b[1] -= w * residual * j1;
        b[2] -= w * residual * j2;
        b[3] -= w * residual * j3;
    }

    public static PointCloudBuffer VoxelDownsample(PointCloudBuffer cloud, double voxel, int maxPoints)
    {
        if (cloud.Count == 0) return cloud;
        var outCloud = new PointCloudBuffer
        {
            Name = cloud.Name + "_voxel",
            ScannerKind = cloud.ScannerKind
        };
        outCloud.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);

        var indices = new int[Math.Min(cloud.Count, Math.Max(1, maxPoints))];
        if (GeoAppKernelsNative.TryVoxelDownsampleIndices(
                cloud.X, cloud.Y, cloud.Z, cloud.Count, voxel, maxPoints, indices, out int written)
            && written > 0)
        {
            for (int k = 0; k < written; k++)
            {
                int i = indices[k];
                outCloud.AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i]);
            }
            outCloud.Trim();
            return outCloud;
        }

        double inv = 1.0 / Math.Max(1e-6, voxel);
        var map = new Dictionary<(int, int, int), int>(Math.Min(cloud.Count, maxPoints));
        for (int i = 0; i < cloud.Count; i++)
        {
            int gx = (int)Math.Floor(cloud.X[i] * inv);
            int gy = (int)Math.Floor(cloud.Y[i] * inv);
            int gz = (int)Math.Floor(cloud.Z[i] * inv);
            var key = (gx, gy, gz);
            if (!map.TryAdd(key, i)) continue;
            outCloud.AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i]);
            if (outCloud.Count >= maxPoints) break;
        }

        outCloud.Trim();
        return outCloud;
    }

    private static bool TryFillNormalsNative(
        PointCloudBuffer cloud, double cell, (double nx, double ny, double nz)[] normals)
    {
        if (!GeoAppKernelsNative.IsEnabled || cloud.Count == 0 || normals.Length < cloud.Count)
            return false;
        var nx = new double[cloud.Count];
        var ny = new double[cloud.Count];
        var nz = new double[cloud.Count];
        if (!GeoAppKernelsNative.TryEstimateNormals(
                cloud.X, cloud.Y, cloud.Z, cloud.OriginX, cloud.OriginY, cloud.OriginZ,
                cloud.Count, cell, nx, ny, nz))
            return false;
        for (int i = 0; i < cloud.Count; i++)
            normals[i] = (nx[i], ny[i], nz[i]);
        return true;
    }

    private static Dictionary<(int, int, int), List<int>> BuildGrid(PointCloudBuffer cloud, double cell)
    {
        double inv = 1.0 / Math.Max(1e-6, cell);
        var grid = new Dictionary<(int, int, int), List<int>>(cloud.Count / 4 + 16);
        for (int i = 0; i < cloud.Count; i++)
        {
            int gx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) * inv);
            int gy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) * inv);
            int gz = (int)Math.Floor((cloud.OriginZ + cloud.Z[i]) * inv);
            var key = (gx, gy, gz);
            if (!grid.TryGetValue(key, out var list))
            {
                list = new List<int>(8);
                grid[key] = list;
            }
            list.Add(i);
        }
        return grid;
    }

    private static bool FindNearest(
        Dictionary<(int, int, int), List<int>> grid,
        PointCloudBuffer cloud,
        double cell,
        double x, double y, double z,
        out int best, out double bestDist2)
    {
        best = -1;
        bestDist2 = double.PositiveInfinity;
        int cx = (int)Math.Floor(x / cell);
        int cy = (int)Math.Floor(y / cell);
        int cz = (int)Math.Floor(z / cell);
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
        {
            if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var list)) continue;
            foreach (int i in list)
            {
                double px = cloud.OriginX + cloud.X[i];
                double py = cloud.OriginY + cloud.Y[i];
                double pz = cloud.OriginZ + cloud.Z[i];
                double ddx = px - x, ddy = py - y, ddz = pz - z;
                double d2 = ddx * ddx + ddy * ddy + ddz * ddz;
                if (d2 < bestDist2)
                {
                    bestDist2 = d2;
                    best = i;
                }
            }
        }

        return best >= 0;
    }

    private static void EstimateNormal(
        Dictionary<(int, int, int), List<int>> grid,
        PointCloudBuffer cloud,
        double cell,
        int index,
        out double nx, out double ny, out double nz)
    {
        double x = cloud.OriginX + cloud.X[index];
        double y = cloud.OriginY + cloud.Y[index];
        double z = cloud.OriginZ + cloud.Z[index];
        nx = 0; ny = 0; nz = 1;
        var pts = new List<(double, double, double)>(16) { (x, y, z) };
        int cx = (int)Math.Floor(x / cell);
        int cy = (int)Math.Floor(y / cell);
        int cz = (int)Math.Floor(z / cell);
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
        {
            if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var list)) continue;
            foreach (int i in list)
            {
                pts.Add((cloud.OriginX + cloud.X[i], cloud.OriginY + cloud.Y[i], cloud.OriginZ + cloud.Z[i]));
                if (pts.Count >= 24) goto pca;
            }
        }

        pca:
        if (pts.Count < 4) return;
        double mx = 0, my = 0, mz = 0;
        foreach (var p in pts) { mx += p.Item1; my += p.Item2; mz += p.Item3; }
        mx /= pts.Count; my /= pts.Count; mz /= pts.Count;
        double cxx = 0, cxy = 0, cxz = 0, cyy = 0, cyz = 0, czz = 0;
        foreach (var p in pts)
        {
            double dx = p.Item1 - mx, dy = p.Item2 - my, dz = p.Item3 - mz;
            cxx += dx * dx; cxy += dx * dy; cxz += dx * dz;
            cyy += dy * dy; cyz += dy * dz; czz += dz * dz;
        }
        // Inverse iteration on (cov + εI) for smallest eigenvector (surface normal).
        double eps = 1e-6 * (cxx + cyy + czz + 1e-9);
        double a00 = cxx + eps, a01 = cxy, a02 = cxz;
        double a11 = cyy + eps, a12 = cyz, a22 = czz + eps;
        nx = 0; ny = 0; nz = 1;
        for (int k = 0; k < 10; k++)
        {
            // Solve (cov+εI) v = n via Cholesky 3×3
            double l00 = Math.Sqrt(Math.Max(a00, 1e-18));
            double l10 = a01 / l00, l20 = a02 / l00;
            double l11 = Math.Sqrt(Math.Max(a11 - l10 * l10, 1e-18));
            double l21 = (a12 - l10 * l20) / l11;
            double l22 = Math.Sqrt(Math.Max(a22 - l20 * l20 - l21 * l21, 1e-18));
            // forward
            double y0 = nx / l00;
            double y1 = (ny - l10 * y0) / l11;
            double y2 = (nz - l20 * y0 - l21 * y1) / l22;
            // back
            double v2 = y2 / l22;
            double v1 = (y1 - l21 * v2) / l11;
            double v0 = (y0 - l10 * v1 - l20 * v2) / l00;
            double nlen = Math.Sqrt(v0 * v0 + v1 * v1 + v2 * v2) + 1e-12;
            nx = v0 / nlen; ny = v1 / nlen; nz = v2 / nlen;
        }
        if (nz < 0) { nx = -nx; ny = -ny; nz = -nz; }
    }

    private static void Accumulate(double[,] a, double[] b, double j0, double j1, double j2, double j3, double j4, double j5, double r) =>
        AccumulateWeighted(a, b, j0, j1, j2, j3, j4, j5, r, 1.0);

    private static void AccumulateWeighted(
        double[,] a, double[] b,
        double j0, double j1, double j2, double j3, double j4, double j5,
        double r, double w)
    {
        if (w <= 0) return;
        double[] j = [j0, j1, j2, j3, j4, j5];
        for (int r0 = 0; r0 < 6; r0++)
        {
            b[r0] += w * j[r0] * r;
            for (int c0 = 0; c0 < 6; c0++)
                a[r0, c0] += w * j[r0] * j[c0];
        }
    }

    private static void AddPointToPoint(double[,] a, double[] b, double sx, double sy, double sz, double rx, double ry, double rz) =>
        AddPointToPointWeighted(a, b, sx, sy, sz, rx, ry, rz, 1.0);

    private static void AddPointToPointWeighted(
        double[,] a, double[] b,
        double sx, double sy, double sz,
        double rx, double ry, double rz,
        double w)
    {
        // residuals for translation + small rotation cross
        // r = R*p + t - q ≈ [I, -[p]x] * [t; w]
        AccumulateWeighted(a, b, 1, 0, 0, 0, sz, -sy, rx, w);
        AccumulateWeighted(a, b, 0, 1, 0, -sz, 0, sx, ry, w);
        AccumulateWeighted(a, b, 0, 0, 1, sy, -sx, 0, rz, w);
    }

    public static void ApplyEuler(
        double x, double y, double z,
        double tx, double ty, double tz,
        double yaw, double pitch, double roll,
        out double ox, out double oy, out double oz)
    {
        new TrajectoryPose { X = tx, Y = ty, Z = tz, Yaw = yaw, Pitch = pitch, Roll = roll }
            .TransformPoint(x, y, z, out ox, out oy, out oz);
    }
}
