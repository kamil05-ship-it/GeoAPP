using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>
/// QA nalotu: mapa pokrycia / GSD / overlap, residuals GCP, DSM↔osnowa, protokół TXT/CSV.
/// </summary>
public static class DroneQaService
{
    public static async Task<DroneQaReport> BuildAsync(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto> photos,
        IReadOnlyList<DroneGcp>? gcps = null,
        DroneGcpBundleResult? gcpBundle = null,
        HeightGrid? dsm = null,
        double? groundZHint = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(
                () => Build(cameras, photos, gcps, gcpBundle, dsm, groundZHint, progress, ct), ct)
            .ConfigureAwait(false);
    }

    public static DroneQaReport Build(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto> photos,
        IReadOnlyList<DroneGcp>? gcps = null,
        DroneGcpBundleResult? gcpBundle = null,
        HeightGrid? dsm = null,
        double? groundZHint = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        var aligned = cameras.Where(c => c.Aligned).ToList();
        if (aligned.Count == 0)
            return Fail("Brak wyrównanych kamer — uruchom Wyrównaj.");

        PointCloudProgress.Report(progress, "QA: footprinty…", 0.1, "qa");
        double groundZ = groundZHint
            ?? (dsm is not null ? dsm.MinH : aligned.Average(c => c.Z) - 80.0);
        var footprints = BuildFootprints(aligned, photos, groundZ);
        if (footprints.Count == 0)
            return Fail("Nie udało się zbudować footprintów.");

        PointCloudProgress.Report(progress, "QA: pokrycie / GSD / overlap…", 0.35, "qa");
        var (coverage, gsdMap, overlap, meanGsd, medOverlap, covRatio) =
            BuildCoverageMaps(footprints, cellSize: EstimateCell(footprints));

        double ctrlRmse = gcpBundle?.ControlRmseM ?? 0;
        double checkRmse = gcpBundle?.CheckRmseM ?? 0;
        var residuals = gcpBundle?.Residuals?.ToList() ?? new List<DroneGcpResidual>();

        PointCloudProgress.Report(progress, "QA: DSM ↔ osnowa…", 0.7, "qa");
        var dsmDeltas = new List<(string Id, double DeltaH)>();
        double dsmRmse = 0;
        if (dsm is not null && gcps is { Count: > 0 })
        {
            double sse = 0;
            int n = 0;
            foreach (var g in gcps)
            {
                if (!dsm.TrySample(g.GeoX, g.GeoY, out double h)) continue;
                double dh = h - g.GeoZ;
                dsmDeltas.Add((g.Id, dh));
                sse += dh * dh;
                n++;
            }
            if (n > 0) dsmRmse = Math.Sqrt(sse / n);
        }

        var report = new StringBuilder();
        report.AppendLine("=== Protokół QA nalotu ===");
        report.AppendLine($"Data: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}");
        report.AppendLine($"Kamery: {aligned.Count} · footprinty: {footprints.Count}");
        report.AppendLine($"Pokrycie (komórki ≥1): {covRatio:P1}");
        report.AppendLine($"GSD średni: {meanGsd:F2} cm · overlap median (views): {medOverlap:F1} %");
        var gsdStats = ComputeGsdRobustStats(footprints);
        report.AppendLine(
            $"GSD robust: median={gsdStats.Median:F2} cm · MAD={gsdStats.Mad:F2} cm · " +
            $"P90={gsdStats.P90:F2} cm · spread={gsdStats.SpreadRatio:P0}");
        if (gsdStats.SpreadRatio > 0.35)
            report.AppendLine("⚠ GSD silnie zmienny (MAD/median > 35%) — sprawdź wysokości / pitch.");
        var (frontOv, sideOv) = EstimateSequentialOverlapPct(aligned, footprints);
        report.AppendLine($"Overlap trajektorii (kolejne kamery): front≈{frontOv:F0}% · side≈{sideOv:F0}%");
        // Typical planned survey: ~80% front / ~70% side — flag large shortfalls
        const double planFront = 80, planSide = 70;
        double dFront = frontOv - planFront, dSide = sideOv - planSide;
        report.AppendLine(
            $"Overlap Δ vs plan (80/70): front {dFront:+0;-0;0} pp · side {dSide:+0;-0;0} pp");
        if (dFront < -15 || dSide < -15)
            report.AppendLine("⚠ Overlap poniżej planu o >15 pp — ryzyko dziur w pokryciu.");
        report.AppendLine($"GCP CTRL RMSE: {ctrlRmse:F4} m · CHECK RMSE: {checkRmse:F4} m");
        report.AppendLine($"DSM↔osnowa RMSE ΔH: {dsmRmse:F4} m (n={dsmDeltas.Count})");
        if (residuals.Count > 0)
        {
            report.AppendLine();
            report.AppendLine("Residuals GCP:");
            report.AppendLine("Id           Role     Δ3D[m]   #obs");
            foreach (var r in residuals.OrderBy(x => x.IsCheckPoint).ThenBy(x => x.Id))
                report.AppendLine($"{r.Id,-12} {(r.IsCheckPoint ? "CHECK" : "CTRL"),-6} {r.Delta3D,8:F4}  {r.ObservationCount,3}");
        }
        if (dsmDeltas.Count > 0)
        {
            report.AppendLine();
            report.AppendLine("DSM ↔ GCP (ΔH = DSM−Z):");
            foreach (var (id, dh) in dsmDeltas.OrderBy(x => x.Id))
                report.AppendLine($"  {id}: ΔH={dh:F4} m");
        }

        PointCloudProgress.Report(progress, "QA OK", 1, "qa");
        return new DroneQaReport
        {
            Success = true,
            Summary =
                $"QA · pokrycie {covRatio:P0} · GSD {meanGsd:F1} cm · overlap {medOverlap:F0}% · " +
                $"GCP CTRL {ctrlRmse:F3} m · DSM ΔH {dsmRmse:F3} m",
            ReportText = report.ToString(),
            MeanGsdCm = meanGsd,
            MedianOverlapPct = medOverlap,
            CoverageRatio = covRatio,
            GcpControlRmseM = ctrlRmse,
            GcpCheckRmseM = checkRmse,
            DsmControlRmseM = dsmRmse,
            FootprintCount = footprints.Count,
            CoverageMap = coverage,
            GsdMap = gsdMap,
            OverlapMap = overlap,
            Footprints = footprints,
            GcpResiduals = residuals,
            DsmControlDeltas = dsmDeltas
        };
    }

