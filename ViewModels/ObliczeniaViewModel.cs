using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Services;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel : ViewModelBase
{
    private readonly string _projectPath;

    public ObservableCollection<SurveyPoint> Points { get; } = new();

    private static readonly string[] ImportFormatKeys =
    [
        "Import z postaci tekstowej",
        "Import z pliku csv",
        "Import z pliku dxf/dwg",
        "Import z starego pliku dxf",
        "Import z pliku DGN",
        "Import z pliku Geo-Info",
        "Import z pliku GI2000",
        "Import z pliku TANGO",
        "Import z pliku cgo",
        "Import z pliku EWMAPA",
        "Import z formatu tekstowego rejestratorów",
        "Import z innego projektu",
        "Import z Geoportalu (osnowa WMS)"
    ];

    private static readonly string[] ExportFormatKeys =
    [
        "Plik tekstowy (.txt)",
        "Plik CSV (.csv)",
        "Plik DXF/DWG",
        "GI2000 (.gi2000)",
        "MIF (MapInfo 3.0)",
        "DGN (MicroStation)",
        "WMF",
        "EWMapa ASCII (.txt)",
        "Leica GSI",
        "SHP (QGIS, ArcGIS)"
    ];

    public IReadOnlyList<string> ImportFormats =>
        ImportFormatKeys.Select(LocalizationService.Translate).ToArray();

    public IReadOnlyList<string> ExportFormats =>
        ExportFormatKeys.Select(LocalizationService.Translate).ToArray();

    public string GetImportFormatKey(string label) =>
        ImportFormatKeys.FirstOrDefault(key => key == label || LocalizationService.Translate(key) == label)
        ?? label;

    public string GetExportFormatKey(string label) =>
        ExportFormatKeys.FirstOrDefault(key => key == label || LocalizationService.Translate(key) == label)
        ?? label;

    public ObservableCollection<PointExportOption> PointExportOptions { get; } = new();

    private bool _isExportFormatsOpen;
    public bool IsExportFormatsOpen
    {
        get => _isExportFormatsOpen;
        private set => SetProperty(ref _isExportFormatsOpen, value);
    }

    private bool _isPointExportSelectionOpen;
    public bool IsPointExportSelectionOpen
    {
        get => _isPointExportSelectionOpen;
        private set => SetProperty(ref _isPointExportSelectionOpen, value);
    }

    private string _selectedPointExportFormat = "";
    public string SelectedPointExportFormat => LocalizationService.Translate(_selectedPointExportFormat);

    public IReadOnlyList<CadExportVersionOption> CadExportVersionOptions => CadExportVersions.All;

    private CadExportVersionOption _selectedCadExportVersion = CadExportVersions.Default;
    public CadExportVersionOption SelectedCadExportVersion
    {
        get => _selectedCadExportVersion;
        set
        {
            if (value is null) return;
            SetProperty(ref _selectedCadExportVersion, value);
        }
    }

    public bool IsCadPointExport =>
        string.Equals(_selectedPointExportFormat, "Plik DXF/DWG", StringComparison.Ordinal);

    private bool _isImportFormatsOpen;
    public bool IsImportFormatsOpen
    {
        get => _isImportFormatsOpen;
        private set => SetProperty(ref _isImportFormatsOpen, value);
    }

    private static string GetSourceSeparatorKey(string selectedValue, IEnumerable<string> keys) =>
        keys.FirstOrDefault(key => key == selectedValue || LocalizationService.Translate(key) == selectedValue)
        ?? selectedValue;

    private static readonly string[] TextImportSeparatorKeys =
    [
        "Spacja", "Przecinek (,)", "Kropka (.)", "Średnik (;)", "Dwukropek (:)",
        "Tabulator", "Ukośnik (/)", "Ukośnik odwrotny (\\)", "Apostrof (')",
        "Kropka arabska (٫)", "Środkowa kropka (·)", "Cudzysłów (`)", "Tylda (~)",
        "Pionowa kreska (|)", "Daszek (^)",
        "Znak plus (+)", "Myślnik (-)", "Podkreślenie (_)"
    ];

    private static readonly string[] TextImportDecimalSeparatorKeys =
        ["Kropka (.)", "Przecinek (,)", "Kropka arabska (٫)"];

    public IReadOnlyList<string> TextImportSeparators =>
        TextImportSeparatorKeys.Select(LocalizationService.Translate).ToArray();

    public IReadOnlyList<string> TextImportDecimalSeparators =>
        TextImportDecimalSeparatorKeys.Select(LocalizationService.Translate).ToArray();

    public ObservableCollection<string> TextImportPreviewRows { get; } = new();
    public ObservableCollection<DxfLayerImportOption> DxfImportLayers { get; } = new();
    public IReadOnlyList<int> TextImportColumnChoices { get; } = Enumerable.Range(1, 32).ToArray();

    private string[] _textImportLines = [];
    private bool _isCsvImport;
    private string _textImportSourceFile = "";
    private string _textImportFormatName = "Import z postaci tekstowej";
    public bool IsEwmapaColumnMappingVisible =>
        !_isCsvImport && _textImportFormatName == "Import z pliku EWMAPA";

    private int _textImportNumberColumn;
    public int TextImportNumberColumn
    {
        get => _textImportNumberColumn;
        set { if (SetProperty(ref _textImportNumberColumn, value)) UpdateTextImportPreview(); }
    }

    private int _textImportXColumn = 1;
    public int TextImportXColumn
    {
        get => _textImportXColumn;
        set { if (SetProperty(ref _textImportXColumn, value)) UpdateTextImportPreview(); }
    }

    private int _textImportYColumn = 2;
    public int TextImportYColumn
    {
        get => _textImportYColumn;
        set { if (SetProperty(ref _textImportYColumn, value)) UpdateTextImportPreview(); }
    }

    private int _textImportHColumn = 3;
    public int TextImportHColumn
    {
        get => _textImportHColumn;
        set { if (SetProperty(ref _textImportHColumn, value)) UpdateTextImportPreview(); }
    }

    private int _textImportCodeColumn = 4;
    public int TextImportCodeColumn
    {
        get => _textImportCodeColumn;
        set { if (SetProperty(ref _textImportCodeColumn, value)) UpdateTextImportPreview(); }
    }
    private string _dxfImportSourceFile = "";
    private IReadOnlyList<DxfPointEntity> _dxfPointEntities = [];
    private string _dxfImportStatus = "";
    public string DxfImportStatus
    {
        get => _dxfImportStatus;
        private set => SetProperty(ref _dxfImportStatus, value);
    }

    private bool _isDxfImportConfigurationOpen;
    public bool IsDxfImportConfigurationOpen
    {
        get => _isDxfImportConfigurationOpen;
        private set => SetProperty(ref _isDxfImportConfigurationOpen, value);
    }

    private bool _isTextImportConfigurationOpen;
    public bool IsTextImportConfigurationOpen
    {
        get => _isTextImportConfigurationOpen;
        private set => SetProperty(ref _isTextImportConfigurationOpen, value);
    }
    public string TextImportTitle => LocalizationService.Translate(_textImportFormatName);

    private bool _isCsvImportConfigurationOpen;
    public bool IsCsvImportConfigurationOpen
    {
        get => _isCsvImportConfigurationOpen;
        private set => SetProperty(ref _isCsvImportConfigurationOpen, value);
    }

    private bool _isImportNotificationOpen;
    public bool IsImportNotificationOpen
    {
        get => _isImportNotificationOpen;
        private set => SetProperty(ref _isImportNotificationOpen, value);
    }

    private bool _renumberImportedPoints;
    public bool RenumberImportedPoints
    {
        get => _renumberImportedPoints;
        set
        {
            if (!SetProperty(ref _renumberImportedPoints, value)) return;
            UpdateTextImportPreview();
        }
    }

    private string _importedPointStartingNumber = "1";
    public string ImportedPointStartingNumber
    {
        get => _importedPointStartingNumber;
        set
        {
            if (!SetProperty(ref _importedPointStartingNumber, value)) return;
            UpdateTextImportPreview();
        }
    }

    private string _importNotificationText = "";
    public string ImportNotificationText
    {
        get => _importNotificationText;
        private set => SetProperty(ref _importNotificationText, value);
    }

    private string _csvImportTitle = "Import z pliku csv";
    public string CsvImportTitle
    {
        get => LocalizationService.Translate(_csvImportTitle);
        private set => SetProperty(ref _csvImportTitle, value);
    }

    private bool _skipTextImportLines;
    public bool SkipTextImportLines
    {
        get => _skipTextImportLines;
        set
        {
            if (!SetProperty(ref _skipTextImportLines, value)) return;
            UpdateTextImportPreview();
        }
    }

    private string _textImportLinesToSkip = "0";
    public string TextImportLinesToSkip
    {
        get => _textImportLinesToSkip;
        set
        {
            if (!SetProperty(ref _textImportLinesToSkip, value)) return;
            UpdateTextImportPreview();
        }
    }

    private string _selectedTextImportSeparator = "Średnik (;)";
    public string SelectedTextImportSeparator
    {
        get => LocalizationService.Translate(_selectedTextImportSeparator);
        set
        {
            string key = GetSourceSeparatorKey(value, TextImportSeparatorKeys);
            if (!SetProperty(ref _selectedTextImportSeparator, key)) return;
            UpdateTextImportPreview();
        }
    }

    private string _selectedTextImportDecimalSeparator = "Kropka (.)";
    public string SelectedTextImportDecimalSeparator
    {
        get => LocalizationService.Translate(_selectedTextImportDecimalSeparator);
        set
        {
            string key = GetSourceSeparatorKey(value, TextImportDecimalSeparatorKeys);
            if (!SetProperty(ref _selectedTextImportDecimalSeparator, key)) return;
            UpdateTextImportPreview();
        }
    }

    private bool _importTextNumber = true;
    public bool ImportTextNumber
    {
        get => _importTextNumber;
        set { if (SetProperty(ref _importTextNumber, value)) UpdateTextImportPreview(); }
    }

    private bool _importTextX = true;
    public bool ImportTextX
    {
        get => _importTextX;
        set { if (SetProperty(ref _importTextX, value)) UpdateTextImportPreview(); }
    }

    private bool _importTextY = true;
    public bool ImportTextY
    {
        get => _importTextY;
        set { if (SetProperty(ref _importTextY, value)) UpdateTextImportPreview(); }
    }

    private bool _importTextH = true;
    public bool ImportTextH
    {
        get => _importTextH;
        set { if (SetProperty(ref _importTextH, value)) UpdateTextImportPreview(); }
    }

    private bool _importTextCode = true;
    public bool ImportTextCode
    {
        get => _importTextCode;
        set { if (SetProperty(ref _importTextCode, value)) UpdateTextImportPreview(); }
    }

    private string _textImportValidationMessage = "";
    public string TextImportValidationMessage
    {
        get => _textImportValidationMessage;
        private set
        {
            value = LocalizationService.Translate(value);
            if (!SetProperty(ref _textImportValidationMessage, value)) return;
            OnPropertyChanged(nameof(CanConfirmTextImport));
        }
    }

    public bool CanConfirmTextImport => string.IsNullOrEmpty(TextImportValidationMessage);

    private GridLength _pointNumberColumnWidth = new(0.65, GridUnitType.Star);
    public GridLength PointNumberColumnWidth
    {
        get => _pointNumberColumnWidth;
        set => SetProperty(ref _pointNumberColumnWidth, value);
    }

    private GridLength _pointXColumnWidth = new(1.2, GridUnitType.Star);
    public GridLength PointXColumnWidth
    {
        get => _pointXColumnWidth;
        set => SetProperty(ref _pointXColumnWidth, value);
    }

    private GridLength _pointYColumnWidth = new(1, GridUnitType.Star);
    public GridLength PointYColumnWidth
    {
        get => _pointYColumnWidth;
        set => SetProperty(ref _pointYColumnWidth, value);
    }

    private GridLength _pointHeightColumnWidth = new(0.75, GridUnitType.Star);
    public GridLength PointHeightColumnWidth
    {
        get => _pointHeightColumnWidth;
        set
        {
            if (!SetProperty(ref _pointHeightColumnWidth, value)) return;
            OnPropertyChanged(nameof(VisiblePointHeightColumnWidth));
        }
    }
    public GridLength VisiblePointHeightColumnWidth =>
        !ShowPointHeight
            ? new GridLength(0)
            : ShowPointCode ? PointHeightColumnWidth : new GridLength(1, GridUnitType.Star);
    public GridLength PointYToOptionalSeparatorWidth =>
        ShowOptionalPointColumns ? new GridLength(5) : new GridLength(0);
    public GridLength PointHeightToCodeSeparatorWidth =>
        ShowPointHeight && ShowPointCode ? new GridLength(5) : new GridLength(0);
    public bool ShowBothOptionalPointColumns => ShowPointHeight && ShowPointCode;
    public bool IsPointHeightResizeGripVisible => ShowPointHeight && !ShowPointCode;

    private GridLength _pointCodeColumnWidth = new(1.4, GridUnitType.Star);
    public GridLength PointCodeColumnWidth
    {
        get => _pointCodeColumnWidth;
        set
        {
            if (!SetProperty(ref _pointCodeColumnWidth, value)) return;
            OnPropertyChanged(nameof(VisiblePointCodeColumnWidth));
        }
    }
    public GridLength VisiblePointCodeColumnWidth =>
        ShowPointCode ? PointCodeColumnWidth : new GridLength(0);

    private bool _showPointHeight = true;
    public bool ShowPointHeight
    {
        get => _showPointHeight;
        set
        {
            if (!SetProperty(ref _showPointHeight, value)) return;
            if (value) PointHeightColumnWidth = new GridLength(0.75, GridUnitType.Star);
            OnPropertyChanged(nameof(VisiblePointHeightColumnWidth));
            OnPropertyChanged(nameof(ShowOptionalPointColumns));
            OnPropertyChanged(nameof(PointYToOptionalSeparatorWidth));
            OnPropertyChanged(nameof(PointHeightToCodeSeparatorWidth));
            OnPropertyChanged(nameof(ShowBothOptionalPointColumns));
            OnPropertyChanged(nameof(IsPointHeightResizeGripVisible));
        }
    }

    private bool _showPointCode = true;
    public bool ShowPointCode
    {
        get => _showPointCode;
        set
        {
            if (!SetProperty(ref _showPointCode, value)) return;
            if (value)
            {
                PointCodeColumnWidth = new GridLength(1.4, GridUnitType.Star);
                if (ShowPointHeight) PointHeightColumnWidth = new GridLength(0.75, GridUnitType.Star);
            }
            OnPropertyChanged(nameof(VisiblePointHeightColumnWidth));
            OnPropertyChanged(nameof(VisiblePointCodeColumnWidth));
            OnPropertyChanged(nameof(ShowOptionalPointColumns));
            OnPropertyChanged(nameof(PointYToOptionalSeparatorWidth));
            OnPropertyChanged(nameof(PointHeightToCodeSeparatorWidth));
            OnPropertyChanged(nameof(ShowBothOptionalPointColumns));
            OnPropertyChanged(nameof(IsPointHeightResizeGripVisible));
        }
    }
    public bool ShowOptionalPointColumns => ShowPointHeight || ShowPointCode;

    private bool _isPointListOpen;
    public bool IsPointListOpen
    {
        get => _isPointListOpen;
        private set
        {
            if (!SetProperty(ref _isPointListOpen, value)) return;
            OnPropertyChanged(nameof(IsPointListWindowVisible));
            OnPropertyChanged(nameof(IsPointListTaskbarVisible));
        }
    }

    public bool IsPointListWindowVisible => IsPointListOpen && !IsPointListMinimized;
    public bool IsPointListTaskbarVisible => IsPointListOpen && IsPointListMinimized;

    private readonly HashSet<SurveyPoint> _selectedPointsForDeletion = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SurveyPoint> _selectedPointsForRenumbering = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SurveyPoint> _selectedPointsForRecoding = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SurveyPoint> _selectedPointsForAveraging = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SurveyPoint> _selectedPointsForComparison = new(ReferenceEqualityComparer.Instance);
    private readonly List<SurveyPoint> _pointSelectionOrder = [];

    private bool _isPointDeleteMode;
    public bool IsPointDeleteMode
    {
        get => _isPointDeleteMode;
        private set
        {
            if (!SetProperty(ref _isPointDeleteMode, value)) return;
            OnPropertyChanged(nameof(IsDeletePointsButtonVisible));
            OnPropertyChanged(nameof(IsPointSelectionMode));
        }
    }

    public int SelectedPointCount => _selectedPointsForDeletion.Count;
    public bool IsDeletePointsButtonVisible => IsPointDeleteMode && SelectedPointCount > 0;
    public bool IsPointSelectionMode => IsPointDeleteMode || IsPointRenumberMode ||
        IsPointRecodingMode || IsPointAveragingMode || IsPointComparingMode ||
        IsPointCrsChangeMode;

    private bool _isPointRenumberMode;
    public bool IsPointRenumberMode
    {
        get => _isPointRenumberMode;
        private set
        {
            if (!SetProperty(ref _isPointRenumberMode, value)) return;
            OnPropertyChanged(nameof(IsRenumberPointsButtonVisible));
            OnPropertyChanged(nameof(IsPointSelectionMode));
        }
    }

    public int SelectedPointRenumberCount => _selectedPointsForRenumbering.Count;
    public bool IsRenumberPointsButtonVisible => IsPointRenumberMode && SelectedPointRenumberCount > 0;

    private bool _isPointRecodingMode;
    public bool IsPointRecodingMode
    {
        get => _isPointRecodingMode;
        private set
        {
            if (!SetProperty(ref _isPointRecodingMode, value)) return;
            OnPropertyChanged(nameof(IsPointSelectionMode));
            OnPropertyChanged(nameof(IsRecodePointsButtonVisible));
        }
    }
    public bool IsRecodePointsButtonVisible => IsPointRecodingMode && _selectedPointsForRecoding.Count > 0;

    private bool _isPointAveragingMode;
    public bool IsPointAveragingMode
    {
        get => _isPointAveragingMode;
        private set
        {
            if (!SetProperty(ref _isPointAveragingMode, value)) return;
            OnPropertyChanged(nameof(IsPointSelectionMode));
            OnPropertyChanged(nameof(IsAveragePointsButtonVisible));
        }
    }
    public bool IsAveragePointsButtonVisible => IsPointAveragingMode && _selectedPointsForAveraging.Count >= 2;

    private bool _isPointComparingMode;
    public bool IsPointComparingMode
    {
        get => _isPointComparingMode;
        private set
        {
            if (!SetProperty(ref _isPointComparingMode, value)) return;
            OnPropertyChanged(nameof(IsPointSelectionMode));
            OnPropertyChanged(nameof(IsComparePointsButtonVisible));
        }
    }
    public bool IsComparePointsButtonVisible => IsPointComparingMode && _selectedPointsForComparison.Count == 2;

    private bool _isPointRecodeDialogOpen;
    public bool IsPointRecodeDialogOpen
    {
        get => _isPointRecodeDialogOpen;
        private set => SetProperty(ref _isPointRecodeDialogOpen, value);
    }

    private string _newPointCode = "";
    public string NewPointCode
    {
        get => _newPointCode;
        set
        {
            if (!SetProperty(ref _newPointCode, value)) return;
            OnPropertyChanged(nameof(CanApplyPointRecoding));
        }
    }
    public bool CanApplyPointRecoding =>
        !string.IsNullOrWhiteSpace(NewPointCode) &&
        NewPointCode.All(char.IsLetterOrDigit) &&
        _selectedPointsForRecoding.Count > 0;

    private bool _isPointAverageDialogOpen;
    public bool IsPointAverageDialogOpen
    {
        get => _isPointAverageDialogOpen;
        private set => SetProperty(ref _isPointAverageDialogOpen, value);
    }

    private string _averagePointNumber = "";
    public string AveragePointNumber
    {
        get => _averagePointNumber;
        set { if (SetProperty(ref _averagePointNumber, value)) OnPropertyChanged(nameof(CanSaveAveragePoint)); }
    }
    private string _averagePointX = "";
    public string AveragePointX { get => _averagePointX; private set => SetProperty(ref _averagePointX, value); }
    private string _averagePointY = "";
    public string AveragePointY { get => _averagePointY; private set => SetProperty(ref _averagePointY, value); }
    private string _averagePointH = "";
    public string AveragePointH { get => _averagePointH; private set => SetProperty(ref _averagePointH, value); }
    private string _averagePointInfo = "";
    public string AveragePointInfo { get => _averagePointInfo; private set => SetProperty(ref _averagePointInfo, value); }
    private string _averagePointCode = "";
    public string AveragePointCode
    {
        get => _averagePointCode;
        set { if (SetProperty(ref _averagePointCode, value)) OnPropertyChanged(nameof(CanSaveAveragePoint)); }
    }
    public bool CanSaveAveragePoint => !string.IsNullOrWhiteSpace(AveragePointNumber) &&
        !string.IsNullOrWhiteSpace(AveragePointCode);

    private bool _isPointComparisonDialogOpen;
    public bool IsPointComparisonDialogOpen
    {
        get => _isPointComparisonDialogOpen;
        private set => SetProperty(ref _isPointComparisonDialogOpen, value);
    }
    public ObservableCollection<CoordinateComparisonRow> PointComparisonRows { get; } = new();
    public int SelectedPointComparisonCount => _selectedPointsForComparison.Count;

    private bool _isPointRenumberDialogOpen;
    public bool IsPointRenumberDialogOpen
    {
        get => _isPointRenumberDialogOpen;
        private set => SetProperty(ref _isPointRenumberDialogOpen, value);
    }

    private string _renumberStartingNumber = "1";
    public string RenumberStartingNumber
    {
        get => _renumberStartingNumber;
        set
        {
            if (!SetProperty(ref _renumberStartingNumber, value)) return;
            OnPropertyChanged(nameof(CanApplyPointRenumbering));
            OnPropertyChanged(nameof(PointRenumberValidationMessage));
        }
    }

    public bool CanApplyPointRenumbering =>
        long.TryParse(RenumberStartingNumber, NumberStyles.None, CultureInfo.InvariantCulture, out long start) &&
        _selectedPointsForRenumbering.Count > 0 &&
        start <= long.MaxValue - (_selectedPointsForRenumbering.Count - 1);

    public string PointRenumberValidationMessage => CanApplyPointRenumbering
        ? ""
        : LocalizationService.Translate("Wpisz poprawny, nieujemny numer początkowy mieszczący się w zakresie numeracji.");

    private bool _isPointListMinimized;
    public bool IsPointListMinimized
    {
        get => _isPointListMinimized;
        private set
        {
            if (!SetProperty(ref _isPointListMinimized, value)) return;
            OnPropertyChanged(nameof(IsPointListWindowVisible));
            OnPropertyChanged(nameof(IsPointListTaskbarVisible));
        }
    }

    private bool _isPointListMaximized;
    public bool IsPointListMaximized
    {
        get => _isPointListMaximized;
        set
        {
            if (!SetProperty(ref _isPointListMaximized, value)) return;
            OnPropertyChanged(nameof(IsPointListResizeGripVisible));
        }
    }
    public bool IsPointListResizeGripVisible => !IsPointListMaximized;

    private bool _isAddPointOpen;
    public bool IsAddPointOpen
    {
        get => _isAddPointOpen;
        private set
        {
            if (!SetProperty(ref _isAddPointOpen, value)) return;
            OnPropertyChanged(nameof(IsAddPointWindowVisible));
            OnPropertyChanged(nameof(IsAddPointTaskbarVisible));
        }
    }

    public bool IsAddPointWindowVisible => IsAddPointOpen && !IsAddPointMinimized;
    public bool IsAddPointTaskbarVisible => IsAddPointOpen && IsAddPointMinimized;

    private bool _isAddPointMinimized;
    public bool IsAddPointMinimized
    {
        get => _isAddPointMinimized;
        private set
        {
            if (!SetProperty(ref _isAddPointMinimized, value)) return;
            OnPropertyChanged(nameof(IsAddPointWindowVisible));
            OnPropertyChanged(nameof(IsAddPointTaskbarVisible));
        }
    }

    private bool _isAddPointMaximized;
    public bool IsAddPointMaximized
    {
        get => _isAddPointMaximized;
        set
        {
            if (!SetProperty(ref _isAddPointMaximized, value)) return;
            OnPropertyChanged(nameof(IsAddPointResizeGripVisible));
        }
    }
    public bool IsAddPointResizeGripVisible => !IsAddPointMaximized;

    private string _pointNumber = "";
    public string PointNumber
    {
        get => _pointNumber;
        set => SetProperty(ref _pointNumber, value);
    }

    private string _pointX = "";
    public string PointX
    {
        get => _pointX;
        set => SetProperty(ref _pointX, value);
    }

    private string _pointY = "";
    public string PointY
    {
        get => _pointY;
        set => SetProperty(ref _pointY, value);
    }

    private string _pointH = "";
    public string PointH
    {
        get => _pointH;
        set => SetProperty(ref _pointH, value);
    }

    private string _pointCode = "";
    public string PointCode
    {
        get => _pointCode;
        set => SetProperty(ref _pointCode, value);
    }

    private string _pointStatus = "";
    public string PointStatus
    {
        get => _pointStatus;
        private set => SetProperty(ref _pointStatus, LocalizationService.Translate(value));
    }

    public ObliczeniaViewModel(string projectPath = "")
    {
        _projectPath = projectPath;
        if (string.IsNullOrWhiteSpace(projectPath)) return;

        try
        {
            foreach (var point in ProjectArchiveStore.ReadArchive(projectPath).Points)
            {
                Points.Add(point);
            }
        }
        catch (IOException ex)
        {
            PointStatus = $"Nie udało się wczytać punktów: {ex.Message}";
        }
        catch (UnauthorizedAccessException ex)
        {
            PointStatus = $"Brak uprawnień do odczytu punktów: {ex.Message}";
        }
        catch (JsonException ex)
        {
            PointStatus = $"Sekcja punktów w projekcie jest uszkodzona: {ex.Message}";
        }
        catch (InvalidDataException ex)
        {
            PointStatus = $"Archiwum projektu jest uszkodzone: {ex.Message}";
        }
        catch (Exception ex)
        {
            PointStatus = $"Nie udało się odczytać archiwum projektu: {ex.Message}";
        }
    }

    public void OpenImportFormats()
    {
        RenumberImportedPoints = false;
        ImportedPointStartingNumber = "1";
        ResetImportCoordinateOptions();
        IsImportFormatsOpen = true;
    }

    public void CloseImportFormats() => IsImportFormatsOpen = false;

    public void OpenExportFormats() => IsExportFormatsOpen = true;

    public void CloseExportFormats() => IsExportFormatsOpen = false;

    public void BeginPointExport(string formatLabel)
    {
        if (Points.Count == 0)
        {
            ReportPointError("W projekcie nie ma punktów do eksportu.");
            return;
        }

        _selectedPointExportFormat = GetExportFormatKey(formatLabel);
        OnPropertyChanged(nameof(SelectedPointExportFormat));
        OnPropertyChanged(nameof(IsCadPointExport));
        PointExportOptions.Clear();
        foreach (SurveyPoint point in Points)
            PointExportOptions.Add(new PointExportOption(point));

        IsExportFormatsOpen = false;
        IsPointExportSelectionOpen = true;
    }

    public void ClosePointExportSelection() => IsPointExportSelectionOpen = false;

    public IReadOnlyList<SurveyPoint> GetSelectedExportPoints() =>
        PointExportOptions.Where(option => option.IsSelected)
            .Select(option => option.Point)
            .ToArray();

    public void ExportSelectedPoints(string filePath)
    {
        IReadOnlyList<SurveyPoint> selectedPoints = GetSelectedExportPoints();
        if (selectedPoints.Count == 0)
        {
            ReportPointError("Zaznacz co najmniej jeden punkt do eksportu.");
            return;
        }

        ACadSharp.ACadVersion? cadVersion = IsCadPointExport
            ? SelectedCadExportVersion.Version
            : null;
        PointExportService.Export(filePath, _selectedPointExportFormat, selectedPoints, cadVersion);
        PointStatus = LocalizationService.TranslateFormat("Wyeksportowano punktów: {0}.", selectedPoints.Count);
        IsPointExportSelectionOpen = false;
    }

    public void ConfigureTextImport(
        string contents,
        string sourceFileName = "",
        string formatName = "Import z postaci tekstowej")
    {
        _isCsvImport = false;
        _textImportSourceFile = sourceFileName;
        _textImportFormatName = formatName;
        OnPropertyChanged(nameof(TextImportTitle));
        _textImportLines = contents.Split(['\r', '\n'], StringSplitOptions.None);
        TextImportNumberColumn = 0;
        TextImportXColumn = 1;
        TextImportYColumn = 2;
        TextImportHColumn = 3;
        TextImportCodeColumn = 4;
        OnPropertyChanged(nameof(IsEwmapaColumnMappingVisible));
        SkipTextImportLines = false;
        TextImportLinesToSkip = "0";
        ImportTextNumber = true;
        ImportTextX = true;
        ImportTextY = true;
        ImportTextH = true;
        ImportTextCode = true;
        SelectedTextImportSeparator = DetectTextImportSeparator(_textImportLines);
        SelectedTextImportDecimalSeparator = DetectTextImportDecimalSeparator(_textImportLines, GetTextImportSeparator());
        IsTextImportConfigurationOpen = true;
        UpdateTextImportPreview();
    }

    public void ConfigureCsvImport(string contents, bool isOds = false, string sourceFileName = "")
    {
        _isCsvImport = true;
        _textImportSourceFile = sourceFileName;
        _csvImportTitle = isOds ? "Import z pliku ODS" : "Import z pliku csv";
        OnPropertyChanged(nameof(CsvImportTitle));
        _textImportLines = contents.Split(['\r', '\n'], StringSplitOptions.None);
        TextImportNumberColumn = 0;
        TextImportXColumn = 1;
        TextImportYColumn = 2;
        TextImportHColumn = 3;
        TextImportCodeColumn = 4;
        OnPropertyChanged(nameof(IsEwmapaColumnMappingVisible));
        SkipTextImportLines = true;
        TextImportLinesToSkip = "0";
        ImportTextNumber = true;
        ImportTextX = true;
        ImportTextY = true;
        ImportTextH = true;
        ImportTextCode = true;
        SelectedTextImportSeparator = isOds ? "Tabulator" : DetectTextImportSeparator(_textImportLines);
        SelectedTextImportDecimalSeparator = DetectTextImportDecimalSeparator(_textImportLines, GetTextImportSeparator());
        IsCsvImportConfigurationOpen = true;
        UpdateTextImportPreview();
    }

    public void ConfigureDxfPointImport(Stream stream, string sourceFileName, bool isDwg)
    {
        IReadOnlyList<DxfPointEntity> entities = CadPointReader.ReadPointEntities(stream, isDwg);
        DxfImportLayers.Clear();
        foreach (IGrouping<string, DxfPointEntity> layer in entities
                     .GroupBy(entity => entity.LayerName, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            DxfImportLayers.Add(new DxfLayerImportOption(layer.Key, layer.Count()));
        }

        _dxfPointEntities = entities;
        _dxfImportSourceFile = sourceFileName;
        DxfImportStatus = "";
        IsDxfImportConfigurationOpen = true;
    }

    public void ImportGi2000Points(string contents, string sourceFileName)
    {
        IReadOnlyList<SurveyPoint> sourcePoints = Gi2000PointReader.ReadPoints(contents);
        ImportSurveyPoints(sourcePoints, sourceFileName, "GI2000", "Import z pliku GI2000");
    }

    public void ImportSurveyPoints(
        IReadOnlyList<SurveyPoint> sourcePoints,
        string sourceFileName,
        string format,
        string operationType)
    {
        if (sourcePoints.Count == 0)
        {
            ReportPointError("Nie znaleziono punktów do importu.");
            return;
        }

        if (!TryApplyImportCoordinateOptions(sourcePoints, out SurveyPoint[] transformedPoints, out string crsError))
        {
            ReportPointError(crsError);
            return;
        }

        if (!TryPrepareImportedPointNumbers(transformedPoints, out SurveyPoint[] importedPoints, out string numberingError))
        {
            ReportPointError(numberingError);
            return;
        }

        int initialPointCount = Points.Count;
        foreach (SurveyPoint point in importedPoints)
            Points.Add(point);

        string numberRange = GetPointNumberRange(importedPoints);
        if (!SavePoints(CreateOperationHistoryEntry(
                operationType,
                $"Zaimportowano {importedPoints.Length} punktów z pliku {Path.GetFileName(sourceFileName)} (NR: {numberRange}).",
                new
                {
                    SourceFile = Path.GetFileName(sourceFileName),
                    Format = format,
                    ImportedCount = importedPoints.Length,
                    PointNumberRange = numberRange,
                    ImportedPoints = importedPoints,
                    RenumberedOnImport = RenumberImportedPoints,
                    StartingNumber = RenumberImportedPoints ? ImportedPointStartingNumber : null,
                    SourceCrs = SelectedImportSourceCrs.Code,
                    TargetCrs = CanConvertImportCoordinates
                        ? SelectedImportTargetCrs.Code
                        : SelectedImportSourceCrs.Code,
                    HeightSystem = SelectedImportHeightSystem.Code,
                    ConvertedCoordinates = CanConvertImportCoordinates
                })))
        {
            while (Points.Count > initialPointCount)
                Points.RemoveAt(Points.Count - 1);
            return;
        }

        IsPointListOpen = true;
        IsPointListMinimized = false;
        ImportNotificationText = LocalizationService.TranslateFormat("Zaimportowano punktów: {0}.", importedPoints.Length);
        IsImportNotificationOpen = true;
    }

    public void CloseDxfImportConfiguration() => IsDxfImportConfigurationOpen = false;

    public void ImportSelectedDxfPointLayers()
    {
        HashSet<string> selectedLayers = DxfImportLayers
            .Where(layer => layer.IsSelected)
            .Select(layer => layer.LayerName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (selectedLayers.Count == 0)
        {
            DxfImportStatus = LocalizationService.Translate("Wybierz co najmniej jedną warstwę punktową do importu.");
            return;
        }

        DxfPointEntity[] selectedEntities = _dxfPointEntities
            .Where(entity => selectedLayers.Contains(entity.LayerName))
            .ToArray();
        if (selectedEntities.Length == 0)
        {
            DxfImportStatus = LocalizationService.Translate("Wybrane warstwy nie zawierają punktów do importu.");
            return;
        }

        var importedPoints = new List<SurveyPoint>(selectedEntities.Length);
        var usedPointNumbers = Points.Select(point => point.Number).ToHashSet(StringComparer.Ordinal);
        string nextNumberText = GetNextAvailablePointNumber();
        if (!long.TryParse(nextNumberText, NumberStyles.None, CultureInfo.InvariantCulture, out long nextNumber))
        {
            DxfImportStatus = LocalizationService.Translate(PointStatus);
            return;
        }

        foreach (DxfPointEntity entity in selectedEntities)
        {
            while (usedPointNumbers.Contains(nextNumber.ToString(CultureInfo.InvariantCulture)))
            {
                if (nextNumber == long.MaxValue)
                {
                    DxfImportStatus = LocalizationService.Translate("Nie można wyznaczyć kolejnego wolnego numeru punktu.");
                    return;
                }
                nextNumber++;
            }

            string number = nextNumber.ToString(CultureInfo.InvariantCulture);
            var point = new SurveyPoint(number, entity.X, entity.Y, entity.H, entity.LayerName);
            importedPoints.Add(point);
            usedPointNumbers.Add(number);
            if (nextNumber == long.MaxValue && importedPoints.Count < selectedEntities.Length)
            {
                DxfImportStatus = LocalizationService.Translate("Nie można wyznaczyć kolejnego wolnego numeru punktu.");
                return;
            }
            if (nextNumber < long.MaxValue)
                nextNumber++;
        }

        if (!TryApplyImportCoordinateOptions(importedPoints, out SurveyPoint[] transformedPoints, out string crsError))
        {
            DxfImportStatus = LocalizationService.Translate(crsError);
            return;
        }

        if (!TryPrepareImportedPointNumbers(transformedPoints, out SurveyPoint[] preparedPoints, out string numberingError))
        {
            DxfImportStatus = LocalizationService.Translate(numberingError);
            return;
        }

        importedPoints.Clear();
        importedPoints.AddRange(preparedPoints);
        foreach (SurveyPoint point in importedPoints)
            Points.Add(point);
        int initialPointCount = Points.Count - importedPoints.Count;

        string sourceFileName = Path.GetFileName(_dxfImportSourceFile);
        string importedLayerNames = string.Join(", ", selectedLayers.OrderBy(layer => layer, StringComparer.OrdinalIgnoreCase));
        if (!SavePoints(CreateOperationHistoryEntry(
                "Import z pliku dxf/dwg",
                $"Zaimportowano {importedPoints.Count} punktów z pliku {sourceFileName}, warstwy: {importedLayerNames} (NR: {GetPointNumberRange(importedPoints)}).",
                new
                {
                    SourceFile = sourceFileName,
                    SelectedLayers = selectedLayers.OrderBy(layer => layer, StringComparer.OrdinalIgnoreCase).ToArray(),
                    ImportedCount = importedPoints.Count,
                    PointNumberRange = GetPointNumberRange(importedPoints),
                    ImportedPoints = importedPoints,
                    RenumberedOnImport = RenumberImportedPoints,
                    StartingNumber = RenumberImportedPoints ? ImportedPointStartingNumber : null,
                    SourceCrs = SelectedImportSourceCrs.Code,
                    TargetCrs = CanConvertImportCoordinates
                        ? SelectedImportTargetCrs.Code
                        : SelectedImportSourceCrs.Code,
                    HeightSystem = SelectedImportHeightSystem.Code,
                    ConvertedCoordinates = CanConvertImportCoordinates,
                    EntityTypes = selectedEntities.Select(entity => entity.EntityType)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray()
                })))
        {
            while (Points.Count > initialPointCount)
                Points.RemoveAt(Points.Count - 1);
            DxfImportStatus = LocalizationService.Translate(PointStatus);
            return;
        }

        IsPointListOpen = true;
        IsPointListMinimized = false;
        ImportNotificationText = LocalizationService.TranslateFormat("Zaimportowano punktów: {0}.", importedPoints.Count);
        IsImportNotificationOpen = true;
        DxfImportStatus = "";
        CloseDxfImportConfiguration();
    }

    public void CloseTextImportConfiguration() => IsTextImportConfigurationOpen = false;
    public void CloseCsvImportConfiguration() => IsCsvImportConfigurationOpen = false;
    public void CloseImportNotification() => IsImportNotificationOpen = false;

    public void ImportConfiguredText()
    {
        UpdateTextImportPreview();
        if (!CanConfirmTextImport) return;

        int.TryParse(TextImportLinesToSkip, NumberStyles.None, CultureInfo.InvariantCulture, out int skipCount);
        var importedPoints = new List<SurveyPoint>();
        for (int index = skipCount; index < _textImportLines.Length; index++)
        {
            string line = _textImportLines[index];
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (IsTextImportHeader(line)) continue;

            if (!TryParseTextImportLine(line, index + 1, out SurveyPoint? point, out string error))
            {
                TextImportValidationMessage = error;
                return;
            }

            importedPoints.Add(point);
        }

        if (importedPoints.Count == 0)
        {
            TextImportValidationMessage = "Nie znaleziono wierszy z danymi do importu.";
            return;
        }

        if (!TryApplyImportCoordinateOptions(importedPoints, out SurveyPoint[] transformedPoints, out string crsError))
        {
            TextImportValidationMessage = crsError;
            return;
        }

        if (!TryPrepareImportedPointNumbers(transformedPoints, out SurveyPoint[] preparedPoints, out string numberingError))
        {
            TextImportValidationMessage = numberingError;
            return;
        }

        importedPoints = preparedPoints.ToList();
        foreach (SurveyPoint point in importedPoints) Points.Add(point);
        IsPointListOpen = true;
        IsPointListMinimized = false;
        int.TryParse(TextImportLinesToSkip, NumberStyles.None, CultureInfo.InvariantCulture, out int skippedLineCount);
        var importOperation = CreateOperationHistoryEntry(
            "Import punktów",
            $"Zaimportowano {importedPoints.Count} punktów z pliku {GetImportSourceLabel()} (NR: {GetPointNumberRange(importedPoints)}).",
            new
            {
                SourceFile = GetImportSourceLabel(),
                Format = _isCsvImport ? _csvImportTitle : _textImportFormatName,
                ImportedCount = importedPoints.Count,
                PointNumberRange = GetPointNumberRange(importedPoints),
                PointNumbers = importedPoints.Select(point => point.Number).ToArray(),
                SkippedLines = skippedLineCount,
                SkipHeaderLines = SkipTextImportLines,
                ColumnSeparator = SelectedTextImportSeparator,
                DecimalSeparator = SelectedTextImportDecimalSeparator,
                ImportedColumns = new
                {
                    Number = ImportTextNumber,
                    X = ImportTextX,
                    Y = ImportTextY,
                    H = ImportTextH,
                    Code = ImportTextCode,
                    NumberColumn = TextImportNumberColumn + 1,
                    XColumn = TextImportXColumn + 1,
                    YColumn = TextImportYColumn + 1,
                    HColumn = TextImportHColumn + 1,
                    CodeColumn = TextImportCodeColumn + 1
                },
                ImportedPoints = importedPoints,
                RenumberedOnImport = RenumberImportedPoints,
                StartingNumber = RenumberImportedPoints ? ImportedPointStartingNumber : null,
                SourceCrs = SelectedImportSourceCrs.Code,
                TargetCrs = CanConvertImportCoordinates
                    ? SelectedImportTargetCrs.Code
                    : SelectedImportSourceCrs.Code,
                HeightSystem = SelectedImportHeightSystem.Code,
                ConvertedCoordinates = CanConvertImportCoordinates,
                RawFileContents = string.Join(Environment.NewLine, _textImportLines)
            });
        if (!SavePoints(importOperation))
        {
            for (int index = 0; index < importedPoints.Count; index++)
                Points.RemoveAt(Points.Count - 1);
            TextImportValidationMessage = PointStatus;
            return;
        }

        if (_isCsvImport)
        {
            ImportNotificationText = LocalizationService.TranslateFormat("Zaimportowano punktów: {0}.", importedPoints.Count);
            IsImportNotificationOpen = true;
            CloseCsvImportConfiguration();
        }
        else
        {
            PointStatus = LocalizationService.TranslateFormat("Zaimportowano punktów: {0}.", importedPoints.Count);
            CloseTextImportConfiguration();
        }
    }

    private void UpdateTextImportPreview()
    {
        TextImportPreviewRows.Clear();
        TextImportValidationMessage = "";

        int skipCount = 0;
        if ((SkipTextImportLines || _isCsvImport) &&
            (!int.TryParse(TextImportLinesToSkip, NumberStyles.None, CultureInfo.InvariantCulture, out skipCount) ||
             skipCount < 0))
        {
            TextImportValidationMessage = "Liczba pomijanych linii musi być liczbą całkowitą równą 0 lub większą.";
            return;
        }

        if (GetTextImportSeparator() == GetTextImportDecimalSeparator())
        {
            TextImportValidationMessage = "Separator kolumn i separator dziesiętny nie mogą być takie same.";
            return;
        }

        int previewCount = 0;
        string firstError = "";
        for (int index = skipCount; index < _textImportLines.Length; index++)
        {
            string line = _textImportLines[index];
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (IsTextImportHeader(line)) continue;

            bool isValid = TryParseTextImportLine(line, index + 1, out SurveyPoint? point, out string error);
            if (!isValid && firstError.Length == 0) firstError = error;
            if (previewCount < 5)
            {
                TextImportPreviewRows.Add(FormatTextImportPreview(point));
                previewCount++;
            }
        }

        TextImportValidationMessage = firstError.Length > 0
            ? firstError
            : previewCount == 0 ? "Nie znaleziono wierszy z danymi do importu." : "";
    }

    private bool TryParseTextImportLine(string line, int lineNumber, out SurveyPoint point, out string error)
    {
        string[] columns = SplitTextImportColumns(line, GetTextImportSeparator())
            .Select(value => value.Trim().Trim('"'))
            .ToArray();

        if (columns.Length > 128)
        {
            point = new SurveyPoint("", "", "", "", "");
            error = LocalizationService.TranslateFormat(
                "Błąd w linii {0}: znaleziono zbyt wiele kolumn ({1}).",
                lineNumber, columns.Length);
            return false;
        }

        string number = ImportTextNumber ? GetColumn(columns, TextImportNumberColumn) : "";
        string x = ImportTextX ? GetColumn(columns, TextImportXColumn) : "";
        string y = ImportTextY ? GetColumn(columns, TextImportYColumn) : "";
        string height = "";
        string code = ImportTextCode ? GetColumn(columns, TextImportCodeColumn) : "";
        string rawHeight = ImportTextH ? GetColumn(columns, TextImportHColumn) : "";
        if (!string.IsNullOrWhiteSpace(rawHeight))
        {
            if (ContainsLetters(rawHeight))
            {
                if (ImportTextCode && TextImportCodeColumn != TextImportHColumn)
                    code = string.Join(' ', new[] { rawHeight, code }
                        .Where(value => !string.IsNullOrWhiteSpace(value)));
            }
            else if (!NormalizeTextImportNumber(rawHeight, "H", lineNumber, out height, out error))
            {
                point = new SurveyPoint(number, x, y, rawHeight, code);
                return false;
            }
        }

        if (ImportTextX && string.IsNullOrWhiteSpace(x))
        {
            point = new SurveyPoint(number, x, y, height, code);
            error = LocalizationService.TranslateFormat("Brak współrzędnej X w linii {0}. Sprawdź separator kolumn.", lineNumber);
            return false;
        }
        if (ImportTextY && string.IsNullOrWhiteSpace(y))
        {
            point = new SurveyPoint(number, x, y, height, code);
            error = LocalizationService.TranslateFormat("Brak współrzędnej Y w linii {0}. Sprawdź separator kolumn.", lineNumber);
            return false;
        }

        if (ImportTextX && !NormalizeTextImportNumber(x, "X", lineNumber, out x, out error))
        {
            point = new SurveyPoint(number, x, y, height, code);
            return false;
        }
        if (ImportTextY && !NormalizeTextImportNumber(y, "Y", lineNumber, out y, out error))
        {
            point = new SurveyPoint(number, x, y, height, code);
            return false;
        }
        point = new SurveyPoint(number, x, y, height, code);
        error = "";
        return true;
    }

    private bool NormalizeTextImportNumber(string value, string field, int lineNumber, out string normalized, out string error)
    {
        normalized = value;
        error = "";
        if (string.IsNullOrWhiteSpace(value)) return true;

        char decimalSeparator = _selectedTextImportDecimalSeparator switch
        {
            "Przecinek (,)" => ',',
            "Kropka arabska (٫)" => '٫',
            _ => '.'
        };
        char[] otherSeparators = decimalSeparator switch
        {
            ',' => ['.', '٫'],
            '٫' => ['.', ','],
            _ => [',', '٫']
        };
        if (otherSeparators.Any(value.Contains))
        {
            error = LocalizationService.TranslateFormat(
                "Błąd zapisu w linii {0}, kolumna {1}: „{2}”. Sprawdź separator dziesiętny ({3}) i separator kolumn.",
                lineNumber, field, value, decimalSeparator);
            return false;
        }

        normalized = decimalSeparator switch
        {
            ',' => value.Replace(',', '.'),
            '٫' => value.Replace('٫', '.'),
            _ => value
        };
        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ||
            !double.IsFinite(parsed))
        {
            error = LocalizationService.TranslateFormat(
                "Błąd zapisu w linii {0}, kolumna {1}: „{2}”. Sprawdź separator dziesiętny ({3}) i separator kolumn.",
                lineNumber, field, value, decimalSeparator);
            return false;
        }

        return true;
    }

    private string FormatTextImportPreview(SurveyPoint point)
    {
        var fields = new List<string>(5);
        if (ImportTextNumber) fields.Add($"{LocalizationService.Translate("NR")}: {point.Number}");
        if (ImportTextX) fields.Add($"{LocalizationService.Translate("X")}: {LocalizationService.FormatCoordinate(point.X)}");
        if (ImportTextY) fields.Add($"{LocalizationService.Translate("Y")}: {LocalizationService.FormatCoordinate(point.Y)}");
        if (ImportTextH) fields.Add($"{LocalizationService.Translate("H")}: {LocalizationService.FormatCoordinate(point.H)}");
        if (ImportTextCode) fields.Add($"{LocalizationService.Translate("Kod")}: {point.Code}");
        return string.Join("   |   ", fields);
    }

    private static string GetColumn(string[] columns, int index) =>
        index < columns.Length ? columns[index] : "";

    private static bool ContainsLetters(string value) => value.Any(char.IsLetter);

    private char GetTextImportSeparator() => _selectedTextImportSeparator switch
    {
        "Spacja" => ' ',
        "Przecinek (,)" => ',',
        "Kropka (.)" => '.',
        "Średnik (;)" => ';',
        "Dwukropek (:)" => ':',
        "Kropka arabska (٫)" => '٫',
        "Środkowa kropka (·)" => '·',
        "Tabulator" => '\t',
        "Ukośnik (/)" => '/',
        "Ukośnik odwrotny (\\)" => '\\',
        "Apostrof (')" => '\'',
        "Cudzysłów (`)" => '`',
        "Tylda (~)" => '~',
        "Pionowa kreska (|)" => '|',
        "Daszek (^)" => '^',
        "Znak plus (+)" => '+',
        "Myślnik (-)" => '-',
        "Podkreślenie (_)" => '_',
        _ => ';'
    };

    private char GetTextImportDecimalSeparator() => _selectedTextImportDecimalSeparator switch
    {
        "Przecinek (,)" => ',',
        "Kropka arabska (٫)" => '٫',
        _ => '.'
    };

    private bool IsTextImportHeader(string line)
    {
        string[] columns = SplitTextImportColumns(line, GetTextImportSeparator())
            .Select(value => value.Trim().Trim('"'))
            .ToArray();
        return columns.Length > 0 &&
            (columns[0].Equals("nr", StringComparison.OrdinalIgnoreCase) ||
             columns[0].Equals("numer", StringComparison.OrdinalIgnoreCase) ||
             columns[0].Equals("punkt", StringComparison.OrdinalIgnoreCase));
    }

    private static string[] SplitTextImportColumns(string line, char delimiter)
    {
        if (delimiter == ' ')
            return line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var fields = new List<string>();
        var field = new StringBuilder();
        bool insideQuotes = false;
        for (int index = 0; index < line.Length; index++)
        {
            char character = line[index];
            if (character == '"')
            {
                if (insideQuotes && index + 1 < line.Length && line[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else
                {
                    insideQuotes = !insideQuotes;
                }
            }
            else if (character == delimiter && !insideQuotes)
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(character);
            }
        }

        fields.Add(field.ToString());
        return fields.ToArray();
    }

    private string DetectTextImportSeparator(string[] lines)
    {
        char[] candidates = [';', ',', '\t', ' ', ':', '.', '/', '\\', '\'', '`', '~', '|', '^', '+', '-', '_', '٫', '·'];
        var sample = lines.Where(line => !string.IsNullOrWhiteSpace(line)).Take(20).ToArray();
        var best = candidates
            .Select(delimiter =>
            {
                int[] fieldCounts = sample.Select(line => SplitTextImportColumns(line, delimiter).Length)
                    .Where(count => count is >= 3 and <= 5)
                    .ToArray();
                int consistentCount = fieldCounts.Length == 0
                    ? 0
                    : fieldCounts.GroupBy(count => count).Max(group => group.Count());
                int commonFieldCount = fieldCounts.Length == 0
                    ? 0
                    : fieldCounts.GroupBy(count => count).OrderByDescending(group => group.Count()).First().Key;
                return (Delimiter: delimiter, Score: (Consistent: consistentCount, Fields: commonFieldCount));
            })
            .OrderByDescending(candidate => candidate.Score.Consistent)
            .ThenByDescending(candidate => candidate.Score.Fields)
            .FirstOrDefault();

        return best.Score.Consistent == 0 ? "Średnik (;)" : best.Delimiter switch
        {
            ';' => "Średnik (;)",
            ',' => "Przecinek (,)",
            '\t' => "Tabulator",
            ' ' => "Spacja",
            ':' => "Dwukropek (:)",
            '.' => "Kropka (.)",
            '/' => "Ukośnik (/)",
            '\\' => "Ukośnik odwrotny (\\)",
            '\'' => "Apostrof (')",
            '`' => "Cudzysłów (`)",
            '~' => "Tylda (~)",
            '|' => "Pionowa kreska (|)",
            '^' => "Daszek (^)",
            '+' => "Znak plus (+)",
            '-' => "Myślnik (-)",
            '_' => "Podkreślenie (_)",
            '٫' => "Kropka arabska (٫)",
            '·' => "Środkowa kropka (·)",
            _ => "Średnik (;)"
        };
    }

    private string DetectTextImportDecimalSeparator(string[] lines, char delimiter)
    {
        char[] candidates = ['.', ',', '٫'];
        var counts = candidates.ToDictionary(candidate => candidate, _ => 0);

        foreach (string line in lines.Where(line => !string.IsNullOrWhiteSpace(line)).Take(100))
        {
            string[] columns = line.Split(delimiter, StringSplitOptions.None);
            for (int index = 1; index <= 3 && index < columns.Length; index++)
            {
                string value = columns[index].Trim().Trim('"');
                foreach (char candidate in candidates)
                {
                    if (!value.Contains(candidate)) continue;
                    string normalized = candidate == '٫' ? value.Replace('٫', '.') : value.Replace(candidate, '.');
                    if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                        double.IsFinite(parsed))
                    {
                        counts[candidate]++;
                        break;
                    }
                }
            }
        }

        char detected = counts.OrderByDescending(pair => pair.Value).First().Key;
        return counts[detected] == 0 ? "Kropka (.)" : detected switch
        {
            ',' => "Przecinek (,)",
            '٫' => "Kropka arabska (٫)",
            _ => "Kropka (.)"
        };
    }

    public void OpenPointList()
    {
        IsPointListOpen = true;
        IsPointListMinimized = false;
        IsPointListMaximized = false;
    }

    public void RefreshPointCoordinateDisplays()
    {
        for (int index = 0; index < Points.Count; index++)
            Points[index] = Points[index];
        OnPropertyChanged(nameof(TextImportSeparators));
        OnPropertyChanged(nameof(TextImportDecimalSeparators));
        OnPropertyChanged(nameof(SelectedTextImportSeparator));
        OnPropertyChanged(nameof(SelectedTextImportDecimalSeparator));
        OnPropertyChanged(nameof(TextImportTitle));
        OnPropertyChanged(nameof(ImportFormats));
        OnPropertyChanged(nameof(PointRenumberValidationMessage));
        if (IsTextImportConfigurationOpen) UpdateTextImportPreview();
    }

    public void TogglePointDeleteMode()
    {
        if (IsPointDeleteMode) StopPointSelectionMode();
        else StartPointSelectionMode("delete");
    }

    public void TogglePointRenumberMode()
    {
        if (IsPointRenumberMode) StopPointSelectionMode();
        else StartPointSelectionMode("renumber");
    }

    public void StartPointRecodingMode() => StartPointSelectionMode("recode");
    public void StartPointAveragingMode() => StartPointSelectionMode("average");
    public void StartPointComparingMode() => StartPointSelectionMode("compare");

    private void StartPointSelectionMode(string mode)
    {
        ClearPointSelections();
        IsPointDeleteMode = mode == "delete";
        IsPointRenumberMode = mode == "renumber";
        IsPointRecodingMode = mode == "recode";
        IsPointAveragingMode = mode == "average";
        IsPointComparingMode = mode == "compare";
        IsPointCrsChangeMode = mode == "crs";
    }

    private void StopPointSelectionMode()
    {
        IsPointDeleteMode = false;
        IsPointRenumberMode = false;
        IsPointRecodingMode = false;
        IsPointAveragingMode = false;
        IsPointComparingMode = false;
        IsPointCrsChangeMode = false;
        ClearPointSelections();
    }

    private void ClearPointSelections()
    {
        _selectedPointsForDeletion.Clear();
        _selectedPointsForRenumbering.Clear();
        _selectedPointsForRecoding.Clear();
        _selectedPointsForAveraging.Clear();
        _selectedPointsForComparison.Clear();
        _selectedPointsForCrsChange.Clear();
        _pointSelectionOrder.Clear();
        OnPropertyChanged(nameof(SelectedPointCount));
        OnPropertyChanged(nameof(IsDeletePointsButtonVisible));
        OnPropertyChanged(nameof(SelectedPointRenumberCount));
        OnPropertyChanged(nameof(IsRenumberPointsButtonVisible));
        OnPropertyChanged(nameof(CanApplyPointRenumbering));
        OnPropertyChanged(nameof(PointRenumberValidationMessage));
        OnPropertyChanged(nameof(IsRecodePointsButtonVisible));
        OnPropertyChanged(nameof(CanApplyPointRecoding));
        OnPropertyChanged(nameof(IsAveragePointsButtonVisible));
        OnPropertyChanged(nameof(IsComparePointsButtonVisible));
        OnPropertyChanged(nameof(SelectedPointComparisonCount));
        OnPropertyChanged(nameof(IsChangePointCrsButtonVisible));
        OnPropertyChanged(nameof(CanApplyPointCrsChange));
    }

    public void OpenPointRecodingDialog()
    {
        if (_selectedPointsForRecoding.Count == 0) return;
        IsPointRecodingMode = false;
        NewPointCode = _pointSelectionOrder.First(point => _selectedPointsForRecoding.Contains(point)).Code;
        IsPointRecodeDialogOpen = true;
    }

    public void ClosePointRecodingDialog()
    {
        IsPointRecodeDialogOpen = false;
        ClearSelectionSet(_selectedPointsForRecoding);
        OnPropertyChanged(nameof(IsRecodePointsButtonVisible));
        OnPropertyChanged(nameof(CanApplyPointRecoding));
    }

    public void ApplyPointRecoding()
    {
        if (!CanApplyPointRecoding) return;

        SurveyPoint[] originalPoints = Points.ToArray();
        SurveyPoint[] recodedPoints = originalPoints.Where(_selectedPointsForRecoding.Contains).ToArray();
        SurveyPoint[] updatedPoints = originalPoints
            .Select(point => _selectedPointsForRecoding.Contains(point) ? point with { Code = NewPointCode } : point)
            .ToArray();
        ReplacePoints(updatedPoints);
        if (!SavePoints(CreateOperationHistoryEntry(
                "Przekodowanie punktów",
                $"Zmieniono kod punktów: {string.Join(", ", recodedPoints.Select(point => point.Number))}.",
                new
                {
                    Changes = recodedPoints.Select(point => new
                    {
                        point.Number,
                        OldCode = point.Code,
                        NewCode = NewPointCode
                    }).ToArray()
                })))
        {
            ReplacePoints(originalPoints);
            return;
        }

        int count = _selectedPointsForRecoding.Count;
        ClosePointRecodingDialog();
        PointStatus = LocalizationService.TranslateFormat("Przekodowano punktów: {0}.", count);
    }

    public void CalculateSelectedPointAverage()
    {
        if (_selectedPointsForAveraging.Count < 2) return;

        SurveyPoint[] selected = _pointSelectionOrder.Where(_selectedPointsForAveraging.Contains).ToArray();
        var coordinates = new List<double[]>(selected.Length);
        foreach (SurveyPoint point in selected)
        {
            if (!TryReadCoordinate(point.X, out double x) || !TryReadCoordinate(point.Y, out double y))
            {
                ReportPointError($"Punkt {point.Number} nie zawiera poprawnych współrzędnych X i Y.");
                return;
            }
            coordinates.Add([x, y]);
        }

        bool allHeightsPresent = selected.All(point => !string.IsNullOrWhiteSpace(point.H));
        double averageHeight = 0;
        if (allHeightsPresent)
        {
            double[] heights = new double[selected.Length];
            for (int i = 0; i < selected.Length; i++)
            {
                if (!TryReadCoordinate(selected[i].H, out heights[i]))
                {
                    ReportPointError($"Punkt {selected[i].Number} zawiera niepoprawną wysokość H.");
                    return;
                }
            }
            averageHeight = heights.Average();
        }
        else if (selected.Any(point => !string.IsNullOrWhiteSpace(point.H) && !TryReadCoordinate(point.H, out _)))
        {
            ReportPointError("Co najmniej jeden punkt zawiera niepoprawną wysokość H.");
            return;
        }

        AveragePointNumber = GetNextAvailablePointNumber();
        AveragePointX = coordinates.Average(values => values[0]).ToString("G", CultureInfo.InvariantCulture);
        AveragePointY = coordinates.Average(values => values[1]).ToString("G", CultureInfo.InvariantCulture);
        AveragePointH = allHeightsPresent ? averageHeight.ToString("G", CultureInfo.InvariantCulture) : "";
        AveragePointInfo = allHeightsPresent
            ? ""
            : LocalizationService.Translate("Co najmniej jeden punkt nie ma wysokości H — pole H pozostanie puste.");
        AveragePointCode = selected[0].Code;
        IsPointAveragingMode = false;
        IsPointAverageDialogOpen = true;
    }

    public void ClosePointAverageDialog()
    {
        IsPointAverageDialogOpen = false;
        ClearSelectionSet(_selectedPointsForAveraging);
        OnPropertyChanged(nameof(IsAveragePointsButtonVisible));
    }

    public void SaveAveragePoint()
    {
        if (!CanSaveAveragePoint) return;

        SurveyPoint[] averagedSourcePoints = _pointSelectionOrder
            .Where(_selectedPointsForAveraging.Contains)
            .ToArray();
        SurveyPoint reference = averagedSourcePoints[0];
        var averagedPoint = new SurveyPoint(
            AveragePointNumber.Trim(),
            AveragePointX,
            AveragePointY,
            AveragePointH,
            AveragePointCode.Trim(),
            reference.CrsCode,
            reference.HeightSystem);
        Points.Add(averagedPoint);
        if (!SavePoints(CreateOperationHistoryEntry(
                "Średnia punktów",
                $"Uśredniono punkty {string.Join(", ", averagedSourcePoints.Select(point => point.Number))} do punktu {averagedPoint.Number}.",
                new
                {
                    SourcePoints = averagedSourcePoints,
                    CreatedPoint = averagedPoint
                })))
        {
            Points.Remove(averagedPoint);
            return;
        }
        ClosePointAverageDialog();
        PointStatus = LocalizationService.Translate("Dodano uśredniony punkt.");
    }

    public void ShowSelectedPointComparison()
    {
        if (_selectedPointsForComparison.Count != 2) return;
        SurveyPoint[] selected = _pointSelectionOrder.Where(_selectedPointsForComparison.Contains).ToArray();
        SurveyPoint first = selected[0];
        SurveyPoint second = selected[1];
        PointComparisonRows.Clear();
        PointComparisonRows.Add(new("NR", first.Number, second.Number, "", new SolidColorBrush(Color.Parse("#FFFFFF"))));
        AddComparisonRow("X", first.X, second.X, 0.07, 0.15);
        AddComparisonRow("Y", first.Y, second.Y, 0.07, 0.15);
        AddComparisonRow("H", first.H, second.H, 0.10, 0.20);
        PointComparisonRows.Add(new(LocalizationService.Translate("Kod punktu"), first.Code, second.Code, "",
            new SolidColorBrush(Color.Parse("#FFFFFF"))));
        PointComparisonRows.Add(new(LocalizationService.Translate("Układ współrzędnych"),
            first.CrsCode, second.CrsCode, "",
            new SolidColorBrush(Color.Parse("#FFFFFF"))));
        PointComparisonRows.Add(new(LocalizationService.Translate("Geoida / układ wysokości"),
            first.HeightSystem, second.HeightSystem, "",
            new SolidColorBrush(Color.Parse("#FFFFFF"))));
        RecordOperationHistory(
            "Porównanie współrzędnych",
            $"Porównano punkty {first.Number} i {second.Number}.",
            new
            {
                FirstPoint = first,
                SecondPoint = second,
                Differences = PointComparisonRows.Select(row => new
                {
                    row.Field,
                    row.FirstValue,
                    row.SecondValue,
                    row.Difference
                }).ToArray()
            });
        IsPointComparingMode = false;
        IsPointComparisonDialogOpen = true;
    }

    public void ClosePointComparisonDialog()
    {
        IsPointComparisonDialogOpen = false;
        ClearSelectionSet(_selectedPointsForComparison);
        OnPropertyChanged(nameof(SelectedPointComparisonCount));
    }

    private void AddComparisonRow(string field, string firstValue, string secondValue, double greenLimit, double yellowLimit)
    {
        if (!TryReadCoordinate(firstValue, out double first) ||
            !TryReadCoordinate(secondValue, out double second))
        {
            PointComparisonRows.Add(new(field, FormatCoordinateForDisplay(firstValue),
                FormatCoordinateForDisplay(secondValue), "—", new SolidColorBrush(Color.Parse("#FF5F56"))));
            return;
        }

        double difference = Math.Abs(first - second);
        string color = difference <= greenLimit ? "#27C93F" : difference <= yellowLimit ? "#FFBD2E" : "#FF5F56";
        PointComparisonRows.Add(new(field, FormatCoordinateForDisplay(firstValue),
            FormatCoordinateForDisplay(secondValue), FormatCoordinateForDisplay(difference.ToString("G", CultureInfo.InvariantCulture)),
            new SolidColorBrush(Color.Parse(color))));
    }

    private static bool TryReadCoordinate(string value, out double coordinate)
    {
        bool parsed = double.TryParse(LocalizationService.NormalizeCoordinate(value), NumberStyles.Float,
            CultureInfo.InvariantCulture, out coordinate);
        return parsed && double.IsFinite(coordinate);
    }

    private static string FormatCoordinateForDisplay(string value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : LocalizationService.FormatCoordinate(value);

    private string GetNextAvailablePointNumber()
    {
        long candidate = 1;
        foreach (SurveyPoint point in Points)
        {
            if (long.TryParse(point.Number, NumberStyles.None, CultureInfo.InvariantCulture, out long number) &&
                number >= candidate)
            {
                if (number == long.MaxValue)
                {
                    ReportPointError("Nie można wyznaczyć kolejnego wolnego numeru punktu.");
                    return "";
                }
                candidate = number + 1;
            }
        }
        while (Points.Any(point => string.Equals(point.Number, candidate.ToString(CultureInfo.InvariantCulture),
                   StringComparison.Ordinal)))
        {
            if (candidate == long.MaxValue)
            {
                ReportPointError("Nie można wyznaczyć kolejnego wolnego numeru punktu.");
                return "";
            }
            candidate++;
        }
        return candidate.ToString(CultureInfo.InvariantCulture);
    }

    private void ReplacePoints(IEnumerable<SurveyPoint> points)
    {
        Points.Clear();
        foreach (SurveyPoint point in points) Points.Add(point);
    }

    private void ClearSelectionSet(HashSet<SurveyPoint> selectedPoints)
    {
        foreach (SurveyPoint point in selectedPoints)
            _pointSelectionOrder.Remove(point);
        selectedPoints.Clear();
    }

    public void SetPointDeleteSelection(SurveyPoint point, bool isSelected)
    {
        if (IsPointDeleteMode)
        {
            UpdatePointSelection(_selectedPointsForDeletion, point, isSelected);
            OnPropertyChanged(nameof(SelectedPointCount));
            OnPropertyChanged(nameof(IsDeletePointsButtonVisible));
        }
        else if (IsPointRenumberMode)
        {
            UpdatePointSelection(_selectedPointsForRenumbering, point, isSelected);
            OnPropertyChanged(nameof(SelectedPointRenumberCount));
            OnPropertyChanged(nameof(IsRenumberPointsButtonVisible));
            OnPropertyChanged(nameof(CanApplyPointRenumbering));
            OnPropertyChanged(nameof(PointRenumberValidationMessage));
        }
        else if (IsPointRecodingMode)
        {
            UpdatePointSelection(_selectedPointsForRecoding, point, isSelected);
            OnPropertyChanged(nameof(IsRecodePointsButtonVisible));
            OnPropertyChanged(nameof(CanApplyPointRecoding));
        }
        else if (IsPointAveragingMode)
        {
            UpdatePointSelection(_selectedPointsForAveraging, point, isSelected);
            OnPropertyChanged(nameof(IsAveragePointsButtonVisible));
        }
        else if (IsPointComparingMode)
        {
            if (isSelected && _selectedPointsForComparison.Count >= 2)
            {
                ReportPointError("Można zaznaczyć maksymalnie dwa punkty do porównania.");
                return;
            }
            UpdatePointSelection(_selectedPointsForComparison, point, isSelected);
            OnPropertyChanged(nameof(SelectedPointComparisonCount));
            OnPropertyChanged(nameof(IsComparePointsButtonVisible));
        }
        else if (IsPointCrsChangeMode)
        {
            UpdatePointCrsSelection(point, isSelected);
        }
    }

    private void UpdatePointSelection(HashSet<SurveyPoint> selectedPoints, SurveyPoint point, bool isSelected)
    {
        if (isSelected)
        {
            if (selectedPoints.Add(point)) _pointSelectionOrder.Add(point);
        }
        else
        {
            selectedPoints.Remove(point);
            _pointSelectionOrder.Remove(point);
        }
    }

    public void OpenPointRenumberDialog()
    {
        if (!IsRenumberPointsButtonVisible) return;
        IsPointRenumberMode = false;
        RenumberStartingNumber = "1";
        OnPropertyChanged(nameof(CanApplyPointRenumbering));
        OnPropertyChanged(nameof(PointRenumberValidationMessage));
        IsPointRenumberDialogOpen = true;
    }

    public void ClosePointRenumberDialog()
    {
        IsPointRenumberDialogOpen = false;
        ClearSelectionSet(_selectedPointsForRenumbering);
        OnPropertyChanged(nameof(SelectedPointRenumberCount));
        OnPropertyChanged(nameof(IsRenumberPointsButtonVisible));
        OnPropertyChanged(nameof(CanApplyPointRenumbering));
        OnPropertyChanged(nameof(PointRenumberValidationMessage));
    }

    public void ApplyPointRenumbering()
    {
        if (!CanApplyPointRenumbering ||
            !long.TryParse(RenumberStartingNumber, NumberStyles.None, CultureInfo.InvariantCulture, out long nextNumber))
        {
            return;
        }

        SurveyPoint[] originalPoints = Points.ToArray();
        var updatedPoints = new List<SurveyPoint>(originalPoints.Length);
        long renumberOffset = 0;
        foreach (SurveyPoint point in originalPoints)
        {
            if (_selectedPointsForRenumbering.Contains(point))
            {
                updatedPoints.Add(point with { Number = (nextNumber + renumberOffset).ToString(CultureInfo.InvariantCulture) });
                renumberOffset++;
            }
            else
            {
                updatedPoints.Add(point);
            }
        }

        var numberChanges = updatedPoints
            .Zip(originalPoints)
            .Where(pair => !string.Equals(pair.First.Number, pair.Second.Number, StringComparison.Ordinal))
            .Select(pair => new { OldNumber = pair.Second.Number, NewNumber = pair.First.Number })
            .ToArray();
        Points.Clear();
        foreach (SurveyPoint point in updatedPoints) Points.Add(point);
        if (!SavePoints(CreateOperationHistoryEntry(
                "Przenumerowanie punktów",
                $"Przenumerowano punkty: {string.Join(", ", numberChanges.Select(change => $"{change.OldNumber} → {change.NewNumber}"))}.",
                new { Changes = numberChanges })))
        {
            Points.Clear();
            foreach (SurveyPoint point in originalPoints) Points.Add(point);
            return;
        }

        int renumberedCount = _selectedPointsForRenumbering.Count;
        ClearSelectionSet(_selectedPointsForRenumbering);
        OnPropertyChanged(nameof(SelectedPointRenumberCount));
        OnPropertyChanged(nameof(IsRenumberPointsButtonVisible));
        OnPropertyChanged(nameof(CanApplyPointRenumbering));
        OnPropertyChanged(nameof(PointRenumberValidationMessage));
        IsPointRenumberDialogOpen = false;
        PointStatus = LocalizationService.TranslateFormat("Przenumerowano punktów: {0}.", renumberedCount);
    }

    public void DeleteSelectedPoints()
    {
        if (!IsPointDeleteMode || _selectedPointsForDeletion.Count == 0) return;

        SurveyPoint[] originalPoints = Points.ToArray();
        SurveyPoint[] remainingPoints = originalPoints
            .Where(point => !_selectedPointsForDeletion.Contains(point))
            .ToArray();
        SurveyPoint[] removedPoints = originalPoints
            .Where(_selectedPointsForDeletion.Contains)
            .ToArray();
        Points.Clear();
        foreach (SurveyPoint point in remainingPoints) Points.Add(point);

        if (!SavePoints(CreateOperationHistoryEntry(
                "Usuwanie punktów",
                $"Usunięto punkty: {string.Join(", ", removedPoints.Select(point => point.Number))}.",
                new { RemovedPoints = removedPoints })))
        {
            Points.Clear();
            foreach (SurveyPoint point in originalPoints) Points.Add(point);
            return;
        }

        int removedCount = originalPoints.Length - remainingPoints.Length;
        ClearSelectionSet(_selectedPointsForDeletion);
        IsPointDeleteMode = false;
        OnPropertyChanged(nameof(SelectedPointCount));
        OnPropertyChanged(nameof(IsDeletePointsButtonVisible));
        PointStatus = LocalizationService.TranslateFormat("Usunięto punktów: {0}.", removedCount);
    }

    public void ClosePointList()
    {
        if (!SavePoints()) return;
        StopPointSelectionMode();
        OnPropertyChanged(nameof(SelectedPointCount));
        OnPropertyChanged(nameof(SelectedPointRenumberCount));
        OnPropertyChanged(nameof(IsDeletePointsButtonVisible));
        OnPropertyChanged(nameof(IsRenumberPointsButtonVisible));
        IsPointListOpen = false;
        IsPointListMinimized = false;
        IsPointListMaximized = false;
    }

    public void MinimizePointList()
    {
        IsPointListMinimized = true;
        IsPointListMaximized = false;
    }

    public void RestorePointList()
    {
        IsPointListOpen = true;
        IsPointListMinimized = false;
    }

    public void OpenAddPoint()
    {
        PointNumber = "";
        PointX = "";
        PointY = "";
        PointH = "";
        PointCode = "";
        IsAddPointOpen = true;
        IsAddPointMinimized = false;
        IsAddPointMaximized = false;
    }

    public void CloseAddPoint()
    {
        IsAddPointOpen = false;
        IsAddPointMinimized = false;
        IsAddPointMaximized = false;
    }

    public void MinimizeAddPoint()
    {
        IsAddPointMinimized = true;
        IsAddPointMaximized = false;
    }

    public void RestoreAddPoint()
    {
        IsAddPointOpen = true;
        IsAddPointMinimized = false;
    }

    public void AddPoint()
    {
        if (string.IsNullOrWhiteSpace(PointNumber) ||
            !TryNormalizeCoordinate(PointX, out string normalizedX) ||
            !TryNormalizeCoordinate(PointY, out string normalizedY) ||
            (!string.IsNullOrWhiteSpace(PointH) && !TryNormalizeCoordinate(PointH, out _)))
        {
            PointStatus = "Podaj numer punktu oraz poprawne współrzędne X i Y. Wysokość H musi być liczbą.";
            return;
        }

        string normalizedHeight = string.IsNullOrWhiteSpace(PointH)
            ? ""
            : LocalizationService.NormalizeCoordinate(PointH);
        var addedPoint = new SurveyPoint(
            PointNumber.Trim(),
            normalizedX,
            normalizedY,
            normalizedHeight,
            PointCode.Trim());
        Points.Add(addedPoint);
        if (!SavePoints(CreateOperationHistoryEntry(
                "Dodanie punktu",
                $"Dodano punkt {addedPoint.Number}.",
                new { Point = addedPoint })))
        {
            Points.Remove(addedPoint);
            return;
        }
        CloseAddPoint();
        IsPointListOpen = true;
        IsPointListMinimized = false;
    }

    public void ImportPoints(IEnumerable<string> lines)
    {
        _textImportSourceFile = "";
        _isCsvImport = false;
        _textImportFormatName = "Import z postaci tekstowej";
        _textImportLines = lines.ToArray();
        SkipTextImportLines = false;
        TextImportLinesToSkip = "0";
        ImportTextNumber = true;
        ImportTextX = true;
        ImportTextY = true;
        ImportTextH = true;
        ImportTextCode = true;
        SelectedTextImportSeparator = DetectTextImportSeparator(_textImportLines);
        SelectedTextImportDecimalSeparator = DetectTextImportDecimalSeparator(
            _textImportLines,
            GetTextImportSeparator());
        ImportConfiguredText();
        if (!CanConfirmTextImport)
        {
            PointStatus = TextImportValidationMessage;
            IsPointListOpen = true;
            IsPointListMinimized = false;
        }
    }

    public bool SavePoints(OperationHistoryEntry? operation = null)
    {
        if (string.IsNullOrWhiteSpace(_projectPath))
        {
            PointStatus = "Projekt nie ma pliku — punkty nie mogą zostać zapisane.";
            return false;
        }

        try
        {
            ProjectArchiveStore.SavePoints(_projectPath, Points.ToArray(), operation);
            PointStatus = LocalizationService.TranslateFormat("Zapisano punktów: {0}.", Points.Count);
            return true;
        }
        catch (IOException ex)
        {
            PointStatus = $"Nie udało się zapisać punktów: {ex.Message}";
        }
        catch (UnauthorizedAccessException ex)
        {
            PointStatus = $"Brak uprawnień do zapisu punktów: {ex.Message}";
        }
        catch (InvalidDataException ex)
        {
            PointStatus = $"Nie można zapisać punktów do nieprawidłowego archiwum: {ex.Message}";
        }
        catch (Exception ex)
        {
            PointStatus = $"Nie udało się zapisać punktów: {ex.Message}";
        }

        return false;
    }

    public bool RecordOperationHistory(string operationType, string summary, object details)
    {
        if (string.IsNullOrWhiteSpace(_projectPath))
        {
            PointStatus = "Projekt nie ma pliku — operacja nie może zostać zapisana w historii.";
            return false;
        }

        try
        {
            ProjectArchiveStore.AppendOperationHistory(
                _projectPath,
                CreateOperationHistoryEntry(operationType, summary, details));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            PointStatus = $"Nie udało się zapisać historii operacji: {ex.Message}";
            return false;
        }
    }

    private static OperationHistoryEntry CreateOperationHistoryEntry(string operationType, string summary, object details) =>
        new(
            Guid.NewGuid().ToString("N"),
            DateTime.UtcNow,
            operationType,
            summary,
            JsonSerializer.Serialize(details, new JsonSerializerOptions { WriteIndented = true }));

    private string GetImportSourceLabel() => string.IsNullOrWhiteSpace(_textImportSourceFile)
        ? "plik tekstowy bez nazwy"
        : Path.GetFileName(_textImportSourceFile);

    private static string GetPointNumberRange(IReadOnlyCollection<SurveyPoint> points)
    {
        string[] numbers = points.Select(point => point.Number)
            .Where(number => !string.IsNullOrWhiteSpace(number))
            .ToArray();
        if (numbers.Length == 0) return "brak";
        if (numbers.All(number => long.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
        {
            long[] numericNumbers = numbers
                .Select(number => long.Parse(number, NumberStyles.Integer, CultureInfo.InvariantCulture))
                .ToArray();
            return $"{numericNumbers.Min()}–{numericNumbers.Max()}";
        }

        return $"{numbers[0]}–{numbers[^1]}";
    }

    private bool TryPrepareImportedPointNumbers(
        IReadOnlyList<SurveyPoint> sourcePoints,
        out SurveyPoint[] points,
        out string error)
    {
        points = sourcePoints.ToArray();
        error = "";
        if (sourcePoints.Count == 0) return true;
        if (!RenumberImportedPoints) return true;

        if (!long.TryParse(ImportedPointStartingNumber, NumberStyles.None,
                CultureInfo.InvariantCulture, out long firstNumber) ||
            firstNumber > long.MaxValue - (sourcePoints.Count - 1L))
        {
            error = LocalizationService.Translate(
                "Numer początkowy przenumerowania musi być nieujemną liczbą całkowitą mieszczącą się w zakresie.");
            return false;
        }

        HashSet<string> existingNumbers = Points.Select(point => point.Number)
            .ToHashSet(StringComparer.Ordinal);
        var renumberedPoints = new SurveyPoint[sourcePoints.Count];
        for (int index = 0; index < sourcePoints.Count; index++)
        {
            string number = (firstNumber + index).ToString(CultureInfo.InvariantCulture);
            if (existingNumbers.Contains(number))
            {
                error = LocalizationService.TranslateFormat(
                    "Numer {0} jest już używany w projekcie. Wybierz inny numer początkowy.", number);
                return false;
            }

            SurveyPoint source = sourcePoints[index];
            renumberedPoints[index] = source with { Number = number };
        }

        points = renumberedPoints;
        return true;
    }

    public void ReportPointError(string message) => PointStatus = message;

    private static bool TryNormalizeCoordinate(string value, out string normalized)
    {
        try
        {
            normalized = LocalizationService.NormalizeCoordinate(value);
            return true;
        }
        catch (FormatException)
        {
            normalized = "";
            return false;
        }
    }

    private string _selectedTab = "Punkty";

    public string SelectedTab
    {
        get => _selectedTab;
        private set
        {
            if (!SetProperty(ref _selectedTab, value)) return;
            OnPropertyChanged(nameof(IsPunktyTab));
            OnPropertyChanged(nameof(IsWcieciaTab));
            OnPropertyChanged(nameof(IsPomiaryTab));
            OnPropertyChanged(nameof(IsOsnowaTab));
            OnPropertyChanged(nameof(IsStatykaTab));
            OnPropertyChanged(nameof(IsRejestratorTab));
            OnPropertyChanged(nameof(IsEdycjaTab));
            OnPropertyChanged(nameof(IsSzkicTab));
        }
    }

    public bool IsPunktyTab
    {
        get => SelectedTab == "Punkty";
        set { if (value) SelectedTab = "Punkty"; }
    }

    public bool IsWcieciaTab
    {
        get => SelectedTab == "Wcięcia";
        set { if (value) SelectedTab = "Wcięcia"; }
    }

    public bool IsPomiaryTab
    {
        get => SelectedTab == "Pomiary";
        set { if (value) SelectedTab = "Pomiary"; }
    }

    public bool IsOsnowaTab
    {
        get => SelectedTab == "Osnowa";
        set { if (value) SelectedTab = "Osnowa"; }
    }

    public bool IsRejestratorTab
    {
        get => SelectedTab == "Rejestrator";
        set { if (value) SelectedTab = "Rejestrator"; }
    }

    public bool IsEdycjaTab
    {
        get => SelectedTab == "Edycja";
        set { if (value) SelectedTab = "Edycja"; }
    }

    public bool IsSzkicTab
    {
        get => SelectedTab == "Szkic";
        set { if (value) SelectedTab = "Szkic"; }
    }
}