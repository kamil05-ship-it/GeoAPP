using System;
using System.Collections.Generic;
using System.Threading;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

public static partial class PointCloudClassifier
{
    private enum ClusterKind
    {
        Vehicle,
        Tree,
        Fence,
        Pole,
        Person
    }

    private readonly struct ClusterStat
    {
        public required List<int> Indices { get; init; }
        public double MinX { get; init; }
        public double MaxX { get; init; }
        public double MinY { get; init; }
        public double MaxY { get; init; }
        public double MinZ { get; init; }
        public double MaxZ { get; init; }
        public double MinHag { get; init; }
        public double MaxHag { get; init; }
        public double MeanHag { get; init; }
        public double Dx => MaxX - MinX;
        public double Dy => MaxY - MinY;
        public double SpanXy => Math.Max(Dx, Dy);
        public double ThinXy => Math.Min(Dx, Dy);
        public double Height => MaxZ - MinZ;
        public int Count => Indices.Count;
    }

    /// <summary>Po Hybrid: odzyskaj zwarte auta, słupy i pieszych z mylnych klas.</summary>
    private static void ReclaimUrbanObjects(PointCloudBuffer cloud, DemGrid dem, CancellationToken ct)
    {
        ReclaimPersonSizedVehicleClusters(cloud, dem, ct);
        ReclaimClusters(cloud, dem, ClusterKind.Person, AsprsClassification.Person, ct);
        ReclaimClusters(cloud, dem, ClusterKind.Pole, AsprsClassification.Pole, ct);
        ReclaimClusters(cloud, dem, ClusterKind.Vehicle, AsprsClassification.Vehicle, ct);
        RelabelVehicleBlobs(cloud, dem, ct);
    }

    private static Result ClassifyFencesOnly(
        PointCloudBuffer cloud, double cellSize, double clothRes, double rigidness,
        CancellationToken ct, IProgress<PointCloudJobProgress>? job)
    {
        byte[]? existing = Snapshot(cloud);
        PointCloudProgress.Report(job, "Tylko płoty: Hybrid + linia…", 0.08, "cls");
        ClassifyGeoAppHybrid(cloud, cellSize, clothRes, rigidness, ct, job);
        var dem = BuildMinZDem(cloud, Math.Max(0.5, cellSize));
        DropTallFencePoints(cloud, dem, ct);
        FilterFenceClusters(cloud, dem, ct);
        KeepOnlyClass(cloud, AsprsClassification.Fence);
        DropSparseClassPoints(cloud, AsprsClassification.Fence, radius: 1.15, minNeighbors: 3, ct);
        return Finish(cloud, existing, "Tylko płoty (reszta Unclassified)");
    }

    private static Result ClassifyPolesOnly(
        PointCloudBuffer cloud, double cellSize, double clothRes, double rigidness,
        CancellationToken ct, IProgress<PointCloudJobProgress>? job)
    {
        byte[]? existing = Snapshot(cloud);
        PointCloudProgress.Report(job, "Tylko słupy: Hybrid + pion…", 0.08, "cls");
        ClassifyGeoAppHybrid(cloud, cellSize, clothRes, rigidness, ct, job);
        var dem = BuildMinZDem(cloud, Math.Max(0.5, cellSize));
        ReclaimClusters(cloud, dem, ClusterKind.Pole, AsprsClassification.Pole, ct);
        FilterSingleClassClusters(cloud, AsprsClassification.Pole, ClusterKind.Pole, ct);
        KeepOnlyClass(cloud, AsprsClassification.Pole);
        return Finish(cloud, existing, "Tylko słupy (reszta Unclassified)");
    }

    private static Result ClassifyPeopleOnly(
        PointCloudBuffer cloud, double cellSize, double clothRes, double rigidness,
        CancellationToken ct, IProgress<PointCloudJobProgress>? job)
    {
        byte[]? existing = Snapshot(cloud);
        PointCloudProgress.Report(job, "Tylko piesi: kształt + ruch…", 0.08, "cls");
        ClassifyGeoAppHybrid(cloud, cellSize, clothRes, rigidness, ct, job);
        var dem = BuildMinZDem(cloud, Math.Max(0.5, cellSize));
        ReclaimClusters(cloud, dem, ClusterKind.Person, AsprsClassification.Person, ct);
        FilterSingleClassClusters(cloud, AsprsClassification.Person, ClusterKind.Person, ct);
        KeepOnlyClass(cloud, AsprsClassification.Person);
        return Finish(cloud, existing, "Tylko piesi (reszta Unclassified)");
    }

