using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Models.PointCloud;

/// <summary>Zdjęcia powiązane ze skanem: panorama 360° i/lub zestaw 6–7 ujęć.</summary>
public sealed class ScanPhotoAttachment
{
    public string ScanPath { get; init; } = "";
    public string ScanName { get; init; } = "";
    public List<string> PhotoPaths { get; init; } = [];
    public string? Panorama360Path { get; set; }
    public bool AttachedByUser { get; set; }
    public bool StitchedFromPanorama { get; set; }

    public bool HasPhotos =>
        PhotoPaths.Count > 0 || !string.IsNullOrWhiteSpace(Panorama360Path);

    public bool HasPanorama360 => !string.IsNullOrWhiteSpace(Panorama360Path);

    public string Summary
    {
        get
        {
            if (!HasPhotos)
                return "Skan bez zdjęć — można dołączyć zdjęcie 360°.";
            if (HasPanorama360 && StitchedFromPanorama)
                return $"Skan ma zdjęcie 360° złożone z {PhotoPaths.Count} ujęć: {System.IO.Path.GetFileName(Panorama360Path)}.";
            if (HasPanorama360 && AttachedByUser)
                return $"Dołączono zdjęcie 360°: {System.IO.Path.GetFileName(Panorama360Path)}.";
            if (HasPanorama360)
                return $"Skan ma zdjęcie 360°: {System.IO.Path.GetFileName(Panorama360Path)}.";
            return $"Skan ma {PhotoPaths.Count} zdjęć.";
        }
    }

    public static ScanPhotoAttachment Empty(string scanPath = "", string scanName = "") => new()
    {
        ScanPath = scanPath,
        ScanName = scanName
    };

    public ScanPhotoAttachment WithPhotos(IEnumerable<string> photos) => new()
    {
        ScanPath = ScanPath,
        ScanName = ScanName,
        PhotoPaths = photos.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        Panorama360Path = Panorama360Path,
        AttachedByUser = AttachedByUser,
        StitchedFromPanorama = StitchedFromPanorama
    };
}
