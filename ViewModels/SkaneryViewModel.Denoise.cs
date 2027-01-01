using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

public partial class SkaneryViewModel
{
    [ObservableProperty] private bool _denoiseWindowReflection = true;
    [ObservableProperty] private double _denoiseWindowDepthMeters = 4.0;
    [ObservableProperty] private int _denoiseWindowMaxNeighbors = 4;

    [ObservableProperty] private bool _denoiseClipTooHigh;
    [ObservableProperty] private bool _denoiseHighUseHag = true;
    [ObservableProperty] private double _denoiseHighHagMeters = 45.0;
    [ObservableProperty] private double _denoiseHighAbsoluteZ = double.NaN;

    [ObservableProperty] private bool _denoiseClipBelowGround;
    [ObservableProperty] private bool _denoiseLowUseHag = true;
    [ObservableProperty] private double _denoiseLowHagMeters = -0.40;
    [ObservableProperty] private double _denoiseLowAbsoluteZ = double.NaN;

    [ObservableProperty] private bool _denoiseObjectNmptBuffer;
    [ObservableProperty] private double _denoiseObjectNmptBufferMeters = 0.5;
    [ObservableProperty] private double _denoiseObjectNmptCellMeters = 1.0;

    [ObservableProperty] private bool _denoiseRemovePoints = true;
    [ObservableProperty] private string _denoiseSummary =
        "Denoise ×4: okna / za wysoko / poniżej gruntu / obiekt-NMPT (+bufor).";

    [ObservableProperty] private string _remeshCleanSummary =
        "Czyszczenie remeshu jest ręczne. Po złożeniu widać chmurę bez tego filtra.";

    public string DenoiseHighZLabel =>
        double.IsFinite(DenoiseHighAbsoluteZ) ? $"Z max={DenoiseHighAbsoluteZ:F2} m" : "Z max: narysuj linię";
    public string DenoiseLowZLabel =>
        double.IsFinite(DenoiseLowAbsoluteZ) ? $"Z min={DenoiseLowAbsoluteZ:F2} m" : "Z min: narysuj linię";

    partial void OnDenoiseHighAbsoluteZChanged(double value) => OnPropertyChanged(nameof(DenoiseHighZLabel));
    partial void OnDenoiseLowAbsoluteZChanged(double value) => OnPropertyChanged(nameof(DenoiseLowZLabel));

