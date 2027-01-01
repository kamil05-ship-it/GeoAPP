using System;
using System.Collections.Generic;
using System.Threading;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Osobne narzędzia denoise: odbicia okienne, za wysoko, za nisko względem gruntu,
/// oraz obiekt/NMPT-buffer (wierzchołek gęstego obiektu + offset → wyczyść powyżej).
/// </summary>
public static class PointCloudDenoise
{
    public sealed class Result
    {
        public required string Summary { get; init; }
        public int WindowReflectionRemoved { get; init; }
        public int TooHighRemoved { get; init; }
        public int BelowGroundRemoved { get; init; }
        public int ObjectNmptRemoved { get; init; }
        public int TlsReflectionRemoved { get; init; }
        public PointCloudBuffer Cloud { get; init; } = null!;
    }

    public static Result Run(
        PointCloudBuffer cloud,
        PointCloudDenoiseOptions opt,
        CancellationToken ct = default,
        IProgress<PointCloudJobProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(cloud);
        ArgumentNullException.ThrowIfNull(opt);
        if (!opt.EnableWindowReflection && !opt.EnableClipTooHigh && !opt.EnableClipBelowGround
            && !opt.EnableObjectNmptBuffer && !opt.EnableTlsReflection)
            return new Result { Summary = "Denoise: brak włączonych narzędzi.", Cloud = cloud };

        var keep = new bool[cloud.Count];
        Array.Fill(keep, true);
        int win = 0, high = 0, low = 0, obj = 0, tls = 0;

        double cell = EstimateCell(cloud);
        PointCloudProgress.Report(progress, "Denoise: DEM gruntu…", 0.08, "denoise");
        // Robust DEM: per-cell lower percentile — min-Z samotnie wchłania duchy poniżej gruntu.
        var dem = BuildRobustGroundDem(cloud, Math.Max(0.75, cell), percentile: 0.20);

        if (opt.EnableWindowReflection)
        {
            ct.ThrowIfCancellationRequested();
            PointCloudProgress.Report(progress, "Denoise: okna / odbicia…", 0.20, "denoise");
            win = MarkWindowReflections(cloud, keep, dem, opt, cell, ct);
        }

        if (opt.EnableTlsReflection || (opt.EnableWindowReflection && cloud.HasStation))
        {
            ct.ThrowIfCancellationRequested();
            PointCloudProgress.Report(progress, "Denoise: odbicia TLS w otworach…", 0.32, "denoise");
            tls = TlsReflectionCleaner.Mark(cloud, keep, dem, opt, ct);
        }

        if (opt.EnableClipTooHigh)
        {
            ct.ThrowIfCancellationRequested();
            PointCloudProgress.Report(progress, "Denoise: za wysoko…", 0.40, "denoise");
            high = MarkTooHigh(cloud, keep, dem, opt, ct);
        }

        if (opt.EnableClipBelowGround)
        {
            ct.ThrowIfCancellationRequested();
            PointCloudProgress.Report(progress, "Denoise: poniżej gruntu…", 0.55, "denoise");
            low = MarkBelowGround(cloud, keep, dem, opt, ct);
        }

        if (opt.EnableObjectNmptBuffer)
        {
            ct.ThrowIfCancellationRequested();
            PointCloudProgress.Report(progress, "Denoise: siatka obiektów NMPT…", 0.65, "denoise");
            obj = MarkAboveObjectNmpt(cloud, keep, opt, ct, progress);
        }

        PointCloudProgress.Report(progress, "Denoise: zapis wyniku…", 0.92, "denoise");
        PointCloudBuffer outCloud;
        if (opt.RemovePoints)
        {
            outCloud = CopyFiltered(cloud, keep, "_denoise");
        }
        else
        {
            outCloud = CloneAll(cloud, "_denoise-cls");
            outCloud.EnableClassificationChannel();
            for (int i = 0; i < cloud.Count; i++)
            {
                if (keep[i]) continue;
                // Prefer high vs low tags; reflections / object-NMPT → HighNoise
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                TrySample(dem, x, y, out double gz);
                double hag = z - gz;
                outCloud.Classification[i] = hag < 0
                    ? AsprsClassification.LowPointNoise
                    : AsprsClassification.HighNoise;
            }
        }

        string mode = opt.RemovePoints ? "usunięto" : "oznaczono";
        string summary =
            $"Denoise ({mode}): okna={win:N0}, tls={tls:N0}, za wysoko={high:N0}, poniżej gruntu={low:N0}, obiekt-NMPT={obj:N0} → {outCloud.Count:N0}/{cloud.Count:N0} pkt.";
        PointCloudProgress.Report(progress, summary, 1, "denoise");
        return new Result
        {
            Summary = summary,
            WindowReflectionRemoved = win,
            TooHighRemoved = high,
            BelowGroundRemoved = low,
            ObjectNmptRemoved = obj,
            TlsReflectionRemoved = tls,
            Cloud = outCloud
        };
    }

