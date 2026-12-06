using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using GeoAPP.Models;
using GeoAPP.Services;
using GeoAPP.ViewModels;

namespace GeoAPP.Views;

public partial class ObliczeniaView : UserControl
{
    private enum ResizeMode
    {
        Bottom,
        BottomLeft,
        BottomRight
    }

    private Point? _dragStart;
    private Border? _draggedWindow;
    private IPointer? _dragPointer;
    private Border? _resizedWindow;
    private IPointer? _resizePointer;
    private Point _resizeStart;
    private Size _resizeStartSize;
    private Point _resizeStartPosition;
    private ResizeMode _resizeMode;
    private int? _resizedColumnPairLeft;
    private int _resizedColumnPairRight;
    private bool _resizingRightmostColumn;
    private double _columnResizeStartX;
    private double _columnResizeStartLeftWidth;
    private double _columnResizeStartRightWidth;
    private double _columnResizeStartLeftWeight;
    private double _columnResizeStartRightWeight;
    private Rect _pointListRestoreBounds;
    private Rect _addPointRestoreBounds;
    private Rect _distanceIntersectionRestoreBounds;
    private Rect _angularIntersectionRestoreBounds;
    private Rect _distanceAngleIntersectionRestoreBounds;
    private Rect _traverseRestoreBounds;
    private Rect _observationRestoreBounds;
    private Rect _adjustmentRestoreBounds;
    private Rect _geoportalRestoreBounds;
    private Rect _statykaRestoreBounds;
    private Rect _domiarRestoreBounds;
    private Rect _wciecieWsteczRestoreBounds;
    private Rect _przeciecieRestoreBounds;
    private Rect _helmertRestoreBounds;
    private Rect _objetosciRestoreBounds;
    private Rect _niwelacjaRestoreBounds;
    private Rect _tachymetriaRestoreBounds;
    private Rect _domiarHRestoreBounds;
    private Rect _kalibracjaGnssRestoreBounds;
    private Rect _raportyRestoreBounds;
    private Rect _analizaDokladnosciowaRestoreBounds;
    private Rect _analizaStatystycznaRestoreBounds;
    private Rect _kontrolaKatowRestoreBounds;
    private Rect _wolneStanowiskoRestoreBounds;
    private Rect _wcieciePrzestrzenneRestoreBounds;
    private Rect _fotoWcieciePrzestrzenneRestoreBounds;
    private Rect _redukcjeRestoreBounds;

    public ObliczeniaView()
    {
        InitializeComponent();
        Loaded += (_, _) => ViewModel?.RefreshPointCoordinateDisplays();
        LocalizationService.LanguageChanged += OnLanguageChanged;
    }

    private ObliczeniaViewModel? ViewModel => DataContext as ObliczeniaViewModel;

    private void OnLanguageChanged()
    {
        ViewModel?.RefreshPointCoordinateDisplays();
        ViewModel?.RefreshIntersectionLocalization();
        ViewModel?.RefreshTraverseLocalization();
        ViewModel?.RefreshObservationLocalization();
        ViewModel?.RefreshAdjustmentLocalization();
        ViewModel?.RefreshGeoportalLocalization();
        ViewModel?.RefreshStatykaLocalization();
        ViewModel?.RefreshCalcModulesLocalization();
        ViewModel?.RefreshNewModulesLocalization();
    }

    private void OpenObservations_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenObservationWindow();

    private void ComputeStationCoordinates_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ComputeStationMeasurementCoordinates();

    private void AddFixedPointFromProject_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddFixedPointFromProject();

    private void CloseObservation_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseObservationWindow();

    private void MinimizeObservation_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeObservationWindow();

    private void RestoreObservation_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreObservationWindow();

