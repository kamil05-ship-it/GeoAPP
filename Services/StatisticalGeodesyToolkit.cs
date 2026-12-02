using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Narzędzia analizy statystycznej w geodezji: residua, outliers (3σ / τ / Baarda),
/// test χ² jednostki wagowej, test F modeli, normalność residuów.
/// </summary>
public static class StatisticalGeodesyToolkit
{
    public readonly record struct ResidualStats(
        int Count,
        double Mean,
        double Rms,
        double Sigma,
        double Skewness,
        double KurtosisExcess,
        double Min,
        double Max,
        double Median);

    public readonly record struct OutlierHit(
        int Index,
        string Label,
        double Value,
        double Statistic,
        double Critical,
        string TestName,
        bool IsOutlier);

    public readonly record struct HypothesisTestResult(
        string Name,
        double Statistic,
        double Critical,
        double PValueApprox,
        bool RejectNull,
        string NullHypothesis,
        string Detail);

    public readonly record struct AnalysisResult(
        ResidualStats Stats,
        IReadOnlyList<OutlierHit> ThreeSigma,
        IReadOnlyList<OutlierHit> TauTest,
        IReadOnlyList<OutlierHit> Baarda,
        HypothesisTestResult? ChiSquareUnitWeight,
        HypothesisTestResult? Normality,
        string Protocol,
        string Summary);

    public static ResidualStats ComputeStats(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            throw new ArgumentException("Brak wartości do analizy.");

        int n = values.Count;
        double mean = values.Average();
        double sum2 = values.Sum(v => (v - mean) * (v - mean));
        double sumSq = values.Sum(v => v * v);
        double rms = Math.Sqrt(sumSq / n);
        double sigma = n > 1 ? Math.Sqrt(sum2 / (n - 1)) : 0;

        double m3 = 0, m4 = 0;
        foreach (double v in values)
        {
            double d = v - mean;
            m3 += d * d * d;
            m4 += d * d * d * d;
        }

        double skew = 0, kurt = 0;
        if (n >= 3 && sigma > 1e-18)
        {
            skew = (m3 / n) / (sigma * sigma * sigma);
            // excess kurtosis (normal ≈ 0)
            kurt = (m4 / n) / (sigma * sigma * sigma * sigma) - 3.0;
        }

        var sorted = values.OrderBy(v => v).ToArray();
        double median = n % 2 == 1
            ? sorted[n / 2]
            : 0.5 * (sorted[n / 2 - 1] + sorted[n / 2]);

        return new ResidualStats(n, mean, rms, sigma, skew, kurt, sorted[0], sorted[^1], median);
    }

    /// <summary>
    /// Test 3σ na standaryzowanych residuach (N(0,1)): |v| &gt; k.
    /// Gdy <paramref name="useSampleSigma"/> = true, używa σ z próby (słabsze przy grubych błędach).
    /// </summary>
    public static IReadOnlyList<OutlierHit> ThreeSigmaTest(
        IReadOnlyList<double> values,
        IReadOnlyList<string>? labels = null,
        double kSigma = 3.0,
        bool useSampleSigma = false)
    {
        double center = 0;
        double sigma = 1.0;
        if (useSampleSigma)
        {
            var stats = ComputeStats(values);
            center = stats.Mean;
            sigma = Math.Max(stats.Sigma, 1e-18);
        }
        double crit = Math.Abs(kSigma) * sigma;
        var hits = new List<OutlierHit>(values.Count);
        for (int i = 0; i < values.Count; i++)
        {
            double t = Math.Abs(values[i] - center);
            hits.Add(new OutlierHit(
                i, LabelOf(labels, i), values[i], t / Math.Max(sigma, 1e-18), Math.Abs(kSigma),
                $"{kSigma:0.#}σ", t > crit));
        }
        return hits;
    }

