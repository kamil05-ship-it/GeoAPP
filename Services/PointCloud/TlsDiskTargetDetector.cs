using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Wykrywanie tarcz / dysków TLS w chmurze: jasny, płaski, okrągły skupiony punkt.
/// Działa na intensywności i luminancji RGB. Nie wymaga wcześniejszej listy CSV.
/// </summary>
public static class TlsDiskTargetDetector
{
    public sealed class Hit
    {
        public string Id { get; init; } = "";
        public int StationIndex { get; init; }
        public double X { get; init; }
        public double Y { get; init; }
        public double Z { get; init; }
        public double RadiusMeters { get; init; }
        public int PointCount { get; init; }
        public float MeanIntensity { get; init; }
        public string Label =>
            $"{Id} st{StationIndex} r={RadiusMeters:F3} m n={PointCount} I={MeanIntensity:F0}";
    }

    public static List<TlsSurveyTarget> DetectStations(IReadOnlyList<PointCloudBuffer> stations)
    {
        var hits = new List<Hit>();
        for (int i = 0; i < stations.Count; i++)
            hits.AddRange(Detect(stations[i], i));
        return MatchAcrossStations(hits);
    }

    public static List<Hit> DetectOnCloud(PointCloudBuffer cloud)
    {
        var stations = NdtAndTlsRegistration.SplitStationsByImport(cloud);
        if (stations.Count >= 2)
        {
            var hits = new List<Hit>();
            for (int i = 0; i < stations.Count; i++)
                hits.AddRange(Detect(stations[i], i));
            return hits;
        }
        return Detect(cloud, 0);
    }

    public static List<Hit> Detect(PointCloudBuffer cloud, int stationIndex)
    {
        var hits = new List<Hit>();
        if (cloud.Count < 40)
            return hits;

        float[] score = new float[cloud.Count];
        float maxScore = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            float lum = cloud.HasRgb
                ? (cloud.R[i] + cloud.G[i] + cloud.B[i]) / 3f
                : 0f;
            float inten = cloud.HasIntensity ? cloud.Intensity[i] : 0f;
            // RGB luminance first: LAS intensity on this class of TLS is often saturated.
            float s = lum > 1 ? lum : (inten > 255 ? inten / 256f : inten);
            score[i] = s;
            if (s > maxScore) maxScore = s;
        }
        if (maxScore < 8)
            return hits;

        var ordered = score.Where(v => v > 0).OrderBy(v => v).ToArray();
        float p90 = ordered.Length == 0 ? maxScore : ordered[(int)Math.Clamp(ordered.Length * 0.90, 0, ordered.Length - 1)];
        float thresh = Math.Max(p90 * 0.85f, 120f);
        if (thresh > maxScore) thresh = maxScore * 0.80f;

        const double cell = 0.06;
        var buckets = new Dictionary<(int, int, int), List<int>>();
        for (int i = 0; i < cloud.Count; i++)
        {
            if (score[i] < thresh) continue;
            var key = Cell(cloud.X[i], cloud.Y[i], cloud.Z[i], cell);
            if (!buckets.TryGetValue(key, out var list))
            {
                list = [];
                buckets[key] = list;
            }
            list.Add(i);
        }

