using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Kontrole kątów osnowy: zamiana L/P (~200ᵍ), suma kątów zamkniętych,
/// limity domknięć ciągu, porównanie epok, redukcja kierunków na stanowisku.
/// </summary>
public static class AngleControlChecker
{
    /// <summary>Domyślna tolerancja wokół 200ᵍ przy wykrywaniu L↔P (ᵍ).</summary>
    public const double DefaultLpToleranceGon = 5.0;

    public enum Severity
    {
        Ok,
        Warning,
        Error
    }

    public enum AccuracyClass
    {
        I,
        II,
        III,
        Pomiarowa
    }

    public readonly record struct LpSwapHit(
        string Station,
        string Target,
        string? Reference,
        double ObservedRadians,
        double ExpectedRadians,
        double DeltaRadians,
        string Message);

    public readonly record struct Flag(
        Severity Severity,
        string Code,
        string Message);

    public readonly record struct ClosedAngleResult(
        int VertexCount,
        double ObservedSumRadians,
        double TheoreticalSumRadians,
        double MisclosureRadians,
        bool UsedExteriorFormula,
        IReadOnlyList<Flag> Flags);

    public readonly record struct TraverseClosureResult(
        double? AngularMisclosureRadians,
        double? LinearMisclosureMeters,
        double PerimeterMeters,
        int AngleCount,
        AccuracyClass Class,
        double AngularLimitRadians,
        double LinearLimitMeters,
        IReadOnlyList<Flag> Flags);

    public readonly record struct EpochCompareHit(
        string Label,
        double Epoch1Radians,
        double Epoch2Radians,
        double DeltaRadians,
        bool PossibleLpSwap,
        IReadOnlyList<Flag> Flags);

    public readonly record struct DirectionReduction(
        string Station,
        string Target,
        double RawDirectionRadians,
        double ReducedRadians,
        double ZeroDirectionRadians);

    public readonly record struct Report(
        IReadOnlyList<LpSwapHit> LpSwaps,
        ClosedAngleResult? ClosedAngles,
        TraverseClosureResult? TraverseClosure,
        IReadOnlyList<EpochCompareHit> EpochComparisons,
        IReadOnlyList<DirectionReduction> DirectionReductions,
        string ProtocolText,
        string Summary);

    /// <summary>
    /// Oczekiwany kąt lewy ze współrzędnych: β = Az(st→cel) − Az(st→ref), znormalizowany do [0, 2π).
    /// </summary>
    public static double ExpectedLeftAngleRadians(
        double stationX, double stationY,
        double referenceX, double referenceY,
        double targetX, double targetY)
    {
        double azRef = IntersectionCalculator.AzimuthRadians(referenceX - stationX, referenceY - stationY);
        double azTgt = IntersectionCalculator.AzimuthRadians(targetX - stationX, targetY - stationY);
        return IntersectionCalculator.NormalizeAzimuth(azTgt - azRef);
    }

    /// <summary>
    /// Residual kąta w (−π, π]; |v| ≈ π ⇒ klasyczna zamiana L↔P (~200ᵍ).
    /// </summary>
    public static bool IsLikelyLeftRightSwap(
        double observedRadians,
        double expectedRadians,
        double toleranceGon = DefaultLpToleranceGon)
    {
        double delta = FoldedAngleDifference(observedRadians, expectedRadians);
        // Po złożeniu do (−π, π] zamiana L↔P ląduje blisko ±200ᵍ (tj. |Δ| ≥ 200 − tol).
        double absGon = Math.Abs(delta) * 200.0 / Math.PI;
        return absGon >= 200.0 - Math.Abs(toleranceGon);
    }

    public static double FoldedAngleDifference(double a, double b)
    {
        double value = IntersectionCalculator.NormalizeAzimuth(a - b);
        if (value > Math.PI)
            value -= 2.0 * Math.PI;
        return value;
    }

