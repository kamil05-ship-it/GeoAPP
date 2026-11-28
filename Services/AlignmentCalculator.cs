using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Trasowanie: miary bieżące (pikietaż), przecięcia osi, parametry łuku, profil podłużny.
/// </summary>
public static class AlignmentCalculator
{
    public readonly record struct Point2(double X, double Y);
    public readonly record struct Point3(double X, double Y, double H);

    public readonly record struct StationOnAxis(
        string Name,
        double StationMeters,
        double X,
        double Y,
        double SegmentIndex,
        double OffsetMeters);

    public readonly record struct ChainageResult(
        IReadOnlyList<StationOnAxis> Stations,
        double TotalLength,
        string Protocol,
        string Summary);

    public readonly record struct AxisIntersection(
        double X,
        double Y,
        double StationA,
        double StationB,
        string Kind);

    public readonly record struct ArcParams(
        double Radius,
        double CentralAngleRadians,
        double TangentLength,
        double ArcLength,
        double ChordLength,
        double MidOrdinate,
        double ExternalDistance,
        Point2? Pc,
        Point2? Pt,
        Point2? Pi,
        string Protocol,
        string Summary);

    public readonly record struct ProfilePoint(double StationMeters, double Height, string Label);

    public readonly record struct ProfileResult(
        IReadOnlyList<ProfilePoint> Points,
        double MinH,
        double MaxH,
        string Protocol,
        string Summary);

