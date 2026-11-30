using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Modeling;

public sealed class TinTriangle
{
    public int A { get; set; }
    public int B { get; set; }
    public int C { get; set; }
}

public sealed class TinVertex
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
}

public sealed class SurfaceSectionSample
{
    public double Station { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
}

/// <summary>Model powierzchni TIN zapisany w archiwum projektu.</summary>
public sealed class SurfaceModel
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Powierzchnia";
    public string SourceKind { get; set; } = "points"; // cloud / dense / points / dem
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public List<TinVertex> Vertices { get; set; } = new();
    public List<TinTriangle> Triangles { get; set; } = new();
    public string Notes { get; set; } = "";
    public int SourcePointCount { get; set; }
}

public sealed class SurfaceModelIndex
{
    public int SchemaVersion { get; set; } = 1;
    public List<SurfaceModelIndexEntry> Items { get; set; } = new();
}

public sealed class SurfaceModelIndexEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string EntryName { get; set; } = "";
    public string SourceKind { get; set; } = "";
    public int VertexCount { get; set; }
    public int TriangleCount { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}
