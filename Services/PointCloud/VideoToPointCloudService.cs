using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using SkiaSharp;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// EKSPERYMENTALNE: wideo / 360 → kolorowa chmura (photogrammetry-lite + ray/depth-from-pose).
/// Jakość silnie zależy od jakości poz trajektorii / GNSS. Reużywa VideoFrameSampler + OrbLite / pose MLS.
/// </summary>
public static class VideoToPointCloudService
{
    public sealed record Result
    {
        public required PointCloudBuffer Cloud { get; init; }
        public string Summary { get; init; } = "";
        public bool Experimental { get; init; } = true;
        public IReadOnlyList<string> LogLines { get; init; } = [];
    }

    /// <summary>
    /// Buduje rzadką kolorową chmurę z klatek + trajektorii.
    /// Gdy podano <paramref name="depthProxyCloud"/>, głębokości ray-castowane są z najbliższych punktów proxy (MLS/ALS).
    /// Bez proxy: powłoki na stałych odległościach (eksperymentalne).
    /// </summary>
    public static async Task<Result> BuildAsync(
        IReadOnlyList<TrajectoryPose> trajectory,
        string videoOrFramesPath,
        PointCloudBuffer? depthProxyCloud = null,
        bool sphericalIfPossible = true,
        int maxFrames = 24,
        int raysPerFrame = 4000,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        var log = new List<string>
        {
            "EKSPERYMENTALNE: video/360 → chmura. Jakość zależy od poz (trajektoria / GNSS / IMU)."
        };

        if (trajectory.Count == 0)
        {
            return new Result
            {
                Cloud = new PointCloudBuffer { Name = "video_cloud_empty" },
                Summary = "Brak trajektorii — nie zbudowano chmury.",
                LogLines = log
            };
        }

        PointCloudProgress.Report(progress, "Video→chmura: klatki…", 0.05, "video-cloud");
        var extracted = await VideoFrameSampler.ExtractFramesAsync(videoOrFramesPath, maxFrames, ct).ConfigureAwait(false);
        log.AddRange(extracted.LogLines);
        if (extracted.Frames.Count == 0)
        {
            return new Result
            {
                Cloud = new PointCloudBuffer { Name = "video_cloud_empty" },
                Summary = "Brak klatek (ffmpeg / sekwencja obrazów).",
                LogLines = log
            };
        }

        var cloud = new PointCloudBuffer
        {
            Name = "video_colored_experimental",
            ScannerKind = ScannerKind.Mls,
            SourcePath = videoOrFramesPath
        };
        cloud.EnableTimeChannel();
        cloud.EnableStationChannel();

        double[] depths = depthProxyCloud is null
            ? [2, 4, 8, 16, 32]
            : [];

        try
        {
            for (int fi = 0; fi < extracted.Frames.Count; fi++)
            {
                ct.ThrowIfCancellationRequested();
                double frac = extracted.Frames.Count == 1 ? 0 : fi / (double)(extracted.Frames.Count - 1);
                double t = trajectory[0].Time + (trajectory[^1].Time - trajectory[0].Time) * frac;
                var pose = NearestPose(trajectory, t);
                var bmp = extracted.Frames[fi];
                bool spherical = sphericalIfPossible && bmp.Width >= (int)(bmp.Height * 1.8);

                PointCloudProgress.Report(progress,
                    $"Video→chmura: klatka {fi + 1}/{extracted.Frames.Count}…",
                    0.1 + 0.85 * frac, "video-cloud");

                if (spherical)
                    SampleSpherical(cloud, bmp, pose, (ushort)fi, t, raysPerFrame, depths, depthProxyCloud, ct);
                else
                    SamplePerspective(cloud, bmp, pose, (ushort)fi, t, raysPerFrame, depths, depthProxyCloud, ct);

                // lekki matching między sąsiadami — zagęszczenie sparse (OrbLite) gdy mamy ≥2 klatki
                if (fi > 0 && !spherical)
                {
                    try
                    {
                        await TriangulateSparsePairAsync(
                            cloud, extracted.Frames[fi - 1], extracted.Frames[fi],
                            NearestPose(trajectory, trajectory[0].Time + (trajectory[^1].Time - trajectory[0].Time) * ((fi - 1) / (double)Math.Max(1, extracted.Frames.Count - 1))),
                            pose, (ushort)fi, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        log.Add("OrbLite sparse: " + ex.Message);
                    }
                }
            }
        }
        finally
        {
            foreach (var f in extracted.Frames)
                f.Dispose();
        }

        cloud.Trim();
        cloud.RecalculateBounds();
        string summary =
            $"EKSPERYMENTALNE video→chmura: {cloud.Count:N0} pkt z {extracted.Frames.Count} klatek" +
            (depthProxyCloud is null ? " (głębokość warstwowa)" : " (głębokość z proxy LiDAR)") + ".";
        log.Add(summary);
        PointCloudProgress.Report(progress, summary, 1, "video-cloud");
        return new Result { Cloud = cloud, Summary = summary, LogLines = log };
    }

    private static void SampleSpherical(
        PointCloudBuffer cloud, SKBitmap bmp, TrajectoryPose pose, ushort station, double time,
        int rays, double[] depths, PointCloudBuffer? proxy, CancellationToken ct)
    {
        int w = bmp.Width, h = bmp.Height;
        int nU = Math.Max(8, (int)Math.Sqrt(rays * 2.0));
        int nV = Math.Max(4, rays / nU);
        for (int iv = 0; iv < nV; iv++)
        for (int iu = 0; iu < nU; iu++)
        {
            ct.ThrowIfCancellationRequested();
            double u = (iu + 0.5) / nU;
            double v = (iv + 0.5) / nV;
            int px = Math.Clamp((int)(u * (w - 1)), 0, w - 1);
            int py = Math.Clamp((int)(v * (h - 1)), 0, h - 1);
            var c = bmp.GetPixel(px, py);
            if (c.Alpha < 8) continue;

            double yaw = (u - 0.5) * 2 * Math.PI;
            double pitch = (0.5 - v) * Math.PI;
            double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
            double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
            // local camera forward (z) with yaw/pitch; combine with pose
            double lx = sy * cp;
            double ly = sp;
            double lz = cy * cp;
            pose.TransformPoint(lx, ly, lz, out double dirX, out double dirY, out double dirZ);
            dirX -= pose.X; dirY -= pose.Y; dirZ -= pose.Z;
            EmitAlongRay(cloud, pose, dirX, dirY, dirZ, c.Red, c.Green, c.Blue, station, time, depths, proxy);
        }
    }

    private static void SamplePerspective(
        PointCloudBuffer cloud, SKBitmap bmp, TrajectoryPose pose, ushort station, double time,
        int rays, double[] depths, PointCloudBuffer? proxy, CancellationToken ct)
    {
        int w = bmp.Width, h = bmp.Height;
        double f = Math.Max(w, h) * 0.95;
        int side = Math.Max(8, (int)Math.Sqrt(rays));
        for (int iy = 0; iy < side; iy++)
        for (int ix = 0; ix < side; ix++)
        {
            ct.ThrowIfCancellationRequested();
            double u = (ix + 0.5) / side;
            double v = (iy + 0.5) / side;
            int px = Math.Clamp((int)(u * (w - 1)), 0, w - 1);
            int py = Math.Clamp((int)(v * (h - 1)), 0, h - 1);
            var c = bmp.GetPixel(px, py);
            double x = (px - (w - 1) * 0.5) / f;
            double y = -(py - (h - 1) * 0.5) / f;
            double z = 1.0;
            double len = Math.Sqrt(x * x + y * y + z * z);
            x /= len; y /= len; z /= len;
            pose.TransformPoint(x, y, z, out double dirX, out double dirY, out double dirZ);
            dirX -= pose.X; dirY -= pose.Y; dirZ -= pose.Z;
            EmitAlongRay(cloud, pose, dirX, dirY, dirZ, c.Red, c.Green, c.Blue, station, time, depths, proxy);
        }
    }

    private static void EmitAlongRay(
        PointCloudBuffer cloud, TrajectoryPose pose,
        double dirX, double dirY, double dirZ,
        byte r, byte g, byte b, ushort station, double time,
        double[] depths, PointCloudBuffer? proxy)
    {
        double len = Math.Sqrt(dirX * dirX + dirY * dirY + dirZ * dirZ);
        if (len < 1e-9) return;
        dirX /= len; dirY /= len; dirZ /= len;

        if (proxy is { Count: > 0 })
        {
            // najbliższy punkt proxy w stożku ~8° wokół promienia (próbkowanie)
            double best = double.PositiveInfinity;
            double bx = 0, by = 0, bz = 0;
            int step = Math.Max(1, proxy.Count / 8000);
            for (int i = 0; i < proxy.Count; i += step)
            {
                double px = proxy.OriginX + proxy.X[i] - pose.X;
                double py = proxy.OriginY + proxy.Y[i] - pose.Y;
                double pz = proxy.OriginZ + proxy.Z[i] - pose.Z;
                double depth = px * dirX + py * dirY + pz * dirZ;
                if (depth < 0.5 || depth > 120) continue;
                double ox = px - dirX * depth, oy = py - dirY * depth, oz = pz - dirZ * depth;
                double lat2 = ox * ox + oy * oy + oz * oz;
                if (lat2 > best || lat2 > (0.15 * depth) * (0.15 * depth)) continue;
                best = lat2;
                bx = pose.X + dirX * depth;
                by = pose.Y + dirY * depth;
                bz = pose.Z + dirZ * depth;
            }
            if (best < double.PositiveInfinity)
            {
                cloud.AddWorldPoint(bx, by, bz, 120, r, g, b, time, station: station);
            }
            return;
        }

        foreach (double d in depths)
        {
            cloud.AddWorldPoint(
                pose.X + dirX * d,
                pose.Y + dirY * d,
                pose.Z + dirZ * d,
                100, r, g, b, time, station: station);
        }
    }

    private static async Task TriangulateSparsePairAsync(
        PointCloudBuffer cloud,
        SKBitmap a, SKBitmap b,
        TrajectoryPose poseA, TrajectoryPose poseB,
        ushort station,
        CancellationToken ct)
    {
        // OrbLite na downscale — triangulacja mid-point (photogrammetry-lite)
        string tmpA = Path.Combine(Path.GetTempPath(), "GeoAPP", Guid.NewGuid().ToString("N") + "a.png");
        string tmpB = Path.Combine(Path.GetTempPath(), "GeoAPP", Guid.NewGuid().ToString("N") + "b.png");
        Directory.CreateDirectory(Path.GetDirectoryName(tmpA)!);
        try
        {
            await Task.Run(() =>
            {
                using var ia = SKImage.FromBitmap(a);
                using var ib = SKImage.FromBitmap(b);
                using var da = ia.Encode(SKEncodedImageFormat.Png, 80);
                using var db = ib.Encode(SKEncodedImageFormat.Png, 80);
                File.WriteAllBytes(tmpA, da.ToArray());
                File.WriteAllBytes(tmpB, db.ToArray());
            }, ct).ConfigureAwait(false);

            var ga = await ImageGrayDecoder.LoadDownscaledAsync(tmpA, 480, ct).ConfigureAwait(false);
            var gb = await ImageGrayDecoder.LoadDownscaledAsync(tmpB, 480, ct).ConfigureAwait(false);
            var fa = OrbLiteFeatures.Extract(ga, 600);
            var fb = OrbLiteFeatures.Extract(gb, 600);
            var matches = OrbLiteFeatures.Match(fa, fb);
            if (matches.Count > 200)
                matches = matches.GetRange(0, 200);
            double fA = Math.Max(ga.Width, ga.Height) * 0.95;
            double fB = Math.Max(gb.Width, gb.Height) * 0.95;
            foreach (var (ia, ib, _) in matches)
            {
                ct.ThrowIfCancellationRequested();
                var pa = fa.Points[ia];
                var pb = fb.Points[ib];
                // rays in camera, then world via pose
                double ax = (pa.X - ga.Width * 0.5) / fA;
                double ay = -(pa.Y - ga.Height * 0.5) / fA;
                double bx = (pb.X - gb.Width * 0.5) / fB;
                double by = -(pb.Y - gb.Height * 0.5) / fB;
                poseA.TransformPoint(ax, ay, 1, out double dax, out double day, out double daz);
                poseB.TransformPoint(bx, by, 1, out double dbx, out double dby, out double dbz);
                dax -= poseA.X; day -= poseA.Y; daz -= poseA.Z;
                dbx -= poseB.X; dby -= poseB.Y; dbz -= poseB.Z;
                // mid-point triangulation lite
                double midX = (poseA.X + poseB.X) * 0.5;
                double midY = (poseA.Y + poseB.Y) * 0.5;
                double midZ = (poseA.Z + poseB.Z) * 0.5;
                double depth = Math.Max(1.0, Math.Sqrt(
                    (poseA.X - poseB.X) * (poseA.X - poseB.X) +
                    (poseA.Y - poseB.Y) * (poseA.Y - poseB.Y)) * 2.5);
                double nx = midX + (dax + dbx) * 0.5 * depth;
                double ny = midY + (day + dby) * 0.5 * depth;
                double nz = midZ + (daz + dbz) * 0.5 * depth;
                int sx = Math.Clamp((int)(pa.X * fa.ScaleToFull), 0, a.Width - 1);
                int sy = Math.Clamp((int)(pa.Y * fa.ScaleToFull), 0, a.Height - 1);
                var col = a.GetPixel(sx, sy);
                cloud.AddWorldPoint(nx, ny, nz, 80, col.Red, col.Green, col.Blue, poseA.Time, station: station);
            }
        }
        finally
        {
            try { File.Delete(tmpA); } catch { /* ignore */ }
            try { File.Delete(tmpB); } catch { /* ignore */ }
        }
    }

    private static TrajectoryPose NearestPose(IReadOnlyList<TrajectoryPose> traj, double time)
    {
        int best = 0;
        double bestD = double.PositiveInfinity;
        for (int i = 0; i < traj.Count; i++)
        {
            double d = Math.Abs(traj[i].Time - time);
            if (d < bestD) { bestD = d; best = i; }
        }
        return traj[best];
    }
}
