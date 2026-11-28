using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Services;

/// <summary>
/// Przybliżone współrzędne punktów z pomiarów stanowiskowych (polarne: odległość + kąt/kierunek).
/// </summary>
public static class StationCoordinateCalculator
{
    public readonly record struct Point(string Number, double X, double Y, bool IsKnown);

    public readonly record struct Observation(
        NetworkLeastSquaresAdjuster.ObservationKind Kind,
        string Station,
        string Target,
        string? Reference,
        double Value);

    public readonly record struct ComputedPoint(string Number, double X, double Y, string FromStation, string Method);

    public readonly record struct Result(
        IReadOnlyList<ComputedPoint> Computed,
        IReadOnlyList<string> Warnings,
        string Summary);

    public static Result Compute(
        IReadOnlyList<Point> points,
        IReadOnlyList<Observation> observations,
        int maxPasses = 8)
    {
        if (points.Count == 0)
            throw new ArgumentException("Brak punktów sieci.");
        if (observations.Count == 0)
            throw new ArgumentException("Brak obserwacji do obliczenia współrzędnych.");

        var coords = new Dictionary<string, (double X, double Y, bool Known)>(StringComparer.Ordinal);
        var initiallyKnown = new HashSet<string>(StringComparer.Ordinal);
        foreach (Point p in points)
        {
            bool known = p.IsKnown && !double.IsNaN(p.X) && !double.IsNaN(p.Y);
            coords[p.Number] = (p.X, p.Y, known);
            if (known)
                initiallyKnown.Add(p.Number);
        }

        var computed = new Dictionary<string, ComputedPoint>(StringComparer.Ordinal);
        var warnings = new List<string>();

        for (int pass = 0; pass < maxPasses; pass++)
        {
            int before = computed.Count;
            TryComputeFromAngles(coords, observations, computed, warnings);
            TryComputeFromDirections(coords, observations, computed, warnings, initiallyKnown);
            if (computed.Count == before)
                break;
        }

        string summary = computed.Count == 0
            ? "Nie udało się obliczyć żadnego punktu — potrzebne odległości z kątem/kierunkiem od znanego stanowiska."
            : "Obliczono współrzędne {0} punktów z pomiarów stanowiskowych.";

        return new Result(computed.Values.OrderBy(p => p.Number, StringComparer.Ordinal).ToList(), warnings, summary);
    }

    private static void TryComputeFromAngles(
        Dictionary<string, (double X, double Y, bool Known)> coords,
        IReadOnlyList<Observation> observations,
        Dictionary<string, ComputedPoint> computed,
        List<string> warnings)
    {
        var distances = observations
            .Where(o => o.Kind == NetworkLeastSquaresAdjuster.ObservationKind.Distance)
            .ToLookup(o => DistKey(o.Station, o.Target), StringComparer.Ordinal);

        foreach (Observation obs in observations)
        {
            if (obs.Kind != NetworkLeastSquaresAdjuster.ObservationKind.HorizontalAngle)
                continue;
            if (string.IsNullOrWhiteSpace(obs.Reference))
                continue;
            if (!coords.TryGetValue(obs.Station, out var station) || !station.Known)
                continue;
            if (!coords.TryGetValue(obs.Reference, out var reference) || !reference.Known)
                continue;

            double? distance = FindDistance(distances, obs.Station, obs.Target);
            if (distance is null)
            {
                warnings.Add($"Kąt {obs.Station}→{obs.Target}/{obs.Reference}: brak odległości — pominięto.");
                continue;
            }

            double azRef = TraverseCalculator.AzimuthBetween(station.X, station.Y, reference.X, reference.Y);
            double azTarget = IntersectionCalculator.NormalizeAzimuth(azRef + obs.Value);
            double x = station.X + distance.Value * Math.Cos(azTarget);
            double y = station.Y + distance.Value * Math.Sin(azTarget);
            coords[obs.Target] = (x, y, true);
            computed[obs.Target] = new ComputedPoint(obs.Target, x, y, obs.Station, "kąt+odległość");
        }
    }

    private static void TryComputeFromDirections(
        Dictionary<string, (double X, double Y, bool Known)> coords,
        IReadOnlyList<Observation> observations,
        Dictionary<string, ComputedPoint> computed,
        List<string> warnings,
        HashSet<string> initiallyKnown)
    {
        var byStation = observations
            .Where(o => o.Kind == NetworkLeastSquaresAdjuster.ObservationKind.Direction)
            .GroupBy(o => o.Station, StringComparer.Ordinal);

        var distances = observations
            .Where(o => o.Kind == NetworkLeastSquaresAdjuster.ObservationKind.Distance)
            .ToLookup(o => DistKey(o.Station, o.Target), StringComparer.Ordinal);

        foreach (var group in byStation)
        {
            string stationNumber = group.Key;
            if (!coords.TryGetValue(stationNumber, out var station) || !station.Known)
                continue;

            double? orientation = null;
            foreach (Observation dir in group)
            {
                // Orientacja tylko z punktów znanych na starcie (nie z właśnie obliczonych w tej sesji).
                if (!initiallyKnown.Contains(dir.Target))
                    continue;
                if (!coords.TryGetValue(dir.Target, out var known) || !known.Known)
                    continue;
                double az = TraverseCalculator.AzimuthBetween(station.X, station.Y, known.X, known.Y);
                orientation = IntersectionCalculator.NormalizeAzimuth(az - dir.Value);
                break;
            }

            if (orientation is null)
            {
                warnings.Add($"Stanowisko {stationNumber}: brak kierunku na znany punkt — nie ustalono orientacji.");
                continue;
            }

            foreach (Observation dir in group)
            {
                double? distance = FindDistance(distances, stationNumber, dir.Target);
                if (distance is null)
                {
                    warnings.Add($"Kierunek {stationNumber}→{dir.Target}: brak odległości — pominięto.");
                    continue;
                }

                double az = IntersectionCalculator.NormalizeAzimuth(orientation.Value + dir.Value);
                double x = station.X + distance.Value * Math.Cos(az);
                double y = station.Y + distance.Value * Math.Sin(az);
                coords[dir.Target] = (x, y, true);
                computed[dir.Target] = new ComputedPoint(dir.Target, x, y, stationNumber, "kierunek+odległość");
            }
        }
    }

    private static string DistKey(string a, string b) => $"{a}|{b}";

    private static double? FindDistance(
        ILookup<string, Observation> distances,
        string station,
        string target)
    {
        foreach (Observation obs in distances[DistKey(station, target)])
            return obs.Value;
        foreach (Observation obs in distances[DistKey(target, station)])
            return obs.Value;
        return null;
    }
}