    /// <summary>
    /// Test τ Pope’a na standaryzowanych residuach (aproksymacja krytyczna).
    /// H₀: brak błędu grubego; odrzuć gdy |τ| &gt; τ_crit(α,n).
    /// </summary>
    public static IReadOnlyList<OutlierHit> TauTest(
        IReadOnlyList<double> standardizedResiduals,
        IReadOnlyList<string>? labels = null,
        double alpha = 0.05)
    {
        int n = standardizedResiduals.Count;
        if (n < 3)
            throw new ArgumentException("Test τ wymaga co najmniej 3 residuów.");

        var stats = ComputeStats(standardizedResiduals);
        double sigma = Math.Max(stats.Sigma, 1e-18);
        double tauCrit = TauCritical(n, alpha);
        var hits = new List<OutlierHit>(n);
        for (int i = 0; i < n; i++)
        {
            double tau = Math.Abs(standardizedResiduals[i] - stats.Mean) / sigma;
            hits.Add(new OutlierHit(
                i, LabelOf(labels, i), standardizedResiduals[i], tau, tauCrit, "τ Pope", tau > tauCrit));
        }
        return hits;
    }

    /// <summary>
    /// Baarda data snooping: w_i = v_i / (σ_i √q_vv,i). Krytyczna ≈ √χ²_α,1.
    /// Gdy qvv nieznane, podaj qvv=1 dla standaryzowanych v/σ.
    /// </summary>
    public static IReadOnlyList<OutlierHit> BaardaDataSnooping(
        IReadOnlyList<double> residuals,
        IReadOnlyList<double> sigmas,
        IReadOnlyList<double> qvv,
        IReadOnlyList<string>? labels = null,
        double alpha = 0.001)
    {
        if (residuals.Count != sigmas.Count || residuals.Count != qvv.Count)
            throw new ArgumentException("Residua, σ i qvv muszą mieć tę samą długość.");

        double uCrit = Math.Sqrt(ChiSquareCritical(1, alpha));
        var hits = new List<OutlierHit>(residuals.Count);
        for (int i = 0; i < residuals.Count; i++)
        {
            if (!(sigmas[i] > 0) || !(qvv[i] > 0))
                throw new ArgumentException($"σ i qvv muszą być dodatnie (i={i}).");
            double w = Math.Abs(residuals[i]) / (sigmas[i] * Math.Sqrt(qvv[i]));
            hits.Add(new OutlierHit(
                i, LabelOf(labels, i), residuals[i], w, uCrit, "Baarda w", w > uCrit));
        }
        return hits;
    }

    /// <summary>
    /// Test χ² jednostki wagowej: H₀: m₀ = σ₀_a_priori.
    /// Statystyka χ² = r · (m₀/σ₀)²; dwustronny przy α.
    /// </summary>
    public static HypothesisTestResult ChiSquareUnitWeightTest(
        double sigma0,
        double aprioriSigma0,
        int redundancy,
        double alpha = 0.05)
    {
        if (redundancy <= 0)
            throw new ArgumentException("Stopnie swobody r muszą być > 0.");
        if (!(aprioriSigma0 > 0))
            throw new ArgumentException("σ₀ a priori musi być dodatnie.");

        double ratio = sigma0 / aprioriSigma0;
        double chi2 = redundancy * ratio * ratio;
        double lo = ChiSquareCriticalLower(redundancy, alpha);
        double hi = ChiSquareCritical(redundancy, alpha);
        bool reject = chi2 < lo || chi2 > hi;
        double pApprox = ChiSquareTwoSidedPApprox(chi2, redundancy);

        return new HypothesisTestResult(
            "χ² jednostki wagowej",
            chi2,
            hi,
            pApprox,
            reject,
            "H₀: m₀ = σ₀ (model i wagi poprawne)",
            $"χ²={chi2.ToString("F3", CultureInfo.InvariantCulture)}, " +
            $"przedział ({lo.ToString("F3", CultureInfo.InvariantCulture)}; {hi.ToString("F3", CultureInfo.InvariantCulture)}), " +
            $"r={redundancy}, m₀={sigma0.ToString("F5", CultureInfo.InvariantCulture)}, " +
            $"σ₀={aprioriSigma0.ToString("F5", CultureInfo.InvariantCulture)}");
    }

