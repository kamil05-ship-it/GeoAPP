using System;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Redukcje odległości: nachylenie → horyzontalna → poziom odniesienia,
/// korekta atmosferyczna (ppm), skala elipsoidy/odwzorowania, stała pryzmatu / addytywna.
/// </summary>
public static class DistanceReductionCalculator
{
    public const double DefaultEarthRadiusMeters = 6_371_000.0;

    public readonly record struct Result(
        double SlopeDistance,
        double HorizontalDistance,
        double DistanceAtReferenceLevel,
        double AtmosphericCorrected,
        double ProjectionScaled,
        double FinalDistance,
        double PrismConstantApplied,
        double AdditiveConstantApplied,
        double AtmosphericPpm,
        double ProjectionScale,
        double MeanHeight,
        string Summary,
        string Protocol);

    /// <param name="slopeOrMeasured">Odległość skośna (lub już zredukowana, gdy zenith≈90ᵍ).</param>
    /// <param name="zenithRadians">Kąt zenitalny (0 = zenit). null = brak redukcji nachylenia (traktuj jako poziomą).</param>
    /// <param name="heightDifference">Alternatywa: ΔH zamiast zenitu — D = √(S²−ΔH²).</param>
    /// <param name="meanHeight">Średnia wysokość trasy H [m] do redukcji na poziom odniesienia.</param>
    /// <param name="earthRadius">Promień krzywizny R [m].</param>
    /// <param name="atmosphericPpm">Korekta atmosferyczna w ppm (dodatnia wydłuża).</param>
    /// <param name="projectionScale">Skala odwzorowania / elipsoidy (np. 0.999999–1.000001); 1 = bez zmian.</param>
    /// <param name="prismConstant">Stała pryzmatu [m] (dodawana do odległości).</param>
    /// <param name="additiveConstant">Dodatkowa stała / offset instrumentu [m].</param>
    /// <param name="applyReferenceLevel">Czy redukować D·R/(R+H).</param>
    public static Result Reduce(
        double slopeOrMeasured,
        double? zenithRadians = null,
        double? heightDifference = null,
        double meanHeight = 0.0,
        double earthRadius = DefaultEarthRadiusMeters,
        double atmosphericPpm = 0.0,
        double projectionScale = 1.0,
        double prismConstant = 0.0,
        double additiveConstant = 0.0,
        bool applyReferenceLevel = true)
    {
        if (!(slopeOrMeasured > 0) || !double.IsFinite(slopeOrMeasured))
            throw new ArgumentException("Odległość musi być dodatnią liczbą.");
        if (!(earthRadius > 0) || !double.IsFinite(earthRadius))
            throw new ArgumentException("Promień Ziemi R musi być dodatni.");
        if (!double.IsFinite(meanHeight) || !double.IsFinite(atmosphericPpm) ||
            !double.IsFinite(projectionScale) || !(projectionScale > 0) ||
            !double.IsFinite(prismConstant) || !double.IsFinite(additiveConstant))
            throw new ArgumentException("Parametry redukcji muszą być skończonymi liczbami.");

        // 1) Stała pryzmatu / addytywna na surową odległość
        double raw = slopeOrMeasured + prismConstant + additiveConstant;

        // 2) Nachylenie → horyzontalna
        double horizontal;
        if (zenithRadians is double z)
        {
            if (!double.IsFinite(z))
                throw new ArgumentException("Kąt zenitalny musi być liczbą.");
            horizontal = raw * Math.Sin(z);
            if (!(horizontal > 0))
                throw new InvalidOperationException("Odległość pozioma ≤ 0 — sprawdź kąt zenitalny.");
        }
        else if (heightDifference is double dh)
        {
            if (!double.IsFinite(dh))
                throw new ArgumentException("ΔH musi być liczbą.");
            double h2 = raw * raw - dh * dh;
            if (h2 <= 0)
                throw new InvalidOperationException("|ΔH| ≥ odległość skośna — brak redukcji poziomej.");
            horizontal = Math.Sqrt(h2);
        }
        else
        {
            horizontal = raw;
        }

        // 3) Na poziom odniesienia: D₀ = D · R / (R + H)
        double atRef = applyReferenceLevel
            ? horizontal * earthRadius / (earthRadius + meanHeight)
            : horizontal;

        // 4) Atmosfera (ppm)
        double atm = atRef * (1.0 + atmosphericPpm / 1_000_000.0);

        // 5) Skala elipsoidy / odwzorowania
        double scaled = atm * projectionScale;

        string summary =
            $"Redukcja — S={slopeOrMeasured:F4} → D={horizontal:F4} → D₀={atRef:F4} → " +
            $"atm={atm:F4} → final={scaled:F4} m";

        var sb = new StringBuilder();
        sb.AppendLine("REDUKCJA ODLEGŁOŚCI — PROTOKÓŁ");
        sb.AppendLine($"Odległość wejściowa S/D:     {slopeOrMeasured:F5} m");
        sb.AppendLine($"Stała pryzmatu:              {prismConstant:F5} m");
        sb.AppendLine($"Stała addytywna / offset:    {additiveConstant:F5} m");
        sb.AppendLine($"Po korekcie instrumentu:     {raw:F5} m");
        if (zenithRadians is double zz)
            sb.AppendLine($"Kąt zenitalny:               {zz * 200.0 / Math.PI:F4}ᵍ  → D = S·sin(z) = {horizontal:F5} m");
        else if (heightDifference is double dhh)
            sb.AppendLine($"ΔH:                          {dhh:F4} m  → D = √(S²−ΔH²) = {horizontal:F5} m");
        else
            sb.AppendLine($"Bez redukcji nachylenia:     D = {horizontal:F5} m");
        if (applyReferenceLevel)
            sb.AppendLine($"Poziom odniesienia H={meanHeight:F3} m, R={earthRadius:F0} m → D₀ = {atRef:F5} m");
        else
            sb.AppendLine($"Bez redukcji na poziom odniesienia → D₀ = {atRef:F5} m");
        sb.AppendLine($"Atmosfera:                   {atmosphericPpm:F2} ppm → {atm:F5} m");
        sb.AppendLine($"Skala odwzorowania/elipsoidy:{projectionScale:F9} → {scaled:F5} m");
        sb.AppendLine($"Wynik końcowy:               {scaled:F5} m");

        return new Result(
            slopeOrMeasured, horizontal, atRef, atm, scaled, scaled,
            prismConstant, additiveConstant, atmosphericPpm, projectionScale, meanHeight,
            summary, sb.ToString());
    }

