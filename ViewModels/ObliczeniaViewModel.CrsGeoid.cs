using System;
using System.Collections.Generic;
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
        set => SetProperty(ref _selectedImportSourceCrs, value ?? CoordinateReferenceCatalog.DefaultCrs);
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
        set => SetProperty(ref _selectedImportHeightSystem, value ?? CoordinateReferenceCatalog.DefaultHeightSystem);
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

    private HeightSystemOption _selectedPointHeightSystem = CoordinateReferenceCatalog.DefaultHeightSystem;
    public HeightSystemOption SelectedPointHeightSystem
    {
        get => _selectedPointHeightSystem;
        set
        {
            if (!SetProperty(ref _selectedPointHeightSystem, value ?? CoordinateReferenceCatalog.DefaultHeightSystem))
                return;
            OnPropertyChanged(nameof(CanApplyPointCrsChange));
        }
    }

    private string _pointCrsChangeValidationMessage = "";
    public string PointCrsChangeValidationMessage
    {
        get => _pointCrsChangeValidationMessage;
        private set => SetProperty(ref _pointCrsChangeValidationMessage, value);
    }

    public string PointCrsChangePreviewLabel
    {
        get
        {
            if (_selectedPointsForCrsChange.Count == 0)
                return LocalizationService.Translate("Zaznacz punkty, aby zmienić układ / geoidę.");

            if (ConvertSelectedPointCoordinates &&
                SelectedPointSourceCrs.Epsg != SelectedPointTargetCrs.Epsg)
            {
                return LocalizationService.TranslateFormat(
                    "Przeliczenie X/Y: {0} → {1}; układ wysokości: {2}.",
                    SelectedPointSourceCrs.DisplayName,
                    SelectedPointTargetCrs.DisplayName,
                    SelectedPointHeightSystem.DisplayName);
            }

            return LocalizationService.TranslateFormat(
                "Bez przeliczenia X/Y — zapis układu {0}, układ wysokości: {1}.",
                SelectedPointTargetCrs.DisplayName,
                SelectedPointHeightSystem.DisplayName);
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
        SelectedImportHeightSystem = CoordinateReferenceCatalog.DefaultHeightSystem;
    }

    public void StartPointCrsChangeMode() => StartPointSelectionMode("crs");

    public void OpenPointCrsChangeDialog()
    {
        if (_selectedPointsForCrsChange.Count == 0) return;

        SurveyPoint first = _pointSelectionOrder.First(point => _selectedPointsForCrsChange.Contains(point));
        SelectedPointSourceCrs = CoordinateReferenceCatalog.FindCrs(first.CrsCode);
        SelectedPointTargetCrs = SelectedPointSourceCrs;
        SelectedPointHeightSystem = CoordinateReferenceCatalog.FindHeightSystem(first.HeightSystem);
        ConvertSelectedPointCoordinates = true;
        PointCrsChangeValidationMessage = "";
        IsPointCrsChangeMode = false;
        IsPointCrsChangeDialogOpen = true;
        OnPropertyChanged(nameof(PointCrsChangePreviewLabel));
        OnPropertyChanged(nameof(CanApplyPointCrsChange));
    }

    public void ClosePointCrsChangeDialog()
    {
        IsPointCrsChangeDialogOpen = false;
        ClearSelectionSet(_selectedPointsForCrsChange);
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
        bool convert = ConvertSelectedPointCoordinates &&
                       SelectedPointSourceCrs.Epsg != SelectedPointTargetCrs.Epsg;

        foreach (SurveyPoint point in selected)
        {
            if (!TryTransformSurveyPoint(
                    point,
                    SelectedPointSourceCrs.Epsg,
                    SelectedPointTargetCrs.Epsg,
                    convert,
                    targetCrsCode,
                    heightSystem,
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
                (convert
                    ? $" ({SelectedPointSourceCrs.Code} → {SelectedPointTargetCrs.Code})."
                    : $" (układ: {targetCrsCode}, H: {heightSystem})."),
                new
                {
                    Count = selected.Length,
                    SourceCrs = SelectedPointSourceCrs.Code,
                    TargetCrs = targetCrsCode,
                    HeightSystem = heightSystem,
                    Converted = convert,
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
        var prepared = new SurveyPoint[sourcePoints.Count];
        bool convert = CanConvertImportCoordinates;
        int sourceEpsg = SelectedImportSourceCrs.Epsg;
        int targetEpsg = SelectedImportTargetCrs.Epsg;
        string targetCrsCode = convert ? SelectedImportTargetCrs.Code : SelectedImportSourceCrs.Code;
        string heightSystem = SelectedImportHeightSystem.Code;

        for (int index = 0; index < sourcePoints.Count; index++)
        {
            SurveyPoint source = sourcePoints[index];
            if (!TryTransformSurveyPoint(
                    source,
                    sourceEpsg,
                    targetEpsg,
                    convert,
                    targetCrsCode,
                    heightSystem,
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
        string heightSystem,
        out SurveyPoint updated,
        out string error)
    {
        updated = point;
        error = "";

        if (!convertCoordinates || sourceEpsg == targetEpsg)
        {
            updated = point with
            {
                CrsCode = targetCrsCode,
                HeightSystem = heightSystem
            };
            return true;
        }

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
            updated = point with
            {
                X = LocalizationService.NormalizeCoordinate(formattedX),
                Y = LocalizationService.NormalizeCoordinate(formattedY),
                CrsCode = targetCrsCode,
                HeightSystem = heightSystem
            };
            return true;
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

    private void UpdatePointCrsSelection(SurveyPoint point, bool isSelected)
    {
        UpdatePointSelection(_selectedPointsForCrsChange, point, isSelected);
        OnPropertyChanged(nameof(IsChangePointCrsButtonVisible));
        OnPropertyChanged(nameof(CanApplyPointCrsChange));
    }
}