    private void MaximizeObservation_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(ObservationWindow, ref _observationRestoreBounds,
            ViewModel?.IsObservationWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsObservationWindowMaximized = value; });
    }

    private void ObservationWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(ObservationWindow, e);

    private void ObservationResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(ObservationWindow, sender, e, ViewModel?.IsObservationWindowMaximized == true);

    private void AddObservation_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddNetworkObservation();

    private void RemoveObservation_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NetworkObservationRow row })
            ViewModel?.RemoveNetworkObservation(row);
    }

    private void ImportObservationsFromTraverse_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ImportObservationsFromTraverse();

    private void OpenAdjustment_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenAdjustmentWindow();

    private void CloseAdjustment_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseAdjustmentWindow();

    private void MinimizeAdjustment_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeAdjustmentWindow();

    private void RestoreAdjustment_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreAdjustmentWindow();

    private void MaximizeAdjustment_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(AdjustmentWindow, ref _adjustmentRestoreBounds,
            ViewModel?.IsAdjustmentWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsAdjustmentWindowMaximized = value; });
    }

    private void AdjustmentWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(AdjustmentWindow, e);

    private void AdjustmentResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(AdjustmentWindow, sender, e, ViewModel?.IsAdjustmentWindowMaximized == true);

    private void RunAdjustment_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunNetworkAdjustment();

    private void SaveAdjustmentPoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveAdjustedNetworkPoints();

    private void OpenGeoportalOsnowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenGeoportalOsnowaWindow();

    private void CloseGeoportalOsnowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseGeoportalOsnowaWindow();

    private void MinimizeGeoportalOsnowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeGeoportalOsnowaWindow();

    private void RestoreGeoportalOsnowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreGeoportalOsnowaWindow();

    private void MaximizeGeoportalOsnowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(GeoportalOsnowaWindow, ref _geoportalRestoreBounds,
            ViewModel?.IsGeoportalWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsGeoportalWindowMaximized = value; });
    }

    private void GeoportalOsnowaWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(GeoportalOsnowaWindow, e);

    private void GeoportalOsnowaResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(GeoportalOsnowaWindow, sender, e, ViewModel?.IsGeoportalWindowMaximized == true);

    private void OpenStatyka_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenStatykaWindow();

    private void CloseStatyka_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseStatykaWindow();

    private void MinimizeStatyka_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeStatykaWindow();

    private void RestoreStatyka_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreStatykaWindow();

    private void MaximizeStatyka_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(StatykaWindow, ref _statykaRestoreBounds,
            ViewModel?.IsStatykaWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsStatykaWindowMaximized = value; });
    }

    private void StatykaWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(StatykaWindow, e);

    private void StatykaResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(StatykaWindow, sender, e, ViewModel?.IsStatykaWindowMaximized == true);

    private async void ImportStatykaRover_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        string? path = await PickOpenFileAsync(
            "Import RINEX (pomiar statyczny)",
            [
                new FilePickerFileType("RINEX Observation")
                {
                    Patterns = ["*.obs", "*.OBS", "*.*o", "*.*O", "*.rnx", "*.RNX", "*.25o", "*.24o", "*.23o"]
                },
                new FilePickerFileType("Wszystkie pliki") { Patterns = ["*.*"] }
            ]);
        if (path is not null)
            ViewModel?.LoadStatykaRoverRinex(path);
    }

    private async void ImportStatykaAsg_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        string? path = await PickOpenFileAsync(
            "Import ASG-EUPOS (RINEX)",
            [
                new FilePickerFileType("RINEX Observation")
                {
                    Patterns = ["*.obs", "*.OBS", "*.*o", "*.*O", "*.rnx", "*.RNX", "*.25o", "*.24o", "*.23o"]
                },
                new FilePickerFileType("Wszystkie pliki") { Patterns = ["*.*"] }
            ]);
        if (path is not null)
            ViewModel?.LoadStatykaAsgRinex(path);
    }

    private async void ImportStatykaBaselines_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        string? path = await PickOpenFileAsync(
            "Import wektorów bazowych",
            [
                new FilePickerFileType("CSV / TXT") { Patterns = ["*.csv", "*.CSV", "*.txt", "*.TXT"] },
                new FilePickerFileType("Wszystkie pliki") { Patterns = ["*.*"] }
            ]);
        if (path is not null)
            ViewModel?.LoadStatykaBaselines(path);
    }

    private void AddStatykaBaseline_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddStatykaBaselineRow();

    private void RemoveStatykaBaseline_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: StaticBaselineRow row })
            ViewModel?.RemoveStatykaBaselineRow(row);
    }

    private void AddStatykaPointFromProject_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddStatykaPointFromProject(ViewModel.SelectedFixedPointNumber);

    private void RunStatykaAdjustment_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunStatykaAdjustment();

    private void SaveStatykaPoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveStatykaAdjustedPoints();

    private async Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FilePickerFileType> types)
    {
        if (TopLevel.GetTopLevel(this) is not { } topLevel)
            return null;

        IReadOnlyList<IStorageFile> files = await topLevel.StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = types
            });

        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async void GeoportalMap_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is null || sender is not Control map) return;
        if (!e.GetCurrentPoint(map).Properties.IsLeftButtonPressed) return;
        Point position = e.GetPosition(map);
        int i = (int)Math.Clamp(position.X / Math.Max(1, map.Bounds.Width) * ObliczeniaViewModel.GeoportalMapWidth,
            0, ObliczeniaViewModel.GeoportalMapWidth - 1);
        int j = (int)Math.Clamp(position.Y / Math.Max(1, map.Bounds.Height) * ObliczeniaViewModel.GeoportalMapHeight,
            0, ObliczeniaViewModel.GeoportalMapHeight - 1);
        await ViewModel.QueryGeoportalFeatureAtAsync(i, j);
    }

    private async void RefreshGeoportalMap_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is not null)
            await ViewModel.RefreshGeoportalMapAsync();
    }

    private void GeoportalZoomIn_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ZoomGeoportal(0.6);

    private void GeoportalZoomOut_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ZoomGeoportal(1.6);

    private void GeoportalPanLeft_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.PanGeoportal(-0.25, 0);

    private void GeoportalPanRight_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.PanGeoportal(0.25, 0);

    private void GeoportalPanUp_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.PanGeoportal(0, 0.25);

    private void GeoportalPanDown_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.PanGeoportal(0, -0.25);

    private void GeoportalFitProject_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.FitGeoportalToProjectPoints();

    private async void FetchGeoportalPoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is not null)
            await ViewModel.FetchGeoportalPointsInViewAsync();
    }

    private void ImportFetchedGeoportalPoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ImportFetchedGeoportalPoints();

    private void SaveGeoportalFeature_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveSelectedGeoportalFeatureToProject();

    private async void CopyGeoportalSource_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is null) return;
        string text = ViewModel.BuildGeoportalClipboardText(useConverted: false);
        if (string.IsNullOrWhiteSpace(text)) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    private async void CopyGeoportalConverted_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is null) return;
        string text = ViewModel.BuildGeoportalClipboardText(useConverted: true);
        if (string.IsNullOrWhiteSpace(text)) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    private void OpenGeoportalSketch_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        string? url = ViewModel?.SelectedGeoportalFeature?.SketchUrl;
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ViewModel?.ReportPointError($"Nie udało się otworzyć szkicu: {ex.Message}");
        }
    }

    private void SelectGeoportalHit_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: OsnowaFeatureInfo feature } && ViewModel is not null)
        {
            ViewModel.SelectedGeoportalFeature = feature;
            ViewModel.GeoportalSaveNumber = feature.Number;
        }
    }

    private void OpenTraverse_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenTraverseWindow();

    private void CloseTraverse_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseTraverseWindow();

    private void MinimizeTraverse_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeTraverseWindow();

    private void RestoreTraverse_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreTraverseWindow();

    private void MaximizeTraverse_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(TraverseWindow, ref _traverseRestoreBounds,
            ViewModel?.IsTraverseWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsTraverseWindowMaximized = value; });
    }

    private void TraverseWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(TraverseWindow, e);

    private void TraverseResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(TraverseWindow, sender, e, ViewModel?.IsTraverseWindowMaximized == true);

    private void AddTraverseStation_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddTraverseStation();

    private void RemoveTraverseStation_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: TraverseStationRow row })
            ViewModel?.RemoveTraverseStation(row);
    }

    private void SaveTraversePoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveTraversePoints();

    private void OpenDistanceIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenDistanceIntersection();

    private void OpenAngularIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenAngularIntersection();

    private void OpenDistanceAngleIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenDistanceAngleIntersection();

    private void CloseIntersectionDialog_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseIntersectionDialog();

    private void SaveIntersectionResult_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveIntersectionResult();

    private void MinimizeDistanceIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeDistanceIntersection();

    private void MinimizeAngularIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeAngularIntersection();

    private void MinimizeDistanceAngleIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeDistanceAngleIntersection();

    private void RestoreDistanceIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreDistanceIntersection();

    private void RestoreAngularIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreAngularIntersection();

    private void RestoreDistanceAngleIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreDistanceAngleIntersection();

    private void MaximizeDistanceIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(DistanceIntersectionWindow, ref _distanceIntersectionRestoreBounds,
            ViewModel?.IsDistanceIntersectionMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsDistanceIntersectionMaximized = value; });
    }

    private void MaximizeAngularIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(AngularIntersectionWindow, ref _angularIntersectionRestoreBounds,
            ViewModel?.IsAngularIntersectionMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsAngularIntersectionMaximized = value; });
    }

    private void MaximizeDistanceAngleIntersection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(DistanceAngleIntersectionWindow, ref _distanceAngleIntersectionRestoreBounds,
            ViewModel?.IsDistanceAngleIntersectionMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsDistanceAngleIntersectionMaximized = value; });
    }

    private void DistanceIntersectionWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(DistanceIntersectionWindow, e);

    private void AngularIntersectionWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(AngularIntersectionWindow, e);

    private void DistanceAngleIntersectionWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(DistanceAngleIntersectionWindow, e);

    private void DistanceIntersectionResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(DistanceIntersectionWindow, sender, e, ViewModel?.IsDistanceIntersectionMaximized == true);

    private void AngularIntersectionResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(AngularIntersectionWindow, sender, e, ViewModel?.IsAngularIntersectionMaximized == true);

    private void DistanceAngleIntersectionResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(DistanceAngleIntersectionWindow, sender, e, ViewModel?.IsDistanceAngleIntersectionMaximized == true);

    private void BeginIntersectionResize(Border window, object? sender, PointerPressedEventArgs e, bool isMaximized)
    {
        if (sender is not Border { Tag: string resizeMode }) return;
        ResizeMode mode = resizeMode switch
        {
            "Bottom" => ResizeMode.Bottom,
            "BottomLeft" => ResizeMode.BottomLeft,
            "BottomRight" => ResizeMode.BottomRight,
            _ => throw new ArgumentOutOfRangeException(nameof(resizeMode), resizeMode, "Nieznany uchwyt zmiany rozmiaru.")
        };
        BeginResize(window, e, isMaximized, mode);
    }

    private void ListaPunktow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenPointList();

    private void DodajPunkt_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenAddPoint();

    private void ImportPunktow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenImportFormats();

    private void EksportPunktow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenExportFormats();

    private void CloseExportFormats_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseExportFormats();

    private void ExportFormat_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { Content: string label })
            ViewModel?.BeginPointExport(label);
    }

    private void ClosePointExportSelection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ClosePointExportSelection();

    private async void ExportSelectedPoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel) return;
        if (viewModel.GetSelectedExportPoints().Count == 0)
        {
            viewModel.ReportPointError("Zaznacz co najmniej jeden punkt do eksportu.");
            return;
        }
        if (TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            viewModel.ReportPointError("Nie można otworzyć okna zapisu pliku.");
            return;
        }

        string format = viewModel.GetExportFormatKey(viewModel.SelectedPointExportFormat);
        string extension = format switch
        {
            "Plik tekstowy (.txt)" or "EWMapa ASCII (.txt)" => ".txt",
            "Plik CSV (.csv)" => ".csv",
            "Plik DXF/DWG" => ".dxf",
            "GI2000 (.gi2000)" => ".gi2000",
            "MIF (MapInfo 3.0)" => ".mif",
            "DGN (MicroStation)" => ".dgn",
            "WMF" => ".wmf",
            "Leica GSI" => ".gsi",
            "SHP (QGIS, ArcGIS)" => ".shp",
            _ => throw new InvalidOperationException($"Nieobsługiwany format eksportu: {format}")
        };
        FilePickerFileType[] fileTypes = format == "Plik DXF/DWG"
            ?
            [
                new FilePickerFileType("DXF") { Patterns = ["*.dxf"] },
                new FilePickerFileType("DWG") { Patterns = ["*.dwg"] }
            ]
            : [new FilePickerFileType(format) { Patterns = [$"*{extension}"] }];

        try
        {
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = format,
                SuggestedFileName = $"punkty{extension}",
                DefaultExtension = extension[1..],
                FileTypeChoices = fileTypes
            });
            if (file is null) return;
            viewModel.ExportSelectedPoints(file.Path.LocalPath);
        }
        catch (IOException ex)
        {
            viewModel.ReportPointError($"Nie udało się zapisać eksportu: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            viewModel.ReportPointError($"Brak uprawnień do zapisu eksportu: {ex.Message}");
        }
        catch (InvalidDataException ex)
        {
            viewModel.ReportPointError($"Nie można wyeksportować punktów: {ex.Message}");
        }
        catch (NotSupportedException ex)
        {
            viewModel.ReportPointError($"Nieobsługiwany format eksportu: {ex.Message}");
        }
        catch (FormatException ex)
        {
            viewModel.ReportPointError($"Eksport zawiera nieprawidłową współrzędną: {ex.Message}");
        }
    }

    private void CloseImportFormats_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseImportFormats();

    private async void ImportFormat_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Button { Content: string label } || ViewModel is not { } viewModel) return;
        string format = viewModel.GetImportFormatKey(label);

        viewModel.CloseImportFormats();
        if (format == "Import z Geoportalu (osnowa WMS)")
        {
            viewModel.OpenGeoportalOsnowaWindow();
            return;
        }

        if (format is not ("Import z postaci tekstowej" or "Import z pliku csv" or
            "Import z pliku dxf/dwg" or "Import z starego pliku dxf" or
            "Import z pliku DGN" or "Import z pliku GI2000" or "Import z pliku Geo-Info" or
            "Import z pliku EWMAPA" or
            "Import z innego projektu"))
        {
            viewModel.ReportPointError($"Import dla formatu „{format}” nie jest jeszcze dostępny.");
            return;
        }

        if (TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            ViewModel?.ReportPointError("Nie można otworzyć okna wyboru pliku.");
            return;
        }

        try
        {
            bool isTextImport = format == "Import z postaci tekstowej";
            bool isCsvImport = format == "Import z pliku csv";
            bool isDxfImport = format is "Import z pliku dxf/dwg" or "Import z starego pliku dxf";
            bool isDgnImport = format == "Import z pliku DGN";
            bool isGi2000Import = format == "Import z pliku GI2000";
            bool isGeoInfoG86Import = format == "Import z pliku Geo-Info";
            bool isEwmapaImport = format == "Import z pliku EWMAPA";
            bool isOtherProjectImport = format == "Import z innego projektu";
            bool isLegacyDxfImport = format == "Import z starego pliku dxf";
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = format,
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType(isTextImport
                        ? "Pliki tekstowe"
                        : isCsvImport
                            ? "Pliki CSV i arkusze OpenDocument"
                            : isDxfImport
                                ? "Pliki CAD DXF/DWG"
                                : isDgnImport
                                    ? "Pliki MicroStation DGN"
                                : isGi2000Import
                                    ? "Pliki GI2000"
                                    : isGeoInfoG86Import
                                        ? "Pliki Geo-Info G-86"
                                            : isEwmapaImport
                                                ? "Pliki tekstowe EWMAPA ASCII"
                                                : "Projekty GeoAPP")
                    {
                        Patterns = isTextImport
                            ? ["*.txt"]
                            : isCsvImport
                                ? ["*.csv", "*.ods"]
                                : isDxfImport
                                    ? isLegacyDxfImport ? ["*.dxf"] : ["*.dxf", "*.dwg"]
                                    : isDgnImport
                                        ? ["*.dgn"]
                                    : isGi2000Import
                                        ? ["*.gi2000", "*.gi2", "*.txt"]
                                        : isGeoInfoG86Import
                                            ? ["*.g86"]
                                            : isEwmapaImport ? ["*.txt", "*.asc"] : ["*.prj"]
                    }
                ]
            });

            if (files.Count == 0) return;
            string extension = Path.GetExtension(files[0].Name);
            bool isOdsImport = extension.Equals(".ods", StringComparison.OrdinalIgnoreCase);
            bool isDwgImport = isDxfImport && !isLegacyDxfImport &&
                               extension.Equals(".dwg", StringComparison.OrdinalIgnoreCase);
            bool isDxfFile = extension.Equals(".dxf", StringComparison.OrdinalIgnoreCase);
            if (isDgnImport && !extension.Equals(".dgn", StringComparison.OrdinalIgnoreCase))
            {
                viewModel.ReportPointError("Wybierz plik MicroStation z rozszerzeniem .dgn.");
                return;
            }
            if (isCsvImport && !extension.Equals(".csv", StringComparison.OrdinalIgnoreCase) && !isOdsImport)
            {
                viewModel.ReportPointError("Wybierz plik z rozszerzeniem .csv lub .ods.");
                return;
            }
            if (isDxfImport && !isDwgImport && !isDxfFile)
            {
                viewModel.ReportPointError(isLegacyDxfImport
                    ? "Wybierz plik z rozszerzeniem .dxf."
                    : "Wybierz plik z rozszerzeniem .dxf lub .dwg.");
                return;
            }
            if (isOtherProjectImport && !extension.Equals(".prj", StringComparison.OrdinalIgnoreCase))
            {
                viewModel.ReportPointError("Wybierz projekt GeoAPP z rozszerzeniem .prj.");
                return;
            }
            if (isEwmapaImport && !extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".asc", StringComparison.OrdinalIgnoreCase))
            {
                viewModel.ReportPointError("Wybierz tekstowy plik ASCII EWMAPA z rozszerzeniem .txt lub .asc.");
                return;
            }

            await using var stream = await files[0].OpenReadAsync();
            if (isTextImport)
            {
                using var reader = new StreamReader(stream);
                viewModel.ConfigureTextImport(await reader.ReadToEndAsync(), files[0].Name);
            }
            else if (isCsvImport)
            {
                string contents;
                if (isOdsImport)
                {
                    contents = OpenDocumentSpreadsheetReader.ReadFirstSheet(stream);
                }
                else
                {
                    using var reader = new StreamReader(stream);
                    contents = await reader.ReadToEndAsync();
                }

                viewModel.ConfigureCsvImport(contents, isOdsImport, files[0].Name);
            }
            else if (isDxfImport)
            {
                viewModel.ConfigureDxfPointImport(stream, files[0].Name, isDwgImport);
            }
            else if (isDgnImport)
            {
                viewModel.ImportSurveyPoints(
                    DgnPointReader.ReadPoints(files[0].Path.LocalPath),
                    files[0].Name,
                    "DGN",
                    format);
            }
            else if (isOtherProjectImport)
            {
                ProjectData project = ProjectArchiveStore.ReadArchive(files[0].Path.LocalPath);
                viewModel.ImportSurveyPoints(project.Points, files[0].Name, "GeoAPP .prj", format);
            }
            else if (isGi2000Import)
            {
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer);
                viewModel.ImportGi2000Points(DecodeGi2000Text(buffer.ToArray()), files[0].Name);
            }
            else if (isGeoInfoG86Import)
            {
                using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
                viewModel.ConfigureTextImport(await reader.ReadToEndAsync(), files[0].Name, format);
            }
            else if (isEwmapaImport)
            {
                using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
                viewModel.ConfigureTextImport(await reader.ReadToEndAsync(), files[0].Name, format);
            }

            else
            {
                using var reader = new StreamReader(stream);
                string contents = await reader.ReadToEndAsync();
                viewModel.ImportPoints(contents.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
            }
        }
        catch (IOException ex)
        {
            ViewModel?.ReportPointError($"Nie udało się odczytać pliku importu: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            ViewModel?.ReportPointError($"Brak uprawnień do odczytu pliku importu: {ex.Message}");
        }
        catch (System.Xml.XmlException ex)
        {
            ViewModel?.ReportPointError($"Plik ODS zawiera nieprawidłowe dane XML: {ex.Message}");
        }
        catch (InvalidDataException ex)
        {
            ViewModel?.ReportPointError($"{format}: {ex.Message}");
        }
    }

    private static string DecodeGi2000Text(byte[] content)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(content);
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1250).GetString(content);
        }
    }

    private void CloseTextImportConfiguration_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseTextImportConfiguration();

    private void ConfirmTextImport_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ImportConfiguredText();

    private void CloseCsvImportConfiguration_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseCsvImportConfiguration();

    private void ConfirmCsvImport_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ImportConfiguredText();

    private void CloseImportNotification_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseImportNotification();

    private void CloseDxfImportConfiguration_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseDxfImportConfiguration();

    private void ImportSelectedDxfPointLayers_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ImportSelectedDxfPointLayers();

    private void TogglePointDeleteMode_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        TogglePointDeleteMode();

    private void TogglePointDeleteMode()
    {
        ViewModel?.TogglePointDeleteMode();
        ResetVisiblePointSelections();
    }

    private void RenumberPoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ViewModel?.TogglePointRenumberMode();
        ResetVisiblePointSelections();
    }

    private void RenumberPointsFromMenu_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel) return;
        PreparePointSelection(viewModel.TogglePointRenumberMode);
    }

    private void RecodingPoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel) PreparePointSelection(viewModel.StartPointRecodingMode);
    }

    private void AveragePoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel) PreparePointSelection(viewModel.StartPointAveragingMode);
    }

    private void ComparePoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel) PreparePointSelection(viewModel.StartPointComparingMode);
    }

    private void ChangePointCrs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel) PreparePointSelection(viewModel.StartPointCrsChangeMode);
    }

    private void ChangePointCrsFromMenu_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel) PreparePointSelection(viewModel.StartPointCrsChangeMode);
    }

    private void OpenPointCrsChangeDialog_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ViewModel?.OpenPointCrsChangeDialog();
        ResetVisiblePointSelections();
    }

    private void ClosePointCrsChangeDialog_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ClosePointCrsChangeDialog();

    private void ApplyPointCrsChange_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ViewModel?.ApplyPointCrsChange();
        ResetVisiblePointSelections();
    }

    private void AutoDetectImportCrs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AutoDetectImportSourceCrs();

    private void ApplyImportSuggestedZone_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ApplyImportSuggestedZone();

    private void ApplyPointSuggestedZone_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ApplyPointSuggestedZone();

    private void RecodingPointsFromMenu_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel) PreparePointSelection(viewModel.StartPointRecodingMode);
    }

    private void AveragePointsFromMenu_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel) PreparePointSelection(viewModel.StartPointAveragingMode);
    }

    private void ComparePointsFromMenu_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel) PreparePointSelection(viewModel.StartPointComparingMode);
    }

    private void PreparePointSelection(Action startSelection)
    {
        if (ViewModel is not { } viewModel) return;
        if (viewModel.IsPointListOpen) viewModel.RestorePointList();
        else viewModel.OpenPointList();
        startSelection();
        ResetVisiblePointSelections();
    }

    private void OpenPointRenumberDialog_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenPointRenumberDialog();

    private void ClosePointRenumberDialog_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ViewModel?.ClosePointRenumberDialog();
        ResetVisiblePointSelections();
    }

    private void ApplyPointRenumbering_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ViewModel?.ApplyPointRenumbering();
        ResetVisiblePointSelections();
    }

    private void OpenPointRecodeDialog_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenPointRecodingDialog();

    private void ClosePointRecodeDialog_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ViewModel?.ClosePointRecodingDialog();
        ResetVisiblePointSelections();
    }

    private void ApplyPointRecoding_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ViewModel?.ApplyPointRecoding();
        ResetVisiblePointSelections();
    }

    private void CalculateSelectedPointAverage_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ViewModel?.CalculateSelectedPointAverage();
        ResetVisiblePointSelections();
    }

    private void ClosePointAverageDialog_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ClosePointAverageDialog();

    private void SaveAveragePoint_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveAveragePoint();

    private void ShowSelectedPointComparison_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ViewModel?.ShowSelectedPointComparison();
        ResetVisiblePointSelections();
    }

    private void ClosePointComparisonDialog_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ClosePointComparisonDialog();

    private void ResetVisiblePointSelections()
    {
        foreach (CheckBox checkBox in PointListWindow.GetVisualDescendants().OfType<CheckBox>())
            checkBox.IsChecked = false;
    }

    private void PointSelection_Changed(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: SurveyPoint point, IsChecked: bool isChecked } ||
            ViewModel is not { } viewModel) return;
        if (viewModel.IsPointComparingMode && isChecked && viewModel.SelectedPointComparisonCount >= 2)
        {
            viewModel.ReportPointError("Można zaznaczyć maksymalnie dwa punkty do porównania.");
            ((CheckBox)sender).IsChecked = false;
            return;
        }
        viewModel.SetPointDeleteSelection(point, isChecked);
    }

    private void DeleteSelectedPoints_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.DeleteSelectedPoints();

    private void MinimizePointList_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizePointList();

    private void MaximizePointList_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(PointListWindow, ref _pointListRestoreBounds, ViewModel?.IsPointListMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsPointListMaximized = value; });
    }

    private void ClosePointList_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ClosePointList();

    private void RestorePointList_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestorePointList();

    private void MinimizeAddPoint_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeAddPoint();

    private void MaximizeAddPoint_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(AddPointWindow, ref _addPointRestoreBounds, ViewModel?.IsAddPointMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsAddPointMaximized = value; });
    }

    private void CloseAddPoint_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseAddPoint();

    private void RestoreAddPoint_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreAddPoint();

    private void SavePoint_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddPoint();

    private void PointListResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginResize(PointListWindow, e, ViewModel?.IsPointListMaximized == true, ResizeMode.BottomRight);

    private void AddPointResize_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: string resizeMode }) return;
        ResizeMode mode = resizeMode switch
        {
            "Bottom" => ResizeMode.Bottom,
            "BottomLeft" => ResizeMode.BottomLeft,
            "BottomRight" => ResizeMode.BottomRight,
            _ => throw new ArgumentOutOfRangeException(nameof(resizeMode), resizeMode, "Nieznany uchwyt zmiany rozmiaru.")
        };
        BeginResize(AddPointWindow, e, ViewModel?.IsAddPointMaximized == true, mode);
    }

    private void BeginResize(Border window, PointerPressedEventArgs e, bool isMaximized, ResizeMode mode)
    {
        if (isMaximized || !e.GetCurrentPoint(window).Properties.IsLeftButtonPressed) return;

        _resizedWindow = window;
        _resizeMode = mode;
        _resizePointer = e.Pointer;
        _resizeStart = e.GetPosition(WorkspaceCanvas);
        _resizeStartSize = window.Bounds.Size;
        _resizeStartPosition = new Point(Canvas.GetLeft(window), Canvas.GetTop(window));
        _resizePointer.Capture(window);
        e.Handled = true;
    }

    private void PointColumnResize_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: string resizeTag } ||
            ViewModel is not { } viewModel ||
            !e.GetCurrentPoint(PointListHeaderGrid).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (!int.TryParse(resizeTag, out int dividerIndex)) return;

        var visibleColumns = new List<int> { 0, 1, 2 };
        if (viewModel.ShowPointHeight) visibleColumns.Add(3);
        if (viewModel.ShowPointCode) visibleColumns.Add(4);
        if (dividerIndex < 0 || dividerIndex >= visibleColumns.Count - 1) return;

        _resizedColumnPairLeft = visibleColumns[dividerIndex];
        _resizedColumnPairRight = visibleColumns[dividerIndex + 1];
        _resizingRightmostColumn = _resizedColumnPairRight == visibleColumns[^1];
        _columnResizeStartX = e.GetPosition(PointListHeaderGrid).X;
        _columnResizeStartLeftWidth =
            PointListHeaderGrid.ColumnDefinitions[GetVisualColumnIndex(_resizedColumnPairLeft.Value)].ActualWidth;
        _columnResizeStartRightWidth =
            PointListHeaderGrid.ColumnDefinitions[GetVisualColumnIndex(_resizedColumnPairRight)].ActualWidth;
        _columnResizeStartLeftWeight =
            GetColumnWidth(viewModel, _resizedColumnPairLeft.Value).Value;
        _columnResizeStartRightWeight =
            GetColumnWidth(viewModel, _resizedColumnPairRight).Value;
        _resizePointer = e.Pointer;
        _resizePointer.Capture(this);
        e.Handled = true;
    }

    private static double GetMinimumColumnWidth(int columnIndex) => columnIndex switch
    {
        0 => 68,
        1 or 2 => 90,
        3 => 64,
        4 => 72,
        _ => throw new ArgumentOutOfRangeException(nameof(columnIndex))
    };

    private static GridLength GetColumnWidth(ObliczeniaViewModel viewModel, int columnIndex) =>
        columnIndex switch
        {
            0 => viewModel.PointNumberColumnWidth,
            1 => viewModel.PointXColumnWidth,
            2 => viewModel.PointYColumnWidth,
            3 => viewModel.PointHeightColumnWidth,
            4 => viewModel.PointCodeColumnWidth,
            _ => throw new ArgumentOutOfRangeException(nameof(columnIndex))
        };

    private static void SetColumnWidth(ObliczeniaViewModel viewModel, int columnIndex, double width)
    {
        var columnWidth = new GridLength(width, GridUnitType.Star);
        switch (columnIndex)
        {
            case 0:
                viewModel.PointNumberColumnWidth = columnWidth;
                break;
            case 1:
                viewModel.PointXColumnWidth = columnWidth;
                break;
            case 2:
                viewModel.PointYColumnWidth = columnWidth;
                break;
            case 3:
                viewModel.PointHeightColumnWidth = columnWidth;
                break;
            case 4:
                viewModel.PointCodeColumnWidth = columnWidth;
                break;
        }
    }

    private static int GetVisualColumnIndex(int columnIndex) => columnIndex * 2;

    private void ToggleMaximize(Border window, ref Rect restoreBounds, bool isMaximized, Action<bool> setMaximized)
    {
        if (isMaximized)
        {
            window.Width = restoreBounds.Width;
            window.Height = restoreBounds.Height;
            Canvas.SetLeft(window, restoreBounds.X);
            Canvas.SetTop(window, restoreBounds.Y);
            setMaximized(false);
            return;
        }

        restoreBounds = new Rect(Canvas.GetLeft(window), Canvas.GetTop(window),
            window.Bounds.Width, window.Bounds.Height);
        Maximize(window);
        setMaximized(true);
    }

    private void Workspace_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (ViewModel?.IsPointListMaximized == true) Maximize(PointListWindow);
        if (ViewModel?.IsAddPointMaximized == true) Maximize(AddPointWindow);
        if (ViewModel?.IsDistanceIntersectionMaximized == true) Maximize(DistanceIntersectionWindow);
        if (ViewModel?.IsAngularIntersectionMaximized == true) Maximize(AngularIntersectionWindow);
        if (ViewModel?.IsDistanceAngleIntersectionMaximized == true) Maximize(DistanceAngleIntersectionWindow);
        if (ViewModel?.IsTraverseWindowMaximized == true) Maximize(TraverseWindow);
        if (ViewModel?.IsObservationWindowMaximized == true) Maximize(ObservationWindow);
        if (ViewModel?.IsAdjustmentWindowMaximized == true) Maximize(AdjustmentWindow);
        if (ViewModel?.IsGeoportalWindowMaximized == true) Maximize(GeoportalOsnowaWindow);
        if (ViewModel?.IsStatykaWindowMaximized == true) Maximize(StatykaWindow);
    }

    private void Maximize(Border window)
    {
        window.Width = WorkspaceCanvas.Bounds.Width;
        window.Height = WorkspaceCanvas.Bounds.Height;
        Canvas.SetLeft(window, 0);
        Canvas.SetTop(window, 0);
    }

    private void PointListTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(PointListWindow, e);

    private void AddPointTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(AddPointWindow, e);


    private void OpenDomiar_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenDomiarWindow();

    private void CloseDomiar_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseDomiarWindow();

    private void MinimizeDomiar_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeDomiarWindow();

    private void RestoreDomiar_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreDomiarWindow();

    private void MaximizeDomiar_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(DomiarWindow, ref _domiarRestoreBounds,
            ViewModel?.IsDomiarWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsDomiarWindowMaximized = value; });
    }

    private void DomiarWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(DomiarWindow, e);

    private void DomiarResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(DomiarWindow, sender, e, ViewModel?.IsDomiarWindowMaximized == true);


    private void OpenWciecieWstecz_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenWciecieWsteczWindow();

    private void CloseWciecieWstecz_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseWciecieWsteczWindow();

    private void MinimizeWciecieWstecz_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeWciecieWsteczWindow();

    private void RestoreWciecieWstecz_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreWciecieWsteczWindow();

    private void MaximizeWciecieWstecz_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(WciecieWsteczWindow, ref _wciecieWsteczRestoreBounds,
            ViewModel?.IsWciecieWsteczWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsWciecieWsteczWindowMaximized = value; });
    }

    private void WciecieWsteczWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(WciecieWsteczWindow, e);

    private void WciecieWsteczResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(WciecieWsteczWindow, sender, e, ViewModel?.IsWciecieWsteczWindowMaximized == true);


    private void OpenPrzeciecie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenPrzeciecieWindow();

    private void ClosePrzeciecie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ClosePrzeciecieWindow();

    private void MinimizePrzeciecie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizePrzeciecieWindow();

    private void RestorePrzeciecie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestorePrzeciecieWindow();

    private void MaximizePrzeciecie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(PrzeciecieWindow, ref _przeciecieRestoreBounds,
            ViewModel?.IsPrzeciecieWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsPrzeciecieWindowMaximized = value; });
    }

    private void PrzeciecieWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(PrzeciecieWindow, e);

    private void PrzeciecieResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(PrzeciecieWindow, sender, e, ViewModel?.IsPrzeciecieWindowMaximized == true);


    private void OpenHelmert_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenHelmertWindow();

    private void CloseHelmert_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseHelmertWindow();

    private void MinimizeHelmert_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeHelmertWindow();

    private void RestoreHelmert_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreHelmertWindow();

    private void MaximizeHelmert_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(HelmertWindow, ref _helmertRestoreBounds,
            ViewModel?.IsHelmertWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsHelmertWindowMaximized = value; });
    }

    private void HelmertWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(HelmertWindow, e);

    private void HelmertResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(HelmertWindow, sender, e, ViewModel?.IsHelmertWindowMaximized == true);


    private void OpenObjetosci_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenObjetosciWindow();

    private void CloseObjetosci_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseObjetosciWindow();

    private void MinimizeObjetosci_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeObjetosciWindow();

    private void RestoreObjetosci_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreObjetosciWindow();

    private void MaximizeObjetosci_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(ObjetosciWindow, ref _objetosciRestoreBounds,
            ViewModel?.IsObjetosciWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsObjetosciWindowMaximized = value; });
    }

    private void ObjetosciWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(ObjetosciWindow, e);

    private void ObjetosciResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(ObjetosciWindow, sender, e, ViewModel?.IsObjetosciWindowMaximized == true);


    private void OpenNiwelacja_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenNiwelacjaWindow();

    private void CloseNiwelacja_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseNiwelacjaWindow();

    private void MinimizeNiwelacja_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeNiwelacjaWindow();

    private void RestoreNiwelacja_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreNiwelacjaWindow();

    private void MaximizeNiwelacja_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(NiwelacjaWindow, ref _niwelacjaRestoreBounds,
            ViewModel?.IsNiwelacjaWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsNiwelacjaWindowMaximized = value; });
    }

    private void NiwelacjaWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(NiwelacjaWindow, e);

    private void NiwelacjaResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(NiwelacjaWindow, sender, e, ViewModel?.IsNiwelacjaWindowMaximized == true);


    private void OpenTachymetria_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenTachymetriaWindow();

    private void CloseTachymetria_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseTachymetriaWindow();

    private void MinimizeTachymetria_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeTachymetriaWindow();

    private void RestoreTachymetria_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreTachymetriaWindow();

    private void MaximizeTachymetria_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(TachymetriaWindow, ref _tachymetriaRestoreBounds,
            ViewModel?.IsTachymetriaWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsTachymetriaWindowMaximized = value; });
    }

    private void TachymetriaWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(TachymetriaWindow, e);

    private void TachymetriaResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(TachymetriaWindow, sender, e, ViewModel?.IsTachymetriaWindowMaximized == true);


    private void OpenDomiarH_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenDomiarHWindow();

    private void CloseDomiarH_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseDomiarHWindow();

    private void MinimizeDomiarH_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeDomiarHWindow();

    private void RestoreDomiarH_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreDomiarHWindow();

    private void MaximizeDomiarH_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(DomiarHWindow, ref _domiarHRestoreBounds,
            ViewModel?.IsDomiarHWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsDomiarHWindowMaximized = value; });
    }

    private void DomiarHWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(DomiarHWindow, e);

    private void DomiarHResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(DomiarHWindow, sender, e, ViewModel?.IsDomiarHWindowMaximized == true);


    private void OpenKalibracjaGnss_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenKalibracjaGnssWindow();

    private void CloseKalibracjaGnss_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseKalibracjaGnssWindow();

    private void MinimizeKalibracjaGnss_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeKalibracjaGnssWindow();

    private void RestoreKalibracjaGnss_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreKalibracjaGnssWindow();

    private void MaximizeKalibracjaGnss_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(KalibracjaGnssWindow, ref _kalibracjaGnssRestoreBounds,
            ViewModel?.IsKalibracjaGnssWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsKalibracjaGnssWindowMaximized = value; });
    }

    private void KalibracjaGnssWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(KalibracjaGnssWindow, e);

    private void KalibracjaGnssResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(KalibracjaGnssWindow, sender, e, ViewModel?.IsKalibracjaGnssWindowMaximized == true);


    private void OpenRaporty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenRaportyWindow();

    private void CloseRaporty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseRaportyWindow();

    private void MinimizeRaporty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeRaportyWindow();

    private void RestoreRaporty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreRaportyWindow();

    private void MaximizeRaporty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(RaportyWindow, ref _raportyRestoreBounds,
            ViewModel?.IsRaportyWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsRaportyWindowMaximized = value; });
    }

    private void RaportyWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(RaportyWindow, e);

    private void RaportyResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(RaportyWindow, sender, e, ViewModel?.IsRaportyWindowMaximized == true);

    private void OpenAnalizaDokladnosciowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenAnalizaDokladnosciowaWindow();
    private void CloseAnalizaDokladnosciowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseAnalizaDokladnosciowaWindow();
    private void MinimizeAnalizaDokladnosciowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeAnalizaDokladnosciowaWindow();
    private void RestoreAnalizaDokladnosciowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreAnalizaDokladnosciowaWindow();
    private void MaximizeAnalizaDokladnosciowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(AnalizaDokladnosciowaWindow, ref _analizaDokladnosciowaRestoreBounds,
            ViewModel?.IsAnalizaDokladnosciowaWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsAnalizaDokladnosciowaWindowMaximized = value; });
    }
    private void AnalizaDokladnosciowaWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(AnalizaDokladnosciowaWindow, e);
    private void AnalizaDokladnosciowaResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(AnalizaDokladnosciowaWindow, sender, e, ViewModel?.IsAnalizaDokladnosciowaWindowMaximized == true);
    private void RunAnalizaDokladnosciowa_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunAnalizaDokladnosciowa();

    private void OpenAnalizaStatystyczna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenAnalizaStatystycznaWindow();
    private void CloseAnalizaStatystyczna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseAnalizaStatystycznaWindow();
    private void MinimizeAnalizaStatystyczna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeAnalizaStatystycznaWindow();
    private void RestoreAnalizaStatystyczna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreAnalizaStatystycznaWindow();
    private void MaximizeAnalizaStatystyczna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(AnalizaStatystycznaWindow, ref _analizaStatystycznaRestoreBounds,
            ViewModel?.IsAnalizaStatystycznaWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsAnalizaStatystycznaWindowMaximized = value; });
    }
    private void AnalizaStatystycznaWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(AnalizaStatystycznaWindow, e);
    private void AnalizaStatystycznaResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(AnalizaStatystycznaWindow, sender, e, ViewModel?.IsAnalizaStatystycznaWindowMaximized == true);
    private void RunAnalizaStatystycznaMnw_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunAnalizaStatystycznaMnw();
    private void RunAnalizaStatystycznaManual_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunAnalizaStatystycznaManual();

    private void SaveDomiar_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SaveDomiarResult();
    private void SaveWciecieWstecz_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SaveWciecieWsteczResult();
    private void SavePrzeciecie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SavePrzeciecieResult();
    private void AddHelmertPair_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddHelmertPair();
    private void RemoveHelmertPair_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HelmertPairRow row }) ViewModel?.RemoveHelmertPair(row);
    }
    private void FitHelmert_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.FitHelmertTransform();
    private void ApplyHelmert_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.ApplyHelmertToSelectedPoints();
    private void AddAreaVertex_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddAreaVertex();
    private void RemoveAreaVertex_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PolygonVertexRow row }) ViewModel?.RemoveAreaVertex(row);
    }
    private void FillAreaFromPointNumbers_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.FillAreaVerticesFromPointNumbers();
    private void ComputeArea_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.ComputeArea();
    private void ComputeVolume_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.ComputeVolume();
    private void AddLevelingSight_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddLevelingSight();
    private void RemoveLevelingSight_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LevelingSightRow row }) ViewModel?.RemoveLevelingSight(row);
    }
    private void AddNivSurfaceSight_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddNivSurfaceSight();
    private void RemoveNivSurfaceSight_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LevelingSurfaceSightRow row }) ViewModel?.RemoveNivSurfaceSight(row);
    }
    private void RunLeveling_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.RunLeveling();
    private void SaveLeveling_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SaveLevelingHeights();

    private Rect _metodyNiwelacjiRestoreBounds;
    private void OpenMetodyNiwelacji_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenMetodyNiwelacjiWindow();
    private void CloseMetodyNiwelacji_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseMetodyNiwelacjiWindow();
    private void MinimizeMetodyNiwelacji_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeMetodyNiwelacjiWindow();
    private void RestoreMetodyNiwelacji_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreMetodyNiwelacjiWindow();
    private void MaximizeMetodyNiwelacji_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(MetodyNiwelacjiWindow, ref _metodyNiwelacjiRestoreBounds,
            ViewModel?.IsMetodyNiwelacjiWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsMetodyNiwelacjiWindowMaximized = value; });
    }
    private void MetodyNiwelacjiWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(MetodyNiwelacjiWindow, e);
    private void MetodyNiwelacjiResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(MetodyNiwelacjiWindow, sender, e, ViewModel?.IsMetodyNiwelacjiWindowMaximized == true);
    private void RunMetodyNiwelacji_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunMetodyNiwelacji();
    private void SaveMetodyNiwelacji_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveMetodyNiwelacji();
    private void AddMnFotoPoint_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddMnFotoPoint();
    private void RemoveMnFotoPoint_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LevelingDemPointRow row }) ViewModel?.RemoveMnFotoPoint(row);
    }
    private void SaveTachymetria_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SaveTachymetriaResult();
    private void SaveDomiarH_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SaveDomiarHResult();
    private void AddKalibracjaPair_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddKalibracjaPair();
    private void RemoveKalibracjaPair_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: GnssCalibrationPairRow row }) ViewModel?.RemoveKalibracjaPair(row);
    }
    private void FillKalibracjaFromNumbers_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.FillKalibracjaFromPointNumbers();
    private void FitKalibracja_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.FitKalibracja();
    private void ApplyKalibracja_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.ApplyKalibracjaToSelected();
    private void GenerateRaporty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.GenerateClassicalReport();

    private void OpenKontrolaKatow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenKontrolaKatowWindow();

    private void CloseKontrolaKatow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseKontrolaKatowWindow();

    private void MinimizeKontrolaKatow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeKontrolaKatowWindow();

    private void RestoreKontrolaKatow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreKontrolaKatowWindow();

    private void MaximizeKontrolaKatow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(KontrolaKatowWindow, ref _kontrolaKatowRestoreBounds,
            ViewModel?.IsKontrolaKatowWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsKontrolaKatowWindowMaximized = value; });
    }

    private void KontrolaKatowWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(KontrolaKatowWindow, e);

    private void KontrolaKatowResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(KontrolaKatowWindow, sender, e, ViewModel?.IsKontrolaKatowWindowMaximized == true);

    private void RunKontrolaKatow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunKontrolaKatow();

    private void OpenWolneStanowisko_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenWolneStanowiskoWindow();

    private void CloseWolneStanowisko_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseWolneStanowiskoWindow();

    private void MinimizeWolneStanowisko_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeWolneStanowiskoWindow();

    private void RestoreWolneStanowisko_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreWolneStanowiskoWindow();

    private void MaximizeWolneStanowisko_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(WolneStanowiskoWindow, ref _wolneStanowiskoRestoreBounds,
            ViewModel?.IsWolneStanowiskoWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsWolneStanowiskoWindowMaximized = value; });
    }

    private void WolneStanowiskoWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(WolneStanowiskoWindow, e);

    private void WolneStanowiskoResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(WolneStanowiskoWindow, sender, e, ViewModel?.IsWolneStanowiskoWindowMaximized == true);

    private void AddFreeStationObs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddFreeStationObservation();

    private void FillFreeStationObs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.FillAllFreeStationObsFromPoints();

    private void RemoveFreeStationObs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FreeStationObsRow row })
            ViewModel?.RemoveFreeStationObservation(row);
    }

    private void AddFreeStationShot_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddFreeStationShot();

    private void RemoveFreeStationShot_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FreeStationShotRow row })
            ViewModel?.RemoveFreeStationShot(row);
    }

    private void RunWolneStanowisko_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunWolneStanowisko();

    private void SaveWolneStanowisko_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveWolneStanowiskoResult();

    private void OpenWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenWcieciePrzestrzenneWindow();

    private void CloseWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseWcieciePrzestrzenneWindow();

    private void MinimizeWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeWcieciePrzestrzenneWindow();

    private void RestoreWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreWcieciePrzestrzenneWindow();

    private void MaximizeWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(WcieciePrzestrzenneWindow, ref _wcieciePrzestrzenneRestoreBounds,
            ViewModel?.IsWcieciePrzestrzenneWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsWcieciePrzestrzenneWindowMaximized = value; });
    }

    private void WcieciePrzestrzenneWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(WcieciePrzestrzenneWindow, e);

    private void WcieciePrzestrzenneResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(WcieciePrzestrzenneWindow, sender, e, ViewModel?.IsWcieciePrzestrzenneWindowMaximized == true);

    private void AddSpatialIntersectionObs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddSpatialIntersectionObservation();

    private void FillSpatialIntersectionObs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.FillAllSpatialIntersectionObsFromPoints();

    private void RemoveSpatialIntersectionObs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SpatialIntersectionObsRow row })
            ViewModel?.RemoveSpatialIntersectionObservation(row);
    }

    private void RunWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunWcieciePrzestrzenne();

    private void SaveWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveWcieciePrzestrzenneResult();

    private void OpenFotoWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenFotoWcieciePrzestrzenneWindow();

    private void CloseFotoWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseFotoWcieciePrzestrzenneWindow();

    private void MinimizeFotoWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeFotoWcieciePrzestrzenneWindow();

    private void RestoreFotoWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreFotoWcieciePrzestrzenneWindow();

    private void MaximizeFotoWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(FotoWcieciePrzestrzenneWindow, ref _fotoWcieciePrzestrzenneRestoreBounds,
            ViewModel?.IsFotoWcieciePrzestrzenneWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsFotoWcieciePrzestrzenneWindowMaximized = value; });
    }

    private void FotoWcieciePrzestrzenneWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(FotoWcieciePrzestrzenneWindow, e);

    private void FotoWcieciePrzestrzenneResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(FotoWcieciePrzestrzenneWindow, sender, e, ViewModel?.IsFotoWcieciePrzestrzenneWindowMaximized == true);

    private void AddPhotoSpaceRay_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddPhotoSpaceRay();

    private void RemovePhotoSpaceRay_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PhotoSpaceRayRow row })
            ViewModel?.RemovePhotoSpaceRay(row);
    }

    private void RunFotoWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RunFotoWcieciePrzestrzenne();

    private void SaveFotoWcieciePrzestrzenne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.SaveFotoWcieciePrzestrzenneResult();

    private void OpenRedukcje_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenRedukcjeWindow();

    private void CloseRedukcje_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseRedukcjeWindow();

    private void MinimizeRedukcje_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeRedukcjeWindow();

    private void RestoreRedukcje_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreRedukcjeWindow();

    private void MaximizeRedukcje_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(RedukcjeWindow, ref _redukcjeRestoreBounds,
            ViewModel?.IsRedukcjeWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsRedukcjeWindowMaximized = value; });
    }

    private void RedukcjeWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(RedukcjeWindow, e);

    private void RedukcjeResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(RedukcjeWindow, sender, e, ViewModel?.IsRedukcjeWindowMaximized == true);

    private void AddKontrolaEpoch_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddKontrolaEpochRow();

    private void RemoveKontrolaEpoch_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: EpochAngleCompareRow row })
            ViewModel?.RemoveKontrolaEpochRow(row);
    }

    private void AddKontrolaDirection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.AddKontrolaDirectionRow();

    private void RemoveKontrolaDirection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: StationDirectionRow row })
            ViewModel?.RemoveKontrolaDirectionRow(row);
    }

    private void LoadKontrolaDirections_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.LoadKontrolaDirectionsFromObservations();

    private void BeginDrag(Border window, PointerPressedEventArgs e)
    {
        for (Control? source = e.Source as Control;
             source is not null && !ReferenceEquals(source, window);
             source = source.Parent as Control)
        {
            if (source is Button) return;
        }

        if (!e.GetCurrentPoint(window).Properties.IsLeftButtonPressed || IsWindowMaximized(window))
            return;

        _draggedWindow = window;
        _dragPointer = e.Pointer;
        _dragStart = e.GetPosition(WorkspaceCanvas);
        _dragPointer.Capture(window);
        e.Handled = true;
    }

    private bool IsWindowMaximized(Border window)
    {
        if (ReferenceEquals(window, PointListWindow))
            return ViewModel?.IsPointListMaximized == true;
        if (ReferenceEquals(window, AddPointWindow))
            return ViewModel?.IsAddPointMaximized == true;
        if (ReferenceEquals(window, DistanceIntersectionWindow))
            return ViewModel?.IsDistanceIntersectionMaximized == true;
        if (ReferenceEquals(window, AngularIntersectionWindow))
            return ViewModel?.IsAngularIntersectionMaximized == true;
        if (ReferenceEquals(window, DistanceAngleIntersectionWindow))
            return ViewModel?.IsDistanceAngleIntersectionMaximized == true;
        if (ReferenceEquals(window, TraverseWindow))
            return ViewModel?.IsTraverseWindowMaximized == true;
        if (ReferenceEquals(window, ObservationWindow))
            return ViewModel?.IsObservationWindowMaximized == true;
        if (ReferenceEquals(window, AdjustmentWindow))
            return ViewModel?.IsAdjustmentWindowMaximized == true;
        if (ReferenceEquals(window, GeoportalOsnowaWindow))
            return ViewModel?.IsGeoportalWindowMaximized == true;
        if (ReferenceEquals(window, StatykaWindow))
            return ViewModel?.IsStatykaWindowMaximized == true;
        return false;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_resizedColumnPairLeft is int leftColumnIndex && ViewModel is { } pairViewModel)
        {
            double currentX = e.GetPosition(PointListHeaderGrid).X;
            double delta = currentX - _columnResizeStartX;
            if (_resizingRightmostColumn)
            {
                double rightmostMinimumDelta = GetMinimumColumnWidth(2) - _columnResizeStartLeftWidth;
                double rightmostMaximumDelta = _columnResizeStartRightWidth -
                    GetMinimumColumnWidth(_resizedColumnPairRight);
                delta = Math.Clamp(delta, rightmostMinimumDelta, rightmostMaximumDelta);
                double resizedLeftWidth = _columnResizeStartLeftWidth + delta;
                double rightWidth = _columnResizeStartRightWidth - delta;
                double pairPixelWidth = _columnResizeStartLeftWidth + _columnResizeStartRightWidth;
                double rightmostPairWeight = _columnResizeStartLeftWeight + _columnResizeStartRightWeight;
                double rightWeight = rightmostPairWeight * rightWidth / pairPixelWidth;
                SetColumnWidth(pairViewModel, _resizedColumnPairRight, rightWeight);
                SetColumnWidth(pairViewModel, leftColumnIndex, rightmostPairWeight * resizedLeftWidth / pairPixelWidth);
                return;
            }

            double minimumDelta = GetMinimumColumnWidth(leftColumnIndex) - _columnResizeStartLeftWidth;
            double maximumDelta = _columnResizeStartRightWidth - GetMinimumColumnWidth(_resizedColumnPairRight);
            delta = Math.Clamp(delta, minimumDelta, maximumDelta);
            double leftWidth = _columnResizeStartLeftWidth + delta;
            double pairWidth = _columnResizeStartLeftWidth + _columnResizeStartRightWidth;
            double pairWeight = _columnResizeStartLeftWeight + _columnResizeStartRightWeight;
            double leftWeight = pairWeight * leftWidth / pairWidth;
            SetColumnWidth(pairViewModel, leftColumnIndex, leftWeight);
            SetColumnWidth(pairViewModel, _resizedColumnPairRight, pairWeight - leftWeight);
            return;
        }

        if (_resizedWindow is not null)
        {
            Point resizeCurrent = e.GetPosition(WorkspaceCanvas);
            double deltaX = resizeCurrent.X - _resizeStart.X;
            double deltaY = resizeCurrent.Y - _resizeStart.Y;
            double maxHeight = Math.Max(0, WorkspaceCanvas.Bounds.Height - _resizeStartPosition.Y);
            double minHeight = Math.Min(_resizedWindow.MinHeight, maxHeight);
            _resizedWindow.Height = Math.Clamp(_resizeStartSize.Height + deltaY, minHeight, maxHeight);

            if (_resizeMode != ResizeMode.Bottom)
            {
                double fixedEdge = _resizeMode == ResizeMode.BottomLeft
                    ? _resizeStartPosition.X + _resizeStartSize.Width
                    : _resizeStartPosition.X;
                double maxWidth = _resizeMode == ResizeMode.BottomLeft
                    ? fixedEdge
                    : Math.Max(0, WorkspaceCanvas.Bounds.Width - fixedEdge);
                double minWidth = Math.Min(_resizedWindow.MinWidth, maxWidth);
                double requestedWidth = _resizeMode == ResizeMode.BottomLeft
                    ? _resizeStartSize.Width - deltaX
                    : _resizeStartSize.Width + deltaX;
                _resizedWindow.Width = Math.Clamp(requestedWidth, minWidth, maxWidth);
                if (_resizeMode == ResizeMode.BottomLeft)
                    Canvas.SetLeft(_resizedWindow, fixedEdge - _resizedWindow.Width);
            }
            return;
        }

        if (_draggedWindow is null || _dragStart is null) return;

        Point current = e.GetPosition(WorkspaceCanvas);
        double left = Math.Clamp(Canvas.GetLeft(_draggedWindow) + current.X - _dragStart.Value.X,
            0, Math.Max(0, WorkspaceCanvas.Bounds.Width - _draggedWindow.Bounds.Width));
        double top = Math.Clamp(Canvas.GetTop(_draggedWindow) + current.Y - _dragStart.Value.Y,
            0, Math.Max(0, WorkspaceCanvas.Bounds.Height - _draggedWindow.Bounds.Height));
        Canvas.SetLeft(_draggedWindow, left);
        Canvas.SetTop(_draggedWindow, top);
        _dragStart = current;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_resizedColumnPairLeft is not null)
        {
            _resizePointer?.Capture(null);
            _resizedColumnPairLeft = null;
            _resizingRightmostColumn = false;
            _resizePointer = null;
            return;
        }

        if (_resizedWindow is not null)
        {
            _resizePointer?.Capture(null);
            _resizedWindow = null;
            _resizePointer = null;
            return;
        }

        if (_draggedWindow is null) return;
        _dragPointer?.Capture(null);
        _draggedWindow = null;
        _dragPointer = null;
        _dragStart = null;
    }

    // ===== New modules (0.0.22) =====

    private Rect _trasowanieRestoreBounds;
    private void OpenTrasowanie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenTrasowanieWindow();
    private void CloseTrasowanie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseTrasowanieWindow();
    private void MinimizeTrasowanie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeTrasowanieWindow();
    private void RestoreTrasowanie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreTrasowanieWindow();
    private void MaximizeTrasowanie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(TrasowanieWindow, ref _trasowanieRestoreBounds,
            ViewModel?.IsTrasowanieWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsTrasowanieWindowMaximized = value; });
    }
    private void TrasowanieWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(TrasowanieWindow, e);
    private void TrasowanieResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(TrasowanieWindow, sender, e, ViewModel?.IsTrasowanieWindowMaximized == true);

    private Rect _porownanieZbiorowRestoreBounds;
    private void OpenPorownanieZbiorow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenPorownanieZbiorowWindow();
    private void ClosePorownanieZbiorow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.ClosePorownanieZbiorowWindow();
    private void MinimizePorownanieZbiorow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizePorownanieZbiorowWindow();
    private void RestorePorownanieZbiorow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestorePorownanieZbiorowWindow();
    private void MaximizePorownanieZbiorow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(PorownanieZbiorowWindow, ref _porownanieZbiorowRestoreBounds,
            ViewModel?.IsPorownanieZbiorowWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsPorownanieZbiorowWindowMaximized = value; });
    }
    private void PorownanieZbiorowWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(PorownanieZbiorowWindow, e);
    private void PorownanieZbiorowResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(PorownanieZbiorowWindow, sender, e, ViewModel?.IsPorownanieZbiorowWindowMaximized == true);

    private Rect _raportyOperatyRestoreBounds;
    private void OpenRaportyOperaty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenRaportyOperatyWindow();
    private void CloseRaportyOperaty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseRaportyOperatyWindow();
    private void MinimizeRaportyOperaty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeRaportyOperatyWindow();
    private void RestoreRaportyOperaty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreRaportyOperatyWindow();
    private void MaximizeRaportyOperaty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(RaportyOperatyWindow, ref _raportyOperatyRestoreBounds,
            ViewModel?.IsRaportyOperatyWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsRaportyOperatyWindowMaximized = value; });
    }
    private void RaportyOperatyWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(RaportyOperatyWindow, e);
    private void RaportyOperatyResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(RaportyOperatyWindow, sender, e, ViewModel?.IsRaportyOperatyWindowMaximized == true);

    private Rect _formatyWymienneRestoreBounds;
    private void OpenFormatyWymienne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenFormatyWymienneWindow();
    private void CloseFormatyWymienne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseFormatyWymienneWindow();
    private void MinimizeFormatyWymienne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeFormatyWymienneWindow();
    private void RestoreFormatyWymienne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreFormatyWymienneWindow();
    private void MaximizeFormatyWymienne_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(FormatyWymienneWindow, ref _formatyWymienneRestoreBounds,
            ViewModel?.IsFormatyWymienneWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsFormatyWymienneWindowMaximized = value; });
    }
    private void FormatyWymienneWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(FormatyWymienneWindow, e);
    private void FormatyWymienneResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(FormatyWymienneWindow, sender, e, ViewModel?.IsFormatyWymienneWindowMaximized == true);

    private Rect _transformacjeCrsRestoreBounds;
    private void OpenTransformacjeCrs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenTransformacjeCrsWindow();
    private void CloseTransformacjeCrs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseTransformacjeCrsWindow();
    private void MinimizeTransformacjeCrs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeTransformacjeCrsWindow();
    private void RestoreTransformacjeCrs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreTransformacjeCrsWindow();
    private void MaximizeTransformacjeCrs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(TransformacjeCrsWindow, ref _transformacjeCrsRestoreBounds,
            ViewModel?.IsTransformacjeCrsWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsTransformacjeCrsWindowMaximized = value; });
    }
    private void TransformacjeCrsWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(TransformacjeCrsWindow, e);
    private void TransformacjeCrsResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(TransformacjeCrsWindow, sender, e, ViewModel?.IsTransformacjeCrsWindowMaximized == true);

    private Rect _dzialkiRestoreBounds;
    private void OpenDzialki_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenDzialkiWindow();
    private void CloseDzialki_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseDzialkiWindow();
    private void MinimizeDzialki_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeDzialkiWindow();
    private void RestoreDzialki_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreDzialkiWindow();
    private void MaximizeDzialki_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(DzialkiWindow, ref _dzialkiRestoreBounds,
            ViewModel?.IsDzialkiWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsDzialkiWindowMaximized = value; });
    }
    private void DzialkiWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(DzialkiWindow, e);
    private void DzialkiResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(DzialkiWindow, sender, e, ViewModel?.IsDzialkiWindowMaximized == true);

    private Rect _siecNiwelacyjnaRestoreBounds;
    private void OpenSiecNiwelacyjna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenSiecNiwelacyjnaWindow();
    private void CloseSiecNiwelacyjna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseSiecNiwelacyjnaWindow();
    private void MinimizeSiecNiwelacyjna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeSiecNiwelacyjnaWindow();
    private void RestoreSiecNiwelacyjna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreSiecNiwelacyjnaWindow();
    private void MaximizeSiecNiwelacyjna_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(SiecNiwelacyjnaWindow, ref _siecNiwelacyjnaRestoreBounds,
            ViewModel?.IsSiecNiwelacyjnaWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsSiecNiwelacyjnaWindowMaximized = value; });
    }
    private void SiecNiwelacyjnaWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(SiecNiwelacyjnaWindow, e);
    private void SiecNiwelacyjnaResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(SiecNiwelacyjnaWindow, sender, e, ViewModel?.IsSiecNiwelacyjnaWindowMaximized == true);

    private Rect _kalkulatorGeoRestoreBounds;
    private void OpenKalkulatorGeo_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.OpenKalkulatorGeoWindow();
    private void CloseKalkulatorGeo_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.CloseKalkulatorGeoWindow();
    private void MinimizeKalkulatorGeo_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.MinimizeKalkulatorGeoWindow();
    private void RestoreKalkulatorGeo_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ViewModel?.RestoreKalkulatorGeoWindow();
    private void MaximizeKalkulatorGeo_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize(KalkulatorGeoWindow, ref _kalkulatorGeoRestoreBounds,
            ViewModel?.IsKalkulatorGeoWindowMaximized ?? false,
            value => { if (ViewModel is not null) ViewModel.IsKalkulatorGeoWindowMaximized = value; });
    }
    private void KalkulatorGeoWindowTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginDrag(KalkulatorGeoWindow, e);
    private void KalkulatorGeoResize_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginIntersectionResize(KalkulatorGeoWindow, sender, e, ViewModel?.IsKalkulatorGeoWindowMaximized == true);

    private void AddTrasowanieAxisA_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddTrasowanieAxisA();
    private void AddTrasowanieAxisB_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddTrasowanieAxisB();
    private void AddTrasowanieSide_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddTrasowanieSidePoint();
    private void AddTrasowanieProfile_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddTrasowanieProfileRow();
    private void RemoveTrasowanieAxisA_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: AxisVertexRow row }) ViewModel?.RemoveTrasowanieAxisA(row); }
    private void RemoveTrasowanieAxisB_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: AxisVertexRow row }) ViewModel?.RemoveTrasowanieAxisB(row); }
    private void RemoveTrasowanieSide_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: AxisVertexRow row }) ViewModel?.RemoveTrasowanieSidePoint(row); }
    private void RemoveTrasowanieProfile_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: ProfileSampleRow row }) ViewModel?.RemoveTrasowanieProfileRow(row); }
    private void FillTrasowanie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.FillAllTrasowanieFromPoints();
    private void RunTrasowanie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.RunTrasowanie();
    private void SaveTrasowanie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SaveTrasowanieIntersection();

    private void AddPorA_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddPorownanieSetA();
    private void AddPorB_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddPorownanieSetB();
    private void AddPorEpoch_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddPorownanieEpoch();
    private void RemovePorA_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: SetPointRow row }) ViewModel?.RemovePorownanieSetA(row); }
    private void RemovePorB_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: SetPointRow row }) ViewModel?.RemovePorownanieSetB(row); }
    private void RemovePorEpoch_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: SetPointRow row }) ViewModel?.RemovePorownanieEpoch(row); }
    private void LoadPorA_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.LoadPorownanieAFromProject();
    private void LoadPorB_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.LoadPorownanieBFromProject();
    private void RunPorownanie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.RunPorownanieZbiorow();
    private void RunKontrolaOsnowy_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.RunKontrolaOsnowy();
    private void RunUsrednianie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.RunUśrednianieEpok();
    private void SaveUsrednianie_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SaveUśrednioneEpoki();

    private void AddSheetRow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddRaportySheetRow();
    private void RemoveSheetRow_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: SheetRow row }) ViewModel?.RemoveRaportySheetRow(row); }
    private void GenerateRaportyOperaty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.GenerateRaportyOperaty();

    private async void ExportRaportyOperaty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is null || TopLevel.GetTopLevel(this) is not { } top) return;
        string fmt = ViewModel.SelectedRaportyExportFormat ?? "TXT";
        string ext = fmt.ToLowerInvariant();
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Eksport protokołu",
            SuggestedFileName = $"protokol.{ext}",
            DefaultExtension = ext,
            FileTypeChoices = [new FilePickerFileType(fmt) { Patterns = [$"*.{ext}"] }]
        });
        if (file is null) return;
        try { ViewModel.ExportRaportyOperatyToFile(file.Path.LocalPath); }
        catch (Exception ex) { ViewModel.RoStatus = ex.Message; }
    }
    private async void ExportSheetCsv_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is null || TopLevel.GetTopLevel(this) is not { } top) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Eksport CSV", SuggestedFileName = "zestawienie.csv", DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }]
        });
        if (file is null) return;
        try { ViewModel.ExportRaportySheetToFile(file.Path.LocalPath, false); }
        catch (Exception ex) { ViewModel.RoStatus = ex.Message; }
    }
    private async void ExportSheetXlsx_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is null || TopLevel.GetTopLevel(this) is not { } top) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Eksport XLSX", SuggestedFileName = "zestawienie.xlsx", DefaultExtension = "xlsx",
            FileTypeChoices = [new FilePickerFileType("XLSX") { Patterns = ["*.xlsx"] }]
        });
        if (file is null) return;
        try { ViewModel.ExportRaportySheetToFile(file.Path.LocalPath, true); }
        catch (Exception ex) { ViewModel.RoStatus = ex.Message; }
    }

    private async void ExportFormaty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is null || TopLevel.GetTopLevel(this) is not { } top) return;
        string ext = ViewModel.IsFormatyLandXml ? "xml" : ViewModel.IsFormatyConfigurable ? "csv" : "txt";
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Eksport formatu", SuggestedFileName = $"eksport.{ext}", DefaultExtension = ext,
            FileTypeChoices = [new FilePickerFileType("Plik") { Patterns = [$"*.{ext}", "*.*"] }]
        });
        if (file is null) return;
        try { ViewModel.ExportFormatyWymienne(file.Path.LocalPath); }
        catch (Exception ex) { ViewModel.FwStatus = ex.Message; }
    }
    private async void ImportFormaty_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        string? path = await PickOpenFileAsync("Import TXT/CSV", [
            new FilePickerFileType("TXT/CSV") { Patterns = ["*.txt", "*.csv", "*.TXT", "*.CSV"] },
            new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
        ]);
        if (path is null || ViewModel is null) return;
        try { ViewModel.ImportFormatyConfigurable(path); }
        catch (Exception ex) { ViewModel.FwStatus = ex.Message; }
    }

    private void PreviewTransform_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.PreviewTransformacjeCrs();
    private void ApplyTransform_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.ApplyTransformacjeCrs();

    private void AddDzialki_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddDzialkiMarker();
    private void RemoveDzialki_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: AxisVertexRow row }) ViewModel?.RemoveDzialkiMarker(row); }
    private void FillDzialki_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.FillDzialkiFromPoints();
    private void RunDzialki_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.RunDzialki();

    private void AddSiecFixed_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddSiecFixed();
    private void AddSiecObs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.AddSiecObs();
    private void RemoveSiecFixed_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: FixedHeightRow row }) ViewModel?.RemoveSiecFixed(row); }
    private void RemoveSiecObs_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { if (sender is Button { DataContext: LevelingNetworkObsRow row }) ViewModel?.RemoveSiecObs(row); }
    private void RunSiec_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.RunSiecNiwelacyjna();
    private void SaveSiec_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SaveSiecNiwelacyjna();

    private void SaveKalk_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ViewModel?.SaveKalkulatorGeoPoint();
}
