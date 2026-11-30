using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

public partial class SkaneryViewModel : ViewModelBase
{
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _processCts;
    private PointCloudOctree? _octree;
    private PointCloudBuffer? _rawCloud;
    private PointCloudBuffer? _processedCloud;

    public ObservableCollection<string> LogLines { get; } = new();
    public Array ScannerKinds { get; } = Enum.GetValues(typeof(ScannerKind));
    public Array ColorModes { get; } = Enum.GetValues(typeof(PointCloudColorMode));
    public IReadOnlyList<PipelineMethodOption> LioMethodOptions { get; } = PipelineMethodCatalog.LioMethods;
    public IReadOnlyList<PipelineMethodOption> SlamMethodOptions { get; } = PipelineMethodCatalog.SlamMethods;

    public Action? RequestViewportRefresh { get; set; }
    public Func<PointCloudRenderEngine?>? GetEngine { get; set; }

    [ObservableProperty] private string _statusText = "Gotowy — zaimportuj chmurę lub wczytaj przykład wydajnościowy.";
    [ObservableProperty] private double _loadProgress;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private ScannerKind _selectedScannerKind = ScannerKind.Auto;
    [ObservableProperty] private PipelineMethodOption _selectedLioMethod = PipelineMethodCatalog.DefaultLio;
    [ObservableProperty] private PipelineMethodOption _selectedSlamMethod = PipelineMethodCatalog.DefaultSlam;
    [ObservableProperty] private PointCloudColorMode _colorMode = PointCloudColorMode.Height;
    [ObservableProperty] private bool _enableDisplayThinning;
    [ObservableProperty] private int _displayThinningN = 1000;
    [ObservableProperty] private int _maxPointsPerFrame = 450_000;
    [ObservableProperty] private string _cloudStats = "Brak danych";
    [ObservableProperty] private string _pipelineSummary = "";
    [ObservableProperty] private bool _showProcessed = true;
    [ObservableProperty] private int _trajectoryPoseCount;
    [ObservableProperty] private string _methodHint =
        "★ Domyślnie: Hybrid LIO + Pose-graph batch — najlepszy zestaw. Możesz wybrać dowolny inny LIO/SLAM.";

    partial void OnColorModeChanged(PointCloudColorMode value) => ApplyRenderSettings();
    partial void OnEnableDisplayThinningChanged(bool value) => ApplyRenderSettings();
    partial void OnDisplayThinningNChanged(int value) => ApplyRenderSettings();
    partial void OnMaxPointsPerFrameChanged(int value) => ApplyRenderSettings();
    partial void OnShowProcessedChanged(bool value) => PushActiveCloudToViewport();
    partial void OnSelectedLioMethodChanged(PipelineMethodOption value) => RefreshMethodHint();
    partial void OnSelectedSlamMethodChanged(PipelineMethodOption value) => RefreshMethodHint();

    private void RefreshMethodHint()
    {
        string lio = SelectedLioMethod?.Description ?? "";
        string slam = SelectedSlamMethod?.Description ?? "";
        bool best = (SelectedLioMethod?.IsRecommended ?? false) && (SelectedSlamMethod?.IsRecommended ?? false);
        MethodHint = best
            ? "★ Zestaw zalecany (najlepsza jakość domyślna).\n" + lio + "\n" + slam
            : lio + "\n" + slam;
    }

