using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Wyrównanie trajektorii MLS/skanera/drona do śladu GPS:
/// mapowanie czasu (auto/manual Δt + skala), pary czasowe lub po łuku,
/// Similarity (Umeyama) albo Snap GPS.
/// </summary>
public static class GpsTrajectoryAligner
{
    public enum AlignMode
    {
        /// <summary>Umeyama 3D na parach czasowych — transform trajektorii (+ opcjonalnie chmura).</summary>
        Similarity,
        /// <summary>XYZ z interpolacji GPS; yaw z kierunku toru.</summary>
        SnapGps
    }

    public sealed class Options
    {
        public AlignMode Mode { get; init; } = AlignMode.Similarity;
        /// <summary>Ręczny offset: gpsTime = localTime · TimeScale + TimeOffsetSeconds.</summary>
        public double TimeOffsetSeconds { get; init; }
        public double TimeScale { get; init; } = 1.0;
        public bool AutoTimeOffset { get; init; } = true;
        public bool AllowScale { get; init; } = true;
        public bool TransformCloud { get; init; } = true;
        /// <summary>Zakres przeszukiwania auto Δt [s] wokół zgrubnego dopasowania.</summary>
        public double AutoSearchHalfRangeSeconds { get; init; } = 120;
        public double AutoSearchStepSeconds { get; init; } = 0.5;
        /// <summary>Similarity: RANSAC+Huber+LMedS na parach czasowych (odrzut skoków GPS).</summary>
        public bool RobustSimilarity { get; init; } = true;
    }

    public sealed class Result
    {
        public required IReadOnlyList<TrajectoryPose> AlignedTrajectory { get; init; }
        public required IReadOnlyList<TrajectoryPose> GpsEnuTrajectory { get; init; }
        public SimilarityTransform3D? Transform { get; init; }
        public PointCloudBuffer? TransformedCloud { get; init; }
        public double TimeOffsetSeconds { get; init; }
        public double TimeScale { get; init; }
        public double RmseMeters { get; init; }
        public int PairCount { get; init; }
        public string Pairing { get; init; } = "";
        public string Mode { get; init; } = "";
        public string Summary { get; init; } = "";
        public IReadOnlyList<string> LogLines { get; init; } = [];
        public GnssLocalFrame? Frame { get; init; }
    }

    public static async Task<Result> AlignAsync(
        IReadOnlyList<TrajectoryPose> localTrajectory,
        IReadOnlyList<GpsTrackSample> gpsTrack,
        Options? options = null,
        PointCloudBuffer? cloud = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(
                () => Align(localTrajectory, gpsTrack, options, cloud, progress, ct), ct)
            .ConfigureAwait(false);
    }

