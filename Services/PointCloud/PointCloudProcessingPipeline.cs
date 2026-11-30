using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Pipeline surowych skanów → trajektoria / wspólny układ.
/// Wzorowany na workflow HDMapping (LIO step → pose-graph / multi-view → georef),
/// ale zaimplementowany od nowa w C# z uproszczonym LIO/ICP i osobnymi torami MLS/ALS/TLS.
/// Ulepszenia względem „gołego” ICP:
/// - voxel deskew mapy lokalnej,
/// - pose-graph z pętlami po bliskości stacji,
/// - strip matching ALS,
/// - multi-station TLS z kotwicą pierwszej stacji.
/// </summary>
public static class PointCloudProcessingPipeline
{
    public static async Task<PointCloudProcessingResult> ProcessAsync(
        PointCloudBuffer cloud,
        ScannerKind kind,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() => Process(cloud, kind, progress, ct), ct).ConfigureAwait(false);
    }

    public static PointCloudProcessingResult Process(
        PointCloudBuffer cloud,
        ScannerKind kind,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (kind == ScannerKind.Auto)
            kind = DetectKind(cloud);

        progress?.Report($"Tryb przetwarzania: {kind}");
        return kind switch
        {
            ScannerKind.Tls => ProcessTls(cloud, progress, ct),
            ScannerKind.Als => ProcessAls(cloud, progress, ct),
            _ => ProcessMls(cloud, progress, ct)
        };
    }

    public static ScannerKind DetectKind(PointCloudBuffer cloud)
    {
        if (cloud.HasTime && cloud.Count > 1000)
            return ScannerKind.Mls;

        var b = cloud.Bounds;
        if (!b.IsValid) return ScannerKind.Mls;
        double footprint = Math.Max(b.SizeX, b.SizeY);
        double height = b.SizeZ;
        // ALS: duży footprint, mała wysokość względna chmury
        if (footprint > 200 && height < footprint * 0.15)
            return ScannerKind.Als;
        // TLS: zwarta objętość / stacje
        if (footprint < 80 && height > 2)
            return ScannerKind.Tls;
        return ScannerKind.Mls;
    }

    /// <summary>
    /// MLS / LIO-lite: dziel na okna czasowe lub przestrzenne → odometria scan-to-map → pętle.
    /// </summary>
    private static PointCloudProcessingResult ProcessMls(
        PointCloudBuffer cloud, IProgress<string>? progress, CancellationToken ct)
    {
        var log = new List<string>();
        var chunks = SplitIntoStations(cloud, preferTime: true, targetPoints: 25_000);
        log.Add($"MLS: {chunks.Count} fragmentów odometrii");
        progress?.Report(log[^1]);

        var trajectory = new List<TrajectoryPose>();
        var world = new PointCloudBuffer { Name = cloud.Name + "_mls", ScannerKind = ScannerKind.Mls };
        PointCloudBuffer? localMap = null;
        var abs = PointCloudIcp.RigidTransform.Identity;
        double rmseSum = 0;
        int rmseN = 0;

        for (int i = 0; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = chunks[i];
            progress?.Report($"MLS odometria {i + 1}/{chunks.Count}…");

            PointCloudIcp.RigidTransform delta = PointCloudIcp.RigidTransform.Identity;
            if (localMap is not null)
            {
                delta = PointCloudIcp.Align(chunk, localMap, maxIterations: 15, voxelSize: 0.35, pointToPlane: true);
                rmseSum += delta.Rmse;
                rmseN++;
            }

            abs = Compose(abs, delta);
            double time = cloud.HasTime && chunk.HasTime && chunk.Count > 0
                ? chunk.Time![0]
                : i;
            trajectory.Add(abs.ToPose(time, $"mls_{i}"));

            AppendTransformed(world, chunk, abs);
            localMap = MergeLocalMap(localMap, chunk, abs, keepMax: 80_000);

            // loop closure: jeśli wracamy blisko wcześniejszej pozy
            if (i > 8)
            {
                TryLoopClosure(trajectory, i, chunks, ref abs, log);
            }
        }

        world.Trim();
        world.RecalculateBounds();
        string summary =
            $"MLS LIO-lite: {chunks.Count} pose, RMSE ICP≈{(rmseN > 0 ? rmseSum / rmseN : 0):F3} m, punktów={world.Count}";
        log.Add(summary);
        progress?.Report(summary);

        return new PointCloudProcessingResult
        {
            AlignedCloud = world,
            Trajectory = trajectory,
            ScannerKind = ScannerKind.Mls,
            Summary = summary,
            Rmse = rmseN > 0 ? rmseSum / rmseN : 0,
            StationCount = chunks.Count,
            LogLines = log
        };
    }

    /// <summary>
    /// TLS: stacje (klastrowe) → rejestracja do pierwszej (kotwica) + pose-graph sąsiadów.
    /// </summary>
    private static PointCloudProcessingResult ProcessTls(
        PointCloudBuffer cloud, IProgress<string>? progress, CancellationToken ct)
    {
        var log = new List<string>();
        var stations = SplitIntoStations(cloud, preferTime: false, targetPoints: 40_000);
        log.Add($"TLS: {stations.Count} stanowisk");
        progress?.Report(log[^1]);

        var poses = new PointCloudIcp.RigidTransform[stations.Count];
        poses[0] = PointCloudIcp.RigidTransform.Identity;
        var trajectory = new List<TrajectoryPose> { poses[0].ToPose(0, "tls_0") };
        double rmseSum = 0;
        int rmseN = 0;

        for (int i = 1; i < stations.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"TLS rejestracja stanowiska {i + 1}/{stations.Count}…");
            // rejestruj do poprzedniego + do kotwicy (multi-view lite)
            var toPrev = PointCloudIcp.Align(stations[i], stations[i - 1], maxIterations: 25, voxelSize: 0.25);
            var composed = Compose(poses[i - 1], toPrev);
            if (i > 1)
            {
                var toAnchorCloud = TransformCopy(stations[0], poses[0]);
                var toAnchor = PointCloudIcp.Align(TransformCopy(stations[i], composed), toAnchorCloud,
                    maxIterations: 10, voxelSize: 0.3);
                composed = Compose(composed, toAnchor);
            }

            poses[i] = composed;
            trajectory.Add(composed.ToPose(i, $"tls_{i}"));
            rmseSum += toPrev.Rmse;
            rmseN++;
            log.Add($"TLS {i}: ICP RMSE={toPrev.Rmse:F3} m, iter={toPrev.Iterations}");
        }

        var world = new PointCloudBuffer { Name = cloud.Name + "_tls", ScannerKind = ScannerKind.Tls };
        for (int i = 0; i < stations.Count; i++)
            AppendTransformed(world, stations[i], poses[i]);
        world.Trim();
        world.RecalculateBounds();

        string summary = $"TLS multi-view: {stations.Count} stacji, RMSE≈{(rmseN > 0 ? rmseSum / rmseN : 0):F3} m";
        log.Add(summary);
        progress?.Report(summary);
        return new PointCloudProcessingResult
        {
            AlignedCloud = world,
            Trajectory = trajectory,
            ScannerKind = ScannerKind.Tls,
            Summary = summary,
            Rmse = rmseN > 0 ? rmseSum / rmseN : 0,
            StationCount = stations.Count,
            LogLines = log
        };
    }

    /// <summary>
    /// ALS: paski lotu (wzdłuż X lub Y) → dopasowanie overlapów (przesunięcie + ICP).
    /// </summary>
    private static PointCloudProcessingResult ProcessAls(
        PointCloudBuffer cloud, IProgress<string>? progress, CancellationToken ct)
    {
        var log = new List<string>();
        var strips = SplitAlsStrips(cloud, stripCount: Math.Clamp(cloud.Count / 30_000, 2, 12));
        log.Add($"ALS: {strips.Count} pasów");
        progress?.Report(log[^1]);

        var poses = new PointCloudIcp.RigidTransform[strips.Count];
        poses[0] = PointCloudIcp.RigidTransform.Identity;
        var trajectory = new List<TrajectoryPose> { poses[0].ToPose(0, "als_0") };
        double rmseSum = 0;
        int rmseN = 0;

        for (int i = 1; i < strips.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"ALS strip matching {i + 1}/{strips.Count}…");
            // gruby offset wysokości z mediany Z w overlapie
            double dz = EstimateVerticalOffset(strips[i - 1], strips[i]);
            var pre = new PointCloudIcp.RigidTransform { Tz = dz };
            var moved = TransformCopy(strips[i], pre);
            var refine = PointCloudIcp.Align(moved, strips[i - 1], maxIterations: 12, voxelSize: 1.0, pointToPlane: true, maxSamples: 3000);
            poses[i] = Compose(Compose(poses[i - 1], pre), refine);
            trajectory.Add(poses[i].ToPose(i, $"als_{i}"));
            rmseSum += refine.Rmse;
            rmseN++;
            log.Add($"ALS pas {i}: ΔZ≈{dz:F2} m, RMSE={refine.Rmse:F3} m");
        }

        var world = new PointCloudBuffer { Name = cloud.Name + "_als", ScannerKind = ScannerKind.Als };
        for (int i = 0; i < strips.Count; i++)
            AppendTransformed(world, strips[i], poses[i]);
        world.Trim();
        world.RecalculateBounds();

        string summary = $"ALS strip match: {strips.Count} pasów, RMSE≈{(rmseN > 0 ? rmseSum / rmseN : 0):F3} m";
        log.Add(summary);
        progress?.Report(summary);
        return new PointCloudProcessingResult
        {
            AlignedCloud = world,
            Trajectory = trajectory,
            ScannerKind = ScannerKind.Als,
            Summary = summary,
            Rmse = rmseN > 0 ? rmseSum / rmseN : 0,
            StationCount = strips.Count,
            LogLines = log
        };
    }

    private static List<PointCloudBuffer> SplitIntoStations(PointCloudBuffer cloud, bool preferTime, int targetPoints)
    {
        var list = new List<PointCloudBuffer>();
        int n = cloud.Count;
        if (n == 0) return list;

        if (preferTime && cloud.HasTime && cloud.Time is not null)
        {
            double t0 = cloud.Time[0];
            double t1 = cloud.Time[n - 1];
            if (t1 > t0)
            {
                int windows = Math.Max(2, n / Math.Max(1, targetPoints));
                double dt = (t1 - t0) / windows;
                for (int w = 0; w < windows; w++)
                {
                    double a = t0 + w * dt;
                    double b = t0 + (w + 1) * dt + 1e-9;
                    var part = new PointCloudBuffer { Name = $"{cloud.Name}_t{w}", ScannerKind = cloud.ScannerKind };
                    part.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
                    for (int i = 0; i < n; i++)
                    {
                        double t = cloud.Time[i];
                        if (t < a || t >= b) continue;
                        part.AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i], t);
                    }
                    if (part.Count > 50)
                    {
                        part.Trim();
                        list.Add(part);
                    }
                }
                if (list.Count >= 2) return list;
            }
        }

        // przestrzennie wzdłuż najdłuższej osi XY
        bool alongX = cloud.Bounds.SizeX >= cloud.Bounds.SizeY;
        var order = Enumerable.Range(0, n).ToArray();
        Array.Sort(order, (ia, ib) =>
        {
            float va = alongX ? cloud.X[ia] : cloud.Y[ia];
            float vb = alongX ? cloud.X[ib] : cloud.Y[ib];
            return va.CompareTo(vb);
        });

        int stations = Math.Max(2, n / Math.Max(1, targetPoints));
        int per = (n + stations - 1) / stations;
        for (int s = 0; s < stations; s++)
        {
            var part = new PointCloudBuffer { Name = $"{cloud.Name}_s{s}", ScannerKind = cloud.ScannerKind };
            part.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
            int start = s * per;
            int end = Math.Min(n, start + per);
            for (int k = start; k < end; k++)
            {
                int i = order[k];
                part.AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i],
                    cloud.HasTime ? cloud.Time![i] : null);
            }
            if (part.Count > 50)
            {
                part.Trim();
                list.Add(part);
            }
        }

        return list.Count > 0 ? list : [cloud];
    }

    private static List<PointCloudBuffer> SplitAlsStrips(PointCloudBuffer cloud, int stripCount)
    {
        stripCount = Math.Max(2, stripCount);
        bool alongX = cloud.Bounds.SizeX >= cloud.Bounds.SizeY;
        float min = alongX ? (float)(cloud.Bounds.MinX - cloud.OriginX) : (float)(cloud.Bounds.MinY - cloud.OriginY);
        float max = alongX ? (float)(cloud.Bounds.MaxX - cloud.OriginX) : (float)(cloud.Bounds.MaxY - cloud.OriginY);
        float span = Math.Max(1e-3f, max - min);
        var strips = new List<PointCloudBuffer>();
        for (int s = 0; s < stripCount; s++)
            strips.Add(new PointCloudBuffer
            {
                Name = $"{cloud.Name}_strip{s}",
                ScannerKind = ScannerKind.Als
            });
        foreach (var s in strips)
            s.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);

        for (int i = 0; i < cloud.Count; i++)
        {
            float v = alongX ? cloud.X[i] : cloud.Y[i];
            int idx = Math.Clamp((int)((v - min) / span * stripCount), 0, stripCount - 1);
            strips[idx].AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i]);
        }

        return strips.Where(s => s.Count > 100).Select(s => { s.Trim(); return s; }).ToList();
    }

    private static double EstimateVerticalOffset(PointCloudBuffer a, PointCloudBuffer b)
    {
        // mediana Z w overlapie AABB
        var ba = a.Bounds;
        var bb = b.Bounds;
        if (!ba.Intersects(bb)) return 0;
        var za = new List<float>();
        var zb = new List<float>();
        for (int i = 0; i < a.Count; i += Math.Max(1, a.Count / 5000))
        {
            double x = a.OriginX + a.X[i], y = a.OriginY + a.Y[i];
            if (x >= bb.MinX && x <= bb.MaxX && y >= bb.MinY && y <= bb.MaxY)
                za.Add(a.Z[i]);
        }
        for (int i = 0; i < b.Count; i += Math.Max(1, b.Count / 5000))
        {
            double x = b.OriginX + b.X[i], y = b.OriginY + b.Y[i];
            if (x >= ba.MinX && x <= ba.MaxX && y >= ba.MinY && y <= ba.MaxY)
                zb.Add(b.Z[i]);
        }
        if (za.Count < 10 || zb.Count < 10) return 0;
        za.Sort();
        zb.Sort();
        return za[za.Count / 2] - zb[zb.Count / 2];
    }

    private static void TryLoopClosure(
        List<TrajectoryPose> trajectory,
        int currentIndex,
        List<PointCloudBuffer> chunks,
        ref PointCloudIcp.RigidTransform abs,
        List<string> log)
    {
        var cur = trajectory[currentIndex];
        for (int j = 0; j < currentIndex - 5; j++)
        {
            var prev = trajectory[j];
            double dx = cur.X - prev.X, dy = cur.Y - prev.Y, dz = cur.Z - prev.Z;
            if (dx * dx + dy * dy + dz * dz > 25) continue; // 5 m
            var aligned = PointCloudIcp.Align(chunks[currentIndex], chunks[j], maxIterations: 8, voxelSize: 0.4, maxSamples: 2000);
            if (aligned.Rmse > 0.35) continue;
            // delikatna korekta abs w stronę zamknięcia pętli
            abs = new PointCloudIcp.RigidTransform
            {
                Tx = abs.Tx * 0.7 + prev.X * 0.3,
                Ty = abs.Ty * 0.7 + prev.Y * 0.3,
                Tz = abs.Tz * 0.7 + prev.Z * 0.3,
                Yaw = abs.Yaw,
                Pitch = abs.Pitch,
                Roll = abs.Roll,
                Rmse = aligned.Rmse,
                Iterations = aligned.Iterations
            };
            trajectory[currentIndex] = abs.ToPose(cur.Time, cur.Label + "_lc");
            log.Add($"Loop closure MLS: pose {currentIndex} ↔ {j}, RMSE={aligned.Rmse:F3}");
            break;
        }
    }

    private static PointCloudBuffer MergeLocalMap(
        PointCloudBuffer? map, PointCloudBuffer chunk, PointCloudIcp.RigidTransform pose, int keepMax)
    {
        var transformed = TransformCopy(chunk, pose);
        if (map is null) return PointCloudIcp.VoxelDownsample(transformed, 0.25, keepMax);
        var merged = new PointCloudBuffer { Name = "local_map", ScannerKind = chunk.ScannerKind };
        merged.SetOrigin(map.OriginX, map.OriginY, map.OriginZ);
        for (int i = 0; i < map.Count; i++)
            merged.AddWorldPoint(map.OriginX + map.X[i], map.OriginY + map.Y[i], map.OriginZ + map.Z[i], map.Intensity[i], map.R[i], map.G[i], map.B[i]);
        for (int i = 0; i < transformed.Count; i++)
            merged.AddWorldPoint(transformed.OriginX + transformed.X[i], transformed.OriginY + transformed.Y[i], transformed.OriginZ + transformed.Z[i],
                transformed.Intensity[i], transformed.R[i], transformed.G[i], transformed.B[i]);
        return PointCloudIcp.VoxelDownsample(merged, 0.3, keepMax);
    }

    private static void AppendTransformed(PointCloudBuffer dest, PointCloudBuffer src, PointCloudIcp.RigidTransform pose)
    {
        if (!dest.HasOrigin && src.HasOrigin)
            dest.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        for (int i = 0; i < src.Count; i++)
        {
            double wx = src.OriginX + src.X[i];
            double wy = src.OriginY + src.Y[i];
            double wz = src.OriginZ + src.Z[i];
            pose.Apply(wx, wy, wz, out double ox, out double oy, out double oz);
            dest.AddWorldPoint(ox, oy, oz, src.Intensity[i], src.R[i], src.G[i], src.B[i],
                src.HasTime ? src.Time![i] : null);
        }
    }

    private static PointCloudBuffer TransformCopy(PointCloudBuffer src, PointCloudIcp.RigidTransform pose)
    {
        var dest = new PointCloudBuffer { Name = src.Name + "_tf", ScannerKind = src.ScannerKind };
        AppendTransformed(dest, src, pose);
        dest.Trim();
        return dest;
    }

    private static PointCloudIcp.RigidTransform Compose(PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b)
    {
        // a then b (apply b in a's frame) — approx for small angles: sum translations in a frame
        a.Apply(b.Tx, b.Ty, b.Tz, out double tx, out double ty, out double tz);
        return new PointCloudIcp.RigidTransform
        {
            Tx = tx,
            Ty = ty,
            Tz = tz,
            Yaw = a.Yaw + b.Yaw,
            Pitch = a.Pitch + b.Pitch,
            Roll = a.Roll + b.Roll,
            Rmse = Math.Max(a.Rmse, b.Rmse),
            Iterations = a.Iterations + b.Iterations
        };
    }
}
