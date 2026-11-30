using System;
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

    private void Buffer_Click(object? sender, RoutedEventArgs e) => Vm?.RunBuffer();
    private void Intersect_Click(object? sender, RoutedEventArgs e) => Vm?.RunIntersection();
    private void Clip_Click(object? sender, RoutedEventArgs e) => Vm?.RunClip();
    private void Union_Click(object? sender, RoutedEventArgs e) => Vm?.RunUnion();
    private void Difference_Click(object? sender, RoutedEventArgs e) => Vm?.RunDifference();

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
