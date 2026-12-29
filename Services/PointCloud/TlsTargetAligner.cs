using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Wyrównanie TLS na tarcze / sfery (target-based), nie tylko ICP chmura–chmura.
/// Wspólne ID tarcz między stanowiskami → Umeyama 3D (rigid) → opcjonalne ICP polish.
/// Absolut: tarcze z ControlX/Y/Z → georeferencja stanowisk.
/// </summary>
public static class TlsTargetAligner
{
    public sealed class Result
    {
        public required PointCloudBuffer AlignedCloud { get; init; }
        public required IReadOnlyList<TrajectoryPose> StationPoses { get; init; }
        public required SimilarityTransform3D? AbsoluteGeoref { get; init; }
        public double MeanTargetRmse { get; init; }
        public string Summary { get; init; } = "";
        public IReadOnlyList<string> LogLines { get; init; } = [];
        public int StationCount { get; init; }
        public int TargetCount { get; init; }
    }

    public static async Task<Result> AlignAsync(
        IReadOnlyList<PointCloudBuffer> stations,
        IReadOnlyList<TlsSurveyTarget> targets,
        bool polishWithIcp = true,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() => Align(stations, targets, polishWithIcp, progress, ct), ct)
            .ConfigureAwait(false);
    }

    public static Result Align(
        IReadOnlyList<PointCloudBuffer> stations,
        IReadOnlyList<TlsSurveyTarget> targets,
        bool polishWithIcp = true,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (stations.Count == 0)
            throw new ArgumentException("Brak stanowisk TLS.");
        if (targets.Count < 3)
            throw new ArgumentException("Wyrównanie na tarcze wymaga ≥ 3 pomiarów tarcz.");

        var log = new List<string>();
        var byStation = targets.GroupBy(t => t.StationIndex).ToDictionary(g => g.Key, g => g.ToList());
        log.Add($"TLS tarcze: {targets.Count} pomiarów na {byStation.Count} stanowiskach");
        PointCloudProgress.Report(progress, log[^1], 0.05, "tls-targets");

        var poses = new SimilarityTransform3D[stations.Count];
        poses[0] = SimilarityTransform3D.Identity;
        var trajectory = new List<TrajectoryPose> { poses[0].ToApproximatePose("tls_tgt_0") };
        double rmseSum = 0;
        int rmseN = 0;

        // stanowisko 0 jako kotwica lokalna
        for (int i = 1; i < stations.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            PointCloudProgress.Report(progress, $"TLS tarcze: stanowisko {i + 1}/{stations.Count}…", 0.1 + 0.7 * ((i + 1) / (double)Math.Max(1, stations.Count)), "tls-targets");

            if (!byStation.TryGetValue(0, out var anchorTargets) || !byStation.TryGetValue(i, out var stTargets))
            {
                log.Add($"TLS {i}: brak tarcz — pomijam (identity względem poprzedniego).");
                poses[i] = poses[i - 1];
                trajectory.Add(poses[i].ToApproximatePose($"tls_tgt_{i}_no_targets"));
                continue;
            }

            var pairs = MatchTargets(stTargets, anchorTargets);
            if (pairs.Count < 3)
            {
                // spróbuj z poprzednim stanowiskiem
                if (byStation.TryGetValue(i - 1, out var prevTargets))
                {
                    var localPairs = MatchTargets(stTargets, prevTargets);
                    if (localPairs.Count >= 3)
                    {
                        var localXf = UmeyamaSimilarity3D.Fit(localPairs, allowScale: false);
                        poses[i] = ComposeSimilarity(poses[i - 1], localXf);
                        rmseSum += localXf.Rmse;
                        rmseN++;
                        log.Add($"TLS {i}: tarcze→prev RMSE={localXf.Rmse:F4} m, n={localPairs.Count}");
                        trajectory.Add(poses[i].ToApproximatePose($"tls_tgt_{i}"));
                        continue;
                    }
                }
                log.Add($"TLS {i}: mniej niż 3 wspólne tarcze — identity.");
                poses[i] = poses[0];
                trajectory.Add(poses[i].ToApproximatePose($"tls_tgt_{i}_weak"));
                continue;
            }

            var xf = UmeyamaSimilarity3D.Fit(pairs, allowScale: false);
            poses[i] = xf; // bezpośrednio do kotwicy 0
            rmseSum += xf.Rmse;
            rmseN++;
            log.Add($"TLS {i}: tarcze→anchor RMSE={xf.Rmse:F4} m, n={pairs.Count}");
            trajectory.Add(xf.ToApproximatePose($"tls_tgt_{i}"));
        }

        // złóż chmurę
        var world = new PointCloudBuffer { Name = "tls_targets_aligned", ScannerKind = ScannerKind.Tls };
        for (int i = 0; i < stations.Count; i++)
        {
            var xf = poses[i];
            for (int p = 0; p < stations[i].Count; p++)
            {
                double wx = stations[i].OriginX + stations[i].X[p];
                double wy = stations[i].OriginY + stations[i].Y[p];
                double wz = stations[i].OriginZ + stations[i].Z[p];
                xf.Apply(wx, wy, wz, out double ox, out double oy, out double oz);
                world.AddWorldPoint(ox, oy, oz, stations[i].Intensity[p], stations[i].R[p], stations[i].G[p], stations[i].B[p],
                    station: (ushort)i);
            }
        }
        world.Trim();
        world.RecalculateBounds();

        if (polishWithIcp && stations.Count >= 2)
        {
            PointCloudProgress.Report(progress, "TLS tarcze: ICP polish względem kotwicy…", 0.85, "tls-targets");
            for (int i = 1; i < stations.Count; i++)
            {
                var moved = TransformStation(stations[i], poses[i]);
                var polish = PointCloudIcp.Align(moved, stations[0], maxIterations: 12, voxelSize: 0.2, maxSamples: 3000,
                    multiScale: true, trimmed: true, huber: true);
                if (polish.Rmse < 0.25)
                {
                    poses[i] = ComposeSimilarity(poses[i], FromRigid(polish));
                    log.Add($"TLS {i}: ICP polish RMSE={polish.Rmse:F4} m");
                    // Fine-voxel catch-up (Hillclimb E3).
                    var moved2 = TransformStation(stations[i], poses[i]);
                    var fine = PointCloudIcp.Align(moved2, stations[0], maxIterations: 10, voxelSize: 0.12, maxSamples: 4000,
                        multiScale: false, trimmed: true, huber: true);
                    if (fine.Rmse <= polish.Rmse * 1.08)
                    {
                        poses[i] = ComposeSimilarity(poses[i], FromRigid(fine));
                        log.Add($"TLS {i}: fine polish RMSE={fine.Rmse:F4} m");
                        var moved3 = TransformStation(stations[i], poses[i]);
                        var ultra = PointCloudIcp.Align(moved3, stations[0], maxIterations: 8, voxelSize: 0.10, maxSamples: 4500,
                            multiScale: false, trimmed: true, huber: true, normalConsistency: true);
                        if (ultra.Rmse <= fine.Rmse * 1.05)
                        {
                            poses[i] = ComposeSimilarity(poses[i], FromRigid(ultra));
                            log.Add($"TLS {i}: ultra polish RMSE={ultra.Rmse:F4} m");
                            var moved4 = TransformStation(stations[i], poses[i]);
                            var micro = PointCloudIcp.Align(moved4, stations[0], maxIterations: 6, voxelSize: 0.08, maxSamples: 5000,
                                multiScale: false, trimmed: true, huber: true, normalConsistency: true);
                            if (micro.Rmse <= ultra.Rmse * 1.04)
                            {
                                poses[i] = ComposeSimilarity(poses[i], FromRigid(micro));
                                log.Add($"TLS {i}: micro polish RMSE={micro.Rmse:F4} m");
                            }
                        }
                    }
                }
            }
            // przebuduj world
            world = new PointCloudBuffer { Name = "tls_targets_aligned", ScannerKind = ScannerKind.Tls };
            for (int i = 0; i < stations.Count; i++)
            {
                var xf = poses[i];
                for (int p = 0; p < stations[i].Count; p++)
                {
                    double wx = stations[i].OriginX + stations[i].X[p];
                    double wy = stations[i].OriginY + stations[i].Y[p];
                    double wz = stations[i].OriginZ + stations[i].Z[p];
                    xf.Apply(wx, wy, wz, out double ox, out double oy, out double oz);
                    world.AddWorldPoint(ox, oy, oz, stations[i].Intensity[p], stations[i].R[p], stations[i].G[p], stations[i].B[p],
                    station: (ushort)i);
                }
            }
            world.Trim();
            world.RecalculateBounds();
        }

        // absolutna georef jeśli tarcze mają kontrolę
        SimilarityTransform3D? absolute = null;
        var controlPairs = new List<UmeyamaSimilarity3D.Pair>();
        if (byStation.TryGetValue(0, out var s0))
        {
            foreach (var t in s0.Where(t => t.HasControl))
            {
                controlPairs.Add(new UmeyamaSimilarity3D.Pair(
                    t.ScanX, t.ScanY, t.ScanZ,
                    t.ControlX!.Value, t.ControlY!.Value, t.ControlZ!.Value));
            }
        }
        if (controlPairs.Count >= 3)
        {
            absolute = UmeyamaSimilarity3D.Fit(controlPairs, allowScale: true);
            log.Add("Absolutna georef z tarcz: " + absolute.Value.Summary);
            world = world.CloneTransformed((x, y, z) =>
            {
                absolute.Value.Apply(x, y, z, out double ox, out double oy, out double oz);
                return (ox, oy, oz);
            });
            world.Name = "tls_targets_georef";
            world.ScannerKind = ScannerKind.Tls;
        }

        double meanRmse = rmseN > 0 ? rmseSum / rmseN : double.NaN;
        string rmseText = rmseN > 0 ? meanRmse.ToString("F4") : "FAIL";
        string summary =
            $"TLS tarcze: {stations.Count} stacji, {targets.Count} pomiarów, RMSE≈{rmseText} m" +
            (absolute.HasValue ? $", georef s={absolute.Value.Scale:F8}" : "");
        log.Add(summary);
        PointCloudProgress.Report(progress, summary, 1, "tls-targets");

        return new Result
        {
            AlignedCloud = world,
            StationPoses = trajectory,
            AbsoluteGeoref = absolute,
            MeanTargetRmse = meanRmse,
            Summary = summary,
            LogLines = log,
            StationCount = stations.Count,
            TargetCount = targets.Count
        };
    }

    /// <summary>
    /// Demo: 3 stanowiska TLS z wspólnymi sferami (4 tarcze) + znany offset.
    /// </summary>
    public static (List<PointCloudBuffer> Stations, List<TlsSurveyTarget> Targets) CreateSyntheticTargetDemo()
    {
        var stations = new List<PointCloudBuffer>();
        var targets = new List<TlsSurveyTarget>();
        var rng = new Random(42);

        // wspólne centra tarcz w układzie „świata”
        var worldTargets = new (string Id, double X, double Y, double Z)[]
        {
            ("T1", 2, 1, 1.2),
            ("T2", 8, 1.5, 1.4),
            ("T3", 7, 7, 1.1),
            ("T4", 1.5, 6.5, 1.3)
        };

        for (int s = 0; s < 3; s++)
        {
            double yaw = s * 12.0 * Math.PI / 180.0;
            double c = Math.Cos(yaw), sn = Math.Sin(yaw);
            double tx = s * 2.5, ty = s * 0.8, tz = 0;
            // odwrotność: world → scan: R^T (p - t)
            var cloud = new PointCloudBuffer { Name = $"tls_st{s}", ScannerKind = ScannerKind.Tls };
            // ściany / podłoga
            for (int i = 0; i < 12_000; i++)
            {
                double wx = rng.NextDouble() * 10;
                double wy = rng.NextDouble() * 8;
                double wz = (i % 7 == 0) ? rng.NextDouble() * 3 : (rng.NextDouble() < 0.5 ? 0 : 2.8);
                // do lokalnego układu stacji
                double dx = wx - tx, dy = wy - ty, dz = wz - tz;
                double lx = c * dx + sn * dy;
                double ly = -sn * dx + c * dy;
                cloud.AddWorldPoint(lx, ly, dz, 80 + (float)rng.NextDouble() * 100);
            }
            // dołóż punkty na sferach (wysoka intensywność)
            foreach (var (id, wx, wy, wz) in worldTargets)
            {
                double dx = wx - tx, dy = wy - ty, dz = wz - tz;
                double lx = c * dx + sn * dy;
                double ly = -sn * dx + c * dy;
                double lz = dz;
                targets.Add(new TlsSurveyTarget
                {
                    Id = id,
                    StationIndex = s,
                    StationLabel = $"st{s}",
                    ScanX = lx, ScanY = ly, ScanZ = lz,
                    ControlX = 6_500_000 + wx,
                    ControlY = 5_550_000 + wy,
                    ControlZ = 100 + wz,
                    RadiusMeters = 0.07
                });
                for (int k = 0; k < 80; k++)
                {
                    double ang = rng.NextDouble() * Math.PI * 2;
                    double elev = (rng.NextDouble() - 0.5) * Math.PI;
                    double r = 0.07;
                    cloud.AddWorldPoint(
                        lx + r * Math.Cos(elev) * Math.Cos(ang),
                        ly + r * Math.Cos(elev) * Math.Sin(ang),
                        lz + r * Math.Sin(elev),
                        250, 255, 40, 40);
                }
            }
            cloud.Trim();
            stations.Add(cloud);
        }

        return (stations, targets);
    }

    private static List<UmeyamaSimilarity3D.Pair> MatchTargets(
        List<TlsSurveyTarget> fromStation, List<TlsSurveyTarget> toStation)
    {
        var pairs = new List<UmeyamaSimilarity3D.Pair>();
        var toMap = toStation.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var f in fromStation)
        {
            if (!toMap.TryGetValue(f.Id, out var t)) continue;
            pairs.Add(new UmeyamaSimilarity3D.Pair(f.ScanX, f.ScanY, f.ScanZ, t.ScanX, t.ScanY, t.ScanZ));
        }
        return pairs;
    }

    private static SimilarityTransform3D FromRigid(PointCloudIcp.RigidTransform r)
    {
        double cy = Math.Cos(r.Yaw), sy = Math.Sin(r.Yaw);
        double cp = Math.Cos(r.Pitch), sp = Math.Sin(r.Pitch);
        double cr = Math.Cos(r.Roll), sr = Math.Sin(r.Roll);
        return new SimilarityTransform3D
        {
            Scale = 1,
            Tx = r.Tx, Ty = r.Ty, Tz = r.Tz,
            R00 = cy * cp,
            R01 = cy * sp * sr - sy * cr,
            R02 = cy * sp * cr + sy * sr,
            R10 = sy * cp,
            R11 = sy * sp * sr + cy * cr,
            R12 = sy * sp * cr - cy * sr,
            R20 = -sp,
            R21 = cp * sr,
            R22 = cp * cr,
            Rmse = r.Rmse,
            AllowScale = false
        };
    }

    private static SimilarityTransform3D ComposeSimilarity(SimilarityTransform3D a, SimilarityTransform3D b)
    {
        // p' = a(b(p)) = sa Ra (sb Rb p + tb) + ta
        double s = a.Scale * b.Scale;
        double r00 = a.R00 * b.R00 + a.R01 * b.R10 + a.R02 * b.R20;
        double r01 = a.R00 * b.R01 + a.R01 * b.R11 + a.R02 * b.R21;
        double r02 = a.R00 * b.R02 + a.R01 * b.R12 + a.R02 * b.R22;
        double r10 = a.R10 * b.R00 + a.R11 * b.R10 + a.R12 * b.R20;
        double r11 = a.R10 * b.R01 + a.R11 * b.R11 + a.R12 * b.R21;
        double r12 = a.R10 * b.R02 + a.R11 * b.R12 + a.R12 * b.R22;
        double r20 = a.R20 * b.R00 + a.R21 * b.R10 + a.R22 * b.R20;
        double r21 = a.R20 * b.R01 + a.R21 * b.R11 + a.R22 * b.R21;
        double r22 = a.R20 * b.R02 + a.R21 * b.R12 + a.R22 * b.R22;
        // a(sb·Rb·p + tb) = sa·Ra·(sb·Rb·p) + sa·Ra·tb + ta
        double ttx = a.Scale * (a.R00 * b.Tx + a.R01 * b.Ty + a.R02 * b.Tz) + a.Tx;
        double tty = a.Scale * (a.R10 * b.Tx + a.R11 * b.Ty + a.R12 * b.Tz) + a.Ty;
        double ttz = a.Scale * (a.R20 * b.Tx + a.R21 * b.Ty + a.R22 * b.Tz) + a.Tz;
        return new SimilarityTransform3D
        {
            Scale = s,
            Tx = ttx, Ty = tty, Tz = ttz,
            R00 = r00, R01 = r01, R02 = r02,
            R10 = r10, R11 = r11, R12 = r12,
            R20 = r20, R21 = r21, R22 = r22,
            Rmse = Math.Max(a.Rmse, b.Rmse),
            AllowScale = a.AllowScale || b.AllowScale
        };
    }

    private static PointCloudBuffer TransformStation(PointCloudBuffer src, SimilarityTransform3D xf)
    {
        var dest = src.CloneTransformed((x, y, z) =>
        {
            xf.Apply(x, y, z, out double ox, out double oy, out double oz);
            return (ox, oy, oz);
        });
        dest.ScannerKind = ScannerKind.Tls;
        return dest;
    }
}
