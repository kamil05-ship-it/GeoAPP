using System;
using System.Collections.Generic;

namespace GeoAPP.Services;

/// <summary>
/// Wcięcie wstecz: Pothenot (Cassini, 3 punkty + 2 kąty w P) oraz Hansen (2 punkty znane + 2 nieznane).
/// </summary>
public static class ResectionCalculator
{
    public readonly record struct Point2(double X, double Y);

    public readonly record struct PothenotResult(double X, double Y, string Summary);

    public readonly record struct HansenResult(
        double Px, double Py,
        double Qx, double Qy,
        string Summary);

    /// <summary>
    /// Pothenot / Cassini: znane A, B, C; w punkcie P zmierzono kąty α=∠APB i β=∠BPC
    /// (kolejność celów A→B→C wokół P). Kąty w radianach, dodatnie.
    /// </summary>
    public static PothenotResult Pothenot(
        double ax, double ay,
        double bx, double by,
        double cx, double cy,
        double angleApbRadians,
        double angleBpcRadians)
    {
        if (!(angleApbRadians > 1e-12) || !(angleBpcRadians > 1e-12))
            throw new ArgumentException("Kąty α=∠APB i β=∠BPC muszą być dodatnie.");

        if (angleApbRadians + angleBpcRadians >= Math.PI - 1e-12)
            throw new InvalidOperationException("Suma kątów α+β musi być mniejsza niż 200ᵍ (180°).");

        EnsureDistinct(ax, ay, bx, by, "A", "B");
        EnsureDistinct(bx, by, cx, cy, "B", "C");
        EnsureDistinct(ax, ay, cx, cy, "A", "C");

        var centersAb = CircleCentersForSegment(ax, ay, bx, by, angleApbRadians);
        var centersBc = CircleCentersForSegment(bx, by, cx, cy, angleBpcRadians);

        var candidates = new List<Point2>();
        foreach (var (c1, r1) in centersAb)
        {
            foreach (var (c2, r2) in centersBc)
            {
                foreach (Point2 p in IntersectCircles(c1.X, c1.Y, r1, c2.X, c2.Y, r2))
                {
                    if (Hypot(p.X - ax, p.Y - ay) < 1e-6 ||
                        Hypot(p.X - bx, p.Y - by) < 1e-6 ||
                        Hypot(p.X - cx, p.Y - cy) < 1e-6)
                        continue;
                    candidates.Add(p);
                }
            }
        }

        if (candidates.Count == 0)
        {
            Point2 numeric = SolvePothenotNumerically(ax, ay, bx, by, cx, cy, angleApbRadians, angleBpcRadians);
            return new PothenotResult(numeric.X, numeric.Y,
                $"Pothenot OK (numerycznie) — P=({numeric.X:F3}; {numeric.Y:F3})");
        }

        Point2 best = PickBestPothenot(candidates, ax, ay, bx, by, cx, cy, angleApbRadians, angleBpcRadians);
        return new PothenotResult(best.X, best.Y,
            $"Pothenot OK — P=({best.X:F3}; {best.Y:F3})");
    }

