using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Exchange;
using GeoAPP.Models.Modeling;

namespace GeoAPP.Services.Exchange;

/// <summary>Bryły BIM-lite: extrude footprint, wall z osi, slab z poziomu.</summary>
public static class BimSolidBuilder
{
    public static BimSolid ExtrudeFootprint(
        IReadOnlyList<MapVertex> footprint,
        double bottomZ,
        double topZ,
        string name = "Extrusion",
        string? levelId = null)
    {
        if (footprint.Count < 3)
            throw new ArgumentException("Footprint wymaga ≥3 wierzchołków.", nameof(footprint));
        return new BimSolid
        {
            Name = name,
            Kind = BimSolidKind.Extrusion,
            Footprint = footprint.Select(v => new MapVertex(v.X, v.Y)).ToList(),
            BottomZ = Math.Min(bottomZ, topZ),
            TopZ = Math.Max(bottomZ, topZ),
            LevelId = levelId
        };
    }

    public static BimSolid WallFromCenterline(
        IReadOnlyList<MapVertex> centerline,
        double width,
        double bottomZ,
        double topZ,
        string name = "Wall",
        string? levelId = null)
    {
        if (centerline.Count < 2)
            throw new ArgumentException("Oś ściany wymaga ≥2 punktów.", nameof(centerline));
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));

        double half = width * 0.5;
        var left = new List<MapVertex>();
        var right = new List<MapVertex>();
        for (int i = 0; i < centerline.Count - 1; i++)
        {
            MapVertex a = centerline[i];
            MapVertex b = centerline[i + 1];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9) continue;
            double nx = -dy / len, ny = dx / len;
            if (i == 0)
            {
                left.Add(new MapVertex(a.X + nx * half, a.Y + ny * half));
                right.Add(new MapVertex(a.X - nx * half, a.Y - ny * half));
            }
            left.Add(new MapVertex(b.X + nx * half, b.Y + ny * half));
            right.Add(new MapVertex(b.X - nx * half, b.Y - ny * half));
        }

        var footprint = new List<MapVertex>();
        footprint.AddRange(left);
        right.Reverse();
        footprint.AddRange(right);
        return new BimSolid
        {
            Name = name,
            Kind = BimSolidKind.Wall,
            Footprint = footprint,
            BottomZ = Math.Min(bottomZ, topZ),
            TopZ = Math.Max(bottomZ, topZ),
            Thickness = width,
            LevelId = levelId
        };
    }

    public static BimSolid FloorSlab(
        IReadOnlyList<MapVertex> outline,
        BimLevel level,
        double thickness,
        string name = "Slab")
    {
        if (outline.Count < 3)
            throw new ArgumentException("Obrys płyty wymaga ≥3 wierzchołków.", nameof(outline));
        if (thickness <= 0) throw new ArgumentOutOfRangeException(nameof(thickness));
        return new BimSolid
        {
            Name = name,
            Kind = BimSolidKind.Slab,
            Footprint = outline.Select(v => new MapVertex(v.X, v.Y)).ToList(),
            BottomZ = level.Elevation - thickness,
            TopZ = level.Elevation,
            Thickness = thickness,
            LevelId = level.Id
        };
    }

    public static BimRoom RoomFromPolygon(
        IReadOnlyList<MapVertex> outline,
        string name,
        BimLevel? level = null)
    {
        if (outline.Count < 3)
            throw new ArgumentException("Room wymaga zamkniętego poligonu ≥3.", nameof(outline));
        return new BimRoom
        {
            Name = name,
            Outline = outline.Select(v => new MapVertex(v.X, v.Y)).ToList(),
            LevelId = level?.Id,
            Elevation = level?.Elevation ?? 0
        };
    }

    /// <summary>Konwersja bryły → SurfaceModel (ściany + dach + podłoga jako trójkąty).</summary>
    public static SurfaceModel ToMesh(BimSolid solid)
    {
        var model = new SurfaceModel
        {
            Name = solid.Name,
            SourceKind = "bim-solid"
        };
        var fp = solid.Footprint;
        int n = fp.Count;
        if (n < 3) return model;

        for (int i = 0; i < n; i++)
            model.Vertices.Add(new TinVertex { X = fp[i].X, Y = fp[i].Y, Z = solid.BottomZ });
        for (int i = 0; i < n; i++)
            model.Vertices.Add(new TinVertex { X = fp[i].X, Y = fp[i].Y, Z = solid.TopZ });

        // bottom fan
        for (int i = 1; i < n - 1; i++)
            model.Triangles.Add(new TinTriangle { A = 0, B = i, C = i + 1 });
        // top fan (reversed winding)
        for (int i = 1; i < n - 1; i++)
            model.Triangles.Add(new TinTriangle { A = n, B = n + i + 1, C = n + i });
        // sides
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            model.Triangles.Add(new TinTriangle { A = i, B = j, C = n + j });
            model.Triangles.Add(new TinTriangle { A = i, B = n + j, C = n + i });
        }

        model.SourcePointCount = model.Vertices.Count;
        return model;
    }
}
