using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Services;

/// <summary>
/// Kalibracja lokalna GNSS ↔ osnowa: Helmert 2D (lub afiniczna) na parach punktów łącznych,
/// następnie transformacja pozostałych punktów GNSS do układu osnowy.
/// </summary>
public static class GnssLocalCalibrationCalculator
{
    public readonly record struct Pair(
        string Name,
        double GnssX, double GnssY,
        double ControlX, double ControlY);

    public readonly record struct Residual(string Name, double Vx, double Vy, double Vr);

    public readonly record struct CalibrationResult(
        HelmertTransformCalculator.HelmertParams? Helmert,
        HelmertTransformCalculator.AffineParams? Affine,
        IReadOnlyList<Residual> Residuals,
        string Summary);

    public readonly record struct Transformed(string Number, double X, double Y);

    public static CalibrationResult CalibrateHelmert(IReadOnlyList<Pair> pairs)
    {
        if (pairs.Count < 2)
            throw new ArgumentException("Kalibracja Helmerta wymaga ≥ 2 punktów łącznych GNSS↔osnowa.");

        var controlPairs = pairs
            .Select(p => new HelmertTransformCalculator.ControlPair(p.GnssX, p.GnssY, p.ControlX, p.ControlY))
            .ToList();
        var helmert = HelmertTransformCalculator.FitHelmert(controlPairs);
        var residuals = BuildResiduals(pairs, (x, y) => HelmertTransformCalculator.ApplyHelmert(x, y, helmert));
        return new CalibrationResult(
            helmert, null, residuals,
            $"Kalibracja GNSS↔osnowa (Helmert) — {helmert.Summary}");
    }

    public static CalibrationResult CalibrateAffine(IReadOnlyList<Pair> pairs)
    {
        if (pairs.Count < 3)
            throw new ArgumentException("Kalibracja afiniczna wymaga ≥ 3 punktów łącznych GNSS↔osnowa.");

        var controlPairs = pairs
            .Select(p => new HelmertTransformCalculator.ControlPair(p.GnssX, p.GnssY, p.ControlX, p.ControlY))
            .ToList();
        var affine = HelmertTransformCalculator.FitAffine(controlPairs);
        var residuals = BuildResiduals(pairs, (x, y) => HelmertTransformCalculator.ApplyAffine(x, y, affine));
        return new CalibrationResult(
            null, affine, residuals,
            $"Kalibracja GNSS↔osnowa (afiniczna) — {affine.Summary}");
    }

    public static IReadOnlyList<Transformed> TransformPoints(
        CalibrationResult calibration,
        IReadOnlyList<(string Number, double X, double Y)> gnssPoints)
    {
        if (calibration.Helmert is { } h)
        {
            return gnssPoints
                .Select(p =>
                {
                    var t = HelmertTransformCalculator.ApplyHelmert(p.X, p.Y, h);
                    return new Transformed(p.Number, t.X, t.Y);
                })
                .ToList();
        }

        if (calibration.Affine is { } a)
        {
            return gnssPoints
                .Select(p =>
                {
                    var t = HelmertTransformCalculator.ApplyAffine(p.X, p.Y, a);
                    return new Transformed(p.Number, t.X, t.Y);
                })
                .ToList();
        }

        throw new InvalidOperationException("Brak parametrów kalibracji.");
    }

    private static List<Residual> BuildResiduals(
        IReadOnlyList<Pair> pairs,
        Func<double, double, HelmertTransformCalculator.TransformedPoint> transform)
    {
        return pairs.Select(p =>
        {
            var t = transform(p.GnssX, p.GnssY);
            double vx = p.ControlX - t.X;
            double vy = p.ControlY - t.Y;
            return new Residual(p.Name, vx, vy, Math.Sqrt(vx * vx + vy * vy));
        }).ToList();
    }
}
