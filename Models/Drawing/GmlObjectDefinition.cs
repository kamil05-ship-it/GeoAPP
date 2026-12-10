using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Drawing;

/// <summary>Definicja obiektu z katalogu kodów rozporządzenia BDOT/GESUT/EGiB.</summary>
public sealed class GmlObjectDefinition
{
    public required string Code { get; init; }
    public required string DisplayName { get; init; }
    public required GmlDatabaseKind Database { get; init; }
    /// <summary>Kategoria UI (grupa przycisków); obiekty w kategorii to osobne przyciski.</summary>
    public string Category { get; init; } = "";
    public DrawingGeometryKind GeometryKind { get; init; } = DrawingGeometryKind.Mixed;
    public string GmlElementName { get; init; } = "";
    public string NamespaceUri { get; init; } = "";
    public string NamespacePrefix { get; init; } = "";
    /// <summary>Domyślne atrybuty regulacyjne tworzone przy rysowaniu.</summary>
    public IReadOnlyDictionary<string, string> DefaultAttributes { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string Label => string.IsNullOrWhiteSpace(DisplayName) ? Code : $"{Code} — {DisplayName}";
    public string ShortLabel => string.IsNullOrWhiteSpace(DisplayName) ? Code : DisplayName;
}
