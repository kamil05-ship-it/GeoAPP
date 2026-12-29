using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Automatyczna klasyfikacja chmur: CSF / PMF* / SMRF* / PTD* / Eigen* / Hybrid★
/// oraz model użytkownika. Warianty * = inspiracja open-source z udoskonaleniami GeoAPP (nie port 1:1).
/// </summary>
public static partial class PointCloudClassifier
{
    public sealed class Result
    {
        public required Dictionary<byte, int> Counts { get; init; }
        public required string Summary { get; init; }
        public double GroundFraction { get; init; }
        public double AgreementWithExisting { get; init; }
        /// <summary>Opcjonalne F1 per klasa (gdy porównano z etykietami).</summary>
        public Dictionary<byte, double>? PerClassF1 { get; init; }
        public double MacroF1 { get; init; }
    }

    public static Result Classify(
        PointCloudBuffer cloud,
        ClassificationMethodId method,
        ClassificationModel? model = null,
        double cellSizeMeters = 2.0,
        double clothResolution = 1.0,
        double rigidness = 2.0,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        IReadOnlyList<ClassificationModel>? specialists = null,
        IProgress<PointCloudJobProgress>? jobProgress = null)
    {
        cloud.EnableClassificationChannel();
        Report(progress, jobProgress, $"Klasyfikacja: {method}…", 0.02, "cls");

        Result result = method switch
        {
            ClassificationMethodId.HeightStrata => ClassifyHeightStrata(cloud, cellSizeMeters, ct),
            ClassificationMethodId.IntensityHeight => ClassifyIntensityHeight(cloud, cellSizeMeters, ct),
            ClassificationMethodId.CsfHeightIntensity =>
                ClassifyCsfHeightIntensity(cloud, cellSizeMeters, clothResolution, rigidness, ct),
            ClassificationMethodId.ProgressiveMorphological =>
                ClassifyProgressiveMorphological(cloud, cellSizeMeters, ct),
            ClassificationMethodId.SmrfStyle => ClassifySmrfStyle(cloud, cellSizeMeters, ct),
            ClassificationMethodId.ProgressiveTinLite => ClassifyProgressiveTinLite(cloud, cellSizeMeters, ct),
            ClassificationMethodId.EigenGeometric => ClassifyEigenGeometric(cloud, cellSizeMeters, ct, jobProgress),
            ClassificationMethodId.TrainedModel =>
                ClassifyWithModel(
                    cloud,
                    model ?? throw new InvalidOperationException("Brak modelu."),
                    cellSizeMeters, ct, jobProgress),
            ClassificationMethodId.SpecialistEnsemble =>
                SpecialistClassification.ClassifyEnsemble(
                    cloud,
                    specialists is { Count: > 0 }
                        ? specialists
                        : model is not null
                            ? [model]
                            : throw new InvalidOperationException(
                                "Brak pakietu specjalistów one-class (wczytaj models/classification/specialists)."),
                    cellSizeMeters,
                    ct,
                    jobProgress),
            ClassificationMethodId.TreesOnly =>
                ClassifyTreesOnly(cloud, model, specialists, cellSizeMeters, ct, jobProgress),
            ClassificationMethodId.VehiclesOnly =>
                ClassifyVehiclesOnly(cloud, model, specialists, cellSizeMeters, ct, jobProgress),
            ClassificationMethodId.FencesOnly =>
                ClassifyFencesOnly(cloud, cellSizeMeters, clothResolution, rigidness, ct, jobProgress),
            ClassificationMethodId.PolesOnly =>
                ClassifyPolesOnly(cloud, cellSizeMeters, clothResolution, rigidness, ct, jobProgress),
            ClassificationMethodId.PeopleOnly =>
                ClassifyPeopleOnly(cloud, cellSizeMeters, clothResolution, rigidness, ct, jobProgress),
            _ => ClassifyGeoAppHybrid(cloud, cellSizeMeters, clothResolution, rigidness, ct, jobProgress)
        };

        Report(progress, jobProgress, result.Summary, 1.0, "cls");
        return result;
    }

