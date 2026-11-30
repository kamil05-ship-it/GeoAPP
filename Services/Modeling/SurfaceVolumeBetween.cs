using System;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Modeling;

namespace GeoAPP.Services.Modeling;

/// <summary>Objętości między dwiema powierzchniami TIN (epoka A↔B / projekt↔as-built).</summary>
public static class SurfaceVolumeBetween
{
    public readonly record struct Report(
        double PlanarAreaM2,
        double VolumeAboveM3,
        double VolumeBelowM3,
        double VolumeNetM3,
        int SampleCount,
        string Summary);

    public static Report Compute(SurfaceModel surfaceA, SurfaceModel surfaceB, double cellSize = 2.0)
    {
        if (surfaceA.Vertices.Count < 3 || surfaceB.Vertices.Count < 3)
            throw new ArgumentException("Obie powierzchnie wymagają TIN ≥3 wierzchołków.");

        cellSize = Math.Clamp(cellSize, 0.25, 50);
        double minX = Math.Max(surfaceA.Vertices.Min(v => v.X), surfaceB.Vertices.Min(v => v.X));
        double maxX = Math.Min(surfaceA.Vertices.Max(v => v.X), surfaceB.Vertices.Max(v => v.X));
        double minY = Math.Max(surfaceA.Vertices.Min(v => v.Y), surfaceB.Vertices.Min(v => v.Y));
        double maxY = Math.Min(surfaceA.Vertices.Max(v => v.Y), surfaceB.Vertices.Max(v => v.Y));
        if (maxX <= minX || maxY <= minY)
            throw new InvalidOperationException("Powierzchnie nie mają wspólnego zasięgu XY.");

        double cellArea = cellSize * cellSize;
        double volAbove = 0, volBelow = 0, planar = 0;
        int n = 0;
        for (double x = minX; x <= maxX; x += cellSize)
        for (double y = minY; y <= maxY; y += cellSize)
        {
            double za = SurfaceSectionService.InterpolateZ(surfaceA, x, y);
            double zb = SurfaceSectionService.InterpolateZ(surfaceB, x, y);
            double dh = zb - za; // B względem A
            planar += cellArea;
            n++;
            if (dh > 0) volAbove += dh * cellArea;
            else if (dh < 0) volBelow += (-dh) * cellArea;
        }

        double net = volAbove - volBelow;
        string summary = string.Create(CultureInfo.InvariantCulture,
            $"Δ objętość A→B (cell={cellSize:F2}): nasyp={volAbove:F2} m³, wykop={volBelow:F2} m³, netto={net:F2} m³, P={planar:F1} m², n={n}");
        return new Report(planar, volAbove, volBelow, net, n, summary);
    }
}