    private static void DropSparseClassPoints(
        PointCloudBuffer cloud, byte cls, double radius, int minNeighbors, CancellationToken ct)
    {
        var b = cloud.Bounds;
        double cell = Math.Max(0.4, radius);
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * h > 3_500_000) return;
        var buckets = new List<int>?[w * h];
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] != cls) continue;
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            (buckets[iy * w + ix] ??= []).Add(i);
        }
        double r2 = radius * radius;
        var drop = new bool[cloud.Count];
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (cloud.Classification[i] != cls) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            int neigh = 0;
            for (int dy = -1; dy <= 1 && neigh < minNeighbors; dy++)
            for (int dx = -1; dx <= 1 && neigh < minNeighbors; dx++)
            {
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                var list = buckets[ny * w + nx];
                if (list is null) continue;
                foreach (int j in list)
                {
                    if (j == i) continue;
                    double ddx = cloud.OriginX + cloud.X[j] - x;
                    double ddy = cloud.OriginY + cloud.Y[j] - y;
                    if (ddx * ddx + ddy * ddy <= r2 && ++neigh >= minNeighbors)
                        break;
                }
            }
            if (neigh < minNeighbors) drop[i] = true;
        }
        for (int i = 0; i < cloud.Count; i++)
            if (drop[i]) cloud.Classification[i] = AsprsClassification.Unclassified;
    }

    private static void KeepOnlyClass(PointCloudBuffer cloud, byte keep)
    {
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] != keep)
                cloud.Classification[i] = AsprsClassification.Unclassified;
        }
    }

    private static void FilterSingleClassClusters(
        PointCloudBuffer cloud, byte cls, ClusterKind kind, CancellationToken ct, double cell = 0.55)
    {
        var dem = BuildMinZDem(cloud, 0.6);
        var clusters = BuildClusters(cloud, dem, i => cloud.Classification[i] == cls, cell, ct);
        var keep = new bool[cloud.Count];
        foreach (var c in clusters)
        {
            if (!ClusterMatches(c, kind, cloud)) continue;
            foreach (int i in c.Indices)
                keep[i] = true;
        }
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] == cls && !keep[i])
                cloud.Classification[i] = AsprsClassification.Unclassified;
        }
    }

    /// <summary>
    /// Hybrid często oznacza pieszego jako Vehicle. Bierzemy cały klaster Vehicle,
    /// gdy ma kształt osoby i nie ma kształtu auta — bez wycinania drzwi z samochodu.
    /// </summary>
    private static void ReclaimPersonSizedVehicleClusters(
        PointCloudBuffer cloud, DemGrid dem, CancellationToken ct)
    {
        var clusters = BuildClusters(
            cloud, dem, i => cloud.Classification[i] == AsprsClassification.Vehicle, 0.55, ct);
        foreach (var c in clusters)
        {
            if (ClusterMatches(c, ClusterKind.Vehicle, cloud)) continue;
            if (!ClusterMatches(c, ClusterKind.Person, cloud)) continue;
            foreach (int i in c.Indices)
                cloud.Classification[i] = AsprsClassification.Person;
        }
    }

    private static void ReclaimClusters(
        PointCloudBuffer cloud, DemGrid dem, ClusterKind kind, byte target, CancellationToken ct)
    {
        bool Candidate(int i)
        {
            byte c = cloud.Classification[i];
            if (c is AsprsClassification.Ground or AsprsClassification.RoadSurface
                or AsprsClassification.Water or AsprsClassification.LowPointNoise
                or AsprsClassification.HighNoise)
                return false;
            if (kind == ClusterKind.Vehicle)
                return c is AsprsClassification.Vehicle or AsprsClassification.Unclassified
                    or AsprsClassification.LowVegetation or AsprsClassification.MediumVegetation
                    or AsprsClassification.Fence;
            if (kind == ClusterKind.Pole)
                return c is not AsprsClassification.Vehicle and not AsprsClassification.Fence
                    and not AsprsClassification.Person;
            // Person: nie tnij auta na kawałki. Vehicle→Person robi cały klaster poniżej.
            return c is AsprsClassification.Person or AsprsClassification.Unclassified
                or AsprsClassification.LowVegetation or AsprsClassification.MediumVegetation
                or AsprsClassification.Building;
        }

        double cell = kind == ClusterKind.Person ? 0.28 : kind == ClusterKind.Pole ? 0.32 : 0.55;
        var clusters = BuildClusters(cloud, dem, Candidate, cell, ct);
        foreach (var c in clusters)
        {
            if (!ClusterMatches(c, kind, cloud)) continue;
            foreach (int i in c.Indices)
            {
                byte cur = cloud.Classification[i];
                if (kind == ClusterKind.Vehicle
                    && cur is AsprsClassification.Building
                    && c.MaxHag > 2.6)
                    continue;
                cloud.Classification[i] = target;
            }
        }
    }

    private static bool ClusterMatches(ClusterStat c, ClusterKind kind, PointCloudBuffer cloud)
    {
        int minN = Math.Max(8, cloud.Count / 25_000);
        if (c.Count < minN) return false;
        return kind switch
        {
            ClusterKind.Vehicle =>
                c.Count >= Math.Max(12, minN)
                && c.ThinXy is >= 0.60 and <= 3.5
                && c.SpanXy is >= 1.15 and <= 7.4
                && c.Height is >= 0.35 and <= 2.55
                && c.MeanHag is >= 0.35 and <= 2.05
                && c.MaxHag <= 2.75
                && c.SpanXy / Math.Max(0.2, c.ThinXy) <= 4.8,
            ClusterKind.Tree =>
                c.MaxHag >= 2.15
                && c.Height >= 1.6
                && c.SpanXy is >= 0.9 and <= 24
                && !(c.ThinXy < 0.55 && c.SpanXy > 5.5 && c.Height > 3.5),
            ClusterKind.Fence =>
                c.Count >= 6
                && c.Height is >= 0.20 and <= 2.8
                && c.ThinXy <= 2.45
                && c.SpanXy >= 4.5
                && c.SpanXy / Math.Max(0.2, c.ThinXy) >= 3.0,
            ClusterKind.Pole =>
                c.ThinXy <= 0.95
                && c.SpanXy <= 1.15
                && c.Height >= 2.05
                && c.MaxHag >= 2.2
                && c.MinHag <= 1.1
                && !HasCrownAbove(cloud, c),
            ClusterKind.Person =>
                c.ThinXy is >= 0.12 and <= 1.15
                && c.SpanXy <= 1.35
                && c.Height is >= 0.95 and <= 2.25
                && c.MaxHag is >= 1.05 and <= 2.35
                && c.MinHag <= 0.90
                && PersonLooksMovingOrStanding(cloud, c),
            _ => false
        };
    }

    private static bool HasCrownAbove(PointCloudBuffer cloud, ClusterStat pole)
    {
        double cx = 0.5 * (pole.MinX + pole.MaxX);
        double cy = 0.5 * (pole.MinY + pole.MaxY);
        int crown = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] is not (AsprsClassification.HighVegetation or AsprsClassification.Tree))
                continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= 2.4 * 2.4 && z >= pole.MaxZ - 0.2)
            {
                if (++crown >= 12) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Zwarty blob wielkości auta: płot/pieszy/słup/niska roślinność w środku wracają do Pojazd.
    /// Fasada odpada przez MaxHag/Height w ClusterMatches Vehicle.
    /// </summary>
    private static void RelabelVehicleBlobs(PointCloudBuffer cloud, DemGrid dem, CancellationToken ct)
    {
        bool Candidate(int i)
        {
            byte c = cloud.Classification[i];
            return c is not (AsprsClassification.Ground or AsprsClassification.RoadSurface
                or AsprsClassification.Sidewalk or AsprsClassification.Water
                or AsprsClassification.LowPointNoise or AsprsClassification.HighNoise
                or AsprsClassification.HighVegetation or AsprsClassification.Tree);
        }

        var clusters = BuildClusters(cloud, dem, Candidate, 0.50, ct);
        foreach (var c in clusters)
        {
            if (!ClusterMatches(c, ClusterKind.Vehicle, cloud)) continue;
            foreach (int i in c.Indices)
            {
                byte cur = cloud.Classification[i];
                if (cur is AsprsClassification.Vehicle)
                    continue;
                if (cur is AsprsClassification.Fence or AsprsClassification.Person
                    or AsprsClassification.Pole or AsprsClassification.LowVegetation
                    or AsprsClassification.MediumVegetation or AsprsClassification.Unclassified
                    or AsprsClassification.Building)
                    cloud.Classification[i] = AsprsClassification.Vehicle;
            }
        }
    }

    private static void DropTallFencePoints(PointCloudBuffer cloud, DemGrid dem, CancellationToken ct)
    {
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (cloud.Classification[i] != AsprsClassification.Fence) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag is < 0.20 or > 2.8)
                cloud.Classification[i] = AsprsClassification.Unclassified;
        }
    }

    private static void FilterFenceClusters(PointCloudBuffer cloud, DemGrid dem, CancellationToken ct)
    {
        var clusters = BuildClusters(
            cloud, dem, i => cloud.Classification[i] == AsprsClassification.Fence, 0.40, ct);
        var keep = new bool[cloud.Count];
        foreach (var c in clusters)
        {
            if (!ClusterMatches(c, ClusterKind.Fence, cloud)) continue;
            // Bok auta ma długość auta; długi płot zostaje nawet przy zaparkowanym aucie.
            if (c.SpanXy <= 5.8 && FenceClusterNearVehicle(cloud, c)) continue;
            foreach (int i in c.Indices)
                keep[i] = true;
        }
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] == AsprsClassification.Fence && !keep[i])
                cloud.Classification[i] = AsprsClassification.Unclassified;
        }
    }

    private static bool FenceClusterNearVehicle(PointCloudBuffer cloud, ClusterStat c)
    {
        double cx = 0.5 * (c.MinX + c.MaxX);
        double cy = 0.5 * (c.MinY + c.MaxY);
        int near = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] != AsprsClassification.Vehicle) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= 2.4 * 2.4 && ++near >= 8)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Gdy jest czas punktu, pieszy w ruchu przesuwa centroid. Bez czasu zostaje kształt osoby.
    /// </summary>
    private static bool PersonLooksMovingOrStanding(PointCloudBuffer cloud, ClusterStat c)
    {
        if (!cloud.HasTime || cloud.Time is null || c.Count < 10)
            return true;

        double tMin = double.PositiveInfinity, tMax = double.NegativeInfinity;
        foreach (int i in c.Indices)
        {
            double t = cloud.Time[i];
            if (t < tMin) tMin = t;
            if (t > tMax) tMax = t;
        }
        if (!(tMax > tMin + 0.15))
            return true;

        double mid = 0.5 * (tMin + tMax);
        double x0 = 0, y0 = 0, x1 = 0, y1 = 0;
        int n0 = 0, n1 = 0;
        foreach (int i in c.Indices)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            if (cloud.Time[i] <= mid) { x0 += x; y0 += y; n0++; }
            else { x1 += x; y1 += y; n1++; }
        }
        if (n0 < 3 || n1 < 3) return true;
        double dx = x1 / n1 - x0 / n0;
        double dy = y1 / n1 - y0 / n0;
        double move = Math.Sqrt(dx * dx + dy * dy);
        // Stojąca osoba zostaje; wyraźny marsz też. Odrzuć tylko rozmyty szum bez kształtu.
        return move <= 3.5;
    }

    private static List<ClusterStat> BuildClusters(
        PointCloudBuffer cloud,
        DemGrid dem,
        Func<int, bool> candidate,
        double cell,
        CancellationToken ct)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * h > 3_500_000)
            return [];

        var buckets = new List<int>?[w * h];
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!candidate(i)) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            (buckets[idx] ??= []).Add(i);
        }

        var parent = new int[w * h];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int a)
        {
            while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; }
            return a;
        }
        void Union(int a, int b2)
        {
            a = Find(a); b2 = Find(b2);
            if (a != b2) parent[b2] = a;
        }

        for (int iy = 0; iy < h; iy++)
        for (int ix = 0; ix < w; ix++)
        {
            int idx = iy * w + ix;
            if (buckets[idx] is null) continue;
            if (ix + 1 < w && buckets[idx + 1] is not null) Union(idx, idx + 1);
            if (iy + 1 < h && buckets[idx + w] is not null) Union(idx, idx + w);
            if (ix + 1 < w && iy + 1 < h && buckets[idx + w + 1] is not null) Union(idx, idx + w + 1);
            if (ix > 0 && iy + 1 < h && buckets[idx + w - 1] is not null) Union(idx, idx + w - 1);
        }

        var groups = new Dictionary<int, List<int>>();
        for (int idx = 0; idx < buckets.Length; idx++)
        {
            if (buckets[idx] is null) continue;
            int root = Find(idx);
            if (!groups.TryGetValue(root, out var list))
            {
                list = [];
                groups[root] = list;
            }
            list.AddRange(buckets[idx]!);
        }

        var result = new List<ClusterStat>(groups.Count);
        foreach (var g in groups.Values)
        {
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
            double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
            double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
            double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
            double sumH = 0;
            int nH = 0;
            foreach (int i in g)
            {
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                if (TrySampleDem(dem, x, y, out double gz))
                {
                    double hag = z - gz;
                    if (hag < minH) minH = hag;
                    if (hag > maxH) maxH = hag;
                    sumH += hag;
                    nH++;
                }
            }
            result.Add(new ClusterStat
            {
                Indices = g,
                MinX = minX, MaxX = maxX, MinY = minY, MaxY = maxY,
                MinZ = minZ, MaxZ = maxZ,
                MinHag = double.IsFinite(minH) ? minH : 0,
                MaxHag = double.IsFinite(maxH) ? maxH : 0,
                MeanHag = nH == 0 ? 0 : sumH / nH
            });
        }
        return result;
    }
}
