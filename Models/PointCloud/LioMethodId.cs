namespace GeoAPP.Models.PointCloud;

/// <summary>Front-end odometrii LiDAR / LIO (inspiracja MapsHD / SOTA, implementacja własna).</summary>
public enum LioMethodId
{
    /// <summary>★ Domyślna / najlepsza: hybrydowe scan-to-map + adaptive voxel + point-to-plane.</summary>
    GeoAppHybrid = 0,
    ScanToMapIcp = 1,
    ScanToScanIcp = 2,
    KissIcpStyle = 3,
    FastLioStyle = 4,
    CtIcpStyle = 5,
    NdtLite = 6,
    GicpPointToPlane = 7
}
