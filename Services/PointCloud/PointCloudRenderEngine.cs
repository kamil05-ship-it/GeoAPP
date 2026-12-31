using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Silnik renderu chmury: frustum + LOD + budżet punktów/klatkę + podwójny bufor pikseli.
/// Ulepszenia względem prostego rysowania geometrii Avalonia:
/// - zapis SoA → BGRA przez Span (bez Geometry/Ellipse per punkt),
/// - soft-Z (odrzucanie dalszych pikseli),
/// - progresywne dopełnianie klatek (cursorSeed),
/// - color ramp wysokości/intensywności bez alokacji pędzli.
/// </summary>
public sealed class PointCloudRenderEngine : IDisposable
{
    private readonly PointCloudCamera _camera = new();
    private PointCloudBuffer? _cloud;
    private PointCloudOctree? _octree;
    private PointCloudBuffer? _overlayCloud;
    private PointCloudOctree? _overlayOctree;
    private ManualFineTuneTransform? _fineTune;
    private IReadOnlyList<TrajectoryPose>? _trajectory;
    private int[]? _overlayScratch;
    private WriteableBitmap? _bitmap;
    private float[]? _depth;
    private int[]? _indexScratch;
    private readonly double[] _frustum = new double[24];
    private long _cursorSeed;
    private long _overlayCursorSeed;
    private bool _cameraDirty = true;
    private int _progressiveDrawn;
    private int _lastFramePoints;

    public PointCloudCamera Camera => _camera;
    public PointCloudBuffer? Cloud => _cloud;
    public PointCloudOctree? Octree => _octree;
    public WriteableBitmap? Bitmap => _bitmap;
    public int LastFramePoints => _lastFramePoints;
    public int ProgressiveDrawn => _progressiveDrawn;
    public bool IsCameraDirty => _cameraDirty;
    public bool FineTuneOverlayActive => _overlayCloud is not null && _fineTune is not null;
    public int TrajectoryPoseCount => _trajectory?.Count ?? 0;

    public PointCloudColorMode ColorMode { get; set; } = PointCloudColorMode.Height;
    /// <summary>Promień rysowania punktu w pikselach. 0 = jeden piksel.</summary>
    public int PointSizePx { get; set; }
    public int MaxPointsPerFrame { get; set; } = 450_000;
    public int DisplayThinningN { get; set; } = 1;
    public bool EnableDisplayThinning { get; set; }
    public bool ShowTrajectory { get; set; } = true;
    /// <summary>Gdy ColorMode=Classification: ukryj klasy (null = pokaż wszystkie).</summary>
    public HashSet<byte>? HiddenClassificationCodes { get; set; }
    /// <summary>Ukryte stanowiska / skany z listy widoczności (null = pokaż wszystkie).</summary>
    public HashSet<ushort>? HiddenStationIds { get; set; }
    public byte BackgroundR { get; set; } = 0x1E;
    public byte BackgroundG { get; set; } = 0x1A;
    public byte BackgroundB { get; set; } = 0x18;
    /// <summary>Kolor referencji w trybie overlay (cyjan).</summary>
    public (byte R, byte G, byte B) OverlayReferenceColor { get; set; } = (80, 200, 230);
    /// <summary>Kolor ruchomej chmury w trybie overlay (pomarańcz).</summary>
    public (byte R, byte G, byte B) OverlayMovingColor { get; set; } = (255, 140, 40);
    /// <summary>Kolor polilinii trajektorii 3D (żółty).</summary>
    public (byte R, byte G, byte B) TrajectoryColor { get; set; } = (255, 220, 70);

    public void SetCloud(PointCloudBuffer? cloud, PointCloudOctree? octree)
    {
        _cloud = cloud;
        _octree = octree;
        _progressiveDrawn = 0;
        _cursorSeed = 1;
        _cameraDirty = true;
        if (cloud is not null && cloud.Bounds.IsValid)
            _camera.Fit(cloud.BoundsForFit());
    }

