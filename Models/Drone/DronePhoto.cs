using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Drone;

/// <summary>Metadane pojedynczego zdjęcia nalotu (ścieżka + EXIF/GNSS + kalibracja kamery).</summary>
public sealed class DronePhoto
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public int WidthPx { get; set; }
    public int HeightPx { get; set; }
    public double? FocalLengthMm { get; set; }
    public double? FocalLength35mm { get; set; }
    public double? SensorWidthMm { get; set; }
    public double? SensorHeightMm { get; set; }
    public double? PixelPitchUm { get; set; }
    public double? PrincipalPointXPx { get; set; }
    public double? PrincipalPointYPx { get; set; }
    public DroneDistortionModel DistortionModel { get; set; } = DroneDistortionModel.BrownConrady;
    public double? DistortionK1 { get; set; }
    public double? DistortionK2 { get; set; }
    public double? DistortionK3 { get; set; }
    public double? DistortionP1 { get; set; }
    public double? DistortionP2 { get; set; }
    public bool? RollingShutter { get; set; }
    public double? RollingShutterReadoutMs { get; set; }

    public DateTimeOffset? CapturedAt { get; set; }
    public int Orientation { get; set; } = 1;
    public bool HasExif { get; set; }
    public bool HasGnss { get; set; }
    public double? LatitudeDeg { get; set; }
    public double? LongitudeDeg { get; set; }
    public double? AltitudeM { get; set; }
    /// <summary>Wysokość względna AGL z XMP, gdy jest w pliku.</summary>
    public double? RelativeAltitudeM { get; set; }
    /// <summary>Yaw gimbala w stopniach, 0 = północ, dodatni zgodnie z ruchem wskazówek.</summary>
    public double? GimbalYawDeg { get; set; }
    public double? GimbalPitchDeg { get; set; }
    public double? GimbalRollDeg { get; set; }
    public double? FlightYawDeg { get; set; }
    public string? GnssSource { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public string? LensModel { get; set; }
    public string? XmpCameraModel { get; set; }

    /// <summary>
    /// Model płatowca z XMP drone-dji:DroneModel (np. Matrice 300 RTK) — osobno od kalibracji kamery.
    /// </summary>
    public string? AircraftModel { get; set; }

    /// <summary>Id rozpoznanego presetu kalibracji (katalog kamer), null jeśli nieznany.</summary>
    public string? CameraPresetId { get; set; }
    public string? CameraPresetName { get; set; }
    /// <summary>Pola zdjęcia, z których rozpoznano preset, np. EXIF Make=DJI, Model=FC300S.</summary>
    public string? CameraPresetSource { get; set; }
    public DroneImagingKind ImagingKind { get; set; } = DroneImagingKind.Rgb;
    /// <summary>true gdy kalibracja pochodzi z presetu (nie tylko z surowego EXIF).</summary>
    public bool CalibrationFromPreset { get; set; }
    /// <summary>Użytkownik nadpisał kalibrację ręcznie — nie nadpisuj przy re-detekcji.</summary>
    public bool CalibrationManuallyOverridden { get; set; }
    public string? BandSummary { get; set; }
    /// <summary>Wykryty kanał MS dla tego pliku (np. NIR z nazwy *_NIR.tif).</summary>
    public DroneSpectralBandKind DetectedBand { get; set; } = DroneSpectralBandKind.Unknown;
    public string? DetectedBandLabel { get; set; }

    /// <summary>Wykryte sensory pomocnicze (AQ / lux / MS payload) — osobno od sesji TLS/MLS.</summary>
    public List<DroneAuxiliarySensorHit> AuxiliarySensors { get; set; } = new();

    public bool Rejected { get; set; }
    public string StatusNotes { get; set; } = "";

    public string StatusLabel
    {
        get
        {
            if (Rejected) return "Odrzucone";
            if (HasExif && HasGnss) return "EXIF+GNSS";
            if (HasExif) return "EXIF (bez GNSS)";
            if (HasGnss) return "GNSS (bez EXIF)";
            return "Brak metadanych";
        }
    }

    public string CalibrationLabel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(CameraPresetName))
            {
                string src = CalibrationManuallyOverridden ? "ręcznie" :
                    CalibrationFromPreset ? "preset" : "EXIF+preset";
                return $"{CameraPresetName} ({src})";
            }
            if (FocalLengthMm is double f && SensorWidthMm is double sw)
                return $"f={f:0.##} mm · sensor {sw:0.##} mm (EXIF)";
            if (FocalLengthMm is double fOnly)
                return $"f={fOnly:0.##} mm (EXIF)";
            return "brak kalibracji";
        }
    }
}
