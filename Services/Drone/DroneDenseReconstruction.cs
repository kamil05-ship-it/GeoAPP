using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;
using GeoAPP.Services.PublicationQa;
using SkiaSharp;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Produkty gęste z nalotu: dense MVS-lite → DSM / DTM / ortofoto.
/// Inspiracja dense reconstruction — własna implementacja C# (siatka + multi-view kolor).
/// </summary>
public static class DroneDenseReconstruction
{
    public static async Task<DroneDenseProductResult> BuildAsync(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DroneSparsePoint> sparse,
        IReadOnlyList<DronePhoto> photos,
        double? cellSizeMeters = null,
        DenseQualityTier quality = DenseQualityTier.Medium,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default,
        DroneOrthoDensityLevel orthoDensity = DroneOrthoDensityLevel.Rzeczywista)
    {
        return await Task.Run(
                () => Build(cameras, sparse, photos, cellSizeMeters, quality, progress, ct, orthoDensity), ct)
            .ConfigureAwait(false);
    }

    public static DroneDenseProductResult Build(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DroneSparsePoint> sparse,
        IReadOnlyList<DronePhoto> photos,
        double? cellSizeMeters = null,
        DenseQualityTier quality = DenseQualityTier.Medium,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default,
        DroneOrthoDensityLevel orthoDensity = DroneOrthoDensityLevel.Rzeczywista)
    {
        var settings = DenseQualitySettings.For(quality);
        var aligned = cameras.Where(c => c.Aligned).ToList();
        if (sparse.Count < 20 || aligned.Count < 2)
            return Fail("Dense wymaga sparse (≥20 pkt) i ≥2 wyrównanych kamer.");
        double coverage = cameras.Count == 0 ? 0 : aligned.Count / (double)cameras.Count;
        int weakCams = cameras.Count(c => !c.Aligned || c.MatchCount < 2);
        if (coverage < 0.6 || weakCams > cameras.Count / 2)
            return Fail($"Dense zablokowany: niezweryfikowane wyrównanie (kompletność {coverage:P0}, słabe kamery {weakCams}).");

        PointCloudProgress.Report(progress, $"Dense [{settings.Label}]: zakres…", 0.05, "dense");
        double minX = sparse.Min(p => p.X), maxX = sparse.Max(p => p.X);
        double minY = sparse.Min(p => p.Y), maxY = sparse.Max(p => p.Y);
        double minZ = sparse.Min(p => p.Z), maxZ = sparse.Max(p => p.Z);
        foreach (var c in aligned)
        {
            minX = Math.Min(minX, c.X); maxX = Math.Max(maxX, c.X);
            minY = Math.Min(minY, c.Y); maxY = Math.Max(maxY, c.Y);
        }
        // Ground footprint reaches past the camera track. Keep the grid on what the photos see.
        var groundSamples = sparse.Where(p => p.TrackLength >= 2).Select(p => p.Z).OrderBy(z => z).ToList();
        double groundZ = groundSamples.Count == 0 ? 0 : groundSamples[groundSamples.Count / 2];
        var photoByIdForExtent = photos
            .Where(p => !string.IsNullOrWhiteSpace(p.Id))
            .GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.First());
        foreach (var c in aligned)
        {
            if (!photoByIdForExtent.TryGetValue(c.PhotoId, out var photo)) continue;
            double agl = Math.Max(8.0, c.Z - groundZ);
            double radius = GroundFootprintRadiusM(photo, agl);
            minX = Math.Min(minX, c.X - radius); maxX = Math.Max(maxX, c.X + radius);
            minY = Math.Min(minY, c.Y - radius); maxY = Math.Max(maxY, c.Y + radius);
        }
        double span = Math.Max(maxX - minX, maxY - minY);
        // 1 m keeps Malaga-scale flights inside the Medium grid and gives ~1 m DTM coverage.
        double baseCell = cellSizeMeters ?? Math.Clamp(span / 80.0, 0.25, 1.0);
        double cell = Math.Clamp(baseCell * settings.CellScale, 0.08, 8.0);
        minX -= cell * 2; maxX += cell * 2;
        minY -= cell * 2; maxY += cell * 2;

        int needCols = Math.Max(8, (int)Math.Ceiling((maxX - minX) / cell) + 1);
        int needRows = Math.Max(8, (int)Math.Ceiling((maxY - minY) / cell) + 1);
        if (needCols > settings.MaxGridSide || needRows > settings.MaxGridSide)
        {
            double grow = Math.Max(needCols, needRows) / (double)settings.MaxGridSide;
            cell *= grow;
            needCols = Math.Max(8, (int)Math.Ceiling((maxX - minX) / cell) + 1);
            needRows = Math.Max(8, (int)Math.Ceiling((maxY - minY) / cell) + 1);
        }
        int cols = Math.Clamp(needCols, 8, settings.MaxGridSide);
        int rows = Math.Clamp(needRows, 8, settings.MaxGridSide);

