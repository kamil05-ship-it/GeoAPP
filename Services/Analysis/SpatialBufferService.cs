using System;
using System.Collections.Generic;
using System.Globalization;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;
using OSGeo.OGR;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Bufory wokół P/L/A (jak QGIS Buffer) — odległość + tryb dwustronny / jednostronny dla linii.
/// Jednostronny: własny offset polilinii (lewa/prawa normalna), nie port GEOS single-sided.
/// </summary>
public static class SpatialBufferService
{
    public const int DefaultQuadrantSegments = 8;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Strona bufora względem kierunku linii (jak QGIS „End cap / Side”).</summary>
    public enum BufferSide
    {
        /// <summary>Obie strony (klasyczny Buffer).</summary>
        Both = 0,
        /// <summary>Lewa strona względem kierunku wierzchołków.</summary>
        Left = 1,
        /// <summary>Prawa strona względem kierunku wierzchołków.</summary>
        Right = 2
    }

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
        int quadrantSegments = DefaultQuadrantSegments,
        BufferSide side = BufferSide.Both)
    {
        if (distanceMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(distanceMeters), "Odległość bufora musi być > 0.");

        AnalysisGeometry.EnsureGdal();
        DrawingLayer? sourceLayer = document.FindLayer(sourceLayerId);
        string sourceName = sourceLayer?.Name ?? sourceLayerId;

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int oneSided = 0;
        int bothFallback = 0;

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(
                     document, sourceLayerId, projectPoints))
        {
            using (geom)
            {
                Geometry? buffered = BufferGeometry(geom, distanceMeters, quadrantSegments, side,
                    out bool usedOneSided);
                if (buffered is null)
                    continue;

                using (buffered)
                {
                    if (usedOneSided) oneSided++;
                    else if (side != BufferSide.Both) bothFallback++;

                    List<DrawingEntity> parts = AnalysisGeometry.ToPolygonEntities(
                        buffered, resultLayerId, "Buffer", $"{sourceName}:{label}");
                    foreach (DrawingEntity part in parts)
                    {
                        part.Attributes["buffer_m"] = distanceMeters.ToString("F3", Inv);
                        part.Attributes["buffer_side"] = SideLabel(side);
                        entities.Add(part);
                        double area = DrawingGeometry.PolygonArea(part.Vertices);
                        double peri = DrawingGeometry.PolygonPerimeter(part.Vertices);
                        rows.Add(new AnalysisResultRow
                        {
                            Category = "Bufor",
                            Name = $"{sourceName} / {label}",
                            Value = area.ToString("F3", Inv),
                            Unit = "m²",
                            Details =
                                $"r={distanceMeters:F2} m; strona={SideLabel(side)}; L={peri:F3} m; wierzchołki={part.Vertices.Count}",
                            EntityId = part.Id,
                            NumericValue = area
                        });
                    }
                }
            }
        }

        string sideNote = side == BufferSide.Both
            ? ""
            : $" strona={SideLabel(side)} (linii jednostronnych={oneSided}" +
              (bothFallback > 0 ? $", P/A→dwustronny={bothFallback}" : "") + ")";
        string summary = entities.Count == 0
            ? $"Bufor {distanceMeters:F2} m{sideNote}: brak geometrii na warstwie „{sourceName}”."
            : $"Bufor {distanceMeters:F2} m{sideNote}: {entities.Count} poligon(ów) z warstwy „{sourceName}”.";
        return new BufferResult(entities, rows, summary);
    }

    internal static Geometry? BufferGeometry(
        Geometry geom,
        double distanceMeters,
        int quadrantSegments,
        BufferSide side,
        out bool usedOneSided)
    {
        usedOneSided = false;
        wkbGeometryType flat = Flatten(geom.GetGeometryType());
        bool isLine = flat is wkbGeometryType.wkbLineString or wkbGeometryType.wkbMultiLineString;

        if (side != BufferSide.Both && isLine)
        {
            Geometry? one = TryOneSidedLineBuffer(geom, distanceMeters, side == BufferSide.Left);
            if (one is not null)
            {
                usedOneSided = true;
                return one;
            }
        }

        Geometry? both = geom.Buffer(distanceMeters, quadrantSegments);
        if (both is null || both.IsEmpty())
        {
            both?.Dispose();
            return null;
        }

        return both;
    }

    /// <summary>
    /// Jednostronny bufor linii: poligon = oryginał + offset w lewo/prawo (jak QGIS single-sided, własna geometria).
    /// </summary>
    private static Geometry? TryOneSidedLineBuffer(Geometry geom, double distanceMeters, bool left)
    {
        wkbGeometryType flat = Flatten(geom.GetGeometryType());
        if (flat == wkbGeometryType.wkbMultiLineString)
        {
            Geometry? united = null;
            for (int i = 0; i < geom.GetGeometryCount(); i++)
            {
                Geometry? part = TryOneSidedLineBuffer(geom.GetGeometryRef(i), distanceMeters, left);
                if (part is null) continue;
                if (united is null)
                    united = part;
                else
                {
                    Geometry? next = united.Union(part);
                    united.Dispose();
                    part.Dispose();
                    united = next;
                }
            }

            return united is null || united.IsEmpty() ? null : united;
        }

        if (flat != wkbGeometryType.wkbLineString)
            return null;

        int n = geom.GetPointCount();
        if (n < 2) return null;

        var verts = new List<MapVertex>(n);
        for (int i = 0; i < n; i++)
            verts.Add(new MapVertex(geom.GetX(i), geom.GetY(i)));

        double signed = left ? distanceMeters : -distanceMeters;
        List<MapVertex> offset = DrawingGeometry.OffsetPolyline(verts, signed);
        if (offset.Count < 2) return null;

        var ring = new List<MapVertex>(verts.Count + offset.Count);
        ring.AddRange(verts);
        for (int i = offset.Count - 1; i >= 0; i--)
            ring.Add(offset[i]);

        if (DrawingGeometry.PolygonArea(ring) < 1e-9)
            return null;

        // OGR Buffer(0) czyści samoprzecięcia przy ostrych załamaniach
        using Geometry poly = AnalysisGeometry.PolygonFromRing(ring);
        Geometry? cleaned = poly.Buffer(0, DefaultQuadrantSegments);
        if (cleaned is null || cleaned.IsEmpty())
        {
            cleaned?.Dispose();
            return poly.Clone();
        }

        return cleaned;
    }

    private static string SideLabel(BufferSide side) => side switch
    {
        BufferSide.Left => "lewa",
        BufferSide.Right => "prawa",
        _ => "dwustronny"
    };

    private static wkbGeometryType Flatten(wkbGeometryType type) =>
        (wkbGeometryType)((int)type & 0xFF);
}
