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

/// <summary>
/// Topology checker lite (wzorzec QGIS Topology Checker) — reguły walidacji warstw,
/// własna implementacja C#/OGR, nie port pluginu.
/// </summary>
public static class TopologyCheckerService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public enum Rule
    {
        MustBeValid,
        MustNotOverlap,
        MustNotHaveGaps,
        MustNotHaveDangles,
        EndpointsMustBeCoveredBy
    }

    public readonly record struct CheckResult(
        IReadOnlyList<AnalysisResultRow> Rows,
        IReadOnlyList<DrawingEntity> ErrorMarkers,
        string Summary,
        int ErrorCount);

    public static CheckResult Run(
        DrawingDocument document,
        string layerId,
        IEnumerable<Rule> rules,
        string resultLayerId,
        double gapToleranceMeters = 0.05,
        double dangleToleranceMeters = 0.05,
        string? coverLayerId = null,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        var ruleList = rules?.Distinct().ToList() ?? [];
        if (ruleList.Count == 0)
            throw new ArgumentException("Wybierz co najmniej jedną regułę topologii.");

        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        var rows = new List<AnalysisResultRow>();
        var markers = new List<DrawingEntity>();
        int errors = 0;

        var features = new List<(string Label, Geometry Geom, DrawingEntity? Entity)>();
        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
        {
            Geometry? g = AnalysisGeometry.EntityToOgr(e);
            if (g is null) continue;
            features.Add((e.Text ?? e.ObjectCode ?? e.Kind.ToString(), g, e));
        }

        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId && p.Vertices.Count >= 3))
        {
            Geometry? g = AnalysisGeometry.ParcelToOgr(p);
            if (g is null) continue;
            features.Add((string.IsNullOrWhiteSpace(p.Number) ? "działka" : p.Number!, g, null));
        }

        try
        {
            foreach (Rule rule in ruleList)
            {
                switch (rule)
                {
                    case Rule.MustBeValid:
                        errors += CheckValid(features, resultLayerId, rows, markers);
                        break;
                    case Rule.MustNotOverlap:
                        errors += CheckOverlaps(features, resultLayerId, rows, markers);
                        break;
                    case Rule.MustNotHaveGaps:
                        errors += CheckGaps(features, resultLayerId, gapToleranceMeters, rows, markers);
                        break;
                    case Rule.MustNotHaveDangles:
                        errors += CheckDangles(features, resultLayerId, dangleToleranceMeters, rows, markers);
                        break;
                    case Rule.EndpointsMustBeCoveredBy:
                        if (string.IsNullOrWhiteSpace(coverLayerId))
                        {
                            rows.Add(new AnalysisResultRow
                            {
                                Category = "Topology",
                                Name = "Endpoints covered",
                                Value = "SKIP",
                                Details = "Brak warstwy pokrycia (overlay)."
                            });
                        }
                        else
                        {
                            errors += CheckEndpointsCovered(
                                features, document, coverLayerId!, resultLayerId,
                                dangleToleranceMeters, rows, markers, projectPoints);
                        }
                        break;
                }
            }
        }
        finally
        {
            foreach (var f in features)
                f.Geom.Dispose();
        }

        string summary = errors == 0
            ? $"Topology OK na „{sourceName}” ({ruleList.Count} reguł)."
            : $"Topology: {errors} naruszeń na „{sourceName}” ({ruleList.Count} reguł).";
        return new CheckResult(rows, markers, summary, errors);
    }

    private static int CheckValid(
        List<(string Label, Geometry Geom, DrawingEntity? Entity)> features,
        string resultLayerId,
        List<AnalysisResultRow> rows,
        List<DrawingEntity> markers)
    {
        int errors = 0;
        foreach (var f in features)
        {
            bool ok = f.Geom.IsValid();
            if (ok) continue;
            errors++;
            MapVertex c = CentroidOrFirst(f.Geom);
            markers.Add(Marker(resultLayerId, c, "invalid", f.Label));
            rows.Add(Row("MustBeValid", f.Label, "INVALID", c));
        }

        return errors;
    }

    private static int CheckOverlaps(
        List<(string Label, Geometry Geom, DrawingEntity? Entity)> features,
        string resultLayerId,
        List<AnalysisResultRow> rows,
        List<DrawingEntity> markers)
    {
        int errors = 0;
        for (int i = 0; i < features.Count; i++)
        {
            wkbGeometryType ti = Flatten(features[i].Geom.GetGeometryType());
            if (ti is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
                continue;
            for (int j = i + 1; j < features.Count; j++)
            {
                wkbGeometryType tj = Flatten(features[j].Geom.GetGeometryType());
                if (tj is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
                    continue;
                using Geometry? inter = features[i].Geom.Intersection(features[j].Geom);
                if (inter is null || inter.IsEmpty()) continue;
                double area = SafeArea(inter);
                if (area < 1e-6) continue;
                errors++;
                MapVertex c = CentroidOrFirst(inter);
                markers.Add(Marker(resultLayerId, c, "overlap", $"{features[i].Label}∩{features[j].Label}"));
                rows.Add(Row("MustNotOverlap", $"{features[i].Label} ∩ {features[j].Label}",
                    area.ToString("F3", Inv), c, "m²", area));
            }
        }

        return errors;
    }

    private static int CheckGaps(
        List<(string Label, Geometry Geom, DrawingEntity? Entity)> features,
        string resultLayerId,
        double tolerance,
        List<AnalysisResultRow> rows,
        List<DrawingEntity> markers)
    {
        Geometry? united = null;
        int polyCount = 0;
        foreach (var f in features)
        {
            wkbGeometryType t = Flatten(f.Geom.GetGeometryType());
            if (t is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
                continue;
            polyCount++;
            if (united is null)
                united = f.Geom.Clone();
            else
            {
                Geometry? next = united.Union(f.Geom);
                united.Dispose();
                united = next;
            }
        }

        if (united is null || polyCount < 2)
        {
            united?.Dispose();
            return 0;
        }

        int errors = 0;
        using (united)
        {
            using Geometry? envelope = united.ConvexHull();
            if (envelope is null || envelope.IsEmpty()) return 0;
            using Geometry? gaps = envelope.Difference(united);
            if (gaps is null || gaps.IsEmpty()) return 0;

            foreach (List<MapVertex> ring in AnalysisGeometry.ExtractPolygonRings(gaps))
            {
                double area = DrawingGeometry.PolygonArea(ring);
                // małe szczeliny przy krawędzi hull — filtruj względem tolerancji ~ kwadrat
                double minArea = Math.Max(1e-4, tolerance * tolerance);
                if (area < minArea) continue;
                // bardzo duże „dziury” to często przestrzeń poza działkami — ogranicz do 25% hull
                double hullArea = SafeArea(envelope);
                if (hullArea > 0 && area > hullArea * 0.25) continue;

                errors++;
                double cx = ring.Average(v => v.X);
                double cy = ring.Average(v => v.Y);
                var c = new MapVertex(cx, cy);
                markers.Add(Marker(resultLayerId, c, "gap", $"gap {area:F2}"));
                rows.Add(Row("MustNotHaveGaps", "Szczelina", area.ToString("F3", Inv), c, "m²", area));
            }
        }

        return errors;
    }

    private static int CheckDangles(
        List<(string Label, Geometry Geom, DrawingEntity? Entity)> features,
        string resultLayerId,
        double tolerance,
        List<AnalysisResultRow> rows,
        List<DrawingEntity> markers)
    {
        var endpoints = new List<(string Label, MapVertex V)>();
        foreach (var f in features)
        {
            foreach (MapVertex ep in CollectLineEndpoints(f.Geom))
                endpoints.Add((f.Label, ep));
        }

        if (endpoints.Count == 0) return 0;

        int errors = 0;
        double tol2 = Math.Max(1e-8, tolerance * tolerance);
        for (int i = 0; i < endpoints.Count; i++)
        {
            int hits = 0;
            for (int j = 0; j < endpoints.Count; j++)
            {
                if (i == j) continue;
                double dx = endpoints[i].V.X - endpoints[j].V.X;
                double dy = endpoints[i].V.Y - endpoints[j].V.Y;
                if (dx * dx + dy * dy <= tol2) hits++;
            }

            if (hits > 0) continue;
            errors++;
            markers.Add(Marker(resultLayerId, endpoints[i].V, "dangle", endpoints[i].Label));
            rows.Add(Row("MustNotHaveDangles", endpoints[i].Label, "DANGLE", endpoints[i].V));
        }

        return errors;
    }

    private static int CheckEndpointsCovered(
        List<(string Label, Geometry Geom, DrawingEntity? Entity)> features,
        DrawingDocument document,
        string coverLayerId,
        string resultLayerId,
        double tolerance,
        List<AnalysisResultRow> rows,
        List<DrawingEntity> markers,
        IReadOnlyList<SurveyPoint>? projectPoints)
    {
        using Geometry? cover = AnalysisGeometry.CollectLayerGeometries(document, coverLayerId, projectPoints);
        if (cover is null)
        {
            rows.Add(new AnalysisResultRow
            {
                Category = "Topology",
                Name = "Endpoints covered",
                Value = "SKIP",
                Details = "Warstwa pokrycia pusta."
            });
            return 0;
        }

        using (cover)
        {
            int errors = 0;
            foreach (var f in features)
            {
                foreach (MapVertex ep in CollectLineEndpoints(f.Geom))
                {
                    using var pt = new Geometry(wkbGeometryType.wkbPoint);
                    pt.AddPoint_2D(ep.X, ep.Y);
                    double dist = cover.Distance(pt);
                    if (dist <= tolerance) continue;
                    errors++;
                    markers.Add(Marker(resultLayerId, ep, "uncovered", f.Label));
                    rows.Add(Row("EndpointsMustBeCoveredBy", f.Label, dist.ToString("F3", Inv), ep, "m", dist));
                }
            }

            return errors;
        }
    }

    private static IEnumerable<MapVertex> CollectLineEndpoints(Geometry geom)
    {
        wkbGeometryType t = Flatten(geom.GetGeometryType());
        if (t == wkbGeometryType.wkbLineString)
        {
            int n = geom.GetPointCount();
            if (n < 2) yield break;
            yield return new MapVertex(geom.GetX(0), geom.GetY(0));
            yield return new MapVertex(geom.GetX(n - 1), geom.GetY(n - 1));
        }
        else if (t is wkbGeometryType.wkbMultiLineString or wkbGeometryType.wkbGeometryCollection)
        {
            for (int i = 0; i < geom.GetGeometryCount(); i++)
            {
                foreach (MapVertex v in CollectLineEndpoints(geom.GetGeometryRef(i)))
                    yield return v;
            }
        }
    }

    private static DrawingEntity Marker(string layerId, MapVertex v, string kind, string label) => new()
    {
        LayerId = layerId,
        Kind = DrawingEntityKind.Point,
        Vertices = [v.Clone()],
        Text = kind,
        ObjectCode = "TOPO_ERR",
        Attributes =
        {
            ["rule"] = kind,
            ["label"] = label,
            ["x"] = v.X.ToString("G17", Inv),
            ["y"] = v.Y.ToString("G17", Inv)
        }
    };

    private static AnalysisResultRow Row(
        string rule, string name, string value, MapVertex at, string unit = "", double? numeric = null) =>
        new()
        {
            Category = "Topology",
            Name = $"{rule}: {name}",
            Value = value,
            Unit = unit,
            Details = $"{at.X:F3};{at.Y:F3}",
            NumericValue = numeric
        };

    private static MapVertex CentroidOrFirst(Geometry g)
    {
        try
        {
            using Geometry? c = g.Centroid();
            if (c is not null && !c.IsEmpty())
                return new MapVertex(c.GetX(0), c.GetY(0));
        }
        catch
        {
            // fallback poniżej
        }

        if (g.GetPointCount() > 0)
            return new MapVertex(g.GetX(0), g.GetY(0));
        return new MapVertex(0, 0);
    }

    private static double SafeArea(Geometry g)
    {
        try { return Math.Abs(g.GetArea()); }
        catch { return 0; }
    }

    private static wkbGeometryType Flatten(wkbGeometryType type) =>
        (wkbGeometryType)((int)type & 0xFF);
}
