using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Wyrównanie sieci niwelacyjnej (ΔH między punktami) metodą MNW — poza pojedynczym ciągiem BS/FS.
/// </summary>
public static class LevelingNetworkAdjuster
{
    public readonly record struct Observation(
        string From,
        string To,
        double DeltaH,
        double DistanceMeters,
        double? SigmaMeters = null);

    public readonly record struct FixedHeight(string Point, double Height);

    public readonly record struct AdjustedHeight(string Point, double Height, double Correction, bool IsFixed);

    public readonly record struct Residual(
        string From,
        string To,
        double ObservedDh,
        double Correction,
        double Sigma);

    public readonly record struct Result(
        IReadOnlyList<AdjustedHeight> Heights,
        IReadOnlyList<Residual> Residuals,
        double Sigma0,
        int ObservationCount,
        int UnknownCount,
        int Redundancy,
        string Protocol,
        string Summary);

    public static Result Adjust(
        IReadOnlyList<FixedHeight> fixedPoints,
        IReadOnlyList<Observation> observations)
    {
        if (fixedPoints.Count == 0)
            throw new ArgumentException("Wymagany co najmniej jeden punkt o znanej wysokości.");
        if (observations.Count == 0)
            throw new ArgumentException("Brak obserwacji ΔH.");

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in fixedPoints) names.Add(f.Point);
        foreach (var o in observations)
        {
            names.Add(o.From);
            names.Add(o.To);
            if (!(o.DistanceMeters > 0) && o.SigmaMeters is null)
                throw new ArgumentException($"Obserwacja {o.From}→{o.To}: podaj odległość lub σ.");
        }

        var fixedMap = fixedPoints.ToDictionary(f => f.Point, f => f.Height, StringComparer.Ordinal);
        var free = names.Where(n => !fixedMap.ContainsKey(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        int u = free.Count;
        if (u == 0)
            throw new InvalidOperationException("Wszystkie punkty są stałe — brak niewiadomych.");

        var index = free.Select((n, i) => (n, i)).ToDictionary(t => t.n, t => t.i, StringComparer.Ordinal);
        int nObs = observations.Count;
        if (nObs < u)
            throw new InvalidOperationException($"Za mało obserwacji (n={nObs}) względem niewiadomych (u={u}).");

        // Przybliżenia: BFS od punktów stałych
        var approx = new Dictionary<string, double>(fixedMap, StringComparer.Ordinal);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var o in observations)
            {
                if (approx.ContainsKey(o.From) && !approx.ContainsKey(o.To))
                {
                    approx[o.To] = approx[o.From] + o.DeltaH;
                    changed = true;
                }
                else if (approx.ContainsKey(o.To) && !approx.ContainsKey(o.From))
                {
                    approx[o.From] = approx[o.To] - o.DeltaH;
                    changed = true;
                }
            }
        }
        foreach (string name in free)
        {
            if (!approx.ContainsKey(name))
                approx[name] = fixedMap.Values.Average();
        }

        var nMat = new double[u, u];
        var tVec = new double[u];
        var sigmas = new double[nObs];

        for (int i = 0; i < nObs; i++)
        {
            var o = observations[i];
            double sigma = o.SigmaMeters ?? Math.Max(0.001, 0.001 * Math.Sqrt(o.DistanceMeters));
            sigmas[i] = sigma;
            double w = 1.0 / (sigma * sigma);

            double hFrom = approx[o.From];
            double hTo = approx[o.To];
            double l = o.DeltaH - (hTo - hFrom); // v = Ax - l  →  wolny wyraz

            // A: d(Hto-Hfrom)/dH = -1 at From (if free), +1 at To (if free)
            void Acc(string point, double coef)
            {
                if (!index.TryGetValue(point, out int j)) return;
                tVec[j] += w * coef * l;
                foreach (var other in new[] { (o.From, -1.0), (o.To, 1.0) })
                {
                    if (!index.TryGetValue(other.Item1, out int k)) continue;
                    nMat[j, k] += w * coef * other.Item2;
                }
            }
            Acc(o.From, -1.0);
            Acc(o.To, 1.0);
        }

        double[] dx = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(nMat, tVec);
        for (int i = 0; i < u; i++)
            approx[free[i]] += dx[i];

        var residuals = new List<Residual>();
        double vtpv = 0;
        for (int i = 0; i < nObs; i++)
        {
            var o = observations[i];
            double computed = approx[o.To] - approx[o.From];
            double v = o.DeltaH - computed;
            double sigma = sigmas[i];
            vtpv += (v / sigma) * (v / sigma);
            residuals.Add(new Residual(o.From, o.To, o.DeltaH, v, sigma));
        }

        int r = nObs - u;
        double m0 = r > 0 ? Math.Sqrt(vtpv / r) : 0;

        var heights = new List<AdjustedHeight>();
        foreach (var kv in fixedMap)
            heights.Add(new AdjustedHeight(kv.Key, kv.Value, 0, true));
        for (int i = 0; i < u; i++)
            heights.Add(new AdjustedHeight(free[i], approx[free[i]], dx[i], false));

        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  WYRÓWNANIE SIECI NIWELACYJNEJ (MNW)");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"n={nObs}  u={u}  r={r}  m₀={m0:F5}");
        sb.AppendLine();
        sb.AppendLine("Punkt     H [m]        dH [m]    Stały");
        foreach (var h in heights.OrderBy(h => h.Point, StringComparer.Ordinal))
            sb.AppendLine($"{h.Point,-8} {h.Height,10:F4}  {h.Correction,9:F5}  {(h.IsFixed ? "tak" : "nie")}");
        sb.AppendLine();
        sb.AppendLine("From     To         ΔH obs     v [m]");
        foreach (var res in residuals)
            sb.AppendLine($"{res.From,-8} {res.To,-8} {res.ObservedDh,10:F4}  {res.Correction,9:F5}");

        return new Result(
            heights, residuals, m0, nObs, u, r, sb.ToString(),
            $"Sieć niwelacyjna: n={nObs} u={u} r={r} m₀={m0:F4}");
    }
}
