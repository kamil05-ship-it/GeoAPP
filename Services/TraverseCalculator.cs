using System;
using System.Collections.Generic;

namespace GeoAPP.Services;

/// <summary>
/// Obliczenia ciągu poligonowego w układzie geodezyjnym (X = północ, Y = wschód).
/// Kąty traktowane jako kąty lewe: Az_out = Az_in + β − 200ᵍ.
/// </summary>
public static class TraverseCalculator
{
    public enum TraverseKind
    {
        BezNawiazania,
        Jednostronnie,
        Dwustronnie,
        Wiszacy
    }

    public readonly record struct StationInput(string Number, double? AngleRadians, double? DistanceMeters);

    public readonly record struct ComputedStation(string Number, double X, double Y, bool IsKnownControl);

    public readonly record struct Result(
        IReadOnlyList<ComputedStation> Stations,
        double? AngularMisclosureRadians,
        double? LinearMisclosureMeters,
        double? LinearMisclosureX,
        double? LinearMisclosureY,
        string Summary);

    public static Result Calculate(
        TraverseKind kind,
        IReadOnlyList<StationInput> stations,
        double startX,
        double startY,
        double initialAzimuthRadians,
        double? endX = null,
        double? endY = null,
        double? endOrientationAzimuthRadians = null,
        bool adjustTwoSided = true)
    {
        if (stations.Count < 2)
            throw new ArgumentException("Ciąg musi mieć co najmniej dwa punkty (start i kolejny).");

        if (!double.IsFinite(startX) || !double.IsFinite(startY))
            throw new ArgumentException("Współrzędne punktu początkowego są nieprawidłowe.");

        if (!double.IsFinite(initialAzimuthRadians))
            throw new ArgumentException("Azymut początkowy jest nieprawidłowy.");

        int legCount = stations.Count - 1;
        var angles = new double[legCount];
        var distances = new double[legCount];

        for (int i = 0; i < legCount; i++)
        {
            if (i == 0 && kind == TraverseKind.BezNawiazania)
            {
                // Przy ciągu bez nawiązania azymut pierwszego boku jest podany wprost.
                angles[i] = double.NaN;
            }
            else
            {
                if (stations[i].AngleRadians is not double angle || !double.IsFinite(angle))
                    throw new ArgumentException($"Podaj kąt na następną stację przy punkcie {stations[i].Number}.");
                angles[i] = angle;
            }

            if (stations[i].DistanceMeters is not double distance || !(distance > 0))
                throw new ArgumentException($"Podaj dodatnią odległość do następnego punktu przy {stations[i].Number}.");
            distances[i] = distance;
        }

        bool doAdjust = kind == TraverseKind.Dwustronnie && adjustTwoSided &&
                        endX is not null && endY is not null;

        if (doAdjust)
        {
            return CalculateTwoSidedAdjusted(
                stations, startX, startY, initialAzimuthRadians,
                endX!.Value, endY!.Value, endOrientationAzimuthRadians,
                angles, distances);
        }

        var coords = Propagate(stations, startX, startY, initialAzimuthRadians, angles, distances, kind);
        return new Result(coords, null, null, null, null, "Obliczono ciąg bez wyrównania.");
    }

    public static double AzimuthBetween(double fromX, double fromY, double toX, double toY)
    {
        double dx = toX - fromX;
        double dy = toY - fromY;
        if (Hypot(dx, dy) < 1e-9)
            throw new InvalidOperationException("Punkty nawiązania pokrywają się — nie można wyznaczyć azymutu.");
        return IntersectionCalculator.AzimuthRadians(dx, dy);
    }

    public static double ReverseAzimuth(double azimuthRadians) =>
        IntersectionCalculator.NormalizeAzimuth(azimuthRadians + Math.PI);

    public static double LeftAngleOutgoingAzimuth(double incomingAzimuthRadians, double leftAngleRadians) =>
        IntersectionCalculator.NormalizeAzimuth(incomingAzimuthRadians + leftAngleRadians - Math.PI);