    /// <summary>
    /// Test F porównania modeli: F = (Ω₁/r₁) / (Ω₂/r₂), gdzie Ω = vᵀPv ≈ r·m₀².
    /// H₀: modele równoważne (wariancje jednostkowe równe).
    /// </summary>
    public static HypothesisTestResult FTestModelComparison(
        double sigma0Model1,
        int redundancy1,
        double sigma0Model2,
        int redundancy2,
        double alpha = 0.05)
    {
        if (redundancy1 <= 0 || redundancy2 <= 0)
            throw new ArgumentException("Oba modele muszą mieć r > 0.");
        double s1 = Math.Max(sigma0Model1 * sigma0Model1, 1e-30);
        double s2 = Math.Max(sigma0Model2 * sigma0Model2, 1e-30);
        double f = s1 / s2;
        // Krytyczna F_{α/2} i F_{1−α/2} — używamy górnej dla dwustronnego (max(F,1/F))
        double fStat = Math.Max(f, 1.0 / f);
        double fCrit = FCritical(redundancy1, redundancy2, alpha / 2.0);
        bool reject = fStat > fCrit;

        return new HypothesisTestResult(
            "Test F modeli",
            fStat,
            fCrit,
            double.NaN,
            reject,
            "H₀: σ₀₁² = σ₀₂² (modele równoważne)",
            $"F*={fStat.ToString("F3", CultureInfo.InvariantCulture)} (F={f.ToString("F3", CultureInfo.InvariantCulture)}), " +
            $"Fcrit≈{fCrit.ToString("F3", CultureInfo.InvariantCulture)}, " +
            $"r₁={redundancy1}, r₂={redundancy2}");
    }

    /// <summary>Test Jarque–Bera normalności residuów.</summary>
    public static HypothesisTestResult JarqueBeraNormalityTest(
        IReadOnlyList<double> values,
        double alpha = 0.05)
    {
        var s = ComputeStats(values);
        if (s.Count < 8)
            throw new ArgumentException("Jarque–Bera wymaga co najmniej 8 próbek.");

        double jb = s.Count / 6.0 * (s.Skewness * s.Skewness + 0.25 * s.KurtosisExcess * s.KurtosisExcess);
        double crit = ChiSquareCritical(2, alpha);
        bool reject = jb > crit;
        return new HypothesisTestResult(
            "Jarque–Bera (normalność)",
            jb,
            crit,
            ChiSquareUpperPApprox(jb, 2),
            reject,
            "H₀: residua ~ N(μ,σ²)",
            $"JB={jb.ToString("F3", CultureInfo.InvariantCulture)}, " +
            $"skew={s.Skewness.ToString("F3", CultureInfo.InvariantCulture)}, " +
            $"kurt_ex={s.KurtosisExcess.ToString("F3", CultureInfo.InvariantCulture)}");
    }

    /// <summary>Pełna analiza: statystyki + 3σ + τ + Baarda (qvv=1) + opcjonalnie χ² / JB.</summary>
    public static AnalysisResult AnalyzeResiduals(
        IReadOnlyList<double> standardizedResiduals,
        IReadOnlyList<string>? labels = null,
        double? sigma0 = null,
        double aprioriSigma0 = 1.0,
        int? redundancy = null,
        double alphaOutlier = 0.05,
        double alphaBaarda = 0.001,
        double alphaHypothesis = 0.05)
    {
        var stats = ComputeStats(standardizedResiduals);
        var three = ThreeSigmaTest(standardizedResiduals, labels);
        var tau = TauTest(standardizedResiduals, labels, alphaOutlier);
        var ones = Enumerable.Repeat(1.0, standardizedResiduals.Count).ToArray();
        var baarda = BaardaDataSnooping(standardizedResiduals, ones, ones, labels, alphaBaarda);

        HypothesisTestResult? chi = null;
        if (sigma0 is double m0 && redundancy is int r && r > 0)
            chi = ChiSquareUnitWeightTest(m0, aprioriSigma0, r, alphaHypothesis);

        HypothesisTestResult? norm = null;
        if (standardizedResiduals.Count >= 8)
            norm = JarqueBeraNormalityTest(standardizedResiduals, alphaHypothesis);

        string protocol = FormatProtocol(stats, three, tau, baarda, chi, norm);
        int nOut = three.Count(h => h.IsOutlier);
        return new AnalysisResult(
            stats, three, tau, baarda, chi, norm, protocol,
            $"Analiza statystyczna — n={stats.Count}, RMS={stats.Rms:F4}, σ={stats.Sigma:F4}, outliers 3σ={nOut}");
    }

