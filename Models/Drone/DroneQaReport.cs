using System;
using System.Collections.Generic;
using GeoAPP.Models.Analysis;

namespace GeoAPP.Models.Drone;

public sealed class DroneQaReport
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public double MeanGsdCm { get; set; }
    public double MedianOverlapPct { get; set; }
    public double CoverageRatio { get; set; }
    public double GcpControlRmseM { get; set; }
    public double GcpCheckRmseM { get; set; }
    public double DsmControlRmseM { get; set; }
    public int FootprintCount { get; set; }
    public HeightGrid? CoverageMap { get; set; }
    public HeightGrid? GsdMap { get; set; }
    public HeightGrid? OverlapMap { get; set; }
    public List<DronePhotoFootprint> Footprints { get; set; } = new();
    public List<DroneGcpResidual> GcpResiduals { get; set; } = new();
    public List<(string Id, double DeltaH)> DsmControlDeltas { get; set; } = new();
}

public sealed class DronePhotoFootprint
{
    public string PhotoId { get; set; } = "";
    public string FileName { get; set; } = "";
    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public double CenterZ { get; set; }
    /// <summary>4 narożniki footprintu na poziomie gruntu (ENU/projekt).</summary>
    public List<DroneFootprintCorner> Corners { get; set; } = new();
    public double GsdCm { get; set; }
    public double GroundZ { get; set; }
}

public sealed class DroneFootprintCorner
{
    public double X { get; set; }
    public double Y { get; set; }
    public DroneFootprintCorner() { }
    public DroneFootprintCorner(double x, double y) { X = x; Y = y; }
}

public sealed class DroneFlightPlan
{
    public string Name { get; set; } = "Plan lotu";
    public double OriginX { get; set; }
    public double OriginY { get; set; }
    public double WidthM { get; set; }
    public double HeightM { get; set; }
    public double AltitudeAglM { get; set; } = 80;
    public double SideOverlapPct { get; set; } = 70;
    public double FrontOverlapPct { get; set; } = 80;
    public double GsdCm { get; set; }
    public int Rows { get; set; }
    public int Cols { get; set; }
    public List<(double X, double Y, double Z, double YawRad)> Waypoints { get; set; } = new();
    public string Summary { get; set; } = "";
}

public sealed class DroneMeshResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public int VertexCount { get; set; }
    public int TriangleCount { get; set; }
    public List<(double X, double Y, double Z)> Vertices { get; set; } = new();
    public List<(int A, int B, int C)> Triangles { get; set; } = new();
    /// <summary>OBJ path when exported.</summary>
    public string? ObjPath { get; set; }
}
