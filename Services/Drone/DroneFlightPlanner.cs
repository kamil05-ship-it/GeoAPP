using System;
using System.Collections.Generic;
using System.Text;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>Planowanie lotu (siatka / korytarz) — UI „Planuj lot”.</summary>
public static class DroneFlightPlanner
{
    public const int SoftWaypointCap = 80;

    /// <param name="sensorWidthMm">Szerokość sensora.</param>
    /// <param name="focalMm">Ogniskowa.</param>
    /// <param name="imageWidthPx">Szerokość kadru.</param>
    /// <param name="edgePaddingM">Dodatkowy margines poza AABB (m).</param>
    public static DroneFlightPlan PlanGrid(
        double originX, double originY,
        double widthM, double heightM,
        double altitudeAglM = 80,
        double sideOverlapPct = 70,
        double frontOverlapPct = 80,
        double sensorWidthMm = 13.2,
        double focalMm = 8.8,
        int imageWidthPx = 4000,
        int imageHeightPx = 3000,
        double edgePaddingM = 0)
    {
        if (edgePaddingM > 0)
        {
            originX -= edgePaddingM;
            originY -= edgePaddingM;
            widthM += 2 * edgePaddingM;
            heightM += 2 * edgePaddingM;
        }

        ComputeFootprint(
            altitudeAglM, sensorWidthMm, focalMm, imageWidthPx, imageHeightPx,
            sideOverlapPct, frontOverlapPct,
            out double gsdM, out double gsdCm, out double footprintW, out double footprintH,
            out double stepSide, out double stepFront);

        int rawCols = Math.Max(1, (int)Math.Ceiling(widthM / stepSide) + 1);
        int rawRows = Math.Max(1, (int)Math.Ceiling(heightM / stepFront) + 1);
        bool clamped = rawCols > SoftWaypointCap || rawRows > SoftWaypointCap;
        int cols = Math.Clamp(rawCols, 1, SoftWaypointCap);
        int rows = Math.Clamp(rawRows, 1, SoftWaypointCap);

        var wps = BuildSerpentine(originX, originY, cols, rows, stepSide, stepFront, altitudeAglM);

        var sb = new StringBuilder();
        sb.Append($"Siatka {rows}×{cols} · {wps.Count} WP · H={altitudeAglM:F0} m AGL · ");
        sb.Append($"GSD≈{gsdCm:F1} cm · overlap {sideOverlapPct:F0}/{frontOverlapPct:F0}%");
        sb.Append($" · sensor {sensorWidthMm:F1}×f={focalMm:F1} · {imageWidthPx}×{imageHeightPx}");
        if (edgePaddingM > 0)
            sb.Append($" · pad {edgePaddingM:F1} m");
        if (clamped)
            sb.Append($" · UWAGA: przycięto z {rawRows}×{rawCols} do {SoftWaypointCap}");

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

    /// <summary>
    /// Korytarz wzdłuż osi X (lub Y): jedna linia + równoległe pasy wg side overlap.
    /// </summary>
    public static DroneFlightPlan PlanCorridor(
        double originX, double originY,
        double lengthM, double corridorWidthM,
        double altitudeAglM = 80,
        double sideOverlapPct = 70,
        double frontOverlapPct = 80,
        double sensorWidthMm = 13.2,
        double focalMm = 8.8,
        int imageWidthPx = 4000,
        int imageHeightPx = 3000,
        bool alongX = true)
    {
        ComputeFootprint(
            altitudeAglM, sensorWidthMm, focalMm, imageWidthPx, imageHeightPx,
            sideOverlapPct, frontOverlapPct,
            out _, out double gsdCm, out _, out _,
            out double stepSide, out double stepFront);

        int alongCount = Math.Clamp(
            (int)Math.Ceiling(lengthM / stepFront) + 1, 1, SoftWaypointCap);
        int crossCount = Math.Clamp(
            Math.Max(1, (int)Math.Ceiling(corridorWidthM / stepSide) + 1), 1, SoftWaypointCap);

        var wps = new List<(double X, double Y, double Z, double YawRad)>();
        for (int c = 0; c < crossCount; c++)
        {
            bool reverse = c % 2 == 1;
            for (int a = 0; a < alongCount; a++)
            {
                int aa = reverse ? alongCount - 1 - a : a;
                double x, y, yaw;
                if (alongX)
                {
                    x = originX + aa * stepFront;
                    y = originY + c * stepSide;
                    yaw = reverse ? Math.PI : 0;
                }
                else
                {
                    x = originX + c * stepSide;
                    y = originY + aa * stepFront;
                    yaw = reverse ? -Math.PI / 2 : Math.PI / 2;
                }
                wps.Add((x, y, altitudeAglM, yaw));
            }
        }

        var sb = new StringBuilder();
        sb.Append($"Korytarz {(alongX ? "X" : "Y")} · {crossCount} pasów × {alongCount} WP · {wps.Count} łącznie · ");
        sb.Append($"H={altitudeAglM:F0} m · GSD≈{gsdCm:F1} cm · L={lengthM:F0} m · szer={corridorWidthM:F0} m");

        return new DroneFlightPlan
        {
            Name = "Plan korytarz",
            OriginX = originX,
            OriginY = originY,
            WidthM = alongX ? lengthM : corridorWidthM,
            HeightM = alongX ? corridorWidthM : lengthM,
            AltitudeAglM = altitudeAglM,
            SideOverlapPct = sideOverlapPct,
            FrontOverlapPct = frontOverlapPct,
            GsdCm = gsdCm,
            Rows = alongX ? crossCount : alongCount,
            Cols = alongX ? alongCount : crossCount,
            Waypoints = wps,
            Summary = sb.ToString()
        };
    }

    /// <summary>Parametry kamery z presetu / EXIF zdjęcia (pierwszy niepusty).</summary>
    public static void ResolveCameraOptics(
        DroneCameraPreset? preset,
        DronePhoto? samplePhoto,
        out double sensorWidthMm,
        out double focalMm,
        out int imageWidthPx,
        out int imageHeightPx)
    {
        sensorWidthMm = 13.2;
        focalMm = 8.8;
        imageWidthPx = 4000;
        imageHeightPx = 3000;

        if (preset is not null)
        {
            if (preset.SensorWidthMm is > 0) sensorWidthMm = preset.SensorWidthMm.Value;
            if (preset.FocalLengthMm is > 0) focalMm = preset.FocalLengthMm.Value;
            if (preset.DefaultWidthPx is > 0) imageWidthPx = preset.DefaultWidthPx.Value;
            if (preset.DefaultHeightPx is > 0) imageHeightPx = preset.DefaultHeightPx.Value;
        }

        if (samplePhoto is not null)
        {
            if (samplePhoto.SensorWidthMm is > 0) sensorWidthMm = samplePhoto.SensorWidthMm.Value;
            if (samplePhoto.FocalLengthMm is > 0) focalMm = samplePhoto.FocalLengthMm.Value;
            if (samplePhoto.WidthPx > 0) imageWidthPx = samplePhoto.WidthPx;
            if (samplePhoto.HeightPx > 0) imageHeightPx = samplePhoto.HeightPx;
        }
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

    private static void ComputeFootprint(
        double altitudeAglM, double sensorWidthMm, double focalMm,
        int imageWidthPx, int imageHeightPx,
        double sideOverlapPct, double frontOverlapPct,
        out double gsdM, out double gsdCm, out double footprintW, out double footprintH,
        out double stepSide, out double stepFront)
    {
        gsdM = altitudeAglM * (sensorWidthMm / Math.Max(1e-6, focalMm)) / Math.Max(1, imageWidthPx);
        gsdCm = gsdM * 100.0;
        footprintW = gsdM * imageWidthPx;
        footprintH = gsdM * imageHeightPx;
        stepSide = footprintW * (1.0 - sideOverlapPct / 100.0);
        stepFront = footprintH * (1.0 - frontOverlapPct / 100.0);
        if (stepSide < 0.5) stepSide = Math.Max(footprintW * 0.3, 0.5);
        if (stepFront < 0.5) stepFront = Math.Max(footprintH * 0.2, 0.5);
    }

    private static List<(double X, double Y, double Z, double YawRad)> BuildSerpentine(
        double originX, double originY, int cols, int rows,
        double stepSide, double stepFront, double altitudeAglM)
    {
        var wps = new List<(double X, double Y, double Z, double YawRad)>();
        for (int r = 0; r < rows; r++)
        {
            bool reverse = r % 2 == 1;
            for (int c = 0; c < cols; c++)
            {
                int cc = reverse ? cols - 1 - c : c;
                double x = originX + cc * stepSide;
                double y = originY + r * stepFront;
                // Heading toward next WP on the line (crab-free serpentine)
                double yaw = reverse ? Math.PI : 0;
                wps.Add((x, y, altitudeAglM, yaw));
            }
        }
        return wps;
    }
}