    /// <summary>Analiza residuów MNW (v/σ + Baarda z qvv z diagnostyki).</summary>
    public static AnalysisResult AnalyzeFromMnw(
        NetworkLeastSquaresAdjuster.Result adjustment,
        IReadOnlyList<double>? qvv = null,
        double aprioriSigma0 = 1.0,
        double alphaOutlier = 0.05,
        double alphaBaarda = 0.001,
        double alphaHypothesis = 0.05)
    {
        var std = adjustment.Residuals.Select(r => r.Correction / r.Sigma).ToList();
        var labels = adjustment.Residuals.Select(FormatResidualLabel).ToList();
        var stats = ComputeStats(std);
        var three = ThreeSigmaTest(std, labels);
        var tau = TauTest(std, labels, alphaOutlier);

        IReadOnlyList<OutlierHit> baarda;
        if (qvv is not null && qvv.Count == adjustment.Residuals.Count)
        {
            var v = adjustment.Residuals.Select(r => r.Correction).ToList();
            var s = adjustment.Residuals.Select(r => r.Sigma).ToList();
            baarda = BaardaDataSnooping(v, s, qvv, labels, alphaBaarda);
        }
        else
        {
            var ones = Enumerable.Repeat(1.0, std.Count).ToArray();
            baarda = BaardaDataSnooping(std, ones, ones, labels, alphaBaarda);
        }

        HypothesisTestResult? chi = adjustment.Redundancy > 0
            ? ChiSquareUnitWeightTest(adjustment.Sigma0, aprioriSigma0, adjustment.Redundancy, alphaHypothesis)
            : null;
        HypothesisTestResult? norm = std.Count >= 8
            ? JarqueBeraNormalityTest(std, alphaHypothesis)
            : null;
        string protocol = FormatProtocol(stats, three, tau, baarda, chi, norm);
        return new AnalysisResult(
            stats, three, tau, baarda, chi, norm, protocol,
            $"Analiza statystyczna MNW — n={stats.Count}, m₀={adjustment.Sigma0:F4}, r={adjustment.Redundancy}");
    }

    // ── Krytyczne / aproksymacje ──────────────────────────────────────────────

    /// <summary>Krytyczna τ (Pope) — aproksymacja z t-Studenta / √n.</summary>
    public static double TauCritical(int n, double alpha)
    {
        if (n < 3) throw new ArgumentOutOfRangeException(nameof(n));
        // τ = t_{α/(2n), n−2} · √(n−1) / √(n−2 + t²)  (klasyczna formuła Pope’a)
        double t = StudentTCritical(n - 2, alpha / (2.0 * n));
        double num = t * Math.Sqrt(n - 1.0);
        double den = Math.Sqrt(n - 2.0 + t * t);
        return num / den;
    }

    public static double ChiSquareCritical(int dof, double alphaUpper)
    {
        if (dof <= 0) throw new ArgumentOutOfRangeException(nameof(dof));
        if (alphaUpper <= 0 || alphaUpper >= 1) throw new ArgumentOutOfRangeException(nameof(alphaUpper));
        // Wilson–Hilferty: (χ²/ν)^{1/3} ≈ 1 − 2/(9ν) + z √(2/(9ν))
        double z = StandardNormalQuantile(1.0 - alphaUpper);
        double a = 2.0 / (9.0 * dof);
        double cube = 1.0 - a + z * Math.Sqrt(a);
        return dof * cube * cube * cube;
    }

    public static double ChiSquareCriticalLower(int dof, double alphaTwoSided)
    {
        double alphaLower = alphaTwoSided / 2.0;
        double z = StandardNormalQuantile(alphaLower);
        double a = 2.0 / (9.0 * dof);
        double cube = 1.0 - a + z * Math.Sqrt(a);
        return Math.Max(0, dof * cube * cube * cube);
    }

