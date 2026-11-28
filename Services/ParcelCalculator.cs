using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Obliczenia działek / powierzchni z numeracją graniczników (bez pełnego rysowania).
/// </summary>
public static class ParcelCalculator
{
    public readonly record struct BoundaryMarker(string Number, double X, double Y);

    public readonly record struct Side(
        string From,
        string To,
        double Length,
        double AzimuthRadians);

    public readonly record struct ParcelResult(
        string ParcelId,
        IReadOnlyList<BoundaryMarker> Markers,
        IReadOnlyList<Side> Sides,
        double AreaSquareMeters,
        double PerimeterMeters,
        string Protocol,
        string Summary);

    public static ParcelResult Compute(string parcelId, IReadOnlyList<BoundaryMarker> markersOrdered)
    {
        if (markersOrdered.Count < 3)
            throw new ArgumentException("Działka wymaga ≥3 graniczników.");

        var pts = markersOrdered.Select(m => new AreaVolumeCalculator.Point2(m.X, m.Y)).ToList();
        var area = AreaVolumeCalculator.PolygonArea(pts);

        var sides = new List<Side>();
        for (int i = 0; i < markersOrdered.Count; i++)
        {
            var a = markersOrdered[i];
            var b = markersOrdered[(i + 1) % markersOrdered.Count];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            double az = Math.Atan2(dy, dx);
            if (az < 0) az += 2 * Math.PI;
            sides.Add(new Side(a.Number, b.Number, len, az));
        }

        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  OBLICZENIE DZIAŁKI / POWIERZCHNI");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"Działka: {parcelId}");
        sb.AppendLine($"Powierzchnia = {area.AreaSquareMeters:F3} m² ({area.AreaSquareMeters / 10000.0:F4} ha)");
        sb.AppendLine($"Obwód = {area.PerimeterMeters:F3} m");
        sb.AppendLine();
        sb.AppendLine("Granicznik   X            Y");
        foreach (var m in markersOrdered)
            sb.AppendLine($"{m.Number,-10} {m.X,12:F3}  {m.Y,12:F3}");
        sb.AppendLine();
        sb.AppendLine("Bok        Długość [m]   Azymut [ᵍ]");
        foreach (var s in sides)
            sb.AppendLine($"{s.From}-{s.To,-6} {s.Length,10:F3}  {s.AzimuthRadians * 200.0 / Math.PI,10:F4}");

        return new ParcelResult(
            parcelId, markersOrdered, sides,
            area.AreaSquareMeters, area.PerimeterMeters,
            sb.ToString(),
            $"Działka {parcelId}: P={area.AreaSquareMeters:F2} m², obwód={area.PerimeterMeters:F2} m, n={markersOrdered.Count}");
    }
}