    public static List<DronePhotoFootprint> BuildFootprints(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto> photos,
        double groundZ)
    {
        var photoById = photos.ToDictionary(p => p.Id);
        var list = new List<DronePhotoFootprint>();
        foreach (var cam in cameras.Where(c => c.Aligned))
        {
            if (!photoById.TryGetValue(cam.PhotoId, out var photo))
            {
                photo = photos.FirstOrDefault(p =>
                    p.FileName.Equals(cam.FileName, StringComparison.OrdinalIgnoreCase));
            }
            if (photo is null) continue;

            int w = Math.Max(1, photo.WidthPx);
            int h = Math.Max(1, photo.HeightPx);
            var cornersUv = new (double U, double V)[]
            {
                (0, 0), (w - 1, 0), (w - 1, h - 1), (0, h - 1)
            };
            var corners = new List<DroneFootprintCorner>();
            bool ok = true;
            foreach (var (u, v) in cornersUv)
            {
                if (!RayHitGround(cam, photo, u, v, groundZ, out double x, out double y))
                {
                    ok = false;
                    break;
                }
                corners.Add(new DroneFootprintCorner(x, y));
            }
            if (!ok || corners.Count != 4) continue;

            double gsd = EstimateGsdCm(cam, photo, groundZ);
            list.Add(new DronePhotoFootprint
            {
                PhotoId = cam.PhotoId,
                FileName = cam.FileName,
                CenterX = cam.X,
                CenterY = cam.Y,
                CenterZ = cam.Z,
                Corners = corners,
                GsdCm = gsd,
                GroundZ = groundZ
            });
        }
        return list;
    }

