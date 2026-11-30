using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Zonal statistics advanced: stdev / percentile / majority / variety
/// oraz zonal na dowolnym rasterze wartości (nie tylko H).
/// </summary>
public static class ZonalAdvancedService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static IReadOnlyList<AnalysisResultRow> Compute(
        DrawingDocument document,
        string zoneLayerId,
        HeightGrid raster,
        double[]? percentiles = null)
    {
        percentiles ??= [25, 50, 75];
        var zones = EnumerateZones(document, zoneLayerId).ToList();
        if (zones.Count == 0)
            throw new InvalidOperationException("Brak stref (poligony/działki).");

        var rows = new List<AnalysisResultRow>();
        foreach (var (label, parcelId, entityId, ring) in zones)
        {
            var samples = SampleInRing(raster, ring);
            if (samples.Count == 0)
            {
                rows.Add(new AnalysisResultRow
                {
                    Category = "Zonal++",
                    Name = label,
                    Value = "—",
                    Details = "brak próbek",
                    ParcelId = parcelId,
                    EntityId = entityId
                });
                continue;
            }

            samples.Sort();
            double mean = samples.Average();
            double var = samples.Sum(v => (v - mean) * (v - mean)) / samples.Count;
            double stdev = Math.Sqrt(var);
            var rounded = samples.Select(v => Math.Round(v, 3)).ToList();
            var groups = rounded.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
            double majority = groups[0].Key;
            int variety = groups.Count;

            rows.Add(Stat(label, parcelId, entityId, "count", samples.Count.ToString(Inv), "", samples.Count));
            rows.Add(Stat(label, parcelId, entityId, "mean", mean.ToString("F3", Inv), "", mean));
            rows.Add(Stat(label, parcelId, entityId, "stdev", stdev.ToString("F3", Inv), "", stdev));
            rows.Add(Stat(label, parcelId, entityId, "majority", majority.ToString("F3", Inv), "", majority));
            rows.Add(Stat(label, parcelId, entityId, "variety", variety.ToString(Inv), "klas", variety));
            foreach (double p in percentiles)
            {
                double pv = Percentile(samples, p);
                rows.Add(Stat(label, parcelId, entityId, $"p{p:0}", pv.ToString("F3", Inv), "", pv));
            }
        }

        return rows;
    }

    private static List<double> SampleInRing(HeightGrid grid, IReadOnlyList<MapVertex> ring)
    {
        var samples = new List<double>();
        if (!DrawingGeometry.TryGetExtent(ring, out double minX, out double minY, out double maxX, out double maxY))
            return samples;
        double step = Math.Max(grid.CellSize, 0.5);
        for (double x = minX; x <= maxX; x += step)
        for (double y = minY; y <= maxY; y += step)
        {
            if (!DrawingGeometry.PointInPolygon(new MapVertex(x, y), ring)) continue;
            if (grid.TrySample(x, y, out double v) && double.IsFinite(v))
                samples.Add(v);
        }

        return samples;
    }

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return double.NaN;
        double rank = (p / 100.0) * (sorted.Count - 1);
        int i = (int)Math.Floor(rank);
        int j = Math.Min(i + 1, sorted.Count - 1);
        double t = rank - i;
        return sorted[i] * (1 - t) + sorted[j] * t;
    }

    private static AnalysisResultRow Stat(
        string zone, string? parcelId, string? entityId,
        string metric, string value, string unit, double? num) =>
        new()
        {
            Category = "Zonal++",
            Name = $"{zone} / {metric}",
            Value = value,
            Unit = unit,
            Details = zone,
            ParcelId = parcelId,
            EntityId = entityId,
            NumericValue = num
        };

    private static IEnumerable<(string Label, string? ParcelId, string? EntityId, IReadOnlyList<MapVertex> Ring)>
        EnumerateZones(DrawingDocument document, string layerId)
    {
        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId && p.Vertices.Count >= 3))
            yield return (p.Number, p.Id, null, p.Vertices);
        foreach (DrawingEntity e in document.Entities.Where(e =>
                     e.LayerId == layerId &&
                     (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) &&
                     e.Vertices.Count >= 3))
            yield return (e.Text ?? e.Kind.ToString(), null, e.Id, e.Vertices);
    }
}
