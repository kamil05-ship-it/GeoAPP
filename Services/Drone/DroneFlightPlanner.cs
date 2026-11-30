using System;
using System.Collections.Generic;
using System.Text;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>Planowanie lotu (siatka / korytarz) — UI „Planuj lot”.</summary>
public static class DroneFlightPlanner
{
    /// <param name="sensorWidthMm">Szerokość sensora.</param>
    /// <param name="focalMm">Ogniskowa.</param>
    /// <param name="imageWidthPx">Szerokość kadru.</param>
    public static DroneFlightPlan PlanGrid(
        double originX, double originY,
        double widthM, double heightM,
        double altitudeAglM = 80,
        double sideOverlapPct = 70,
        double frontOverlapPct = 80,
        double sensorWidthMm = 13.2,
        double focalMm = 8.8,
        int imageWidthPx = 4000,
        int imageHeightPx = 3000)
    {
        // GSD [m/px] = H[m] · (sensor_width / focal) / image_width
        double gsdM = altitudeAglM * (sensorWidthMm / Math.Max(1e-6, focalMm)) / Math.Max(1, imageWidthPx);
        double gsdCm = gsdM * 100.0;
        double footprintW = gsdM * imageWidthPx;
        double footprintH = gsdM * imageHeightPx;
        double stepSide = footprintW * (1.0 - sideOverlapPct / 100.0);
        double stepFront = footprintH * (1.0 - frontOverlapPct / 100.0);
        if (stepSide < 0.5) stepSide = Math.Max(footprintW * 0.3, 0.5);
        if (stepFront < 0.5) stepFront = Math.Max(footprintH * 0.2, 0.5);

        int cols = Math.Clamp((int)Math.Ceiling(widthM / stepSide) + 1, 1, 80);
        int rows = Math.Clamp((int)Math.Ceiling(heightM / stepFront) + 1, 1, 80);
        var wps = new List<(double X, double Y, double Z, double YawRad)>();
        for (int r = 0; r < rows; r++)
        {
            bool reverse = r % 2 == 1;
            for (int c = 0; c < cols; c++)
            {
                int cc = reverse ? cols - 1 - c : c;
                double x = originX + cc * stepSide;
                double y = originY + r * stepFront;
                double yaw = reverse ? Math.PI : 0;
                wps.Add((x, y, altitudeAglM, yaw));
            }
        }

        var sb = new StringBuilder();
        sb.Append($"Siatka {rows}×{cols} · {wps.Count} WP · H={altitudeAglM:F0} m AGL · ");
        sb.Append($"GSD≈{gsdCm:F1} cm · overlap {sideOverlapPct:F0}/{frontOverlapPct:F0}%");

        return new DroneFlightPlan
        {
            Name = "Plan siatka",
            OriginX = originX,
            OriginY = originY,
            WidthM = widthM,
            HeightM = heightM,
            AltitudeAglM = altitudeAglM,
            SideOverlapPct = sideOverlapPct,
            FrontOverlapPct = frontOverlapPct,
            GsdCm = gsdCm,
            Rows = rows,
            Cols = cols,
            Waypoints = wps,
            Summary = sb.ToString()
        };
    }

    public static string ExportWaypointsCsv(DroneFlightPlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("index,x,y,z,yaw_rad");
        for (int i = 0; i < plan.Waypoints.Count; i++)
        {
            var (x, y, z, yaw) = plan.Waypoints[i];
            sb.AppendLine($"{i},{x:F4},{y:F4},{z:F4},{yaw:F6}");
        }
        return sb.ToString();
    }
}