    public static double FCritical(int d1, int d2, double alphaUpper)
    {
        // Przybliżenie: F ≈ exp(2z √(1/(2ν1−1)+1/(2ν2−1)) …) — Fisher
        // Prostsza: χ²/ν stosunek z korekcją
        double z = StandardNormalQuantile(1.0 - alphaUpper);
        double a = 2.0 / (9.0 * d1);
        double b = 2.0 / (9.0 * d2);
        double num = (1 - b) * (1 - b) - z * z * b;
        // Paulson / Fisher approximation for upper F
        double h = 2.0 / (9.0 * d2);
        double k = 2.0 / (9.0 * d1);
        double denom = 1.0 - h;
        double u = z;
        double w = u * Math.Sqrt(h + k * denom * denom) ;
        // Alternative stable form (Fisher):
        double lambda = (u * u * k + denom * denom) ;
        // Use Fisher transformation approximation:
        double f = Math.Exp(2.0 * z * Math.Sqrt(0.5 / d1 + 0.5 / d2)
            - (1.0 / d1 - 1.0 / d2) / 3.0);
        // Blend with Wilson-like for better mid-dof:
        double cubeRoot = (1 - a) / (1 - b) + z * Math.Sqrt(a + b * ((1 - a) / (1 - b)) * ((1 - a) / (1 - b)));
        if (cubeRoot > 0)
        {
            double fWh = cubeRoot * cubeRoot * cubeRoot;
            if (double.IsFinite(fWh) && fWh > 0)
                return 0.5 * (f + fWh);
        }
        _ = (num, w, lambda); // silence unused in alternate branches
        return Math.Max(1.0, f);
    }

    public static double StandardNormalQuantile(double p)
    {
        // Acklam rational approximation
        if (p <= 0 || p >= 1) throw new ArgumentOutOfRangeException(nameof(p));
        double[] a = [ -3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02,
            1.383577459334152e+02, -3.066479806614716e+01, 2.506628277459239e+00 ];
        double[] b = [ -5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02,
            6.680131188771972e+01, -1.328068155288572e+01 ];
        double[] c = [ -7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00,
            -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00 ];
        double[] d = [ 7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00,
            3.754408661907416e+00 ];

        const double pLow = 0.02425;
        const double pHigh = 1 - pLow;
        if (p < pLow)
        {
            double q = Math.Sqrt(-2 * Math.Log(p));
            return (((((c[0]*q+c[1])*q+c[2])*q+c[3])*q+c[4])*q+c[5]) /
                   ((((d[0]*q+d[1])*q+d[2])*q+d[3])*q+1);
        }
        if (p <= pHigh)
        {
            double q = p - 0.5;
            double r = q * q;
            return (((((a[0]*r+a[1])*r+a[2])*r+a[3])*r+a[4])*r+a[5]) * q /
                   (((((b[0]*r+b[1])*r+b[2])*r+b[3])*r+b[4])*r+1);
        }
        {
            double q = Math.Sqrt(-2 * Math.Log(1 - p));
            return -(((((c[0]*q+c[1])*q+c[2])*q+c[3])*q+c[4])*q+c[5]) /
                    ((((d[0]*q+d[1])*q+d[2])*q+d[3])*q+1);
        }
    }

    public static double StudentTCritical(int dof, double alphaUpper)
    {
        // Cornish–Fisher / Hill approximation from normal quantile
        double z = StandardNormalQuantile(1.0 - alphaUpper);
        double g1 = (z * z * z + z) / (4.0 * dof);
        double g2 = (5 * z * z * z * z * z + 16 * z * z * z + 3 * z) / (96.0 * dof * dof);
        return z + g1 + g2;
    }

    private static double ChiSquareUpperPApprox(double x, int dof)
    {
        // Wilson–Hilferty → Φ
        if (x <= 0) return 1;
        double a = 2.0 / (9.0 * dof);
        double cube = Math.Pow(x / dof, 1.0 / 3.0);
        double z = (cube - (1 - a)) / Math.Sqrt(a);
        return 1.0 - Phi(z);
    }

    private static double ChiSquareTwoSidedPApprox(double x, int dof)
    {
        double a = 2.0 / (9.0 * dof);
        double cube = Math.Pow(Math.Max(x, 0) / dof, 1.0 / 3.0);
        double z = Math.Abs((cube - (1 - a)) / Math.Sqrt(a));
        return 2.0 * (1.0 - Phi(z));
    }

