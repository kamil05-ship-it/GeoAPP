using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using SkiaSharp;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Koloryzacja RGB chmury ze zdjęć / orto / panoram 360 / klatek wideo.
/// Współdzielona między Skanery / Modelowanie / Drony — zapisuje R/G/B w SoA (brak silosu 2D/3D).
/// </summary>
public static class PointCloudRgbColorizer
{
    public sealed record ColorizeResult
    {
        public required PointCloudBuffer Cloud { get; init; }
        public int ColoredPoints { get; init; }
        public int SkippedPoints { get; init; }
        public string Summary { get; init; } = "";
        public string Mode { get; init; } = "";
        public bool UsedManualOrientation { get; init; }
        public IReadOnlyList<string> LogLines { get; init; } = [];
    }

    public sealed class ManualOrientation
    {
        public double YawRad { get; init; }
        public double PitchRad { get; init; }
        public double RollRad { get; init; }
        public double? CameraX { get; init; }
        public double? CameraY { get; init; }
        public double? CameraZ { get; init; }
    }

    /// <summary>ALS: rzut ortogonalny / nadir z orto lub zdjęć z GNSS na chmurę.</summary>
    public static async Task<ColorizeResult> ColorizeAlsFromImageryAsync(
        PointCloudBuffer cloud,
        IReadOnlyList<string> imagePaths,
        IReadOnlyList<DronePhoto>? photos = null,
        double? orthoMinX = null, double? orthoMinY = null, double? orthoMaxX = null, double? orthoMaxY = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        var log = new List<string>();
        if (imagePaths.Count == 0)
            return Fail(cloud, "ALS RGB: brak plików obrazów.", log);

        PointCloudProgress.Report(progress, "ALS RGB: ładowanie obrazów…", 0.05, "rgb-als");
        // Preferuj pojedyncze orto z podanym zasięgiem XY
        if (imagePaths.Count == 1 && orthoMinX is not null && orthoMinY is not null &&
            orthoMaxX is not null && orthoMaxY is not null)
        {
            using var bmp = await LoadBitmapAsync(imagePaths[0], ct).ConfigureAwait(false);
            var r = ColorizeOrtho(cloud, bmp, orthoMinX.Value, orthoMinY.Value, orthoMaxX.Value, orthoMaxY.Value, ct);
            log.Add(r.Summary);
            PointCloudProgress.Report(progress, r.Summary, 1, "rgb-als");
            return r with { Mode = "ALS-orto", LogLines = log };
        }

        // Zdjęcia nadir z GNSS — najbliższe zdjęcie + prosty rzut pinhole/nadir
        var cams = BuildNadirCameras(imagePaths, photos, cloud, log);
        if (cams.Count == 0)
        {
            // fallback: rozciągnij pierwsze zdjęcie na bbox chmury (XY)
            using var bmp = await LoadBitmapAsync(imagePaths[0], ct).ConfigureAwait(false);
            var b = cloud.Bounds;
            var r = ColorizeOrtho(cloud, bmp, b.MinX, b.MinY, b.MaxX, b.MaxY, ct);
            log.Add("ALS RGB: brak GNSS — fallback orto na bbox chmury.");
            log.Add(r.Summary);
            PointCloudProgress.Report(progress, r.Summary, 1, "rgb-als");
            return r with { Mode = "ALS-bbox-fallback", LogLines = log };
        }

        try
        {
            PointCloudProgress.Report(progress, $"ALS RGB: {cams.Count} kamer nadir…", 0.2, "rgb-als");
            var result = ColorizeFromPerspectiveCameras(cloud, cams, maxDistanceMeters: 250, ct);
            log.Add(result.Summary);
            PointCloudProgress.Report(progress, result.Summary, 1, "rgb-als");
            return result with { Mode = "ALS-nadir", LogLines = log };
        }
        finally
        {
            foreach (var cam in cams)
                cam.Bitmap.Dispose();
        }
    }