    public static LpSwapHit? TryDetectLpSwap(
        string station,
        string target,
        string? reference,
        double observedRadians,
        double expectedRadians,
        double toleranceGon = DefaultLpToleranceGon)
    {
        if (!IsLikelyLeftRightSwap(observedRadians, expectedRadians, toleranceGon))
            return null;

        double delta = FoldedAngleDifference(observedRadians, expectedRadians);
        double deltaGon = delta * 200.0 / Math.PI;
        return new LpSwapHit(
            station,
            target,
            reference,
            observedRadians,
            expectedRadians,
            delta,
            $"Możliwa zamiana kąta L↔P (~200ᵍ) na stanowisku {station}: Δβ = {deltaGon:F2}ᵍ (obs={ToGon(observedRadians):F4}ᵍ, ocz={ToGon(expectedRadians):F4}ᵍ).");
    }

    /// <summary>
    /// Suma kątów lewych poligonu zamkniętego: teoretycznie (n−2)·200ᵍ lub (n+2)·200ᵍ —
    /// wybieramy wzór bliższy obserwowanej sumie.
    /// </summary>
    public static ClosedAngleResult CheckClosedLeftAngles(
        IReadOnlyList<double> leftAnglesRadians,
        double toleranceGon = 0.5)
    {
        if (leftAnglesRadians.Count < 3)
            throw new ArgumentException("Poligon zamknięty wymaga co najmniej 3 kątów.");

        int n = leftAnglesRadians.Count;
        double sum = leftAnglesRadians.Sum();
        double theoInterior = (n - 2) * Math.PI; // (n-2)*200ᵍ
        double theoExterior = (n + 2) * Math.PI; // (n+2)*200ᵍ

        double misInt = sum - theoInterior;
        double misExt = sum - theoExterior;
        bool useExt = Math.Abs(misExt) < Math.Abs(misInt);
        double theo = useExt ? theoExterior : theoInterior;
        double mis = useExt ? misExt : misInt;

        var flags = new List<Flag>();
        double misGon = Math.Abs(mis) * 200.0 / Math.PI;
        if (misGon > toleranceGon)
        {
            flags.Add(new Flag(
                Severity.Error,
                "CLOSED_ANGLE",
                $"Odchyłka sumy kątów fβ = {ToGon(mis):F4}ᵍ (limit {toleranceGon:F2}ᵍ). Wzór: (n{(useExt ? "+" : "−")}2)·200ᵍ."));
        }
        else
        {
            flags.Add(new Flag(
                Severity.Ok,
                "CLOSED_ANGLE",
                $"Suma kątów OK — fβ = {ToGon(mis):F4}ᵍ ≤ {toleranceGon:F2}ᵍ."));
        }

        return new ClosedAngleResult(n, sum, theo, mis, useExt, flags);
    }

    /// <summary>
    /// Limity domknięć ciągu wg klasy dokładności (uproszczone, typowe dla osnowy szczegółowej).
    /// fβ_dop [ᵍ] ≈ kβ · √n ; fl_dop [m] ≈ A · √L [km] (L w km).
    /// </summary>
    public static TraverseClosureResult CheckTraverseClosure(
        double? angularMisclosureRadians,
        double? linearMisclosureMeters,
        double perimeterMeters,
        int angleCount,
        AccuracyClass accuracyClass)
    {
        var (kBetaGon, aMeters) = accuracyClass switch
        {
            AccuracyClass.I => (0.0015, 0.010),
            AccuracyClass.II => (0.0025, 0.015),
            AccuracyClass.III => (0.0040, 0.025),
            _ => (0.0060, 0.040) // pomiarowa
        };

        double angularLimit = IntersectionCalculator.ToRadians(
            kBetaGon * Math.Sqrt(Math.Max(1, angleCount)), useGons: true);
        double lengthKm = Math.Max(perimeterMeters, 1.0) / 1000.0;
        double linearLimit = aMeters * Math.Sqrt(lengthKm);

        var flags = new List<Flag>();
        if (angularMisclosureRadians is double fb)
        {
            if (Math.Abs(fb) > angularLimit)
            {
                flags.Add(new Flag(
                    Severity.Error,
                    "TRAV_FB",
                    $"Domknięcie kątowe fβ = {ToGon(fb):F4}ᵍ przekracza limit {ToGon(angularLimit):F4}ᵍ (klasa {accuracyClass}, n={angleCount})."));
            }
            else
            {
                flags.Add(new Flag(
                    Severity.Ok,
                    "TRAV_FB",
                    $"Domknięcie kątowe OK — fβ = {ToGon(fb):F4}ᵍ ≤ {ToGon(angularLimit):F4}ᵍ."));
            }
        }
        else
        {
            flags.Add(new Flag(Severity.Warning, "TRAV_FB", "Brak domknięcia kątowego (wymaga nawiązania dwustronnego z orientacją)."));
        }

        if (linearMisclosureMeters is double fl)
        {
            if (Math.Abs(fl) > linearLimit)
            {
                flags.Add(new Flag(
                    Severity.Error,
                    "TRAV_FL",
                    $"Domknięcie liniowe fl = {fl:F4} m przekracza limit {linearLimit:F4} m (klasa {accuracyClass}, L={perimeterMeters:F1} m)."));
            }
            else
            {
                flags.Add(new Flag(
                    Severity.Ok,
                    "TRAV_FL",
                    $"Domknięcie liniowe OK — fl = {fl:F4} m ≤ {linearLimit:F4} m."));
            }
        }
        else
        {
            flags.Add(new Flag(Severity.Warning, "TRAV_FL", "Brak domknięcia liniowego (wymaga ciągu dwustronnie nawiązanego)."));
        }

        return new TraverseClosureResult(
            angularMisclosureRadians,
            linearMisclosureMeters,
            perimeterMeters,
            angleCount,
            accuracyClass,
            angularLimit,
            linearLimit,
            flags);
    }

