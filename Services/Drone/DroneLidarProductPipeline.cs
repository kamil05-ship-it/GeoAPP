using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.PointCloud;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Pipeline produktów z payloadu LiDAR na dronie → chmura / DSM / DTM / TIN / mesh.
/// Osobny od modułu Skanery (TLS/MLS), ale reuse <see cref="PointCloudClassifier"/>,
/// <see cref="PointCloudProcessingPipeline"/> (tor ALS-like) i <see cref="TinSurfaceBuilder"/>.
/// </summary>
public static class DroneLidarProductPipeline
{
    public static async Task<DroneLidarProductResult> ProcessFileAsync(
        string lazOrLasPath,
        string? payloadHint = null,
        double? cellSizeMeters = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        PointCloudProgress.Report(progress, "Drone LiDAR: odczyt…", 0.05, "drone-lidar");
        var cloud = await PointCloudLazIo.LoadAsync(lazOrLasPath, progress: null, ct: ct)
            .ConfigureAwait(false);
        cloud.Name = "drone-lidar-payload";
        cloud.SourcePath = lazOrLasPath;
        // Aerial-like path — nie TLS/MLS session
        cloud.ScannerKind = ScannerKind.Als;
        return await ProcessCloudAsync(cloud, payloadHint, cellSizeMeters, progress, ct)
            .ConfigureAwait(false);
    }

    public static async Task<DroneLidarProductResult> ProcessCloudAsync(
        PointCloudBuffer cloud,
        string? payloadHint = null,
        double? cellSizeMeters = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(
                () => ProcessCloud(cloud, payloadHint, cellSizeMeters, progress, ct), ct)
            .ConfigureAwait(false);
    }

