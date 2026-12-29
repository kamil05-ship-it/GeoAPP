using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Analiza dokładnościowa w stylu obliczenia / układy współrzędnych:
/// elipsy błędów z Qxx lub wzorów klasycznych, dokładność względna, mP, regiony ufności.
/// </summary>
public static class AccuracyAnalysisService
{
    public readonly record struct PointCovariance(
        string PointNumber,
        double Qxx,
        double Qyy,
        double Qxy);

    public readonly record struct PositionalAccuracy(
        string PointNumber,
        double Mx,
        double My,
        double Mp,
        double SemiMajor,
        double SemiMinor,
        double OrientationRadians,
        double ConfidenceScale);

    public readonly record struct RelativeAccuracy(
        string PointA,
        string PointB,
        double DistanceMeters,
        double Md,
        double RelativePpm,
        double MxRel,
        double MyRel,
        double MpRel,
        double SemiMajor,
        double SemiMinor,
        double OrientationRadians);

    public readonly record struct AnalysisResult(
        double Sigma0,
        double ConfidenceLevel,
        double ConfidenceScale,
        int ObservationCount,
        int UnknownCount,
        int Redundancy,
        IReadOnlyList<PositionalAccuracy> Points,
        IReadOnlyList<RelativeAccuracy> Relatives,
        string Protocol,
        string Summary);

    /// <summary>Skala elipsy dla poziomu ufności p (2D, χ²_{p,2}).</summary>
    public static double ConfidenceScale2D(double confidenceLevel)
    {
        if (confidenceLevel <= 0 || confidenceLevel >= 1)
            throw new ArgumentOutOfRangeException(nameof(confidenceLevel), "Poziom ufności musi być w (0,1).");

        // χ²_p,2 = −2 ln(1−p)
        double chi2 = -2.0 * Math.Log(1.0 - confidenceLevel);
        return Math.Sqrt(chi2);
    }

    public static PositionalAccuracy EllipseFromCofactors(
        string pointNumber,
        double qxx,
        double qyy,
        double qxy,
        double sigma0,
        double confidenceScale = 1.0)
    {
        double s0 = Math.Max(0, sigma0);
        double k = Math.Max(0, confidenceScale);
        double mx = s0 * Math.Sqrt(Math.Max(0, qxx)) * k;
        double my = s0 * Math.Sqrt(Math.Max(0, qyy)) * k;
        double mp = Math.Sqrt(mx * mx + my * my);

        double trace = qxx + qyy;
        double disc = Math.Sqrt(Math.Max(0, (qxx - qyy) * (qxx - qyy) + 4.0 * qxy * qxy));
        double l1 = 0.5 * (trace + disc);
        double l2 = 0.5 * (trace - disc);
        double a = s0 * Math.Sqrt(Math.Max(0, l1)) * k;
        double b = s0 * Math.Sqrt(Math.Max(0, l2)) * k;
        double phi = 0.5 * Math.Atan2(2.0 * qxy, qxx - qyy);

        return new PositionalAccuracy(pointNumber, mx, my, mp, a, b, phi, k);
    }

    /// <summary>Klasyczne wzory z mX, mY, mXY (kowariancja współrzędnych, już w metrach).</summary>
    public static PositionalAccuracy EllipseFromClassic(
        string pointNumber,
        double mx,
        double my,
        double mxy,
        double confidenceScale = 1.0)
    {
        double k = Math.Max(0, confidenceScale);
        // C = [[mx², mxy],[mxy, my²]] → elipsa z wartości własnych
        double cxx = mx * mx;
        double cyy = my * my;
        double cxy = mxy;
        double trace = cxx + cyy;
        double disc = Math.Sqrt(Math.Max(0, (cxx - cyy) * (cxx - cyy) + 4.0 * cxy * cxy));
        double l1 = 0.5 * (trace + disc);
        double l2 = 0.5 * (trace - disc);
        double a = Math.Sqrt(Math.Max(0, l1)) * k;
        double b = Math.Sqrt(Math.Max(0, l2)) * k;
        double phi = 0.5 * Math.Atan2(2.0 * cxy, cxx - cyy);
        double mxK = Math.Abs(mx) * k;
        double myK = Math.Abs(my) * k;
        double mp = Math.Sqrt(mxK * mxK + myK * myK);
        return new PositionalAccuracy(pointNumber, mxK, myK, mp, a, b, phi, k);
    }

