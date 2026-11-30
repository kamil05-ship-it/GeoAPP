using System;

namespace GeoAPP.Models.Drone;

/// <summary>Metadane pojedynczego zdjęcia nalotu (ścieżka + EXIF/GNSS).</summary>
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
    public DateTimeOffset? CapturedAt { get; set; }
    public int Orientation { get; set; } = 1;
    public bool HasExif { get; set; }
    public bool HasGnss { get; set; }
    public double? LatitudeDeg { get; set; }
    public double? LongitudeDeg { get; set; }
    public double? AltitudeM { get; set; }
    public string? GnssSource { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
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
}