    /// <summary>
    /// Hansen: znane A, B; nieznane P, Q.
    /// Kąty: α=∠APQ, β=∠BPQ (w P), γ=∠AQP, δ=∠BQP (w Q), wszystkie dodatnie w radianach.
    /// </summary>
    public static HansenResult Hansen(
        double ax, double ay,
        double bx, double by,
        double angleApqRadians,
        double angleBpqRadians,
        double angleAqpRadians,
        double angleBqpRadians)
    {
        if (!(angleApqRadians > 1e-12) || !(angleBpqRadians > 1e-12) ||
            !(angleAqpRadians > 1e-12) || !(angleBqpRadians > 1e-12))
            throw new ArgumentException("Wszystkie cztery kąty Hansena muszą być dodatnie.");

        EnsureDistinct(ax, ay, bx, by, "A", "B");

        double angleApbAtP = angleApqRadians + angleBpqRadians;
        double angleAqbAtQ = angleAqpRadians + angleBqpRadians;
        if (angleApbAtP >= Math.PI - 1e-12 || angleAqbAtQ >= Math.PI - 1e-12)
            throw new InvalidOperationException("Suma kątów przy P lub Q jest zbyt duża (≥ 180°).");

        var pCenters = CircleCentersForSegment(ax, ay, bx, by, angleApbAtP);
        var qCenters = CircleCentersForSegment(ax, ay, bx, by, angleAqbAtQ);

        // Punkty P/Q leżą na odpowiednich okręgach; wybieramy parę minimalizującą błąd kątów α,β,γ,δ.
        var pSamples = SampleCirclePoints(pCenters, ax, ay, bx, by, 36);
        var qSamples = SampleCirclePoints(qCenters, ax, ay, bx, by, 36);

        Point2? bestP = null;
        Point2? bestQ = null;
        double bestErr = double.MaxValue;

        foreach (Point2 p in pSamples)
        {
            foreach (Point2 q in qSamples)
            {
                if (Hypot(q.X - p.X, q.Y - p.Y) < 1e-3) continue;

                double err =
                    Sq(AngleAt(p.X, p.Y, ax, ay, q.X, q.Y) - angleApqRadians) +
                    Sq(AngleAt(p.X, p.Y, bx, by, q.X, q.Y) - angleBpqRadians) +
                    Sq(AngleAt(q.X, q.Y, ax, ay, p.X, p.Y) - angleAqpRadians) +
                    Sq(AngleAt(q.X, q.Y, bx, by, p.X, p.Y) - angleBqpRadians);

                if (err < bestErr)
                {
                    bestErr = err;
                    bestP = p;
                    bestQ = q;
                }
            }
        }

        if (bestP is null || bestQ is null)
            throw new InvalidOperationException("Brak rozwiązania Hansena dla podanych kątów.");

        // Doprecyzowanie numeryczne (Newton 4D → 2×2 dla P i Q naprzemiennie).
        Point2 pRefined = RefineHansenPoint(bestP.Value, bestQ.Value, ax, ay, bx, by,
            angleApqRadians, angleBpqRadians, isP: true);
        Point2 qRefined = RefineHansenPoint(bestQ.Value, pRefined, ax, ay, bx, by,
            angleAqpRadians, angleBqpRadians, isP: false);
        pRefined = RefineHansenPoint(pRefined, qRefined, ax, ay, bx, by,
            angleApqRadians, angleBpqRadians, isP: true);

        double finalErr =
            Sq(AngleAt(pRefined.X, pRefined.Y, ax, ay, qRefined.X, qRefined.Y) - angleApqRadians) +
            Sq(AngleAt(pRefined.X, pRefined.Y, bx, by, qRefined.X, qRefined.Y) - angleBpqRadians) +
            Sq(AngleAt(qRefined.X, qRefined.Y, ax, ay, pRefined.X, pRefined.Y) - angleAqpRadians) +
            Sq(AngleAt(qRefined.X, qRefined.Y, bx, by, pRefined.X, pRefined.Y) - angleBqpRadians);

        if (finalErr > 1e-4)
            throw new InvalidOperationException(
                "Hansen: rozwiązanie nie spełnia kątów z wystarczającą dokładnością. Sprawdź dane.");

        return new HansenResult(
            pRefined.X, pRefined.Y, qRefined.X, qRefined.Y,
            $"Hansen OK — P=({pRefined.X:F3}; {pRefined.Y:F3}), Q=({qRefined.X:F3}; {qRefined.Y:F3})");
    }

    private static Point2 RefineHansenPoint(
        Point2 point, Point2 other,
        double ax, double ay, double bx, double by,
        double angleA, double angleB, bool isP)
    {
        double px = point.X;
        double py = point.Y;
        for (int i = 0; i < 20; i++)
        {
            double r1 = (isP
                ? AngleAt(px, py, ax, ay, other.X, other.Y)
                : AngleAt(px, py, ax, ay, other.X, other.Y)) - angleA;
            double r2 = (isP
                ? AngleAt(px, py, bx, by, other.X, other.Y)
                : AngleAt(px, py, bx, by, other.X, other.Y)) - angleB;

            if (Math.Abs(r1) < 1e-12 && Math.Abs(r2) < 1e-12)
                break;

            const double h = 1e-3;
            double f1x = AngleAt(px + h, py, ax, ay, other.X, other.Y) - angleA;
            double f1y = AngleAt(px, py + h, ax, ay, other.X, other.Y) - angleA;
            double f2x = AngleAt(px + h, py, bx, by, other.X, other.Y) - angleB;
            double f2y = AngleAt(px, py + h, bx, by, other.X, other.Y) - angleB;
            double j11 = (f1x - r1) / h;
            double j12 = (f1y - r1) / h;
            double j21 = (f2x - r2) / h;
            double j22 = (f2y - r2) / h;
            double det = j11 * j22 - j12 * j21;
            if (Math.Abs(det) < 1e-18) break;
            px += (r1 * j22 - r2 * j12) / det;
            py += (j11 * r2 - j21 * r1) / det;
        }

        return new Point2(px, py);
    }

    private static List<Point2> SampleCirclePoints(
        IReadOnlyList<(Point2 Center, double Radius)> circles,
        double ax, double ay, double bx, double by,
        int samplesPerCircle)
    {
        var list = new List<Point2>();
        foreach (var (center, radius) in circles)
        {
            for (int i = 0; i < samplesPerCircle; i++)
            {
                double t = 2.0 * Math.PI * i / samplesPerCircle;
                double x = center.X + radius * Math.Cos(t);
                double y = center.Y + radius * Math.Sin(t);
                if (Hypot(x - ax, y - ay) < 1e-4 || Hypot(x - bx, y - by) < 1e-4)
                    continue;
                list.Add(new Point2(x, y));
            }
        }

        return list;
    }

