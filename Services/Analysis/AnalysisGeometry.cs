using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;
using MaxRev.Gdal.Core;
using OSGeo.OGR;

namespace GeoAPP.Services.Analysis;

/// <summary>Konwersje Drawing ↔ OGR Geometry oraz rozbijanie wyników Multi* na poligony.</summary>
public static class AnalysisGeometry
{
    private static bool _configured;

    public static void EnsureGdal()
    {
        if (_configured) return;
        GdalBase.ConfigureAll();
        _configured = true;
    }

    public static Geometry? EntityToOgr(DrawingEntity entity)
    {
        EnsureGdal();
        switch (entity.Kind)
        {
            case DrawingEntityKind.Point when entity.Vertices.Count >= 1:
            {
                var g = new Geometry(wkbGeometryType.wkbPoint);
                g.AddPoint_2D(entity.Vertices[0].X, entity.Vertices[0].Y);
                return g;
            }
            case DrawingEntityKind.Line:
            case DrawingEntityKind.Polyline:
            case DrawingEntityKind.Dimension when entity.Vertices.Count >= 2:
            {
                var g = new Geometry(wkbGeometryType.wkbLineString);
                foreach (MapVertex v in entity.Vertices)
                    g.AddPoint_2D(v.X, v.Y);
                return g;
            }
            case DrawingEntityKind.Polygon:
            case DrawingEntityKind.Rectangle when entity.Vertices.Count >= 3:
                return PolygonFromRing(entity.Vertices);
            case DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double radius:
            {
                var ring = new Geometry(wkbGeometryType.wkbLinearRing);
                MapVertex c = entity.Vertices[0];
                const int segments = 48;
                for (int i = 0; i <= segments; i++)
                {
                    double a = 2 * Math.PI * i / segments;
                    ring.AddPoint_2D(c.X + radius * Math.Cos(a), c.Y + radius * Math.Sin(a));
                }

                var g = new Geometry(wkbGeometryType.wkbPolygon);
                g.AddGeometry(ring);
                return g;
            }
            case DrawingEntityKind.Arc when entity.Vertices.Count >= 1 && entity.Radius is double arcR:
            {
                var g = new Geometry(wkbGeometryType.wkbLineString);
                MapVertex c = entity.Vertices[0];
                double start = (entity.StartAngleDeg ?? 0) * Math.PI / 180.0;
                double end = (entity.EndAngleDeg ?? 90) * Math.PI / 180.0;
                if (end < start) end += 2 * Math.PI;
                const int segments = 32;
                for (int i = 0; i <= segments; i++)
                {
                    double a = start + (end - start) * i / segments;
                    g.AddPoint_2D(c.X + arcR * Math.Cos(a), c.Y + arcR * Math.Sin(a));
                }

                return g;
            }
            default:
                return null;
        }
    }

    public static Geometry? ParcelToOgr(DrawingParcel parcel)
    {
        if (parcel.Vertices.Count < 3) return null;
        return PolygonFromRing(parcel.Vertices);
    }

    public static Geometry? PointToOgr(SurveyPoint point)
    {
        if (!SpatialAnalysisEngine.TryParsePoint(point, out MapVertex v)) return null;
        EnsureGdal();
        var g = new Geometry(wkbGeometryType.wkbPoint);
        g.AddPoint_2D(v.X, v.Y);
        return g;
    }

    public static Geometry PolygonFromRing(IReadOnlyList<MapVertex> vertices)
    {
        EnsureGdal();
        var ring = new Geometry(wkbGeometryType.wkbLinearRing);
        foreach (MapVertex v in vertices)
            ring.AddPoint_2D(v.X, v.Y);
        if (vertices.Count > 0)
            ring.AddPoint_2D(vertices[0].X, vertices[0].Y);
        var g = new Geometry(wkbGeometryType.wkbPolygon);
        g.AddGeometry(ring);
        return g;
    }