    /// <summary>TLS: panorama 360° (equirectangular) powiązana ze stanowiskiem.</summary>
    public static async Task<ColorizeResult> ColorizeTlsFromPanoramaAsync(
        PointCloudBuffer cloud,
        string panoramaPath,
        TrajectoryPose? stationPose = null,
        ushort? stationFilter = null,
        ManualOrientation? manual = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        var log = new List<string>();
        PointCloudProgress.Report(progress, "TLS RGB: panorama 360…", 0.05, "rgb-tls");
        using var bmp = await LoadBitmapAsync(panoramaPath, ct).ConfigureAwait(false);

        var pose = ResolvePose(stationPose, manual, cloud, stationFilter, log);
        bool usedManual = manual is not null && stationPose is null;
        var result = ColorizeSpherical(cloud, bmp, pose, stationFilter, ct);
        log.Add(result.Summary);
        PointCloudProgress.Report(progress, result.Summary, 1, "rgb-tls");
        return result with { Mode = "TLS-360", UsedManualOrientation = usedManual, LogLines = log };
    }

    /// <summary>MLS: panoramy 360 i/lub klatki wideo wzdłuż trajektorii (auto po czasie/pozie).</summary>
    public static async Task<ColorizeResult> ColorizeMlsFromTrajectoryMediaAsync(
        PointCloudBuffer cloud,
        IReadOnlyList<TrajectoryPose> trajectory,
        IReadOnlyList<string> panoramaOrFramePaths,
        string? videoPath = null,
        ManualOrientation? manualOverride = null,
        ushort? stationFilter = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        var log = new List<string>();
        if (trajectory.Count == 0 && manualOverride is null)
            return Fail(cloud, "MLS RGB: brak trajektorii — wczytaj pipeline lub podaj orientację ręczną.", log);

        var frames = new List<(TrajectoryPose Pose, SKBitmap Bitmap)>();
        try
        {
            if (panoramaOrFramePaths.Count > 0)
            {
                PointCloudProgress.Report(progress, "MLS RGB: dopasowanie klatek do poz…", 0.1, "rgb-mls");
                for (int i = 0; i < panoramaOrFramePaths.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var bmp = await LoadBitmapAsync(panoramaOrFramePaths[i], ct).ConfigureAwait(false);
                    TrajectoryPose pose;
                    if (manualOverride is not null && panoramaOrFramePaths.Count == 1)
                    {
                        pose = ResolvePose(trajectory.Count > 0 ? trajectory[trajectory.Count / 2] : null, manualOverride, cloud, stationFilter, log);
                    }
                    else if (trajectory.Count == 0)
                    {
                        pose = ResolvePose(null, manualOverride, cloud, stationFilter, log);
                    }
                    else
                    {
                        double t = trajectory.Count == 1
                            ? trajectory[0].Time
                            : trajectory[0].Time + (trajectory[^1].Time - trajectory[0].Time) *
                              (i / (double)Math.Max(1, panoramaOrFramePaths.Count - 1));
                        pose = NearestPose(trajectory, t);
                    }
                    frames.Add((pose, bmp));
                }
            }
            else if (!string.IsNullOrWhiteSpace(videoPath))
            {
                PointCloudProgress.Report(progress, "MLS RGB: ekstrakcja klatek wideo…", 0.1, "rgb-mls");
                var extracted = await VideoFrameSampler.ExtractFramesAsync(videoPath, Math.Min(48, Math.Max(4, trajectory.Count)), ct)
                    .ConfigureAwait(false);
                log.AddRange(extracted.LogLines);
                if (extracted.Frames.Count == 0)
                    return Fail(cloud, "MLS RGB: nie udało się pobrać klatek z wideo (ffmpeg / sekwencja).", log);
                for (int i = 0; i < extracted.Frames.Count; i++)
                {
                    double frac = extracted.Frames.Count == 1 ? 0 : i / (double)(extracted.Frames.Count - 1);
                    double t = trajectory.Count == 0
                        ? frac
                        : trajectory[0].Time + (trajectory[^1].Time - trajectory[0].Time) * frac;
                    var pose = trajectory.Count == 0
                        ? ResolvePose(null, manualOverride, cloud, stationFilter, log)
                        : NearestPose(trajectory, t);
                    if (manualOverride is not null)
                        pose = ApplyManual(pose, manualOverride);
                    frames.Add((pose, extracted.Frames[i]));
                }
            }
            else
            {
                return Fail(cloud, "MLS RGB: podaj panoramy/klatki lub ścieżkę MP4.", log);
            }

            PointCloudProgress.Report(progress, $"MLS RGB: projekcja z {frames.Count} poz…", 0.35, "rgb-mls");
            // Jeśli obraz wygląda na 2:1 equirect — spherical; inaczej perspective frustum
            int colored = 0, skipped = 0;
            int n = cloud.Count;
            var bestDist = new float[n];
            Array.Fill(bestDist, float.PositiveInfinity);

            foreach (var (pose, bmp) in frames)
            {
                ct.ThrowIfCancellationRequested();
                bool spherical = bmp.Width >= (int)(bmp.Height * 1.8);
                if (spherical)
                    AccumulateSpherical(cloud, bmp, pose, stationFilter, bestDist, ref colored, ct);
                else
                    AccumulatePerspective(cloud, bmp, pose, stationFilter, bestDist, maxDistanceMeters: 80, ref colored, ct);
            }

            skipped = n - colored;
            cloud.MarkHasRgb();
            string summary = $"MLS RGB: pokolorowano {colored:N0}/{n:N0} pkt z {frames.Count} klatek/panoram.";
            log.Add(summary);
            PointCloudProgress.Report(progress, summary, 1, "rgb-mls");
            return new ColorizeResult
            {
                Cloud = cloud,
                ColoredPoints = colored,
                SkippedPoints = skipped,
                Summary = summary,
                Mode = "MLS-trajektoria",
                UsedManualOrientation = manualOverride is not null,
                LogLines = log
            };
        }
        finally
        {
            foreach (var (_, bmp) in frames)
                bmp.Dispose();
        }
    }

