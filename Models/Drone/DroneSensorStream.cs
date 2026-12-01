using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Drone;

/// <summary>Próbka strumienia sensora pomocniczego (lux / AQ) — nie kalibracja kamery ani LiDAR.</summary>
public sealed class DroneSensorSample
{
    public DateTimeOffset? Time { get; set; }
    public double? LatitudeDeg { get; set; }
    public double? LongitudeDeg { get; set; }
    public double? AltitudeM { get; set; }
    /// <summary>Lokalne ENU / mapa (opcjonalnie po projekcji).</summary>
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? Z { get; set; }

    public double? Lux { get; set; }
    public double? IrradianceWm2 { get; set; }
    public double? Pm25 { get; set; }
    public double? Pm10 { get; set; }
    public double? No2 { get; set; }
    public double? O3 { get; set; }
    public double? Co2 { get; set; }
    public double? So2 { get; set; }
    public double? Voc { get; set; }
    public double? TemperatureC { get; set; }
    public double? HumidityPct { get; set; }
    public string? Source { get; set; }
    public string? Notes { get; set; }
}

public sealed class DroneSensorStream
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; set; } = "";
    public DroneAuxiliarySensorKind Kind { get; set; } = DroneAuxiliarySensorKind.Unknown;
    public string SourcePath { get; set; } = "";
    public List<DroneSensorSample> Samples { get; set; } = new();
}

public sealed class DroneSensorStreamAnalysis
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public int SampleCount { get; set; }
    public int GeotaggedCount { get; set; }

    public double? LuxMin { get; set; }
    public double? LuxMax { get; set; }
    public double? LuxMean { get; set; }

    public double? Pm25Min { get; set; }
    public double? Pm25Max { get; set; }
    public double? Pm25Mean { get; set; }
    public int Pm25Exceedances { get; set; }

    public double? Pm10Min { get; set; }
    public double? Pm10Max { get; set; }
    public double? Pm10Mean { get; set; }
    public int Pm10Exceedances { get; set; }

    public double? No2Mean { get; set; }
    public double? Co2Mean { get; set; }
    public double? IrradianceMean { get; set; }

    /// <summary>Progi użyte przy exceedance (PM2.5 / PM10 µg/m³).</summary>
    public double Pm25Threshold { get; set; } = 25;
    public double Pm10Threshold { get; set; } = 50;

    public List<(double X, double Y, double Value, string Metric)> Hotspots { get; set; } = new();
}