        // IDW height surface from sparse (DSM seed)
        PointCloudProgress.Report(progress, $"Dense MVS-lite (nie SGM/MVS) {cols}×{rows}…", 0.15, "dense");
        var seed = BuildLocalPlaneSurface(sparse, minX, minY, cell, cols, rows);

        // Load photo bitmaps for coloring (optional — demo may have empty paths)
        var bitmaps = new Dictionary<string, SKBitmap>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var photo in photos)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(photo.FilePath) || !System.IO.File.Exists(photo.FilePath))
                    continue;
                var bmp = DecodeScaled(photo.FilePath, 1280);
                if (bmp is not null)
                    bitmaps[photo.Id] = bmp;
            }
        }
        catch
        {
            // coloring falls back to sparse RGB
        }

        var photoById = photos.ToDictionary(p => p.Id);
        var dense = new PointCloudBuffer { Name = "drone-dense" };
        dense.EnsureCapacity(cols * rows);
        int denseCount = 0;
        int photoConsNudged = 0, photoConsTried = 0;

        for (int r = 0; r < rows; r++)
        {
            ct.ThrowIfCancellationRequested();
            if (r % 8 == 0)
            {
                double denseFrac = 0.15 + 0.35 * r / rows;
                double rem = JobEtaManual.Drone.DenseSeconds(Math.Max(1, (rows - r) * cols))
                             + JobEtaManual.Drone.OrthoBuildSec;
                PointCloudProgress.Report(progress, $"Dense wiersz {r}/{rows}…", denseFrac, "dense", rem);
            }

            for (int c = 0; c < cols; c++)
            {
                if (!seed.HasValue[r, c]) continue;
                double x = minX + c * cell;
                double y = minY + r * cell;
                double z = seed.Values[r, c];

                // Multi-view photo-consistency Z nudge (±½ cell) when ≥2 bitmaps see the cell
                if (bitmaps.Count >= 2)
                {
                    photoConsTried++;
                    if (TryPhotoConsistencyZ(aligned, photoById, bitmaps, x, y, z, cell * 0.5, out double zBest)
                        && Math.Abs(zBest - z) > 1e-6)
                    {
                        z = zBest;
                        photoConsNudged++;
                    }
                }

                // Multi-view visibility + confidence (tier MinViews / ConfidenceFloor)
                byte pr = 180, pg = 180, pb = 190;
                int views = 0;
                double bestScore = double.NegativeInfinity;
                foreach (var cam in aligned)
                {
                    if (!photoById.TryGetValue(cam.PhotoId, out var photo))
                        continue;
                    if (!DroneGcpBundle.ProjectToImage(cam, photo, x, y, z, out double u, out double v))
                        continue;
                    if (u < 0 || v < 0 || u >= photo.WidthPx || v >= photo.HeightPx) continue;
                    views++;
                    double dist = Math.Sqrt((cam.X - x) * (cam.X - x) + (cam.Y - y) * (cam.Y - y));
                    double score = -dist;
                    if (score <= bestScore) continue;
                    bestScore = score;
                    if (bitmaps.TryGetValue(cam.PhotoId, out var bmp))
                    {
                        int iu = Math.Clamp((int)u * bmp.Width / Math.Max(1, photo.WidthPx), 0, bmp.Width - 1);
                        int iv = Math.Clamp((int)v * bmp.Height / Math.Max(1, photo.HeightPx), 0, bmp.Height - 1);
                        var col = bmp.GetPixel(iu, iv);
                        pr = col.Red; pg = col.Green; pb = col.Blue;
                    }
                    else
                    {
                        NearestSparseRgb(sparse, x, y, out pr, out pg, out pb);
                    }
                }

                if (views == 0)
                {
                    if (settings.MinViews > 0) continue;
                    if (!InsideSparseFootprint(sparse, x, y, span * 0.05)) continue;
                    NearestSparseRgb(sparse, x, y, out pr, out pg, out pb);
                }
                else if (views < settings.MinViews)
                    continue;

                double confidence = views == 0 ? 0.05 : Math.Clamp(views / 4.0, 0, 1.0);
                if (confidence < settings.ConfidenceFloor)
                    continue;

                dense.AddWorldPoint(x, y, z, intensity: (float)(views + confidence), r: pr, g: pg, b: pb);
                denseCount++;
            }
        }

        if (denseCount < 50)
        {
            foreach (var kv in bitmaps) kv.Value.Dispose();
            return Fail("Dense: za mało punktów po filtrze widoczności.");
        }

        PointCloudProgress.Report(progress, "DSM…", 0.55, "dense");
        var dsm = GridFromCloud(dense, minX, minY, cell, cols, rows, maxZ: true);

        PointCloudProgress.Report(progress, "Klasyfikacja gruntu (DTM)…", 0.65, "dense");
        var cls = PointCloudClassifier.Classify(
            dense,
            ClassificationMethodId.GeoAppHybrid,
            cellSizeMeters: Math.Max(cell * 2, 1.0),
            ct: ct);
        int groundN = 0;
        if (dense.HasClassification)
        {
            for (int i = 0; i < dense.Count; i++)
                if (dense.Classification[i] == AsprsClassification.Ground) groundN++;
        }
        var dtm = GridFromCloud(dense, minX, minY, cell, cols, rows, maxZ: false, groundOnly: true);
        // Fill DTM holes from DSM min neighborhood if too empty
        if (CountValid(dtm) < CountValid(dsm) / 4)
            dtm = MorphologicalGroundFromDsm(dsm);

        PointCloudProgress.Report(progress, "Ortofoto…", 0.8, "dense");
        int bitmapCount = bitmaps.Count;
        foreach (var kv in bitmaps) kv.Value.Dispose();
        bitmaps.Clear();
        // Ortho uses the filled height seed, not the High visibility holes, and its own pixel size.
        var ortho = BuildOrthoAtDensity(
            seed, aligned, photos, sparse, orthoDensity, progress, ct,
            out var orthoPlan);

        PointCloudProgress.Report(progress, "Roślinność na ortofoto…", 0.9, "dense");
        var vegetation = DroneOrthoVegetation.ClassifyAndOverlay(
            ortho, dsm, dtm, dense, photos, progress, ct);

        var report = new StringBuilder();
        report.AppendLine("=== Produkty gęste (dense / DSM / DTM / orto) ===");
        report.AppendLine(PhotogrammetryProductQa.DenseMethodLabel(sgmMvs: false));
        report.AppendLine($"Jakość: {settings.Label} · minViews={settings.MinViews} · conf≥{settings.ConfidenceFloor:F2}");
        report.AppendLine(PhotogrammetryProductQa.DtmApproxDsmWarning(dsm, dtm));
        report.AppendLine(PhotogrammetryProductQa.DsmProductCard(
            gcp: 0, check: 0, georef: "SfM/Hybrid", flight: "parametry lotu w QA",
            dense: settings.Label, dtmFilter: "klasyfikacja gruntu / morfologia"));
        report.AppendLine(PhotogrammetryProductQa.OrdinaryOrthoLabel());
        report.AppendLine(PhotogrammetryProductQa.OrthoFrameManifest());
        report.AppendLine(PhotogrammetryProductQa.GeometryNotTextureNote());
        report.AppendLine(PhotogrammetryProductQa.RasterAfterSharpLidarNote());
        report.AppendLine($"Komórka: {cell:F3} m · siatka {cols}×{rows} (max {settings.MaxGridSide})");
        report.AppendLine($"Seed Z: {seed.Source}");
        report.AppendLine(
            $"Photo-consistency Z: tried={photoConsTried} nudged={photoConsNudged}" +
            (bitmapCount < 2 ? " (brak ≥2 bitmap — skip)" : ""));
        report.AppendLine($"Dense: {denseCount:N0} pkt · grunt (ASPRS 2): {groundN:N0} ({cls.GroundFraction:P0})");
        report.AppendLine($"DSM: H {dsm.MinH:F2}…{dsm.MaxH:F2} m · DTM: H {dtm.MinH:F2}…{dtm.MaxH:F2} m");
        report.AppendLine(
            $"Orto poziom: {orthoPlan.BuiltLabel} · żądany {orthoPlan.RequestedLabel} {orthoPlan.RequestedPixelSizeM:F3} m · GSD zdjęcia {orthoPlan.PhotoGsdM:F3} m");
        report.AppendLine($"Orto: {ortho.Width}×{ortho.Height} px · komórka {ortho.PixelSizeX:F3} m · {ortho.Source}");
        report.AppendLine($"Klasyfikacja: {cls.Summary}");
        report.AppendLine(vegetation.Summary);

        PointCloudProgress.Report(progress, "Dense OK", 1, "dense");
        return new DroneDenseProductResult
        {
            Success = true,
            DensePointCount = denseCount,
            GroundPointCount = groundN,
            CellSizeM = cell,
            Quality = quality,
            QualityLabel = settings.Label,
            DenseCloud = dense,
            Dsm = dsm,
            Dtm = dtm,
            Ortho = ortho,
            VegetationOrtho = vegetation.Overlay,
            VegetationSampleCount = vegetation.VegetationSampleCount,
            VegetationPixelCount = vegetation.VegetationPixelCount,
            VegetationSummary = vegetation.Summary,
            OrthoPixelSizeM = ortho.PixelSizeX,
            OrthoLevelLabel = orthoPlan.BuiltLabel,
            OrthoRamLimited = orthoPlan.RamLimited,
            Summary =
                $"Dense [{settings.Label}] {denseCount:N0} · DSM/DTM {cols}×{rows} @ {cell:F2} m · orto {orthoPlan.BuiltLabel} {ortho.Width}×{ortho.Height} @ {ortho.PixelSizeX:F3} m · roślinność {vegetation.VegetationSampleCount:N0}",
            ReportText = report.ToString()
        };
    }

    /// <summary>Demo: sparse z CreateSyntheticDemo → dense/DSM/DTM/orto bez plików zdjęć.</summary>
    public static DroneDenseProductResult CreateSyntheticDenseDemo(
        DenseQualityTier quality = DenseQualityTier.Medium)
    {
        var align = PhotogrammetryAligner.CreateSyntheticDemo();
        var photos = PhotogrammetryAligner.CreateSyntheticDemoPhotos();
        for (int i = 0; i < Math.Min(photos.Count, align.Cameras.Count); i++)
        {
            photos[i].Id = align.Cameras[i].PhotoId;
            photos[i].FileName = align.Cameras[i].FileName;
        }
        // Add a few elevated "building" sparse points for DSM≠DTM
        var sparse = new List<DroneSparsePoint>(align.SparsePoints);
        var rng = new Random(11);
        for (int i = 0; i < 80; i++)
        {
            sparse.Add(new DroneSparsePoint
            {
                X = 5 + rng.NextDouble() * 20,
                Y = 5 + rng.NextDouble() * 15,
                Z = 4 + rng.NextDouble() * 6,
                R = 220, G = 120, B = 80,
                TrackLength = 4
            });
        }
        return Build(align.Cameras, sparse, photos, cellSizeMeters: 1.0, quality: quality,
            orthoDensity: DroneOrthoDensityLevel.Srednia);
    }

    /// <summary>
    /// Seed DSM: IDW + lokalna płaszczyzna (3+ sąsiadów) + hipoteza mediany — blend.
    /// Lepsze na krawędziach budynków niż czyste IDW.
    /// </summary>
    private static HeightGrid BuildLocalPlaneSurface(
        IReadOnlyList<DroneSparsePoint> sparse,
        double minX, double minY, double cell, int cols, int rows)
    {
        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        var buckets = new Dictionary<(int, int), List<DroneSparsePoint>>();
        double inv = 1.0 / Math.Max(cell * 3, 1e-6);
        foreach (var p in sparse)
        {
            // TrackLength 1 is a camera marker at flight height, not a ground observation.
            if (p.TrackLength < 2) continue;
            int bx = (int)Math.Floor(p.X * inv);
            int by = (int)Math.Floor(p.Y * inv);
            var key = (bx, by);
            if (!buckets.TryGetValue(key, out var list))
            {
                list = new List<DroneSparsePoint>();
                buckets[key] = list;
            }
            list.Add(p);
        }

        var neighBuf = new List<(double X, double Y, double Z, double D2)>(64);
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            double x = minX + c * cell;
            double y = minY + r * cell;
            int bx = (int)Math.Floor(x * inv);
            int by = (int)Math.Floor(y * inv);
            neighBuf.Clear();
            double wSum = 0, zSum = 0;
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                if (!buckets.TryGetValue((bx + dx, by + dy), out var list)) continue;
                foreach (var p in list)
                {
                    double d2 = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
                    double w = 1.0 / (d2 + 1e-3);
                    wSum += w;
                    zSum += w * p.Z;
                    neighBuf.Add((p.X, p.Y, p.Z, d2));
                }
            }
            if (neighBuf.Count < 2 || wSum <= 0) continue;

            // A triangulated point several metres below its neighbours is a bad intersection, not ground.
            if (neighBuf.Count >= 6)
            {
                var zSort = new double[neighBuf.Count];
                for (int i = 0; i < neighBuf.Count; i++) zSort[i] = neighBuf[i].Z;
                Array.Sort(zSort);
                double zMid = zSort[zSort.Length / 2];
                int keptN = 0;
                wSum = 0;
                zSum = 0;
                for (int i = 0; i < neighBuf.Count; i++)
                {
                    if (neighBuf[i].Z < zMid - 3.0) continue;
                    neighBuf[keptN++] = neighBuf[i];
                    double w = 1.0 / (neighBuf[i].D2 + 1e-3);
                    wSum += w;
                    zSum += w * neighBuf[i].Z;
                }
                if (keptN < 2 || wSum <= 0) continue;
                if (keptN < neighBuf.Count)
                    neighBuf.RemoveRange(keptN, neighBuf.Count - keptN);
            }

            double zIdw = zSum / wSum;
            double zMed;
            {
                neighBuf.Sort((a, b) => a.D2.CompareTo(b.D2));
                int k = Math.Min(9, neighBuf.Count);
                var zs = new double[k];
                for (int i = 0; i < k; i++) zs[i] = neighBuf[i].Z;
                Array.Sort(zs);
                zMed = zs[k / 2];
            }

            double zPlane = zIdw;
            bool planeOk = false;
            if (neighBuf.Count >= 5)
            {
                // Fit z = ax+by+c on nearest 8 (coords relative to cell center)
                int k = Math.Min(8, neighBuf.Count);
                double sxx = 0, syy = 0, sxy = 0, sxz = 0, syz = 0, sz = 0;
                for (int i = 0; i < k; i++)
                {
                    double px = neighBuf[i].X - x, py = neighBuf[i].Y - y, pz = neighBuf[i].Z;
                    sxx += px * px; syy += py * py; sxy += px * py;
                    sxz += px * pz; syz += py * pz; sz += pz;
                }
                double det = sxx * syy - sxy * sxy;
                if (Math.Abs(det) > 1e-8)
                {
                    double a = (syy * sxz - sxy * syz) / det;
                    double b = (sxx * syz - sxy * sxz) / det;
                    double c0 = sz / k;
                    double maxSlope = Math.Sqrt(a * a + b * b);
                    double rms = 0;
                    for (int i = 0; i < k; i++)
                    {
                        double px = neighBuf[i].X - x, py = neighBuf[i].Y - y;
                        double pred = a * px + b * py + c0;
                        double e = pred - neighBuf[i].Z;
                        rms += e * e;
                    }
                    rms = Math.Sqrt(rms / k);
                    // Accept mild slopes with low residual
                    if (maxSlope < 2.5 && rms < Math.Max(0.35, cell * 1.5))
                    {
                        zPlane = c0; // prediction at cell center
                        planeOk = true;
                    }
                }
            }

            // Multi-hypothesis blend
            double z;
            if (planeOk && Math.Abs(zPlane - zMed) < Math.Abs(zIdw - zMed) * 1.35)
                z = 0.50 * zPlane + 0.30 * zMed + 0.20 * zIdw;
            else
                z = 0.55 * zMed + 0.45 * zIdw;

            // On a locally flat patch, follow the lower triangulated points. High matches on shrubs lift the median.
            if (neighBuf.Count >= 6)
            {
                var zs = new double[neighBuf.Count];
                for (int i = 0; i < neighBuf.Count; i++) zs[i] = neighBuf[i].Z;
                Array.Sort(zs);
                double zLow = zs[zs.Length / 5];
                double zHigh = zs[zs.Length * 4 / 5];
                if (zHigh - zLow < 2.2 && z - zLow > 0.35)
                    z = 0.15 * z + 0.85 * zLow;
            }

            values[r, c] = z;
            has[r, c] = true;
            if (z < minH) minH = z;
            if (z > maxH) maxH = z;
        }

        // One-pass hole fill: isolated empty cells with ≥3 valid 4-neighbors
        int filled = 0;
        for (int r = 1; r < rows - 1; r++)
        for (int c = 1; c < cols - 1; c++)
        {
            if (has[r, c]) continue;
            int n = 0;
            double s = 0;
            if (has[r - 1, c]) { s += values[r - 1, c]; n++; }
            if (has[r + 1, c]) { s += values[r + 1, c]; n++; }
            if (has[r, c - 1]) { s += values[r, c - 1]; n++; }
            if (has[r, c + 1]) { s += values[r, c + 1]; n++; }
            if (n < 3) continue;
            values[r, c] = s / n;
            has[r, c] = true;
            filled++;
            if (values[r, c] < minH) minH = values[r, c];
            if (values[r, c] > maxH) maxH = values[r, c];
        }

        // Close wider gaps: a 1 m coverage test fails when a photographed cell has no seed.
        for (int pass = 0; pass < 8; pass++)
        {
            int added = 0;
            for (int r = 1; r < rows - 1; r++)
            for (int c = 1; c < cols - 1; c++)
            {
                if (has[r, c]) continue;
                int n = 0;
                double s = 0;
                if (has[r - 1, c]) { s += values[r - 1, c]; n++; }
                if (has[r + 1, c]) { s += values[r + 1, c]; n++; }
                if (has[r, c - 1]) { s += values[r, c - 1]; n++; }
                if (has[r, c + 1]) { s += values[r, c + 1]; n++; }
                if (n < 2) continue;
                values[r, c] = s / n;
                has[r, c] = true;
                added++;
                filled++;
                if (values[r, c] < minH) minH = values[r, c];
                if (values[r, c] > maxH) maxH = values[r, c];
            }
            if (added == 0) break;
        }

        // Fill only from nearby seeds. A single roof cell must not paint the rest of the grid.
        for (int pass = 0; pass < 8; pass++)
        {
            var addR = new List<int>();
            var addC = new List<int>();
            var addZ = new List<double>();
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                if (has[r, c]) continue;
                var zs = new List<double>(9);
                for (int rr = Math.Max(0, r - 2); rr <= Math.Min(rows - 1, r + 2); rr++)
                for (int cc = Math.Max(0, c - 2); cc <= Math.Min(cols - 1, c + 2); cc++)
                {
                    if (rr == r && cc == c) continue;
                    if (has[rr, cc]) zs.Add(values[rr, cc]);
                }
                if (zs.Count < 4) continue;
                zs.Sort();
                addR.Add(r); addC.Add(c); addZ.Add(zs[zs.Count / 2]);
            }
            if (addR.Count == 0) break;
            for (int i = 0; i < addR.Count; i++)
            {
                int r = addR[i], c = addC[i];
                values[r, c] = addZ[i];
                has[r, c] = true;
                filled++;
                if (addZ[i] < minH) minH = addZ[i];
                if (addZ[i] > maxH) maxH = addZ[i];
            }
        }

        if (!double.IsFinite(minH)) { minH = 0; maxH = 1; }
        return new HeightGrid
        {
            OriginX = minX, OriginY = minY, CellSize = cell,
            Columns = cols, Rows = rows,
            Values = values, HasValue = has,
            MinH = minH, MaxH = maxH,
            Source = filled > 0
                ? $"sparse-plane+IDW+median · holefill={filled}"
                : "sparse-plane+IDW+median"
        };
    }

    private static HeightGrid GridFromCloud(
        PointCloudBuffer cloud,
        double minX, double minY, double cell, int cols, int rows,
        bool maxZ,
        bool groundOnly = false)
    {
        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        var counts = new int[rows, cols];
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
            values[r, c] = maxZ ? double.NegativeInfinity : 0;

        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int i = 0; i < cloud.Count; i++)
        {
            if (groundOnly && cloud.HasClassification
                && cloud.Classification[i] != AsprsClassification.Ground)
                continue;
            if (!maxZ && cloud.HasClassification
                && !RailHydroTlsQa.DtmUsesPoint(cloud.Classification[i]))
                continue;
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            int c = (int)Math.Floor((x - minX) / cell);
            int r = (int)Math.Floor((y - minY) / cell);
            if (c < 0 || r < 0 || c >= cols || r >= rows) continue;
            if (maxZ)
            {
                if (z > values[r, c]) values[r, c] = z;
                has[r, c] = true;
            }
            else
            {
                values[r, c] += z;
                counts[r, c]++;
                has[r, c] = true;
            }
        }
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!has[r, c]) continue;
            if (!maxZ)
            {
                if (counts[r, c] == 0) { has[r, c] = false; continue; }
                values[r, c] /= counts[r, c];
            }
            else if (!double.IsFinite(values[r, c]))
            {
                has[r, c] = false;
                continue;
            }
            double v = values[r, c];
            if (v < minH) minH = v;
            if (v > maxH) maxH = v;
        }
        if (!double.IsFinite(minH)) { minH = 0; maxH = 1; }
        return new HeightGrid
        {
            OriginX = minX, OriginY = minY, CellSize = cell,
            Columns = cols, Rows = rows,
            Values = values, HasValue = has,
            MinH = minH, MaxH = maxH,
            Source = maxZ ? "DSM-max" : (groundOnly ? "DTM-ground" : "mean")
        };
    }

    private static HeightGrid MorphologicalGroundFromDsm(HeightGrid dsm)
    {
        // Approximate DTM: local min; radius grows on flat cells (better building removal)
        int rows = dsm.Rows, cols = dsm.Columns;
        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!dsm.HasValue[r, c]) continue;
            // Local slope proxy from 4-neighbors → adaptive radius
            double z0 = dsm.Values[r, c];
            double maxDz = 0;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int rr = r + dy, cc = c + dx;
                if (rr < 0 || cc < 0 || rr >= rows || cc >= cols || !dsm.HasValue[rr, cc]) continue;
                maxDz = Math.Max(maxDz, Math.Abs(dsm.Values[rr, cc] - z0));
            }
            int rad = maxDz < dsm.CellSize * 0.8 ? 3 : 2; // flatter → larger open
            double m = double.PositiveInfinity;
            bool any = false;
            for (int dy = -rad; dy <= rad; dy++)
            for (int dx = -rad; dx <= rad; dx++)
            {
                int rr = r + dy, cc = c + dx;
                if (rr < 0 || cc < 0 || rr >= rows || cc >= cols) continue;
                if (!dsm.HasValue[rr, cc]) continue;
                m = Math.Min(m, dsm.Values[rr, cc]);
                any = true;
            }
            if (!any) continue;
            values[r, c] = m;
            has[r, c] = true;
            if (m < minH) minH = m;
            if (m > maxH) maxH = m;
        }
        // Second pass: fill isolated DTM holes from 4-neighbor median (buildings stay open)
        int filled = 0;
        var values2 = (double[,])values.Clone();
        var has2 = (bool[,])has.Clone();
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (has[r, c] || !dsm.HasValue[r, c]) continue;
            var nb = new List<double>(4);
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (Math.Abs(dx) + Math.Abs(dy) != 1) continue;
                int rr = r + dy, cc = c + dx;
                if (rr < 0 || cc < 0 || rr >= rows || cc >= cols || !has[rr, cc]) continue;
                nb.Add(values[rr, cc]);
            }
            if (nb.Count < 3) continue;
            nb.Sort();
            double med = nb[nb.Count / 2];
            values2[r, c] = med;
            has2[r, c] = true;
            filled++;
            if (med < minH) minH = med;
            if (med > maxH) maxH = med;
        }
        if (!double.IsFinite(minH)) { minH = dsm.MinH; maxH = dsm.MaxH; }
        return new HeightGrid
        {
            OriginX = dsm.OriginX, OriginY = dsm.OriginY, CellSize = dsm.CellSize,
            Columns = cols, Rows = rows,
            Values = values2, HasValue = has2,
            MinH = minH, MaxH = maxH,
            Source = filled > 0 ? $"DTM-morph-adaptive+holefill({filled})" : "DTM-morph-adaptive"
        };
    }

    private static DroneOrthoImage BuildOrthoAtDensity(
        HeightGrid heights,
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto> photos,
        IReadOnlyList<DroneSparsePoint> sparse,
        DroneOrthoDensityLevel level,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        out DroneOrthoPlan plan)
    {
        double maxX = heights.OriginX + heights.Columns * heights.CellSize;
        double maxY = heights.OriginY + heights.Rows * heights.CellSize;
        double gsd = DroneOrthoDensity.PhotoGsdM(cameras, photos, sparse);
        if (gsd >= 0.049)
            gsd = EstimateGsdFromCameras(cameras, photos, heights);
        plan = DroneOrthoDensity.Plan(level, heights.OriginX, heights.OriginY, maxX, maxY, gsd);
        int w = plan.Width, h = plan.Height;
        double pix = plan.PixelSizeM;
        var rgba = new byte[w * h * 4];
        var best = new float[w * h];
        Array.Fill(best, float.PositiveInfinity);
        var photoById = photos
            .Where(p => !string.IsNullOrWhiteSpace(p.Id))
            .GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.First());
        int photoCells = 0;
        int camIndex = 0;
        foreach (var cam in cameras)
        {
            ct.ThrowIfCancellationRequested();
            camIndex++;
            if (camIndex == 1 || camIndex % 8 == 0)
                PointCloudProgress.Report(progress, $"Ortofoto {plan.BuiltLabel} {camIndex}/{cameras.Count}…", 0.82, "dense");
            if (!photoById.TryGetValue(cam.PhotoId, out var photo)) continue;
            if (string.IsNullOrWhiteSpace(photo.FilePath) || !System.IO.File.Exists(photo.FilePath)) continue;
            using var bmp = DecodeScaled(photo.FilePath, plan.DecodeMaxSide);
            if (bmp is null) continue;

            double agl = Math.Max(8.0, cam.Z - heights.MinH);
            double radius = GroundFootprintRadiusM(photo, agl) + pix * 2;
            int c0 = Math.Clamp((int)Math.Floor((cam.X - radius - heights.OriginX) / pix), 0, w - 1);
            int c1 = Math.Clamp((int)Math.Ceiling((cam.X + radius - heights.OriginX) / pix), 0, w - 1);
            int r0 = Math.Clamp((int)Math.Floor((cam.Y - radius - heights.OriginY) / pix), 0, h - 1);
            int r1 = Math.Clamp((int)Math.Ceiling((cam.Y + radius - heights.OriginY) / pix), 0, h - 1);
            for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                double x = heights.OriginX + (c + 0.5) * pix;
                double y = heights.OriginY + (r + 0.5) * pix;
                if (!TryHeight(heights, x, y, out double z)) continue;
                if (!DroneGcpBundle.ProjectToImage(cam, photo, x, y, z, out double u, out double v))
                    continue;
                if (u < 0 || v < 0 || u >= photo.WidthPx || v >= photo.HeightPx) continue;
                float dist = (float)Math.Sqrt((cam.X - x) * (cam.X - x) + (cam.Y - y) * (cam.Y - y));
                int i = r * w + c;
                if (dist >= best[i]) continue;
                int iu = Math.Clamp((int)(u * bmp.Width / Math.Max(1, photo.WidthPx)), 0, bmp.Width - 1);
                int iv = Math.Clamp((int)(v * bmp.Height / Math.Max(1, photo.HeightPx)), 0, bmp.Height - 1);
                var col = bmp.GetPixel(iu, iv);
                int idx = i * 4;
                bool fresh = best[i] == float.PositiveInfinity;
                rgba[idx] = col.Red;
                rgba[idx + 1] = col.Green;
                rgba[idx + 2] = col.Blue;
                rgba[idx + 3] = 255;
                best[i] = dist;
                if (fresh) photoCells++;
            }
        }

        string source = photoCells > 0
            ? $"ortofoto zwykłe ({photoCells} px) · poziom {plan.BuiltLabel}"
            : "brak zdjęć — ortofoto puste poza wysokością";
        return new DroneOrthoImage
        {
            Width = w,
            Height = h,
            OriginX = heights.OriginX,
            OriginY = heights.OriginY,
            PixelSizeX = pix,
            PixelSizeY = pix,
            Rgba = rgba,
            Source = source
        };
    }

    private static double EstimateGsdFromCameras(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto> photos,
        HeightGrid heights)
    {
        var photoById = photos.Where(p => !string.IsNullOrWhiteSpace(p.Id)).GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.First());
        var samples = new List<double>();
        foreach (var cam in cameras.Where(c => c.Aligned))
        {
            if (!photoById.TryGetValue(cam.PhotoId, out var photo)) continue;
            if (photo.FocalLengthMm is not > 1 || photo.SensorWidthMm is not > 1 || photo.WidthPx < 2)
                continue;
            double agl = Math.Max(8.0, cam.Z - heights.MinH);
            double gsd = agl * photo.SensorWidthMm.Value / photo.FocalLengthMm.Value / photo.WidthPx;
            if (gsd > 0.002 && gsd < 1.0) samples.Add(gsd);
        }
        if (samples.Count == 0) return 0.05;
        samples.Sort();
        return samples[samples.Count / 2];
    }

    private static bool TryHeight(HeightGrid grid, double x, double y, out double z)
    {
        z = 0;
        int c = (int)Math.Floor((x - grid.OriginX) / grid.CellSize);
        int r = (int)Math.Floor((y - grid.OriginY) / grid.CellSize);
        if (c < 0 || r < 0 || c >= grid.Columns || r >= grid.Rows) return false;
        if (grid.HasValue[r, c] && double.IsFinite(grid.Values[r, c]))
        {
            z = grid.Values[r, c];
            return true;
        }
        return grid.TrySample(x, y, out z);
    }

    private static SKBitmap? DecodeScaled(string path, int maxSide)
    {
        var full = SKBitmap.Decode(path);
        if (full is null) return null;
        int side = Math.Max(full.Width, full.Height);
        if (side <= maxSide) return full;
        double scale = maxSide / (double)side;
        int w = Math.Max(1, (int)Math.Round(full.Width * scale));
        int h = Math.Max(1, (int)Math.Round(full.Height * scale));
        var resized = full.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKFilterMode.Linear));
        full.Dispose();
        return resized;
    }

    /// <summary>
    /// Pick Z among {z−δ, z, z+δ} that minimizes grayscale variance across ≥2 camera samples.
    /// </summary>
    private static bool TryPhotoConsistencyZ(
        IReadOnlyList<DroneCameraPose> cameras,
        Dictionary<string, DronePhoto> photoById,
        IReadOnlyDictionary<string, SKBitmap> bitmaps,
        double x, double y, double z0, double deltaZ,
        out double zBest)
    {
        zBest = z0;
        double bestVar = double.PositiveInfinity;
        bool any = false;
        foreach (double z in new[] { z0 - deltaZ, z0, z0 + deltaZ })
        {
            var grays = new List<double>(4);
            foreach (var cam in cameras)
            {
                if (!photoById.TryGetValue(cam.PhotoId, out var photo)) continue;
                if (!bitmaps.TryGetValue(cam.PhotoId, out var bmp)) continue;
                if (!DroneGcpBundle.ProjectToImage(cam, photo, x, y, z, out double u, out double v))
                    continue;
                if (u < 0 || v < 0 || u >= photo.WidthPx || v >= photo.HeightPx) continue;
                int iu = Math.Clamp((int)(u * bmp.Width / Math.Max(1, photo.WidthPx)), 0, bmp.Width - 1);
                int iv = Math.Clamp((int)(v * bmp.Height / Math.Max(1, photo.HeightPx)), 0, bmp.Height - 1);
                var col = bmp.GetPixel(iu, iv);
                grays.Add(0.299 * col.Red + 0.587 * col.Green + 0.114 * col.Blue);
                if (grays.Count >= 4) break;
            }
            if (grays.Count < 2) continue;
            double mean = grays.Average();
            double var = 0;
            foreach (double g in grays) var += (g - mean) * (g - mean);
            var /= grays.Count;
            if (var < bestVar)
            {
                bestVar = var;
                zBest = z;
                any = true;
            }
        }
        return any;
    }

    private static void NearestSparseRgb(
        IReadOnlyList<DroneSparsePoint> sparse, double x, double y,
        out byte r, out byte g, out byte b)
    {
        r = 160; g = 160; b = 170;
        double best = double.PositiveInfinity;
        foreach (var p in sparse)
        {
            if (p.TrackLength < 2) continue;
            double d = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
            if (d < best)
            {
                best = d;
                r = p.R; g = p.G; b = p.B;
            }
        }
    }

    private static double GroundFootprintRadiusM(DronePhoto photo, double aglM)
    {
        double focal = photo.FocalLengthMm ?? 0;
        double sensorW = photo.SensorWidthMm ?? 0;
        double sensorH = photo.SensorHeightMm ?? (sensorW > 0 ? sensorW * 0.75 : 0);
        if (focal < 1 || sensorW < 1)
            return Math.Clamp(aglM * 0.75, 12, 120);
        double halfW = aglM * (sensorW * 0.5) / focal;
        double halfH = aglM * (sensorH * 0.5) / focal;
        return Math.Clamp(Math.Sqrt(halfW * halfW + halfH * halfH), 12, 160);
    }

    private static bool InsideSparseFootprint(
        IReadOnlyList<DroneSparsePoint> sparse, double x, double y, double margin)
    {
        double minX = sparse.Min(p => p.X) - margin;
        double maxX = sparse.Max(p => p.X) + margin;
        double minY = sparse.Min(p => p.Y) - margin;
        double maxY = sparse.Max(p => p.Y) + margin;
        return x >= minX && x <= maxX && y >= minY && y <= maxY;
    }

    private static int CountValid(HeightGrid g)
    {
        int n = 0;
        for (int r = 0; r < g.Rows; r++)
        for (int c = 0; c < g.Columns; c++)
            if (g.HasValue[r, c]) n++;
        return n;
    }

    private static DroneDenseProductResult Fail(string msg) => new()
    {
        Success = false,
        Summary = msg,
        ReportText = msg
    };
}
