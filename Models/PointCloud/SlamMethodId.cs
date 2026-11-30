namespace GeoAPP.Models.PointCloud;

/// <summary>Back-end SLAM / dopracowanie globalne trajektorii.</summary>
public enum SlamMethodId
{
    /// <summary>★ Domyślna / najlepsza: pose-graph z pętlami + batch refine.</summary>
    PoseGraphBatch = 0,
    None = 1,
    SoftProximityLoops = 2,
    GlobalIcpRefine = 3,
    HierarchicalMultiView = 4,
    SessionHdMappingStyle = 5
}
