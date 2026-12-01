using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Modeling;

/// <summary>
/// BIM-lite: ekstruduj footprint (poligon) do prostej bryły (dwa pierścienie + ściany) —
/// wzorzec Revit Extrude, nie rodziny parametryczne.
/// </summary>
public static class SolidExtrudeService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed class ExtrudeResult
    {
        public required SurfaceModel Model { get; init; }
        public double VolumeM3 { get; init; }
        public double BaseAreaM2 { get; init; }
        public string Summary { get; init; } = "";
    }

    public static ExtrudeResult ExtrudePolygon(
        IReadOnlyList<MapVertex> footprint,
        double baseZ,
        double heightMeters,
        string name = "Bryła")
    {
        if (footprint is null || footprint.Count < 3)
            throw new ArgumentException("Footprint wymaga ≥3 wierzchołków.");
        if (heightMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(heightMeters), "Wysokość bryły musi być > 0.");

        var ring = NormalizeRing(footprint);
        double area = Math.Abs(DrawingGeometry.PolygonArea(ring));
        double topZ = baseZ + heightMeters;

        var verts = new List<TinVertex>();
        int n = ring.Count;
        for (int i = 0; i < n; i++)
            verts.Add(new TinVertex { X = ring[i].X, Y = ring[i].Y, Z = baseZ });
        for (int i = 0; i < n; i++)
            verts.Add(new TinVertex { X = ring[i].X, Y = ring[i].Y, Z = topZ });

        var tris = new List<TinTriangle>();
        // bottom fan
        for (int i = 1; i < n - 1; i++)
            tris.Add(new TinTriangle { A = 0, B = i, C = i + 1 });
        // top fan (reversed winding)
        int t0 = n;
        for (int i = 1; i < n - 1; i++)
            tris.Add(new TinTriangle { A = t0, B = t0 + i + 1, C = t0 + i });
        // walls
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            int bi = i, bj = j, ti = n + i, tj = n + j;
            tris.Add(new TinTriangle { A = bi, B = bj, C = tj });
            tris.Add(new TinTriangle { A = bi, B = tj, C = ti });
        }

        double volume = area * heightMeters;
        var model = new SurfaceModel
        {
            Name = name,
            SourceKind = "extrude",
            Vertices = verts,
            Triangles = tris,
            SourcePointCount = n,
            Notes = $"extrude H={heightMeters.ToString("F3", Inv)} m; baseZ={baseZ.ToString("F3", Inv)}"
        };

        return new ExtrudeResult
        {
            Model = model,
            VolumeM3 = volume,
            BaseAreaM2 = area,
            Summary =
                $"Extrude „{name}\": P={area.ToString("F2", Inv)} m², H={heightMeters.ToString("F2", Inv)} m, V={volume.ToString("F2", Inv)} m³, tris={tris.Count}."
        };
    }

    public static ExtrudeResult ExtrudeEntity(DrawingEntity polygon, double baseZ, double heightMeters, string? name = null)
    {
        if (polygon.Kind is not (DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) ||
            polygon.Vertices.Count < 3)
            throw new ArgumentException("Encja musi być poligonem / prostokątem.");

        return ExtrudePolygon(
            polygon.Vertices,
            baseZ,
            heightMeters,
            name ?? polygon.Text ?? "Bryła");
    }

    private static List<MapVertex> NormalizeRing(IReadOnlyList<MapVertex> footprint)
    {
        var ring = footprint.Select(v => v.Clone()).ToList();
        if (ring.Count > 1 && DrawingGeometry.Distance(ring[0], ring[^1]) < 1e-9)
            ring.RemoveAt(ring.Count - 1);
        if (ring.Count < 3)
            throw new ArgumentException("Footprint po normalizacji ma <3 wierzchołki.");
        return ring;
    }
}
