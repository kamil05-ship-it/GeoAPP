using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GeoAPP.Models;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Views.Controls;

/// <summary>
/// Viewport Avalonia z pętlą klatek, orbit/pan/zoom i silnikiem LOD/frustum.
/// Tryb FineTune: LMB obraca ruchomą chmurę, Shift/MMB przesuwa (po auto-wyrównaniu).
/// </summary>
public sealed class PointCloudViewportControl : Control
{
    private readonly PointCloudRenderEngine _engine = new();
    private readonly DispatcherTimer _timer;
    private Point? _lastPointer;
    private bool _orbiting;
    private bool _panning;
    private bool _fineRotating;
    private bool _fineTranslating;
    private DateTime _lastFrameUtc = DateTime.MinValue;
    private DateTime _hudFpsStamp = DateTime.UtcNow;
    private int _hudFrames;
    private double _hudFps;
    private string _overlay = "Brak chmury — zaimportuj LAS/PLY/XYZ lub wczytaj przykład.";
    private ViewportInteractionMode _interactionMode = ViewportInteractionMode.Navigate;
    private ManualFineTuneTransform? _fineTune;

    public PointCloudViewportControl()
    {
        ClipToBounds = true;
        Focusable = true;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => Tick();
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    public PointCloudRenderEngine Engine => _engine;

    public event Action? FineTuneChanged;
    /// <summary>Pick linii Z: (mode, worldX, worldY, worldZ).</summary>
    public event Action<ViewportInteractionMode, double, double, double>? HeightLinePicked;

    public string OverlayText
    {
        get => _overlay;
        set
        {
            _overlay = value;
            InvalidateVisual();
        }
    }

    public ViewportInteractionMode InteractionMode
    {
        get => _interactionMode;
        set
        {
            _interactionMode = value;
            InvalidateVisual();
        }
    }

    public ManualFineTuneTransform? FineTune
    {
        get => _fineTune;
        set => _fineTune = value;
    }

    public void InvalidateCloud()
    {
        _engine.MarkCameraDirty();
        InvalidateVisual();
    }

    private void Tick()
    {
        if (Bounds.Width < 8 || Bounds.Height < 8) return;

        int fpsLimit = 60;
        bool vsync = false;
        try
        {
            AppSettings settings = SettingsManager.LoadSettings();
            if (settings.IsGpuFpsLimitEnabled)
                fpsLimit = Math.Clamp(settings.GpuMaxFps, 1, 500);
            else
                fpsLimit = 500;
            vsync = settings.IsVSyncEnabled;
        }
        catch
        {
            // ignore settings IO during render
        }

        double minMs = 1000.0 / fpsLimit;
        if (vsync) minMs = Math.Max(minMs, 1000.0 / 60);
        var now = DateTime.UtcNow;
        if ((now - _lastFrameUtc).TotalMilliseconds < minMs)
            return;
        _lastFrameUtc = now;

        int w = Math.Max(16, (int)Bounds.Width);
        int h = Math.Max(16, (int)Bounds.Height);
        _engine.EnsureSize(w, h);
        if (_engine.RenderFrame(forceClear: false))
            InvalidateVisual();

        _hudFrames++;
        double elapsed = (now - _hudFpsStamp).TotalSeconds;
        if (elapsed >= 0.75)
        {
            _hudFps = _hudFrames / Math.Max(1e-6, elapsed);
            _hudFrames = 0;
            _hudFpsStamp = now;
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rect = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x1A, 0x18)), rect);

        WriteableBitmap? bmp = _engine.Bitmap;
        if (bmp is not null)
            context.DrawImage(bmp, new Rect(0, 0, bmp.PixelSize.Width, bmp.PixelSize.Height));

        string modeHint = _interactionMode switch
        {
            ViewportInteractionMode.FineTune =>
                "\nFINE-TUNE: LMB obrót ruchomej · Shift/MMB przesuw · Alt+LMB kamera · scroll zoom",
            ViewportInteractionMode.PickHighZLine =>
                "\nPICK Z max: LPM = linia wysokości (clip za wysoko) · PPM anuluj",
            ViewportInteractionMode.PickLowZLine =>
                "\nPICK Z min: LPM = linia wysokości (clip poniżej gruntu) · PPM anuluj",
            _ => "\nLPM orbit · Shift/PPM pan · scroll zoom"
        };

