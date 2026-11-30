using System;
using System.Collections.Generic;
using System.Globalization;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;
using OSGeo.OGR;

namespace GeoAPP.Services.Analysis;

/// <summary>Bufory wokół punktu / linii / poligonu (QGIS Buffer MVP — jedna odległość).</summary>
public static class SpatialBufferService
{
    public const int DefaultQuadrantSegments = 8;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct BufferResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static BufferResult BufferLayer(
        DrawingDocument document,
        string sourceLayerId,
        double distanceMeters,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null,
        int quadrantSegments = DefaultQuadrantSegments)
    {
        if (distanceMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(distanceMeters), "Odległość bufora musi być > 0.");

        AnalysisGeometry.EnsureGdal();
        DrawingLayer? sourceLayer = document.FindLayer(sourceLayerId);
        string sourceName = sourceLayer?.Name ?? sourceLayerId;

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                using Geometry? buffered = geom.Buffer(distanceMeters, quadrantSegments);
                if (buffered is null || buffered.IsEmpty())
                    continue;

                List<DrawingEntity> parts = AnalysisGeometry.ToPolygonEntities(
                    buffered, resultLayerId, "Buffer", $"{sourceName}:{label}");
                foreach (DrawingEntity part in parts)
                {
                    part.Attributes["buffer_m"] = distanceMeters.ToString("F3", Inv);
                    entities.Add(part);
                    double area = DrawingGeometry.PolygonArea(part.Vertices);
                    double peri = DrawingGeometry.PolygonPerimeter(part.Vertices);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "Bufor",
                        Name = $"{sourceName} / {label}",
                        Value = area.ToString("F3", Inv),
                        Unit = "m²",
                        Details = $"r={distanceMeters:F2} m; L={peri:F3} m; wierzchołki={part.Vertices.Count}",
                        EntityId = part.Id,
                        NumericValue = area
                    });
                }
            }
        }

        string summary = entities.Count == 0
            ? $"Bufor {distanceMeters:F2} m: brak geometrii na warstwie „{sourceName}”."
            : $"Bufor {distanceMeters:F2} m: {entities.Count} poligon(ów) z warstwy „{sourceName}”.";
        return new BufferResult(entities, rows, summary);
    }
}