    private static double Phi(double z)
    {
        // Abramowitz & Stegun 26.2.17
        double t = 1.0 / (1.0 + 0.2316419 * Math.Abs(z));
        double d = 0.3989422804014327 * Math.Exp(-0.5 * z * z);
        double p = d * t * (0.319381530 + t * (-0.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
        return z >= 0 ? 1 - p : p;
    }

    private static string LabelOf(IReadOnlyList<string>? labels, int i) =>
        labels is not null && i < labels.Count ? labels[i] : $"#{i + 1}";

    private static string FormatResidualLabel(NetworkLeastSquaresAdjuster.Residual r)
    {
        string kind = r.Kind switch
        {
            NetworkLeastSquaresAdjuster.ObservationKind.Distance => "odl.",
            NetworkLeastSquaresAdjuster.ObservationKind.HorizontalAngle => "kąt",
            NetworkLeastSquaresAdjuster.ObservationKind.Direction => "kier.",
            _ => "?"
        };
        return $"{kind} {r.Station}→{r.Target}";
    }

    private static string FormatProtocol(
        ResidualStats stats,
        IReadOnlyList<OutlierHit> three,
        IReadOnlyList<OutlierHit> tau,
        IReadOnlyList<OutlierHit> baarda,
        HypothesisTestResult? chi,
        HypothesisTestResult? norm)
    {
        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  ANALIZA STATYSTYCZNA (GEODEZJA)");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"Data: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();
        sb.AppendLine("1. STATYSTYKI RESIDUÓW");
        sb.AppendLine($"   n = {stats.Count}");
        sb.AppendLine($"   średnia = {stats.Mean.ToString("G6", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"   RMS = {stats.Rms.ToString("G6", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"   σ = {stats.Sigma.ToString("G6", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"   mediana = {stats.Median.ToString("G6", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"   min/max = {stats.Min.ToString("G6", CultureInfo.InvariantCulture)} / {stats.Max.ToString("G6", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"   skośność = {stats.Skewness.ToString("F4", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"   kurtoza (excess) = {stats.KurtosisExcess.ToString("F4", CultureInfo.InvariantCulture)}");
        sb.AppendLine();
        sb.AppendLine("2. OUTLIERY");
        AppendOutliers(sb, "3σ", three);
        AppendOutliers(sb, "τ Pope", tau);
        AppendOutliers(sb, "Baarda", baarda);
        sb.AppendLine();
        sb.AppendLine("3. TESTY HIPOTEZ");
        if (chi is HypothesisTestResult c)
            sb.AppendLine($"   {c.Name}: {(c.RejectNull ? "ODRZUĆ H₀" : "brak podstaw do odrzucenia H₀")} — {c.Detail}");
        else
            sb.AppendLine("   χ² jednostki wagowej: (brak m₀/r)");
        if (norm is HypothesisTestResult n)
            sb.AppendLine($"   {n.Name}: {(n.RejectNull ? "ODRZUĆ H₀" : "brak podstaw do odrzucenia H₀")} — {n.Detail}");
        else
            sb.AppendLine("   Normalność: (za mało próbek na JB, n<8)");
        sb.AppendLine();
        sb.AppendLine("═══════════════════════════════════════════");
        return sb.ToString();
    }

    private static void AppendOutliers(StringBuilder sb, string title, IReadOnlyList<OutlierHit> hits)
    {
        var bad = hits.Where(h => h.IsOutlier).ToList();
        sb.AppendLine($"   {title}: wykryto {bad.Count} / {hits.Count}");
        foreach (var h in bad.OrderByDescending(h => h.Statistic).Take(12))
        {
            sb.AppendLine(
                $"      ⚠ {h.Label}: wartość={h.Value.ToString("G5", CultureInfo.InvariantCulture)}, " +
                $"stat={h.Statistic.ToString("F3", CultureInfo.InvariantCulture)} > {h.Critical.ToString("F3", CultureInfo.InvariantCulture)}");
        }
    }
}
