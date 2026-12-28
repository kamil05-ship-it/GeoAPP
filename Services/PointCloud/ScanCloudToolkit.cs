using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Toolkit Skanery 3D — 30 narzędzi chmury (SOR/crop/PCA/RANSAC/pose-graph lite + denoise×4).
/// </summary>
public static class ScanCloudToolkit
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed class Result
    {
        public ScanToolId Id { get; init; }
        public bool Ok { get; init; }
        public string Message { get; init; } = "";
        public PointCloudBuffer? Cloud { get; init; }
        public IReadOnlyList<TrajectoryPose>? Trajectory { get; init; }
        public string ReportText { get; init; } = "";
    }

    public static Result Run(
        ScanToolId id,
        PointCloudBuffer cloud,
        IReadOnlyList<TrajectoryPose>? trajectory = null)
    {
        try
        {
            return id switch
            {
                ScanToolId.StatisticalOutlierRemoval => StatisticalOutlierRemoval(cloud),
                ScanToolId.RadiusOutlierRemoval => RadiusOutlierRemoval(cloud),
                ScanToolId.VoxelDownsample => Voxel(cloud),
                ScanToolId.RandomSubsample => RandomSubsample(cloud),
                ScanToolId.CropAabbPercentile => CropAabbPercentile(cloud),
                ScanToolId.CropHeightSlice => CropHeightSlice(cloud),
                ScanToolId.CropVerticalCylinder => CropVerticalCylinder(cloud),
                ScanToolId.TranslateToCentroid => TranslateToCentroid(cloud),
                ScanToolId.RotateYaw90 => RotateYaw90(cloud),
                ScanToolId.UniformScale => UniformScale(cloud, 2.0),
                ScanToolId.DeduplicateGrid => DeduplicateGrid(cloud, 0.01),
                ScanToolId.SpikeZMedianFilter => SpikeZMedianFilter(cloud),
                ScanToolId.EstimateNormalsRgb => EstimateNormalsRgb(cloud),
                ScanToolId.FitGroundPlaneRansac => FitGroundPlaneRansac(cloud, remove: false),
                ScanToolId.RemoveGroundByPlane => FitGroundPlaneRansac(cloud, remove: true),
                ScanToolId.FitVerticalFacadePlane => FitVerticalFacadePlane(cloud),
                ScanToolId.KeepGroundClass => KeepGroundClass(cloud),
                ScanToolId.ColorByHeightBands => ColorByHeightBands(cloud),
                ScanToolId.LocalDensityReport => LocalDensityReport(cloud),
                ScanToolId.IntensityStretch => IntensityStretch(cloud),
                ScanToolId.ColorByHeightRamp => ColorByHeightRamp(cloud),
                ScanToolId.ColorByIntensity => ColorByIntensity(cloud),
                ScanToolId.ExtentCovarianceReport => ExtentCovarianceReport(cloud),
                ScanToolId.SectionSlabExtract => SectionSlabExtract(cloud),
                ScanToolId.PoseGraphGlobalLite => PoseGraphGlobalLite(cloud, trajectory),
                ScanToolId.ImuPriorLioRefineLite => ImuPriorLioRefineLite(cloud, trajectory),
                ScanToolId.WindowReflectionDenoise => RunDenoiseTool(cloud, window: true, high: false, low: false, obj: false),
                ScanToolId.ClipTooHigh => RunDenoiseTool(cloud, window: false, high: true, low: false, obj: false),
                ScanToolId.ClipBelowGround => RunDenoiseTool(cloud, window: false, high: false, low: true, obj: false),
                ScanToolId.ObjectNmptBufferDenoise => RunDenoiseTool(cloud, window: false, high: false, low: false, obj: true),
                _ => Fail(id, "Nieznane narzędzie.")
            };
        }
        catch (Exception ex)
        {
            return Fail(id, ex.Message);
        }
    }

    public static IReadOnlyList<Result> RunCatalogSmoke()
    {
        var cloud = PointCloudBuffer.CreateSynthetic(2500, seed: 42);
        var traj = BuildDemoTrajectory(24);
        var list = new List<Result>(ScanToolkitCatalog.Count);
        foreach (var e in ScanToolkitCatalog.All)
            list.Add(Run(e.Id, cloud, traj));
        return list;
    }

    private static Result Ok(ScanToolId id, string msg, PointCloudBuffer? cloud = null,
        IReadOnlyList<TrajectoryPose>? traj = null, string report = "") =>
        new() { Id = id, Ok = true, Message = msg, Cloud = cloud, Trajectory = traj, ReportText = report };

    private static Result Fail(ScanToolId id, string msg) =>
        new() { Id = id, Ok = false, Message = msg };

    private static PointCloudBuffer CopyFiltered(PointCloudBuffer src, Func<int, bool> keep, string suffix)
    {
        var dst = new PointCloudBuffer
        {
            Name = src.Name + suffix,
            ScannerKind = src.ScannerKind,
            SourcePath = src.SourcePath
        };
        dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        for (int i = 0; i < src.Count; i++)
        {
            if (!keep(i)) continue;
            CopyPoint(src, i, dst);
        }
        dst.Trim();
        return dst;
    }

    private static void CopyPoint(PointCloudBuffer src, int i, PointCloudBuffer dst)
    {
        dst.AddLocalPoint(
            src.X[i], src.Y[i], src.Z[i],
            src.HasIntensity ? src.Intensity[i] : 0f,
            src.HasRgb ? src.R[i] : (byte)200,
            src.HasRgb ? src.G[i] : (byte)200,
            src.HasRgb ? src.B[i] : (byte)200,
            src.HasTime ? src.Time![i] : null,
            src.HasClassification ? src.Classification[i] : null,
            src.HasStation ? src.Station![i] : null,
            src.HasEpoch ? src.Epoch![i] : null,
            src.HasReturnNumber ? src.ReturnNumber![i] : null,
            src.HasScanAngle ? src.ScanAngle![i] : null);
    }

    private static PointCloudBuffer CloneAll(PointCloudBuffer src, string suffix)
    {
        var dst = new PointCloudBuffer
        {
            Name = src.Name + suffix,
            ScannerKind = src.ScannerKind,
            SourcePath = src.SourcePath
        };
        dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        for (int i = 0; i < src.Count; i++)
            CopyPoint(src, i, dst);
        dst.Trim();
        return dst;
    }

    /// <summary>Remesh global clean — tighter SOR than catalog default (whole-cloud sharpness).</summary>
    public static Result StatisticalOutlierRemovalForRemesh(
        PointCloudBuffer cloud, int k = 10, double stdMul = 1.15) =>
        StatisticalOutlierRemoval(cloud, k, stdMul);

    /// <summary>Remesh global clean — thinner radius OR than catalog default 0.75 m.</summary>
    public static Result RadiusOutlierRemovalForRemesh(
        PointCloudBuffer cloud, double radius = 0.42, int minNeighbors = 4) =>
        RadiusOutlierRemoval(cloud, radius, minNeighbors);

    /// <summary>Remesh seam dedupe — mild 3D grid (default 4 cm) to cut multi-frame bloom globally.</summary>
    public static Result DeduplicateGridForRemesh(PointCloudBuffer cloud, double stepMeters = 0.04) =>
        DeduplicateGrid(cloud, Math.Clamp(stepMeters, 0.01, 0.20));

    /// <summary>
    /// Gateable whole-cloud crispness (0.8.57): drop sparse XY cells (open-air / scan-line streaks).
    /// O(n) two-pass — safe on multi-M. Stacking/overlay is exact MRP mid on assemble, not here.
    /// </summary>
    public static Result ThinSparseSprayXyForRemesh(
        PointCloudBuffer cloud, double cellMeters = 0.35, int minPtsPerCell = 4)
    {
        if (cloud.Count < 200)
            return Fail(ScanToolId.DeduplicateGrid, "Za mało punktów.");
        cellMeters = Math.Clamp(cellMeters, 0.15, 1.0);
        minPtsPerCell = Math.Clamp(minPtsPerCell, 2, 12);
        double inv = 1.0 / cellMeters;
        var counts = new Dictionary<(int, int), int>(cloud.Count / 8);
        for (int i = 0; i < cloud.Count; i++)
        {
            int gx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) * inv);
            int gy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) * inv);
            var key = (gx, gy);
            counts.TryGetValue(key, out int c);
            counts[key] = c + 1;
        }
        var outCloud = CopyFiltered(cloud, i =>
        {
            int gx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) * inv);
            int gy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) * inv);
            return counts.TryGetValue((gx, gy), out int c) && c >= minPtsPerCell;
        }, "_spray");
        if (outCloud.Count < cloud.Count * 0.35 || outCloud.Count >= cloud.Count)
            return Fail(ScanToolId.DeduplicateGrid, "Sparse thin zbyt agresywny / no-op.");
        return Ok(ScanToolId.DeduplicateGrid,
            $"SparseXY {cellMeters:F2}m≥{minPtsPerCell}: {outCloud.Count}/{cloud.Count}.", outCloud);
    }

    private static Result StatisticalOutlierRemoval(PointCloudBuffer cloud, int k = 8, double stdMul = 1.5)
    {
        if (cloud.Count < 20) return Fail(ScanToolId.StatisticalOutlierRemoval, "Za mało punktów.");
        double cell = EstimateCell(cloud);
        var grid = BuildXyGrid(cloud, cell);
        var meanDist = new double[cloud.Count];
        int valid = 0;
        double sum = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            var nbrs = CollectNeighbors(grid, cloud, cell, i, k + 4);
            if (nbrs.Count == 0) { meanDist[i] = double.PositiveInfinity; continue; }
            nbrs.Sort();
            int take = Math.Min(k, nbrs.Count);
            double m = 0;
            for (int j = 0; j < take; j++) m += Math.Sqrt(nbrs[j]);
            m /= take;
            meanDist[i] = m;
            sum += m;
            valid++;
        }
        double mu = valid > 0 ? sum / valid : 0;
        double var = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            if (!double.IsFinite(meanDist[i])) continue;
            double d = meanDist[i] - mu;
            var += d * d;
        }
        double sigma = valid > 1 ? Math.Sqrt(var / valid) : 0;
        double thr = mu + stdMul * sigma;
        var outCloud = CopyFiltered(cloud, i => double.IsFinite(meanDist[i]) && meanDist[i] <= thr, "_sor");
        int removed = cloud.Count - outCloud.Count;
        return Ok(ScanToolId.StatisticalOutlierRemoval,
            $"SOR: usunięto {removed}/{cloud.Count} (μ={mu:F3}, σ={sigma:F3}, thr={thr:F3}).", outCloud);
    }

    private static Result RadiusOutlierRemoval(PointCloudBuffer cloud, double radius = 0.75, int minNeighbors = 3)
    {
        if (cloud.Count < 10) return Fail(ScanToolId.RadiusOutlierRemoval, "Za mało punktów.");
        double cell = Math.Max(radius, 0.2);
        var grid = BuildXyGrid(cloud, cell);
        double r2 = radius * radius;
        var outCloud = CopyFiltered(cloud, i =>
        {
            int n = 0;
            int cx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) / cell);
            int cy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) / cell);
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                if (!grid.TryGetValue((cx + dx, cy + dy), out var list)) continue;
                foreach (int j in list)
                {
                    if (j == i) continue;
                    double ddx = cloud.X[i] - cloud.X[j];
                    double ddy = cloud.Y[i] - cloud.Y[j];
                    double ddz = cloud.Z[i] - cloud.Z[j];
                    if (ddx * ddx + ddy * ddy + ddz * ddz <= r2) n++;
                    if (n >= minNeighbors) return true;
                }
            }
            return n >= minNeighbors;
        }, "_ror");
        return Ok(ScanToolId.RadiusOutlierRemoval,
            $"Radius OR r={radius:F2}: {outCloud.Count}/{cloud.Count} punktów.", outCloud);
    }

    private static Result Voxel(PointCloudBuffer cloud) =>
        Ok(ScanToolId.VoxelDownsample,
            $"Voxel 0.25 m → {PointCloudIcp.VoxelDownsample(cloud, 0.25, 80_000).Count} pkt.",
            PointCloudIcp.VoxelDownsample(cloud, 0.25, 80_000));

    private static Result RandomSubsample(PointCloudBuffer cloud, int max = 1500)
    {
        if (cloud.Count <= max)
            return Ok(ScanToolId.RandomSubsample, $"Już ≤{max} pkt ({cloud.Count}).", CloneAll(cloud, "_sub"));
        var rng = new Random(7);
        var keep = new bool[cloud.Count];
        var idx = Enumerable.Range(0, cloud.Count).OrderBy(_ => rng.Next()).Take(max).ToArray();
        foreach (int i in idx) keep[i] = true;
        var outCloud = CopyFiltered(cloud, i => keep[i], "_rand");
        return Ok(ScanToolId.RandomSubsample, $"Random subsample: {outCloud.Count}/{cloud.Count}.", outCloud);
    }

    private static Result CropAabbPercentile(PointCloudBuffer cloud)
    {
        if (cloud.Count < 20) return Fail(ScanToolId.CropAabbPercentile, "Za mało punktów.");
        var xs = cloud.X.Take(cloud.Count).OrderBy(v => v).ToArray();
        var ys = cloud.Y.Take(cloud.Count).OrderBy(v => v).ToArray();
        var zs = cloud.Z.Take(cloud.Count).OrderBy(v => v).ToArray();
        float x0 = Percentile(xs, 0.05), x1 = Percentile(xs, 0.95);
        float y0 = Percentile(ys, 0.05), y1 = Percentile(ys, 0.95);
        float z0 = Percentile(zs, 0.05), z1 = Percentile(zs, 0.95);
        var outCloud = CopyFiltered(cloud, i =>
            cloud.X[i] >= x0 && cloud.X[i] <= x1 &&
            cloud.Y[i] >= y0 && cloud.Y[i] <= y1 &&
            cloud.Z[i] >= z0 && cloud.Z[i] <= z1, "_aabb");
        return Ok(ScanToolId.CropAabbPercentile,
            $"Crop AABB 5–95%: {outCloud.Count}/{cloud.Count}.", outCloud);
    }

    private static Result CropHeightSlice(PointCloudBuffer cloud)
    {
        if (cloud.Count < 10) return Fail(ScanToolId.CropHeightSlice, "Za mało punktów.");
        var zs = cloud.Z.Take(cloud.Count).OrderBy(v => v).ToArray();
        float z0 = Percentile(zs, 0.20), z1 = Percentile(zs, 0.80);
        var outCloud = CopyFiltered(cloud, i => cloud.Z[i] >= z0 && cloud.Z[i] <= z1, "_hsl");
        return Ok(ScanToolId.CropHeightSlice,
            $"H slice 20–80%: Z∈[{z0:F2},{z1:F2}] → {outCloud.Count} pkt.", outCloud);
    }

    private static Result CropVerticalCylinder(PointCloudBuffer cloud, double radius = 15)
    {
        if (cloud.Count < 5) return Fail(ScanToolId.CropVerticalCylinder, "Za mało punktów.");
        double cx = 0, cy = 0;
        for (int i = 0; i < cloud.Count; i++) { cx += cloud.X[i]; cy += cloud.Y[i]; }
        cx /= cloud.Count; cy /= cloud.Count;
        double r2 = radius * radius;
        var outCloud = CopyFiltered(cloud, i =>
        {
            double dx = cloud.X[i] - cx, dy = cloud.Y[i] - cy;
            return dx * dx + dy * dy <= r2;
        }, "_cyl");
        return Ok(ScanToolId.CropVerticalCylinder,
            $"Cylinder r={radius:F1} @ ({cx:F1},{cy:F1}) → {outCloud.Count} pkt.", outCloud);
    }

    private static Result TranslateToCentroid(PointCloudBuffer cloud)
    {
        if (cloud.Count == 0) return Fail(ScanToolId.TranslateToCentroid, "Pusta chmura.");
        double cx = 0, cy = 0, cz = 0;
        for (int i = 0; i < cloud.Count; i++) { cx += cloud.X[i]; cy += cloud.Y[i]; cz += cloud.Z[i]; }
        cx /= cloud.Count; cy /= cloud.Count; cz /= cloud.Count;
        var dst = cloud.CloneTransformed((x, y, z) => (x - cx, y - cy, z - cz));
        dst.Name = cloud.Name + "_cent";
        return Ok(ScanToolId.TranslateToCentroid,
            $"Centroid → 0 (Δ={cx:F2},{cy:F2},{cz:F2}).", dst);
    }

    private static Result RotateYaw90(PointCloudBuffer cloud)
    {
        if (cloud.Count == 0) return Fail(ScanToolId.RotateYaw90, "Pusta chmura.");
        double cx = cloud.X.Take(cloud.Count).Average();
        double cy = cloud.Y.Take(cloud.Count).Average();
        var dst = cloud.CloneTransformed((x, y, z) =>
        {
            double lx = x - (cloud.OriginX + cx), ly = y - (cloud.OriginY + cy);
            // +90° yaw: (x,y) → (−y, x)
            return (cloud.OriginX + cx - ly, cloud.OriginY + cy + lx, z);
        });
        dst.Name = cloud.Name + "_yaw90";
        return Ok(ScanToolId.RotateYaw90, $"Yaw +90° wokół centroidu XY ({cloud.Count} pkt).", dst);
    }

    private static Result UniformScale(PointCloudBuffer cloud, double s)
    {
        if (cloud.Count == 0) return Fail(ScanToolId.UniformScale, "Pusta chmura.");
        double cx = cloud.X.Take(cloud.Count).Average();
        double cy = cloud.Y.Take(cloud.Count).Average();
        double cz = cloud.Z.Take(cloud.Count).Average();
        var dst = cloud.CloneTransformed((x, y, z) =>
        {
            double ox = cloud.OriginX + cx, oy = cloud.OriginY + cy, oz = cloud.OriginZ + cz;
            return (ox + (x - ox) * s, oy + (y - oy) * s, oz + (z - oz) * s);
        });
        dst.Name = cloud.Name + "_scl";
        return Ok(ScanToolId.UniformScale, $"Scale ×{s:F1} wokół centroidu.", dst);
    }

    private static Result DeduplicateGrid(PointCloudBuffer cloud, double step)
    {
        double inv = 1.0 / Math.Max(1e-6, step);
        var seen = new HashSet<(int, int, int)>();
        var outCloud = CopyFiltered(cloud, i =>
        {
            int gx = (int)Math.Floor(cloud.X[i] * inv);
            int gy = (int)Math.Floor(cloud.Y[i] * inv);
            int gz = (int)Math.Floor(cloud.Z[i] * inv);
            return seen.Add((gx, gy, gz));
        }, "_dedup");
        return Ok(ScanToolId.DeduplicateGrid,
            $"Dedup {step * 100:F0} cm: {outCloud.Count}/{cloud.Count}.", outCloud);
    }

    private static Result SpikeZMedianFilter(PointCloudBuffer cloud)
    {
        if (cloud.Count < 30) return Fail(ScanToolId.SpikeZMedianFilter, "Za mało punktów.");
        double cell = EstimateCell(cloud) * 2;
        var grid = BuildXyGrid(cloud, cell);
        var outCloud = CopyFiltered(cloud, i =>
        {
            var zs = new List<float>(16);
            int cx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) / cell);
            int cy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) / cell);
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                if (!grid.TryGetValue((cx + dx, cy + dy), out var list)) continue;
                foreach (int j in list) zs.Add(cloud.Z[j]);
            }
            if (zs.Count < 5) return true;
            zs.Sort();
            float med = zs[zs.Count / 2];
            return Math.Abs(cloud.Z[i] - med) < 2.5f;
        }, "_zspike");
        return Ok(ScanToolId.SpikeZMedianFilter,
            $"Z-spike: {outCloud.Count}/{cloud.Count}.", outCloud);
    }

    private static Result EstimateNormalsRgb(PointCloudBuffer cloud)
    {
        if (cloud.Count < 20) return Fail(ScanToolId.EstimateNormalsRgb, "Za mało punktów.");
        double cell = EstimateCell(cloud);
        var grid = BuildXyGrid(cloud, cell);
        var dst = CloneAll(cloud, "_nrgb");
        for (int i = 0; i < dst.Count; i++)
        {
            var pts = new List<(float X, float Y, float Z)>(12) { (cloud.X[i], cloud.Y[i], cloud.Z[i]) };
            int cx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) / cell);
            int cy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) / cell);
            for (int dx = -1; dx <= 1 && pts.Count < 12; dx++)
            for (int dy = -1; dy <= 1 && pts.Count < 12; dy++)
            {
                if (!grid.TryGetValue((cx + dx, cy + dy), out var list)) continue;
                foreach (int j in list)
                {
                    if (j == i) continue;
                    pts.Add((cloud.X[j], cloud.Y[j], cloud.Z[j]));
                    if (pts.Count >= 12) break;
                }
            }
            var (nx, ny, nz) = PcaNormal(pts);
            dst.SetRgb(i,
                (byte)Math.Clamp((int)((nx * 0.5 + 0.5) * 255), 0, 255),
                (byte)Math.Clamp((int)((ny * 0.5 + 0.5) * 255), 0, 255),
                (byte)Math.Clamp((int)((nz * 0.5 + 0.5) * 255), 0, 255));
        }
        return Ok(ScanToolId.EstimateNormalsRgb, $"Normals→RGB: {dst.Count} pkt.", dst);
    }

    private static Result FitGroundPlaneRansac(PointCloudBuffer cloud, bool remove)
    {
        var id = remove ? ScanToolId.RemoveGroundByPlane : ScanToolId.FitGroundPlaneRansac;
        if (cloud.Count < 40) return Fail(id, "Za mało punktów.");
        var rng = new Random(11);
        double bestIn = -1;
        double ba = 0, bb = 0, bc = 1, bd = 0; // ax+by+cz+d=0
        int trials = Math.Min(80, cloud.Count);
        for (int t = 0; t < trials; t++)
        {
            int i0 = rng.Next(cloud.Count), i1 = rng.Next(cloud.Count), i2 = rng.Next(cloud.Count);
            if (i0 == i1 || i0 == i2 || i1 == i2) continue;
            double x1 = cloud.X[i0], y1 = cloud.Y[i0], z1 = cloud.Z[i0];
            double x2 = cloud.X[i1], y2 = cloud.Y[i1], z2 = cloud.Z[i1];
            double x3 = cloud.X[i2], y3 = cloud.Y[i2], z3 = cloud.Z[i2];
            double ax = (y2 - y1) * (z3 - z1) - (z2 - z1) * (y3 - y1);
            double ay = (z2 - z1) * (x3 - x1) - (x2 - x1) * (z3 - z1);
            double az = (x2 - x1) * (y3 - y1) - (y2 - y1) * (x3 - x1);
            double n = Math.Sqrt(ax * ax + ay * ay + az * az);
            if (n < 1e-8) continue;
            ax /= n; ay /= n; az /= n;
            // prefer near-horizontal
            if (Math.Abs(az) < 0.7) continue;
            double d = -(ax * x1 + ay * y1 + az * z1);
            int inn = 0;
            for (int i = 0; i < cloud.Count; i++)
            {
                double dist = Math.Abs(ax * cloud.X[i] + ay * cloud.Y[i] + az * cloud.Z[i] + d);
                if (dist < 0.35) inn++;
            }
            if (inn > bestIn)
            {
                bestIn = inn; ba = ax; bb = ay; bc = az; bd = d;
            }
        }
        if (bestIn < 10) return Fail(id, "RANSAC: brak dobrej płaszczyzny gruntu.");
        if (!remove)
        {
            var marked = CloneAll(cloud, "_gplane");
            marked.EnableClassificationChannel();
            for (int i = 0; i < marked.Count; i++)
            {
                double dist = Math.Abs(ba * marked.X[i] + bb * marked.Y[i] + bc * marked.Z[i] + bd);
                if (dist < 0.35) marked.SetClassification(i, AsprsClassification.Ground);
            }
            return Ok(id, $"Ground RANSAC: inliers={bestIn}/{cloud.Count} (n·Z={bc:F2}).", marked,
                report: $"plane a={ba.ToString(Inv)} b={bb.ToString(Inv)} c={bc.ToString(Inv)} d={bd.ToString(Inv)}");
        }

        var cut = CopyFiltered(cloud, i =>
        {
            double dist = Math.Abs(ba * cloud.X[i] + bb * cloud.Y[i] + bc * cloud.Z[i] + bd);
            return dist >= 0.35;
        }, "_noground");
        return Ok(id, $"Cut ground: zostało {cut.Count}/{cloud.Count}.", cut);
    }

    private static Result FitVerticalFacadePlane(PointCloudBuffer cloud)
    {
        if (cloud.Count < 40) return Fail(ScanToolId.FitVerticalFacadePlane, "Za mało punktów.");
        var rng = new Random(13);
        double bestIn = -1;
        double ba = 1, bb = 0, bc = 0, bd = 0;
        for (int t = 0; t < 60; t++)
        {
            int i0 = rng.Next(cloud.Count), i1 = rng.Next(cloud.Count), i2 = rng.Next(cloud.Count);
            if (i0 == i1 || i0 == i2 || i1 == i2) continue;
            double ax = (cloud.Y[i1] - cloud.Y[i0]) * (cloud.Z[i2] - cloud.Z[i0]) -
                        (cloud.Z[i1] - cloud.Z[i0]) * (cloud.Y[i2] - cloud.Y[i0]);
            double ay = (cloud.Z[i1] - cloud.Z[i0]) * (cloud.X[i2] - cloud.X[i0]) -
                        (cloud.X[i1] - cloud.X[i0]) * (cloud.Z[i2] - cloud.Z[i0]);
            double az = (cloud.X[i1] - cloud.X[i0]) * (cloud.Y[i2] - cloud.Y[i0]) -
                        (cloud.Y[i1] - cloud.Y[i0]) * (cloud.X[i2] - cloud.X[i0]);
            double n = Math.Sqrt(ax * ax + ay * ay + az * az);
            if (n < 1e-8) continue;
            ax /= n; ay /= n; az /= n;
            if (Math.Abs(az) > 0.35) continue; // want vertical
            double d = -(ax * cloud.X[i0] + ay * cloud.Y[i0] + az * cloud.Z[i0]);
            int inn = 0;
            for (int i = 0; i < cloud.Count; i++)
            {
                double dist = Math.Abs(ax * cloud.X[i] + ay * cloud.Y[i] + az * cloud.Z[i] + d);
                if (dist < 0.25) inn++;
            }
            if (inn > bestIn) { bestIn = inn; ba = ax; bb = ay; bc = az; bd = d; }
        }
        if (bestIn < 8) return Fail(ScanToolId.FitVerticalFacadePlane, "Brak fasady pionowej.");
        var marked = CloneAll(cloud, "_facade");
        marked.EnableClassificationChannel();
        for (int i = 0; i < marked.Count; i++)
        {
            double dist = Math.Abs(ba * marked.X[i] + bb * marked.Y[i] + bc * marked.Z[i] + bd);
            if (dist < 0.25) marked.SetClassification(i, AsprsClassification.Building);
        }
        return Ok(ScanToolId.FitVerticalFacadePlane,
            $"Facade RANSAC: inliers={bestIn}/{cloud.Count}.", marked);
    }

    private static Result KeepGroundClass(PointCloudBuffer cloud)
    {
        if (!cloud.HasClassification)
            return Fail(ScanToolId.KeepGroundClass, "Brak kanału klasyfikacji — uruchom Auto klasa.");
        var outCloud = CopyFiltered(cloud, i => cloud.Classification[i] == AsprsClassification.Ground, "_gnd");
        return Ok(ScanToolId.KeepGroundClass, $"Keep Ground: {outCloud.Count}/{cloud.Count}.", outCloud);
    }

    private static Result ColorByHeightBands(PointCloudBuffer cloud)
    {
        if (cloud.Count == 0) return Fail(ScanToolId.ColorByHeightBands, "Pusta chmura.");
        float zMin = cloud.Z.Take(cloud.Count).Min();
        float zMax = cloud.Z.Take(cloud.Count).Max();
        float span = Math.Max(1e-3f, zMax - zMin);
        var dst = CloneAll(cloud, "_hbands");
        int[] hist = new int[5];
        for (int i = 0; i < dst.Count; i++)
        {
            int band = Math.Clamp((int)((cloud.Z[i] - zMin) / span * 5), 0, 4);
            hist[band]++;
            (byte r, byte g, byte b) = band switch
            {
                0 => ((byte)40, (byte)80, (byte)180),
                1 => ((byte)40, (byte)180, (byte)120),
                2 => ((byte)200, (byte)200, (byte)40),
                3 => ((byte)220, (byte)120, (byte)40),
                _ => ((byte)200, (byte)40, (byte)40)
            };
            dst.SetRgb(i, r, g, b);
        }
        var sb = new StringBuilder();
        sb.AppendLine("Height bands (5):");
        for (int b = 0; b < 5; b++)
            sb.AppendLine($"  band{b}: {hist[b]}");
        return Ok(ScanToolId.ColorByHeightBands,
            $"H bands: Z∈[{zMin:F2},{zMax:F2}] m.", dst, report: sb.ToString());
    }

    private static Result LocalDensityReport(PointCloudBuffer cloud)
    {
        cloud.EnsureDensity(1.0f);
        if (!cloud.HasDensity || cloud.Density is null)
            return Fail(ScanToolId.LocalDensityReport, "Brak gęstości.");
        double sum = 0, min = double.MaxValue, max = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            double d = cloud.Density[i];
            sum += d; min = Math.Min(min, d); max = Math.Max(max, d);
        }
        double mean = cloud.Count > 0 ? sum / cloud.Count : 0;
        string report =
            $"Density cell=1 m\ncount={cloud.Count}\nmean={mean.ToString("F2", Inv)}\n" +
            $"min={min.ToString("F2", Inv)}\nmax={max.ToString("F2", Inv)}";
        return Ok(ScanToolId.LocalDensityReport,
            $"Density: μ={mean:F1} [{min:F0}–{max:F0}].", report: report);
    }

    private static Result IntensityStretch(PointCloudBuffer cloud)
    {
        if (!cloud.HasIntensity || cloud.Count == 0)
            return Fail(ScanToolId.IntensityStretch, "Brak intensywności.");
        float lo = cloud.Intensity.Take(cloud.Count).Min();
        float hi = cloud.Intensity.Take(cloud.Count).Max();
        float span = Math.Max(1e-3f, hi - lo);
        var dst = CloneAll(cloud, "_istr");
        for (int i = 0; i < dst.Count; i++)
        {
            float v = (cloud.Intensity[i] - lo) / span * 255f;
            // rewrite via clone channels — Intensity is private set via Add; mutate RGB as proxy stretch viz
            byte c = (byte)Math.Clamp((int)v, 0, 255);
            dst.SetRgb(i, c, c, c);
        }
        return Ok(ScanToolId.IntensityStretch,
            $"Intensity stretch [{lo:F1}–{hi:F1}] → RGB.", dst);
    }

    private static Result ColorByHeightRamp(PointCloudBuffer cloud)
    {
        if (cloud.Count == 0) return Fail(ScanToolId.ColorByHeightRamp, "Pusta chmura.");
        float zMin = cloud.Z.Take(cloud.Count).Min();
        float zMax = cloud.Z.Take(cloud.Count).Max();
        float span = Math.Max(1e-3f, zMax - zMin);
        var dst = CloneAll(cloud, "_hramp");
        for (int i = 0; i < dst.Count; i++)
        {
            float t = (cloud.Z[i] - zMin) / span;
            dst.SetRgb(i,
                (byte)Math.Clamp((int)(t * 255), 0, 255),
                (byte)Math.Clamp((int)((1 - Math.Abs(t - 0.5) * 2) * 200), 0, 255),
                (byte)Math.Clamp((int)((1 - t) * 255), 0, 255));
        }
        return Ok(ScanToolId.ColorByHeightRamp, $"Height ramp Z∈[{zMin:F2},{zMax:F2}].", dst);
    }

    private static Result ColorByIntensity(PointCloudBuffer cloud)
    {
        if (!cloud.HasIntensity) return Fail(ScanToolId.ColorByIntensity, "Brak intensywności.");
        float lo = cloud.Intensity.Take(cloud.Count).Min();
        float hi = cloud.Intensity.Take(cloud.Count).Max();
        float span = Math.Max(1e-3f, hi - lo);
        var dst = CloneAll(cloud, "_irgb");
        for (int i = 0; i < dst.Count; i++)
        {
            byte c = (byte)Math.Clamp((int)((cloud.Intensity[i] - lo) / span * 255), 0, 255);
            dst.SetRgb(i, c, c, c);
        }
        return Ok(ScanToolId.ColorByIntensity, "Intensity → grayscale RGB.", dst);
    }

    private static Result ExtentCovarianceReport(PointCloudBuffer cloud)
    {
        if (cloud.Count < 3) return Fail(ScanToolId.ExtentCovarianceReport, "Za mało punktów.");
        double cx = 0, cy = 0, cz = 0;
        for (int i = 0; i < cloud.Count; i++) { cx += cloud.X[i]; cy += cloud.Y[i]; cz += cloud.Z[i]; }
        cx /= cloud.Count; cy /= cloud.Count; cz /= cloud.Count;
        double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            double dx = cloud.X[i] - cx, dy = cloud.Y[i] - cy, dz = cloud.Z[i] - cz;
            xx += dx * dx; yy += dy * dy; zz += dz * dz;
            xy += dx * dy; xz += dx * dz; yz += dy * dz;
        }
        double inv = 1.0 / cloud.Count;
        xx *= inv; yy *= inv; zz *= inv; xy *= inv; xz *= inv; yz *= inv;
        var b = cloud.Bounds;
        var sb = new StringBuilder();
        sb.AppendLine("EXTENT / PCA (lite)");
        sb.AppendLine($"count={cloud.Count}");
        sb.AppendLine($"AABB world: [{b.MinX.ToString("F3", Inv)}..{b.MaxX.ToString("F3", Inv)}] " +
                      $"[{b.MinY.ToString("F3", Inv)}..{b.MaxY.ToString("F3", Inv)}] " +
                      $"[{b.MinZ.ToString("F3", Inv)}..{b.MaxZ.ToString("F3", Inv)}]");
        sb.AppendLine($"centroid local: {cx.ToString("F3", Inv)}, {cy.ToString("F3", Inv)}, {cz.ToString("F3", Inv)}");
        sb.AppendLine($"cov diag: {xx.ToString("F3", Inv)}, {yy.ToString("F3", Inv)}, {zz.ToString("F3", Inv)}");
        sb.AppendLine($"cov off: xy={xy.ToString("F3", Inv)} xz={xz.ToString("F3", Inv)} yz={yz.ToString("F3", Inv)}");
        // largest horizontal eigenvalue approx
        double trace = xx + yy;
        double det = xx * yy - xy * xy;
        double disc = Math.Max(0, trace * trace / 4 - det);
        double l1 = trace / 2 + Math.Sqrt(disc);
        double l2 = trace / 2 - Math.Sqrt(disc);
        sb.AppendLine($"λ_xy: {l1.ToString("F3", Inv)}, {l2.ToString("F3", Inv)}");
        return Ok(ScanToolId.ExtentCovarianceReport,
            $"Extent/PCA: AABB {b.MaxX - b.MinX:F1}×{b.MaxY - b.MinY:F1}×{b.MaxZ - b.MinZ:F1} m.",
            report: sb.ToString());
    }

    private static Result SectionSlabExtract(PointCloudBuffer cloud)
    {
        if (cloud.Count < 10) return Fail(ScanToolId.SectionSlabExtract, "Za mało punktów.");
        double cy = cloud.Y.Take(cloud.Count).Average();
        const double half = 0.4;
        var outCloud = CopyFiltered(cloud, i => Math.Abs(cloud.Y[i] - cy) <= half, "_slab");
        return Ok(ScanToolId.SectionSlabExtract,
            $"Section slab Y={cy:F2}±{half:F2} → {outCloud.Count} pkt.", outCloud);
    }

    private static Result PoseGraphGlobalLite(PointCloudBuffer cloud, IReadOnlyList<TrajectoryPose>? traj)
    {
        traj ??= BuildDemoTrajectory(16);
        if (traj.Count < 3)
            return Fail(ScanToolId.PoseGraphGlobalLite, "Potrzeba ≥3 poz trajektorii.");

        // Laplacian smoothing on XYZ + unwrap yaw (pose-graph-style lite, no full graph solver)
        var arr = traj.ToList();
        var sx = new double[arr.Count];
        var sy = new double[arr.Count];
        var sz = new double[arr.Count];
        var syaw = new double[arr.Count];
        for (int iter = 0; iter < 8; iter++)
        {
            for (int i = 0; i < arr.Count; i++)
            {
                if (i == 0 || i == arr.Count - 1)
                {
                    sx[i] = arr[i].X; sy[i] = arr[i].Y; sz[i] = arr[i].Z; syaw[i] = arr[i].Yaw;
                    continue;
                }
                sx[i] = 0.25 * arr[i - 1].X + 0.5 * arr[i].X + 0.25 * arr[i + 1].X;
                sy[i] = 0.25 * arr[i - 1].Y + 0.5 * arr[i].Y + 0.25 * arr[i + 1].Y;
                sz[i] = 0.25 * arr[i - 1].Z + 0.5 * arr[i].Z + 0.25 * arr[i + 1].Z;
                double y0 = arr[i - 1].Yaw, y1 = arr[i].Yaw, y2 = arr[i + 1].Yaw;
                syaw[i] = 0.25 * y0 + 0.5 * y1 + 0.25 * y2;
            }
            for (int i = 0; i < arr.Count; i++)
            {
                arr[i] = new TrajectoryPose
                {
                    Time = traj[i].Time,
                    X = sx[i], Y = sy[i], Z = sz[i],
                    Yaw = syaw[i], Pitch = traj[i].Pitch, Roll = traj[i].Roll,
                    Label = traj[i].Label
                };
            }
        }

        double path = 0;
        for (int i = 1; i < arr.Count; i++)
        {
            double dx = arr[i].X - arr[i - 1].X;
            double dy = arr[i].Y - arr[i - 1].Y;
            double dz = arr[i].Z - arr[i - 1].Z;
            path += Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        return Ok(ScanToolId.PoseGraphGlobalLite,
            $"Pose-graph lite: {arr.Count} poz, L≈{path:F1} m (8× Laplace).",
            cloud, arr,
            report: $"poses={arr.Count}\npath_m={path.ToString("F3", Inv)}\niterations=8");
    }

    private static Result ImuPriorLioRefineLite(PointCloudBuffer cloud, IReadOnlyList<TrajectoryPose>? traj)
    {
        traj ??= BuildDemoTrajectory(20);
        if (traj.Count < 4)
            return Fail(ScanToolId.ImuPriorLioRefineLite, "Potrzeba ≥4 poz (IMU prior).");

        // Synthetic IMU prior: damp high-frequency yaw jitter + gravity-align pitch/roll toward 0
        var refined = new List<TrajectoryPose>(traj.Count);
        for (int i = 0; i < traj.Count; i++)
        {
            double yaw = traj[i].Yaw;
            if (i > 0 && i < traj.Count - 1)
            {
                // blend with neighbors (gyro integration prior)
                yaw = 0.2 * traj[i - 1].Yaw + 0.6 * traj[i].Yaw + 0.2 * traj[i + 1].Yaw;
            }
            double pitch = traj[i].Pitch * 0.35; // IMU gravity pull
            double roll = traj[i].Roll * 0.35;
            refined.Add(new TrajectoryPose
            {
                Time = traj[i].Time,
                X = traj[i].X,
                Y = traj[i].Y,
                Z = traj[i].Z,
                Yaw = yaw,
                Pitch = pitch,
                Roll = roll,
                Label = string.IsNullOrEmpty(traj[i].Label) ? $"imu{i}" : traj[i].Label + "*"
            });
        }

        // Optional small cloud warp along refined yaw delta at mid pose
        var mid = refined[refined.Count / 2];
        var src = traj[traj.Count / 2];
        double dYaw = mid.Yaw - src.Yaw;
        PointCloudBuffer? warped = null;
        if (Math.Abs(dYaw) > 1e-6 && cloud.Count > 0)
        {
            double cx = cloud.X.Take(cloud.Count).Average();
            double cy = cloud.Y.Take(cloud.Count).Average();
            double c = Math.Cos(dYaw), s = Math.Sin(dYaw);
            warped = cloud.CloneTransformed((x, y, z) =>
            {
                double lx = x - (cloud.OriginX + cx), ly = y - (cloud.OriginY + cy);
                return (cloud.OriginX + cx + c * lx - s * ly,
                    cloud.OriginY + cy + s * lx + c * ly, z);
            });
            warped.Name = cloud.Name + "_imu";
        }

        return Ok(ScanToolId.ImuPriorLioRefineLite,
            $"IMU LIO lite: {refined.Count} poz, Δyaw_mid={dYaw * 180 / Math.PI:F2}°.",
            warped ?? cloud, refined,
            report: $"imu_prior=gravity+gyro_blend\nposes={refined.Count}\ndyaw_deg={(dYaw * 180 / Math.PI).ToString("F3", Inv)}");
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static float Percentile(float[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        double idx = p * (sorted.Length - 1);
        int i = (int)Math.Floor(idx);
        int j = Math.Min(sorted.Length - 1, i + 1);
        double t = idx - i;
        return (float)(sorted[i] * (1 - t) + sorted[j] * t);
    }

    private static double EstimateCell(PointCloudBuffer cloud)
    {
        var b = cloud.Bounds;
        double diag = Math.Sqrt(
            Math.Pow(b.MaxX - b.MinX, 2) + Math.Pow(b.MaxY - b.MinY, 2) + Math.Pow(b.MaxZ - b.MinZ, 2));
        return Math.Clamp(diag / Math.Sqrt(Math.Max(1, cloud.Count)), 0.25, 5.0);
    }

    private static Dictionary<(int, int), List<int>> BuildXyGrid(PointCloudBuffer cloud, double cell)
    {
        double inv = 1.0 / Math.Max(1e-6, cell);
        var grid = new Dictionary<(int, int), List<int>>(cloud.Count / 4 + 8);
        for (int i = 0; i < cloud.Count; i++)
        {
            int cx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) * inv);
            int cy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) * inv);
            var key = (cx, cy);
            if (!grid.TryGetValue(key, out var list))
            {
                list = new List<int>(8);
                grid[key] = list;
            }
            list.Add(i);
        }
        return grid;
    }

    private static List<double> CollectNeighbors(
        Dictionary<(int, int), List<int>> grid,
        PointCloudBuffer cloud, double cell, int i, int want)
    {
        var dists = new List<double>(want);
        int cx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) / cell);
        int cy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) / cell);
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        {
            if (!grid.TryGetValue((cx + dx, cy + dy), out var list)) continue;
            foreach (int j in list)
            {
                if (j == i) continue;
                double ddx = cloud.X[i] - cloud.X[j];
                double ddy = cloud.Y[i] - cloud.Y[j];
                double ddz = cloud.Z[i] - cloud.Z[j];
                dists.Add(ddx * ddx + ddy * ddy + ddz * ddz);
            }
        }
        return dists;
    }

    private static (double Nx, double Ny, double Nz) PcaNormal(List<(float X, float Y, float Z)> pts)
    {
        if (pts.Count < 3) return (0, 0, 1);
        double cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y), cz = pts.Average(p => p.Z);
        double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
        foreach (var p in pts)
        {
            double dx = p.X - cx, dy = p.Y - cy, dz = p.Z - cz;
            xx += dx * dx; yy += dy * dy; zz += dz * dz;
            xy += dx * dy; xz += dx * dz; yz += dy * dz;
        }
        // normal ≈ eigenvector of smallest eigenvalue — use cross of two strong axes approx via covariance minors
        double nx = yy * zz - yz * yz;
        double ny = xz * yz - xy * zz;
        double nz = xy * yz - xz * yy;
        // fallback: use two vectors from mean
        if (nx * nx + ny * ny + nz * nz < 1e-12)
        {
            var a = pts[1];
            var b = pts[Math.Min(2, pts.Count - 1)];
            double ax = a.X - pts[0].X, ay = a.Y - pts[0].Y, az = a.Z - pts[0].Z;
            double bx = b.X - pts[0].X, by = b.Y - pts[0].Y, bz = b.Z - pts[0].Z;
            nx = ay * bz - az * by;
            ny = az * bx - ax * bz;
            nz = ax * by - ay * bx;
        }
        double n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (n < 1e-12) return (0, 0, 1);
        if (nz < 0) { nx = -nx; ny = -ny; nz = -nz; }
        return (nx / n, ny / n, nz / n);
    }

    public static List<TrajectoryPose> BuildDemoTrajectory(int n)
    {
        var list = new List<TrajectoryPose>(n);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)Math.Max(1, n - 1);
            list.Add(new TrajectoryPose
            {
                Time = t * 60,
                X = t * 100 + Math.Sin(t * 8) * 0.4,
                Y = Math.Sin(t * Math.PI * 2) * 5 + (i % 3 == 0 ? 0.3 : 0),
                Z = 1.5 + Math.Cos(t * 3) * 0.05,
                Yaw = t * Math.PI * 0.5 + (i % 5 == 0 ? 0.08 : 0),
                Pitch = (i % 7 == 0 ? 0.05 : 0.01),
                Roll = (i % 4 == 0 ? 0.04 : 0),
                Label = $"p{i}"
            });
        }
        return list;
    }

    private static Result RunDenoiseTool(PointCloudBuffer cloud, bool window, bool high, bool low, bool obj)
    {
        var opt = new PointCloudDenoiseOptions
        {
            EnableWindowReflection = window,
            EnableClipTooHigh = high,
            EnableClipBelowGround = low,
            EnableObjectNmptBuffer = obj,
            ObjectNmptBufferMeters = 0.5,
            ObjectNmptCellMeters = 1.0,
            RemovePoints = true
        };
        var r = PointCloudDenoise.Run(cloud, opt);
        ScanToolId id = window ? ScanToolId.WindowReflectionDenoise
            : high ? ScanToolId.ClipTooHigh
            : low ? ScanToolId.ClipBelowGround
            : ScanToolId.ObjectNmptBufferDenoise;
        return Ok(id, r.Summary, r.Cloud);
    }
}