    /// <summary>1) Odbicia wewnętrzne za fasadą / szkłem — rzadkie punkty „w środku” budynku.</summary>
    public static int MarkWindowReflections(
        PointCloudBuffer cloud, bool[] keep, DemGrid dem, PointCloudDenoiseOptions opt, double cell, CancellationToken ct)
    {
        double neighCell = Math.Max(0.25, opt.WindowNeighborRadiusMeters);
        var grid = BuildXyGrid(cloud, neighCell);
        double r2 = opt.WindowNeighborRadiusMeters * opt.WindowNeighborRadiusMeters;
        int facadeCell = Math.Max(1, (int)Math.Round(Math.Max(1.0, cell)));
        var facade = BuildFacadeMask(cloud, dem, facadeCell, opt.WindowFacadePlanarityMin, ct);
        int removed = 0;
        double depth = Math.Max(0.5, opt.WindowReflectionDepthMeters);

        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySample(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            // Interior bounce: above ground, below typical roof, not on outer shell
            if (hag is < 0.8 or > 25) continue;

            int ix = (int)Math.Floor((x - cloud.Bounds.MinX) / facadeCell);
            int iy = (int)Math.Floor((y - cloud.Bounds.MinY) / facadeCell);
            if (!IsInteriorBehindFacade(facade, ix, iy, depth / facadeCell))
                continue;

            int n = CountNeighbors(grid, cloud, neighCell, i, r2);
            if (n > opt.WindowMaxNeighbors) continue;

            // Weak intensity often (glass/ghost); still catch bright specular interiors
            keep[i] = false;
            removed++;
        }
        return removed;
    }

