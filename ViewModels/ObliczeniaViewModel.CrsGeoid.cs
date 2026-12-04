using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel
{
    public IReadOnlyList<CoordinateSystemOption> AvailableCoordinateSystems =>
        CoordinateReferenceCatalog.CoordinateSystems;

    public IReadOnlyList<HeightSystemOption> AvailableHeightSystems =>
        CoordinateReferenceCatalog.HeightSystems;

    private CoordinateSystemOption _selectedImportSourceCrs = CoordinateReferenceCatalog.DefaultCrs;
    public CoordinateSystemOption SelectedImportSourceCrs
    {
        get => _selectedImportSourceCrs;
        set
        {
            if (!SetProperty(ref _selectedImportSourceCrs, value ?? CoordinateReferenceCatalog.DefaultCrs))
                return;
            RefreshImportCrsHints();
        }
    }

    private CoordinateSystemOption _selectedImportTargetCrs = CoordinateReferenceCatalog.DefaultCrs;
    public CoordinateSystemOption SelectedImportTargetCrs
    {
        get => _selectedImportTargetCrs;
        set
        {
            if (!SetProperty(ref _selectedImportTargetCrs, value ?? CoordinateReferenceCatalog.DefaultCrs)) return;
            OnPropertyChanged(nameof(CanConvertImportCoordinates));
        }
    }

    private bool _convertImportCoordinates;
    public bool ConvertImportCoordinates
    {
        get => _convertImportCoordinates;
        set
        {
            if (!SetProperty(ref _convertImportCoordinates, value)) return;
            OnPropertyChanged(nameof(CanConvertImportCoordinates));
        }
    }

    public bool CanConvertImportCoordinates =>
        ConvertImportCoordinates &&
        SelectedImportSourceCrs.Epsg != SelectedImportTargetCrs.Epsg;

    private HeightSystemOption _selectedImportHeightSystem = CoordinateReferenceCatalog.DefaultHeightSystem;
    public HeightSystemOption SelectedImportHeightSystem
    {
        get => _selectedImportHeightSystem;
        set
        {
            if (!SetProperty(ref _selectedImportHeightSystem, value ?? CoordinateReferenceCatalog.DefaultHeightSystem))
                return;
            OnPropertyChanged(nameof(CanConvertImportHeights));
            OnPropertyChanged(nameof(ImportCrsPreviewLabel));
        }
    }

    private HeightSystemOption _selectedImportSourceHeightSystem = CoordinateReferenceCatalog.DefaultHeightSystem;
    public HeightSystemOption SelectedImportSourceHeightSystem
    {
        get => _selectedImportSourceHeightSystem;
        set
        {
            if (!SetProperty(ref _selectedImportSourceHeightSystem, value ?? CoordinateReferenceCatalog.DefaultHeightSystem))
                return;
            OnPropertyChanged(nameof(CanConvertImportHeights));
            OnPropertyChanged(nameof(ImportCrsPreviewLabel));
        }
    }

    private bool _convertImportHeights;
    public bool ConvertImportHeights
    {
        get => _convertImportHeights;
        set
        {
            if (!SetProperty(ref _convertImportHeights, value)) return;
            OnPropertyChanged(nameof(CanConvertImportHeights));
            OnPropertyChanged(nameof(ImportCrsPreviewLabel));
        }
    }

    public bool CanConvertImportHeights =>
        ConvertImportHeights &&
        !string.Equals(
            SelectedImportSourceHeightSystem.Code,
            SelectedImportHeightSystem.Code,
            StringComparison.OrdinalIgnoreCase) &&
        HeightSystemConversionService.CanConvert(
            SelectedImportSourceHeightSystem.Code,
            SelectedImportHeightSystem.Code);

    private string _importCrsHintMessage = "";
    public string ImportCrsHintMessage
    {
        get => _importCrsHintMessage;
        private set
        {
            if (!SetProperty(ref _importCrsHintMessage, value)) return;
            OnPropertyChanged(nameof(HasImportCrsHint));
            OnPropertyChanged(nameof(CanApplyImportSuggestedZone));
        }
    }

    public bool HasImportCrsHint => !string.IsNullOrWhiteSpace(ImportCrsHintMessage);

    private CoordinateSystemOption? _importSuggestedCrs;
    public CoordinateSystemOption? ImportSuggestedCrs
    {
        get => _importSuggestedCrs;
        private set
        {
            if (!SetProperty(ref _importSuggestedCrs, value)) return;
            OnPropertyChanged(nameof(CanApplyImportSuggestedZone));
        }
    }

    public bool CanApplyImportSuggestedZone =>
        ImportSuggestedCrs is not null &&
        ImportSuggestedCrs.Epsg != SelectedImportSourceCrs.Epsg;

    public string ImportCrsPreviewLabel
    {
        get
        {
            var parts = new List<string>();
            if (CanConvertImportCoordinates)
            {
                parts.Add(LocalizationService.TranslateFormat(
                    "X/Y: {0} → {1}",
                    SelectedImportSourceCrs.DisplayName,
                    SelectedImportTargetCrs.DisplayName));
            }
            else
            {
                parts.Add(LocalizationService.TranslateFormat(
                    "Układ: {0}",
                    SelectedImportSourceCrs.DisplayName));
            }

            if (CanConvertImportHeights)
            {
                parts.Add(LocalizationService.TranslateFormat(
                    "H: {0} → {1}",
                    SelectedImportSourceHeightSystem.DisplayName,
                    SelectedImportHeightSystem.DisplayName));
            }
            else
            {
                parts.Add(LocalizationService.TranslateFormat(
                    "Układ wysokości: {0}",
                    SelectedImportHeightSystem.DisplayName));
            }

            return string.Join("; ", parts) + ".";
        }
    }

    private readonly HashSet<SurveyPoint> _selectedPointsForCrsChange = new(ReferenceEqualityComparer.Instance);

    private bool _isPointCrsChangeMode;
    public bool IsPointCrsChangeMode
    {
        get => _isPointCrsChangeMode;
        private set
        {
            if (!SetProperty(ref _isPointCrsChangeMode, value)) return;
            OnPropertyChanged(nameof(IsPointSelectionMode));
            OnPropertyChanged(nameof(IsChangePointCrsButtonVisible));
        }
    }

    public bool IsChangePointCrsButtonVisible =>
        IsPointCrsChangeMode && _selectedPointsForCrsChange.Count > 0;

    private bool _isPointCrsChangeDialogOpen;
    public bool IsPointCrsChangeDialogOpen
    {
        get => _isPointCrsChangeDialogOpen;
        private set => SetProperty(ref _isPointCrsChangeDialogOpen, value);
    }

    private CoordinateSystemOption _selectedPointSourceCrs = CoordinateReferenceCatalog.DefaultCrs;
    public CoordinateSystemOption SelectedPointSourceCrs
    {
        get => _selectedPointSourceCrs;
        set
        {
            if (!SetProperty(ref _selectedPointSourceCrs, value ?? CoordinateReferenceCatalog.DefaultCrs)) return;
            RefreshPointCrsHints();
            OnPropertyChanged(nameof(CanApplyPointCrsChange));
            OnPropertyChanged(nameof(PointCrsChangePreviewLabel));
        }
    }

    private CoordinateSystemOption _selectedPointTargetCrs = CoordinateReferenceCatalog.DefaultCrs;
    public CoordinateSystemOption SelectedPointTargetCrs
    {
        get => _selectedPointTargetCrs;
        set
        {
            if (!SetProperty(ref _selectedPointTargetCrs, value ?? CoordinateReferenceCatalog.DefaultCrs)) return;
            OnPropertyChanged(nameof(CanApplyPointCrsChange));
            OnPropertyChanged(nameof(PointCrsChangePreviewLabel));
        }
    }

    private bool _convertSelectedPointCoordinates = true;
    public bool ConvertSelectedPointCoordinates
    {
        get => _convertSelectedPointCoordinates;
        set
        {
            if (!SetProperty(ref _convertSelectedPointCoordinates, value)) return;
            OnPropertyChanged(nameof(CanApplyPointCrsChange));
            OnPropertyChanged(nameof(PointCrsChangePreviewLabel));
        }
    }

    private HeightSystemOption _selectedPointSourceHeightSystem = CoordinateReferenceCatalog.DefaultHeightSystem;
    public HeightSystemOption SelectedPointSourceHeightSystem
    {
        get => _selectedPointSourceHeightSystem;
        set
        {
            if (!SetProperty(ref _selectedPointSourceHeightSystem, value ?? CoordinateReferenceCatalog.DefaultHeightSystem))
                return;
            OnPropertyChanged(nameof(CanConvertSelectedPointHeights));
            OnPropertyChanged(nameof(CanApplyPointCrsChange));
            OnPropertyChanged(nameof(PointCrsChangePreviewLabel));
        }
    }

    private HeightSystemOption _selectedPointHeightSystem = CoordinateReferenceCatalog.DefaultHeightSystem;
    public HeightSystemOption SelectedPointHeightSystem
    {
        get => _selectedPointHeightSystem;
        set
        {
            if (!SetProperty(ref _selectedPointHeightSystem, value ?? CoordinateReferenceCatalog.DefaultHeightSystem))
                return;
            OnPropertyChanged(nameof(CanConvertSelectedPointHeights));
            OnPropertyChanged(nameof(CanApplyPointCrsChange));
            OnPropertyChanged(nameof(PointCrsChangePreviewLabel));
        }
    }

    private bool _convertSelectedPointHeights;
    public bool ConvertSelectedPointHeights
    {
        get => _convertSelectedPointHeights;
        set
        {
            if (!SetProperty(ref _convertSelectedPointHeights, value)) return;
            OnPropertyChanged(nameof(CanConvertSelectedPointHeights));
            OnPropertyChanged(nameof(CanApplyPointCrsChange));
            OnPropertyChanged(nameof(PointCrsChangePreviewLabel));
        }
    }

    public bool CanConvertSelectedPointHeights =>
        ConvertSelectedPointHeights &&
        !string.Equals(
            SelectedPointSourceHeightSystem.Code,
            SelectedPointHeightSystem.Code,
            StringComparison.OrdinalIgnoreCase) &&
        HeightSystemConversionService.CanConvert(
            SelectedPointSourceHeightSystem.Code,
            SelectedPointHeightSystem.Code);

    private string _pointCrsChangeValidationMessage = "";
    public string PointCrsChangeValidationMessage
    {
        get => _pointCrsChangeValidationMessage;
        private set => SetProperty(ref _pointCrsChangeValidationMessage, value);
    }

    private string _pointCrsHintMessage = "";
    public string PointCrsHintMessage
    {
        get => _pointCrsHintMessage;
        private set
        {
            if (!SetProperty(ref _pointCrsHintMessage, value)) return;
            OnPropertyChanged(nameof(HasPointCrsHint));
            OnPropertyChanged(nameof(CanApplyPointSuggestedZone));
        }
    }

    public bool HasPointCrsHint => !string.IsNullOrWhiteSpace(PointCrsHintMessage);

    private CoordinateSystemOption? _pointSuggestedCrs;
    public CoordinateSystemOption? PointSuggestedCrs
    {
        get => _pointSuggestedCrs;
        private set
        {
            if (!SetProperty(ref _pointSuggestedCrs, value)) return;
            OnPropertyChanged(nameof(CanApplyPointSuggestedZone));
        }
    }

    public bool CanApplyPointSuggestedZone =>
        PointSuggestedCrs is not null &&
        (PointSuggestedCrs.Epsg != SelectedPointSourceCrs.Epsg ||
         PointSuggestedCrs.Epsg != SelectedPointTargetCrs.Epsg);

    public string PointCrsChangePreviewLabel
    {
        get
        {
            if (_selectedPointsForCrsChange.Count == 0)
                return LocalizationService.Translate("Zaznacz punkty, aby zmienić układ / geoidę.");

            var parts = new List<string>();
            if (ConvertSelectedPointCoordinates &&
                SelectedPointSourceCrs.Epsg != SelectedPointTargetCrs.Epsg)
            {
                parts.Add(LocalizationService.TranslateFormat(
                    "X/Y: {0} → {1}",
                    SelectedPointSourceCrs.DisplayName,
                    SelectedPointTargetCrs.DisplayName));
            }
            else
            {
                parts.Add(LocalizationService.TranslateFormat(
                    "Bez przeliczenia X/Y — zapis układu {0}",
                    SelectedPointTargetCrs.DisplayName));
            }

            if (CanConvertSelectedPointHeights)
            {
                parts.Add(LocalizationService.TranslateFormat(
                    "H: {0} → {1}",
                    SelectedPointSourceHeightSystem.DisplayName,
                    SelectedPointHeightSystem.DisplayName));
            }
            else
            {
                parts.Add(LocalizationService.TranslateFormat(
                    "układ wysokości: {0}",
                    SelectedPointHeightSystem.DisplayName));
            }

            return string.Join("; ", parts) + ".";
        }
    }

    public bool CanApplyPointCrsChange =>
        _selectedPointsForCrsChange.Count > 0 &&
        string.IsNullOrWhiteSpace(PointCrsChangeValidationMessage);

    public void ResetImportCoordinateOptions()
    {
        SelectedImportSourceCrs = CoordinateReferenceCatalog.DefaultCrs;
        SelectedImportTargetCrs = CoordinateReferenceCatalog.DefaultCrs;
        ConvertImportCoordinates = false;
        SelectedImportSourceHeightSystem = CoordinateReferenceCatalog.DefaultHeightSystem;
        SelectedImportHeightSystem = CoordinateReferenceCatalog.DefaultHeightSystem;
        ConvertImportHeights = false;
        ImportSuggestedCrs = null;
        ImportCrsHintMessage = "";
        OnPropertyChanged(nameof(ImportCrsPreviewLabel));
    }

    public void AutoDetectImportSourceCrs(IReadOnlyList<SurveyPoint>? previewPoints = null)
    {
        List<SurveyPoint> samples = previewPoints is { Count: > 0 }
            ? previewPoints.ToList()
            : CollectImportDetectionSamples();
        if (samples.Count == 0)
        {
            ImportCrsHintMessage = LocalizationService.Translate(
                "Brak punktów do autowykrycia układu — wczytaj podgląd lub dodaj punkty.");
            ImportSuggestedCrs = null;
            return;
        }

        CrsAutoDetectService.DetectionResult detection = CrsAutoDetectService.DetectFromSurveyPoints(samples);
        if (detection.SuggestedCrs is null)
        {
            ImportCrsHintMessage = LocalizationService.Translate(detection.Summary);
            ImportSuggestedCrs = null;
            return;
        }

        SelectedImportSourceCrs = CoordinateReferenceCatalog.FindCrs(detection.SuggestedCrs.Code);
        ImportSuggestedCrs = SelectedImportSourceCrs;
        ImportCrsHintMessage = LocalizationService.Translate(detection.Summary);
        RefreshImportCrsHints(samples);
    }

    /// <summary>Backward-compatible alias. </summary>
    public void AutoDetectImportSourceCrsFromClipboardPreview(IReadOnlyList<SurveyPoint>? previewPoints = null) =>
        AutoDetectImportSourceCrs(previewPoints);

    private List<SurveyPoint> CollectImportDetectionSamples()
    {
        var samples = new List<SurveyPoint>();

        if (_dxfPointEntities is { Count: > 0 })
        {
            foreach (DxfPointEntity entity in _dxfPointEntities.Take(80))
            {
                samples.Add(new SurveyPoint(
                    "dxf",
                    entity.X,
                    entity.Y,
                    entity.H,
                    entity.LayerName));
            }

            if (samples.Count > 0)
                return samples;
        }

        if (_textImportLines is { Length: > 0 })
        {
            int.TryParse(TextImportLinesToSkip, NumberStyles.None, CultureInfo.InvariantCulture, out int skip);
            int taken = 0;
            for (int i = skip; i < _textImportLines.Length && taken < 80; i++)
            {
                string line = _textImportLines[i];
                if (string.IsNullOrWhiteSpace(line) || IsTextImportHeader(line))
                    continue;
                if (!TryParseTextImportLine(line, i + 1, out SurveyPoint point, out _))
                    continue;
                samples.Add(point);
                taken++;
            }

            if (samples.Count > 0)
                return samples;
        }

        samples.AddRange(Points);
        return samples;
    }

    public void ApplyImportSuggestedZone()
    {
        if (ImportSuggestedCrs is null) return;
        SelectedImportSourceCrs = CoordinateReferenceCatalog.FindCrs(ImportSuggestedCrs.Code);
        if (!ConvertImportCoordinates)
            SelectedImportTargetCrs = SelectedImportSourceCrs;
        ImportCrsHintMessage = LocalizationService.TranslateFormat(
            "Ustawiono układ źródłowy: {0}.", SelectedImportSourceCrs.DisplayName);
        ImportSuggestedCrs = SelectedImportSourceCrs;
    }

    public void StartPointCrsChangeMode() => StartPointSelectionMode("crs");

    public void OpenPointCrsChangeDialog()
    {
        if (_selectedPointsForCrsChange.Count == 0) return;

        SurveyPoint first = _pointSelectionOrder.First(point => _selectedPointsForCrsChange.Contains(point));
        SelectedPointSourceCrs = CoordinateReferenceCatalog.FindCrs(first.CrsCode);
        SelectedPointTargetCrs = SelectedPointSourceCrs;
        SelectedPointSourceHeightSystem = CoordinateReferenceCatalog.FindHeightSystem(first.HeightSystem);
        SelectedPointHeightSystem = SelectedPointSourceHeightSystem;
        ConvertSelectedPointCoordinates = true;
        ConvertSelectedPointHeights = false;
        PointCrsChangeValidationMessage = "";
        IsPointCrsChangeMode = false;
        IsPointCrsChangeDialogOpen = true;

        CrsAutoDetectService.DetectionResult detection = CrsAutoDetectService.DetectFromSurveyPoints(
            _selectedPointsForCrsChange);
        if (detection.SuggestedCrs is not null &&
            detection.SuggestedCrs.Epsg != SelectedPointSourceCrs.Epsg)
        {
            PointSuggestedCrs = CoordinateReferenceCatalog.FindCrs(detection.SuggestedCrs.Code);
            PointCrsHintMessage = LocalizationService.Translate(detection.Summary) + " " +
                                  LocalizationService.Translate("Możesz zastosować sugerowaną strefę / układ.");
        }
        else
        {
            RefreshPointCrsHints();
        }

        OnPropertyChanged(nameof(PointCrsChangePreviewLabel));
        OnPropertyChanged(nameof(CanApplyPointCrsChange));
    }

    public void ApplyPointSuggestedZone()
    {
        if (PointSuggestedCrs is null) return;
        CoordinateSystemOption crs = CoordinateReferenceCatalog.FindCrs(PointSuggestedCrs.Code);
        SelectedPointSourceCrs = crs;
        SelectedPointTargetCrs = crs;
        ConvertSelectedPointCoordinates = false;
        PointCrsHintMessage = LocalizationService.TranslateFormat(
            "Ustawiono układ: {0} (bez przeliczania X/Y — korekta etykiety strefy).",
            crs.DisplayName);
        PointSuggestedCrs = crs;
    }

    public void ClosePointCrsChangeDialog()
    {
        IsPointCrsChangeDialogOpen = false;
        ClearSelectionSet(_selectedPointsForCrsChange);
        PointSuggestedCrs = null;
        PointCrsHintMessage = "";
        OnPropertyChanged(nameof(IsChangePointCrsButtonVisible));
        OnPropertyChanged(nameof(CanApplyPointCrsChange));
    }

    public void ApplyPointCrsChange()
    {
        if (!CanApplyPointCrsChange) return;

        SurveyPoint[] originalPoints = Points.ToArray();
        SurveyPoint[] selected = originalPoints.Where(_selectedPointsForCrsChange.Contains).ToArray();
        var updatedSelected = new List<SurveyPoint>(selected.Length);
        string targetCrsCode = SelectedPointTargetCrs.Code;
        string heightSystem = SelectedPointHeightSystem.Code;
        bool convertXy = ConvertSelectedPointCoordinates &&
                         SelectedPointSourceCrs.Epsg != SelectedPointTargetCrs.Epsg;
        bool convertH = CanConvertSelectedPointHeights;

        foreach (SurveyPoint point in selected)
        {
            if (!TryTransformSurveyPoint(
                    point,
                    SelectedPointSourceCrs.Epsg,
                    SelectedPointTargetCrs.Epsg,
                    convertXy,
                    targetCrsCode,
                    SelectedPointSourceHeightSystem.Code,
                    heightSystem,
                    convertH,
                    out SurveyPoint updated,
                    out string error))
            {
                PointCrsChangeValidationMessage = error;
                OnPropertyChanged(nameof(CanApplyPointCrsChange));
                return;
            }

            updatedSelected.Add(updated);
        }

        var selectedLookup = new Dictionary<SurveyPoint, SurveyPoint>(
            selected.Length,
            ReferenceEqualityComparer.Instance);
        for (int index = 0; index < selected.Length; index++)
            selectedLookup[selected[index]] = updatedSelected[index];

        SurveyPoint[] updatedPoints = originalPoints
            .Select(point => selectedLookup.TryGetValue(point, out SurveyPoint? updated) ? updated : point)
            .ToArray();

        ReplacePoints(updatedPoints);
        if (!SavePoints(CreateOperationHistoryEntry(
                "Zmiana układu / geoidy punktów",
                $"Zmieniono układ/geoidę dla {selected.Length} punktów" +
                (convertXy
                    ? $" ({SelectedPointSourceCrs.Code} → {SelectedPointTargetCrs.Code})"
                    : $" (układ: {targetCrsCode})") +
                (convertH
                    ? $", H: {SelectedPointSourceHeightSystem.Code} → {heightSystem}."
                    : $" (H: {heightSystem})."),
                new
                {
                    Count = selected.Length,
                    SourceCrs = SelectedPointSourceCrs.Code,
                    TargetCrs = targetCrsCode,
                    SourceHeightSystem = SelectedPointSourceHeightSystem.Code,
                    HeightSystem = heightSystem,
                    ConvertedXy = convertXy,
                    ConvertedH = convertH,
                    Points = updatedSelected.Select(point => point.Number).ToArray()
                })))
        {
            ReplacePoints(originalPoints);
            return;
        }

        int count = selected.Length;
        ClosePointCrsChangeDialog();
        PointStatus = LocalizationService.TranslateFormat(
            "Zmieniono układ/geoidę dla punktów: {0}.", count);
    }

    private bool TryApplyImportCoordinateOptions(
        IReadOnlyList<SurveyPoint> sourcePoints,
        out SurveyPoint[] points,
        out string error)
    {
        points = [];
        error = "";

        CrsAutoDetectService.ZoneCheckResult zoneCheck = CrsAutoDetectService.CheckPuwg2000Zone(
            SelectedImportSourceCrs.Epsg, sourcePoints);
        if (zoneCheck.IsMismatch && zoneCheck.SuggestedCrs is not null)
        {
            ImportSuggestedCrs = CoordinateReferenceCatalog.FindCrs(zoneCheck.SuggestedCrs.Code);
            ImportCrsHintMessage = LocalizationService.Translate(zoneCheck.Message) + " " +
                                   LocalizationService.Translate("Kliknij „Zastosuj sugerowaną strefę” lub kontynuuj świadomie.");
            // Soft warn — do not block import; user may proceed.
        }

        var prepared = new SurveyPoint[sourcePoints.Count];
        bool convertXy = CanConvertImportCoordinates;
        bool convertH = CanConvertImportHeights;
        int sourceEpsg = SelectedImportSourceCrs.Epsg;
        int targetEpsg = SelectedImportTargetCrs.Epsg;
        string targetCrsCode = convertXy ? SelectedImportTargetCrs.Code : SelectedImportSourceCrs.Code;
        string sourceHeight = SelectedImportSourceHeightSystem.Code;
        string targetHeight = SelectedImportHeightSystem.Code;

        for (int index = 0; index < sourcePoints.Count; index++)
        {
            SurveyPoint source = sourcePoints[index];
            if (!TryTransformSurveyPoint(
                    source,
                    sourceEpsg,
                    targetEpsg,
                    convertXy,
                    targetCrsCode,
                    sourceHeight,
                    targetHeight,
                    convertH,
                    out SurveyPoint updated,
                    out error))
            {
                return false;
            }

            prepared[index] = updated;
        }

        points = prepared;
        return true;
    }

    private bool TryTransformSurveyPoint(
        SurveyPoint point,
        int sourceEpsg,
        int targetEpsg,
        bool convertCoordinates,
        string targetCrsCode,
        string sourceHeightSystem,
        string targetHeightSystem,
        bool convertHeight,
        out SurveyPoint updated,
        out string error)
    {
        updated = point;
        error = "";

        string xValue = point.X;
        string yValue = point.Y;
        string hValue = point.H;
        int effectiveHorizontalEpsg = convertCoordinates ? targetEpsg : sourceEpsg;

        if (convertCoordinates && sourceEpsg != targetEpsg)
        {
            if (!TryReadCoordinate(point.X, out double x) || !TryReadCoordinate(point.Y, out double y))
            {
                error = LocalizationService.TranslateFormat(
                    "Punkt {0} nie zawiera poprawnych współrzędnych X i Y do przeliczenia układu.",
                    point.Number);
                return false;
            }

            try
            {
                (double cx, double cy, bool geographic) = CoordinateTransformService.Transform(
                    x, y, sourceEpsg, targetEpsg);
                (string formattedX, string formattedY) = CoordinateTransformService.FormatTransformed(
                    cx, cy, geographic);
                xValue = LocalizationService.NormalizeCoordinate(formattedX);
                yValue = LocalizationService.NormalizeCoordinate(formattedY);
            }
            catch (Exception ex)
            {
                error = LocalizationService.TranslateFormat(
                    "Błąd przeliczenia układu dla punktu {0}: {1}",
                    point.Number,
                    ex.Message);
                return false;
            }
        }

        if (convertHeight &&
            !string.Equals(sourceHeightSystem, targetHeightSystem, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(point.H))
            {
                // Empty H — only retag.
            }
            else if (!TryReadCoordinate(point.H, out double h))
            {
                error = LocalizationService.TranslateFormat(
                    "Punkt {0} nie zawiera poprawnej wysokości H do przeliczenia.",
                    point.Number);
                return false;
            }
            else
            {
                TryReadCoordinate(xValue, out double xForH);
                TryReadCoordinate(yValue, out double yForH);
                if (!HeightSystemConversionService.TryConvert(
                        h,
                        sourceHeightSystem,
                        targetHeightSystem,
                        xForH,
                        yForH,
                        effectiveHorizontalEpsg,
                        out HeightSystemConversionService.ConversionResult converted,
                        out string heightError))
                {
                    error = LocalizationService.TranslateFormat(
                        "Błąd przeliczenia wysokości dla punktu {0}: {1}",
                        point.Number,
                        heightError);
                    return false;
                }

                hValue = LocalizationService.NormalizeCoordinate(
                    HeightSystemConversionService.FormatHeight(converted.Height));
            }
        }

        updated = point with
        {
            X = xValue,
            Y = yValue,
            H = hValue,
            CrsCode = targetCrsCode,
            HeightSystem = targetHeightSystem
        };
        return true;
    }

    private void RefreshImportCrsHints(IReadOnlyList<SurveyPoint>? samples = null)
    {
        IReadOnlyList<SurveyPoint> points = samples ?? Points;
        if (points.Count == 0)
        {
            // Keep explicit auto-detect messages; only clear mismatch if nothing to check.
            if (ImportSuggestedCrs is not null &&
                ImportSuggestedCrs.Epsg == SelectedImportSourceCrs.Epsg)
            {
                ImportCrsHintMessage = "";
            }

            OnPropertyChanged(nameof(ImportCrsPreviewLabel));
            return;
        }

        CrsAutoDetectService.ZoneCheckResult check = CrsAutoDetectService.CheckPuwg2000Zone(
            SelectedImportSourceCrs.Epsg, points);
        if (check.IsMismatch && check.SuggestedCrs is not null)
        {
            ImportSuggestedCrs = CoordinateReferenceCatalog.FindCrs(check.SuggestedCrs.Code);
            ImportCrsHintMessage = LocalizationService.Translate(check.Message);
        }
        else if (ImportSuggestedCrs is not null &&
                 ImportSuggestedCrs.Epsg == SelectedImportSourceCrs.Epsg)
        {
            ImportCrsHintMessage = LocalizationService.Translate("Strefa PL-2000 zgodna z współrzędnymi.");
        }

        OnPropertyChanged(nameof(ImportCrsPreviewLabel));
        OnPropertyChanged(nameof(CanConvertImportCoordinates));
        OnPropertyChanged(nameof(CanConvertImportHeights));
    }

    private void RefreshPointCrsHints()
    {
        if (_selectedPointsForCrsChange.Count == 0)
        {
            PointCrsHintMessage = "";
            PointSuggestedCrs = null;
            return;
        }

        CrsAutoDetectService.ZoneCheckResult check = CrsAutoDetectService.CheckPuwg2000Zone(
            SelectedPointSourceCrs.Epsg, _selectedPointsForCrsChange);
        if (check.IsMismatch && check.SuggestedCrs is not null)
        {
            PointSuggestedCrs = CoordinateReferenceCatalog.FindCrs(check.SuggestedCrs.Code);
            PointCrsHintMessage = LocalizationService.Translate(check.Message) + " " +
                                  LocalizationService.Translate("Zastosuj sugerowaną strefę, aby poprawić etykietę.");
            return;
        }

        // Also compare against auto-detect when source is not a 2000 zone.
        CrsAutoDetectService.DetectionResult detection =
            CrsAutoDetectService.DetectFromSurveyPoints(_selectedPointsForCrsChange);
        if (detection.SuggestedCrs is not null &&
            detection.SuggestedCrs.Epsg != SelectedPointSourceCrs.Epsg &&
            detection.Confidence >= 0.6)
        {
            PointSuggestedCrs = CoordinateReferenceCatalog.FindCrs(detection.SuggestedCrs.Code);
            PointCrsHintMessage = LocalizationService.Translate(detection.Summary);
            return;
        }

        if (!check.IsMismatch && check.DetectedZone is not null)
        {
            PointSuggestedCrs = null;
            PointCrsHintMessage = LocalizationService.Translate(check.Message);
            return;
        }

        PointSuggestedCrs = null;
        PointCrsHintMessage = "";
    }

    private void UpdatePointCrsSelection(SurveyPoint point, bool isSelected)
    {
        UpdatePointSelection(_selectedPointsForCrsChange, point, isSelected);
        OnPropertyChanged(nameof(IsChangePointCrsButtonVisible));
        OnPropertyChanged(nameof(CanApplyPointCrsChange));
    }
}
