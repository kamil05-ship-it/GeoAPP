using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel
{
    private static readonly string[] ObservationTypeKeys = ["Odległość", "Kąt poziomy", "Kierunek"];

    private bool _isObservationWindowOpen;
    public bool IsObservationWindowOpen
    {
        get => _isObservationWindowOpen;
        private set
        {
            if (!SetProperty(ref _isObservationWindowOpen, value)) return;
            NotifyObservationWindowState();
        }
    }

    public bool IsObservationWindowVisible => IsObservationWindowOpen && !IsObservationWindowMinimized;
    public bool IsObservationTaskbarVisible => IsObservationWindowOpen && IsObservationWindowMinimized;

    private bool _isObservationWindowMinimized;
    public bool IsObservationWindowMinimized
    {
        get => _isObservationWindowMinimized;
        set
        {
            if (!SetProperty(ref _isObservationWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsObservationWindowVisible));
            OnPropertyChanged(nameof(IsObservationTaskbarVisible));
        }
    }

    private bool _isObservationWindowMaximized;
    public bool IsObservationWindowMaximized
    {
        get => _isObservationWindowMaximized;
        set
        {
            if (!SetProperty(ref _isObservationWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsObservationResizeGripVisible));
        }
    }

    public bool IsObservationResizeGripVisible => !IsObservationWindowMaximized;

    public string ObservationWindowTitle => LocalizationService.Translate("Obserwacje stanowisk");

    public IReadOnlyList<string> ObservationTypeOptions =>
        ObservationTypeKeys.Select(LocalizationService.Translate).ToArray();

    public ObservableCollection<NetworkObservationRow> NetworkObservations { get; } = [];
    public ObservableCollection<NetworkPointRow> NetworkPoints { get; } = [];

    public string[] NetworkStationChoices =>
        NetworkPoints.Select(p => p.Number).ToArray();

    private string _observationStatus = "";
    public string ObservationStatus
    {
        get => _observationStatus;
        private set => SetProperty(ref _observationStatus, value);
    }

    private string _observationAngleUnit = IntersectionAngleUnitKeys[0];
    public string SelectedObservationAngleUnit
    {
        get => LocalizationService.Translate(_observationAngleUnit);
        set
        {
            string key = IntersectionAngleUnitKeys.FirstOrDefault(unit =>
                unit == value || LocalizationService.Translate(unit) == value) ?? IntersectionAngleUnitKeys[0];
            if (!SetProperty(ref _observationAngleUnit, key)) return;
            RefreshAdjustmentReadiness();
        }
    }

    public IReadOnlyList<string> ObservationAngleUnits =>
        IntersectionAngleUnitKeys.Select(LocalizationService.Translate).ToArray();

    private void NotifyObservationWindowState()
    {
        OnPropertyChanged(nameof(IsObservationWindowVisible));
        OnPropertyChanged(nameof(IsObservationTaskbarVisible));
    }

    public void OpenObservationWindow()
    {
        SyncNetworkPointsFromTraverse(preserveOverrides: true);
        OnPropertyChanged(nameof(FixedPointChoices));
        if (NetworkPoints.Count < 2)
        {
            ObservationStatus = LocalizationService.Translate(
                "Najpierw oblicz ciąg poligonowy z numerami i współrzędnymi punktów — stanowiska muszą być zgodne z ciągiem.");
            IsObservationWindowMinimized = false;
            IsObservationWindowMaximized = false;
            IsObservationWindowOpen = true;
            ValidateObservationConsistency();
            return;
        }

        IsObservationWindowMinimized = false;
        IsObservationWindowMaximized = false;
        IsObservationWindowOpen = true;
        OnPropertyChanged(nameof(NetworkStationChoices));
        ValidateObservationConsistency();
        RefreshAdjustmentReadiness();
        ObservationStatus = LocalizationService.TranslateFormat(
            "Stanowiska z ciągu: {0}. Dodaj obserwacje (odległości, kąty, kierunki).",
            string.Join(", ", NetworkStationChoices));
    }

    public void CloseObservationWindow()
    {
        IsObservationWindowOpen = false;
        IsObservationWindowMinimized = false;
        IsObservationWindowMaximized = false;
    }

    public void MinimizeObservationWindow()
    {
        if (!IsObservationWindowOpen) return;
        IsObservationWindowMinimized = true;
        IsObservationWindowMaximized = false;
    }

    public void RestoreObservationWindow()
    {
        if (!IsObservationWindowOpen) return;
        IsObservationWindowMinimized = false;
    }

    public void RefreshObservationLocalization()
    {
        OnPropertyChanged(nameof(ObservationWindowTitle));
        OnPropertyChanged(nameof(ObservationTypeOptions));
        OnPropertyChanged(nameof(ObservationAngleUnits));
        OnPropertyChanged(nameof(SelectedObservationAngleUnit));
        OnPropertyChanged(nameof(NetworkStationChoices));
        OnPropertyChanged(nameof(FixedPointChoices));
        ValidateObservationConsistency();
    }

    public string[] FixedPointChoices =>
        Points.Select(p => p.Number).Distinct(StringComparer.Ordinal).OrderBy(n => n).ToArray();

    private string? _selectedFixedPointNumber;
    public string? SelectedFixedPointNumber
    {
        get => _selectedFixedPointNumber;
        set => SetProperty(ref _selectedFixedPointNumber, value);
    }

    public void AddNetworkObservation()
    {
        var row = CreateObservationRow();
        if (NetworkStationChoices.Length > 0)
            row.StationNumber = NetworkStationChoices[0];
        if (NetworkStationChoices.Length > 1)
            row.TargetNumber = NetworkStationChoices[1];
        NetworkObservations.Add(row);
        ValidateObservationConsistency();
        RefreshAdjustmentReadiness();
    }

    public void RemoveNetworkObservation(NetworkObservationRow? row)
    {
        if (row is null) return;
        UnhookObservation(row);
        NetworkObservations.Remove(row);
        ValidateObservationConsistency();
        RefreshAdjustmentReadiness();
    }

    /// <summary>
    /// Oblicza przybliżone współrzędne punktów z pomiarów każdego stanowiska (polarne).
    /// </summary>
    public void ComputeStationMeasurementCoordinates()
    {
        SyncNetworkPointsFromTraverse(preserveOverrides: true);
        if (NetworkPoints.Count < 2)
        {
            ObservationStatus = LocalizationService.Translate(
                "Najpierw oblicz ciąg poligonowy z numerami i współrzędnymi punktów — stanowiska muszą być zgodne z ciągiem.");
            return;
        }

        if (NetworkObservations.Count == 0)
        {
            ObservationStatus = LocalizationService.Translate(
                "Brak obserwacji. Dodaj pomiary (odległość + kąt/kierunek), potem oblicz współrzędne.");
            return;
        }

        if (NetworkObservations.Any(o => o.HasConsistencyError))
        {
            ObservationStatus = LocalizationService.Translate(
                "Obserwacje nie są zgodne ze stacjami ciągu. Popraw dziennik obserwacji.");
            return;
        }

        bool useGons = _observationAngleUnit == "Gony";
        var observations = new List<StationCoordinateCalculator.Observation>();
        foreach (NetworkObservationRow row in NetworkObservations)
        {
            if (!TryReadCoordinate(row.Value, out double value))
            {
                ObservationStatus = LocalizationService.Translate("Każda obserwacja musi mieć wartość liczbową.");
                return;
            }

            string typeKey = ObservationTypeKeys.FirstOrDefault(t =>
                t == row.ObservationType || LocalizationService.Translate(t) == row.ObservationType) ?? "Odległość";

            NetworkLeastSquaresAdjuster.ObservationKind kind;
            double obsValue;
            string? reference = null;
            switch (typeKey)
            {
                case "Odległość":
                    kind = NetworkLeastSquaresAdjuster.ObservationKind.Distance;
                    obsValue = value;
                    break;
                case "Kąt poziomy":
                    kind = NetworkLeastSquaresAdjuster.ObservationKind.HorizontalAngle;
                    obsValue = IntersectionCalculator.ToRadians(value, useGons);
                    reference = row.ReferenceNumber.Trim();
                    break;
                case "Kierunek":
                    kind = NetworkLeastSquaresAdjuster.ObservationKind.Direction;
                    obsValue = IntersectionCalculator.ToRadians(value, useGons);
                    break;
                default:
                    continue;
            }

            observations.Add(new StationCoordinateCalculator.Observation(
                kind, row.StationNumber.Trim(), row.TargetNumber.Trim(), reference, obsValue));
        }

        try
        {
            // Punkty z Approx służą jako stanowiska znane; przeliczamy cele (wolne / bez Approx).
            var seedPoints = NetworkPoints.Select(row =>
            {
                bool hasX = TryReadCoordinate(row.ApproxX, out double x);
                bool hasY = TryReadCoordinate(row.ApproxY, out double y);
                bool hasApprox = hasX && hasY;
                return new StationCoordinateCalculator.Point(
                    row.Number,
                    hasApprox ? x : double.NaN,
                    hasApprox ? y : double.NaN,
                    IsKnown: hasApprox);
            }).ToList();

            StationCoordinateCalculator.Result result = StationCoordinateCalculator.Compute(seedPoints, observations);

            int updated = 0;
            foreach (var computed in result.Computed)
            {
                NetworkPointRow? row = NetworkPoints.FirstOrDefault(p =>
                    string.Equals(p.Number, computed.Number, StringComparison.Ordinal));
                if (row is null)
                {
                    row = new NetworkPointRow
                    {
                        Number = computed.Number,
                        Source = "obliczony",
                        IsFixed = false
                    };
                    HookNetworkPoint(row);
                    NetworkPoints.Add(row);
                }

                if (row.IsFixed)
                    continue;

                row.ApproxX = FormatNetworkCoordinate(computed.X);
                row.ApproxY = FormatNetworkCoordinate(computed.Y);
                row.ComputedNote = $"{computed.Method} ← {computed.FromStation}";
                row.Source = "obliczony";
                updated++;
            }

            OnPropertyChanged(nameof(NetworkStationChoices));
            ValidateObservationConsistency();
            RefreshAdjustmentReadiness();

            string warn = result.Warnings.Count > 0
                ? " " + LocalizationService.TranslateFormat(
                    "Ostrzeżenia: {0}.",
                    string.Join("; ", result.Warnings.Take(3)))
                : "";
            string summary = result.Computed.Count == 0
                ? LocalizationService.Translate(result.Summary)
                : LocalizationService.TranslateFormat(result.Summary, result.Computed.Count.ToString(CultureInfo.InvariantCulture));
            ObservationStatus = summary + " " +
                LocalizationService.TranslateFormat("Zaktualizowano: {0}.", updated.ToString(CultureInfo.InvariantCulture)) +
                warn;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ObservationStatus = ex.Message;
        }
    }

    /// <summary>Dodaje punkt z listy projektu jako stały (np. GNSS statyczny) — nie bierze udziału w niewiadomych MNW.</summary>
    public void AddFixedPointFromProject()
    {
        if (string.IsNullOrWhiteSpace(SelectedFixedPointNumber))
        {
            ObservationStatus = LocalizationService.Translate("Wybierz punkt z projektu do oznaczenia jako stały.");
            return;
        }

        SurveyPoint? point = Points.FirstOrDefault(p =>
            string.Equals(p.Number, SelectedFixedPointNumber, StringComparison.Ordinal));
        if (point is null)
        {
            ObservationStatus = LocalizationService.Translate("Nie znaleziono punktu w projekcie.");
            return;
        }

        NetworkPointRow? existing = NetworkPoints.FirstOrDefault(p =>
            string.Equals(p.Number, point.Number, StringComparison.Ordinal));
        if (existing is not null)
        {
            existing.ApproxX = point.X;
            existing.ApproxY = point.Y;
            existing.IsFixed = true;
            existing.FixedOverride = true;
            existing.Source = "GNSS";
            existing.ComputedNote = LocalizationService.Translate("punkt stały z projektu");
        }
        else
        {
            var row = new NetworkPointRow
            {
                Number = point.Number,
                ApproxX = point.X,
                ApproxY = point.Y,
                IsFixed = true,
                FixedOverride = true,
                Source = "GNSS",
                ComputedNote = LocalizationService.Translate("punkt stały z projektu")
            };
            HookNetworkPoint(row);
            NetworkPoints.Add(row);
        }

        OnPropertyChanged(nameof(NetworkStationChoices));
        ValidateObservationConsistency();
        RefreshAdjustmentReadiness();
        ObservationStatus = LocalizationService.TranslateFormat(
            "Dodano punkt stały {0} (nie uczestniczy w niewiadomych wyrównania).",
            point.Number);
    }

    public void ToggleNetworkPointFixed(NetworkPointRow? row)
    {
        if (row is null) return;
        row.IsFixed = !row.IsFixed;
        row.FixedOverride = true;
        if (row.IsFixed && string.IsNullOrWhiteSpace(row.Source))
            row.Source = "ręczny";
        RefreshAdjustmentReadiness();
    }

    private static string FormatNetworkCoordinate(double value) =>
        LocalizationService.FormatCoordinate(value.ToString("R", CultureInfo.InvariantCulture));

    public void ImportObservationsFromTraverse()
    {
        SyncNetworkPointsFromTraverse();
        if (TraverseStations.Count < 2)
        {
            ObservationStatus = LocalizationService.Translate(
                "Brak ciągu poligonowego do importu obserwacji.");
            return;
        }

        bool useGons = _observationAngleUnit == "Gony";
        // Domyślne σ: kąt 10cc / 3", odległość 5 mm + 5 ppm — uproszczenie edytowalne w UI.
        string defaultAngleSigma = useGons ? "0.0010" : "0.0009";
        string defaultDistanceSigma = "0.005";

        var existingKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (NetworkObservationRow row in NetworkObservations)
            existingKeys.Add(ObservationKey(row));

        int added = 0;
        for (int i = 0; i < TraverseStations.Count - 1; i++)
        {
            TraverseStationRow from = TraverseStations[i];
            TraverseStationRow to = TraverseStations[i + 1];
            if (string.IsNullOrWhiteSpace(from.Number) || string.IsNullOrWhiteSpace(to.Number))
                continue;

            if (!string.IsNullOrWhiteSpace(from.Distance))
            {
                var dist = CreateObservationRow();
                dist.ObservationType = LocalizationService.Translate("Odległość");
                dist.StationNumber = from.Number.Trim();
                dist.TargetNumber = to.Number.Trim();
                dist.Value = from.Distance;
                dist.Sigma = defaultDistanceSigma;
                if (existingKeys.Add(ObservationKey(dist)))
                {
                    NetworkObservations.Add(dist);
                    added++;
                }
                else UnhookObservation(dist);
            }

            if (!string.IsNullOrWhiteSpace(from.Angle) && i > 0)
            {
                // Kąt na stanowisku from: odniesienie = poprzedni punkt, cel = następny
                TraverseStationRow prev = TraverseStations[i - 1];
                if (string.IsNullOrWhiteSpace(prev.Number)) continue;
                var angle = CreateObservationRow();
                angle.ObservationType = LocalizationService.Translate("Kąt poziomy");
                angle.StationNumber = from.Number.Trim();
                angle.ReferenceNumber = prev.Number.Trim();
                angle.TargetNumber = to.Number.Trim();
                angle.Value = from.Angle;
                angle.Sigma = defaultAngleSigma;
                if (existingKeys.Add(ObservationKey(angle)))
                {
                    NetworkObservations.Add(angle);
                    added++;
                }
                else UnhookObservation(angle);
            }
            else if (!string.IsNullOrWhiteSpace(from.Angle) && i == 0 && IsTraverseStartConnectionVisible)
            {
                // Pierwszy kąt: odniesienie = punkt orientujący
                string? orient = TraverseStartOrientationPoint;
                if (!string.IsNullOrWhiteSpace(orient))
                {
                    var angle = CreateObservationRow();
                    angle.ObservationType = LocalizationService.Translate("Kąt poziomy");
                    angle.StationNumber = from.Number.Trim();
                    angle.ReferenceNumber = orient.Trim();
                    angle.TargetNumber = to.Number.Trim();
                    angle.Value = from.Angle;
                    angle.Sigma = defaultAngleSigma;
                    // Orientujący może nie być w NetworkPoints — dodajemy go jako stały jeśli ma współrzędne
                    EnsureOrientationPointInNetwork(orient.Trim());
                    if (existingKeys.Add(ObservationKey(angle)))
                    {
                        NetworkObservations.Add(angle);
                        added++;
                    }
                    else UnhookObservation(angle);
                }
            }
        }

        OnPropertyChanged(nameof(NetworkStationChoices));
        ValidateObservationConsistency();
        RefreshAdjustmentReadiness();
        ObservationStatus = LocalizationService.TranslateFormat(
            "Zaimportowano z ciągu obserwacji: {0}. Możesz dodać kolejne (nadliczbowe).",
            added.ToString(CultureInfo.InvariantCulture));
    }

    private void EnsureOrientationPointInNetwork(string number)
    {
        if (NetworkPoints.Any(p => string.Equals(p.Number, number, StringComparison.Ordinal)))
            return;
        if (!TryReadCoordinate(TraverseStartOrientationX, out _) ||
            !TryReadCoordinate(TraverseStartOrientationY, out _))
            return;

        var row = new NetworkPointRow
        {
            Number = number,
            ApproxX = TraverseStartOrientationX,
            ApproxY = TraverseStartOrientationY,
            IsFixed = true,
            Source = "ciąg"
        };
        HookNetworkPoint(row);
        NetworkPoints.Insert(0, row);
    }

    private static string ObservationKey(NetworkObservationRow row) =>
        $"{row.ObservationType}|{row.StationNumber}|{row.TargetNumber}|{row.ReferenceNumber}|{row.Value}";

    internal void SyncNetworkPointsFromTraverse(bool preserveOverrides = true)
    {
        var previous = NetworkPoints.ToDictionary(p => p.Number, StringComparer.Ordinal);
        var snapshot = GetTraverseNetworkSnapshot();

        foreach (NetworkPointRow old in NetworkPoints.ToList())
            UnhookNetworkPoint(old);
        NetworkPoints.Clear();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (NetworkPointRow point in snapshot)
        {
            seen.Add(point.Number);
            if (preserveOverrides && previous.TryGetValue(point.Number, out NetworkPointRow? old))
            {
                if (old.FixedOverride)
                {
                    point.IsFixed = old.IsFixed;
                    point.FixedOverride = true;
                    point.Source = string.IsNullOrWhiteSpace(old.Source) ? point.Source : old.Source;
                }

                // Zachowaj współrzędne obliczone ze stanowisk, jeśli użytkownik je już wyliczył
                if (!string.IsNullOrWhiteSpace(old.ComputedNote) &&
                    TryReadCoordinate(old.ApproxX, out _) &&
                    TryReadCoordinate(old.ApproxY, out _) &&
                    !point.IsFixed)
                {
                    point.ApproxX = old.ApproxX;
                    point.ApproxY = old.ApproxY;
                    point.ComputedNote = old.ComputedNote;
                    point.Source = old.Source;
                }
            }

            HookNetworkPoint(point);
            NetworkPoints.Add(point);
        }

        // Zachowaj ręcznie dodane punkty stałe (GNSS), których nie ma w ciągu
        if (preserveOverrides)
        {
            foreach ((string number, NetworkPointRow old) in previous)
            {
                if (seen.Contains(number)) continue;
                if (!old.FixedOverride && !string.Equals(old.Source, "GNSS", StringComparison.Ordinal))
                    continue;
                HookNetworkPoint(old);
                NetworkPoints.Add(old);
            }
        }

        OnPropertyChanged(nameof(NetworkStationChoices));
        OnPropertyChanged(nameof(FixedPointChoices));
    }

    private void HookNetworkPoint(NetworkPointRow row) =>
        row.PropertyChanged += OnNetworkPointPropertyChanged;

    private void UnhookNetworkPoint(NetworkPointRow row) =>
        row.PropertyChanged -= OnNetworkPointPropertyChanged;

    private void OnNetworkPointPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not NetworkPointRow row) return;
        if (e.PropertyName == nameof(NetworkPointRow.IsFixed))
        {
            row.FixedOverride = true;
            RefreshAdjustmentReadiness();
        }
        else if (e.PropertyName is nameof(NetworkPointRow.ApproxX) or nameof(NetworkPointRow.ApproxY))
        {
            RefreshAdjustmentReadiness();
        }
    }

    internal void ValidateObservationConsistency()
    {
        var allowed = new HashSet<string>(NetworkStationChoices, StringComparer.Ordinal);
        var coords = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        foreach (NetworkPointRow pt in NetworkPoints)
        {
            if (TryReadCoordinate(pt.ApproxX, out double x) &&
                TryReadCoordinate(pt.ApproxY, out double y))
                coords[pt.Number.Trim()] = (x, y);
        }

        bool useGons = _observationAngleUnit == "Gony";
        int errors = 0;
        int lpWarnings = 0;
        foreach (NetworkObservationRow row in NetworkObservations)
        {
            var messages = new List<string>();
            if (string.IsNullOrWhiteSpace(row.StationNumber) || !allowed.Contains(row.StationNumber.Trim()))
                messages.Add(LocalizationService.Translate("Stanowisko poza ciągiem"));
            if (string.IsNullOrWhiteSpace(row.TargetNumber) || !allowed.Contains(row.TargetNumber.Trim()))
                messages.Add(LocalizationService.Translate("Cel poza ciągiem"));

            bool needsRef = IsAngleObservationType(row.ObservationType);
            if (needsRef)
            {
                if (string.IsNullOrWhiteSpace(row.ReferenceNumber) || !allowed.Contains(row.ReferenceNumber.Trim()))
                    messages.Add(LocalizationService.Translate("Odniesienie poza ciągiem"));
            }

            bool lpSwap = false;
            if (messages.Count == 0 && needsRef &&
                TryReadCoordinate(row.Value, out double obsValue) &&
                coords.TryGetValue(row.StationNumber.Trim(), out var sc) &&
                coords.TryGetValue(row.TargetNumber.Trim(), out var tc) &&
                coords.TryGetValue(row.ReferenceNumber.Trim(), out var rc))
            {
                double observed = IntersectionCalculator.ToRadians(obsValue, useGons);
                double expected = AngleControlChecker.ExpectedLeftAngleRadians(
                    sc.X, sc.Y, rc.X, rc.Y, tc.X, tc.Y);
                if (AngleControlChecker.IsLikelyLeftRightSwap(observed, expected))
                {
                    lpSwap = true;
                    double deltaGon = AngleControlChecker.FoldedAngleDifference(observed, expected) * 200.0 / Math.PI;
                    messages.Add(LocalizationService.TranslateFormat(
                        "Możliwa zamiana L↔P (~200ᵍ), Δβ = {0}ᵍ",
                        deltaGon.ToString("F2", CultureInfo.InvariantCulture)));
                    lpWarnings++;
                }
            }

            int structuralCount = messages.Count - (lpSwap ? 1 : 0);
            // Wyłącznie L↔P → ostrzeżenie (nie blokuje MNW); błąd strukturalny → HasConsistencyError.
            row.HasLpSwapWarning = lpSwap;
            row.HasConsistencyError = structuralCount > 0;
            row.ConsistencyMessage = string.Join("; ", messages);
            if (row.HasConsistencyError) errors++;
        }

        if (NetworkPoints.Count < 2)
        {
            ObservationStatus = LocalizationService.Translate(
                "Brak punktów ciągu — oblicz ciąg poligonowy przed wprowadzaniem obserwacji.");
        }
        else if (errors > 0)
        {
            ObservationStatus = LocalizationService.TranslateFormat(
                "Niezgodność ze stacjami ciągu: {0} obserwacji. Stanowiska/cele muszą należeć do ciągu.",
                errors.ToString(CultureInfo.InvariantCulture));
        }
        else if (lpWarnings > 0)
        {
            ObservationStatus = LocalizationService.TranslateFormat(
                "Ostrzeżenie osnowy: {0} kąt(ów) z możliwą zamianą L↔P (~200ᵍ).",
                lpWarnings.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static bool IsAngleObservationType(string type) =>
        type is "Kąt poziomy" ||
        LocalizationService.Translate("Kąt poziomy") == type;

    private NetworkObservationRow CreateObservationRow()
    {
        var row = new NetworkObservationRow
        {
            ObservationType = LocalizationService.Translate("Odległość"),
            Sigma = "0.005"
        };
        row.PropertyChanged += OnObservationRowPropertyChanged;
        return row;
    }

    private void UnhookObservation(NetworkObservationRow row) =>
        row.PropertyChanged -= OnObservationRowPropertyChanged;

    private void OnObservationRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NetworkObservationRow.StationNumber)
            or nameof(NetworkObservationRow.TargetNumber)
            or nameof(NetworkObservationRow.ReferenceNumber)
            or nameof(NetworkObservationRow.ObservationType)
            or nameof(NetworkObservationRow.Value)
            or nameof(NetworkObservationRow.Sigma))
        {
            ValidateObservationConsistency();
            RefreshAdjustmentReadiness();
        }
    }
}