    /// <summary>
    /// Nakłada ruchomą chmurę (po auto) z ręcznym fine-tune. Referencja = SetCloud.
    /// </summary>
    public void SetFineTuneOverlay(PointCloudBuffer? moving, PointCloudOctree? movingOctree, ManualFineTuneTransform? fineTune)
    {
        _overlayCloud = moving;
        _overlayOctree = movingOctree;
        _fineTune = fineTune;
        _overlayCursorSeed = 1;
        MarkCameraDirty();
    }

    public void ClearFineTuneOverlay()
    {
        _overlayCloud = null;
        _overlayOctree = null;
        _fineTune = null;
        MarkCameraDirty();
    }

    /// <summary>Ustawia trajektorię do podglądu jako polilinia 3D (world XYZ poz).</summary>
    public void SetTrajectory(IReadOnlyList<TrajectoryPose>? poses)
    {
        _trajectory = poses is { Count: > 0 } ? poses : null;
        MarkCameraDirty();
    }

    public void ClearTrajectory()
    {
        _trajectory = null;
        MarkCameraDirty();
    }

    public void MarkCameraDirty()
    {
        _cameraDirty = true;
        _progressiveDrawn = 0;
        _cursorSeed = Environment.TickCount64;
        _overlayCursorSeed = Environment.TickCount64;
    }

    public void NotifyFineTuneChanged()
    {
        // transformacja ręczna — pełny redraw obu warstw
        MarkCameraDirty();
    }

    public void EnsureSize(int width, int height)
    {
        width = Math.Max(16, width);
        height = Math.Max(16, height);
        if (_bitmap is not null && _bitmap.PixelSize.Width == width && _bitmap.PixelSize.Height == height)
        {
            _camera.ViewportWidth = width;
            _camera.ViewportHeight = height;
            return;
        }

        _bitmap?.Dispose();
        _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        _depth = new float[width * height];
        _indexScratch = new int[Math.Max(MaxPointsPerFrame, 1024)];
        _overlayScratch = new int[Math.Max(MaxPointsPerFrame / 2, 1024)];
        _camera.ViewportWidth = width;
        _camera.ViewportHeight = height;
        MarkCameraDirty();
    }

