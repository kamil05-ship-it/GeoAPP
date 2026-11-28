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
    private static readonly string[] AdjustmentMethodKeys = ["Metoda najmniejszych kwadratów (MNW)"];

    private bool _isAdjustmentWindowOpen;
    public bool IsAdjustmentWindowOpen
    {
        get => _isAdjustmentWindowOpen;
        private set
        {
            if (!SetProperty(ref _isAdjustmentWindowOpen, value)) return;
            NotifyAdjustmentWindowState();
        }
    }

    public bool IsAdjustmentWindowVisible => IsAdjustmentWindowOpen && !IsAdjustmentWindowMinimized;
    public bool IsAdjustmentTaskbarVisible => IsAdjustmentWindowOpen && IsAdjustmentWindowMinimized;

    private bool _isAdjustmentWindowMinimized;
    public bool IsAdjustmentWindowMinimized
    {
        get => _isAdjustmentWindowMinimized;
        set
        {
            if (!SetProperty(ref _isAdjustmentWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsAdjustmentWindowVisible));
            OnPropertyChanged(nameof(IsAdjustmentTaskbarVisible));
        }
    }

    private bool _isAdjustmentWindowMaximized;
    public bool IsAdjustmentWindowMaximized
    {
        get => _isAdjustmentWindowMaximized;
        set
        {
            if (!SetProperty(ref _isAdjustmentWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsAdjustmentResizeGripVisible));
        }
    }

    public bool IsAdjustmentResizeGripVisible => !IsAdjustmentWindowMaximized;

    public string AdjustmentWindowTitle => LocalizationService.Translate("Wyrównanie osnowy");

    public IReadOnlyList<string> AdjustmentMethodOptions =>
        AdjustmentMethodKeys.Select(LocalizationService.Translate).ToArray();

    private string _selectedAdjustmentMethod = AdjustmentMethodKeys[0];
    public string SelectedAdjustmentMethod
    {
        get => LocalizationService.Translate(_selectedAdjustmentMethod);
        set
        {
            string key = AdjustmentMethodKeys.FirstOrDefault(method =>
                method == value || LocalizationService.Translate(method) == value) ?? AdjustmentMethodKeys[0];
            SetProperty(ref _selectedAdjustmentMethod, key);
        }
    }

    public ObservableCollection<NetworkPointRow> AdjustmentResultPoints { get; } = [];
    public ObservableCollection<string> AdjustmentResidualLines { get; } = [];

    private string _adjustmentStatus = "";
    public string AdjustmentStatus
    {
        get => _adjustmentStatus;
        private set => SetProperty(ref _adjustmentStatus, value);
    }

    private string _adjustmentStats = "";
    public string AdjustmentStats
    {
        get => _adjustmentStats;
        private set => SetProperty(ref _adjustmentStats, value);
    }

    private bool _canRunAdjustment;
    public bool CanRunAdjustment
    {
        get => _canRunAdjustment;
        private set => SetProperty(ref _canRunAdjustment, value);
    }

    private bool _canSaveAdjustmentPoints;
    public bool CanSaveAdjustmentPoints
    {
        get => _canSaveAdjustmentPoints;
        private set => SetProperty(ref _canSaveAdjustmentPoints, value);
    }

    private int _adjustmentRedundancy;
    public int AdjustmentRedundancy
    {
        get => _adjustmentRedundancy;
        private set => SetProperty(ref _adjustmentRedundancy, value);
    }

    private void NotifyAdjustmentWindowState()
    {
        OnPropertyChanged(nameof(IsAdjustmentWindowVisible));
        OnPropertyChanged(nameof(IsAdjustmentTaskbarVisible));
    }

    public void OpenAdjustmentWindow()
    {
        SyncNetworkPointsFromTraverse(preserveOverrides: true);
        OnPropertyChanged(nameof(FixedPointChoices));
        ValidateObservationConsistency();
        RefreshAdjustmentReadiness();
        IsAdjustmentWindowMinimized = false;
        IsAdjustmentWindowMaximized = false;
        IsAdjustmentWindowOpen = true;
    }

    public void CloseAdjustmentWindow()
    {
        IsAdjustmentWindowOpen = false;
        IsAdjustmentWindowMinimized = false;
        IsAdjustmentWindowMaximized = false;
    }

    public void MinimizeAdjustmentWindow()
    {
        if (!IsAdjustmentWindowOpen) return;
        IsAdjustmentWindowMinimized = true;
        IsAdjustmentWindowMaximized = false;
    }

    public void RestoreAdjustmentWindow()
    {
        if (!IsAdjustmentWindowOpen) return;
        IsAdjustmentWindowMinimized = false;
    }

    public void RefreshAdjustmentLocalization()
    {
        OnPropertyChanged(nameof(AdjustmentWindowTitle));
        OnPropertyChanged(nameof(AdjustmentMethodOptions));
        OnPropertyChanged(nameof(SelectedAdjustmentMethod));
        RefreshAdjustmentReadiness();
    }

    internal void RefreshAdjustmentReadiness()
    {
        try
        {
            if (!TryBuildAdjustmentInput(out var points, out var observations, out string? error))
            {
                CanRunAdjustment = false;
                CanSaveAdjustmentPoints = false;
                AdjustmentRedundancy = 0;
                AdjustmentStats = "";
                if (IsAdjustmentWindowOpen)
                    AdjustmentStatus = error ?? "";
                return;
            }

            int unknowns = NetworkLeastSquaresAdjuster.CountUnknowns(points, observations);
            int redundancy = observations.Count - unknowns;
            AdjustmentRedundancy = redundancy;
            AdjustmentStats = LocalizationService.TranslateFormat(
                "n = {0}  |  u = {1}  |  r = {2}",
                observations.Count.ToString(CultureInfo.InvariantCulture),
                unknowns.ToString(CultureInfo.InvariantCulture),
                redundancy.ToString(CultureInfo.InvariantCulture));

            if (redundancy <= 0)
            {
                CanRunAdjustment = false;
                CanSaveAdjustmentPoints = false;
                AdjustmentStatus = LocalizationService.Translate(
                    "Brak obserwacji nadliczbowych (r ≤ 0). Dodaj pomiary w module Obserwacje, potem wróć tutaj.");
                return;
            }

            CanRunAdjustment = true;
            if (IsAdjustmentWindowOpen &&
                (string.IsNullOrWhiteSpace(AdjustmentStatus) ||
                 AdjustmentStatus.Contains("nadliczb", StringComparison.OrdinalIgnoreCase) ||
                 AdjustmentStatus.Contains("Najpierw", StringComparison.Ordinal) ||
                 AdjustmentStatus.Contains("Niezgod", StringComparison.Ordinal) ||
                 AdjustmentStatus.Contains("Brak", StringComparison.Ordinal)))
            {
                AdjustmentStatus = LocalizationService.Translate(
                    "Gotowe do wyrównania MNW (są obserwacje nadliczbowe).");
            }
        }
        catch (Exception ex)
        {
            CanRunAdjustment = false;
            AdjustmentStatus = ex.Message;
        }
    }

    public void RunNetworkAdjustment()
    {
        AdjustmentResultPoints.Clear();
        AdjustmentResidualLines.Clear();
        CanSaveAdjustmentPoints = false;

        if (!TryBuildAdjustmentInput(out var points, out var observations, out string? error))
        {
            AdjustmentStatus = error ?? LocalizationService.Translate("Nie można zbudować układu obserwacji.");
            return;
        }

        try
        {
            NetworkLeastSquaresAdjuster.Result result = NetworkLeastSquaresAdjuster.Adjust(points, observations);
            foreach (var point in result.Points)
            {
                AdjustmentResultPoints.Add(new NetworkPointRow
                {
                    Number = point.Number,
                    ApproxX = FormatAdjustmentCoordinate(points.First(p => p.Number == point.Number).X),
                    ApproxY = FormatAdjustmentCoordinate(points.First(p => p.Number == point.Number).Y),
                    IsFixed = point.IsFixed,
                    AdjustedX = FormatAdjustmentCoordinate(point.X),
                    AdjustedY = FormatAdjustmentCoordinate(point.Y),
                    CorrectionX = FormatAdjustmentCoordinate(point.Dx),
                    CorrectionY = FormatAdjustmentCoordinate(point.Dy)
                });
            }

            foreach (var residual in result.Residuals)
            {
                string kind = residual.Kind switch
                {
                    NetworkLeastSquaresAdjuster.ObservationKind.Distance => "d",
                    NetworkLeastSquaresAdjuster.ObservationKind.HorizontalAngle => "β",
                    NetworkLeastSquaresAdjuster.ObservationKind.Direction => "kier.",
                    _ => "?"
                };
                string refPart = string.IsNullOrWhiteSpace(residual.Reference) ? "" : $"/{residual.Reference}";
                AdjustmentResidualLines.Add(
                    $"{kind} {residual.Station}→{residual.Target}{refPart}: v = {FormatResidual(residual.Correction, residual.Kind)}");
            }

            AdjustmentRedundancy = result.Redundancy;
            AdjustmentStats = LocalizationService.TranslateFormat(
                "n = {0}  |  u = {1}  |  r = {2}  |  m₀ = {3}",
                result.ObservationCount.ToString(CultureInfo.InvariantCulture),
                result.UnknownCount.ToString(CultureInfo.InvariantCulture),
                result.Redundancy.ToString(CultureInfo.InvariantCulture),
                result.Sigma0.ToString("F4", CultureInfo.InvariantCulture));
            AdjustmentStatus = LocalizationService.Translate(result.Summary);
            CanSaveAdjustmentPoints = result.Points.Any(p => !p.IsFixed);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            AdjustmentStatus = ex.Message;
            CanSaveAdjustmentPoints = false;
        }
    }

    public void SaveAdjustedNetworkPoints()
    {
        if (!CanSaveAdjustmentPoints || AdjustmentResultPoints.Count == 0)
            return;

        var added = new List<SurveyPoint>();
        var updated = new List<string>();

        foreach (NetworkPointRow row in AdjustmentResultPoints)
        {
            if (row.IsFixed) continue;
            if (!TryNormalizeCoordinate(row.AdjustedX, out string x) ||
                !TryNormalizeCoordinate(row.AdjustedY, out string y))
            {
                AdjustmentStatus = LocalizationService.Translate("Wynikowe współrzędne są nieprawidłowe.");
                return;
            }

            SurveyPoint? existing = Points.FirstOrDefault(p =>
                string.Equals(p.Number, row.Number, StringComparison.Ordinal));
            if (existing is not null)
            {
                int index = Points.IndexOf(existing);
                Points[index] = new SurveyPoint(row.Number, x, y, existing.H, existing.Code);
                updated.Add(row.Number);
            }
            else
            {
                var point = new SurveyPoint(row.Number, x, y, "", "WYROWN");
                Points.Add(point);
                added.Add(point);
            }
        }

        if (!SavePoints(CreateOperationHistoryEntry(
                "Wyrównanie osnowy",
                $"MNW: zaktualizowano {updated.Count}, dodano {added.Count} pkt.",
                new { Updated = updated, Added = added.Select(p => p.Number) })))
        {
            return;
        }

        IsPointListOpen = true;
        IsPointListMinimized = false;
        PointStatus = LocalizationService.TranslateFormat(
            "Zapisano wyrównanie: zaktualizowano {0}, dodano {1}.",
            updated.Count.ToString(CultureInfo.InvariantCulture),
            added.Count.ToString(CultureInfo.InvariantCulture));
        AdjustmentStatus = PointStatus;
    }

    private bool TryBuildAdjustmentInput(
        out List<NetworkLeastSquaresAdjuster.Point> points,
        out List<NetworkLeastSquaresAdjuster.Observation> observations,
        out string? error)
    {
        points = [];
        observations = [];
        error = null;

        SyncNetworkPointsFromTraverse(preserveOverrides: true);
        if (NetworkPoints.Count < 2)
        {
            error = LocalizationService.Translate(
                "Najpierw oblicz ciąg poligonowy — wyrównanie korzysta z jego punktów i współrzędnych przybliżonych.");
            return false;
        }

        if (NetworkObservations.Count == 0)
        {
            error = LocalizationService.Translate(
                "Brak obserwacji. W module Obserwacje dodaj pomiary (etap 1), potem uruchom wyrównanie.");
            return false;
        }

        if (NetworkObservations.Any(o => o.HasConsistencyError))
        {
            error = LocalizationService.Translate(
                "Obserwacje nie są zgodne ze stacjami ciągu. Popraw dziennik obserwacji.");
            return false;
        }

        foreach (NetworkPointRow row in NetworkPoints)
        {
            if (!TryReadCoordinate(row.ApproxX, out double x) ||
                !TryReadCoordinate(row.ApproxY, out double y))
            {
                error = LocalizationService.TranslateFormat(
                    "Brak współrzędnych przybliżonych punktu {0}.", row.Number);
                return false;
            }

            points.Add(new NetworkLeastSquaresAdjuster.Point(row.Number, x, y, row.IsFixed));
        }

        if (!points.Any(p => p.IsFixed))
        {
            error = LocalizationService.Translate(
                "Brak punktów stałych. Oznacz nawiązania ciągu lub dodaj punkty stałe (np. GNSS) przed wyrównaniem.");
            return false;
        }

        bool useGons = _observationAngleUnit == "Gony";
        foreach (NetworkObservationRow row in NetworkObservations)
        {
            if (!TryReadCoordinate(row.Value, out double value))
            {
                error = LocalizationService.Translate("Każda obserwacja musi mieć wartość liczbową.");
                return false;
            }

            if (!TryReadCoordinate(row.Sigma, out double sigma) || !(sigma > 0))
            {
                error = LocalizationService.Translate("Każda obserwacja musi mieć dodatnie σ.");
                return false;
            }

            string typeKey = ObservationTypeKeys.FirstOrDefault(t =>
                t == row.ObservationType || LocalizationService.Translate(t) == row.ObservationType) ?? "Odległość";

            NetworkLeastSquaresAdjuster.ObservationKind kind;
            double obsValue;
            double obsSigma;
            string? reference = null;

            switch (typeKey)
            {
                case "Odległość":
                    kind = NetworkLeastSquaresAdjuster.ObservationKind.Distance;
                    obsValue = value;
                    obsSigma = sigma;
                    break;
                case "Kąt poziomy":
                    kind = NetworkLeastSquaresAdjuster.ObservationKind.HorizontalAngle;
                    obsValue = IntersectionCalculator.ToRadians(value, useGons);
                    obsSigma = IntersectionCalculator.ToRadians(sigma, useGons);
                    reference = row.ReferenceNumber.Trim();
                    break;
                case "Kierunek":
                    kind = NetworkLeastSquaresAdjuster.ObservationKind.Direction;
                    obsValue = IntersectionCalculator.ToRadians(value, useGons);
                    obsSigma = IntersectionCalculator.ToRadians(sigma, useGons);
                    break;
                default:
                    error = LocalizationService.Translate("Nieznany typ obserwacji.");
                    return false;
            }

            observations.Add(new NetworkLeastSquaresAdjuster.Observation(
                kind,
                row.StationNumber.Trim(),
                row.TargetNumber.Trim(),
                reference,
                obsValue,
                obsSigma));
        }

        return true;
    }

    private static string FormatAdjustmentCoordinate(double value) =>
        LocalizationService.FormatCoordinate(value.ToString("R", CultureInfo.InvariantCulture));

    private string FormatResidual(double correction, NetworkLeastSquaresAdjuster.ObservationKind kind)
    {
        bool useGons = _observationAngleUnit == "Gony";
        if (kind == NetworkLeastSquaresAdjuster.ObservationKind.Distance)
            return $"{correction:F4} m";

        double display = useGons
            ? correction * 200.0 / Math.PI
            : correction * 180.0 / Math.PI;
        string unit = useGons ? "ᵍ" : "°";
        return $"{display:F5} {unit}";
    }
}