    public static async Task ExportProtocolAsync(
        DroneQaReport qa, string directory, CancellationToken ct = default)
    {
        Directory.CreateDirectory(directory);
        string txt = Path.Combine(directory, "qa-protocol.txt");
        await File.WriteAllTextAsync(txt, qa.ReportText, Encoding.UTF8, ct).ConfigureAwait(false);

        string csv = Path.Combine(directory, "qa-gcp-residuals.csv");
        await using (var w = new StreamWriter(csv, false, Encoding.UTF8))
        {
            await w.WriteLineAsync("id,role,dx_m,dy_m,dz_m,d3d_m,obs").ConfigureAwait(false);
            foreach (var r in qa.GcpResiduals)
            {
                ct.ThrowIfCancellationRequested();
                await w.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{r.Id},{(r.IsCheckPoint ? "CHECK" : "CTRL")},{r.DeltaX:F6},{r.DeltaY:F6},{r.DeltaZ:F6},{r.Delta3D:F6},{r.ObservationCount}"))
                    .ConfigureAwait(false);
            }
        }

        string dsmCsv = Path.Combine(directory, "qa-dsm-control.csv");
        await using (var w = new StreamWriter(dsmCsv, false, Encoding.UTF8))
        {
            await w.WriteLineAsync("id,delta_h_m").ConfigureAwait(false);
            foreach (var (id, dh) in qa.DsmControlDeltas)
            {
                ct.ThrowIfCancellationRequested();
                await w.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"{id},{dh:F6}"))
                    .ConfigureAwait(false);
            }
        }

        string summary = Path.Combine(directory, "qa-summary.csv");
        string summaryCsv =
            "metric,value\n" +
            FormattableString.Invariant($"coverage_ratio,{qa.CoverageRatio:F6}\n") +
            FormattableString.Invariant($"mean_gsd_cm,{qa.MeanGsdCm:F4}\n") +
            FormattableString.Invariant($"median_overlap_pct,{qa.MedianOverlapPct:F2}\n") +
            FormattableString.Invariant($"gcp_ctrl_rmse_m,{qa.GcpControlRmseM:F6}\n") +
            FormattableString.Invariant($"gcp_check_rmse_m,{qa.GcpCheckRmseM:F6}\n") +
            FormattableString.Invariant($"dsm_control_rmse_m,{qa.DsmControlRmseM:F6}\n") +
            FormattableString.Invariant($"footprints,{qa.FootprintCount}\n");
        await File.WriteAllTextAsync(summary, summaryCsv, ct).ConfigureAwait(false);

        if (qa.CoverageMap is not null)
            await DroneProductExporter.WriteHeightGridAsync(qa.CoverageMap, Path.Combine(directory, "qa-coverage"), ct)
                .ConfigureAwait(false);
        if (qa.GsdMap is not null)
            await DroneProductExporter.WriteHeightGridAsync(qa.GsdMap, Path.Combine(directory, "qa-gsd"), ct)
                .ConfigureAwait(false);
        if (qa.OverlapMap is not null)
            await DroneProductExporter.WriteHeightGridAsync(qa.OverlapMap, Path.Combine(directory, "qa-overlap"), ct)
                .ConfigureAwait(false);
    }

    private static bool RayHitGround(
        DroneCameraPose cam, DronePhoto photo, double u, double v, double groundZ,
        out double x, out double y)
    {
        x = y = 0;
        DroneGcpBundle.BuildRay(cam, photo, u, v, out double ox, out double oy, out double oz,
            out double dx, out double dy, out double dz);
        if (Math.Abs(dz) < 1e-9) return false;
        double t = (groundZ - oz) / dz;
        if (t <= 0) return false;
        x = ox + t * dx;
        y = oy + t * dy;
        return double.IsFinite(x) && double.IsFinite(y);
    }

    private static double EstimateGsdCm(DroneCameraPose cam, DronePhoto photo, double groundZ)
    {
        double agl = Math.Abs(cam.Z - groundZ);
        int w = Math.Max(1, photo.WidthPx);
        double fPx;
        if (photo.FocalLength35mm is > 0)
            fPx = w * (photo.FocalLength35mm.Value / 36.0);
        else if (photo.FocalLengthMm is > 0 && photo.SensorWidthMm is > 0)
            fPx = w * (photo.FocalLengthMm.Value / photo.SensorWidthMm.Value);
        else
            fPx = w * 0.9;
        double gsdM = agl / fPx;
        return gsdM * 100.0;
    }

    private static double EstimateCell(IReadOnlyList<DronePhotoFootprint> fps)
    {
        double minX = fps.SelectMany(f => f.Corners).Min(c => c.X);
        double maxX = fps.SelectMany(f => f.Corners).Max(c => c.X);
        double minY = fps.SelectMany(f => f.Corners).Min(c => c.Y);
        double maxY = fps.SelectMany(f => f.Corners).Max(c => c.Y);
        double span = Math.Max(maxX - minX, maxY - minY);
        return Math.Clamp(span / 100.0, 0.5, 5.0);
    }

    private static (HeightGrid Coverage, HeightGrid Gsd, HeightGrid Overlap, double MeanGsd, double MedOverlap, double CovRatio)
        BuildCoverageMaps(IReadOnlyList<DronePhotoFootprint> fps, double cellSize)
    {
        double minX = fps.SelectMany(f => f.Corners).Min(c => c.X) - cellSize;
        double maxX = fps.SelectMany(f => f.Corners).Max(c => c.X) + cellSize;
        double minY = fps.SelectMany(f => f.Corners).Min(c => c.Y) - cellSize;
        double maxY = fps.SelectMany(f => f.Corners).Max(c => c.Y) + cellSize;
        int cols = Math.Clamp((int)Math.Ceiling((maxX - minX) / cellSize) + 1, 8, 300);
        int rows = Math.Clamp((int)Math.Ceiling((maxY - minY) / cellSize) + 1, 8, 300);

        var cov = new double[rows, cols];
        var gsdSum = new double[rows, cols];
        var has = new bool[rows, cols];
        var gsdVals = new List<double>();
        var overlapVals = new List<double>();

        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            double x = minX + c * cellSize;
            double y = minY + r * cellSize;
            int hits = 0;
            double gSum = 0;
            foreach (var fp in fps)
            {
                if (!PointInQuad(x, y, fp.Corners)) continue;
                hits++;
                gSum += fp.GsdCm;
            }
            if (hits == 0) continue;
            has[r, c] = true;
            cov[r, c] = hits;
            gsdSum[r, c] = gSum / hits;
            gsdVals.Add(gsdSum[r, c]);
            overlapVals.Add(hits);
        }

        int valid = 0;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
            if (has[r, c]) valid++;

        double covRatio = (double)valid / Math.Max(1, rows * cols);
        double meanGsd = gsdVals.Count > 0 ? gsdVals.Average() : 0;
        double medOverlap = 0;
        if (overlapVals.Count > 0)
        {
            var sorted = overlapVals.OrderBy(v => v).ToList();
            medOverlap = sorted[sorted.Count / 2] > 1
                ? (1.0 - 1.0 / sorted[sorted.Count / 2]) * 100.0
                : 0;
            // interpret: median view count → rough overlap %
            double medViews = sorted[sorted.Count / 2];
            medOverlap = Math.Clamp((medViews - 1) / Math.Max(1, medViews) * 100.0, 0, 95);
        }

        var coverage = ToGrid(minX, minY, cellSize, cols, rows, cov, has, "coverage-views");
        var gsd = ToGrid(minX, minY, cellSize, cols, rows, gsdSum, has, "gsd-cm");
        var overlap = ToGrid(minX, minY, cellSize, cols, rows, cov, has, "overlap-views");
        return (coverage, gsd, overlap, meanGsd, medOverlap, covRatio);
    }

    private static (double Median, double Mad, double P90, double SpreadRatio) ComputeGsdRobustStats(
        IReadOnlyList<DronePhotoFootprint> footprints)
    {
        var vals = footprints.Where(f => f.GsdCm > 0 && double.IsFinite(f.GsdCm))
            .Select(f => f.GsdCm).OrderBy(v => v).ToList();
        if (vals.Count == 0) return (0, 0, 0, 0);
        double median = vals[vals.Count / 2];
        var absDev = vals.Select(v => Math.Abs(v - median)).OrderBy(v => v).ToList();
        double mad = absDev[absDev.Count / 2];
        double p90 = vals[(int)Math.Clamp(Math.Ceiling(0.9 * (vals.Count - 1)), 0, vals.Count - 1)];
        double spread = median > 1e-9 ? mad / median : 0;
        return (median, mad, p90, spread);
    }

    /// <summary>
    /// Front/side overlap z kolejnych kamer: dystans / średni rozmiar footprintu.
    /// Front = wzdłuż yaw; side = poprzecznie (sąsiad najbliższy nie-sekwencyjny).
    /// </summary>
    private static (double FrontPct, double SidePct) EstimateSequentialOverlapPct(
        IReadOnlyList<DroneCameraPose> aligned,
        IReadOnlyList<DronePhotoFootprint> footprints)
    {
        if (aligned.Count < 2 || footprints.Count == 0)
            return (0, 0);

        var fpByCam = footprints
            .GroupBy(f => f.PhotoId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        double FootprintSize(DronePhotoFootprint fp)
        {
            if (fp.Corners is null || fp.Corners.Count < 2) return 20;
            double minX = fp.Corners.Min(c => c.X), maxX = fp.Corners.Max(c => c.X);
            double minY = fp.Corners.Min(c => c.Y), maxY = fp.Corners.Max(c => c.Y);
            return Math.Max(maxX - minX, maxY - minY);
        }

        var frontOverlaps = new List<double>();
        for (int i = 0; i < aligned.Count - 1; i++)
        {
            var a = aligned[i];
            var b = aligned[i + 1];
            double dist = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            double size = 20;
            if (fpByCam.TryGetValue(a.PhotoId, out var fa)) size = FootprintSize(fa);
            if (fpByCam.TryGetValue(b.PhotoId, out var fb))
                size = 0.5 * (size + FootprintSize(fb));
            if (size < 1e-3) continue;
            frontOverlaps.Add(Math.Clamp((1.0 - dist / size) * 100.0, 0, 95));
        }

        // Side: for each cam, nearest neighbor roughly perpendicular to yaw
        var sideOverlaps = new List<double>();
        for (int i = 0; i < aligned.Count; i++)
        {
            var a = aligned[i];
            double cos = Math.Cos(a.YawRad), sin = Math.Sin(a.YawRad);
            double best = double.PositiveInfinity;
            int bestJ = -1;
            for (int j = 0; j < aligned.Count; j++)
            {
                if (j == i) continue;
                double dx = aligned[j].X - a.X, dy = aligned[j].Y - a.Y;
                double along = dx * cos + dy * sin;
                double across = -dx * sin + dy * cos;
                // Prefer cross-track neighbors (small along, larger across)
                if (Math.Abs(along) > Math.Abs(across) * 0.75) continue;
                double d2 = across * across;
                if (d2 < best) { best = d2; bestJ = j; }
            }
            if (bestJ < 0) continue;
            double dist = Math.Sqrt(best);
            double size = 20;
            if (fpByCam.TryGetValue(a.PhotoId, out var fa)) size = FootprintSize(fa);
            if (size < 1e-3) continue;
            sideOverlaps.Add(Math.Clamp((1.0 - dist / size) * 100.0, 0, 95));
        }

        double front = frontOverlaps.Count > 0 ? frontOverlaps.Average() : 0;
        double side = sideOverlaps.Count > 0 ? sideOverlaps.Average() : 0;
        return (front, side);
    }

    private static HeightGrid ToGrid(
        double minX, double minY, double cell, int cols, int rows,
        double[,] values, bool[,] has, string source)
    {
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!has[r, c]) continue;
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
            MinH = minH, MaxH = maxH, Source = source
        };
    }

    private static bool PointInQuad(double x, double y, List<DroneFootprintCorner> corners)
    {
        if (corners.Count < 4) return false;
        // Ray casting
        bool inside = false;
        for (int i = 0, j = corners.Count - 1; i < corners.Count; j = i++)
        {
            double xi = corners[i].X, yi = corners[i].Y;
            double xj = corners[j].X, yj = corners[j].Y;
            bool intersect = ((yi > y) != (yj > y))
                             && (x < (xj - xi) * (y - yi) / (yj - yi + 1e-18) + xi);
            if (intersect) inside = !inside;
        }
        return inside;
    }

    private static DroneQaReport Fail(string msg) => new()
    {
        Success = false,
        Summary = msg,
        ReportText = msg
    };
}
