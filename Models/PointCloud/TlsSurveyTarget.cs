namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Tarcza / sfera TLS zmierzona w układzie stanowiska (scan) i opcjonalnie w układzie kontrolnym.
/// </summary>
public sealed class TlsSurveyTarget
{
    public string Id { get; init; } = "";
    /// <summary>Indeks stanowiska (0-based) lub etykieta stacji w pliku.</summary>
    public int StationIndex { get; init; }
    public string StationLabel { get; init; } = "";
    public double ScanX { get; init; }
    public double ScanY { get; init; }
    public double ScanZ { get; init; }
    /// <summary>Znane współrzędne geodezyjne / projektowe (opcjonalne — do absolutnej georef).</summary>
    public double? ControlX { get; init; }
    public double? ControlY { get; init; }
    public double? ControlZ { get; init; }
    public double RadiusMeters { get; init; } = 0.0725;
    public bool HasControl => ControlX.HasValue && ControlY.HasValue && ControlZ.HasValue;
}
