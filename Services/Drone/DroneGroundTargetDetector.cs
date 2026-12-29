using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drone;
using SkiaSharp;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Wykrywa cel naziemny w pobliżu rzutu GCP na zdjęcie.
/// Szuka zwartej plamy: znacznik magenta/biały albo mały jasny cel.
/// Nie uśrednia jasnej gleby i nie przesuwa współrzędnych GCP.
/// </summary>
public static class DroneGroundTargetDetector
{
    public static int Detect(
        IList<DroneGcp> gcps,
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto> photos,
        int searchRadiusPx = 360)
    {
        DroneGcpImporter.AssignGeographicToPhotoEnu(gcps, photos);
        var camByName = cameras
            .Where(c => c.Aligned)
            .GroupBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        int added = 0;
        foreach (var gcp in gcps)
        {
            foreach (var photo in photos)
            {
                if (string.IsNullOrWhiteSpace(photo.FilePath) || !camByName.TryGetValue(photo.FileName, out var cam))
                    continue;
                if (!DroneGcpBundle.ProjectToImage(cam, photo, gcp.GeoX, gcp.GeoY, gcp.GeoZ, out double u, out double v))
                    continue;
                if (u < 24 || v < 24 || u >= photo.WidthPx - 24 || v >= photo.HeightPx - 24)
                    continue;
                if (!TryFindTarget(photo.FilePath, u, v, searchRadiusPx, out double tu, out double tv))
                    continue;
                if (tu < 12 || tv < 12 || tu >= photo.WidthPx - 12 || tv >= photo.HeightPx - 12)
                    continue;
                gcp.Observations.RemoveAll(o => o.PhotoId == photo.Id);
                gcp.Observations.Add(new DroneGcpObservation
                {
                    PhotoId = photo.Id,
                    FileName = photo.FileName,
                    U = tu,
                    V = tv
                });
                added++;
            }
        }
        return added;
    }

    public static bool TryFindTarget(
        string path, double u, double v, int searchRadiusPx, out double tu, out double tv)
    {
        tu = tv = 0;
        using var bmp = SKBitmap.Decode(path);
        if (bmp is null) return false;
        return TryFindTarget(bmp, u, v, searchRadiusPx, out tu, out tv);
    }

    public static bool TryFindTarget(
        SKBitmap bmp, double u, double v, int searchRadiusPx, out double tu, out double tv)
    {
        tu = tv = 0;
        int x0 = Math.Max(0, (int)u - searchRadiusPx);
        int x1 = Math.Min(bmp.Width - 1, (int)u + searchRadiusPx);
        int y0 = Math.Max(0, (int)v - searchRadiusPx);
        int y1 = Math.Min(bmp.Height - 1, (int)v + searchRadiusPx);
        int w = x1 - x0 + 1;
        int h = y1 - y0 + 1;
        if (w < 8 || h < 8) return false;

        var magenta = new bool[w * h];
        var bright = new bool[w * h];
        var lum = new byte[w * h];
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            var col = bmp.GetPixel(x, y);
            int i = (y - y0) * w + (x - x0);
            magenta[i] = IsMagenta(col);
            bright[i] = IsBright(col);
            lum[i] = (byte)((col.Red + col.Green + col.Blue) / 3);
        }

        var painted = new bool[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * w + x;
            if (magenta[i])
            {
                painted[i] = true;
                continue;
            }
            if (!bright[i]) continue;
            painted[i] = HasNeighbor(magenta, w, h, x, y, 2);
        }

        if (TryNearestCompact(painted, w, h, x0, y0, u, v, minArea: 8, maxArea: 900, maxSide: 90, out tu, out tv))
            return true;

