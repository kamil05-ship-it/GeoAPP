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
            TargetChunkPoints = 25_000
        },
        LioMethodId.KissIcpStyle => new LioOdometryProfile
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
            TargetChunkPoints = 30_000
        },
        LioMethodId.FastLioStyle => new LioOdometryProfile
        {
            Id = id,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 22,
            VoxelSize = 0.22,
            MaxSamples = 5500,
            LocalMapMaxPoints = 120_000,
            LocalMapVoxel = 0.18,
            TargetChunkPoints = 20_000
        },
        LioMethodId.CtIcpStyle => new LioOdometryProfile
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
            TargetChunkPoints = 22_000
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
            TargetChunkPoints = 35_000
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
            TargetChunkPoints = 18_000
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
            TargetChunkPoints = 25_000
        },
        _ => new LioOdometryProfile // GeoAppHybrid ★
        {
            Id = LioMethodId.GeoAppHybrid,
            ScanToMap = true,
            PointToPlane = true,
            MaxIterations = 20,
            VoxelSize = 0.28,
            MaxSamples = 5000,
            LocalMapMaxPoints = 110_000,
            LocalMapVoxel = 0.22,
            AdaptiveVoxel = true,
            TargetChunkPoints = 22_000
        }
    };
}
