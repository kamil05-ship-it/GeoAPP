using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Porównanie dwóch zbiorów współrzędnych: match po nazwie / odległości, ΔX/ΔY/ΔH, RMS, outliers,
/// kontrola zgodności z osnową, uśrednianie wieloepokowe z odrzuceniem grubych.
/// </summary>
public static class CoordinateSetComparer
{
    public readonly record struct Point(string Number, double X, double Y, double? H);

    public readonly record struct PairResult(
        string NumberA,
        string NumberB,
        double Dx,
        double Dy,
        double? Dh,
        double Dr,
        bool IsOutlier,
        string MatchMethod);

    public readonly record struct ComparisonResult(
        IReadOnlyList<PairResult> Pairs,
        int MatchedCount,
        int UnmatchedA,
        int UnmatchedB,
        double RmsXy,
        double? RmsH,
        double MaxDr,
        string Protocol,
        string Summary);

    public readonly record struct EpochAverage(
        string Number,
        double X,
        double Y,
        double? H,
        int UsedEpochs,
        int RejectedEpochs,
        double SigmaXy);

    public readonly record struct AverageResult(
        IReadOnlyList<EpochAverage> Points,
        string Protocol,
        string Summary);

    public static ComparisonResult Compare(
        IReadOnlyList<Point> setA,
        IReadOnlyList<Point> setB,
        bool matchByName = true,
        double matchDistanceMeters = 0.5,
        double outlierThresholdMeters = 0.15)
    {
        if (setA.Count == 0 || setB.Count == 0)
            throw new ArgumentException("Oba zbiory muszą zawierać punkty.");

        var usedB = new HashSet<int>();
        var pairs = new List<PairResult>();

        if (matchByName)
        {
            var indexB = setB
                .Select((p, i) => (p, i))
                .GroupBy(t => t.p.Number, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().i, StringComparer.OrdinalIgnoreCase);

            foreach (Point a in setA)
            {
                if (!indexB.TryGetValue(a.Number, out int bi)) continue;
                usedB.Add(bi);
                pairs.Add(MakePair(a, setB[bi], "nazwa", outlierThresholdMeters));
            }
        }

        // Match pozostałych po odległości
        for (int ai = 0; ai < setA.Count; ai++)
        {
            if (pairs.Any(p => string.Equals(p.NumberA, setA[ai].Number, StringComparison.OrdinalIgnoreCase)))
                continue;

            double best = double.PositiveInfinity;
            int bestBi = -1;
            for (int bi = 0; bi < setB.Count; bi++)
            {
                if (usedB.Contains(bi)) continue;
                double d = Hypot(setA[ai].X - setB[bi].X, setA[ai].Y - setB[bi].Y);
                if (d < best)
                {
                    best = d;
                    bestBi = bi;
                }
            }

            if (bestBi >= 0 && best <= matchDistanceMeters)
            {
                usedB.Add(bestBi);
                pairs.Add(MakePair(setA[ai], setB[bestBi], "odległość", outlierThresholdMeters));
            }
        }

        int unmatchedA = setA.Count - pairs.Count;
        int unmatchedB = setB.Count - usedB.Count;

        double sumDr2 = pairs.Sum(p => p.Dr * p.Dr);
        double rmsXy = pairs.Count > 0 ? Math.Sqrt(sumDr2 / pairs.Count) : 0;
        double? rmsH = null;
        var withH = pairs.Where(p => p.Dh.HasValue).ToList();
        if (withH.Count > 0)
            rmsH = Math.Sqrt(withH.Average(p => p.Dh!.Value * p.Dh.Value));
        double maxDr = pairs.Count > 0 ? pairs.Max(p => p.Dr) : 0;
        int outliers = pairs.Count(p => p.IsOutlier);

        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  PORÓWNANIE WSPÓŁRZĘDNYCH (DWA ZBIORY)");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"Zbiór A: {setA.Count}  Zbiór B: {setB.Count}");
        sb.AppendLine($"Dopasowano: {pairs.Count}  (po nazwie / odległości ≤ {matchDistanceMeters:F3} m)");
        sb.AppendLine($"Bez pary: A={unmatchedA}  B={unmatchedB}");
        sb.AppendLine($"RMS XY = {rmsXy.ToString("F4", CultureInfo.InvariantCulture)} m");
        if (rmsH is double rh)
            sb.AppendLine($"RMS H  = {rh.ToString("F4", CultureInfo.InvariantCulture)} m");
        sb.AppendLine($"Max |Δr| = {maxDr:F4} m  Outliers (|Δr|>{outlierThresholdMeters:F3}): {outliers}");
        sb.AppendLine();
        sb.AppendLine("A        B          ΔX       ΔY       ΔH       |Δr|   Match   !");
        foreach (var p in pairs.OrderByDescending(p => p.Dr))
        {
            string dh = p.Dh is double d ? d.ToString("F4", CultureInfo.InvariantCulture) : "—";
            sb.AppendLine(
                $"{p.NumberA,-8} {p.NumberB,-8} {p.Dx,8:F4} {p.Dy,8:F4} {dh,8} {p.Dr,8:F4}  {p.MatchMethod,-8} {(p.IsOutlier ? "⚠" : "")}");
        }

        return new ComparisonResult(
            pairs, pairs.Count, unmatchedA, unmatchedB, rmsXy, rmsH, maxDr,
            sb.ToString(),
            $"Porównanie: n={pairs.Count}, RMS={rmsXy:F4} m, outliers={outliers}");
    }

