using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.Drone;
using GeoAPP.Services.Drone;

namespace GeoAPP.ViewModels;

public partial class DronyViewModel
{
    public ObservableCollection<string> DroneToolkitNames { get; } = new(
        DroneToolkitCatalog.All.Select(e => $"{(int)e.Id:00}. {e.Name}"));

    [ObservableProperty] private int _selectedDroneToolkitIndex;
    [ObservableProperty] private string _droneToolkitSummary = $"Toolkit Drony: {DroneToolkitCatalog.Count} narzędzi";

    [RelayCommand]
    private void RunSelectedDroneToolkit()
    {
        if (SelectedDroneToolkitIndex < 0 || SelectedDroneToolkitIndex >= DroneToolkitCatalog.Count)
        {
            StatusText = "Wybierz narzędzie toolkit Drony.";
            return;
        }

        var entry = DroneToolkitCatalog.All[SelectedDroneToolkitIndex];
        var ctx = BuildToolkitContext();
        var result = DroneFlightToolkit.Run(entry.Id, ctx);

        DroneToolkitSummary = $"{(int)entry.Id:00} {entry.Name}: {(result.Ok ? "OK" : "FAIL")} — {result.Message}";
        StatusText = DroneToolkitSummary;
        AppendLog(DroneToolkitSummary);
        if (!string.IsNullOrWhiteSpace(result.ReportText))
            ReportText = result.ReportText;

        if (result.Photos is not null)
            SetPhotos(result.Photos.ToList());
        if (result.Cameras is not null)
            _cameras = result.Cameras.ToList();
        if (result.Sparse is not null)
            _sparsePoints = result.Sparse.ToList();
        if (!string.IsNullOrWhiteSpace(result.ExportPath))
            AppendLog("Eksport: " + result.ExportPath);
    }

    [RelayCommand]
    private void RunAllDroneToolkitSmoke()
    {
        var results = DroneFlightToolkit.RunCatalogSmoke();
        int ok = results.Count(r => r.Ok);
        DroneToolkitSummary = $"Toolkit smoke: {ok}/{results.Count}";
        foreach (var fail in results.Where(r => !r.Ok))
            AppendLog($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
        StatusText = DroneToolkitSummary;
        AppendLog(DroneToolkitSummary);
        ReportText = string.Join("\n", results.Select(r =>
            $"{(int)r.Id:00} {(r.Ok ? "OK" : "FAIL")} {r.Message}"));
    }

    private DroneFlightToolkit.Context BuildToolkitContext()
    {
        if (_photos.Count == 0 && _cameras.Count == 0 && _sparsePoints.Count == 0)
            return DroneFlightToolkit.BuildDemoContext();

        string? dir = null;
        if (!string.IsNullOrWhiteSpace(_projectPath))
        {
            dir = Path.Combine(_projectPath, "drone-toolkit");
            try { Directory.CreateDirectory(dir); } catch { /* ignore */ }
        }

        return new DroneFlightToolkit.Context
        {
            Photos = _photos,
            Cameras = _cameras,
            Sparse = _sparsePoints,
            Gcps = _gcps,
            Footprints = _footprints,
            Dsm = _lastDense?.Dsm,
            DsmB = _lastPostFlight?.Dtm ?? _lastDense?.Dtm,
            ExportDir = dir
        };
    }
}
