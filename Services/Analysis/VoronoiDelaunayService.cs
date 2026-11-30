using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>Delaunay (krawędzie) i Voronoi (komórki) z punktów warstwy — MVP QGIS.</summary>
public static class VoronoiDelaunayService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct MeshResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static MeshResult DelaunayEdges(
        DrawingDocument document,
        string layerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        List<(double X, double Y, string Label)> sites = CollectSites(document, layerId, projectPoints);
        if (sites.Count < 2)
            return Empty($"Delaunay: potrzeba ≥2 punktów na „{sourceName}” (jest {sites.Count}).");

        var work = sites.Select(s => (s.X, s.Y, 0.0)).ToList();
        if (sites.Count == 2)
            return DelaunayTwoPointEdge(work, sites, sourceName, resultLayerId);

        List<Tri> tris = BuildDelaunay(work);
        if (tris.Count == 0)
            return Empty($"Delaunay: nie udało się zbudować siatki („{sourceName}”).");

        var edgeSet = new HashSet<(int A, int B)>();
        foreach (Tri t in tris)
        {
            AddUndirectedEdge(edgeSet, t.A, t.B);
            AddUndirectedEdge(edgeSet, t.B, t.C);
            AddUndirectedEdge(edgeSet, t.C, t.A);
        }

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int idx = 0;
        foreach ((int a, int b) in edgeSet.OrderBy(e => e.A).ThenBy(e => e.B))
        {
            idx++;
            var verts = new List<MapVertex>
            {
                new(work[a].X, work[a].Y),
                new(work[b].X, work[b].Y)
            };
            double len = DrawingGeometry.PolylineLength(verts);
            string name = $"{sites[a].Label}—{sites[b].Label}";
            var entity = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Line,
                Vertices = verts,
                ObjectCode = "ANALIZA_DELAUNAY",
                Attributes =
                {
                    ["analysis"] = "Delaunay",
                    ["edge"] = idx.ToString(Inv),
                    ["site_a"] = sites[a].Label,
                    ["site_b"] = sites[b].Label
                }
            };
            entities.Add(entity);
            rows.Add(new AnalysisResultRow
            {
                Category = "Delaunay",
                Name = name,
                Value = len.ToString("F3", Inv),
                Unit = "m",
                Details = $"punkty={sites.Count}; trójkąty={tris.Count}",
                EntityId = entity.Id,
                NumericValue = len
            });
        }

        string summary =
            $"Delaunay: {entities.Count} krawędzi, {tris.Count} trójkątów, {sites.Count} punktów („{sourceName}”).";
        return new MeshResult(entities, rows, summary);
    }

    public static MeshResult VoronoiCells(
        DrawingDocument document,
        string layerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null,
        double bboxMarginRatio = 0.2)
    {
        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        List<(double X, double Y, string Label)> sites = CollectSites(document, layerId, projectPoints);
        if (sites.Count < 3)
            return Empty($"Voronoi: potrzeba ≥3 punktów na „{sourceName}” (jest {sites.Count}).");

        if (!TryBuildBbox(sites, bboxMarginRatio, out double minX, out double minY, out double maxX, out double maxY))
            return Empty($"Voronoi: nie można wyznaczyć zasięgu („{sourceName}”).");

        var bboxRing = new List<MapVertex>
        {
            new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)
        };

        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();

        for (int i = 0; i < sites.Count; i++)
        {
            List<MapVertex> cell = ClipVoronoiCell(bboxRing, sites, i);
            if (cell.Count < 3) continue;

            double area = DrawingGeometry.PolygonArea(cell);
            var entity = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = cell,
                ObjectCode = "ANALIZA_VORONOI",
                Text = sites[i].Label,
                Attributes =
                {
                    ["analysis"] = "Voronoi",
                    ["site"] = sites[i].Label,
                    ["area_m2"] = area.ToString("F3", Inv)
                }
            };
            entities.Add(entity);
            rows.Add(new AnalysisResultRow
            {
                Category = "Voronoi",
                Name = sites[i].Label,
                Value = area.ToString("F3", Inv),
                Unit = "m²",
                Details = $"X={sites[i].X:F3}; Y={sites[i].Y:F3}; wierzchołki={cell.Count}",
                EntityId = entity.Id,
                NumericValue = area
            });
        }

        string summary = entities.Count == 0
            ? $"Voronoi: brak komórek („{sourceName}”)."
            : $"Voronoi: {entities.Count} komórek z {sites.Count} punktów („{sourceName}”).";
        return new MeshResult(entities, rows, summary);
    }

    private static List<(double X, double Y, string Label)> CollectSites(
        DrawingDocument document,
        string layerId,
        IReadOnlyList<SurveyPoint>? projectPoints)
    {
        var sites = new List<(double X, double Y, string Label)>();
        DrawingLayer? layer = document.FindLayer(layerId);
        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                sites.Add((v.X, v.Y, sp.Number));
            }

            return sites;
        }

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
        {
            if (e.Kind != DrawingEntityKind.Point || e.Vertices.Count < 1) continue;
            string label = e.Text ?? e.LinkedPointNumber ?? e.ObjectCode ?? e.Kind.ToString();
            sites.Add((e.Vertices[0].X, e.Vertices[0].Y, label));
        }

        return sites;
    }

    private static bool TryBuildBbox(
        List<(double X, double Y, string Label)> sites,
        double marginRatio,
        out double minX, out double minY, out double maxX, out double maxY)
    {
        minX = sites.Min(s => s.X);
        maxX = sites.Max(s => s.X);
        minY = sites.Min(s => s.Y);
        maxY = sites.Max(s => s.Y);
        double dx = maxX - minX, dy = maxY - minY;
        double pad = Math.Max(dx, dy) * Math.Max(0, marginRatio) + 1.0;
        minX -= pad;
        maxX += pad;
        minY -= pad;
        maxY += pad;
        return maxX > minX && maxY > minY;
    }

    private static List<MapVertex> ClipVoronoiCell(
        IReadOnlyList<MapVertex> bbox,
        List<(double X, double Y, string Label)> sites,
        int siteIndex)
    {
        var poly = bbox.Select(v => v.Clone()).ToList();
        double px = sites[siteIndex].X, py = sites[siteIndex].Y;

        for (int j = 0; j < sites.Count; j++)
        {
            if (j == siteIndex) continue;
            double qx = sites[j].X, qy = sites[j].Y;
            double mx = (px + qx) * 0.5, my = (py + qy) * 0.5;
            double nx = px - qx, ny = py - qy;
            poly = ClipPolygonToHalfPlane(poly, mx, my, nx, ny, keepPositiveSide: true);
            if (poly.Count < 3) return [];
        }

        return poly;
    }

    private static List<MapVertex> ClipPolygonToHalfPlane(
        IReadOnlyList<MapVertex> input,
        double planeX, double planeY,
        double normalX, double normalY,
        bool keepPositiveSide)
    {
        if (input.Count < 3) return [];

        double Side(MapVertex p)
        {
            double s = (p.X - planeX) * normalX + (p.Y - planeY) * normalY;
            return keepPositiveSide ? s : -s;
        }

        var output = new List<MapVertex>();
        for (int i = 0; i < input.Count; i++)
        {
            MapVertex cur = input[i];
            MapVertex next = input[(i + 1) % input.Count];
            double sc = Side(cur), sn = Side(next);
            bool inC = sc >= -1e-9, inN = sn >= -1e-9;

            if (inC && inN)
                output.Add(next.Clone());
            else if (inC && !inN)
            {
                if (TryLineIntersect(cur, next, planeX, planeY, normalX, normalY, out MapVertex hit))
                    output.Add(hit);
            }
            else if (!inC && inN)
            {
                if (TryLineIntersect(cur, next, planeX, planeY, normalX, normalY, out MapVertex hit))
                    output.Add(hit);
                output.Add(next.Clone());
            }
        }

        return output;
    }

    private static bool TryLineIntersect(
        MapVertex a, MapVertex b,
        double planeX, double planeY,
        double nx, double ny,
        out MapVertex hit)
    {
        hit = new MapVertex();
        double dx = b.X - a.X, dy = b.Y - a.Y;
        // (a + t·(b−a) − plane) · n = 0
        double denom = dx * nx + dy * ny;
        if (Math.Abs(denom) < 1e-12) return false;
        double t = ((planeX - a.X) * nx + (planeY - a.Y) * ny) / denom;
        // note: t uses (plane−a)·n / ((b−a)·n); rearrange:
        t = -((a.X - planeX) * nx + (a.Y - planeY) * ny) / denom;
        if (t < -1e-9 || t > 1 + 1e-9) return false;
        hit = new MapVertex(a.X + t * dx, a.Y + t * dy);
        return true;
    }

    private static void AddUndirectedEdge(HashSet<(int A, int B)> set, int a, int b)
    {
        if (a > b) (a, b) = (b, a);
        set.Add((a, b));
    }

    private static MeshResult Empty(string summary) => new([], [], summary);

    private static MeshResult DelaunayTwoPointEdge(
        List<(double X, double Y, double H)> work,
        List<(double X, double Y, string Label)> sites,
        string sourceName,
        string resultLayerId)
    {
        var verts = new List<MapVertex>
        {
            new(work[0].X, work[0].Y),
            new(work[1].X, work[1].Y)
        };
        double len = DrawingGeometry.PolylineLength(verts);
        var entity = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Line,
            Vertices = verts,
            ObjectCode = "ANALIZA_DELAUNAY",
            Attributes =
            {
                ["analysis"] = "Delaunay",
                ["edge"] = "1",
                ["site_a"] = sites[0].Label,
                ["site_b"] = sites[1].Label
            }
        };
        var rows = new List<AnalysisResultRow>
        {
            new()
            {
                Category = "Delaunay",
                Name = $"{sites[0].Label}—{sites[1].Label}",
                Value = len.ToString("F3", Inv),
                Unit = "m",
                Details = $"punkty=2; degenerowana siatka",
                EntityId = entity.Id,
                NumericValue = len
            }
        };
        string summary = $"Delaunay: 1 krawędź, 2 punkty („{sourceName}”).";
        return new MeshResult([entity], rows, summary);
    }

    private readonly record struct Tri(int A, int B, int C);

    private static List<Tri> BuildDelaunay(List<(double X, double Y, double H)> pts)
    {
        if (pts.Count < 3)
            return [];

        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        double dx = maxX - minX, dy = maxY - minY;
        double dmax = Math.Max(dx, dy) * 10 + 10;
        double midx = (minX + maxX) * 0.5, midy = (minY + maxY) * 0.5;

        var work = pts.ToList();
        int i0 = work.Count;
        work.Add((midx - 2 * dmax, midy - dmax, 0));
        work.Add((midx, midy + 2 * dmax, 0));
        work.Add((midx + 2 * dmax, midy - dmax, 0));

        var tris = new List<Tri> { new(i0, i0 + 1, i0 + 2) };

        for (int pi = 0; pi < pts.Count; pi++)
        {
            var bad = new List<Tri>();
            foreach (Tri t in tris)
            {
                if (InCircumcircle(work[t.A], work[t.B], work[t.C], work[pi]))
                    bad.Add(t);
            }

            var polygon = new List<(int A, int B)>();
            foreach (Tri t in bad)
            {
                ToggleEdge(polygon, t.A, t.B);
                ToggleEdge(polygon, t.B, t.C);
                ToggleEdge(polygon, t.C, t.A);
            }

            tris.RemoveAll(t => bad.Contains(t));
            foreach (var (a, b) in polygon)
                tris.Add(new Tri(a, b, pi));
        }

        tris.RemoveAll(t => t.A >= i0 || t.B >= i0 || t.C >= i0);
        tris.RemoveAll(t => t.A == t.B || t.B == t.C || t.C == t.A);
        return tris;
    }

    private static void ToggleEdge(List<(int A, int B)> polygon, int a, int b)
    {
        for (int i = 0; i < polygon.Count; i++)
        {
            if ((polygon[i].A == b && polygon[i].B == a) || (polygon[i].A == a && polygon[i].B == b))
            {
                polygon.RemoveAt(i);
                return;
            }
        }

        polygon.Add((a, b));
    }

    private static bool InCircumcircle(
        (double X, double Y, double H) a,
        (double X, double Y, double H) b,
        (double X, double Y, double H) c,
        (double X, double Y, double H) p)
    {
        double ax = a.X - p.X, ay = a.Y - p.Y;
        double bx = b.X - p.X, by = b.Y - p.Y;
        double cx = c.X - p.X, cy = c.Y - p.Y;
        double det = (ax * ax + ay * ay) * (bx * cy - cx * by)
                     - (bx * bx + by * by) * (ax * cy - cx * ay)
                     + (cx * cx + cy * cy) * (ax * by - bx * ay);
        double orient = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        return orient > 0 ? det > 0 : det < 0;
    }
}