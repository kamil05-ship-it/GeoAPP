using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.PublicationQa;

/// <summary>Prawdziwy NDT (średnia + kowariancja w voxelu) jako start rejestracji, potem ICP.</summary>
public static class NdtAndTlsRegistration
{
    public sealed class NdtCell
    {
        public double Mx, My, Mz;
        public double Cxx = 1e-3, Cyy = 1e-3, Czz = 1e-3;
        public int N;
    }

    public static Dictionary<(int, int, int), NdtCell> BuildNdt(PointCloudBuffer cloud, double voxel)
    {
        var acc = new Dictionary<(int, int, int), List<(float x, float y, float z)>>();
        for (int i = 0; i < cloud.Count; i++)
        {
            var key = ((int)Math.Floor(cloud.X[i] / voxel), (int)Math.Floor(cloud.Y[i] / voxel), (int)Math.Floor(cloud.Z[i] / voxel));
            if (!acc.TryGetValue(key, out var list))
            {
                list = [];
                acc[key] = list;
            }
            list.Add((cloud.X[i], cloud.Y[i], cloud.Z[i]));
        }
        var map = new Dictionary<(int, int, int), NdtCell>();
        foreach (var kv in acc)
        {
            if (kv.Value.Count < 4) continue;
            double mx = 0, my = 0, mz = 0;
            foreach (var p in kv.Value) { mx += p.x; my += p.y; mz += p.z; }
            mx /= kv.Value.Count; my /= kv.Value.Count; mz /= kv.Value.Count;
            double cxx = 0, cyy = 0, czz = 0;
            foreach (var p in kv.Value)
            {
                cxx += (p.x - mx) * (p.x - mx);
                cyy += (p.y - my) * (p.y - my);
                czz += (p.z - mz) * (p.z - mz);
            }
            int d = Math.Max(1, kv.Value.Count - 1);
            map[kv.Key] = new NdtCell
            {
                Mx = mx, My = my, Mz = mz,
                Cxx = cxx / d + 1e-3, Cyy = cyy / d + 1e-3, Czz = czz / d + 1e-3,
                N = kv.Value.Count
            };
        }
        return map;
    }

    public static PointCloudIcp.RigidTransform AlignNdtThenIcp(
        PointCloudBuffer source, PointCloudBuffer target, double voxel = 0.8)
    {
        var ndt = BuildNdt(target, voxel);
        double tx = 0, ty = 0, tz = 0;
        // Coarse translation search on NDT score (diagonal cov).
        double best = double.PositiveInfinity;
        double bx = 0, by = 0, bz = 0;
        for (int ix = -4; ix <= 4; ix++)
        for (int iy = -4; iy <= 4; iy++)
        {
            double sx = ix * voxel * 0.5, sy = iy * voxel * 0.5;
            double score = ScoreNdt(source, ndt, voxel, sx, sy, 0);
            if (score < best) { best = score; bx = sx; by = sy; bz = 0; }
        }
        tx = bx; ty = by; tz = bz;
        var seed = new PointCloudIcp.RigidTransform { Tx = tx, Ty = ty, Tz = tz, HasMatrix = true, R00 = 1, R11 = 1, R22 = 1, Rmse = 0 };
        var moved = PointCloudProcessingPipeline.TransformCopyPublic(source, seed);
        var icp = PointCloudIcp.Align(moved, target, maxIterations: 16, voxelSize: 0.3, pointToPlane: true,
            multiScale: true, trimmed: true, huber: true);
        return PointCloudProcessingPipeline.ComposePublic(seed, icp);
    }

