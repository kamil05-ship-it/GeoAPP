using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Twardsza topologia działek przy zapisie: brak samoprzecięć + wspólne wierzchołki z sąsiadami
/// (inspiracja ewidencji/CAD, nie port silnika topologii QGIS).
/// </summary>
public static class ParcelTopology
{
    public readonly record struct SnapResult(
        IReadOnlyList<MapVertex> Vertices,
        int SnappedCount,
        string Message);

    /// <summary>
    /// Przyciąga wierzchołki nowego pierścienia do istniejących wierzchołków działek w tolerancji.
    /// </summary>
    public static SnapResult SnapSharedVertices(
        IReadOnlyList<MapVertex> candidates,
        IEnumerable<DrawingParcel> existingParcels,
        double toleranceMeters)
    {
        if (candidates.Count == 0)
            return new SnapResult([], 0, "Brak wierzchołków.");

        double tol = Math.Max(1e-6, toleranceMeters);
        var anchors = new List<MapVertex>();
        foreach (DrawingParcel p in existingParcels)
        {
            foreach (MapVertex v in p.Vertices)
                anchors.Add(v);
        }

        var result = new List<MapVertex>(candidates.Count);
        int snapped = 0;
        foreach (MapVertex c in candidates)
        {
            MapVertex best = c.Clone();
            double bestD = tol;
            bool hit = false;
            foreach (MapVertex a in anchors)
            {
                double d = DrawingGeometry.Distance(c, a);
                if (d <= bestD)
                {
                    bestD = d;
                    best = a.Clone();
                    hit = true;
                }
            }

            if (hit) snapped++;
            result.Add(best);
        }

        string msg = snapped == 0
            ? "Brak wspólnych wierzchołków w tolerancji."
            : $"Wspólne wierzchołki: przyciągnięto {snapped}/{candidates.Count} (tol={tol:F3} m).";
        return new SnapResult(result, snapped, msg);
    }

    public static bool TryValidateParcelRing(IReadOnlyList<MapVertex> ring, out string error)
    {
        if (ring.Count < 3)
        {
            error = "Działka wymaga co najmniej 3 wierzchołków.";
            return false;
        }

        if (DrawingGeometry.HasSelfIntersection(ring))
        {
            error = "Działka ma samoprzecięcia — popraw wierzchołki.";
            return false;
        }

        if (DrawingGeometry.PolygonArea(ring) < 1e-6)
        {
            error = "Powierzchnia działki jest zbyt mała (zerowa).";
            return false;
        }

        error = "";
        return true;
    }
}