    private static Result CalculateTwoSidedAdjusted(
        IReadOnlyList<StationInput> stations,
        double startX,
        double startY,
        double initialAzimuthRadians,
        double endX,
        double endY,
        double? endOrientationAzimuthRadians,
        double[] angles,
        double[] distances)
    {
        int legCount = distances.Length;
        var workingAngles = (double[])angles.Clone();
        double? angularMisclosure = null;

        if (endOrientationAzimuthRadians is double expectedEndToOrientation)
        {
            // Oczekiwany azymut ostatniego boku (przedostatni → końcowy) z nawiązania końcowego:
            // Az(end → orientation) odwrócony = Az(orientation → end) nie; potrzebujemy
            // Az boku dochodzącego do końca zgodnego z kierunkiem ciągu.
            // Przyjmujemy: expectedEndToOrientation = Az(punkt końcowy → punkt orientujący końcowy).
            // Azymut ostatniego boku ciągu (Z-1 → Z) powinien równać się Az(orientujący → końcowy) = reverse.
            double expectedLastLeg = ReverseAzimuth(expectedEndToOrientation);
            double computedLastLeg = ComputeLastLegAzimuth(initialAzimuthRadians, workingAngles);
            angularMisclosure = NormalizeMisclosure(computedLastLeg - expectedLastLeg);

            double correctionPerAngle = angularMisclosure.Value / CountFiniteAngles(workingAngles);
            for (int i = 0; i < workingAngles.Length; i++)
            {
                if (!double.IsNaN(workingAngles[i]))
                    workingAngles[i] -= correctionPerAngle;
            }
        }

        var (xs, ys, _) = PropagateCoordinates(
            startX, startY, initialAzimuthRadians, workingAngles, distances);

        double fx = xs[^1] - endX;
        double fy = ys[^1] - endY;
        double fLinear = Hypot(fx, fy);

        double sumDistances = 0;
        for (int i = 0; i < legCount; i++)
            sumDistances += distances[i];
        if (sumDistances < 1e-9)
            throw new InvalidOperationException("Suma długości boków jest zerowa.");

        // Ponowne przeliczenie z korektami Bowditcha na każdym boku.
        xs[0] = startX;
        ys[0] = startY;
        double azimuth = initialAzimuthRadians;
        for (int i = 0; i < legCount; i++)
        {
            azimuth = ResolveLegAzimuth(i, azimuth, initialAzimuthRadians, workingAngles);
            double rawX = xs[i] + distances[i] * Math.Cos(azimuth);
            double rawY = ys[i] + distances[i] * Math.Sin(azimuth);
            xs[i + 1] = rawX - fx * (distances[i] / sumDistances);
            ys[i + 1] = rawY - fy * (distances[i] / sumDistances);
        }

        xs[^1] = endX;
        ys[^1] = endY;

        var resultStations = new List<ComputedStation>(stations.Count);
        for (int i = 0; i < stations.Count; i++)
        {
            bool isControl = i == 0 || i == stations.Count - 1;
            resultStations.Add(new ComputedStation(stations[i].Number, xs[i], ys[i], isControl));
        }

        string summary = angularMisclosure is double fb
            ? $"Wyrównano (Bowditch). fβ = {FormatGon(fb)}ᵍ, fl = {fLinear:F3} m"
            : $"Wyrównano liniowo (Bowditch). fl = {fLinear:F3} m";

        return new Result(resultStations, angularMisclosure, fLinear, fx, fy, summary);
    }

    private static List<ComputedStation> Propagate(
        IReadOnlyList<StationInput> stations,
        double startX,
        double startY,
        double initialAzimuthRadians,
        double[] angles,
        double[] distances,
        TraverseKind kind)
    {
        var (xs, ys, _) = PropagateCoordinates(startX, startY, initialAzimuthRadians, angles, distances);
        var result = new List<ComputedStation>(stations.Count);
        for (int i = 0; i < stations.Count; i++)
        {
            bool isControl = kind != TraverseKind.BezNawiazania && i == 0;
            if (kind == TraverseKind.Dwustronnie && i == stations.Count - 1)
                isControl = true;
            result.Add(new ComputedStation(stations[i].Number, xs[i], ys[i], isControl));
        }
        return result;
    }

    private static (double[] Xs, double[] Ys, double LastAzimuth) PropagateCoordinates(
        double startX,
        double startY,
        double initialAzimuthRadians,
        double[] angles,
        double[] distances)
    {
        var xs = new double[distances.Length + 1];
        var ys = new double[distances.Length + 1];
        xs[0] = startX;
        ys[0] = startY;

        double azimuth = initialAzimuthRadians;
        for (int i = 0; i < distances.Length; i++)
        {
            azimuth = ResolveLegAzimuth(i, azimuth, initialAzimuthRadians, angles);
            xs[i + 1] = xs[i] + distances[i] * Math.Cos(azimuth);
            ys[i + 1] = ys[i] + distances[i] * Math.Sin(azimuth);
        }

        return (xs, ys, azimuth);
    }

    /// <summary>
    /// Dla i==0 i kąta NaN: azymut pierwszego boku = initialAzimuth (ciąg bez nawiązania).
    /// Dla i==0 z kątem: initialAzimuth = Az(O→A), wynik = Az(A→B).
    /// Dla i>0: previousLegAzimuth to azymut poprzedniego boku (równy azymutowi wejściowemu).
    /// </summary>
    private static double ResolveLegAzimuth(
        int legIndex,
        double previousLegAzimuth,
        double initialAzimuthRadians,
        double[] angles)
    {
        if (legIndex == 0 && double.IsNaN(angles[0]))
            return initialAzimuthRadians;

        if (legIndex == 0)
            return LeftAngleOutgoingAzimuth(initialAzimuthRadians, angles[0]);

        return LeftAngleOutgoingAzimuth(previousLegAzimuth, angles[legIndex]);
    }

    private static double ComputeLastLegAzimuth(double initialAzimuth, double[] angles)
    {
        double azimuth = initialAzimuth;
        for (int i = 0; i < angles.Length; i++)
            azimuth = ResolveLegAzimuth(i, azimuth, initialAzimuth, angles);
        return azimuth;
    }

    private static int CountFiniteAngles(double[] angles)
    {
        int count = 0;
        foreach (double angle in angles)
        {
            if (!double.IsNaN(angle))
                count++;
        }
        return Math.Max(1, count);
    }

    private static double NormalizeMisclosure(double radians)
    {
        double value = IntersectionCalculator.NormalizeAzimuth(radians);
        if (value > Math.PI)
            value -= 2.0 * Math.PI;
        return value;
    }

    private static string FormatGon(double radians) =>
        (radians * 200.0 / Math.PI).ToString("F4", System.Globalization.CultureInfo.InvariantCulture);

    private static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);
}