    public static Result Align(
        IReadOnlyList<TrajectoryPose> localTrajectory,
        IReadOnlyList<GpsTrackSample> gpsTrack,
        Options? options = null,
        PointCloudBuffer? cloud = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        options ??= new Options();
        if (localTrajectory.Count < 2)
            throw new ArgumentException("Trajektoria lokalna wymaga ≥ 2 poz.");
        if (gpsTrack.Count < 2)
            throw new ArgumentException("Ślad GPS wymaga ≥ 2 próbek.");

        var log = new List<string>();
        PointCloudProgress.Report(progress, "GPS align: ENU…", 0.05, "gps-align");

        var frame = new GnssLocalFrame(
            gpsTrack[0].LatitudeDeg, gpsTrack[0].LongitudeDeg, gpsTrack[0].AltitudeM);
        var gpsEnu = ToEnuTrajectory(gpsTrack, frame);
        log.Add($"GPS ENU: {gpsEnu.Count} poz, origin lat={frame.OriginLatDeg:F6} lon={frame.OriginLonDeg:F6}");

        double scale = options.TimeScale == 0 ? 1.0 : options.TimeScale;
        double offset = options.TimeOffsetSeconds;
        string pairing;

        if (options.AutoTimeOffset)
        {
            PointCloudProgress.Report(progress, "GPS align: auto Δt…", 0.15, "gps-align");
            offset = EstimateTimeOffset(localTrajectory, gpsEnu, scale, options, out pairing, log);
        }
        else
        {
            pairing = TimeRangesOverlap(localTrajectory, gpsEnu, scale, offset) ? "time" : "arc";
            log.Add($"Ręczny Δt={offset:F3} s, skala={scale:F6}, pairing={pairing}");
        }

        PointCloudProgress.Report(progress, "GPS align: pary…", 0.35, "gps-align");
        var pairs = BuildPairs(localTrajectory, gpsEnu, scale, offset, pairing, log);
        if (pairs.Count < 3 && options.Mode == AlignMode.Similarity)
            throw new InvalidOperationException(
                $"Za mało par do Umeyama ({pairs.Count}) — sprawdź Δt / ślad GPS.");

        ct.ThrowIfCancellationRequested();

        Result result;
        if (options.Mode == AlignMode.SnapGps)
        {
            var gnssQ = VehicleAlsUasQa.EvaluateGnss(gpsTrack);
            log.Add(gnssQ.Summary);
            if (!VehicleAlsUasQa.AllowSilentSnap(gnssQ))
            {
                log.Add("Snap GPS odrzucony: jakość GNSS nieznana lub zdegradowana — Umeyama zamiast cichego snapu.");
                PointCloudProgress.Report(progress, "GPS align: Umeyama (snap zablokowany)…", 0.55, "gps-align");
                result = Similarity(localTrajectory, gpsEnu, pairs, scale, offset, pairing, frame,
                    options, cloud, progress, ct, log);
            }
            else
            {
                PointCloudProgress.Report(progress, "GPS align: snap…", 0.55, "gps-align");
                result = Snap(localTrajectory, gpsEnu, scale, offset, pairing, pairs, frame, log);
            }
        }
        else
        {
            PointCloudProgress.Report(progress, "GPS align: Umeyama…", 0.55, "gps-align");
            result = Similarity(localTrajectory, gpsEnu, pairs, scale, offset, pairing, frame,
                options, cloud, progress, ct, log);
        }

        PointCloudProgress.Report(progress, result.Summary, 1, "gps-align");
        return result;
    }

    /// <summary>Demo: lokalna trajektoria + GPS z znanym Δt i Helmertem.</summary>
    public static (List<TrajectoryPose> Local, List<GpsTrackSample> Gps, Options Opts, double ExpectedOffset)
        CreateSyntheticDemo(int poses = 40, double timeOffsetSec = 7.5)
    {
        const double lat0 = 52.2297;
        const double lon0 = 21.0122;
        const double alt0 = 110;
        var frame = new GnssLocalFrame(lat0, lon0, alt0);

        var local = new List<TrajectoryPose>();
        var gps = new List<GpsTrackSample>();
        double yaw0 = 25 * Math.PI / 180.0;
        double cy = Math.Cos(yaw0), sy = Math.Sin(yaw0);

        for (int i = 0; i < poses; i++)
        {
            double t = i * 0.5; // local time
            double e = i * 1.2;
            double n = Math.Sin(i * 0.15) * 3.0;
            double u = 1.5 + i * 0.01;

            // local frame = rotated+translated version of ENU
            double lx = cy * e - sy * n + 12;
            double ly = sy * e + cy * n - 5;
            double lz = u + 0.4;
            local.Add(new TrajectoryPose
            {
                Time = t, X = lx, Y = ly, Z = lz,
                Yaw = yaw0 + i * 0.01, Label = $"L{i}"
            });

            // inverse ENU → lat/lon (approx)
            double lat = lat0 + n / 111_320.0;
            double lon = lon0 + e / (111_320.0 * Math.Cos(lat0 * Math.PI / 180.0));
            // Relative GPS clock = local + Δt (jak typowy log vs LIO bez wspólnej epoki Unix)
            double gpsT = t * 1.0 + timeOffsetSec;
            gps.Add(new GpsTrackSample
            {
                TimeSeconds = gpsT,
                LatitudeDeg = lat,
                LongitudeDeg = lon,
                AltitudeM = alt0 + u,
                Utc = DateTimeOffset.UnixEpoch.AddSeconds(1_700_000_000 + gpsT),
                Source = "demo"
            });
        }

        _ = frame;
        return (local, gps, new Options { AutoTimeOffset = true, Mode = AlignMode.Similarity }, timeOffsetSec);
    }

    // ─── modes ──────────────────────────────────────────────────────────────