    public static List<List<MapVertex>> ExtractPolygonRings(Geometry? geometry)
    {
        var rings = new List<List<MapVertex>>();
        if (geometry is null || geometry.IsEmpty()) return rings;
        EnsureGdal();

        wkbGeometryType type = Flatten(geometry.GetGeometryType());
        if (type == wkbGeometryType.wkbPolygon)
        {
            List<MapVertex>? ring = ReadOuterRing(geometry);
            if (ring is { Count: >= 3 })
                rings.Add(ring);
        }
        else if (type is wkbGeometryType.wkbMultiPolygon or wkbGeometryType.wkbGeometryCollection)
        {
            for (int i = 0; i < geometry.GetGeometryCount(); i++)
                rings.AddRange(ExtractPolygonRings(geometry.GetGeometryRef(i)));
        }

        return rings;
    }

    public static List<DrawingEntity> ToPolygonEntities(
        Geometry? geometry,
        string layerId,
        string operation,
        string? sourceLabel = null)
    {
        var entities = new List<DrawingEntity>();
        int idx = 0;
        foreach (List<MapVertex> ring in ExtractPolygonRings(geometry))
        {
            idx++;
            double area = DrawingGeometry.PolygonArea(ring);
            double peri = DrawingGeometry.PolygonPerimeter(ring);
            entities.Add(new DrawingEntity
            {
                LayerId = layerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = ring.Select(v => v.Clone()).ToList(),
                ObjectCode = "ANALIZA_" + operation.ToUpperInvariant(),
                Attributes =
                {
                    ["analysis"] = operation,
                    ["source"] = sourceLabel ?? "",
                    ["area_m2"] = area.ToString("F3", CultureInfo.InvariantCulture),
                    ["perimeter_m"] = peri.ToString("F3", CultureInfo.InvariantCulture),
                    ["part"] = idx.ToString(CultureInfo.InvariantCulture)
                }
            });
        }

        return entities;
    }

    public static Geometry? CollectLayerGeometries(
        DrawingDocument doc,
        string layerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        EnsureGdal();
        DrawingLayer? layer = doc.FindLayer(layerId);
        var parts = new List<Geometry>();

        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                Geometry? g = PointToOgr(sp);
                if (g is not null) parts.Add(g);
            }
        }
        else
        {
            foreach (DrawingEntity e in doc.Entities.Where(e => e.LayerId == layerId))
            {
                Geometry? g = EntityToOgr(e);
                if (g is not null) parts.Add(g);
            }

            foreach (DrawingParcel p in doc.Parcels.Where(p => p.LayerId == layerId))
            {
                Geometry? g = ParcelToOgr(p);
                if (g is not null) parts.Add(g);
            }
        }

        if (parts.Count == 0) return null;
        if (parts.Count == 1) return parts[0];

        var collection = new Geometry(wkbGeometryType.wkbGeometryCollection);
        foreach (Geometry g in parts)
            collection.AddGeometry(g);
        return collection;
    }

    public static IEnumerable<(string Label, Geometry Geometry)> EnumerateLayerFeatures(
        DrawingDocument doc,
        string layerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        DrawingLayer? layer = doc.FindLayer(layerId);
        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                Geometry? g = PointToOgr(sp);
                if (g is not null)
                    yield return (sp.Number, g);
            }

            yield break;
        }

        foreach (DrawingEntity e in doc.Entities.Where(e => e.LayerId == layerId))
        {
            Geometry? g = EntityToOgr(e);
            if (g is not null)
                yield return (e.Text ?? e.ObjectCode ?? e.Kind.ToString(), g);
        }

        foreach (DrawingParcel p in doc.Parcels.Where(p => p.LayerId == layerId))
        {
            Geometry? g = ParcelToOgr(p);
            if (g is not null)
                yield return (string.IsNullOrWhiteSpace(p.Number) ? "działka" : p.Number, g);
        }
    }

    private static List<MapVertex>? ReadOuterRing(Geometry polygon)
    {
        Geometry? ring = polygon.GetGeometryCount() > 0 ? polygon.GetGeometryRef(0) : polygon;
        if (ring is null) return null;
        var verts = new List<MapVertex>();
        int count = ring.GetPointCount();
        for (int p = 0; p < count; p++)
            verts.Add(new MapVertex(ring.GetX(p), ring.GetY(p)));

        if (verts.Count > 1 && DrawingGeometry.Distance(verts[0], verts[^1]) < 1e-6)
            verts.RemoveAt(verts.Count - 1);
        return verts;
    }

    private static wkbGeometryType Flatten(wkbGeometryType type) =>
        (wkbGeometryType)((int)type & 0xFF);
}
