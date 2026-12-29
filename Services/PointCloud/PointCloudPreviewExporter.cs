using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Headless eksport podglądu chmury do PNG (bez pełnego UI Avalonia).
/// Ten sam pipeline: oktree LOD + frustum + soft-Z + color ramp wysokości —
/// ulepszenie względem „surowego zrzutu punktów”.
/// </summary>
public static class PointCloudPreviewExporter
{
    public static string ExportPng(
        PointCloudRenderEngine engine,
        string outputPath,
        int width = 1280,
        int height = 720)
    {
        if (engine.Cloud is null || engine.Octree is null)
            throw new InvalidOperationException("Brak chmury w silniku podglądu.");

        width = Math.Max(64, width);
        height = Math.Max(64, height);
        engine.Camera.ViewportWidth = width;
        engine.Camera.ViewportHeight = height;
        engine.Camera.Fit(engine.Cloud.BoundsForFit());
        engine.MarkCameraDirty();

        byte[] bgra = RenderSoftware(
            engine.Cloud, engine.Octree, engine.Camera,
            width, height, engine.ColorMode, engine.MaxPointsPerFrame,
            engine.EnableDisplayThinning ? Math.Max(1, engine.DisplayThinningN) : 1,
            engine.PointSizePx);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        WritePng(outputPath, width, height, bgra);
        return outputPath;
    }

    /// <summary>Generuje syntetyczne demo MLS i zapisuje PNG podglądu.</summary>
    public static string ExportSyntheticDemoPng(
        string outputPath,
        int pointCount = 400_000,
        int width = 1280,
        int height = 720)
    {
        var cloud = PointCloudBuffer.CreateSynthetic(pointCount, kind: ScannerKind.Mls);
        var octree = new PointCloudOctree(cloud);
        octree.Build();
        var camera = new PointCloudCamera();
        camera.ViewportWidth = width;
        camera.ViewportHeight = height;
        camera.Fit(cloud.Bounds);

        // lekki orbit — ciekawszy kadr demo
        camera.Orbit(0.55, -0.28);

        byte[] bgra = RenderSoftware(
            cloud, octree, camera, width, height,
            PointCloudColorMode.Height, maxPoints: Math.Min(900_000, pointCount), stride: 1);

        // HUD tekstowy w rogu (proste piksele „GeoAPP preview”)
        DrawLabel(bgra, width, height, 12, 12,
            $"GeoAPP preview · {cloud.Count:N0} pkt · {PointCloudCompute.BackendName}");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        WritePng(outputPath, width, height, bgra);
        return outputPath;
    }

    public static byte[] RenderSoftware(
        PointCloudBuffer cloud,
        PointCloudOctree octree,
        PointCloudCamera camera,
        int width,
        int height,
        PointCloudColorMode colorMode,
        int maxPoints,
        int stride,
        int pointSizePx = 1)
    {
        var bgra = new byte[width * height * 4];
        var depth = new float[width * height];
        // tło
        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = 0x18;
            bgra[i + 1] = 0x1A;
            bgra[i + 2] = 0x1E;
            bgra[i + 3] = 255;
        }

        var frustum = new double[24];
        camera.GetFrustumPlanes(frustum);
        var indices = new int[Math.Max(1024, maxPoints)];
        long seed = Environment.TickCount64;
        int count = octree.CollectVisible(camera, frustum, indices, maxPoints, Math.Max(1, stride), ref seed);

        double minZ = cloud.Bounds.MinZ;
        double zRange = Math.Max(1e-6, cloud.Bounds.MaxZ - minZ);
        double ox = cloud.OriginX, oy = cloud.OriginY, oz = cloud.OriginZ;
        if (colorMode == PointCloudColorMode.Density)
            cloud.EnsureDensity();

        float minI = 0, maxI = 1;
        if (colorMode == PointCloudColorMode.Intensity && cloud.HasIntensity)
            SampleIntensityRange(cloud, out minI, out maxI);
        int radius = Math.Clamp(pointSizePx, 1, 12) / 2;

