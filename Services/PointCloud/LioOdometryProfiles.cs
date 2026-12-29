using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>Parametry front-endu LIO — różne profile inspirowane SOTA, nie porty 1:1.</summary>
public readonly struct LioOdometryProfile
{
    public LioMethodId Id { get; init; }
    public bool ScanToMap { get; init; }
    public bool PointToPlane { get; init; }
    public int MaxIterations { get; init; }
    public double VoxelSize { get; init; }
    public int MaxSamples { get; init; }
    public int LocalMapMaxPoints { get; init; }
    public double LocalMapVoxel { get; init; }
    public bool AdaptiveVoxel { get; init; }
    public bool ContinuousTimeSplit { get; init; }
    public int TargetChunkPoints { get; init; }
    /// <summary>0..1 — jak mocno trzymać prior IMU przy składaniu z continuousScanning (1 = pełny seed).</summary>
    public double ImuBlend { get; init; }
    /// <summary>0..1 — po ICP miesza wynik z seedem IMU (większe = bardziej „survey” / mniej skoków).</summary>
    public double MotionDamping { get; init; }

    public static LioOdometryProfile For(LioMethodId id) => id switch
    {
        LioMethodId.ScanToScanIcp => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = false,
            PointToPlane = true,
            MaxIterations = 12,
            VoxelSize = 0.4,
            MaxSamples = 3000,
            LocalMapMaxPoints = 40_000,
            LocalMapVoxel = 0.35,
            TargetChunkPoints = 25_000,
            ImuBlend = 0.7,
            MotionDamping = 0
        },
        LioMethodId.VoxelIcpStyle => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = false,
            MaxIterations = 10,
            VoxelSize = 0.5,
            MaxSamples = 3500,
            LocalMapMaxPoints = 60_000,
            LocalMapVoxel = 0.4,
            AdaptiveVoxel = true,
            TargetChunkPoints = 30_000,
            ImuBlend = 0.75,
            MotionDamping = 0.05
        },
        LioMethodId.DenseMapLioStyle => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 22,
            VoxelSize = 0.22,
            MaxSamples = 5500,
            LocalMapMaxPoints = 120_000,
            LocalMapVoxel = 0.18,
            TargetChunkPoints = 20_000,
            ImuBlend = 0.9,
            MotionDamping = 0.08
        },
        LioMethodId.ContinuousTimeIcpStyle => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 14,
            VoxelSize = 0.3,
            MaxSamples = 4000,
            LocalMapMaxPoints = 90_000,
            LocalMapVoxel = 0.25,
            ContinuousTimeSplit = true,
            TargetChunkPoints = 22_000,
            ImuBlend = 0.85,
            MotionDamping = 0.1
        },
        LioMethodId.NdtLite => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 16,
            VoxelSize = 0.8,
            MaxSamples = 2500,
            LocalMapMaxPoints = 50_000,
            LocalMapVoxel = 0.6,
            TargetChunkPoints = 35_000,
            ImuBlend = 0.7,
            MotionDamping = 0
        },
        LioMethodId.GicpPointToPlane => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 28,
            VoxelSize = 0.28,
            MaxSamples = 7000,
            LocalMapMaxPoints = 100_000,
            LocalMapVoxel = 0.22,
            TargetChunkPoints = 18_000,
            ImuBlend = 0.8,
            MotionDamping = 0.05
        },
        LioMethodId.ScanToMapIcp => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 15,
            VoxelSize = 0.35,
            MaxSamples = 4000,
            LocalMapMaxPoints = 80_000,
            LocalMapVoxel = 0.3,
            TargetChunkPoints = 25_000,
            ImuBlend = 0.8,
            MotionDamping = 0
        },
        LioMethodId.DenseLocalMapLioStyle => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 24,
            VoxelSize = 0.2,
            MaxSamples = 6000,
            LocalMapMaxPoints = 140_000,
            LocalMapVoxel = 0.16,
            AdaptiveVoxel = true,
            TargetChunkPoints = 18_000,
            ImuBlend = 0.92,
            MotionDamping = 0.12
        },
        LioMethodId.AdaptiveScanToMapStyle => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 12,
            VoxelSize = 0.35,
            MaxSamples = 3200,
            LocalMapMaxPoints = 70_000,
            LocalMapVoxel = 0.3,
            AdaptiveVoxel = true,
            TargetChunkPoints = 28_000,
            ImuBlend = 0.88,
            MotionDamping = 0.06
        },
        LioMethodId.CoarseVoxelMapStyle => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 10,
            VoxelSize = 0.55,
            MaxSamples = 2200,
            LocalMapMaxPoints = 45_000,
            LocalMapVoxel = 0.5,
            TargetChunkPoints = 32_000,
            ImuBlend = 0.85,
            MotionDamping = 0.04
        },
        LioMethodId.AdaptiveP2pIcpStyle => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = false,
            MaxIterations = 14,
            VoxelSize = 0.4,
            MaxSamples = 4500,
            LocalMapMaxPoints = 80_000,
            LocalMapVoxel = 0.32,
            AdaptiveVoxel = true,
            TargetChunkPoints = 24_000,
            ImuBlend = 0.75,
            MotionDamping = 0.05
        },
        LioMethodId.Li0ContinuousStyle => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 18,
            VoxelSize = 0.25,
            MaxSamples = 5000,
            LocalMapMaxPoints = 130_000,
            LocalMapVoxel = 0.2,
            AdaptiveVoxel = true,
            ContinuousTimeSplit = true,
            TargetChunkPoints = 20_000,
            ImuBlend = 0.95,
            MotionDamping = 0.15
        },
        LioMethodId.SurveyMls => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 26,
            VoxelSize = 0.22,
            MaxSamples = 7500,
            LocalMapMaxPoints = 150_000,
            LocalMapVoxel = 0.18,
            AdaptiveVoxel = true,
            // krótkie keyframe’y = wysoki overlap jak w survey MLS
            TargetChunkPoints = 14_000,
            ImuBlend = 0.97,
            MotionDamping = 0.28
        },
        _ => new LioOdometryProfile // GeoAppHybrid ★ — bliżej sesja LI0 (CT-split, gęstsze okna ~5 s)
        {
            Id = LioMethodId.GeoAppHybrid,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 22,
            VoxelSize = 0.26,
            MaxSamples = 5500,
            LocalMapMaxPoints = 120_000,
            LocalMapVoxel = 0.20,
            AdaptiveVoxel = true,
            ContinuousTimeSplit = true,
            // scan_lio ≈ 5 s / chunk; gęstsze TargetChunk → więcej okien jak 98 lidar→~194 poses
            TargetChunkPoints = 18_000,
            ImuBlend = 0.93,
            MotionDamping = 0.12
        }
    };
}
