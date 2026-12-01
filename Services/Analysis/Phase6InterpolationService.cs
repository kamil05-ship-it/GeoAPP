using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Faza 6 — interpolacje: contours→DEM (reverse) oraz densify warstwic z atrybutem H.
/// </summary>
public static class Phase6InterpolationService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct ToolboxResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary,
        HeightGrid? Grid);

    /// <summary>
    /// Odwrotna interpolacja: warstwice (linie z atrybutem H / text) → DEM (TIN/IDW).
    /// </summary>
    public static ToolboxResult ContoursToDem(
        DrawingDocument document,
        string contourLayerId,
        double cellSizeMeters,
        string? heightAttribute = "h",
        TinInterpolationService.Method method = TinInterpolationService.Method.Tin)
    {
        if (!(cellSizeMeters > 0))
            throw new ArgumentOutOfRangeException(nameof(cellSizeMeters));

        var samples = new List<SurveyPoint>();
        int idx = 0;
        foreach (DrawingEntity e in document.Entities.Where(e =>
                     e.LayerId == contourLayerId &&
                     e.Vertices.Count >= 2 &&
                     e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline))
        {
            if (!TryResolveHeight(e, heightAttribute, out double h))
                continue;

            // próbkuj wierzchołki + midpoints rzadko
            for (int i = 0; i < e.Vertices.Count; i++)
            {
                idx++;
                MapVertex v = e.Vertices[i];
                samples.Add(new SurveyPoint(
                    $"c{idx}",
                    v.X.ToString("G17", Inv),
                    v.Y.ToString("G17", Inv),
                    h.ToString("G17", Inv),
                    ""));
            }
        }

        if (samples.Count < 3)
            return new ToolboxResult([], [],
                "Contours→DEM: potrzeba ≥3 punktów z H na warstwicach.", null);

        HeightGrid grid = TinInterpolationService.BuildGrid(samples, method, cellSizeMeters);
        var rows = DemHeightService.GridSummary(grid).ToList();
        rows.Insert(0, new AnalysisResultRow
        {
            Category = "ContoursToDem",
            Name = "Samples",
            Value = samples.Count.ToString(Inv),
            Unit = "pkt",
            Details = method.ToString(),
            NumericValue = samples.Count
        });

        return new ToolboxResult([], rows,
            $"Contours→DEM ({method}): {samples.Count} próbek, grid {grid.Columns}×{grid.Rows}.",
            grid);
    }

    /// <summary>
    /// Warstwice z DEM z atrybutem H (do reverse Contours→DEM).
    /// </summary>
    public static ToolboxResult ContoursFromDemLabeled(
        HeightGrid dem,
        double intervalMeters,
        string resultLayerId)
    {
        ContourService.ContourResult contours =
            ContourService.GenerateFromGrid(dem, resultLayerId, intervalMeters);
        foreach (DrawingEntity e in contours.Polylines)
        {
            if (e.Attributes.TryGetValue("contour", out string? c) && !e.Attributes.ContainsKey("h"))
                e.Attributes["h"] = c;
        }

        return new ToolboxResult(contours.Polylines, contours.Rows, contours.Summary, dem);
    }

    private static bool TryResolveHeight(DrawingEntity e, string? attr, out double h)
    {
        h = 0;
        if (!string.IsNullOrWhiteSpace(attr) &&
            e.Attributes.TryGetValue(attr!, out string? s) &&
            double.TryParse(s.Replace(',', '.'), NumberStyles.Float, Inv, out h))
            return true;

        if (e.Attributes.TryGetValue("H", out string? hs) &&
            double.TryParse(hs.Replace(',', '.'), NumberStyles.Float, Inv, out h))
            return true;

        if (!string.IsNullOrWhiteSpace(e.Text) &&
            double.TryParse(e.Text.Replace(',', '.'), NumberStyles.Float, Inv, out h))
            return true;

        return false;
    }
}