    private void ApplyRenderSettings()
    {
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        engine.ColorMode = ColorMode;
        engine.EnableDisplayThinning = EnableDisplayThinning;
        engine.DisplayThinningN = Math.Max(1, DisplayThinningN);
        engine.MaxPointsPerFrame = Math.Clamp(MaxPointsPerFrame, 50_000, 2_000_000);
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    [RelayCommand]
    private async Task LoadDemoAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            StatusText = "Generowanie syntetycznej chmury MLS (1.2M pkt)…";
            var cloud = await Task.Run(() => PointCloudBuffer.CreateSynthetic(1_200_000, kind: ScannerKind.Mls)).ConfigureAwait(true);
            await SetRawCloudAsync(cloud).ConfigureAwait(true);
            AppendLog($"Demo: {cloud.Count:N0} punktów (syntetyczny MLS).");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ImportFilesAsync(string[] paths)
    {
        if (paths.Length == 0 || IsBusy) return;
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        IsBusy = true;
        try
        {
            PointCloudBuffer? merged = null;
            foreach (var path in paths)
            {
                StatusText = $"Wczytywanie {Path.GetFileName(path)}…";
                var progress = new Progress<PointCloudLoadProgress>(p =>
                {
                    LoadProgress = p.Fraction;
                    StatusText = $"Wczytano {p.PointsLoaded:N0} pkt ({p.Fraction:P0}) — {Path.GetFileName(p.Path)}";
                });

                PointCloudBuffer cloud = await PointCloudIo.LoadAsync(path, progress, ct, onChunk: partial =>
                {
                    // progressive: pokaż częściową chmurę bez pełnego oktree (szybki podgląd)
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (merged is null)
                            PreviewWithoutOctree(partial);
                    });
                }).ConfigureAwait(true);

                cloud.ScannerKind = SelectedScannerKind == ScannerKind.Auto
                    ? PointCloudProcessingPipeline.DetectKind(cloud)
                    : SelectedScannerKind;

                if (merged is null)
                    merged = cloud;
                else
                    merged = MergeClouds(merged, cloud);

                AppendLog($"Import: {Path.GetFileName(path)} → {cloud.Count:N0} pkt ({cloud.ScannerKind}).");
            }

            if (merged is not null)
                await SetRawCloudAsync(merged).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Wczytywanie anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd importu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            IsBusy = false;
            LoadProgress = 0;
        }
    }

    [RelayCommand]
    private async Task ProcessAsync()
    {
        if (_rawCloud is null)
        {
            StatusText = "Najpierw zaimportuj chmurę.";
            return;
        }

        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        var ct = _processCts.Token;
        IsBusy = true;
        try
        {
            var kind = SelectedScannerKind;
            var lio = SelectedLioMethod.LioId ?? LioMethodId.GeoAppHybrid;
            var slam = SelectedSlamMethod.SlamId ?? SlamMethodId.PoseGraphBatch;
            var progress = new Progress<string>(msg =>
            {
                StatusText = msg;
                AppendLog(msg);
            });
            var result = await PointCloudProcessingPipeline
                .ProcessAsync(_rawCloud, kind, lio, slam, progress, ct)
                .ConfigureAwait(true);
            _processedCloud = result.AlignedCloud;
            TrajectoryPoseCount = result.Trajectory.Count;
            PipelineSummary = result.Summary;
            if (!string.IsNullOrWhiteSpace(result.LioDisplayName) || !string.IsNullOrWhiteSpace(result.SlamDisplayName))
                AppendLog($"Użyto: {result.LioDisplayName} | {result.SlamDisplayName}");
            ShowProcessed = true;
            await BuildOctreeAndShowAsync(result.AlignedCloud).ConfigureAwait(true);
            StatusText = result.Summary;
            foreach (var line in result.LogLines)
                AppendLog(line);

            // zapisz trajektorię obok źródła jeśli możliwe
            try
            {
                string dir = string.IsNullOrWhiteSpace(_rawCloud.SourcePath)
                    ? Path.GetTempPath()
                    : Path.GetDirectoryName(_rawCloud.SourcePath) ?? Path.GetTempPath();
                string trajPath = Path.Combine(dir, $"{result.AlignedCloud.Name}_trajectory.csv");
                await PointCloudIo.SaveTrajectoryCsvAsync(result.Trajectory, trajPath, ct).ConfigureAwait(true);
                AppendLog("Trajektoria: " + trajPath);
            }
            catch (Exception ex)
            {
                AppendLog("Nie zapisano trajektorii: " + ex.Message);
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Przetwarzanie anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd pipeline: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void FitView()
    {
        var engine = GetEngine?.Invoke();
        var cloud = engine?.Cloud;
        if (engine is null || cloud is null) return;
        engine.Camera.Fit(cloud.Bounds);
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    [RelayCommand]
    private void CancelWork()
    {
        _loadCts?.Cancel();
        _processCts?.Cancel();
    }

    [RelayCommand]
    private void RestoreRecommendedMethods()
    {
        SelectedLioMethod = PipelineMethodCatalog.DefaultLio;
        SelectedSlamMethod = PipelineMethodCatalog.DefaultSlam;
        AppendLog("Przywrócono ★ zalecany zestaw: Hybrid LIO + Pose-graph batch.");
    }

    private async Task SetRawCloudAsync(PointCloudBuffer cloud)
    {
        _rawCloud = cloud;
        _processedCloud = null;
        TrajectoryPoseCount = 0;
        PipelineSummary = "";
        ShowProcessed = false;
        await BuildOctreeAndShowAsync(cloud).ConfigureAwait(true);
    }

    private async Task BuildOctreeAndShowAsync(PointCloudBuffer cloud)
    {
        StatusText = $"Budowa oktree/LOD ({cloud.Count:N0} pkt)…";
        var octree = new PointCloudOctree(cloud);
        await octree.BuildAsync().ConfigureAwait(true);
        _octree = octree;
        CloudStats =
            $"{cloud.Count:N0} pkt · {cloud.ScannerKind} · bbox diag={cloud.Bounds.Diagonal:F1} m · nodes={octree.NodeCount}";
        PushCloud(cloud, octree);
        StatusText = "Chmura gotowa do podglądu (LOD + frustum + progressive).";
        AppendLog(CloudStats);
    }

    private void PreviewWithoutOctree(PointCloudBuffer partial)
    {
        // tymczasowy mały oktree nie — pokaż stats; pełny build po zakończeniu
        CloudStats = $"Stream: {partial.Count:N0} pkt…";
    }

    private void PushActiveCloudToViewport()
    {
        if (_rawCloud is null && _processedCloud is null) return;
        _ = RebuildForActiveAsync();
    }

    private async Task RebuildForActiveAsync()
    {
        var cloud = ShowProcessed && _processedCloud is not null ? _processedCloud : _rawCloud;
        if (cloud is null) return;
        await BuildOctreeAndShowAsync(cloud).ConfigureAwait(true);
    }

    private void PushCloud(PointCloudBuffer cloud, PointCloudOctree octree)
    {
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        engine.SetCloud(cloud, octree);
        ApplyRenderSettings();
        RequestViewportRefresh?.Invoke();
    }

    private static PointCloudBuffer MergeClouds(PointCloudBuffer a, PointCloudBuffer b)
    {
        var m = new PointCloudBuffer
        {
            Name = a.Name + "+" + b.Name,
            ScannerKind = a.ScannerKind,
            SourcePath = a.SourcePath
        };
        m.SetOrigin(a.OriginX, a.OriginY, a.OriginZ);
        for (int i = 0; i < a.Count; i++)
            m.AddWorldPoint(a.OriginX + a.X[i], a.OriginY + a.Y[i], a.OriginZ + a.Z[i], a.Intensity[i], a.R[i], a.G[i], a.B[i]);
        for (int i = 0; i < b.Count; i++)
            m.AddWorldPoint(b.OriginX + b.X[i], b.OriginY + b.Y[i], b.OriginZ + b.Z[i], b.Intensity[i], b.R[i], b.G[i], b.B[i]);
        m.Trim();
        return m;
    }

    private void AppendLog(string line)
    {
        string stamped = $"[{DateTime.Now:HH:mm:ss}] {line}";
        if (Dispatcher.UIThread.CheckAccess())
        {
            LogLines.Insert(0, stamped);
            while (LogLines.Count > 200) LogLines.RemoveAt(LogLines.Count - 1);
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                LogLines.Insert(0, stamped);
                while (LogLines.Count > 200) LogLines.RemoveAt(LogLines.Count - 1);
            });
        }
    }

    public PointCloudBuffer? GetActiveCloudForModeling() =>
        ShowProcessed && _processedCloud is not null ? _processedCloud : _rawCloud;
}
