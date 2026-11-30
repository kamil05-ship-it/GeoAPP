using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GeoAPP.Models.PointCloud;
using GeoAPP.ViewModels;

namespace GeoAPP.Views;

public partial class SkaneryView : UserControl
{
    public SkaneryView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => WireVm();
        Loaded += (_, _) => WireVm();
    }

    private SkaneryViewModel? Vm => DataContext as SkaneryViewModel;

    private void WireVm()
    {
        if (Vm is null) return;
        Vm.GetEngine = () => Viewport.Engine;
        Vm.RequestViewportRefresh = () =>
        {
            Viewport.InvalidateCloud();
            Viewport.InvalidateVisual();
        };
        Vm.SetViewportInteraction = (mode, fineTune) =>
        {
            Viewport.InteractionMode = mode;
            Viewport.FineTune = fineTune;
            Viewport.OverlayText = mode == ViewportInteractionMode.FineTune
                ? "Fine-tune — cyjan=ref · pomarańcz=ruchoma"
                : "Skanery — LOD/frustum aktywne";
            Viewport.InvalidateVisual();
        };
        Viewport.FineTuneChanged -= OnFineTuneChanged;
        Viewport.FineTuneChanged += OnFineTuneChanged;
        Viewport.OverlayText = "Skanery — LOD/frustum aktywne";
    }

    private void OnFineTuneChanged() => Vm?.OnFineTuneManipulated();

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import chmury punktów",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Chmury punktów")
                {
                    Patterns = ["*.laz", "*.las", "*.ply", "*.xyz", "*.pts", "*.txt", "*.csv"]
                },
                new FilePickerFileType("LAZ / LAS") { Patterns = ["*.laz", "*.las"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });

        string[] paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToArray();
        if (paths.Length > 0)
            await Vm.ImportFilesAsync(paths);
    }

    private async void ImportGcp_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import GCP (CSV)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("GCP CSV") { Patterns = ["*.csv", "*.txt"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ImportGcpFileAsync(path);
    }

    private async void ImportTlsTargets_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import tarcz TLS (CSV)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Tarcze CSV") { Patterns = ["*.csv", "*.txt"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ImportTlsTargetsFileAsync(path);
    }

    private async void TrainModel_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        bool fromFile = string.Equals(Vm.SelectedTrainDataSource, "Plik LAZ/LAS", StringComparison.OrdinalIgnoreCase);
        if (!fromFile)
        {
            await Vm.TrainModelFromActiveCloudCommand.ExecuteAsync(null);
            return;
        }

        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Oznaczony LAZ do treningu modelu",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("LAZ/LAS") { Patterns = ["*.laz", "*.las"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.TrainModelFromFileAsync(path);
    }

    private async void LoadModel_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import modelu klasyfikacji do biblioteki",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("GeoAPP model") { Patterns = ["*.geoapp-cls.json", "*.json"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.LoadModelFileAsync(path);
    }

    private async void ExportModel_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Eksport modelu klasyfikacji",
            SuggestedFileName = (Vm.TrainModelName ?? "user-model") + ".geoapp-cls.json",
            FileTypeChoices =
            [
                new FilePickerFileType("GeoAPP model") { Patterns = ["*.geoapp-cls.json"] },
                new FilePickerFileType("JSON") { Patterns = ["*.json"] }
            ]
        });
        string? path = file?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ExportUserModelAsync(path);
    }

    private async void ExportLaz_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Eksport LAZ z klasyfikacją",
            SuggestedFileName = "classified.laz",
            FileTypeChoices =
            [
                new FilePickerFileType("LAZ") { Patterns = ["*.laz"] }
            ]
        });
        string? path = file?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ExportClassifiedLazAsync(path);
    }

    private async void AssembleFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Folder continuousScanning (lidar*.laz + imu)",
            AllowMultiple = false
        });
        string? path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.AssembleContinuousFolderAsync(path, fromHdMappingPoses: false);
    }

    private async void AssembleHdMapping_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Folder z poses.reg + scan_lio_*.laz",
            AllowMultiple = false
        });
        string? path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.AssembleContinuousFolderAsync(path, fromHdMappingPoses: true);
    }
}
