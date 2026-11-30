namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Punkt kontrolny (GCP) — para współrzędnych lokalnych chmury ↔ układ geodezyjny / projektowy.
/// </summary>
public sealed class GroundControlPoint
{
    public string Id { get; init; } = "";
    public double LocalX { get; init; }
    public double LocalY { get; init; }
    public double LocalZ { get; init; }
    public double GeoX { get; init; }
    public double GeoY { get; init; }
    public double GeoZ { get; init; }
    public double Weight { get; init; } = 1.0;
    public string Note { get; init; } = "";
}