    /// <summary>Ręczna koloryzacja epoki/stanowiska z wybraną klatką 360/MP4 + orientacją.</summary>
    public static async Task<ColorizeResult> ColorizeManualAsync(
        PointCloudBuffer cloud,
        string imageOrFramePath,
        TrajectoryPose? basePose,
        ManualOrientation orientation,
        ushort? stationFilter = null,
        ushort? epochFilter = null,
        bool treatAsSpherical = true,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        var log = new List<string> { "RGB ręczny: orientacja użytkownika (+ auto poza gdy dostępna)." };
        PointCloudProgress.Report(progress, "RGB ręczny…", 0.1, "rgb-manual");
        using var bmp = await LoadBitmapAsync(imageOrFramePath, ct).ConfigureAwait(false);
        var pose = ResolvePose(basePose, orientation, cloud, stationFilter, log);
        ColorizeResult result = treatAsSpherical || bmp.Width >= (int)(bmp.Height * 1.8)
            ? ColorizeSpherical(cloud, bmp, pose, stationFilter, ct, epochFilter)
            : ColorizeFromPerspectiveCameras(cloud,
                [new PerspectiveCamera { Pose = pose, Bitmap = bmp, FocalPx = Math.Max(bmp.Width, bmp.Height) * 0.9 }],
                maxDistanceMeters: 120, ct, stationFilter, epochFilter);
        log.Add(result.Summary);
        PointCloudProgress.Report(progress, result.Summary, 1, "rgb-manual");
        return result with { Mode = "manual", UsedManualOrientation = true, LogLines = log };
    }

    private sealed class PerspectiveCamera
    {
        public required TrajectoryPose Pose { get; init; }
        public required SKBitmap Bitmap { get; init; }
        public double FocalPx { get; init; }
    }

