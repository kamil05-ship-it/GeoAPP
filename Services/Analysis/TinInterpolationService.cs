using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Interpolacja TIN (Delaunay + barycentric) oraz natural-neighbor lite (IDW ważeń lokalnych) —
/// jak Interpolation → TIN / Natural Neighbor w QGIS (MVP).
/// </summary>
public static class TinInterpolationService
{
    public enum Method
    {
        Tin = 0,
        NaturalNeighborLite = 1
    }

    public static HeightGrid BuildGrid(
        IReadOnlyList<SurveyPoint> points,
        Method method = Method.Tin,
        double? cellSizeMeters = null,
        int maxDim = 200)
    {
        var samples = DemHeightService.ParseHeights(points);
        if (samples.Count < 3)
            throw new InvalidOperationException("TIN wymaga ≥3 punktów z H.");

        double minX = samples.Min(s => s.X), maxX = samples.Max(s => s.X);
        double minY = samples.Min(s => s.Y), maxY = samples.Max(s => s.Y);
        double minH = samples.Min(s => s.H), maxH = samples.Max(s => s.H);
        double span = Math.Max(maxX - minX, maxY - minY);
        double cell = cellSizeMeters ?? Math.Max(span / 60.0, 0.5);
        if (span < 1e-6) cell = 1.0;

        minX -= cell; maxX += cell; minY -= cell; maxY += cell;
        int cols = Math.Clamp((int)Math.Ceiling((maxX - minX) / cell) + 1, 2, maxDim);
        int rows = Math.Clamp((int)Math.Ceiling((maxY - minY) / cell) + 1, 2, maxDim);

        var values = new double[rows, cols];
        var has = new bool[rows, cols];

        if (method == Method.NaturalNeighborLite)
        {
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                double x = minX + c * cell;
                double y = minY + r * cell;
                values[r, c] = NaturalNeighborLite(x, y, samples);
                has[r, c] = true;
            }

            return Grid(minX, minY, cell, cols, rows, values, has, minH, maxH,
                $"NaturalNeighborLite n={samples.Count}");
        }

