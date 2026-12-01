using System;
using SkiaSharp;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Cue'y sceny (depth względna + semantyka) z klasycznych heurystyk obrazu.
/// Używane jako preset Classical oraz fallback gdy ORT niedostępny / graf niepasujący.
/// </summary>
public static class VideoSceneRecognition
{
    /// <summary>0=other/object, 1=sky, 2=ground/road, 3=vegetation, 4=building-ish.</summary>
    public enum SemanticCue : byte
    {
        Object = 0,
        Sky = 1,
        Ground = 2,
        Vegetation = 3,
        Building = 4
    }

    public sealed class FrameCues
    {
        public required float[,] Depth01 { get; init; }
        public required byte[,] Semantic { get; init; }
        public required float[,] Edge { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public string Source { get; init; } = "classical";
    }

    public static FrameCues ComputeClassical(SKBitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var depth = new float[h, w];
        var sem = new byte[h, w];
        var edge = new float[h, w];

        // Sobel-lite + HSV heuristics (downscale loop — pełna rozdzielczość OK dla typowych klatek video)
        for (int y = 1; y < h - 1; y++)
        for (int x = 1; x < w - 1; x++)
        {
            var c = bmp.GetPixel(x, y);
            float rf = c.Red / 255f, gf = c.Green / 255f, bf = c.Blue / 255f;
            float max = Math.Max(rf, Math.Max(gf, bf));
            float min = Math.Min(rf, Math.Min(gf, bf));
            float v = max;
            float s = max <= 1e-6f ? 0 : (max - min) / max;

            // gradient
            var cx1 = bmp.GetPixel(x + 1, y);
            var cx0 = bmp.GetPixel(x - 1, y);
            var cy1 = bmp.GetPixel(x, y + 1);
            var cy0 = bmp.GetPixel(x, y - 1);
            float gx = Luma(cx1) - Luma(cx0);
            float gy = Luma(cy1) - Luma(cy0);
            float e = MathF.Sqrt(gx * gx + gy * gy);
            edge[y, x] = e;

            // relative depth: lower in frame + low edge → farther sky; high edge → nearer structure
            float vNorm = y / (float)Math.Max(1, h - 1);
            float d = 0.25f + 0.55f * vNorm + 0.35f * Math.Clamp(e * 2f, 0, 1);
            // bright unsaturated top → sky farther
            if (vNorm < 0.45f && s < 0.25f && v > 0.55f)
                d *= 0.55f;
            depth[y, x] = Math.Clamp(d, 0.05f, 1.5f);

            sem[y, x] = (byte)ClassifyCue(rf, gf, bf, s, v, vNorm, e);
        }

        // border fill
        for (int y = 0; y < h; y++)
        {
            depth[y, 0] = depth[y, Math.Min(1, w - 1)];
            depth[y, w - 1] = depth[y, Math.Max(0, w - 2)];
            edge[y, 0] = edge[y, Math.Min(1, w - 1)];
            edge[y, w - 1] = edge[y, Math.Max(0, w - 2)];
            sem[y, 0] = sem[y, Math.Min(1, w - 1)];
            sem[y, w - 1] = sem[y, Math.Max(0, w - 2)];
        }
        for (int x = 0; x < w; x++)
        {
            depth[0, x] = depth[Math.Min(1, h - 1), x];
            depth[h - 1, x] = depth[Math.Max(0, h - 2), x];
            edge[0, x] = edge[Math.Min(1, h - 1), x];
            edge[h - 1, x] = edge[Math.Max(0, h - 2), x];
            sem[0, x] = sem[Math.Min(1, h - 1), x];
            sem[h - 1, x] = sem[Math.Max(0, h - 2), x];
        }

        NormalizeInPlace(depth);
        return new FrameCues
        {
            Depth01 = depth,
            Semantic = sem,
            Edge = edge,
            Width = w,
            Height = h,
            Source = "classical"
        };
    }

    public static FrameCues FromOnnxDepth(SKBitmap bmp, float[,] depthMap)
    {
        var classic = ComputeClassical(bmp);
        int h = classic.Height, w = classic.Width;
        int mh = depthMap.GetLength(0), mw = depthMap.GetLength(1);
        var depth = new float[h, w];
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        for (int y = 0; y < mh; y++)
        for (int x = 0; x < mw; x++)
        {
            float v = depthMap[y, x];
            if (v < min) min = v;
            if (v > max) max = v;
        }
        float span = Math.Max(1e-6f, max - min);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int sy = Math.Clamp(y * mh / h, 0, mh - 1);
            int sx = Math.Clamp(x * mw / w, 0, mw - 1);
            // Depth Anything: larger = closer typically — invert to distance-like 0..1 far→near shells
            float inv = 1f - (depthMap[sy, sx] - min) / span;
            depth[y, x] = Math.Clamp(0.15f + 0.85f * inv, 0.05f, 1.2f);
        }
        return new FrameCues
        {
            Depth01 = depth,
            Semantic = classic.Semantic,
            Edge = classic.Edge,
            Width = w,
            Height = h,
            Source = "onnx-depth+classical-sem"
        };
    }