        return TryNearestContrastingBright(bright, lum, w, h, x0, y0, u, v, out tu, out tv);
    }

    private static bool TryNearestContrastingBright(
        bool[] mask, byte[] lum, int w, int h, int x0, int y0, double u, double v,
        out double tu, out double tv)
    {
        tu = tv = 0;
        var seen = new bool[mask.Length];
        double bestD = double.PositiveInfinity;
        bool found = false;
        var stack = new Stack<int>();
        for (int i = 0; i < mask.Length; i++)
        {
            if (!mask[i] || seen[i]) continue;
            int area = 0, minX = w, minY = h, maxX = 0, maxY = 0;
            double sx = 0, sy = 0, sumLum = 0;
            stack.Push(i);
            seen[i] = true;
            while (stack.Count > 0)
            {
                int cur = stack.Pop();
                int cx = cur % w;
                int cy = cur / w;
                area++;
                sx += cx;
                sy += cy;
                sumLum += lum[cur];
                if (cx < minX) minX = cx;
                if (cy < minY) minY = cy;
                if (cx > maxX) maxX = cx;
                if (cy > maxY) maxY = cy;
                TryPush(mask, seen, stack, w, h, cx - 1, cy);
                TryPush(mask, seen, stack, w, h, cx + 1, cy);
                TryPush(mask, seen, stack, w, h, cx, cy - 1);
                TryPush(mask, seen, stack, w, h, cx, cy + 1);
            }

            int side = Math.Max(maxX - minX + 1, maxY - minY + 1);
            if (area < 18 || area > 90 || side > 28) continue;
            if (area < 0.42 * side * side) continue;

            int rx0 = Math.Max(0, minX - 8), ry0 = Math.Max(0, minY - 8);
            int rx1 = Math.Min(w - 1, maxX + 8), ry1 = Math.Min(h - 1, maxY + 8);
            double ring = 0;
            int ringN = 0;
            for (int y = ry0; y <= ry1; y++)
            for (int x = rx0; x <= rx1; x++)
            {
                if (x >= minX && x <= maxX && y >= minY && y <= maxY) continue;
                ring += lum[y * w + x];
                ringN++;
            }
            if (ringN < 8) continue;
            if (sumLum / area - ring / ringN < 28) continue;

            double px = x0 + sx / area;
            double py = y0 + sy / area;
            double d = (px - u) * (px - u) + (py - v) * (py - v);
            if (d >= bestD) continue;
            bestD = d;
            tu = px;
            tv = py;
            found = true;
        }
        return found;
    }

    private static bool TryNearestCompact(
        bool[] mask, int w, int h, int x0, int y0, double u, double v,
        int minArea, int maxArea, int maxSide, out double tu, out double tv)
    {
        tu = tv = 0;
        var seen = new bool[mask.Length];
        double bestD = double.PositiveInfinity;
        bool found = false;
        var stack = new Stack<int>();
        for (int i = 0; i < mask.Length; i++)
        {
            if (!mask[i] || seen[i]) continue;
            int area = 0, minX = w, minY = h, maxX = 0, maxY = 0;
            double sx = 0, sy = 0;
            stack.Push(i);
            seen[i] = true;
            while (stack.Count > 0)
            {
                int cur = stack.Pop();
                int cx = cur % w;
                int cy = cur / w;
                area++;
                sx += cx;
                sy += cy;
                if (cx < minX) minX = cx;
                if (cy < minY) minY = cy;
                if (cx > maxX) maxX = cx;
                if (cy > maxY) maxY = cy;
                TryPush(mask, seen, stack, w, h, cx - 1, cy);
                TryPush(mask, seen, stack, w, h, cx + 1, cy);
                TryPush(mask, seen, stack, w, h, cx, cy - 1);
                TryPush(mask, seen, stack, w, h, cx, cy + 1);
            }

            int side = Math.Max(maxX - minX + 1, maxY - minY + 1);
            if (area < minArea || area > maxArea || side > maxSide) continue;
            double px = x0 + sx / area;
            double py = y0 + sy / area;
            double d = (px - u) * (px - u) + (py - v) * (py - v);
            if (d >= bestD) continue;
            bestD = d;
            tu = px;
            tv = py;
            found = true;
        }
        return found;
    }

    private static void TryPush(bool[] mask, bool[] seen, Stack<int> stack, int w, int h, int x, int y)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
        int i = y * w + x;
        if (!mask[i] || seen[i]) return;
        seen[i] = true;
        stack.Push(i);
    }

    private static bool HasNeighbor(bool[] mask, int w, int h, int x, int y, int radius)
    {
        for (int yy = Math.Max(0, y - radius); yy <= Math.Min(h - 1, y + radius); yy++)
        for (int xx = Math.Max(0, x - radius); xx <= Math.Min(w - 1, x + radius); xx++)
        {
            if (mask[yy * w + xx]) return true;
        }
        return false;
    }

    private static bool IsMagenta(SKColor col) =>
        col.Red > 170 && col.Blue > 130 && col.Green < 140 && col.Red > col.Green + 35;

    private static bool IsBright(SKColor col)
    {
        int max = Math.Max(col.Red, Math.Max(col.Green, col.Blue));
        int min = Math.Min(col.Red, Math.Min(col.Green, col.Blue));
        return max > 210 && max - min < 45;
    }
}