        var tris = BuildDelaunay(samples);
        if (tris.Count == 0)
            throw new InvalidOperationException("Nie udało się zbudować TIN (Delaunay).");

        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            double x = minX + c * cell;
            double y = minY + r * cell;
            if (TryInterpolateTin(x, y, samples, tris, out double h))
            {
                values[r, c] = h;
                has[r, c] = true;
            }
            else
            {
                // poza hull — IDW fallback
                values[r, c] = DemHeightService.Idw(x, y, samples, 2, Math.Min(8, samples.Count));
                has[r, c] = true;
            }
        }

        return Grid(minX, minY, cell, cols, rows, values, has, minH, maxH,
            $"TIN triangles={tris.Count}, n={samples.Count}");
    }

    private static HeightGrid Grid(
        double ox, double oy, double cell, int cols, int rows,
        double[,] values, bool[,] has, double minH, double maxH, string source) =>
        new()
        {
            OriginX = ox, OriginY = oy, CellSize = cell,
            Columns = cols, Rows = rows, Values = values, HasValue = has,
            MinH = minH, MaxH = maxH, Source = source
        };

    /// <summary>Natural neighbor lite: wagi ∝ 1/d² dla sąsiadów w zasięgu lokalnym (MVP, nie pełny Sibson).</summary>
    private static double NaturalNeighborLite(
        double x, double y, List<(double X, double Y, double H)> samples)
    {
        double meanDist = 0;
        var dists = new List<(double H, double D)>(samples.Count);
        foreach (var s in samples)
        {
            double d = Math.Sqrt((s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y));
            if (d < 1e-12) return s.H;
            dists.Add((s.H, d));
            meanDist += d;
        }

        meanDist /= samples.Count;
        double radius = Math.Max(meanDist * 1.5, 1e-6);
        double num = 0, den = 0;
        int used = 0;
        foreach (var (h, d) in dists)
        {
            if (d > radius) continue;
            double w = 1.0 / (d * d);
            num += w * h;
            den += w;
            used++;
        }

        if (used == 0)
            return DemHeightService.Idw(x, y, samples, 2, Math.Min(6, samples.Count));
        return num / den;
    }

    private readonly record struct Tri(int A, int B, int C);

    private static List<Tri> BuildDelaunay(List<(double X, double Y, double H)> pts)
    {
        // Bowyer–Watson z super-trójkątem
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        double dx = maxX - minX, dy = maxY - minY;
        double dmax = Math.Max(dx, dy) * 10 + 10;
        double midx = (minX + maxX) * 0.5, midy = (minY + maxY) * 0.5;

        var work = pts.ToList();
        int i0 = work.Count;
        work.Add((midx - 2 * dmax, midy - dmax, 0));
        work.Add((midx, midy + 2 * dmax, 0));
        work.Add((midx + 2 * dmax, midy - dmax, 0));

        var tris = new List<Tri> { new(i0, i0 + 1, i0 + 2) };

        for (int pi = 0; pi < pts.Count; pi++)
        {
            var bad = new List<Tri>();
            foreach (Tri t in tris)
            {
                if (InCircumcircle(work[t.A], work[t.B], work[t.C], work[pi]))
                    bad.Add(t);
            }

            var polygon = new List<(int A, int B)>();
            foreach (Tri t in bad)
            {
                AddEdge(polygon, t.A, t.B);
                AddEdge(polygon, t.B, t.C);
                AddEdge(polygon, t.C, t.A);
            }

            tris.RemoveAll(t => bad.Contains(t));
            foreach (var (a, b) in polygon)
                tris.Add(new Tri(a, b, pi));
        }

        tris.RemoveAll(t => t.A >= i0 || t.B >= i0 || t.C >= i0);
        return tris;
    }

    private static void AddEdge(List<(int A, int B)> polygon, int a, int b)
    {
        for (int i = 0; i < polygon.Count; i++)
        {
            if ((polygon[i].A == b && polygon[i].B == a) || (polygon[i].A == a && polygon[i].B == b))
            {
                polygon.RemoveAt(i);
                return;
            }
        }

        polygon.Add((a, b));
    }

    private static bool InCircumcircle(
        (double X, double Y, double H) a,
        (double X, double Y, double H) b,
        (double X, double Y, double H) c,
        (double X, double Y, double H) p)
    {
        double ax = a.X - p.X, ay = a.Y - p.Y;
        double bx = b.X - p.X, by = b.Y - p.Y;
        double cx = c.X - p.X, cy = c.Y - p.Y;
        double det = (ax * ax + ay * ay) * (bx * cy - cx * by)
                     - (bx * bx + by * by) * (ax * cy - cx * ay)
                     + (cx * cx + cy * cy) * (ax * by - bx * ay);
        double orient = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        return orient > 0 ? det > 0 : det < 0;
    }

    private static bool TryInterpolateTin(
        double x, double y,
        List<(double X, double Y, double H)> pts,
        List<Tri> tris,
        out double h)
    {
        h = 0;
        foreach (Tri t in tris)
        {
            var a = pts[t.A];
            var b = pts[t.B];
            var c = pts[t.C];
            if (!Barycentric(x, y, a.X, a.Y, b.X, b.Y, c.X, c.Y, out double w0, out double w1, out double w2))
                continue;
            h = w0 * a.H + w1 * b.H + w2 * c.H;
            return true;
        }

        return false;
    }

    private static bool Barycentric(
        double x, double y,
        double x0, double y0, double x1, double y1, double x2, double y2,
        out double w0, out double w1, out double w2)
    {
        double denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
        if (Math.Abs(denom) < 1e-18)
        {
            w0 = w1 = w2 = 0;
            return false;
        }

        w0 = ((y1 - y2) * (x - x2) + (x2 - x1) * (y - y2)) / denom;
        w1 = ((y2 - y0) * (x - x2) + (x0 - x2) * (y - y2)) / denom;
        w2 = 1 - w0 - w1;
        const double eps = -1e-8;
        return w0 >= eps && w1 >= eps && w2 >= eps;
    }
}