    private static List<PerspectiveCamera> BuildNadirCameras(
        IReadOnlyList<string> imagePaths,
        IReadOnlyList<DronePhoto>? photos,
        PointCloudBuffer cloud,
        List<string> log)
    {
        var cams = new List<PerspectiveCamera>();
        var byName = photos?
            .Where(p => !string.IsNullOrWhiteSpace(p.FilePath))
            .GroupBy(p => Path.GetFileName(p.FilePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // Lokalna rama GNSS → XY chmury: użyj centroidu chmury jako kotwicy ENU jeśli brak wspólnego CRS
        double cx = (cloud.Bounds.MinX + cloud.Bounds.MaxX) * 0.5;
        double cy = (cloud.Bounds.MinY + cloud.Bounds.MaxY) * 0.5;
        double cz = cloud.Bounds.MaxZ + 40;

        for (int i = 0; i < imagePaths.Count; i++)
        {
            string path = imagePaths[i];
            SKBitmap? bmp = null;
            try
            {
                bmp = SKBitmap.Decode(path);
                if (bmp is null) continue;
                DronePhoto? photo = null;
                if (byName is not null && byName.TryGetValue(Path.GetFileName(path), out var hit))
                    photo = hit;
                else if (photos is not null && i < photos.Count)
                    photo = photos[i];

                double x = cx, y = cy, z = cz;
                double yaw = 0;
                if (photo is { HasGnss: true, LatitudeDeg: not null, LongitudeDeg: not null })
                {
                    // Przybliżenie lokalne: stopnie → metry względem pierwszego zdjęcia z GNSS
                    var refPhoto = photos?.FirstOrDefault(p => p.HasGnss && p.LatitudeDeg is not null)
                                   ?? photo;
                    double mPerDegLat = 111_320.0;
                    double mPerDegLon = 111_320.0 * Math.Cos((refPhoto.LatitudeDeg ?? 0) * Math.PI / 180.0);
                    double e = ((photo.LongitudeDeg ?? 0) - (refPhoto.LongitudeDeg ?? 0)) * mPerDegLon;
                    double n = ((photo.LatitudeDeg ?? 0) - (refPhoto.LatitudeDeg ?? 0)) * mPerDegLat;
                    x = cx + e;
                    y = cy + n;
                    z = photo.AltitudeM ?? cz;
                    yaw = 0;
                }
                else
                {
                    // rozłóż kamery nad bboxem
                    double u = imagePaths.Count == 1 ? 0.5 : i / (double)(imagePaths.Count - 1);
                    x = cloud.Bounds.MinX + u * (cloud.Bounds.MaxX - cloud.Bounds.MinX);
                    y = (cloud.Bounds.MinY + cloud.Bounds.MaxY) * 0.5;
                }

                cams.Add(new PerspectiveCamera
                {
                    Pose = new TrajectoryPose
                    {
                        X = x, Y = y, Z = z,
                        Yaw = yaw, Pitch = -Math.PI / 2, Roll = 0, // nadir
                        Label = Path.GetFileName(path)
                    },
                    Bitmap = bmp,
                    FocalPx = Math.Max(bmp.Width, bmp.Height) * 1.1
                });
            }
            catch
            {
                bmp?.Dispose();
            }
        }

        log.Add($"ALS: przygotowano {cams.Count} kamer nadir.");
        return cams;
    }

    private static ColorizeResult ColorizeOrtho(
        PointCloudBuffer cloud, SKBitmap bmp, double minX, double minY, double maxX, double maxY, CancellationToken ct)
    {
        double sx = Math.Max(1e-9, maxX - minX);
        double sy = Math.Max(1e-9, maxY - minY);
        int colored = 0, skipped = 0;
        int n = cloud.Count;
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            double wx = cloud.OriginX + cloud.X[i];
            double wy = cloud.OriginY + cloud.Y[i];
            double u = (wx - minX) / sx;
            double v = 1.0 - (wy - minY) / sy;
            if (u < 0 || u > 1 || v < 0 || v > 1) { skipped++; continue; }
            int px = Math.Clamp((int)(u * (bmp.Width - 1)), 0, bmp.Width - 1);
            int py = Math.Clamp((int)(v * (bmp.Height - 1)), 0, bmp.Height - 1);
            var c = bmp.GetPixel(px, py);
            cloud.SetRgb(i, c.Red, c.Green, c.Blue);
            colored++;
        }
        string summary = $"ALS orto RGB: {colored:N0} pkt (pominięto {skipped:N0}).";
        return new ColorizeResult
        {
            Cloud = cloud,
            ColoredPoints = colored,
            SkippedPoints = skipped,
            Summary = summary,
            Mode = "ALS-orto"
        };
    }

    private static ColorizeResult ColorizeFromPerspectiveCameras(
        PointCloudBuffer cloud,
        IReadOnlyList<PerspectiveCamera> cams,
        double maxDistanceMeters,
        CancellationToken ct,
        ushort? stationFilter = null,
        ushort? epochFilter = null)
    {
        int n = cloud.Count;
        var best = new float[n];
        Array.Fill(best, float.PositiveInfinity);
        int colored = 0;
        foreach (var cam in cams)
        {
            ct.ThrowIfCancellationRequested();
            AccumulatePerspective(cloud, cam.Bitmap, cam.Pose, stationFilter, best, maxDistanceMeters, ref colored, ct, epochFilter, cam.FocalPx);
        }
        cloud.MarkHasRgb();
        int skipped = n - colored;
        string summary = $"RGB perspektywiczny: {colored:N0}/{n:N0} pkt, kamer={cams.Count}.";
        return new ColorizeResult
        {
            Cloud = cloud,
            ColoredPoints = colored,
            SkippedPoints = skipped,
            Summary = summary,
            Mode = "perspective"
        };
    }

    private static ColorizeResult ColorizeSpherical(
        PointCloudBuffer cloud, SKBitmap bmp, TrajectoryPose pose, ushort? stationFilter, CancellationToken ct,
        ushort? epochFilter = null)
    {
        int n = cloud.Count;
        var best = new float[n];
        Array.Fill(best, float.PositiveInfinity);
        int colored = 0;
        AccumulateSpherical(cloud, bmp, pose, stationFilter, best, ref colored, ct, epochFilter);
        cloud.MarkHasRgb();
        int skipped = n - colored;
        string summary = $"RGB 360°: {colored:N0}/{n:N0} pkt ze stanowiska ({pose.Label}).";
        return new ColorizeResult
        {
            Cloud = cloud,
            ColoredPoints = colored,
            SkippedPoints = skipped,
            Summary = summary,
            Mode = "spherical"
        };
    }

    private static void AccumulateSpherical(
        PointCloudBuffer cloud, SKBitmap bmp, TrajectoryPose pose, ushort? stationFilter,
        float[] bestDist, ref int colored, CancellationToken ct, ushort? epochFilter = null)
    {
        int n = cloud.Count;
        int w = bmp.Width, h = bmp.Height;
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (stationFilter is not null && cloud.HasStation && cloud.Station![i] != stationFilter.Value)
                continue;
            if (epochFilter is not null && cloud.HasEpoch && cloud.Epoch![i] != epochFilter.Value)
                continue;

            double wx = cloud.OriginX + cloud.X[i];
            double wy = cloud.OriginY + cloud.Y[i];
            double wz = cloud.OriginZ + cloud.Z[i];
            double dx = wx - pose.X, dy = wy - pose.Y, dz = wz - pose.Z;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dist < 0.05f || dist >= bestDist[i]) continue;

            // world → camera (inverse yaw/pitch/roll)
            InverseRotate(pose, dx, dy, dz, out double lx, out double ly, out double lz);
            double yaw = Math.Atan2(lx, lz);          // -pi..pi
            double pitch = Math.Asin(Math.Clamp(ly / Math.Max(1e-9, dist), -1, 1)); // -pi/2..pi/2
            double u = 0.5 + yaw / (2 * Math.PI);
            double v = 0.5 - pitch / Math.PI;
            if (u < 0 || u > 1 || v < 0 || v > 1) continue;
            int px = Math.Clamp((int)(u * (w - 1)), 0, w - 1);
            int py = Math.Clamp((int)(v * (h - 1)), 0, h - 1);
            var c = bmp.GetPixel(px, py);
            bool first = float.IsPositiveInfinity(bestDist[i]);
            bestDist[i] = dist;
            cloud.SetRgb(i, c.Red, c.Green, c.Blue);
            if (first) colored++;
        }
    }

    private static void AccumulatePerspective(
        PointCloudBuffer cloud, SKBitmap bmp, TrajectoryPose pose, ushort? stationFilter,
        float[] bestDist, double maxDistanceMeters, ref int colored, CancellationToken ct,
        ushort? epochFilter = null, double? focalPx = null)
    {
        int n = cloud.Count;
        int w = bmp.Width, h = bmp.Height;
        double f = focalPx ?? Math.Max(w, h) * 0.95;
        double cx = (w - 1) * 0.5, cy = (h - 1) * 0.5;
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (stationFilter is not null && cloud.HasStation && cloud.Station![i] != stationFilter.Value)
                continue;
            if (epochFilter is not null && cloud.HasEpoch && cloud.Epoch![i] != epochFilter.Value)
                continue;

            double wx = cloud.OriginX + cloud.X[i];
            double wy = cloud.OriginY + cloud.Y[i];
            double wz = cloud.OriginZ + cloud.Z[i];
            double dx = wx - pose.X, dy = wy - pose.Y, dz = wz - pose.Z;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dist < 0.05f || dist > maxDistanceMeters || dist >= bestDist[i]) continue;

            InverseRotate(pose, dx, dy, dz, out double lx, out double ly, out double lz);
            if (lz <= 0.05) continue; // za kamerą
            double u = f * (lx / lz) + cx;
            double v = f * (-ly / lz) + cy;
            if (u < 0 || u >= w || v < 0 || v >= h) continue;
            int px = (int)u, py = (int)v;
            var c = bmp.GetPixel(px, py);
            bool first = float.IsPositiveInfinity(bestDist[i]);
            bestDist[i] = dist;
            cloud.SetRgb(i, c.Red, c.Green, c.Blue);
            if (first) colored++;
        }
    }

    private static void InverseRotate(TrajectoryPose pose, double dx, double dy, double dz, out double lx, out double ly, out double lz)
    {
        // R^T * v  (R = Rz yaw * Ry pitch * Rx roll)
        double cy = Math.Cos(pose.Yaw), sy = Math.Sin(pose.Yaw);
        double cp = Math.Cos(pose.Pitch), sp = Math.Sin(pose.Pitch);
        double cr = Math.Cos(pose.Roll), sr = Math.Sin(pose.Roll);

        double r00 = cy * cp;
        double r01 = cy * sp * sr - sy * cr;
        double r02 = cy * sp * cr + sy * sr;
        double r10 = sy * cp;
        double r11 = sy * sp * sr + cy * cr;
        double r12 = sy * sp * cr - cy * sr;
        double r20 = -sp;
        double r21 = cp * sr;
        double r22 = cp * cr;

        lx = r00 * dx + r10 * dy + r20 * dz;
        ly = r01 * dx + r11 * dy + r21 * dz;
        lz = r02 * dx + r12 * dy + r22 * dz;
    }

    private static TrajectoryPose ResolvePose(
        TrajectoryPose? stationPose,
        ManualOrientation? manual,
        PointCloudBuffer cloud,
        ushort? stationFilter,
        List<string> log)
    {
        TrajectoryPose basePose;
        if (stationPose is not null)
        {
            basePose = stationPose;
            log.Add($"Poza bazowa: trajektoria/stanowisko ({stationPose.Label}).");
        }
        else if (stationFilter is not null && cloud.HasStation)
        {
            // centroid punktów stanowiska
            double sx = 0, sy = 0, sz = 0;
            int c = 0;
            for (int i = 0; i < cloud.Count; i++)
            {
                if (cloud.Station![i] != stationFilter.Value) continue;
                sx += cloud.OriginX + cloud.X[i];
                sy += cloud.OriginY + cloud.Y[i];
                sz += cloud.OriginZ + cloud.Z[i];
                c++;
            }
            if (c > 0)
            {
                basePose = new TrajectoryPose
                {
                    X = sx / c, Y = sy / c, Z = sz / c,
                    Label = $"station_{stationFilter}"
                };
                log.Add($"Poza ze centroidu stanowiska {stationFilter} ({c} pkt).");
            }
            else
            {
                basePose = CenterPose(cloud);
                log.Add("Brak punktów stanowiska — poza ze środka chmury.");
            }
        }
        else
        {
            basePose = CenterPose(cloud);
            log.Add("Poza ze środka chmury (brak trajektorii).");
        }

        return manual is null ? basePose : ApplyManual(basePose, manual);
    }

    private static TrajectoryPose CenterPose(PointCloudBuffer cloud) => new()
    {
        X = (cloud.Bounds.MinX + cloud.Bounds.MaxX) * 0.5,
        Y = (cloud.Bounds.MinY + cloud.Bounds.MaxY) * 0.5,
        Z = (cloud.Bounds.MinZ + cloud.Bounds.MaxZ) * 0.5,
        Label = "cloud_center"
    };

    private static TrajectoryPose ApplyManual(TrajectoryPose pose, ManualOrientation m) => new()
    {
        Time = pose.Time,
        X = m.CameraX ?? pose.X,
        Y = m.CameraY ?? pose.Y,
        Z = m.CameraZ ?? pose.Z,
        Yaw = m.YawRad,
        Pitch = m.PitchRad,
        Roll = m.RollRad,
        Label = string.IsNullOrWhiteSpace(pose.Label) ? "manual" : pose.Label + "+manual"
    };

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

    private static async Task<SKBitmap> LoadBitmapAsync(string path, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return SKBitmap.Decode(path)
                   ?? throw new InvalidDataException("Nie udało się wczytać obrazu: " + path);
        }, ct).ConfigureAwait(false);
    }

    private static ColorizeResult Fail(PointCloudBuffer cloud, string message, List<string> log)
    {
        log.Add(message);
        return new ColorizeResult
        {
            Cloud = cloud,
            ColoredPoints = 0,
            SkippedPoints = cloud.Count,
            Summary = message,
            Mode = "fail",
            LogLines = log
        };
    }
}
