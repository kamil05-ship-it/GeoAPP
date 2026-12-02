using System.Collections.Generic;

namespace GeoAPP.Models.Drone;

/// <summary>Wynik raportu jakości map głębokości (wzorzec Metashape depth maps).</summary>
public sealed class DroneDepthQualityReport
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public int CameraCount { get; set; }
    public int SparseCount { get; set; }
    public double MeanDepthM { get; set; }
    public double MedianDepthM { get; set; }
    public double DepthStdM { get; set; }
    public double CoverageRatio { get; set; }
    public double MeanReprojErrorPx { get; set; }
    public int LowQualityCellCount { get; set; }
    public int GridCols { get; set; }
    public int GridRows { get; set; }
    /// <summary>Jakość 0–1 per komórka (row-major).</summary>
    public float[] QualityGrid { get; set; } = [];
}

/// <summary>Wynik wygładzenia szwów orto (seamline / feather).</summary>
public sealed class DroneOrthoSeamlineResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public DroneOrthoImage? Ortho { get; set; }
    public int FeatherRadiusPx { get; set; }
    public int SeamPixelCount { get; set; }
    public double MeanEdgeDelta { get; set; }
}

/// <summary>Pasek skali / baza między markerami (scale bar).</summary>
public sealed class DroneScaleBar
{
    public string Id { get; set; } = "";
    public string FromMarkerId { get; set; } = "";
    public string ToMarkerId { get; set; } = "";
    public double KnownLengthM { get; set; }
    public double MeasuredLengthM { get; set; }
    public double ResidualM => MeasuredLengthM - KnownLengthM;
    public double ResidualRatio => KnownLengthM > 1e-9 ? ResidualM / KnownLengthM : 0;
}

public sealed class DroneScaleBarReport
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public List<DroneScaleBar> Bars { get; set; } = new();
    public double RmseM { get; set; }
    public double MaxAbsResidualM { get; set; }
    public int MarkerCount { get; set; }
}

/// <summary>Stopniowa selekcja tie-pointów / kamer (gradual selection).</summary>
public sealed class DroneGradualSelectionResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public double ThresholdPx { get; set; }
    public int InputSparseCount { get; set; }
    public int KeptSparseCount { get; set; }
    public int RemovedSparseCount { get; set; }
    public int FlaggedCameraCount { get; set; }
    public List<DroneSparsePoint> KeptSparse { get; set; } = new();
    public List<string> FlaggedCameraIds { get; set; } = new();
    public List<string> RejectedPhotoIds { get; set; } = new();
}

/// <summary>Ocena jakości zdjęcia (blur / ekspozycja lite).</summary>
public sealed class DroneImageQualityItem
{
    public string PhotoId { get; set; } = "";
    public string FileName { get; set; } = "";
    public double SharpnessScore { get; set; }
    public double MeanLuma { get; set; }
    public bool IsBlurry { get; set; }
    public bool IsUnderexposed { get; set; }
    public bool IsOverexposed { get; set; }
    public bool RejectSuggested { get; set; }
    public string Note { get; set; } = "";
}

public sealed class DroneImageQualityReport
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public List<DroneImageQualityItem> Items { get; set; } = new();
    public int BlurryCount { get; set; }
    public int ExposureIssueCount { get; set; }
    public double MedianSharpness { get; set; }
}

/// <summary>Filtrowanie tie-pointów po liczbie obrazów (track length).</summary>
public sealed class DroneTiePointFilterResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public int MinTrackLength { get; set; }
    public int InputCount { get; set; }
    public int KeptCount { get; set; }
    public List<DroneSparsePoint> KeptSparse { get; set; } = new();
}

/// <summary>Raport survey-grade PDF/TXT Metashape-like.</summary>
public sealed class DroneSurveyReportResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public string? PdfPath { get; set; }
    public string? TxtPath { get; set; }
    public int PageCount { get; set; }
}
