using System;

namespace GeoAPP.Models.Drawing;

/// <summary>Kategoria obiektów GML (grupa w UI — nie pojedynczy obiekt).</summary>
public sealed class GmlObjectCategory
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public GmlDatabaseKind Database { get; init; }
    public bool IsSketch { get; init; }

    public string Label => DisplayName;
}
