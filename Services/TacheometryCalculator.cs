using System;

namespace GeoAPP.Services;

/// <summary>
/// Tachymetria z redukcjami: odległość pozioma, przewyższenie, korekcje krzywizny Ziemi i refrakcji.
/// Kąt zenitalny z=0 w zenicie; kąt pionowy v=90°-z (od poziomu).
/// </summary>
public static class TacheometryCalculator
{
    public const double EarthRadiusMeters = 6_371_000.0;
    public const double DefaultRefractionCoefficient = 0.13;

    public readonly record struct Result(
        double HorizontalDistance,
        double HeightDifference,
        double TargetX,
        double TargetY,
        double TargetH,
        double EarthCurvatureCorrection,
        double RefractionCorrection,
        string Summary);

    /// <param name="slopeDistance">Odległość skośna S [m].</param>
    /// <param name="zenithRadians">Kąt zenitalny z [rad] (0 = zenit).</param>
    /// <param name="azimuthRadians">Azymut od północy [rad].</param>
    /// <param name="instrumentHeight">Wysokość instrumentu i [m].</param>
    /// <param name="targetHeight">Wysokość sygnału / tarczy t [m].</param>
    /// <param name="refractionK">Współczynnik refrakcji k (domyślnie 0.13).</param>
    /// <param name="applyEarthAndRefraction">Czy dodać korekcję (1−k)·S²/(2R) do ΔH.</param>
    public static Result Reduce(
        double stationX, double stationY, double stationH,
        double slopeDistance,
        double zenithRadians,
        double azimuthRadians,
        double instrumentHeight,
        double targetHeight,
        double refractionK = DefaultRefractionCoefficient,
        bool applyEarthAndRefraction = true)
    {
        if (!(slopeDistance > 0))
            throw new ArgumentException("Odległość skośna musi być dodatnia.");
        if (!double.IsFinite(zenithRadians) || !double.IsFinite(azimuthRadians))
            throw new ArgumentException("Kąt zenitalny i azymut muszą być liczbami.");

        double horizontal = slopeDistance * Math.Sin(zenithRadians);
        double rawDh = slopeDistance * Math.Cos(zenithRadians) + instrumentHeight - targetHeight;

        double s2 = horizontal * horizontal;
        double curvature = s2 / (2.0 * EarthRadiusMeters);
        double refraction = refractionK * s2 / (2.0 * EarthRadiusMeters);
        double combined = applyEarthAndRefraction ? (curvature - refraction) : 0.0;
        // (1−k)·S_h²/(2R) = curvature − refraction
        double dh = rawDh + combined;

        double tx = stationX + horizontal * Math.Cos(azimuthRadians);
        double ty = stationY + horizontal * Math.Sin(azimuthRadians);
        double th = stationH + dh;

        return new Result(
            horizontal, dh, tx, ty, th, curvature, refraction,
            $"Tachymetria — D={horizontal:F3} m, ΔH={dh:F4} m" +
            (applyEarthAndRefraction
                ? $", kor. (1−k)S²/2R={combined:F5} m (k={refractionK:F2})"
                : " (bez refrakcji/krzywizny)"));
    }

    /// <summary>Redukcja przy kącie pionowym v od poziomu (v&gt;0 = w górę).</summary>
    public static Result ReduceFromVerticalAngle(
        double stationX, double stationY, double stationH,
        double slopeDistance,
        double verticalAngleRadians,
        double azimuthRadians,
        double instrumentHeight,
        double targetHeight,
        double refractionK = DefaultRefractionCoefficient,
        bool applyEarthAndRefraction = true)
    {
        double zenith = Math.PI / 2.0 - verticalAngleRadians;
        return Reduce(
            stationX, stationY, stationH,
            slopeDistance, zenith, azimuthRadians,
            instrumentHeight, targetHeight, refractionK, applyEarthAndRefraction);
    }
}
