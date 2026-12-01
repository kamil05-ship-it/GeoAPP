using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

public static class DrawingGeometry
{
    public static double Distance(MapVertex a, MapVertex b)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static MapVertex Midpoint(MapVertex a, MapVertex b) =>
        new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);

    public static MapVertex Lerp(MapVertex a, MapVertex b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    public static bool TrySegmentIntersection(
        MapVertex a1, MapVertex a2, MapVertex b1, MapVertex b2, out MapVertex intersection)
    {
        intersection = new MapVertex();
        double dax = a2.X - a1.X, day = a2.Y - a1.Y;
        double dbx = b2.X - b1.X, dby = b2.Y - b1.Y;
        double den = dax * dby - day * dbx;
        if (Math.Abs(den) < 1e-12) return false;

        double t = ((b1.X - a1.X) * dby - (b1.Y - a1.Y) * dbx) / den;
        double u = ((b1.X - a1.X) * day - (b1.Y - a1.Y) * dax) / den;
        if (t < -1e-9 || t > 1 + 1e-9 || u < -1e-9 || u > 1 + 1e-9) return false;

        intersection = new MapVertex(a1.X + t * dax, a1.Y + t * day);
        return true;
    }

    public static MapVertex ProjectPointOntoSegment(MapVertex p, MapVertex a, MapVertex b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        if (len2 < 1e-18) return a.Clone();
        double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
        t = Math.Clamp(t, 0, 1);
        return new MapVertex(a.X + t * dx, a.Y + t * dy);
    }

    public static MapVertex OffsetPoint(MapVertex origin, MapVertex directionEnd, double distance)
    {
        double dx = directionEnd.X - origin.X;
        double dy = directionEnd.Y - origin.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-12) return origin.Clone();
        return new MapVertex(origin.X + dx / len * distance, origin.Y + dy / len * distance);
    }

    public static List<MapVertex> OffsetPolyline(IReadOnlyList<MapVertex> poly, double distance)
    {
        if (poly.Count < 2) return poly.Select(v => v.Clone()).ToList();
        var result = new List<MapVertex>(poly.Count);
        for (int i = 0; i < poly.Count; i++)
        {
            MapVertex prev = poly[Math.Max(0, i - 1)];
            MapVertex curr = poly[i];
            MapVertex next = poly[Math.Min(poly.Count - 1, i + 1)];
            double dx = next.X - prev.X;
            double dy = next.Y - prev.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-12)
            {
                result.Add(curr.Clone());
                continue;
            }

            // Lewa normalna względem kierunku polilinii
            double nx = -dy / len;
            double ny = dx / len;
            result.Add(new MapVertex(curr.X + nx * distance, curr.Y + ny * distance));
        }

        return result;
    }

    public static double PolygonArea(IReadOnlyList<MapVertex> vertices)
    {
        if (vertices.Count < 3) return 0;
        double sum = 0;
        for (int i = 0; i < vertices.Count; i++)
        {
            MapVertex a = vertices[i];
            MapVertex b = vertices[(i + 1) % vertices.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }

        return Math.Abs(sum) * 0.5;
    }

    public static double PolylineLength(IReadOnlyList<MapVertex> vertices)
    {
        double len = 0;
        for (int i = 1; i < vertices.Count; i++)
            len += Distance(vertices[i - 1], vertices[i]);
        return len;
    }

    public static double PolygonPerimeter(IReadOnlyList<MapVertex> vertices)
    {
        if (vertices.Count < 2) return 0;
        double len = PolylineLength(vertices);
        if (vertices.Count >= 3)
            len += Distance(vertices[^1], vertices[0]);
        return len;
    }

    public static bool HasSelfIntersection(IReadOnlyList<MapVertex> polygon)
    {
        int n = polygon.Count;
        if (n < 4) return false;
        for (int i = 0; i < n; i++)
        {
            MapVertex a1 = polygon[i];
            MapVertex a2 = polygon[(i + 1) % n];
            for (int j = i + 1; j < n; j++)
            {
                if (Math.Abs(i - j) <= 1 || (i == 0 && j == n - 1) || (j == 0 && i == n - 1))
                    continue;
                MapVertex b1 = polygon[j];
                MapVertex b2 = polygon[(j + 1) % n];
                if (TrySegmentIntersection(a1, a2, b1, b2, out _))
                    return true;
            }
        }

        return false;
    }

    public static bool TryCircleFrom3Points(MapVertex a, MapVertex b, MapVertex c, out MapVertex center, out double radius)
    {
        center = new MapVertex();
        radius = 0;
        double d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        if (Math.Abs(d) < 1e-12) return false;
        double a2 = a.X * a.X + a.Y * a.Y;
        double b2 = b.X * b.X + b.Y * b.Y;
        double c2 = c.X * c.X + c.Y * c.Y;
        center = new MapVertex(
            (a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d,
            (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d);
        radius = Distance(center, a);
        return radius > 1e-9;
    }

    public static double AngleDeg(MapVertex center, MapVertex point)
    {
        double ang = Math.Atan2(point.Y - center.Y, point.X - center.X) * 180.0 / Math.PI;
        if (ang < 0) ang += 360;
        return ang;
    }

    /// <summary>
    /// Kąt wewnętrzny ∠APB w radianach (0…π) — wierzchołek w P, ramiona do A i B.
    /// </summary>
    public static double IncludedAngleRadians(MapVertex a, MapVertex vertex, MapVertex b)
    {
        double ax = a.X - vertex.X, ay = a.Y - vertex.Y;
        double bx = b.X - vertex.X, by = b.Y - vertex.Y;
        double la = Math.Sqrt(ax * ax + ay * ay);
        double lb = Math.Sqrt(bx * bx + by * by);
        if (la < 1e-12 || lb < 1e-12) return 0;
        double cos = (ax * bx + ay * by) / (la * lb);
        cos = Math.Clamp(cos, -1.0, 1.0);
        return Math.Acos(cos);
    }

    /// <summary>Kąt ∠APB w gonach (0…200ᵍ dla kąta ≤π).</summary>
    public static double IncludedAngleGon(MapVertex a, MapVertex vertex, MapVertex b) =>
        IncludedAngleRadians(a, vertex, b) * 200.0 / Math.PI;

    public static IEnumerable<(MapVertex A, MapVertex B)> EnumerateSegments(DrawingEntity entity)
    {
        switch (entity.Kind)
        {
            case DrawingEntityKind.Line when entity.Vertices.Count >= 2:
                yield return (entity.Vertices[0], entity.Vertices[1]);
                break;
            case DrawingEntityKind.Polyline:
            case DrawingEntityKind.Polygon:
            case DrawingEntityKind.Rectangle:
                for (int i = 1; i < entity.Vertices.Count; i++)
                    yield return (entity.Vertices[i - 1], entity.Vertices[i]);
                if (entity.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle &&
                    entity.Vertices.Count >= 3)
                    yield return (entity.Vertices[^1], entity.Vertices[0]);
                break;
        }
    }

    public static bool TryGetExtent(
        IEnumerable<MapVertex> vertices,
        out double minX, out double minY, out double maxX, out double maxY)
    {
        minX = minY = double.PositiveInfinity;
        maxX = maxY = double.NegativeInfinity;
        bool any = false;
        foreach (MapVertex v in vertices)
        {
            if (!double.IsFinite(v.X) || !double.IsFinite(v.Y)) continue;
            any = true;
            minX = Math.Min(minX, v.X);
            minY = Math.Min(minY, v.Y);
            maxX = Math.Max(maxX, v.X);
            maxY = Math.Max(maxY, v.Y);
        }

        return any;
    }

    /// <summary>Ray casting — punkt wewnątrz poligonu (z uwzględnieniem krawędzi w tolerancji).</summary>
    public static bool PointInPolygon(MapVertex point, IReadOnlyList<MapVertex> polygon, double edgeTolerance = 1e-9)
    {
        if (polygon.Count < 3) return false;
        if (DistanceToPolyline(point, polygon, closed: true) <= edgeTolerance)
            return true;

        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            MapVertex a = polygon[i];
            MapVertex b = polygon[j];
            bool intersect = ((a.Y > point.Y) != (b.Y > point.Y)) &&
                             (point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y + 1e-30) + a.X);
            if (intersect) inside = !inside;
        }

        return inside;
    }

    public static double DistanceToPolyline(MapVertex point, IReadOnlyList<MapVertex> vertices, bool closed)
    {
        if (vertices.Count == 0) return double.PositiveInfinity;
        if (vertices.Count == 1) return Distance(point, vertices[0]);

        double best = double.PositiveInfinity;
        for (int i = 1; i < vertices.Count; i++)
        {
            MapVertex proj = ProjectPointOntoSegment(point, vertices[i - 1], vertices[i]);
            best = Math.Min(best, Distance(point, proj));
        }

        if (closed && vertices.Count >= 3)
        {
            MapVertex proj = ProjectPointOntoSegment(point, vertices[^1], vertices[0]);
            best = Math.Min(best, Distance(point, proj));
        }

        return best;
    }

    public static double DistancePointToEntity(MapVertex point, DrawingEntity entity)
    {
        switch (entity.Kind)
        {
            case DrawingEntityKind.Point when entity.Vertices.Count >= 1:
            case DrawingEntityKind.Symbol when entity.Vertices.Count >= 1:
            case DrawingEntityKind.Text when entity.Vertices.Count >= 1:
                return Distance(point, entity.Vertices[0]);
            case DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double r:
                return Math.Abs(Distance(point, entity.Vertices[0]) - r);
            case DrawingEntityKind.Line:
            case DrawingEntityKind.Polyline:
            case DrawingEntityKind.Dimension:
                return DistanceToPolyline(point, entity.Vertices, closed: false);
            case DrawingEntityKind.Polygon:
            case DrawingEntityKind.Rectangle:
                return DistanceToPolyline(point, entity.Vertices, closed: true);
            case DrawingEntityKind.Arc when entity.Vertices.Count >= 1 && entity.Radius is double ar:
                // Przybliżenie: odległość do środka ± promień (bez pełnej geometrii łuku).
                return Math.Abs(Distance(point, entity.Vertices[0]) - ar);
            default:
                return entity.Vertices.Count == 0
                    ? double.PositiveInfinity
                    : entity.Vertices.Min(v => Distance(point, v));
        }
    }
}
