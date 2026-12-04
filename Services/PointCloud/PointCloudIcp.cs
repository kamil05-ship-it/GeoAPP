using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Lekki ICP point-to-point + point-to-plane (normals z PCA lokalnego).
/// Wzorowany na metrykach HDMapping (wybór metryki ma największy wpływ),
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

        public static RigidTransform Identity => new();

        public static RigidTransform FromYawPitchRoll(double yaw, double pitch, double roll, double tx, double ty, double tz) =>
            new() { Yaw = yaw, Pitch = pitch, Roll = roll, Tx = tx, Ty = ty, Tz = tz };

        /// <summary>Wiersze macierzy 3×4 [R|t] jak w poses.reg HDMapping.</summary>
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
            return new RigidTransform { Tx = tx, Ty = ty, Tz = tz, Yaw = yaw, Pitch = pitch, Roll = roll };
        }

        public void Apply(double x, double y, double z, out double ox, out double oy, out double oz)
        {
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
        bool multiScale = false)
    {
        // Hillclimb B1: coarse→fine ICP (większy voxel, mniej iteracji → dopracowanie).
        if (multiScale && voxelSize > 0.05)
        {
            var coarse = AlignCore(source, target,
                maxIterations: Math.Max(4, maxIterations / 2),
                voxelSize: voxelSize * 2.2,
                pointToPlane: pointToPlane,
                maxSamples: Math.Max(800, maxSamples / 2),
                seed: RigidTransform.Identity);
            return AlignCore(source, target,
                maxIterations: maxIterations,
                voxelSize: voxelSize,
                pointToPlane: pointToPlane,
                maxSamples: maxSamples,
                seed: coarse);
        }

        return AlignCore(source, target, maxIterations, voxelSize, pointToPlane, maxSamples, RigidTransform.Identity);
    }

    private static RigidTransform AlignCore(
        PointCloudBuffer source,
        PointCloudBuffer target,
        int maxIterations,
        double voxelSize,
        bool pointToPlane,
        int maxSamples,
        RigidTransform seed)
    {
        var src = VoxelDownsample(source, voxelSize, maxSamples);
        var dst = VoxelDownsample(target, voxelSize, maxSamples * 2);
        if (src.Count < 10 || dst.Count < 10)
            return seed;

        double cell = Math.Max(voxelSize * 2, 0.5);
        var grid = BuildGrid(dst, cell);
        double tx = seed.Tx, ty = seed.Ty, tz = seed.Tz, yaw = seed.Yaw, pitch = seed.Pitch, roll = seed.Roll;
        double lastRmse = double.PositiveInfinity;
        int iters = 0;

        // Cache normals once — EstimateNormal per correspondence was the ICP hotspot (cykl 2).
        var normals = new (double nx, double ny, double nz)[dst.Count];
        Parallel.For(0, dst.Count, j =>
        {
            EstimateNormal(grid, dst, cell, j, out double nx, out double ny, out double nz);
            normals[j] = (nx, ny, nz);
        });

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

        double maxDist2 = voxelSize * voxelSize * 25;
        for (int iter = 0; iter < maxIterations; iter++)
        {
            iters = iter + 1;
            Array.Clear(hit, 0, hit.Length);
            double curTx = tx, curTy = ty, curTz = tz, curYaw = yaw, curPitch = pitch, curRoll = roll;

            Parallel.For(0, src.Count, i =>
            {
                double wx = src.OriginX + src.X[i];
                double wy = src.OriginY + src.Y[i];
                double wz = src.OriginZ + src.Z[i];
                ApplyEuler(wx, wy, wz, curTx, curTy, curTz, curYaw, curPitch, curRoll, out double sx, out double sy, out double sz);
                if (!FindNearest(grid, dst, cell, sx, sy, sz, out int j, out double dist2))
                    return;
                if (dist2 > maxDist2) return;

                sxA[i] = sx; syA[i] = sy; szA[i] = sz;
                dxA[i] = dst.OriginX + dst.X[j];
                dyA[i] = dst.OriginY + dst.Y[j];
                dzA[i] = dst.OriginZ + dst.Z[j];
                var n = normals[j];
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
            if (used < 12) break;
            double rmse = Math.Sqrt(rmseAcc / used);
            lastRmse = rmse;

            // małe kąty: 6-DOF LS
            var a = new double[6, 6];
            var b = new double[6];
            for (int i = 0; i < hit.Length; i++)
            {
                if (hit[i] == 0) continue;
                if (pointToPlane)
                {
                    double rx = nxA[i], ry = nyA[i], rz = nzA[i];
                    double residual = (dxA[i] - sxA[i]) * rx + (dyA[i] - syA[i]) * ry + (dzA[i] - szA[i]) * rz;
                    double j0 = rx, j1 = ry, j2 = rz;
                    double j3 = ry * sxA[i] - rx * syA[i];
                    double j4 = rz * sxA[i] - rx * szA[i];
                    double j5 = rz * syA[i] - ry * szA[i];
                    Accumulate(a, b, j0, j1, j2, j3, j4, j5, residual);
                }
                else
                {
                    AddPointToPoint(a, b, sxA[i], syA[i], szA[i], dxA[i] - sxA[i], dyA[i] - syA[i], dzA[i] - szA[i]);
                }
            }

            // damping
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

        return new RigidTransform
        {
            Tx = tx, Ty = ty, Tz = tz, Yaw = yaw, Pitch = pitch, Roll = roll,
            Rmse = double.IsFinite(lastRmse) ? lastRmse : 0,
            Iterations = iters
        };
    }

    public static PointCloudBuffer VoxelDownsample(PointCloudBuffer cloud, double voxel, int maxPoints)
    {
        if (cloud.Count == 0) return cloud;
        double inv = 1.0 / Math.Max(1e-6, voxel);
        var map = new Dictionary<(int, int, int), int>(Math.Min(cloud.Count, maxPoints));
        var outCloud = new PointCloudBuffer
        {
            Name = cloud.Name + "_voxel",
            ScannerKind = cloud.ScannerKind
        };
        outCloud.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);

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
        // power iteration for smallest eigenvector of cov — start from (0,0,1)
        nx = 0; ny = 0; nz = 1;
        for (int k = 0; k < 8; k++)
        {
            // inverse iteration approx: n = cov^{-1} n via few CG — simpler: cross of two principal via deflation skip
            // Use analytic: n = normalize(cov * random) for largest, then...
            double vx = cxx * nx + cxy * ny + cxz * nz;
            double vy = cxy * nx + cyy * ny + cyz * nz;
            double vz = cxz * nx + cyz * ny + czz * nz;
            // We want smallest — subtract projection onto rough largest
            double lx = cxx * 1 + cxy * 0 + cxz * 0;
            double ly = cxy * 1 + cyy * 0 + cyz * 0;
            double lz = cxz * 1 + cyz * 0 + czz * 0;
            double llen = Math.Sqrt(lx * lx + ly * ly + lz * lz) + 1e-12;
            lx /= llen; ly /= llen; lz /= llen;
            double dot = vx * lx + vy * ly + vz * lz;
            nx = vx - dot * lx; ny = vy - dot * ly; nz = vz - dot * lz;
            double nlen = Math.Sqrt(nx * nx + ny * ny + nz * nz) + 1e-12;
            nx /= nlen; ny /= nlen; nz /= nlen;
        }
        if (nz < 0) { nx = -nx; ny = -ny; nz = -nz; }
    }

    private static void Accumulate(double[,] a, double[] b, double j0, double j1, double j2, double j3, double j4, double j5, double r)
    {
        double[] j = [j0, j1, j2, j3, j4, j5];
        for (int r0 = 0; r0 < 6; r0++)
        {
            b[r0] += j[r0] * r;
            for (int c0 = 0; c0 < 6; c0++)
                a[r0, c0] += j[r0] * j[c0];
        }
    }

    private static void AddPointToPoint(double[,] a, double[] b, double sx, double sy, double sz, double rx, double ry, double rz)
    {
        // residuals for translation + small rotation cross
        // r = R*p + t - q ≈ [I, -[p]x] * [t; w]
        // For each axis:
        Accumulate(a, b, 1, 0, 0, 0, sz, -sy, rx);
        Accumulate(a, b, 0, 1, 0, -sz, 0, sx, ry);
        Accumulate(a, b, 0, 0, 1, sy, -sx, 0, rz);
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
