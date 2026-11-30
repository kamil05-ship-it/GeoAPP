using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>Import katalogu / listy zdjęć JPG/TIFF/PNG z odczytem EXIF/GNSS.</summary>
public static class DronePhotoImporter
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".tif", ".tiff", ".png"
    };

    public static IReadOnlyList<string> CollectImagePaths(IEnumerable<string> pathsOrDirs)
    {
        var files = new List<string>();
        foreach (string path in pathsOrDirs)
        {
            if (Directory.Exists(path))
            {
                files.AddRange(Directory.EnumerateFiles(path, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(f => Extensions.Contains(Path.GetExtension(f))));
            }
            else if (File.Exists(path) && Extensions.Contains(Path.GetExtension(path)))
            {
                files.Add(path);
            }
        }

        return files
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static async Task<List<DronePhoto>> ImportAsync(
        IEnumerable<string> pathsOrDirs,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        var paths = CollectImagePaths(pathsOrDirs);
        var photos = new List<DronePhoto>(paths.Count);
        for (int i = 0; i < paths.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            string path = paths[i];
            PointCloudProgress.Report(progress,
                $"EXIF/GNSS: {Path.GetFileName(path)} ({i + 1}/{paths.Count})",
                (i + 0.5) / Math.Max(1, paths.Count),
                "import");

            DronePhoto photo = await Task.Run(() => ExifGnssReader.Read(path), ct).ConfigureAwait(false);
            photos.Add(photo);
        }

        PointCloudProgress.Report(progress,
            $"Zaimportowano {photos.Count} zdjęć (EXIF={photos.Count(p => p.HasExif)}, GNSS={photos.Count(p => p.HasGnss)})",
            1.0, "import");
        return photos;
    }
}
