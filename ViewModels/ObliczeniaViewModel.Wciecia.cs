using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel
{
    public enum IntersectionDialogKind
    {
        None,
        Distance,
        Angular,
        DistanceAngle
    }

    private static readonly string[] IntersectionSideKeys = ["Lewa (względem A→B)", "Prawa (względem A→B)"];
    private static readonly string[] IntersectionAngleUnitKeys = ["Gony", "Stopnie"];
    private static readonly string[] DistanceAngleDistanceFromKeys = ["Odległość od A", "Odległość od B"];
    private static readonly string[] DistanceAngleAngleAtKeys = ["Kąt przy A", "Kąt przy B"];

    private IntersectionDialogKind _openIntersectionDialog = IntersectionDialogKind.None;
    public IntersectionDialogKind OpenIntersectionDialog
    {
        get => _openIntersectionDialog;
        private set
        {
            if (!SetProperty(ref _openIntersectionDialog, value)) return;
            NotifyIntersectionWindowState();
            OnPropertyChanged(nameof(IntersectionDialogTitle));
        }
    }

    public bool IsDistanceIntersectionOpen => OpenIntersectionDialog == IntersectionDialogKind.Distance;
    public bool IsAngularIntersectionOpen => OpenIntersectionDialog == IntersectionDialogKind.Angular;
    public bool IsDistanceAngleIntersectionOpen => OpenIntersectionDialog == IntersectionDialogKind.DistanceAngle;

    public bool IsDistanceIntersectionWindowVisible =>
        IsDistanceIntersectionOpen && !IsDistanceIntersectionMinimized;
    public bool IsAngularIntersectionWindowVisible =>
        IsAngularIntersectionOpen && !IsAngularIntersectionMinimized;
    public bool IsDistanceAngleIntersectionWindowVisible =>
        IsDistanceAngleIntersectionOpen && !IsDistanceAngleIntersectionMinimized;

    public bool IsDistanceIntersectionTaskbarVisible =>
        IsDistanceIntersectionOpen && IsDistanceIntersectionMinimized;
    public bool IsAngularIntersectionTaskbarVisible =>
        IsAngularIntersectionOpen && IsAngularIntersectionMinimized;
    public bool IsDistanceAngleIntersectionTaskbarVisible =>
        IsDistanceAngleIntersectionOpen && IsDistanceAngleIntersectionMinimized;

    private bool _isDistanceIntersectionMinimized;
    public bool IsDistanceIntersectionMinimized
    {
        get => _isDistanceIntersectionMinimized;
        set
        {
            if (!SetProperty(ref _isDistanceIntersectionMinimized, value)) return;
            OnPropertyChanged(nameof(IsDistanceIntersectionWindowVisible));
            OnPropertyChanged(nameof(IsDistanceIntersectionTaskbarVisible));
        }
    }

    private bool _isAngularIntersectionMinimized;
    public bool IsAngularIntersectionMinimized
    {
        get => _isAngularIntersectionMinimized;
        set
        {
            if (!SetProperty(ref _isAngularIntersectionMinimized, value)) return;
            OnPropertyChanged(nameof(IsAngularIntersectionWindowVisible));
            OnPropertyChanged(nameof(IsAngularIntersectionTaskbarVisible));
        }
    }

    private bool _isDistanceAngleIntersectionMinimized;
    public bool IsDistanceAngleIntersectionMinimized
    {
        get => _isDistanceAngleIntersectionMinimized;
        set
        {
            if (!SetProperty(ref _isDistanceAngleIntersectionMinimized, value)) return;
            OnPropertyChanged(nameof(IsDistanceAngleIntersectionWindowVisible));
            OnPropertyChanged(nameof(IsDistanceAngleIntersectionTaskbarVisible));
        }
    }

    private bool _isDistanceIntersectionMaximized;
    public bool IsDistanceIntersectionMaximized
    {
        get => _isDistanceIntersectionMaximized;
        set
        {
            if (!SetProperty(ref _isDistanceIntersectionMaximized, value)) return;
            OnPropertyChanged(nameof(IsDistanceIntersectionResizeGripVisible));
        }
    }

    private bool _isAngularIntersectionMaximized;
    public bool IsAngularIntersectionMaximized
    {
        get => _isAngularIntersectionMaximized;
        set
        {
            if (!SetProperty(ref _isAngularIntersectionMaximized, value)) return;
            OnPropertyChanged(nameof(IsAngularIntersectionResizeGripVisible));
        }
    }

    private bool _isDistanceAngleIntersectionMaximized;
    public bool IsDistanceAngleIntersectionMaximized
    {
        get => _isDistanceAngleIntersectionMaximized;
        set
        {
            if (!SetProperty(ref _isDistanceAngleIntersectionMaximized, value)) return;
            OnPropertyChanged(nameof(IsDistanceAngleIntersectionResizeGripVisible));
        }
    }

    public bool IsDistanceIntersectionResizeGripVisible => !IsDistanceIntersectionMaximized;
    public bool IsAngularIntersectionResizeGripVisible => !IsAngularIntersectionMaximized;
    public bool IsDistanceAngleIntersectionResizeGripVisible => !IsDistanceAngleIntersectionMaximized;

    public string DistanceIntersectionTitle => LocalizationService.Translate("Wcięcie liniowe");
    public string AngularIntersectionTitle => LocalizationService.Translate("Wcięcie kątowe");
    public string DistanceAngleIntersectionTitle => LocalizationService.Translate("Wcięcie liniowo-kątowe");

    public string IntersectionDialogTitle => OpenIntersectionDialog switch
    {
        IntersectionDialogKind.Distance => DistanceIntersectionTitle,
        IntersectionDialogKind.Angular => AngularIntersectionTitle,
        IntersectionDialogKind.DistanceAngle => DistanceAngleIntersectionTitle,
        _ => ""
    };

    private void NotifyIntersectionWindowState()
    {
        OnPropertyChanged(nameof(IsDistanceIntersectionOpen));
        OnPropertyChanged(nameof(IsAngularIntersectionOpen));
        OnPropertyChanged(nameof(IsDistanceAngleIntersectionOpen));
        OnPropertyChanged(nameof(IsDistanceIntersectionWindowVisible));
        OnPropertyChanged(nameof(IsAngularIntersectionWindowVisible));
        OnPropertyChanged(nameof(IsDistanceAngleIntersectionWindowVisible));
        OnPropertyChanged(nameof(IsDistanceIntersectionTaskbarVisible));
        OnPropertyChanged(nameof(IsAngularIntersectionTaskbarVisible));
        OnPropertyChanged(nameof(IsDistanceAngleIntersectionTaskbarVisible));
    }

    public string[] IntersectionPointChoices =>
        Points.Select(point => point.Number).ToArray();

    private string? _intersectionPointA;
    public string? IntersectionPointA
    {
        get => _intersectionPointA;
        set
        {
            if (!SetProperty(ref _intersectionPointA, value)) return;
            ApplyIntersectionPointCoordinates(value, isPointA: true);
            RecalculateIntersectionPreview();
        }
    }

    private string? _intersectionPointB;
    public string? IntersectionPointB
    {
        get => _intersectionPointB;
        set
        {
            if (!SetProperty(ref _intersectionPointB, value)) return;
            ApplyIntersectionPointCoordinates(value, isPointA: false);
            RecalculateIntersectionPreview();
        }
    }

    private string _intersectionAx = "";
    public string IntersectionAx
    {
        get => _intersectionAx;
        set { if (SetProperty(ref _intersectionAx, value)) RecalculateIntersectionPreview(); }
    }

    private string _intersectionAy = "";
    public string IntersectionAy
    {
        get => _intersectionAy;
        set { if (SetProperty(ref _intersectionAy, value)) RecalculateIntersectionPreview(); }
    }

    private string _intersectionBx = "";
    public string IntersectionBx
    {
        get => _intersectionBx;
        set { if (SetProperty(ref _intersectionBx, value)) RecalculateIntersectionPreview(); }
    }

    private string _intersectionBy = "";
    public string IntersectionBy
    {
        get => _intersectionBy;
        set { if (SetProperty(ref _intersectionBy, value)) RecalculateIntersectionPreview(); }
    }

    private string _intersectionDistanceA = "";
    public string IntersectionDistanceA
    {
        get => _intersectionDistanceA;
        set { if (SetProperty(ref _intersectionDistanceA, value)) RecalculateIntersectionPreview(); }
    }

    private string _intersectionDistanceB = "";
    public string IntersectionDistanceB
    {
        get => _intersectionDistanceB;
        set { if (SetProperty(ref _intersectionDistanceB, value)) RecalculateIntersectionPreview(); }
    }

    private string _intersectionAngleA = "";
    public string IntersectionAngleA
    {
        get => _intersectionAngleA;
        set { if (SetProperty(ref _intersectionAngleA, value)) RecalculateIntersectionPreview(); }
    }

    private string _intersectionAngleB = "";
    public string IntersectionAngleB
    {
        get => _intersectionAngleB;
        set { if (SetProperty(ref _intersectionAngleB, value)) RecalculateIntersectionPreview(); }
    }

    private string _intersectionDistance = "";
    public string IntersectionDistance
    {
        get => _intersectionDistance;
        set { if (SetProperty(ref _intersectionDistance, value)) RecalculateIntersectionPreview(); }
    }

    private string _intersectionAngle = "";
    public string IntersectionAngle
    {
        get => _intersectionAngle;
        set { if (SetProperty(ref _intersectionAngle, value)) RecalculateIntersectionPreview(); }
    }

    public IReadOnlyList<string> IntersectionSides =>
        IntersectionSideKeys.Select(LocalizationService.Translate).ToArray();

    private string _selectedIntersectionSide = IntersectionSideKeys[0];
    public string SelectedIntersectionSide
    {
        get => LocalizationService.Translate(_selectedIntersectionSide);
        set
        {
            string key = IntersectionSideKeys.FirstOrDefault(side =>
                side == value || LocalizationService.Translate(side) == value) ?? IntersectionSideKeys[0];
            if (!SetProperty(ref _selectedIntersectionSide, key)) return;
            RecalculateIntersectionPreview();
        }
    }

    public IReadOnlyList<string> IntersectionAngleUnits =>
        IntersectionAngleUnitKeys.Select(LocalizationService.Translate).ToArray();

    private string _selectedIntersectionAngleUnit = IntersectionAngleUnitKeys[0];
    public string SelectedIntersectionAngleUnit
    {
        get => LocalizationService.Translate(_selectedIntersectionAngleUnit);
        set
        {
            string key = IntersectionAngleUnitKeys.FirstOrDefault(unit =>
                unit == value || LocalizationService.Translate(unit) == value) ?? IntersectionAngleUnitKeys[0];
            if (!SetProperty(ref _selectedIntersectionAngleUnit, key)) return;
            RecalculateIntersectionPreview();
        }
    }

    public IReadOnlyList<string> DistanceAngleDistanceFromOptions =>
        DistanceAngleDistanceFromKeys.Select(LocalizationService.Translate).ToArray();

    private string _selectedDistanceAngleDistanceFrom = DistanceAngleDistanceFromKeys[0];
    public string SelectedDistanceAngleDistanceFrom
    {
        get => LocalizationService.Translate(_selectedDistanceAngleDistanceFrom);
        set
        {
            string key = DistanceAngleDistanceFromKeys.FirstOrDefault(option =>
                option == value || LocalizationService.Translate(option) == value) ?? DistanceAngleDistanceFromKeys[0];
            if (!SetProperty(ref _selectedDistanceAngleDistanceFrom, key)) return;
            RecalculateIntersectionPreview();
        }
    }

    public IReadOnlyList<string> DistanceAngleAngleAtOptions =>
        DistanceAngleAngleAtKeys.Select(LocalizationService.Translate).ToArray();

    private string _selectedDistanceAngleAngleAt = DistanceAngleAngleAtKeys[0];
    public string SelectedDistanceAngleAngleAt
    {
        get => LocalizationService.Translate(_selectedDistanceAngleAngleAt);
        set
        {
            string key = DistanceAngleAngleAtKeys.FirstOrDefault(option =>
                option == value || LocalizationService.Translate(option) == value) ?? DistanceAngleAngleAtKeys[0];
            if (!SetProperty(ref _selectedDistanceAngleAngleAt, key)) return;
            RecalculateIntersectionPreview();
        }
    }

    private string _intersectionResultNumber = "";
    public string IntersectionResultNumber
    {
        get => _intersectionResultNumber;
        set => SetProperty(ref _intersectionResultNumber, value);
    }

    private string _intersectionResultCode = "WCIECIE";
    public string IntersectionResultCode
    {
        get => _intersectionResultCode;
        set => SetProperty(ref _intersectionResultCode, value);
    }

    private string _intersectionResultH = "";
    public string IntersectionResultH
    {
        get => _intersectionResultH;
        set => SetProperty(ref _intersectionResultH, value);
    }

    private string _intersectionResultX = "";
    public string IntersectionResultX
    {
        get => _intersectionResultX;
        private set => SetProperty(ref _intersectionResultX, value);
    }

    private string _intersectionResultY = "";
    public string IntersectionResultY
    {
        get => _intersectionResultY;
        private set => SetProperty(ref _intersectionResultY, value);
    }

    private string _intersectionStatus = "";
    public string IntersectionStatus
    {
        get => _intersectionStatus;
        private set => SetProperty(ref _intersectionStatus, value);
    }

    private bool _canSaveIntersectionResult;
    public bool CanSaveIntersectionResult
    {
        get => _canSaveIntersectionResult;
        private set => SetProperty(ref _canSaveIntersectionResult, value);
    }

    public void OpenDistanceIntersection() => OpenIntersection(IntersectionDialogKind.Distance);

    public void OpenAngularIntersection() => OpenIntersection(IntersectionDialogKind.Angular);

    public void OpenDistanceAngleIntersection() => OpenIntersection(IntersectionDialogKind.DistanceAngle);

    public void CloseIntersectionDialog()
    {
        OpenIntersectionDialog = IntersectionDialogKind.None;
        ResetIntersectionWindowChrome();
        IntersectionStatus = "";
        CanSaveIntersectionResult = false;
    }

    public void MinimizeDistanceIntersection()
    {
        if (!IsDistanceIntersectionOpen) return;
        IsDistanceIntersectionMinimized = true;
        IsDistanceIntersectionMaximized = false;
    }

    public void MinimizeAngularIntersection()
    {
        if (!IsAngularIntersectionOpen) return;
        IsAngularIntersectionMinimized = true;
        IsAngularIntersectionMaximized = false;
    }

    public void MinimizeDistanceAngleIntersection()
    {
        if (!IsDistanceAngleIntersectionOpen) return;
        IsDistanceAngleIntersectionMinimized = true;
        IsDistanceAngleIntersectionMaximized = false;
    }

    public void RestoreDistanceIntersection()
    {
        if (!IsDistanceIntersectionOpen) return;
        IsDistanceIntersectionMinimized = false;
    }

    public void RestoreAngularIntersection()
    {
        if (!IsAngularIntersectionOpen) return;
        IsAngularIntersectionMinimized = false;
    }

    public void RestoreDistanceAngleIntersection()
    {
        if (!IsDistanceAngleIntersectionOpen) return;
        IsDistanceAngleIntersectionMinimized = false;
    }

    public void RefreshIntersectionLocalization()
    {
        OnPropertyChanged(nameof(IntersectionDialogTitle));
        OnPropertyChanged(nameof(DistanceIntersectionTitle));
        OnPropertyChanged(nameof(AngularIntersectionTitle));
        OnPropertyChanged(nameof(DistanceAngleIntersectionTitle));
        OnPropertyChanged(nameof(IntersectionSides));
        OnPropertyChanged(nameof(SelectedIntersectionSide));
        OnPropertyChanged(nameof(IntersectionAngleUnits));
        OnPropertyChanged(nameof(SelectedIntersectionAngleUnit));
        OnPropertyChanged(nameof(DistanceAngleDistanceFromOptions));
        OnPropertyChanged(nameof(SelectedDistanceAngleDistanceFrom));
        OnPropertyChanged(nameof(DistanceAngleAngleAtOptions));
        OnPropertyChanged(nameof(SelectedDistanceAngleAngleAt));
        OnPropertyChanged(nameof(IntersectionPointChoices));
        if (!string.IsNullOrWhiteSpace(IntersectionResultX))
            IntersectionResultX = LocalizationService.FormatCoordinate(IntersectionResultX);
        if (!string.IsNullOrWhiteSpace(IntersectionResultY))
            IntersectionResultY = LocalizationService.FormatCoordinate(IntersectionResultY);
    }

    private void ResetIntersectionWindowChrome()
    {
        IsDistanceIntersectionMinimized = false;
        IsAngularIntersectionMinimized = false;
        IsDistanceAngleIntersectionMinimized = false;
        IsDistanceIntersectionMaximized = false;
        IsAngularIntersectionMaximized = false;
        IsDistanceAngleIntersectionMaximized = false;
    }

    public void SaveIntersectionResult()
    {
        if (!CanSaveIntersectionResult)
        {
            IntersectionStatus = LocalizationService.Translate("Najpierw popraw dane wejściowe — brak poprawnego wyniku.");
            return;
        }

        if (string.IsNullOrWhiteSpace(IntersectionResultNumber))
        {
            IntersectionStatus = LocalizationService.Translate("Podaj numer nowego punktu.");
            return;
        }

        if (Points.Any(point => string.Equals(point.Number, IntersectionResultNumber.Trim(), StringComparison.Ordinal)))
        {
            IntersectionStatus = LocalizationService.TranslateFormat(
                "Numer {0} jest już używany w projekcie. Wybierz inny numer.",
                IntersectionResultNumber.Trim());
            return;
        }

        if (!TryNormalizeCoordinate(IntersectionResultX, out string normalizedX) ||
            !TryNormalizeCoordinate(IntersectionResultY, out string normalizedY))
        {
            IntersectionStatus = LocalizationService.Translate("Wynikowe współrzędne są nieprawidłowe.");
            return;
        }

        string normalizedHeight = "";
        if (!string.IsNullOrWhiteSpace(IntersectionResultH))
        {
            if (!TryNormalizeCoordinate(IntersectionResultH, out normalizedHeight))
            {
                IntersectionStatus = LocalizationService.Translate("Wysokość H musi być liczbą.");
                return;
            }
        }

        var point = new SurveyPoint(
            IntersectionResultNumber.Trim(),
            normalizedX,
            normalizedY,
            normalizedHeight,
            IntersectionResultCode.Trim());

        Points.Add(point);
        string operationType = OpenIntersectionDialog switch
        {
            IntersectionDialogKind.Distance => "Wcięcie liniowe",
            IntersectionDialogKind.Angular => "Wcięcie kątowe",
            IntersectionDialogKind.DistanceAngle => "Wcięcie liniowo-kątowe",
            _ => "Wcięcie"
        };

        if (!SavePoints(CreateOperationHistoryEntry(
                operationType,
                $"Wyznaczono punkt {point.Number} ({operationType}).",
                new
                {
                    Kind = OpenIntersectionDialog.ToString(),
                    Point = point,
                    PointA = IntersectionPointA,
                    PointB = IntersectionPointB,
                    Side = _selectedIntersectionSide,
                    AngleUnit = _selectedIntersectionAngleUnit
                })))
        {
            Points.Remove(point);
            return;
        }

        CloseIntersectionDialog();
        IsPointListOpen = true;
        IsPointListMinimized = false;
        PointStatus = LocalizationService.TranslateFormat(
            "Dodano punkt {0} z wcięcia.", point.Number);
    }

    private void OpenIntersection(IntersectionDialogKind kind)
    {
        ResetIntersectionForm();
        IntersectionResultNumber = GetNextAvailablePointNumber();
        IntersectionResultCode = kind switch
        {
            IntersectionDialogKind.Distance => "WL",
            IntersectionDialogKind.Angular => "WK",
            IntersectionDialogKind.DistanceAngle => "WLK",
            _ => "WCIECIE"
        };
        ResetIntersectionWindowChrome();
        OpenIntersectionDialog = kind;
        OnPropertyChanged(nameof(IntersectionPointChoices));
        RecalculateIntersectionPreview();
    }

    private void ResetIntersectionForm()
    {
        _intersectionPointA = null;
        _intersectionPointB = null;
        OnPropertyChanged(nameof(IntersectionPointA));
        OnPropertyChanged(nameof(IntersectionPointB));
        IntersectionAx = "";
        IntersectionAy = "";
        IntersectionBx = "";
        IntersectionBy = "";
        IntersectionDistanceA = "";
        IntersectionDistanceB = "";
        IntersectionAngleA = "";
        IntersectionAngleB = "";
        IntersectionDistance = "";
        IntersectionAngle = "";
        IntersectionResultH = "";
        IntersectionResultX = "";
        IntersectionResultY = "";
        IntersectionStatus = "";
        CanSaveIntersectionResult = false;
        _selectedIntersectionSide = IntersectionSideKeys[0];
        OnPropertyChanged(nameof(SelectedIntersectionSide));
        _selectedIntersectionAngleUnit = IntersectionAngleUnitKeys[0];
        OnPropertyChanged(nameof(SelectedIntersectionAngleUnit));
        _selectedDistanceAngleDistanceFrom = DistanceAngleDistanceFromKeys[0];
        OnPropertyChanged(nameof(SelectedDistanceAngleDistanceFrom));
        _selectedDistanceAngleAngleAt = DistanceAngleAngleAtKeys[0];
        OnPropertyChanged(nameof(SelectedDistanceAngleAngleAt));
    }

    private void ApplyIntersectionPointCoordinates(string? pointNumber, bool isPointA)
    {
        if (string.IsNullOrWhiteSpace(pointNumber)) return;
        SurveyPoint? point = Points.FirstOrDefault(candidate =>
            string.Equals(candidate.Number, pointNumber, StringComparison.Ordinal));
        if (point is null) return;

        if (isPointA)
        {
            IntersectionAx = LocalizationService.FormatCoordinate(point.X);
            IntersectionAy = LocalizationService.FormatCoordinate(point.Y);
        }
        else
        {
            IntersectionBx = LocalizationService.FormatCoordinate(point.X);
            IntersectionBy = LocalizationService.FormatCoordinate(point.Y);
        }
    }

    private void RecalculateIntersectionPreview()
    {
        if (OpenIntersectionDialog == IntersectionDialogKind.None)
            return;

        try
        {
            if (!TryReadCoordinate(IntersectionAx, out double ax) ||
                !TryReadCoordinate(IntersectionAy, out double ay) ||
                !TryReadCoordinate(IntersectionBx, out double bx) ||
                !TryReadCoordinate(IntersectionBy, out double by))
            {
                ClearIntersectionPreview(LocalizationService.Translate(
                    "Wybierz punkty A i B albo podaj ich współrzędne X/Y."));
                return;
            }

            var side = _selectedIntersectionSide.StartsWith("Prawa", StringComparison.Ordinal)
                ? IntersectionCalculator.Side.Right
                : IntersectionCalculator.Side.Left;
            bool useGons = _selectedIntersectionAngleUnit == "Gony";

            IntersectionCalculator.Result result = OpenIntersectionDialog switch
            {
                IntersectionDialogKind.Distance => CalculateDistanceIntersection(ax, ay, bx, by, side),
                IntersectionDialogKind.Angular => CalculateAngularIntersection(ax, ay, bx, by, side, useGons),
                IntersectionDialogKind.DistanceAngle => CalculateDistanceAngleIntersection(ax, ay, bx, by, side, useGons),
                _ => throw new InvalidOperationException()
            };

            IntersectionResultX = FormatIntersectionCoordinate(result.X);
            IntersectionResultY = FormatIntersectionCoordinate(result.Y);
            CanSaveIntersectionResult = true;
            double ab = IntersectionCalculator.Distance(ax, ay, bx, by);
            IntersectionStatus = LocalizationService.TranslateFormat(
                "OK — |AB| = {0} m",
                FormatIntersectionCoordinate(ab));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            ClearIntersectionPreview(ex.Message);
        }
    }

    private IntersectionCalculator.Result CalculateDistanceIntersection(
        double ax, double ay, double bx, double by, IntersectionCalculator.Side side)
    {
        if (!TryReadCoordinate(IntersectionDistanceA, out double distanceA) ||
            !TryReadCoordinate(IntersectionDistanceB, out double distanceB))
            throw new FormatException(LocalizationService.Translate("Podaj dodatnie odległości od A i od B."));

        return IntersectionCalculator.DistanceIntersection(ax, ay, bx, by, distanceA, distanceB, side);
    }

    private IntersectionCalculator.Result CalculateAngularIntersection(
        double ax, double ay, double bx, double by, IntersectionCalculator.Side side, bool useGons)
    {
        if (!TryReadCoordinate(IntersectionAngleA, out double angleA) ||
            !TryReadCoordinate(IntersectionAngleB, out double angleB))
            throw new FormatException(LocalizationService.Translate("Podaj dodatnie kąty przy A i przy B."));

        return IntersectionCalculator.AngularIntersection(
            ax, ay, bx, by,
            IntersectionCalculator.ToRadians(angleA, useGons),
            IntersectionCalculator.ToRadians(angleB, useGons),
            side);
    }

    private IntersectionCalculator.Result CalculateDistanceAngleIntersection(
        double ax, double ay, double bx, double by, IntersectionCalculator.Side side, bool useGons)
    {
        if (!TryReadCoordinate(IntersectionDistance, out double distance) ||
            !TryReadCoordinate(IntersectionAngle, out double angle))
            throw new FormatException(LocalizationService.Translate("Podaj odległość i kąt."));

        bool distanceFromA = _selectedDistanceAngleDistanceFrom == DistanceAngleDistanceFromKeys[0];
        bool angleAtA = _selectedDistanceAngleAngleAt == DistanceAngleAngleAtKeys[0];
        return IntersectionCalculator.DistanceAngleIntersection(
            ax, ay, bx, by,
            distance,
            IntersectionCalculator.ToRadians(angle, useGons),
            distanceFromA,
            angleAtA,
            side);
    }

    private void ClearIntersectionPreview(string message)
    {
        IntersectionResultX = "";
        IntersectionResultY = "";
        CanSaveIntersectionResult = false;
        IntersectionStatus = message;
    }

    private static string FormatIntersectionCoordinate(double value) =>
        LocalizationService.FormatCoordinate(value.ToString("R", CultureInfo.InvariantCulture));
}
