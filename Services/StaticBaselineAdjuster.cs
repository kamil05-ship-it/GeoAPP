using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Services;

/// <summary>
/// Lokalne wyrównanie wektorów bazowych GNSS (ΔX/ΔY lub ΔE/ΔN) metodą najmniejszych kwadratów 2D.
/// Punkty oznaczone jako stałe (np. ASG-EUPOS) nie wchodzą do niewiadomych.
/// </summary>
public static class StaticBaselineAdjuster
{
    public readonly record struct Point(string Number, double X, double Y, bool IsFixed);

    public readonly record struct Baseline(
        string From,
        string To,
        double DeltaX,
        double DeltaY,
        double SigmaX,
        double SigmaY);

    public readonly record struct AdjustedPoint(string Number, double X, double Y, double Dx, double Dy, bool IsFixed);

    public readonly record struct Residual(
        string From,
        string To,
        double Vx,
        double Vy,
        double SigmaX,
        double SigmaY);

    public readonly record struct Result(
        IReadOnlyList<AdjustedPoint> Points,
        IReadOnlyList<Residual> Residuals,
        int ObservationCount,
        int UnknownCount,
        int Redundancy,
        double Sigma0,
        string Summary);

    public static Result Adjust(IReadOnlyList<Point> points, IReadOnlyList<Baseline> baselines)
    {
        if (points.Count < 2)
            throw new ArgumentException("Potrzeba co najmniej dwóch punktów.");
        if (baselines.Count == 0)
            throw new ArgumentException("Brak wektorów bazowych do wyrównania.");
        if (!points.Any(p => p.IsFixed))
            throw new InvalidOperationException("Oznacz co najmniej jeden punkt stały (np. stacja ASG-EUPOS).");

        var set = new HashSet<string>(points.Select(p => p.Number), StringComparer.Ordinal);
        foreach (Baseline b in baselines)
        {
            if (!set.Contains(b.From) || !set.Contains(b.To))
                throw new ArgumentException($"Wektor {b.From}→{b.To}: punkty muszą należeć do sieci.");
            if (!(b.SigmaX > 0) || !(b.SigmaY > 0))
                throw new ArgumentException($"Wektor {b.From}→{b.To}: σ muszą być dodatnie.");
        }

        var free = points.Where(p => !p.IsFixed).Select(p => p.Number).ToList();
        int unknownCount = free.Count * 2;
        if (unknownCount == 0)
            throw new InvalidOperationException("Wszystkie punkty są stałe — brak niewiadomych.");

        int obsCount = baselines.Count * 2;
        int redundancy = obsCount - unknownCount;
        if (redundancy < 0)
            throw new InvalidOperationException(
                $"Układ niedookreślony (r = {redundancy}). Dodaj wektory lub punkty stałe.");

        var coords = points.ToDictionary(p => p.Number, p => (p.X, p.Y, p.IsFixed), StringComparer.Ordinal);
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < free.Count; i++)
            index[free[i]] = i * 2;

        // Jedna iteracja liniowa (obserwacje już są ΔX/ΔY).
        var a = new double[obsCount, unknownCount];
        var weights = new double[obsCount];
        var l = new double[obsCount];
        var residuals = new List<Residual>(baselines.Count);

        for (int b = 0; b < baselines.Count; b++)
        {
            Baseline bl = baselines[b];
            var from = coords[bl.From];
            var to = coords[bl.To];
            double computedDx = to.X - from.X;
            double computedDy = to.Y - from.Y;
            int rowX = b * 2;
            int rowY = b * 2 + 1;

            l[rowX] = bl.DeltaX - computedDx;
            l[rowY] = bl.DeltaY - computedDy;
            weights[rowX] = 1.0 / (bl.SigmaX * bl.SigmaX);
            weights[rowY] = 1.0 / (bl.SigmaY * bl.SigmaY);

            Accumulate(a, rowX, index, bl.From, -1, 0);
            Accumulate(a, rowX, index, bl.To, +1, 0);
            Accumulate(a, rowY, index, bl.From, 0, -1);
            Accumulate(a, rowY, index, bl.To, 0, +1);

            residuals.Add(new Residual(bl.From, bl.To, l[rowX], l[rowY], bl.SigmaX, bl.SigmaY));
        }

        var nMatrix = new double[unknownCount, unknownCount];
        var nVector = new double[unknownCount];
        for (int i = 0; i < obsCount; i++)
        {
            double w = weights[i];
            for (int c = 0; c < unknownCount; c++)
            {
                nVector[c] += a[i, c] * w * l[i];
                for (int r = 0; r < unknownCount; r++)
                    nMatrix[r, c] += a[i, r] * w * a[i, c];
            }
        }

        double[] dx = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(nMatrix, nVector);
        int idx = 0;
        foreach (string number in free)
        {
            double dX = dx[idx++];
            double dY = dx[idx++];
            var cur = coords[number];
            coords[number] = (cur.X + dX, cur.Y + dY, cur.IsFixed);
        }

        // Residua po wyrównaniu
        var finalResiduals = new List<Residual>(baselines.Count);
        double vtpv = 0;
        foreach (Baseline bl in baselines)
        {
            var from = coords[bl.From];
            var to = coords[bl.To];
            double vx = bl.DeltaX - (to.X - from.X);
            double vy = bl.DeltaY - (to.Y - from.Y);
            finalResiduals.Add(new Residual(bl.From, bl.To, vx, vy, bl.SigmaX, bl.SigmaY));
            vtpv += vx * vx / (bl.SigmaX * bl.SigmaX) + vy * vy / (bl.SigmaY * bl.SigmaY);
        }

        double sigma0 = redundancy > 0 ? Math.Sqrt(vtpv / redundancy) : 0;
        var adjusted = points.Select(p =>
        {
            var c = coords[p.Number];
            return new AdjustedPoint(p.Number, c.X, c.Y, c.X - p.X, c.Y - p.Y, p.IsFixed);
        }).ToList();

        return new Result(
            adjusted,
            finalResiduals,
            obsCount,
            unknownCount,
            redundancy,
            sigma0,
            $"Statyka MNW OK — n={obsCount}, u={unknownCount}, r={redundancy}, m₀={sigma0:F4}");
    }

    private static void Accumulate(
        double[,] a, int row, Dictionary<string, int> index,
        string point, double dX, double dY)
    {
        if (!index.TryGetValue(point, out int baseIdx)) return;
        a[row, baseIdx] += dX;
        a[row, baseIdx + 1] += dY;
    }
}
