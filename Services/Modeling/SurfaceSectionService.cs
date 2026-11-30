using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;

namespace GeoAPP.Services.Modeling;

/// <summary>Przekroje poprzeczne / podłużne wzdłuż osi na TIN.</summary>
public static class SurfaceSectionService
{
    public sealed class SectionResult
    {
        public List<SurfaceSectionSample> Samples { get; init; } = new();
        public string ChartText { get; init; } = "";
        public string Summary { get; init; } = "";
        public double LengthM { get; init; }
    }

    public static SectionResult SampleAlongAxis(
        SurfaceModel surface,
        IReadOnlyList<MapVertex> axis,
        double stepMeters = 1.0)
    {
        if (axis.Count < 2)
            throw new ArgumentException("Oś przekroju wymaga ≥2 punktów.");
        if (surface.Triangles.Count == 0)
            throw new ArgumentException("Powierzchnia TIN jest pusta.");

        stepMeters = Math.Clamp(stepMeters, 0.1, 100);
        var samples = new List<SurfaceSectionSample>();
        double station = 0;

        for (int i = 0; i + 1 < axis.Count; i++)
        {
            MapVertex a = axis[i], b = axis[i + 1];
            double seg = Dist(a.X, a.Y, b.X, b.Y);
            if (seg < 1e-9) continue;
            int n = Math.Max(1, (int)Math.Ceiling(seg / stepMeters));
            for (int k = 0; k <= n; k++)
            {
                if (k == 0 && samples.Count > 0) continue; // unikaj duplikatu na styku
                double t = k / (double)n;
                double x = a.X + (b.X - a.X) * t;
                double y = a.Y + (b.Y - a.Y) * t;
                double st = station + seg * t;
                double z = InterpolateZ(surface, x, y);
                samples.Add(new SurfaceSectionSample { Station = st, X = x, Y = y, Z = z });
            }
            station += seg;
        }

        string chart = BuildAsciiChart(samples);
        string summary = $"Przekrój: {samples.Count} próbek, L={station:F2} m, " +
                         $"H=[{samples.Min(s => s.Z):F2}…{samples.Max(s => s.Z):F2}]";
        return new SectionResult
        {
            Samples = samples,
            ChartText = chart,
            Summary = summary,
            LengthM = station
        };
    }

    public static string ToCsv(IReadOnlyList<SurfaceSectionSample> samples)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Station_m;X;Y;Z");
        foreach (var s in samples)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{s.Station:F3};{s.X:F4};{s.Y:F4};{s.Z:F4}"));
        return sb.ToString();
    }

    public static string ToDxfLwPolyline(IReadOnlyList<SurfaceSectionSample> samples, string layer = "SECTION")
    {
        // Prosty DXF: polilinia w układzie stacja–H (2D przekrój)
        var sb = new StringBuilder();
        sb.AppendLine("0"); sb.AppendLine("SECTION");
        sb.AppendLine("2"); sb.AppendLine("HEADER");
        sb.AppendLine("0"); sb.AppendLine("ENDSEC");
        sb.AppendLine("0"); sb.AppendLine("SECTION");
        sb.AppendLine("2"); sb.AppendLine("ENTITIES");
        sb.AppendLine("0"); sb.AppendLine("LWPOLYLINE");
        sb.AppendLine("8"); sb.AppendLine(layer);
        sb.AppendLine("90"); sb.AppendLine(samples.Count.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("70"); sb.AppendLine("0");
        foreach (var s in samples)
        {
            sb.AppendLine("10"); sb.AppendLine(s.Station.ToString("G17", CultureInfo.InvariantCulture));
            sb.AppendLine("20"); sb.AppendLine(s.Z.ToString("G17", CultureInfo.InvariantCulture));
        }
        sb.AppendLine("0"); sb.AppendLine("ENDSEC");
        sb.AppendLine("0"); sb.AppendLine("EOF");
        return sb.ToString();
    }

    public static double InterpolateZ(SurfaceModel surface, double x, double y)
    {
        foreach (TinTriangle t in surface.Triangles)
        {
            TinVertex a = surface.Vertices[t.A];
            TinVertex b = surface.Vertices[t.B];
            TinVertex c = surface.Vertices[t.C];
            if (Barycentric(x, y, a.X, a.Y, b.X, b.Y, c.X, c.Y, out double u, out double v, out double w))
                return u * a.Z + v * b.Z + w * c.Z;
        }
        // nearest
        double best = surface.Vertices[0].Z, bestD = double.MaxValue;
        foreach (TinVertex v in surface.Vertices)
        {
            double d = (v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y);
            if (d < bestD) { bestD = d; best = v.Z; }
        }
        return best;
    }

    private static bool Barycentric(
        double px, double py,
        double ax, double ay, double bx, double by, double cx, double cy,
        out double u, out double v, out double w)
    {
        double v0x = bx - ax, v0y = by - ay;
        double v1x = cx - ax, v1y = cy - ay;
        double v2x = px - ax, v2y = py - ay;
        double den = v0x * v1y - v1x * v0y;
        if (Math.Abs(den) < 1e-18) { u = v = w = 0; return false; }
        v = (v2x * v1y - v1x * v2y) / den;
        w = (v0x * v2y - v2x * v0y) / den;
        u = 1 - v - w;
        const double eps = -1e-8;
        return u >= eps && v >= eps && w >= eps;
    }

    private static string BuildAsciiChart(IReadOnlyList<SurfaceSectionSample> samples)
    {
        if (samples.Count == 0) return "(brak)";
        double minZ = samples.Min(s => s.Z), maxZ = samples.Max(s => s.Z);
        double span = Math.Max(1e-6, maxZ - minZ);
        const int rows = 12, cols = 60;
        var grid = Enumerable.Range(0, rows).Select(_ => Enumerable.Repeat(' ', cols).ToArray()).ToArray();
        for (int i = 0; i < samples.Count; i++)
        {
            int c = Math.Clamp((int)(i / (double)Math.Max(1, samples.Count - 1) * (cols - 1)), 0, cols - 1);
            int r = Math.Clamp((int)((maxZ - samples[i].Z) / span * (rows - 1)), 0, rows - 1);
            grid[r][c] = '*';
        }
        var sb = new StringBuilder();
        sb.AppendLine($"H max {maxZ:F2}");
        foreach (char[] row in grid) sb.AppendLine(new string(row));
        sb.AppendLine($"H min {minZ:F2}    stacja →");
        return sb.ToString();
    }

    private static double Dist(double x0, double y0, double x1, double y1)
    {
        double dx = x1 - x0, dy = y1 - y0;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
