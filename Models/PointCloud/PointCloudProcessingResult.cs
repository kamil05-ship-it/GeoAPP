using System.Collections.Generic;

namespace GeoAPP.Models.PointCloud;

public sealed class PointCloudProcessingResult
{
    public required PointCloudBuffer AlignedCloud { get; init; }
    public required IReadOnlyList<TrajectoryPose> Trajectory { get; init; }
    public required ScannerKind ScannerKind { get; init; }
    public string Summary { get; init; } = "";
    public double Rmse { get; init; }
    public int StationCount { get; init; }
    public IReadOnlyList<string> LogLines { get; init; } = [];
    public LioMethodId? LioMethod { get; init; }
    public SlamMethodId? SlamMethod { get; init; }
    public string LioDisplayName { get; init; } = "";
    public string SlamDisplayName { get; init; } = "";
    /// <summary>True gdy odometria ICP zbyt często Inf/NaN — SLAM global refine pominięty.</summary>
    public bool RefineRejected { get; init; }
}
