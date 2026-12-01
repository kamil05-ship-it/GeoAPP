using System.Collections.Generic;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Models.Drone;

/// <summary>Pełny pakiet produktów po złożeniu nalotu / z gotowej chmury.</summary>
public sealed class DronePostFlightProductResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public string ManifestJson { get; set; } = "";

    public PointCloudBuffer? DenseCloud { get; set; }
    public PointCloudBuffer? DenseCloudLod { get; set; }
    public PointCloudBuffer? FilteredCloud { get; set; }

    public HeightGrid? Dsm { get; set; }
    public HeightGrid? Dtm { get; set; }
    /// <summary>NMPT / CHM = DSM − DTM (wysokość obiektów nad terenem).</summary>
    public HeightGrid? Nmpt { get; set; }
    public HeightGrid? Hillshade { get; set; }
    public HeightGrid? SlopeDeg { get; set; }
    public HeightGrid? AspectDeg { get; set; }
    public HeightGrid? DensityMap { get; set; }

    public DroneOrthoImage? Ortho { get; set; }
    public object? Tin { get; set; }
    public DroneMeshResult? Mesh { get; set; }
    public int ContourPolylineCount { get; set; }
    public int ContourLabelCount { get; set; }
    public string ContoursSummary { get; set; } = "";

    public double VolumeCutM3 { get; set; }
    public double VolumeFillM3 { get; set; }
    public double VolumeNetM3 { get; set; }
    public double NmptMeanM { get; set; }
    public double NmptMaxM { get; set; }
    public double DsmDtmHolePct { get; set; }
    public double MeanGsdCm { get; set; }
    public double CoverageRatio { get; set; }
    public int FootprintCount { get; set; }

    public List<string> ProductIds { get; set; } = new();
    public List<string> WrittenFiles { get; set; } = new();
}

/// <summary>Parametry panelu kalibracji kamery (edytowalne + źródło).</summary>
public sealed class DroneCameraCalibrationPanelState
{
    public string Source { get; set; } = "empty";
    public double? FocalLengthMm { get; set; }
    public double? SensorWidthMm { get; set; }
    public double? SensorHeightMm { get; set; }
    public double? PixelPitchUm { get; set; }
    public double? PrincipalPointXPx { get; set; }
    public double? PrincipalPointYPx { get; set; }
    public double? K1 { get; set; }
    public double? K2 { get; set; }
    public double? K3 { get; set; }
    public double? P1 { get; set; }
    public double? P2 { get; set; }
    public int ImageWidthPx { get; set; }
    public int ImageHeightPx { get; set; }
    public string? PresetId { get; set; }
    public string? PresetName { get; set; }
    public string Notes { get; set; } = "";

    public string SummaryLabel =>
        $"f={FocalLengthMm:0.##} mm · sensor {SensorWidthMm:0.##}×{SensorHeightMm:0.##} mm · " +
        $"cx={PrincipalPointXPx:0.#} cy={PrincipalPointYPx:0.#} · src={Source}";
}

public sealed class DroneChessboardDetectionResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public int InnerCornersX { get; set; }
    public int InnerCornersY { get; set; }
    public double SquareSizeM { get; set; }
    public List<(double U, double V)> CornersPx { get; set; } = new();
    public bool FromManualMarks { get; set; }
    public double DetectionScore { get; set; }
}

public sealed class DroneIntrinsicsSolveResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public DroneCameraCalibrationPanelState Panel { get; set; } = new();
    public double RmsReprojPx { get; set; }
    public int ViewCount { get; set; }
}

public sealed class DroneCameraCalibFileResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string Format { get; set; } = "";
    public DroneCameraCalibrationPanelState Panel { get; set; } = new();
}
