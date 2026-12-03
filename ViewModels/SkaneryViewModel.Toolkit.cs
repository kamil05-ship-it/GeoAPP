using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

public partial class SkaneryViewModel
{
    public ObservableCollection<string> ScanToolkitNames { get; } = new(
        ScanToolkitCatalog.All.Select(e => $"{(int)e.Id:00}. {e.Name}"));

    [ObservableProperty] private int _selectedScanToolkitIndex;
    [ObservableProperty] private string _scanToolkitSummary = $"Toolkit chmury: {ScanToolkitCatalog.Count} narzędzi";

    [RelayCommand]
    private async System.Threading.Tasks.Task RunSelectedScanToolkitAsync()
    {
        if (SelectedScanToolkitIndex < 0 || SelectedScanToolkitIndex >= ScanToolkitCatalog.Count)
        {
            StatusText = "Wybierz narzędzie toolkit Skanery.";
            return;
        }

        var cloud = ShowProcessed && _processedCloud is not null ? _processedCloud : _rawCloud;
        if (cloud is null || cloud.Count == 0)
        {
            // auto-demo for empty state
            cloud = PointCloudBuffer.CreateSynthetic(2000, seed: 3);
            _rawCloud = cloud;
            ShowProcessed = false;
            AppendLog("Toolkit: wczytano syntetyczną chmurę demo (2k).");
        }

        var entry = ScanToolkitCatalog.All[SelectedScanToolkitIndex];
        var traj = _lastTrajectory.Count >= 3 ? _lastTrajectory : ScanCloudToolkit.BuildDemoTrajectory(20);
        var result = ScanCloudToolkit.Run(entry.Id, cloud, traj);

        ScanToolkitSummary = $"{(int)entry.Id:00} {entry.Name}: {(result.Ok ? "OK" : "FAIL")} — {result.Message}";
        StatusText = ScanToolkitSummary;
        AppendLog(ScanToolkitSummary);
        if (!string.IsNullOrWhiteSpace(result.ReportText))
            AppendLog(result.ReportText.Split('\n').FirstOrDefault() ?? "");

        if (result.Trajectory is { Count: > 0 })
        {
            _lastTrajectory = result.Trajectory.ToList();
            TrajectoryPoseCount = _lastTrajectory.Count;
        }

        if (result.Cloud is not null)
        {
            _processedCloud = result.Cloud;
            ShowProcessed = true;
            await RebuildForActiveAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void RunAllScanToolkitSmoke()
    {
        var results = ScanCloudToolkit.RunCatalogSmoke();
        int ok = results.Count(r => r.Ok);
        ScanToolkitSummary = $"Toolkit smoke: {ok}/{results.Count}";
        foreach (var fail in results.Where(r => !r.Ok))
            AppendLog($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
        StatusText = ScanToolkitSummary;
        AppendLog(ScanToolkitSummary);
    }
}
