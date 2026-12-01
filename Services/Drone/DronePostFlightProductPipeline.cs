using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Po złożeniu nalotu / z gotowej chmury: DSM, DTM, NMPT, TIN, mesh, kontury,
/// hillshade, slope/aspect, gęstość, LOD, volume, manifest — pakiet 1-klik.
/// </summary>
public static class DronePostFlightProductPipeline
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static async Task<DronePostFlightProductResult> BuildFromDenseAsync(
        DroneDenseProductResult dense,
        IReadOnlyList<DroneCameraPose>? cameras = null,
        IReadOnlyList<DronePhoto>? photos = null,
        double contourIntervalM = 0.5,
        string? exportDirectory = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(
                () => BuildFromDense(dense, cameras, photos, contourIntervalM, exportDirectory, progress, ct),
                ct)
            .ConfigureAwait(false);
    }

    public static DronePostFlightProductResult BuildFromDense(
        DroneDenseProductResult dense,
        IReadOnlyList<DroneCameraPose>? cameras = null,
        IReadOnlyList<DronePhoto>? photos = null,
        double contourIntervalM = 0.5,
        string? exportDirectory = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (dense is null || !dense.Success || dense.Dsm is null || dense.Dtm is null)
            return Fail("Brak produktów dense (DSM/DTM) — uruchom Dense.");

        PointCloudProgress.Report(progress, "Post-flight: NMPT…", 0.1, "post-flight");
        var dsm = dense.Dsm;
        var dtm = dense.Dtm;
        var nmpt = BuildNmpt(dsm, dtm);
        // Gdy klasyfikacja gruntu ≈ DSM (brak CHM), wzmocnij DTM morfologicznie → NMPT/CHM
        if (NmptStats(nmpt).Max < 0.25)
        {
            dtm = MorphologicalGround(dsm, radius: 4);
            nmpt = BuildNmpt(dsm, dtm);
        }

        PointCloudProgress.Report(progress, "Post-flight: hillshade/slope…", 0.2, "post-flight");
        var hill = SurfaceVolumeService.ComputeHillshade(dsm);
        var aspect = SurfaceVolumeService.ComputeAspect(dsm);
        var slope = ComputeSlopeDegrees(dsm);

        PointCloudProgress.Report(progress, "Post-flight: TIN + mesh…", 0.35, "post-flight");
        var tin = TinSurfaceBuilder.FromHeightGrid(dtm, name: "Post-flight DTM TIN", stride: 2, ct: ct);
        var mesh = DroneMeshBuilder.FromDsm(dsm, stride: 2);
        if (mesh.Success)
            mesh = DroneMeshBuilder.Cleanup(mesh).Mesh;

        PointCloudProgress.Report(progress, "Post-flight: chmura LOD / filtr…", 0.5, "post-flight");
        PointCloudBuffer? cloud = dense.DenseCloud;
        PointCloudBuffer? lod = cloud is { Count: > 0 }
            ? DecimateLod(cloud, "medium")
            : null;
        PointCloudBuffer? filtered = cloud is { Count: > 0 }
            ? Phase9WrapUpService.FilterByLocalDensity(cloud, cellMeters: Math.Max(dsm.CellSize, 0.5), minNeighbors: 2)
            : null;
        HeightGrid? density = cloud is { Count: > 0 }
            ? BuildDensityMap(cloud, dsm)
            : null;

        PointCloudProgress.Report(progress, "Post-flight: kontury…", 0.65, "post-flight");
        ContourService.ContourResult? contours = null;
        int labels = 0;
        try
        {
            var ctr = Phase9WrapUpService.ContoursFromDsm(dsm, Math.Max(0.1, contourIntervalM), "postflight-contours");
            contours = ctr;
            // labels need a DrawingDocument — count mid-vertices as proxy
            labels = ctr.Polylines.Count;
        }
        catch
        {
            // empty DEM edge case
        }

        PointCloudProgress.Report(progress, "Post-flight: volume / QA…", 0.75, "post-flight");
        var vol = SurfaceVolumeService.Compute(dsm, baseLevel: dtm.MinH);
        var (nmptMean, nmptMax) = NmptStats(nmpt);
        double holePct = DsmDtmHolePercent(dsm, dtm);

        double meanGsd = 0;
        int fpCount = 0;
        double coverage = 0;
        if (cameras is { Count: > 0 } && photos is { Count: > 0 })
        {
            var qa = DroneQaService.Build(cameras, photos, Array.Empty<DroneGcp>(), null, dsm);
            meanGsd = qa.MeanGsdCm;
            fpCount = qa.FootprintCount;
            coverage = qa.CoverageRatio;
        }

        DroneOrthoImage? ortho = dense.Ortho;
        if (ortho is { Rgba.Length: > 0 })
        {
            try
            {
                var balanced = Phase9WrapUpService.OrthoColorBalanceRgb(
                    ortho.Rgba, ortho.Width, ortho.Height, hasAlpha: true);
                ortho = new DroneOrthoImage
                {
                    Width = ortho.Width,
                    Height = ortho.Height,
                    OriginX = ortho.OriginX,
                    OriginY = ortho.OriginY,
                    PixelSizeX = ortho.PixelSizeX,
                    PixelSizeY = ortho.PixelSizeY,
                    Rgba = balanced,
                    Source = (ortho.Source ?? "") + " +color-balance"
                };
            }
            catch
            {
                // keep original
            }
        }

        var products = new List<string>
        {
            "dense-cloud", "dsm", "dtm", "nmpt", "tin", "mesh",
            "hillshade", "slope", "aspect", "contours", "volume"
        };
        if (lod is not null) products.Add("cloud-lod");
        if (filtered is not null) products.Add("cloud-density-filter");
        if (density is not null) products.Add("density-map");
        if (ortho is not null) products.Add("ortho");
        if (fpCount > 0) products.Add("footprints");

        var result = new DronePostFlightProductResult
        {
            Success = true,
            DenseCloud = cloud,
            DenseCloudLod = lod,
            FilteredCloud = filtered,
            Dsm = dsm,
            Dtm = dtm,
            Nmpt = nmpt,
            Hillshade = hill,
            SlopeDeg = slope,
            AspectDeg = aspect,
            DensityMap = density,
            Ortho = ortho,
            Tin = tin,
            Mesh = mesh,
            ContourPolylineCount = contours is { } c0 ? c0.Polylines.Count : 0,
            ContourLabelCount = labels,
            ContoursSummary = contours is { } c1 ? c1.Summary : "",
            VolumeCutM3 = vol.VolumeAboveM3,
            VolumeFillM3 = vol.VolumeBelowM3,
            VolumeNetM3 = vol.VolumeNetM3,
            NmptMeanM = nmptMean,
            NmptMaxM = nmptMax,
            DsmDtmHolePct = holePct,
            MeanGsdCm = meanGsd,
            CoverageRatio = coverage,
            FootprintCount = fpCount,
            ProductIds = products
        };

        var report = new StringBuilder();
        report.AppendLine("=== Post-flight products (po złożeniu nalotu) ===");
        report.AppendLine(CultureInfo.InvariantCulture,
            $"DSM {dsm.Columns}×{dsm.Rows} @ {dsm.CellSize:F3} m · H {dsm.MinH:F2}…{dsm.MaxH:F2}");
        report.AppendLine(CultureInfo.InvariantCulture,
            $"DTM H {dtm.MinH:F2}…{dtm.MaxH:F2} · NMPT mean={nmptMean:F2} max={nmptMax:F2} m · holes={holePct:F1}%");
        report.AppendLine(tin.Summary);
        report.AppendLine(mesh.Summary);
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Volume (base=DTM min): above={vol.VolumeAboveM3:F1} below={vol.VolumeBelowM3:F1} net={vol.VolumeNetM3:F1} m³");
        if (contours is { } cRep)
            report.AppendLine(cRep.Summary);
        if (meanGsd > 0)
            report.AppendLine(CultureInfo.InvariantCulture,
                $"GSD≈{meanGsd:F2} cm · footprints={fpCount} · coverage={coverage:P0}");
        report.AppendLine("Products: " + string.Join(", ", products));
        result.ReportText = report.ToString();
        result.Summary =
            $"Post-flight: {products.Count} produktów · NMPT max={nmptMax:F1} m · mesh={mesh.TriangleCount} tri · kontury={result.ContourPolylineCount}";

        result.ManifestJson = BuildManifest(result);

        if (!string.IsNullOrWhiteSpace(exportDirectory))
        {
            PointCloudProgress.Report(progress, "Post-flight: eksport pakietu…", 0.9, "post-flight");
            result.WrittenFiles = ExportPackage(result, dense, cameras, exportDirectory!, ct);
        }

        PointCloudProgress.Report(progress, "Post-flight OK", 1, "post-flight");
        return result;
    }

    /// <summary>Z gotowej chmury punktów (np. dense LAZ / LiDAR) bez sesji dense.</summary>
    public static DronePostFlightProductResult BuildFromCloud(
        PointCloudBuffer cloud,
        double? cellSizeMeters = null,
        double contourIntervalM = 0.5,
        string? exportDirectory = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (cloud.Count < 50)
            return Fail("Za mało punktów w chmurze do produktów post-flight.");

        PointCloudProgress.Report(progress, "Post-flight cloud: DSM/DTM…", 0.15, "post-flight");
        var b = cloud.Bounds;
        double cell = cellSizeMeters ?? Math.Clamp(Math.Max(b.SizeX, b.SizeY) / 100.0, 0.2, 5.0);
        double minX = b.MinX, minY = b.MinY;
        int cols = Math.Max(8, (int)Math.Ceiling(b.SizeX / cell) + 1);
        int rows = Math.Max(8, (int)Math.Ceiling(b.SizeY / cell) + 1);

        PointCloudClassifier.Classify(cloud, ClassificationMethodId.GeoAppHybrid, cellSizeMeters: Math.Max(cell * 2, 1), ct: ct);
        var dsm = GridFromCloud(cloud, minX, minY, cell, cols, rows, maxZ: true);
        var dtm = GridFromCloud(cloud, minX, minY, cell, cols, rows, maxZ: false, groundOnly: true);
        if (CountValid(dtm) < CountValid(dsm) / 4)
            dtm = MorphologicalGround(dsm);

        var dense = new DroneDenseProductResult
        {
            Success = true,
            DenseCloud = cloud,
            DensePointCount = cloud.Count,
            Dsm = dsm,
            Dtm = dtm,
            CellSizeM = cell,
            Summary = "cloud→dense wrapper"
        };
        return BuildFromDense(dense, null, null, contourIntervalM, exportDirectory, progress, ct);
    }

    public static PointCloudBuffer DecimateLod(PointCloudBuffer src, string preset)
    {
        int target = preset.ToLowerInvariant() switch
        {
            "preview" or "low" => Math.Min(src.Count, 25_000),
            "high" => Math.Min(src.Count, 400_000),
            _ => Math.Min(src.Count, 100_000)
        };
        int step = Math.Max(1, src.Count / Math.Max(1, target));
        var dst = new PointCloudBuffer
        {
            Name = $"{src.Name} [LOD {preset}]",
            ScannerKind = src.ScannerKind
        };
        dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        for (int i = 0; i < src.Count; i += step)
        {
            float intensity = src.HasIntensity && i < src.Intensity.Length ? src.Intensity[i] : 0;
            byte r = src.HasRgb && i < src.R.Length ? src.R[i] : (byte)128;
            byte g = src.HasRgb && i < src.G.Length ? src.G[i] : (byte)128;
            byte b = src.HasRgb && i < src.B.Length ? src.B[i] : (byte)128;
            dst.AddWorldPoint(
                src.OriginX + src.X[i], src.OriginY + src.Y[i], src.OriginZ + src.Z[i],
                intensity, r, g, b,
                time: null,
                classification: src.HasClassification && i < src.Classification.Length
                    ? src.Classification[i]
                    : AsprsClassification.Unclassified);
        }
        return dst;
    }

    public static HeightGrid BuildNmpt(HeightGrid dsm, HeightGrid dtm)
    {
        int rows = Math.Min(dsm.Rows, dtm.Rows);
        int cols = Math.Min(dsm.Columns, dtm.Columns);
        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!dsm.HasValue[r, c] || !dtm.HasValue[r, c]) continue;
            double h = dsm.Values[r, c] - dtm.Values[r, c];
            if (!double.IsFinite(h)) continue;
            // clamp noise below ground
            if (h < -0.05) h = 0;
            values[r, c] = h;
            has[r, c] = true;
            min = Math.Min(min, h);
            max = Math.Max(max, h);
        }

        return new HeightGrid
        {
            OriginX = dsm.OriginX,
            OriginY = dsm.OriginY,
            CellSize = dsm.CellSize,
            Columns = cols,
            Rows = rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(min) ? min : 0,
            MaxH = double.IsFinite(max) ? max : 0,
            Source = "NMPT = DSM − DTM"
        };
    }

    public static HeightGrid ComputeSlopeDegrees(HeightGrid grid)
    {
        var values = new double[grid.Rows, grid.Columns];
        var has = new bool[grid.Rows, grid.Columns];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        double cs = grid.CellSize;
        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c] || cs <= 0) continue;
            double dzdx = 0, dzdy = 0;
            bool okX = false, okY = false;
            if (c > 0 && c < grid.Columns - 1 && grid.HasValue[r, c - 1] && grid.HasValue[r, c + 1])
            {
                dzdx = (grid.Values[r, c + 1] - grid.Values[r, c - 1]) / (2 * cs);
                okX = true;
            }
            if (r > 0 && r < grid.Rows - 1 && grid.HasValue[r - 1, c] && grid.HasValue[r + 1, c])
            {
                dzdy = (grid.Values[r + 1, c] - grid.Values[r - 1, c]) / (2 * cs);
                okY = true;
            }
            if (!okX || !okY) continue;
            double deg = Math.Atan(Math.Sqrt(dzdx * dzdx + dzdy * dzdy)) * 180.0 / Math.PI;
            values[r, c] = deg;
            has[r, c] = true;
            min = Math.Min(min, deg);
            max = Math.Max(max, deg);
        }

        return new HeightGrid
        {
            OriginX = grid.OriginX,
            OriginY = grid.OriginY,
            CellSize = grid.CellSize,
            Columns = grid.Columns,
            Rows = grid.Rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(min) ? min : 0,
            MaxH = double.IsFinite(max) ? max : 0,
            Source = "Slope degrees"
        };
    }

    // ── helpers ────────────────────────────────────────────────────────────

    static List<string> ExportPackage(
        DronePostFlightProductResult result,
        DroneDenseProductResult dense,
        IReadOnlyList<DroneCameraPose>? cameras,
        string directory,
        CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var written = new List<string>();

        var export = DroneProductExporter.ExportDenseAsync(dense, directory, ct).GetAwaiter().GetResult();
        written.AddRange(export.Written);

        if (result.Nmpt is not null)
        {
            string p = Path.Combine(directory, "nmpt");
            DroneProductExporter.WriteHeightGridAsync(result.Nmpt, p, ct).GetAwaiter().GetResult();
            written.Add(p + ".tif.png");
            written.Add(p + ".tfw");
            written.Add(p + ".asc");
        }
        if (result.Hillshade is not null)
        {
            string p = Path.Combine(directory, "hillshade");
            DroneProductExporter.WriteHeightGridAsync(result.Hillshade, p, ct).GetAwaiter().GetResult();
            written.Add(p + ".tif.png");
        }
        if (result.SlopeDeg is not null)
        {
            string p = Path.Combine(directory, "slope");
            DroneProductExporter.WriteHeightGridAsync(result.SlopeDeg, p, ct).GetAwaiter().GetResult();
            written.Add(p + ".tif.png");
        }
        if (result.AspectDeg is not null)
        {
            string p = Path.Combine(directory, "aspect");
            DroneProductExporter.WriteHeightGridAsync(result.AspectDeg, p, ct).GetAwaiter().GetResult();
            written.Add(p + ".tif.png");
        }
        if (result.DensityMap is not null)
        {
            string p = Path.Combine(directory, "density");
            DroneProductExporter.WriteHeightGridAsync(result.DensityMap, p, ct).GetAwaiter().GetResult();
            written.Add(p + ".tif.png");
        }
        if (result.Mesh is { Success: true })
        {
            string obj = Path.Combine(directory, "mesh-postflight.obj");
            DroneMeshBuilder.ExportObjAsync(result.Mesh, obj, ct).GetAwaiter().GetResult();
            written.Add(obj);
        }
        if (result.DenseCloudLod is { Count: > 0 })
        {
            string laz = Path.Combine(directory, "dense-lod.laz");
            PointCloudLazIo.SaveLazAsync(result.DenseCloudLod, laz, compress: true, ct).GetAwaiter().GetResult();
            written.Add(laz);
        }
        if (cameras is { Count: > 0 })
        {
            string csv = Path.Combine(directory, "cameras.csv");
            DroneProductExporter.ExportCamerasCsvAsync(cameras, csv, ct).GetAwaiter().GetResult();
            written.Add(csv);
            try
            {
                var rows = cameras.Select(c =>
                {
                    string name = string.IsNullOrWhiteSpace(c.FileName) ? c.PhotoId + ".jpg" : c.FileName;
                    return (name, 1000.0, 1000.0, 640.0, 360.0, 1280, 720, 1.0, 0.0, 0.0, 0.0, c.X, c.Y, c.Z);
                }).ToList();
                Phase9WrapUpService.ExportColmapCamerasLite(directory, rows);
                written.Add(Path.Combine(directory, "cameras.txt"));
                written.Add(Path.Combine(directory, "images.txt"));
            }
            catch
            {
                // optional
            }
        }

        string reportPath = Path.Combine(directory, "post-flight-report.txt");
        File.WriteAllText(reportPath, result.ReportText, Encoding.UTF8);
        written.Add(reportPath);

        string manifestPath = Path.Combine(directory, "post-flight-manifest.json");
        File.WriteAllText(manifestPath, result.ManifestJson, Encoding.UTF8);
        written.Add(manifestPath);

        return written.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string BuildManifest(DronePostFlightProductResult r)
    {
        var obj = new
        {
            success = r.Success,
            summary = r.Summary,
            products = r.ProductIds,
            nmptMeanM = r.NmptMeanM,
            nmptMaxM = r.NmptMaxM,
            holePct = r.DsmDtmHolePct,
            volumeNetM3 = r.VolumeNetM3,
            contours = r.ContourPolylineCount,
            meshTriangles = r.Mesh?.TriangleCount ?? 0,
            meanGsdCm = r.MeanGsdCm,
            coverage = r.CoverageRatio,
            footprints = r.FootprintCount
        };
        return JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true });
    }

    static (double Mean, double Max) NmptStats(HeightGrid nmpt)
    {
        double sum = 0, max = 0;
        int n = 0;
        for (int r = 0; r < nmpt.Rows; r++)
        for (int c = 0; c < nmpt.Columns; c++)
        {
            if (!nmpt.HasValue[r, c]) continue;
            double v = nmpt.Values[r, c];
            sum += v;
            max = Math.Max(max, v);
            n++;
        }
        return (n > 0 ? sum / n : 0, max);
    }

    static double DsmDtmHolePercent(HeightGrid dsm, HeightGrid dtm)
    {
        int dsmN = 0, both = 0;
        int rows = Math.Min(dsm.Rows, dtm.Rows);
        int cols = Math.Min(dsm.Columns, dtm.Columns);
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!dsm.HasValue[r, c]) continue;
            dsmN++;
            if (dtm.HasValue[r, c]) both++;
        }
        if (dsmN == 0) return 100;
        return 100.0 * (1.0 - both / (double)dsmN);
    }

    static HeightGrid BuildDensityMap(PointCloudBuffer cloud, HeightGrid template)
    {
        var values = new double[template.Rows, template.Columns];
        var has = new bool[template.Rows, template.Columns];
        double ox = cloud.OriginX, oy = cloud.OriginY;
        double cell = template.CellSize;
        double max = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            int c = (int)Math.Floor((ox + cloud.X[i] - template.OriginX) / cell);
            int r = (int)Math.Floor((oy + cloud.Y[i] - template.OriginY) / cell);
            if (c < 0 || r < 0 || c >= template.Columns || r >= template.Rows) continue;
            values[r, c] += 1;
            has[r, c] = true;
            max = Math.Max(max, values[r, c]);
        }
        return new HeightGrid
        {
            OriginX = template.OriginX,
            OriginY = template.OriginY,
            CellSize = cell,
            Columns = template.Columns,
            Rows = template.Rows,
            Values = values,
            HasValue = has,
            MinH = 0,
            MaxH = max,
            Source = "Point density (pts/cell)"
        };
    }

    static HeightGrid GridFromCloud(
        PointCloudBuffer cloud, double minX, double minY, double cell, int cols, int rows,
        bool maxZ, bool groundOnly = false)
    {
        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
            values[r, c] = maxZ ? double.NegativeInfinity : double.PositiveInfinity;

        double ox = cloud.OriginX, oy = cloud.OriginY, oz = cloud.OriginZ;
        for (int i = 0; i < cloud.Count; i++)
        {
            if (groundOnly && cloud.HasClassification
                && cloud.Classification[i] != AsprsClassification.Ground)
                continue;
            int c = (int)Math.Floor((ox + cloud.X[i] - minX) / cell);
            int r = (int)Math.Floor((oy + cloud.Y[i] - minY) / cell);
            if (c < 0 || r < 0 || c >= cols || r >= rows) continue;
            double z = oz + cloud.Z[i];
            if (maxZ)
            {
                if (z > values[r, c]) { values[r, c] = z; has[r, c] = true; }
            }
            else
            {
                if (z < values[r, c]) { values[r, c] = z; has[r, c] = true; }
            }
        }

        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!has[r, c]) continue;
            minH = Math.Min(minH, values[r, c]);
            maxH = Math.Max(maxH, values[r, c]);
        }

        return new HeightGrid
        {
            OriginX = minX,
            OriginY = minY,
            CellSize = cell,
            Columns = cols,
            Rows = rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(minH) ? minH : 0,
            MaxH = double.IsFinite(maxH) ? maxH : 0,
            Source = maxZ ? "DSM from cloud" : "DTM from cloud"
        };
    }

    static HeightGrid MorphologicalGround(HeightGrid dsm, int radius = 2)
    {
        var values = new double[dsm.Rows, dsm.Columns];
        var has = new bool[dsm.Rows, dsm.Columns];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        int rad = Math.Max(1, radius);
        for (int r = 0; r < dsm.Rows; r++)
        for (int c = 0; c < dsm.Columns; c++)
        {
            if (!dsm.HasValue[r, c]) continue;
            double m = dsm.Values[r, c];
            for (int dr = -rad; dr <= rad; dr++)
            for (int dc = -rad; dc <= rad; dc++)
            {
                int rr = r + dr, cc = c + dc;
                if (rr < 0 || cc < 0 || rr >= dsm.Rows || cc >= dsm.Columns) continue;
                if (!dsm.HasValue[rr, cc]) continue;
                m = Math.Min(m, dsm.Values[rr, cc]);
            }
            values[r, c] = m;
            has[r, c] = true;
            min = Math.Min(min, m);
            max = Math.Max(max, m);
        }
        return new HeightGrid
        {
            OriginX = dsm.OriginX,
            OriginY = dsm.OriginY,
            CellSize = dsm.CellSize,
            Columns = dsm.Columns,
            Rows = dsm.Rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(min) ? min : 0,
            MaxH = double.IsFinite(max) ? max : 0,
            Source = "DTM morphological from DSM"
        };
    }

    static int CountValid(HeightGrid g)
    {
        int n = 0;
        for (int r = 0; r < g.Rows; r++)
        for (int c = 0; c < g.Columns; c++)
            if (g.HasValue[r, c]) n++;
        return n;
    }

    static DronePostFlightProductResult Fail(string msg) => new()
    {
        Success = false,
        Summary = msg,
        ReportText = msg
    };
}
