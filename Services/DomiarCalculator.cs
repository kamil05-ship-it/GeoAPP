using System;
using System.Collections.Generic;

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

    public readonly record struct PolarResult(
        double X,
        double Y,
        double? H,
        double HorizontalDistance,
        double AzimuthRadians,
        string Summary);

    /// <summary>
    /// Domiar biegunowy pełny: stanowisko S, orientacja S→O (lub azymut), kąt poziomy β (lewy od orientacji),
    /// odległość pozioma d (opcjonalnie skośna + kąt pionowy).
    /// </summary>
    public static PolarResult PolarFull(
        double stationX, double stationY,
        double orientationAzimuthRadians,
        double horizontalAngleRadians,
        double horizontalDistance,
        double? stationH = null,
        double? instrumentHeight = null,
        double? targetHeight = null,
        double? zenithRadians = null)
    {
        if (!(horizontalDistance > 0) || !double.IsFinite(horizontalDistance))
            throw new ArgumentException("Odległość pozioma musi być dodatnia.");
        if (!double.IsFinite(horizontalAngleRadians) || !double.IsFinite(orientationAzimuthRadians))
            throw new ArgumentException("Kąt i azymut orientacji muszą być liczbami.");

        double az = IntersectionCalculator.NormalizeAzimuth(orientationAzimuthRadians + horizontalAngleRadians);
        double x = stationX + horizontalDistance * Math.Cos(az);
        double y = stationY + horizontalDistance * Math.Sin(az);

        double? h = null;
        if (stationH is double hs && zenithRadians is double z &&
            instrumentHeight is double i && targetHeight is double t)
        {
            // zenit: 0 = zenit, 100ᵍ = poziom; ΔH = d·ctg(z) + i − t  (d pozioma)
            // przy z w radianach: ΔH = d / tan(z) gdy z od zenitu... używamy kąta od poziomu: elev = π/2 − z
            double elev = Math.PI / 2.0 - z;
            double dh = horizontalDistance * Math.Tan(elev) + i - t;
            h = hs + dh;
        }

        string summary = h is double hh
            ? $"Domiar biegunowy (pełny+H) — d={horizontalDistance:F3} m, β={horizontalAngleRadians * 200.0 / Math.PI:F4}ᵍ, H={hh:F3} m"
            : $"Domiar biegunowy (pełny) — d={horizontalDistance:F3} m, β={horizontalAngleRadians * 200.0 / Math.PI:F4}ᵍ";

        return new PolarResult(x, y, h, horizontalDistance, az, summary);
    }

    /// <summary>
    /// Domiar biegunowy skrócony: stanowisko + azymut na punkt (bez osobnego kąta od orientacji) + odległość.
    /// </summary>
    public static PolarResult PolarShort(
        double stationX, double stationY,
        double azimuthRadians,
        double horizontalDistance,
        double? stationH = null,
        double? deltaH = null)
    {
        if (!(horizontalDistance > 0) || !double.IsFinite(horizontalDistance))
            throw new ArgumentException("Odległość pozioma musi być dodatnia.");
        if (!double.IsFinite(azimuthRadians))
            throw new ArgumentException("Azymut musi być liczbą.");

        double az = IntersectionCalculator.NormalizeAzimuth(azimuthRadians);
        double x = stationX + horizontalDistance * Math.Cos(az);
        double y = stationY + horizontalDistance * Math.Sin(az);
        double? h = stationH is double hs && deltaH is double dh ? hs + dh : null;

        string summary = h is double hh
            ? $"Domiar biegunowy (skrócony+H) — d={horizontalDistance:F3} m, Az={azimuthRadians * 200.0 / Math.PI:F4}ᵍ, H={hh:F3} m"
            : $"Domiar biegunowy (skrócony) — d={horizontalDistance:F3} m, Az={azimuthRadians * 200.0 / Math.PI:F4}ᵍ";

        return new PolarResult(x, y, h, horizontalDistance, az, summary);
    }

    /// <summary>
    /// Łańcuch domiarów ortogonalnych: kolejne (lᵢ, dᵢ) liczone od A wzdłuż A→B
    /// (l = odległość od A, nie przyrost względem poprzedniego).
    /// </summary>
    public static Result[] OrthogonalChain(
        double ax, double ay,
        double bx, double by,
        IReadOnlyList<(double StationAlong, double Offset, OffsetSide Side)> shots)
    {
        if (shots.Count == 0)
            throw new ArgumentException("Łańcuch wymaga co najmniej jednego domiaru.");

        var results = new Result[shots.Count];
        for (int i = 0; i < shots.Count; i++)
        {
            var (l, d, side) = shots[i];
            results[i] = Orthogonal(ax, ay, bx, by, l, d, side);
            results[i] = results[i] with
            {
                Summary = $"Domiar łańcuchowy [{i + 1}/{shots.Count}] — l={l:F3} m, d={d:F3} m"
            };
        }

        return results;
    }

    /// <summary>
    /// Łańcuch przyrostowy (jak obliczenia „po bokach”): każda odcięta Δl jest dodawana do poprzedniej
    /// pozycji wzdłuż A→B (pierwsza odcięta = od A).
    /// </summary>
    public static Result[] OrthogonalChainIncremental(
        double ax, double ay,
        double bx, double by,
        IReadOnlyList<(double DeltaAlong, double Offset, OffsetSide Side)> shots)
    {
        if (shots.Count == 0)
            throw new ArgumentException("Łańcuch wymaga co najmniej jednego domiaru.");

        var results = new Result[shots.Count];
        double station = 0;
        for (int i = 0; i < shots.Count; i++)
        {
            var (dl, d, side) = shots[i];
            if (!double.IsFinite(dl))
                throw new ArgumentException($"Δl [{i + 1}] musi być liczbą.");
            station += dl;
            results[i] = Orthogonal(ax, ay, bx, by, station, d, side);
            results[i] = results[i] with
            {
                Summary =
                    $"Domiar łańcuchowy przyrostowy [{i + 1}/{shots.Count}] — Δl={dl:F3} m, lΣ={station:F3} m, d={d:F3} m"
            };
        }

        return results;
    }

    /// <summary>Odległość skośna + kąt zenitalny → odległość pozioma.</summary>
    public static double SlopeToHorizontal(double slopeDistance, double zenithRadians)
    {
        if (!(slopeDistance > 0) || !double.IsFinite(slopeDistance) || !double.IsFinite(zenithRadians))
            throw new ArgumentException("Odległość skośna i kąt zenitalny muszą być poprawne.");
        return slopeDistance * Math.Sin(zenithRadians);
    }
}
