using System;

namespace GeoAPP.Services;

/// <summary>
/// Obliczenia wcięć w układzie geodezyjnym (X = północ, Y = wschód, azymut od północy zgodnie z ruchem wskazówek zegara).
/// </summary>
public static class IntersectionCalculator
{
    public enum Side
    {
        Left,
        Right
    }

    public readonly record struct Result(double X, double Y);

    public static Result DistanceIntersection(
        double ax, double ay,
        double bx, double by,
        double distanceA,
        double distanceB,
        Side side)
    {
        if (!(distanceA > 0) || !(distanceB > 0))
            throw new ArgumentException("Odległości muszą być dodatnie.");

        double dx = bx - ax;
        double dy = by - ay;
        double c = Hypot(dx, dy);
        if (c < 1e-9)
            throw new InvalidOperationException("Punkty A i B pokrywają się.");

        if (distanceA + distanceB <= c ||
            distanceA + c <= distanceB ||
            distanceB + c <= distanceA)
            throw new InvalidOperationException("Podane odległości nie tworzą trójkąta (brak przecięcia okręgów).");

        double m = (c * c + distanceA * distanceA - distanceB * distanceB) / (2.0 * c);
        double hSquared = distanceA * distanceA - m * m;
        if (hSquared < -1e-8)
            throw new InvalidOperationException("Podane odległości nie tworzą trójkąta (brak przecięcia okręgów).");

        double h = Math.Sqrt(Math.Max(0, hSquared));
        double ux = dx / c;
        double uy = dy / c;
        // Lewa strona kierunku A→B (przeciwnie do ruchu wskazówek w płaszczyźnie X/Y).
        double nx = -uy;
        double ny = ux;
        double sign = side == Side.Left ? 1.0 : -1.0;

        return new Result(
            ax + m * ux + sign * h * nx,
            ay + m * uy + sign * h * ny);
    }

    public static Result AngularIntersection(
        double ax, double ay,
        double bx, double by,
        double angleAtARadians,
        double angleAtBRadians,
        Side side)
    {
        if (!(angleAtARadians > 0) || !(angleAtBRadians > 0))
            throw new ArgumentException("Kąty przy A i B muszą być dodatnie.");

        if (angleAtARadians + angleAtBRadians >= Math.PI - 1e-12)
            throw new InvalidOperationException("Suma kątów przy A i B musi być mniejsza niż 180°.");

        double dx = bx - ax;
        double dy = by - ay;
        double c = Hypot(dx, dy);
        if (c < 1e-9)
            throw new InvalidOperationException("Punkty A i B pokrywają się.");

        double aperture = angleAtARadians + angleAtBRadians;
        double distanceAp = c * Math.Sin(angleAtBRadians) / Math.Sin(aperture);
        double azimuthAb = AzimuthRadians(dx, dy);
        double azimuthAp = side == Side.Left
            ? NormalizeAzimuth(azimuthAb - angleAtARadians)
            : NormalizeAzimuth(azimuthAb + angleAtARadians);

        return PointFromPolar(ax, ay, distanceAp, azimuthAp);
    }

    public static Result DistanceAngleIntersection(
        double ax, double ay,
        double bx, double by,
        double distance,
        double angleRadians,
        bool distanceFromA,
        bool angleAtA,
        Side side)
    {
        if (!(distance > 0))
            throw new ArgumentException("Odległość musi być dodatnia.");
        if (!double.IsFinite(angleRadians) || Math.Abs(angleRadians) < 1e-15)
            throw new ArgumentException("Kąt nie może być zerowy.");

        double absoluteAngle = Math.Abs(angleRadians);
        // Znak kąta: dodatni = zgodny z wybraną stroną; ujemny odwraca stronę.
        Side effectiveSide = angleRadians < 0
            ? (side == Side.Left ? Side.Right : Side.Left)
            : side;

        if (distanceFromA && angleAtA)
        {
            double dx = bx - ax;
            double dy = by - ay;
            if (Hypot(dx, dy) < 1e-9)
                throw new InvalidOperationException("Punkty A i B pokrywają się.");

            double azimuthAb = AzimuthRadians(dx, dy);
            double azimuthAp = effectiveSide == Side.Left
                ? NormalizeAzimuth(azimuthAb - absoluteAngle)
                : NormalizeAzimuth(azimuthAb + absoluteAngle);
            return PointFromPolar(ax, ay, distance, azimuthAp);
        }

        if (!distanceFromA && !angleAtA)
        {
            double dx = ax - bx;
            double dy = ay - by;
            if (Hypot(dx, dy) < 1e-9)
                throw new InvalidOperationException("Punkty A i B pokrywają się.");

            double azimuthBa = AzimuthRadians(dx, dy);
            double azimuthBp = effectiveSide == Side.Left
                ? NormalizeAzimuth(azimuthBa - absoluteAngle)
                : NormalizeAzimuth(azimuthBa + absoluteAngle);
            return PointFromPolar(bx, by, distance, azimuthBp);
        }

        // Odległość z jednego punktu, kąt przy drugim — najpierw wyznacz drugi bok z sinusa, potem azymut.
        if (distanceFromA && !angleAtA)
        {
            // d = AP, kąt β przy B; potrzebujemy kąta przy A z prawa sinusów po zbudowaniu trójkąta.
            // Prościej: okrąg o środku A i promieniu d + promień z kątem przy B.
            // Użyj: z punktu B, kierunek BP tworzy kąt β z BA; |AP|=d.
            return DistanceFromAAngleAtB(ax, ay, bx, by, distance, absoluteAngle, effectiveSide);
        }

        // distance from B, angle at A
        return DistanceFromBAngleAtA(ax, ay, bx, by, distance, absoluteAngle, effectiveSide);
    }

