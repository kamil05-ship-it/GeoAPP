namespace GeoAPP.Models.PointCloud;

/// <summary>Trzy niezależne narzędzia czyszczenia chmury TLS/MLS (nie jeden „blob”).</summary>
public sealed class PointCloudDenoiseOptions
{
    public bool EnableWindowReflection { get; set; }
    /// <summary>Głębokość za fasadą (m) uważana za odbicie wewnętrzne.</summary>
    public double WindowReflectionDepthMeters { get; set; } = 4.0;
    /// <summary>Min. planarity fasady (0–1) do traktowania ściany jako szkło/fasada.</summary>
    public float WindowFacadePlanarityMin { get; set; } = 0.42f;
    /// <summary>Max. lokalna gęstość sąsiadów (rzadkie duchy za oknem).</summary>
    public int WindowMaxNeighbors { get; set; } = 4;
    public double WindowNeighborRadiusMeters { get; set; } = 0.45;

    public bool EnableClipTooHigh { get; set; }
    /// <summary>true = próg HAG względem DEM; false = absolutne Z z linii / pick.</summary>
    public bool ClipHighUseHagThreshold { get; set; } = true;
    /// <summary>HAG powyżej którego punkt = szum wysoki (gdy UseHagThreshold).</summary>
    public double ClipHighHagMeters { get; set; } = 45.0;
    /// <summary>Absolutne Z max (gdy linia / pick; NaN = nieustawione).</summary>
    public double ClipHighAbsoluteZ { get; set; } = double.NaN;

    public bool EnableClipBelowGround { get; set; }
    public bool ClipLowUseHagThreshold { get; set; } = true;
    /// <summary>HAG poniżej którego punkt = szum niski (np. −0.4).</summary>
    public double ClipLowHagMeters { get; set; } = -0.40;
    public double ClipLowAbsoluteZ { get; set; } = double.NaN;

    /// <summary>Gdy true — usuń punkty; false — oznacz ASPRS HighNoise / LowPointNoise.</summary>
    public bool RemovePoints { get; set; } = true;
}
