using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;
using OSGeo.OGR;

namespace GeoAPP.Services.Analysis;

/// <summary>Overlay Vector → Geoprocessing: przecięcie, clip, suma, różnica (jak QGIS).</summary>
public static class SpatialOverlayService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct OverlayResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static OverlayResult Intersect(
        DrawingDocument document,
        string inputLayerId,
        string overlayLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null) =>
        RunPairwise(document, inputLayerId, overlayLayerId, resultLayerId, projectPoints,
            "Intersection", "Przecięcie", (a, b) => a.Intersection(b));

    public static OverlayResult Clip(
        DrawingDocument document,
        string inputLayerId,
        string clipLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        using Geometry? clipMask = BuildPolygonMask(document, clipLayerId, projectPoints);
        if (clipMask is null || clipMask.IsEmpty())
            throw new InvalidOperationException("Warstwa clip nie zawiera poligonu / zasięgu.");

        string inputName = document.FindLayer(inputLayerId)?.Name ?? inputLayerId;
        string clipName = document.FindLayer(clipLayerId)?.Name ?? clipLayerId;

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, inputLayerId, projectPoints))
        {
            using (geom)
            {
                using Geometry? clipped = geom.Intersection(clipMask);
                if (clipped is null || clipped.IsEmpty())
                    continue;
                AppendPolygonResults(clipped, resultLayerId, "Clip",
                    $"{inputName}:{label} ∩ {clipName}", "Clip", entities, rows);
            }
        }

        return Finish(entities, rows, "Clip", inputName, clipName);
    }

    public static OverlayResult Union(
        DrawingDocument document,
        string layerAId,
        string layerBId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        using Geometry? a = AnalysisGeometry.CollectLayerGeometries(document, layerAId, projectPoints);
        using Geometry? b = AnalysisGeometry.CollectLayerGeometries(document, layerBId, projectPoints);
        if (a is null && b is null)
            throw new InvalidOperationException("Brak geometrii do sumy (union).");

        string nameA = document.FindLayer(layerAId)?.Name ?? layerAId;
        string nameB = document.FindLayer(layerBId)?.Name ?? layerBId;

        Geometry? united = a is null ? b!.Clone() : b is null ? a.Clone() : a.Union(b);
        using (united)
        {
            var entities = new List<DrawingEntity>();
            var rows = new List<AnalysisResultRow>();
            AppendPolygonResults(united, resultLayerId, "Union", $"{nameA} ∪ {nameB}", "Suma", entities, rows);
            return Finish(entities, rows, "Suma", nameA, nameB);
        }
    }

    public static OverlayResult Difference(
        DrawingDocument document,
        string inputLayerId,
        string overlayLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        using Geometry? input = AnalysisGeometry.CollectLayerGeometries(document, inputLayerId, projectPoints);
        using Geometry? overlay = AnalysisGeometry.CollectLayerGeometries(document, overlayLayerId, projectPoints);
        if (input is null)
            throw new InvalidOperationException("Warstwa wejściowa nie zawiera geometrii.");
        if (overlay is null)
            throw new InvalidOperationException("Warstwa odejmowana nie zawiera geometrii.");

        string nameIn = document.FindLayer(inputLayerId)?.Name ?? inputLayerId;
        string nameOv = document.FindLayer(overlayLayerId)?.Name ?? overlayLayerId;

        using Geometry? diff = input.Difference(overlay);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        AppendPolygonResults(diff, resultLayerId, "Difference", $"{nameIn} \\ {nameOv}", "Różnica", entities, rows);
        return Finish(entities, rows, "Różnica", nameIn, nameOv);
    }

    /// <summary>Symmetrical difference (A Δ B) — jak QGIS Symmetrical difference.</summary>
    public static OverlayResult SymmetricalDifference(
        DrawingDocument document,
        string layerAId,
        string layerBId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        using Geometry? a = AnalysisGeometry.CollectLayerGeometries(document, layerAId, projectPoints);
        using Geometry? b = AnalysisGeometry.CollectLayerGeometries(document, layerBId, projectPoints);
        if (a is null)
            throw new InvalidOperationException("Warstwa A nie zawiera geometrii.");
        if (b is null)
            throw new InvalidOperationException("Warstwa B nie zawiera geometrii.");

        string nameA = document.FindLayer(layerAId)?.Name ?? layerAId;
        string nameB = document.FindLayer(layerBId)?.Name ?? layerBId;

        using Geometry? sym = a.SymmetricDifference(b);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        AppendPolygonResults(sym, resultLayerId, "SymDifference", $"{nameA} Δ {nameB}", "Sym. różnica", entities, rows);
        return Finish(entities, rows, "Sym. różnica", nameA, nameB);
    }

    private static OverlayResult RunPairwise(
        DrawingDocument document,
        string inputLayerId,
        string overlayLayerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints,
        string operationKey,
        string operationLabel,
        Func<Geometry, Geometry, Geometry?> operation)
    {
        AnalysisGeometry.EnsureGdal();
        string inputName = document.FindLayer(inputLayerId)?.Name ?? inputLayerId;
        string overlayName = document.FindLayer(overlayLayerId)?.Name ?? overlayLayerId;

        var overlayFeatures = AnalysisGeometry.EnumerateLayerFeatures(document, overlayLayerId, projectPoints)
            .Select(f => (f.Label, Geometry: f.Geometry))
            .ToList();
        if (overlayFeatures.Count == 0)
            throw new InvalidOperationException($"Warstwa overlay „{overlayName}” jest pusta.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        try
        {
            foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                         document, inputLayerId, projectPoints))
            {
                using (geom)
                {
                    foreach ((string oLabel, Geometry oGeom) in overlayFeatures)
                    {
                        Geometry? result = operation(geom, oGeom);
                        if (result is null) continue;
                        using (result)
                        {
                            if (result.IsEmpty()) continue;
                            AppendPolygonResults(result, resultLayerId, operationKey,
                                $"{inputName}:{label} × {overlayName}:{oLabel}",
                                operationLabel, entities, rows);
                        }
                    }
                }
            }
        }
        finally
        {
            foreach ((_, Geometry g) in overlayFeatures)
                g.Dispose();
        }

        return Finish(entities, rows, operationLabel, inputName, overlayName);
    }

    private static Geometry? BuildPolygonMask(
        DrawingDocument document,
        string layerId,
        IReadOnlyList<SurveyPoint>? projectPoints)
    {
        Geometry? mask = null;
        foreach ((_, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(document, layerId, projectPoints))
        {
            using (geom)
            {
                wkbGeometryType type = (wkbGeometryType)((int)geom.GetGeometryType() & 0xFF);
                if (type is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
                    continue;

                if (mask is null)
                    mask = geom.Clone();
                else
                {
                    Geometry? united = mask.Union(geom);
                    mask.Dispose();
                    mask = united;
                }
            }
        }

        return mask;
    }

    private static void AppendPolygonResults(
        Geometry? geometry,
        string layerId,
        string operationKey,
        string sourceLabel,
        string operationDisplay,
        List<DrawingEntity> entities,
        List<AnalysisResultRow> rows)
    {
        List<DrawingEntity> parts = AnalysisGeometry.ToPolygonEntities(
            geometry, layerId, operationKey, sourceLabel);
        foreach (DrawingEntity part in parts)
        {
            entities.Add(part);
            double area = DrawingGeometry.PolygonArea(part.Vertices);
            double peri = DrawingGeometry.PolygonPerimeter(part.Vertices);
            rows.Add(new AnalysisResultRow
            {
                Category = operationDisplay,
                Name = sourceLabel,
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                Details = $"L={peri:F3} m; wierzchołki={part.Vertices.Count}",
                EntityId = part.Id,
                NumericValue = area
            });
        }
    }

    private static OverlayResult Finish(
        List<DrawingEntity> entities,
        List<AnalysisResultRow> rows,
        string op,
        string a,
        string b)
    {
        string summary = entities.Count == 0
            ? $"{op}: brak wspólnej geometrii („{a}” / „{b}”)."
            : $"{op}: {entities.Count} poligon(ów) („{a}” / „{b}”).";
        return new OverlayResult(entities, rows, summary);
    }
}
