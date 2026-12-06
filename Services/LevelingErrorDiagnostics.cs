using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Detekcja błędów grubych (czerwone) i systematycznych (żółte) w ciągach niwelacyjnych,
/// obserwacjach sieci oraz między stanowiskami osnowy wysokościowej.
/// </summary>
public static class LevelingErrorDiagnostics
{
    public enum Severity
    {
        /// <summary>Brak flagi.</summary>
        None,
        /// <summary>Żółty — błąd systematyczny / heurystyka z pewnością niepełną.</summary>
        Systematic,
        /// <summary>Czerwony — błąd gruby, pewny wg testu.</summary>
        Gross
    }

    public readonly record struct Flag(
        string Scope,
        string Label,
        Severity Severity,
        double Statistic,
        double Threshold,
        string TestName,
        string Message,
        bool ConfidenceHigh);

    public readonly record struct Report(
        IReadOnlyList<Flag> Flags,
        string Protocol,
        string Summary,
        int GrossCount,
        int SystematicCount);

    /// <summary>
    /// Diagnostyka ciągu BS/FS: domknięcie vs tolerancja, skoki ΔH, nierównowaga ramion,
    /// dryf kumulatywny (systematyka), testy 3σ / Baarda na residuach stanowisk.
    /// </summary>
    public static Report DiagnoseChain(
        LevelingCalculator.Result chain,
        IReadOnlyList<LevelingCalculator.Sight> sights,
        double technicalToleranceCoeffMm = 20.0,
        double grossMisclosureFactor = 3.0)
    {
        var flags = new List<Flag>();
        double Lkm = Math.Max(chain.TotalDistance, 1e-6) / 1000.0;
        double fDopMm = technicalToleranceCoeffMm * Math.Sqrt(Lkm);
        double fMm = Math.Abs(chain.Misclosure) * 1000.0;

        // Domknięcie — gruby gdy >> f_dop; systematyczny gdy lekko poza
        if (Math.Abs(chain.Misclosure) > 1e-12 || chain.AdjustedMisclosure == 0 && chain.Misclosure != 0)
        {
            if (fMm > grossMisclosureFactor * fDopMm && fDopMm > 0)
            {
                flags.Add(new Flag(
                    "ciąg", "domknięcie", Severity.Gross, fMm, grossMisclosureFactor * fDopMm,
                    "f_h ≫ f_dop",
                    $"Domknięcie f_h={fMm:F1} mm ≫ 3·f_dop={grossMisclosureFactor * fDopMm:F1} mm — błąd gruby w ciągu.",
                    ConfidenceHigh: true));
            }
            else if (fMm > fDopMm && fDopMm > 0)
            {
                flags.Add(new Flag(
                    "ciąg", "domknięcie", Severity.Systematic, fMm, fDopMm,
                    "f_h > f_dop",
                    $"Domknięcie f_h={fMm:F1} mm > f_dop={fDopMm:F1} mm — możliwy błąd systematyczny / tolerancja techniczna.",
                    ConfidenceHigh: true));
            }
        }

        // Residua stanowisk (poprawki z wyrównania) → 3σ / Baarda
        var freeCorr = chain.Heights.Where(h => !h.IsFixed).Select(h => h.Correction).ToArray();
        var labels = chain.Heights.Where(h => !h.IsFixed).Select(h => h.Point).ToArray();
        if (freeCorr.Length >= 3)
        {
            AppendResidualOutliers(flags, freeCorr, labels, "stanowisko");
        }

        // Skoki ΔH między sąsiednimi celowymi (gruby: |ΔH_i − median| > 5·MAD
        // lub przy MAD≈0 absolutny próg — klasyczny „zły odczyt łaty”).
        if (sights.Count >= 3)
        {
            var dhs = sights.Select(s => s.Backsight - s.Foresight).ToArray();
            double med = Median(dhs);
            double[] absDev = dhs.Select(d => Math.Abs(d - med)).ToArray();
            double mad = Median(absDev);
            double sigma = mad > 1e-6 ? 1.4826 * mad : StdDev(dhs);
            const double absGrossM = 0.15; // 15 cm vs mediana przy powtarzalnych ΔH
            for (int i = 0; i < dhs.Length; i++)
            {
                double absJump = Math.Abs(dhs[i] - med);
                string lab = $"{sights[i].FromStation}→{sights[i].ToPoint}";
                double z = sigma > 1e-9 ? absJump / sigma : (absJump > absGrossM ? 99 : 0);
                if (z > 5.0 || absJump > absGrossM * 2)
                {
                    flags.Add(new Flag(
                        "obserwacja", lab, Severity.Gross, Math.Max(z, absJump), 5.0, "MAD-z/ΔH",
                        $"Skok ΔH={dhs[i]:F4} m (Δmed={absJump:F4} m, z={z:F1}) — prawdopodobny błąd gruby odczytu BS/FS.",
                        ConfidenceHigh: true));
                }
                else if (z > 3.5 || absJump > absGrossM)
                {
                    flags.Add(new Flag(
                        "obserwacja", lab, Severity.Systematic, Math.Max(z, absJump), 3.5, "MAD-z/ΔH",
                        $"Podejrzany ΔH={dhs[i]:F4} m (Δmed={absJump:F4} m, z={z:F1}) — sprawdź odczyt / refrakcję.",
                        ConfidenceHigh: absJump > absGrossM));
                }
            }
        }

        // Nierównowaga ramion BS/FS (systematyka refrakcji / krzywizny)
        DiagnoseArmImbalance(flags, sights);

        // Dryf kumulatywny poprawek ~ proporcjonalny do L (systematyka)
        DiagnoseCumulativeDrift(flags, chain);

        return BuildReport(flags, "ciągu niwelacyjnego");
    }

