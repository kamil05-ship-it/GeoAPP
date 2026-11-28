using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

public readonly record struct SnapResult(
    MapVertex World,
    string Kind,
    bool Hit);

public static class SnapEngine
{
    public static SnapResult Snap(
        MapVertex cursor,
        MapViewport viewport,
        DrawingDocument document,
        IReadOnlyList<MapVertex> projectPoints,
        MapVertex? referencePoint = null)
    {
        double tolMeters = document.SnapTolerancePixels * viewport.MetersPerPixel;
        double bestDist = tolMeters;
        SnapResult best = new(cursor, "None", false);
        SnapModeFlags modes = document.SnapModes;

        void Consider(MapVertex candidate, string kind)
        {
            double d = DrawingGeometry.Distance(cursor, candidate);
            if (d <= bestDist)
            {
                bestDist = d;
                best = new SnapResult(candidate, kind, true);
            }
        }

        if (modes.HasFlag(SnapModeFlags.Point))
        {
            foreach (MapVertex p in projectPoints)
                Consider(p, "Point");
            foreach (DrawingEntity e in document.Entities.Where(e => e.Kind == DrawingEntityKind.Point))
            {
                if (e.Vertices.Count > 0)
                    Consider(e.Vertices[0], "Point");
            }
        }

        var visibleEntities = document.Entities
            .Where(e => document.FindLayer(e.LayerId)?.IsVisible != false)
            .ToList();

        if (modes.HasFlag(SnapModeFlags.Endpoint) || modes.HasFlag(SnapModeFlags.Midpoint))
        {
            foreach (DrawingEntity entity in visibleEntities)
            {
                foreach ((MapVertex a, MapVertex b) in DrawingGeometry.EnumerateSegments(entity))
                {
                    if (modes.HasFlag(SnapModeFlags.Endpoint))
                    {
                        Consider(a, "Endpoint");
                        Consider(b, "Endpoint");
                    }

                    if (modes.HasFlag(SnapModeFlags.Midpoint))
                        Consider(DrawingGeometry.Midpoint(a, b), "Midpoint");
                }

                if (entity.Kind == DrawingEntityKind.Circle && entity.Vertices.Count > 0 && entity.Radius is double r)
                {
                    if (modes.HasFlag(SnapModeFlags.Endpoint))
                        Consider(entity.Vertices[0], "Center");
                    // cztery ćwiartki
                    if (modes.HasFlag(SnapModeFlags.Midpoint))
                    {
                        Consider(new MapVertex(entity.Vertices[0].X + r, entity.Vertices[0].Y), "Quadrant");
                        Consider(new MapVertex(entity.Vertices[0].X - r, entity.Vertices[0].Y), "Quadrant");
                        Consider(new MapVertex(entity.Vertices[0].X, entity.Vertices[0].Y + r), "Quadrant");
                        Consider(new MapVertex(entity.Vertices[0].X, entity.Vertices[0].Y - r), "Quadrant");
                    }
                }
            }

            foreach (DrawingParcel parcel in document.Parcels)
            {
                for (int i = 0; i < parcel.Vertices.Count; i++)
                {
                    MapVertex a = parcel.Vertices[i];
                    MapVertex b = parcel.Vertices[(i + 1) % parcel.Vertices.Count];
                    if (modes.HasFlag(SnapModeFlags.Endpoint))
                        Consider(a, "Endpoint");
                    if (modes.HasFlag(SnapModeFlags.Midpoint))
                        Consider(DrawingGeometry.Midpoint(a, b), "Midpoint");
                }
            }
        }

        if (modes.HasFlag(SnapModeFlags.Intersection))
        {
            var segments = new List<(MapVertex A, MapVertex B)>();
            foreach (DrawingEntity entity in visibleEntities)
                segments.AddRange(DrawingGeometry.EnumerateSegments(entity));
            for (int i = 0; i < segments.Count; i++)
            for (int j = i + 1; j < segments.Count; j++)
            {
                if (DrawingGeometry.TrySegmentIntersection(
                        segments[i].A, segments[i].B, segments[j].A, segments[j].B, out MapVertex hit))
                    Consider(hit, "Intersection");
            }
        }

        if (referencePoint is MapVertex origin)
        {
            if (modes.HasFlag(SnapModeFlags.Perpendicular))
            {
                foreach (DrawingEntity entity in visibleEntities)
                {
                    foreach ((MapVertex a, MapVertex b) in DrawingGeometry.EnumerateSegments(entity))
                    {
                        MapVertex proj = DrawingGeometry.ProjectPointOntoSegment(origin, a, b);
                        // prostopadle od kursora do odcinka względem origin: snap do rzutu kursora
                        MapVertex cursorProj = DrawingGeometry.ProjectPointOntoSegment(cursor, a, b);
                        Consider(cursorProj, "Perpendicular");
                        _ = proj;
                    }
                }
            }

            if (modes.HasFlag(SnapModeFlags.Parallel))
            {
                foreach (DrawingEntity entity in visibleEntities)
                {
                    foreach ((MapVertex a, MapVertex b) in DrawingGeometry.EnumerateSegments(entity))
                    {
                        double dx = b.X - a.X, dy = b.Y - a.Y;
                        double len = Math.Sqrt(dx * dx + dy * dy);
                        if (len < 1e-12) continue;
                        double ux = dx / len, uy = dy / len;
                        double t = (cursor.X - origin.X) * ux + (cursor.Y - origin.Y) * uy;
                        var parallelPoint = new MapVertex(origin.X + ux * t, origin.Y + uy * t);
                        Consider(parallelPoint, "Parallel");
                    }
                }
            }
        }

        return best;
    }
}
