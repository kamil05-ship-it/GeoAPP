using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel
{
    private static readonly string[] TraverseKindKeys =
    [
        "Bez nawiązania",
        "Jednostronnie nawiązany",
        "Dwustronnie nawiązany",
        "Wiszący"
    ];

    private bool _isTraverseWindowOpen;
    public bool IsTraverseWindowOpen
    {
        get => _isTraverseWindowOpen;
        private set
        {
            if (!SetProperty(ref _isTraverseWindowOpen, value)) return;
            NotifyTraverseWindowState();
        }
    }

    public bool IsTraverseWindowVisible => IsTraverseWindowOpen && !IsTraverseWindowMinimized;
    public bool IsTraverseTaskbarVisible => IsTraverseWindowOpen && IsTraverseWindowMinimized;

    private bool _isTraverseWindowMinimized;
    public bool IsTraverseWindowMinimized
    {
        get => _isTraverseWindowMinimized;
        set
        {
            if (!SetProperty(ref _isTraverseWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsTraverseWindowVisible));
            OnPropertyChanged(nameof(IsTraverseTaskbarVisible));
        }
    }

    private bool _isTraverseWindowMaximized;
    public bool IsTraverseWindowMaximized
    {
        get => _isTraverseWindowMaximized;
        set
        {
            if (!SetProperty(ref _isTraverseWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsTraverseResizeGripVisible));
        }
    }

    public bool IsTraverseResizeGripVisible => !IsTraverseWindowMaximized;

    public string TraverseWindowTitle => LocalizationService.Translate("Ciąg poligonowy");

    public IReadOnlyList<string> TraverseKindOptions =>
        TraverseKindKeys.Select(LocalizationService.Translate).ToArray();

    private string _selectedTraverseKind = TraverseKindKeys[1];
    public string SelectedTraverseKind
    {
        get => LocalizationService.Translate(_selectedTraverseKind);
        set
        {
            string key = TraverseKindKeys.FirstOrDefault(kind =>
                kind == value || LocalizationService.Translate(kind) == value) ?? TraverseKindKeys[1];
            if (!SetProperty(ref _selectedTraverseKind, key)) return;
            NotifyTraverseKindVisibility();
            RefreshTraverseStationRoles();
            RecalculateTraversePreview();
        }
    }

    public bool IsTraverseFreeKind => _selectedTraverseKind == TraverseKindKeys[0];
    public bool IsTraverseStartConnectionVisible =>
        _selectedTraverseKind is not null &&
        (_selectedTraverseKind == TraverseKindKeys[1] ||
         _selectedTraverseKind == TraverseKindKeys[2] ||
         _selectedTraverseKind == TraverseKindKeys[3]);
    public bool IsTraverseEndConnectionVisible => _selectedTraverseKind == TraverseKindKeys[2];
    public bool IsTraverseFreeStartVisible => IsTraverseFreeKind;

    public IReadOnlyList<string> TraverseAngleUnits =>
        IntersectionAngleUnitKeys.Select(LocalizationService.Translate).ToArray();

    private string _selectedTraverseAngleUnit = IntersectionAngleUnitKeys[0];
    public string SelectedTraverseAngleUnit
    {
        get => LocalizationService.Translate(_selectedTraverseAngleUnit);
        set
        {
            string key = IntersectionAngleUnitKeys.FirstOrDefault(unit =>
                unit == value || LocalizationService.Translate(unit) == value) ?? IntersectionAngleUnitKeys[0];
            if (!SetProperty(ref _selectedTraverseAngleUnit, key)) return;
            RecalculateTraversePreview();
        }
    }

    public string[] TraversePointChoices => Points.Select(point => point.Number).ToArray();

    // --- Nawiązanie początkowe ---
    private string? _traverseStartOrientationPoint;
    public string? TraverseStartOrientationPoint
    {
        get => _traverseStartOrientationPoint;
        set
        {
            if (!SetProperty(ref _traverseStartOrientationPoint, value)) return;
            ApplyTraversePointCoordinates(value, isStartOrientation: true);
            RecalculateTraversePreview();
        }
    }

    private string _traverseStartOrientationX = "";
    public string TraverseStartOrientationX
    {
        get => _traverseStartOrientationX;
        set { if (SetProperty(ref _traverseStartOrientationX, value)) RecalculateTraversePreview(); }
    }

    private string _traverseStartOrientationY = "";
    public string TraverseStartOrientationY
    {
        get => _traverseStartOrientationY;
        set { if (SetProperty(ref _traverseStartOrientationY, value)) RecalculateTraversePreview(); }
    }

    private string? _traverseStartPoint;
    public string? TraverseStartPoint
    {
        get => _traverseStartPoint;
        set
        {
            if (!SetProperty(ref _traverseStartPoint, value)) return;
            ApplyTraversePointCoordinates(value, isStartPoint: true);
            SyncFirstStationNumberFromStart();
            RecalculateTraversePreview();
        }
    }

    private string _traverseStartX = "";
    public string TraverseStartX
    {
        get => _traverseStartX;
        set { if (SetProperty(ref _traverseStartX, value)) RecalculateTraversePreview(); }
    }

    private string _traverseStartY = "";
    public string TraverseStartY
    {
        get => _traverseStartY;
        set { if (SetProperty(ref _traverseStartY, value)) RecalculateTraversePreview(); }
    }

    // --- Start swobodny (bez nawiązania) ---
    private string _traverseFreeStartNumber = "";
    public string TraverseFreeStartNumber
    {
        get => _traverseFreeStartNumber;
        set
        {
            if (!SetProperty(ref _traverseFreeStartNumber, value)) return;
            SyncFirstStationNumberFromFreeStart();
        }
    }

    private string _traverseFreeStartX = "";
    public string TraverseFreeStartX
    {
        get => _traverseFreeStartX;
        set { if (SetProperty(ref _traverseFreeStartX, value)) RecalculateTraversePreview(); }
    }

    private string _traverseFreeStartY = "";
    public string TraverseFreeStartY
    {
        get => _traverseFreeStartY;
        set { if (SetProperty(ref _traverseFreeStartY, value)) RecalculateTraversePreview(); }
    }

    private string _traverseInitialAzimuth = "";
    public string TraverseInitialAzimuth
    {
        get => _traverseInitialAzimuth;
        set { if (SetProperty(ref _traverseInitialAzimuth, value)) RecalculateTraversePreview(); }
    }

    // --- Nawiązanie końcowe ---
    private string? _traverseEndPoint;
    public string? TraverseEndPoint
    {
        get => _traverseEndPoint;
        set
        {
            if (!SetProperty(ref _traverseEndPoint, value)) return;
            ApplyTraversePointCoordinates(value, isEndPoint: true);
            SyncLastStationNumberFromEnd();
            RecalculateTraversePreview();
        }
    }

    private string _traverseEndX = "";
    public string TraverseEndX
    {
        get => _traverseEndX;
        set { if (SetProperty(ref _traverseEndX, value)) RecalculateTraversePreview(); }
    }

    private string _traverseEndY = "";
    public string TraverseEndY
    {
        get => _traverseEndY;
        set { if (SetProperty(ref _traverseEndY, value)) RecalculateTraversePreview(); }
    }

    private string? _traverseEndOrientationPoint;
    public string? TraverseEndOrientationPoint
    {
        get => _traverseEndOrientationPoint;
        set
        {
            if (!SetProperty(ref _traverseEndOrientationPoint, value)) return;
            ApplyTraversePointCoordinates(value, isEndOrientation: true);
            RecalculateTraversePreview();
        }
    }

    private string _traverseEndOrientationX = "";
    public string TraverseEndOrientationX
    {
        get => _traverseEndOrientationX;
        set { if (SetProperty(ref _traverseEndOrientationX, value)) RecalculateTraversePreview(); }
    }

    private string _traverseEndOrientationY = "";
    public string TraverseEndOrientationY
    {
        get => _traverseEndOrientationY;
        set { if (SetProperty(ref _traverseEndOrientationY, value)) RecalculateTraversePreview(); }
    }

    public ObservableCollection<TraverseStationRow> TraverseStations { get; } = [];

    private string _traverseStatus = "";
    public string TraverseStatus
    {
        get => _traverseStatus;
        private set => SetProperty(ref _traverseStatus, value);
    }

    private bool _canSaveTraversePoints;
    public bool CanSaveTraversePoints
    {
        get => _canSaveTraversePoints;
        private set => SetProperty(ref _canSaveTraversePoints, value);
    }

    /// <summary>Ostatnie domknięcie kątowe z podglądu ciągu (radiany), jeśli dostępne.</summary>
    internal double? LastTraverseAngularMisclosureRadians { get; private set; }

    /// <summary>Ostatnie domknięcie liniowe z podglądu ciągu (metry), jeśli dostępne.</summary>
    internal double? LastTraverseLinearMisclosureMeters { get; private set; }

    /// <summary>Suma długości boków ostatniego udanego obliczenia ciągu.</summary>
    internal double LastTraversePerimeterMeters { get; private set; }

    /// <summary>Liczba kątów w ostatnim udanym obliczeniu ciągu.</summary>
    internal int LastTraverseAngleCount { get; private set; }

    private void NotifyTraverseWindowState()
    {
        OnPropertyChanged(nameof(IsTraverseWindowVisible));
        OnPropertyChanged(nameof(IsTraverseTaskbarVisible));
    }

    private void NotifyTraverseKindVisibility()
    {
        OnPropertyChanged(nameof(IsTraverseFreeKind));
        OnPropertyChanged(nameof(IsTraverseStartConnectionVisible));
        OnPropertyChanged(nameof(IsTraverseEndConnectionVisible));
        OnPropertyChanged(nameof(IsTraverseFreeStartVisible));
    }

    public void OpenTraverseWindow()
    {
        ResetTraverseForm();
        IsTraverseWindowMinimized = false;
        IsTraverseWindowMaximized = false;
        IsTraverseWindowOpen = true;
        OnPropertyChanged(nameof(TraversePointChoices));
        RecalculateTraversePreview();
    }

    public void CloseTraverseWindow()
    {
        IsTraverseWindowOpen = false;
        IsTraverseWindowMinimized = false;
        IsTraverseWindowMaximized = false;
        TraverseStatus = "";
        CanSaveTraversePoints = false;
    }

    public void MinimizeTraverseWindow()
    {
        if (!IsTraverseWindowOpen) return;
        IsTraverseWindowMinimized = true;
        IsTraverseWindowMaximized = false;
    }

    public void RestoreTraverseWindow()
    {
        if (!IsTraverseWindowOpen) return;
        IsTraverseWindowMinimized = false;
    }

    public void RefreshTraverseLocalization()
    {
        OnPropertyChanged(nameof(TraverseWindowTitle));
        OnPropertyChanged(nameof(TraverseKindOptions));
        OnPropertyChanged(nameof(SelectedTraverseKind));
        OnPropertyChanged(nameof(TraverseAngleUnits));
        OnPropertyChanged(nameof(SelectedTraverseAngleUnit));
        OnPropertyChanged(nameof(TraversePointChoices));
        RefreshTraverseStationRoles();
        foreach (TraverseStationRow row in TraverseStations)
        {
            if (!string.IsNullOrWhiteSpace(row.ComputedX))
                row.ComputedX = LocalizationService.FormatCoordinate(row.ComputedX);
            if (!string.IsNullOrWhiteSpace(row.ComputedY))
                row.ComputedY = LocalizationService.FormatCoordinate(row.ComputedY);
        }
    }

    public void AddTraverseStation()
    {
        var row = CreateStationRow();
        TraverseStations.Add(row);
        RefreshTraverseStationRoles();
        RecalculateTraversePreview();
    }

    public void RemoveTraverseStation(TraverseStationRow? row)
    {
        if (row is null) return;
        if (TraverseStations.Count <= 2) return;
        TraverseStations.Remove(row);
        RefreshTraverseStationRoles();
        RecalculateTraversePreview();
    }

    public void SaveTraversePoints()
    {
        if (!CanSaveTraversePoints)
        {
            TraverseStatus = LocalizationService.Translate(
                "Najpierw popraw dane wejściowe — brak poprawnego wyniku.");
            return;
        }

        var toAdd = new List<SurveyPoint>();
        foreach (TraverseStationRow row in TraverseStations)
        {
            if (row.IsConnectionPoint) continue;
            if (string.IsNullOrWhiteSpace(row.Number))
            {
                TraverseStatus = LocalizationService.Translate("Każdy punkt ciągu musi mieć numer.");
                return;
            }

            if (Points.Any(point => string.Equals(point.Number, row.Number.Trim(), StringComparison.Ordinal)) ||
                toAdd.Any(point => string.Equals(point.Number, row.Number.Trim(), StringComparison.Ordinal)))
            {
                TraverseStatus = LocalizationService.TranslateFormat(
                    "Numer {0} jest już używany w projekcie. Wybierz inny numer.",
                    row.Number.Trim());
                return;
            }

            if (!TryNormalizeCoordinate(row.ComputedX, out string normalizedX) ||
                !TryNormalizeCoordinate(row.ComputedY, out string normalizedY))
            {
                TraverseStatus = LocalizationService.Translate("Wynikowe współrzędne są nieprawidłowe.");
                return;
            }

            toAdd.Add(new SurveyPoint(row.Number.Trim(), normalizedX, normalizedY, "", "CIAG"));
        }

        if (toAdd.Count == 0)
        {
            TraverseStatus = LocalizationService.Translate(
                "Brak nowych punktów do dodania (same punkty nawiązania).");
            return;
        }

        foreach (SurveyPoint point in toAdd)
            Points.Add(point);

        if (!SavePoints(CreateOperationHistoryEntry(
                "Ciąg poligonowy",
                $"Dodano {toAdd.Count} pkt z ciągu ({_selectedTraverseKind}).",
                new
                {
                    Kind = _selectedTraverseKind,
                    Points = toAdd
                })))
        {
            foreach (SurveyPoint point in toAdd)
                Points.Remove(point);
            return;
        }

        CloseTraverseWindow();
        IsPointListOpen = true;
        IsPointListMinimized = false;
        PointStatus = LocalizationService.TranslateFormat(
            "Dodano {0} punktów z ciągu poligonowego.", toAdd.Count.ToString(CultureInfo.InvariantCulture));
    }

    private void ResetTraverseForm()
    {
        _selectedTraverseKind = TraverseKindKeys[1];
        OnPropertyChanged(nameof(SelectedTraverseKind));
        NotifyTraverseKindVisibility();

        _selectedTraverseAngleUnit = IntersectionAngleUnitKeys[0];
        OnPropertyChanged(nameof(SelectedTraverseAngleUnit));

        _traverseStartOrientationPoint = null;
        _traverseStartPoint = null;
        _traverseEndPoint = null;
        _traverseEndOrientationPoint = null;
        OnPropertyChanged(nameof(TraverseStartOrientationPoint));
        OnPropertyChanged(nameof(TraverseStartPoint));
        OnPropertyChanged(nameof(TraverseEndPoint));
        OnPropertyChanged(nameof(TraverseEndOrientationPoint));

        TraverseStartOrientationX = "";
        TraverseStartOrientationY = "";
        TraverseStartX = "";
        TraverseStartY = "";
        TraverseFreeStartNumber = "";
        TraverseFreeStartX = "";
        TraverseFreeStartY = "";
        TraverseInitialAzimuth = "";
        TraverseEndX = "";
        TraverseEndY = "";
        TraverseEndOrientationX = "";
        TraverseEndOrientationY = "";
        TraverseStatus = "";
        CanSaveTraversePoints = false;

        foreach (TraverseStationRow row in TraverseStations.ToList())
            UnhookStation(row);
        TraverseStations.Clear();
        TraverseStations.Add(CreateStationRow());
        TraverseStations.Add(CreateStationRow());
        RefreshTraverseStationRoles();
    }

    private TraverseStationRow CreateStationRow()
    {
        var row = new TraverseStationRow();
        row.PropertyChanged += OnTraverseStationPropertyChanged;
        return row;
    }

    private void UnhookStation(TraverseStationRow row) =>
        row.PropertyChanged -= OnTraverseStationPropertyChanged;

    private void OnTraverseStationPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TraverseStationRow.Number)
            or nameof(TraverseStationRow.Angle)
            or nameof(TraverseStationRow.Distance))
        {
            RecalculateTraversePreview();
        }
    }

    private void RefreshTraverseStationRoles()
    {
        for (int i = 0; i < TraverseStations.Count; i++)
        {
            TraverseStationRow row = TraverseStations[i];
            bool isStart = i == 0 && IsTraverseStartConnectionVisible;
            bool isEnd = i == TraverseStations.Count - 1 && IsTraverseEndConnectionVisible;
            bool isFreeStart = i == 0 && IsTraverseFreeStartVisible;

            row.IsConnectionPoint = isStart || isEnd;
            if (isStart)
                row.RoleLabel = LocalizationService.Translate("Nawiązanie początkowe");
            else if (isEnd)
                row.RoleLabel = LocalizationService.Translate("Nawiązanie końcowe");
            else if (isFreeStart)
                row.RoleLabel = LocalizationService.Translate("Punkt startowy");
            else
                row.RoleLabel = "";
        }
    }

    private void SyncFirstStationNumberFromStart()
    {
        if (TraverseStations.Count == 0) return;
        if (!string.IsNullOrWhiteSpace(TraverseStartPoint))
            TraverseStations[0].Number = TraverseStartPoint;
    }

    private void SyncFirstStationNumberFromFreeStart()
    {
        if (TraverseStations.Count == 0) return;
        if (!string.IsNullOrWhiteSpace(TraverseFreeStartNumber))
            TraverseStations[0].Number = TraverseFreeStartNumber;
    }

    private void SyncLastStationNumberFromEnd()
    {
        if (TraverseStations.Count == 0) return;
        if (!string.IsNullOrWhiteSpace(TraverseEndPoint))
            TraverseStations[^1].Number = TraverseEndPoint;
    }

    private void ApplyTraversePointCoordinates(
        string? pointNumber,
        bool isStartOrientation = false,
        bool isStartPoint = false,
        bool isEndPoint = false,
        bool isEndOrientation = false)
    {
        if (string.IsNullOrWhiteSpace(pointNumber)) return;
        SurveyPoint? point = Points.FirstOrDefault(candidate =>
            string.Equals(candidate.Number, pointNumber, StringComparison.Ordinal));
        if (point is null) return;

        string x = LocalizationService.FormatCoordinate(point.X);
        string y = LocalizationService.FormatCoordinate(point.Y);

        if (isStartOrientation)
        {
            TraverseStartOrientationX = x;
            TraverseStartOrientationY = y;
        }
        else if (isStartPoint)
        {
            TraverseStartX = x;
            TraverseStartY = y;
        }
        else if (isEndPoint)
        {
            TraverseEndX = x;
            TraverseEndY = y;
        }
        else if (isEndOrientation)
        {
            TraverseEndOrientationX = x;
            TraverseEndOrientationY = y;
        }
    }

    private void RecalculateTraversePreview()
    {
        if (!IsTraverseWindowOpen) return;

        try
        {
            TraverseCalculator.TraverseKind kind = _selectedTraverseKind switch
            {
                "Bez nawiązania" => TraverseCalculator.TraverseKind.BezNawiazania,
                "Jednostronnie nawiązany" => TraverseCalculator.TraverseKind.Jednostronnie,
                "Dwustronnie nawiązany" => TraverseCalculator.TraverseKind.Dwustronnie,
                "Wiszący" => TraverseCalculator.TraverseKind.Wiszacy,
                _ => TraverseCalculator.TraverseKind.Jednostronnie
            };

            if (TraverseStations.Count < 2)
            {
                ClearTraversePreview(LocalizationService.Translate(
                    "Dodaj co najmniej dwa punkty ciągu (start i kolejny)."));
                return;
            }

            bool useGons = _selectedTraverseAngleUnit == "Gony";
            double startX, startY, initialAzimuth;

            if (kind == TraverseCalculator.TraverseKind.BezNawiazania)
            {
                if (!TryReadCoordinate(TraverseFreeStartX, out startX) ||
                    !TryReadCoordinate(TraverseFreeStartY, out startY))
                {
                    ClearTraversePreview(LocalizationService.Translate(
                        "Podaj współrzędne punktu startowego ciągu."));
                    return;
                }

                if (!TryReadCoordinate(TraverseInitialAzimuth, out double azValue))
                {
                    ClearTraversePreview(LocalizationService.Translate(
                        "Podaj azymut początkowy pierwszego boku."));
                    return;
                }

                initialAzimuth = IntersectionCalculator.ToRadians(azValue, useGons);

                if (string.IsNullOrWhiteSpace(TraverseStations[0].Number) &&
                    !string.IsNullOrWhiteSpace(TraverseFreeStartNumber))
                    TraverseStations[0].Number = TraverseFreeStartNumber;
            }
            else
            {
                if (!TryReadCoordinate(TraverseStartOrientationX, out double ox) ||
                    !TryReadCoordinate(TraverseStartOrientationY, out double oy) ||
                    !TryReadCoordinate(TraverseStartX, out startX) ||
                    !TryReadCoordinate(TraverseStartY, out startY))
                {
                    ClearTraversePreview(LocalizationService.Translate(
                        "Uzupełnij nawiązanie początkowe: punkt orientujący i punkt początkowy (X/Y)."));
                    return;
                }

                initialAzimuth = TraverseCalculator.AzimuthBetween(ox, oy, startX, startY);

                if (string.IsNullOrWhiteSpace(TraverseStations[0].Number) &&
                    !string.IsNullOrWhiteSpace(TraverseStartPoint))
                    TraverseStations[0].Number = TraverseStartPoint;
            }

            double? endX = null, endY = null, endOrientAz = null;
            if (kind == TraverseCalculator.TraverseKind.Dwustronnie)
            {
                if (!TryReadCoordinate(TraverseEndX, out double ex) ||
                    !TryReadCoordinate(TraverseEndY, out double ey))
                {
                    ClearTraversePreview(LocalizationService.Translate(
                        "Uzupełnij nawiązanie końcowe: punkt końcowy (X/Y)."));
                    return;
                }

                endX = ex;
                endY = ey;

                if (string.IsNullOrWhiteSpace(TraverseStations[^1].Number) &&
                    !string.IsNullOrWhiteSpace(TraverseEndPoint))
                    TraverseStations[^1].Number = TraverseEndPoint;

                if (TryReadCoordinate(TraverseEndOrientationX, out double eox) &&
                    TryReadCoordinate(TraverseEndOrientationY, out double eoy))
                {
                    endOrientAz = TraverseCalculator.AzimuthBetween(ex, ey, eox, eoy);
                }
            }

            var inputs = new List<TraverseCalculator.StationInput>(TraverseStations.Count);
            for (int i = 0; i < TraverseStations.Count; i++)
            {
                TraverseStationRow row = TraverseStations[i];
                if (string.IsNullOrWhiteSpace(row.Number))
                {
                    ClearTraversePreview(LocalizationService.Translate(
                        "Każdy wiersz ciągu musi mieć numer punktu."));
                    return;
                }

                double? angleRad = null;
                double? distance = null;
                bool isLast = i == TraverseStations.Count - 1;

                if (!isLast)
                {
                    if (kind == TraverseCalculator.TraverseKind.BezNawiazania && i == 0)
                    {
                        // kąt na starcie niepotrzebny — azymut dany
                    }
                    else if (TryReadCoordinate(row.Angle, out double angleValue))
                    {
                        angleRad = IntersectionCalculator.ToRadians(angleValue, useGons);
                    }

                    if (TryReadCoordinate(row.Distance, out double distValue))
                        distance = distValue;
                }

                inputs.Add(new TraverseCalculator.StationInput(row.Number.Trim(), angleRad, distance));
            }

            TraverseCalculator.Result result = TraverseCalculator.Calculate(
                kind, inputs, startX, startY, initialAzimuth, endX, endY, endOrientAz);

            for (int i = 0; i < TraverseStations.Count && i < result.Stations.Count; i++)
            {
                TraverseStations[i].ComputedX = FormatTraverseCoordinate(result.Stations[i].X);
                TraverseStations[i].ComputedY = FormatTraverseCoordinate(result.Stations[i].Y);
            }

            CanSaveTraversePoints = TraverseStations.Any(row => !row.IsConnectionPoint &&
                !string.IsNullOrWhiteSpace(row.ComputedX));
            TraverseStatus = LocalizationService.Translate(result.Summary);
            if (result.LinearMisclosureMeters is double fl)
            {
                TraverseStatus = LocalizationService.Translate(result.Summary) +
                    LocalizationService.TranslateFormat(
                        "  ΔX = {0} m, ΔY = {1} m",
                        FormatTraverseCoordinate(result.LinearMisclosureX ?? 0),
                        FormatTraverseCoordinate(result.LinearMisclosureY ?? 0));
            }

            LastTraverseAngularMisclosureRadians = result.AngularMisclosureRadians;
            LastTraverseLinearMisclosureMeters = result.LinearMisclosureMeters;
            LastTraversePerimeterMeters = inputs
                .Where(s => s.DistanceMeters is double)
                .Sum(s => s.DistanceMeters!.Value);
            LastTraverseAngleCount = inputs.Count(s => s.AngleRadians is double);

            SyncNetworkPointsFromTraverse();
            ValidateObservationConsistency();
            RefreshAdjustmentReadiness();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            ClearTraversePreview(ex.Message);
        }
    }

    /// <summary>Punkty ciągu z przybliżonymi współrzędnymi (do obserwacji / wyrównania).</summary>
    public IReadOnlyList<NetworkPointRow> GetTraverseNetworkSnapshot()
    {
        var list = new List<NetworkPointRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void TryAdd(string? number, string xText, string yText, bool isFixed)
        {
            if (string.IsNullOrWhiteSpace(number)) return;
            string key = number.Trim();
            if (!seen.Add(key)) return;
            if (!TryReadCoordinate(xText, out _) || !TryReadCoordinate(yText, out _)) return;
            list.Add(new NetworkPointRow
            {
                Number = key,
                ApproxX = xText,
                ApproxY = yText,
                IsFixed = isFixed,
                Source = "ciąg"
            });
        }

        // Punkty orientujące nawiązania — stałe, jeśli podane (potrzebne do kątów na starcie/końcu).
        if (IsTraverseStartConnectionVisible)
            TryAdd(TraverseStartOrientationPoint, TraverseStartOrientationX, TraverseStartOrientationY, isFixed: true);
        if (IsTraverseEndConnectionVisible)
            TryAdd(TraverseEndOrientationPoint, TraverseEndOrientationX, TraverseEndOrientationY, isFixed: true);

        bool firstTraversePoint = true;
        foreach (TraverseStationRow station in TraverseStations)
        {
            bool isFixed = station.IsConnectionPoint ||
                           (IsTraverseFreeStartVisible && firstTraversePoint);
            TryAdd(station.Number, station.ComputedX, station.ComputedY, isFixed);
            firstTraversePoint = false;
        }

        return list;
    }

    public string[] TraverseStationNumbers =>
        TraverseStations
            .Select(s => s.Number?.Trim() ?? "")
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private void ClearTraversePreview(string message)
    {
        foreach (TraverseStationRow row in TraverseStations)
        {
            if (!row.IsConnectionPoint)
            {
                row.ComputedX = "";
                row.ComputedY = "";
            }
        }

        // Dla punktów nawiązania i tak pokaż znane współrzędne.
        if (IsTraverseStartConnectionVisible && TraverseStations.Count > 0 &&
            TryReadCoordinate(TraverseStartX, out double sx) &&
            TryReadCoordinate(TraverseStartY, out double sy))
        {
            TraverseStations[0].ComputedX = FormatTraverseCoordinate(sx);
            TraverseStations[0].ComputedY = FormatTraverseCoordinate(sy);
        }

        if (IsTraverseFreeStartVisible && TraverseStations.Count > 0 &&
            TryReadCoordinate(TraverseFreeStartX, out double fx) &&
            TryReadCoordinate(TraverseFreeStartY, out double fy))
        {
            TraverseStations[0].ComputedX = FormatTraverseCoordinate(fx);
            TraverseStations[0].ComputedY = FormatTraverseCoordinate(fy);
        }

        if (IsTraverseEndConnectionVisible && TraverseStations.Count > 0 &&
            TryReadCoordinate(TraverseEndX, out double ex) &&
            TryReadCoordinate(TraverseEndY, out double ey))
        {
            TraverseStations[^1].ComputedX = FormatTraverseCoordinate(ex);
            TraverseStations[^1].ComputedY = FormatTraverseCoordinate(ey);
        }

        CanSaveTraversePoints = false;
        LastTraverseAngularMisclosureRadians = null;
        LastTraverseLinearMisclosureMeters = null;
        LastTraversePerimeterMeters = 0;
        LastTraverseAngleCount = 0;
        TraverseStatus = message;
    }

    private static string FormatTraverseCoordinate(double value) =>
        LocalizationService.FormatCoordinate(value.ToString("R", CultureInfo.InvariantCulture));
}
