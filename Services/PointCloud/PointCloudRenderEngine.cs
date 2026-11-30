using System;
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

    public PointCloudColorMode ColorMode { get; set; } = PointCloudColorMode.Height;
    public int MaxPointsPerFrame { get; set; } = 450_000;
    public int DisplayThinningN { get; set; } = 1;
    public bool EnableDisplayThinning { get; set; }
    public byte BackgroundR { get; set; } = 0x1E;
    public byte BackgroundG { get; set; } = 0x1A;
    public byte BackgroundB { get; set; } = 0x18;
    /// <summary>Kolor referencji w trybie overlay (cyjan).</summary>
    public (byte R, byte G, byte B) OverlayReferenceColor { get; set; } = (80, 200, 230);
    /// <summary>Kolor ruchomej chmury w trybie overlay (pomarańcz).</summary>
    public (byte R, byte G, byte B) OverlayMovingColor { get; set; } = (255, 140, 40);

    public void SetCloud(PointCloudBuffer? cloud, PointCloudOctree? octree)
    {
        _cloud = cloud;
        _octree = octree;
        _progressiveDrawn = 0;
        _cursorSeed = 1;
        _cameraDirty = true;
        if (cloud is not null && cloud.Bounds.IsValid)
            _camera.Fit(cloud.Bounds);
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
        if (_bitmap is null || _cloud is null || _cloud.Count == 0 || _octree is null || _indexScratch is null || _depth is null)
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
        else if (_progressiveDrawn >= Math.Min(_cloud.Count, MaxPointsPerFrame * 4))
        {
            // już wystarczająco gęsto przy nieruchomej kamerze
            return false;
        }

        _camera.GetFrustumPlanes(_frustum);
        int stride = EnableDisplayThinning ? Math.Max(1, DisplayThinningN) : 1;
        int budget = Math.Min(MaxPointsPerFrame, _indexScratch.Length);
        int count = _octree.CollectVisible(_camera, _frustum, _indexScratch, budget, stride, ref _cursorSeed);
        _lastFramePoints = count;
        if (count == 0) return clear;

        double minZ = _cloud.Bounds.MinZ;
        double maxZ = _cloud.Bounds.MaxZ;
        double zRange = Math.Max(1e-6, maxZ - minZ);
        float minI = 0, maxI = 1;
        if (ColorMode == PointCloudColorMode.Intensity && _cloud.HasIntensity)
        {
            minI = float.PositiveInfinity;
            maxI = float.NegativeInfinity;
            // szybki sampling zakresu intensywności
            int step = Math.Max(1, _cloud.Count / 2048);
            for (int i = 0; i < _cloud.Count; i += step)
            {
                float v = _cloud.Intensity[i];
                if (v < minI) minI = v;
                if (v > maxI) maxI = v;
            }
            if (maxI <= minI) { minI = 0; maxI = 1; }
        }

        using (var fb = _bitmap.Lock())
        {
            unsafe
            {
                byte* basePtr = (byte*)fb.Address;
                int rowBytes = fb.RowBytes;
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

                    byte r, g, b;
                    if (overlay)
                    {
                        r = refCol.R; g = refCol.G; b = refCol.B;
                    }
                    else
                    {
                        SampleColor(i, wz, minZ, zRange, minI, maxI, out r, out g, out b);
                    }
                    byte* pix = basePtr + py * rowBytes + px * 4;
                    pix[0] = b;
                    pix[1] = g;
                    pix[2] = r;
                    pix[3] = 255;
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
                        // ruchoma warstwa lekko „nad” referencją przy tym samym Z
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
        }

        _progressiveDrawn += count;
        return true;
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
    private void SampleColor(int i, double wz, double minZ, double zRange, float minI, float maxI, out byte r, out byte g, out byte b)
    {
        switch (ColorMode)
        {
            case PointCloudColorMode.Rgb when _cloud!.HasRgb:
                r = _cloud.R[i]; g = _cloud.G[i]; b = _cloud.B[i];
                return;
            case PointCloudColorMode.Intensity when _cloud!.HasIntensity:
            {
                float t = (_cloud.Intensity[i] - minI) / (maxI - minI);
                Heat(t, out r, out g, out b);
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
            default:
            {
                float t = (float)((wz - minZ) / zRange);
                Heat(t, out r, out g, out b);
                return;
            }
        }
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

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
    }
}