    private static Result DistanceFromAAngleAtB(
        double ax, double ay,
        double bx, double by,
        double distanceAp,
        double angleAtB,
        Side side)
    {
        double dx = ax - bx;
        double dy = ay - by;
        double c = Hypot(dx, dy);
        if (c < 1e-9)
            throw new InvalidOperationException("Punkty A i B pokrywają się.");

        // W trójkącie ABP: AP=d, kąt B=β, bok AB=c.
        // Z prawa cosinusów: BP² = AP² + AB² - 2·AP·AB·cos(∠BAP) — nie znamy ∠A.
        // Rozwiązanie geometryczne: punkt P leży na okręgu o środku A i na promieniu z B
        // pod kątem β względem BA. To daje dwa kandydatów (jak odległości), filtrujemy |AP|=d.
        double azimuthBa = AzimuthRadians(dx, dy);
        double azimuthBp = side == Side.Left
            ? NormalizeAzimuth(azimuthBa - angleAtB)
            : NormalizeAzimuth(azimuthBa + angleAtB);

        // P = B + t * unit(BP), |P-A| = distanceAp → równanie kwadratowe na t.
        double ux = Math.Cos(azimuthBp);
        double uy = Math.Sin(azimuthBp);
        double fx = bx - ax;
        double fy = by - ay;
        double a = 1.0;
        double b = 2.0 * (fx * ux + fy * uy);
        double cCoef = fx * fx + fy * fy - distanceAp * distanceAp;
        double discriminant = b * b - 4.0 * a * cCoef;
        if (discriminant < -1e-8)
            throw new InvalidOperationException("Brak rozwiązania dla podanej odległości i kąta.");

        discriminant = Math.Max(0, discriminant);
        double sqrtD = Math.Sqrt(discriminant);
        double t1 = (-b + sqrtD) / (2.0 * a);
        double t2 = (-b - sqrtD) / (2.0 * a);
        double t = PickPositiveDistance(t1, t2);
        if (!(t > 0))
            throw new InvalidOperationException("Brak dodatniego rozwiązania dla podanej odległości i kąta.");

        return new Result(bx + t * ux, by + t * uy);
    }

    private static Result DistanceFromBAngleAtA(
        double ax, double ay,
        double bx, double by,
        double distanceBp,
        double angleAtA,
        Side side)
    {
        double dx = bx - ax;
        double dy = by - ay;
        double c = Hypot(dx, dy);
        if (c < 1e-9)
            throw new InvalidOperationException("Punkty A i B pokrywają się.");

        double azimuthAb = AzimuthRadians(dx, dy);
        double azimuthAp = side == Side.Left
            ? NormalizeAzimuth(azimuthAb - angleAtA)
            : NormalizeAzimuth(azimuthAb + angleAtA);

        double ux = Math.Cos(azimuthAp);
        double uy = Math.Sin(azimuthAp);
        double fx = ax - bx;
        double fy = ay - by;
        double b = 2.0 * (fx * ux + fy * uy);
        double cCoef = fx * fx + fy * fy - distanceBp * distanceBp;
        double discriminant = b * b - 4.0 * cCoef;
        if (discriminant < -1e-8)
            throw new InvalidOperationException("Brak rozwiązania dla podanej odległości i kąta.");

        discriminant = Math.Max(0, discriminant);
        double sqrtD = Math.Sqrt(discriminant);
        double t1 = (-b + sqrtD) / 2.0;
        double t2 = (-b - sqrtD) / 2.0;
        double t = PickPositiveDistance(t1, t2);
        if (!(t > 0))
            throw new InvalidOperationException("Brak dodatniego rozwiązania dla podanej odległości i kąta.");

        return new Result(ax + t * ux, ay + t * uy);
    }

    private static double PickPositiveDistance(double t1, double t2)
    {
        bool t1Ok = t1 > 1e-9;
        bool t2Ok = t2 > 1e-9;
        if (t1Ok && t2Ok)
            return Math.Min(t1, t2);
        if (t1Ok) return t1;
        if (t2Ok) return t2;
        return double.NaN;
    }

    private static Result PointFromPolar(double x, double y, double distance, double azimuthRadians) =>
        new(x + distance * Math.Cos(azimuthRadians), y + distance * Math.Sin(azimuthRadians));

    /// <summary>Azymut od północy (oś X) zgodnie z ruchem wskazówek zegara.</summary>
    public static double AzimuthRadians(double deltaX, double deltaY) =>
        NormalizeAzimuth(Math.Atan2(deltaY, deltaX));

    public static double NormalizeAzimuth(double radians)
    {
        const double twoPi = Math.PI * 2.0;
        double value = radians % twoPi;
        if (value < 0) value += twoPi;
        return value;
    }

    public static double ToRadians(double value, bool useGons) =>
        useGons ? value * (Math.PI / 200.0) : value * (Math.PI / 180.0);

    public static double Distance(double ax, double ay, double bx, double by) =>
        Hypot(bx - ax, by - ay);

    private static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);
}

