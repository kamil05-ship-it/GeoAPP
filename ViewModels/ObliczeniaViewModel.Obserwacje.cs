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
        SyncNetworkPointsFromTraverse();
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
        ValidateObservationConsistency();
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

        NetworkPoints.Insert(0, new NetworkPointRow
        {
            Number = number,
            ApproxX = TraverseStartOrientationX,
            ApproxY = TraverseStartOrientationY,
            IsFixed = true
        });
    }

    private static string ObservationKey(NetworkObservationRow row) =>
        $"{row.ObservationType}|{row.StationNumber}|{row.TargetNumber}|{row.ReferenceNumber}|{row.Value}";

    internal void SyncNetworkPointsFromTraverse()
    {
        var snapshot = GetTraverseNetworkSnapshot();
        NetworkPoints.Clear();
        foreach (NetworkPointRow point in snapshot)
            NetworkPoints.Add(point);
        OnPropertyChanged(nameof(NetworkStationChoices));
    }

    internal void ValidateObservationConsistency()
    {
        var allowed = new HashSet<string>(NetworkStationChoices, StringComparer.Ordinal);
        // Orientujący z nawiązania też dozwolony, jeśli jest w sieci
        int errors = 0;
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

            row.HasConsistencyError = messages.Count > 0;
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