    private static Result Similarity(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gpsEnu,
        List<UmeyamaSimilarity3D.Pair> pairs,
        double scale, double offset, string pairing,
        GnssLocalFrame frame,
        Options options,
        PointCloudBuffer? cloud,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        List<string> log)
    {
        SimilarityTransform3D xf;
        if (options.RobustSimilarity && pairs.Count >= 4)
        {
            var fit = UmeyamaSimilarity3D.FitRobust(
                pairs,
                allowScale: options.AllowScale,
                useRansac: true,
                useHuber: true,
                residualThresholdMeters: 2.5,
                adaptiveThreshold: true);
            xf = fit.Transform;
            log.Add($"Robust GPS Umeyama: inliers={fit.InlierCount}/{pairs.Count}, ransacIters={fit.RansacIterations}");
        }
        else
        {
            xf = UmeyamaSimilarity3D.Fit(pairs, allowScale: options.AllowScale);
        }
        log.Add(xf.Summary);

        var aligned = new List<TrajectoryPose>(local.Count);
        foreach (var p in local)
        {
            xf.Apply(p.X, p.Y, p.Z, out double ox, out double oy, out double oz);
            double yaw = ExtractYaw(xf) + p.Yaw;
            aligned.Add(new TrajectoryPose
            {
                Time = p.Time,
                X = ox, Y = oy, Z = oz,
                Yaw = yaw, Pitch = p.Pitch, Roll = p.Roll,
                Label = string.IsNullOrEmpty(p.Label) ? "gps-align" : p.Label + "/gps"
            });
        }

        PointCloudBuffer? xfCloud = null;
        if (options.TransformCloud && cloud is { Count: > 0 })
        {
            PointCloudProgress.Report(progress, "GPS align: transformacja chmury…", 0.75, "gps-align");
            xfCloud = PointCloudCompute.TransformParallel(cloud, (x, y, z) =>
            {
                xf.Apply(x, y, z, out double ox, out double oy, out double oz);
                return (ox, oy, oz);
            }, progress, ct);
            xfCloud.Name = cloud.Name + "_gps";
            xfCloud.ScannerKind = cloud.ScannerKind;
        }

        string summary =
            $"GPS align (similarity): n={pairs.Count}, RMSE={xf.Rmse:F3} m, Δt={offset:F2} s, " +
            $"skala_t={scale:F4}, pairing={pairing}, s={xf.Scale:F6}";
        log.Add(summary);

        return new Result
        {
            AlignedTrajectory = aligned,
            GpsEnuTrajectory = gpsEnu,
            Transform = xf,
            TransformedCloud = xfCloud,
            TimeOffsetSeconds = offset,
            TimeScale = scale,
            RmseMeters = xf.Rmse,
            PairCount = pairs.Count,
            Pairing = pairing,
            Mode = "similarity",
            Summary = summary,
            LogLines = log,
            Frame = frame
        };
    }

    private static Result Snap(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gpsEnu,
        double scale, double offset, string pairing,
        List<UmeyamaSimilarity3D.Pair> pairs,
        GnssLocalFrame frame,
        List<string> log)
    {
        var aligned = new List<TrajectoryPose>(local.Count);
        double sse = 0;
        int n = 0;
        for (int i = 0; i < local.Count; i++)
        {
            var p = local[i];
            double gpsT = p.Time * scale + offset;
            var g = InterpolatePose(gpsEnu, gpsT);
            double yaw = TrackYaw(gpsEnu, gpsT);
            aligned.Add(new TrajectoryPose
            {
                Time = p.Time,
                X = g.X, Y = g.Y, Z = g.Z,
                Yaw = yaw, Pitch = p.Pitch, Roll = p.Roll,
                Label = string.IsNullOrEmpty(p.Label) ? "gps-snap" : p.Label + "/snap"
            });
            if (i < pairs.Count)
            {
                double dx = g.X - pairs[i].Tx, dy = g.Y - pairs[i].Ty, dz = g.Z - pairs[i].Tz;
                // residual vs GPS at mapped time already ~0 by construction; use local↔gps pair when available
            }
            // residual: distance from previous local-mapped estimate using time pairs
            var gCheck = InterpolatePose(gpsEnu, gpsT);
            double ddx = g.X - gCheck.X;
            _ = ddx;
            n++;
        }

        // RMSE from time pairs (local xyz vs gps) before snap — diagnostic
        foreach (var pair in pairs)
        {
            double dx = pair.Sx - pair.Tx, dy = pair.Sy - pair.Ty, dz = pair.Sz - pair.Tz;
            sse += dx * dx + dy * dy + dz * dz;
        }
        double rmse = pairs.Count > 0 ? Math.Sqrt(sse / pairs.Count) : 0;
        _ = n;

        string summary =
            $"GPS snap: {aligned.Count} poz, Δt={offset:F2} s, skala_t={scale:F4}, " +
            $"pairing={pairing}, preRMSE={rmse:F3} m (n={pairs.Count})";
        log.Add(summary);

        return new Result
        {
            AlignedTrajectory = aligned,
            GpsEnuTrajectory = gpsEnu,
            Transform = null,
            TransformedCloud = null,
            TimeOffsetSeconds = offset,
            TimeScale = scale,
            RmseMeters = rmse,
            PairCount = pairs.Count,
            Pairing = pairing,
            Mode = "snap",
            Summary = summary,
            LogLines = log,
            Frame = frame
        };
    }

