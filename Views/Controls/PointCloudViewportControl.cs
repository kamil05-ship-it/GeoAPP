using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GeoAPP.Models;
using GeoAPP.Services;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Views.Controls;

/// <summary>
/// Viewport Avalonia z pętlą klatek, orbit/pan/zoom i silnikiem LOD/frustum.
/// </summary>
public sealed class PointCloudViewportControl : Control
{
    private readonly PointCloudRenderEngine _engine = new();
    private readonly DispatcherTimer _timer;
    private Point? _lastPointer;
    private bool _orbiting;
    private bool _panning;
    private DateTime _lastFrameUtc = DateTime.MinValue;
    private string _overlay = "Brak chmury — zaimportuj LAS/PLY/XYZ lub wczytaj przykład.";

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

    public string OverlayText
    {
        get => _overlay;
        set
        {
            _overlay = value;
            InvalidateVisual();
        }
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
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rect = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x1A, 0x18)), rect);

        WriteableBitmap? bmp = _engine.Bitmap;
        if (bmp is not null)
            context.DrawImage(bmp, new Rect(0, 0, bmp.PixelSize.Width, bmp.PixelSize.Height));

        var overlay = new FormattedText(
            $"{_overlay}\nFPS budget · pts/frame={_engine.LastFramePoints} · progressive={_engine.ProgressiveDrawn}" +
            (_engine.EnableDisplayThinning ? $" · thin n={_engine.DisplayThinningN}" : " · thin OFF") +
            $" · LOD/frustum ON",
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter", FontStyle.Normal, FontWeight.Normal),
            12,
            Brushes.LightGray);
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
        _lastPointer = null;
        e.Pointer.Capture(null);
    }
}
