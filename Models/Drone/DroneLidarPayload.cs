using System;
using System.Collections.Generic;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Models.Drone;

/// <summary>
/// Produkt payloadu skanera / LiDAR montowanego na dronie.
/// Osobny model od presetów kalibracji kamery i od sesji TLS/MLS w module Skanery.
/// </summary>
public sealed class DroneLidarPayloadPreset
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Vendor { get; init; } = "";
    public IReadOnlyList<string> MatchTokens { get; init; } = Array.Empty<string>();
    public string Notes { get; init; } = "";
    /// <summary>Czy payload ma także kamerę RGB mapping (osobny preset kamery).</summary>
    public bool HasRgbMappingCamera { get; init; }
    public string? RelatedRgbCameraPresetId { get; init; }
}

public sealed class DroneLidarProductResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public string? PayloadPresetId { get; set; }
    public string? PayloadPresetName { get; set; }
    public int PointCount { get; set; }
    public int GroundPointCount { get; set; }
    public double CellSizeM { get; set; }
    public PointCloudBuffer? Cloud { get; set; }
    public HeightGrid? Dsm { get; set; }
    public HeightGrid? Dtm { get; set; }
    public SurfaceModel? Tin { get; set; }
    public DroneMeshResult? Mesh { get; set; }
    /// <summary>Zawsze true dla tej ścieżki — nie mylić z TLS/MLS scanner module.</summary>
    public bool IsDroneMountedPayload { get; set; } = true;
}
