using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.ViewModels;

public partial class SkaneryViewModel
{
    private readonly List<LoadedScan> _loadedScans = new();
    private ushort _nextStationId = 1;

    public ObservableCollection<ScanListItem> ScanItems { get; } = new();
    public ObservableCollection<ScanListItem> AssembledScanItems { get; } = new();
    public ObservableCollection<ScanListItem> UnassembledScanItems { get; } = new();

    [ObservableProperty] private ScanListItem? _selectedScanItem;
    [ObservableProperty] private bool _showAssembledScanTab = true;
    [ObservableProperty] private string _scanListSummary = "Brak wczytanych skanów.";

    public ObservableCollection<ScanListItem> VisibleScanTabItems =>
        ShowAssembledScanTab ? AssembledScanItems : UnassembledScanItems;

    partial void OnShowAssembledScanTabChanged(bool value) =>
        OnPropertyChanged(nameof(VisibleScanTabItems));

    private sealed class LoadedScan
    {
        public required ScanListItem Item { get; init; }
        public required PointCloudBuffer Cloud { get; set; }
    }

    private void ResetScanList()
    {
        foreach (var item in ScanItems)
            item.PropertyChanged -= OnScanItemPropertyChanged;
        ScanItems.Clear();
        AssembledScanItems.Clear();
        UnassembledScanItems.Clear();
        _loadedScans.Clear();
        _nextStationId = 1;
        SelectedScanItem = null;
        ScanListSummary = "Brak wczytanych skanów.";
        ApplyScanVisibility();
    }

    private void RegisterLoadedScan(PointCloudBuffer cloud, string path, bool assembled)
    {
        ushort id = _nextStationId++;
        NdtAndTlsRegistration.StampImportStationIfCollapsed(cloud, id);
        cloud.FillStation(id);
        var item = new ScanListItem(
            id,
            string.IsNullOrWhiteSpace(path) ? cloud.Name : Path.GetFileNameWithoutExtension(path),
            path,
            cloud.Count,
            assembled);
        item.PropertyChanged += OnScanItemPropertyChanged;
        _loadedScans.Add(new LoadedScan { Item = item, Cloud = cloud });
        ScanItems.Add(item);
        RefreshScanTabs();
    }

    private void RefreshScanTabs()
    {
        AssembledScanItems.Clear();
        UnassembledScanItems.Clear();
        foreach (var item in ScanItems)
        {
            if (item.IsAssembled) AssembledScanItems.Add(item);
            else UnassembledScanItems.Add(item);
        }
        ScanListSummary =
            $"Skany: {ScanItems.Count}  ·  złożone {AssembledScanItems.Count}  ·  niezłożone {UnassembledScanItems.Count}";
        OnPropertyChanged(nameof(VisibleScanTabItems));
    }

    private void OnScanItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScanListItem.IsVisible))
            _ = RebuildVisibleCloudAsync();
        if (e.PropertyName == nameof(ScanListItem.IsAssembled))
            RefreshScanTabs();
    }

    private PointCloudBuffer? BuildVisibleCloud()
    {
        PointCloudBuffer? merged = null;
        foreach (var scan in _loadedScans)
        {
            if (!scan.Item.IsVisible) continue;
            merged = merged is null ? scan.Cloud : MergeClouds(merged, scan.Cloud);
        }
        return merged;
    }

    private async Task RebuildVisibleCloudAsync()
    {
        var merged = BuildVisibleCloud();
        if (merged is null)
        {
            ApplyScanVisibility();
            return;
        }
        await SetRawCloudAsync(merged).ConfigureAwait(true);
        ApplyScanVisibility();
    }

    private void ApplyScanVisibility()
    {
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        var hidden = new HashSet<ushort>();
        foreach (var item in ScanItems)
        {
            if (!item.IsVisible)
                hidden.Add(item.StationId);
        }
        engine.HiddenStationIds = hidden.Count == 0 ? null : hidden;
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    [RelayCommand]
    private void ShowAssembledScansTab() => ShowAssembledScanTab = true;

    [RelayCommand]
    private void ShowUnassembledScansTab() => ShowAssembledScanTab = false;

    [RelayCommand]
    private void ShowAllScans()
    {
        foreach (var item in ScanItems) item.IsVisible = true;
    }

    [RelayCommand]
    private void HideAllScans()
    {
        foreach (var item in ScanItems) item.IsVisible = false;
    }

    [RelayCommand]
    private async Task FitSelectedScanOntoAssembledAsync()
    {
        var selected = SelectedScanItem ?? UnassembledScanItems.FirstOrDefault();
        if (selected is null)
        {
            StatusText = "Wybierz niezłożony skan z listy.";
            return;
        }
        var moving = _loadedScans.FirstOrDefault(s => s.Item == selected);
        if (moving is null) return;
        var assembledParts = _loadedScans.Where(s => s.Item.IsAssembled && s.Item.IsVisible).ToList();
        if (assembledParts.Count == 0)
        {
            StatusText = "Brak złożonych skanów — pierwszy skan oznacz jako złożony albo wczytaj złożoną chmurę.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = $"Dopasowanie {selected.Name} do złożonych skanów…";
            PointCloudBuffer assembled = assembledParts[0].Cloud;
            for (int i = 1; i < assembledParts.Count; i++)
                assembled = MergeClouds(assembled, assembledParts[i].Cloud);

            var fit = await Task.Run(() => ScanCloudFitter.FitMovingOntoAssembled(moving.Cloud, assembled, ct), ct)
                .ConfigureAwait(true);
            moving.Cloud = fit.Transformed;
            moving.Cloud.FillStation(selected.StationId);
            selected.IsAssembled = true;
            AppendLog(fit.Summary);
            ScanListSummary = fit.Summary;
            await RebuildVisibleCloudAsync().ConfigureAwait(true);
            await EnterFineTuneAsync(assembled, moving.Cloud, ct).ConfigureAwait(true);
            StatusText = fit.Summary + " — doprecyzuj, potem Zastosuj.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Dopasowanie anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Dopasowanie: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefineSelectedScanAsync()
    {
        var selected = SelectedScanItem;
        if (selected is null)
        {
            StatusText = "Wybierz skan do doprecyzowania.";
            return;
        }
        var moving = _loadedScans.FirstOrDefault(s => s.Item == selected);
        if (moving is null) return;
        var others = _loadedScans.Where(s => s.Item != selected && s.Item.IsVisible).ToList();
        if (others.Count == 0)
        {
            StatusText = "Do doprecyzowania potrzebny jest drugi widoczny skan.";
            return;
        }
        PointCloudBuffer reference = others[0].Cloud;
        for (int i = 1; i < others.Count; i++)
            reference = MergeClouds(reference, others[i].Cloud);
        await EnterFineTuneAsync(reference, moving.Cloud).ConfigureAwait(true);
    }
}
