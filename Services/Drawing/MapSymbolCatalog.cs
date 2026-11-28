using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>Katalog symboli wstawianych kodem (warstwa docelowa lub dowolna).</summary>
public static class MapSymbolCatalog
{
    private static readonly Lazy<IReadOnlyList<MapSymbolDefinition>> AllLazy = new(Build);

    public static IReadOnlyList<MapSymbolDefinition> All => AllLazy.Value;

    public static MapSymbolDefinition? Find(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        return All.FirstOrDefault(s => s.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<MapSymbolDefinition> Build() =>
    [
        new() { Code = "NORTH", DisplayName = "Strzałka północy", Glyph = "NorthArrow", DefaultSizeMeters = 8 },
        new() { Code = "NORTH_ARROW", DisplayName = "Strzałka północy (alias)", Glyph = "NorthArrow", DefaultSizeMeters = 8 },
        new() { Code = "CROSS", DisplayName = "Krzyżyk", Glyph = "Cross", DefaultSizeMeters = 3 },
        new() { Code = "CIRCLE", DisplayName = "Kółko", Glyph = "Circle", DefaultSizeMeters = 3 },
        new() { Code = "TRIANGLE", DisplayName = "Trójkąt", Glyph = "Triangle", DefaultSizeMeters = 4 },
        new() { Code = "SQUARE", DisplayName = "Kwadrat", Glyph = "Square", DefaultSizeMeters = 4 },
        new() { Code = "DIAMOND", DisplayName = "Romb", Glyph = "Diamond", DefaultSizeMeters = 4 },
        new()
        {
            Code = "HYDRANT",
            DisplayName = "Hydrant (symbol)",
            Glyph = "Circle",
            DefaultSizeMeters = 2.5,
            PreferredDatabase = GmlDatabaseKind.Gesut
        },
        new()
        {
            Code = "STUDNIA",
            DisplayName = "Studnia / studzienka",
            Glyph = "Square",
            DefaultSizeMeters = 2.5,
            PreferredDatabase = GmlDatabaseKind.Gesut
        },
        new()
        {
            Code = "SLUP",
            DisplayName = "Słup",
            Glyph = "Cross",
            DefaultSizeMeters = 2,
            PreferredDatabase = GmlDatabaseKind.Gesut
        },
        new()
        {
            Code = "PKT_GRAN",
            DisplayName = "Punkt graniczny",
            Glyph = "Triangle",
            DefaultSizeMeters = 2,
            PreferredDatabase = GmlDatabaseKind.Egib
        },
        new()
        {
            Code = "PKT_WYS",
            DisplayName = "Punkt wysokościowy",
            Glyph = "Cross",
            DefaultSizeMeters = 2,
            PreferredDatabase = GmlDatabaseKind.Bdot
        }
    ];
}
