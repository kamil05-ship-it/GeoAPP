using System;
using System.Collections.Generic;
using System.Threading;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Przesuwa niezłożony skan na już złożoną chmurę: seed środkiem, potem ICP.
/// Nie dopasowuje do osobnej chmury referencyjnej — celem jest złożony zestaw skanów.
/// </summary>
public static class ScanCloudFitter
{
    public sealed class FitResult
    {
        public required PointCloudBuffer Transformed { get; init; }
        public required PointCloudIcp.RigidTransform Transform { get; init; }
        public double SeedShiftM { get; init; }
        public double RmseM { get; init; }
        public int Overlap { get; init; }
        public string Summary { get; init; } = "";
    }

    public static bool SharesProjectedFrame(PointCloudBuffer a, PointCloudBuffer b)
    {
        var ba = a.Bounds;
        var bb = b.Bounds;
        if (!ba.IsValid || !bb.IsValid) return false;
        double acx = 0.5 * (ba.MinX + ba.MaxX);
        double acy = 0.5 * (ba.MinY + ba.MaxY);
        double bcx = 0.5 * (bb.MinX + bb.MaxX);
        double bcy = 0.5 * (bb.MinY + bb.MaxY);
        bool aProj = Math.Abs(acx) > 10000 || Math.Abs(acy) > 10000;
        bool bProj = Math.Abs(bcx) > 10000 || Math.Abs(bcy) > 10000;
        if (aProj != bProj) return false;
        double dx = acx - bcx, dy = acy - bcy;
        return Math.Sqrt(dx * dx + dy * dy) < 250.0;
    }

    public static FitResult FitMovingOntoAssembled(
        PointCloudBuffer moving,
        PointCloudBuffer assembled,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var seed = PointCloudIcp.RigidTransform.Identity;
        double shift = MedianDistance(moving, assembled);
        var identity = MeasureOverlap(moving, assembled, search: 0.40, voxel: 0.08);
        int sampled = Math.Max(1, (moving.Count + Math.Max(1, moving.Count / 80_000) - 1) / Math.Max(1, moving.Count / 80_000));
        bool alreadyOnAssembled = SharesProjectedFrame(moving, assembled)
            && identity.Overlap >= Math.Max(80, sampled / 2)
            && identity.Rmse <= 0.02;
        if (alreadyOnAssembled || (shift <= 1.0 && identity.Overlap >= 80 && identity.Rmse <= 0.02))
        {
            var kept = Apply(moving, seed, assembled.OriginX, assembled.OriginY, assembled.OriginZ);
            kept.Name = moving.Name + "_fitted";
            kept.SourcePath = moving.SourcePath;
            kept.ScannerKind = moving.ScannerKind;
            if (moving.HasStation)
                kept.FillStation(moving.Station![0]);
            string keepSummary =
                $"Fit {moving.Name} → złożone: identity RMSE={identity.Rmse:F4} m, overlap={identity.Overlap}";
            return new FitResult
            {
                Transformed = kept,
                Transform = seed,
                SeedShiftM = shift,
                RmseM = identity.Rmse,
                Overlap = identity.Overlap,
                Summary = keepSummary
            };
        }
        if (shift > 1.0 && !SharesProjectedFrame(moving, assembled))
            seed = BestYawCentroidSeed(moving, assembled);
        else if (SharesProjectedFrame(moving, assembled) && identity.Overlap >= 80
                 && !double.IsNaN(identity.Rmse) && identity.Rmse > 0.02)
        {
            var delta = EstimateMedianShift(moving, assembled, search: 0.40, voxel: 0.08);
            seed = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, delta.Dx, delta.Dy, delta.Dz);
        }

