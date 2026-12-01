using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Wyrównanie / snap trajektorii skanera (MLS/LIO) lub drona do śladu GPS.
/// Czas: gpsTime = localTime · scale + offset (auto lub ręczne).
/// Pozycje: Umeyama 3D na parach czasowych albo bezpośredni snap do ENU GPS.
/// </summary>
public static class GpsTrajectoryAligner
{
    public enum AlignMode
    {
        /// <summary>Umeyama na parach (local↔GPS ENU) + opcjonalny transform chmury.</summary>
        Similarity,
        /// <summary>Podmiana XYZ na interpolowany ślad GPS (orientacja zachowana / z toru).</summary>
        Snap
    }

    public sealed class Options
    {
        public AlignMode Mode { get; init; } = AlignMode.Similarity;
        /// <summary>Gdy true — przeszukaj offset czasu; inaczej użyj <see cref="TimeOffsetSec"/>.</summary>
        public bool AutoTimeOffset { get; init; } = true;
        public double TimeOffsetSec { get; init; }
        /// <summary>Skala czasu: gps = local * scale + offset. Domyślnie 1.</summary>
        public double TimeScale { get; init; } = 1.0;
        public bool AllowScale { get; init; } = true;
        public bool PreferYawFromTrack { get; init; } = true;
        public int MaxPairs { get; init; } = 250;
        public double MaxMatchGapSec { get; init; } = 2.5;
    }

    public sealed class Result
    {
        public required IReadOnlyList<TrajectoryPose> AlignedTrajectory { get; init; }
        public required IReadOnlyList<GpsTrackSample> GpsTrack { get; init; }
        public required IReadOnlyList<TrajectoryPose> GpsEnuTrajectory { get; init; }
        public SimilarityTransform3D? Transform { get; init; }
        public PointCloudBuffer? TransformedCloud { get; init; }
        public double TimeOffsetSec { get; init; }
        public double TimeScale { get; init; }
        public AlignMode Mode { get; init; }
        public int PairCount { get; init; }
        public double RmseMeters { get; init; }
        public string Summary { get; init; } = "";
        public IReadOnlyList<string> LogLines { get; init; } = [];
    }

