using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// TLS doorway and window reflections. The older window cleaner only drops
/// sparse interior ghosts, so a dense sheet behind a doorway stays.
/// This pass finds the outer facade, classifies stations by median position,
/// and removes exterior-station points behind openings when they do not land
/// on an interior scan. Real interior, wall, door, and frame stay.
/// </summary>
public static class TlsReflectionCleaner
{
    public static int Mark(
        PointCloudBuffer cloud,
        bool[] keep,
        PointCloudDenoise.DemGrid dem,
        PointCloudDenoiseOptions opt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cloud);
        ArgumentNullException.ThrowIfNull(keep);
        ArgumentNullException.ThrowIfNull(dem);
        ArgumentNullException.ThrowIfNull(opt);
        if (cloud.Count == 0) return 0;

        var plan = Detect(cloud, keep, dem, opt, ct);
        if (plan.Facades.Count == 0) return 0;
        double depth = Math.Clamp(opt.TlsReflectionDepthMeters, 0.80, 8.0);
        double match = Math.Clamp(opt.TlsReflectionMatchMeters, 0.03, 0.20);
        ushort[]? station = cloud.HasStation ? cloud.Station : null;
        if (station is not null)
            return MarkByStation(cloud, keep, dem, plan.Facades, station, depth, match, ct);
        return MarkWithoutStation(cloud, keep, dem, plan.Facades, depth, ct);
    }

    public sealed class Plan
    {
        internal List<Facade> Facades { get; init; } = [];
        public PointCloudDenoise.DemGrid Dem { get; init; } = null!;
        public int FacadeCount => Facades.Count;
        public IReadOnlyList<string> Describe()
        {
            var lines = new List<string>();
            for (int fi = 0; fi < Facades.Count; fi++)
            {
                var f = Facades[fi];
                lines.Add($"facade {fi} n=({f.Nx:F3},{f.Ny:F3}) d={f.D:F3} side={f.InteriorSide} u={f.UMin:F2}..{f.UMax:F2} in=[{string.Join(",", f.InteriorStations.OrderBy(s => s))}] out=[{string.Join(",", f.ExteriorStations.OrderBy(s => s))}]");
            }
            return lines;
        }
    }

    public sealed class InteriorIndex
    {
        internal double Cell;
        internal Dictionary<(int, int, int), List<(double X, double Y, double Z)>> Grid { get; } = [];
        public int Count { get; internal set; }
    }

    public static Plan DetectCloud(PointCloudBuffer cloud, PointCloudDenoiseOptions opt, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cloud);
        ArgumentNullException.ThrowIfNull(opt);
        var keep = new bool[cloud.Count];
        Array.Fill(keep, true);
        var b = cloud.Bounds;
        double area = Math.Max(1e-3, (b.MaxX - b.MinX) * (b.MaxY - b.MinY));
        double demCell = Math.Clamp(Math.Sqrt(area / Math.Max(1, cloud.Count)) * 4, 0.4, 3.0);
        var dem = PointCloudDenoise.BuildRobustGroundDem(cloud, Math.Max(0.75, demCell), 0.20);
        return Detect(cloud, keep, dem, opt, ct);
    }

    public static Plan Detect(
        PointCloudBuffer cloud,
        bool[] keep,
        PointCloudDenoise.DemGrid dem,
        PointCloudDenoiseOptions opt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cloud);
        ArgumentNullException.ThrowIfNull(keep);
        ArgumentNullException.ThrowIfNull(dem);
        ArgumentNullException.ThrowIfNull(opt);
        double cell = Math.Clamp(opt.TlsReflectionCellMeters, 0.12, 0.40);
        double depth = Math.Clamp(opt.TlsReflectionDepthMeters, 0.80, 8.0);
        int stride = Math.Max(1, opt.TlsReflectionSampleStride);
        ushort[]? station = cloud.HasStation ? cloud.Station : null;
        var facades = cloud.Count == 0
            ? []
            : FindFacades(cloud, keep, dem, cell, station, stride, ct);
        foreach (var facade in facades)
        {
            FillColumnPlanes(cloud, keep, dem, facade, station, stride, ct);
            BuildOpenings(cloud, keep, dem, facade, station, cell, depth, stride, ct);
        }

        if (Environment.GetEnvironmentVariable("TLS_REFLECTION_DEBUG") == "1")
        {
            Console.WriteLine($"tls-facades={facades.Count} stride={stride}");
            for (int fi = 0; fi < facades.Count; fi++)
            {
                var f = facades[fi];
                Console.WriteLine($"  facade {fi} n=({f.Nx:F3},{f.Ny:F3}) d={f.D:F3} side={f.InteriorSide} u={f.UMin:F2}..{f.UMax:F2} openings={f.Openings.Count} in=[{string.Join(",", f.InteriorStations.OrderBy(s => s))}] out=[{string.Join(",", f.ExteriorStations.OrderBy(s => s))}]");
            }
        }

        return new Plan { Facades = facades, Dem = dem };
    }

    public static InteriorIndex CreateInteriorIndex(double match)
    {
        match = Math.Clamp(match, 0.03, 0.20);
        return new InteriorIndex { Cell = Math.Max(0.06, match) };
    }

    public static void AddInteriorPoint(InteriorIndex index, Plan plan, ushort station, double x, double y, double z)
    {
        if (plan.Facades.Count == 0) return;
        bool interior = false;
        foreach (var facade in plan.Facades)
        {
            if (!facade.InteriorStations.Contains(station)) continue;
            interior = true;
            break;
        }
        if (!interior) return;
        bool nearFacade = false;
        foreach (var facade in plan.Facades)
        {
            if (!facade.InteriorStations.Contains(station)) continue;
            double s = facade.Nx * x + facade.Ny * y - facade.D;
            if (Math.Abs(s) <= 4.4) { nearFacade = true; break; }
        }
        if (!nearFacade) return;
        int ix = (int)Math.Floor(x / index.Cell);
        int iy = (int)Math.Floor(y / index.Cell);
        int iz = (int)Math.Floor(z / index.Cell);
        var key = (ix, iy, iz);
        if (!index.Grid.TryGetValue(key, out var list))
        {
            list = [];
            index.Grid[key] = list;
        }
        list.Add((x, y, z));
        index.Count++;
    }

    public static bool DropPoint(
        Plan plan,
        InteriorIndex? interior,
        PointCloudDenoiseOptions opt,
        ushort station,
        double x, double y, double z)
    {
        if (plan.Facades.Count == 0) return false;
        if (!PointCloudDenoise.TrySample(plan.Dem, x, y, out double gz)) return false;
        double hag = z - gz;
        double depth = Math.Clamp(opt.TlsReflectionDepthMeters, 0.80, 8.0);
        double match = Math.Clamp(opt.TlsReflectionMatchMeters, 0.03, 0.20);
        double match2 = match * match;
        foreach (var facade in plan.Facades)
        {
            if (facade.InteriorStations.Contains(station)) continue;
            if (!facade.ExteriorStations.Contains(station)) continue;
            double u = facade.Tx * x + facade.Ty * y;
            double s = Signed(facade, x, y, u);
            double inward = s * facade.InteriorSide;
            if (inward < 0.28 || inward > depth) continue;
            if (hag < 0.28 || hag > 5.6) continue;
            if (u < facade.UMin - 0.25 || u > facade.UMax + 0.25) continue;
            // Opening columns keep exterior returns through the room, not only
            // the glass slab. Interior scans already cover that volume, and a
            // dense interior index otherwise matches the reflection and keeps it.
            bool sheet = inward <= 3.20 && InOpeningColumn(facade, u);
            if (!sheet && interior is not null && facade.InteriorStations.Count > 0
                && NearInteriorIndex(interior, x, y, z, match, match2))
                continue;
            return true;
        }
        return false;
    }

    public sealed class RefineStats
    {
        internal readonly Dictionary<ushort, List<double>> Gx = [];
        internal readonly Dictionary<ushort, List<double>> Gy = [];
        internal readonly Dictionary<ushort, List<double>> X = [];
        internal readonly Dictionary<ushort, List<double>> Y = [];
        internal readonly Dictionary<ushort, int> SeenSt = [];
        internal readonly Dictionary<ushort, int> SeenG = [];
        internal readonly List<int[]> Tight = [];
        internal readonly List<int[]> Wide = [];
        internal long Seen;
    }

    public static RefineStats BeginRefine(Plan plan)
    {
        var stats = new RefineStats();
        foreach (var facade in plan.Facades)
        {
            int nu = facade.ColD?.Length ?? 1;
            stats.Tight.Add(new int[nu * 140]);
            stats.Wide.Add(new int[nu * 140]);
        }
        return stats;
    }

    public static void AddRefinePoint(RefineStats stats, Plan plan, ushort station, double x, double y, double z)
    {
        stats.Seen++;
        if (!stats.X.TryGetValue(station, out var xl))
        {
            xl = [];
            stats.X[station] = xl;
            stats.Y[station] = [];
            stats.Gx[station] = [];
            stats.Gy[station] = [];
        }
        int seenSt = stats.SeenSt.GetValueOrDefault(station) + 1;
        stats.SeenSt[station] = seenSt;
        if ((seenSt & 3) == 0)
        {
            ReservoirAdd(xl, x, seenSt / 4, 40_000);
            ReservoirAdd(stats.Y[station], y, seenSt / 4, 40_000);
            if (PointCloudDenoise.TrySample(plan.Dem, x, y, out double gz0) && z - gz0 <= 0.38)
            {
                int seenG = stats.SeenG.GetValueOrDefault(station) + 1;
                stats.SeenG[station] = seenG;
                ReservoirAdd(stats.Gx[station], x, seenG, 40_000);
                ReservoirAdd(stats.Gy[station], y, seenG, 40_000);
            }
        }

        if (!PointCloudDenoise.TrySample(plan.Dem, x, y, out double gz)) return;
        double hag = z - gz;
        if (hag < 0.55 || hag > 3.4) return;
        for (int fi = 0; fi < plan.Facades.Count; fi++)
        {
            var facade = plan.Facades[fi];
            if (facade.ExteriorStations.Count > 0 && !facade.ExteriorStations.Contains(station)) continue;
            double p = facade.Nx * x + facade.Ny * y;
            double dp = Math.Abs(p - facade.D);
            if (dp > 1.40) continue;
            double u = facade.Tx * x + facade.Ty * y;
            int iu = (int)((u - facade.ColOrigin) / facade.ColCell);
            int nu = facade.ColD?.Length ?? 0;
            if ((uint)iu >= (uint)nu) continue;
            int bin = (int)Math.Floor((p - (facade.D - 1.40)) / 0.02);
            if ((uint)bin >= 140) continue;
            stats.Wide[fi][iu * 140 + bin]++;
            if (dp <= 0.22) stats.Tight[fi][iu * 140 + bin]++;
        }
    }

    public static void FinishRefine(Plan plan, RefineStats stats)
    {
        var med = new Dictionary<ushort, (double X, double Y, double X20, double X80, double Y20, double Y80, int N)>();
        foreach (var kv in stats.X)
        {
            var xl = kv.Value;
            if (xl.Count < 80) continue;
            // All-point median, not the ground ring. A station standing at a
            // facade can have a ground median on the wall while the scan itself
            // is inside, and treating that station as exterior deletes the room.
            List<double> ux = xl;
            List<double> uy = stats.Y[kv.Key];
            ux.Sort();
            uy.Sort();
            med[kv.Key] = (
                ux[ux.Count / 2],
                uy[uy.Count / 2],
                ux[ux.Count / 5],
                ux[(ux.Count * 4) / 5],
                uy[uy.Count / 5],
                uy[(uy.Count * 4) / 5],
                xl.Count);
        }

        for (int fi = 0; fi < plan.Facades.Count; fi++)
        {
            var facade = plan.Facades[fi];
            if (med.Count > 0)
            {
                facade.InteriorStations.Clear();
                facade.ExteriorStations.Clear();
                ClassifyByMedian(facade, med);
            }
            if (facade.ColD is null || facade.ColOpening is null) continue;
            bool fromMin = facade.InteriorSide > 0;
            int nu = facade.ColD.Length;
            for (int iu = 0; iu < nu; iu++)
            {
                int tightN = 0, wideN = 0;
                for (int b = 0; b < 140; b++)
                {
                    tightN += stats.Tight[fi][iu * 140 + b];
                    wideN += stats.Wide[fi][iu * 140 + b];
                }
                bool opening = tightN < 80;
                if (!opening && wideN >= 80 && tightN < wideN * 0.08)
                {
                    double peak = DensestHist(stats.Wide[fi], iu, facade.D, fromMin);
                    double inward = (peak - facade.D) * facade.InteriorSide;
                    if (inward > 0.28) opening = true;
                }
                facade.ColOpening[iu] = opening;
                if (!opening && tightN >= 80)
                    facade.ColD[iu] = OuterHist(stats.Tight[fi], iu, facade.D, fromMin);
                else
                    facade.ColD[iu] = facade.D;
                if (fromMin) facade.ColD[iu] = Math.Max(facade.ColD[iu], facade.D - 0.08);
                else facade.ColD[iu] = Math.Min(facade.ColD[iu], facade.D + 0.08);
                if (opening) facade.ColD[iu] = facade.D;
            }
        }
    }

    static void ReservoirAdd(List<double> list, double value, int seen, int cap)
    {
        if (seen <= cap)
        {
            list.Add(value);
            return;
        }
        uint r = (uint)(seen * 747796405 + 2891336453);
        int j = (int)(r % (uint)seen);
        if ((uint)j < (uint)cap) list[j] = value;
    }

    static double OuterHist(int[] hist, int iu, double origin, bool fromMin)
    {
        int n = 0;
        for (int b = 0; b < 140; b++) n += hist[iu * 140 + b];
        if (n <= 0) return origin;
        int want = fromMin ? Math.Max(0, n / 8) : Math.Min(n - 1, (n * 7) / 8);
        int seen = 0;
        for (int b = 0; b < 140; b++)
        {
            seen += hist[iu * 140 + b];
            if (seen > want) return origin - 1.40 + (b + 0.5) * 0.02;
        }
        return origin;
    }

    static double DensestHist(int[] hist, int iu, double origin, bool fromMin)
    {
        int best = 0, bestN = 0;
        for (int b = 0; b < 140; b++)
        {
            int n = hist[iu * 140 + b];
            if (n > bestN || (n == bestN && (fromMin ? b < best : b > best)))
            {
                bestN = n;
                best = b;
            }
        }
        return origin - 1.40 + (best + 0.5) * 0.02;
    }

    static int ScaleNeed(int full, int stride) =>
        stride <= 1 ? full : Math.Max(8, (full + stride - 1) / stride);

    internal sealed class Facade
    {
        public double Nx, Ny, D;
        public double Tx, Ty;
        public double UMin = double.PositiveInfinity, UMax = double.NegativeInfinity;
        public readonly List<Opening> Openings = [];
        public readonly HashSet<ushort> InteriorStations = [];
        public readonly HashSet<ushort> ExteriorStations = [];
        public int InteriorSide = 1;
        public double ColOrigin;
        public double ColCell = 0.25;
        public double[]? ColD;
        public bool[]? ColOpening;
    }

    internal sealed class Opening
    {
        public double U0, U1, Z0, Z1;
    }

    static List<Facade> FindFacades(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem, double cell,
        ushort[]? station, int stride, CancellationToken ct)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        while (w * (long)h > 4_000_000)
        {
            cell *= 1.4;
            w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
            h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        }

        int nCell = w * h;
        var count = new int[nCell];
        var minZ = new double[nCell];
        var maxZ = new double[nCell];
        Array.Fill(minZ, double.PositiveInfinity);
        Array.Fill(maxZ, double.NegativeInfinity);

        for (int i = 0; i < cloud.Count; i++)
        {
            if ((i & 8191) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!PointCloudDenoise.TrySample(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag < 0.50 || hag > 4.4) continue;
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            count[idx]++;
            if (z < minZ[idx]) minZ[idx] = z;
            if (z > maxZ[idx]) maxZ[idx] = z;
        }

        int wallMin = ScaleNeed(Math.Max(16, (int)Math.Round(36 * (cell / 0.20) * (cell / 0.20))), stride);
        var vertical = new bool[nCell];
        for (int idx = 0; idx < nCell; idx++)
        {
            if (count[idx] < wallMin) continue;
            if (maxZ[idx] - minZ[idx] < 1.15) continue;
            vertical[idx] = true;
        }

        var medians = station is null ? null : StationMedians(cloud, keep, dem, station, stride, ct);
        if (Environment.GetEnvironmentVariable("TLS_REFLECTION_DEBUG") == "1" && medians is not null)
        {
            foreach (var kv in medians.OrderBy(k => k.Key))
                Console.WriteLine($"  stmed {kv.Key} xy=({kv.Value.X:F2},{kv.Value.Y:F2}) y20={kv.Value.Y20:F2} y80={kv.Value.Y80:F2} n={kv.Value.N}");
        }
        var facades = new List<Facade>();
        TryAddEnvelope(cloud, keep, dem, vertical, w, h, b, cell, alongX: true, fromMin: true, station, medians, facades, stride, ct);
        TryAddEnvelope(cloud, keep, dem, vertical, w, h, b, cell, alongX: true, fromMin: false, station, medians, facades, stride, ct);
        TryAddEnvelope(cloud, keep, dem, vertical, w, h, b, cell, alongX: false, fromMin: true, station, medians, facades, stride, ct);
        TryAddEnvelope(cloud, keep, dem, vertical, w, h, b, cell, alongX: false, fromMin: false, station, medians, facades, stride, ct);
        for (int i = 0; i < facades.Count; i++)
            SnapFacadeInward(cloud, keep, dem, facades[i], station, medians, stride, ct);
        return facades;
    }

    static Dictionary<ushort, (double X, double Y, double X20, double X80, double Y20, double Y80, int N)> StationMedians(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem, ushort[] station, int stride, CancellationToken ct)
    {
        var xs = new Dictionary<ushort, List<float>>();
        var ys = new Dictionary<ushort, List<float>>();
        var gxs = new Dictionary<ushort, List<float>>();
        var gys = new Dictionary<ushort, List<float>>();
        for (int i = 0; i < cloud.Count; i += 4)
        {
            if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            ushort st = station[i];
            if (!xs.TryGetValue(st, out var xl))
            {
                xl = [];
                xs[st] = xl;
                ys[st] = [];
                gxs[st] = [];
                gys[st] = [];
            }
            xl.Add(cloud.X[i]);
            ys[st].Add(cloud.Y[i]);
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!PointCloudDenoise.TrySample(dem, x, y, out double gz)) continue;
            if (z - gz > 0.38) continue;
            gxs[st].Add(cloud.X[i]);
            gys[st].Add(cloud.Y[i]);
        }

        var med = new Dictionary<ushort, (double X, double Y, double X20, double X80, double Y20, double Y80, int N)>();
        foreach (var kv in xs)
        {
            var xl = kv.Value;
            var yl = ys[kv.Key];
            int needMed = ScaleNeed(80, stride);
            if (xl.Count < needMed) continue;
            List<float> ux = xl;
            List<float> uy = yl;
            ux.Sort();
            uy.Sort();
            med[kv.Key] = (
                cloud.OriginX + ux[ux.Count / 2],
                cloud.OriginY + uy[uy.Count / 2],
                cloud.OriginX + ux[ux.Count / 5],
                cloud.OriginX + ux[(ux.Count * 4) / 5],
                cloud.OriginY + uy[uy.Count / 5],
                cloud.OriginY + uy[(uy.Count * 4) / 5],
                xl.Count);
        }
        return med;
    }

    static void TryAddEnvelope(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem,
        bool[] vertical, int w, int h, PointCloudBounds b, double cell,
        bool alongX, bool fromMin, ushort[]? station,
        Dictionary<ushort, (double X, double Y, double X20, double X80, double Y20, double Y80, int N)>? medians,
        List<Facade> facades, int stride, CancellationToken ct)
    {
        int nLine = alongX ? h : w;
        int nAcross = alongX ? w : h;
        var score = new int[nLine];
        var tMin = new double[nLine];
        var tMax = new double[nLine];
        Array.Fill(tMin, double.PositiveInfinity);
        Array.Fill(tMax, double.NegativeInfinity);
        for (int line = 0; line < nLine; line++)
        {
            for (int a = 0; a < nAcross; a++)
            {
                int idx = alongX ? line * w + a : a * w + line;
                if (!vertical[idx]) continue;
                score[line]++;
                double t = alongX ? b.MinX + (a + 0.5) * cell : b.MinY + (a + 0.5) * cell;
                if (t < tMin[line]) tMin[line] = t;
                if (t > tMax[line]) tMax[line] = t;
            }
        }

        int maxScore = 0;
        for (int line = 0; line < nLine; line++)
            if (score[line] > maxScore) maxScore = score[line];
        int need = Math.Max(8, (int)Math.Round(maxScore * 0.62));
        int start = fromMin ? 0 : nLine - 1;
        int step = fromMin ? 1 : -1;
        int hit = -1;
        for (int line = start; line >= 0 && line < nLine; line += step)
        {
            if (score[line] < need) continue;
            if (tMax[line] - tMin[line] < 3.0) continue;
            hit = line;
            break;
        }
        if (hit < 0) return;

        double guess = alongX ? b.MinY + (hit + 0.5) * cell : b.MinX + (hit + 0.5) * cell;
        if (Environment.GetEnvironmentVariable("TLS_REFLECTION_DEBUG") == "1")
            Console.WriteLine($"  envelope alongX={alongX} fromMin={fromMin} hit={hit} guess={guess:F3} need={need} max={maxScore} score={score[hit]}");

        var facade = alongX
            ? new Facade { Nx = 0, Ny = 1, D = guess, Tx = 1, Ty = 0 }
            : new Facade { Nx = 1, Ny = 0, D = guess, Tx = 0, Ty = 1 };
        facade.InteriorSide = fromMin ? 1 : -1;
        ClassifyByMedian(facade, medians);
        RefinePlane(cloud, keep, dem, alongX, guess, fromMin, station, facade.ExteriorStations, stride, ct, out double plane);
        facade.D = plane;
        facade.InteriorStations.Clear();
        facade.ExteriorStations.Clear();
        ClassifyByMedian(facade, medians);
        if (Environment.GetEnvironmentVariable("TLS_REFLECTION_DEBUG") == "1")
            Console.WriteLine($"  envelope plane={plane:F3} in={facade.InteriorStations.Count} out={facade.ExteriorStations.Count}");
        double boundMin = alongX ? b.MinY : b.MinX;
        double boundMax = alongX ? b.MaxY : b.MaxX;
        if (plane < boundMin + 0.35 || plane > boundMax - 0.35) return;
        if (facade.InteriorStations.Count == 0 || facade.ExteriorStations.Count == 0)
            return;
        if (!HasWellOutsideStation(facade, medians))
            return;

        FillFacadeSpan(cloud, keep, dem, facade, ct);
        if (facade.UMax - facade.UMin < 3.0) return;

        foreach (var existing in facades)
        {
            if (Math.Abs(existing.Nx - facade.Nx) < 0.1 && Math.Abs(existing.Ny - facade.Ny) < 0.1
                && Math.Abs(existing.D - facade.D) < 0.55)
                return;
        }
        facades.Add(facade);
    }

    static void SnapFacadeInward(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem, Facade facade,
        ushort[]? station,
        Dictionary<ushort, (double X, double Y, double X20, double X80, double Y20, double Y80, int N)>? medians,
        int stride, CancellationToken ct)
    {
        if (medians is null) return;
        var trapped = new List<ushort>();
        foreach (var kv in medians)
        {
            double sMed = (facade.Nx * kv.Value.X + facade.Ny * kv.Value.Y - facade.D) * facade.InteriorSide;
            double outerX = facade.InteriorSide > 0 ? kv.Value.X20 : kv.Value.X80;
            double outerY = facade.InteriorSide > 0 ? kv.Value.Y20 : kv.Value.Y80;
            double innerX = facade.InteriorSide > 0 ? kv.Value.X80 : kv.Value.X20;
            double innerY = facade.InteriorSide > 0 ? kv.Value.Y80 : kv.Value.Y20;
            double sOuter = (facade.Nx * outerX + facade.Ny * outerY - facade.D) * facade.InteriorSide;
            double sInner = (facade.Nx * innerX + facade.Ny * innerY - facade.D) * facade.InteriorSide;
            // A courtyard station can sit just inside an outer envelope without
            // its 20th percentile reaching 0.40 m past that envelope.
            bool stripStation = sInner <= 3.2 && sOuter <= 0.55;
            if (sMed >= 0.80 && sMed <= 2.6 && (sOuter <= -0.40 || stripStation))
                trapped.Add(kv.Key);
        }
        if (trapped.Count == 0) return;
        if (Environment.GetEnvironmentVariable("TLS_REFLECTION_DEBUG") == "1")
            Console.WriteLine($"  snap-trapped d={facade.D:F3} st={string.Join(",", trapped)}");

        bool alongX = Math.Abs(facade.Ny) > 0.5;
        bool fromMin = facade.InteriorSide > 0;
        double startD = facade.D;
        for (double step = 0.40; step <= 4.0; step += 0.40)
        {
            double guess = startD + facade.InteriorSide * step;
            var trial = new Facade
            {
                Nx = facade.Nx, Ny = facade.Ny, D = guess, Tx = facade.Tx, Ty = facade.Ty,
                InteriorSide = facade.InteriorSide
            };
            ClassifyByMedian(trial, medians);
            if (!RefinePlane(cloud, keep, dem, alongX, guess, fromMin, station, trial.ExteriorStations, stride, ct, out double plane))
                continue;
            if ((plane - startD) * facade.InteriorSide < 0.35) continue;
            trial.D = plane;
            trial.InteriorStations.Clear();
            trial.ExteriorStations.Clear();
            ClassifyByMedian(trial, medians);
            if (trial.InteriorStations.Count == 0 || trial.ExteriorStations.Count == 0) continue;
            if (!HasWellOutsideStation(trial, medians)) continue;
            bool freed = trapped.All(st =>
            {
                if (!trial.ExteriorStations.Contains(st) || !medians.TryGetValue(st, out var m)) return false;
                double sMed = (trial.Nx * m.X + trial.Ny * m.Y - trial.D) * trial.InteriorSide;
                return sMed <= 0.12;
            });
            if (!freed) continue;
            bool deepStay = true;
            foreach (var kv in medians)
            {
                double oldS = (facade.Nx * kv.Value.X + facade.Ny * kv.Value.Y - startD) * facade.InteriorSide;
                if (oldS >= 3.5 && !trial.InteriorStations.Contains(kv.Key))
                {
                    deepStay = false;
                    break;
                }
            }
            if (!deepStay) continue;
            FillFacadeSpan(cloud, keep, dem, trial, ct);
            if (trial.UMax - trial.UMin < 3.0) continue;
            facade.D = plane;
            facade.UMin = trial.UMin;
            facade.UMax = trial.UMax;
            facade.InteriorStations.Clear();
            facade.ExteriorStations.Clear();
            foreach (ushort st in trial.InteriorStations) facade.InteriorStations.Add(st);
            foreach (ushort st in trial.ExteriorStations) facade.ExteriorStations.Add(st);
            if (Environment.GetEnvironmentVariable("TLS_REFLECTION_DEBUG") == "1")
                Console.WriteLine($"  snap d={facade.D:F3} freed={string.Join(",", trapped)} in={facade.InteriorStations.Count} out={facade.ExteriorStations.Count}");
            return;
        }
    }

    static bool RefinePlane(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem,
        bool alongX, double guess, bool fromMin, ushort[]? station, HashSet<ushort> exterior, int stride, CancellationToken ct,
        out double plane)
    {
        var b = cloud.Bounds;
        double u0 = alongX ? b.MinX : b.MinY;
        double u1 = alongX ? b.MaxX : b.MaxY;
        const double uCell = 0.25;
        int nu = Math.Max(1, (int)Math.Ceiling((u1 - u0) / uCell) + 1);
        var cols = new List<float>[nu];
        bool filter = station is not null && exterior.Count > 0;
        for (int i = 0; i < cloud.Count; i += 2)
        {
            if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            if (filter && !exterior.Contains(station![i])) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            double p = alongX ? y : x;
            if (Math.Abs(p - guess) > 0.70) continue;
            if (!PointCloudDenoise.TrySample(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag < 0.55 || hag > 3.4) continue;
            double u = alongX ? x : y;
            int iu = (int)((u - u0) / uCell);
            if ((uint)iu >= (uint)nu) continue;
            cols[iu] ??= [];
            cols[iu].Add((float)p);
        }

        var faces = new List<double>();
        for (int iu = 0; iu < nu; iu++)
        {
            var col = cols[iu];
            if (col is null || col.Count < ScaleNeed(40, stride)) continue;
            col.Sort();
            int idx = fromMin ? Math.Max(0, col.Count / 8) : Math.Min(col.Count - 1, (col.Count * 7) / 8);
            faces.Add(col[idx]);
        }
        if (faces.Count < 6)
        {
            plane = guess;
            return false;
        }
        faces.Sort();
        plane = faces[faces.Count / 2];
        return true;
    }

    static void ClassifyByMedian(
        Facade facade, Dictionary<ushort, (double X, double Y, double X20, double X80, double Y20, double Y80, int N)>? medians)
    {
        if (medians is null) return;
        foreach (var kv in medians)
        {
            double sMed = facade.Nx * kv.Value.X + facade.Ny * kv.Value.Y - facade.D;
            double outerX = facade.InteriorSide > 0 ? kv.Value.X20 : kv.Value.X80;
            double outerY = facade.InteriorSide > 0 ? kv.Value.Y20 : kv.Value.Y80;
            double sOuter = facade.Nx * outerX + facade.Ny * outerY - facade.D;
            bool medianInside = sMed * facade.InteriorSide >= 0.28;
            bool medianOutside = sMed * facade.InteriorSide <= -0.22;
            bool reachesOutside = sOuter * facade.InteriorSide <= -0.40;
            if (reachesOutside && sMed * facade.InteriorSide < 0.55)
                facade.ExteriorStations.Add(kv.Key);
            else if (medianInside)
                facade.InteriorStations.Add(kv.Key);
            else if (medianOutside || reachesOutside)
                facade.ExteriorStations.Add(kv.Key);
        }
    }

    static bool HasWellOutsideStation(
        Facade facade,
        Dictionary<ushort, (double X, double Y, double X20, double X80, double Y20, double Y80, int N)>? medians)
    {
        if (medians is null) return facade.ExteriorStations.Count > 0;
        foreach (ushort st in facade.ExteriorStations)
        {
            if (!medians.TryGetValue(st, out var m)) continue;
            double s = facade.Nx * m.X + facade.Ny * m.Y - facade.D;
            if (s * facade.InteriorSide <= -0.80) return true;
        }
        return false;
    }

    static void FillFacadeSpan(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem, Facade facade, CancellationToken ct)
    {
        for (int i = 0; i < cloud.Count; i += 3)
        {
            if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            double s = facade.Nx * x + facade.Ny * y - facade.D;
            if (Math.Abs(s) > 0.18) continue;
            if (!PointCloudDenoise.TrySample(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag < 0.45 || hag > 4.6) continue;
            double u = facade.Tx * x + facade.Ty * y;
            if (u < facade.UMin) facade.UMin = u;
            if (u > facade.UMax) facade.UMax = u;
        }
    }

    static void BuildOpenings(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem,
        Facade facade, ushort[]? station, double cell, double depth, int stride, CancellationToken ct)
    {
        if (double.IsInfinity(facade.UMin) || facade.UMax <= facade.UMin) return;
        double u0 = facade.UMin - 0.4;
        double u1 = facade.UMax + 0.4;
        double z0 = cloud.Bounds.MinZ;
        double z1 = Math.Min(cloud.Bounds.MaxZ, z0 + 8.0);
        int nu = Math.Max(1, (int)Math.Ceiling((u1 - u0) / cell) + 1);
        int nz = Math.Max(1, (int)Math.Ceiling((z1 - z0) / 0.18) + 1);
        if (nu * (long)nz > 2_000_000) return;
        var behind = new int[nu * nz];
        var onPlane = new int[nu * nz];

        for (int i = 0; i < cloud.Count; i++)
        {
            if ((i & 8191) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            if (station is not null && !facade.ExteriorStations.Contains(station[i])) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            double u = facade.Tx * x + facade.Ty * y;
            double s = Signed(facade, x, y, u);
            double inward = s * facade.InteriorSide;
            if (!PointCloudDenoise.TrySample(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag < 0.35 || hag > 5.2) continue;
            int iu = (int)((u - u0) / cell);
            int iz = (int)((z - z0) / 0.18);
            if ((uint)iu >= (uint)nu || (uint)iz >= (uint)nz) continue;
            int idx = iz * nu + iu;
            if (Math.Abs(s) <= 0.16) onPlane[idx]++;
            else if (inward >= 0.28 && inward <= depth) behind[idx]++;
        }

        int need = ScaleNeed(Math.Max(10, (int)Math.Round(18 * (cell / 0.20))), stride);
        int wallNeed = ScaleNeed(Math.Max(8, (int)Math.Round(14 * (cell / 0.20))), stride);
        var opening = new bool[nu * nz];
        for (int i = 0; i < opening.Length; i++)
            opening[i] = behind[i] >= need;

        var seen = new bool[nu * nz];
        for (int iz = 0; iz < nz; iz++)
        for (int iu = 0; iu < nu; iu++)
        {
            int seed = iz * nu + iu;
            if (!opening[seed] || seen[seed]) continue;
            int minU = iu, maxU = iu, minZ = iz, maxZ = iz;
            var stack = new Stack<int>();
            stack.Push(seed);
            seen[seed] = true;
            int bins = 0;
            while (stack.Count > 0)
            {
                int cur = stack.Pop();
                bins++;
                int cz = cur / nu, cu = cur - cz * nu;
                if (cu < minU) minU = cu;
                if (cu > maxU) maxU = cu;
                if (cz < minZ) minZ = cz;
                if (cz > maxZ) maxZ = cz;
                for (int dz = -1; dz <= 1; dz++)
                for (int du = -1; du <= 1; du++)
                {
                    if (du == 0 && dz == 0) continue;
                    int nuu = cu + du, nzz = cz + dz;
                    if ((uint)nuu >= (uint)nu || (uint)nzz >= (uint)nz) continue;
                    int ni = nzz * nu + nuu;
                    if (!opening[ni] || seen[ni]) continue;
                    seen[ni] = true;
                    stack.Push(ni);
                }
            }
            double width = (maxU - minU + 1) * cell;
            double height = (maxZ - minZ + 1) * 0.18;
            if (bins < 6 || width < 0.55 || height < 0.55) continue;
            if (width > 10.0 || height > 5.4) continue;
            facade.Openings.Add(new Opening
            {
                U0 = u0 + minU * cell,
                U1 = u0 + (maxU + 1) * cell,
                Z0 = z0 + minZ * 0.18,
                Z1 = z0 + (maxZ + 1) * 0.18
            });
        }
    }

    static int MarkByStation(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem,
        List<Facade> facades, ushort[] station, double depth, double match,
        CancellationToken ct)
    {
        var interiorGrid = BuildInteriorGrid(cloud, keep, facades, station, match, ct);
        int removed = 0;
        double match2 = match * match;

        for (int i = 0; i < cloud.Count; i++)
        {
            if ((i & 8191) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!PointCloudDenoise.TrySample(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            ushort st = station[i];

            foreach (var facade in facades)
            {
                if (facade.InteriorStations.Contains(st)) continue;
                if (!facade.ExteriorStations.Contains(st)) continue;
                double u = facade.Tx * x + facade.Ty * y;
                double s = Signed(facade, x, y, u);
                double inward = s * facade.InteriorSide;
                if (inward < 0.28 || inward > depth) continue;
                if (hag < 0.28 || hag > 5.6) continue;
                if (u < facade.UMin - 0.25 || u > facade.UMax + 0.25) continue;
                // Glass and doorway sheets sit just behind the opening. Interior
                // scans can land on the same glass, so a near match is not enough
                // to keep an exterior return in that slab.
                bool sheet = inward <= 3.20 && InOpeningColumn(facade, u);
                if (!sheet && facade.InteriorStations.Count > 0 && NearInterior(interiorGrid, cloud, i, match, match2))
                    continue;
                keep[i] = false;
                removed++;
                break;
            }
        }
        return removed;
    }

    static int MarkWithoutStation(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem,
        List<Facade> facades, double depth, CancellationToken ct)
    {
        int removed = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            if ((i & 8191) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!PointCloudDenoise.TrySample(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag < 0.28 || hag > 4.6) continue;
            foreach (var facade in facades)
            {
                double u = facade.Tx * x + facade.Ty * y;
                double s = Signed(facade, x, y, u);
                double inward = s * facade.InteriorSide;
                if (inward < 0.28 || inward > depth) continue;
                if (u < facade.UMin - 0.25 || u > facade.UMax + 0.25) continue;
                keep[i] = false;
                removed++;
                break;
            }
        }
        return removed;
    }

    static Dictionary<(int, int, int), List<int>> BuildInteriorGrid(
        PointCloudBuffer cloud, bool[] keep, List<Facade> facades, ushort[] station,
        double match, CancellationToken ct)
    {
        double cell = Math.Max(0.06, match);
        var grid = new Dictionary<(int, int, int), List<int>>();
        var interior = new HashSet<ushort>();
        foreach (var facade in facades)
            interior.UnionWith(facade.InteriorStations);
        if (interior.Count == 0) return grid;

        for (int i = 0; i < cloud.Count; i++)
        {
            if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i] || !interior.Contains(station[i])) continue;
            int ix = (int)Math.Floor((cloud.OriginX + cloud.X[i]) / cell);
            int iy = (int)Math.Floor((cloud.OriginY + cloud.Y[i]) / cell);
            int iz = (int)Math.Floor((cloud.OriginZ + cloud.Z[i]) / cell);
            var key = (ix, iy, iz);
            if (!grid.TryGetValue(key, out var list))
            {
                list = [];
                grid[key] = list;
            }
            list.Add(i);
        }
        return grid;
    }

    static bool NearInteriorIndex(
        InteriorIndex index, double x, double y, double z, double match, double match2)
    {
        if (index.Grid.Count == 0) return false;
        double cell = index.Cell;
        int ix = (int)Math.Floor(x / cell);
        int iy = (int)Math.Floor(y / cell);
        int iz = (int)Math.Floor(z / cell);
        for (int dz = -1; dz <= 1; dz++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (!index.Grid.TryGetValue((ix + dx, iy + dy, iz + dz), out var list)) continue;
            foreach (var p in list)
            {
                double ddx = p.X - x;
                double ddy = p.Y - y;
                double ddz = p.Z - z;
                if (ddx * ddx + ddy * ddy + ddz * ddz <= match2) return true;
            }
        }
        return false;
    }

    static bool NearInterior(
        Dictionary<(int, int, int), List<int>> grid, PointCloudBuffer cloud, int i, double match, double match2)
    {
        if (grid.Count == 0) return false;
        double cell = Math.Max(0.06, match);
        double x = cloud.OriginX + cloud.X[i];
        double y = cloud.OriginY + cloud.Y[i];
        double z = cloud.OriginZ + cloud.Z[i];
        int ix = (int)Math.Floor(x / cell);
        int iy = (int)Math.Floor(y / cell);
        int iz = (int)Math.Floor(z / cell);
        for (int dz = -1; dz <= 1; dz++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (!grid.TryGetValue((ix + dx, iy + dy, iz + dz), out var list)) continue;
            foreach (int j in list)
            {
                double ddx = cloud.OriginX + cloud.X[j] - x;
                double ddy = cloud.OriginY + cloud.Y[j] - y;
                double ddz = cloud.OriginZ + cloud.Z[j] - z;
                if (ddx * ddx + ddy * ddy + ddz * ddz <= match2) return true;
            }
        }
        return false;
    }

    static void FillColumnPlanes(
        PointCloudBuffer cloud, bool[] keep, PointCloudDenoise.DemGrid dem,
        Facade facade, ushort[]? station, int stride, CancellationToken ct)
    {
        if (double.IsInfinity(facade.UMin) || facade.UMax <= facade.UMin) return;
        facade.ColOrigin = facade.UMin - 0.4;
        facade.ColCell = 0.25;
        int nu = Math.Max(1, (int)Math.Ceiling((facade.UMax + 0.4 - facade.ColOrigin) / facade.ColCell) + 1);
        var tight = new List<float>[nu];
        var wide = new List<float>[nu];
        bool filter = station is not null && facade.ExteriorStations.Count > 0;
        for (int i = 0; i < cloud.Count; i += 2)
        {
            if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
            if (!keep[i]) continue;
            if (filter && !facade.ExteriorStations.Contains(station![i])) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            double p = facade.Nx * x + facade.Ny * y;
            double dp = Math.Abs(p - facade.D);
            if (dp > 1.40) continue;
            if (!PointCloudDenoise.TrySample(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag < 0.55 || hag > 3.4) continue;
            double u = facade.Tx * x + facade.Ty * y;
            int iu = (int)((u - facade.ColOrigin) / facade.ColCell);
            if ((uint)iu >= (uint)nu) continue;
            wide[iu] ??= [];
            wide[iu].Add((float)p);
            if (dp <= 0.22)
            {
                tight[iu] ??= [];
                tight[iu].Add((float)p);
            }
        }

        facade.ColD = new double[nu];
        facade.ColOpening = new bool[nu];
        bool fromMin = facade.InteriorSide > 0;
        for (int iu = 0; iu < nu; iu++)
        {
            int tightN = tight[iu]?.Count ?? 0;
            int wideN = wide[iu]?.Count ?? 0;
            int needCol = ScaleNeed(80, stride);
            bool opening = tightN < needCol;
            if (!opening && wideN >= needCol && tightN < wideN * 0.08)
            {
                double peak = DensestFace(wide[iu]!, facade.D, fromMin);
                double inward = (peak - facade.D) * facade.InteriorSide;
                if (inward > 0.28) opening = true;
            }
            facade.ColOpening[iu] = opening;
            if (!opening && tightN >= needCol)
                facade.ColD[iu] = OuterFace(tight[iu]!, fromMin);
            else
                facade.ColD[iu] = facade.D;
            if (fromMin) facade.ColD[iu] = Math.Max(facade.ColD[iu], facade.D - 0.08);
            else facade.ColD[iu] = Math.Min(facade.ColD[iu], facade.D + 0.08);
            if (opening) facade.ColD[iu] = facade.D;
        }
        if (Environment.GetEnvironmentVariable("TLS_REFLECTION_DEBUG") == "1" && facade.ColD is not null)
        {
            double mn = facade.ColD.Min(), mx = facade.ColD.Max();
            Console.WriteLine($"  cold n={facade.ColD.Length} d={mn:F3}..{mx:F3}");
            int openCols = 0;
            for (int iu = 0; iu < facade.ColD.Length; iu++)
                if (facade.ColOpening![iu]) openCols++;
            Console.WriteLine($"  cold open={openCols}/{facade.ColD.Length}");
        }
    }

    static double DensestFace(List<float> col, double origin, bool fromMin)
    {
        const double bin = 0.04;
        var counts = new Dictionary<int, int>();
        int best = 0, bestN = 0;
        foreach (float v in col)
        {
            int b = (int)Math.Floor((v - origin) / bin);
            int n = counts.GetValueOrDefault(b) + 1;
            counts[b] = n;
            if (n > bestN || (n == bestN && (fromMin ? b < best : b > best)))
            {
                bestN = n;
                best = b;
            }
        }
        return origin + (best + 0.5) * bin;
    }

    static bool InOpeningColumn(Facade facade, double u)
    {
        if (facade.ColOpening is null) return true;
        int iu = (int)((u - facade.ColOrigin) / facade.ColCell);
        if ((uint)iu >= (uint)facade.ColOpening.Length) return false;
        return facade.ColOpening[iu];
    }

    static double OuterFace(List<float> col, bool fromMin)
    {
        col.Sort();
        int idx = fromMin ? Math.Max(0, col.Count / 8) : Math.Min(col.Count - 1, (col.Count * 7) / 8);
        return col[idx];
    }

    static double Signed(Facade facade, double x, double y, double u)
    {
        double p = facade.Nx * x + facade.Ny * y;
        double d = facade.D;
        if (facade.ColD is not null)
        {
            int iu = (int)((u - facade.ColOrigin) / facade.ColCell);
            if ((uint)iu < (uint)facade.ColD.Length)
                d = facade.ColD[iu];
        }
        return p - d;
    }

    static bool InOpening(Facade facade, double u, double z, double pad)
    {
        foreach (var op in facade.Openings)
        {
            if (u >= op.U0 - pad && u <= op.U1 + pad && z >= op.Z0 - pad && z <= op.Z1 + pad)
                return true;
        }
        return false;
    }
}