    /// <summary>Diagnostyka sieci niwelacyjnej (MNW): residua v/σ, Baarda, m₀.</summary>
    public static Report DiagnoseNetwork(LevelingNetworkAdjuster.Result network)
    {
        var flags = new List<Flag>();
        if (network.Residuals.Count == 0)
            return BuildReport(flags, "sieci niwelacyjnej");

        // m₀ >> 1 przy wagach 1/σ² → problem modelowy / systematyka
        if (network.Redundancy > 0 && network.Sigma0 > 2.5)
        {
            flags.Add(new Flag(
                "sieć", "m₀", Severity.Systematic, network.Sigma0, 2.5, "m₀",
                $"m₀={network.Sigma0:F3} ≫ 1 — możliwe błędy systematyczne lub niedoszacowane σ.",
                ConfidenceHigh: network.Sigma0 > 4.0));
        }
        if (network.Redundancy > 0 && network.Sigma0 > 5.0)
        {
            flags.Add(new Flag(
                "sieć", "m₀", Severity.Gross, network.Sigma0, 5.0, "m₀",
                $"m₀={network.Sigma0:F3} — bardzo silna niespójność sieci (błąd gruby w obserwacjach lub H stałych).",
                ConfidenceHigh: true));
        }

        var std = network.Residuals.Select(r => r.Sigma > 1e-12 ? r.Correction / r.Sigma : 0).ToArray();
        var labels = network.Residuals.Select(r => $"{r.From}→{r.To}").ToArray();
        var v = network.Residuals.Select(r => r.Correction).ToArray();
        var sig = network.Residuals.Select(r => Math.Max(r.Sigma, 1e-6)).ToArray();

        // 3σ na v/σ
        for (int i = 0; i < std.Length; i++)
        {
            double a = Math.Abs(std[i]);
            if (a > 4.0)
            {
                flags.Add(new Flag(
                    "obserwacja", labels[i], Severity.Gross, a, 4.0, "3σ/Baarda-lite",
                    $"v/σ={std[i]:F2} (v={v[i] * 1000:F1} mm) — błąd gruby w obserwacji ΔH.",
                    ConfidenceHigh: true));
            }
            else if (a > 2.5)
            {
                flags.Add(new Flag(
                    "obserwacja", labels[i], Severity.Systematic, a, 2.5, "3σ",
                    $"v/σ={std[i]:F2} — podejrzenie błędu systematycznego / słabej obserwacji.",
                    ConfidenceHigh: a > 3.0));
            }
        }

        // Baarda przy qvv≈1
        if (std.Length >= 3)
        {
            var baarda = StatisticalGeodesyToolkit.BaardaDataSnooping(v, sig, Enumerable.Repeat(1.0, v.Length).ToArray(), labels, 0.001);
            foreach (var hit in baarda.Where(h => h.IsOutlier))
            {
                if (flags.Any(f => f.Label == hit.Label && f.Severity == Severity.Gross))
                    continue;
                flags.Add(new Flag(
                    "obserwacja", hit.Label, Severity.Gross, hit.Statistic, hit.Critical,
                    "Baarda",
                    $"Baarda w={hit.Statistic:F2} > {hit.Critical:F2} — błąd gruby ({hit.Label}).",
                    ConfidenceHigh: true));
            }
        }

        return BuildReport(flags, "sieci niwelacyjnej");
    }