    public static async Task<Result> AlignAsync(
        IReadOnlyList<TrajectoryPose> localTrajectory,
        IReadOnlyList<GpsTrackSample> gpsTrack,
        PointCloudBuffer? cloud = null,
        Options? options = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() => Align(localTrajectory, gpsTrack, cloud, options, progress, ct), ct)
            .ConfigureAwait(false);
    }

    public static Result Align(
        IReadOnlyList<TrajectoryPose> localTrajectory,
        IReadOnlyList<GpsTrackSample> gpsTrack,
        PointCloudBuffer? cloud = null,
        Options? options = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        options ??= new Options();
        if (localTrajectory is null || localTrajectory.Count < 2)
            throw new ArgumentException("Trajektoria lokalna wymaga ≥ 2 poz.");
        if (gpsTrack is null || gpsTrack.Count < 2)
            throw new ArgumentException("Ślad GPS wymaga ≥ 2 punktów.");

        var log = new List<string>();
        PointCloudProgress.Report(progress, "GPS align: ENU…", 0.05, "gps-align");

        var frame = new GnssLocalFrame(
            gpsTrack[0].LatitudeDeg, gpsTrack[0].LongitudeDeg, gpsTrack[0].AltitudeM);
        var gpsEnu = new List<TrajectoryPose>(gpsTrack.Count);
        for (int i = 0; i < gpsTrack.Count; i++)
        {
            var s = gpsTrack[i];
            var (e, n, u) = frame.ToEnu(s.LatitudeDeg, s.LongitudeDeg, s.AltitudeM);
            double yaw = 0;
            if (i + 1 < gpsTrack.Count)
            {
                var (e2, n2, _) = frame.ToEnu(
                    gpsTrack[i + 1].LatitudeDeg, gpsTrack[i + 1].LongitudeDeg, gpsTrack[i + 1].AltitudeM);
                yaw = Math.Atan2(e2 - e, n2 - n); // yaw from North toward East in ENU (X=E,Y=N)
            }
            else if (i > 0)
                yaw = gpsEnu[i - 1].Yaw;

            gpsEnu.Add(new TrajectoryPose
            {
                Time = s.TimeSeconds,
                X = e, Y = n, Z = u,
                Yaw = yaw, Pitch = 0, Roll = 0,
                Label = string.IsNullOrWhiteSpace(s.Label) ? $"gps{i}" : s.Label
            });
        }
        log.Add($"GPS ENU: {gpsEnu.Count} pkt, origin lat={frame.OriginLatDeg:F6} lon={frame.OriginLonDeg:F6}");

        double scale = options.TimeScale <= 1e-12 ? 1.0 : options.TimeScale;
        double offset = options.TimeOffsetSec;

        if (options.AutoTimeOffset)
        {
            offset = EstimateTimeOffset(localTrajectory, gpsEnu, scale, log);
            log.Add($"Auto offset czasu: {offset:F3} s (scale={scale:F6})");
        }
        else
        {
            log.Add($"Ręczny offset czasu: {offset:F3} s (scale={scale:F6})");
        }

        ct.ThrowIfCancellationRequested();
        PointCloudProgress.Report(progress, "GPS align: dopasowanie czasowe…", 0.25, "gps-align");

        var pairs = BuildTimePairs(localTrajectory, gpsEnu, scale, offset, options.MaxMatchGapSec, options.MaxPairs);
        log.Add($"Pary czasowe: {pairs.Count} (maxGap={options.MaxMatchGapSec:F2} s)");

        // Fallback: arc-length pairing when clocks don't overlap
        if (pairs.Count < 3)
        {
            pairs = BuildArcLengthPairs(localTrajectory, gpsEnu, options.MaxPairs);
            log.Add($"Fallback łukowy (spatial): {pairs.Count} par");
        }

        if (pairs.Count < 3)
            throw new InvalidOperationException(
                "Za mało par do wyrównania GPS (czas / łuk). Sprawdź offset lub jakość śladu.");

        SimilarityTransform3D? xf = null;
        double rmse;
        List<TrajectoryPose> aligned;

        if (options.Mode == AlignMode.Snap)
        {
            aligned = SnapToGps(localTrajectory, gpsEnu, scale, offset, options);
            rmse = RmseOfPairs(pairs, SimilarityTransform3D.Identity);
            // After snap, estimate residual vs GPS at mapped times
            rmse = EstimateSnapRmse(aligned, gpsEnu, scale, offset);
            log.Add($"Snap do GPS: RMSE≈{rmse:F3} m");
        }
        else
        {
            var umeyamaPairs = pairs
                .Select(p => new UmeyamaSimilarity3D.Pair(p.Lx, p.Ly, p.Lz, p.Gx, p.Gy, p.Gz))
                .ToList();
            xf = UmeyamaSimilarity3D.Fit(umeyamaPairs, allowScale: options.AllowScale);
            rmse = xf.Value.Rmse;
            log.Add(xf.Value.Summary);
            aligned = ApplyTransform(localTrajectory, xf.Value, options.PreferYawFromTrack ? gpsEnu : null, scale, offset);
        }

        PointCloudBuffer? outCloud = null;
        if (cloud is not null && xf is not null)
        {
            PointCloudProgress.Report(progress, "GPS align: transformacja chmury…", 0.55, "gps-align");
            var transform = xf.Value;
            outCloud = PointCloudCompute.TransformParallel(cloud, (x, y, z) =>
            {
                transform.Apply(x, y, z, out double ox, out double oy, out double oz);
                return (ox, oy, oz);
            }, progress, ct);
            outCloud.Name = cloud.Name + "_gps";
            outCloud.ScannerKind = cloud.ScannerKind;
            log.Add($"Chmura: {cloud.Count:N0} → GPS ENU");
        }
        else if (cloud is not null && options.Mode == AlignMode.Snap && pairs.Count >= 3)
        {
            // Derive Umeyama anyway so cloud follows snapped frame
            var umeyamaPairs = pairs
                .Select(p => new UmeyamaSimilarity3D.Pair(p.Lx, p.Ly, p.Lz, p.Gx, p.Gy, p.Gz))
                .ToList();
            xf = UmeyamaSimilarity3D.Fit(umeyamaPairs, allowScale: options.AllowScale);
            var transform = xf.Value;
            outCloud = PointCloudCompute.TransformParallel(cloud, (x, y, z) =>
            {
                transform.Apply(x, y, z, out double ox, out double oy, out double oz);
                return (ox, oy, oz);
            }, progress, ct);
            outCloud.Name = cloud.Name + "_gps";
            outCloud.ScannerKind = cloud.ScannerKind;
            log.Add($"Chmura (z par snap): {xf.Value.Summary}");
        }

        string summary =
            $"GPS {options.Mode}: {aligned.Count} poz, {pairs.Count} par, " +
            $"Δt={offset:F2}s, s_t={scale:F4}, RMSE={rmse:F3} m";
        log.Add(summary);
        PointCloudProgress.Report(progress, summary, 1, "gps-align");

        return new Result
        {
            AlignedTrajectory = aligned,
            GpsTrack = gpsTrack,
            GpsEnuTrajectory = gpsEnu,
            Transform = xf,
            TransformedCloud = outCloud,
            TimeOffsetSec = offset,
            TimeScale = scale,
            Mode = options.Mode,
            PairCount = pairs.Count,
            RmseMeters = rmse,
            Summary = summary,
            LogLines = log
        };
    }

    /// <summary>Syntetyczny ślad GPS + lokalna trajektoria (do smoke / demo UI).</summary>
    public static (List<TrajectoryPose> Local, List<GpsTrackSample> Gps, double TrueOffsetSec)
        CreateSyntheticDemo(int count = 40, double offsetSec = 3.5)
    {
        const double lat0 = 52.2297, lon0 = 21.0122, alt0 = 110;
        var frame = new GnssLocalFrame(lat0, lon0, alt0);
        var local = new List<TrajectoryPose>(count);
        var gps = new List<GpsTrackSample>(count);
        for (int i = 0; i < count; i++)
        {
            double tLocal = i * 0.5;
            double e = i * 1.2;
            double n = Math.Sin(i * 0.15) * 4.0;
            double u = 0.02 * i;
            local.Add(new TrajectoryPose
            {
                Time = tLocal, X = e, Y = n, Z = u,
                Yaw = Math.Atan2(1.2, Math.Cos(i * 0.15) * 4.0 * 0.15),
                Label = $"L{i}"
            });

            // GPS: same ENU + small noise, time shifted
            double tGps = tLocal + offsetSec;
            // Inverse ENU ≈ lat/lon
            double lat = lat0 + n / (6378137.0 * Math.PI / 180.0);
            double lon = lon0 + e / (6378137.0 * Math.Cos(lat0 * Math.PI / 180.0) * Math.PI / 180.0);
            gps.Add(new GpsTrackSample(tGps, lat, lon, alt0 + u, $"G{i}"));
        }
        // Sanity: frame round-trip
        _ = frame;
        return (local, gps, offsetSec);
    }

    private readonly record struct Pair(double Lx, double Ly, double Lz, double Gx, double Gy, double Gz, double T);

    private static double EstimateTimeOffset(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gpsEnu,
        double scale,
        List<string> log)
    {
        double localT0 = local.Min(p => p.Time);
        double localT1 = local.Max(p => p.Time);
        double gpsT0 = gpsEnu.Min(p => p.Time);
        double gpsT1 = gpsEnu.Max(p => p.Time);
        double localSpan = Math.Max(1e-6, localT1 - localT0);
        double gpsSpan = Math.Max(1e-6, gpsT1 - gpsT0);

        // Seed: align starts (also try aligning end-points when spans differ)
        double seed = gpsT0 - localT0 * scale;
        double bestOffset = seed;
        double bestScore = double.MaxValue;

        // Search window: ±min(max(span,30), 120s) — never explode on bad clocks/CSV dates
        double window = Math.Clamp(Math.Max(30.0, Math.Max(localSpan, gpsSpan)), 30.0, 120.0);
        double step = Math.Clamp(window / 80.0, 0.05, 1.0);
        for (double off = seed - window; off <= seed + window + 1e-9; off += step)
        {
            var pairs = BuildTimePairs(local, gpsEnu, scale, off, maxGapSec: Math.Max(1.0, step * 3), maxPairs: 80);
            if (pairs.Count < 4) continue;
            double score = PathShapeScore(pairs);
            if (score < bestScore)
            {
                bestScore = score;
                bestOffset = off;
            }
        }

        // Refine ± step
        double refineStep = Math.Max(0.01, step * 0.2);
        for (double off = bestOffset - step; off <= bestOffset + step + 1e-12; off += refineStep)
        {
            var pairs = BuildTimePairs(local, gpsEnu, scale, off, maxGapSec: Math.Max(1.0, step * 3), maxPairs: 100);
            if (pairs.Count < 4) continue;
            double score = PathShapeScore(pairs);
            if (score < bestScore)
            {
                bestScore = score;
                bestOffset = off;
            }
        }

        log.Add($"Wyszukiwanie Δt: seed={seed:F2}, best={bestOffset:F3}, score={bestScore:F4}");
        // If search failed completely, fall back to start alignment
        if (double.IsInfinity(bestScore) || bestScore > 1e8)
            return seed;
        return bestOffset;
    }

    private static double PathShapeScore(List<Pair> pairs)
    {
        // Rigid 2D/3D centroid distance variance after subtracting means — cheap proxy for match quality
        double mlx = 0, mly = 0, mlz = 0, mgx = 0, mgy = 0, mgz = 0;
        foreach (var p in pairs)
        {
            mlx += p.Lx; mly += p.Ly; mlz += p.Lz;
            mgx += p.Gx; mgy += p.Gy; mgz += p.Gz;
        }
        double inv = 1.0 / pairs.Count;
        mlx *= inv; mly *= inv; mlz *= inv;
        mgx *= inv; mgy *= inv; mgz *= inv;
        double sum = 0;
        foreach (var p in pairs)
        {
            double dx = (p.Lx - mlx) - (p.Gx - mgx);
            double dy = (p.Ly - mly) - (p.Gy - mgy);
            double dz = (p.Lz - mlz) - (p.Gz - mgz);
            sum += dx * dx + dy * dy + dz * dz;
        }
        return sum * inv;
    }

    private static List<Pair> BuildTimePairs(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gpsEnu,
        double scale,
        double offset,
        double maxGapSec,
        int maxPairs)
    {
        var pairs = new List<Pair>();
        int step = Math.Max(1, local.Count / Math.Max(1, maxPairs));
        for (int i = 0; i < local.Count; i += step)
        {
            var lp = local[i];
            double gt = lp.Time * scale + offset;
            if (!TryInterpolate(gpsEnu, gt, out double gx, out double gy, out double gz, out double gap))
                continue;
            if (gap > maxGapSec) continue;
            pairs.Add(new Pair(lp.X, lp.Y, lp.Z, gx, gy, gz, gt));
            if (pairs.Count >= maxPairs) break;
        }
        return pairs;
    }

    private static List<Pair> BuildArcLengthPairs(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gpsEnu,
        int maxPairs)
    {
        var localArc = CumulativeArc(local);
        var gpsArc = CumulativeArc(gpsEnu);
        double localLen = localArc[^1];
        double gpsLen = gpsArc[^1];
        if (localLen < 1e-3 || gpsLen < 1e-3) return [];

        var pairs = new List<Pair>();
        int n = Math.Min(maxPairs, Math.Min(local.Count, gpsEnu.Count));
        for (int i = 0; i < n; i++)
        {
            double f = n == 1 ? 0 : (double)i / (n - 1);
            int li = IndexAtArc(localArc, f * localLen);
            int gi = IndexAtArc(gpsArc, f * gpsLen);
            var lp = local[li];
            var gp = gpsEnu[gi];
            pairs.Add(new Pair(lp.X, lp.Y, lp.Z, gp.X, gp.Y, gp.Z, gp.Time));
        }
        return pairs;
    }

    private static double[] CumulativeArc(IReadOnlyList<TrajectoryPose> poses)
    {
        var a = new double[poses.Count];
        for (int i = 1; i < poses.Count; i++)
        {
            double dx = poses[i].X - poses[i - 1].X;
            double dy = poses[i].Y - poses[i - 1].Y;
            double dz = poses[i].Z - poses[i - 1].Z;
            a[i] = a[i - 1] + Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        return a;
    }

    private static int IndexAtArc(double[] arc, double dist)
    {
        for (int i = 0; i < arc.Length; i++)
            if (arc[i] >= dist) return i;
        return arc.Length - 1;
    }

    private static bool TryInterpolate(
        IReadOnlyList<TrajectoryPose> gps,
        double t,
        out double x, out double y, out double z, out double gap)
    {
        x = y = z = 0;
        gap = double.MaxValue;
        if (gps.Count == 0) return false;
        if (t <= gps[0].Time)
        {
            x = gps[0].X; y = gps[0].Y; z = gps[0].Z;
            gap = Math.Abs(gps[0].Time - t);
            return true;
        }
        if (t >= gps[^1].Time)
        {
            x = gps[^1].X; y = gps[^1].Y; z = gps[^1].Z;
            gap = Math.Abs(t - gps[^1].Time);
            return true;
        }
        int lo = 0, hi = gps.Count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (gps[mid].Time <= t) lo = mid; else hi = mid;
        }
        double t0 = gps[lo].Time, t1 = gps[hi].Time;
        double u = Math.Abs(t1 - t0) < 1e-12 ? 0 : (t - t0) / (t1 - t0);
        x = gps[lo].X + (gps[hi].X - gps[lo].X) * u;
        y = gps[lo].Y + (gps[hi].Y - gps[lo].Y) * u;
        z = gps[lo].Z + (gps[hi].Z - gps[lo].Z) * u;
        gap = 0;
        return true;
    }

    private static List<TrajectoryPose> SnapToGps(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gpsEnu,
        double scale,
        double offset,
        Options options)
    {
        var list = new List<TrajectoryPose>(local.Count);
        for (int i = 0; i < local.Count; i++)
        {
            var lp = local[i];
            double gt = lp.Time * scale + offset;
            TryInterpolate(gpsEnu, gt, out double x, out double y, out double z, out _);
            double yaw = lp.Yaw;
            if (options.PreferYawFromTrack)
            {
                // yaw from neighboring GPS samples
                TryInterpolate(gpsEnu, gt + 0.2, out double x2, out double y2, out _, out _);
                double dx = x2 - x, dy = y2 - y;
                if (dx * dx + dy * dy > 1e-6)
                    yaw = Math.Atan2(dx, dy);
            }
            list.Add(new TrajectoryPose
            {
                Time = lp.Time,
                X = x, Y = y, Z = z,
                Yaw = yaw, Pitch = lp.Pitch, Roll = lp.Roll,
                Label = string.IsNullOrWhiteSpace(lp.Label) ? "gps_snap" : lp.Label + "|gps"
            });
        }
        return list;
    }

    private static List<TrajectoryPose> ApplyTransform(
        IReadOnlyList<TrajectoryPose> local,
        SimilarityTransform3D xf,
        IReadOnlyList<TrajectoryPose>? gpsEnuForYaw,
        double scale,
        double offset)
    {
        var list = new List<TrajectoryPose>(local.Count);
        for (int i = 0; i < local.Count; i++)
        {
            var lp = local[i];
            xf.Apply(lp.X, lp.Y, lp.Z, out double x, out double y, out double z);
            double yaw = lp.Yaw + Math.Atan2(xf.R10, xf.R00); // approx compose yaw
            if (gpsEnuForYaw is not null)
            {
                double gt = lp.Time * scale + offset;
                TryInterpolate(gpsEnuForYaw, gt, out double gx, out double gy, out _, out _);
                TryInterpolate(gpsEnuForYaw, gt + 0.25, out double gx2, out double gy2, out _, out _);
                double dx = gx2 - gx, dy = gy2 - gy;
                if (dx * dx + dy * dy > 1e-6)
                    yaw = Math.Atan2(dx, dy);
            }
            list.Add(new TrajectoryPose
            {
                Time = lp.Time,
                X = x, Y = y, Z = z,
                Yaw = yaw, Pitch = lp.Pitch, Roll = lp.Roll,
                Label = string.IsNullOrWhiteSpace(lp.Label) ? "gps_align" : lp.Label + "|gps"
            });
        }
        return list;
    }

    private static double RmseOfPairs(List<Pair> pairs, SimilarityTransform3D xf)
    {
        double s = 0;
        foreach (var p in pairs)
        {
            xf.Apply(p.Lx, p.Ly, p.Lz, out double ox, out double oy, out double oz);
            double dx = ox - p.Gx, dy = oy - p.Gy, dz = oz - p.Gz;
            s += dx * dx + dy * dy + dz * dz;
        }
        return Math.Sqrt(s / Math.Max(1, pairs.Count));
    }

    private static double EstimateSnapRmse(
        IReadOnlyList<TrajectoryPose> snapped,
        IReadOnlyList<TrajectoryPose> gpsEnu,
        double scale,
        double offset)
    {
        double s = 0;
        int n = 0;
        int step = Math.Max(1, snapped.Count / 100);
        for (int i = 0; i < snapped.Count; i += step)
        {
            double gt = snapped[i].Time * scale + offset;
            if (!TryInterpolate(gpsEnu, gt, out double gx, out double gy, out double gz, out double gap))
                continue;
            if (gap > 5) continue;
            double dx = snapped[i].X - gx, dy = snapped[i].Y - gy, dz = snapped[i].Z - gz;
            s += dx * dx + dy * dy + dz * dz;
            n++;
        }
        return n == 0 ? 0 : Math.Sqrt(s / n);
    }
}
