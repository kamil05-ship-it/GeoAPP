using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

/// <summary>
/// Modelowanie 3D — podgląd przetworzonej chmury / trajektorii (ten sam silnik renderu co Skanery).
/// </summary>
public partial class Modelowanie3DViewModel : ViewModelBase
{
    public Func<PointCloudRenderEngine?>? GetEngine { get; set; }
    public Action? RequestViewportRefresh { get; set; }

    [ObservableProperty] private string _statusText = "Wczytaj chmurę z demo lub przejdź do Skanery → przetwarzanie.";
    [ObservableProperty] private string _cloudStats = "Brak modelu";
    [ObservableProperty] private PointCloudColorMode _colorMode = PointCloudColorMode.Height;
    [ObservableProperty] private bool _enableDisplayThinning;
    [ObservableProperty] private int _displayThinningN = 1000;
    [ObservableProperty] private bool _showTrajectoryPath = true;

    public Array ColorModes { get; } = Enum.GetValues(typeof(PointCloudColorMode));

    partial void OnColorModeChanged(PointCloudColorMode value) => ApplySettings();
    partial void OnEnableDisplayThinningChanged(bool value) => ApplySettings();
    partial void OnDisplayThinningNChanged(int value) => ApplySettings();
    partial void OnShowTrajectoryPathChanged(bool value) => ApplySettings();

    private void ApplySettings()
    {
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        engine.ColorMode = ColorMode;
        engine.EnableDisplayThinning = EnableDisplayThinning;
        engine.DisplayThinningN = Math.Max(1, DisplayThinningN);
        engine.ShowTrajectory = ShowTrajectoryPath;
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    [RelayCommand]
    private async Task LoadDemoMeshCloudAsync()
    {
        StatusText = "Generowanie modelu demonstracyjnego…";
        var cloud = await Task.Run(() => PointCloudBuffer.CreateSynthetic(600_000, kind: ScannerKind.Tls)).ConfigureAwait(true);
        var octree = new PointCloudOctree(cloud);
        await octree.BuildAsync().ConfigureAwait(true);
        var engine = GetEngine?.Invoke();
        if (engine is null)
        {
            StatusText = "Viewport niegotowy.";
            return;
        }

        engine.SetCloud(cloud, octree);
        ApplySettings();
        CloudStats = $"{cloud.Count:N0} pkt · TLS demo · nodes={octree.NodeCount}";
        StatusText = "Model demo załadowany (LOD/frustum).";
        RequestViewportRefresh?.Invoke();
    }

    [RelayCommand]
    private void FitView()
    {
        var engine = GetEngine?.Invoke();
        if (engine?.Cloud is null) return;
        engine.Camera.Fit(engine.Cloud.Bounds);
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    public async Task LoadCloudAsync(PointCloudBuffer cloud)
    {
        var octree = new PointCloudOctree(cloud);
        await octree.BuildAsync().ConfigureAwait(true);
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        engine.SetCloud(cloud, octree);
        ApplySettings();
        CloudStats = $"{cloud.Count:N0} pkt · {cloud.ScannerKind}";
        StatusText = "Model z pipeline skanerów.";
        RequestViewportRefresh?.Invoke();
    }
}
