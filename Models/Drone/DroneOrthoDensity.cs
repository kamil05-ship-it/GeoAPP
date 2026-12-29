using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Models.Drone;

/// <summary>
/// Poziom ostrości ortofoto. Rzeczywista jest blisko GSD zdjęcia.
/// </summary>
public enum DroneOrthoDensityLevel
{
    Niska = 0,
    Srednia = 1,
    Wysoka = 2,
    Rzeczywista = 3
}

public sealed class DroneOrthoPlan
{
    public DroneOrthoDensityLevel Requested { get; init; }
    public string RequestedLabel { get; init; } = "";
    public string BuiltLabel { get; init; } = "";
    public double PhotoGsdM { get; init; }
    public double RequestedPixelSizeM { get; init; }
    public double PixelSizeM { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public bool RamLimited { get; init; }
    public int DecodeMaxSide { get; init; }
    public long PixelBudget { get; init; }
}

public static class DroneOrthoDensity
{
    public static string Label(DroneOrthoDensityLevel level) => level switch
    {
        DroneOrthoDensityLevel.Niska => "niska",
        DroneOrthoDensityLevel.Wysoka => "wysoka",
        DroneOrthoDensityLevel.Rzeczywista => "rzeczywista",
        _ => "średnia"
    };

    public static DroneOrthoDensityLevel Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return DroneOrthoDensityLevel.Srednia;
        if (text.Equals("niska", StringComparison.OrdinalIgnoreCase)) return DroneOrthoDensityLevel.Niska;
        if (text.Equals("wysoka", StringComparison.OrdinalIgnoreCase)) return DroneOrthoDensityLevel.Wysoka;
        if (text.Equals("rzeczywista", StringComparison.OrdinalIgnoreCase))
            return DroneOrthoDensityLevel.Rzeczywista;
        return DroneOrthoDensityLevel.Srednia;
    }

    public static double PhotoGsdM(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto> photos,
        IReadOnlyList<DroneSparsePoint> sparse)
    {
        var photoById = photos
            .Where(p => !string.IsNullOrWhiteSpace(p.Id))
            .GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.First());
        var ground = sparse.Where(p => p.TrackLength >= 2).Select(p => p.Z).OrderBy(z => z).ToList();
        double groundZ = ground.Count == 0 ? 0 : ground[ground.Count / 2];
        var samples = new List<double>();
        foreach (var cam in cameras.Where(c => c.Aligned))
        {
            if (!photoById.TryGetValue(cam.PhotoId, out var photo)) continue;
            if (photo.FocalLengthMm is not > 1 || photo.SensorWidthMm is not > 1 || photo.WidthPx < 2)
                continue;
            double agl = cam.Z - groundZ;
            if (agl < 4 || agl > 500) continue;
            double gsd = agl * photo.SensorWidthMm.Value / photo.FocalLengthMm.Value / photo.WidthPx;
            if (gsd > 0.002 && gsd < 1.0) samples.Add(gsd);
        }
        if (samples.Count == 0) return 0.05;
        samples.Sort();
        return samples[samples.Count / 2];
    }

    public static long PixelBudget()
    {
        long avail = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (avail <= 0) avail = 4L << 30;
        long rgba = Math.Clamp(avail / 10, 192L << 20, 1024L << 20);
        return Math.Max(1_000_000, rgba / 4);
    }

    public static DroneOrthoPlan Plan(
        DroneOrthoDensityLevel level,
        double originX, double originY, double maxX, double maxY,
        double photoGsdM)
    {
        double gsd = Math.Clamp(photoGsdM, 0.005, 0.50);
        double requested = level switch
        {
            DroneOrthoDensityLevel.Niska => Math.Max(gsd * 32.0, 0.80),
            DroneOrthoDensityLevel.Wysoka => Math.Max(gsd * 3.0, 0.06),
            DroneOrthoDensityLevel.Rzeczywista => gsd,
            _ => Math.Max(gsd * 8.0, 0.20)
        };
        double spanX = Math.Max(requested * 8, maxX - originX);
        double spanY = Math.Max(requested * 8, maxY - originY);
        long budget = PixelBudget();
        double cell = requested;
        int width = Math.Max(8, (int)Math.Ceiling(spanX / cell));
        int height = Math.Max(8, (int)Math.Ceiling(spanY / cell));
        bool limited = false;
        while ((long)width * height > budget && cell < 8.0)
        {
            cell *= 1.12;
            width = Math.Max(8, (int)Math.Ceiling(spanX / cell));
            height = Math.Max(8, (int)Math.Ceiling(spanY / cell));
            limited = true;
        }

        string requestedLabel = Label(level);
        string builtLabel = limited
            ? $"{requestedLabel}, najgęstsza w RAM"
            : requestedLabel;
        int decode = (int)Math.Ceiling(6000 * gsd / Math.Max(cell, 1e-6));
        decode = Math.Clamp(decode, 800, 6000);
        return new DroneOrthoPlan
        {
            Requested = level,
            RequestedLabel = requestedLabel,
            BuiltLabel = builtLabel,
            PhotoGsdM = gsd,
            RequestedPixelSizeM = requested,
            PixelSizeM = cell,
            Width = width,
            Height = height,
            RamLimited = limited,
            DecodeMaxSide = decode,
            PixelBudget = budget
        };
    }
}