    /// <summary>Pikietaż wzdłuż polilinii osi; opcjonalnie rzut punktów bocznych (odległość poprzeczna).</summary>
    public static ChainageResult ComputeChainage(
        IReadOnlyList<Point2> axis,
        double startKm,
        IReadOnlyList<(string Name, double X, double Y)>? points = null)
    {
        if (axis.Count < 2)
            throw new ArgumentException("Oś wymaga co najmniej 2 punktów.");

        var segLens = new List<double>();
        double total = 0;
        for (int i = 0; i < axis.Count - 1; i++)
        {
            double len = Hypot(axis[i + 1].X - axis[i].X, axis[i + 1].Y - axis[i].Y);
            if (len < 1e-9)
                throw new ArgumentException($"Segment osi {i} ma zerową długość.");
            segLens.Add(len);
            total += len;
        }

        var stations = new List<StationOnAxis>();
        double cum = 0;
        for (int i = 0; i < axis.Count; i++)
        {
            stations.Add(new StationOnAxis($"A{i + 1}", startKm + cum, axis[i].X, axis[i].Y, Math.Max(0, i - 1), 0));
            if (i < segLens.Count) cum += segLens[i];
        }

        if (points is not null)
        {
            foreach (var (name, x, y) in points)
            {
                var (st, ox, oy, off, seg) = ProjectOntoPolyline(axis, segLens, x, y);
                stations.Add(new StationOnAxis(name, startKm + st, ox, oy, seg, off));
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  MIARY BIEŻĄCE / PIKIETAŻ WZDŁUŻ OSI");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"Start km = {startKm.ToString("F3", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"Długość osi = {total.ToString("F3", CultureInfo.InvariantCulture)} m");
        sb.AppendLine();
        sb.AppendLine("Nazwa     Km [m]       X            Y            Offset");
        foreach (var s in stations)
        {
            sb.AppendLine(
                $"{s.Name,-8} {s.StationMeters,10:F3}  {s.X,12:F3}  {s.Y,12:F3}  {s.OffsetMeters,8:F3}");
        }

        return new ChainageResult(
            stations, total, sb.ToString(),
            $"Pikietaż: L={total:F3} m, punktów={stations.Count}");
    }

    /// <summary>Przecięcie dwóch osi (polilinii) — wszystkie przecięcia segmentów.</summary>
    public static IReadOnlyList<AxisIntersection> IntersectAxes(
        IReadOnlyList<Point2> axisA,
        IReadOnlyList<Point2> axisB,
        double startKmA = 0,
        double startKmB = 0)
    {
        if (axisA.Count < 2 || axisB.Count < 2)
            throw new ArgumentException("Każda oś wymaga ≥2 punktów.");

        var hits = new List<AxisIntersection>();
        double cumA = 0;
        for (int i = 0; i < axisA.Count - 1; i++)
        {
            double lenA = Hypot(axisA[i + 1].X - axisA[i].X, axisA[i + 1].Y - axisA[i].Y);
            double cumB = 0;
            for (int j = 0; j < axisB.Count - 1; j++)
            {
                double lenB = Hypot(axisB[j + 1].X - axisB[j].X, axisB[j + 1].Y - axisB[j].Y);
                if (TrySegmentIntersection(
                        axisA[i], axisA[i + 1], axisB[j], axisB[j + 1],
                        out double x, out double y, out double t, out double u))
                {
                    hits.Add(new AxisIntersection(
                        x, y,
                        startKmA + cumA + t * lenA,
                        startKmB + cumB + u * lenB,
                        "prosta–prosta"));
                }
                cumB += lenB;
            }
            cumA += lenA;
        }

        return hits;
    }

    /// <summary>Przecięcie osi (polilinii) z łukiem o środku C i promieniu R.</summary>
    public static IReadOnlyList<AxisIntersection> IntersectAxisWithArc(
        IReadOnlyList<Point2> axis,
        double cx, double cy, double radius,
        double startKm = 0)
    {
        if (axis.Count < 2)
            throw new ArgumentException("Oś wymaga ≥2 punktów.");
        if (!(radius > 0))
            throw new ArgumentException("Promień musi być dodatni.");

        var hits = new List<AxisIntersection>();
        double cum = 0;
        for (int i = 0; i < axis.Count - 1; i++)
        {
            double len = Hypot(axis[i + 1].X - axis[i].X, axis[i + 1].Y - axis[i].Y);
            var result = LineArcIntersectionCalculator.LineCircle(
                axis[i].X, axis[i].Y, axis[i + 1].X, axis[i + 1].Y, cx, cy, radius);
            foreach (var p in result.Points)
            {
                double t = ProjectParamOnSegment(axis[i], axis[i + 1], p.X, p.Y);
                if (t < -1e-6 || t > 1 + 1e-6) continue;
                hits.Add(new AxisIntersection(
                    p.X, p.Y, startKm + cum + t * len, double.NaN, "prosta–łuk"));
            }
            cum += len;
        }
        return hits;
    }

    /// <summary>
    /// Parametry łuku trasowania. Podaj R oraz kąt środkowy, albo trzy punkty PC–PI–PT
    /// (początek łuku / wierzchołek / koniec).
    /// </summary>
    public static ArcParams ComputeArc(
        double? radius,
        double? centralAngleRadians,
        Point2? pc = null,
        Point2? pi = null,
        Point2? pt = null)
    {
        double r;
        double alpha;
        Point2? pcOut = pc, ptOut = pt, piOut = pi;

        if (pc is Point2 pcP && pi is Point2 piP && pt is Point2 ptP)
        {
            double t1x = pcP.X - piP.X, t1y = pcP.Y - piP.Y;
            double t2x = ptP.X - piP.X, t2y = ptP.Y - piP.Y;
            double len1 = Hypot(t1x, t1y);
            double len2 = Hypot(t2x, t2y);
            if (len1 < 1e-9 || len2 < 1e-9)
                throw new InvalidOperationException("Punkty PC/PI/PT są zdegenerowane.");
            double cosA = (t1x * t2x + t1y * t2y) / (len1 * len2);
            cosA = Math.Clamp(cosA, -1, 1);
            double deflection = Math.Acos(cosA); // kąt przy PI
            alpha = Math.PI - deflection; // kąt środkowy
            if (alpha < 1e-9 || alpha > Math.PI + 1e-6)
                throw new InvalidOperationException("Kąt środkowy łuku jest nieprawidłowy.");
            double tAvg = (len1 + len2) * 0.5;
            r = tAvg / Math.Tan(alpha * 0.5);
            pcOut = pcP; ptOut = ptP; piOut = piP;
        }
        else
        {
            if (radius is null || !(radius > 0))
                throw new ArgumentException("Podaj dodatni promień R.");
            if (centralAngleRadians is null || !(centralAngleRadians > 0) || centralAngleRadians >= 2 * Math.PI)
                throw new ArgumentException("Podaj kąt środkowy (0; 2π).");
            r = radius.Value;
            alpha = centralAngleRadians.Value;
        }

        double t = r * Math.Tan(alpha * 0.5);
        double l = r * alpha;
        double chord = 2.0 * r * Math.Sin(alpha * 0.5);
        double m = r * (1.0 - Math.Cos(alpha * 0.5));
        double e = r * (1.0 / Math.Cos(alpha * 0.5) - 1.0);

        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  ŁUK TRASOWANIA — PARAMETRY");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"R  = {r:F4} m");
        sb.AppendLine($"α  = {alpha * 200.0 / Math.PI:F4}ᵍ  ({alpha * 180.0 / Math.PI:F4}°)");
        sb.AppendLine($"T  = {t:F4} m");
        sb.AppendLine($"L  = {l:F4} m");
        sb.AppendLine($"C  = {chord:F4} m (cięciwa)");
        sb.AppendLine($"M  = {m:F4} m (strzałka)");
        sb.AppendLine($"E  = {e:F4} m (zewnętrzna)");
        if (pcOut is Point2 pco)
            sb.AppendLine($"PC = ({pco.X:F3}; {pco.Y:F3})");
        if (piOut is Point2 pio)
            sb.AppendLine($"PI = ({pio.X:F3}; {pio.Y:F3})");
        if (ptOut is Point2 pto)
            sb.AppendLine($"PT = ({pto.X:F3}; {pto.Y:F3})");

        return new ArcParams(
            r, alpha, t, l, chord, m, e, pcOut, ptOut, piOut,
            sb.ToString(),
            $"Łuk: R={r:F3} T={t:F3} L={l:F3} α={alpha * 200.0 / Math.PI:F2}ᵍ");
    }

    /// <summary>Profil podłużny: wysokości vs miara bieżąca (km).</summary>
    public static ProfileResult BuildProfile(IReadOnlyList<(string Label, double Station, double H)> samples)
    {
        if (samples.Count == 0)
            throw new ArgumentException("Brak punktów profilu.");

        var ordered = samples.OrderBy(s => s.Station).ToList();
        var pts = ordered.Select(s => new ProfilePoint(s.Station, s.H, s.Label)).ToList();
        double minH = pts.Min(p => p.Height);
        double maxH = pts.Max(p => p.Height);

        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  PROFIL PODŁUŻNY");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("Km [m]      H [m]       Etykieta");
        foreach (var p in pts)
            sb.AppendLine($"{p.StationMeters,10:F3}  {p.Height,10:F3}  {p.Label}");
        sb.AppendLine($"H min={minH:F3}  H max={maxH:F3}  ΔH={maxH - minH:F3}");

        return new ProfileResult(pts, minH, maxH, sb.ToString(),
            $"Profil: n={pts.Count}, H∈[{minH:F3}; {maxH:F3}]");
    }

    private static (double Station, double Ox, double Oy, double Offset, int Seg) ProjectOntoPolyline(
        IReadOnlyList<Point2> axis, IReadOnlyList<double> segLens, double x, double y)
    {
        double bestDist2 = double.PositiveInfinity;
        double bestSt = 0, bestOx = x, bestOy = y, bestOff = 0;
        int bestSeg = 0;
        double cum = 0;
        for (int i = 0; i < axis.Count - 1; i++)
        {
            double t = ProjectParamOnSegment(axis[i], axis[i + 1], x, y);
            t = Math.Clamp(t, 0, 1);
            double ox = axis[i].X + t * (axis[i + 1].X - axis[i].X);
            double oy = axis[i].Y + t * (axis[i + 1].Y - axis[i].Y);
            double dx = x - ox, dy = y - oy;
            double d2 = dx * dx + dy * dy;
            if (d2 < bestDist2)
            {
                bestDist2 = d2;
                bestSt = cum + t * segLens[i];
                bestOx = ox; bestOy = oy;
                // znak offsetu: lewo dodatni (układ X-północ)
                double sx = axis[i + 1].X - axis[i].X;
                double sy = axis[i + 1].Y - axis[i].Y;
                bestOff = Math.Sign(sx * dy - sy * dx) * Math.Sqrt(d2);
                bestSeg = i;
            }
            cum += segLens[i];
        }
        return (bestSt, bestOx, bestOy, bestOff, bestSeg);
    }

    private static double ProjectParamOnSegment(Point2 a, Point2 b, double x, double y)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        if (len2 < 1e-18) return 0;
        return ((x - a.X) * dx + (y - a.Y) * dy) / len2;
    }

    private static bool TrySegmentIntersection(
        Point2 a1, Point2 a2, Point2 b1, Point2 b2,
        out double x, out double y, out double t, out double u)
    {
        x = y = t = u = 0;
        double dax = a2.X - a1.X, day = a2.Y - a1.Y;
        double dbx = b2.X - b1.X, dby = b2.Y - b1.Y;
        double den = dax * dby - day * dbx;
        if (Math.Abs(den) < 1e-12) return false;
        t = ((b1.X - a1.X) * dby - (b1.Y - a1.Y) * dbx) / den;
        u = ((b1.X - a1.X) * day - (b1.Y - a1.Y) * dax) / den;
        if (t < -1e-9 || t > 1 + 1e-9 || u < -1e-9 || u > 1 + 1e-9) return false;
        x = a1.X + t * dax;
        y = a1.Y + t * day;
        return true;
    }

    private static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);
}
