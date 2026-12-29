using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Lekki detektor/opis cech (Harris + BRIEF) — własna implementacja C# inspirowana ORB/kalibracja,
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
        public float[]? Angles { get; init; }
    }

    private static readonly (int Dx, int Dy)[] BriefPattern = BuildBriefPattern(256);

    public static FeatureSet Extract(ImageGrayDecoder.GrayImage img, int maxFeatures = 1200, bool oriented = false)
    {
        const int words = 4; // 256 bit
        if (!oriented && TryExtractNative(img, maxFeatures, words, out var nativeSet))
            return nativeSet;

        var corners = DetectHarris(img.Pixels, img.Width, img.Height, maxFeatures);
        int n = corners.Count;
        var desc = new ulong[n * words];
        var angles = oriented ? new float[n] : null;
        for (int i = 0; i < n; i++)
        {
            float ang = 0;
            if (oriented)
            {
                ang = IntensityAngle(img.Pixels, img.Width, img.Height, corners[i].X, corners[i].Y);
                angles![i] = ang;
                ComputeBriefOriented(img.Pixels, img.Width, img.Height, corners[i].X, corners[i].Y, ang, desc, i * words);
            }
            else
            {
                ComputeBrief(img.Pixels, img.Width, img.Height, corners[i].X, corners[i].Y, desc, i * words);
            }
        }

        return new FeatureSet
        {
            Points = corners.ToArray(),
            Descriptors = desc,
            DescriptorWords = words,
            Width = img.Width,
            Height = img.Height,
            ScaleToFull = img.Scale <= 1e-9 ? 1.0 : 1.0 / img.Scale,
            Angles = angles
        };
    }

    private static bool TryExtractNative(
        ImageGrayDecoder.GrayImage img, int maxFeatures, int words, out FeatureSet set)
    {
        set = null!;
        if (!GeoAppKernelsNative.IsEnabled) return false;
        var ox = new float[maxFeatures];
        var oy = new float[maxFeatures];
        var os = new float[maxFeatures];
        if (!GeoAppKernelsNative.TryHarrisDetect(img.Pixels, img.Width, img.Height, maxFeatures, ox, oy, os, out int n)
            || n <= 0)
            return false;

        var points = new Keypoint[n];
        var kx = new float[n];
        var ky = new float[n];
        for (int i = 0; i < n; i++)
        {
            points[i] = new Keypoint(ox[i], oy[i], os[i]);
            kx[i] = ox[i];
            ky[i] = oy[i];
        }

        var desc = new ulong[n * words];
        if (!GeoAppKernelsNative.TryBriefCompute(img.Pixels, img.Width, img.Height, kx, ky, n, desc))
            return false;

        set = new FeatureSet
        {
            Points = points,
            Descriptors = desc,
            DescriptorWords = words,
            Width = img.Width,
            Height = img.Height,
            ScaleToFull = img.Scale <= 1e-9 ? 1.0 : 1.0 / img.Scale
        };
        return true;
    }

    /// <summary>
    /// Matching z oknem wokół predykcji GNSS/nadir. Kandydat musi leżeć blisko przewidywanego piksela w B.
    /// </summary>
    public static List<(int I, int J, int Dist)> MatchGuided(
        FeatureSet a, FeatureSet b,
        Func<int, (float X, float Y)?> predictB,
        float searchRadiusPx,
        int maxDist = 80,
        double ratio = 0.90)
    {
        int words = a.DescriptorWords;
        var matches = new List<(int, int, int)>();
        var usedB = new bool[b.Points.Length];
        float r2 = searchRadiusPx * searchRadiusPx;

        for (int i = 0; i < a.Points.Length; i++)
        {
            var pred = predictB(i);
            if (pred is null) continue;
            int best = int.MaxValue, second = int.MaxValue, bestJ = -1;
            for (int j = 0; j < b.Points.Length; j++)
            {
                float dx = b.Points[j].X - pred.Value.X;
                float dy = b.Points[j].Y - pred.Value.Y;
                if (dx * dx + dy * dy > r2) continue;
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

    public static List<(int I, int J, int Dist)> Match(
        FeatureSet a, FeatureSet b, int maxDist = 72, double ratio = 0.88)
    {
        int words = a.DescriptorWords;
        var outI = new int[Math.Max(1, a.Points.Length)];
        var outJ = new int[Math.Max(1, a.Points.Length)];
        var outDist = new int[Math.Max(1, a.Points.Length)];
        if (GeoAppKernelsNative.TryHammingMatch(
                a.Descriptors, a.Points.Length, b.Descriptors, b.Points.Length,
                words, maxDist, ratio, outI, outJ, outDist, out int nMatch)
            && nMatch >= 0)
        {
            var nativeMatches = new List<(int, int, int)>(nMatch);
            for (int k = 0; k < nMatch; k++)
                nativeMatches.Add((outI[k], outJ[k], outDist[k]));
            return KeepMutual(a, b, nativeMatches, maxDist);
        }

        var matches = new List<(int, int, int)>();
        var usedB = new bool[b.Points.Length];
        var bestAforB = new int[b.Points.Length];
        Array.Fill(bestAforB, -1);
        var bestDistB = new int[b.Points.Length];
        Array.Fill(bestDistB, int.MaxValue);

        for (int j = 0; j < b.Points.Length; j++)
        {
            int best = int.MaxValue, bestI = -1;
            for (int i = 0; i < a.Points.Length; i++)
            {
                int d = Hamming(a.Descriptors, i * words, b.Descriptors, j * words, words);
                if (d < best) { best = d; bestI = i; }
            }
            bestAforB[j] = bestI;
            bestDistB[j] = best;
        }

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
            if (bestAforB[bestJ] != i) continue; // mutual nearest neighbour
            usedB[bestJ] = true;
            matches.Add((i, bestJ, best));
        }

        return matches;
    }

    private static List<(int I, int J, int Dist)> KeepMutual(
        FeatureSet a, FeatureSet b, List<(int I, int J, int Dist)> matches, int maxDist)
    {
        int words = a.DescriptorWords;
        var kept = new List<(int, int, int)>(matches.Count);
        foreach (var m in matches)
        {
            int bestI = -1, best = int.MaxValue;
            for (int i = 0; i < a.Points.Length; i++)
            {
                int d = Hamming(a.Descriptors, i * words, b.Descriptors, m.J * words, words);
                if (d < best) { best = d; bestI = i; }
            }
            if (bestI == m.I && best <= maxDist)
                kept.Add(m);
        }
        return kept;
    }

    /// <summary>
    /// Filtr geometryczny: RANSAC homografii (nadir≈płaszczyzna) — odcina fałszywe matchy.
    /// Zwraca inliers; out = liczba iteracji / best inlier count.
    /// </summary>
    public static List<(int I, int J, int Dist)> FilterHomographyRansac(
        FeatureSet a, FeatureSet b,
        List<(int I, int J, int Dist)> matches,
        int iterations = 64,
        double threshPx = 3.0,
        int minInliers = 8,
        bool keepRawOnFail = false)
    {
        if (matches.Count < minInliers)
            return keepRawOnFail ? matches : new List<(int, int, int)>();

        // Adaptive threshold: scale with working image diagonal (aerial texture jitter)
        double diag = Math.Sqrt(
            (double)Math.Max(a.Width, 1) * Math.Max(a.Width, 1) +
            (double)Math.Max(a.Height, 1) * Math.Max(a.Height, 1));
        double adaptive = Math.Clamp(diag * 0.004, 2.0, 8.0); // ~0.4% of diag
        threshPx = Math.Max(threshPx, adaptive);

        var rng = new Random(matches.Count * 17 + a.Points.Length);
        int bestCount = 0;
        bool[]? bestMask = null;
        double thr2 = threshPx * threshPx;

        for (int it = 0; it < iterations; it++)
        {
            // Sample 4 distinct matches
            int i0 = rng.Next(matches.Count);
            int i1 = rng.Next(matches.Count);
            int i2 = rng.Next(matches.Count);
            int i3 = rng.Next(matches.Count);
            if (i0 == i1 || i0 == i2 || i0 == i3 || i1 == i2 || i1 == i3 || i2 == i3)
                continue;

            var m0 = matches[i0]; var m1 = matches[i1];
            var m2 = matches[i2]; var m3 = matches[i3];
            if (!TryFitHomography4(
                    a.Points[m0.I].X, a.Points[m0.I].Y, b.Points[m0.J].X, b.Points[m0.J].Y,
                    a.Points[m1.I].X, a.Points[m1.I].Y, b.Points[m1.J].X, b.Points[m1.J].Y,
                    a.Points[m2.I].X, a.Points[m2.I].Y, b.Points[m2.J].X, b.Points[m2.J].Y,
                    a.Points[m3.I].X, a.Points[m3.I].Y, b.Points[m3.J].X, b.Points[m3.J].Y,
                    out double[] H))
                continue;

            var mask = new bool[matches.Count];
            int count = 0;
            for (int k = 0; k < matches.Count; k++)
            {
                var (ii, jj, _) = matches[k];
                double x = a.Points[ii].X, y = a.Points[ii].Y;
                ApplyH(H, x, y, out double xp, out double yp);
                double dx = xp - b.Points[jj].X;
                double dy = yp - b.Points[jj].Y;
                if (dx * dx + dy * dy <= thr2)
                {
                    mask[k] = true;
                    count++;
                }
            }

            if (count > bestCount)
            {
                bestCount = count;
                bestMask = mask;
            }
        }

        if (bestMask is null || bestCount < minInliers)
            return keepRawOnFail ? matches : new List<(int, int, int)>();

        // Don't over-prune: if inliers << raw, geometry model is likely wrong for this pair
        if (bestCount < Math.Max(minInliers, matches.Count / 4))
            return keepRawOnFail ? matches : FilterByMask(matches, bestMask, bestCount);

        return FilterByMask(matches, bestMask, bestCount);
    }

    private static List<(int I, int J, int Dist)> FilterByMask(
        List<(int I, int J, int Dist)> matches, bool[] mask, int count)
    {
        var filtered = new List<(int, int, int)>(count);
        for (int k = 0; k < matches.Count; k++)
            if (mask[k]) filtered.Add(matches[k]);
        return filtered;
    }

    private static bool TryFitHomography4(
        float x1, float y1, float u1, float v1,
        float x2, float y2, float u2, float v2,
        float x3, float y3, float u3, float v3,
        float x4, float y4, float u4, float v4,
        out double[] H)
    {
        // DLT 8×9 → nullspace via Gaussian elimination on 8×8 (h33=1)
        H = new double[9];
        double[,] a = new double[8, 9];
        void Row(int r, float x, float y, float u, float v)
        {
            a[r, 0] = -x; a[r, 1] = -y; a[r, 2] = -1;
            a[r, 3] = 0; a[r, 4] = 0; a[r, 5] = 0;
            a[r, 6] = u * x; a[r, 7] = u * y; a[r, 8] = u;
            a[r + 1, 0] = 0; a[r + 1, 1] = 0; a[r + 1, 2] = 0;
            a[r + 1, 3] = -x; a[r + 1, 4] = -y; a[r + 1, 5] = -1;
            a[r + 1, 6] = v * x; a[r + 1, 7] = v * y; a[r + 1, 8] = v;
        }
        Row(0, x1, y1, u1, v1);
        Row(2, x2, y2, u2, v2);
        Row(4, x3, y3, u3, v3);
        Row(6, x4, y4, u4, v4);

        // Solve Ah=0 with h[8]=1 via least squares on first 8 cols
        double[,] ata = new double[8, 8];
        double[] atb = new double[8];
        for (int i = 0; i < 8; i++)
        {
            for (int j = 0; j < 8; j++)
            {
                double s = 0;
                for (int r = 0; r < 8; r++)
                    s += a[r, i] * a[r, j];
                ata[i, j] = s;
            }
            double sb = 0;
            for (int r = 0; r < 8; r++)
                sb += a[r, i] * (-a[r, 8]);
            atb[i] = sb;
        }

        if (!Solve8(ata, atb, out double[] h8))
            return false;
        for (int i = 0; i < 8; i++) H[i] = h8[i];
        H[8] = 1;
        return true;
    }

    private static bool Solve8(double[,] a, double[] b, out double[] x)
    {
        x = new double[8];
        // Gaussian elimination with partial pivot
        var m = new double[8, 9];
        for (int i = 0; i < 8; i++)
        {
            for (int j = 0; j < 8; j++) m[i, j] = a[i, j];
            m[i, 8] = b[i];
        }
        for (int col = 0; col < 8; col++)
        {
            int piv = col;
            double best = Math.Abs(m[col, col]);
            for (int r = col + 1; r < 8; r++)
            {
                double v = Math.Abs(m[r, col]);
                if (v > best) { best = v; piv = r; }
            }
            if (best < 1e-12) return false;
            if (piv != col)
            {
                for (int j = 0; j < 9; j++)
                    (m[col, j], m[piv, j]) = (m[piv, j], m[col, j]);
            }
            double diag = m[col, col];
            for (int j = col; j < 9; j++) m[col, j] /= diag;
            for (int r = 0; r < 8; r++)
            {
                if (r == col) continue;
                double f = m[r, col];
                if (Math.Abs(f) < 1e-15) continue;
                for (int j = col; j < 9; j++)
                    m[r, j] -= f * m[col, j];
            }
        }
        for (int i = 0; i < 8; i++) x[i] = m[i, 8];
        return true;
    }

    private static void ApplyH(double[] H, double x, double y, out double u, out double v)
    {
        double w = H[6] * x + H[7] * y + H[8];
        if (Math.Abs(w) < 1e-12) { u = v = 0; return; }
        u = (H[0] * x + H[1] * y + H[2]) / w;
        v = (H[3] * x + H[4] * y + H[5]) / w;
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

    private static float IntensityAngle(byte[] px, int w, int h, float fx, float fy)
    {
        int cx = (int)MathF.Round(fx);
        int cy = (int)MathF.Round(fy);
        int m10 = 0, m01 = 0;
        const int rad = 7;
        for (int dy = -rad; dy <= rad; dy++)
        for (int dx = -rad; dx <= rad; dx++)
        {
            if (dx * dx + dy * dy > rad * rad) continue;
            int x = Clamp(cx + dx, 0, w - 1);
            int y = Clamp(cy + dy, 0, h - 1);
            int v = px[y * w + x];
            m10 += dx * v;
            m01 += dy * v;
        }
        return MathF.Atan2(m01, m10);
    }

    private static void ComputeBriefOriented(
        byte[] px, int w, int h, float fx, float fy, float angle, ulong[] dest, int offset)
    {
        int cx = (int)MathF.Round(fx);
        int cy = (int)MathF.Round(fy);
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
        for (int word = 0; word < 4; word++)
        {
            ulong bits = 0;
            for (int b = 0; b < 64; b++)
            {
                var (dx1, dy1) = BriefPattern[word * 64 + b];
                var (dx2, dy2) = BriefPattern[(word * 64 + b + 37) % BriefPattern.Length];
                int x1 = Clamp(cx + (int)MathF.Round(cos * dx1 - sin * dy1), 0, w - 1);
                int y1 = Clamp(cy + (int)MathF.Round(sin * dx1 + cos * dy1), 0, h - 1);
                int x2 = Clamp(cx + (int)MathF.Round(cos * dx2 - sin * dy2), 0, w - 1);
                int y2 = Clamp(cy + (int)MathF.Round(sin * dx2 + cos * dy2), 0, h - 1);
                if (px[y1 * w + x1] < px[y2 * w + x2])
                    bits |= 1UL << b;
            }
            dest[offset + word] = bits;
        }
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
