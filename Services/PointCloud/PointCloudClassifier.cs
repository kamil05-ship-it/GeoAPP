using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Automatyczna klasyfikacja: CSF-lite grunt + warstwy wysokości / intensywność,
/// oraz aplikacja wytrenowanego modelu użytkownika.
/// </summary>
public static class PointCloudClassifier
{
    public sealed class Result
    {
        public required Dictionary<byte, int> Counts { get; init; }
        public required string Summary { get; init; }
        public double GroundFraction { get; init; }
        public double AgreementWithExisting { get; init; }
    }

    public static Result Classify(
        PointCloudBuffer cloud,
        ClassificationMethodId method,
        ClassificationModel? model = null,
        double cellSizeMeters = 2.0,
        double clothResolution = 1.0,
        double rigidness = 2.0,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        cloud.EnableClassificationChannel();
        progress?.Report($"Klasyfikacja: {method}…");

        Result result = method switch
        {
            ClassificationMethodId.HeightStrata => ClassifyHeightStrata(cloud, cellSizeMeters, ct),
            ClassificationMethodId.IntensityHeight => ClassifyIntensityHeight(cloud, cellSizeMeters, ct),
            ClassificationMethodId.TrainedModel => ClassifyWithModel(cloud, model ?? throw new InvalidOperationException("Brak modelu."), cellSizeMeters, ct),
            _ => ClassifyCsfHeightIntensity(cloud, cellSizeMeters, clothResolution, rigidness, ct)
        };

        progress?.Report(result.Summary);
        return result;
    }