    /// <summary>
    /// Renderuje klatkę. Gdy kamera stoi, dopełnia punkty progresywnie (stream).
    /// Zwraca true jeśli bitmapa się zmieniła.
    /// </summary>
    public bool RenderFrame(bool forceClear)
    {
        bool hasCloud = _cloud is not null && _cloud.Count > 0 && _octree is not null;
        bool hasTrajectory = ShowTrajectory && _trajectory is { Count: > 1 };
        if (_bitmap is null || _depth is null || _indexScratch is null || (!hasCloud && !hasTrajectory))
            return false;

        int w = _bitmap.PixelSize.Width;
        int h = _bitmap.PixelSize.Height;
        bool clear = forceClear || _cameraDirty;
        if (clear)
        {
            ClearBuffers(w, h);
            _progressiveDrawn = 0;
            _cameraDirty = false;
        }
        else if (hasCloud && _progressiveDrawn >= Math.Min(_cloud!.Count, MaxPointsPerFrame * 4))
        {
            // już wystarczająco gęsto przy nieruchomej kamerze
            return false;
        }

        int stride = EnableDisplayThinning ? Math.Max(1, DisplayThinningN) : 1;
        int count = 0;
        if (hasCloud)
        {
            _camera.GetFrustumPlanes(_frustum);
            int budget = Math.Min(MaxPointsPerFrame, _indexScratch.Length);
            count = _octree!.CollectVisible(_camera, _frustum, _indexScratch, budget, stride, ref _cursorSeed);
        }
        _lastFramePoints = count;
        if (count == 0 && !hasTrajectory)
            return clear;

        using (var fb = _bitmap.Lock())
        {
            unsafe
            {
                byte* basePtr = (byte*)fb.Address;
                int rowBytes = fb.RowBytes;

                if (count > 0 && _cloud is not null)
                {
                    double minZ = _cloud.Bounds.MinZ;
                    double maxZ = _cloud.Bounds.MaxZ;
                    double zRange = Math.Max(1e-6, maxZ - minZ);
                    float minI = 0, maxI = 1;
                    double minT = 0, maxT = 1;
                    float minA = 0, maxA = 1;
                    float minD = 0, maxD = 1;
                    if (ColorMode == PointCloudColorMode.Intensity && _cloud.HasIntensity)
                        SampleScalarRange(_cloud.Intensity, _cloud.Count, out minI, out maxI);
                    if (ColorMode == PointCloudColorMode.GpsTime && _cloud.HasTime && _cloud.Time is not null)
                        SampleScalarRange(_cloud.Time, _cloud.Count, out minT, out maxT);
                    if (ColorMode == PointCloudColorMode.ScanAngle && _cloud.HasScanAngle && _cloud.ScanAngle is not null)
                        SampleAbsScalarRange(_cloud.ScanAngle, _cloud.Count, out minA, out maxA);
                    if (ColorMode == PointCloudColorMode.Density)
                    {
                        _cloud.EnsureDensity();
                        if (_cloud.HasDensity && _cloud.Density is not null)
                            SampleScalarRange(_cloud.Density, _cloud.Count, out minD, out maxD);
                    }

                    double ox = _cloud.OriginX, oy = _cloud.OriginY, oz = _cloud.OriginZ;
                    bool overlay = FineTuneOverlayActive;
                    var refCol = OverlayReferenceColor;
                    var movCol = OverlayMovingColor;

                    for (int n = 0; n < count; n++)
                    {
                        int i = _indexScratch[n];
                        double wx = ox + _cloud.X[i];
                        double wy = oy + _cloud.Y[i];
                        double wz = oz + _cloud.Z[i];
                        if (!_camera.ProjectWorld(wx, wy, wz, out float sx, out float sy, out float depth))
                            continue;

                        int px = (int)sx;
                        int py = (int)sy;
                        if ((uint)px >= (uint)w || (uint)py >= (uint)h) continue;
                        int p = py * w + px;
                        if (!clear && depth >= _depth[p] && _depth[p] > 0)
                            continue;
                        _depth[p] = depth;

                        if (!overlay
                            && ColorMode == PointCloudColorMode.Classification
                            && HiddenClassificationCodes is { Count: > 0 }
                            && _cloud.HasClassification
                            && HiddenClassificationCodes.Contains(_cloud.Classification[i]))
                            continue;
                        if (!overlay
                            && HiddenStationIds is { Count: > 0 }
                            && _cloud.HasStation
                            && _cloud.Station is not null
                            && HiddenStationIds.Contains(_cloud.Station[i]))
                            continue;

                        byte r, g, b;
                        if (overlay)
                        {
                            r = refCol.R; g = refCol.G; b = refCol.B;
                        }
                        else
                        {
                            SampleColor(i, wz, minZ, zRange, minI, maxI, minT, maxT, minA, maxA, minD, maxD, out r, out g, out b);
                        }
                        int rad = Math.Max(0, PointSizePx);
                        for (int dy = -rad; dy <= rad; dy++)
                        for (int dx = -rad; dx <= rad; dx++)
                        {
                            int qx = px + dx, qy = py + dy;
                            if ((uint)qx >= (uint)w || (uint)qy >= (uint)h) continue;
                            int qi = qy * w + qx;
                            _depth[qi] = depth;
                            byte* pix = basePtr + qy * rowBytes + qx * 4;
                            pix[0] = b;
                            pix[1] = g;
                            pix[2] = r;
                            pix[3] = 255;
                        }
                    }

                    if (overlay && _overlayCloud is not null && _overlayOctree is not null && _fineTune is not null &&
                        _overlayScratch is not null)
                    {
                        int oBudget = Math.Min(MaxPointsPerFrame / 2, _overlayScratch.Length);
                        int oCount = _overlayOctree.CollectVisible(_camera, _frustum, _overlayScratch, oBudget, stride, ref _overlayCursorSeed);
                        _lastFramePoints += oCount;
                        double oox = _overlayCloud.OriginX, ooy = _overlayCloud.OriginY, ooz = _overlayCloud.OriginZ;
                        for (int n = 0; n < oCount; n++)
                        {
                            int i = _overlayScratch[n];
                            double wx = oox + _overlayCloud.X[i];
                            double wy = ooy + _overlayCloud.Y[i];
                            double wz = ooz + _overlayCloud.Z[i];
                            _fineTune.Apply(wx, wy, wz, out double fx, out double fy, out double fz);
                            if (!_camera.ProjectWorld(fx, fy, fz, out float sx, out float sy, out float depth))
                                continue;
                            int px = (int)sx;
                            int py = (int)sy;
                            if ((uint)px >= (uint)w || (uint)py >= (uint)h) continue;
                            int p = py * w + px;
                            if (depth >= _depth[p] && _depth[p] > 0 && depth - _depth[p] > 0.02f)
                                continue;
                            _depth[p] = depth;
                            byte* pix = basePtr + py * rowBytes + px * 4;
                            pix[0] = movCol.B;
                            pix[1] = movCol.G;
                            pix[2] = movCol.R;
                            pix[3] = 255;
                        }
                    }
                }

                if (hasTrajectory)
                    DrawTrajectoryPolyline(basePtr, rowBytes, w, h);
            }
        }

        _progressiveDrawn += count;
        return true;
    }

