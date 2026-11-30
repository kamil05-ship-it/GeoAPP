using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Zonal statistics — statystyki wysokości w strefach (poligony / działki),
/// jak *Zonal statistics* w QGIS (MVP na DEM IDW lub punktach).
/// </summary>
public static class ZonalStatisticsService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static IReadOnlyList<AnalysisResultRow> ComputeForZones(
        DrawingDocument document,
        string zoneLayerId,
        HeightGrid? dem,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        var zones = EnumerateZones(document, zoneLayerId).ToList();
        if (zones.Count == 0)
            throw new InvalidOperationException("Warstwa stref nie zawiera poligonów / działek.");

        HeightGrid grid = dem ?? (projectPoints is not null
            ? DemHeightService.BuildIdwGrid(projectPoints)
            : throw new InvalidOperationException("Brak DEM i punktów do zonal stats."));

        var rows = new List<AnalysisResultRow>();
        foreach ((string label, string? parcelId, string? entityId, IReadOnlyList<MapVertex> ring) in zones)
        {
            var samples = new List<double>();

            // 1) komórki DEM w poligonie (próbkowanie środków komórek w BBox)
            if (DrawingGeometry.TryGetExtent(ring, out double minX, out double minY, out double maxX, out double maxY))
            {
                double step = Math.Max(grid.CellSize, 0.5);
                for (double x = minX; x <= maxX; x += step)
                for (double y = minY; y <= maxY; y += step)
                {
                    if (!DrawingGeometry.PointInPolygon(new MapVertex(x, y), ring)) continue;
                    if (grid.TrySample(x, y, out double h))
                        samples.Add(h);
                }
            }

            // 2) punkty projektu w poligonie (jeśli dostępne)
            int ptsIn = 0;
            if (projectPoints is not null)
            {
                foreach (SurveyPoint sp in projectPoints)
                {
                    if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                    if (!DrawingGeometry.PointInPolygon(v, ring)) continue;
                    ptsIn++;
                    if (double.TryParse(sp.H.Replace(',', '.'), NumberStyles.Float, Inv, out double hObs) &&
                        double.IsFinite(hObs))
                        samples.Add(hObs);
                }
            }

            if (samples.Count == 0)
            {
                rows.Add(new AnalysisResultRow
                {
                    Category = "Zonal",
                    Name = label,
                    Value = "—",
                    Unit = "",
                    Details = "brak próbek H w strefie",
                    ParcelId = parcelId,
                    EntityId = entityId
                });
                continue;
            }

            double min = samples.Min(), max = samples.Max(), mean = samples.Average();
            double sum = samples.Sum();
            rows.Add(new AnalysisResultRow
            {
                Category = "Zonal",
                Name = label,
                Value = mean.ToString("F3", Inv),
                Unit = "m",
                Details =
                    $"count={samples.Count}; min={min:F3}; max={max:F3}; sum={sum:F3}; Δ={max - min:F3}; pkt={ptsIn}",
                ParcelId = parcelId,
                EntityId = entityId,
                NumericValue = mean
            });
        }

        return rows;
    }

    private static IEnumerable<(string Label, string? ParcelId, string? EntityId, IReadOnlyList<MapVertex> Ring)>
        EnumerateZones(DrawingDocument document, string layerId)
    {
        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId && p.Vertices.Count >= 3))
            yield return (string.IsNullOrWhiteSpace(p.Number) ? "działka" : p.Number, p.Id, null, p.Vertices);

        foreach (DrawingEntity e in document.Entities.Where(e =>
                     e.LayerId == layerId &&
                     e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle &&
                     e.Vertices.Count >= 3))
        {
            string label = e.Text ?? e.ObjectCode ?? e.Kind.ToString();
            yield return (label, null, e.Id, e.Vertices);
        }
    }
}
