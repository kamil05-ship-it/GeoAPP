using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using GeoAPP.Models;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel
{
    public const int GeoportalMapWidth = 720;
    public const int GeoportalMapHeight = 480;

    public IReadOnlyList<CoordinateSystemOption> GeoportalCoordinateSystems =>
        CoordinateReferenceCatalog.CoordinateSystems;

    public IReadOnlyList<HeightSystemOption> GeoportalHeightSystems =>
        CoordinateReferenceCatalog.HeightSystems;

    public ObservableCollection<OsnowaLayerOption> GeoportalLayers { get; } =
    [
        new(GeoportalOsnowaService.LayerPozioma, "Osnowa pozioma (podstawowa)"),
        new(GeoportalOsnowaService.LayerWysokosciowa, "Osnowa wysokościowa (podstawowa)"),
        new(GeoportalOsnowaService.LayerSzczegolowa, "Osnowa szczegółowa (KISOG)", isSelected: false)
    ];

    public ObservableCollection<OsnowaFeatureInfo> GeoportalFeatureHits { get; } = new();
    public ObservableCollection<SurveyPoint> GeoportalFetchedPoints { get; } = new();

    private CancellationTokenSource? _geoportalCts;

    private bool _isGeoportalWindowOpen;
    public bool IsGeoportalWindowOpen
    {
        get => _isGeoportalWindowOpen;
        private set
        {
            if (!SetProperty(ref _isGeoportalWindowOpen, value)) return;
            NotifyGeoportalWindowState();
        }
    }

    public bool IsGeoportalWindowVisible => IsGeoportalWindowOpen && !IsGeoportalWindowMinimized;
    public bool IsGeoportalTaskbarVisible => IsGeoportalWindowOpen && IsGeoportalWindowMinimized;

    private bool _isGeoportalWindowMinimized;
    public bool IsGeoportalWindowMinimized
    {
        get => _isGeoportalWindowMinimized;
        set
        {
            if (!SetProperty(ref _isGeoportalWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsGeoportalWindowVisible));
            OnPropertyChanged(nameof(IsGeoportalTaskbarVisible));
        }
    }

    private bool _isGeoportalWindowMaximized;
    public bool IsGeoportalWindowMaximized
    {
        get => _isGeoportalWindowMaximized;
        set
        {
            if (!SetProperty(ref _isGeoportalWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsGeoportalResizeGripVisible));
        }
    }

    public bool IsGeoportalResizeGripVisible => !IsGeoportalWindowMaximized;
    public string GeoportalWindowTitle => LocalizationService.Translate("Osnowa z Geoportalu");

    private Bitmap? _geoportalOrtoBitmap;
    public Bitmap? GeoportalOrtoBitmap
    {
        get => _geoportalOrtoBitmap;
        private set
        {
            Bitmap? old = _geoportalOrtoBitmap;
            if (!SetProperty(ref _geoportalOrtoBitmap, value)) return;
            old?.Dispose();
        }
    }

    private Bitmap? _geoportalPoziomaBitmap;
    public Bitmap? GeoportalPoziomaBitmap
    {
        get => _geoportalPoziomaBitmap;
        private set
        {
            Bitmap? old = _geoportalPoziomaBitmap;
            if (!SetProperty(ref _geoportalPoziomaBitmap, value)) return;
            old?.Dispose();
        }
    }

    private Bitmap? _geoportalWysokosciowaBitmap;
    public Bitmap? GeoportalWysokosciowaBitmap
    {
        get => _geoportalWysokosciowaBitmap;
        private set
        {
            Bitmap? old = _geoportalWysokosciowaBitmap;
            if (!SetProperty(ref _geoportalWysokosciowaBitmap, value)) return;
            old?.Dispose();
        }
    }

    private Bitmap? _geoportalSzczegolowaBitmap;
    public Bitmap? GeoportalSzczegolowaBitmap
    {
        get => _geoportalSzczegolowaBitmap;
        private set
        {
            Bitmap? old = _geoportalSzczegolowaBitmap;
            if (!SetProperty(ref _geoportalSzczegolowaBitmap, value)) return;
            old?.Dispose();
        }
    }

    private Bitmap? _geoportalSketchBitmap;
    public Bitmap? GeoportalSketchBitmap
    {
        get => _geoportalSketchBitmap;
        private set
        {
            Bitmap? old = _geoportalSketchBitmap;
            if (!SetProperty(ref _geoportalSketchBitmap, value)) return;
            old?.Dispose();
        }
    }

    private double _geoportalMinX = 470000;
    private double _geoportalMinY = 620000;
    private double _geoportalMaxX = 510000;
    private double _geoportalMaxY = 660000;

    private string _geoportalStatus = "";
    public string GeoportalStatus
    {
        get => _geoportalStatus;
        private set => SetProperty(ref _geoportalStatus, value);
    }

    private bool _isGeoportalBusy;
    public bool IsGeoportalBusy
    {
        get => _isGeoportalBusy;
        private set => SetProperty(ref _isGeoportalBusy, value);
    }

    private OsnowaFeatureInfo? _selectedGeoportalFeature;
    public OsnowaFeatureInfo? SelectedGeoportalFeature
    {
        get => _selectedGeoportalFeature;
        set
        {
            if (!SetProperty(ref _selectedGeoportalFeature, value)) return;
            OnPropertyChanged(nameof(HasSelectedGeoportalFeature));
            OnPropertyChanged(nameof(GeoportalSourceXDisplay));
            OnPropertyChanged(nameof(GeoportalSourceYDisplay));
            OnPropertyChanged(nameof(GeoportalSourceHDisplay));
            OnPropertyChanged(nameof(GeoportalSourceCrsDisplay));
            OnPropertyChanged(nameof(GeoportalHeightSystemDisplay));
            OnPropertyChanged(nameof(GeoportalFeatureSummary));
            OnPropertyChanged(nameof(CanSaveGeoportalFeature));
            SyncGeoportalHeightSystemFromFeature(value);
            _ = LoadSketchAsync(value);
            UpdateGeoportalConvertedCoordinates();
        }
    }

    public bool HasSelectedGeoportalFeature => SelectedGeoportalFeature is not null;
    public bool CanSaveGeoportalFeature =>
        SelectedGeoportalFeature is { X: not null, Y: not null } &&
        !string.IsNullOrWhiteSpace(SelectedGeoportalFeature.Number);

    public string GeoportalSourceXDisplay =>
        SelectedGeoportalFeature?.X is string x ? LocalizationService.FormatCoordinate(x) : "—";
    public string GeoportalSourceYDisplay =>
        SelectedGeoportalFeature?.Y is string y ? LocalizationService.FormatCoordinate(y) : "—";
    public string GeoportalSourceHDisplay
    {
        get
        {
            if (SelectedGeoportalFeature is null) return "—";
            string? h = ResolveGeoportalHeight(SelectedGeoportalFeature);
            return h is null ? "—" : LocalizationService.FormatCoordinate(h);
        }
    }

    public string GeoportalSourceCrsDisplay =>
        SelectedGeoportalFeature?.SourceCrsName ?? "PL-1992 (EPSG:2180)";

    public string GeoportalHeightSystemDisplay
    {
        get
        {
            if (SelectedGeoportalFeature is null) return "—";
            return SelectedGeoportalHeightSystem.DisplayName;
        }
    }

    public string GeoportalFeatureSummary
    {
        get
        {
            if (SelectedGeoportalFeature is null)
                return LocalizationService.Translate("Kliknij punkt na mapie WMS, aby pobrać GetFeatureInfo.");
            OsnowaFeatureInfo feature = SelectedGeoportalFeature;
            return $"{feature.LayerTitle} · NR {feature.Number}" +
                   (string.IsNullOrWhiteSpace(feature.ClassName) ? "" : $" · {feature.ClassName}");
        }
    }

    private CoordinateSystemOption _selectedGeoportalTargetCrs = CoordinateReferenceCatalog.DefaultCrs;
    public CoordinateSystemOption SelectedGeoportalTargetCrs
    {
        get => _selectedGeoportalTargetCrs;
        set
        {
            if (!SetProperty(ref _selectedGeoportalTargetCrs, value ?? CoordinateReferenceCatalog.DefaultCrs)) return;
            UpdateGeoportalConvertedCoordinates();
        }
    }

    private HeightSystemOption _selectedGeoportalHeightSystem = CoordinateReferenceCatalog.DefaultHeightSystem;
    public HeightSystemOption SelectedGeoportalHeightSystem
    {
        get => _selectedGeoportalHeightSystem;
        set
        {
            if (!SetProperty(ref _selectedGeoportalHeightSystem, value ?? CoordinateReferenceCatalog.DefaultHeightSystem))
                return;
            OnPropertyChanged(nameof(GeoportalSourceHDisplay));
            OnPropertyChanged(nameof(GeoportalHeightSystemDisplay));
        }
    }

    private string _geoportalConvertedX = "";
    public string GeoportalConvertedX
    {
        get => _geoportalConvertedX;
        private set => SetProperty(ref _geoportalConvertedX, value);
    }

    private string _geoportalConvertedY = "";
    public string GeoportalConvertedY
    {
        get => _geoportalConvertedY;
        private set => SetProperty(ref _geoportalConvertedY, value);
    }

    private string _geoportalConvertedLabel = "";
    public string GeoportalConvertedLabel
    {
        get => _geoportalConvertedLabel;
        private set => SetProperty(ref _geoportalConvertedLabel, value);
    }

    private string _geoportalSaveNumber = "";
    public string GeoportalSaveNumber
    {
        get => _geoportalSaveNumber;
        set => SetProperty(ref _geoportalSaveNumber, value);
    }

    private bool _geoportalSaveUseConverted;
    public bool GeoportalSaveUseConverted
    {
        get => _geoportalSaveUseConverted;
        set => SetProperty(ref _geoportalSaveUseConverted, value);
    }

    public string GeoportalExtentSummary =>
        LocalizationService.TranslateFormat(
            "Widok PL-1992: X {0}–{1}, Y {2}–{3}",
            FormatExtent(_geoportalMinX),
            FormatExtent(_geoportalMaxX),
            FormatExtent(_geoportalMinY),
            FormatExtent(_geoportalMaxY));

    public void OpenGeoportalOsnowaWindow()
    {
        IsImportFormatsOpen = false;
        InitializeGeoportalExtentFromProject();
        IsGeoportalWindowOpen = true;
        IsGeoportalWindowMinimized = false;
        GeoportalStatus = LocalizationService.Translate("Ładowanie mapy WMS Geoportalu…");
        _ = RefreshGeoportalMapAsync();
    }

    public void CloseGeoportalOsnowaWindow()
    {
        CancelGeoportalWork();
        IsGeoportalWindowOpen = false;
        IsGeoportalWindowMinimized = false;
        IsGeoportalWindowMaximized = false;
        SelectedGeoportalFeature = null;
        GeoportalFeatureHits.Clear();
        GeoportalFetchedPoints.Clear();
        GeoportalOrtoBitmap = null;
        GeoportalPoziomaBitmap = null;
        GeoportalWysokosciowaBitmap = null;
        GeoportalSzczegolowaBitmap = null;
        GeoportalSketchBitmap = null;
    }

    public void MinimizeGeoportalOsnowaWindow() => IsGeoportalWindowMinimized = true;
    public void RestoreGeoportalOsnowaWindow() => IsGeoportalWindowMinimized = false;

    public void RefreshGeoportalLocalization()
    {
        OnPropertyChanged(nameof(GeoportalWindowTitle));
        OnPropertyChanged(nameof(GeoportalFeatureSummary));
        OnPropertyChanged(nameof(GeoportalExtentSummary));
        OnPropertyChanged(nameof(GeoportalSourceXDisplay));
        OnPropertyChanged(nameof(GeoportalSourceYDisplay));
        OnPropertyChanged(nameof(GeoportalSourceHDisplay));
    }

    public async Task RefreshGeoportalMapAsync()
    {
        CancelGeoportalWork();
        CancellationTokenSource cts = new();
        _geoportalCts = cts;
        IsGeoportalBusy = true;
        GeoportalStatus = LocalizationService.Translate("Ładowanie mapy WMS Geoportalu…");
        OnPropertyChanged(nameof(GeoportalExtentSummary));

        try
        {
            byte[] orto = await GeoportalOsnowaService.GetOrtoMapAsync(
                _geoportalMinX, _geoportalMinY, _geoportalMaxX, _geoportalMaxY,
                GeoportalMapWidth, GeoportalMapHeight, cts.Token).ConfigureAwait(true);
            GeoportalOrtoBitmap = CreateBitmap(orto);

            string[] selected = GeoportalLayers.Where(layer => layer.IsSelected).Select(layer => layer.Id).ToArray();
            if (selected.Length == 0)
            {
                GeoportalPoziomaBitmap = null;
                GeoportalWysokosciowaBitmap = null;
                GeoportalSzczegolowaBitmap = null;
                GeoportalStatus = LocalizationService.Translate("Zaznacz co najmniej jedną warstwę osnowy.");
                return;
            }

            GeoportalPoziomaBitmap = selected.Contains(GeoportalOsnowaService.LayerPozioma)
                ? CreateBitmap(await GeoportalOsnowaService.GetOsnowaMapAsync(
                    GeoportalOsnowaService.LayerPozioma,
                    _geoportalMinX, _geoportalMinY, _geoportalMaxX, _geoportalMaxY,
                    GeoportalMapWidth, GeoportalMapHeight, cts.Token).ConfigureAwait(true))
                : null;
            GeoportalWysokosciowaBitmap = selected.Contains(GeoportalOsnowaService.LayerWysokosciowa)
                ? CreateBitmap(await GeoportalOsnowaService.GetOsnowaMapAsync(
                    GeoportalOsnowaService.LayerWysokosciowa,
                    _geoportalMinX, _geoportalMinY, _geoportalMaxX, _geoportalMaxY,
                    GeoportalMapWidth, GeoportalMapHeight, cts.Token).ConfigureAwait(true))
                : null;
            GeoportalSzczegolowaBitmap = selected.Contains(GeoportalOsnowaService.LayerSzczegolowa)
                ? CreateBitmap(await GeoportalOsnowaService.GetOsnowaMapAsync(
                    GeoportalOsnowaService.LayerSzczegolowa,
                    _geoportalMinX, _geoportalMinY, _geoportalMaxX, _geoportalMaxY,
                    GeoportalMapWidth, GeoportalMapHeight, cts.Token).ConfigureAwait(true))
                : null;

            GeoportalStatus = LocalizationService.TranslateFormat(
                "Mapa gotowa. Kliknij punkt osnowy (warstwy: {0}).",
                string.Join(", ", selected));        }
        catch (OperationCanceledException)
        {
            GeoportalStatus = LocalizationService.Translate("Anulowano ładowanie mapy.");
        }
        catch (Exception ex)
        {
            GeoportalStatus = LocalizationService.TranslateFormat("Błąd WMS: {0}", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_geoportalCts, cts))
            {
                IsGeoportalBusy = false;
                _geoportalCts = null;
            }
            cts.Dispose();
        }
    }

    public async Task QueryGeoportalFeatureAtAsync(int pixelI, int pixelJ)
    {
        string[] selected = GeoportalLayers.Where(layer => layer.IsSelected).Select(layer => layer.Id).ToArray();
        if (selected.Length == 0)
        {
            GeoportalStatus = LocalizationService.Translate("Zaznacz co najmniej jedną warstwę osnowy.");
            return;
        }

        pixelI = Math.Clamp(pixelI, 0, GeoportalMapWidth - 1);
        pixelJ = Math.Clamp(pixelJ, 0, GeoportalMapHeight - 1);

        CancelGeoportalWork();
        CancellationTokenSource cts = new();
        _geoportalCts = cts;
        IsGeoportalBusy = true;
        GeoportalStatus = LocalizationService.Translate("Pobieranie GetFeatureInfo…");

        try
        {
            IReadOnlyList<OsnowaFeatureInfo> hits = await GeoportalOsnowaService.GetFeatureInfoAsync(
                selected,
                _geoportalMinX, _geoportalMinY, _geoportalMaxX, _geoportalMaxY,
                GeoportalMapWidth, GeoportalMapHeight,
                pixelI, pixelJ,
                cts.Token).ConfigureAwait(true);

            GeoportalFeatureHits.Clear();
            foreach (OsnowaFeatureInfo hit in hits)
                GeoportalFeatureHits.Add(hit);

            SelectedGeoportalFeature = hits.FirstOrDefault();
            if (SelectedGeoportalFeature is not null)
            {
                GeoportalSaveNumber = SelectedGeoportalFeature.Number;
                GeoportalStatus = LocalizationService.TranslateFormat(
                    "Znaleziono obiektów: {0}.", hits.Count);
            }
            else
            {
                GeoportalStatus = LocalizationService.Translate(
                    "Brak obiektu w miejscu kliknięcia (spróbuj bliżej symbolu punktu).");
            }
        }
        catch (OperationCanceledException)
        {
            GeoportalStatus = LocalizationService.Translate("Anulowano GetFeatureInfo.");
        }
        catch (Exception ex)
        {
            GeoportalStatus = LocalizationService.TranslateFormat("Błąd GetFeatureInfo: {0}", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_geoportalCts, cts))
            {
                IsGeoportalBusy = false;
                _geoportalCts = null;
            }
            cts.Dispose();
        }
    }

    public async Task FetchGeoportalPointsInViewAsync()
    {
        string[] selected = GeoportalLayers
            .Where(layer => layer.IsSelected && layer.Id != GeoportalOsnowaService.LayerSzczegolowa)
            .Select(layer => layer.Id)
            .ToArray();
        if (selected.Length == 0)
        {
            GeoportalStatus = LocalizationService.Translate(
                "Masowy import WFS działa dla osnowy poziomej/wysokościowej. Szczegółowa — kliknij punkt na mapie.");
            return;
        }

        CancelGeoportalWork();
        CancellationTokenSource cts = new();
        _geoportalCts = cts;
        IsGeoportalBusy = true;
        GeoportalStatus = LocalizationService.Translate("Pobieranie punktów WFS z widoku…");

        try
        {
            IReadOnlyList<SurveyPoint> points = await GeoportalOsnowaService.FetchPointsInExtentAsync(
                selected,
                _geoportalMinX, _geoportalMinY, _geoportalMaxX, _geoportalMaxY,
                cancellationToken: cts.Token).ConfigureAwait(true);

            GeoportalFetchedPoints.Clear();
            foreach (SurveyPoint point in points)
                GeoportalFetchedPoints.Add(point);

            GeoportalStatus = points.Count == 0
                ? LocalizationService.Translate("Brak punktów WFS w bieżącym widoku.")
                : LocalizationService.TranslateFormat("Pobrano punktów z widoku: {0}.", points.Count);
        }
        catch (OperationCanceledException)
        {
            GeoportalStatus = LocalizationService.Translate("Anulowano pobieranie WFS.");
        }
        catch (Exception ex)
        {
            GeoportalStatus = LocalizationService.TranslateFormat("Błąd WFS: {0}", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_geoportalCts, cts))
            {
                IsGeoportalBusy = false;
                _geoportalCts = null;
            }
            cts.Dispose();
        }
    }

    public void ImportFetchedGeoportalPoints()
    {
        if (GeoportalFetchedPoints.Count == 0)
        {
            GeoportalStatus = LocalizationService.Translate("Brak pobranych punktów do importu.");
            return;
        }

        SelectedImportSourceCrs = CoordinateReferenceCatalog.FindCrs("EPSG:2180");
        SelectedImportTargetCrs = SelectedGeoportalTargetCrs;
        ConvertImportCoordinates = SelectedGeoportalTargetCrs.Epsg != 2180;
        SelectedImportHeightSystem = SelectedGeoportalHeightSystem;

        ImportSurveyPoints(
            GeoportalFetchedPoints.ToArray(),
            "Geoportal WFS",
            "Geoportal WMS/WFS",
            "Import osnowy z Geoportalu");
        GeoportalStatus = LocalizationService.TranslateFormat(
            "Zaimportowano punktów: {0}.", GeoportalFetchedPoints.Count);
    }

    public void SaveSelectedGeoportalFeatureToProject()
    {
        if (SelectedGeoportalFeature is not { } feature || feature.X is null || feature.Y is null)
        {
            GeoportalStatus = LocalizationService.Translate("Brak współrzędnych punktu do zapisu.");
            return;
        }

        string number = string.IsNullOrWhiteSpace(GeoportalSaveNumber)
            ? feature.Number
            : GeoportalSaveNumber.Trim();
        if (string.IsNullOrWhiteSpace(number))
        {
            GeoportalStatus = LocalizationService.Translate("Podaj numer punktu.");
            return;
        }

        if (Points.Any(point => string.Equals(point.Number, number, StringComparison.OrdinalIgnoreCase)))
        {
            GeoportalStatus = LocalizationService.TranslateFormat(
                "Numer {0} jest już używany w projekcie. Wybierz inny numer.", number);
            return;
        }

        string x;
        string y;
        string codeSuffix = feature.ClassName;
        if (GeoportalSaveUseConverted &&
            SelectedGeoportalTargetCrs.Epsg != 2180 &&
            !string.IsNullOrWhiteSpace(GeoportalConvertedX) &&
            !string.IsNullOrWhiteSpace(GeoportalConvertedY))
        {
            try
            {
                x = LocalizationService.NormalizeCoordinate(GeoportalConvertedX);
                y = LocalizationService.NormalizeCoordinate(GeoportalConvertedY);
                codeSuffix = string.IsNullOrWhiteSpace(codeSuffix)
                    ? SelectedGeoportalTargetCrs.Code
                    : $"{codeSuffix}/{SelectedGeoportalTargetCrs.Code}";
            }
            catch (FormatException ex)
            {
                GeoportalStatus = ex.Message;
                return;
            }
        }
        else
        {
            x = feature.X;
            y = feature.Y;
        }

        string h = ResolveGeoportalHeight(feature) ?? "";
        string code = string.IsNullOrWhiteSpace(codeSuffix) ? "Geoportal" : codeSuffix;
        string crsCode = GeoportalSaveUseConverted &&
                         SelectedGeoportalTargetCrs.Epsg != 2180 &&
                         !string.IsNullOrWhiteSpace(GeoportalConvertedX)
            ? SelectedGeoportalTargetCrs.Code
            : feature.SourceCrsCode;
        var point = new SurveyPoint(
            number, x, y, h, code, crsCode, SelectedGeoportalHeightSystem.Code);
        int initialCount = Points.Count;
        Points.Add(point);
        if (!SavePoints(CreateOperationHistoryEntry(
                "Import osnowy z Geoportalu",
                $"Dodano punkt osnowy {number} z Geoportalu WMS GetFeatureInfo.",
                new
                {
                    feature.Number,
                    feature.LayerTitle,
                    feature.SourceCrsCode,
                    TargetCrs = SelectedGeoportalTargetCrs.Code,
                    HeightSystem = SelectedGeoportalHeightSystem.Code,
                    UsedConverted = GeoportalSaveUseConverted,
                    Point = point,
                    feature.SketchUrl
                })))
        {
            while (Points.Count > initialCount)
                Points.RemoveAt(Points.Count - 1);
            return;
        }

        IsPointListOpen = true;
        IsPointListMinimized = false;
        GeoportalStatus = LocalizationService.TranslateFormat("Zapisano punkt {0} do projektu.", number);
    }

    public string BuildGeoportalClipboardText(bool useConverted)
    {
        if (SelectedGeoportalFeature is not { } feature)
            return "";

        string x = useConverted ? GeoportalConvertedX : GeoportalSourceXDisplay;
        string y = useConverted ? GeoportalConvertedY : GeoportalSourceYDisplay;
        string h = GeoportalSourceHDisplay;
        string crs = useConverted
            ? SelectedGeoportalTargetCrs.DisplayName
            : GeoportalSourceCrsDisplay;
        string heightSystem = GeoportalHeightSystemDisplay;

        return string.Join(
            Environment.NewLine,
            $"NR: {feature.Number}",
            $"Warstwa: {feature.LayerTitle}",
            $"X: {x}",
            $"Y: {y}",
            $"H: {h}",
            $"Układ: {crs}",
            $"Układ wysokości: {heightSystem}",
            string.IsNullOrWhiteSpace(feature.SketchUrl) ? "" : $"Szkic: {feature.SketchUrl}");
    }

    public void ZoomGeoportal(double factor, double? focusI = null, double? focusJ = null)
    {
        double width = _geoportalMaxX - _geoportalMinX;
        double height = _geoportalMaxY - _geoportalMinY;
        if (width <= 1 || height <= 1) return;

        double centerX = focusI is double i
            ? _geoportalMinX + (i / GeoportalMapWidth) * width
            : (_geoportalMinX + _geoportalMaxX) / 2;
        double centerY = focusJ is double j
            ? _geoportalMinY + (j / GeoportalMapHeight) * height
            : (_geoportalMinY + _geoportalMaxY) / 2;

        double newWidth = Math.Clamp(width * factor, 50, 900000);
        double newHeight = Math.Clamp(height * factor, 50, 900000);
        _geoportalMinX = centerX - newWidth / 2;
        _geoportalMaxX = centerX + newWidth / 2;
        _geoportalMinY = centerY - newHeight / 2;
        _geoportalMaxY = centerY + newHeight / 2;
        _ = RefreshGeoportalMapAsync();
    }

    public void PanGeoportal(double fractionX, double fractionY)
    {
        double width = _geoportalMaxX - _geoportalMinX;
        double height = _geoportalMaxY - _geoportalMinY;
        double dx = width * fractionX;
        double dy = height * fractionY;
        _geoportalMinX += dx;
        _geoportalMaxX += dx;
        _geoportalMinY += dy;
        _geoportalMaxY += dy;
        _ = RefreshGeoportalMapAsync();
    }

    public void FitGeoportalToProjectPoints()
    {
        InitializeGeoportalExtentFromProject(force: true);
        _ = RefreshGeoportalMapAsync();
    }

    private void InitializeGeoportalExtentFromProject(bool force = false)
    {
        var xs = new List<double>();
        var ys = new List<double>();
        foreach (SurveyPoint point in Points)
        {
            if (TryParseCoordinate(point.X, out double x) && TryParseCoordinate(point.Y, out double y))
            {
                xs.Add(x);
                ys.Add(y);
            }
        }

        if (xs.Count == 0)
        {
            if (force || _geoportalMaxX <= _geoportalMinX)
            {
                _geoportalMinX = 470000;
                _geoportalMaxX = 510000;
                _geoportalMinY = 620000;
                _geoportalMaxY = 660000;
            }
            return;
        }

        double minX = xs.Min();
        double maxX = xs.Max();
        double minY = ys.Min();
        double maxY = ys.Max();
        double padX = Math.Max(250, (maxX - minX) * 0.2 + 100);
        double padY = Math.Max(250, (maxY - minY) * 0.2 + 100);
        _geoportalMinX = minX - padX;
        _geoportalMaxX = maxX + padX;
        _geoportalMinY = minY - padY;
        _geoportalMaxY = maxY + padY;
    }

    private void UpdateGeoportalConvertedCoordinates()
    {
        if (SelectedGeoportalFeature?.X is not string xText ||
            SelectedGeoportalFeature.Y is not string yText ||
            !TryParseCoordinate(xText, out double x) ||
            !TryParseCoordinate(yText, out double y))
        {
            GeoportalConvertedX = "";
            GeoportalConvertedY = "";
            GeoportalConvertedLabel = LocalizationService.Translate("Brak współrzędnych do przeliczenia.");
            return;
        }

        try
        {
            (double cx, double cy, bool geographic) = CoordinateTransformService.Transform(
                x, y, 2180, SelectedGeoportalTargetCrs.Epsg);
            if (geographic)
            {
                GeoportalConvertedX = LocalizationService.FormatCoordinate(
                    cx.ToString("0.########", CultureInfo.InvariantCulture));
                GeoportalConvertedY = LocalizationService.FormatCoordinate(
                    cy.ToString("0.########", CultureInfo.InvariantCulture));
                GeoportalConvertedLabel = LocalizationService.TranslateFormat(
                    "Przeliczone ({0}): φ (X) / λ (Y)", SelectedGeoportalTargetCrs.DisplayName);
            }
            else
            {
                GeoportalConvertedX = LocalizationService.FormatCoordinate(
                    cx.ToString("0.###", CultureInfo.InvariantCulture));
                GeoportalConvertedY = LocalizationService.FormatCoordinate(
                    cy.ToString("0.###", CultureInfo.InvariantCulture));
                GeoportalConvertedLabel = LocalizationService.TranslateFormat(
                    "Przeliczone ({0}): X / Y", SelectedGeoportalTargetCrs.DisplayName);
            }
        }
        catch (Exception ex)
        {
            GeoportalConvertedX = "";
            GeoportalConvertedY = "";
            GeoportalConvertedLabel = LocalizationService.TranslateFormat(
                "Błąd przeliczenia układu: {0}", ex.Message);
        }
    }

    private void SyncGeoportalHeightSystemFromFeature(OsnowaFeatureInfo? feature)
    {
        if (feature is null) return;
        if (!string.IsNullOrWhiteSpace(feature.HEvrf2007))
            SelectedGeoportalHeightSystem = CoordinateReferenceCatalog.FindHeightSystem("PL-EVRF2007-NH");
        else if (!string.IsNullOrWhiteSpace(feature.HKron86))
            SelectedGeoportalHeightSystem = CoordinateReferenceCatalog.FindHeightSystem("PL-KRON86-NH");
        else
            SelectedGeoportalHeightSystem =
                CoordinateReferenceCatalog.FindHeightSystem(feature.HeightSystemName);
    }

    private string? ResolveGeoportalHeight(OsnowaFeatureInfo feature)
    {
        if (SelectedGeoportalHeightSystem.Code.Equals("PL-KRON86-NH", StringComparison.OrdinalIgnoreCase))
            return feature.HKron86 ?? feature.HEvrf2007;
        if (SelectedGeoportalHeightSystem.Code.Equals("PL-EVRF2007-NH", StringComparison.OrdinalIgnoreCase))
            return feature.HEvrf2007 ?? feature.HKron86;
        return feature.HEvrf2007 ?? feature.HKron86;
    }

    private async Task LoadSketchAsync(OsnowaFeatureInfo? feature)
    {
        GeoportalSketchBitmap = null;
        if (feature?.SketchUrl is null) return;

        try
        {
            byte[]? bytes = await GeoportalOsnowaService.DownloadBytesAsync(feature.SketchUrl)
                .ConfigureAwait(true);
            if (bytes is null || bytes.Length == 0) return;
            GeoportalSketchBitmap = CreateBitmap(bytes);
        }
        catch
        {
            // Sketch is optional — keep URL available even if preview fails.
        }
    }

    private void CancelGeoportalWork()
    {
        try
        {
            _geoportalCts?.Cancel();
        }
        catch
        {
            // ignore
        }
    }

    private void NotifyGeoportalWindowState()
    {
        OnPropertyChanged(nameof(IsGeoportalWindowVisible));
        OnPropertyChanged(nameof(IsGeoportalTaskbarVisible));
    }

    private static Bitmap CreateBitmap(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream);
    }

    private static bool TryParseCoordinate(string value, out double parsed)
    {
        string normalized = value.Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) &&
               double.IsFinite(parsed);
    }

    private static string FormatExtent(double value) =>
        LocalizationService.FormatCoordinate(value.ToString("0.#", CultureInfo.InvariantCulture));
}
