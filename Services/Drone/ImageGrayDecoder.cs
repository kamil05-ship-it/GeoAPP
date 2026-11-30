using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;

namespace GeoAPP.Services.Drone;

/// <summary>Dekodowanie zdjęcia do skali szarości (SkiaSharp, downscale pod feature matching).</summary>
public static class ImageGrayDecoder
{
    public sealed class GrayImage
    {
        public required byte[] Pixels { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required double Scale { get; init; }
        public required int SourceWidth { get; init; }
        public required int SourceHeight { get; init; }
    }

    public static async Task<GrayImage> LoadDownscaledAsync(string path, int maxSide = 640, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var bitmap = SKBitmap.Decode(path)
                ?? throw new InvalidDataException("Nie udało się zdekodować obrazu: " + path);

            int sw = bitmap.Width;
            int sh = bitmap.Height;
            if (sw <= 0 || sh <= 0)
                throw new InvalidDataException("Obraz ma zerowy rozmiar: " + path);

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
                    SKColor c = bitmap.GetPixel(sxi, syi);
                    pixels[row + x] = (byte)((c.Red * 30 + c.Green * 59 + c.Blue * 11) / 100);
                }
            }

            return new GrayImage
            {
                Pixels = pixels,
                Width = tw,
                Height = th,
                Scale = scale,
                SourceWidth = sw,
                SourceHeight = sh
            };
        }, ct).ConfigureAwait(false);
    }
}