    private unsafe void DrawTrajectoryPolyline(byte* basePtr, int rowBytes, int w, int h)
    {
        if (_trajectory is null || _trajectory.Count < 2 || _depth is null) return;
        var col = TrajectoryColor;
        for (int i = 1; i < _trajectory.Count; i++)
        {
            var a = _trajectory[i - 1];
            var b = _trajectory[i];
            bool pa = _camera.ProjectWorld(a.X, a.Y, a.Z, out float ax, out float ay, out float ad);
            bool pb = _camera.ProjectWorld(b.X, b.Y, b.Z, out float bx, out float by, out float bd);
            if (!pa && !pb) continue;
            if (!pa)
            {
                ax = bx; ay = by; ad = bd;
            }
            else if (!pb)
            {
                bx = ax; by = ay; bd = ad;
            }
            DrawScreenLine(basePtr, rowBytes, w, h, ax, ay, ad, bx, by, bd, col.R, col.G, col.B, thickness: 2);
        }

        // markery poz (3×3)
        for (int i = 0; i < _trajectory.Count; i++)
        {
            var p = _trajectory[i];
            if (!_camera.ProjectWorld(p.X, p.Y, p.Z, out float sx, out float sy, out float depth))
                continue;
            int cx = (int)sx, cy = (int)sy;
            bool endpoint = i == 0 || i == _trajectory.Count - 1;
            byte r = endpoint ? (byte)255 : col.R;
            byte g = endpoint ? (byte)80 : col.G;
            byte b = endpoint ? (byte)80 : col.B;
            int rad = endpoint ? 3 : 2;
            for (int dy = -rad; dy <= rad; dy++)
            for (int dx = -rad; dx <= rad; dx++)
            {
                int px = cx + dx, py = cy + dy;
                if ((uint)px >= (uint)w || (uint)py >= (uint)h) continue;
                int idx = py * w + px;
                _depth[idx] = Math.Max(0.001f, depth - 0.05f);
                byte* pix = basePtr + py * rowBytes + px * 4;
                pix[0] = b; pix[1] = g; pix[2] = r; pix[3] = 255;
            }
        }
    }