        var seeded = Apply(moving, seed, assembled.OriginX, assembled.OriginY, assembled.OriginZ);
        var icp = PointCloudIcp.Align(
            seeded, assembled,
            maxIterations: 24,
            voxelSize: 0.25,
            pointToPlane: true,
            maxSamples: 6000,
            multiScale: true,
            trimmed: true,
            huber: true);
        var mid = Apply(seeded, icp, assembled.OriginX, assembled.OriginY, assembled.OriginZ);
        var fine = PointCloudIcp.Align(
            mid, assembled,
            maxIterations: 20,
            voxelSize: 0.08,
            pointToPlane: true,
            maxSamples: 8000,
            multiScale: true,
            trimmed: true,
            huber: true);
        var combined = Compose(fine, Compose(icp, seed));
        var transformed = Apply(moving, combined, assembled.OriginX, assembled.OriginY, assembled.OriginZ);
        transformed.Name = moving.Name + "_fitted";
        transformed.SourcePath = moving.SourcePath;
        transformed.ScannerKind = moving.ScannerKind;
        if (moving.HasStation)
            transformed.FillStation(moving.Station![0]);

        var (rmse, overlap) = MeasureOverlap(transformed, assembled, search: 0.40, voxel: 0.08);
        if (identity.Overlap >= 80 && !double.IsNaN(identity.Rmse)
            && (double.IsNaN(rmse) || identity.Rmse <= rmse)
            && identity.Overlap >= overlap)
        {
            var kept = Apply(moving, PointCloudIcp.RigidTransform.Identity,
                assembled.OriginX, assembled.OriginY, assembled.OriginZ);
            kept.Name = moving.Name + "_fitted";
            kept.SourcePath = moving.SourcePath;
            kept.ScannerKind = moving.ScannerKind;
            if (moving.HasStation)
                kept.FillStation(moving.Station![0]);
            string keepSummary =
                $"Fit {moving.Name} → złożone: identity RMSE={identity.Rmse:F4} m, overlap={identity.Overlap}";
            return new FitResult
            {
                Transformed = kept,
                Transform = PointCloudIcp.RigidTransform.Identity,
                SeedShiftM = shift,
                RmseM = identity.Rmse,
                Overlap = identity.Overlap,
                Summary = keepSummary
            };
        }
        string summary =
            $"Fit {moving.Name} → złożone: seed Δ={shift:F3} m, ICP RMSE={rmse:F4} m, overlap={overlap}";
        return new FitResult
        {
            Transformed = transformed,
            Transform = combined,
            SeedShiftM = shift,
            RmseM = rmse,
            Overlap = overlap,
            Summary = summary
        };
    }

    public static PointCloudBuffer Apply(
        PointCloudBuffer src,
        PointCloudIcp.RigidTransform t,
        double? originX = null,
        double? originY = null,
        double? originZ = null)
    {
        var dst = new PointCloudBuffer
        {
            Name = src.Name,
            SourcePath = src.SourcePath,
            ScannerKind = src.ScannerKind
        };
        dst.SetOrigin(originX ?? src.OriginX, originY ?? src.OriginY, originZ ?? src.OriginZ);
        for (int i = 0; i < src.Count; i++)
        {
            double wx = src.OriginX + src.X[i];
            double wy = src.OriginY + src.Y[i];
            double wz = src.OriginZ + src.Z[i];
            t.Apply(wx, wy, wz, out double ox, out double oy, out double oz);
            dst.AddWorldPoint(ox, oy, oz, src.Intensity[i], src.R[i], src.G[i], src.B[i],
                src.HasTime ? src.Time![i] : null,
                src.HasClassification ? src.Classification[i] : null,
                src.HasStation ? src.Station![i] : null,
                src.HasEpoch ? src.Epoch![i] : null,
                src.HasReturnNumber ? src.ReturnNumber![i] : null,
                src.HasScanAngle ? src.ScanAngle![i] : null);
        }
        dst.Trim();
        dst.RecalculateBounds();
        if (src.HasRgb) dst.MarkHasRgb();
        return dst;
    }

    public static (double Rmse, int Overlap) MeasureOverlap(
        PointCloudBuffer moving, PointCloudBuffer assembled, double search, double voxel)
    {
        var map = new Dictionary<(int, int, int), (double X, double Y, double Z)>();
        for (int i = 0; i < assembled.Count; i++)
        {
            double x = assembled.OriginX + assembled.X[i];
            double y = assembled.OriginY + assembled.Y[i];
            double z = assembled.OriginZ + assembled.Z[i];
            var key = Key(x, y, z, voxel);
            map.TryAdd(key, (x, y, z));
        }

        double sum2 = 0;
        int n = 0;
        int step = Math.Max(1, moving.Count / 80_000);
        int radius = Math.Max(1, (int)Math.Ceiling(search / voxel));
        for (int i = 0; i < moving.Count; i += step)
        {
            double wx = moving.OriginX + moving.X[i];
            double wy = moving.OriginY + moving.Y[i];
            double wz = moving.OriginZ + moving.Z[i];
            var key = Key(wx, wy, wz, voxel);
            double best = search;
            bool hit = false;
            for (int dx = -radius; dx <= radius; dx++)
            for (int dy = -radius; dy <= radius; dy++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                if (!map.TryGetValue((key.Item1 + dx, key.Item2 + dy, key.Item3 + dz), out var q))
                    continue;
                double ddx = wx - q.X, ddy = wy - q.Y, ddz = wz - q.Z;
                double d = Math.Sqrt(ddx * ddx + ddy * ddy + ddz * ddz);
                if (d < best)
                {
                    best = d;
                    hit = true;
                }
            }
            if (!hit) continue;
            sum2 += best * best;
            n++;
        }
        return (n == 0 ? double.NaN : Math.Sqrt(sum2 / n), n);
    }

    public static (double Dx, double Dy, double Dz) EstimateMedianShift(
        PointCloudBuffer moving, PointCloudBuffer assembled, double search, double voxel)
    {
        var map = new Dictionary<(int, int, int), (double X, double Y, double Z)>();
        for (int i = 0; i < assembled.Count; i++)
        {
            double x = assembled.OriginX + assembled.X[i];
            double y = assembled.OriginY + assembled.Y[i];
            double z = assembled.OriginZ + assembled.Z[i];
            map.TryAdd(Key(x, y, z, voxel), (x, y, z));
        }

        var dxs = new List<double>();
        var dys = new List<double>();
        var dzs = new List<double>();
        int step = Math.Max(1, moving.Count / 80_000);
        int radius = Math.Max(1, (int)Math.Ceiling(search / voxel));
        for (int i = 0; i < moving.Count; i += step)
        {
            double wx = moving.OriginX + moving.X[i];
            double wy = moving.OriginY + moving.Y[i];
            double wz = moving.OriginZ + moving.Z[i];
            var key = Key(wx, wy, wz, voxel);
            double best = search;
            double bx = 0, by = 0, bz = 0;
            bool hit = false;
            for (int dx = -radius; dx <= radius; dx++)
            for (int dy = -radius; dy <= radius; dy++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                if (!map.TryGetValue((key.Item1 + dx, key.Item2 + dy, key.Item3 + dz), out var q))
                    continue;
                double ddx = q.X - wx, ddy = q.Y - wy, ddz = q.Z - wz;
                double d = Math.Sqrt(ddx * ddx + ddy * ddy + ddz * ddz);
                if (d < best)
                {
                    best = d;
                    bx = ddx; by = ddy; bz = ddz;
                    hit = true;
                }
            }
            if (!hit) continue;
            dxs.Add(bx); dys.Add(by); dzs.Add(bz);
        }
        if (dxs.Count == 0) return (0, 0, 0);
        dxs.Sort(); dys.Sort(); dzs.Sort();
        return (dxs[dxs.Count / 2], dys[dys.Count / 2], dzs[dzs.Count / 2]);
    }

    private static (int, int, int) Key(double x, double y, double z, double voxel) =>
        ((int)Math.Floor(x / voxel), (int)Math.Floor(y / voxel), (int)Math.Floor(z / voxel));

    private static double MedianDistance(PointCloudBuffer a, PointCloudBuffer b)
    {
        MedianCenter(a, out double ax, out double ay, out double az);
        MedianCenter(b, out double bx, out double by, out double bz);
        double dx = ax - bx, dy = ay - by, dz = az - bz;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static void MedianCenter(PointCloudBuffer cloud, out double x, out double y, out double z)
    {
        int n = cloud.Count;
        if (n == 0)
        {
            x = y = z = 0;
            return;
        }
        int step = Math.Max(1, n / 20_000);
        var xs = new List<double>();
        var ys = new List<double>();
        var zs = new List<double>();
        for (int i = 0; i < n; i += step)
        {
            xs.Add(cloud.OriginX + cloud.X[i]);
            ys.Add(cloud.OriginY + cloud.Y[i]);
            zs.Add(cloud.OriginZ + cloud.Z[i]);
        }
        xs.Sort(); ys.Sort(); zs.Sort();
        x = xs[xs.Count / 2];
        y = ys[ys.Count / 2];
        z = zs[zs.Count / 2];
    }

    private static PointCloudIcp.RigidTransform BestYawCentroidSeed(PointCloudBuffer moving, PointCloudBuffer assembled)
    {
        MedianCenter(moving, out double mx, out double my, out double mz);
        MedianCenter(assembled, out double ax, out double ay, out double az);
        var movingThin = Thin(moving, 2500);
        var assembledThin = Thin(assembled, 40_000);
        PointCloudIcp.RigidTransform best = PointCloudIcp.RigidTransform.Identity;
        int bestOverlap = -1;
        for (int deg = 0; deg < 360; deg += 20)
        {
            double yaw = deg * Math.PI / 180.0;
            double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
            double rx = cy * mx - sy * my;
            double ry = sy * mx + cy * my;
            for (int dx = -48; dx <= 48; dx += 12)
            for (int dy = -48; dy <= 48; dy += 12)
            {
                var candidate = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                    yaw, 0, 0, ax - rx + dx, ay - ry + dy, az - mz);
                var seeded = Apply(movingThin, candidate, assembled.OriginX, assembled.OriginY, assembled.OriginZ);
                var overlap = MeasureOverlap(seeded, assembledThin, search: 1.50, voxel: 0.60);
                if (overlap.Overlap > bestOverlap)
                {
                    bestOverlap = overlap.Overlap;
                    best = candidate;
                }
            }
        }
        return best;
    }

    private static PointCloudBuffer Thin(PointCloudBuffer src, int maxPoints)
    {
        if (src.Count <= maxPoints) return src;
        var dst = new PointCloudBuffer { Name = src.Name + "_thin", ScannerKind = src.ScannerKind };
        dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        int step = Math.Max(1, src.Count / maxPoints);
        for (int i = 0; i < src.Count; i += step)
        {
            dst.AddWorldPoint(src.OriginX + src.X[i], src.OriginY + src.Y[i], src.OriginZ + src.Z[i],
                src.Intensity[i], src.R[i], src.G[i], src.B[i]);
        }
        dst.Trim();
        dst.RecalculateBounds();
        return dst;
    }

    private static void Centroid(PointCloudBuffer cloud, out double x, out double y, out double z)
    {
        var b = cloud.Bounds;
        x = 0.5 * (b.MinX + b.MaxX);
        y = 0.5 * (b.MinY + b.MaxY);
        z = 0.5 * (b.MinZ + b.MaxZ);
    }

    private static PointCloudIcp.RigidTransform Compose(
        PointCloudIcp.RigidTransform second, PointCloudIcp.RigidTransform first)
    {
        first.Apply(0, 0, 0, out double f0x, out double f0y, out double f0z);
        second.Apply(f0x, f0y, f0z, out double tx, out double ty, out double tz);
        first.Apply(1, 0, 0, out double fxx, out double fxy, out double fxz);
        first.Apply(0, 1, 0, out double fyx, out double fyy, out double fyz);
        first.Apply(0, 0, 1, out double fzx, out double fzy, out double fzz);
        second.Apply(fxx, fxy, fxz, out double x00, out double x10, out double x20);
        second.Apply(fyx, fyy, fyz, out double x01, out double x11, out double x21);
        second.Apply(fzx, fzy, fzz, out double x02, out double x12, out double x22);
        return PointCloudIcp.RigidTransform.FromMatrixRows(
            [x00 - tx, x01 - tx, x02 - tx, tx],
            [x10 - ty, x11 - ty, x12 - ty, ty],
            [x20 - tz, x21 - tz, x22 - tz, tz]);
    }
}
