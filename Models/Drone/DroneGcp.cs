using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Drone;

/// <summary>Punkt kontrolny / check point nalotu (współrzędne projektu + pomiary na zdjęciach).</summary>
public sealed class DroneGcp
{
    public string Id { get; set; } = "";
    /// <summary>Współrzędne w układzie projektu / geodezyjnym (cel transformacji).</summary>
    public double GeoX { get; set; }
    public double GeoY { get; set; }
    public double GeoZ { get; set; }
    /// <summary>Szerokość z CSV geograficznego, zanim GCP trafi do ENU zdjęć.</summary>
    public double? LatitudeDeg { get; set; }
    /// <summary>Długość z CSV geograficznego, zanim GCP trafi do ENU zdjęć.</summary>
    public double? LongitudeDeg { get; set; }
    /// <summary>Lokalne XYZ w układzie wyrównania (ENU / SfM) — z triangulacji lub importu.</summary>
    public double? LocalX { get; set; }
    public double? LocalY { get; set; }
    public double? LocalZ { get; set; }
    public double Weight { get; set; } = 1.0;
    /// <summary>true = check point (nie wchodzi do Umeyama, tylko raport Δ).</summary>
    public bool IsCheckPoint { get; set; }
    public string Note { get; set; } = "";
    public List<DroneGcpObservation> Observations { get; set; } = new();
}

/// <summary>Pomiar GCP na zdjęciu (piksele u,v; początek w lewym-górnym rogu).</summary>
public sealed class DroneGcpObservation
{
    public string PhotoId { get; set; } = "";
    public string FileName { get; set; } = "";
    public double U { get; set; }
    public double V { get; set; }
    public DateTimeOffset MeasuredAt { get; set; } = DateTimeOffset.Now;
}

/// <summary>Wynik georeferencji GCP (bundle + Umeyama + check points).</summary>
public sealed class DroneGcpBundleResult
{
    public bool Success { get; set; }
    public string ReportText { get; set; } = "";
    public string Summary { get; set; } = "";
    public int ControlCount { get; set; }
    public int CheckCount { get; set; }
    public int TriangulatedCount { get; set; }
    public double ControlRmseM { get; set; }
    public double CheckRmseM { get; set; }
    public double MaxCheckDeltaM { get; set; }
    public List<DroneGcpResidual> Residuals { get; set; } = new();
    public List<DroneCameraPose> TransformedCameras { get; set; } = new();
    public List<DroneSparsePoint> TransformedSparse { get; set; } = new();
    public Models.PointCloud.SimilarityTransform3D Transform { get; set; }
        = Models.PointCloud.SimilarityTransform3D.Identity;
}

public sealed class DroneGcpResidual
{
    public string Id { get; set; } = "";
    public bool IsCheckPoint { get; set; }
    public double DeltaX { get; set; }
    public double DeltaY { get; set; }
    public double DeltaZ { get; set; }
    public double Delta3D { get; set; }
    public int ObservationCount { get; set; }
}