    private unsafe void DrawScreenLine(
        byte* basePtr, int rowBytes, int w, int h,
        float x0, float y0, float d0, float x1, float y1, float d1,
        byte r, byte g, byte b, int thickness)
    {
        if (_depth is null) return;
        int ix0 = (int)MathF.Round(x0), iy0 = (int)MathF.Round(y0);
        int ix1 = (int)MathF.Round(x1), iy1 = (int)MathF.Round(y1);
        int dx = Math.Abs(ix1 - ix0), sx = ix0 < ix1 ? 1 : -1;
        int dy = -Math.Abs(iy1 - iy0), sy = iy0 < iy1 ? 1 : -1;
        int err = dx + dy;
        int steps = Math.Max(dx, -dy) + 1;
        int step = 0;
        while (true)
        {
            float t = steps <= 1 ? 0f : step / (float)(steps - 1);
            float depth = d0 + (d1 - d0) * t - 0.02f;
            for (int oy = -thickness + 1; oy <= thickness - 1; oy++)
            for (int ox = -thickness + 1; ox <= thickness - 1; ox++)
            {
                int px = ix0 + ox, py = iy0 + oy;
                if ((uint)px >= (uint)w || (uint)py >= (uint)h) continue;
                int idx = py * w + px;
                if (_depth[idx] > 0 && depth > _depth[idx] + 0.5f) continue;
                _depth[idx] = Math.Max(0.001f, depth);
                byte* pix = basePtr + py * rowBytes + px * 4;
                pix[0] = b; pix[1] = g; pix[2] = r; pix[3] = 255;
            }
            if (ix0 == ix1 && iy0 == iy1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; ix0 += sx; }
            if (e2 <= dx) { err += dx; iy0 += sy; }
            step++;
            if (step > 20000) break;
        }
    }