    public static FrameCues FromOnnxSemantic(SKBitmap bmp, float[,] classMap)
    {
        var classic = ComputeClassical(bmp);
        int h = classic.Height, w = classic.Width;
        int mh = classMap.GetLength(0), mw = classMap.GetLength(1);
        var sem = new byte[h, w];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int sy = Math.Clamp(y * mh / h, 0, mh - 1);
            int sx = Math.Clamp(x * mw / w, 0, mw - 1);
            sem[y, x] = MapDatasetClassToCue((int)classMap[sy, sx]);
        }
        return new FrameCues
        {
            Depth01 = classic.Depth01,
            Semantic = sem,
            Edge = classic.Edge,
            Width = w,
            Height = h,
            Source = "onnx-semantic+classical-depth"
        };
    }

    public static FrameCues Merge(FrameCues a, FrameCues b)
    {
        int h = a.Height, w = a.Width;
        var depth = new float[h, w];
        var sem = new byte[h, w];
        var edge = new float[h, w];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            depth[y, x] = 0.5f * (a.Depth01[y, x] + Sample(b.Depth01, b.Height, b.Width, y, x, h, w));
            edge[y, x] = Math.Max(a.Edge[y, x], Sample(b.Edge, b.Height, b.Width, y, x, h, w));
            byte sb = SampleByte(b.Semantic, b.Height, b.Width, y, x, h, w);
            sem[y, x] = a.Semantic[y, x] == (byte)SemanticCue.Object ? sb : a.Semantic[y, x];
        }
        return new FrameCues
        {
            Depth01 = depth,
            Semantic = sem,
            Edge = edge,
            Width = w,
            Height = h,
            Source = a.Source + "+" + b.Source
        };
    }

    /// <summary>Temporal stabilize: blend with previous depth (exponential).</summary>
    public static void StabilizeDepth(FrameCues current, float[,]? prevDepth, float alpha = 0.65f)
    {
        if (prevDepth is null) return;
        int h = current.Height, w = current.Width;
        int ph = prevDepth.GetLength(0), pw = prevDepth.GetLength(1);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float p = Sample(prevDepth, ph, pw, y, x, h, w);
            current.Depth01[y, x] = alpha * current.Depth01[y, x] + (1 - alpha) * p;
        }
    }

    public static float SampleDepthMeters(FrameCues cues, int px, int py, double nearM, double farM)
    {
        px = Math.Clamp(px, 0, cues.Width - 1);
        py = Math.Clamp(py, 0, cues.Height - 1);
        float d01 = Math.Clamp(cues.Depth01[py, px], 0.01f, 1.5f);
        return (float)(nearM + (farM - nearM) * d01);
    }

    public static bool KeepForCloud(byte semantic, bool dropSky = true)
    {
        if (!dropSky) return true;
        return semantic != (byte)SemanticCue.Sky;
    }

    public static float DensifyWeight(byte semantic, float edge)
    {
        float w = 1f + Math.Clamp(edge * 3f, 0, 2f);
        return semantic switch
        {
            (byte)SemanticCue.Building => w * 1.35f,
            (byte)SemanticCue.Vegetation => w * 1.15f,
            (byte)SemanticCue.Ground => w * 0.85f,
            (byte)SemanticCue.Sky => 0.15f,
            _ => w
        };
    }

    private static SemanticCue ClassifyCue(float r, float g, float b, float s, float v, float vNorm, float edge)
    {
        if (vNorm < 0.42f && s < 0.28f && v > 0.5f) return SemanticCue.Sky;
        if (vNorm > 0.62f && s < 0.35f && edge < 0.08f) return SemanticCue.Ground;
        if (g > r * 1.08f && g > b * 1.05f && s > 0.18f) return SemanticCue.Vegetation;
        if (edge > 0.12f && s < 0.45f && vNorm > 0.25f && vNorm < 0.85f) return SemanticCue.Building;
        return SemanticCue.Object;
    }

    /// <summary>Przybliżone mapowanie klas COCO/VOC FCN/DeepLab → cue GeoAPP.</summary>
    public static byte MapDatasetClassToCue(int classId) => classId switch
    {
        // VOC-ish: 0=bg, 1=aero, … 9=chair, 11=table often unused; sky sometimes absent
        0 => (byte)SemanticCue.Object, // background
        // COCO stuff-ish / common FCN outputs vary — heuristics by id ranges
        _ when classId is 10 or 119 or 134 => (byte)SemanticCue.Sky, // rough
        _ when classId is 7 or 8 or 14 or 15 or 16 or 17 or 18 or 19 => (byte)SemanticCue.Ground, // vehicle/road-ish
        _ when classId is 9 or 21 or 22 or 23 or 24 or 25 => (byte)SemanticCue.Vegetation,
        _ when classId is 1 or 2 or 3 or 4 or 5 or 6 or 11 or 12 or 13 => (byte)SemanticCue.Building,
        _ => (byte)SemanticCue.Object
    };

    private static float Luma(SKColor c) => (0.299f * c.Red + 0.587f * c.Green + 0.114f * c.Blue) / 255f;

    private static void NormalizeInPlace(float[,] m)
    {
        int h = m.GetLength(0), w = m.GetLength(1);
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float v = m[y, x];
            if (v < min) min = v;
            if (v > max) max = v;
        }
        float span = Math.Max(1e-6f, max - min);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            m[y, x] = (m[y, x] - min) / span;
    }

    private static float Sample(float[,] m, int mh, int mw, int y, int x, int h, int w)
    {
        int sy = Math.Clamp(y * mh / Math.Max(1, h), 0, mh - 1);
        int sx = Math.Clamp(x * mw / Math.Max(1, w), 0, mw - 1);
        return m[sy, sx];
    }

    private static byte SampleByte(byte[,] m, int mh, int mw, int y, int x, int h, int w)
    {
        int sy = Math.Clamp(y * mh / Math.Max(1, h), 0, mh - 1);
        int sx = Math.Clamp(x * mw / Math.Max(1, w), 0, mw - 1);
        return m[sy, sx];
    }
}
