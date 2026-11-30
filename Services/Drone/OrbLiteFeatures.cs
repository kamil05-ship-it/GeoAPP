using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Lekki detektor/opis cech (Harris + BRIEF) — własna implementacja C# inspirowana ORB/OpenCV,
/// nie port 1:1. Wystarczający do sekwencyjnego matching nalotu nadir.
/// </summary>
public static class OrbLiteFeatures
{
    public readonly struct Keypoint
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Score;
        public Keypoint(float x, float y, float score) { X = x; Y = y; Score = score; }
    }

    public sealed class FeatureSet
    {
        public required Keypoint[] Points { get; init; }
        public required ulong[] Descriptors { get; init; } // 2×ulong = 128 bit; we use 4×ulong = 256 bit
        public required int DescriptorWords { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required double ScaleToFull { get; init; }
    }

    private static readonly (int Dx, int Dy)[] BriefPattern = BuildBriefPattern(256);

    public static FeatureSet Extract(ImageGrayDecoder.GrayImage img, int maxFeatures = 1200)
    {
        var corners = DetectHarris(img.Pixels, img.Width, img.Height, maxFeatures);
        int n = corners.Count;
        const int words = 4; // 256 bit
        var desc = new ulong[n * words];
        for (int i = 0; i < n; i++)
        {
            ComputeBrief(img.Pixels, img.Width, img.Height, corners[i].X, corners[i].Y, desc, i * words);
        }

        return new FeatureSet
        {
            Points = corners.ToArray(),
            Descriptors = desc,
            DescriptorWords = words,
            Width = img.Width,
            Height = img.Height,
            ScaleToFull = img.Scale <= 1e-9 ? 1.0 : 1.0 / img.Scale
        };
    }

    public static List<(int I, int J, int Dist)> Match(
        FeatureSet a, FeatureSet b, int maxDist = 64, double ratio = 0.85)
    {
        int words = a.DescriptorWords;
        var matches = new List<(int, int, int)>();
        var usedB = new bool[b.Points.Length];

        for (int i = 0; i < a.Points.Length; i++)
        {
            int best = int.MaxValue, second = int.MaxValue, bestJ = -1;
            for (int j = 0; j < b.Points.Length; j++)
            {
                int d = Hamming(a.Descriptors, i * words, b.Descriptors, j * words, words);
                if (d < best)
                {
                    second = best;
                    best = d;
                    bestJ = j;
                }
                else if (d < second) second = d;
            }

            if (bestJ < 0 || best > maxDist) continue;
            if (second < int.MaxValue && best > ratio * second) continue;
            if (usedB[bestJ]) continue;
            usedB[bestJ] = true;
            matches.Add((i, bestJ, best));
        }

        return matches;
    }

    private static List<Keypoint> DetectHarris(byte[] px, int w, int h, int maxFeatures)
    {
        // Gradient + Harris response on grid, non-max suppression
        float[] gx = new float[w * h];
        float[] gy = new float[w * h];
        for (int y = 1; y < h - 1; y++)
        {
            for (int x = 1; x < w - 1; x++)
            {
                int i = y * w + x;
                gx[i] = px[i + 1] - px[i - 1];
                gy[i] = px[i + w] - px[i - w];
            }
        }

        float[] resp = new float[w * h];
        const float k = 0.04f;
        const int r = 2;
        for (int y = r; y < h - r; y++)
        {
            for (int x = r; x < w - r; x++)
            {
                float ixx = 0, iyy = 0, ixy = 0;
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int i = (y + dy) * w + (x + dx);
                    float gxv = gx[i], gyv = gy[i];
                    ixx += gxv * gxv;
                    iyy += gyv * gyv;
                    ixy += gxv * gyv;
                }
                float det = ixx * iyy - ixy * ixy;
                float trace = ixx + iyy;
                resp[y * w + x] = det - k * trace * trace;
            }
        }

        var candidates = new List<Keypoint>(maxFeatures * 2);
        const int nms = 5;
        // Adaptive threshold: top responses still win after sort; keep weak corners too.
        float threshold = 5e3f;
        for (int y = nms; y < h - nms; y += 1)
        {
            for (int x = nms; x < w - nms; x += 1)
            {
                float v = resp[y * w + x];
                if (v < threshold) continue;
                bool isMax = true;
                for (int dy = -nms; dy <= nms && isMax; dy++)
                for (int dx = -nms; dx <= nms; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    if (resp[(y + dy) * w + (x + dx)] >= v) { isMax = false; break; }
                }
                if (isMax) candidates.Add(new Keypoint(x, y, v));
            }
        }

        candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
        if (candidates.Count > maxFeatures)
            candidates.RemoveRange(maxFeatures, candidates.Count - maxFeatures);
        return candidates;
    }

    private static void ComputeBrief(byte[] px, int w, int h, float fx, float fy, ulong[] dest, int offset)
    {
        int cx = (int)MathF.Round(fx);
        int cy = (int)MathF.Round(fy);
        for (int word = 0; word < 4; word++)
        {
            ulong bits = 0;
            for (int b = 0; b < 64; b++)
            {
                var (dx1, dy1) = BriefPattern[word * 64 + b];
                var (dx2, dy2) = BriefPattern[(word * 64 + b + 37) % BriefPattern.Length];
                int x1 = Clamp(cx + dx1, 0, w - 1);
                int y1 = Clamp(cy + dy1, 0, h - 1);
                int x2 = Clamp(cx + dx2, 0, w - 1);
                int y2 = Clamp(cy + dy2, 0, h - 1);
                if (px[y1 * w + x1] < px[y2 * w + x2])
                    bits |= 1UL << b;
            }
            dest[offset + word] = bits;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Hamming(ulong[] a, int ao, ulong[] b, int bo, int words)
    {
        int d = 0;
        for (int i = 0; i < words; i++)
            d += System.Numerics.BitOperations.PopCount(a[ao + i] ^ b[bo + i]);
        return d;
    }

    private static (int Dx, int Dy)[] BuildBriefPattern(int n)
    {
        var rng = new Random(42);
        var p = new (int, int)[n];
        for (int i = 0; i < n; i++)
            p[i] = (rng.Next(-15, 16), rng.Next(-15, 16));
        return p;
    }

    private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
}
