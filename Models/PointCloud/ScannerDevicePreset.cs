using System.Collections.Generic;

namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Preset urządzenia skanera 3D (TLS / MLS / ALS / handheld) — osobny od presetów kamer dronów.
/// Używany do auto-detekcji i rekomendacji LIO/SLAM.
/// </summary>
public sealed class ScannerDevicePreset
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string Vendor { get; init; }
    public required ScannerKind Kind { get; init; }
    public required IReadOnlyList<string> MatchTokens { get; init; }
    public LioMethodId RecommendedLio { get; init; } = LioMethodId.GeoAppHybrid;
    public SlamMethodId RecommendedSlam { get; init; } = SlamMethodId.PoseGraphBatch;
    public string Notes { get; init; } = "";
    /// <summary>Numeric FOV / range / rates when a confirmed profile exists. Other heads later.</summary>
    public ScannerSensorProfile? Sensor { get; init; }
}

/// <summary>Wynik detekcji skanera 3D (urządzenie + pewność + źródło).</summary>
public sealed class ScannerDeviceHit
{
    public required ScannerDevicePreset Preset { get; init; }
    public int Score { get; init; }
    public string Evidence { get; init; } = "";
    public ScannerKind InferredKind { get; init; }
}
