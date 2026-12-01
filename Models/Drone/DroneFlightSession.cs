using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Drone;

/// <summary>Sesja nalotu zapisana w archiwum projektu (drone-flight.json).</summary>
public sealed class DroneFlightSession
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Nalot";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public List<DronePhoto> Photos { get; set; } = new();
    public DroneAlignmentSummary? LastAlignment { get; set; }
    public List<DroneCameraPose> CameraPoses { get; set; } = new();
    public List<DroneSparsePoint> SparsePoints { get; set; } = new();
    public List<DroneGcp> Gcps { get; set; } = new();
    public DroneGcpGeorefSummary? LastGcpGeoref { get; set; }
    public DroneDenseSummary? LastDense { get; set; }
    public DroneQaSummary? LastQa { get; set; }
    public List<DronePhotoFootprint> Footprints { get; set; } = new();
    /// <summary>Dominujący / wybrany preset kalibracji kamery (nie skaner).</summary>
    public string? CameraPresetId { get; set; }
    public string? CameraPresetName { get; set; }
    /// <summary>Dominujący płatowiec (Matrice 300/400…) — osobno od kamery/skanera.</summary>
    public string? AircraftModel { get; set; }
    public string Notes { get; set; } = "";
}

public sealed class DroneQaSummary
{
    public DateTimeOffset CompletedAt { get; set; } = DateTimeOffset.Now;
    public double MeanGsdCm { get; set; }
    public double MedianOverlapPct { get; set; }
    public double CoverageRatio { get; set; }
    public double GcpControlRmseM { get; set; }
    public double GcpCheckRmseM { get; set; }
    public double DsmControlRmseM { get; set; }
    public int FootprintCount { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
}

public sealed class DroneDenseSummary
{
    public DateTimeOffset CompletedAt { get; set; } = DateTimeOffset.Now;
    public int DensePointCount { get; set; }
    public int GroundPointCount { get; set; }
    public double CellSizeM { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public string? DenseLazRelativePath { get; set; }
    public string? OrthoRelativePath { get; set; }
}

public sealed class DroneGcpGeorefSummary
{
    public DateTimeOffset CompletedAt { get; set; } = DateTimeOffset.Now;
    public int ControlCount { get; set; }
    public int CheckCount { get; set; }
    public double ControlRmseM { get; set; }
    public double CheckRmseM { get; set; }
    public double MaxCheckDeltaM { get; set; }
    public string ReportText { get; set; } = "";
    public string Summary { get; set; } = "";
}

public sealed class DroneAlignmentSummary
{
    public DateTimeOffset CompletedAt { get; set; } = DateTimeOffset.Now;
    public string Method { get; set; } = "";
    public int PhotoCount { get; set; }
    public int AlignedPhotoCount { get; set; }
    public int RejectedPairCount { get; set; }
    public int SparsePointCount { get; set; }
    public double MeanResidualPx { get; set; }
    public double CoverageRatio { get; set; }
    public string ReportText { get; set; } = "";
}

public sealed class DroneSparsePoint
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public byte R { get; set; } = 200;
    public byte G { get; set; } = 200;
    public byte B { get; set; } = 220;
    public int TrackLength { get; set; }
}
