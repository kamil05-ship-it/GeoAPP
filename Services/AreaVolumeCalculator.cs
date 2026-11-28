using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Services;

/// <summary>Powierzchnie (shoelace) i objętości z punktów (pryzma / średnia wysokość).</summary>
public static class AreaVolumeCalculator
{
    public readonly record struct Point2(double X, double Y);
    public readonly record struct Point3(double X, double Y, double H);

    public readonly record struct AreaResult(
        double AreaSquareMeters,
        double PerimeterMeters,
        int VertexCount,
        string Summary);

    public readonly record struct VolumeResult(
        double AreaSquareMeters,
        double MeanHeightMeters,
        double VolumeCubicMeters,
        string Summary);

    /// <summary>Pole wielokąta zamkniętego (kolejność wierzchołków; ostatni≠pierwszy — domykamy).</summary>
    public static AreaResult PolygonArea(IReadOnlyList<Point2> vertices)
    {
        if (vertices.Count < 3)
            throw new ArgumentException("Wielokąt wymaga co najmniej 3 wierzchołków.");

        double area2 = 0;
        double perimeter = 0;
        for (int i = 0; i < vertices.Count; i++)
        {
            Point2 a = vertices[i];
            Point2 b = vertices[(i + 1) % vertices.Count];
            area2 += a.X * b.Y - b.X * a.Y;
            perimeter += Hypot(b.X - a.X, b.Y - a.Y);
        }

        double area = Math.Abs(area2) * 0.5;
        return new AreaResult(
            area, perimeter, vertices.Count,
            $"Powierzchnia = {area:F3} m², obwód = {perimeter:F3} m, n={vertices.Count}");
    }

    /// <summary>
    /// Objętość pryzmy: pole rzutu XY × średnia (H − H₀).
    /// Przy H₀ = null używane jest minimum H (objętość nad najniższym punktem).
    /// </summary>
    public static VolumeResult PrismVolume(IReadOnlyList<Point3> points, double? referenceHeight = null)
    {
        if (points.Count < 3)
            throw new ArgumentException("Objętość wymaga co najmniej 3 punktów z wysokościami.");

        var xy = points.Select(p => new Point2(p.X, p.Y)).ToList();
        AreaResult area = PolygonArea(xy);

        double h0 = referenceHeight ?? points.Min(p => p.H);
        double meanH = points.Average(p => p.H);
        double meanDelta = meanH - h0;
        double volume = area.AreaSquareMeters * meanDelta;

        return new VolumeResult(
            area.AreaSquareMeters,
            meanH,
            volume,
            $"Objętość ≈ {volume:F2} m³ (P={area.AreaSquareMeters:F2} m² × ΔH̄={meanDelta:F3} m, H₀={h0:F3})");
    }

    /// <summary>Objętość między dwiema powierzchniami o tej samej liczbie/kolejności wierzchołków (średnia ΔH × pole).</summary>
    public static VolumeResult VolumeBetweenSurfaces(
        IReadOnlyList<Point3> upper,
        IReadOnlyList<Point3> lower)
    {
        if (upper.Count != lower.Count || upper.Count < 3)
            throw new ArgumentException("Obie powierzchnie muszą mieć tę samą liczbę (≥3) wierzchołków w tej samej kolejności.");

        var mid = new List<Point2>(upper.Count);
        double sumDh = 0;
        for (int i = 0; i < upper.Count; i++)
        {
            mid.Add(new Point2(
                0.5 * (upper[i].X + lower[i].X),
                0.5 * (upper[i].Y + lower[i].Y)));
            sumDh += upper[i].H - lower[i].H;
        }

        AreaResult area = PolygonArea(mid);
        double meanDh = sumDh / upper.Count;
        double volume = area.AreaSquareMeters * meanDh;
        return new VolumeResult(
            area.AreaSquareMeters,
            meanDh,
            volume,
            $"Objętość między powierzchniami ≈ {volume:F2} m³ (P={area.AreaSquareMeters:F2} m² × ΔH̄={meanDh:F3} m)");
    }

    private static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);
}
