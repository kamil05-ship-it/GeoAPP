using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using SkiaSharp;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Składa typową panoramę 6–7 zdjęć (obrót wokół pionu) w jedno equirectangular 360°.
/// </summary>
public static class Panorama360Stitcher
{
    public sealed class StitchResult
    {
        public required string OutputPath { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public int PhotoCount { get; init; }
        public bool ClosedLoop { get; init; }
        public string Summary { get; init; } = "";
        public IReadOnlyList<string> LogLines { get; init; } = [];
    }

    public static async Task<StitchResult> StitchAsync(
        IReadOnlyList<string> photoPaths,
        string outputPath,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() => Stitch(photoPaths, outputPath, progress, ct), ct).ConfigureAwait(false);
    }

    public static StitchResult Stitch(
        IReadOnlyList<string> photoPaths,
        string outputPath,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        var log = new List<string>();
        var paths = photoPaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (paths.Count < 2)
            throw new InvalidOperationException("Do złożenia 360° potrzeba co najmniej 2 zdjęć (typowo 6–7).");

        PointCloudProgress.Report(progress, "360°: wczytywanie zdjęć…", 0.05, "pano-360");
        var photos = new List<PhotoView>(paths.Count);
        try
        {
            foreach (string path in paths)
            {
                ct.ThrowIfCancellationRequested();
                var bmp = SKBitmap.Decode(path)
                    ?? throw new InvalidDataException("Nie udało się wczytać zdjęcia: " + path);
                photos.Add(new PhotoView { Path = path, Bitmap = bmp });
            }

            PointCloudProgress.Report(progress, "360°: dopasowanie sąsiednich zdjęć…", 0.2, "pano-360");
            EstimateOrientations(photos, log, ct);

            bool closed = photos.Count >= 6;
            int outH = Math.Clamp(photos.Max(p => p.Bitmap.Height), 512, 2048);
            int outW = outH * 2;
            log.Add($"Wyjście equirectangular {outW}×{outH}, zdjęć={photos.Count}, pętla={(closed ? "tak" : "nie")}.");

            PointCloudProgress.Report(progress, "360°: składanie equirectangular…", 0.45, "pano-360");
            using var canvas = RenderEquirectangular(photos, outW, outH, ct);

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)) ?? ".");
            using var image = SKImage.FromBitmap(canvas);
            using var data = image.Encode(
                Path.GetExtension(outputPath).Equals(".png", StringComparison.OrdinalIgnoreCase)
                    ? SKEncodedImageFormat.Png
                    : SKEncodedImageFormat.Jpeg,
                90);
            File.WriteAllBytes(outputPath, data.ToArray());

            string summary = $"Złożono 360° z {photos.Count} zdjęć → {Path.GetFileName(outputPath)} ({outW}×{outH}).";
            log.Add(summary);
            PointCloudProgress.Report(progress, summary, 1, "pano-360");
            return new StitchResult
            {
                OutputPath = outputPath,
                Width = outW,
                Height = outH,
                PhotoCount = photos.Count,
                ClosedLoop = closed,
                Summary = summary,
                LogLines = log
            };
        }
        finally
        {
            foreach (var photo in photos)
                photo.Bitmap.Dispose();
        }
    }

    /// <summary>Wycina N nachodzących ujęć perspektywicznych z equirectangular — test składania.</summary>
    public static IReadOnlyList<string> ExtractPerspectiveRing(
        string equirectPath,
        string outputDir,
        int count = 7,
        double hfovDeg = 72,
        int viewWidth = 800,
        int viewHeight = 600)
    {
        Directory.CreateDirectory(outputDir);
        using var src = SKBitmap.Decode(equirectPath)
            ?? throw new InvalidDataException("Nie udało się wczytać equirectangular: " + equirectPath);
        var paths = new List<string>(count);
        double hfov = hfovDeg * Math.PI / 180.0;
        double f = (viewWidth * 0.5) / Math.Tan(hfov * 0.5);
        double cx = (viewWidth - 1) * 0.5;
        double cy = (viewHeight - 1) * 0.5;

        for (int i = 0; i < count; i++)
        {
            double yaw = i * (2 * Math.PI / count);
            using var view = new SKBitmap(viewWidth, viewHeight, SKColorType.Rgba8888, SKAlphaType.Opaque);
            for (int y = 0; y < viewHeight; y++)
            {
                for (int x = 0; x < viewWidth; x++)
                {
                    double lx = (x - cx) / f;
                    double ly = -(y - cy) / f;
                    double lz = 1.0;
                    RotateYawPitch(lx, ly, lz, yaw, 0, out double wx, out double wy, out double wz);
                    SampleEquirect(src, wx, wy, wz, out byte r, out byte g, out byte b);
                    view.SetPixel(x, y, new SKColor(r, g, b));
                }
            }

            string path = Path.Combine(outputDir, $"pano_{i + 1:00}.jpg");
            using var image = SKImage.FromBitmap(view);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            File.WriteAllBytes(path, data.ToArray());
            paths.Add(path);
        }

        return paths;
    }

    public static void WriteSyntheticEquirectangular(string path, int width = 2048, int height = 1024)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
        using var bmp = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        for (int y = 0; y < height; y++)
        {
            double v = y / (double)(height - 1);
            for (int x = 0; x < width; x++)
            {
                double u = x / (double)(width - 1);
                byte r = (byte)(40 + 180 * u);
                byte g = (byte)(50 + 160 * (1 - v));
                byte b = (byte)(80 + 100 * Math.Abs(Math.Sin(u * Math.PI * 6)));
                if (((int)(u * 24) + (int)(v * 12)) % 2 == 0)
                {
                    r = (byte)Math.Min(255, r + 25);
                    g = (byte)Math.Min(255, g + 15);
                }
                bmp.SetPixel(x, y, new SKColor(r, g, b));
            }
        }

        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(
            Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase)
                ? SKEncodedImageFormat.Png
                : SKEncodedImageFormat.Jpeg,
            92);
        File.WriteAllBytes(path, data.ToArray());
    }

    private sealed class PhotoView
    {
        public required string Path { get; init; }
        public required SKBitmap Bitmap { get; init; }
        public double YawRad { get; set; }
        public double PitchRad { get; set; }
        public double FocalPx { get; set; }
    }

    private static void EstimateOrientations(List<PhotoView> photos, List<string> log, CancellationToken ct)
    {
        int n = photos.Count;
        var features = new OrbLiteFeatures.FeatureSet[n];
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            features[i] = ExtractFeatures(photos[i].Bitmap);
            // Typowe ujęcie z pierścienia 6–7 zdjęć: HFOV ≈ 72°.
            photos[i].FocalPx = (photos[i].Bitmap.Width * 0.5) / Math.Tan(36.0 * Math.PI / 180.0);
        }

        var yawStep = new double[n];
        int matchedPairs = 0;
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            int j = (i + 1) % n;
            if (j == 0 && n < 6)
            {
                yawStep[i] = 2 * Math.PI / n;
                continue;
            }

            var raw = OrbLiteFeatures.Match(features[i], features[j], maxDist: 84, ratio: 0.90);
            var inliers = OrbLiteFeatures.FilterHomographyRansac(
                features[i], features[j], raw, iterations: 48, threshPx: 4.0, minInliers: 8, keepRawOnFail: true);
            if (inliers.Count >= 8)
            {
                var dxs = new List<double>(inliers.Count);
                var dys = new List<double>(inliers.Count);
                foreach (var m in inliers)
                {
                    dxs.Add(features[j].Points[m.J].X * features[j].ScaleToFull
                            - features[i].Points[m.I].X * features[i].ScaleToFull);
                    dys.Add(features[j].Points[m.J].Y * features[j].ScaleToFull
                            - features[i].Points[m.I].Y * features[i].ScaleToFull);
                }
                dxs.Sort();
                dys.Sort();
                double mdx = dxs[dxs.Count / 2];
                double mdy = dys[dys.Count / 2];
                double f = 0.5 * (photos[i].FocalPx + photos[j].FocalPx);
                // Photo i+1 is to the right of i when the camera yaw increases: features move left, dx < 0.
                double step = Math.Atan2(-mdx, f);
                if (Math.Abs(step) < 8 * Math.PI / 180.0)
                    step = 2 * Math.PI / n;
                yawStep[i] = step;
                photos[j].PitchRad = photos[i].PitchRad + Math.Atan2(-mdy, f) * 0.25;
                matchedPairs++;
                log.Add($"Para {i + 1}→{(j + 1)}: match={inliers.Count}, Δyaw={step * 180 / Math.PI:0.0}°.");
            }
            else
            {
                yawStep[i] = 2 * Math.PI / n;
                log.Add($"Para {i + 1}→{(j + 1)}: mało cech ({inliers.Count}) — równy krok {360.0 / n:0.0}°.");
            }
        }

        if (n >= 6)
        {
            double sum = yawStep.Sum();
            if (Math.Abs(sum) > 1e-6)
            {
                double scale = (2 * Math.PI) / sum;
                for (int i = 0; i < n; i++)
                    yawStep[i] *= scale;
            }
        }

        photos[0].YawRad = 0;
        photos[0].PitchRad = 0;
        for (int i = 1; i < n; i++)
            photos[i].YawRad = photos[i - 1].YawRad + yawStep[i - 1];

        log.Add($"Orientacja: dopasowane pary {matchedPairs}/{n}.");
        if (matchedPairs == 0)
        {
            for (int i = 0; i < n; i++)
            {
                photos[i].YawRad = i * (2 * Math.PI / n);
                photos[i].PitchRad = 0;
            }
            log.Add("Brak matchy — przyjęto równy obrót 360°.");
        }
    }

    private static OrbLiteFeatures.FeatureSet ExtractFeatures(SKBitmap bmp)
    {
        const int maxSide = 640;
        int sw = bmp.Width, sh = bmp.Height;
        double scale = 1.0;
        int tw = sw, th = sh;
        int maxDim = Math.Max(sw, sh);
        if (maxDim > maxSide)
        {
            scale = (double)maxSide / maxDim;
            tw = Math.Max(1, (int)Math.Round(sw * scale));
            th = Math.Max(1, (int)Math.Round(sh * scale));
        }

        var pixels = new byte[tw * th];
        float sx = (float)sw / tw;
        float sy = (float)sh / th;
        for (int y = 0; y < th; y++)
        {
            int syi = Math.Min(sh - 1, (int)(y * sy));
            int row = y * tw;
            for (int x = 0; x < tw; x++)
            {
                int sxi = Math.Min(sw - 1, (int)(x * sx));
                SKColor c = bmp.GetPixel(sxi, syi);
                pixels[row + x] = (byte)((c.Red * 30 + c.Green * 59 + c.Blue * 11) / 100);
            }
        }

        var gray = new ImageGrayDecoder.GrayImage
        {
            Pixels = pixels,
            Width = tw,
            Height = th,
            Scale = scale,
            SourceWidth = sw,
            SourceHeight = sh
        };
        return OrbLiteFeatures.Extract(gray, maxFeatures: 900);
    }

    private static SKBitmap RenderEquirectangular(List<PhotoView> photos, int outW, int outH, CancellationToken ct)
    {
        var canvas = new SKBitmap(outW, outH, SKColorType.Rgba8888, SKAlphaType.Opaque);
        for (int y = 0; y < outH; y++)
        {
            ct.ThrowIfCancellationRequested();
            double pitch = Math.PI * (0.5 - y / (double)(outH - 1));
            double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
            for (int x = 0; x < outW; x++)
            {
                double yaw = 2 * Math.PI * (x / (double)(outW - 1) - 0.5);
                double wx = Math.Sin(yaw) * cp;
                double wy = sp;
                double wz = Math.Cos(yaw) * cp;

                double bestW = 0;
                double accR = 0, accG = 0, accB = 0, accW = 0;
                foreach (var photo in photos)
                {
                    if (!TrySamplePerspective(photo, wx, wy, wz, out byte r, out byte g, out byte b, out double w))
                        continue;
                    if (w <= 0) continue;
                    accR += r * w;
                    accG += g * w;
                    accB += b * w;
                    accW += w;
                    if (w > bestW) bestW = w;
                }

                if (accW <= 1e-9)
                    canvas.SetPixel(x, y, new SKColor(18, 18, 18));
                else
                    canvas.SetPixel(x, y, new SKColor(
                        (byte)Math.Clamp(accR / accW, 0, 255),
                        (byte)Math.Clamp(accG / accW, 0, 255),
                        (byte)Math.Clamp(accB / accW, 0, 255)));
            }
        }

        return canvas;
    }

    private static bool TrySamplePerspective(
        PhotoView photo, double wx, double wy, double wz,
        out byte r, out byte g, out byte b, out double weight)
    {
        r = g = b = 0;
        weight = 0;
        InverseRotateYawPitch(photo.YawRad, photo.PitchRad, wx, wy, wz, out double lx, out double ly, out double lz);
        if (lz <= 0.08) return false;

        double f = photo.FocalPx;
        double cx = (photo.Bitmap.Width - 1) * 0.5;
        double cy = (photo.Bitmap.Height - 1) * 0.5;
        double u = f * (lx / lz) + cx;
        double v = f * (-ly / lz) + cy;
        if (u < 1 || v < 1 || u >= photo.Bitmap.Width - 2 || v >= photo.Bitmap.Height - 2)
            return false;

        SampleBilinear(photo.Bitmap, u, v, out r, out g, out b);
        double nx = Math.Abs(u - cx) / Math.Max(1, cx);
        double ny = Math.Abs(v - cy) / Math.Max(1, cy);
        double edge = Math.Max(nx, ny);
        weight = Math.Max(0.02, 1.0 - edge);
        weight *= weight;
        return true;
    }

    private static void SampleBilinear(SKBitmap bmp, double u, double v, out byte r, out byte g, out byte b)
    {
        int x0 = (int)Math.Floor(u);
        int y0 = (int)Math.Floor(v);
        int x1 = Math.Min(bmp.Width - 1, x0 + 1);
        int y1 = Math.Min(bmp.Height - 1, y0 + 1);
        double tx = u - x0, ty = v - y0;
        var c00 = bmp.GetPixel(x0, y0);
        var c10 = bmp.GetPixel(x1, y0);
        var c01 = bmp.GetPixel(x0, y1);
        var c11 = bmp.GetPixel(x1, y1);
        r = Lerp(Lerp(c00.Red, c10.Red, tx), Lerp(c01.Red, c11.Red, tx), ty);
        g = Lerp(Lerp(c00.Green, c10.Green, tx), Lerp(c01.Green, c11.Green, tx), ty);
        b = Lerp(Lerp(c00.Blue, c10.Blue, tx), Lerp(c01.Blue, c11.Blue, tx), ty);
    }

    private static byte Lerp(byte a, byte b, double t) =>
        (byte)Math.Clamp(a + (b - a) * t, 0, 255);

    private static void SampleEquirect(SKBitmap src, double wx, double wy, double wz, out byte r, out byte g, out byte b)
    {
        double dist = Math.Sqrt(wx * wx + wy * wy + wz * wz);
        double yaw = Math.Atan2(wx, wz);
        double pitch = Math.Asin(Math.Clamp(wy / Math.Max(1e-9, dist), -1, 1));
        double u = (0.5 + yaw / (2 * Math.PI)) * (src.Width - 1);
        double v = (0.5 - pitch / Math.PI) * (src.Height - 1);
        u = Math.Clamp(u, 0, src.Width - 1.001);
        v = Math.Clamp(v, 0, src.Height - 1.001);
        SampleBilinear(src, u, v, out r, out g, out b);
    }

    private static void RotateYawPitch(
        double lx, double ly, double lz, double yaw, double pitch,
        out double wx, out double wy, out double wz)
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
        double x1 = lx * cy + lz * sy;
        double z1 = -lx * sy + lz * cy;
        double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        wx = x1;
        wy = ly * cp + z1 * sp;
        wz = -ly * sp + z1 * cp;
    }

    private static void InverseRotateYawPitch(
        double yaw, double pitch, double wx, double wy, double wz,
        out double lx, out double ly, out double lz)
    {
        double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        double y1 = wy * cp - wz * sp;
        double z1 = wy * sp + wz * cp;
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
        lx = wx * cy - z1 * sy;
        ly = y1;
        lz = wx * sy + z1 * cy;
    }
}
