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
        byte[] beforeCars = (byte[])cloud.Classification.Clone();
        ReclaimLowVegetationCars(cloud, dem, ct);
        GrowVehiclesFromNeighbors(cloud, dem, ct);
        DropNewRoofSlabVehicles(cloud, beforeCars, ct);
        ReclaimClusters(cloud, dem, ClusterKind.Pole, AsprsClassification.Pole, ct);
        DropPolePointsOffShaft(cloud, ct);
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
        DropPolePointsOffShaft(cloud, ct);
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

        double cell = kind == ClusterKind.Person ? 0.28 : kind == ClusterKind.Pole ? 0.32 : kind == ClusterKind.Vehicle ? 0.40 : 0.55;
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
        if (kind != ClusterKind.Fence && c.Count < minN) return false;
        return kind switch
        {
            ClusterKind.Vehicle =>
                VehicleClusterLooksLikeCar(cloud, c),
            ClusterKind.Tree =>
                c.MaxHag >= 2.15
                && c.Height >= 1.6
                && c.SpanXy is >= 0.9 and <= 24
                && !(c.ThinXy < 0.55 && c.SpanXy > 5.5 && c.Height > 3.5),
            ClusterKind.Fence =>
                FenceClusterLooksLikeLine(cloud, c),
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
                && PersonLooksMovingOrStanding(cloud, c)
                && !PersonTouchesVehicleMass(cloud, c),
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

        var clusters = BuildClusters(cloud, dem, Candidate, 0.40, ct);
        var shaftGrid = BuildXyGrid(cloud, 0.50);
        foreach (var c in clusters)
        {
            if (!ClusterMatches(c, ClusterKind.Vehicle, cloud)) continue;
            foreach (int i in c.Indices)
            {
                byte cur = cloud.Classification[i];
                if (cur is AsprsClassification.Vehicle)
                    continue;
                if (cur is AsprsClassification.Pole && PolePointHasShaft(cloud, i, shaftGrid, 0.50))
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
            cloud, dem, i => cloud.Classification[i] == AsprsClassification.Fence, 0.50, ct);
        clusters = StitchFenceFragments(cloud, dem, clusters, ct);
        var keep = new bool[cloud.Count];
        foreach (var c in clusters)
        {
            if (!FenceClusterLooksLikeLine(cloud, c)) continue;
            if (FenceClusterIsWallBase(cloud, dem, c)) continue;
            // Bok auta ma długość samochodu; prawdziwy płot jest dłuższy.
            if (FenceAlongLength(cloud, c) <= 6.8) continue;
            foreach (int i in c.Indices)
                keep[i] = true;
        }
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] == AsprsClassification.Fence && !keep[i])
                cloud.Classification[i] = AsprsClassification.Unclassified;
        }
    }

    /// <summary>
    /// Niska roślinność na aucie często zostaje poza klastrem Vehicle, bo sąsiad podnosi wysokość
    /// albo rząd aut skleja się w blob szerszy niż jeden samochód.
    /// </summary>
    private static void ReclaimLowVegetationCars(PointCloudBuffer cloud, DemGrid dem, CancellationToken ct)
    {
        // Hybrid DEM ma komórkę ~2 m; HAG auta liczymy na drobniejszej siatce.
        dem = BuildMinZDem(cloud, 0.5);
        bool LowCarBand(int i)
        {
            if (cloud.Classification[i] != AsprsClassification.LowVegetation) return false;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) return false;
            double hag = z - gz;
            return hag is >= 0.32 and <= 2.40;
        }

        var clusters = BuildClusters(cloud, dem, LowCarBand, 0.40, ct);
        foreach (var c in clusters)
        {
            ct.ThrowIfCancellationRequested();
            if ((VehicleClusterLooksLikeCar(cloud, c) || LowVegClusterLooksLikeCarSide(cloud, c))
                && ClusterHasCarSides(cloud, dem, c))
            {
                foreach (int i in c.Indices)
                    cloud.Classification[i] = AsprsClassification.Vehicle;
                continue;
            }
            SplitAndReclaimCarRow(cloud, dem, c);
        }

        AttachLowVegCarSides(cloud, dem, ct);
    }

    private static bool LowVegClusterLooksLikeCarSide(PointCloudBuffer cloud, ClusterStat c)
    {
        if (c.Height is < 0.45 or > 2.20) return false;
        if (c.MeanHag is < 0.35 or > 1.85) return false;
        if (c.MaxHag > 2.35) return false;
        if (!TryFencePca(cloud, c, out double length, out double thickness, out double linearity))
            return false;
        double width = 2.0 * thickness;
        return length is >= 3.4 and <= 6.6
            && width is >= 0.28 and <= 0.72
            && linearity >= 0.90
            && c.Count >= 80;
    }

    private static void SplitAndReclaimCarRow(PointCloudBuffer cloud, DemGrid dem, ClusterStat c)
    {
        if (c.MeanHag is < 0.35 or > 2.05) return;
        if (c.MaxHag > 2.75) return;
        if (!TryFenceAxis(cloud, c, out double dirX, out double dirY,
                out _, out _, out _, out _,
                out double length, out double thickness, out _))
            return;
        double width = 2.0 * thickness;
        if (width is < 0.70 or > 8.0) return;
        if (length is < 6.5 or > 28) return;
        if (!ClusterHasCarSides(cloud, dem, c)) return;

        // Rząd aut bokiem: długa oś to rząd, szerokość ≈ długość auta.
        // Auta zderzak w zderzak: szerokość zostaje szerokością auta.
        double slice = width > 3.4 ? 2.25 : 5.0;
        double sx = 0, sy = 0;
        foreach (int i in c.Indices)
        {
            sx += cloud.OriginX + cloud.X[i];
            sy += cloud.OriginY + cloud.Y[i];
        }
        double mx = sx / c.Count, my = sy / c.Count;
        var bins = new Dictionary<int, List<int>>();
        foreach (int i in c.Indices)
        {
            double t = (cloud.OriginX + cloud.X[i] - mx) * dirX + (cloud.OriginY + cloud.Y[i] - my) * dirY;
            int bin = (int)Math.Floor(t / slice);
            if (!bins.TryGetValue(bin, out var list))
            {
                list = [];
                bins[bin] = list;
            }
            list.Add(i);
        }

        foreach (var sliceIdx in bins.Values)
        {
            if (sliceIdx.Count < 40) continue;
            var part = MeasureCluster(cloud, dem, sliceIdx);
            if ((VehicleClusterLooksLikeCar(cloud, part) || LowVegClusterLooksLikeCarSide(cloud, part))
                && ClusterHasCarSides(cloud, dem, part))
            {
                foreach (int i in sliceIdx)
                    cloud.Classification[i] = AsprsClassification.Vehicle;
            }
        }
    }

    private static void AttachLowVegCarSides(PointCloudBuffer cloud, DemGrid dem, CancellationToken ct)
    {
        bool LowCarBand(int i)
        {
            if (cloud.Classification[i] != AsprsClassification.LowVegetation) return false;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) return false;
            double hag = z - gz;
            return hag is >= 0.32 and <= 2.40;
        }

        var clusters = BuildClusters(cloud, dem, LowCarBand, 0.40, ct);
        foreach (var c in clusters)
        {
            ct.ThrowIfCancellationRequested();
            if (!LowVegClusterLooksLikeCarSide(cloud, c)) continue;
            if (!ClusterTouchesVehicle(cloud, c, 1.35)) continue;
            foreach (int i in c.Indices)
                cloud.Classification[i] = AsprsClassification.Vehicle;
        }
    }

    private static bool ClusterTouchesVehicle(PointCloudBuffer cloud, ClusterStat c, double radius)
    {
        double r2 = radius * radius;
        int step = Math.Max(1, c.Count / 40);
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] != AsprsClassification.Vehicle) continue;
            double vx = cloud.OriginX + cloud.X[i];
            double vy = cloud.OriginY + cloud.Y[i];
            for (int k = 0; k < c.Indices.Count; k += step)
            {
                int j = c.Indices[k];
                double dx = cloud.OriginX + cloud.X[j] - vx;
                double dy = cloud.OriginY + cloud.Y[j] - vy;
                if (dx * dx + dy * dy <= r2) return true;
            }
        }
        return false;
    }

    private static bool PolePointHasShaft(PointCloudBuffer cloud, int i) =>
        PolePointHasShaft(cloud, i, BuildXyGrid(cloud, 0.50), 0.50);

    private static bool PolePointHasShaft(
        PointCloudBuffer cloud, int i, List<int>?[] grid, double cell)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        double x = cloud.OriginX + cloud.X[i];
        double y = cloud.OriginY + cloud.Y[i];
        double z = cloud.OriginZ + cloud.Z[i];
        int ix = (int)((x - b.MinX) / cell);
        int iy = (int)((y - b.MinY) / cell);
        int up = 0;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int nx = ix + dx, ny = iy + dy;
            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
            var list = grid[ny * w + nx];
            if (list is null) continue;
            foreach (int j in list)
            {
                double ddx = cloud.OriginX + cloud.X[j] - x;
                double ddy = cloud.OriginY + cloud.Y[j] - y;
                if (ddx * ddx + ddy * ddy > 0.45 * 0.45) continue;
                double dz = cloud.OriginZ + cloud.Z[j] - z;
                if (dz is > 0.55 and < 3.2 && ++up >= 2) return true;
            }
        }
        return false;
    }

    private static List<int>?[] BuildXyGrid(PointCloudBuffer cloud, double cell)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        var grid = new List<int>?[w * h];
        if (w * (long)h > 3_500_000) return grid;
        for (int i = 0; i < cloud.Count; i++)
        {
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            (grid[iy * w + ix] ??= []).Add(i);
        }
        return grid;
    }

    /// <summary>
    /// Auto ma boki: sporo punktów między 0,45 a 1,15 m nad gruntem.
    /// Płyta dachu albo daszek ma prawie same punkty w jednej wysokości.
    /// </summary>
    private static bool ClusterHasCarSides(PointCloudBuffer cloud, DemGrid dem, ClusterStat c)
    {
        int side = 0, n = 0;
        foreach (int i in c.Indices)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            n++;
            double hag = z - gz;
            if (hag is >= 0.45 and < 1.15) side++;
        }
        return n > 0 && side >= Math.Max(8, (int)(0.12 * n));
    }

    /// <summary>
    /// Nowo dopisany Pojazd, który jest samą płytą dachu, wraca do poprzedniej klasy.
    /// Rząd aut z bokami zostaje.
    /// </summary>
    private static void DropNewRoofSlabVehicles(PointCloudBuffer cloud, byte[] before, CancellationToken ct)
    {
        var dem = BuildMinZDem(cloud, 0.5);
        var clusters = BuildClusters(
            cloud, dem, i => cloud.Classification[i] == AsprsClassification.Vehicle, 0.40, ct);
        foreach (var c in clusters)
        {
            ct.ThrowIfCancellationRequested();
            if (ClusterHasCarSides(cloud, dem, c)) continue;
            if (!TryFencePca(cloud, c, out double length, out double thickness, out double linearity))
                continue;
            double width = 2.0 * thickness;
            bool slab = length > 8.2 || width > 3.4 || (linearity >= 0.95 && length > 6.0);
            if (!slab) continue;
            foreach (int i in c.Indices)
            {
                if (before[i] != AsprsClassification.Vehicle)
                    cloud.Classification[i] = before[i];
            }
        }
    }

    /// <summary>
    /// W klastrze słupa z wysokim trzonem zdejmij niskie punkty odsunięte od osi.
    /// To punkty dachu auta przy słupie. Sam trzon zostaje.
    /// </summary>
    private static void DropPolePointsOffShaft(PointCloudBuffer cloud, CancellationToken ct)
    {
        var dem = BuildMinZDem(cloud, 0.5);
        const double cell = 0.60;
        var grid = BuildXyGrid(cloud, cell);
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        var clusters = BuildClusters(
            cloud, dem, i => cloud.Classification[i] == AsprsClassification.Pole, 0.32, ct);
        foreach (var c in clusters)
        {
            ct.ThrowIfCancellationRequested();
            if (c.SpanXy <= 0.70) continue;
            double ax = 0, ay = 0;
            int shaft = 0;
            foreach (int i in c.Indices)
            {
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                if (!TrySampleDem(dem, x, y, out double gz)) continue;
                if (z - gz <= 2.2) continue;
                ax += x; ay += y; shaft++;
            }
            if (shaft < 2) continue;
            ax /= shaft; ay /= shaft;
            foreach (int i in c.Indices)
            {
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                if (!TrySampleDem(dem, x, y, out double gz)) continue;
                if (z - gz > 2.2) continue;
                double dx = x - ax, dy = y - ay;
                if (dx * dx + dy * dy <= 0.32 * 0.32) continue;
                if (!HasWideNonPoleNeighborhood(cloud, grid, w, h, cell, i, x, y, z))
                    continue;
                cloud.Classification[i] = AsprsClassification.Unclassified;
            }
        }
    }

    private static bool HasWideNonPoleNeighborhood(
        PointCloudBuffer cloud, List<int>?[] grid, int w, int h, double cell,
        int i, double x, double y, double z)
    {
        var b = cloud.Bounds;
        double minX = x, maxX = x, minY = y, maxY = y;
        int near = 0;
        int ix = (int)((x - b.MinX) / cell);
        int iy = (int)((y - b.MinY) / cell);
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -2; dx <= 2; dx++)
        {
            int nx = ix + dx, ny = iy + dy;
            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
            var list = grid[ny * w + nx];
            if (list is null) continue;
            foreach (int j in list)
            {
                if (j == i || cloud.Classification[j] == AsprsClassification.Pole) continue;
                double ddx = cloud.OriginX + cloud.X[j] - x;
                double ddy = cloud.OriginY + cloud.Y[j] - y;
                if (ddx * ddx + ddy * ddy > 1.2 * 1.2) continue;
                if (Math.Abs(cloud.OriginZ + cloud.Z[j] - z) > 0.40) continue;
                double xx = cloud.OriginX + cloud.X[j], yy = cloud.OriginY + cloud.Y[j];
                if (xx < minX) minX = xx; if (xx > maxX) maxX = xx;
                if (yy < minY) minY = yy; if (yy > maxY) maxY = yy;
                near++;
            }
        }
        return near >= 8 && Math.Max(maxX - minX, maxY - minY) > 0.70;
    }

    /// <summary>
    /// Tylko pojazdy odrzuca klaster dłuższy niż jedno auto. Rząd z bokami tniemy na samochody.
    /// </summary>
    private static void SplitLongVehicleRows(PointCloudBuffer cloud, CancellationToken ct)
    {
        var dem = BuildMinZDem(cloud, 0.5);
        var clusters = BuildClusters(
            cloud, dem, i => cloud.Classification[i] == AsprsClassification.Vehicle, 0.40, ct);
        foreach (var c in clusters)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryFenceAxis(cloud, c, out double dirX, out double dirY,
                    out _, out _, out _, out _,
                    out double length, out double thickness, out _))
                continue;
            if (length <= 8.2) continue;
            double width = 2.0 * thickness;
            if (!ClusterHasCarSides(cloud, dem, c)) continue;
            if (width is < 0.70 or > 8.0) continue;
            if (length > 28) continue;

            double slice = width > 3.4 ? 2.25 : 5.0;
            double sx = 0, sy = 0;
            foreach (int i in c.Indices)
            {
                sx += cloud.OriginX + cloud.X[i];
                sy += cloud.OriginY + cloud.Y[i];
            }
            double mx = sx / c.Count, my = sy / c.Count;
            var bins = new Dictionary<int, List<int>>();
            foreach (int i in c.Indices)
            {
                double t = (cloud.OriginX + cloud.X[i] - mx) * dirX + (cloud.OriginY + cloud.Y[i] - my) * dirY;
                int bin = (int)Math.Floor(t / slice);
                if (!bins.TryGetValue(bin, out var list))
                {
                    list = [];
                    bins[bin] = list;
                }
                list.Add(i);
            }

            foreach (int i in c.Indices)
                cloud.Classification[i] = AsprsClassification.Unclassified;
            foreach (var sliceIdx in bins.Values)
            {
                if (sliceIdx.Count < 40) continue;
                var part = MeasureCluster(cloud, dem, sliceIdx);
                if (!VehicleClusterLooksLikeCar(cloud, part) || !ClusterHasCarSides(cloud, dem, part))
                    continue;
                foreach (int i in sliceIdx)
                    cloud.Classification[i] = AsprsClassification.Vehicle;
            }
        }
    }

    /// <summary>
    /// Auto w układzie własnym XY. AABB myli ukośny samochód z za grubym blobem.
    /// </summary>
    private static bool VehicleClusterLooksLikeCar(PointCloudBuffer cloud, ClusterStat c)
    {
        int minN = Math.Max(12, Math.Min(36, cloud.Count / 100_000));
        if (c.Count < minN) return false;
        if (c.Height is < 0.35 or > 2.55) return false;
        if (c.MeanHag is < 0.35 or > 2.05) return false;
        if (c.MaxHag > 2.75) return false;
        if (!TryFencePca(cloud, c, out double length, out double thickness, out double linearity))
            return false;
        // 4 sigma ≈ pełna szerokość wypełnionego obrysu auta.
        double width = 2.0 * thickness;
        if (length is < 1.55 or > 8.2) return false;
        if (width is < 0.70 or > 3.4) return false;
        if (length / Math.Max(0.25, width) > 4.6) return false;
        if (width < 0.85 && linearity >= 0.92) return false;
        return true;
    }

    /// <summary>
    /// Próbkowanie i dziury w etykiecie tną płot na krótkie odcinki. Sklejamy współliniowe fragmenty.
    /// </summary>
    private static List<ClusterStat> StitchFenceFragments(
        PointCloudBuffer cloud, DemGrid dem, List<ClusterStat> clusters, CancellationToken ct)
    {
        int n = clusters.Count;
        if (n <= 1) return clusters;

        var dirX = new double[n];
        var dirY = new double[n];
        var e0x = new double[n];
        var e0y = new double[n];
        var e1x = new double[n];
        var e1y = new double[n];
        var usable = new bool[n];
        var wall = new bool[n];
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            var c = clusters[i];
            if (c.Count < 8) continue;
            if (!TryFenceAxis(cloud, c, out dirX[i], out dirY[i], out e0x[i], out e0y[i], out e1x[i], out e1y[i],
                    out double length, out double thickness, out double linearity))
                continue;
            if (length < 1.1 || thickness > 0.85 || linearity < 0.78) continue;
            usable[i] = true;
            wall[i] = FenceClusterIsWallBase(cloud, dem, c);
        }

        var parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;
        int Find(int a)
        {
            while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; }
            return a;
        }
        void Union(int a, int b)
        {
            a = Find(a); b = Find(b);
            if (a != b) parent[b] = a;
        }

        const double maxGap = 1.65;
        for (int i = 0; i < n; i++)
        {
            if (!usable[i]) continue;
            for (int j = i + 1; j < n; j++)
            {
                if (!usable[j] || wall[i] != wall[j]) continue;
                double dot = Math.Abs(dirX[i] * dirX[j] + dirY[i] * dirY[j]);
                if (dot < 0.90) continue;
                double gap = MinEndpointGap(e0x[i], e0y[i], e1x[i], e1y[i], e0x[j], e0y[j], e1x[j], e1y[j]);
                if (gap > maxGap) continue;
                Union(i, j);
            }
        }

        var groups = new Dictionary<int, List<int>>();
        for (int i = 0; i < n; i++)
        {
            int root = Find(i);
            if (!groups.TryGetValue(root, out var members))
            {
                members = [];
                groups[root] = members;
            }
            members.Add(i);
        }

        var merged = new List<ClusterStat>(groups.Count);
        foreach (var members in groups.Values)
        {
            if (members.Count == 1)
            {
                merged.Add(clusters[members[0]]);
                continue;
            }
            var idx = new List<int>();
            foreach (int m in members)
                idx.AddRange(clusters[m].Indices);
            merged.Add(MeasureCluster(cloud, dem, idx));
        }
        return merged;
    }

    private static double MinEndpointGap(
        double a0x, double a0y, double a1x, double a1y,
        double b0x, double b0y, double b1x, double b1y)
    {
        double Gap(double x0, double y0, double x1, double y1)
        {
            double dx = x0 - x1, dy = y0 - y1;
            return Math.Sqrt(dx * dx + dy * dy);
        }
        return Math.Min(Math.Min(Gap(a0x, a0y, b0x, b0y), Gap(a0x, a0y, b1x, b1y)),
            Math.Min(Gap(a1x, a1y, b0x, b0y), Gap(a1x, a1y, b1x, b1y)));
    }

    private static bool TryFenceAxis(
        PointCloudBuffer cloud, ClusterStat c,
        out double dirX, out double dirY,
        out double e0x, out double e0y, out double e1x, out double e1y,
        out double length, out double thickness, out double linearity)
    {
        dirX = 1; dirY = 0; e0x = e0y = e1x = e1y = 0;
        if (!TryFencePca(cloud, c, out length, out thickness, out linearity) || c.Count < 6)
            return false;
        double sx = 0, sy = 0;
        foreach (int i in c.Indices)
        {
            sx += cloud.OriginX + cloud.X[i];
            sy += cloud.OriginY + cloud.Y[i];
        }
        double mx = sx / c.Count, my = sy / c.Count;
        double xx = 0, yy = 0, xy = 0;
        foreach (int i in c.Indices)
        {
            double dx = cloud.OriginX + cloud.X[i] - mx;
            double dy = cloud.OriginY + cloud.Y[i] - my;
            xx += dx * dx;
            yy += dy * dy;
            xy += dx * dy;
        }
        xx /= c.Count; yy /= c.Count; xy /= c.Count;
        double tr = xx + yy;
        double det = xx * yy - xy * xy;
        double disc = Math.Max(0, tr * tr / 4 - det);
        double l1 = tr / 2 + Math.Sqrt(disc);
        dirX = l1 - yy;
        dirY = xy;
        if (Math.Abs(dirX) + Math.Abs(dirY) < 1e-12)
        {
            dirX = xy;
            dirY = l1 - xx;
        }
        double norm = Math.Sqrt(dirX * dirX + dirY * dirY);
        if (norm < 1e-12) { dirX = 1; dirY = 0; }
        else { dirX /= norm; dirY /= norm; }

        double tMin = double.PositiveInfinity, tMax = double.NegativeInfinity;
        foreach (int i in c.Indices)
        {
            double t = (cloud.OriginX + cloud.X[i] - mx) * dirX + (cloud.OriginY + cloud.Y[i] - my) * dirY;
            if (t < tMin) tMin = t;
            if (t > tMax) tMax = t;
        }
        e0x = mx + dirX * tMin; e0y = my + dirY * tMin;
        e1x = mx + dirX * tMax; e1y = my + dirY * tMax;
        return true;
    }

    private static ClusterStat MeasureCluster(PointCloudBuffer cloud, DemGrid dem, List<int> g)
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
        return new ClusterStat
        {
            Indices = g,
            MinX = minX, MaxX = maxX, MinY = minY, MaxY = maxY,
            MinZ = minZ, MaxZ = maxZ,
            MinHag = double.IsFinite(minH) ? minH : 0,
            MaxHag = double.IsFinite(maxH) ? maxH : 0,
            MeanHag = nH == 0 ? 0 : sumH / nH
        };
    }

    /// <summary>
    /// Cienka linia w układzie własnym XY. AABB myli ukośny płot z grubym blobem.
    /// </summary>
    private static bool FenceClusterLooksLikeLine(PointCloudBuffer cloud, ClusterStat c)
    {
        int minN = Math.Max(12, cloud.Count / 250_000);
        if (c.Count < minN) return false;
        if (!TryFencePca(cloud, c, out double length, out double thickness, out double linearity))
            return false;
        double hagSpan = c.MaxHag - c.MinHag;
        return length >= 4.5
            && thickness <= 0.72
            && linearity >= 0.86
            && c.MaxHag is >= 0.35 and <= 2.85
            && hagSpan <= 2.6
            && length / Math.Max(0.12, thickness) >= 6.0;
    }

    private static double FenceAlongLength(PointCloudBuffer cloud, ClusterStat c) =>
        TryFencePca(cloud, c, out double length, out _, out _) ? length : c.SpanXy;

    private static bool TryFencePca(
        PointCloudBuffer cloud, ClusterStat c, out double length, out double thickness, out double linearity)
    {
        length = 0;
        thickness = 0;
        linearity = 0;
        if (c.Count < 6) return false;
        double sx = 0, sy = 0;
        foreach (int i in c.Indices)
        {
            sx += cloud.OriginX + cloud.X[i];
            sy += cloud.OriginY + cloud.Y[i];
        }
        double mx = sx / c.Count, my = sy / c.Count;
        double xx = 0, yy = 0, xy = 0;
        foreach (int i in c.Indices)
        {
            double dx = cloud.OriginX + cloud.X[i] - mx;
            double dy = cloud.OriginY + cloud.Y[i] - my;
            xx += dx * dx;
            yy += dy * dy;
            xy += dx * dy;
        }
        xx /= c.Count;
        yy /= c.Count;
        xy /= c.Count;
        double tr = xx + yy;
        double det = xx * yy - xy * xy;
        double disc = Math.Max(0, tr * tr / 4 - det);
        double l1 = tr / 2 + Math.Sqrt(disc);
        double l2 = Math.Max(0, tr / 2 - Math.Sqrt(disc));
        linearity = l1 + l2 <= 1e-12 ? 0 : (l1 - l2) / (l1 + l2);
        // 2 sigma ≈ pełna szerokość cienkiej linii MLS.
        thickness = 2.0 * Math.Sqrt(l2);
        length = 4.0 * Math.Sqrt(Math.Max(0, l1));
        return true;
    }

    /// <summary>Podstawa muru jest liniowa jak płot, ale fasada stoi bezpośrednio nad nią.</summary>
    private static bool FenceClusterIsWallBase(PointCloudBuffer cloud, DemGrid dem, ClusterStat c)
    {
        var b = cloud.Bounds;
        const double cell = 0.45;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * (long)h > 3_500_000) return false;
        var tall = new int[w * h];
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] != AsprsClassification.Building) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz) || z - gz < 3.15) continue;
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            tall[iy * w + ix]++;
        }

        int underWall = 0;
        int step = Math.Max(1, c.Count / 80);
        int sampled = 0;
        for (int k = 0; k < c.Indices.Count; k += step)
        {
            int i = c.Indices[k];
            sampled++;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            bool hit = false;
            for (int dy = -1; dy <= 1 && !hit; dy++)
            for (int dx = -1; dx <= 1 && !hit; dx++)
            {
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                if (tall[ny * w + nx] >= 3) hit = true;
            }
            if (hit) underWall++;
        }
        return sampled > 0 && underWall >= sampled * 0.45;
    }

    /// <summary>
    /// Punkty auta często zostają jako niska roślinność. Doklej je do ziarna Pojazd
    /// w pasmie HAG auta, bez wychodzenia poza obrys klastra.
    /// </summary>
    private static void GrowVehiclesFromNeighbors(PointCloudBuffer cloud, DemGrid dem, CancellationToken ct)
    {
        var b = cloud.Bounds;
        const double cell = 0.55;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * (long)h > 3_500_000) return;

        var veh = new List<int>?[w * h];
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] != AsprsClassification.Vehicle) continue;
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            (veh[iy * w + ix] ??= []).Add(i);
        }

        const double r2 = 0.92 * 0.92;
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            byte c = cloud.Classification[i];
            if (c is not (AsprsClassification.LowVegetation or AsprsClassification.MediumVegetation
                or AsprsClassification.Unclassified))
                continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag is < 0.38 or > 2.35) continue;
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            bool near = false;
            for (int dy = -1; dy <= 1 && !near; dy++)
            for (int dx = -1; dx <= 1 && !near; dx++)
            {
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                var list = veh[ny * w + nx];
                if (list is null) continue;
                foreach (int j in list)
                {
                    double ddx = cloud.OriginX + cloud.X[j] - x;
                    double ddy = cloud.OriginY + cloud.Y[j] - y;
                    if (ddx * ddx + ddy * ddy <= r2)
                    {
                        near = true;
                        break;
                    }
                }
            }
            if (!near) continue;
            cloud.Classification[i] = AsprsClassification.Vehicle;
            int gx = (int)((x - b.MinX) / cell);
            int gy = (int)((y - b.MinY) / cell);
            if ((uint)gx < (uint)w && (uint)gy < (uint)h)
                (veh[gy * w + gx] ??= []).Add(i);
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
    /// Fragment drzwi lub boku auta ma kształt osoby, ale siedzi w większej masie o wysokości auta.
    /// </summary>
    private static bool PersonTouchesVehicleMass(PointCloudBuffer cloud, ClusterStat c)
    {
        double cx = 0.5 * (c.MinX + c.MaxX);
        double cy = 0.5 * (c.MinY + c.MaxY);
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        int near = 0;
        const double r2 = 2.4 * 2.4;
        double zLo = c.MinZ - 0.15;
        double zHi = c.MinZ + 2.35;
        for (int i = 0; i < cloud.Count; i++)
        {
            byte cls = cloud.Classification[i];
            if (cls is AsprsClassification.Ground or AsprsClassification.RoadSurface
                or AsprsClassification.Sidewalk or AsprsClassification.Water
                or AsprsClassification.HighVegetation or AsprsClassification.Tree
                or AsprsClassification.LowPointNoise or AsprsClassification.HighNoise)
                continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double dx = x - cx, dy = y - cy;
            if (dx * dx + dy * dy > r2) continue;
            double z = cloud.OriginZ + cloud.Z[i];
            if (z < zLo || z > zHi) continue;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
            near++;
        }
        if (near < 18) return false;
        double span = Math.Max(maxX - minX, maxY - minY);
        return span > 1.70 || near >= c.Count * 4;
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
