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
            Viewport.OverlayText = mode switch
            {
                ViewportInteractionMode.FineTune => "Fine-tune — cyjan=ref · pomarańcz=ruchoma",
                ViewportInteractionMode.PickHighZLine => "Pick Z max — kliknij punkt chmury",
                ViewportInteractionMode.PickLowZLine => "Pick Z min — kliknij punkt chmury",
                _ => "Skanery — LOD/frustum aktywne"
            };
            Viewport.InvalidateVisual();
        };
        Viewport.FineTuneChanged -= OnFineTuneChanged;
        Viewport.FineTuneChanged += OnFineTuneChanged;
        Viewport.HeightLinePicked -= OnHeightLinePicked;
        Viewport.HeightLinePicked += OnHeightLinePicked;
        Viewport.OverlayText = "Skanery — LOD/frustum aktywne";
    }

    private void OnFineTuneChanged() => Vm?.OnFineTuneManipulated();

    private void OnHeightLinePicked(ViewportInteractionMode mode, double wx, double wy, double wz) =>
        Vm?.OnHeightLinePicked(mode, wz);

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

    private async void ImportGpsTrack_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Ślad GPS (NMEA / GPX / CSV)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("GPS ślad")
                {
                    Patterns = ["*.nmea", "*.gps", "*.gpx", "*.csv", "*.txt"]
                },
                new FilePickerFileType("NMEA") { Patterns = ["*.nmea", "*.gps", "*.txt"] },
                new FilePickerFileType("GPX") { Patterns = ["*.gpx"] },
                new FilePickerFileType("CSV") { Patterns = ["*.csv", "*.txt"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ImportGpsTrackFileAsync(path);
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
            await Vm.AssembleContinuousFolderAsync(path, fromSessionPoses: false);
    }

    private async void AssembleSessionPoses_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Folder sesja: poses.reg / session_poses.mrp + scan_lio_*.laz (lio_result_*)",
            AllowMultiple = false
        });
        string? path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.AssembleContinuousFolderAsync(path, fromSessionPoses: true);
    }

    private static FilePickerFileType ImageryType { get; } = new("Obrazy / orto")
    {
        Patterns = ["*.jpg", "*.jpeg", "*.png", "*.tif", "*.tiff", "*.bmp", "*.webp"]
    };

    private static FilePickerFileType PanoramaType { get; } = new("Panorama 360 / klatka")
    {
        Patterns = ["*.jpg", "*.jpeg", "*.png", "*.bmp", "*.webp"]
    };

    private static FilePickerFileType VideoType { get; } = new("Wideo MP4")
    {
        Patterns = ["*.mp4", "*.mov", "*.mkv", "*.avi"]
    };

    private async void ColorizeAls_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "ALS RGB — orto / zdjęcia nadir",
            AllowMultiple = true,
            FileTypeFilter = [ImageryType, new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }]
        });
        string[] paths = files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToArray();
        if (paths.Length > 0)
            await Vm.ColorizeAlsFromImagesAsync(paths);
    }

    private async void ColorizeTls_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "TLS RGB — panorama 360°",
            AllowMultiple = false,
            FileTypeFilter = [PanoramaType, new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ColorizeTlsFromPanoramaAsync(path);
    }

    private async void AttachScan360_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Dołącz zdjęcie 360° do skanu bez zdjęć",
            AllowMultiple = false,
            FileTypeFilter = [PanoramaType, new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.AttachScanPanoramaAsync(path);
    }

    private async void StitchScan360_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Panorama 6–7 zdjęć → jedno 360°",
            AllowMultiple = true,
            FileTypeFilter = [PanoramaType, ImageryType, new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }]
        });
        string[] paths = files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToArray();
        if (paths.Length > 0)
            await Vm.StitchPanoramaAndAttachAsync(paths);
    }

    private async void ColorizeMls_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "MLS RGB — panoramy / klatki / MP4",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Media")
                {
                    Patterns = ["*.jpg", "*.jpeg", "*.png", "*.mp4", "*.mov", "*.mkv", "*.avi", "*.bmp", "*.webp"]
                },
                VideoType,
                PanoramaType,
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList();
        if (paths.Count == 0) return;
        string? video = paths.FirstOrDefault(p =>
        {
            string e2 = System.IO.Path.GetExtension(p).ToLowerInvariant();
            return e2 is ".mp4" or ".mov" or ".mkv" or ".avi";
        });
        var frames = paths.Where(p => !string.Equals(p, video, StringComparison.OrdinalIgnoreCase)).ToList();
        await Vm.ColorizeMlsFromMediaAsync(frames, video);
    }

    private async void ColorizeManual_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "RGB ręczny — klatka 360 / perspektywiczna",
            AllowMultiple = false,
            FileTypeFilter = [PanoramaType, ImageryType, new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ColorizeManualAsync(path);
    }

    private async void VideoToCloud_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "EKSPERYMENTALNE: wideo / klatka → chmura",
            AllowMultiple = false,
            FileTypeFilter =
            [
                VideoType,
                PanoramaType,
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.BuildVideoPointCloudAsync(path);
        else
        {
            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Lub katalog sekwencji klatek",
                AllowMultiple = false
            });
            string? dir = folders.FirstOrDefault()?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(dir))
                await Vm.BuildVideoPointCloudAsync(dir);
        }
    }

    private async void SceneAiLocalModel_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Lokalny model scene AI (.onnx / .geoapp-v2c.json)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("ONNX / GeoAPP scene")
                {
                    Patterns = ["*.onnx", "*.geoapp-v2c.json", "*.json"]
                },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            Vm.SetSceneAiCustomPath(path);
    }
}
