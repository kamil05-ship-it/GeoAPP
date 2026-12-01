using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Drone;

/// <summary>Kanał spektralny kamery MS (nie skaner LiDAR).</summary>
public enum DroneSpectralBandKind
{
    Unknown = 0,
    Blue = 1,
    Green = 2,
    Red = 3,
    RedEdge = 4,
    Nir = 5,
    Panchromatic = 6,
    Lwir = 7,
    Coastal = 8
}

/// <summary>Definicja pasma w katalogu kamery MS.</summary>
public sealed class DroneSpectralBandDef
{
    public DroneSpectralBandKind Kind { get; init; }
    public string Label { get; init; } = "";
    /// <summary>Środek pasma [nm], opcjonalnie.</summary>
    public double? CenterNm { get; init; }
    /// <summary>Szerokość FWHM [nm], opcjonalnie.</summary>
    public double? WidthNm { get; init; }
}

/// <summary>Przypisanie zdjęcia / rastra do kanału MS.</summary>
public sealed class DroneMsChannelAssignment
{
    public string PhotoId { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public DroneSpectralBandKind Band { get; set; } = DroneSpectralBandKind.Unknown;
    public string BandLabel { get; set; } = "";
    public string DetectionSource { get; set; } = "";
    public double Confidence { get; set; }
}

/// <summary>Stos pasm (współrzędne pikseli znormalizowane 0…1 reflectance / DN).</summary>
public sealed class DroneMsBandStack
{
    public int Width { get; init; }
    public int Height { get; init; }
    public Dictionary<DroneSpectralBandKind, float[]> Bands { get; init; } = new();
    public string Source { get; init; } = "";
}

public enum DroneMsIndexKind
{
    Ndvi = 0,
    Ndre = 1,
    Gndvi = 2,
    Savi = 3,
    Osavi = 4,
    Evi = 5,
    SimpleRatio = 6
}

/// <summary>Wynik indeksu wegetacyjnego (siatka float + statystyki).</summary>
public sealed class DroneMsIndexResult
{
    public bool Success { get; set; }
    public DroneMsIndexKind Index { get; set; }
    public string IndexName { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public float[]? Values { get; set; }
    public bool[]? Valid { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
    public double Mean { get; set; }
    public int ValidCount { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
}
