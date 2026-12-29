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

    /// <summary>
    /// Obrót zgodnie z ruchem wskazówek o <paramref name="degrees"/> wokół środka.
    /// Używane do ustawienia zdjęć nadir „północą w górę” przed matchingiem.
    /// </summary>
    public static GrayImage RotateClockwise(GrayImage src, double degrees)
    {
        double wrapped = degrees % 360.0;
        if (wrapped < 0) wrapped += 360.0;
        if (wrapped < 0.4 || wrapped > 359.6)
            return src;

        double rad = wrapped * Math.PI / 180.0;
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        int sw = src.Width, sh = src.Height;
        double cx = (sw - 1) * 0.5, cy = (sh - 1) * 0.5;

        // AABB of rotated corners
        Span<(double X, double Y)> corners = stackalloc (double, double)[4];
        corners[0] = RotatePt(0, 0, cx, cy, cos, sin);
        corners[1] = RotatePt(sw - 1, 0, cx, cy, cos, sin);
        corners[2] = RotatePt(0, sh - 1, cx, cy, cos, sin);
        corners[3] = RotatePt(sw - 1, sh - 1, cx, cy, cos, sin);
        double minX = corners[0].X, maxX = corners[0].X, minY = corners[0].Y, maxY = corners[0].Y;
        for (int i = 1; i < 4; i++)
        {
            minX = Math.Min(minX, corners[i].X); maxX = Math.Max(maxX, corners[i].X);
            minY = Math.Min(minY, corners[i].Y); maxY = Math.Max(maxY, corners[i].Y);
        }

        int dw = Math.Max(1, (int)Math.Ceiling(maxX - minX) + 1);
        int dh = Math.Max(1, (int)Math.Ceiling(maxY - minY) + 1);
        var pixels = new byte[dw * dh];
        double dcx = (dw - 1) * 0.5, dcy = (dh - 1) * 0.5;

        for (int y = 0; y < dh; y++)
        {
            int row = y * dw;
            for (int x = 0; x < dw; x++)
            {
                // dest = clockwise(src) ⇒ src = counter-clockwise(dest)
                double dx = x - dcx;
                double dy = y - dcy;
                double sx = cos * dx - sin * dy + cx;
                double sy = sin * dx + cos * dy + cy;
                pixels[row + x] = SampleBilinear(src.Pixels, sw, sh, sx, sy);
            }
        }

        return new GrayImage
        {
            Pixels = pixels,
            Width = dw,
            Height = dh,
            Scale = src.Scale,
            SourceWidth = src.SourceWidth,
            SourceHeight = src.SourceHeight
        };
    }

    public static void MapRotatedToOriginal(
        GrayImage original, GrayImage rotated, double degrees, float rx, float ry,
        out float ox, out float oy)
    {
        double wrapped = degrees % 360.0;
        if (wrapped < 0) wrapped += 360.0;
        double rad = wrapped * Math.PI / 180.0;
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        double cx = (original.Width - 1) * 0.5, cy = (original.Height - 1) * 0.5;
        double dcx = (rotated.Width - 1) * 0.5, dcy = (rotated.Height - 1) * 0.5;
        double dx = rx - dcx;
        double dy = ry - dcy;
        ox = (float)(cos * dx - sin * dy + cx);
        oy = (float)(sin * dx + cos * dy + cy);
    }

    private static (double X, double Y) RotatePt(double x, double y, double cx, double cy, double cos, double sin)
    {
        double dx = x - cx, dy = y - cy;
        // clockwise: x' = cos*dx + sin*dy; y' = -sin*dx + cos*dy  (image y down)
        return (cos * dx + sin * dy + cx, -sin * dx + cos * dy + cy);
    }

    private static byte SampleBilinear(byte[] px, int w, int h, double x, double y)
    {
        if (x < 0 || y < 0 || x > w - 1 || y > h - 1) return 0;
        int x0 = (int)Math.Floor(x);
        int y0 = (int)Math.Floor(y);
        int x1 = Math.Min(w - 1, x0 + 1);
        int y1 = Math.Min(h - 1, y0 + 1);
        double tx = x - x0, ty = y - y0;
        double v00 = px[y0 * w + x0];
        double v10 = px[y0 * w + x1];
        double v01 = px[y1 * w + x0];
        double v11 = px[y1 * w + x1];
        double v0 = v00 + (v10 - v00) * tx;
        double v1 = v01 + (v11 - v01) * tx;
        return (byte)Math.Clamp((int)Math.Round(v0 + (v1 - v0) * ty), 0, 255);
    }
}