    public static EpochCompareHit CompareEpochAngles(
        string label,
        double epoch1Radians,
        double epoch2Radians,
        double warnGon = 0.05,
        double lpToleranceGon = DefaultLpToleranceGon)
    {
        double delta = FoldedAngleDifference(epoch2Radians, epoch1Radians);
        bool lp = IsLikelyLeftRightSwap(epoch2Radians, epoch1Radians, lpToleranceGon);
        var flags = new List<Flag>();
        double absGon = Math.Abs(delta) * 200.0 / Math.PI;
        if (lp)
        {
            flags.Add(new Flag(
                Severity.Error,
                "EPOCH_LP",
                $"{label}: różnica ~200ᵍ — możliwa zamiana L↔P między epokami (Δ={ToGon(delta):F2}ᵍ)."));
        }
        else if (absGon > warnGon)
        {
            flags.Add(new Flag(
                Severity.Warning,
                "EPOCH_DIFF",
                $"{label}: Δβ = {ToGon(delta):F4}ᵍ między epokami."));
        }
        else
        {
            flags.Add(new Flag(
                Severity.Ok,
                "EPOCH_OK",
                $"{label}: zgodne (Δ={ToGon(delta):F4}ᵍ)."));
        }

        return new EpochCompareHit(label, epoch1Radians, epoch2Radians, delta, lp, flags);
    }

    /// <summary>Redukcja kierunków do zera na pierwszym kierunku stanowiska.</summary>
    public static IReadOnlyList<DirectionReduction> ReduceDirectionsToZero(
        string station,
        IReadOnlyList<(string Target, double DirectionRadians)> directions)
    {
        if (directions.Count == 0)
            return Array.Empty<DirectionReduction>();

        double zero = directions[0].DirectionRadians;
        var list = new List<DirectionReduction>(directions.Count);
        foreach (var (target, dir) in directions)
        {
            list.Add(new DirectionReduction(
                station,
                target,
                dir,
                IntersectionCalculator.NormalizeAzimuth(dir - zero),
                zero));
        }

        return list;
    }