        var overlay = new FormattedText(
            $"{_overlay}\n≈{_hudFps:0} FPS · pts/frame={_engine.LastFramePoints} · progressive={_engine.ProgressiveDrawn}" +
            (_engine.EnableDisplayThinning ? $" · thin n={_engine.DisplayThinningN}" : " · thin OFF") +
            $" · LOD/frustum ON · {PointCloudCompute.BackendName}" + modeHint,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter", FontStyle.Normal, FontWeight.Normal),
            12,
            _interactionMode is ViewportInteractionMode.FineTune
                or ViewportInteractionMode.PickHighZLine
                or ViewportInteractionMode.PickLowZLine
                ? Brushes.Orange : Brushes.LightGray);
        context.DrawText(overlay, new Point(10, 10));
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _engine.MarkCameraDirty();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        double factor = e.Delta.Y > 0 ? 0.9 : 1.12;
        _engine.Camera.Zoom(factor);
        _engine.MarkCameraDirty();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        var p = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        _lastPointer = p;

        if (_interactionMode is ViewportInteractionMode.PickHighZLine or ViewportInteractionMode.PickLowZLine)
        {
            if (props.IsRightButtonPressed)
            {
                InteractionMode = ViewportInteractionMode.Navigate;
                e.Handled = true;
                return;
            }
            if (props.IsLeftButtonPressed
                && _engine.TryPickNearestWorld((float)p.X, (float)p.Y, out double wx, out double wy, out double wz))
            {
                HeightLinePicked?.Invoke(_interactionMode, wx, wy, wz);
                e.Handled = true;
                return;
            }
        }

        bool fine = _interactionMode == ViewportInteractionMode.FineTune && _fineTune is not null;
        bool altNav = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        if (fine && !altNav)
        {
            if (props.IsMiddleButtonPressed || props.IsRightButtonPressed ||
                (props.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
            {
                _fineTranslating = true;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }

            if (props.IsLeftButtonPressed)
            {
                _fineRotating = true;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
        }

        if (props.IsMiddleButtonPressed || props.IsRightButtonPressed ||
            (props.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
        {
            _panning = true;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (props.IsLeftButtonPressed)
        {
            _orbiting = true;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_lastPointer is null) return;
        var p = e.GetPosition(this);
        double dx = p.X - _lastPointer.Value.X;
        double dy = p.Y - _lastPointer.Value.Y;
        _lastPointer = p;

        if (_fineRotating && _fineTune is not null)
        {
            // yaw wokół Z świata, pitch wokół prawej osi kamery — intuicyjne nakładanie
            _fineTune.Yaw += dx * 0.005;
            _fineTune.Pitch = Math.Clamp(_fineTune.Pitch - dy * 0.005, -1.2, 1.2);
            // trzymaj pivot przy celu kamery (miejsce, które użytkownik ogląda)
            _fineTune.PivotX = _engine.Camera.TargetX;
            _fineTune.PivotY = _engine.Camera.TargetY;
            _fineTune.PivotZ = _engine.Camera.TargetZ;
            _engine.NotifyFineTuneChanged();
            FineTuneChanged?.Invoke();
            e.Handled = true;
            return;
        }

        if (_fineTranslating && _fineTune is not null)
        {
            _engine.Camera.GetBasis(out _, out _, out _, out var rx, out var ry, out var rz,
                out var ux, out var uy, out var uz);
            double scale = _engine.Camera.Distance * 0.0025;
            _fineTune.Tx += (-rx * dx + ux * (-dy)) * scale;
            _fineTune.Ty += (-ry * dx + uy * (-dy)) * scale;
            _fineTune.Tz += (-rz * dx + uz * (-dy)) * scale;
            _engine.NotifyFineTuneChanged();
            FineTuneChanged?.Invoke();
            e.Handled = true;
            return;
        }

        if (_orbiting)
        {
            _engine.Camera.Orbit(dx * 0.01, -dy * 0.01);
            _engine.MarkCameraDirty();
            e.Handled = true;
        }
        else if (_panning)
        {
            _engine.Camera.Pan(dx, dy);
            _engine.MarkCameraDirty();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _orbiting = false;
        _panning = false;
        _fineRotating = false;
        _fineTranslating = false;
        _lastPointer = null;
        e.Pointer.Capture(null);
    }
}
