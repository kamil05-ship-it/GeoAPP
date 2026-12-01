using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;
using OSGeo.OGR;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// QGIS-like Rasterize / Polygonize / Warp DEM (Faza 2 P0) — HeightGrid + OGR, nie GDAL Processing.
/// </summary>
public static class RasterConvertService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct PolygonizeResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    /// <summary>Wypala wartość atrybutu / stałą na siatkę (jak Rasterize).</summary>
    public static HeightGrid Rasterize(
        DrawingDocument document,
        string layerId,
        double cellSizeMeters,
        double burnValue = 1.0,
        string? attributeName = null,
        double? padMeters = null)
    {
        if (cellSizeMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(cellSizeMeters), "Rozmiar komórki musi być > 0.");

        AnalysisGeometry.EnsureGdal();
        var features = new List<(Geometry Geom, double Value)>();
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
        {
            Geometry? g = AnalysisGeometry.EntityToOgr(e);
            if (g is null) continue;
            double val = burnValue;
            if (!string.IsNullOrWhiteSpace(attributeName) &&
                e.Attributes.TryGetValue(attributeName, out string? raw) &&
                double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, Inv, out double parsed))
                val = parsed;

            ExpandBounds(e.Vertices, ref minX, ref minY, ref maxX, ref maxY);
            features.Add((g, val));
        }

        foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId))
        {
            Geometry? g = AnalysisGeometry.ParcelToOgr(p);
            if (g is null) continue;
            ExpandBounds(p.Vertices, ref minX, ref minY, ref maxX, ref maxY);
            features.Add((g, burnValue));
        }

        if (features.Count == 0)
            throw new InvalidOperationException("Rasterize: brak geometrii na warstwie.");

        double pad = padMeters ?? cellSizeMeters;
        minX -= pad; minY -= pad; maxX += pad; maxY += pad;
        int cols = Math.Clamp((int)Math.Ceiling((maxX - minX) / cellSizeMeters) + 1, 2, 800);
        int rows = Math.Clamp((int)Math.Ceiling((maxY - minY) / cellSizeMeters) + 1, 2, 800);

        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        double minV = double.PositiveInfinity, maxV = double.NegativeInfinity;
        int burned = 0;

        try
        {
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                double x = minX + c * cellSizeMeters;
                double y = minY + r * cellSizeMeters;
                using var pt = new Geometry(wkbGeometryType.wkbPoint);
                pt.AddPoint_2D(x, y);
                foreach (var (geom, val) in features)
                {
                    if (!geom.Contains(pt) && !geom.Intersect(pt)) continue;
                    values[r, c] = val;
                    has[r, c] = true;
                    burned++;
                    minV = Math.Min(minV, val);
                    maxV = Math.Max(maxV, val);
                    break;
                }
            }
        }
        finally
        {
            foreach (var (g, _) in features)
                g.Dispose();
        }

        return new HeightGrid
        {
            OriginX = minX,
            OriginY = minY,
            CellSize = cellSizeMeters,
            Columns = cols,
            Rows = rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(minV) ? minV : 0,
            MaxH = double.IsFinite(maxV) ? maxV : 0,
            Source = $"Rasterize burned={burned} cell={cellSizeMeters:F3}"
        };
    }

    /// <summary>Grupuje sąsiednie komórki o tej samej wartości (po zaokrągleniu) w poligony.</summary>
    public static PolygonizeResult Polygonize(HeightGrid grid, string resultLayerId, double valueTolerance = 1e-3)
    {
        if (grid.Columns < 1 || grid.Rows < 1)
            throw new InvalidOperationException("Polygonize: pusta siatka.");

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        var visited = new bool[grid.Rows, grid.Columns];
        int regions = 0;

        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c] || visited[r, c]) continue;
            double seed = grid.Values[r, c];
            var cells = new List<(int R, int C)>();
            var q = new Queue<(int R, int C)>();
            q.Enqueue((r, c));
            visited[r, c] = true;

            while (q.Count > 0)
            {
                var (cr, cc) = q.Dequeue();
                cells.Add((cr, cc));
                TryNeighbor(cr - 1, cc);
                TryNeighbor(cr + 1, cc);
                TryNeighbor(cr, cc - 1);
                TryNeighbor(cr, cc + 1);

                void TryNeighbor(int nr, int nc)
                {
                    if (nr < 0 || nc < 0 || nr >= grid.Rows || nc >= grid.Columns) return;
                    if (visited[nr, nc] || !grid.HasValue[nr, nc]) return;
                    if (Math.Abs(grid.Values[nr, nc] - seed) > valueTolerance) return;
                    visited[nr, nc] = true;
                    q.Enqueue((nr, nc));
                }
            }

            if (cells.Count == 0) continue;
            regions++;

            int minR = cells.Min(x => x.R), maxR = cells.Max(x => x.R);
            int minC = cells.Min(x => x.C), maxC = cells.Max(x => x.C);
            // MVP: bounding rectangle of region (full contouring later)
            var ring = new List<MapVertex>
            {
                new(grid.OriginX + minC * grid.CellSize, grid.OriginY + minR * grid.CellSize),
                new(grid.OriginX + (maxC + 1) * grid.CellSize, grid.OriginY + minR * grid.CellSize),
                new(grid.OriginX + (maxC + 1) * grid.CellSize, grid.OriginY + (maxR + 1) * grid.CellSize),
                new(grid.OriginX + minC * grid.CellSize, grid.OriginY + (maxR + 1) * grid.CellSize)
            };

            var ent = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = ring,
                ObjectCode = "ANALIZA_POLYGONIZE",
                Attributes =
                {
                    ["analysis"] = "Polygonize",
                    ["value"] = seed.ToString("G6", Inv),
                    ["cells"] = cells.Count.ToString(Inv)
                }
            };
            entities.Add(ent);
            rows.Add(new AnalysisResultRow
            {
                Category = "Polygonize",
                Name = $"R{regions}",
                Value = seed.ToString("G6", Inv),
                Unit = "",
                Details = $"komórek={cells.Count} (bbox)",
                EntityId = ent.Id,
                NumericValue = seed
            });
        }

        string summary = regions == 0
            ? "Polygonize: brak regionów z wartościami."
            : $"Polygonize: {regions} region(ów) → poligony bbox (MVP).";
        return new PolygonizeResult(entities, rows, summary);
    }

    /// <summary>
    /// Warp / reproject siatki: nowa siatka w EPSG docelowym (resampling nearest).
    /// HeightGrid OriginX/Y i Sample używają tej samej konwencji co MapVertex (X,Y z projektu).
    /// </summary>
    public static HeightGrid Warp(
        HeightGrid source,
        int sourceEpsg,
        int targetEpsg,
        double? cellSizeMeters = null)
    {
        if (sourceEpsg == targetEpsg)
            return CloneGrid(source, source.Source + " (warp identity)");

        // corners of source in target CRS (X,Y jak w projekcie = northing,easting → Transform(X,Y))
        var corners = new (double X, double Y)[]
        {
            MapToTarget(source.OriginX, source.OriginY),
            MapToTarget(source.OriginX + source.Columns * source.CellSize, source.OriginY),
            MapToTarget(source.OriginX, source.OriginY + source.Rows * source.CellSize),
            MapToTarget(source.OriginX + source.Columns * source.CellSize, source.OriginY + source.Rows * source.CellSize)
        };

        double minX = corners.Min(c => c.X), maxX = corners.Max(c => c.X);
        double minY = corners.Min(c => c.Y), maxY = corners.Max(c => c.Y);
        double cell = cellSizeMeters ?? source.CellSize;
        if (cell <= 0) cell = 1;
        int cols = Math.Clamp((int)Math.Ceiling((maxX - minX) / cell) + 1, 2, 800);
        int rows = Math.Clamp((int)Math.Ceiling((maxY - minY) / cell) + 1, 2, 800);

        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;

        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            double tx = minX + c * cell;
            double ty = minY + r * cell;
            var (sx, sy, _) = CoordinateTransformService.Transform(tx, ty, targetEpsg, sourceEpsg);
            if (!source.TrySample(sx, sy, out double h)) continue;
            values[r, c] = h;
            has[r, c] = true;
            minH = Math.Min(minH, h);
            maxH = Math.Max(maxH, h);
        }

        return new HeightGrid
        {
            OriginX = minX,
            OriginY = minY,
            CellSize = cell,
            Columns = cols,
            Rows = rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(minH) ? minH : 0,
            MaxH = double.IsFinite(maxH) ? maxH : 0,
            Source = $"Warp EPSG:{sourceEpsg}→{targetEpsg}; {source.Source}"
        };

        (double X, double Y) MapToTarget(double x, double y)
        {
            var (xn, ye, _) = CoordinateTransformService.Transform(x, y, sourceEpsg, targetEpsg);
            return (xn, ye);
        }
    }

    /// <summary>Wypełnienie dziur NoData średnią sąsiadów (Metashape-like hole fill lite).</summary>
    public static HeightGrid FillHoles(HeightGrid source, int iterations = 3)
    {
        int iter = Math.Clamp(iterations, 1, 12);
        var values = (double[,])source.Values.Clone();
        var has = (bool[,])source.HasValue.Clone();

        for (int k = 0; k < iter; k++)
        {
            var nextV = (double[,])values.Clone();
            var nextH = (bool[,])has.Clone();
            for (int r = 0; r < source.Rows; r++)
            for (int c = 0; c < source.Columns; c++)
            {
                if (has[r, c]) continue;
                double sum = 0;
                int n = 0;
                for (int dr = -1; dr <= 1; dr++)
                for (int dc = -1; dc <= 1; dc++)
                {
                    if (dr == 0 && dc == 0) continue;
                    int rr = r + dr, cc = c + dc;
                    if (rr < 0 || cc < 0 || rr >= source.Rows || cc >= source.Columns) continue;
                    if (!has[rr, cc]) continue;
                    sum += values[rr, cc];
                    n++;
                }

                if (n == 0) continue;
                nextV[r, c] = sum / n;
                nextH[r, c] = true;
            }

            values = nextV;
            has = nextH;
        }

        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int r = 0; r < source.Rows; r++)
        for (int c = 0; c < source.Columns; c++)
        {
            if (!has[r, c]) continue;
            min = Math.Min(min, values[r, c]);
            max = Math.Max(max, values[r, c]);
        }

        return new HeightGrid
        {
            OriginX = source.OriginX,
            OriginY = source.OriginY,
            CellSize = source.CellSize,
            Columns = source.Columns,
            Rows = source.Rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(min) ? min : source.MinH,
            MaxH = double.IsFinite(max) ? max : source.MaxH,
            Source = $"HoleFill×{iter}; {source.Source}"
        };
    }

    private static HeightGrid CloneGrid(HeightGrid g, string source) => new()
    {
        OriginX = g.OriginX,
        OriginY = g.OriginY,
        CellSize = g.CellSize,
        Columns = g.Columns,
        Rows = g.Rows,
        Values = (double[,])g.Values.Clone(),
        HasValue = (bool[,])g.HasValue.Clone(),
        MinH = g.MinH,
        MaxH = g.MaxH,
        Source = source
    };

    private static void ExpandBounds(
        IReadOnlyList<MapVertex> verts,
        ref double minX, ref double minY, ref double maxX, ref double maxY)
    {
        foreach (MapVertex v in verts)
        {
            minX = Math.Min(minX, v.X);
            minY = Math.Min(minY, v.Y);
            maxX = Math.Max(maxX, v.X);
            maxY = Math.Max(maxY, v.Y);
        }
    }
}
