using System;
using System.Globalization;
using System.IO;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

public static class WorldFileReader
{
    public static bool TryRead(string imagePath, int pixelWidth, int pixelHeight, out DrawingRasterUnderlay underlay)
    {
        underlay = new DrawingRasterUnderlay { FilePath = imagePath };
        string? world = FindWorldFile(imagePath);
        if (world is null) return false;

        string[] lines = File.ReadAllLines(world);
        if (lines.Length < 6) return false;
        if (!TryParse(lines[0], out double a) ||
            !TryParse(lines[1], out double d) ||
            !TryParse(lines[2], out double b) ||
            !TryParse(lines[3], out double e) ||
            !TryParse(lines[4], out double c) ||
            !TryParse(lines[5], out double f))
            return false;

        // X_geo = a*col + b*row + c ; Y_geo = d*col + e*row + f
        // For north-up: a≈pixelSizeY(east), e≈-pixelSizeX(north), b≈0,d≈0
        // Map convention X=north, Y=east → mapX = f + e*row (+...), mapY = c + a*col
        double y0 = c;
        double x0 = f;
        double y1 = c + a * (pixelWidth - 1) + b * (pixelHeight - 1);
        double x1 = f + d * (pixelWidth - 1) + e * (pixelHeight - 1);
        underlay.MinX = Math.Min(x0, x1);
        underlay.MaxX = Math.Max(x0, x1);
        underlay.MinY = Math.Min(y0, y1);
        underlay.MaxY = Math.Max(y0, y1);
        underlay.Enabled = true;
        return true;
    }

    private static string? FindWorldFile(string imagePath)
    {
        string dir = Path.GetDirectoryName(imagePath) ?? "";
        string name = Path.GetFileNameWithoutExtension(imagePath);
        string ext = Path.GetExtension(imagePath).TrimStart('.').ToLowerInvariant();
        string[] candidates = ext switch
        {
            "png" => [name + ".pgw", name + ".pngw", name + ".wld"],
            "jpg" or "jpeg" => [name + ".jgw", name + ".jpgw", name + ".wld"],
            "tif" or "tiff" => [name + ".tfw", name + ".tifw", name + ".wld"],
            _ => [name + ".wld", name + ".pgw", name + ".tfw"]
        };
        foreach (string c in candidates)
        {
            string path = Path.Combine(dir, c);
            if (File.Exists(path)) return path;
        }

        return null;
    }

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
