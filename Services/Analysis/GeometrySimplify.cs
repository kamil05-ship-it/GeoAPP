using System;
using System.Collections.Generic;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>Douglas–Peucker simplify + densify geometrii (QGIS Simplify / Densify MVP).</summary>
public static class GeometrySimplify
{
    public static List<MapVertex> Simplify(IReadOnlyList<MapVertex> vertices, double toleranceMeters)
    {
        if (vertices.Count <= 2 || toleranceMeters <= 0)
            return Copy(vertices);

        var keep = new bool[vertices.Count];
        keep[0] = true;
        keep[^1] = true;
        DouglasPeucker(vertices, 0, vertices.Count - 1, toleranceMeters, keep);

        var result = new List<MapVertex>();
        for (int i = 0; i < vertices.Count; i++)
            if (keep[i]) result.Add(vertices[i]);
        return result.Count >= 2 ? result : Copy(vertices);
    }

    public static List<MapVertex> Densify(IReadOnlyList<MapVertex> vertices, double maxSegmentMeters)
    {
        if (vertices.Count < 2 || maxSegmentMeters <= 0)
            return Copy(vertices);

        var result = new List<MapVertex> { vertices[0] };
        for (int i = 0; i < vertices.Count - 1; i++)
        {
            MapVertex a = vertices[i];
            MapVertex b = vertices[i + 1];
            double len = Hypot(b.X - a.X, b.Y - a.Y);
            int parts = Math.Max(1, (int)Math.Ceiling(len / maxSegmentMeters));
            for (int p = 1; p <= parts; p++)
            {
                double t = (double)p / parts;
                result.Add(new MapVertex(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
            }
        }

        return result;
    }

    public static DrawingEntity SimplifyEntity(DrawingEntity entity, double toleranceMeters)
    {
        DrawingEntity clone = entity.Clone();
        clone.Id = Guid.NewGuid().ToString("N");
        if (clone.Vertices.Count >= 2)
            clone.Vertices = Simplify(clone.Vertices, toleranceMeters);
        return clone;
    }

    private static void DouglasPeucker(
        IReadOnlyList<MapVertex> pts, int first, int last, double tol, bool[] keep)
    {
        if (last <= first + 1) return;
        double maxDist = 0;
        int index = first;
        MapVertex a = pts[first], b = pts[last];
        for (int i = first + 1; i < last; i++)
        {
            double d = PerpDist(pts[i], a, b);
            if (d > maxDist)
            {
                maxDist = d;
                index = i;
            }
        }

        if (maxDist > tol)
        {
            keep[index] = true;
            DouglasPeucker(pts, first, index, tol, keep);
            DouglasPeucker(pts, index, last, tol, keep);
        }
    }

    private static double PerpDist(MapVertex p, MapVertex a, MapVertex b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        if (len2 < 1e-18) return Hypot(p.X - a.X, p.Y - a.Y);
        double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
        t = Math.Clamp(t, 0, 1);
        double projX = a.X + t * dx, projY = a.Y + t * dy;
        return Hypot(p.X - projX, p.Y - projY);
    }

    private static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);

    private static List<MapVertex> Copy(IReadOnlyList<MapVertex> vertices)
    {
        var list = new List<MapVertex>(vertices.Count);
        foreach (MapVertex v in vertices) list.Add(v);
        return list;
    }
}
