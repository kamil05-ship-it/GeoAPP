using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>Profil podłużny H wzdłuż linii / polilinii — sampling DEM jak Profile Tool QGIS (MVP).</summary>
public static class ElevationProfileService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct ProfilePoint(double ChainageM, double X, double Y, double H);

    public readonly record struct ProfileResult(
        IReadOnlyList<ProfilePoint> Samples,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static ProfileResult SampleAlongPolylines(
        DrawingDocument document,
        string layerId,
        HeightGrid dem,
        double stepMeters = 1.0)
    {
        double step = Math.Max(0.01, stepMeters);
        var lines = document.Entities
            .Where(e => e.LayerId == layerId &&
                        (e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension) &&
                        e.Vertices.Count >= 2)
            .ToList();

        if (lines.Count == 0)
            throw new InvalidOperationException("Warstwa nie zawiera linii / polilinii do profilu.");

        var samples = new List<ProfilePoint>();
        var rows = new List<AnalysisResultRow>();
        int lineIdx = 0;
        double totalLen = 0;

        foreach (DrawingEntity line in lines)
        {
            lineIdx++;
            double chain = 0;
            IReadOnlyList<MapVertex> verts = line.Vertices;
            AddSample(samples, rows, line, lineIdx, 0, verts[0], dem);

            for (int i = 0; i < verts.Count - 1; i++)
            {
                MapVertex a = verts[i];
                MapVertex b = verts[i + 1];
                double segLen = Hypot(b.X - a.X, b.Y - a.Y);
                if (segLen < 1e-9) continue;

                double t = step;
                while (t < segLen - 1e-9)
                {
                    double x = a.X + (b.X - a.X) * (t / segLen);
                    double y = a.Y + (b.Y - a.Y) * (t / segLen);
                    AddSample(samples, rows, line, lineIdx, chain + t, new MapVertex(x, y), dem);
                    t += step;
                }

                chain += segLen;
                AddSample(samples, rows, line, lineIdx, chain, b, dem);
            }

            totalLen += chain;
        }

        var validH = samples.Where(s => double.IsFinite(s.H)).Select(s => s.H).ToList();
        if (validH.Count == 0)
            throw new InvalidOperationException("Profil: żadna próbka nie trafiła w DEM.");
        string summary =
            $"Profil: {validH.Count} próbek, L≈{totalLen.ToString("F2", Inv)} m, " +
            $"H {validH.Min().ToString("F2", Inv)}…{validH.Max().ToString("F2", Inv)} m " +
            $"(krok={step.ToString("F2", Inv)} m, linii={lines.Count})";

        rows.Insert(0, new AnalysisResultRow
        {
            Category = "Profil",
            Name = "Podsumowanie",
            Value = validH.Count.ToString(Inv),
            Unit = "próbek",
            Details = summary,
            NumericValue = totalLen
        });
        rows.Insert(1, new AnalysisResultRow
        {
            Category = "Profil",
            Name = "H min / max",
            Value = $"{validH.Min():F3} / {validH.Max():F3}",
            Unit = "m",
            Details = $"ΔH={(validH.Max() - validH.Min()):F3}",
            NumericValue = validH.Max() - validH.Min()
        });

        return new ProfileResult(samples, rows, summary);
    }

    /// <summary>Profil wzdłuż dowolnej polilinii (smoke / API).</summary>
    public static ProfileResult SamplePolyline(
        IReadOnlyList<MapVertex> vertices,
        HeightGrid dem,
        double stepMeters = 1.0,
        string label = "linia")
    {
        var doc = DrawingDocument.CreateDefault();
        DrawingLayer layer = doc.Layers[0];
        doc.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Polyline,
            LayerId = layer.Id,
            Vertices = vertices.ToList()
        });
        return SampleAlongPolylines(doc, layer.Id, dem, stepMeters);
    }

    private static void AddSample(
        List<ProfilePoint> samples,
        List<AnalysisResultRow> rows,
        DrawingEntity line,
        int lineIdx,
        double chain,
        MapVertex v,
        HeightGrid dem)
    {
        if (!dem.TrySample(v.X, v.Y, out double h)) return;
        samples.Add(new ProfilePoint(chain, v.X, v.Y, h));
        rows.Add(new AnalysisResultRow
        {
            Category = "Profil",
            Name = $"L{lineIdx} @ {chain.ToString("F2", Inv)} m",
            Value = h.ToString("F3", Inv),
            Unit = "m",
            Details = $"X={v.X.ToString("F3", Inv)}; Y={v.Y.ToString("F3", Inv)}",
            EntityId = line.Id,
            NumericValue = h
        });
    }

    private static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);
}