    [RelayCommand]
    private void BeginPickHighZLine()
    {
        SetViewportInteraction?.Invoke(ViewportInteractionMode.PickHighZLine, null);
        StatusText = "Kliknij punkt chmury — ustaw linię Z max (clip za wysoko). Esc/PPM = anuluj.";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void BeginPickLowZLine()
    {
        SetViewportInteraction?.Invoke(ViewportInteractionMode.PickLowZLine, null);
        StatusText = "Kliknij punkt chmury — ustaw linię Z min (clip poniżej gruntu). Esc/PPM = anuluj.";
        AppendLog(StatusText);
    }

    /// <summary>Wywołanie z viewportu po picku Z.</summary>
    public void OnHeightLinePicked(ViewportInteractionMode mode, double worldZ)
    {
        if (mode == ViewportInteractionMode.PickHighZLine)
        {
            DenoiseHighAbsoluteZ = worldZ;
            DenoiseHighUseHag = false;
            DenoiseClipTooHigh = true;
            StatusText = $"Linia Z max = {worldZ:F3} m (tryb absolutny).";
        }
        else if (mode == ViewportInteractionMode.PickLowZLine)
        {
            DenoiseLowAbsoluteZ = worldZ;
            DenoiseLowUseHag = false;
            DenoiseClipBelowGround = true;
            StatusText = $"Linia Z min = {worldZ:F3} m (tryb absolutny).";
        }
        AppendLog(StatusText);
        SetViewportInteraction?.Invoke(ViewportInteractionMode.Navigate, null);
    }

    [RelayCommand]
    private async Task RunRemeshCleanAsync()
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null || cloud.Count == 0)
        {
            StatusText = "Czyszczenie: brak chmury.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new System.Threading.CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var poses = new List<PointCloudIcp.RigidTransform>(_lastTrajectory.Count);
            foreach (var pose in _lastTrajectory)
            {
                poses.Add(new PointCloudIcp.RigidTransform
                {
                    Tx = pose.X,
                    Ty = pose.Y,
                    Tz = pose.Z,
                    Yaw = pose.Yaw,
                    Pitch = pose.Pitch,
                    Roll = pose.Roll
                });
            }
            int before = cloud.Count;
            var cleaned = await Task.Run(
                () => ContinuousScanAssembler.CleanRemeshUnifiedCloudPublic(cloud, poses), ct)
                .ConfigureAwait(true);
            _processedCloud = cleaned;
            ShowProcessed = true;
            RemeshCleanSummary = $"Czyszczenie remeshu: {before:N0}→{cleaned.Count:N0} pkt.";
            StatusText = RemeshCleanSummary;
            AppendLog(RemeshCleanSummary);
            await RebuildForActiveAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException) { StatusText = "Czyszczenie anulowane."; }
        catch (Exception ex)
        {
            StatusText = "Czyszczenie: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task RunDenoiseAsync()
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null)
        {
            StatusText = "Denoise: brak chmury.";
            return;
        }
        if (!DenoiseWindowReflection && !DenoiseClipTooHigh && !DenoiseClipBelowGround
            && !DenoiseObjectNmptBuffer)
        {
            StatusText = "Denoise: włącz ≥1 narzędzie (okna / wysoko / nisko / obiekt-NMPT).";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new System.Threading.CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var opt = BuildDenoiseOptions();
            var progress = CreateJobProgress();
            PointCloudProgress.Report(progress, "Denoise…", 0.05, "denoise");
            var result = await Task.Run(() => PointCloudDenoise.Run(cloud, opt, ct, progress), ct)
                .ConfigureAwait(true);
            PointCloudProgress.Report(progress, result.Summary, 1, "denoise");
            _processedCloud = result.Cloud;
            ShowProcessed = true;
            DenoiseSummary = result.Summary;
            StatusText = result.Summary;
            AppendLog(result.Summary);
            await RebuildForActiveAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException) { StatusText = "Denoise anulowane."; }
        catch (Exception ex)
        {
            StatusText = "Denoise: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    private PointCloudDenoiseOptions BuildDenoiseOptions() => new()
    {
        EnableWindowReflection = DenoiseWindowReflection,
        EnableTlsReflection = DenoiseWindowReflection,
        WindowReflectionDepthMeters = Math.Clamp(DenoiseWindowDepthMeters, 0.5, 30),
        WindowMaxNeighbors = Math.Clamp(DenoiseWindowMaxNeighbors, 0, 32),
        EnableClipTooHigh = DenoiseClipTooHigh,
        ClipHighUseHagThreshold = DenoiseHighUseHag,
        ClipHighHagMeters = DenoiseHighHagMeters,
        ClipHighAbsoluteZ = DenoiseHighAbsoluteZ,
        EnableClipBelowGround = DenoiseClipBelowGround,
        ClipLowUseHagThreshold = DenoiseLowUseHag,
        ClipLowHagMeters = DenoiseLowHagMeters,
        ClipLowAbsoluteZ = DenoiseLowAbsoluteZ,
        EnableObjectNmptBuffer = DenoiseObjectNmptBuffer,
        ObjectNmptBufferMeters = Math.Clamp(DenoiseObjectNmptBufferMeters, 0.05, 20),
        ObjectNmptCellMeters = Math.Clamp(DenoiseObjectNmptCellMeters, 0.25, 10),
        RemovePoints = DenoiseRemovePoints
    };
}
