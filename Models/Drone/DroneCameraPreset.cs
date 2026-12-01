using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Drone;

/// <summary>
/// Preset kalibracji kamery fotogrametrycznej / multispektralnej (nie skaner LiDAR).
/// Skanery mają osobny model — nie mieszać z tym typem.
/// </summary>
public sealed class DroneCameraPreset
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Vendor { get; init; } = "";
    public DroneImagingKind ImagingKind { get; init; } = DroneImagingKind.Rgb;
    public IReadOnlyList<string> MatchTokens { get; init; } = Array.Empty<string>();

    /// <summary>Ogniskowa [mm].</summary>
    public double? FocalLengthMm { get; init; }
    /// <summary>Equiv. 35 mm (opcjonalnie).</summary>
    public double? FocalLength35mm { get; init; }
    /// <summary>Szerokość sensora [mm].</summary>
    public double? SensorWidthMm { get; init; }
    /// <summary>Wysokość sensora [mm].</summary>
    public double? SensorHeightMm { get; init; }
    /// <summary>Pitch piksela [µm].</summary>
    public double? PixelPitchUm { get; init; }
    public int? DefaultWidthPx { get; init; }
    public int? DefaultHeightPx { get; init; }

    /// <summary>Domyślny principal point: offset od środka obrazu w pikselach (zwykle 0).</summary>
    public double PrincipalPointOffsetXPx { get; init; }
    public double PrincipalPointOffsetYPx { get; init; }

    public DroneDistortionModel DistortionModel { get; init; } = DroneDistortionModel.BrownConrady;
    /// <summary>Stuby dystorsji (jeśli znane z literatury / fabryki); null = nieznane, do refine.</summary>
    public double? K1 { get; init; }
    public double? K2 { get; init; }
    public double? K3 { get; init; }
    public double? P1 { get; init; }
    public double? P2 { get; init; }

    public bool RollingShutter { get; init; }
    public double? RollingShutterReadoutMs { get; init; }

    /// <summary>Domyślna wysokość AGL [m] do szybkiego GSD (opcjonalnie).</summary>
    public double? DefaultFlightAltitudeM { get; init; }
    /// <summary>Opis pasm dla kamer multispektralnych.</summary>
    public string? BandSummary { get; init; }
    /// <summary>Ustrukturyzowane pasma MS (opcjonalnie; wykrywane też z BandSummary).</summary>
    public IReadOnlyList<DroneSpectralBandDef> SpectralBands { get; init; } = Array.Empty<DroneSpectralBandDef>();
    public string Notes { get; init; } = "";

    public string SummaryLabel
    {
        get
        {
            var fl = FocalLengthMm is double f ? $"{f:0.##} mm" : "? mm";
            var sw = SensorWidthMm is double w ? $"{w:0.##}×{SensorHeightMm:0.##} mm" : "?×? mm";
            var kind = ImagingKind switch
            {
                DroneImagingKind.Multispectral => "MS",
                DroneImagingKind.Thermal => "IR",
                _ => "RGB"
            };
            return $"{DisplayName} [{kind}] · f={fl} · sensor {sw}";
        }
    }
}

public enum DroneImagingKind
{
    Rgb = 0,
    Multispectral = 1,
    Thermal = 2
}

public enum DroneDistortionModel
{
    None = 0,
    BrownConrady = 1,
    Fisheye = 2
}

/// <summary>
/// Wykryty sensor pomocniczy (jakość powietrza itd.) — osobno od kalibracji kamery.
/// Nie jest to preset skanera LiDAR.
/// </summary>
public sealed class DroneAuxiliarySensorHit
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public DroneAuxiliarySensorKind Kind { get; init; }
    public string Source { get; init; } = "";
    public string? Detail { get; init; }
}

public enum DroneAuxiliarySensorKind
{
    Unknown = 0,
    AirQuality = 1,
    MultispectralPayload = 2,
    ThermalPayload = 3,
    LightIntensity = 4,
    /// <summary>Wykryty payload LiDAR na dronie — osobny katalog/preset od kamery i TLS/MLS.</summary>
    LidarPayload = 5
}

/// <summary>
/// Wykryty płatowiec Enterprise / Matrice z EXIF/XMP — nie jest presetem kalibracji kamery ani skanera.
/// </summary>
public sealed class DroneAircraftHit
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Family { get; init; } = "";
    public string Source { get; init; } = "";
    public IReadOnlyList<string> MatchTokens { get; init; } = Array.Empty<string>();
}
