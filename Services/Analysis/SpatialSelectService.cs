using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using OSGeo.OGR;

namespace GeoAPP.Services.Analysis;

/// <summary>Wybór obiektów wg relacji przestrzennej (QGIS Select by Location MVP).</summary>
public static class SpatialSelectService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public enum SelectMode
    {
        Intersect,
        Within,
        Touches,
        WithinDistance
    }

    public readonly record struct SpatialSelectResult(
        IReadOnlyList<string> EntityIds,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static SpatialSelectResult SelectByLocation(
        DrawingDocument document,
        string inputLayerId,
        string referenceLayerId,
        SelectMode mode,
        double? distanceMeters = null,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        if (mode == SelectMode.WithinDistance)
        {
            if (distanceMeters is not double d || d <= 0)
                throw new ArgumentOutOfRangeException(nameof(distanceMeters),
                    "Dla WithinDistance odległość musi być > 0.");
        }

        AnalysisGeometry.EnsureGdal();
        string inputName = document.FindLayer(inputLayerId)?.Name ?? inputLayerId;
        string refName = document.FindLayer(referenceLayerId)?.Name ?? referenceLayerId;

        var refFeatures = MaterializeFeatures(document, referenceLayerId, projectPoints);
        if (refFeatures.Count == 0)
            throw new InvalidOperationException($"Warstwa odniesienia „{refName}” nie zawiera geometrii.");

        var entityIds = new List<string>();
        var rows = new List<AnalysisResultRow>();
        string modeLabel = ModeLabel(mode);

        try
        {
            foreach ((string id, string label, bool isParcel, Geometry? geom) in
                     MaterializeInputs(document, inputLayerId, projectPoints))
            {
                if (geom is null) continue;
                using (geom)
                {
                    if (geom.IsEmpty()) continue;
                    bool match = refFeatures.Any(r => Predicate(mode, geom, r.Geometry, distanceMeters));
                    if (!match) continue;

                    if (!isParcel)
                        entityIds.Add(id);
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "Selekcja",
                        Name = label,
                        Value = modeLabel,
                        Unit = "",
                        Details = BuildDetails(mode, inputName, refName, distanceMeters),
                        EntityId = isParcel ? null : id,
                        ParcelId = isParcel ? id : null
                    });
                }
            }
        }
        finally
        {
            foreach ((_, _, Geometry g) in refFeatures)
                g.Dispose();
        }

        string summary = rows.Count == 0
            ? $"Selekcja ({modeLabel}): brak obiektów na „{inputName}” względem „{refName}”."
            : $"Selekcja ({modeLabel}): {rows.Count} obiekt(ów) („{inputName}” / „{refName}”).";
        return new SpatialSelectResult(entityIds, rows, summary);
    }

    private static bool Predicate(SelectMode mode, Geometry input, Geometry reference, double? distanceMeters) =>
        mode switch
        {
            SelectMode.Intersect => input.Intersect(reference),
            SelectMode.Within => input.Within(reference),
            SelectMode.Touches => input.Touches(reference),
            SelectMode.WithinDistance => input.Distance(reference) <= distanceMeters!.Value + 1e-9,
            _ => false
        };

    private static string ModeLabel(SelectMode mode) => mode switch
    {
        SelectMode.Intersect => "Przecina",
        SelectMode.Within => "Wewnątrz",
        SelectMode.Touches => "Dotyka",
        SelectMode.WithinDistance => "W odległości",
        _ => mode.ToString()
    };

    private static string BuildDetails(
        SelectMode mode, string inputName, string refName, double? distanceMeters)
    {
        string baseText = $"warstwa={inputName}; odniesienie={refName}; tryb={ModeLabel(mode)}";
        if (mode == SelectMode.WithinDistance && distanceMeters is double d)
            return $"{baseText}; d≤{d.ToString("F3", Inv)} m";
        return baseText;
    }

    private static List<(string Id, string Label, Geometry Geometry)> MaterializeFeatures(
        DrawingDocument document,
        string layerId,
        IReadOnlyList<SurveyPoint>? projectPoints)
    {
        var list = new List<(string, string, Geometry)>();
        DrawingLayer? layer = document.FindLayer(layerId);
        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                Geometry? g = AnalysisGeometry.PointToOgr(sp);
                if (g is not null)
                    list.Add((sp.Number, sp.Number, g));
            }

            return list;
        }

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
        {
            Geometry? g = AnalysisGeometry.EntityToOgr(e);
            if (g is not null)
            {
                string label = e.Text ?? e.ObjectCode ?? e.Kind.ToString();
                list.Add((e.Id, label, g));
            }
        }

        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId))
        {
            Geometry? g = AnalysisGeometry.ParcelToOgr(p);
            if (g is not null)
            {
                string label = string.IsNullOrWhiteSpace(p.Number) ? "działka" : p.Number;
                list.Add((p.Id, label, g));
            }
        }

        return list;
    }

    private static IEnumerable<(string Id, string Label, bool IsParcel, Geometry? Geometry)> MaterializeInputs(
        DrawingDocument document,
        string layerId,
        IReadOnlyList<SurveyPoint>? projectPoints)
    {
        DrawingLayer? layer = document.FindLayer(layerId);
        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                Geometry? g = AnalysisGeometry.PointToOgr(sp);
                yield return (sp.Number, sp.Number, false, g);
            }

            yield break;
        }

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
        {
            string label = e.Text ?? e.ObjectCode ?? e.Kind.ToString();
            yield return (e.Id, label, false, AnalysisGeometry.EntityToOgr(e));
        }

        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId))
        {
            string label = string.IsNullOrWhiteSpace(p.Number) ? "działka" : p.Number;
            yield return (p.Id, label, true, AnalysisGeometry.ParcelToOgr(p));
        }
    }
}