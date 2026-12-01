using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Drone;

/// <summary>Panel kalibracyjny (reflectance targets) — radiometria MS/RGB, nie dystorsja kamery.</summary>
public sealed class DroneCalibrationPanelPatch
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public DroneSpectralBandKind Band { get; set; } = DroneSpectralBandKind.Unknown;
    /// <summary>Znana reflektancja panelu 0…1.</summary>
    public double KnownReflectance { get; set; }
    /// <summary>Zmierzona wartość DN / średnia z ROI.</summary>
    public double MeasuredDn { get; set; }
    public double? RoiCenterU { get; set; }
    public double? RoiCenterV { get; set; }
    public double? RoiRadiusPx { get; set; }
}

/// <summary>Odczyt sensora światła / sunshine sensor w chwili ekspozycji.</summary>
public sealed class DroneLightSensorReading
{
    public DateTimeOffset? Time { get; set; }
    public double? Lux { get; set; }
    public double? IrradianceWm2 { get; set; }
    /// <summary>Irradiancja per-band (opcjonalnie).</summary>
    public Dictionary<DroneSpectralBandKind, double> BandIrradiance { get; set; } = new();
    public string Source { get; set; } = "";
}

/// <summary>Wynik kalibracji radiometrycznej kamery względem panelu / lux / obu.</summary>
public sealed class DroneRadiometricCalibrationResult
{
    public bool Success { get; set; }
    public string Mode { get; set; } = "";
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    /// <summary>Gain per band: reflectance ≈ DN * gain (po normalizacji irradiancji).</summary>
    public Dictionary<DroneSpectralBandKind, double> BandGains { get; set; } = new();
    public double? GlobalIrradianceScale { get; set; }
    public int PanelPatchCount { get; set; }
    public bool UsedLightSensor { get; set; }
    public bool UsedCalibrationPanel { get; set; }
}
