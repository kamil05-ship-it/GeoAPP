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
    private static readonly string[] AccuracyClassKeys = ["I", "II", "III", "Pomiarowa"];

    public ObservableCollection<string> KontrolaFlagLines { get; } = [];
    public ObservableCollection<EpochAngleCompareRow> KontrolaEpochRows { get; } = [];
    public ObservableCollection<StationDirectionRow> KontrolaDirectionRows { get; } = [];

    private string _kontrolaProtocol = "";
    public string KontrolaProtocol
    {
        get => _kontrolaProtocol;
        private set => SetProperty(ref _kontrolaProtocol, value);
    }

    private string _kontrolaStatus = "";
    public string KontrolaStatus
    {
        get => _kontrolaStatus;
        private set => SetProperty(ref _kontrolaStatus, value);
    }

    private string _kontrolaLpToleranceGon = "5";
    public string KontrolaLpToleranceGon
    {
        get => _kontrolaLpToleranceGon;
        set => SetProperty(ref _kontrolaLpToleranceGon, value);
    }

    private string _kontrolaClosedToleranceGon = "0.50";
    public string KontrolaClosedToleranceGon
    {
        get => _kontrolaClosedToleranceGon;
        set => SetProperty(ref _kontrolaClosedToleranceGon, value);
    }

    private string _selectedKontrolaAccuracyClass = AccuracyClassKeys[2];
    public IReadOnlyList<string> KontrolaAccuracyClassOptions =>
        AccuracyClassKeys.Select(LocalizationService.Translate).ToArray();

    public string SelectedKontrolaAccuracyClass
    {
        get => LocalizationService.Translate(_selectedKontrolaAccuracyClass);
        set
        {
            string key = AccuracyClassKeys.FirstOrDefault(c =>
                c == value || LocalizationService.Translate(c) == value) ?? AccuracyClassKeys[2];
            SetProperty(ref _selectedKontrolaAccuracyClass, key);
        }
    }

    private string _kontrolaDirectionStation = "";
    public string KontrolaDirectionStation
    {
        get => _kontrolaDirectionStation;
        set => SetProperty(ref _kontrolaDirectionStation, value);
    }

    private void OnKontrolaKatowOpened()
    {
        if (KontrolaEpochRows.Count == 0)
        {
            KontrolaEpochRows.Add(new EpochAngleCompareRow { Label = "β1" });
            KontrolaEpochRows.Add(new EpochAngleCompareRow { Label = "β2" });
        }

        KontrolaStatus = LocalizationService.Translate(
            "Kontrola kątów osnowy: L↔P (~200ᵍ), suma zamknięta, limity ciągu, epoki, kierunki.");
        RefreshKontrolaDirectionChoices();
    }

    public void AddKontrolaEpochRow() =>
        KontrolaEpochRows.Add(new EpochAngleCompareRow { Label = $"β{KontrolaEpochRows.Count + 1}" });

    public void RemoveKontrolaEpochRow(EpochAngleCompareRow row) =>
        KontrolaEpochRows.Remove(row);

    public void AddKontrolaDirectionRow() =>
        KontrolaDirectionRows.Add(new StationDirectionRow());

    public void RemoveKontrolaDirectionRow(StationDirectionRow row) =>
        KontrolaDirectionRows.Remove(row);

    public void LoadKontrolaDirectionsFromObservations()
    {
        KontrolaDirectionRows.Clear();
        string station = KontrolaDirectionStation?.Trim() ?? "";
        if (string.IsNullOrEmpty(station))
        {
            KontrolaStatus = LocalizationService.Translate("Podaj numer stanowiska do redukcji kierunków.");
            return;
        }

        bool useGons = _observationAngleUnit == "Gony";
        foreach (NetworkObservationRow row in NetworkObservations)
        {
            string typeKey = ObservationTypeKeys.FirstOrDefault(t =>
                t == row.ObservationType || LocalizationService.Translate(t) == row.ObservationType) ?? "";
            if (typeKey != "Kierunek") continue;
            if (!string.Equals(row.StationNumber.Trim(), station, StringComparison.Ordinal)) continue;
            if (!TryReadCoordinate(row.Value, out double value)) continue;

            double rad = IntersectionCalculator.ToRadians(value, useGons);
            KontrolaDirectionRows.Add(new StationDirectionRow
            {
                Target = row.TargetNumber.Trim(),
                Direction = FormatKontrolaGonOrDeg(rad, useGons)
            });
        }

        KontrolaStatus = LocalizationService.TranslateFormat(
            "Wczytano {0} kierunków ze stanowiska {1}.",
            KontrolaDirectionRows.Count.ToString(CultureInfo.InvariantCulture),
            station);
    }

    public void RunKontrolaKatow()
    {
        try
        {
            bool useGons = _observationAngleUnit == "Gony" || _selectedTraverseAngleUnit == "Gony";
            if (!TryReadCoordinate(KontrolaLpToleranceGon, out double lpTol))
                lpTol = AngleControlChecker.DefaultLpToleranceGon;
            if (!TryReadCoordinate(KontrolaClosedToleranceGon, out double closedTol))
                closedTol = 0.50;

            var lpHits = DetectLpSwapsFromNetwork(lpTol, useGons);

            AngleControlChecker.ClosedAngleResult? closed = null;
            var closedAngles = CollectClosedTraverseAngles(useGons);
            if (closedAngles.Count >= 3)
                closed = AngleControlChecker.CheckClosedLeftAngles(closedAngles, closedTol);

            AngleControlChecker.AccuracyClass cls = _selectedKontrolaAccuracyClass switch
            {
                "I" => AngleControlChecker.AccuracyClass.I,
                "II" => AngleControlChecker.AccuracyClass.II,
                "III" => AngleControlChecker.AccuracyClass.III,
                _ => AngleControlChecker.AccuracyClass.Pomiarowa
            };

            AngleControlChecker.TraverseClosureResult? traverse = null;
            if (LastTraverseAngularMisclosureRadians is not null ||
                LastTraverseLinearMisclosureMeters is not null ||
                LastTraversePerimeterMeters > 0)
            {
                traverse = AngleControlChecker.CheckTraverseClosure(
                    LastTraverseAngularMisclosureRadians,
                    LastTraverseLinearMisclosureMeters,
                    LastTraversePerimeterMeters,
                    Math.Max(1, LastTraverseAngleCount),
                    cls);
            }

            var epochs = new List<AngleControlChecker.EpochCompareHit>();
            foreach (EpochAngleCompareRow row in KontrolaEpochRows)
            {
                if (!TryReadCoordinate(row.Epoch1, out double e1) ||
                    !TryReadCoordinate(row.Epoch2, out double e2))
                    continue;
                double r1 = IntersectionCalculator.ToRadians(e1, useGons);
                double r2 = IntersectionCalculator.ToRadians(e2, useGons);
                string label = string.IsNullOrWhiteSpace(row.Label) ? "kąt" : row.Label.Trim();
                epochs.Add(AngleControlChecker.CompareEpochAngles(label, r1, r2, warnGon: 0.05, lpTol));
            }

            IReadOnlyList<AngleControlChecker.DirectionReduction> dirs =
                Array.Empty<AngleControlChecker.DirectionReduction>();
            string station = KontrolaDirectionStation?.Trim() ?? "";
            if (!string.IsNullOrEmpty(station) && KontrolaDirectionRows.Count > 0)
            {
                var raw = new List<(string Target, double DirectionRadians)>();
                foreach (StationDirectionRow row in KontrolaDirectionRows)
                {
                    if (!TryReadCoordinate(row.Direction, out double d)) continue;
                    raw.Add((
                        string.IsNullOrWhiteSpace(row.Target) ? "?" : row.Target.Trim(),
                        IntersectionCalculator.ToRadians(d, useGons)));
                }

                dirs = AngleControlChecker.ReduceDirectionsToZero(station, raw);
                for (int i = 0; i < KontrolaDirectionRows.Count && i < dirs.Count; i++)
                    KontrolaDirectionRows[i].Reduced = FormatKontrolaGonOrDeg(dirs[i].ReducedRadians, useGons);
            }

            string protocol = AngleControlChecker.BuildProtocol(lpHits, closed, traverse, epochs, dirs);
            string summary = AngleControlChecker.Summarize(lpHits, closed, traverse, epochs);

            KontrolaProtocol = protocol;
            KontrolaStatus = summary;
            KontrolaFlagLines.Clear();
            foreach (var hit in lpHits)
                KontrolaFlagLines.Add("⚠ L↔P: " + hit.Message);
            if (closed is { } closedValue)
            {
                foreach (var f in closedValue.Flags)
                    KontrolaFlagLines.Add($"[{f.Severity}] {f.Message}");
            }

            if (traverse is { } travValue)
            {
                foreach (var f in travValue.Flags)
                    KontrolaFlagLines.Add($"[{f.Severity}] {f.Message}");
            }

            foreach (var e in epochs)
            {
                foreach (var f in e.Flags)
                    KontrolaFlagLines.Add($"[{f.Severity}] {f.Message}");
            }

            // Odśwież flagi w dzienniku obserwacji (żółte ostrzeżenie L↔P).
            ValidateObservationConsistency();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            KontrolaProtocol = "";
            KontrolaFlagLines.Clear();
            KontrolaStatus = ex.Message;
        }
    }

    private List<AngleControlChecker.LpSwapHit> DetectLpSwapsFromNetwork(double toleranceGon, bool useGons)
    {
        var hits = new List<AngleControlChecker.LpSwapHit>();
        var coords = BuildApproxCoordMap();
        if (coords.Count < 3) return hits;

        foreach (NetworkObservationRow row in NetworkObservations)
        {
            string typeKey = ObservationTypeKeys.FirstOrDefault(t =>
                t == row.ObservationType || LocalizationService.Translate(t) == row.ObservationType) ?? "";
            if (typeKey != "Kąt poziomy") continue;
            if (!TryReadCoordinate(row.Value, out double value)) continue;

            string st = row.StationNumber.Trim();
            string tg = row.TargetNumber.Trim();
            string rf = row.ReferenceNumber.Trim();
            if (!coords.TryGetValue(st, out var sc) ||
                !coords.TryGetValue(tg, out var tc) ||
                !coords.TryGetValue(rf, out var rc))
                continue;

            double observed = IntersectionCalculator.ToRadians(value, useGons);
            double expected = AngleControlChecker.ExpectedLeftAngleRadians(
                sc.X, sc.Y, rc.X, rc.Y, tc.X, tc.Y);
            var hit = AngleControlChecker.TryDetectLpSwap(st, tg, rf, observed, expected, toleranceGon);
            if (hit is not null)
                hits.Add(hit.Value);
        }

        // Residua MNW bliskie ±200ᵍ — jeśli da się zbudować układ.
        try
        {
            if (TryBuildAdjustmentInput(out var points, out var observations, out _))
            {
                // Nie uruchamiaj pełnego MNW przy braku nadliczbowych — tylko porównanie obs vs geometria już zrobione.
                // Dodatkowo: jeśli r>0, sprawdź residua po szybkim Adjust.
                if (NetworkLeastSquaresAdjuster.CountRedundancy(points, observations) > 0)
                {
                    var adj = NetworkLeastSquaresAdjuster.Adjust(points, observations);
                    foreach (var r in adj.Residuals)
                    {
                        if (r.Kind != NetworkLeastSquaresAdjuster.ObservationKind.HorizontalAngle &&
                            r.Kind != NetworkLeastSquaresAdjuster.ObservationKind.Direction)
                            continue;
                        double absGon = Math.Abs(r.Correction) * 200.0 / Math.PI;
                        if (absGon < 200.0 - Math.Abs(toleranceGon)) continue;
                        if (hits.Any(h => h.Station == r.Station && h.Target == r.Target)) continue;
                        hits.Add(new AngleControlChecker.LpSwapHit(
                            r.Station,
                            r.Target,
                            r.Reference,
                            r.Value,
                            r.Computed,
                            r.Correction,
                            $"Residuum MNW ~200ᵍ (v={AngleControlChecker.FormatGon(r.Correction)}ᵍ) — możliwa zamiana L↔P: {r.Station}→{r.Target}."));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // MNW opcjonalne przy kontroli L/P
        }

        return hits;
    }

    private List<double> CollectClosedTraverseAngles(bool useGons)
    {
        var angles = new List<double>();
        // Zamknięty ciąg: pierwszy == ostatni numer, albo użytkownik podał kąty na wszystkich wierzchołkach bez „last empty”.
        if (TraverseStations.Count < 3) return angles;

        bool closedByNumber = TraverseStations.Count >= 4 &&
            string.Equals(
                TraverseStations[0].Number?.Trim(),
                TraverseStations[^1].Number?.Trim(),
                StringComparison.Ordinal);

        int lastAngleIndex = closedByNumber
            ? TraverseStations.Count - 2
            : TraverseStations.Count - 1;

        // Dla typowego UI ostatni wiersz nie ma kąta; przy domknięciu numerem kąty są na 0..n-2.
        // Jeśli ciąg nie jest zamknięty numerem, bierzemy wszystkie wypełnione kąty — kontrola sumy tylko gdy ≥3.
        for (int i = 0; i <= lastAngleIndex && i < TraverseStations.Count; i++)
        {
            if (TryReadCoordinate(TraverseStations[i].Angle, out double a))
                angles.Add(IntersectionCalculator.ToRadians(a, useGons));
        }

        // Alternatywnie: kąty poziome z obserwacji pogrupowane w cyklu stanowisk ciągu.
        if (angles.Count < 3 && NetworkObservations.Count > 0)
        {
            angles.Clear();
            foreach (TraverseStationRow st in TraverseStations)
            {
                if (string.IsNullOrWhiteSpace(st.Number)) continue;
                NetworkObservationRow? ang = NetworkObservations.FirstOrDefault(o =>
                    string.Equals(o.StationNumber.Trim(), st.Number.Trim(), StringComparison.Ordinal) &&
                    (o.ObservationType == "Kąt poziomy" ||
                     LocalizationService.Translate("Kąt poziomy") == o.ObservationType));
                if (ang is null || !TryReadCoordinate(ang.Value, out double v)) continue;
                angles.Add(IntersectionCalculator.ToRadians(v, useGons));
            }
        }

        return angles;
    }

    private Dictionary<string, (double X, double Y)> BuildApproxCoordMap()
    {
        var map = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        foreach (NetworkPointRow row in NetworkPoints)
        {
            if (TryReadCoordinate(row.ApproxX, out double x) &&
                TryReadCoordinate(row.ApproxY, out double y))
                map[row.Number.Trim()] = (x, y);
        }

        foreach (TraverseStationRow row in TraverseStations)
        {
            if (string.IsNullOrWhiteSpace(row.Number)) continue;
            string key = row.Number.Trim();
            if (map.ContainsKey(key)) continue;
            if (TryReadCoordinate(row.ComputedX, out double x) &&
                TryReadCoordinate(row.ComputedY, out double y))
                map[key] = (x, y);
        }

        return map;
    }

    private void RefreshKontrolaDirectionChoices() =>
        OnPropertyChanged(nameof(NetworkStationChoices));

    private static string FormatKontrolaGonOrDeg(double radians, bool useGons)
    {
        double v = useGons ? radians * 200.0 / Math.PI : radians * 180.0 / Math.PI;
        return LocalizationService.FormatCoordinate(v.ToString("R", CultureInfo.InvariantCulture));
    }
}