    /// <summary>Ręczne: ustaw klasę dla punktów w cylindrze (promień XY + zakres Z).</summary>
    public static int PaintCylinder(
        PointCloudBuffer cloud,
        double cx, double cy, double cz,
        double radiusXy,
        double halfHeight,
        byte classCode)
    {
        cloud.EnableClassificationChannel();
        double r2 = radiusXy * radiusXy;
        int n = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i] - cx;
            double y = cloud.OriginY + cloud.Y[i] - cy;
            double z = cloud.OriginZ + cloud.Z[i] - cz;
            if (x * x + y * y <= r2 && Math.Abs(z) <= halfHeight)
            {
                cloud.Classification[i] = classCode;
                n++;
            }
        }
        return n;
    }

    /// <summary>Ręczne: klasa dla punktów w AABB.</summary>
    public static int PaintBox(
        PointCloudBuffer cloud,
        double minX, double minY, double minZ,
        double maxX, double maxY, double maxZ,
        byte classCode)
    {
        cloud.EnableClassificationChannel();
        int n = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (x >= minX && x <= maxX && y >= minY && y <= maxY && z >= minZ && z <= maxZ)
            {
                cloud.Classification[i] = classCode;
                n++;
            }
        }
        return n;
    }

    /// <summary>Ręczne: klasa według zakresu wysokości nad lokalnym gruntem (DEM komórkowy).</summary>
    public static int PaintHeightAboveGround(
        PointCloudBuffer cloud,
        double hagMin, double hagMax,
        byte classCode,
        double cellSize = 2.0)
    {
        cloud.EnableClassificationChannel();
        var dem = BuildMinZDem(cloud, cellSize);
        int n = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag >= hagMin && hag <= hagMax)
            {
                cloud.Classification[i] = classCode;
                n++;
            }
        }
        return n;
    }

    public static Dictionary<byte, int> CountClasses(PointCloudBuffer cloud)
    {
        var d = new Dictionary<byte, int>();
        if (!cloud.HasClassification) return d;
        for (int i = 0; i < cloud.Count; i++)
        {
            byte c = cloud.Classification[i];
            d[c] = d.GetValueOrDefault(c) + 1;
        }
        return d;
    }

    public static double Agreement(PointCloudBuffer predicted, PointCloudBuffer reference, int everyNth = 1)
    {
        if (!predicted.HasClassification || !reference.HasClassification) return 0;
        everyNth = Math.Max(1, everyNth);
        int n = Math.Min(predicted.Count, reference.Count);
        int ok = 0, tot = 0;
        for (int i = 0; i < n; i += everyNth)
        {
            tot++;
            if (predicted.Classification[i] == reference.Classification[i]) ok++;
        }
        return tot == 0 ? 0 : ok / (double)tot;
    }

    private static Result ClassifyCsfHeightIntensity(
        PointCloudBuffer cloud, double cellSize, double clothRes, double rigidness, CancellationToken ct)
    {
        byte[]? existing = cloud.HasClassification ? (byte[])cloud.Classification.Clone() : null;
        var dem = BuildMinZDem(cloud, Math.Max(0.5, clothRes));
        SoftenDem(dem, iterations: (int)Math.Clamp(rigidness, 1, 5));

        // CSF-lite: punkty blisko „sukna” = grunt; reszta wg HAG + intensywność
        float medI = MedianIntensity(cloud);
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz))
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            double hag = z - gz;
            float inten = cloud.Intensity[i];

            if (hag < -0.35)
                cloud.Classification[i] = AsprsClassification.LowPointNoise;
            else if (hag <= 0.35)
                cloud.Classification[i] = inten >= medI * 1.15f
                    ? AsprsClassification.RoadSurface
                    : AsprsClassification.Ground;
            else if (hag <= 1.2)
                cloud.Classification[i] = AsprsClassification.LowVegetation;
            else if (hag <= 3.5)
                cloud.Classification[i] = AsprsClassification.MediumVegetation;
            else if (hag <= 25 && inten < medI * 0.85f)
                cloud.Classification[i] = AsprsClassification.HighVegetation;
            else if (hag <= 40)
                cloud.Classification[i] = AsprsClassification.Building;
            else
                cloud.Classification[i] = AsprsClassification.HighNoise;
        }

        // morfologia: izolowane punkty „budynek” wśród roślinności → roślinność
        MorphologicalCleanup(cloud, cellSize);
        return Finish(cloud, existing, "CSF-lite + HAG + intensywność");
    }

    private static Result ClassifyHeightStrata(PointCloudBuffer cloud, double cellSize, CancellationToken ct)
    {
        byte[]? existing = cloud.HasClassification ? (byte[])cloud.Classification.Clone() : null;
        var dem = BuildMinZDem(cloud, cellSize);
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz))
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            double hag = z - gz;
            cloud.Classification[i] = hag switch
            {
                < -0.4 => AsprsClassification.LowPointNoise,
                <= 0.4 => AsprsClassification.Ground,
                <= 1.5 => AsprsClassification.LowVegetation,
                <= 5 => AsprsClassification.MediumVegetation,
                <= 30 => AsprsClassification.HighVegetation,
                _ => AsprsClassification.Building
            };
        }
        return Finish(cloud, existing, "Warstwy wysokości (HAG)");
    }

    private static Result ClassifyIntensityHeight(PointCloudBuffer cloud, double cellSize, CancellationToken ct)
    {
        byte[]? existing = cloud.HasClassification ? (byte[])cloud.Classification.Clone() : null;
        var dem = BuildMinZDem(cloud, cellSize);
        float medI = MedianIntensity(cloud);
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            float inten = cloud.Intensity[i];
            if (!TrySampleDem(dem, x, y, out double gz))
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            double hag = z - gz;
            if (hag <= 0.5 && inten >= medI)
                cloud.Classification[i] = AsprsClassification.RoadSurface;
            else if (hag <= 0.5)
                cloud.Classification[i] = AsprsClassification.Ground;
            else if (inten < medI * 0.7f)
                cloud.Classification[i] = hag > 3 ? AsprsClassification.HighVegetation : AsprsClassification.LowVegetation;
            else
                cloud.Classification[i] = AsprsClassification.Building;
        }
        return Finish(cloud, existing, "Intensywność + wysokość");
    }

    private static Result ClassifyWithModel(PointCloudBuffer cloud, ClassificationModel model, double cellSize, CancellationToken ct)
    {
        byte[]? existing = cloud.HasClassification ? (byte[])cloud.Classification.Clone() : null;
        var dem = BuildMinZDem(cloud, cellSize);
        float medI = MedianIntensity(cloud);
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            TrySampleDem(dem, x, y, out double gz);
            double hag = z - gz;
            var feat = ClassificationFeatures.FromPoint(hag, cloud.Intensity[i], medI, z);
            cloud.Classification[i] = model.Predict(feat);
        }
        return Finish(cloud, existing, $"Model: {model.Name}");
    }

    private static Result Finish(PointCloudBuffer cloud, byte[]? existing, string label)
    {
        var counts = CountClasses(cloud);
        double groundFrac = cloud.Count == 0 ? 0 : counts.GetValueOrDefault(AsprsClassification.Ground) / (double)cloud.Count;
        double agree = 0;
        if (existing is not null)
        {
            int ok = 0;
            for (int i = 0; i < cloud.Count; i++)
                if (existing[i] == cloud.Classification[i]) ok++;
            agree = ok / (double)cloud.Count;
        }
        string dist = string.Join(", ", counts.OrderByDescending(kv => kv.Value).Take(6)
            .Select(kv => $"{AsprsClassification.NameFor(kv.Key)}={kv.Value}"));
        return new Result
        {
            Counts = counts,
            GroundFraction = groundFrac,
            AgreementWithExisting = agree,
            Summary = $"{label}: pkt={cloud.Count:N0}, grunt={groundFrac:P1}" +
                      (existing is not null ? $", zgodność z istniejącą={agree:P1}" : "") +
                      $" | {dist}"
        };
    }

    private sealed class DemGrid
    {
        public required double OriginX, OriginY, Cell;
        public required int W, H;
        public required double[] MinZ;
        public required bool[] Has;
    }

    private static DemGrid BuildMinZDem(PointCloudBuffer cloud, double cell)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        // limit pamięci
        while (w * h > 4_000_000)
        {
            cell *= 1.5;
            w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
            h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        }
        var minZ = new double[w * h];
        var has = new bool[w * h];
        Array.Fill(minZ, double.PositiveInfinity);
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (z < minZ[idx]) { minZ[idx] = z; has[idx] = true; }
        }
        // fill holes from neighbours
        for (int pass = 0; pass < 2; pass++)
        {
            for (int iy = 0; iy < h; iy++)
            for (int ix = 0; ix < w; ix++)
            {
                int idx = iy * w + ix;
                if (has[idx]) continue;
                double best = double.PositiveInfinity;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = ix + dx, ny = iy + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    int nidx = ny * w + nx;
                    if (has[nidx] && minZ[nidx] < best) best = minZ[nidx];
                }
                if (!double.IsInfinity(best))
                {
                    minZ[idx] = best;
                    has[idx] = true;
                }
            }
        }
        return new DemGrid { OriginX = b.MinX, OriginY = b.MinY, Cell = cell, W = w, H = h, MinZ = minZ, Has = has };
    }

    private static void SoftenDem(DemGrid dem, int iterations)
    {
        var src = dem.MinZ;
        var dst = new double[src.Length];
        for (int it = 0; it < iterations; it++)
        {
            for (int iy = 0; iy < dem.H; iy++)
            for (int ix = 0; ix < dem.W; ix++)
            {
                int idx = iy * dem.W + ix;
                if (!dem.Has[idx]) { dst[idx] = src[idx]; continue; }
                double sum = 0; int n = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = ix + dx, ny = iy + dy;
                    if ((uint)nx >= (uint)dem.W || (uint)ny >= (uint)dem.H) continue;
                    int nidx = ny * dem.W + nx;
                    if (!dem.Has[nidx]) continue;
                    sum += src[nidx];
                    n++;
                }
                // cloth hangs: prefer lower surface (rigidness) — blend toward neighbourhood mean but keep below
                double mean = n > 0 ? sum / n : src[idx];
                dst[idx] = Math.Min(src[idx], 0.65 * src[idx] + 0.35 * mean);
            }
            Array.Copy(dst, src, src.Length);
        }
    }

    private static bool TrySampleDem(DemGrid dem, double x, double y, out double z)
    {
        int ix = (int)((x - dem.OriginX) / dem.Cell);
        int iy = (int)((y - dem.OriginY) / dem.Cell);
        if ((uint)ix >= (uint)dem.W || (uint)iy >= (uint)dem.H || !dem.Has[iy * dem.W + ix])
        {
            z = 0;
            return false;
        }
        z = dem.MinZ[iy * dem.W + ix];
        return true;
    }

    private static float MedianIntensity(PointCloudBuffer cloud)
    {
        if (!cloud.HasIntensity || cloud.Count == 0) return 100f;
        int step = Math.Max(1, cloud.Count / 50_000);
        var sample = new List<float>(50_000);
        for (int i = 0; i < cloud.Count; i += step)
            sample.Add(cloud.Intensity[i]);
        sample.Sort();
        return sample[sample.Count / 2];
    }

    private static void MorphologicalCleanup(PointCloudBuffer cloud, double cellSize)
    {
        // majority vote w komórce XY dla Building vs Vegetation
        var b = cloud.Bounds;
        double cell = Math.Max(1.0, cellSize);
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * h > 2_000_000) return;
        var build = new int[w * h];
        var veg = new int[w * h];
        for (int i = 0; i < cloud.Count; i++)
        {
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            byte c = cloud.Classification[i];
            if (c == AsprsClassification.Building) build[idx]++;
            else if (c is AsprsClassification.LowVegetation or AsprsClassification.MediumVegetation or AsprsClassification.HighVegetation)
                veg[idx]++;
        }
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] != AsprsClassification.Building) continue;
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (veg[idx] > build[idx] * 2)
                cloud.Classification[i] = AsprsClassification.HighVegetation;
        }
    }
}