    public static DroneLidarProductResult ProcessCloud(
        PointCloudBuffer cloud,
        string? payloadHint = null,
        double? cellSizeMeters = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (cloud.Count < 10)
        {
            return new DroneLidarProductResult
            {
                Success = false,
                Summary = "Za mało punktów w produkcie LiDAR drona.",
                IsDroneMountedPayload = true
            };
        }

        var payload = DroneLidarPayloadCatalog.Match(
            payloadHint, cloud.Name, cloud.SourcePath);
        cloud.ScannerKind = ScannerKind.Als;
        PointCloudProgress.Report(progress, VehicleAlsUasQa.PhotoVsLidarFlight(lidarPayload: true), 0.12, "drone-lidar");

        PointCloudProgress.Report(progress, "Drone LiDAR: strip/ALS-lite…", 0.15, "drone-lidar");
        var processed = PointCloudProcessingPipeline.Process(
            cloud, ScannerKind.Als, progress: progress, ct: ct);
        var world = processed.AlignedCloud;

        PointCloudProgress.Report(progress, "Drone LiDAR: klasyfikacja…", 0.4, "drone-lidar");
        var cls = PointCloudClassifier.Classify(
            world, ClassificationMethodId.GeoAppHybrid, cellSizeMeters: 2.0, ct: ct);
        int ground = 0;
        if (world.HasClassification)
        {
            for (int i = 0; i < world.Count; i++)
                if (world.Classification[i] == AsprsClassification.Ground) ground++;
        }

        var b = world.Bounds;
        double cell = cellSizeMeters ?? Math.Clamp(Math.Max(b.SizeX, b.SizeY) / 120.0, 0.25, 5.0);
        double minX = b.MinX;
        double minY = b.MinY;
        int cols = Math.Max(8, (int)Math.Ceiling(b.SizeX / cell) + 1);
        int rows = Math.Max(8, (int)Math.Ceiling(b.SizeY / cell) + 1);

        PointCloudProgress.Report(progress, "Drone LiDAR: DSM/DTM…", 0.6, "drone-lidar");
        var dsm = GridFromCloud(world, minX, minY, cell, cols, rows, maxZ: true);
        var dtm = GridFromCloud(world, minX, minY, cell, cols, rows, maxZ: false, groundOnly: true);
        if (CountValid(dtm) < CountValid(dsm) / 4)
            dtm = MorphologicalGround(dsm);

        PointCloudProgress.Report(progress, "Drone LiDAR: TIN + mesh…", 0.8, "drone-lidar");
        var tin = TinSurfaceBuilder.FromHeightGrid(dtm, name: "Drone LiDAR DTM TIN", stride: 2, ct: ct);
        var mesh = DroneMeshBuilder.FromDsm(dsm, stride: 2);

        var sb = new StringBuilder();
        sb.AppendLine("Drone-mounted LiDAR payload → models (not TLS/MLS scanner module)");
        sb.AppendLine(VehicleAlsUasQa.PhotoVsLidarFlight(lidarPayload: true));
        sb.AppendLine(VehicleAlsUasQa.LidarDensityVsHeight(aglM: 80, densityPerM2: world.Count / Math.Max(1, b.SizeX * b.SizeY)));
        sb.AppendLine($"DTM rozdzielczość jawna: {cell:F2} m");
        bool canopy = world.HasClassification && ground < world.Count * 0.15;
        sb.AppendLine(VehicleAlsUasQa.ForestTrunkWarning(canopyOnly: canopy));
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"points={world.Count:N0} ground≈{ground:N0} ({cls.GroundFraction:P0})");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"cell={cell:F2} m · DSM valid={CountValid(dsm)} · DTM valid={CountValid(dtm)}");
        sb.AppendLine(tin.Summary);
        sb.AppendLine(mesh.Summary);
        if (payload is not null)
            sb.AppendLine($"payload={payload.DisplayName} ({payload.Id})");
        foreach (string line in processed.LogLines.Take(8))
            sb.AppendLine("als: " + line);

        PointCloudProgress.Report(progress, "Drone LiDAR OK", 1, "drone-lidar");
        return new DroneLidarProductResult
        {
            Success = true,
            Summary =
                $"LiDAR drona→model: {world.Count:N0} pkt · DSM/DTM · TIN {tin.Model.Triangles.Count:N0} tri · {mesh.TriangleCount:N0} mesh",
            ReportText = sb.ToString(),
            PayloadPresetId = payload?.Id,
            PayloadPresetName = payload?.DisplayName,
            PointCount = world.Count,
            GroundPointCount = ground,
            CellSizeM = cell,
            Cloud = world,
            Dsm = dsm,
            Dtm = dtm,
            Tin = tin.Model,
            Mesh = mesh,
            IsDroneMountedPayload = true
        };
    }

    /// <summary>Syntetyczna chmura UAS LiDAR do smoke.</summary>
    public static PointCloudBuffer CreateSyntheticPayloadCloud(int count = 2500)
    {
        var cloud = new PointCloudBuffer
        {
            Name = "synthetic-zenmuse-l2-lidar",
            ScannerKind = ScannerKind.Als,
            SourcePath = "synthetic://dji-zenmuse-l2-lidar"
        };
        cloud.SetOrigin(1000, 2000, 50);
        var rng = new Random(42);
        for (int i = 0; i < count; i++)
        {
            double x = rng.NextDouble() * 80;
            double y = rng.NextDouble() * 60;
            bool veg = x > 40 && y > 30;
            double z = (veg ? 8 + rng.NextDouble() * 6 : rng.NextDouble() * 0.4)
                       + 0.02 * Math.Sin(x * 0.2) + 0.02 * Math.Cos(y * 0.15);
            cloud.AddLocalPoint((float)x, (float)y, (float)z, intensity: (float)(0.2 + rng.NextDouble()));
        }
        return cloud;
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
            Source = maxZ ? "drone-lidar-DSM" : "drone-lidar-DTM"
        };
    }

    private static HeightGrid MorphologicalGround(HeightGrid dsm)
    {
        int rows = dsm.Rows, cols = dsm.Columns;
        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        int rad = 2;
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!dsm.HasValue[r, c]) continue;
            double m = dsm.Values[r, c];
            for (int dr = -rad; dr <= rad; dr++)
            for (int dc = -rad; dc <= rad; dc++)
            {
                int rr = r + dr, cc = c + dc;
                if (rr < 0 || cc < 0 || rr >= rows || cc >= cols || !dsm.HasValue[rr, cc]) continue;
                if (dsm.Values[rr, cc] < m) m = dsm.Values[rr, cc];
            }
            values[r, c] = m;
            has[r, c] = true;
            if (m < minH) minH = m;
            if (m > maxH) maxH = m;
        }
        if (!double.IsFinite(minH)) { minH = 0; maxH = 1; }
        return new HeightGrid
        {
            OriginX = dsm.OriginX, OriginY = dsm.OriginY, CellSize = dsm.CellSize,
            Columns = cols, Rows = rows, Values = values, HasValue = has,
            MinH = minH, MaxH = maxH, Source = "drone-lidar-DTM-morph"
        };
    }

    private static int CountValid(HeightGrid g)
    {
        int n = 0;
        for (int r = 0; r < g.Rows; r++)
        for (int c = 0; c < g.Columns; c++)
            if (g.HasValue[r, c]) n++;
        return n;
    }
}
