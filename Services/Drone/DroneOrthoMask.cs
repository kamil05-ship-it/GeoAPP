using System;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Maski przed orto: woda / ruchome obiekty (heurystyka koloru + opcjonalny prostokąt).
/// </summary>
public static class DroneOrthoMask
{
    public static int ApplyColorMask(
        DroneOrthoImage ortho,
        byte waterMaxGreenDelta = 25,
        byte darkMax = 40,
        bool maskDark = true)
    {
        if (ortho.Rgba.Length < ortho.Width * ortho.Height * 4) return 0;
        int masked = 0;
        for (int i = 0; i < ortho.Width * ortho.Height; i++)
        {
            int o = i * 4;
            byte r = ortho.Rgba[o], g = ortho.Rgba[o + 1], b = ortho.Rgba[o + 2], a = ortho.Rgba[o + 3];
            if (a == 0) continue;
            bool water = b > r + waterMaxGreenDelta && b > g;
            bool dark = maskDark && r < darkMax && g < darkMax && b < darkMax;
            if (water || dark)
            {
                ortho.Rgba[o + 3] = 0;
                masked++;
            }
        }
        return masked;
    }

    public static int ApplyRectangleMask(
        DroneOrthoImage ortho,
        double minX, double minY, double maxX, double maxY)
    {
        int masked = 0;
        for (int row = 0; row < ortho.Height; row++)
        for (int col = 0; col < ortho.Width; col++)
        {
            double x = ortho.OriginX + col * ortho.PixelSizeX;
            double y = ortho.OriginY + row * Math.Abs(ortho.PixelSizeY);
            if (x < minX || x > maxX || y < minY || y > maxY) continue;
            int o = (row * ortho.Width + col) * 4;
            if (ortho.Rgba[o + 3] == 0) continue;
            ortho.Rgba[o + 3] = 0;
            masked++;
        }
        return masked;
    }
}
