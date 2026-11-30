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
/// Warstwice / izoliny z punktów z wysokością (siatka IDW + marching squares) — jak Contour w QGIS.
/// </summary>
public static class ContourService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct ContourResult(
        IReadOnlyList<DrawingEntity> Polylines,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static ContourResult GenerateFromProjectPoints(
        IReadOnlyList<SurveyPoint> points,
        string resultLayerId,
        double intervalMeters,
        double? cellSizeMeters = null,
        int idwPower = 2,
        int idwNeighbors = 8)
    {
        if (intervalMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(intervalMeters), "Interwał warstwic musi być > 0.");

        var samples = new List<(double X, double Y, double H)>();
        foreach (SurveyPoint sp in points)
        {
            if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
            if (!double.TryParse(sp.H.Replace(',', '.'), NumberStyles.Float, Inv, out double h)) continue;
            if (!double.IsFinite(h)) continue;
            samples.Add((v.X, v.Y, h));
        }

        if (samples.Count < 3)
            throw new InvalidOperationException("Warstwice wymagają ≥3 punktów projektu z wysokością H.");

        double minX = samples.Min(s => s.X), maxX = samples.Max(s => s.X);
        double minY = samples.Min(s => s.Y), maxY = samples.Max(s => s.Y);
        double minH = samples.Min(s => s.H), maxH = samples.Max(s => s.H);
        double span = Math.Max(maxX - minX, maxY - minY);
        double cell = cellSizeMeters ?? Math.Max(span / 80.0, 0.5);
        if (span < 1e-6) cell = Math.Max(intervalMeters, 1.0);

        // padding
        minX -= cell; maxX += cell; minY -= cell; maxY += cell;
        int cols = Math.Max(2, (int)Math.Ceiling((maxX - minX) / cell) + 1);
        int rows = Math.Max(2, (int)Math.Ceiling((maxY - minY) / cell) + 1);
        cols = Math.Min(cols, 250);
        rows = Math.Min(rows, 250);

        var grid = new double[rows, cols];
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            double x = minX + c * cell;
            double y = minY + r * cell;
            grid[r, c] = Idw(x, y, samples, idwPower, idwNeighbors);
        }

        double startLevel = Math.Ceiling(minH / intervalMeters) * intervalMeters;
        var polylines = new List<DrawingEntity>();
        var resultRows = new List<AnalysisResultRow>();
        int levelCount = 0;

        for (double level = startLevel; level <= maxH + 1e-9; level += intervalMeters)
        {
            levelCount++;
            var segs = MarchingSquares(grid, minX, minY, cell, level);
            var chains = MergeSegments(segs);
            int part = 0;
            foreach (List<MapVertex> chain in chains)
            {
                if (chain.Count < 2) continue;
                part++;
                var entity = new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polyline,
                    Vertices = chain,
                    ObjectCode = "ANALIZA_WARSTWICA",
                    Text = level.ToString("F2", Inv),
                    Attributes =
                    {
                        ["contour"] = level.ToString("F3", Inv),
                        ["interval"] = intervalMeters.ToString("F3", Inv)
                    }
                };
                polylines.Add(entity);
                resultRows.Add(new AnalysisResultRow
                {
                    Category = "Warstwica",
                    Name = $"H={level.ToString("F2", Inv)} m",
                    Value = DrawingGeometry.PolylineLength(chain).ToString("F3", Inv),
                    Unit = "m",
                    Details = $"część {part}; wierzchołki={chain.Count}",
                    EntityId = entity.Id,
                    NumericValue = level
                });
            }
        }

        string summary = polylines.Count == 0
            ? $"Warstwice: brak linii (H {minH:F2}–{maxH:F2}, interwał {intervalMeters:F2})."
            : $"Warstwice: {polylines.Count} odcinków, {levelCount} poziomów (H {minH:F2}–{maxH:F2}, Δ={intervalMeters:F2} m, cell={cell:F2}).";
        return new ContourResult(polylines, resultRows, summary);
    }

    private static double Idw(
        double x, double y,
        List<(double X, double Y, double H)> samples,
        int power,
        int neighbors)
    {
        var dists = samples
            .Select(s =>
            {
                double dx = s.X - x, dy = s.Y - y;
                double d2 = dx * dx + dy * dy;
                return (s.H, D2: d2);
            })
            .OrderBy(t => t.D2)
            .Take(Math.Min(neighbors, samples.Count))
            .ToList();

        if (dists[0].D2 < 1e-18)
            return dists[0].H;

        double num = 0, den = 0;
        foreach (var (h, d2) in dists)
        {
            double w = 1.0 / Math.Pow(Math.Sqrt(d2), power);
            num += w * h;
            den += w;
        }

        return den > 0 ? num / den : dists[0].H;
    }

    private static List<(MapVertex A, MapVertex B)> MarchingSquares(
        double[,] grid, double originX, double originY, double cell, double level)
    {
        int rows = grid.GetLength(0);
        int cols = grid.GetLength(1);
        var segs = new List<(MapVertex A, MapVertex B)>();

        for (int r = 0; r < rows - 1; r++)
        for (int c = 0; c < cols - 1; c++)
        {
            double v00 = grid[r, c];
            double v10 = grid[r, c + 1];
            double v01 = grid[r + 1, c];
            double v11 = grid[r + 1, c + 1];
            int code = 0;
            if (v00 >= level) code |= 1;
            if (v10 >= level) code |= 2;
            if (v11 >= level) code |= 4;
            if (v01 >= level) code |= 8;
            if (code is 0 or 15) continue;

            MapVertex bottom = Lerp(originX + c * cell, originY + r * cell,
                originX + (c + 1) * cell, originY + r * cell, v00, v10, level);
            MapVertex right = Lerp(originX + (c + 1) * cell, originY + r * cell,
                originX + (c + 1) * cell, originY + (r + 1) * cell, v10, v11, level);
            MapVertex top = Lerp(originX + c * cell, originY + (r + 1) * cell,
                originX + (c + 1) * cell, originY + (r + 1) * cell, v01, v11, level);
            MapVertex left = Lerp(originX + c * cell, originY + r * cell,
                originX + c * cell, originY + (r + 1) * cell, v00, v01, level);

            switch (code)
            {
                case 1: case 14: segs.Add((left, bottom)); break;
                case 2: case 13: segs.Add((bottom, right)); break;
                case 3: case 12: segs.Add((left, right)); break;
                case 4: case 11: segs.Add((right, top)); break;
                case 5:
                    segs.Add((left, top));
                    segs.Add((bottom, right));
                    break;
                case 6: case 9: segs.Add((bottom, top)); break;
                case 7: case 8: segs.Add((left, top)); break;
                case 10:
                    segs.Add((left, bottom));
                    segs.Add((right, top));
                    break;
            }
        }

        return segs;
    }

    private static MapVertex Lerp(double x0, double y0, double x1, double y1, double v0, double v1, double level)
    {
        double t = Math.Abs(v1 - v0) < 1e-12 ? 0.5 : (level - v0) / (v1 - v0);
        t = Math.Clamp(t, 0, 1);
        return new MapVertex(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t);
    }

    private static List<List<MapVertex>> MergeSegments(List<(MapVertex A, MapVertex B)> segs)
    {
        const double eps = 1e-4;
        var unused = segs.ToList();
        var chains = new List<List<MapVertex>>();

        while (unused.Count > 0)
        {
            var (a, b) = unused[^1];
            unused.RemoveAt(unused.Count - 1);
            var chain = new List<MapVertex> { a, b };
            bool grew;
            do
            {
                grew = false;
                for (int i = unused.Count - 1; i >= 0; i--)
                {
                    var (sa, sb) = unused[i];
                    if (Near(chain[^1], sa, eps)) { chain.Add(sb); unused.RemoveAt(i); grew = true; }
                    else if (Near(chain[^1], sb, eps)) { chain.Add(sa); unused.RemoveAt(i); grew = true; }
                    else if (Near(chain[0], sa, eps)) { chain.Insert(0, sb); unused.RemoveAt(i); grew = true; }
                    else if (Near(chain[0], sb, eps)) { chain.Insert(0, sa); unused.RemoveAt(i); grew = true; }
                }
            } while (grew);

            chains.Add(chain);
        }

        return chains;
    }

    private static bool Near(MapVertex a, MapVertex b, double eps) =>
        Math.Abs(a.X - b.X) <= eps && Math.Abs(a.Y - b.Y) <= eps;
}
