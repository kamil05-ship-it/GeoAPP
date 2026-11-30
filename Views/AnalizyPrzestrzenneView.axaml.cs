using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GeoAPP.Models.Analysis;
using GeoAPP.ViewModels;

namespace GeoAPP.Views;

public partial class AnalizyPrzestrzenneView : UserControl
{
    public AnalizyPrzestrzenneView()
    {
        InitializeComponent();
    }

    private AnalizyPrzestrzenneViewModel? Vm => DataContext as AnalizyPrzestrzenneViewModel;

    private void ToolPan_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.Pan;
    }

    private void Fit_Click(object? sender, RoutedEventArgs e) => Vm?.FitToContent();

    private void Reload_Click(object? sender, RoutedEventArgs e) => Vm?.ReloadFromProject();

    private void MeasurePick_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.MeasurePick;
    }

    private void MeasureLengths_Click(object? sender, RoutedEventArgs e) => Vm?.RunMeasureLengths();

    private void MeasureAreas_Click(object? sender, RoutedEventArgs e) => Vm?.RunMeasureAreas();

    private void ParcelReport_Click(object? sender, RoutedEventArgs e) => Vm?.RunParcelReport();

    private void MeasureAll_Click(object? sender, RoutedEventArgs e) => Vm?.RunMeasureAll();

    private void Nearest_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.NearestPoint;
    }

    private void SelectInPolygon_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.SelectInPolygon;
    }

    private void SelectRange_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.SelectWithinRange;
    }



    private void LayerStats_Click(object? sender, RoutedEventArgs e) => Vm?.RunLayerStatistics();
    private void AllLayerStats_Click(object? sender, RoutedEventArgs e) => Vm?.RunAllLayerStatistics();
    private void Contours_Click(object? sender, RoutedEventArgs e) => Vm?.RunContours();
    private void Dem_Click(object? sender, RoutedEventArgs e) => Vm?.RunBuildDem();
    private void Zonal_Click(object? sender, RoutedEventArgs e) => Vm?.RunZonalStatistics();
    private void Volume_Click(object? sender, RoutedEventArgs e) => Vm?.RunSurfaceVolume();
    private void Profile_Click(object? sender, RoutedEventArgs e) => Vm?.RunElevationProfile();
    private void Hillshade_Click(object? sender, RoutedEventArgs e) => Vm?.RunHillshade();
    private void Tin_Click(object? sender, RoutedEventArgs e) => Vm?.RunTinDem();
    private void NaturalNeighbor_Click(object? sender, RoutedEventArgs e) => Vm?.RunNaturalNeighborDem();
    private void IsolinesDem_Click(object? sender, RoutedEventArgs e) => Vm?.RunContoursFromDem();
    private void ContourPoly_Click(object? sender, RoutedEventArgs e) => Vm?.RunContourPolygons();
    private void SmoothContours_Click(object? sender, RoutedEventArgs e) => Vm?.RunSmoothContours();

    private async void ExportDem_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        TopLevel? top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return;

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Eksport DEM",
            SuggestedFileName = "dem.tif",
            DefaultExtension = "tif",
            FileTypeChoices =
            [
                new FilePickerFileType("GeoTIFF") { Patterns = ["*.tif", "*.tiff"] },
                new FilePickerFileType("ESRI ASCII") { Patterns = ["*.asc"] },
                new FilePickerFileType("XYZ") { Patterns = ["*.xyz", "*.txt"] }
            ]
        });
        if (file is null) return;
        string? path = file.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        Vm.ExportDemRaster(path);
    }

    private async void ImportDem_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        TopLevel? top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return;

        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import DEM / raster H",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Raster H") { Patterns = ["*.tif", "*.tiff", "*.asc", "*.xyz", "*.txt", "*.csv"] }
            ]
        });
        if (files.Count == 0) return;
        string? path = files[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        Vm.ImportDemRaster(path);
    }

    private void Buffer_Click(object? sender, RoutedEventArgs e) => Vm?.RunBuffer();
    private void Intersect_Click(object? sender, RoutedEventArgs e) => Vm?.RunIntersection();
    private void Clip_Click(object? sender, RoutedEventArgs e) => Vm?.RunClip();
    private void Union_Click(object? sender, RoutedEventArgs e) => Vm?.RunUnion();
    private void Difference_Click(object? sender, RoutedEventArgs e) => Vm?.RunDifference();
    private void Dissolve_Click(object? sender, RoutedEventArgs e) => Vm?.RunDissolve();
    private void BufferDissolve_Click(object? sender, RoutedEventArgs e) => Vm?.RunBufferDissolved();
    private void Centroids_Click(object? sender, RoutedEventArgs e) => Vm?.RunCentroids();
    private void Poles_Click(object? sender, RoutedEventArgs e) => Vm?.RunPolesOfInaccessibility();
    private void Voronoi_Click(object? sender, RoutedEventArgs e) => Vm?.RunVoronoi();
    private void Delaunay_Click(object? sender, RoutedEventArgs e) => Vm?.RunDelaunay();
    private void Densify_Click(object? sender, RoutedEventArgs e) => Vm?.RunDensify();
    private void SimplifyLayer_Click(object? sender, RoutedEventArgs e) => Vm?.RunSimplifyLayer();
    private void MultiToSingle_Click(object? sender, RoutedEventArgs e) => Vm?.RunMultipartToSingle();
    private void SingleToMulti_Click(object? sender, RoutedEventArgs e) => Vm?.RunSingleToMultipart();
    private void SelectIntersect_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectIntersect();
    private void SelectWithin_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectWithin();
    private void SelectTouches_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectTouches();
    private void SelectDistance_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectWithinDistance();

    private void FieldCalc_Click(object? sender, RoutedEventArgs e) => Vm?.RunFieldCalculator();
    private void Expression_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectByExpression();
    private void JoinLoc_Click(object? sender, RoutedEventArgs e) => Vm?.RunJoinByLocation();
    private void ZonalAdv_Click(object? sender, RoutedEventArgs e) => Vm?.RunZonalAdvanced();
    private void RasterCalc_Click(object? sender, RoutedEventArgs e) => Vm?.RunRasterCalc();
    private void Reclass_Click(object? sender, RoutedEventArgs e) => Vm?.RunReclassify();
    private void ClipRaster_Click(object? sender, RoutedEventArgs e) => Vm?.RunClipRasterToMask();
    private void DemQa_Click(object? sender, RoutedEventArgs e) => Vm?.RunDemQa();

    private async void QaPack_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        TopLevel? top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return;
        IReadOnlyList<IStorageFolder> folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Folder pakietu DEM QA",
            AllowMultiple = false
        });
        if (folders.Count == 0) return;
        string? path = folders[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        Vm.ExportDemQaPack(path);
    }

    private void ClearResults_Click(object? sender, RoutedEventArgs e) => Vm?.ClearResults();

    private void SaveLayer_Click(object? sender, RoutedEventArgs e) => Vm?.SaveGeoprocessingLayerToDrawing();

    private async void ExportCsv_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await ExportAsync("csv", "CSV", "analizy.csv", Vm.ExportResultsCsv);
    }

    private async void ExportXlsx_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await ExportAsync("xlsx", "XLSX", "analizy.xlsx", Vm.ExportResultsXlsx);
    }

    private async Task ExportAsync(string ext, string label, string suggested, Action<string> export)
    {
        if (Vm is null) return;
        if (Vm.Results.Count == 0)
        {
            Vm.StatusMessage = "Brak wyników do eksportu — uruchom analizę.";
            return;
        }

        TopLevel? top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return;

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"Eksport {label}",
            SuggestedFileName = suggested,
            DefaultExtension = ext,
            FileTypeChoices =
            [
                new FilePickerFileType(label) { Patterns = [$"*.{ext}"] }
            ]
        });

        if (file is null) return;
        string? path = file.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        export(path);
    }
}