    private static Point2 PickBestPothenot(
        List<Point2> candidates,
        double ax, double ay, double bx, double by, double cx, double cy,
        double alpha, double beta)
    {
        Point2 best = candidates[0];
        double bestErr = double.MaxValue;
        foreach (Point2 p in candidates)
        {
            double err =
                Sq(AngleAt(p.X, p.Y, ax, ay, bx, by) - alpha) +
                Sq(AngleAt(p.X, p.Y, bx, by, cx, cy) - beta);
            if (err < bestErr)
            {
                bestErr = err;
                best = p;
            }
        }

        if (bestErr > 1e-4)
            return SolvePothenotNumerically(ax, ay, bx, by, cx, cy, alpha, beta);
        return best;
    }

    private static Point2 SolvePothenotNumerically(
        double ax, double ay, double bx, double by, double cx, double cy,
        double alpha, double beta)
    {
        double px = (ax + bx + cx) / 3.0;
        double py = (ay + by + cy) / 3.0;

        for (int iter = 0; iter < 40; iter++)
        {
            double r1 = AngleAt(px, py, ax, ay, bx, by) - alpha;
            double r2 = AngleAt(px, py, bx, by, cx, cy) - beta;
            if (Math.Abs(r1) < 1e-12 && Math.Abs(r2) < 1e-12)
                break;

            const double h = 1e-3;
            double f1x = AngleAt(px + h, py, ax, ay, bx, by) - alpha;
            double f1y = AngleAt(px, py + h, ax, ay, bx, by) - alpha;
            double f2x = AngleAt(px + h, py, bx, by, cx, cy) - beta;
            double f2y = AngleAt(px, py + h, bx, by, cx, cy) - beta;
            double j11 = (f1x - r1) / h;
            double j12 = (f1y - r1) / h;
            double j21 = (f2x - r2) / h;
            double j22 = (f2y - r2) / h;
            double det = j11 * j22 - j12 * j21;
            if (Math.Abs(det) < 1e-18)
                throw new InvalidOperationException("Pothenot: układ osobliwy (punkty niemal współliniowe z P).");

            double dx = (r1 * j22 - r2 * j12) / det;
            double dy = (j11 * r2 - j21 * r1) / det;
            px += dx;
            py += dy;
            if (Hypot(dx, dy) < 1e-8)
                break;
        }

        return new Point2(px, py);
    }

    /// <summary>Środki okręgów, z których odcinek AB widoczny jest pod kątem θ.</summary>
    private static List<(Point2 Center, double Radius)> CircleCentersForSegment(
        double ax, double ay, double bx, double by, double angleRadians)
    {
        double dx = bx - ax;
        double dy = by - ay;
        double c = Hypot(dx, dy);
        if (c < 1e-9 || angleRadians <= 1e-12 || angleRadians >= Math.PI - 1e-12)
            throw new InvalidOperationException("Nieprawidłowy odcinek lub kąt dla okręgu Cassiniego.");

        double r = c / (2.0 * Math.Sin(angleRadians));
        double mx = 0.5 * (ax + bx);
        double my = 0.5 * (ay + by);
        double ux = dx / c;
        double uy = dy / c;
        double nx = -uy;
        double ny = ux;
        double h = r * Math.Cos(angleRadians);

        return
        [
            (new Point2(mx + h * nx, my + h * ny), r),
            (new Point2(mx - h * nx, my - h * ny), r)
        ];
    }

    public static Point2[] IntersectCircles(
        double c1x, double c1y, double r1,
        double c2x, double c2y, double r2)
    {
        double dx = c2x - c1x;
        double dy = c2y - c1y;
        double d = Hypot(dx, dy);
        if (d < 1e-12)
            return [];
        if (d > r1 + r2 + 1e-8 || d < Math.Abs(r1 - r2) - 1e-8)
            return [];

        double a = (r1 * r1 - r2 * r2 + d * d) / (2.0 * d);
        double h2 = r1 * r1 - a * a;
        if (h2 < -1e-8) return [];
        double h = Math.Sqrt(Math.Max(0, h2));
        double mx = c1x + a * dx / d;
        double my = c1y + a * dy / d;
        double nx = -dy / d;
        double ny = dx / d;
        if (h < 1e-12)
            return [new Point2(mx, my)];
        return
        [
            new Point2(mx + h * nx, my + h * ny),
            new Point2(mx - h * nx, my - h * ny)
        ];
    }

    private static double AngleAt(double vx, double vy, double aX, double aY, double bX, double bY)
    {
        double ax = aX - vx;
        double ay = aY - vy;
        double bx = bX - vx;
        double by = bY - vy;
        double dot = ax * bx + ay * by;
        double cross = ax * by - ay * bx;
        return Math.Atan2(Math.Abs(cross), dot);
    }

    private static void EnsureDistinct(
        double ax, double ay, double bx, double by, string aName, string bName)
    {
        if (Hypot(bx - ax, by - ay) < 1e-9)
            throw new InvalidOperationException($"Punkty {aName} i {bName} pokrywają się.");
    }

    private static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);
    private static double Sq(double v) => v * v;
}