    /// <summary>
    /// Propagacja błędu odległości klasyczna (punkty niezależne):
    /// m_d² = (Δx/d)²(mX₁²+mX₂²) + (Δy/d)²(mY₁²+mY₂²).
    /// </summary>
    public static double PropagateDistanceErrorIndependent(
        double x1, double y1, double mx1, double my1,
        double x2, double y2, double mx2, double my2)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        double d = Math.Sqrt(dx * dx + dy * dy);
        if (d < 1e-12)
            throw new ArgumentException("Punkty pokrywają się — odległość nieokreślona.");
        double cx = dx / d;
        double cy = dy / d;
        double md2 = cx * cx * (mx1 * mx1 + mx2 * mx2) + cy * cy * (my1 * my1 + my2 * my2);
        return Math.Sqrt(Math.Max(0, md2));
    }

    public static RelativeAccuracy RelativeFromCofactors(
        string pointA,
        string pointB,
        double xA, double yA,
        double xB, double yB,
        double qAxx, double qAyy, double qAxy,
        double qBxx, double qByy, double qBxy,
        double qABxx, double qAByy, double qABxy,
        double qBAxx, double qBAyy, double qBAxy,
        double sigma0,
        double confidenceScale = 1.0)
    {
        // Q_rel = Q_A + Q_B − Q_AB − Q_BA
        double qRxx = qAxx + qBxx - qABxx - qBAxx;
        double qRyy = qAyy + qByy - qAByy - qBAyy;
        double qRxy = qAxy + qBxy - qABxy - qBAxy;

        var pos = EllipseFromCofactors("Δ", qRxx, qRyy, qRxy, sigma0, confidenceScale);
        double dx = xB - xA;
        double dy = yB - yA;
        double d = Math.Sqrt(dx * dx + dy * dy);
        if (d < 1e-12)
            throw new ArgumentException("Punkty pokrywają się — dokładność względna nieokreślona.");

        // m_d² = [dx, dy] · C_rel · [dx; dy] / d²
        double s0 = Math.Max(0, sigma0);
        double k = Math.Max(0, confidenceScale);
        double cxx = s0 * s0 * qRxx;
        double cyy = s0 * s0 * qRyy;
        double cxy = s0 * s0 * qRxy;
        double md2 = (dx * dx * cxx + 2 * dx * dy * cxy + dy * dy * cyy) / (d * d);
        double md = Math.Sqrt(Math.Max(0, md2)) * k;
        double ppm = d > 0 ? md / d * 1e6 : 0;

        return new RelativeAccuracy(
            pointA, pointB, d, md, ppm,
            pos.Mx, pos.My, pos.Mp,
            pos.SemiMajor, pos.SemiMinor, pos.OrientationRadians);
    }

    /// <summary>Analiza dokładnościowa z wyniku MNW (Qxx + elipsy + pary względne).</summary>
    public static AnalysisResult AnalyzeFromMnw(
        NetworkLeastSquaresAdjuster.Result adjustment,
        IReadOnlyList<NetworkLeastSquaresAdjuster.Point> adjustedPoints,
        IReadOnlyList<NetworkLeastSquaresAdjuster.Observation> observations,
        double confidenceLevel = 0.95,
        IReadOnlyList<(string A, string B)>? relativePairs = null)
    {
        double scale = ConfidenceScale2D(confidenceLevel);
        var (ellipses1Sigma, qxx, freePointNumbers) =
            NetworkLeastSquaresAdjuster.ComputeErrorEllipsesWithIndex(
                adjustedPoints, observations, adjustment.Sigma0);

        var points = new List<PositionalAccuracy>(ellipses1Sigma.Count);
        foreach (var e in ellipses1Sigma)
        {
            points.Add(new PositionalAccuracy(
                e.PointNumber,
                e.Mx * scale,
                e.My * scale,
                e.Mp * scale,
                e.SemiMajorMeters * scale,
                e.SemiMinorMeters * scale,
                e.OrientationRadians,
                scale));
        }

        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < freePointNumbers.Count; i++)
            index[freePointNumbers[i]] = i;

        var coords = adjustedPoints.ToDictionary(
            p => p.Number, p => (p.X, p.Y), StringComparer.Ordinal);

        var relatives = new List<RelativeAccuracy>();
        IEnumerable<(string A, string B)> pairs = relativePairs ??
            EnumerateAdjacentFreePairs(freePointNumbers);

        foreach (var (a, b) in pairs)
        {
            if (!index.TryGetValue(a, out int ia) || !index.TryGetValue(b, out int ib))
                continue;
            if (!coords.TryGetValue(a, out var ca) || !coords.TryGetValue(b, out var cb))
                continue;

            int ax = ia * 2, ay = ia * 2 + 1;
            int bx = ib * 2, by = ib * 2 + 1;
            relatives.Add(RelativeFromCofactors(
                a, b, ca.X, ca.Y, cb.X, cb.Y,
                qxx[ax, ax], qxx[ay, ay], qxx[ax, ay],
                qxx[bx, bx], qxx[by, by], qxx[bx, by],
                qxx[ax, bx], qxx[ay, by], qxx[ax, by],
                qxx[bx, ax], qxx[by, ay], qxx[bx, ay],
                adjustment.Sigma0, scale));
        }

        string protocol = FormatProtocol(
            adjustment, confidenceLevel, scale, points, relatives);

        return new AnalysisResult(
            adjustment.Sigma0,
            confidenceLevel,
            scale,
            adjustment.ObservationCount,
            adjustment.UnknownCount,
            adjustment.Redundancy,
            points,
            relatives,
            protocol,
            $"Analiza dokładnościowa — m₀={adjustment.Sigma0:F4}, punkty={points.Count}, " +
            $"ufność={(confidenceLevel * 100):F0}%, k={scale:F3}");
    }

    /// <summary>Analiza z gotowych elips 1σ (np. z raportu klasycznego) + opcjonalna skala ufności.</summary>
    public static AnalysisResult AnalyzeFromEllipses(
        IReadOnlyList<ClassicalReportBuilder.ErrorEllipse> ellipses1Sigma,
        double sigma0,
        int observationCount,
        int unknownCount,
        int redundancy,
        double confidenceLevel = 0.95)
    {
        double scale = ConfidenceScale2D(confidenceLevel);
        var points = ellipses1Sigma.Select(e => new PositionalAccuracy(
            e.PointNumber,
            e.Mx * scale, e.My * scale, e.Mp * scale,
            e.SemiMajorMeters * scale, e.SemiMinorMeters * scale,
            e.OrientationRadians, scale)).ToList();

        var dummyAdj = new NetworkLeastSquaresAdjuster.Result(
            [], [], observationCount, unknownCount, redundancy, sigma0, "");
        string protocol = FormatProtocol(dummyAdj, confidenceLevel, scale, points, []);
        return new AnalysisResult(
            sigma0, confidenceLevel, scale,
            observationCount, unknownCount, redundancy,
            points, [], protocol,
            $"Analiza dokładnościowa (elipsy) — m₀={sigma0:F4}, punkty={points.Count}, " +
            $"ufność={(confidenceLevel * 100):F0}%");
    }

    private static IEnumerable<(string A, string B)> EnumerateAdjacentFreePairs(
        IReadOnlyList<string> freePointNumbers)
    {
        for (int i = 0; i + 1 < freePointNumbers.Count; i++)
            yield return (freePointNumbers[i], freePointNumbers[i + 1]);
    }

    private static string FormatProtocol(
        NetworkLeastSquaresAdjuster.Result adjustment,
        double confidenceLevel,
        double scale,
        IReadOnlyList<PositionalAccuracy> points,
        IReadOnlyList<RelativeAccuracy> relatives)
    {
        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  ANALIZA DOKŁADNOŚCIOWA (GEODEZJA)");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"Data: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();
        sb.AppendLine("1. PARAMETRY");
        sb.AppendLine($"   n={adjustment.ObservationCount}  u={adjustment.UnknownCount}  r={adjustment.Redundancy}");
        sb.AppendLine($"   m₀ = {adjustment.Sigma0.ToString("F5", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"   Poziom ufności = {(confidenceLevel * 100).ToString("F1", CultureInfo.InvariantCulture)}%  (k₂D={scale.ToString("F4", CultureInfo.InvariantCulture)})");
        sb.AppendLine();
        sb.AppendLine("2. DOKŁADNOŚĆ POZYCYJNA PUNKTÓW");
        sb.AppendLine("   Nr        a [m]      b [m]      φ [ᵍ]     mX [m]    mY [m]    mP [m]");
        foreach (var p in points)
        {
            double phiGon = p.OrientationRadians * 200.0 / Math.PI;
            sb.AppendLine(
                $"   {p.PointNumber,-8} {p.SemiMajor,8:F4}  {p.SemiMinor,8:F4}  {phiGon,8:F2}  " +
                $"{p.Mx,8:F4}  {p.My,8:F4}  {p.Mp,8:F4}");
        }

        sb.AppendLine();
        sb.AppendLine("3. DOKŁADNOŚĆ WZGLĘDNA");
        if (relatives.Count == 0)
            sb.AppendLine("   (brak par wolnych punktów do porównania)");
        else
        {
            sb.AppendLine("   A→B           d [m]     md [m]    ppm      mPΔ [m]   aΔ [m]   bΔ [m]");
            foreach (var r in relatives)
            {
                sb.AppendLine(
                    $"   {r.PointA}→{r.PointB,-8} {r.DistanceMeters,8:F3}  {r.Md,8:F4}  {r.RelativePpm,7:F1}  " +
                    $"{r.MpRel,8:F4}  {r.SemiMajor,7:F4}  {r.SemiMinor,7:F4}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("═══════════════════════════════════════════");
        return sb.ToString();
    }
}
