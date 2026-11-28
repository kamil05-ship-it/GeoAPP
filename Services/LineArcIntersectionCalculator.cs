using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Services;

/// <summary>Przecięcie prostych i łuków (okręgów) w układzie X-północ / Y-wschód.</summary>
public static class LineArcIntersectionCalculator
{
    public readonly record struct Point2(double X, double Y);

    public readonly record struct Result(IReadOnlyList<Point2> Points, string Summary);

    public static Result LineLine(
        double a1x, double a1y, double a2x, double a2y,
        double b1x, double b1y, double b2x, double b2y)
    {
        double dax = a2x - a1x;
        double day = a2y - a1y;
        double dbx = b2x - b1x;
        double dby = b2y - b1y;
        double den = dax * dby - day * dbx;
        if (Math.Abs(den) < 1e-12)
            throw new InvalidOperationException("Proste są równoległe (brak przecięcia).");

        double t = ((b1x - a1x) * dby - (b1y - a1y) * dbx) / den;
        var p = new Point2(a1x + t * dax, a1y + t * day);
        return new Result([p], $"Przecięcie prostych — P=({p.X:F3}; {p.Y:F3})");
    }

    public static Result LineCircle(
        double a1x, double a1y, double a2x, double a2y,
        double cx, double cy, double radius)
    {
        if (!(radius > 0))
            throw new ArgumentException("Promień łuku/okręgu musi być dodatni.");

        double dx = a2x - a1x;
        double dy = a2y - a1y;
        double len2 = dx * dx + dy * dy;
        if (len2 < 1e-18)
            throw new InvalidOperationException("Punkty definiujące prostą pokrywają się.");

        double fx = a1x - cx;
        double fy = a1y - cy;
        double a = len2;
        double b = 2.0 * (fx * dx + fy * dy);
        double c = fx * fx + fy * fy - radius * radius;
        double disc = b * b - 4.0 * a * c;
        if (disc < -1e-8)
            throw new InvalidOperationException("Prosta nie przecina okręgu.");

        disc = Math.Max(0, disc);
        double sqrtD = Math.Sqrt(disc);
        double t1 = (-b + sqrtD) / (2.0 * a);
        double t2 = (-b - sqrtD) / (2.0 * a);

        var points = new System.Collections.Generic.List<Point2>();
        points.Add(new Point2(a1x + t1 * dx, a1y + t1 * dy));
        if (Math.Abs(t1 - t2) > 1e-10)
            points.Add(new Point2(a1x + t2 * dx, a1y + t2 * dy));

        string summary = points.Count == 1
            ? $"Styczność prosta–okrąg — P=({points[0].X:F3}; {points[0].Y:F3})"
            : $"Przecięcie prosta–okrąg — 2 punkty";
        return new Result(points, summary);
    }

    public static Result CircleCircle(
        double c1x, double c1y, double r1,
        double c2x, double c2y, double r2)
    {
        if (!(r1 > 0) || !(r2 > 0))
            throw new ArgumentException("Promienie muszą być dodatnie.");

        ResectionCalculator.Point2[] raw = ResectionCalculator.IntersectCircles(c1x, c1y, r1, c2x, c2y, r2);
        if (raw.Length == 0)
            throw new InvalidOperationException("Okręgi nie przecinają się.");

        Point2[] pts = raw.Select(p => new Point2(p.X, p.Y)).ToArray();
        string summary = pts.Length == 1
            ? $"Styczność okręgów — P=({pts[0].X:F3}; {pts[0].Y:F3})"
            : $"Przecięcie okręgów — 2 punkty";
        return new Result(pts, summary);
    }
}