    static double ScoreNdt(
        PointCloudBuffer source, Dictionary<(int, int, int), NdtCell> ndt, double voxel,
        double tx, double ty, double tz)
    {
        double acc = 0;
        int n = 0;
        int step = Math.Max(1, source.Count / 400);
        for (int i = 0; i < source.Count; i += step)
        {
            double x = source.X[i] + tx, y = source.Y[i] + ty, z = source.Z[i] + tz;
            var key = ((int)Math.Floor(x / voxel), (int)Math.Floor(y / voxel), (int)Math.Floor(z / voxel));
            if (!ndt.TryGetValue(key, out var cell)) { acc += 4; n++; continue; }
            double dx = x - cell.Mx, dy = y - cell.My, dz = z - cell.Mz;
            acc += dx * dx / cell.Cxx + dy * dy / cell.Cyy + dz * dz / cell.Czz;
            n++;
        }
        return n > 0 ? acc / n : 99;
    }

    public static PointCloudIcp.RigidTransform GlobalStartThenIcp(PointCloudBuffer source, PointCloudBuffer target)
    {
        // Coarse: centroid + 4 yaw hypotheses (4PCS-lite), then ICP.
        Centroid(source, out double sx, out double sy, out double sz);
        Centroid(target, out double tx, out double ty, out double tz);
        PointCloudIcp.RigidTransform best = PointCloudIcp.RigidTransform.Identity;
        double bestRmse = double.PositiveInfinity;
        foreach (double yaw in new[] { 0.0, Math.PI / 2, Math.PI, -Math.PI / 2 })
        {
            var seed = PointCloudIcp.RigidTransform.FromYawPitchRoll(yaw, 0, 0, tx - sx, ty - sy, tz - sz);
            var moved = PointCloudProcessingPipeline.TransformCopyPublic(source, seed);
            var icp = PointCloudIcp.Align(moved, target, maxIterations: 12, voxelSize: 0.35, multiScale: true, trimmed: true);
            var composed = PointCloudProcessingPipeline.ComposePublic(seed, icp);
            if (double.IsFinite(icp.Rmse) && icp.Rmse < bestRmse)
            {
                bestRmse = icp.Rmse;
                best = composed;
            }
        }
        return best;
    }

    public static double PointWeight(double rangeM, double incidenceCos)
    {
        double wr = 1.0 / (1.0 + Math.Max(0, rangeM) / 15.0);
        double wi = Math.Clamp(incidenceCos, 0, 1);
        wi *= wi;
        return wr * Math.Max(0.05, wi);
    }

    public static double MeanPointWeight(PointCloudBuffer wall, (double x, double y, double z) station)
    {
        double ws = 0;
        int n = 0;
        for (int i = 0; i < wall.Count; i++)
        {
            double x = wall.OriginX + wall.X[i], y = wall.OriginY + wall.Y[i], z = wall.OriginZ + wall.Z[i];
            double dx = x - station.x, dy = y - station.y, dz = z - station.z;
            double r = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double inc = r > 1e-6 ? Math.Abs(dx) / r : 1; // wall facing +X-ish
            ws += PointWeight(r, inc);
            n++;
        }
        return n > 0 ? ws / n : 0;
    }

    public static double WeightedRmseNearFar(
        PointCloudBuffer wallNear, PointCloudBuffer wallFar, (double x, double y, double z) station) =>
        MeanPointWeight(wallFar, station) / Math.Max(1e-9, MeanPointWeight(wallNear, station));

    public static int CountDistinctStations(PointCloudBuffer cloud)
    {
        if (!cloud.HasStation || cloud.Station is null || cloud.Count == 0)
            return 0;
        var set = new HashSet<ushort>();
        for (int i = 0; i < cloud.Count; i++)
            set.Add(cloud.Station[i]);
        return set.Count;
    }

    /// <summary>
    /// Import wielu plików TLS: gdy plik ma jeden identyfikator źródła (często 0),
    /// nadaj numer stanowiska z kolejności pliku, żeby stacje nie zlały się w jedną.
    /// </summary>
    public static void StampImportStationIfCollapsed(PointCloudBuffer cloud, ushort stationId)
    {
        if (CountDistinctStations(cloud) > 1)
            return;
        cloud.FillStation(stationId);
    }

