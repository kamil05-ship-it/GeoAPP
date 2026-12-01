using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;

namespace GeoAPP.Services.Drone;

/// <summary>Miniatury zdjęć nalotu (SkiaSharp) — cache PNG pod UI czyszczenia trajektorii.</summary>
public static class DronePhotoThumbnailLoader
{
    private static readonly ConcurrentDictionary<string, byte[]> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static byte[]? TryGetCachedPng(string filePath, int maxSide = 160)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        string key = CacheKey(filePath, maxSide);
        return Cache.TryGetValue(key, out byte[]? png) ? png : null;
    }

    public static async Task<byte[]?> LoadPngAsync(string filePath, int maxSide = 160, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        string key = CacheKey(filePath, maxSide);
        if (Cache.TryGetValue(key, out byte[]? cached))
            return cached;

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var src = SKBitmap.Decode(filePath);
            if (src is null || src.Width <= 0 || src.Height <= 0)
                return null;

            int maxDim = Math.Max(src.Width, src.Height);
            int tw = src.Width;
            int th = src.Height;
            if (maxDim > maxSide)
            {
                double scale = (double)maxSide / maxDim;
                tw = Math.Max(1, (int)Math.Round(src.Width * scale));
                th = Math.Max(1, (int)Math.Round(src.Height * scale));
            }

            SKBitmap scaled = src;
            bool ownScaled = false;
            if (tw != src.Width || th != src.Height)
            {
                scaled = new SKBitmap(tw, th, src.ColorType, src.AlphaType);
                ownScaled = true;
                float sx = (float)src.Width / tw;
                float sy = (float)src.Height / th;
                for (int y = 0; y < th; y++)
                {
                    int syi = Math.Min(src.Height - 1, (int)(y * sy));
                    for (int x = 0; x < tw; x++)
                    {
                        int sxi = Math.Min(src.Width - 1, (int)(x * sx));
                        scaled.SetPixel(x, y, src.GetPixel(sxi, syi));
                    }
                }
            }

            using var image = SKImage.FromBitmap(scaled);
            if (ownScaled) scaled.Dispose();
            using var data = image.Encode(SKEncodedImageFormat.Png, 85);
            if (data is null) return null;
            byte[] png = data.ToArray();
            Cache[key] = png;
            return png;
        }, ct).ConfigureAwait(false);
    }

    public static void ClearCache() => Cache.Clear();

    private static string CacheKey(string path, int maxSide) =>
        path + "|" + maxSide + "|" + SafeStamp(path);

    private static string SafeStamp(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            return fi.Exists ? fi.Length + ":" + fi.LastWriteTimeUtc.Ticks : "0";
        }
        catch
        {
            return "0";
        }
    }
}
