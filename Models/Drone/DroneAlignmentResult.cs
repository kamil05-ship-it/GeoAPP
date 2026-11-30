using System.Collections.Generic;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Models.Drone;

/// <summary>Wynik wyrównania SfM / Hybrid GNSS+features.</summary>
public sealed class DroneAlignmentResult
{
    public bool Success { get; set; }
    public string Method { get; set; } = "";
    public string ReportText { get; set; } = "";
    public int PhotoCount { get; set; }
    public int AlignedPhotoCount { get; set; }
    public int MatchedPairCount { get; set; }
    public int RejectedPairCount { get; set; }
    public int SparsePointCount { get; set; }
    public double MeanResidualPx { get; set; }
    public double CoverageRatio { get; set; }
    public List<DroneCameraPose> Cameras { get; set; } = new();
    public List<DroneSparsePoint> SparsePoints { get; set; } = new();
    public PointCloudBuffer? SparseCloud { get; set; }
    public List<string> RejectedPairLabels { get; set; } = new();
}
