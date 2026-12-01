using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Kalibracja radiometryczna kamery względem sensora światła i/lub panelu refleksyjnego.
/// Uzupełnia preset geometryczny kamery — nie zastępuje Brown–Conrady.
/// </summary>
public static class DroneRadiometricCalibrationService
{
    public static DroneRadiometricCalibrationResult CalibrateFromPanel(
        IReadOnlyList<DroneCalibrationPanelPatch> patches)
    {
        var gains = new Dictionary<DroneSpectralBandKind, double>();
        var used = new List<string>();
        foreach (var g in patches.Where(p => p.MeasuredDn > 1e-6 && p.KnownReflectance > 0)
                     .GroupBy(p => p.Band == DroneSpectralBandKind.Unknown
                         ? DroneSpectralBandKind.Panchromatic
                         : p.Band))
        {
            double gain = g.Average(p => p.KnownReflectance / p.MeasuredDn);
            gains[g.Key] = gain;
            used.Add($"{g.Key}: gain={gain:F4} (n={g.Count()})");
        }

        bool ok = gains.Count > 0;
        var sb = new StringBuilder();
        sb.AppendLine("Radiometric calibration — panel only");
        foreach (string u in used) sb.AppendLine(u);
        return new DroneRadiometricCalibrationResult
        {
            Success = ok,
            Mode = "panel",
            UsedCalibrationPanel = true,
            UsedLightSensor = false,
            PanelPatchCount = patches.Count,
            BandGains = gains,
            Summary = ok
                ? $"Panel: {gains.Count} pasm · " + string.Join(", ",
                    gains.Select(kv => $"{kv.Key}×{kv.Value:F3}"))
                : "Panel: brak poprawnych ROI (DN/reflectance).",
            ReportText = sb.ToString()
        };
    }