    public static string BuildProtocol(
        IReadOnlyList<LpSwapHit> lpSwaps,
        ClosedAngleResult? closed,
        TraverseClosureResult? traverse,
        IReadOnlyList<EpochCompareHit> epochs,
        IReadOnlyList<DirectionReduction> directions)
    {
        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  PROTOKOŁ KONTROLI KĄTÓW OSNÓWY");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"Data: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();

        sb.AppendLine("1. WYKRYWANIE ZAMIANY L↔P (~200ᵍ)");
        if (lpSwaps.Count == 0)
            sb.AppendLine("   Brak podejrzanych obserwacji.");
        else
        {
            foreach (var hit in lpSwaps)
            {
                sb.AppendLine($"   ⚠ {hit.Message}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("2. KONTROLA KĄTÓW ZAMKNIĘTYCH");
        if (closed is not { } closedValue)
            sb.AppendLine("   Pominięto (brak danych poligonu).");
        else
        {
            sb.AppendLine($"   Liczba wierzchołków n = {closedValue.VertexCount}");
            sb.AppendLine($"   Σβ_obs = {ToGon(closedValue.ObservedSumRadians):F4}ᵍ");
            sb.AppendLine($"   Σβ_teo = {ToGon(closedValue.TheoreticalSumRadians):F4}ᵍ  ({(closedValue.UsedExteriorFormula ? "n+2" : "n−2")}·200ᵍ)");
            sb.AppendLine($"   fβ = {ToGon(closedValue.MisclosureRadians):F4}ᵍ");
            foreach (var f in closedValue.Flags)
                sb.AppendLine($"   [{f.Severity}] {f.Message}");
        }

        sb.AppendLine();
        sb.AppendLine("3. DOMKNIĘCIE CIĄGU (limity klasy)");
        if (traverse is not { } travValue)
            sb.AppendLine("   Pominięto (brak wyniku ciągu dwustronnego).");
        else
        {
            sb.AppendLine($"   Klasa: {travValue.Class}");
            sb.AppendLine($"   L = {travValue.PerimeterMeters:F3} m, n kątów = {travValue.AngleCount}");
            if (travValue.AngularMisclosureRadians is double fb)
                sb.AppendLine($"   fβ = {ToGon(fb):F4}ᵍ  (limit {ToGon(travValue.AngularLimitRadians):F4}ᵍ)");
            if (travValue.LinearMisclosureMeters is double fl)
                sb.AppendLine($"   fl = {fl:F4} m  (limit {travValue.LinearLimitMeters:F4} m)");
            foreach (var f in travValue.Flags)
                sb.AppendLine($"   [{f.Severity}] {f.Message}");
        }

        sb.AppendLine();
        sb.AppendLine("4. PORÓWNANIE EPÓK");
        if (epochs.Count == 0)
            sb.AppendLine("   Brak par epok.");
        else
        {
            foreach (var e in epochs)
            {
                sb.AppendLine(
                    $"   {e.Label}: e1={ToGon(e.Epoch1Radians):F4}ᵍ  e2={ToGon(e.Epoch2Radians):F4}ᵍ  Δ={ToGon(e.DeltaRadians):F4}ᵍ" +
                    (e.PossibleLpSwap ? "  ← L↔P?" : ""));
                foreach (var f in e.Flags)
                    sb.AppendLine($"      [{f.Severity}] {f.Message}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("5. KIERUNKI NA STANOWISKU (redukcja do zera)");
        if (directions.Count == 0)
            sb.AppendLine("   Brak kierunków.");
        else
        {
            foreach (var g in directions.GroupBy(d => d.Station))
            {
                sb.AppendLine($"   Stanowisko {g.Key}:");
                foreach (var d in g)
                {
                    sb.AppendLine(
                        $"      → {d.Target}: surowy {ToGon(d.RawDirectionRadians):F4}ᵍ, zredukowany {ToGon(d.ReducedRadians):F4}ᵍ");
                }
            }
        }

        sb.AppendLine();
        sb.AppendLine("═══════════════════════════════════════════");
        return sb.ToString();
    }

    public static string Summarize(IReadOnlyList<LpSwapHit> lp, ClosedAngleResult? closed, TraverseClosureResult? trav, IReadOnlyList<EpochCompareHit> epochs)
    {
        int errors = lp.Count;
        int warnings = 0;
        void Acc(IEnumerable<Flag> flags)
        {
            foreach (var f in flags)
            {
                if (f.Severity == Severity.Error) errors++;
                else if (f.Severity == Severity.Warning) warnings++;
            }
        }

        if (closed is { } closedValue) Acc(closedValue.Flags);
        if (trav is { } travValue) Acc(travValue.Flags);
        foreach (var e in epochs) Acc(e.Flags);

        if (errors == 0 && warnings == 0)
            return "Kontrola kątów osnowy — bez uwag.";
        return $"Kontrola kątów osnowy — błędy: {errors}, ostrzeżenia: {warnings}, L↔P: {lp.Count}.";
    }

    public static double ToGon(double radians) => radians * 200.0 / Math.PI;

    public static string FormatGon(double radians) =>
        ToGon(radians).ToString("F4", CultureInfo.InvariantCulture);
}
