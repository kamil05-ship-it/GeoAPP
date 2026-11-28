using System;

namespace GeoAPP.Services;

/// <summary>
/// Domiar liniowy / ortogonalny: punkt z odciętej wzdłuż bazy A→B i rzędnej prostopadłej.
/// Układ geodezyjny: X = północ, Y = wschód.
/// </summary>
public static class DomiarCalculator
{
    public enum OffsetSide
    {
        Left,
        Right
    }

    public readonly record struct Result(
        double X,
        double Y,
        double StationDistance,
        double Offset,
        double AzimuthRadians,
        string Summary);

    /// <param name="stationAlong">Odcięta l — odległość od A wzdłuż A→B (może być ujemna lub &gt; |AB|).</param>
    /// <param name="offset">Rzędna d — odległość prostopadła (zawsze ≥ 0; stronę wybiera <paramref name="side"/>).</param>
    public static Result Orthogonal(
        double ax, double ay,
        double bx, double by,
        double stationAlong,
        double offset,
        OffsetSide side)
    {
        if (!(offset >= 0) || !double.IsFinite(offset) || !double.IsFinite(stationAlong))
            throw new ArgumentException("Odcięta i rzędna muszą być liczbami; rzędna ≥ 0.");

        double dx = bx - ax;
        double dy = by - ay;
        double ab = Math.Sqrt(dx * dx + dy * dy);
        if (ab < 1e-9)
            throw new InvalidOperationException("Punkty A i B pokrywają się — brak kierunku bazy.");

        double ux = dx / ab;
        double uy = dy / ab;
        // Lewa względem A→B (przeciwnie do wskazówek w płaszczyźnie X/Y).
        double nx = -uy;
        double ny = ux;
        double sign = side == OffsetSide.Left ? 1.0 : -1.0;

        double x = ax + stationAlong * ux + sign * offset * nx;
        double y = ay + stationAlong * uy + sign * offset * ny;
        double az = IntersectionCalculator.AzimuthRadians(dx, dy);

        return new Result(
            x, y, stationAlong, offset, az,
            $"Domiar ortogonalny — l={stationAlong:F3} m, d={offset:F3} m, |AB|={ab:F3} m");
    }

    /// <summary>Domiar liniowy: punkt w odległości <paramref name="distance"/> od A w kierunku A→B (lub przeciwnym przy ujemnej).</summary>
    public static Result Linear(
        double ax, double ay,
        double bx, double by,
        double distance)
    {
        if (!double.IsFinite(distance))
            throw new ArgumentException("Odległość musi być liczbą.");

        double dx = bx - ax;
        double dy = by - ay;
        double ab = Math.Sqrt(dx * dx + dy * dy);
        if (ab < 1e-9)
            throw new InvalidOperationException("Punkty A i B pokrywają się — brak kierunku.");

        double ux = dx / ab;
        double uy = dy / ab;
        double x = ax + distance * ux;
        double y = ay + distance * uy;
        double az = IntersectionCalculator.AzimuthRadians(dx, dy);

        return new Result(
            x, y, distance, 0, az,
            $"Domiar liniowy — s={distance:F3} m w kierunku A→B (|AB|={ab:F3} m)");
    }
}