    /// <summary>2) Punkty za wysoko — HAG próg lub absolutne Z z linii/pick.</summary>
    public static int MarkTooHigh(
        PointCloudBuffer cloud, bool[] keep, DemGrid dem, PointCloudDenoiseOptions opt, CancellationToken ct)
    {
        int removed = 0;
        bool abs = !opt.ClipHighUseHagThreshold && double.IsFinite(opt.ClipHighAbsoluteZ);
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            double z = cloud.OriginZ + cloud.Z[i];
            if (abs)
            {
                if (z > opt.ClipHighAbsoluteZ)
                {
                    keep[i] = false;
                    removed++;
                }
                continue;
            }
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            if (!TrySample(dem, x, y, out double gz)) continue;
            if (z - gz > opt.ClipHighHagMeters)
            {
                keep[i] = false;
                removed++;
            }
        }
        return removed;
    }

    /// <summary>3) Punkty poniżej gruntu — HAG próg lub absolutne Z z linii/pick.</summary>
    public static int MarkBelowGround(
        PointCloudBuffer cloud, bool[] keep, DemGrid dem, PointCloudDenoiseOptions opt, CancellationToken ct)
    {
        int removed = 0;
        bool abs = !opt.ClipLowUseHagThreshold && double.IsFinite(opt.ClipLowAbsoluteZ);
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            double z = cloud.OriginZ + cloud.Z[i];
            if (abs)
            {
                if (z < opt.ClipLowAbsoluteZ)
                {
                    keep[i] = false;
                    removed++;
                }
                continue;
            }
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            if (!TrySample(dem, x, y, out double gz)) continue;
            if (z - gz < opt.ClipLowHagMeters)
            {
                keep[i] = false;
                removed++;
            }
        }
        return removed;
    }

    /// <summary>
    /// 4) Obiekt / NMPT-buffer: siatka XY gęstych regionów → najwyższa gęsta warstwa (wierzchołek obiektu)
    /// + bufor (domyślnie 0.5 m) → usuń / oznacz punkty powyżej powierzchni.
    /// </summary>
    public static int MarkAboveObjectNmpt(
        PointCloudBuffer cloud,
        bool[] keep,
        PointCloudDenoiseOptions opt,
        CancellationToken ct,
        IProgress<PointCloudJobProgress>? progress = null)
    {
        double buffer = Math.Clamp(opt.ObjectNmptBufferMeters, 0.05, 20.0);
        var surface = BuildObjectTopGrid(cloud, opt, ct, progress);
        PointCloudProgress.Report(progress, "Denoise: clip powyżej obiektów…", 0.85, "denoise");

        int removed = 0;
        int n = cloud.Count;
        for (int i = 0; i < n; i++)
        {
            if ((i & 4095) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleObjectTop(surface, x, y, out double top)) continue;
            if (z > top + buffer)
            {
                keep[i] = false;
                removed++;
            }
        }
        return removed;
    }

    /// <summary>
    /// Buduje siatkę wierzchołków gęstych obiektów (jak lokalny NMPT/DSM obiektów):
    /// per-cell najwyższy bin Z z wystarczającą liczbą punktów.
    /// </summary>
    public static ObjectTopGrid BuildObjectTopGrid(
        PointCloudBuffer cloud,
        PointCloudDenoiseOptions opt,
        CancellationToken ct = default,
        IProgress<PointCloudJobProgress>? progress = null)
    {
        double cell = opt.ObjectNmptCellMeters > 0
            ? Math.Clamp(opt.ObjectNmptCellMeters, 0.25, 10.0)
            : Math.Clamp(EstimateCell(cloud), 0.5, 2.5);
        double binH = Math.Clamp(opt.ObjectNmptVerticalBinMeters, 0.1, 2.0);
        int minCell = Math.Max(3, opt.ObjectNmptMinPointsPerCell);
        int minBin = Math.Max(2, opt.ObjectNmptMinPointsPerBin);

        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        while (w * h > 2_000_000)
        {
            cell *= 1.5;
            w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
            h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        }

        var buckets = new List<float>[w * h];
        int n = cloud.Count;
        for (int i = 0; i < n; i++)
        {
            if ((i & 8191) == 0)
            {
                ct.ThrowIfCancellationRequested();
                if (progress is not null && n > 0)
                    PointCloudProgress.Report(progress, "Denoise: siatka obiektów…", 0.65 + 0.12 * i / n, "denoise");
            }
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            float z = (float)(cloud.OriginZ + cloud.Z[i]);
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            buckets[idx] ??= new List<float>(16);
            buckets[idx]!.Add(z);
        }

        var maxZ = new double[w * h];
        var has = new bool[w * h];
        Array.Fill(maxZ, double.NegativeInfinity);

        for (int idx = 0; idx < buckets.Length; idx++)
        {
            if ((idx & 1023) == 0) ct.ThrowIfCancellationRequested();
            var list = buckets[idx];
            if (list is null || list.Count < minCell) continue;

            float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
            for (int k = 0; k < list.Count; k++)
            {
                float z = list[k];
                if (z < zMin) zMin = z;
                if (z > zMax) zMax = z;
            }
            if (!float.IsFinite(zMin) || !float.IsFinite(zMax) || zMax - zMin < 1e-4f)
            {
                // Płaska gęsta komórka — wierzchołek = max Z
                maxZ[idx] = zMax;
                has[idx] = true;
                continue;
            }

            int binCount = Math.Max(1, (int)Math.Ceiling((zMax - zMin) / binH) + 1);
            // Cap bins for pathological vertical extent
            if (binCount > 512)
            {
                binH = (zMax - zMin) / 511.0;
                binCount = 512;
            }
            var hist = new int[binCount];
            var binMax = new float[binCount];
            Array.Fill(binMax, float.NegativeInfinity);
            for (int k = 0; k < list.Count; k++)
            {
                float z = list[k];
                int bi = Math.Clamp((int)((z - zMin) / binH), 0, binCount - 1);
                hist[bi]++;
                if (z > binMax[bi]) binMax[bi] = z;
            }

            // Najwyższy bin z wystarczającą gęstością = wierzchołek ostatniego gęstego obiektu
            int topBin = -1;
            for (int bi = binCount - 1; bi >= 0; bi--)
            {
                if (hist[bi] >= minBin)
                {
                    topBin = bi;
                    break;
                }
            }
            if (topBin < 0) continue;

            maxZ[idx] = binMax[topBin];
            has[idx] = true;
        }

        // Lekkie wypełnienie 1-sąsiadów: komórki bez powierzchni dziedziczą max z sąsiadów
        // (dziury w dachu/koronie), bez ekspansji w pustkę — tylko gdy ≥2 sąsiadów ma wartość.
        var filled = (double[])maxZ.Clone();
        var filledHas = (bool[])has.Clone();
        for (int iy = 0; iy < h; iy++)
        for (int ix = 0; ix < w; ix++)
        {
            int idx = iy * w + ix;
            if (has[idx]) continue;
            double sum = 0;
            int cnt = 0;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                int nidx = ny * w + nx;
                if (!has[nidx]) continue;
                sum += maxZ[nidx];
                cnt++;
            }
            if (cnt >= 2)
            {
                filled[idx] = sum / cnt;
                filledHas[idx] = true;
            }
        }

        return new ObjectTopGrid
        {
            OriginX = b.MinX,
            OriginY = b.MinY,
            Cell = cell,
            W = w,
            H = h,
            MaxZ = filled,
            Has = filledHas
        };
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    public sealed class DemGrid
    {
        public required double OriginX, OriginY, Cell;
        public required int W, H;
        public required double[] MinZ;
        public required bool[] Has;
    }

    /// <summary>Siatka wierzchołków gęstych obiektów (lokalny NMPT/DSM dachów/koron).</summary>
    public sealed class ObjectTopGrid
    {
        public required double OriginX, OriginY, Cell;
        public required int W, H;
        public required double[] MaxZ;
        public required bool[] Has;
    }

    internal static bool TrySampleObjectTop(ObjectTopGrid grid, double x, double y, out double z)
    {
        int ix = (int)((x - grid.OriginX) / grid.Cell);
        int iy = (int)((y - grid.OriginY) / grid.Cell);
        if ((uint)ix >= (uint)grid.W || (uint)iy >= (uint)grid.H) { z = 0; return false; }
        int idx = iy * grid.W + ix;
        if (!grid.Has[idx]) { z = 0; return false; }
        z = grid.MaxZ[idx];
        return true;
    }

    private sealed class FacadeMask
    {
        public required int W, H;
        public required bool[] IsFacade;
        public required double OriginX, OriginY, Cell;
    }

    private static FacadeMask BuildFacadeMask(
        PointCloudBuffer cloud, DemGrid dem, int cell, float planMin, CancellationToken ct)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        var count = new int[w * h];
        var elevated = new int[w * h];
        var minZ = new double[w * h];
        var maxZ = new double[w * h];
        var maxHag = new double[w * h];
        Array.Fill(minZ, double.PositiveInfinity);
        Array.Fill(maxZ, double.NegativeInfinity);
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            count[idx]++;
            if (z < minZ[idx]) minZ[idx] = z;
            if (z > maxZ[idx]) maxZ[idx] = z;
            if (TrySample(dem, x, y, out double gz))
            {
                double hag = z - gz;
                maxHag[idx] = Math.Max(maxHag[idx], hag);
                if (hag >= 0.8) elevated[idx]++;
            }
        }

        var isFacade = new bool[w * h];
        for (int idx = 0; idx < count.Length; idx++)
        {
            // Vertical wall: dense, tall, and mostly above ground.
            // A ground cell with a few interior ghosts must stay non-facade,
            // otherwise those ghosts label their own cell as wall and survive.
            if (count[idx] < 12 || maxHag[idx] is < 1.5 or > 40) continue;
            if (maxZ[idx] - minZ[idx] < 1.5) continue;
            if (elevated[idx] < 8 || elevated[idx] < count[idx] * 0.30) continue;
            isFacade[idx] = true;
        }

        // Mild planarity proxy unused when no PCA — density+HAG is enough for glass bounce
        _ = planMin;
        return new FacadeMask
        {
            W = w, H = h, IsFacade = isFacade,
            OriginX = b.MinX, OriginY = b.MinY, Cell = cell
        };
    }

    private static bool IsInteriorBehindFacade(FacadeMask facade, int ix, int iy, double depthCells)
    {
        if ((uint)ix >= (uint)facade.W || (uint)iy >= (uint)facade.H) return false;
        int idx = iy * facade.W + ix;
        // On facade shell — keep
        if (facade.IsFacade[idx]) return false;

        int r = Math.Max(1, (int)Math.Ceiling(depthCells));
        bool nearFacade = false;
        bool surrounded = true;
        int checks = 0;
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (dx == 0 && dy == 0) continue;
            int nx = ix + dx, ny = iy + dy;
            if ((uint)nx >= (uint)facade.W || (uint)ny >= (uint)facade.H) continue;
            checks++;
            if (facade.IsFacade[ny * facade.W + nx]) nearFacade = true;
            else surrounded = false;
        }
        // Interior pocket: near façade ring, not itself façade
        return nearFacade && checks >= 4 && (surrounded || nearFacade);
    }

    private static int CountNeighbors(
        Dictionary<(int, int), List<int>> grid, PointCloudBuffer cloud, double cell, int i, double r2)
    {
        int n = 0;
        int cx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) / cell);
        int cy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) / cell);
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        {
            if (!grid.TryGetValue((cx + dx, cy + dy), out var list)) continue;
            foreach (int j in list)
            {
                if (j == i) continue;
                double ddx = cloud.X[i] - cloud.X[j];
                double ddy = cloud.Y[i] - cloud.Y[j];
                double ddz = cloud.Z[i] - cloud.Z[j];
                if (ddx * ddx + ddy * ddy + ddz * ddz <= r2) n++;
            }
        }
        return n;
    }

    internal static DemGrid BuildRobustGroundDem(PointCloudBuffer cloud, double cell, double percentile = 0.20)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        while (w * h > 2_000_000)
        {
            cell *= 1.5;
            w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
            h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        }
        var buckets = new List<float>[w * h];
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            float z = (float)(cloud.OriginZ + cloud.Z[i]);
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            buckets[idx] ??= new List<float>(8);
            buckets[idx]!.Add(z);
        }
        var minZ = new double[w * h];
        var has = new bool[w * h];
        Array.Fill(minZ, double.PositiveInfinity);
        for (int idx = 0; idx < buckets.Length; idx++)
        {
            var list = buckets[idx];
            if (list is null || list.Count == 0) continue;
            list.Sort();
            minZ[idx] = EstimateGroundZ(list, percentile);
            has[idx] = true;
        }
        return new DemGrid { OriginX = b.MinX, OriginY = b.MinY, Cell = cell, W = w, H = h, MinZ = minZ, Has = has };
    }

    /// <summary>
    /// Ground is the lowest dense Z layer in the cell. A 20th percentile of every
    /// return sits on the wall when the cell is mostly facade, and then the
    /// below-ground clip deletes the real ground under that wall.
    /// Isolated low spikes stay below this layer and can still be clipped.
    /// </summary>
    static double EstimateGroundZ(List<float> sorted, double percentile)
    {
        int n = sorted.Count;
        int fallback = Math.Clamp((int)(n * percentile), 0, n - 1);
        int need = Math.Max(4, (int)Math.Ceiling(n * 0.04));
        if (need > n) return sorted[fallback];
        const float layer = 0.30f;
        for (int a = 0; a < n; a++)
        {
            int b = a;
            while (b + 1 < n && sorted[b + 1] <= sorted[a] + layer) b++;
            if (b - a + 1 >= need)
                return sorted[a];
        }
        return sorted[fallback];
    }

    internal static bool TrySample(DemGrid dem, double x, double y, out double z)
    {
        int ix = (int)((x - dem.OriginX) / dem.Cell);
        int iy = (int)((y - dem.OriginY) / dem.Cell);
        if ((uint)ix >= (uint)dem.W || (uint)iy >= (uint)dem.H) { z = 0; return false; }
        int idx = iy * dem.W + ix;
        if (!dem.Has[idx]) { z = 0; return false; }
        z = dem.MinZ[idx];
        return true;
    }

    private static double EstimateCell(PointCloudBuffer cloud)
    {
        var b = cloud.Bounds;
        double area = Math.Max(1e-3, (b.MaxX - b.MinX) * (b.MaxY - b.MinY));
        return Math.Clamp(Math.Sqrt(area / Math.Max(1, cloud.Count)) * 4, 0.4, 3.0);
    }

    private static Dictionary<(int, int), List<int>> BuildXyGrid(PointCloudBuffer cloud, double cell)
    {
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < cloud.Count; i++)
        {
            int cx = (int)Math.Floor((cloud.OriginX + cloud.X[i]) / cell);
            int cy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) / cell);
            if (!grid.TryGetValue((cx, cy), out var list))
            {
                list = new List<int>(8);
                grid[(cx, cy)] = list;
            }
            list.Add(i);
        }
        return grid;
    }

    private static PointCloudBuffer CopyFiltered(PointCloudBuffer src, bool[] keep, string suffix)
    {
        var dst = new PointCloudBuffer
        {
            Name = src.Name + suffix,
            ScannerKind = src.ScannerKind,
            SourcePath = src.SourcePath
        };
        dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        for (int i = 0; i < src.Count; i++)
        {
            if (!keep[i]) continue;
            CopyPoint(src, i, dst);
        }
        dst.Trim();
        return dst;
    }

    private static PointCloudBuffer CloneAll(PointCloudBuffer src, string suffix)
    {
        var dst = new PointCloudBuffer
        {
            Name = src.Name + suffix,
            ScannerKind = src.ScannerKind,
            SourcePath = src.SourcePath
        };
        dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        for (int i = 0; i < src.Count; i++)
            CopyPoint(src, i, dst);
        dst.Trim();
        return dst;
    }

    private static void CopyPoint(PointCloudBuffer src, int i, PointCloudBuffer dst)
    {
        dst.AddLocalPoint(
            src.X[i], src.Y[i], src.Z[i],
            src.HasIntensity ? src.Intensity[i] : 0f,
            src.HasRgb ? src.R[i] : (byte)200,
            src.HasRgb ? src.G[i] : (byte)200,
            src.HasRgb ? src.B[i] : (byte)200,
            src.HasTime ? src.Time![i] : null,
            src.HasClassification ? src.Classification[i] : null,
            src.HasStation ? src.Station![i] : null,
            src.HasEpoch ? src.Epoch![i] : null,
            src.HasReturnNumber ? src.ReturnNumber![i] : null,
            src.HasScanAngle ? src.ScanAngle![i] : null);
    }
}