    /// <summary>Kontrola zgodności pomiaru z osnową / projektem referencyjnym (ten sam algorytm, próg ostrzeżenia).</summary>
    public static ComparisonResult CheckAgainstControl(
        IReadOnlyList<Point> measured,
        IReadOnlyList<Point> control,
        double toleranceMeters = 0.05)
    {
        var result = Compare(measured, control, matchByName: true, matchDistanceMeters: 2.0,
            outlierThresholdMeters: toleranceMeters);
        var sb = new StringBuilder(result.Protocol);
        sb.AppendLine();
        sb.AppendLine($"Kontrola zgodności z osnową — dopuszczalne |Δr| ≤ {toleranceMeters:F3} m");
        int ok = result.Pairs.Count(p => !p.IsOutlier);
        sb.AppendLine($"OK: {ok}/{result.Pairs.Count}");
        return result with
        {
            Protocol = sb.ToString(),
            Summary = $"Zgodność z osnową: OK {ok}/{result.Pairs.Count} (tol={toleranceMeters:F3} m)"
        };
    }

    /// <summary>
    /// Uśrednianie wieloepokowe: dla każdego numeru punkty z epok; odrzut 3σ (lub próg) iteracyjnie.
    /// </summary>
    public static AverageResult AverageEpochs(
        IReadOnlyList<(string Epoch, Point Point)> observations,
        double rejectSigmaFactor = 3.0,
        double? absoluteRejectMeters = null)
    {
        if (observations.Count == 0)
            throw new ArgumentException("Brak obserwacji epokowych.");

        var groups = observations.GroupBy(o => o.Point.Number, StringComparer.OrdinalIgnoreCase);
        var results = new List<EpochAverage>();
        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  UŚREDNIANIE WIELOEPOKOWE");
        sb.AppendLine("═══════════════════════════════════════════");

        foreach (var g in groups)
        {
            var pts = g.Select(x => x.Point).ToList();
            var keep = Enumerable.Range(0, pts.Count).ToList();
            int rejected = 0;

            for (int iter = 0; iter < 5 && keep.Count >= 2; iter++)
            {
                double mx = keep.Average(i => pts[i].X);
                double my = keep.Average(i => pts[i].Y);
                var residuals = keep.Select(i => Hypot(pts[i].X - mx, pts[i].Y - my)).ToList();
                double sigma = Math.Sqrt(residuals.Average(r => r * r));
                if (sigma < 1e-9) break;

                var next = new List<int>();
                foreach (int i in keep)
                {
                    double r = Hypot(pts[i].X - mx, pts[i].Y - my);
                    bool reject = r > rejectSigmaFactor * sigma;
                    if (absoluteRejectMeters is double abs && r > abs)
                        reject = true;
                    if (reject) rejected++;
                    else next.Add(i);
                }
                if (next.Count == keep.Count || next.Count == 0) break;
                keep = next;
            }

            if (keep.Count == 0)
                keep = [0];

            double ax = keep.Average(i => pts[i].X);
            double ay = keep.Average(i => pts[i].Y);
            double? ah = null;
            var hs = keep.Select(i => pts[i].H).Where(h => h.HasValue).Select(h => h!.Value).ToList();
            if (hs.Count > 0) ah = hs.Average();
            double sig = keep.Count > 1
                ? Math.Sqrt(keep.Average(i =>
                {
                    double dx = pts[i].X - ax, dy = pts[i].Y - ay;
                    return dx * dx + dy * dy;
                }))
                : 0;

            results.Add(new EpochAverage(g.Key, ax, ay, ah, keep.Count, rejected, sig));
            sb.AppendLine(
                $"{g.Key}: X={ax:F4} Y={ay:F4} H={(ah is double hv ? hv.ToString("F4") : "—")} " +
                $"n={keep.Count} odrz.={rejected} σ={sig:F4}");
        }

        return new AverageResult(results, sb.ToString(),
            $"Uśredniono {results.Count} punktów z {observations.Count} obserwacji epokowych.");
    }

    private static PairResult MakePair(Point a, Point b, string method, double outlierThreshold)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double? dh = a.H is double ha && b.H is double hb ? hb - ha : null;
        double dr = Hypot(dx, dy);
        return new PairResult(a.Number, b.Number, dx, dy, dh, dr, dr > outlierThreshold, method);
    }

    private static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);
}
