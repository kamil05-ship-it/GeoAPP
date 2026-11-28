namespace GeoAPP.Models.Drawing;

/// <summary>Symbol kartograficzny wstawiany kodem (np. strzałka północy).</summary>
public sealed class MapSymbolDefinition
{
    public required string Code { get; init; }
    public required string DisplayName { get; init; }
    /// <summary>Circle, Cross, Triangle, Square, NorthArrow, Diamond.</summary>
    public string Glyph { get; init; } = "Circle";
    public double DefaultSizeMeters { get; init; } = 5;
    public GmlDatabaseKind? PreferredDatabase { get; init; }

    public string Label => $"{Code} — {DisplayName}";
}