    /// <summary>
    /// Roślinność z pasm RGB albo z NDVI, gdy chmura ma kolor. Nie dodaje innych klas.
    /// Używane na ortofoto z nalotu; klasyfikacja gruntu dense zostaje bez tej reguły.
    /// </summary>
    public static int MarkVegetationFromSensor(
        PointCloudBuffer cloud,
        float[]? ndvi = null,
        CancellationToken ct = default)
    {
        if (cloud.Count == 0) return 0;
        if (ndvi is null && !cloud.HasRgb) return 0;
        cloud.EnableClassificationChannel();
        int marked = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            if ((i & 0x3FFF) == 0) ct.ThrowIfCancellationRequested();
            byte current = cloud.Classification[i];
            if (IsVegetationClass(current)) continue;
            if (!CanBecomeVegetation(current)) continue;
            bool plant = ndvi is not null && i < ndvi.Length
                ? ndvi[i] >= 0.30f
                : LooksLikePlantRgb(cloud.R[i], cloud.G[i], cloud.B[i]);
            if (!plant) continue;
            cloud.Classification[i] = AsprsClassification.LowVegetation;
            marked++;
        }
        return marked;
    }

    public static bool IsVegetationClass(byte code) =>
        code is AsprsClassification.LowVegetation
            or AsprsClassification.MediumVegetation
            or AsprsClassification.HighVegetation;

    private static bool CanBecomeVegetation(byte code) =>
        code is AsprsClassification.Created
            or AsprsClassification.Unclassified
            or AsprsClassification.Ground
            or AsprsClassification.RoadSurface
            or AsprsClassification.Sidewalk;

    public static bool LooksLikePlantRgb(byte r, byte g, byte b)
    {
        if (g < 28 || g <= r || g <= b) return false;
        int sum = r + g + b;
        if (sum < 40) return false;
        // Excess-green share. Pale road and soil stay below this; lawn and canopy pass.
        return (2 * g - r - b) / (double)sum >= 0.18;
    }

    private static void Report(
        IProgress<string>? text,
        IProgress<PointCloudJobProgress>? job,
        string message,
        double fraction,
        string stage)
    {
        text?.Report(message);
        PointCloudProgress.Report(job, message, fraction, stage);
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

    /// <summary>
    /// True gdy chmura ma semantykę urban (budynek/pojazd/…), nie tylko Created(0)/Unclassified(1)
    /// jak surowy sesja <c>scan_lio_*</c> / assemble LAZ.
    /// </summary>
    public static bool HasSemanticClassification(PointCloudBuffer? cloud, int minSemanticPoints = 50)
    {
        if (cloud is null || !cloud.HasClassification || cloud.Count == 0) return false;
        int semantic = 0;
        var cls = cloud.Classification;
        for (int i = 0; i < cloud.Count; i++)
        {
            byte c = cls[i];
            if (c is AsprsClassification.Created or AsprsClassification.Unclassified) continue;
            if (++semantic >= minSemanticPoints) return true;
        }
        return false;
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

    /// <summary>Per-class F1 + macro-F1 względem etykiet referencyjnych (ten sam indeks punktów).</summary>
    public static ClassificationEvalResult EvaluateAgainstLabels(
        PointCloudBuffer predicted,
        byte[] referenceLabels,
        IReadOnlyList<byte>? focusClasses = null,
        int everyNth = 1)
    {
        if (!predicted.HasClassification || referenceLabels.Length == 0)
            return new ClassificationEvalResult { Summary = "brak etykiet" };

        everyNth = Math.Max(1, everyNth);
        int n = Math.Min(predicted.Count, referenceLabels.Length);
        var per = new Dictionary<byte, (int Tp, int Fp, int Fn)>();
        int ok = 0, tot = 0;
        for (int i = 0; i < n; i += everyNth)
        {
            tot++;
            byte pred = predicted.Classification[i];
            byte truth = referenceLabels[i];
            if (pred == truth) ok++;
            Ensure(per, truth);
            Ensure(per, pred);
            if (pred == truth)
            {
                var t = per[truth];
                per[truth] = (t.Tp + 1, t.Fp, t.Fn);
            }
            else
            {
                var tp = per[truth];
                per[truth] = (tp.Tp, tp.Fp, tp.Fn + 1);
                var fp = per[pred];
                per[pred] = (fp.Tp, fp.Fp + 1, fp.Fn);
            }
        }

        var f1 = new Dictionary<byte, double>();
        foreach (var kv in per)
        {
            double prec = kv.Value.Tp + kv.Value.Fp == 0 ? 0 : kv.Value.Tp / (double)(kv.Value.Tp + kv.Value.Fp);
            double rec = kv.Value.Tp + kv.Value.Fn == 0 ? 0 : kv.Value.Tp / (double)(kv.Value.Tp + kv.Value.Fn);
            f1[kv.Key] = prec + rec <= 0 ? 0 : 2 * prec * rec / (prec + rec);
        }

        IEnumerable<byte> focus = focusClasses is { Count: > 0 }
            ? focusClasses
            : f1.Keys;
        double macro = 0;
        int macroN = 0;
        foreach (byte c in focus)
        {
            if (!f1.ContainsKey(c) && !per.ContainsKey(c)) continue;
            macro += f1.GetValueOrDefault(c);
            macroN++;
        }
        macro = macroN == 0 ? 0 : macro / macroN;

        string top = string.Join(", ",
            focus.Where(c => f1.ContainsKey(c) || per.ContainsKey(c))
                .Select(c => $"{AsprsClassification.NameFor(c)}={f1.GetValueOrDefault(c):P0}")
                .Take(8));

        return new ClassificationEvalResult
        {
            Total = tot,
            Correct = ok,
            PerClass = per,
            F1 = f1,
            MacroF1 = macro,
            ConfusionDiag = per.ToDictionary(kv => kv.Key, kv => kv.Value.Tp),
            Summary = $"acc={ok / (double)Math.Max(1, tot):P1}, macroF1={macro:P1} | {top}"
        };

        static void Ensure(Dictionary<byte, (int Tp, int Fp, int Fn)> d, byte c)
        {
            if (!d.ContainsKey(c)) d[c] = (0, 0, 0);
        }
    }

    // ── algorithms ──────────────────────────────────────────────────────────

    /// <summary>
    /// ★ Hybrid: CSF ground + eigenvalue features + urban classes
    /// (grunt / nawierzchnia / chodnik / pojazd / płot / roślinność / drzewa / budynek).
    /// </summary>
    private static Result ClassifyGeoAppHybrid(
        PointCloudBuffer cloud, double cellSize, double clothRes, double rigidness, CancellationToken ct,
        IProgress<PointCloudJobProgress>? job = null)
    {
        byte[]? existing = Snapshot(cloud);
        PointCloudProgress.Report(job, "Hybrid: DEM + PCA…", 0.08, "cls");
        var dem = BuildMinZDem(cloud, Math.Max(0.5, clothRes));
        SoftenDem(dem, iterations: (int)Math.Clamp(rigidness, 1, 5));
        var maxDem = BuildMaxZDem(cloud, Math.Max(1.0, cellSize));
        float medI = MedianIntensity(cloud);
        var eigen = ComputeEigenFeatures(cloud, neighborCell: Math.Max(1.0, cellSize * 0.75), ct);
        PointCloudProgress.Report(job, "Hybrid: reguły urban…", 0.35, "cls");

        int n = cloud.Count;
        int reportEvery = Math.Max(1, n / 20);
        Parallel.For(0, n, ComputeResourceBudget.ParallelOptions(ct), i =>
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz))
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                return;
            }
            double hag = z - gz;
            float inten = cloud.Intensity[i];
            float plan = eigen.Planarity[i];
            float lin = eigen.Linearity[i];
            float scat = eigen.Scattering[i];
            double localExtent = 0;
            if (TrySampleDem(maxDem, x, y, out double mz))
                localExtent = Math.Max(0, mz - gz);

            cloud.Classification[i] = DecideUrbanClass(hag, inten, medI, plan, lin, scat, localExtent);
            if (job is not null && i % reportEvery == 0)
                PointCloudProgress.Report(job, $"Hybrid: punkt {i:N0}/{n:N0}…", 0.35 + 0.40 * (i / (double)n), "cls");
        });

        PointCloudProgress.Report(job, "Hybrid: refine pojazd/płot…", 0.80, "cls");
        RefineUrbanClasses(cloud, dem, cellSize, medI, ct);
        // Drugi rzut: cienkie linie XY z Vehicle/Building(HAG płotowy) → płot
        ReclaimFenceFromMisclass(cloud, dem, medI, ct);
        ReclaimVehiclesFromVegetation(cloud, dem, cellSize, medI, ct);
        MorphologicalCleanup(cloud, cellSize);
        ReclaimUrbanObjects(cloud, dem, ct);
        return Finish(cloud, existing, "★ Hybrid urban (CSF+Eigen+pojazd/płot/słup/pieszy/chodnik)");
    }

    /// <summary>
    /// Płot bywa Vehicle (niski lin w dużym PCA) lub Building (wysoki localExtent od fasady).
    /// Ciaśniejsze sąsiedztwo (0.55 m) + cienkość XY komórki odzyskuje linię bez zjadania aut.
    /// </summary>
    private static void ReclaimFenceFromMisclass(
        PointCloudBuffer cloud, DemGrid dem, float medI, CancellationToken ct)
    {
        var fine = ComputeEigenFeatures(cloud, neighborCell: 0.55, ct);
        var b = cloud.Bounds;
        double cell = 1.5;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * h > 2_000_000) return;

        // Geometria z Vehicle + seed Fence. Konwersja Vehicle→Fence tylko przy
        // (a) ekstremalnie cienkiej linii LUB (b) sąsiedztwie ziaren Fence — chroni auta.
        var count = new int[w * h];
        var vehicle = new int[w * h];
        var seed = new int[w * h];
        var sumX = new double[w * h];
        var sumY = new double[w * h];
        var sumXX = new double[w * h];
        var sumYY = new double[w * h];
        var sumXY = new double[w * h];
        for (int i = 0; i < cloud.Count; i++)
        {
            byte cls = cloud.Classification[i];
            if (cls is not (AsprsClassification.Vehicle or AsprsClassification.Fence))
                continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag is < 0.35 or > 2.55) continue;
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (cls == AsprsClassification.Vehicle)
                vehicle[idx]++;
            if (cls == AsprsClassification.Fence)
                seed[idx]++;
            count[idx]++;
            sumX[idx] += x; sumY[idx] += y;
            sumXX[idx] += x * x; sumYY[idx] += y * y; sumXY[idx] += x * y;
        }

        var elongArr = new double[w * h];
        var l2Arr = new double[w * h];
        var thinLine = new bool[w * h];
        for (int idx = 0; idx < count.Length; idx++)
        {
            int n = count[idx];
            if (n < 8) continue;
            double mx = sumX[idx] / n, my = sumY[idx] / n;
            double cxx = sumXX[idx] / n - mx * mx;
            double cyy = sumYY[idx] / n - my * my;
            double cxy = sumXY[idx] / n - mx * my;
            double tr = cxx + cyy;
            double det = cxx * cyy - cxy * cxy;
            double disc = Math.Max(0, tr * tr - 4 * det);
            double l1 = 0.5 * (tr + Math.Sqrt(disc));
            double l2 = 0.5 * (tr - Math.Sqrt(disc));
            if (l1 < 1e-6) continue;
            double elong = (l1 - Math.Max(0, l2)) / (l1 + 1e-9);
            elongArr[idx] = elong;
            l2Arr[idx] = l2;
            bool extremeThin = elong >= 0.88 && l2 <= 0.18;
            bool seededThin = seed[idx] >= 4 && elong >= 0.72 && l2 <= 0.28;
            bool compactCar = l2 > 0.40 || (vehicle[idx] >= 35 && seed[idx] == 0 && l2 > 0.20);
            if ((extremeThin || seededThin) && !compactCar)
                thinLine[idx] = true;
        }

        // Rozszerz o 1 komórkę od ziaren fence (domknięcie linii), bez aut
        var grow = (bool[])thinLine.Clone();
        for (int iy = 0; iy < h; iy++)
        for (int ix = 0; ix < w; ix++)
        {
            int idx = iy * w + ix;
            if (seed[idx] < 3 && !thinLine[idx]) continue;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                int nidx = ny * w + nx;
                if (vehicle[nidx] >= 30 && seed[nidx] == 0) continue;
                if (count[nidx] < 6) continue;
                if (elongArr[nidx] >= 0.70 && l2Arr[nidx] <= 0.30)
                    grow[nidx] = true;
            }
        }

        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (cloud.Classification[i] != AsprsClassification.Vehicle) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (!grow[idx]) continue;
            if (vehicle[idx] >= 40 && seed[idx] == 0 && elongArr[idx] < 0.90) continue;
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag is < 0.40 or > 2.40) continue;
            float lin = fine.Linearity[i];
            float plan = fine.Planarity[i];
            float scat = fine.Scattering[i];
            // Wyższy próg lin gdy brak ziarna — chroni dachy aut
            float linMin = seed[idx] >= 2 ? 0.20f : 0.32f;
            if (lin >= linMin && plan < 0.45f && scat < 0.42f
                && cloud.Intensity[i] >= medI * 0.50f && cloud.Intensity[i] <= medI * 1.32f)
                cloud.Classification[i] = AsprsClassification.Fence;
        }
    }

    /// <summary>Reguły semantyczne urban MLS — wspólne dla Hybrid i post-pass.</summary>
    internal static byte DecideUrbanClass(
        double hag, float inten, float medI, float plan, float lin, float scat, double localExtent)
    {
        if (hag < -0.35)
            return AsprsClassification.LowPointNoise;

        // Wysoka fasada: duży lokalny extent Z + (liniowość|planarity) + jasność → budynek
        // (odrzuca korony: ciemne / wysoki scattering).
        // Nie bierz płotu przy fasadzie: bardzo niska planarność + wysoka liniowość + niski HAG.
        bool thinFenceNearFacade = lin >= 0.42f && plan < 0.22f && scat < 0.30f
            && hag is > 0.40 and <= 2.2 && inten <= medI * 1.25f;
        if (localExtent >= 4.0 && hag > 0.5 && inten >= medI * 0.78f &&
            (lin >= 0.28f || plan >= 0.28f) && scat <= 0.28f && !thinFenceNearFacade)
            return AsprsClassification.Building;

        // Płot: cienki, liniowy. Przy zawyżonym extent (sąsiad-fasada) tylko bardzo cienka linia.
        // Intensywność odcina ciemną niską roślinność (FP).
        if (hag is > 0.35 and <= 2.8 && lin >= 0.38f && plan < 0.36f && scat < 0.32f
            && inten >= medI * 0.62f && inten <= medI * 1.28f) // wyższy min — mniej FP z lowveg
        {
            if (localExtent is > 0.45 and <= 2.9)
                return AsprsClassification.Fence;
            if (thinFenceNearFacade && localExtent is > 2.9 and <= 14)
                return AsprsClassification.Fence;
        }

        // Grunt / nawierzchnia / chodnik
        // Chodnik: wąskie pasmo intensywności między gruntem a drogą (nie ≥0.9·med —
        // to wcześniej zamieniało grunt w chodnik i waliło F1).
        if (hag <= 0.38)
        {
            if (inten >= medI * 1.42f)
                return AsprsClassification.RoadSurface;
            if (inten >= medI * 1.08f && inten < medI * 1.38f && hag <= 0.20)
                return AsprsClassification.Sidewalk; // kandydat; RefineUrbanClasses przycina FP
            return AsprsClassification.Ground;
        }

        // Pojazd: zwarty obiekt 0.4–2.3 m (extent ≤ ~2.6); lin umiarkowana (płot ma wyższą).
        // Przed lowveg — auta TLS/MLS mają umiarkowany scat (nie korona).
        if (hag is > 0.4 and <= 2.35
            && localExtent is >= 0.7 and <= 2.6
            && lin < 0.48f
            && scat is >= 0.06f and <= 0.38f
            && plan is >= 0.14f and <= 0.72f
            && inten >= medI * 0.52f)
            return AsprsClassification.Vehicle;

        if (hag <= 1.25)
        {
            // Niska roślinność: scattering / ciemna; nie zabieraj całego pasa HAG pojazdom
            if (scat > 0.28f || inten < medI * 0.72f)
                return AsprsClassification.LowVegetation;
            if ((plan > 0.45f || localExtent >= 3.5) && scat < 0.25f)
                return AsprsClassification.Building;
            // Drugi rzut pojazdu: tylko przy umiarkowanym scat (nie krzew) + planarity skorupy
            if (hag is > 0.55 and <= 1.9 && plan is >= 0.28f and <= 0.68f && scat is >= 0.08f and <= 0.30f
                && localExtent is >= 0.75 and <= 2.5 && inten >= medI * 0.55f && lin < 0.45f)
                return AsprsClassification.Vehicle;
            return AsprsClassification.LowVegetation;
        }

        if (hag <= 3.6)
        {
            if (localExtent >= 4.0 && inten >= medI * 0.65f)
                return AsprsClassification.Building;
            if (plan >= 0.35f && scat <= 0.30f && inten >= medI * 0.68f)
                return AsprsClassification.Building;
            if (scat > 0.22f || inten < medI * 0.85f || plan < 0.32f)
                return AsprsClassification.MediumVegetation;
            return AsprsClassification.Building;
        }

        if (hag <= 40)
        {
            if (localExtent >= 4.0 && inten >= medI * 0.60f && scat <= 0.42f)
                return AsprsClassification.Building;
            if (plan >= 0.30f && scat <= 0.32f && inten >= medI * 0.65f)
                return AsprsClassification.Building;
            if (plan >= 0.22f && inten >= medI * 0.95f && scat <= 0.38f)
                return AsprsClassification.Building;
            // Drzewa: wysoki scattering / ciemna korona
            if (scat > 0.20f || inten < medI * 0.80f || plan < 0.25f)
                return AsprsClassification.HighVegetation;
            return AsprsClassification.Building;
        }

        return AsprsClassification.HighNoise;
    }

    /// <summary>
    /// Doprecyzowanie: chodnik przy drodze, płoty liniowe, pojazdy w zwartych klastrach HAG.
    /// </summary>
    private static void RefineUrbanClasses(
        PointCloudBuffer cloud, DemGrid dem, double cellSize, float medI, CancellationToken ct)
    {
        var b = cloud.Bounds;
        double cell = Math.Max(1.2, cellSize);
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * h > 1_500_000) return;

        var road = new int[w * h];
        var sidewalk = new int[w * h];
        var vehicle = new int[w * h];
        var fence = new int[w * h];
        var build = new int[w * h];
        var veg = new int[w * h];

        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            switch (cloud.Classification[i])
            {
                case AsprsClassification.RoadSurface: road[idx]++; break;
                case AsprsClassification.Sidewalk: sidewalk[idx]++; break;
                case AsprsClassification.Vehicle: vehicle[idx]++; break;
                case AsprsClassification.Fence: fence[idx]++; break;
                case AsprsClassification.Building: build[idx]++; break;
                case AsprsClassification.LowVegetation:
                case AsprsClassification.MediumVegetation:
                case AsprsClassification.HighVegetation: veg[idx]++; break;
            }
        }

        bool NearRoad(int ix, int iy, int radius = 1)
        {
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                if (road[ny * w + nx] > 0) return true;
            }
            return false;
        }

        for (int i = 0; i < cloud.Count; i++)
        {
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            byte c = cloud.Classification[i];
            float inten = cloud.Intensity[i];

            // Chodnik FP daleko od drogi → grunt
            if (c == AsprsClassification.Sidewalk && !NearRoad(ix, iy, radius: 2))
                cloud.Classification[i] = AsprsClassification.Ground;

            // Chodnik: wąski pas intensywności przy drodze (nie cały grunt)
            else if (c == AsprsClassification.Ground && NearRoad(ix, iy, radius: 1)
                && inten >= medI * 1.08f && inten < medI * 1.36f)
                cloud.Classification[i] = AsprsClassification.Sidewalk;

            // Krawędź jasnej drogi → chodnik (przywraca GT chodnik sklasyfikowany jako road)
            else if (c == AsprsClassification.RoadSurface
                && inten >= medI * 1.10f && inten < medI * 1.40f
                && sidewalk[idx] + road[idx] > 0)
            {
                bool nearNonRoad = false;
                for (int dy = -1; dy <= 1 && !nearNonRoad; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = ix + dx, ny = iy + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    int nidx = ny * w + nx;
                    if (sidewalk[nidx] > 0 || (road[nidx] == 0 && (sidewalk[nidx] > 0)))
                        nearNonRoad = sidewalk[nidx] > 0;
                }
                // Jeśli komórka ma już chodnik lub sąsiad chodnik — przyciemniona „droga” = chodnik
                if (sidewalk[idx] > 0 || nearNonRoad)
                    cloud.Classification[i] = AsprsClassification.Sidewalk;
            }

            // Pojazd w komórce zdominowanej przez budynek → fasada
            if (cloud.Classification[i] == AsprsClassification.Vehicle
                && build[idx] > vehicle[idx] * 3 && veg[idx] == 0)
                cloud.Classification[i] = AsprsClassification.Building;

            // Izolowany „pojazd” w gęstej roślinności → krzew
            // TYLKO gdy daleko od drogi i bardzo mało punktów pojazdu (chroni parkingi).
            if (cloud.Classification[i] == AsprsClassification.Vehicle
                && veg[idx] > vehicle[idx] * 4
                && vehicle[idx] < 6
                && !NearRoad(ix, iy, radius: 2))
                cloud.Classification[i] = AsprsClassification.LowVegetation;

            // Płot: zachowaj gdy komórka ma silną liniowość lub sąsiad fence
            if (cloud.Classification[i] == AsprsClassification.Building
                && fence[idx] > build[idx] && fence[idx] >= 4)
                cloud.Classification[i] = AsprsClassification.Fence;
        }

        // Dogęszczanie płotu od ziaren DecideUrbanClass (bez kradzieży pojazdów/roślinności)
        LinearFencePass(cloud, dem, cellSize, medI, ct);
    }

    /// <summary>
    /// Odzysk pojazdów z low/medium veg: zwarte klastry HAG 0.45–2.2 przy drodze / z ziarnem Vehicle.
    /// Naprawia typowy błąd urban TLS/MLS (auta → zieleń).
    /// </summary>
    private static void ReclaimVehiclesFromVegetation(
        PointCloudBuffer cloud, DemGrid dem, double cellSize, float medI, CancellationToken ct)
    {
        var b = cloud.Bounds;
        double cell = Math.Max(1.0, cellSize * 0.9);
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * h > 1_800_000) return;

        var road = new int[w * h];
        var vehicle = new int[w * h];
        var veg = new int[w * h];
        var count = new int[w * h];
        var sumHag = new double[w * h];
        var sumI = new double[w * h];

        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            byte c = cloud.Classification[i];
            if (c == AsprsClassification.RoadSurface) road[idx]++;
            if (c == AsprsClassification.Vehicle) vehicle[idx]++;
            if (c is AsprsClassification.LowVegetation or AsprsClassification.MediumVegetation)
                veg[idx]++;

            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag is < 0.35 or > 2.4) continue;
            if (c is not (AsprsClassification.LowVegetation or AsprsClassification.MediumVegetation
                or AsprsClassification.Vehicle or AsprsClassification.Unclassified))
                continue;
            count[idx]++;
            sumHag[idx] += hag;
            sumI[idx] += cloud.Intensity[i];
        }

        bool NearRoad(int ix, int iy, int radius = 2)
        {
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                if (road[ny * w + nx] > 0) return true;
            }
            return false;
        }

        var carCell = new bool[w * h];
        for (int idx = 0; idx < count.Length; idx++)
        {
            int n = count[idx];
            if (n < 14) continue;
            double meanHag = sumHag[idx] / n;
            double meanI = sumI[idx] / n;
            int iy = idx / w, ix = idx % w;
            bool nearRd = NearRoad(ix, iy, radius: 1);
            bool seed = vehicle[idx] >= 8;
            // Tylko komórki z wyraźnym ziarnem pojazdu LUB parking przy drodze zdominowany przez „skorupę”
            // (nie pożeraj pasiastej niskiej roślinności GT).
            if (meanHag is >= 0.70 and <= 1.95
                && meanI >= medI * 0.55
                && nearRd
                && (seed || (vehicle[idx] >= 3 && veg[idx] <= vehicle[idx] * 3 && n >= 20)))
                carCell[idx] = true;
        }

        for (int i = 0; i < cloud.Count; i++)
        {
            byte c = cloud.Classification[i];
            if (c is not (AsprsClassification.LowVegetation or AsprsClassification.MediumVegetation))
                continue;
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (!carCell[idx]) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag is < 0.55 or > 2.10) continue;
            if (cloud.Intensity[i] < medI * 0.50f) continue;
            cloud.Classification[i] = AsprsClassification.Vehicle;
        }
    }

    /// <summary>
    /// Pass liniowy: wykrywa cienkie elongowane struktury XY w paśmie HAG płotu.
    /// Pojazdy mają większą szerokość (l2) — odfiltrowane. Nie konwertuje Road/Building/Tree.
    /// </summary>
    private static void LinearFencePass(
        PointCloudBuffer cloud, DemGrid dem, double cellSize, float medI, CancellationToken ct)
    {
        var b = cloud.Bounds;
        // Dłuższa komórka w X pomaga linii płotu; Y zostaje ciasne przez l2.
        double cell = Math.Max(1.2, cellSize * 0.85);
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * h > 2_000_000) return;

        var count = new int[w * h];
        var vehicle = new int[w * h];
        var seed = new int[w * h];
        var build = new int[w * h];
        var sumX = new double[w * h];
        var sumY = new double[w * h];
        var sumXX = new double[w * h];
        var sumYY = new double[w * h];
        var sumXY = new double[w * h];
        var sumHag = new double[w * h];

        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            byte cls = cloud.Classification[i];
            if (cls == AsprsClassification.Vehicle) vehicle[idx]++;
            if (cls == AsprsClassification.Fence) seed[idx]++;
            if (cls == AsprsClassification.Building) build[idx]++;

            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag is < 0.30 or > 2.6) continue;
            // Geometria z punktów „słupkowych” — w tym pojazdów (żeby l2 pojazdu było duże)
            if (cls is AsprsClassification.Building or AsprsClassification.HighVegetation
                or AsprsClassification.RoadSurface or AsprsClassification.Sidewalk)
                continue;

            count[idx]++;
            sumX[idx] += x;
            sumY[idx] += y;
            sumXX[idx] += x * x;
            sumYY[idx] += y * y;
            sumXY[idx] += x * y;
            sumHag[idx] += hag;
        }

        var fenceCell = new bool[w * h];
        var elongArr = new double[w * h];
        var l2Arr = new double[w * h];
        for (int idx = 0; idx < count.Length; idx++)
        {
            int n = count[idx];
            if (n < 10) continue;
            if (build[idx] > n / 3) continue;
            // Zwarty pojazd: szeroka chmura (l2 duże) — nie vehicle-count (gęsty płot!)
            double mx = sumX[idx] / n, my = sumY[idx] / n;
            double cxx = sumXX[idx] / n - mx * mx;
            double cyy = sumYY[idx] / n - my * my;
            double cxy = sumXY[idx] / n - mx * my;
            double tr = cxx + cyy;
            double det = cxx * cyy - cxy * cxy;
            double disc = Math.Max(0, tr * tr - 4 * det);
            double l1 = 0.5 * (tr + Math.Sqrt(disc));
            double l2 = 0.5 * (tr - Math.Sqrt(disc));
            if (l1 < 1e-6) continue;
            double elong = (l1 - Math.Max(0, l2)) / (l1 + 1e-9);
            elongArr[idx] = elong;
            l2Arr[idx] = l2;
            double meanHag = sumHag[idx] / n;
            // Cienka linia: elongacja wysoka, szerokość mała, HAG płotowy.
            bool thinLine = elong >= 0.80 && l2 <= 0.20 && meanHag is >= 0.45 and <= 2.15 && n >= 12;
            bool strongSeed = seed[idx] >= 5 && elong >= 0.70 && l2 <= 0.28;
            bool compactCar = l2 > 0.35;
            if ((thinLine || strongSeed) && !compactCar)
                fenceCell[idx] = true;
        }

        // Bez agresywnego grow do sąsiadów — to zjadało niską roślinność.
        var grow = fenceCell;

        for (int i = 0; i < cloud.Count; i++)
        {
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (!grow[idx]) continue;
            byte c = cloud.Classification[i];
            // Vehicle→Fence: tylko ekstremalnie cienkie LUB z ziarnem Fence (chroni auta).
            // Unclassified/Fence: normalny grow. Nie ruszaj LowVeg.
            if (c is not (AsprsClassification.Vehicle or AsprsClassification.Unclassified
                or AsprsClassification.Fence))
                continue;
            if (c == AsprsClassification.Vehicle)
            {
                bool extremeThin = elongArr[idx] >= 0.88 && l2Arr[idx] <= 0.12;
                bool nearSeed = seed[idx] >= 3 || HasNeighborSeed(seed, w, h, ix, iy, minSeed: 4);
                if (!extremeThin && !nearSeed) continue;
            }
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz)) continue;
            double hag = z - gz;
            if (hag is < 0.40 or > 2.3) continue;
            if (cloud.Intensity[i] < medI * 0.50f || cloud.Intensity[i] > medI * 1.35f) continue;
            cloud.Classification[i] = AsprsClassification.Fence;
        }
    }

    private static bool HasNeighborSeed(int[] seed, int w, int h, int ix, int iy, int minSeed)
    {
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int nx = ix + dx, ny = iy + dy;
            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
            if (seed[ny * w + nx] >= minSeed) return true;
        }
        return false;
    }

    private static Result ClassifyCsfHeightIntensity(
        PointCloudBuffer cloud, double cellSize, double clothRes, double rigidness, CancellationToken ct)
    {
        byte[]? existing = Snapshot(cloud);
        var dem = BuildMinZDem(cloud, Math.Max(0.5, clothRes));
        SoftenDem(dem, iterations: (int)Math.Clamp(rigidness, 1, 5));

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

        MorphologicalCleanup(cloud, cellSize);
        return Finish(cloud, existing, "CSF-lite + HAG + intensywność");
    }

    /// <summary>
    /// PMF* (Zhang): progressive morphological opening of min-Z surface with growing window + dh.
    /// Improvements: ASPRS HAG strata, intensity→road, morphological building/veg cleanup.
    /// </summary>
    private static Result ClassifyProgressiveMorphological(PointCloudBuffer cloud, double cellSize, CancellationToken ct)
    {
        byte[]? existing = Snapshot(cloud);
        double baseCell = Math.Max(0.75, cellSize * 0.5);
        var dem = BuildMinZDem(cloud, baseCell);
        // working surface starts as min-Z
        var surface = (double[])dem.MinZ.Clone();
        var isGround = new bool[cloud.Count];

        // progressive windows (in cells) — Zhang-style growth
        int[] windows = [1, 2, 3, 5, 7, 11, 15];
        double dh0 = 0.25;
        double dhMax = 2.8;
        double s = 1.15; // height threshold growth with window

        foreach (int w in windows)
        {
            ct.ThrowIfCancellationRequested();
            MorphologicalOpen(surface, dem.Has, dem.W, dem.H, w);
            double dh = Math.Min(dhMax, dh0 + s * (w * dem.Cell) * 0.08);

            for (int i = 0; i < cloud.Count; i++)
            {
                if (isGround[i]) continue;
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                if (!TrySampleSurface(dem, surface, x, y, out double sz)) continue;
                if (z - sz <= dh)
                    isGround[i] = true;
            }
        }

        // rebuild ground DEM from accepted ground points for HAG strata
        var groundDem = BuildMaskedMinZDem(cloud, isGround, Math.Max(1.0, cellSize));
        float medI = MedianIntensity(cloud);
        AssignHagStrataFromGroundMask(cloud, isGround, groundDem, medI, ct);
        MorphologicalCleanup(cloud, cellSize);
        return Finish(cloud, existing, "PMF* + HAG + intensywność");
    }

    /// <summary>
    /// SMRF* (Pingel): morphological open + slope-dependent elevation threshold.
    /// Improvements: GeoAPP ASPRS classes via HAG/intensity.
    /// </summary>
    private static Result ClassifySmrfStyle(PointCloudBuffer cloud, double cellSize, CancellationToken ct)
    {
        byte[]? existing = Snapshot(cloud);
        double baseCell = Math.Max(0.8, cellSize * 0.55);
        var dem = BuildMinZDem(cloud, baseCell);
        var surface = (double[])dem.MinZ.Clone();
        int win = Math.Clamp((int)Math.Round(3.0 / dem.Cell), 2, 12);
        MorphologicalOpen(surface, dem.Has, dem.W, dem.H, win);

        double slope = 0.18; // ~10°
        double intercept = 0.20;
        var isGround = new bool[cloud.Count];

        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleSurface(dem, surface, x, y, out double sz)) continue;
            // local window distance proxy: half window in meters
            double winM = win * dem.Cell * 0.5;
            double thresh = intercept + slope * winM;
            if (z - sz <= thresh)
                isGround[i] = true;
        }

        var groundDem = BuildMaskedMinZDem(cloud, isGround, Math.Max(1.0, cellSize));
        float medI = MedianIntensity(cloud);
        AssignHagStrataFromGroundMask(cloud, isGround, groundDem, medI, ct);
        MorphologicalCleanup(cloud, cellSize);
        return Finish(cloud, existing, "SMRF* + HAG + intensywność");
    }

    /// <summary>
    /// PTD* lite (Axelsson): seed low points → progressive densification against surface.
    /// Improvements: multi-pass DEM densify + intensity road cue (no full TIN mesh).
    /// </summary>
    private static Result ClassifyProgressiveTinLite(PointCloudBuffer cloud, double cellSize, CancellationToken ct)
    {
        byte[]? existing = Snapshot(cloud);
        // coarse seeds: lowest points in large cells
        double seedCell = Math.Max(4.0, cellSize * 2.5);
        var seedDem = BuildMinZDem(cloud, seedCell);
        var isGround = new bool[cloud.Count];

        // seed: points within 0.15 m of coarse min-Z
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(seedDem, x, y, out double gz)) continue;
            if (z - gz <= 0.15)
                isGround[i] = true;
        }

        // progressive densify: finer cells, accept if close to current ground surface & mild slope
        double[] densifyCells = [seedCell * 0.55, Math.Max(1.2, cellSize), Math.Max(0.8, cellSize * 0.6)];
        double[] maxDist = [0.55, 0.35, 0.22];
        double[] maxSlope = [0.45, 0.35, 0.28];

        for (int pass = 0; pass < densifyCells.Length; pass++)
        {
            ct.ThrowIfCancellationRequested();
            var gDem = BuildMaskedMinZDem(cloud, isGround, densifyCells[pass]);
            SoftenDem(gDem, iterations: 1);
            for (int i = 0; i < cloud.Count; i++)
            {
                if (isGround[i]) continue;
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                if (!TrySampleDem(gDem, x, y, out double gz)) continue;
                double dz = z - gz;
                if (dz < -0.4 || dz > maxDist[pass]) continue;
                // slope via neighbour cells
                if (!TryLocalSlope(gDem, x, y, out double slope) || slope > maxSlope[pass]) continue;
                isGround[i] = true;
            }
        }

        var groundDem = BuildMaskedMinZDem(cloud, isGround, Math.Max(1.0, cellSize));
        float medI = MedianIntensity(cloud);
        AssignHagStrataFromGroundMask(cloud, isGround, groundDem, medI, ct);
        MorphologicalCleanup(cloud, cellSize);
        return Finish(cloud, existing, "PTD* densify + HAG + intensywność");
    }

    /// <summary>
    /// Eigen*: PCA neighborhood features (planarity/scattering) + HAG for ASPRS classes.
    /// Inspiration: Weinmann / Hackel geometric feature pipelines — not a 1:1 port.
    /// </summary>
    private static Result ClassifyEigenGeometric(
        PointCloudBuffer cloud, double cellSize, CancellationToken ct,
        IProgress<PointCloudJobProgress>? job = null)
    {
        byte[]? existing = Snapshot(cloud);
        PointCloudProgress.Report(job, "Eigen*: DEM + PCA…", 0.10, "cls");
        // DEM jak Hybrid★ (ciaśniejsza siatka + soften) — lepszy localExtent fasad
        var dem = BuildMinZDem(cloud, Math.Max(0.5, Math.Min(1.0, cellSize)));
        SoftenDem(dem, iterations: 2);
        var maxDem = BuildMaxZDem(cloud, Math.Max(1.0, cellSize));
        float medI = MedianIntensity(cloud);
        var eigen = ComputeEigenFeatures(cloud, neighborCell: Math.Max(1.0, cellSize * 0.75), ct);
        PointCloudProgress.Report(job, "Eigen*: reguły urban…", 0.40, "cls");

        Parallel.For(0, cloud.Count, ComputeResourceBudget.ParallelOptions(ct), i =>
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz))
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                return;
            }
            double hag = z - gz;
            float plan = eigen.Planarity[i];
            float scat = eigen.Scattering[i];
            float lin = eigen.Linearity[i];
            float inten = cloud.Intensity[i];
            double localExtent = hag;
            if (TrySampleDem(maxDem, x, y, out double mz))
                localExtent = Math.Max(0, mz - gz);

            // Przewody: tylko bardzo cienkie + niski localExtent (nie krawędź fasady / konary)
            if (lin > 0.88f && plan < 0.08f && scat < 0.06f
                && hag is > 6 and < 40 && localExtent < 2.5)
                cloud.Classification[i] = AsprsClassification.WireConductor;
            else
                cloud.Classification[i] = DecideUrbanClass(hag, inten, medI, plan, lin, scat, localExtent);
        });

        PointCloudProgress.Report(job, "Eigen*: refine pojazd/płot…", 0.82, "cls");
        RefineUrbanClasses(cloud, dem, cellSize, medI, ct);
        ReclaimFenceFromMisclass(cloud, dem, medI, ct);
        ReclaimVehiclesFromVegetation(cloud, dem, cellSize, medI, ct);
        MorphologicalCleanup(cloud, cellSize);
        ReclaimUrbanObjects(cloud, dem, ct);
        return Finish(cloud, existing, "Eigen* PCA + HAG urban");
    }

    private static Result ClassifyHeightStrata(PointCloudBuffer cloud, double cellSize, CancellationToken ct)
    {
        byte[]? existing = Snapshot(cloud);
        var dem = BuildMinZDem(cloud, cellSize);
#if GEOAPP_GPU_DX12
        if (TryGpuHeightStrata(cloud, dem, ct))
            return Finish(cloud, existing, "Warstwy wysokości (HAG, DX12 GPU)");
#endif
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

#if GEOAPP_GPU_DX12
    private static bool TryGpuHeightStrata(PointCloudBuffer cloud, DemGrid dem, CancellationToken ct)
    {
        // Uproszczone progi HAG na GPU (ground / low / mid / high); noise/building dopieszczane CPU-fallbackem w Hybrid.
        float[] demF = new float[dem.MinZ.Length];
        for (int i = 0; i < dem.MinZ.Length; i++)
            demF[i] = dem.Has[i] && double.IsFinite(dem.MinZ[i]) ? (float)dem.MinZ[i] : 1e30f;
        var outCls = new byte[cloud.Count];
        if (!Gpu.PointCloudGpuDx12.TryClassifyHeightAboveGround(
                cloud, dem.OriginX, dem.OriginY, dem.Cell, dem.W, dem.H, demF,
                groundMax: 0.4f, lowVegMax: 1.5f, midVegMax: 5f, outCls, ct))
            return false;
        for (int i = 0; i < cloud.Count; i++)
        {
            byte c = outCls[i];
            cloud.Classification[i] = c switch
            {
                2 => AsprsClassification.Ground,
                3 => AsprsClassification.LowVegetation,
                4 => AsprsClassification.MediumVegetation,
                5 => AsprsClassification.HighVegetation,
                _ => AsprsClassification.Unclassified
            };
        }
        return true;
    }
#endif

    private static Result ClassifyIntensityHeight(PointCloudBuffer cloud, double cellSize, CancellationToken ct)
    {
        byte[]? existing = Snapshot(cloud);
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

    private static Result ClassifyWithModel(
        PointCloudBuffer cloud, ClassificationModel model, double cellSize, CancellationToken ct,
        IProgress<PointCloudJobProgress>? job = null)
    {
        byte[]? existing = Snapshot(cloud);
        PointCloudProgress.Report(job, $"Model „{model.Name}”: DEM…", 0.05, "cls");
        var dem = BuildMinZDem(cloud, cellSize);
        float medI = MedianIntensity(cloud);
        float[]? plan = null, lin = null, scat = null;
        if (model.UsesGeometricFeatures)
        {
            PointCloudProgress.Report(job, $"Model „{model.Name}”: PCA…", 0.15, "cls");
            var eigen = ComputeEigenFeatures(cloud, Math.Max(1.0, cellSize * 0.75), ct);
            plan = eigen.Planarity;
            lin = eigen.Linearity;
            scat = eigen.Scattering;
        }
        int n = cloud.Count;
        int reportEvery = Math.Max(1, n / 40);
        // Specjalista drzew: surowszy próg (bundled 0.25 przepełnia zieleń na real TLS/MLS).
        double? thrOverride = null;
        if (model.IsSpecialist
            && model.SpecialistPositiveClass == AsprsClassification.HighVegetation)
            thrOverride = Math.Max(model.DecisionThreshold, 0.55);

        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            TrySampleDem(dem, x, y, out double gz);
            double hag = z - gz;
            var feat = ClassificationFeatures.FromPoint(
                hag, cloud.Intensity[i], medI, z,
                plan?[i] ?? 0.33f, lin?[i] ?? 0.33f, scat?[i] ?? 0.33f);
            if (thrOverride is double thr)
            {
                cloud.Classification[i] = model.PositiveScore(feat) >= thr
                    ? model.SpecialistPositiveClass!.Value
                    : model.SpecialistRestClass;
            }
            else
                cloud.Classification[i] = model.Predict(feat);

            if (job is not null && (i % reportEvery == 0 || i == n - 1))
                PointCloudProgress.Report(job, $"Model: punkt {i + 1:N0}/{n:N0}…",
                    0.20 + 0.70 * ((i + 1) / (double)n), "cls");
        }

        // Multi-class RF: odzysk pojazdów z zieleni (politechnika / smoke-user-rf).
        if (!model.IsSpecialist)
        {
            PointCloudProgress.Report(job, "Model: reclaim pojazd↔roślinność…", 0.92, "cls");
            ReclaimVehiclesFromVegetation(cloud, dem, cellSize, medI, ct);
        }
        // Trees specialist / HighVegetation positive: geometry scrub → tylko drzewa
        if (model.IsSpecialist && model.SpecialistPositiveClass == AsprsClassification.HighVegetation)
        {
            PointCloudProgress.Report(job, "Model: scrub tylko-drzewa…", 0.94, "cls");
            ScrubNonTreesToUnclassified(cloud, dem, plan, lin, scat, medI, ct);
        }

        string featNote = model.UsesGeometricFeatures ? " + PCA" : "";
        string thrNote = thrOverride is double t ? $" thr≥{t:F2}" : "";
        return Finish(cloud, existing, $"Model: {model.Name}{featNote}{thrNote}");
    }

    /// <summary>
    /// Tylko drzewa (ASPRS 5): one-class specialist + bramka geometryczna.
    /// Wszystko inne → Unclassified (bez Low/Medium Vegetation).
    /// </summary>
    private static Result ClassifyTreesOnly(
        PointCloudBuffer cloud,
        ClassificationModel? model,
        IReadOnlyList<ClassificationModel>? specialists,
        double cellSize,
        CancellationToken ct,
        IProgress<PointCloudJobProgress>? job = null)
    {
        ClassificationModel? trees = null;
        try { trees = ResolveTreesSpecialist(model, specialists); }
        catch (InvalidOperationException) { /* geometry fallback below */ }

        PointCloudProgress.Report(job, "Tylko drzewa: inferencja…", 0.05, "cls");
        double agree = 0;
        string source = "geometria Hybrid";
        if (trees is not null)
        {
            double oldThr = trees.DecisionThreshold;
            trees.DecisionThreshold = Math.Max(oldThr, 0.55);
            try
            {
                var r = ClassifyWithModel(cloud, trees, cellSize, ct, job);
                agree = r.AgreementWithExisting;
                source = trees.Name;
            }
            finally
            {
                trees.DecisionThreshold = oldThr;
            }
        }

        int treeGuess = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] is AsprsClassification.HighVegetation or AsprsClassification.Tree)
                treeGuess++;
            else
                cloud.Classification[i] = AsprsClassification.Unclassified;
        }

        // Specjalista z syntetycznego GT bywa pusty albo zalewa fasady na prawdziwym MLS.
        if (treeGuess < Math.Max(40, cloud.Count / 400) || treeGuess > cloud.Count * 0.28)
        {
            PointCloudProgress.Report(job, "Tylko drzewa: fallback Hybrid + klastry…", 0.55, "cls");
            ClassifyGeoAppHybrid(cloud, cellSize, 1.0, 2.0, ct, job);
            source += " + Hybrid";
        }

        var dem = BuildMinZDem(cloud, Math.Max(0.5, cellSize));
        float medI = MedianIntensity(cloud);
        var eigen = ComputeEigenFeatures(cloud, neighborCell: Math.Max(1.0, cellSize * 0.75), ct);
        ScrubNonTreesToUnclassified(cloud, dem, eigen.Planarity, eigen.Linearity, eigen.Scattering, medI, ct);
        FilterSingleClassClusters(cloud, AsprsClassification.HighVegetation, ClusterKind.Tree, ct);
        KeepOnlyClass(cloud, AsprsClassification.HighVegetation);

        var counts = CountClasses(cloud);
        int treeN = counts.GetValueOrDefault(AsprsClassification.HighVegetation);
        return new Result
        {
            Counts = counts,
            GroundFraction = 0,
            AgreementWithExisting = agree,
            Summary = $"Tylko drzewa: Tree={treeN:N0}/{cloud.Count:N0} (reszta Unclassified) · {source}"
        };
    }

    private static ClassificationModel ResolveTreesSpecialist(
        ClassificationModel? model, IReadOnlyList<ClassificationModel>? specialists)
    {
        if (model is { IsSpecialist: true }
            && model.SpecialistPositiveClass == AsprsClassification.HighVegetation)
            return model;
        // Multi-class user model with HighVegetation support also OK for TreesOnly.
        if (model is not null && model.IsSpecialist == false
            && model.PerClassF1.ContainsKey(AsprsClassification.HighVegetation.ToString()))
            return model;
        if (specialists is not null)
        {
            foreach (var s in specialists)
            {
                if (s.IsSpecialist && s.SpecialistPositiveClass == AsprsClassification.HighVegetation)
                    return s;
            }
        }

        // Prefer locally trained trees-only from user library (self-hosted GT).
        try
        {
            string userTrees = UserClassificationModelLibrary.PathForId("trees-only-v1");
            if (File.Exists(userTrees))
                return ClassificationModel.LoadAsync(userTrees).GetAwaiter().GetResult();
        }
        catch
        {
            /* fall through to bundled */
        }

        string pack = SpecialistClassification.ResolveBundledPackDir();
        string path = Path.Combine(pack, "geoapp-spec-trees-v1.geoapp-cls.json");
        if (File.Exists(path))
            return ClassificationModel.LoadAsync(path).GetAwaiter().GetResult();
        throw new InvalidOperationException(
            "Brak specjalisty drzew — wczytaj geoapp-spec-trees-v1, trees-only-v1 z biblioteki, albo --tree-only-train.");
    }

    /// <summary>
    /// Tylko pojazdy (ASPRS 19): one-class specialist + maska HAG/zwartość.
    /// Wszystko inne → Unclassified.
    /// </summary>
    private static Result ClassifyVehiclesOnly(
        PointCloudBuffer cloud,
        ClassificationModel? model,
        IReadOnlyList<ClassificationModel>? specialists,
        double cellSize,
        CancellationToken ct,
        IProgress<PointCloudJobProgress>? job = null)
    {
        ClassificationModel? cars = null;
        try { cars = ResolveVehiclesSpecialist(model, specialists); }
        catch (InvalidOperationException) { /* geometry fallback */ }

        PointCloudProgress.Report(job, "Tylko pojazdy: inferencja…", 0.05, "cls");
        double agree = 0;
        string source = "geometria Hybrid";
        byte[]? rfMask = null;
        if (cars is not null)
        {
            double oldThr = cars.DecisionThreshold;
            cars.DecisionThreshold = Math.Max(oldThr, 0.55);
            try
            {
                var r = ClassifyWithModel(cloud, cars, cellSize, ct, job);
                agree = r.AgreementWithExisting;
                ApplyVehicleOnlyMask(cloud, cellSize, ct);
                rfMask = (byte[])cloud.Classification.Clone();
                source = cars.Name;
            }
            finally
            {
                cars.DecisionThreshold = oldThr;
            }
        }

        ClassifyGeoAppHybrid(cloud, cellSize, 1.0, 2.0, ct, job);
        if (rfMask is not null)
        {
            for (int i = 0; i < cloud.Count; i++)
            {
                if (rfMask[i] == AsprsClassification.Vehicle)
                    cloud.Classification[i] = AsprsClassification.Vehicle;
            }
        }
        var demGrow = BuildMinZDem(cloud, Math.Max(0.5, cellSize));
        GrowVehiclesFromNeighbors(cloud, demGrow, ct);
        SplitLongVehicleRows(cloud, ct);
        FilterSingleClassClusters(cloud, AsprsClassification.Vehicle, ClusterKind.Vehicle, ct, cell: 0.40);
        KeepOnlyClass(cloud, AsprsClassification.Vehicle);

        var counts = CountClasses(cloud);
        int carN = counts.GetValueOrDefault(AsprsClassification.Vehicle);
        return new Result
        {
            Counts = counts,
            GroundFraction = 0,
            AgreementWithExisting = agree,
            Summary = $"Tylko pojazdy: Vehicle={carN:N0}/{cloud.Count:N0} (reszta Unclassified) · {source} + klastry"
        };
    }

    /// <summary>
    /// Zostawia wyłącznie Vehicle o geometrii samochodu; reszta → Unclassified.
    /// </summary>
    public static int ApplyVehicleOnlyMask(
        PointCloudBuffer cloud,
        double cellSizeMeters = 2.0,
        CancellationToken ct = default)
    {
        if (!cloud.HasClassification) return 0;
        var dem = BuildMinZDem(cloud, Math.Max(0.5, cellSizeMeters));
        var maxDem = BuildMaxZDem(cloud, Math.Max(1.0, cellSizeMeters));
        var eigen = ComputeEigenFeatures(cloud, neighborCell: Math.Max(1.0, cellSizeMeters * 0.75), ct);
        int kept = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (cloud.Classification[i] != AsprsClassification.Vehicle)
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }

            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz))
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            double hag = z - gz;
            float plan = eigen.Planarity[i];
            float lin = eigen.Linearity[i];
            float scat = eigen.Scattering[i];
            double localExtent = 0;
            if (TrySampleDem(maxDem, x, y, out double mz))
                localExtent = Math.Max(0, mz - gz);

            bool carLike =
                hag is >= 0.35 and <= 2.55
                && plan >= 0.12f
                && scat <= 0.42f
                && lin <= 0.55f
                && localExtent is >= 0.45 and <= 3.2;
            bool facadeOrFence = localExtent > 3.5 || (lin >= 0.50f && plan < 0.22f) || hag > 2.55;
            if (!carLike || facadeOrFence)
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            cloud.Classification[i] = AsprsClassification.Vehicle;
            kept++;
        }
        return kept;
    }

    private static ClassificationModel ResolveVehiclesSpecialist(
        ClassificationModel? model, IReadOnlyList<ClassificationModel>? specialists)
    {
        if (model is { IsSpecialist: true }
            && model.SpecialistPositiveClass == AsprsClassification.Vehicle)
            return model;
        // Multi-class / CAR RF (0 vs 19) — promote as vehicle specialist if needed
        if (model is not null && !model.IsSpecialist)
        {
            model.SpecialistPositiveClass ??= AsprsClassification.Vehicle;
            model.SpecialistRestClass = AsprsClassification.Unclassified;
            if (model.DecisionThreshold <= 0) model.DecisionThreshold = 0.5;
            return model;
        }
        if (specialists is not null)
        {
            foreach (var s in specialists)
            {
                if (s.IsSpecialist && s.SpecialistPositiveClass == AsprsClassification.Vehicle)
                    return s;
            }
        }

        try
        {
            string userCars = UserClassificationModelLibrary.PathForId("vehicles-only-v1");
            if (File.Exists(userCars))
                return ClassificationModel.LoadAsync(userCars).GetAwaiter().GetResult();
            // Legacy overnight CAR models
            foreach (var id in new[] { "politechnika-car-v2", "politechnika-car-overnight", "politechnika-car" })
            {
                string p = UserClassificationModelLibrary.PathForId(id);
                if (!File.Exists(p)) continue;
                var m = ClassificationModel.LoadAsync(p).GetAwaiter().GetResult();
                m.SpecialistPositiveClass ??= AsprsClassification.Vehicle;
                m.SpecialistRestClass = AsprsClassification.Unclassified;
                return m;
            }
        }
        catch
        {
            /* fall through */
        }

        string pack = SpecialistClassification.ResolveBundledPackDir();
        string path = Path.Combine(pack, "geoapp-spec-vehicle-v1.geoapp-cls.json");
        if (File.Exists(path))
            return ClassificationModel.LoadAsync(path).GetAwaiter().GetResult();
        throw new InvalidOperationException(
            "Brak specjalisty pojazdów — wczytaj geoapp-spec-vehicle-v1, vehicles-only-v1, albo --vehicle-only-train.");
    }

    /// <summary>
    /// Po one-class drzew: odrzuć fasady/auta/niską zieleń fałszywie oznaczone jako Tree.
    /// </summary>
    private static void ScrubNonTreesToUnclassified(
        PointCloudBuffer cloud,
        DemGrid dem,
        float[]? plan, float[]? lin, float[]? scat,
        float medI,
        CancellationToken ct)
    {
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (cloud.Classification[i] != AsprsClassification.HighVegetation) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (!TrySampleDem(dem, x, y, out double gz))
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            double hag = z - gz;
            float p = plan?[i] ?? 0.33f;
            float s = scat?[i] ?? 0.33f;
            float l = lin?[i] ?? 0.33f;
            float inten = cloud.Intensity[i];

            // Za nisko / za wysoko jak na dachu płaskim bez korony
            if (hag < 1.35)
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            // Fasada: wysoka planarity + niski scattering
            if (p >= 0.55f && s <= 0.16f && inten >= medI * 0.70f)
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            // Pojazd-like w niskim paśmie
            if (hag <= 2.4 && p is >= 0.22f and <= 0.70f && s <= 0.28f && l < 0.45f
                && inten >= medI * 0.55f)
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            // Drzewo: rozproszona korona lub pień (umiarkowany lin + HAG)
            bool crown = s >= 0.16f || (p < 0.42f && hag >= 2.0);
            bool trunk = l >= 0.35f && p < 0.35f && hag >= 1.5;
            if (!crown && !trunk)
                cloud.Classification[i] = AsprsClassification.Unclassified;
        }
    }

    // ── shared helpers ──────────────────────────────────────────────────────

    private static byte[]? Snapshot(PointCloudBuffer cloud) =>
        cloud.HasClassification ? (byte[])cloud.Classification.Clone() : null;

    private static void AssignHagStrataFromGroundMask(
        PointCloudBuffer cloud, bool[] isGround, DemGrid groundDem, float medI, CancellationToken ct)
    {
        for (int i = 0; i < cloud.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            float inten = cloud.Intensity[i];

            if (isGround[i])
            {
                if (inten >= medI * 1.18f)
                    cloud.Classification[i] = AsprsClassification.RoadSurface;
                else if (inten >= medI * 0.92f)
                    cloud.Classification[i] = AsprsClassification.Sidewalk;
                else
                    cloud.Classification[i] = AsprsClassification.Ground;
                continue;
            }

            if (!TrySampleDem(groundDem, x, y, out double gz))
            {
                cloud.Classification[i] = AsprsClassification.Unclassified;
                continue;
            }
            double hag = z - gz;
            if (hag < -0.35)
                cloud.Classification[i] = AsprsClassification.LowPointNoise;
            else if (hag is > 0.45 and <= 2.2 && inten >= medI * 0.7f)
                cloud.Classification[i] = AsprsClassification.Vehicle;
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

    public sealed class EigenFeatureSet
    {
        public required float[] Planarity;
        public required float[] Linearity;
        public required float[] Scattering;
    }

    /// <summary>Publiczny dostęp do cech PCA (trening modelu użytkownika).</summary>
    public static EigenFeatureSet ComputeEigenFeaturesPublic(
        PointCloudBuffer cloud, double neighborCell, CancellationToken ct = default) =>
        ComputeEigenFeatures(cloud, neighborCell, ct);

    private static DemGrid BuildMaxZDem(PointCloudBuffer cloud, double cell)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        while (w * h > 4_000_000)
        {
            cell *= 1.5;
            w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
            h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        }
        var maxZ = new double[w * h];
        var has = new bool[w * h];
        Array.Fill(maxZ, double.NegativeInfinity);
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (z > maxZ[idx]) { maxZ[idx] = z; has[idx] = true; }
        }
        // holes: leave as-is (TrySampleDem requires Has)
        return new DemGrid { OriginX = b.MinX, OriginY = b.MinY, Cell = cell, W = w, H = h, MinZ = maxZ, Has = has };
    }

    private static DemGrid BuildMinZDem(PointCloudBuffer cloud, double cell)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        while (w * h > 4_000_000)
        {
            cell *= 1.5;
            w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
            h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        }
        var minZ = new double[w * h];
        var has = new bool[w * h];
        Array.Fill(minZ, double.PositiveInfinity);
        int n = cloud.Count;
        if (n >= 20_000)
        {
            // Thread-local DEM → merge mins (cykl klasyfikacji: szybszy BuildMinZDem).
            var locals = new ConcurrentBag<(double[] minZ, bool[] has)>();
            Parallel.For(0, n, ComputeResourceBudget.ParallelOptions(), () =>
            {
                var lz = new double[w * h];
                Array.Fill(lz, double.PositiveInfinity);
                return (minZ: lz, has: new bool[w * h]);
            }, (i, _, local) =>
            {
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                int ix = (int)((x - b.MinX) / cell);
                int iy = (int)((y - b.MinY) / cell);
                if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) return local;
                int idx = iy * w + ix;
                if (z < local.minZ[idx]) { local.minZ[idx] = z; local.has[idx] = true; }
                return local;
            }, local => locals.Add(local));

            foreach (var local in locals)
            {
                for (int idx = 0; idx < minZ.Length; idx++)
                {
                    if (!local.has[idx]) continue;
                    if (local.minZ[idx] < minZ[idx])
                    {
                        minZ[idx] = local.minZ[idx];
                        has[idx] = true;
                    }
                }
            }
        }
        else
        {
            for (int i = 0; i < n; i++)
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
        }
        FillDemHoles(minZ, has, w, h, passes: 2);
        return new DemGrid { OriginX = b.MinX, OriginY = b.MinY, Cell = cell, W = w, H = h, MinZ = minZ, Has = has };
    }

    private static DemGrid BuildMaskedMinZDem(PointCloudBuffer cloud, bool[] mask, double cell)
    {
        var b = cloud.Bounds;
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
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
            if (!mask[i]) continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            int ix = (int)((x - b.MinX) / cell);
            int iy = (int)((y - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (z < minZ[idx]) { minZ[idx] = z; has[idx] = true; }
        }
        FillDemHoles(minZ, has, w, h, passes: 3);
        return new DemGrid { OriginX = b.MinX, OriginY = b.MinY, Cell = cell, W = w, H = h, MinZ = minZ, Has = has };
    }

    private static void FillDemHoles(double[] minZ, bool[] has, int w, int h, int passes)
    {
        for (int pass = 0; pass < passes; pass++)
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
                double mean = n > 0 ? sum / n : src[idx];
                dst[idx] = Math.Min(src[idx], 0.65 * src[idx] + 0.35 * mean);
            }
            Array.Copy(dst, src, src.Length);
        }
    }

    /// <summary>Morphological opening = erosion (min) then dilation (max) with square window radius <paramref name="radiusCells"/>.</summary>
    private static void MorphologicalOpen(double[] surface, bool[] has, int w, int h, int radiusCells)
    {
        radiusCells = Math.Clamp(radiusCells, 1, 20);
        var eroded = new double[surface.Length];
        var opened = new double[surface.Length];
        Array.Fill(eroded, double.PositiveInfinity);
        Array.Fill(opened, double.NegativeInfinity);

        for (int iy = 0; iy < h; iy++)
        for (int ix = 0; ix < w; ix++)
        {
            int idx = iy * w + ix;
            if (!has[idx]) { eroded[idx] = surface[idx]; continue; }
            double minV = double.PositiveInfinity;
            for (int dy = -radiusCells; dy <= radiusCells; dy++)
            for (int dx = -radiusCells; dx <= radiusCells; dx++)
            {
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                int nidx = ny * w + nx;
                if (!has[nidx]) continue;
                if (surface[nidx] < minV) minV = surface[nidx];
            }
            eroded[idx] = double.IsInfinity(minV) ? surface[idx] : minV;
        }

        for (int iy = 0; iy < h; iy++)
        for (int ix = 0; ix < w; ix++)
        {
            int idx = iy * w + ix;
            if (!has[idx]) { opened[idx] = surface[idx]; continue; }
            double maxV = double.NegativeInfinity;
            for (int dy = -radiusCells; dy <= radiusCells; dy++)
            for (int dx = -radiusCells; dx <= radiusCells; dx++)
            {
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                int nidx = ny * w + nx;
                if (!has[nidx]) continue;
                if (eroded[nidx] > maxV) maxV = eroded[nidx];
            }
            opened[idx] = double.IsNegativeInfinity(maxV) ? surface[idx] : maxV;
        }

        Array.Copy(opened, surface, surface.Length);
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

    private static bool TrySampleSurface(DemGrid dem, double[] surface, double x, double y, out double z)
    {
        int ix = (int)((x - dem.OriginX) / dem.Cell);
        int iy = (int)((y - dem.OriginY) / dem.Cell);
        if ((uint)ix >= (uint)dem.W || (uint)iy >= (uint)dem.H || !dem.Has[iy * dem.W + ix])
        {
            z = 0;
            return false;
        }
        z = surface[iy * dem.W + ix];
        return true;
    }

    private static bool TryLocalSlope(DemGrid dem, double x, double y, out double slope)
    {
        int ix = (int)((x - dem.OriginX) / dem.Cell);
        int iy = (int)((y - dem.OriginY) / dem.Cell);
        slope = 0;
        if ((uint)ix >= (uint)dem.W || (uint)iy >= (uint)dem.H || !dem.Has[iy * dem.W + ix])
            return false;
        double z0 = dem.MinZ[iy * dem.W + ix];
        double maxS = 0;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0) continue;
            int nx = ix + dx, ny = iy + dy;
            if ((uint)nx >= (uint)dem.W || (uint)ny >= (uint)dem.H || !dem.Has[ny * dem.W + nx]) continue;
            double dist = Math.Sqrt(dx * dx + dy * dy) * dem.Cell;
            if (dist < 1e-6) continue;
            double s = Math.Abs(dem.MinZ[ny * dem.W + nx] - z0) / dist;
            if (s > maxS) maxS = s;
        }
        slope = maxS;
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

    /// <summary>
    /// Voxel-hash neighbourhood PCA: planarity / linearity / scattering.
    /// Subsamples dense clouds for speed; features broadcast to all points in voxel.
    /// </summary>
    private static EigenFeatureSet ComputeEigenFeatures(PointCloudBuffer cloud, double neighborCell, CancellationToken ct)
    {
        int n = cloud.Count;
        var planarity = new float[n];
        var linearity = new float[n];
        var scattering = new float[n];
        Array.Fill(planarity, 0.33f);
        Array.Fill(linearity, 0.33f);
        Array.Fill(scattering, 0.33f);
        if (n < 20) return new EigenFeatureSet { Planarity = planarity, Linearity = linearity, Scattering = scattering };

        var b = cloud.Bounds;
        if (b.IsValid
            && GeoAppKernelsNative.TryEigenFeatures(
                cloud.X, cloud.Y, cloud.Z, cloud.OriginX, cloud.OriginY, cloud.OriginZ, n,
                b.MinX, b.MinY, b.MaxX, b.MaxY, neighborCell,
                planarity, linearity, scattering))
        {
            ct.ThrowIfCancellationRequested();
            return new EigenFeatureSet { Planarity = planarity, Linearity = linearity, Scattering = scattering };
        }

        double cell = Math.Max(0.75, neighborCell);
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        while (w * h > 2_500_000)
        {
            cell *= 1.4;
            w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
            h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        }

        // bucket point indices (cap per cell for speed)
        const int cap = 48;
        var buckets = new List<int>[w * h];
        int stride = Math.Max(1, n / 400_000); // subsample into buckets on huge clouds
        for (int i = 0; i < n; i += stride)
        {
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            buckets[idx] ??= new List<int>(cap);
            if (buckets[idx].Count < cap)
                buckets[idx].Add(i);
        }

        // per-cell eigen, then assign to all points in cell
        var cellPlan = new float[w * h];
        var cellLin = new float[w * h];
        var cellScat = new float[w * h];
        Array.Fill(cellPlan, 0.33f);
        Array.Fill(cellLin, 0.33f);
        Array.Fill(cellScat, 0.33f);

        var nbr = new List<int>(cap * 9);
        for (int iy = 0; iy < h; iy++)
        {
            ct.ThrowIfCancellationRequested();
            for (int ix = 0; ix < w; ix++)
            {
                int cidx = iy * w + ix;
                nbr.Clear();
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = ix + dx, ny = iy + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    var buck = buckets[ny * w + nx];
                    if (buck is null) continue;
                    nbr.AddRange(buck);
                }
                if (nbr.Count < 8) continue;

                // mean
                double mx = 0, my = 0, mz = 0;
                int k = nbr.Count;
                for (int t = 0; t < k; t++)
                {
                    int pi = nbr[t];
                    mx += cloud.X[pi];
                    my += cloud.Y[pi];
                    mz += cloud.Z[pi];
                }
                mx /= k; my /= k; mz /= k;

                // covariance (symmetric 3×3)
                double cxx = 0, cxy = 0, cxz = 0, cyy = 0, cyz = 0, czz = 0;
                for (int t = 0; t < k; t++)
                {
                    int pi = nbr[t];
                    double dxv = cloud.X[pi] - mx;
                    double dyv = cloud.Y[pi] - my;
                    double dzv = cloud.Z[pi] - mz;
                    cxx += dxv * dxv;
                    cxy += dxv * dyv;
                    cxz += dxv * dzv;
                    cyy += dyv * dyv;
                    cyz += dyv * dzv;
                    czz += dzv * dzv;
                }
                double inv = 1.0 / k;
                cxx *= inv; cxy *= inv; cxz *= inv; cyy *= inv; cyz *= inv; czz *= inv;

                if (!TryEigenvalues3x3(cxx, cxy, cxz, cyy, cyz, czz, out double l0, out double l1, out double l2))
                    continue;

                double sum = l0 + l1 + l2;
                if (sum < 1e-12) continue;
                // λ0 ≤ λ1 ≤ λ2
                cellPlan[cidx] = (float)((l1 - l0) / sum);
                cellLin[cidx] = (float)((l2 - l1) / sum);
                cellScat[cidx] = (float)(l0 / sum);
            }
        }

        for (int i = 0; i < n; i++)
        {
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int cidx = iy * w + ix;
            planarity[i] = cellPlan[cidx];
            linearity[i] = cellLin[cidx];
            scattering[i] = cellScat[cidx];
        }

        return new EigenFeatureSet { Planarity = planarity, Linearity = linearity, Scattering = scattering };
    }

    /// <summary>Analytical eigenvalues of symmetric 3×3 (ascending). Returns false if degenerate.</summary>
    private static bool TryEigenvalues3x3(
        double a00, double a01, double a02,
        double a11, double a12, double a22,
        out double l0, out double l1, out double l2)
    {
        // Characteristic polynomial of symmetric 3×3 — Cardano / trigonometric form
        double p1 = a01 * a01 + a02 * a02 + a12 * a12;
        if (p1 < 1e-18)
        {
            l0 = a00; l1 = a11; l2 = a22;
            Sort3(ref l0, ref l1, ref l2);
            return true;
        }

        double q = (a00 + a11 + a22) / 3.0;
        double a00q = a00 - q, a11q = a11 - q, a22q = a22 - q;
        double p2 = a00q * a00q + a11q * a11q + a22q * a22q + 2.0 * p1;
        double p = Math.Sqrt(p2 / 6.0);
        if (p < 1e-15)
        {
            l0 = l1 = l2 = q;
            return true;
        }

        double invP = 1.0 / p;
        // det(B) where B = (A - qI) / p
        double b00 = a00q * invP, b11 = a11q * invP, b22 = a22q * invP;
        double b01 = a01 * invP, b02 = a02 * invP, b12 = a12 * invP;
        double r = 0.5 * (b00 * (b11 * b22 - b12 * b12)
                          - b01 * (b01 * b22 - b12 * b02)
                          + b02 * (b01 * b12 - b11 * b02));
        r = Math.Clamp(r, -1.0, 1.0);
        double phi = Math.Acos(r) / 3.0;
        // eigenvalues of A
        l2 = q + 2.0 * p * Math.Cos(phi);
        l0 = q + 2.0 * p * Math.Cos(phi + 2.0 * Math.PI / 3.0);
        l1 = 3.0 * q - l2 - l0;
        Sort3(ref l0, ref l1, ref l2);
        // numerical floor
        if (l0 < 0) l0 = 0;
        if (l1 < 0) l1 = 0;
        if (l2 < 0) l2 = 0;
        return true;
    }

    private static void Sort3(ref double a, ref double b, ref double c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
    }

    private static void MorphologicalCleanup(PointCloudBuffer cloud, double cellSize)
    {
        var b = cloud.Bounds;
        double cell = Math.Max(1.0, cellSize);
        int w = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / cell) + 1);
        int h = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / cell) + 1);
        if (w * h > 2_000_000) return;
        var build = new int[w * h];
        var veg = new int[w * h];
        var vehicle = new int[w * h];
        var fence = new int[w * h];
        var road = new int[w * h];
        var sidewalk = new int[w * h];
        var ground = new int[w * h];
        for (int i = 0; i < cloud.Count; i++)
        {
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            byte c = cloud.Classification[i];
            if (c == AsprsClassification.Building) build[idx]++;
            else if (c == AsprsClassification.Vehicle) vehicle[idx]++;
            else if (c == AsprsClassification.Fence) fence[idx]++;
            else if (c == AsprsClassification.RoadSurface) road[idx]++;
            else if (c == AsprsClassification.Sidewalk) sidewalk[idx]++;
            else if (c == AsprsClassification.Ground) ground[idx]++;
            else if (c is AsprsClassification.LowVegetation or AsprsClassification.MediumVegetation or AsprsClassification.HighVegetation)
                veg[idx]++;
        }

        bool NearRoad(int ix, int iy)
        {
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = ix + dx, ny = iy + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                if (road[ny * w + nx] > 0) return true;
            }
            return false;
        }

        for (int i = 0; i < cloud.Count; i++)
        {
            byte c = cloud.Classification[i];
            int ix = (int)((cloud.OriginX + cloud.X[i] - b.MinX) / cell);
            int iy = (int)((cloud.OriginY + cloud.Y[i] - b.MinY) / cell);
            if ((uint)ix >= (uint)w || (uint)iy >= (uint)h) continue;
            int idx = iy * w + ix;
            if (c == AsprsClassification.Building && veg[idx] > build[idx] * 2)
                cloud.Classification[i] = AsprsClassification.HighVegetation;
            // pojedyncze punkty „pojazdu” w komórce budynku → budynek
            else if (c == AsprsClassification.Vehicle && vehicle[idx] < 3 && build[idx] > 8)
                cloud.Classification[i] = AsprsClassification.Building;
            // rzadki płot w środku fasady → budynek
            else if (c == AsprsClassification.Fence && fence[idx] < 3 && build[idx] > fence[idx] * 4)
                cloud.Classification[i] = AsprsClassification.Building;
            // chodnik daleko od drogi / zdominowany przez grunt → grunt
            else if (c == AsprsClassification.Sidewalk && !NearRoad(ix, iy) && ground[idx] + sidewalk[idx] > 0)
                cloud.Classification[i] = AsprsClassification.Ground;
            // izolowany chodnik w komórce z dominującym gruntem (bez drogi w sąsiedztwie)
            else if (c == AsprsClassification.Sidewalk && sidewalk[idx] < 4 && ground[idx] > sidewalk[idx] * 3
                     && !NearRoad(ix, iy))
                cloud.Classification[i] = AsprsClassification.Ground;
        }
    }

    /// <summary>
    /// Syntetyczna scena miejska z etykietami GT (grunt/droga/chodnik/pojazd/płot/roślinność/drzewa/budynek)
    /// — do treningu open-weights i pomiaru F1 bez dysku F:.
    /// </summary>
    public static PointCloudBuffer CreateUrbanLabeledScene(int seed = 42)
    {
        var cloud = new PointCloudBuffer { Name = "urban-gt", ScannerKind = ScannerKind.Mls };
        var rng = new Random(seed);
        cloud.EnableClassificationChannel();

        void Add(double x, double y, double z, float inten, byte cls)
        {
            cloud.AddWorldPoint(x, y, z, intensity: inten);
            cloud.Classification[cloud.Count - 1] = cls;
        }

        // Ground + road corridor + sidewalks
        for (int i = 0; i < 9000; i++)
        {
            double x = rng.NextDouble() * 80;
            double y = rng.NextDouble() * 40;
            bool onRoad = y is >= 14 and <= 22;
            bool onWalk = y is >= 12 and < 14 or > 22 and <= 24;
            float inten = onRoad ? 185 + (float)rng.NextDouble() * 40
                : onWalk ? 130 + (float)rng.NextDouble() * 35
                : 95 + (float)rng.NextDouble() * 35;
            byte cls = onRoad ? AsprsClassification.RoadSurface
                : onWalk ? AsprsClassification.Sidewalk
                : AsprsClassification.Ground;
            Add(x, y, rng.NextDouble() * 0.06, inten, cls);
        }

        // Buildings as planar façades + flat roofs (MLS-like), not filled volumes
        void AddBuilding(double x0, double y0, double w, double d, double h)
        {
            for (int i = 0; i < 2200; i++)
            {
                int face = i % 5;
                double x, y, z;
                if (face == 0) { x = x0 + rng.NextDouble() * w; y = y0; z = 0.4 + rng.NextDouble() * h; } // front
                else if (face == 1) { x = x0 + rng.NextDouble() * w; y = y0 + d; z = 0.4 + rng.NextDouble() * h; }
                else if (face == 2) { x = x0; y = y0 + rng.NextDouble() * d; z = 0.4 + rng.NextDouble() * h; }
                else if (face == 3) { x = x0 + w; y = y0 + rng.NextDouble() * d; z = 0.4 + rng.NextDouble() * h; }
                else { x = x0 + rng.NextDouble() * w; y = y0 + rng.NextDouble() * d; z = h + rng.NextDouble() * 0.15; } // roof
                Add(x, y, z, 145 + (float)rng.NextDouble() * 45, AsprsClassification.Building);
            }
        }
        AddBuilding(4, 1.5, 14, 9, 12);
        AddBuilding(58, 28, 14, 9, 11);

        // Vehicles (compact surface shells along road)
        double[] carX = [18, 34, 52];
        foreach (double cx in carX)
        {
            for (int i = 0; i < 900; i++)
            {
                double u = rng.NextDouble(), v = rng.NextDouble();
                double x = cx + u * 4.2;
                double y = 16.2 + v * 1.9;
                // roof + side shell (not solid fill)
                double z = (i % 3 == 0) ? 1.5 + rng.NextDouble() * 0.25 : 0.4 + rng.NextDouble() * 1.2;
                Add(x, y, z, 115 + (float)rng.NextDouble() * 45, AsprsClassification.Vehicle);
            }
        }

        // Pole — thin vertical shaft
        for (int i = 0; i < 420; i++)
        {
            double a = rng.NextDouble() * Math.PI * 2;
            double rad = 0.08 + rng.NextDouble() * 0.10;
            double x = 28 + Math.Cos(a) * rad;
            double y = 26 + Math.Sin(a) * rad;
            double z = 0.15 + rng.NextDouble() * 5.4;
            Add(x, y, z, 150 + (float)rng.NextDouble() * 40, AsprsClassification.Pole);
        }

        // Person — compact vertical blob, slight XY smear like a walking MLS return
        for (int i = 0; i < 280; i++)
        {
            double x = 41.2 + (rng.NextDouble() - 0.5) * 0.45;
            double y = 18.4 + (rng.NextDouble() - 0.5) * 0.38;
            double z = 0.08 + rng.NextDouble() * 1.72;
            Add(x, y, z, 70 + (float)rng.NextDouble() * 35, AsprsClassification.Person);
        }

        // Fence line — izolowany (daleko od drzew/budynków), cienki XY
        for (int i = 0; i < 1800; i++)
        {
            double x = 10 + rng.NextDouble() * 45;
            double y = 10.0 + (rng.NextDouble() - 0.5) * 0.08;
            double z = 0.45 + rng.NextDouble() * 1.4;
            Add(x, y, z, 95 + (float)rng.NextDouble() * 35, AsprsClassification.Fence);
        }

        // Low vegetation strip (oddalona od płotu)
        for (int i = 0; i < 3500; i++)
        {
            double x = 20 + rng.NextDouble() * 25;
            double y = 6 + rng.NextDouble() * 2.5;
            double z = 0.2 + rng.NextDouble() * 0.9;
            Add(x, y, z, 45 + (float)rng.NextDouble() * 40, AsprsClassification.LowVegetation);
        }

        // Trees (high vegetation crowns) — daleko od fasad
        for (int t = 0; t < 5; t++)
        {
            double tx = 15 + t * 11;
            double ty = 34 + rng.NextDouble() * 2;
            for (int i = 0; i < 700; i++)
            {
                double x = tx + (rng.NextDouble() - 0.5) * 3.5;
                double y = ty + (rng.NextDouble() - 0.5) * 3.5;
                double z = 2.8 + rng.NextDouble() * 9;
                Add(x, y, z, 28 + (float)rng.NextDouble() * 40, AsprsClassification.HighVegetation);
            }
        }

        return cloud;
    }
}