    public static List<PointCloudBuffer> SplitStationsByImport(PointCloudBuffer cloud)
    {
        if (!cloud.HasStation || cloud.Station is null)
            return [];
        var map = new Dictionary<ushort, PointCloudBuffer>();
        for (int i = 0; i < cloud.Count; i++)
        {
            ushort id = cloud.Station[i];
            if (!map.TryGetValue(id, out var part))
            {
                part = new PointCloudBuffer { Name = $"{cloud.Name}_st{id}", ScannerKind = ScannerKind.Tls };
                part.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
                map[id] = part;
            }
            part.AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i],
                cloud.HasTime ? cloud.Time![i] : null, station: id);
        }
        return map.OrderBy(k => k.Key).Select(k => { k.Value.Trim(); return k.Value; }).Where(s => s.Count > 10).ToList();
    }

    public static List<PointCloudIcp.RigidTransform> MultiViewRefine(
        IReadOnlyList<PointCloudBuffer> stations,
        IReadOnlyList<PointCloudIcp.RigidTransform> chainPoses)
    {
        var poses = chainPoses.ToList();
        if (stations.Count < 3) return poses;
        for (int iter = 0; iter < 2; iter++)
        {
            for (int i = 1; i < stations.Count; i++)
            {
                var others = new PointCloudBuffer { Name = "mv_others", ScannerKind = ScannerKind.Tls };
                others.SetOrigin(stations[0].OriginX, stations[0].OriginY, stations[0].OriginZ);
                for (int j = 0; j < stations.Count; j++)
                {
                    if (j == i) continue;
                    PointCloudProcessingPipeline.AppendTransformedPublic(others, stations[j], poses[j]);
                }
                others.Trim();
                var moved = PointCloudProcessingPipeline.TransformCopyPublic(stations[i], poses[i]);
                var icp = PointCloudIcp.Align(moved, others, maxIterations: 8, voxelSize: 0.25, trimmed: true, huber: true);
                if (double.IsFinite(icp.Rmse))
                    poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], icp);
            }
        }
        return poses;
    }

    public static string HonestMetricName(string uiLabel)
    {
        if (uiLabel.Contains("GICP", StringComparison.OrdinalIgnoreCase))
            return "point-to-plane ICP (nie GICP płaszczyzna–płaszczyzna)";
        if (uiLabel.Contains("NDT", StringComparison.OrdinalIgnoreCase))
            return NdtUsedLabel();
        return uiLabel;
    }

    static string NdtUsedLabel() => "NDT voxel (średnia+kowariancja) albo voxel ICP — nazwa zgodna z użytą metryką";

    public sealed class MetricAb
    {
        public double PointToPointRmse { get; init; }
        public double PointToPlaneRmse { get; init; }
        public string Winner { get; init; } = "";
        public string Summary { get; init; } = "";
    }

    public static MetricAb CompareMetrics(PointCloudBuffer a, PointCloudBuffer b, string scene)
    {
        var p2p = PointCloudIcp.Align(a, b, maxIterations: 10, voxelSize: 0.3, pointToPlane: false, trimmed: true);
        var p2l = PointCloudIcp.Align(a, b, maxIterations: 10, voxelSize: 0.3, pointToPlane: true, trimmed: true);
        string win = p2l.Rmse <= p2p.Rmse ? "point-to-plane" : "point-to-point";
        return new MetricAb
        {
            PointToPointRmse = p2p.Rmse,
            PointToPlaneRmse = p2l.Rmse,
            Winner = win,
            Summary = $"A/B metryk [{scene}]: p2p={p2p.Rmse:F3} p2plane={p2l.Rmse:F3} → {win}"
        };
    }

    static void Centroid(PointCloudBuffer c, out double x, out double y, out double z)
    {
        x = y = z = 0;
        if (c.Count == 0) return;
        for (int i = 0; i < c.Count; i++)
        {
            x += c.OriginX + c.X[i];
            y += c.OriginY + c.Y[i];
            z += c.OriginZ + c.Z[i];
        }
        x /= c.Count; y /= c.Count; z /= c.Count;
    }
}