    public static DroneRadiometricCalibrationResult CalibrateFromLightSensor(
        DroneLightSensorReading reading,
        double referenceIrradianceWm2 = 1000.0)
    {
        double? scale = null;
        if (reading.IrradianceWm2 is double irr && irr > 1e-3)
            scale = referenceIrradianceWm2 / irr;
        else if (reading.Lux is double lux && lux > 1)
            scale = 100_000.0 / lux; // umowna normalizacja do ~100 klux

        var gains = new Dictionary<DroneSpectralBandKind, double>();
        if (reading.BandIrradiance.Count > 0 && scale is double s0)
        {
            foreach (var kv in reading.BandIrradiance)
            {
                if (kv.Value > 1e-6)
                    gains[kv.Key] = s0 * (referenceIrradianceWm2 / Math.Max(kv.Value, 1e-6)) / referenceIrradianceWm2;
            }
        }

        bool ok = scale is not null;
        var sb = new StringBuilder();
        sb.AppendLine("Radiometric calibration — light / sunshine sensor");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"lux={reading.Lux} irradiance={reading.IrradianceWm2} → scale={scale}");
        return new DroneRadiometricCalibrationResult
        {
            Success = ok,
            Mode = "light-sensor",
            UsedLightSensor = true,
            UsedCalibrationPanel = false,
            GlobalIrradianceScale = scale,
            BandGains = gains,
            Summary = ok
                ? $"Lux/irradiance scale={scale:F3}"
                : "Brak odczytu lux/irradiance.",
            ReportText = sb.ToString()
        };
    }

    /// <summary>
    /// Workflow łączony: panel daje gain DN→ρ, sensor światła normalizuje irradiancję.
    /// reflectance ≈ DN * bandGain * irradianceScale
    /// </summary>
    public static DroneRadiometricCalibrationResult CalibrateCombined(
        IReadOnlyList<DroneCalibrationPanelPatch> patches,
        DroneLightSensorReading? light,
        double referenceIrradianceWm2 = 1000.0)
    {
        var panel = CalibrateFromPanel(patches);
        var lightPart = light is null
            ? null
            : CalibrateFromLightSensor(light, referenceIrradianceWm2);

        double scale = lightPart?.GlobalIrradianceScale ?? 1.0;
        var gains = new Dictionary<DroneSpectralBandKind, double>();
        foreach (var kv in panel.BandGains)
            gains[kv.Key] = kv.Value * scale;

        // Jeśli panel nie dał pasm, a light ma BandIrradiance — użyj ich
        if (gains.Count == 0 && lightPart is { BandGains.Count: > 0 })
        {
            foreach (var kv in lightPart.BandGains)
                gains[kv.Key] = kv.Value;
        }

        bool ok = gains.Count > 0 || lightPart is { Success: true };
        var sb = new StringBuilder();
        sb.AppendLine("Radiometric calibration — combined panel + light sensor");
        sb.AppendLine(panel.ReportText.TrimEnd());
        if (lightPart is not null)
            sb.AppendLine(lightPart.ReportText.TrimEnd());
        sb.AppendLine(CultureInfo.InvariantCulture, $"combined irradianceScale={scale:F4}");
        foreach (var kv in gains)
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {kv.Key} → {kv.Value:F6}");

        return new DroneRadiometricCalibrationResult
        {
            Success = ok,
            Mode = "panel+light",
            UsedCalibrationPanel = panel.Success,
            UsedLightSensor = lightPart?.Success == true,
            PanelPatchCount = patches.Count,
            GlobalIrradianceScale = scale,
            BandGains = gains,
            Summary = ok
                ? $"Panel+lux: {gains.Count} pasm · scale={scale:F3}"
                : "Combined: brak danych panelu i sensora.",
            ReportText = sb.ToString()
        };
    }

    /// <summary>Aplikuje gainy do stosu MS (DN → przybliżona reflektancja).</summary>
    public static DroneMsBandStack ApplyGains(
        DroneMsBandStack stack,
        DroneRadiometricCalibrationResult calib)
    {
        if (!calib.Success || stack.Bands.Count == 0)
            return stack;

        double global = calib.GlobalIrradianceScale ?? 1.0;
        var outBands = new Dictionary<DroneSpectralBandKind, float[]>();
        foreach (var kv in stack.Bands)
        {
            double gain = calib.BandGains.TryGetValue(kv.Key, out double g) ? g : global;
            var src = kv.Value;
            var dst = new float[src.Length];
            for (int i = 0; i < src.Length; i++)
                dst[i] = (float)Math.Clamp(src[i] * gain, 0, 2);
            outBands[kv.Key] = dst;
        }

        return new DroneMsBandStack
        {
            Width = stack.Width,
            Height = stack.Height,
            Bands = outBands,
            Source = stack.Source + "+radiometric"
        };
    }

    public static (List<DroneCalibrationPanelPatch> Patches, DroneLightSensorReading Light)
        CreateSyntheticDemo()
    {
        var patches = new List<DroneCalibrationPanelPatch>
        {
            new() { Id = "p-dark", Label = "Dark", Band = DroneSpectralBandKind.Red, KnownReflectance = 0.10, MeasuredDn = 0.12 },
            new() { Id = "p-mid", Label = "Mid", Band = DroneSpectralBandKind.Red, KnownReflectance = 0.40, MeasuredDn = 0.38 },
            new() { Id = "p-nir", Label = "NIR mid", Band = DroneSpectralBandKind.Nir, KnownReflectance = 0.50, MeasuredDn = 0.47 },
            new() { Id = "p-re", Label = "RE mid", Band = DroneSpectralBandKind.RedEdge, KnownReflectance = 0.35, MeasuredDn = 0.33 },
            new() { Id = "p-g", Label = "Green mid", Band = DroneSpectralBandKind.Green, KnownReflectance = 0.30, MeasuredDn = 0.29 }
        };
        var light = new DroneLightSensorReading
        {
            Time = DateTimeOffset.UtcNow,
            Lux = 82_000,
            IrradianceWm2 = 860,
            Source = "synthetic-sunshine"
        };
        return (patches, light);
    }
}
