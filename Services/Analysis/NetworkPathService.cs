using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Network / routing lite: graf z linii rysunku → Dijkstra shortest path + service area (zasięg).
/// Wzorzec QGIS Network Analysis, własna implementacja (nie pgRouting).
/// </summary>
public static class NetworkPathService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct ToolboxResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    private sealed class Node
    {
        public required MapVertex V;
        public readonly List<int> Edges = [];
    }

    private sealed class Edge
    {
        public int A;
        public int B;
        public double Length;
        public required List<MapVertex> Polyline;
        public string Label = "";
    }

    public static ToolboxResult ShortestPath(
        DrawingDocument document,
        string networkLayerId,
        MapVertex start,
        MapVertex end,
        string resultLayerId,
        double snapToleranceMeters = 5.0)
    {
        var (nodes, edges) = BuildGraph(document, networkLayerId);
        if (edges.Count == 0)
            return new ToolboxResult([], [], "Sieć: brak linii na warstwie sieci.");

        int s = FindNearestNode(nodes, start, snapToleranceMeters);
        int t = FindNearestNode(nodes, end, snapToleranceMeters);
        if (s < 0 || t < 0)
            return new ToolboxResult([], [],
                $"Sieć: start/koniec poza tolerancją snap ({snapToleranceMeters:F1} m).");

        var (pathNodes, pathLength) = Dijkstra(nodes, edges, s, t);
        if (pathNodes.Count == 0)
            return new ToolboxResult([], [], "Sieć: brak ścieżki między węzłami.");

        var pathVerts = ReconstructPolyline(nodes, edges, pathNodes);
        var pathEntity = new DrawingEntity
        {
            LayerId = resultLayerId,
            Kind = DrawingEntityKind.Polyline,
            Vertices = pathVerts,
            Text = "shortest",
            ObjectCode = "NET_PATH",
            Attributes =
            {
                ["length_m"] = pathLength.ToString("F3", Inv),
                ["nodes"] = pathNodes.Count.ToString(Inv)
            }
        };

        var rows = new List<AnalysisResultRow>
        {
            new()
            {
                Category = "Network",
                Name = "Shortest path",
                Value = pathLength.ToString("F3", Inv),
                Unit = "m",
                Details = $"{pathNodes.Count} węzłów, {pathVerts.Count} wierzchołków",
                EntityId = pathEntity.Id,
                NumericValue = pathLength
            }
        };

        return new ToolboxResult([pathEntity], rows,
            $"Shortest path: {pathLength:F2} m ({pathNodes.Count} węzłów).");
    }

    public static ToolboxResult ServiceArea(
        DrawingDocument document,
        string networkLayerId,
        MapVertex center,
        double maxCostMeters,
        string resultLayerId,
        double snapToleranceMeters = 5.0)
    {
        if (!(maxCostMeters > 0) || !double.IsFinite(maxCostMeters))
            throw new ArgumentOutOfRangeException(nameof(maxCostMeters));

        var (nodes, edges) = BuildGraph(document, networkLayerId);
        if (edges.Count == 0)
            return new ToolboxResult([], [], "Service area: brak linii sieci.");

        int s = FindNearestNode(nodes, center, snapToleranceMeters);
        if (s < 0)
            return new ToolboxResult([], [],
                $"Service area: centrum poza snap ({snapToleranceMeters:F1} m).");

        double[] dist = DijkstraDistances(nodes, edges, s);
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        var used = new HashSet<int>();

        for (int e = 0; e < edges.Count; e++)
        {
            Edge edge = edges[e];
            double da = dist[edge.A];
            double db = dist[edge.B];
            if (double.IsPositiveInfinity(da) && double.IsPositiveInfinity(db)) continue;
            if (Math.Min(da, db) > maxCostMeters) continue;

            used.Add(e);
            var copy = new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Polyline,
                Vertices = edge.Polyline.Select(v => v.Clone()).ToList(),
                Text = edge.Label,
                ObjectCode = "NET_AREA",
                Attributes =
                {
                    ["cost_a"] = (double.IsInfinity(da) ? -1 : da).ToString("F3", Inv),
                    ["cost_b"] = (double.IsInfinity(db) ? -1 : db).ToString("F3", Inv),
                    ["max_cost"] = maxCostMeters.ToString("F3", Inv)
                }
            };
            entities.Add(copy);
        }

        // punkty węzłów w zasięgu
        int nodeHits = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (dist[i] > maxCostMeters || double.IsInfinity(dist[i])) continue;
            nodeHits++;
            entities.Add(new DrawingEntity
            {
                LayerId = resultLayerId,
                Kind = DrawingEntityKind.Point,
                Vertices = [nodes[i].V.Clone()],
                Text = $"n{i}",
                ObjectCode = "NET_NODE",
                Attributes = { ["cost_m"] = dist[i].ToString("F3", Inv) }
            });
        }

        rows.Add(new AnalysisResultRow
        {
            Category = "Network",
            Name = "Service area",
            Value = used.Count.ToString(Inv),
            Unit = "krawędzi",
            Details = $"max={maxCostMeters:F1} m, węzły={nodeHits}",
            NumericValue = used.Count
        });

        string summary = entities.Count == 0
            ? $"Service area {maxCostMeters:F1} m: brak zasięgu."
            : $"Service area {maxCostMeters:F1} m: {used.Count} krawędzi, {nodeHits} węzłów.";
        return new ToolboxResult(entities, rows, summary);
    }

    private static (List<Node> Nodes, List<Edge> Edges) BuildGraph(DrawingDocument document, string layerId)
    {
        const double mergeTol = 0.05;
        var nodes = new List<Node>();
        var edges = new List<Edge>();

        int GetOrAdd(MapVertex v)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                if (DrawingGeometry.Distance(nodes[i].V, v) <= mergeTol)
                    return i;
            }

            nodes.Add(new Node { V = v.Clone() });
            return nodes.Count - 1;
        }

        foreach (DrawingEntity e in document.Entities.Where(e =>
                     e.LayerId == layerId &&
                     e.Vertices.Count >= 2 &&
                     e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension))
        {
            // rozbij na segmenty ciągłe
            var poly = e.Vertices.Select(v => v.Clone()).ToList();
            int a = GetOrAdd(poly[0]);
            int b = GetOrAdd(poly[^1]);
            double len = DrawingGeometry.PolylineLength(poly);
            if (len < 1e-9) continue;
            var edge = new Edge
            {
                A = a,
                B = b,
                Length = len,
                Polyline = poly,
                Label = e.Text ?? e.ObjectCode ?? "edge"
            };
            int ei = edges.Count;
            edges.Add(edge);
            nodes[a].Edges.Add(ei);
            nodes[b].Edges.Add(ei);
        }

        return (nodes, edges);
    }

    private static int FindNearestNode(List<Node> nodes, MapVertex p, double tol)
    {
        int best = -1;
        double bestD = tol;
        for (int i = 0; i < nodes.Count; i++)
        {
            double d = DrawingGeometry.Distance(nodes[i].V, p);
            if (d <= bestD)
            {
                bestD = d;
                best = i;
            }
        }

        return best;
    }

    private static (List<int> Path, double Length) Dijkstra(
        List<Node> nodes, List<Edge> edges, int start, int goal)
    {
        double[] dist = DijkstraDistances(nodes, edges, start);
        if (double.IsPositiveInfinity(dist[goal]))
            return ([], 0);

        // rekonstrukcja przez prev
        int[] prev = new int[nodes.Count];
        Array.Fill(prev, -1);
        var open = new SortedSet<(double D, int N)>();
        var seen = new bool[nodes.Count];
        var d2 = new double[nodes.Count];
        Array.Fill(d2, double.PositiveInfinity);
        d2[start] = 0;
        open.Add((0, start));

        while (open.Count > 0)
        {
            (double D, int U) = open.Min;
            open.Remove(open.Min);
            if (seen[U]) continue;
            seen[U] = true;
            if (U == goal) break;

            foreach (int ei in nodes[U].Edges)
            {
                Edge e = edges[ei];
                int v = e.A == U ? e.B : e.A;
                double nd = d2[U] + e.Length;
                if (nd + 1e-12 >= d2[v]) continue;
                open.Remove((d2[v], v));
                d2[v] = nd;
                prev[v] = U;
                open.Add((nd, v));
            }
        }

        var path = new List<int>();
        for (int cur = goal; cur >= 0; cur = prev[cur])
        {
            path.Add(cur);
            if (cur == start) break;
        }

        path.Reverse();
        if (path.Count == 0 || path[0] != start)
            return ([], 0);
        return (path, dist[goal]);
    }

    private static double[] DijkstraDistances(List<Node> nodes, List<Edge> edges, int start)
    {
        var dist = new double[nodes.Count];
        Array.Fill(dist, double.PositiveInfinity);
        dist[start] = 0;
        var open = new SortedSet<(double D, int N)> { (0, start) };
        var seen = new bool[nodes.Count];

        while (open.Count > 0)
        {
            (double D, int U) = open.Min;
            open.Remove(open.Min);
            if (seen[U]) continue;
            seen[U] = true;

            foreach (int ei in nodes[U].Edges)
            {
                Edge e = edges[ei];
                int v = e.A == U ? e.B : e.A;
                double nd = dist[U] + e.Length;
                if (nd + 1e-12 >= dist[v]) continue;
                open.Remove((dist[v], v));
                dist[v] = nd;
                open.Add((nd, v));
            }
        }

        return dist;
    }

    private static List<MapVertex> ReconstructPolyline(List<Node> nodes, List<Edge> edges, List<int> pathNodes)
    {
        var verts = new List<MapVertex>();
        if (pathNodes.Count == 0) return verts;
        verts.Add(nodes[pathNodes[0]].V.Clone());

        for (int i = 0; i < pathNodes.Count - 1; i++)
        {
            int a = pathNodes[i];
            int b = pathNodes[i + 1];
            Edge? edge = null;
            foreach (int ei in nodes[a].Edges)
            {
                Edge e = edges[ei];
                if ((e.A == a && e.B == b) || (e.A == b && e.B == a))
                {
                    edge = e;
                    break;
                }
            }

            if (edge is null)
            {
                verts.Add(nodes[b].V.Clone());
                continue;
            }

            bool forward = edge.A == a;
            IEnumerable<MapVertex> seq = forward
                ? edge.Polyline.Skip(1)
                : edge.Polyline.AsEnumerable().Reverse().Skip(1);
            foreach (MapVertex v in seq)
                verts.Add(v.Clone());
        }

        return verts;
    }
}
