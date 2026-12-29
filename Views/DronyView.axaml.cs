using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GeoAPP.ViewModels;

namespace GeoAPP.Views;

public partial class DronyView : UserControl
{
    public DronyView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => WireVm();
        Loaded += (_, _) => WireVm();
    }

    private DronyViewModel? Vm => DataContext as DronyViewModel;

    private void WireVm()
    {
        if (Vm is null) return;
        Vm.GetEngine = () => Viewport.Engine;
        Vm.RequestViewportRefresh = () =>
        {
            Viewport.InvalidateCloud();
            Viewport.InvalidateVisual();
        };
        Viewport.OverlayText = "Drony — sparse / kamery / GCP (orbit · pan · zoom)";
        Vm.AttachViewport();
    }

    private async void ImportPhotos_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import zdjęć nalotu",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Zdjęcia")
                {
                    Patterns = ["*.jpg", "*.jpeg", "*.tif", "*.tiff", "*.png"]
                },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });

        string[] paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToArray();
        if (paths.Length > 0)
            await Vm.ImportPathsAsync(paths);
    }

    private async void ImportFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Folder zdjęć nalotu",
            AllowMultiple = false
        });
        string? path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ImportPathsAsync([path]);
    }

    private async void ImportGnss_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "GNSS zewnętrzne (CSV / MRK)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("CSV / MRK") { Patterns = ["*.csv", "*.txt", "*.mrk"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ImportExternalGnssAsync(path);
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
                new FilePickerFileType("CSV") { Patterns = ["*.csv", "*.txt"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ImportGcpCsvAsync(path);
    }

    private async void ImportGcpObs_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Pomiary GCP na zdjęciach (CSV)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("CSV") { Patterns = ["*.csv", "*.txt"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ImportGcpObservationsCsvAsync(path);
    }

    private void PhotoItem_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border border || border.DataContext is not DronePhotoItem item)
            return;
        item.IsSelected = !item.IsSelected;
        border.Background = item.IsSelected
            ? Avalonia.Media.Brush.Parse("#263238")
            : Avalonia.Media.Brush.Parse("#1A1F24");
    }

    private void GcpItem_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border border || border.DataContext is not DroneGcpItem item)
            return;
        item.IsSelected = !item.IsSelected;
        border.Background = item.IsSelected
            ? Avalonia.Media.Brush.Parse("#263238")
            : Avalonia.Media.Brush.Parse("#1A1F24");
        if (Vm is not null)
            Vm.ObsGcpId = item.Id;
    }

    private async void ExportProducts_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Folder eksportu produktów (LAZ / DSM / DTM / orto)",
            AllowMultiple = false
        });
        string? path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ExportProductsAsync(path);
    }

    private async void ImportLidar_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Produkt LiDAR z payloadu drona (LAZ/LAS)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("LAZ / LAS") { Patterns = ["*.laz", "*.las"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ProcessDroneLidarFileAsync(path);
    }

    private async void ImportSensor_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Strumień lux / AQ (CSV / JSON)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("CSV / JSON") { Patterns = ["*.csv", "*.json", "*.txt"] },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.AnalyseSensorStreamFileAsync(path);
    }

    private async void ImportCalib_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Plik kalibracji kamery (JSON / YAML / XML)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Kalibracja")
                {
                    Patterns = ["*.json", "*.yaml", "*.yml", "*.xml", "*.txt", "*.csv"]
                },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await Vm.ImportCameraCalibFileAsync(path);
    }
}
