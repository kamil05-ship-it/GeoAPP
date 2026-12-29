namespace GeoAPP.Models.PointCloud;

/// <summary>Front-end odometrii LiDAR / LIO (inspiracja FOSS / SOTA, implementacja własna).</summary>
public enum LioMethodId
{
    /// <summary>★ Domyślna / najlepsza: hybrydowe scan-to-map + adaptive voxel + point-to-plane.</summary>
    GeoAppHybrid = 0,
    ScanToMapIcp = 1,
    ScanToScanIcp = 2,
    VoxelIcpStyle = 3,
    DenseMapLioStyle = 4,
    ContinuousTimeIcpStyle = 5,
    NdtLite = 6,
    GicpPointToPlane = 7,
    /// <summary>Dense local-map LIO style — gęstsza mapa lokalna, silniejszy prior ruchu.</summary>
    DenseLocalMapLioStyle = 8,
    /// <summary>Adaptive scan-to-map style — szybkie adaptive scan-to-map.</summary>
    AdaptiveScanToMapStyle = 9,
    /// <summary>Coarse voxel map style — grubszy voxel mapy, mniej próbek.</summary>
    CoarseVoxelMapStyle = 10,
    /// <summary>Point-to-point adaptive style — point-to-point + adaptive voxel.</summary>
    AdaptiveP2pIcpStyle = 11,
    /// <summary>LI0 style — IMU-heavy + continuous-time + p2plane.</summary>
    Li0ContinuousStyle = 12,
    /// <summary>Survey MLS — survey path: IMU blend, short keyframes, motion damping (≠ Hybrid★).</summary>
    SurveyMls = 13
}