    /// <summary>Szybka redukcja skośna→pozioma przy kącie pionowym v od poziomu.</summary>
    public static double SlopeToHorizontalFromVerticalAngle(double slope, double verticalAngleRadians) =>
        slope * Math.Cos(verticalAngleRadians);

    /// <summary>Szybka redukcja skośna→pozioma przy kącie zenitalnym.</summary>
    public static double SlopeToHorizontalFromZenith(double slope, double zenithRadians) =>
        slope * Math.Sin(zenithRadians);

    /// <summary>Redukcja na poziom odniesienia D·R/(R+H).</summary>
    public static double ToReferenceLevel(double horizontal, double meanHeight, double earthRadius = DefaultEarthRadiusMeters)
    {
        if (!(horizontal > 0)) throw new ArgumentException("Odległość pozioma musi być dodatnia.");
        if (!(earthRadius > 0)) throw new ArgumentException("R musi być dodatni.");
        return horizontal * earthRadius / (earthRadius + meanHeight);
    }

    /// <summary>Korekta ppm: D·(1 + ppm/10⁶).</summary>
    public static double ApplyAtmosphericPpm(double distance, double ppm) =>
        distance * (1.0 + ppm / 1_000_000.0);

    /// <summary>Skala odwzorowania / elipsoidy.</summary>
    public static double ApplyProjectionScale(double distance, double scale)
    {
        if (!(scale > 0)) throw new ArgumentException("Skala musi być dodatnia.");
        return distance * scale;
    }
}
