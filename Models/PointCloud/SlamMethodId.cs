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
    SessionHdMappingStyle = 5,
    /// <summary>Multi-session refine (bloki + soft + global) — inspiracja HDMapping multi_session_registration.</summary>
    MultiSessionHdmStyle = 6,
    /// <summary>Leica REGISTER-like: high-overlap pairwise + strict global, bez Laplace smooth.</summary>
    LeicaRegisterStyle = 7,
    /// <summary>Pose-graph + kotwice absolutne gdy GPS w trajektorii (hd_mapper GNSS fusion lite).</summary>
    PoseGraphGnssAware = 8
}