    private void ClearBuffers(int w, int h)
    {
        if (_bitmap is null || _depth is null) return;
        Array.Clear(_depth);
        using var fb = _bitmap.Lock();
        unsafe
        {
            byte* p = (byte*)fb.Address;
            int total = fb.RowBytes * h;
            for (int i = 0; i < total; i += 4)
            {
                p[i] = BackgroundB;
                p[i + 1] = BackgroundG;
                p[i + 2] = BackgroundR;
                p[i + 3] = 255;
            }
        }

        // draw simple ground grid cue via sparse lines would be expensive; skip
        _ = w;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SampleColor(
        int i, double wz, double minZ, double zRange,
        float minI, float maxI,
        double minT, double maxT,
        float minA, float maxA,
        float minD, float maxD,
        out byte r, out byte g, out byte b)
    {
        switch (ColorMode)
        {
            case PointCloudColorMode.Rgb when _cloud!.HasRgb:
                r = _cloud.R[i]; g = _cloud.G[i]; b = _cloud.B[i];
                return;
            case PointCloudColorMode.Intensity when _cloud!.HasIntensity:
            {
                float t = (_cloud.Intensity[i] - minI) / (maxI - minI);
                Gray(t, out r, out g, out b);
                return;
            }
            case PointCloudColorMode.Uniform:
                r = 120; g = 200; b = 255;
                return;
            case PointCloudColorMode.Classification when _cloud!.HasClassification:
            {
                var (cr, cg, cb) = AsprsClassification.ColorFor(_cloud.Classification[i]);
                r = cr; g = cg; b = cb;
                return;
            }
            case PointCloudColorMode.Station when _cloud!.HasStation && _cloud.Station is not null:
                DiscreteIdColor(_cloud.Station[i], out r, out g, out b);
                return;
            case PointCloudColorMode.Epoch when _cloud!.HasEpoch && _cloud.Epoch is not null:
                DiscreteIdColor(_cloud.Epoch[i], out r, out g, out b);
                return;
            case PointCloudColorMode.GpsTime when _cloud!.HasTime && _cloud.Time is not null:
            {
                float t = (float)((_cloud.Time[i] - minT) / Math.Max(1e-9, maxT - minT));
                Heat(t, out r, out g, out b);
                return;
            }
            case PointCloudColorMode.ReturnNumber when _cloud!.HasReturnNumber && _cloud.ReturnNumber is not null:
                DiscreteIdColor(_cloud.ReturnNumber[i], out r, out g, out b);
                return;
            case PointCloudColorMode.ScanAngle when _cloud!.HasScanAngle && _cloud.ScanAngle is not null:
            {
                float t = (MathF.Abs(_cloud.ScanAngle[i]) - minA) / Math.Max(1e-6f, maxA - minA);
                Heat(t, out r, out g, out b);
                return;
            }
            case PointCloudColorMode.Density when _cloud!.HasDensity && _cloud.Density is not null:
            {
                float t = (_cloud.Density[i] - minD) / Math.Max(1e-6f, maxD - minD);
                Heat(t, out r, out g, out b);
                return;
            }
            default:
            {
                float t = (float)((wz - minZ) / zRange);
                Heat(t, out r, out g, out b);
                return;
            }
        }
    }

    private static void SampleScalarRange(float[] values, int count, out float min, out float max)
    {
        min = float.PositiveInfinity;
        max = float.NegativeInfinity;
        int step = Math.Max(1, count / 2048);
        for (int i = 0; i < count; i += step)
        {
            float v = values[i];
            if (v < min) min = v;
            if (v > max) max = v;
        }
        if (!(max > min)) { min = 0; max = 1; }
    }

    private static void SampleScalarRange(double[] values, int count, out double min, out double max)
    {
        min = double.PositiveInfinity;
        max = double.NegativeInfinity;
        int step = Math.Max(1, count / 2048);
        for (int i = 0; i < count; i += step)
        {
            double v = values[i];
            if (v < min) min = v;
            if (v > max) max = v;
        }
        if (!(max > min)) { min = 0; max = 1; }
    }

    private static void SampleAbsScalarRange(float[] values, int count, out float min, out float max)
    {
        min = float.PositiveInfinity;
        max = float.NegativeInfinity;
        int step = Math.Max(1, count / 2048);
        for (int i = 0; i < count; i += step)
        {
            float v = MathF.Abs(values[i]);
            if (v < min) min = v;
            if (v > max) max = v;
        }
        if (!(max > min)) { min = 0; max = 1; }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void DiscreteIdColor(int id, out byte r, out byte g, out byte b)
    {
        // stabilna paleta HSV-ish po ID (bez alokacji)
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

    /// <summary>Intensywność: ciemnoszary → biały (niska→wysoka).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Gray(float t, out byte r, out byte g, out byte b)
    {
        t = Math.Clamp(t, 0f, 1f);
        // floor ~32 so very dark returns stay visible on black viewport
        byte v = (byte)(32 + t * 223f);
        r = g = b = v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Heat(float t, out byte r, out byte g, out byte b)
    {
        t = Math.Clamp(t, 0f, 1f);
        // niebieski → cyjan → zielony → żółty → czerwony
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

    /// <summary>Najbliższy punkt chmury pod kursorem ekranu (do linii Z denoise).</summary>
    public bool TryPickNearestWorld(float screenX, float screenY, out double wx, out double wy, out double wz, float maxPx = 14f)
    {
        wx = wy = wz = 0;
        if (_cloud is null || _cloud.Count == 0) return false;
        float best = maxPx * maxPx;
        int bestI = -1;
        float bestDepth = float.MaxValue;
        int step = Math.Max(1, _cloud.Count / 250_000);
        double ox = _cloud.OriginX, oy = _cloud.OriginY, oz = _cloud.OriginZ;
        for (int i = 0; i < _cloud.Count; i += step)
        {
            double x = ox + _cloud.X[i];
            double y = oy + _cloud.Y[i];
            double z = oz + _cloud.Z[i];
            if (!_camera.ProjectWorld(x, y, z, out float sx, out float sy, out float depth))
                continue;
            float dx = sx - screenX, dy = sy - screenY;
            float d2 = dx * dx + dy * dy;
            if (d2 < best || (Math.Abs(d2 - best) < 1e-3f && depth < bestDepth))
            {
                best = d2;
                bestDepth = depth;
                bestI = i;
                wx = x; wy = y; wz = z;
            }
        }
        return bestI >= 0;
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
    }
}
