using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeoAPP.Models.PointCloud;
using SkiaSharp;

namespace GeoAPP.Services.PointCloud;

/// <summary>Szuka zdjęć obok pliku skanu. Nie zbiera całego folderu z wieloma stanowiskami.</summary>
public static class ScanPhotoDiscovery
{
    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".webp", ".tif", ".tiff"
    };

    public static ScanPhotoAttachment Discover(string? scanPath, string? scanName = null)
    {
        string name = scanName ?? (string.IsNullOrWhiteSpace(scanPath)
            ? ""
            : Path.GetFileNameWithoutExtension(scanPath));
        var attachment = ScanPhotoAttachment.Empty(scanPath ?? "", name);
        if (string.IsNullOrWhiteSpace(scanPath) || !File.Exists(scanPath) && !Directory.Exists(Path.GetDirectoryName(scanPath) ?? ""))
            return attachment;

        string? dir = Path.GetDirectoryName(scanPath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return attachment;

        var found = new List<string>();
        AddIfImage(found, Path.Combine(dir, name + ".jpg"));
        AddIfImage(found, Path.Combine(dir, name + ".jpeg"));
        AddIfImage(found, Path.Combine(dir, name + ".png"));
        AddIfImage(found, Path.Combine(dir, name + "_360.jpg"));
        AddIfImage(found, Path.Combine(dir, name + "_360.png"));
        AddIfImage(found, Path.Combine(dir, name + "_pano.jpg"));
        AddIfImage(found, Path.Combine(dir, name + ".fls.grey.jpg"));

        foreach (string sub in new[] { name, name + "_photos", name + "_foto", "photos", "foto", "Panorama", "panorama" })
        {
            string folder = Path.Combine(dir, sub);
            if (!Directory.Exists(folder)) continue;
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                if (ImageExt.Contains(Path.GetExtension(file)))
                    found.Add(file);
            }
        }

        // Same-folder images whose stem starts with the scan name (Scan051_1.jpg …).
        foreach (string file in Directory.EnumerateFiles(dir))
        {
            if (!ImageExt.Contains(Path.GetExtension(file))) continue;
            string stem = Path.GetFileNameWithoutExtension(file);
            if (stem.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
                !found.Contains(file, StringComparer.OrdinalIgnoreCase))
                found.Add(file);
        }

        found = found
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        attachment.PhotoPaths.AddRange(found);
        string? pano = found.FirstOrDefault(IsLikelyEquirectangular);
        if (pano is null && found.Count == 1 && IsLikelyEquirectangular(found[0]))
            pano = found[0];
        attachment.Panorama360Path = pano;
        return attachment;
    }

    public static bool IsImagePath(string path) =>
        ImageExt.Contains(Path.GetExtension(path));

    public static bool IsLikelyEquirectangular(string path)
    {
        try
        {
            using var codec = SKCodec.Create(path);
            if (codec is null) return false;
            int w = codec.Info.Width, h = codec.Info.Height;
            return h > 0 && w >= (int)(h * 1.8);
        }
        catch
        {
            return false;
        }
    }

    private static void AddIfImage(List<string> found, string path)
    {
        if (File.Exists(path) && ImageExt.Contains(Path.GetExtension(path)))
            found.Add(path);
    }
}
