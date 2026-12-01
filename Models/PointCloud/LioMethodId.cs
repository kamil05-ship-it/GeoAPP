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
    GicpPointToPlane = 7,
    /// <summary>Point-LIO style — gęstsza mapa lokalna, silniejszy prior ruchu.</summary>
    PointLioStyle = 8,
    /// <summary>DLIO style — szybkie adaptive scan-to-map.</summary>
    DlioStyle = 9,
    /// <summary>Faster-LIO / VoxelMap style — grubszy voxel mapy, mniej próbek.</summary>
    FasterLioVoxelMapStyle = 10,
    /// <summary>GenZ-ICP style — point-to-point + adaptive voxel.</summary>
    GenZIcpStyle = 11,
    /// <summary>HDMapping_LI0 style — IMU-heavy + continuous-time + p2plane.</summary>
    HdMappingLi0Style = 12,
    /// <summary>Leica-like MLS — survey path: IMU blend, short keyframes, motion damping (≠ Hybrid★).</summary>
    LeicaLikeMls = 13
}
