using System;
using System.Collections.Generic;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Models.Drone;

/// <summary>Wynik produktów gęstych: chmura dense + DSM/DTM + ortofoto.</summary>
public sealed class DroneDenseProductResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public int DensePointCount { get; set; }
    public int GroundPointCount { get; set; }
    public double CellSizeM { get; set; }
    public DenseQualityTier Quality { get; set; } = DenseQualityTier.Medium;
    public string QualityLabel { get; set; } = "Medium";
    public PointCloudBuffer? DenseCloud { get; set; }
    public HeightGrid? Dsm { get; set; }
    public HeightGrid? Dtm { get; set; }
    public DroneOrthoImage? Ortho { get; set; }
    public DroneOrthoImage? VegetationOrtho { get; set; }
    public int VegetationSampleCount { get; set; }
    public int VegetationPixelCount { get; set; }
    public string VegetationSummary { get; set; } = "";
    public double OrthoPixelSizeM { get; set; }
    public string OrthoLevelLabel { get; set; } = "";
    public bool OrthoRamLimited { get; set; }
}

public sealed class DroneOrthoImage
{
    public int Width { get; set; }
    public int Height { get; set; }
    public double OriginX { get; set; }
    public double OriginY { get; set; }
    public double PixelSizeX { get; set; }
    public double PixelSizeY { get; set; }
    /// <summary>RGBA row-major, długość Width*Height*4.</summary>
    public byte[] Rgba { get; set; } = [];
    public string Source { get; set; } = "";

    public double MaxX => OriginX + Width * PixelSizeX;
    public double MaxY => OriginY + Height * Math.Abs(PixelSizeY);
}

public sealed class DroneProductPaths
{
    public string? DenseLasPath { get; set; }
    public string? DenseLazPath { get; set; }
    public string? DsmPath { get; set; }
    public string? DtmPath { get; set; }
    public string? OrthoPath { get; set; }
    public string? OrthoWorldPath { get; set; }
    public List<string> Written { get; set; } = new();
}
