using System;

namespace GeoAPP.Services;

/// <summary>Domiar wysokościowy oraz wcięcie wysokościowe z przewyższeń / kątów pionowych.</summary>
public static class HeightIntersectionCalculator
{
    public readonly record struct Result(double H, string Summary);

    /// <summary>Domiar wysokościowy: H_P = H_A + ΔH (z niwelacji lub tachymetrii).</summary>
    public static Result HeightOffset(double knownHeight, double deltaH)
    {
        if (!double.IsFinite(knownHeight) || !double.IsFinite(deltaH))
            throw new ArgumentException("H i ΔH muszą być liczbami.");
        double h = knownHeight + deltaH;
        return new Result(h, $"Domiar wysokościowy — H={h:F4} m (H₀={knownHeight:F4}, ΔH={deltaH:F4})");
    }

    /// <summary>
    /// Wcięcie wysokościowe z dwóch stanowisk: znane H_A, H_B oraz zmierzone ΔH_AP, ΔH_BP
    /// (np. z tachymetrii). Wynik = średnia ważona (przy równych wagach — średnia arytmetyczna).
    /// </summary>
    public static Result HeightIntersection(
        double heightA, double deltaHFromA,
        double heightB, double deltaHFromB,
        double weightA = 1.0,
        double weightB = 1.0)
    {
        if (!(weightA > 0) || !(weightB > 0))
            throw new ArgumentException("Wagi muszą być dodatnie.");
        if (!double.IsFinite(heightA) || !double.IsFinite(heightB) ||
            !double.IsFinite(deltaHFromA) || !double.IsFinite(deltaHFromB))
            throw new ArgumentException("Wszystkie wysokości i przewyższenia muszą być liczbami.");

        double hFromA = heightA + deltaHFromA;
        double hFromB = heightB + deltaHFromB;
        double h = (weightA * hFromA + weightB * hFromB) / (weightA + weightB);
        double diff = Math.Abs(hFromA - hFromB);

        return new Result(
            h,
            $"Wcięcie wysokościowe — H={h:F4} m (z A: {hFromA:F4}, z B: {hFromB:F4}, |Δ|={diff * 1000:F1} mm)");
    }

    /// <summary>
    /// Domiar wysokościowy z kąta pionowego i odległości poziomej:
    /// ΔH = D·tan(v) + i − t [+ kor. krzywizny/refrakcji].
    /// </summary>
    public static Result FromVerticalAngle(
        double knownHeight,
        double horizontalDistance,
        double verticalAngleRadians,
        double instrumentHeight,
        double targetHeight,
        bool applyEarthAndRefraction = true,
        double refractionK = TacheometryCalculator.DefaultRefractionCoefficient)
    {
        if (!(horizontalDistance > 0))
            throw new ArgumentException("Odległość pozioma musi być dodatnia.");

        double rawDh = horizontalDistance * Math.Tan(verticalAngleRadians) + instrumentHeight - targetHeight;
        double s2 = horizontalDistance * horizontalDistance;
        double combined = applyEarthAndRefraction
            ? (1.0 - refractionK) * s2 / (2.0 * TacheometryCalculator.EarthRadiusMeters)
            : 0.0;
        double h = knownHeight + rawDh + combined;
        return new Result(
            h,
            $"Domiar H z kąta pionowego — H={h:F4} m, ΔH={rawDh + combined:F4} m");
    }
}