        var visited = new HashSet<(int, int, int)>();
        int serial = 1;
        foreach (var start in buckets.Keys)
        {
            if (!visited.Add(start)) continue;
            var clusterKeys = new List<(int, int, int)> { start };
            var queue = new Queue<(int, int, int)>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dy == 0 && dz == 0) continue;
                    var n = (c.Item1 + dx, c.Item2 + dy, c.Item3 + dz);
                    if (!buckets.ContainsKey(n) || !visited.Add(n)) continue;
                    clusterKeys.Add(n);
                    queue.Enqueue(n);
                }
            }

            var seedIdx = new List<int>();
            foreach (var k in clusterKeys)
                seedIdx.AddRange(buckets[k]);
            if (seedIdx.Count < 8) continue;

            double cx = 0, cy = 0, cz = 0;
            foreach (int i in seedIdx)
            {
                cx += cloud.OriginX + cloud.X[i];
                cy += cloud.OriginY + cloud.Y[i];
                cz += cloud.OriginZ + cloud.Z[i];
            }
            cx /= seedIdx.Count;
            cy /= seedIdx.Count;
            cz /= seedIdx.Count;

            var near = new List<int>();
            double r2 = 0.18 * 0.18;
            for (int i = 0; i < cloud.Count; i++)
            {
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                double d2 = (x - cx) * (x - cx) + (y - cy) * (y - cy) + (z - cz) * (z - cz);
                if (d2 <= r2)
                    near.Add(i);
            }
            if (near.Count < 18 || near.Count > 2500) continue;

            if (!TryFitDisk(cloud, near, out double fx, out double fy, out double fz, out double radius, out double planeRms))
                continue;
            if (radius < 0.035 || radius > 0.16) continue;
            if (planeRms > 0.018) continue;
            if (!HasLocalContrast(cloud, score, fx, fy, fz, radius)) continue;

            float meanI = 0;
            foreach (int i in near)
                meanI += cloud.Intensity[i];
            meanI /= near.Count;

            hits.Add(new Hit
            {
                Id = $"D{stationIndex}_{serial++}",
                StationIndex = stationIndex,
                X = fx,
                Y = fy,
                Z = fz,
                RadiusMeters = radius,
                PointCount = near.Count,
                MeanIntensity = meanI
            });
        }

        return hits;
    }

    public static List<TlsSurveyTarget> MatchAcrossStations(IReadOnlyList<Hit> hits, double joinMeters = 0.45)
    {
        var groups = new List<List<Hit>>();
        foreach (var hit in hits)
        {
            List<Hit>? found = null;
            foreach (var g in groups)
            {
                if (g.Any(h => Dist(h, hit) <= joinMeters))
                {
                    found = g;
                    break;
                }
            }
            if (found is null)
            {
                found = [];
                groups.Add(found);
            }
            found.Add(hit);
        }

        var targets = new List<TlsSurveyTarget>();
        int id = 1;
        foreach (var g in groups.Where(g => g.Select(h => h.StationIndex).Distinct().Count() >= 1))
        {
            string tid = $"T{id++}";
            foreach (var h in g)
            {
                targets.Add(new TlsSurveyTarget
                {
                    Id = tid,
                    StationIndex = h.StationIndex,
                    StationLabel = $"st{h.StationIndex}",
                    ScanX = h.X,
                    ScanY = h.Y,
                    ScanZ = h.Z,
                    RadiusMeters = h.RadiusMeters
                });
            }
        }
        return targets;
    }

    public static void AttachControls(
        List<TlsSurveyTarget> targets,
        IReadOnlyList<(string Id, double A, double B, double H)> controls,
        PointCloudBuffer cloud)
    {
        if (controls.Count == 0 || targets.Count == 0) return;
        var b = cloud.Bounds;
        bool swap = false;
        if (b.IsValid)
        {
            double midX = 0.5 * (b.MinX + b.MaxX);
            double midY = 0.5 * (b.MinY + b.MaxY);
            double errKeep = 0, errSwap = 0;
            foreach (var c in controls)
            {
                errKeep += Math.Abs(c.A - midX) + Math.Abs(c.B - midY);
                errSwap += Math.Abs(c.B - midX) + Math.Abs(c.A - midY);
            }
            swap = errSwap < errKeep;
        }

        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            double best = 0.60;
            (string Id, double A, double B, double H)? bestC = null;
            foreach (var c in controls)
            {
                double gx = swap ? c.B : c.A;
                double gy = swap ? c.A : c.B;
                double d = Math.Sqrt((t.ScanX - gx) * (t.ScanX - gx) + (t.ScanY - gy) * (t.ScanY - gy) + (t.ScanZ - c.H) * (t.ScanZ - c.H));
                if (d < best)
                {
                    best = d;
                    bestC = c;
                }
            }
            if (bestC is null) continue;
            double cx = swap ? bestC.Value.B : bestC.Value.A;
            double cy = swap ? bestC.Value.A : bestC.Value.B;
            targets[i] = new TlsSurveyTarget
            {
                Id = bestC.Value.Id,
                StationIndex = t.StationIndex,
                StationLabel = t.StationLabel,
                ScanX = t.ScanX,
                ScanY = t.ScanY,
                ScanZ = t.ScanZ,
                ControlX = cx,
                ControlY = cy,
                ControlZ = bestC.Value.H,
                RadiusMeters = t.RadiusMeters
            };
        }
    }

    public static List<Hit> DetectNearControls(
        PointCloudBuffer cloud,
        IReadOnlyList<(string Id, double A, double B, double H)> controls,
        int stationIndex)
    {
        var hits = new List<Hit>();
        if (controls.Count == 0 || cloud.Count == 0) return hits;
        var b = cloud.Bounds;
        bool swap = false;
        if (b.IsValid)
        {
            double midX = 0.5 * (b.MinX + b.MaxX);
            double midY = 0.5 * (b.MinY + b.MaxY);
            double errKeep = 0, errSwap = 0;
            foreach (var c in controls)
            {
                errKeep += Math.Abs(c.A - midX) + Math.Abs(c.B - midY);
                errSwap += Math.Abs(c.B - midX) + Math.Abs(c.A - midY);
            }
            swap = errSwap < errKeep;
        }

        foreach (var c in controls)
        {
            double gx = swap ? c.B : c.A;
            double gy = swap ? c.A : c.B;
            var near = new List<int>();
            double best = double.PositiveInfinity;
            for (int i = 0; i < cloud.Count; i++)
            {
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                double d = Math.Sqrt((x - gx) * (x - gx) + (y - gy) * (y - gy) + (z - c.H) * (z - c.H));
                if (d < best) best = d;
                if (d <= 0.32) near.Add(i);
            }
            if (best > 0.45 || near.Count < 8) continue;
            if (!TryFitDisk(cloud, near, out double fx, out double fy, out double fz, out double radius, out double planeRms))
                continue;
            if (planeRms > 0.03) continue;
            float meanI = 0;
            foreach (int i in near) meanI += cloud.Intensity[i];
            meanI /= near.Count;
            hits.Add(new Hit
            {
                Id = c.Id,
                StationIndex = stationIndex,
                X = fx, Y = fy, Z = fz,
                RadiusMeters = radius,
                PointCount = near.Count,
                MeanIntensity = meanI
            });
        }
        return hits;
    }

    public static PointCloudBuffer CropAround(PointCloudBuffer cloud, double x, double y, double z, double radius)
    {
        var crop = new PointCloudBuffer { Name = cloud.Name + "_target", ScannerKind = ScannerKind.Tls };
        crop.SetOrigin(x, y, z);
        double r2 = radius * radius;
        for (int i = 0; i < cloud.Count; i++)
        {
            double wx = cloud.OriginX + cloud.X[i];
            double wy = cloud.OriginY + cloud.Y[i];
            double wz = cloud.OriginZ + cloud.Z[i];
            double d2 = (wx - x) * (wx - x) + (wy - y) * (wy - y) + (wz - z) * (wz - z);
            if (d2 > r2) continue;
            crop.AddWorldPoint(wx, wy, wz, cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i],
                cloud.HasTime ? cloud.Time![i] : null,
                cloud.HasClassification ? cloud.Classification[i] : null,
                cloud.HasStation ? cloud.Station![i] : null);
        }
        crop.Trim();
        crop.RecalculateBounds();
        return crop;
    }

    private static bool HasLocalContrast(PointCloudBuffer cloud, float[] score, double x, double y, double z, double radius)
    {
        double inner = 0, outer = 0;
        int ni = 0, no = 0;
        double rIn = Math.Max(0.04, radius * 1.15);
        double rOut0 = rIn + 0.08;
        double rOut1 = rIn + 0.28;
        for (int i = 0; i < cloud.Count; i += 2)
        {
            double dx = cloud.OriginX + cloud.X[i] - x;
            double dy = cloud.OriginY + cloud.Y[i] - y;
            double dz = cloud.OriginZ + cloud.Z[i] - z;
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (d <= rIn) { inner += score[i]; ni++; }
            else if (d >= rOut0 && d <= rOut1) { outer += score[i]; no++; }
        }
        if (ni < 8 || no < 8) return false;
        return (inner / ni) >= (outer / no) + 10;
    }

    private static bool TryFitDisk(
        PointCloudBuffer cloud, List<int> idx,
        out double cx, out double cy, out double cz, out double radius, out double planeRms)
    {
        cx = cy = cz = radius = planeRms = 0;
        int n = idx.Count;
        double mx = 0, my = 0, mz = 0;
        foreach (int i in idx)
        {
            mx += cloud.OriginX + cloud.X[i];
            my += cloud.OriginY + cloud.Y[i];
            mz += cloud.OriginZ + cloud.Z[i];
        }
        mx /= n; my /= n; mz /= n;

        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (int i in idx)
        {
            double dx = cloud.OriginX + cloud.X[i] - mx;
            double dy = cloud.OriginY + cloud.Y[i] - my;
            double dz = cloud.OriginZ + cloud.Z[i] - mz;
            xx += dx * dx; xy += dx * dy; xz += dx * dz;
            yy += dy * dy; yz += dy * dz; zz += dz * dz;
        }

        // Normal ≈ eigenvector of smallest covariance via cross of two rows.
        double nx = xy * yz - xz * yy;
        double ny = xz * xy - xx * yz;
        double nz = xx * yy - xy * xy;
        double nn = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (nn < 1e-12)
        {
            nx = 0; ny = 0; nz = 1; nn = 1;
        }
        nx /= nn; ny /= nn; nz /= nn;

        double sumSq = 0;
        var radii = new List<double>(n);
        foreach (int i in idx)
        {
            double dx = cloud.OriginX + cloud.X[i] - mx;
            double dy = cloud.OriginY + cloud.Y[i] - my;
            double dz = cloud.OriginZ + cloud.Z[i] - mz;
            double plane = dx * nx + dy * ny + dz * nz;
            sumSq += plane * plane;
            double px = dx - plane * nx;
            double py = dy - plane * ny;
            double pz = dz - plane * nz;
            radii.Add(Math.Sqrt(px * px + py * py + pz * pz));
        }
        planeRms = Math.Sqrt(sumSq / n);
        radii.Sort();
        radius = radii[(int)(radii.Count * 0.90)];
        cx = mx; cy = my; cz = mz;
        return radius > 0;
    }

    private static (int, int, int) Cell(float x, float y, float z, double cell) =>
        ((int)Math.Floor(x / cell), (int)Math.Floor(y / cell), (int)Math.Floor(z / cell));

    private static double Dist(Hit a, Hit b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}