    // ─── time offset ────────────────────────────────────────────────────────

    private static double EstimateTimeOffset(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gps,
        double scale,
        Options options,
        out string pairing,
        List<string> log)
    {
        double localSpan = local[^1].Time - local[0].Time;
        double gpsSpan = gps[^1].Time - gps[0].Time;

        // Rough: align start times
        double rough = gps[0].Time - local[0].Time * scale;

        bool overlapAtRough = TimeRangesOverlap(local, gps, scale, rough);
        if (!overlapAtRough && Math.Abs(localSpan - gpsSpan) > Math.Max(localSpan, gpsSpan) * 0.5 + 5)
        {
            // clocks clearly disjoint / different epochs → arc-length pairing
            pairing = "arc";
            log.Add($"Auto Δt: zakresy czasu nie nachodzą (localSpan={localSpan:F1}s, gpsSpan={gpsSpan:F1}s) → arc-length; Δt≈{rough:F2}s (zgrubny).");
            return rough;
        }

        pairing = "time";
        double half = options.AutoSearchHalfRangeSeconds;
        double step = Math.Max(0.05, options.AutoSearchStepSeconds);
        double best = rough;
        double bestScore = double.PositiveInfinity;

        // Also try centering midpoints
        double midLocal = 0.5 * (local[0].Time + local[^1].Time);
        double midGps = 0.5 * (gps[0].Time + gps[^1].Time);
        double midOff = midGps - midLocal * scale;

        foreach (double center in new[] { rough, midOff })
        {
            for (double d = -half; d <= half + 1e-9; d += step)
            {
                double off = center + d;
                double score = ShapeMismatch(local, gps, scale, off);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = off;
                }
            }
        }

        // Refine ±step
        double refineStep = step / 5;
        for (double d = -step; d <= step + 1e-12; d += refineStep)
        {
            double off = best + d;
            double score = ShapeMismatch(local, gps, scale, off);
            if (score < bestScore)
            {
                bestScore = score;
                best = off;
            }
        }