    /// <summary>
    /// Kontrola między obserwacjami w ciągu: porównanie ΔH z niezależnym pomiarem
    /// (np. tachymetria / GNSS) — gruby gdy |Δ| > próg.
    /// </summary>
    public static Report DiagnoseBetweenObservations(
        IReadOnlyList<(string From, string To, double DhPrimary, double DhCheck, double? SigmaMeters)> pairs,
        double grossThresholdSigma = 4.0,
        double systematicThresholdSigma = 2.0)
    {
        var flags = new List<Flag>();
        foreach (var p in pairs)
        {
            double sigma = p.SigmaMeters is > 0 ? p.SigmaMeters.Value : 0.005;
            double diff = p.DhPrimary - p.DhCheck;
            double z = Math.Abs(diff) / sigma;
            string lab = $"{p.From}→{p.To}";
            if (z > grossThresholdSigma)
            {
                flags.Add(new Flag(
                    "porównanie", lab, Severity.Gross, z, grossThresholdSigma, "Δ metod",
                    $"|ΔH_niw−ΔH_kontr|={Math.Abs(diff) * 1000:F1} mm (z={z:F1}) — błąd gruby między metodami.",
                    ConfidenceHigh: true));
            }
            else if (z > systematicThresholdSigma)
            {
                flags.Add(new Flag(
                    "porównanie", lab, Severity.Systematic, z, systematicThresholdSigma, "Δ metod",
                    $"Rozbieżność metod {Math.Abs(diff) * 1000:F1} mm (z={z:F1}) — możliwa systematyka / refrakcja.",
                    ConfidenceHigh: z > 2.5));
            }
        }
        return BuildReport(flags, "porównania obserwacji");
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    static void AppendResidualOutliers(List<Flag> flags, double[] residuals, string[] labels, string scope)
    {
        var analysis = StatisticalGeodesyToolkit.AnalyzeResiduals(residuals, labels, alphaOutlier: 0.05, alphaBaarda: 0.001);
        foreach (var hit in analysis.ThreeSigma.Where(h => h.IsOutlier)
                     .Concat(analysis.Baarda.Where(h => h.IsOutlier)))
        {
            bool already = flags.Any(f => f.Label == hit.Label && f.Severity == Severity.Gross);
            if (already) continue;
            flags.Add(new Flag(
                scope, hit.Label, Severity.Gross, hit.Statistic, hit.Critical, hit.TestName,
                $"Residuum {hit.Label}: {hit.TestName}={hit.Statistic:F2} — błąd gruby na stanowisku.",
                ConfidenceHigh: true));
        }
        // Systematyka: skośność residuów (jednostronny dryf)
        if (Math.Abs(analysis.Stats.Skewness) > 1.0 && residuals.Length >= 5)
        {
            flags.Add(new Flag(
                scope, "skośność", Severity.Systematic, analysis.Stats.Skewness, 1.0, "skew",
                $"Skośność residuów={analysis.Stats.Skewness:F2} — możliwy błąd systematyczny w ciągu.",
                ConfidenceHigh: Math.Abs(analysis.Stats.Skewness) > 1.5));
        }
    }

    static void DiagnoseArmImbalance(List<Flag> flags, IReadOnlyList<LevelingCalculator.Sight> sights)
    {
        // Przybliżenie: naprzemienne From→To; odległości celowych — brak osobnych d_BS/d_FS,
        // więc patrzymy na zmienność d i skumulowaną asymetrię długości odcinków.
        if (sights.Count < 2) return;
        double[] d = sights.Select(s => s.DistanceMeters).ToArray();
        double mean = d.Average();
        if (!(mean > 0)) return;
        double maxImbalance = 0;
        string worst = "";
        for (int i = 0; i + 1 < d.Length; i += 2)
        {
            double imb = Math.Abs(d[i] - d[i + 1]);
            if (imb > maxImbalance)
            {
                maxImbalance = imb;
                worst = $"{sights[i].FromStation}/{sights[i].ToPoint}↔{sights[i + 1].ToPoint}";
            }
        }
        // Heurystyka: |d1−d2| > 20 m przy typowej niwelacji → systematyka refrakcji
        if (maxImbalance > 40)
        {
            flags.Add(new Flag(
                "stanowisko", worst, Severity.Systematic, maxImbalance, 40, "ramiona",
                $"|d₁−d₂|≈{maxImbalance:F1} m — silna nierównowaga ramion (refrakcja/krzywizna).",
                ConfidenceHigh: maxImbalance > 60));
        }
        else if (maxImbalance > 20)
        {
            flags.Add(new Flag(
                "stanowisko", worst, Severity.Systematic, maxImbalance, 20, "ramiona",
                $"|d₁−d₂|≈{maxImbalance:F1} m — umiarkowana nierównowaga ramion (heurystyka).",
                ConfidenceHigh: false));
        }
    }

    static void DiagnoseCumulativeDrift(List<Flag> flags, LevelingCalculator.Result chain)
    {
        var free = chain.Heights.Where(h => !h.IsFixed).ToList();
        if (free.Count < 4) return;
        // Korelacja |poprawki| z indeksem stanowiska — monotoniczny dryf
        double n = free.Count;
        double sumX = 0, sumY = 0, sumXX = 0, sumXY = 0;
        for (int i = 0; i < free.Count; i++)
        {
            double x = i;
            double y = free[i].Correction * 1000.0; // mm
            sumX += x; sumY += y; sumXX += x * x; sumXY += x * y;
        }
        double denom = n * sumXX - sumX * sumX;
        if (Math.Abs(denom) < 1e-12) return;
        double slope = (n * sumXY - sumX * sumY) / denom; // mm / stanowisko
        double a = (sumY - slope * sumX) / n;
        double meanY = sumY / n;
        double ssTot = 0, ssRes = 0;
        for (int i = 0; i < free.Count; i++)
        {
            double y = free[i].Correction * 1000.0;
            ssTot += (y - meanY) * (y - meanY);
            double e = y - (a + slope * i);
            ssRes += e * e;
        }
        double r2 = ssTot > 1e-9 ? 1.0 - ssRes / ssTot : 0;
        if (Math.Abs(slope) > 0.5 && r2 > 0.6)
        {
            flags.Add(new Flag(
                "ciąg", "dryf", Severity.Systematic, slope, 0.5, "trend poprawek",
                $"Trend poprawek ≈ {slope:F2} mm/stanowisko (R²={r2:F2}) — błąd systematyczny (heurystyka).",
                ConfidenceHigh: r2 > 0.8 && Math.Abs(slope) > 1.0));
        }
    }

    static Report BuildReport(List<Flag> flags, string subject)
    {
        // Dedup: prefer Gross over Systematic for same label+scope
        var dedup = flags
            .GroupBy(f => (f.Scope, f.Label, f.TestName))
            .Select(g => g.OrderByDescending(f => f.Severity).First())
            .OrderByDescending(f => f.Severity)
            .ThenBy(f => f.Label, StringComparer.Ordinal)
            .ToList();

        int gross = dedup.Count(f => f.Severity == Severity.Gross);
        int sys = dedup.Count(f => f.Severity == Severity.Systematic);
        var sb = new StringBuilder();
        sb.AppendLine($"Diagnostyka błędów — {subject}");
        sb.AppendLine($"Grube (czerwone): {gross}  |  Systematyczne (żółte): {sys}");
        sb.AppendLine("Kolor | Zakres | Etykieta | Test | Opis");
        foreach (var f in dedup)
        {
            string color = f.Severity == Severity.Gross ? "CZERWONY" :
                f.Severity == Severity.Systematic ? "ŻÓŁTY" : "—";
            string conf = f.ConfidenceHigh ? "" : " [heurystyka]";
            sb.AppendLine($"{color} | {f.Scope} | {f.Label} | {f.TestName} | {f.Message}{conf}");
        }
        if (dedup.Count == 0)
            sb.AppendLine("Brak wykrytych błędów grubych/systematycznych.");

        string summary = gross + sys == 0
            ? $"Diagnostyka {subject}: OK (brak flag)"
            : $"Diagnostyka {subject}: {gross} grubych (czerwone), {sys} systematycznych (żółte)";
        return new Report(dedup, sb.ToString(), summary, gross, sys);
    }

    static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return 0;
        var s = values.OrderBy(v => v).ToArray();
        int m = s.Length / 2;
        return s.Length % 2 == 0 ? 0.5 * (s[m - 1] + s[m]) : s[m];
    }

    static double StdDev(IReadOnlyList<double> values)
    {
        if (values.Count < 2) return 0;
        double mean = values.Average();
        double ss = values.Sum(v => (v - mean) * (v - mean));
        return Math.Sqrt(ss / (values.Count - 1));
    }
}
