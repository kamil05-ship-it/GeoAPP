using System;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Optyka kamery nalotu: principal point + Brown–Conrady (undistort/distort).
/// Używane w ray/projection i triangulacji — nie port kalibracja 1:1.
/// </summary>
public static class DroneCameraOptics
{
    public static void PrincipalPoint(DronePhoto photo, int widthPx, int heightPx, out double cx, out double cy)
    {
        cx = photo.PrincipalPointXPx ?? widthPx * 0.5;
        cy = photo.PrincipalPointYPx ?? heightPx * 0.5;
    }

    public static double FocalPx(DronePhoto photo, int widthPx)
    {
        if (photo.FocalLengthMm is > 0 && photo.SensorWidthMm is > 0 && photo.WidthPx > 0)
        {
            double fFull = photo.FocalLengthMm.Value / photo.SensorWidthMm.Value * photo.WidthPx;
            return fFull * widthPx / Math.Max(1, photo.WidthPx);
        }
        if (photo.FocalLength35mm is > 0)
            return widthPx * (photo.FocalLength35mm.Value / 36.0);
        if (photo.FocalLengthMm is > 0 && photo.PixelPitchUm is > 0)
            return photo.FocalLengthMm.Value / (photo.PixelPitchUm.Value / 1000.0) * widthPx / Math.Max(1, photo.WidthPx);
        return widthPx * 0.9;
    }

    /// <summary>
    /// Zniekształcony (u,v) → znormalizowany kierunek kamery (x,y) po Undistort.
    /// Model Brown–Conrady: x_d = x(1+k1 r²+k2 r⁴+k3 r⁶) + 2 p1 x y + p2 (r²+2x²).
    /// </summary>
    public static void UndistortNorm(
        DronePhoto photo, double u, double v, int widthPx, int heightPx,
        out double xNorm, out double yNorm)
    {
        PrincipalPoint(photo, widthPx, heightPx, out double cx, out double cy);
        double f = FocalPx(photo, widthPx);
        double xd = (u - cx) / f;
        double yd = (v - cy) / f;

        if (photo.DistortionModel == DroneDistortionModel.None ||
            (photo.DistortionK1 is null or 0 && photo.DistortionK2 is null or 0 &&
             photo.DistortionK3 is null or 0 && photo.DistortionP1 is null or 0 &&
             photo.DistortionP2 is null or 0))
        {
            xNorm = xd;
            yNorm = yd;
            return;
        }

        double k1 = photo.DistortionK1 ?? 0;
        double k2 = photo.DistortionK2 ?? 0;
        double k3 = photo.DistortionK3 ?? 0;
        double p1 = photo.DistortionP1 ?? 0;
        double p2 = photo.DistortionP2 ?? 0;

        // Newton iterations: find undistorted (x,y) that maps to (xd,yd)
        double x = xd, y = yd;
        for (int i = 0; i < 5; i++)
        {
            double r2 = x * x + y * y;
            double r4 = r2 * r2;
            double r6 = r4 * r2;
            double radial = 1 + k1 * r2 + k2 * r4 + k3 * r6;
            double xPred = x * radial + 2 * p1 * x * y + p2 * (r2 + 2 * x * x);
            double yPred = y * radial + p1 * (r2 + 2 * y * y) + 2 * p2 * x * y;
            x -= xPred - xd;
            y -= yPred - yd;
        }
        xNorm = x;
        yNorm = y;
    }

    /// <summary>Znormalizowany (x,y) → zniekształcony (u,v) na obrazie.</summary>
    public static void DistortToImage(
        DronePhoto photo, double xNorm, double yNorm, int widthPx, int heightPx,
        out double u, out double v)
    {
        PrincipalPoint(photo, widthPx, heightPx, out double cx, out double cy);
        double f = FocalPx(photo, widthPx);

        double x = xNorm, y = yNorm;
        bool hasDist =
            photo.DistortionModel != DroneDistortionModel.None &&
            ((photo.DistortionK1 ?? 0) != 0 || (photo.DistortionK2 ?? 0) != 0 ||
             (photo.DistortionK3 ?? 0) != 0 || (photo.DistortionP1 ?? 0) != 0 ||
             (photo.DistortionP2 ?? 0) != 0);
        if (hasDist)
        {
            double k1 = photo.DistortionK1 ?? 0;
            double k2 = photo.DistortionK2 ?? 0;
            double k3 = photo.DistortionK3 ?? 0;
            double p1 = photo.DistortionP1 ?? 0;
            double p2 = photo.DistortionP2 ?? 0;
            double r2 = x * x + y * y;
            double r4 = r2 * r2;
            double r6 = r4 * r2;
            double radial = 1 + k1 * r2 + k2 * r4 + k3 * r6;
            x = xNorm * radial + 2 * p1 * xNorm * yNorm + p2 * (r2 + 2 * xNorm * xNorm);
            y = yNorm * radial + p1 * (r2 + 2 * yNorm * yNorm) + 2 * p2 * xNorm * yNorm;
        }

        u = cx + f * x;
        v = cy + f * y;
    }

    /// <summary>Round-trip test helper: project world via distort after pinhole.</summary>
    public static bool RoundTripOk(DronePhoto photo, double u, double v, double tolPx = 0.5)
    {
        int w = Math.Max(1, photo.WidthPx);
        int h = Math.Max(1, photo.HeightPx);
        UndistortNorm(photo, u, v, w, h, out double xn, out double yn);
        DistortToImage(photo, xn, yn, w, h, out double u2, out double v2);
        return Math.Abs(u2 - u) <= tolPx && Math.Abs(v2 - v) <= tolPx;
    }
}