        log.Add($"Auto Δt={best:F3} s (score={bestScore:F4}, pairing=time)");
        return best;
    }

    /// <summary>
    /// Niedopasowanie kształtu: porównaj wektory przesunięć lokalnej ścieżki
    /// z wektorami GPS w zmapowanych czasach (niezależne od absolutnej pozycji).
    /// </summary>
    private static double ShapeMismatch(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gps,
        double scale, double offset)
    {
        int samples = Math.Min(48, local.Count);
        if (samples < 3) return double.PositiveInfinity;

        double sse = 0;
        int n = 0;
        for (int i = 1; i < samples; i++)
        {
            int ia = (int)((i - 1) / (double)(samples - 1) * (local.Count - 1));
            int ib = (int)(i / (double)(samples - 1) * (local.Count - 1));
            var a = local[ia];
            var b = local[ib];
            double ldx = b.X - a.X, ldy = b.Y - a.Y, ldz = b.Z - a.Z;

            var ga = InterpolatePose(gps, a.Time * scale + offset);
            var gb = InterpolatePose(gps, b.Time * scale + offset);
            double gdx = gb.X - ga.X, gdy = gb.Y - ga.Y, gdz = gb.Z - ga.Z;

            double dx = ldx - gdx, dy = ldy - gdy, dz = ldz - gdz;
            sse += dx * dx + dy * dy + dz * dz;
            n++;
        }
        return n > 0 ? sse / n : double.PositiveInfinity;
    }

    private static bool TimeRangesOverlap(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gps,
        double scale, double offset)
    {
        double l0 = local[0].Time * scale + offset;
        double l1 = local[^1].Time * scale + offset;
        if (l0 > l1) (l0, l1) = (l1, l0);
        double g0 = gps[0].Time, g1 = gps[^1].Time;
        return l0 <= g1 && g0 <= l1;
    }

    // ─── pairs ──────────────────────────────────────────────────────────────

    private static List<UmeyamaSimilarity3D.Pair> BuildPairs(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gps,
        double scale, double offset, string pairing,
        List<string> log)
    {
        if (pairing == "arc")
            return BuildArcPairs(local, gps, log);

        var pairs = new List<UmeyamaSimilarity3D.Pair>();
        int step = Math.Max(1, local.Count / 200);
        for (int i = 0; i < local.Count; i += step)
        {
            var p = local[i];
            double gpsT = p.Time * scale + offset;
            if (gpsT < gps[0].Time - 1e-6 || gpsT > gps[^1].Time + 1e-6)
                continue;
            var g = InterpolatePose(gps, gpsT);
            pairs.Add(new UmeyamaSimilarity3D.Pair(p.X, p.Y, p.Z, g.X, g.Y, g.Z));
        }

        if (pairs.Count < 3)
        {
            log.Add($"Pary czasowe={pairs.Count} — fallback arc-length.");
            return BuildArcPairs(local, gps, log);
        }

        log.Add($"Pary czasowe: {pairs.Count}");
        return pairs;
    }

    private static List<UmeyamaSimilarity3D.Pair> BuildArcPairs(
        IReadOnlyList<TrajectoryPose> local,
        IReadOnlyList<TrajectoryPose> gps,
        List<string> log)
    {
        var localArc = CumulativeArc(local);
        var gpsArc = CumulativeArc(gps);
        double localLen = localArc[^1];
        double gpsLen = gpsArc[^1];
        if (localLen < 1e-3 || gpsLen < 1e-3)
            throw new InvalidOperationException("Zbyt krótka trajektoria do pary po łuku.");

        var pairs = new List<UmeyamaSimilarity3D.Pair>();
        int samples = Math.Min(120, Math.Min(local.Count, gps.Count));
        for (int i = 0; i < samples; i++)
        {
            double f = samples == 1 ? 0 : i / (double)(samples - 1);
            var lp = PoseAtArc(local, localArc, f * localLen);
            var gp = PoseAtArc(gps, gpsArc, f * gpsLen);
            pairs.Add(new UmeyamaSimilarity3D.Pair(lp.X, lp.Y, lp.Z, gp.X, gp.Y, gp.Z));
        }
        log.Add($"Pary arc-length: {pairs.Count} (L_local={localLen:F1} m, L_gps={gpsLen:F1} m)");
        return pairs;
    }

    // ─── geometry helpers ───────────────────────────────────────────────────

    public static List<TrajectoryPose> ToEnuTrajectory(
        IReadOnlyList<GpsTrackSample> track, GnssLocalFrame frame)
    {
        var list = new List<TrajectoryPose>(track.Count);
        for (int i = 0; i < track.Count; i++)
        {
            var s = track[i];
            var (e, n, u) = frame.ToEnu(s.LatitudeDeg, s.LongitudeDeg, s.AltitudeM);
            double yaw = 0;
            if (i + 1 < track.Count)
            {
                var (e2, n2, _) = frame.ToEnu(
                    track[i + 1].LatitudeDeg, track[i + 1].LongitudeDeg, track[i + 1].AltitudeM);
                yaw = Math.Atan2(n2 - n, e2 - e);
            }
            else if (i > 0)
            {
                yaw = list[^1].Yaw;
            }
            list.Add(new TrajectoryPose
            {
                Time = s.TimeSeconds,
                X = e, Y = n, Z = u,
                Yaw = yaw,
                Label = s.Source
            });
        }
        return list;
    }

    private static TrajectoryPose InterpolatePose(IReadOnlyList<TrajectoryPose> traj, double time)
    {
        if (traj.Count == 0) return new TrajectoryPose();
        if (time <= traj[0].Time) return traj[0];
        if (time >= traj[^1].Time) return traj[^1];

        int lo = 0, hi = traj.Count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (traj[mid].Time <= time) lo = mid; else hi = mid;
        }
        var a = traj[lo];
        var b = traj[hi];
        double dt = b.Time - a.Time;
        double u = dt > 1e-12 ? (time - a.Time) / dt : 0;
        return new TrajectoryPose
        {
            Time = time,
            X = a.X + (b.X - a.X) * u,
            Y = a.Y + (b.Y - a.Y) * u,
            Z = a.Z + (b.Z - a.Z) * u,
            Yaw = a.Yaw + (b.Yaw - a.Yaw) * u,
            Pitch = a.Pitch + (b.Pitch - a.Pitch) * u,
            Roll = a.Roll + (b.Roll - a.Roll) * u,
            Label = a.Label
        };
    }

    private static double TrackYaw(IReadOnlyList<TrajectoryPose> traj, double time)
    {
        var a = InterpolatePose(traj, time);
        var b = InterpolatePose(traj, time + 0.25);
        double dx = b.X - a.X, dy = b.Y - a.Y;
        if (dx * dx + dy * dy < 1e-8) return a.Yaw;
        return Math.Atan2(dy, dx);
    }

    private static double[] CumulativeArc(IReadOnlyList<TrajectoryPose> traj)
    {
        var arc = new double[traj.Count];
        for (int i = 1; i < traj.Count; i++)
        {
            double dx = traj[i].X - traj[i - 1].X;
            double dy = traj[i].Y - traj[i - 1].Y;
            double dz = traj[i].Z - traj[i - 1].Z;
            arc[i] = arc[i - 1] + Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        return arc;
    }

    private static TrajectoryPose PoseAtArc(
        IReadOnlyList<TrajectoryPose> traj, double[] arc, double s)
    {
        if (s <= 0) return traj[0];
        if (s >= arc[^1]) return traj[^1];
        int lo = 0, hi = arc.Length - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (arc[mid] <= s) lo = mid; else hi = mid;
        }
        double seg = arc[hi] - arc[lo];
        double u = seg > 1e-12 ? (s - arc[lo]) / seg : 0;
        var a = traj[lo];
        var b = traj[hi];
        return new TrajectoryPose
        {
            Time = a.Time + (b.Time - a.Time) * u,
            X = a.X + (b.X - a.X) * u,
            Y = a.Y + (b.Y - a.Y) * u,
            Z = a.Z + (b.Z - a.Z) * u,
            Yaw = a.Yaw + (b.Yaw - a.Yaw) * u
        };
    }

    private static double ExtractYaw(SimilarityTransform3D xf) =>
        Math.Atan2(xf.R10, xf.R00);

    /// <summary>Kamery nalotu → trajektoria lokalna (czas = indeks kolejności).</summary>
    public static List<TrajectoryPose> FromCameraPoses(
        IReadOnlyList<GeoAPP.Models.Drone.DroneCameraPose> cameras,
        IReadOnlyList<GeoAPP.Models.Drone.DronePhoto>? photos = null)
    {
        var ordered = cameras
            .Where(c => c.Aligned || cameras.Count < 3)
            .OrderBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (ordered.Count == 0)
            ordered = cameras.OrderBy(c => c.FileName, StringComparer.OrdinalIgnoreCase).ToList();

        Dictionary<string, double>? timeByName = null;
        if (photos is { Count: > 0 })
        {
            timeByName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in photos)
            {
                if (p.CapturedAt is DateTimeOffset dto)
                {
                    timeByName[p.FileName] = dto.ToUnixTimeMilliseconds() / 1000.0;
                    timeByName[System.IO.Path.GetFileNameWithoutExtension(p.FileName)] =
                        dto.ToUnixTimeMilliseconds() / 1000.0;
                }
            }
        }

        var list = new List<TrajectoryPose>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            var c = ordered[i];
            double t = i;
            if (timeByName is not null)
            {
                if (timeByName.TryGetValue(c.FileName, out double ts)
                    || timeByName.TryGetValue(
                        System.IO.Path.GetFileNameWithoutExtension(c.FileName), out ts))
                    t = ts;
            }
            list.Add(new TrajectoryPose
            {
                Time = t,
                X = c.X, Y = c.Y, Z = c.Z,
                Yaw = c.YawRad, Pitch = c.PitchRad, Roll = c.RollRad,
                Label = c.FileName
            });
        }
        return list;
    }

    /// <summary>Zastosuj similarity do pozycji kamer.</summary>
    public static void ApplyTransformToCameras(
        IList<GeoAPP.Models.Drone.DroneCameraPose> cameras,
        SimilarityTransform3D xf)
    {
        double dyaw = ExtractYaw(xf);
        foreach (var c in cameras)
        {
            xf.Apply(c.X, c.Y, c.Z, out double ox, out double oy, out double oz);
            c.X = ox; c.Y = oy; c.Z = oz;
            c.YawRad += dyaw;
        }
    }
}
