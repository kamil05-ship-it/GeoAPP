using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Services;

/// <summary>
/// Transformacja Helmerta 2D (4 parametry) oraz afiniczna 2D (6 parametrów) na parach punktów.
/// </summary>
public static class HelmertTransformCalculator
{
    public readonly record struct ControlPair(double SourceX, double SourceY, double TargetX, double TargetY);

    public readonly record struct HelmertParams(
        double TranslationX,
        double TranslationY,
        double Scale,
        double RotationRadians,
        double Sigma0,
        string Summary);

    public readonly record struct AffineParams(
        double A0, double A1, double A2,
        double B0, double B1, double B2,
        double Sigma0,
        string Summary);

    public readonly record struct TransformedPoint(double X, double Y);

    public static HelmertParams FitHelmert(IReadOnlyList<ControlPair> pairs)
    {
        if (pairs.Count < 2)
            throw new ArgumentException("Helmert 2D wymaga co najmniej 2 par punktów łącznych.");

        double meanSx = pairs.Average(p => p.SourceX);
        double meanSy = pairs.Average(p => p.SourceY);
        double meanTx = pairs.Average(p => p.TargetX);
        double meanTy = pairs.Average(p => p.TargetY);

        double sxx = 0, syy = 0, sxy = 0, syx = 0, srcNorm = 0;
        foreach (ControlPair p in pairs)
        {
            double sx = p.SourceX - meanSx;
            double sy = p.SourceY - meanSy;
            double tx = p.TargetX - meanTx;
            double ty = p.TargetY - meanTy;
            sxx += sx * tx;
            syy += sy * ty;
            sxy += sx * ty;
            syx += sy * tx;
            srcNorm += sx * sx + sy * sy;
        }

        if (srcNorm < 1e-18)
            throw new InvalidOperationException("Punkty źródłowe pokrywają się — brak skali.");

        // a = m cos θ, b = m sin θ
        double a = (sxx + syy) / srcNorm;
        double b = (sxy - syx) / srcNorm;
        double scale = Math.Sqrt(a * a + b * b);
        double rotation = Math.Atan2(b, a);
        double translationX = meanTx - (a * meanSx - b * meanSy);
        double translationY = meanTy - (b * meanSx + a * meanSy);

        double vtpv = 0;
        foreach (ControlPair p in pairs)
        {
            var t = ApplyHelmert(p.SourceX, p.SourceY, translationX, translationY, a, b);
            double vx = p.TargetX - t.X;
            double vy = p.TargetY - t.Y;
            vtpv += vx * vx + vy * vy;
        }

        int redundancy = pairs.Count * 2 - 4;
        double sigma0 = redundancy > 0 ? Math.Sqrt(vtpv / redundancy) : Math.Sqrt(vtpv);

        return new HelmertParams(
            translationX, translationY, scale, rotation, sigma0,
            $"Helmert 2D — m={scale:F8}, θ={rotation * 200.0 / Math.PI:F4}ᵍ, " +
            $"Tx={translationX:F3}, Ty={translationY:F3}, m₀={sigma0:F4} m, n={pairs.Count}");
    }

    public static AffineParams FitAffine(IReadOnlyList<ControlPair> pairs)
    {
        if (pairs.Count < 3)
            throw new ArgumentException("Transformacja afiniczna wymaga co najmniej 3 par punktów łącznych.");

        // X' = a0 + a1 X + a2 Y; Y' = b0 + b1 X + b2 Y
        // Budujemy N(6×6) z równań normalnych.
        var n = new double[6, 6];
        var rhs = new double[6];

        foreach (ControlPair p in pairs)
        {
            double x = p.SourceX;
            double y = p.SourceY;
            // dla X': [1, X, Y, 0, 0, 0]
            AccumulateRow(n, rhs, [1, x, y, 0, 0, 0], p.TargetX);
            // dla Y': [0, 0, 0, 1, X, Y]
            AccumulateRow(n, rhs, [0, 0, 0, 1, x, y], p.TargetY);
        }

        double[] sol = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(n, rhs);
        double a0 = sol[0], a1 = sol[1], a2 = sol[2];
        double b0 = sol[3], b1 = sol[4], b2 = sol[5];

        double vtpv = 0;
        foreach (ControlPair p in pairs)
        {
            var t = ApplyAffine(p.SourceX, p.SourceY, a0, a1, a2, b0, b1, b2);
            double vx = p.TargetX - t.X;
            double vy = p.TargetY - t.Y;
            vtpv += vx * vx + vy * vy;
        }

        int redundancy = pairs.Count * 2 - 6;
        double sigma0 = redundancy > 0 ? Math.Sqrt(vtpv / redundancy) : Math.Sqrt(vtpv);

        return new AffineParams(
            a0, a1, a2, b0, b1, b2, sigma0,
            $"Afiniczna 2D — m₀={sigma0:F4} m, n={pairs.Count}");
    }

    public static TransformedPoint ApplyHelmert(
        double x, double y,
        HelmertParams p)
    {
        double a = p.Scale * Math.Cos(p.RotationRadians);
        double b = p.Scale * Math.Sin(p.RotationRadians);
        return ApplyHelmert(x, y, p.TranslationX, p.TranslationY, a, b);
    }

    public static TransformedPoint ApplyAffine(double x, double y, AffineParams p) =>
        ApplyAffine(x, y, p.A0, p.A1, p.A2, p.B0, p.B1, p.B2);

    private static TransformedPoint ApplyHelmert(
        double x, double y, double tx, double ty, double a, double b) =>
        new(tx + a * x - b * y, ty + b * x + a * y);

    private static TransformedPoint ApplyAffine(
        double x, double y,
        double a0, double a1, double a2,
        double b0, double b1, double b2) =>
        new(a0 + a1 * x + a2 * y, b0 + b1 * x + b2 * y);

    private static void AccumulateRow(double[,] n, double[] rhs, double[] row, double l)
    {
        for (int i = 0; i < 6; i++)
        {
            rhs[i] += row[i] * l;
            for (int j = 0; j < 6; j++)
                n[i, j] += row[i] * row[j];
        }
    }
}