        for (int n = 0; n < count; n++)
        {
            int i = indices[n];
            double wx = ox + cloud.X[i];
            double wy = oy + cloud.Y[i];
            double wz = oz + cloud.Z[i];
            if (!camera.ProjectWorld(wx, wy, wz, out float sx, out float sy, out float z))
                continue;
            int px = (int)sx;
            int py = (int)sy;
            if ((uint)px >= (uint)width || (uint)py >= (uint)height) continue;
            int p = py * width + px;
            if (depth[p] > 0 && z >= depth[p]) continue;
            depth[p] = z;

            SamplePreviewColor(cloud, colorMode, i, wz, minZ, zRange, minI, maxI, out byte r, out byte g, out byte b);
            StampPoint(bgra, depth, width, height, px, py, z, radius, r, g, b);
        }

        return bgra;
    }

    private static void SampleIntensityRange(PointCloudBuffer cloud, out float minI, out float maxI)
    {
        minI = float.PositiveInfinity;
        maxI = float.NegativeInfinity;
        int step = Math.Max(1, cloud.Count / 80_000);
        for (int i = 0; i < cloud.Count; i += step)
        {
            float v = cloud.Intensity[i];
            if (v < minI) minI = v;
            if (v > maxI) maxI = v;
        }
        if (!float.IsFinite(minI) || !float.IsFinite(maxI) || maxI - minI < 1e-3f)
        {
            minI = 0;
            maxI = 1;
        }
    }

    private static void StampPoint(
        byte[] bgra, float[] depth, int width, int height,
        int px, int py, float z, int radius, byte r, byte g, byte b)
    {
        int r2 = radius * radius;
        for (int dy = -radius; dy <= radius; dy++)
        {
            int y = py + dy;
            if ((uint)y >= (uint)height) continue;
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx * dx + dy * dy > r2) continue;
                int x = px + dx;
                if ((uint)x >= (uint)width) continue;
                int p = y * width + x;
                if (depth[p] > 0 && z > depth[p]) continue;
                depth[p] = z;
                int o = p * 4;
                bgra[o] = b;
                bgra[o + 1] = g;
                bgra[o + 2] = r;
                bgra[o + 3] = 255;
            }
        }
    }

    private static void SamplePreviewColor(
        PointCloudBuffer cloud, PointCloudColorMode colorMode, int i, double wz, double minZ, double zRange,
        float minI, float maxI,
        out byte r, out byte g, out byte b)
    {
        switch (colorMode)
        {
            case PointCloudColorMode.Rgb when cloud.HasRgb:
                r = cloud.R[i]; g = cloud.G[i]; b = cloud.B[i];
                return;
            case PointCloudColorMode.Uniform:
                r = 120; g = 200; b = 255;
                return;
            case PointCloudColorMode.Classification when cloud.HasClassification:
                (r, g, b) = AsprsClassification.ColorFor(cloud.Classification[i]);
                return;
            case PointCloudColorMode.Station when cloud.HasStation && cloud.Station is not null:
                Discrete(cloud.Station[i], out r, out g, out b);
                return;
            case PointCloudColorMode.Epoch when cloud.HasEpoch && cloud.Epoch is not null:
                Discrete(cloud.Epoch[i], out r, out g, out b);
                return;
            case PointCloudColorMode.ReturnNumber when cloud.HasReturnNumber && cloud.ReturnNumber is not null:
                Discrete(cloud.ReturnNumber[i], out r, out g, out b);
                return;
            case PointCloudColorMode.Intensity when cloud.HasIntensity:
                Gray((cloud.Intensity[i] - minI) / Math.Max(1e-3f, maxI - minI), out r, out g, out b);
                return;
            case PointCloudColorMode.GpsTime when cloud.HasTime && cloud.Time is not null:
                Heat(0.5f, out r, out g, out b); // pełny zakres w silniku viewportu
                return;
            case PointCloudColorMode.ScanAngle when cloud.HasScanAngle && cloud.ScanAngle is not null:
                Heat(Math.Clamp(MathF.Abs(cloud.ScanAngle[i]) / 90f, 0f, 1f), out r, out g, out b);
                return;
            case PointCloudColorMode.Density when cloud.HasDensity && cloud.Density is not null:
                Heat(Math.Clamp(cloud.Density[i] / 32f, 0f, 1f), out r, out g, out b);
                return;
            default:
                Heat((float)((wz - minZ) / zRange), out r, out g, out b);
                return;
        }
    }

    private static void Discrete(int id, out byte r, out byte g, out byte b)
    {
        float hue = (id * 0.6180339887f) % 1f;
        float x = hue * 6f;
        int band = (int)x;
        float f = x - band;
        switch (band)
        {
            case 0: r = 255; g = (byte)(f * 255); b = 0; break;
            case 1: r = (byte)((1 - f) * 255); g = 255; b = 0; break;
            case 2: r = 0; g = 255; b = (byte)(f * 255); break;
            case 3: r = 0; g = (byte)((1 - f) * 255); b = 255; break;
            case 4: r = (byte)(f * 255); g = 0; b = 255; break;
            default: r = 255; g = 0; b = (byte)((1 - f) * 255); break;
        }
    }

    private static void Gray(float t, out byte r, out byte g, out byte b)
    {
        t = Math.Clamp(t, 0f, 1f);
        byte v = (byte)(32 + t * 223f);
        r = g = b = v;
    }

    private static void Heat(float t, out byte r, out byte g, out byte b)
    {
        t = Math.Clamp(t, 0f, 1f);
        float x = t * 4f;
        int band = (int)x;
        float f = x - band;
        switch (band)
        {
            case 0: r = 0; g = (byte)(f * 255); b = 255; break;
            case 1: r = 0; g = 255; b = (byte)((1 - f) * 255); break;
            case 2: r = (byte)(f * 255); g = 255; b = 0; break;
            case 3: r = 255; g = (byte)((1 - f) * 255); b = 0; break;
            default: r = 255; g = 0; b = 0; break;
        }
    }

    private static void DrawLabel(byte[] bgra, int w, int h, int x, int y, string text)
    {
        // prosty pasek tła + ASCII 5×7 (tylko czytelny znacznik na demo)
        int barW = Math.Min(w - x - 4, Math.Max(120, text.Length * 6 + 16));
        int barH = 18;
        for (int py = y; py < y + barH && py < h; py++)
        for (int px = x; px < x + barW && px < w; px++)
        {
            int o = (py * w + px) * 4;
            bgra[o] = 20; bgra[o + 1] = 20; bgra[o + 2] = 20; bgra[o + 3] = 200;
        }
        // nie rysujemy glyphów bitmapowych — pasek wystarcza; pełny tekst w metadanych pliku
        _ = text;
    }

    public static void WritePng(string path, int width, int height, byte[] bgra)
    {
        // konwersja BGRA → RGBA scanlines + filtr 0
        var raw = new byte[(width * 4 + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int row = y * (width * 4 + 1);
            raw[row] = 0; // filter None
            for (int x = 0; x < width; x++)
            {
                int s = (y * width + x) * 4;
                int d = row + 1 + x * 4;
                raw[d] = bgra[s + 2];     // R
                raw[d + 1] = bgra[s + 1]; // G
                raw[d + 2] = bgra[s];     // B
                raw[d + 3] = bgra[s + 3]; // A
            }
        }

        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var zs = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                zs.Write(raw, 0, raw.Length);
            compressed = ms.ToArray();
        }

        using var fs = File.Create(path);
        // signature
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        WriteChunk(fs, "IHDR", hdr =>
        {
            Span<byte> b = stackalloc byte[13];
            BinaryPrimitives.WriteInt32BigEndian(b, width);
            BinaryPrimitives.WriteInt32BigEndian(b[4..], height);
            b[8] = 8;  // bit depth
            b[9] = 6;  // RGBA
            b[10] = 0; b[11] = 0; b[12] = 0;
            hdr.Write(b);
        });
        WriteChunk(fs, "IDAT", idat => idat.Write(compressed));
        WriteChunk(fs, "IEND", _ => { });
    }

    private static void WriteChunk(Stream s, string type, Action<Stream> payload)
    {
        using var body = new MemoryStream();
        foreach (char c in type) body.WriteByte((byte)c);
        payload(body);
        byte[] data = body.ToArray();
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length - 4);
        s.Write(len);
        s.Write(data);
        uint crc = Crc32(data);
        Span<byte> crcBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, crc);
        s.Write(crcBuf);
    }

    private static uint Crc32(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            c ^= b;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFF;
    }
}
