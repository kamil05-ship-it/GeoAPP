using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Brakujące algorytmy przetwarzania mapy: nachylenie rastrowe, wypełnienie zagłębień,
/// viewshed, proximity, gęstość linii, DBSCAN, piksele→poligony, histogram strefowy,
/// kolorowanie topologiczne i narzędzia geometrii.
/// </summary>
public static class MapProcessingGapService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct ToolboxResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public readonly record struct RasterResult(
        HeightGrid Grid,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static HeightGrid ComputeSlopeRaster(HeightGrid dem)
    {
        var values = new double[dem.Rows, dem.Columns];
        var has = new bool[dem.Rows, dem.Columns];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int r = 0; r < dem.Rows; r++)
        for (int c = 0; c < dem.Columns; c++)
        {
            if (!TryDerivatives(dem, r, c, out double dzdx, out double dzdy)) continue;
            double deg = Math.Atan(Math.Sqrt(dzdx * dzdx + dzdy * dzdy)) * 180.0 / Math.PI;
            values[r, c] = deg;
            has[r, c] = true;
            min = Math.Min(min, deg);
            max = Math.Max(max, deg);
        }

        return CloneMeta(dem, values, has, min, max, "Slope °");
    }

    public static HeightGrid FillSinks(HeightGrid dem)
    {
        int rows = dem.Rows, cols = dem.Columns;
        var filled = (double[,])dem.Values.Clone();
        var has = (bool[,])dem.HasValue.Clone();
        var closed = new bool[rows, cols];
        var pq = new PriorityQueue<(int R, int C), double>();

        void Offer(int r, int c)
        {
            if (r < 0 || c < 0 || r >= rows || c >= cols) return;
            if (!has[r, c] || closed[r, c]) return;
            closed[r, c] = true;
            pq.Enqueue((r, c), filled[r, c]);
        }

        for (int r = 0; r < rows; r++)
        {
            Offer(r, 0);
            Offer(r, cols - 1);
        }

        for (int c = 0; c < cols; c++)
        {
            Offer(0, c);
            Offer(rows - 1, c);
        }

        int[] dr = [-1, 1, 0, 0, -1, -1, 1, 1];
        int[] dc = [0, 0, -1, 1, -1, 1, -1, 1];
        while (pq.Count > 0)
        {
            pq.TryDequeue(out var cell, out double elev);
            for (int k = 0; k < 8; k++)
            {
                int nr = cell.R + dr[k], nc = cell.C + dc[k];
                if (nr < 0 || nc < 0 || nr >= rows || nc >= cols) continue;
                if (!has[nr, nc] || closed[nr, nc]) continue;
                closed[nr, nc] = true;
                if (filled[nr, nc] < elev)
                    filled[nr, nc] = elev;
                pq.Enqueue((nr, nc), filled[nr, nc]);
            }
        }

        RecalcMinMax(filled, has, out double min, out double max);
        return CloneMeta(dem, filled, has, min, max, "DEM fill sinks");
    }

    public static HeightGrid Viewshed(HeightGrid dem, double observerX, double observerY, double observerHeight = 1.7, double radiusMeters = 0)
    {
        if (!dem.TrySample(observerX, observerY, out double ground))
            throw new InvalidOperationException("Obserwator poza DEM albo w dziurze rastra.");

        double eye = ground + observerHeight;
        var values = new double[dem.Rows, dem.Columns];
        var has = new bool[dem.Rows, dem.Columns];
        int visible = 0;
        double radius = radiusMeters > 0 ? radiusMeters : Math.Max(dem.Columns, dem.Rows) * dem.CellSize;

        for (int r = 0; r < dem.Rows; r++)
        for (int c = 0; c < dem.Columns; c++)
        {
            if (!dem.HasValue[r, c]) continue;
            double x = dem.OriginX + c * dem.CellSize;
            double y = dem.OriginY + r * dem.CellSize;
            double dist = Math.Sqrt((x - observerX) * (x - observerX) + (y - observerY) * (y - observerY));
            if (dist > radius) continue;
            bool vis = dist < dem.CellSize * 0.6 || LineOfSight(dem, observerX, observerY, eye, x, y, dem.Values[r, c]);
            values[r, c] = vis ? 1 : 0;
            has[r, c] = true;
            if (vis) visible++;
        }

        return CloneMeta(dem, values, has, 0, 1, $"Viewshed visible={visible}");
    }

    public static HeightGrid ProximityRaster(DrawingDocument document, string layerId, HeightGrid template)
    {
        var sources = CollectVertices(document, layerId);
        if (sources.Count == 0)
            throw new InvalidOperationException("Proximity: brak geometrii na warstwie.");

        var values = new double[template.Rows, template.Columns];
        var has = new bool[template.Rows, template.Columns];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int r = 0; r < template.Rows; r++)
        for (int c = 0; c < template.Columns; c++)
        {
            double x = template.OriginX + c * template.CellSize;
            double y = template.OriginY + r * template.CellSize;
            double best = double.PositiveInfinity;
            foreach (MapVertex s in sources)
            {
                double d = DrawingGeometry.Distance(new MapVertex(x, y), s);
                if (d < best) best = d;
            }

            values[r, c] = best;
            has[r, c] = true;
            min = Math.Min(min, best);
            max = Math.Max(max, best);
        }

        return CloneMeta(template, values, has, min, max, "Proximity m");
    }

    public static HeightGrid LineDensity(DrawingDocument document, string layerId, HeightGrid template, double radiusMeters)
    {
        radiusMeters = Math.Max(radiusMeters, template.CellSize);
        var segments = new List<(MapVertex A, MapVertex B)>();
        foreach (DrawingEntity e in document.Entities.Where(x => x.LayerId == layerId))
        {
            foreach (var seg in DrawingGeometry.EnumerateSegments(e))
                segments.Add(seg);
        }

        if (segments.Count == 0)
            throw new InvalidOperationException("Gęstość linii: brak linii na warstwie.");

        var values = new double[template.Rows, template.Columns];
        var has = new bool[template.Rows, template.Columns];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        double area = Math.PI * radiusMeters * radiusMeters;
        for (int r = 0; r < template.Rows; r++)
        for (int c = 0; c < template.Columns; c++)
        {
            var p = new MapVertex(template.OriginX + c * template.CellSize, template.OriginY + r * template.CellSize);
            double length = 0;
            foreach (var (a, b) in segments)
            {
                if (DrawingGeometry.DistanceToPolyline(p, [a, b], false) <= radiusMeters)
                    length += DrawingGeometry.Distance(a, b);
            }

            double dens = length / area;
            values[r, c] = dens;
            has[r, c] = true;
            min = Math.Min(min, dens);
            max = Math.Max(max, dens);
        }

        return CloneMeta(template, values, has, min, max, "Line density");
    }

    public static ToolboxResult Dbscan(DrawingDocument document, string layerId, string resultLayerId, double epsMeters, int minPoints)
    {
        epsMeters = Math.Max(epsMeters, 0.01);
        minPoints = Math.Max(minPoints, 2);
        var pts = document.Entities
            .Where(e => e.LayerId == layerId && e.Vertices.Count >= 1)
            .Select(e => (Entity: e, P: e.Vertices[0]))
            .ToList();
        if (pts.Count == 0)
            throw new InvalidOperationException("DBSCAN: brak punktów.");

        int n = pts.Count;
        var labels = Enumerable.Repeat(-1, n).ToArray();
        int cluster = 0;
        for (int i = 0; i < n; i++)
        {
            if (labels[i] != -1) continue;
            var neigh = Neighbors(pts, i, epsMeters);
            if (neigh.Count < minPoints)
            {
                labels[i] = -2;
                continue;
            }

            cluster++;
            labels[i] = cluster;
            var seed = new Queue<int>(neigh);
            while (seed.Count > 0)
            {
                int j = seed.Dequeue();
                if (labels[j] == -2) labels[j] = cluster;
                if (labels[j] != -1) continue;
                labels[j] = cluster;
                var neigh2 = Neighbors(pts, j, epsMeters);
                if (neigh2.Count >= minPoints)
                {
                    foreach (int k in neigh2)
                        seed.Enqueue(k);
                }
            }
        }

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        for (int i = 0; i < n; i++)
        {
            DrawingEntity src = pts[i].Entity;
            var copy = src.Clone();
            copy.Id = Guid.NewGuid().ToString("N");
            copy.LayerId = resultLayerId;
            copy.Attributes["cluster"] = labels[i] < 0 ? "noise" : labels[i].ToString(Inv);
            entities.Add(copy);
        }

        rows.Add(Row("DBSCAN", "Klastry", cluster.ToString(Inv), "", $"eps={epsMeters:0.###} m, min={minPoints}", cluster));
        rows.Add(Row("DBSCAN", "Szum", labels.Count(l => l < 0).ToString(Inv), "pkt", "", labels.Count(l => l < 0)));
        return new ToolboxResult(entities, rows, $"DBSCAN: {cluster} klastrów, {n} punktów.");
    }

    public static ToolboxResult RasterPixelsToPolygons(HeightGrid grid, string resultLayerId, int stride = 1)
    {
        stride = Math.Max(1, stride);
        var entities = new List<DrawingEntity>();
        int idx = 0;
        double half = grid.CellSize * 0.5;
        for (int r = 0; r < grid.Rows; r += stride)
        for (int c = 0; c < grid.Columns; c += stride)
        {
            if (!grid.HasValue[r, c]) continue;
            idx++;
            double x = grid.OriginX + c * grid.CellSize;
            double y = grid.OriginY + r * grid.CellSize;
            var e = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices =
                [
                    new MapVertex(x - half, y - half),
                    new MapVertex(x + half, y - half),
                    new MapVertex(x + half, y + half),
                    new MapVertex(x - half, y + half)
                ],
                Text = $"c{idx}",
                Attributes =
                {
                    ["h"] = grid.Values[r, c].ToString("G17", Inv),
                    ["r"] = r.ToString(Inv),
                    ["c"] = c.ToString(Inv)
                }
            };
            entities.Add(e);
        }

        var rows = new List<AnalysisResultRow>
        {
            Row("PixPoly", "Komórki", idx.ToString(Inv), "", $"stride={stride}", idx)
        };
        return new ToolboxResult(entities, rows, $"Raster pixels→polygons: {idx}.");
    }

    public static IReadOnlyList<AnalysisResultRow> ZonalHistogram(
        HeightGrid grid,
        DrawingDocument document,
        string zoneLayerId,
        int bins = 8)
    {
        bins = Math.Clamp(bins, 2, 32);
        var rows = new List<AnalysisResultRow>();
        var zones = document.Entities.Where(e => e.LayerId == zoneLayerId && e.Vertices.Count >= 3).ToList();
        foreach (DrawingParcel p in document.Parcels.Where(x => x.LayerId == zoneLayerId && x.Vertices.Count >= 3))
        {
            zones.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Polygon,
                Vertices = p.Vertices,
                Text = p.Number,
                LayerId = zoneLayerId
            });
        }

        foreach (DrawingEntity zone in zones)
        {
            var values = new List<double>();
            for (int r = 0; r < grid.Rows; r++)
            for (int c = 0; c < grid.Columns; c++)
            {
                if (!grid.HasValue[r, c]) continue;
                var pt = new MapVertex(grid.OriginX + c * grid.CellSize, grid.OriginY + r * grid.CellSize);
                if (DrawingGeometry.PointInPolygon(pt, zone.Vertices))
                    values.Add(grid.Values[r, c]);
            }

            foreach (HistogramBin bin in HistogramService.FromValues(values, bins))
            {
                rows.Add(Row("ZonalHist", zone.Text ?? zone.Id[..Math.Min(8, zone.Id.Length)],
                    bin.Count.ToString(Inv), "kom.", bin.Label, bin.Count));
            }
        }

        if (rows.Count == 0)
            rows.Add(Row("ZonalHist", "Strefy", "0", "", "brak poligonów", 0));
        return rows;
    }

    public static ToolboxResult TopologicalColoring(DrawingDocument document, string layerId, string resultLayerId)
    {
        var polys = document.Entities.Where(e => e.LayerId == layerId && e.Vertices.Count >= 3).Select(e => e.Clone()).ToList();
        foreach (DrawingParcel p in document.Parcels.Where(x => x.LayerId == layerId))
        {
            polys.Add(new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = p.Vertices.Select(v => v.Clone()).ToList(),
                Text = p.Number
            });
        }

        int n = polys.Count;
        var adj = new List<int>[n];
        for (int i = 0; i < n; i++) adj[i] = [];
        for (int i = 0; i < n; i++)
        for (int j = i + 1; j < n; j++)
        {
            if (PolygonsTouch(polys[i].Vertices, polys[j].Vertices))
            {
                adj[i].Add(j);
                adj[j].Add(i);
            }
        }

        var color = Enumerable.Repeat(-1, n).ToArray();
        int maxColor = 0;
        for (int i = 0; i < n; i++)
        {
            var used = new HashSet<int>();
            foreach (int nb in adj[i])
                if (color[nb] >= 0) used.Add(color[nb]);
            int c = 0;
            while (used.Contains(c)) c++;
            color[i] = c;
            maxColor = Math.Max(maxColor, c);
        }

        for (int i = 0; i < n; i++)
        {
            polys[i].Id = Guid.NewGuid().ToString("N");
            polys[i].LayerId = resultLayerId;
            polys[i].Attributes["color"] = color[i].ToString(Inv);
        }

        var rows = new List<AnalysisResultRow>
        {
            Row("TopoColor", "Poligony", n.ToString(Inv), "", "", n),
            Row("TopoColor", "Kolory", (maxColor + 1).ToString(Inv), "", "sąsiedzi różne kolory", maxColor + 1)
        };
        return new ToolboxResult(polys, rows, $"Kolorowanie topologiczne: {n} poligonów, {maxColor + 1} kolorów.");
    }

    public static HeightGrid RescaleRaster(HeightGrid grid, double outMin, double outMax)
    {
        double span = Math.Max(grid.MaxH - grid.MinH, 1e-12);
        var values = new double[grid.Rows, grid.Columns];
        var has = (bool[,])grid.HasValue.Clone();
        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!has[r, c]) continue;
            double t = (grid.Values[r, c] - grid.MinH) / span;
            values[r, c] = outMin + t * (outMax - outMin);
        }

        return CloneMeta(grid, values, has, outMin, outMax, $"Rescale {outMin:0.###}…{outMax:0.###}");
    }

    public static HeightGrid RoundRaster(HeightGrid grid, int decimals = 0)
    {
        var values = new double[grid.Rows, grid.Columns];
        var has = (bool[,])grid.HasValue.Clone();
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!has[r, c]) continue;
            values[r, c] = Math.Round(grid.Values[r, c], decimals);
            min = Math.Min(min, values[r, c]);
            max = Math.Max(max, values[r, c]);
        }

        return CloneMeta(grid, values, has, min, max, "Round raster");
    }

    public static IReadOnlyList<AnalysisResultRow> UniqueValues(DrawingDocument document, string layerId, string field)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (DrawingEntity e in document.Entities.Where(x => x.LayerId == layerId))
        {
            string key = LayerDisplayService.TryReadField(e, field, out string raw) ? raw : "(puste)";
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        return counts.OrderByDescending(kv => kv.Value)
            .Select(kv => Row("Unique", kv.Key, kv.Value.ToString(Inv), "", field, kv.Value))
            .ToList();
    }

    public static IReadOnlyList<AnalysisResultRow> NearestNeighbourIndex(DrawingDocument document, string layerId)
    {
        var pts = CollectVertices(document, layerId);
        if (pts.Count < 2)
            throw new InvalidOperationException("Nearest neighbour: potrzeba ≥2 punktów.");

        double sum = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            double best = double.PositiveInfinity;
            for (int j = 0; j < pts.Count; j++)
            {
                if (i == j) continue;
                best = Math.Min(best, DrawingGeometry.Distance(pts[i], pts[j]));
            }

            sum += best;
        }

        double mean = sum / pts.Count;
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        double area = Math.Max((maxX - minX) * (maxY - minY), 1e-6);
        double expected = 0.5 / Math.Sqrt(pts.Count / area);
        double r = expected > 0 ? mean / expected : 0;
        return
        [
            Row("NNI", "Średnia NN", mean.ToString("F3", Inv), "m", "", mean),
            Row("NNI", "Oczekiwana", expected.ToString("F3", Inv), "m", "", expected),
            Row("NNI", "Indeks R", r.ToString("F3", Inv), "", r < 1 ? "skupienie" : "rozproszenie", r)
        ];
    }

    public static ToolboxResult ShortestLineBetween(DrawingDocument document, string layerA, string layerB, string resultLayerId)
    {
        var a = CollectVertices(document, layerA);
        var b = CollectVertices(document, layerB);
        if (a.Count == 0 || b.Count == 0)
            throw new InvalidOperationException("Shortest line: obie warstwy muszą mieć wierzchołki.");

        double best = double.PositiveInfinity;
        MapVertex pa = a[0], pb = b[0];
        foreach (MapVertex x in a)
        foreach (MapVertex y in b)
        {
            double d = DrawingGeometry.Distance(x, y);
            if (d < best)
            {
                best = d;
                pa = x;
                pb = y;
            }
        }

        var line = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Line,
            Vertices = [pa.Clone(), pb.Clone()],
            Attributes = { ["dist"] = best.ToString("G17", Inv) }
        };
        return new ToolboxResult([line],
            [Row("Shortest", "Odległość", best.ToString("F3", Inv), "m", "", best)],
            $"Najkrótsza linia: {best:F3} m.");
    }

    public static ToolboxResult PointOnSurface(DrawingDocument document, string layerId, string resultLayerId)
    {
        var entities = new List<DrawingEntity>();
        foreach (DrawingEntity src in PolygonsOf(document, layerId))
        {
            MapVertex p = InteriorPoint(src.Vertices);
            entities.Add(new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [p],
                Text = src.Text,
                Attributes = { ["src"] = src.Id }
            });
        }

        return new ToolboxResult(entities,
            [Row("PtSurf", "Punkty", entities.Count.ToString(Inv), "", "", entities.Count)],
            $"Point on surface: {entities.Count}.");
    }

    public static ToolboxResult InterpolatePointOnLine(DrawingDocument document, string layerId, string resultLayerId, double distance)
    {
        var entities = new List<DrawingEntity>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == layerId && e.Vertices.Count >= 2))
        {
            if (!TryPointAlong(src.Vertices, distance, out MapVertex p)) continue;
            entities.Add(new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [p],
                Attributes = { ["dist"] = distance.ToString("G17", Inv) }
            });
        }

        return new ToolboxResult(entities,
            [Row("InterpLn", "Punkty", entities.Count.ToString(Inv), "", $"d={distance:0.###} m", entities.Count)],
            $"Interpolate point on line: {entities.Count}.");
    }

    public static ToolboxResult LineSubstring(DrawingDocument document, string layerId, string resultLayerId, double startM, double endM)
    {
        if (endM < startM) (startM, endM) = (endM, startM);
        var entities = new List<DrawingEntity>();
        foreach (DrawingEntity src in document.Entities.Where(e => e.LayerId == layerId && e.Vertices.Count >= 2))
        {
            List<MapVertex> sub = Substring(src.Vertices, startM, endM);
            if (sub.Count < 2) continue;
            entities.Add(new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polyline,
                Vertices = sub,
                Attributes = { ["from"] = startM.ToString("G17", Inv), ["to"] = endM.ToString("G17", Inv) }
            });
        }

        return new ToolboxResult(entities,
            [Row("Substring", "Linie", entities.Count.ToString(Inv), "", $"{startM:0.###}–{endM:0.###} m", entities.Count)],
            $"Line substring: {entities.Count}.");
    }

    public static ToolboxResult ForceRightHandRule(DrawingDocument document, string layerId, string resultLayerId)
    {
        var entities = new List<DrawingEntity>();
        foreach (DrawingEntity src in PolygonsOf(document, layerId))
        {
            var copy = src.Clone();
            copy.Id = Guid.NewGuid().ToString("N");
            copy.LayerId = resultLayerId;
            if (SignedArea(copy.Vertices) < 0)
                copy.Vertices.Reverse();
            entities.Add(copy);
        }

        return new ToolboxResult(entities,
            [Row("RHR", "Poligony", entities.Count.ToString(Inv), "", "zewnętrzny pierścień CCW", entities.Count)],
            $"Force right-hand rule: {entities.Count}.");
    }

    public static IReadOnlyList<AnalysisResultRow> RasterUniqueValues(HeightGrid grid)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c]) continue;
            string key = grid.Values[r, c].ToString("0.###", Inv);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        return counts.OrderByDescending(kv => kv.Value).Take(40)
            .Select(kv => Row("RasUnique", kv.Key, kv.Value.ToString(Inv), "kom.", "", kv.Value))
            .ToList();
    }

    private static bool LineOfSight(HeightGrid dem, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        double dist = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        int steps = Math.Max(2, (int)Math.Ceiling(dist / Math.Max(dem.CellSize, 0.1)));
        for (int i = 1; i < steps; i++)
        {
            double t = i / (double)steps;
            double x = x0 + (x1 - x0) * t;
            double y = y0 + (y1 - y0) * t;
            if (!dem.TrySample(x, y, out double h)) continue;
            double ray = z0 + (z1 - z0) * t;
            if (h > ray + 0.05)
                return false;
        }

        return true;
    }

    private static List<int> Neighbors(List<(DrawingEntity Entity, MapVertex P)> pts, int i, double eps)
    {
        var list = new List<int>();
        for (int j = 0; j < pts.Count; j++)
        {
            if (DrawingGeometry.Distance(pts[i].P, pts[j].P) <= eps)
                list.Add(j);
        }

        return list;
    }

    private static List<MapVertex> CollectVertices(DrawingDocument document, string layerId)
    {
        var pts = new List<MapVertex>();
        foreach (DrawingEntity e in document.Entities.Where(x => x.LayerId == layerId))
            pts.AddRange(e.Vertices);
        foreach (DrawingParcel p in document.Parcels.Where(x => x.LayerId == layerId))
            pts.AddRange(p.Vertices);
        return pts;
    }

    private static IEnumerable<DrawingEntity> PolygonsOf(DrawingDocument document, string layerId)
    {
        foreach (DrawingEntity e in document.Entities.Where(x => x.LayerId == layerId && x.Vertices.Count >= 3))
            yield return e;
        foreach (DrawingParcel p in document.Parcels.Where(x => x.LayerId == layerId && x.Vertices.Count >= 3))
        {
            yield return new DrawingEntity
            {
                Id = p.Id,
                LayerId = layerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = p.Vertices,
                Text = p.Number
            };
        }
    }

    private static bool PolygonsTouch(IReadOnlyList<MapVertex> a, IReadOnlyList<MapVertex> b)
    {
        foreach (MapVertex v in a)
            if (DrawingGeometry.PointInPolygon(v, b, 0.05) || DrawingGeometry.DistanceToPolyline(v, b, true) < 0.05)
                return true;
        foreach (MapVertex v in b)
            if (DrawingGeometry.PointInPolygon(v, a, 0.05) || DrawingGeometry.DistanceToPolyline(v, a, true) < 0.05)
                return true;
        return false;
    }

    private static MapVertex InteriorPoint(IReadOnlyList<MapVertex> ring)
    {
        double cx = ring.Average(v => v.X);
        double cy = ring.Average(v => v.Y);
        var c = new MapVertex(cx, cy);
        if (DrawingGeometry.PointInPolygon(c, ring))
            return c;
        return ring[0].Clone();
    }

    private static bool TryPointAlong(IReadOnlyList<MapVertex> verts, double distance, out MapVertex point)
    {
        point = verts[0].Clone();
        if (distance <= 0) return true;
        double remain = distance;
        for (int i = 1; i < verts.Count; i++)
        {
            double seg = DrawingGeometry.Distance(verts[i - 1], verts[i]);
            if (remain <= seg)
            {
                point = DrawingGeometry.Lerp(verts[i - 1], verts[i], seg < 1e-12 ? 0 : remain / seg);
                return true;
            }

            remain -= seg;
        }

        return false;
    }

    private static List<MapVertex> Substring(IReadOnlyList<MapVertex> verts, double startM, double endM)
    {
        var result = new List<MapVertex>();
        double acc = 0;
        for (int i = 1; i < verts.Count; i++)
        {
            double seg = DrawingGeometry.Distance(verts[i - 1], verts[i]);
            double next = acc + seg;
            if (next < startM)
            {
                acc = next;
                continue;
            }

            if (result.Count == 0)
            {
                double t = seg < 1e-12 ? 0 : (startM - acc) / seg;
                result.Add(DrawingGeometry.Lerp(verts[i - 1], verts[i], Math.Clamp(t, 0, 1)));
            }

            if (next >= endM)
            {
                double t = seg < 1e-12 ? 0 : (endM - acc) / seg;
                result.Add(DrawingGeometry.Lerp(verts[i - 1], verts[i], Math.Clamp(t, 0, 1)));
                break;
            }

            result.Add(verts[i].Clone());
            acc = next;
        }

        return result;
    }

    private static double SignedArea(IReadOnlyList<MapVertex> ring)
    {
        double a = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            MapVertex p = ring[i];
            MapVertex q = ring[(i + 1) % ring.Count];
            a += p.X * q.Y - q.X * p.Y;
        }

        return a * 0.5;
    }

    private static bool TryDerivatives(HeightGrid grid, int r, int c, out double dzdx, out double dzdy)
    {
        dzdx = dzdy = 0;
        if (!grid.HasValue[r, c]) return false;
        int r0 = Math.Max(0, r - 1), r1 = Math.Min(grid.Rows - 1, r + 1);
        int c0 = Math.Max(0, c - 1), c1 = Math.Min(grid.Columns - 1, c + 1);
        if (!grid.HasValue[r, c0] || !grid.HasValue[r, c1] || !grid.HasValue[r0, c] || !grid.HasValue[r1, c])
            return false;
        double dx = Math.Max(grid.CellSize * (c1 - c0), 1e-9);
        double dy = Math.Max(grid.CellSize * (r1 - r0), 1e-9);
        dzdx = (grid.Values[r, c1] - grid.Values[r, c0]) / dx;
        dzdy = (grid.Values[r1, c] - grid.Values[r0, c]) / dy;
        return true;
    }

    private static HeightGrid CloneMeta(HeightGrid src, double[,] values, bool[,] has, double min, double max, string source) =>
        new()
        {
            OriginX = src.OriginX,
            OriginY = src.OriginY,
            CellSize = src.CellSize,
            Columns = src.Columns,
            Rows = src.Rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(min) ? min : 0,
            MaxH = double.IsFinite(max) ? max : 0,
            Source = source
        };

    private static void RecalcMinMax(double[,] values, bool[,] has, out double min, out double max)
    {
        min = double.PositiveInfinity;
        max = double.NegativeInfinity;
        int rows = values.GetLength(0), cols = values.GetLength(1);
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!has[r, c]) continue;
            min = Math.Min(min, values[r, c]);
            max = Math.Max(max, values[r, c]);
        }
    }

    private static AnalysisResultRow Row(string cat, string name, string value, string unit, string details, double? numeric) =>
        new()
        {
            Category = cat,
            Name = name,
            Value = value,
            Unit = unit,
            Details = details,
            NumericValue = numeric
        };
}
