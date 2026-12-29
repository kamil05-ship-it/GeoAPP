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
            int refIndex = 0;
            if (i > 1 && byStation.TryGetValue(i - 1, out var prevTargets))
            {
                var localPairs = MatchTargets(stTargets, prevTargets);
                if (localPairs.Count > pairs.Count)
                {
                    pairs = localPairs;
                    refIndex = i - 1;
                }
            }
            if (pairs.Count == 0)
            {
                log.Add($"TLS {i}: brak wspólnej tarczy — identity.");
                poses[i] = poses[0];
                trajectory.Add(poses[i].ToApproximatePose($"tls_tgt_{i}_weak"));
                continue;
            }

            var xf = FitSharedTargets(pairs);
            poses[i] = refIndex == 0 ? xf : ComposeSimilarity(poses[refIndex], xf);
            rmseSum += xf.Rmse;
            rmseN++;
            string how = pairs.Count >= 3 ? "rigid" : pairs.Count == 2 ? "oś 2 tarcz" : "przesunięcie 1 tarczy";
            string dest = refIndex == 0 ? "anchor" : "prev";
            log.Add($"TLS {i}: tarcze→{dest} {how} RMSE={xf.Rmse:F4} m, n={pairs.Count}");
            trajectory.Add(poses[i].ToApproximatePose($"tls_tgt_{i}"));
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
        int maxShared = 0;
        for (int a = 0; a < stations.Count; a++)
        for (int b = a + 1; b < stations.Count; b++)
        {
            if (!byStation.TryGetValue(a, out var ta) || !byStation.TryGetValue(b, out var tb)) continue;
            maxShared = Math.Max(maxShared, MatchTargets(tb, ta).Count);
        }
        string sharedNote = maxShared >= 3
            ? ""
            : $", max wspólnych tarcz={maxShared} (rigid 3D wymaga 3)";
        string summary =
            $"TLS tarcze: {stations.Count} stacji, {targets.Count} pomiarów, RMSE≈{rmseText} m{sharedNote}" +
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

    /// <summary>
    /// ≥3 wspólne tarcze: rigid Umeyama. 2: oś między tarczami, roll z +Z.
    /// 1: samo przesunięcie. ICP polish domyka pozostałe stopnie swobody.
    /// </summary>
    private static SimilarityTransform3D FitSharedTargets(List<UmeyamaSimilarity3D.Pair> pairs)
    {
        if (pairs.Count >= 3)
            return UmeyamaSimilarity3D.Fit(pairs, allowScale: false);
        if (pairs.Count == 2)
            return AlignTwoTargets(pairs[0], pairs[1]);
        var p = pairs[0];
        return new SimilarityTransform3D
        {
            Scale = 1,
            Tx = p.Tx - p.Sx, Ty = p.Ty - p.Sy, Tz = p.Tz - p.Sz,
            R00 = 1, R11 = 1, R22 = 1,
            Rmse = 0, PairCount = 1, AllowScale = false
        };
    }

    private static SimilarityTransform3D AlignTwoTargets(UmeyamaSimilarity3D.Pair a, UmeyamaSimilarity3D.Pair b)
    {
        BuildBasis(b.Sx - a.Sx, b.Sy - a.Sy, b.Sz - a.Sz, out var s);
        BuildBasis(b.Tx - a.Tx, b.Ty - a.Ty, b.Tz - a.Tz, out var d);
        // R = D * S^T
        double r00 = d[0] * s[0] + d[1] * s[1] + d[2] * s[2];
        double r01 = d[0] * s[3] + d[1] * s[4] + d[2] * s[5];
        double r02 = d[0] * s[6] + d[1] * s[7] + d[2] * s[8];
        double r10 = d[3] * s[0] + d[4] * s[1] + d[5] * s[2];
        double r11 = d[3] * s[3] + d[4] * s[4] + d[5] * s[5];
        double r12 = d[3] * s[6] + d[4] * s[7] + d[5] * s[8];
        double r20 = d[6] * s[0] + d[7] * s[1] + d[8] * s[2];
        double r21 = d[6] * s[3] + d[7] * s[4] + d[8] * s[5];
        double r22 = d[6] * s[6] + d[7] * s[7] + d[8] * s[8];
        double tx = a.Tx - (r00 * a.Sx + r01 * a.Sy + r02 * a.Sz);
        double ty = a.Ty - (r10 * a.Sx + r11 * a.Sy + r12 * a.Sz);
        double tz = a.Tz - (r20 * a.Sx + r21 * a.Sy + r22 * a.Sz);
        double e0 = Dist(r00 * a.Sx + r01 * a.Sy + r02 * a.Sz + tx, r10 * a.Sx + r11 * a.Sy + r12 * a.Sz + ty, r20 * a.Sx + r21 * a.Sy + r22 * a.Sz + tz, a.Tx, a.Ty, a.Tz);
        double e1 = Dist(r00 * b.Sx + r01 * b.Sy + r02 * b.Sz + tx, r10 * b.Sx + r11 * b.Sy + r12 * b.Sz + ty, r20 * b.Sx + r21 * b.Sy + r22 * b.Sz + tz, b.Tx, b.Ty, b.Tz);
        return new SimilarityTransform3D
        {
            Scale = 1, Tx = tx, Ty = ty, Tz = tz,
            R00 = r00, R01 = r01, R02 = r02,
            R10 = r10, R11 = r11, R12 = r12,
            R20 = r20, R21 = r21, R22 = r22,
            Rmse = 0.5 * (e0 + e1), PairCount = 2, AllowScale = false
        };
    }

    private static void BuildBasis(double vx, double vy, double vz, out double[] m)
    {
        double len = Math.Sqrt(vx * vx + vy * vy + vz * vz);
        if (len < 1e-9) { vx = 1; vy = 0; vz = 0; len = 1; }
        vx /= len; vy /= len; vz /= len;
        // e3 = e1 × Z, or e1 × X if the baseline is vertical
        double cx = vy * 1 - vz * 0;
        double cy = vz * 0 - vx * 1;
        double cz = vx * 0 - vy * 0;
        double cl = Math.Sqrt(cx * cx + cy * cy + cz * cz);
        if (cl < 1e-8)
        {
            cx = vy * 0 - vz * 0;
            cy = vz * 1 - vx * 0;
            cz = vx * 0 - vy * 1;
            cl = Math.Sqrt(cx * cx + cy * cy + cz * cz);
        }
        cx /= cl; cy /= cl; cz /= cl;
        // e2 = e3 × e1
        double bx = cy * vz - cz * vy;
        double by = cz * vx - cx * vz;
        double bz = cx * vy - cy * vx;
        m = [vx, bx, cx, vy, by, cy, vz, bz, cz];
    }

    private static double Dist(double x, double y, double z, double x2, double y2, double z2)
    {
        double dx = x - x2, dy = y - y2, dz = z - z2;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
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
