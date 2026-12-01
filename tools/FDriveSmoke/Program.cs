using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;
using GeoAPP.Services.PointCloud;
using SkiaSharp;

static string Arg(string[] args, string name, string fallback)
{
    for (int i = 0; i < args.Length - 1; i++)
        if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    return fallback;
}

var report = new StringBuilder();
void Log(string s)
{
    Console.WriteLine(s);
    report.AppendLine(s);
}

PointCloudBuffer MakeDemoCloud(string name)
{
    var cloud = new PointCloudBuffer { Name = name };
    var rng = new Random(99);
    for (int i = 0; i < 4000; i++)
        cloud.AddWorldPoint(rng.NextDouble() * 40, rng.NextDouble() * 40, rng.NextDouble() * 0.1, intensity: 120);
    for (int i = 0; i < 2000; i++)
        cloud.AddWorldPoint(10 + rng.NextDouble() * 8, 10 + rng.NextDouble() * 8, 1 + rng.NextDouble() * 10, intensity: 160);
    for (int i = 0; i < 2000; i++)
        cloud.AddWorldPoint(25 + rng.NextDouble() * 10, 20 + rng.NextDouble() * 10, 0.5 + rng.NextDouble() * 8, intensity: 50);
    return cloud;
}

// GPS track import + trajectory alignment (NMEA / GPX / CSV)
if (args.Any(a => a.Equals("--gps-align", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP GPS trajectory align smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    string tmp = Path.Combine(Path.GetTempPath(), "GeoAPP", "gps-align-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmp);

    // Synthetic local + GPS with known offset
    var (local, gpsSamples, trueOff) = GpsTrajectoryAligner.CreateSyntheticDemo(40, 3.5);
    Log($"synthetic local={local.Count} gps={gpsSamples.Count} trueΔt={trueOff:F2}s");

    // Write NMEA (RMC+GGA), GPX, CSV and re-import (base 2024-06-01 so NMEA yy→2000+)
    var day0 = new DateTimeOffset(2024, 6, 1, 12, 0, 0, TimeSpan.Zero);
    string nmeaPath = Path.Combine(tmp, "track.nmea");
    var nmea = new StringBuilder();
    foreach (var s in gpsSamples)
    {
        var utc = day0.AddSeconds(s.TimeSeconds);
        // HHmmss.ss — nie używać ToString("HHmmss.00") (".00" to literał, gubi ułamki → kolizje RMC)
        double todSec = utc.TimeOfDay.TotalSeconds;
        int hh = (int)(todSec / 3600.0);
        int mm = (int)((todSec - hh * 3600.0) / 60.0);
        double ss = todSec - hh * 3600.0 - mm * 60.0;
        string tod = $"{hh:D2}{mm:D2}{ss.ToString("00.00", CultureInfo.InvariantCulture)}";
        string date = utc.ToString("ddMMyy", CultureInfo.InvariantCulture);
        double latAbs = Math.Abs(s.LatitudeDeg);
        int latD = (int)latAbs;
        double latM = (latAbs - latD) * 60.0;
        string latStr = (latD * 100 + latM).ToString("0000.0000", CultureInfo.InvariantCulture);
        double lonAbs = Math.Abs(s.LongitudeDeg);
        int lonD = (int)lonAbs;
        double lonM = (lonAbs - lonD) * 60.0;
        string lonStr = (lonD * 100 + lonM).ToString("00000.0000", CultureInfo.InvariantCulture);
        string ns = s.LatitudeDeg >= 0 ? "N" : "S";
        string ew = s.LongitudeDeg >= 0 ? "E" : "W";
        nmea.AppendLine($"$GPRMC,{tod},A,{latStr},{ns},{lonStr},{ew},0.0,0.0,{date},,,A*00");
        nmea.AppendLine($"$GPGGA,{tod},{latStr},{ns},{lonStr},{ew},1,08,1.0,{s.AltitudeM.ToString("F1", CultureInfo.InvariantCulture)},M,0.0,M,,*00");
    }
    await File.WriteAllTextAsync(nmeaPath, nmea.ToString());

    string gpxPath = Path.Combine(tmp, "track.gpx");
    var gpx = new StringBuilder();
    gpx.AppendLine("""<?xml version="1.0" encoding="UTF-8"?><gpx version="1.1"><trk><name>smoke</name><trkseg>""");
    foreach (var s in gpsSamples)
    {
        var utc = day0.AddSeconds(s.TimeSeconds);
        gpx.AppendLine(
            $"<trkpt lat=\"{s.LatitudeDeg.ToString(CultureInfo.InvariantCulture)}\" lon=\"{s.LongitudeDeg.ToString(CultureInfo.InvariantCulture)}\">" +
            $"<ele>{s.AltitudeM.ToString(CultureInfo.InvariantCulture)}</ele>" +
            $"<time>{utc:yyyy-MM-ddTHH:mm:ssZ}</time></trkpt>");
    }
    gpx.AppendLine("</trkseg></trk></gpx>");
    await File.WriteAllTextAsync(gpxPath, gpx.ToString());

    string csvPath = Path.Combine(tmp, "track.csv");
    var csv = new StringBuilder();
    csv.AppendLine("time,lat,lon,alt");
    foreach (var s in gpsSamples)
        csv.AppendLine(string.Join(',',
            s.TimeSeconds.ToString(CultureInfo.InvariantCulture),
            s.LatitudeDeg.ToString(CultureInfo.InvariantCulture),
            s.LongitudeDeg.ToString(CultureInfo.InvariantCulture),
            s.AltitudeM.ToString(CultureInfo.InvariantCulture)));
    await File.WriteAllTextAsync(csvPath, csv.ToString());

    var nmeaLoad = GpsTrackImporter.Load(nmeaPath);
    var gpxLoad = GpsTrackImporter.Load(gpxPath);
    var csvLoad = GpsTrackImporter.Load(csvPath);
    Log($"import NMEA={nmeaLoad.Samples.Count} ({nmeaLoad.Format}) GPX={gpxLoad.Samples.Count} CSV={csvLoad.Samples.Count}");
    if (nmeaLoad.Samples.Count < 10 || gpxLoad.Samples.Count < 10 || csvLoad.Samples.Count < 10)
        throw new Exception("GPS import too few samples");

    var cloud = PointCloudBuffer.CreateSynthetic(3_000, kind: ScannerKind.Mls);
    for (int i = 0; i < local.Count; i += 5)
        cloud.AddWorldPoint(local[i].X, local[i].Y, local[i].Z + 1, intensity: 180);
    cloud.Trim();

    var align = GpsTrajectoryAligner.Align(local, csvLoad.Samples, cloud, new GpsTrajectoryAligner.Options
    {
        Mode = GpsTrajectoryAligner.AlignMode.Similarity,
        AutoTimeOffset = true,
        TimeScale = 1.0
    });
    Log(align.Summary);
    foreach (var line in align.LogLines) Log("  " + line);
    if (align.AlignedTrajectory.Count != local.Count)
        throw new Exception("aligned traj count mismatch");
    if (Math.Abs(align.TimeOffsetSec - trueOff) > 1.0)
        throw new Exception($"auto offset {align.TimeOffsetSec:F2} far from truth {trueOff:F2}");
    if (align.RmseMeters > 0.5)
        throw new Exception($"RMSE too high: {align.RmseMeters:F3}");
    if (align.TransformedCloud is null || align.TransformedCloud.Count == 0)
        throw new Exception("cloud not transformed");

    // NMEA/GPX use absolute UTC — map local times onto the same epoch for snap
    double nmeaT0 = nmeaLoad.Samples[0].TimeSeconds;
    var localAbs = local.Select(p => new TrajectoryPose
    {
        Time = nmeaT0 - trueOff + p.Time,
        X = p.X, Y = p.Y, Z = p.Z,
        Yaw = p.Yaw, Pitch = p.Pitch, Roll = p.Roll,
        Label = p.Label
    }).ToList();
    var snap = GpsTrajectoryAligner.Align(localAbs, nmeaLoad.Samples, null, new GpsTrajectoryAligner.Options
    {
        Mode = GpsTrajectoryAligner.AlignMode.Snap,
        AutoTimeOffset = true
    });
    Log("snap: " + snap.Summary);
    if (snap.AlignedTrajectory.Count < 2) throw new Exception("snap failed");

    // Persist trajectory CSV like project archive
    string trajOut = Path.Combine(tmp, "aligned_trajectory.csv");
    await PointCloudIo.SaveTrajectoryCsvAsync(align.AlignedTrajectory, trajOut);
    var round = await PointCloudIo.LoadTrajectoryCsvAsync(trajOut);
    if (round.Count != align.AlignedTrajectory.Count)
        throw new Exception("trajectory CSV round-trip failed");

    Log("GPS_ALIGN_OK");
    Console.WriteLine("GPS_ALIGN_OK");
    return 0;
}

// Point-cloud color spectra + RGB pipelines (no F: drive)
if (args.Any(a => a.Equals("--color-rgb", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP color spectra + RGB smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    if (PointCloudColorModeCatalog.Modes.Count < 10)
        throw new Exception("expected ≥10 color modes");
    foreach (var m in PointCloudColorModeCatalog.Modes)
        Log($"mode {m.Mode} → {m.DisplayName}");

    var cloud = PointCloudBuffer.CreateSynthetic(12_000, kind: ScannerKind.Mls);
    if (!cloud.HasStation || !cloud.HasEpoch || !cloud.HasReturnNumber || !cloud.HasScanAngle || !cloud.HasTime)
        throw new Exception("synthetic cloud missing attribute channels");
    cloud.EnsureDensity();
    if (!cloud.HasDensity) throw new Exception("density channel missing");

    string tmp = Path.Combine(Path.GetTempPath(), "GeoAPP", "color-rgb-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmp);
    string ortho = Path.Combine(tmp, "ortho.png");
    string pano = Path.Combine(tmp, "pano.png");
    using (var bmp = new SKBitmap(64, 64))
    {
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            bmp.SetPixel(x, y, new SKColor((byte)(x * 4), (byte)(y * 4), 180));
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        File.WriteAllBytes(ortho, data.ToArray());
    }
    using (var bmp = new SKBitmap(128, 64))
    {
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 128; x++)
            bmp.SetPixel(x, y, new SKColor((byte)(x * 2), 40, (byte)(y * 4)));
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        File.WriteAllBytes(pano, data.ToArray());
    }

    var b = cloud.Bounds;
    var als = await PointCloudRgbColorizer.ColorizeAlsFromImageryAsync(
        cloud, [ortho], orthoMinX: b.MinX, orthoMinY: b.MinY, orthoMaxX: b.MaxX, orthoMaxY: b.MaxY);
    Log(als.Summary);
    if (als.ColoredPoints < cloud.Count / 2) throw new Exception("ALS colorize too few points");
    if (!cloud.HasRgb) throw new Exception("HasRgb not set after ALS");

    var tlsCloud = PointCloudBuffer.CreateSynthetic(4_000, kind: ScannerKind.Tls);
    tlsCloud.FillStation(1);
    var tls = await PointCloudRgbColorizer.ColorizeTlsFromPanoramaAsync(
        tlsCloud, pano, stationFilter: 1,
        manual: new PointCloudRgbColorizer.ManualOrientation { YawRad = 0.2, PitchRad = 0, RollRad = 0 });
    Log(tls.Summary);
    if (tls.ColoredPoints <= 0) throw new Exception("TLS 360 colorize failed");

    var traj = new List<TrajectoryPose>();
    for (int i = 0; i < 8; i++)
        traj.Add(new TrajectoryPose { Time = i, X = i * 5, Y = 0, Z = 1.5, Yaw = i * 0.05, Label = $"p{i}" });
    var mlsCloud = PointCloudBuffer.CreateSynthetic(6_000, kind: ScannerKind.Mls);
    var mls = await PointCloudRgbColorizer.ColorizeMlsFromTrajectoryMediaAsync(mlsCloud, traj, [pano, ortho]);
    Log(mls.Summary);
    if (mls.ColoredPoints <= 0) throw new Exception("MLS RGB failed");

    string framesDir = Path.Combine(tmp, "frames");
    Directory.CreateDirectory(framesDir);
    File.Copy(ortho, Path.Combine(framesDir, "0001.png"));
    File.Copy(pano, Path.Combine(framesDir, "0002.png"));
    var videoCloud = await VideoToPointCloudService.BuildAsync(traj, framesDir, depthProxyCloud: mlsCloud, maxFrames: 4, raysPerFrame: 800);
    Log(videoCloud.Summary);
    if (videoCloud.Cloud.Count < 100) throw new Exception("video→cloud too sparse");
    if (!videoCloud.Experimental) throw new Exception("expected experimental flag");

    // render all modes headless
    var octree = new PointCloudOctree(cloud);
    await octree.BuildAsync();
    var camera = new PointCloudCamera();
    camera.ViewportWidth = 320;
    camera.ViewportHeight = 180;
    camera.Fit(cloud.Bounds);
    foreach (var mode in PointCloudColorModeCatalog.Modes)
    {
        var bgra = PointCloudPreviewExporter.RenderSoftware(cloud, octree, camera, 320, 180, mode.Mode, 50_000, 1);
        if (bgra.Length != 320 * 180 * 4) throw new Exception("bad preview buffer for " + mode.Mode);
    }

    try { Directory.Delete(tmp, recursive: true); } catch { /* ignore */ }
    Log($"COLOR_RGB_OK modes={PointCloudColorModeCatalog.Modes.Count} als={als.ColoredPoints} tls={tls.ColoredPoints} mls={mls.ColoredPoints} videoPts={videoCloud.Cloud.Count}");
    return 0;
}

// Open-weights catalog / cache / inference (no F: drive needed)
if (args.Any(a => a.Equals("--remote-cls", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP remote classification models smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    bool downloadOssWeights = args.Any(a => a.Equals("--oss-weights", StringComparison.OrdinalIgnoreCase));
    var catalog = await RemoteClassificationModelService.LoadCatalogAsync(preferRemote: false);
    Log($"catalog source={catalog.Source} count={catalog.Models.Count} v={catalog.CatalogVersion}");
    if (catalog.Models.Count < 4)
        throw new Exception("expected native + OSS hub entries, got " + catalog.Models.Count);

    int nativeOk = 0, bridgeOk = 0;
    foreach (var m in catalog.Models)
    {
        Log($"model {m.Id}: hub={m.Hub} adapter={m.Adapter} license={m.License} url={m.DownloadUrl}");
        if (string.IsNullOrWhiteSpace(m.License) || string.IsNullOrWhiteSpace(m.DownloadUrl))
            throw new Exception("missing license/url: " + m.Id);

        if (m.IsNativeGeoApp)
        {
            if (!await RemoteClassificationModelService.TrySeedFromBundledAsync(m.Id))
                await RemoteClassificationModelService.DownloadAsync(m, new Progress<double>(_ => { }), new Progress<string>(Log));
            if (!RemoteClassificationModelService.IsCached(m.Id))
                throw new Exception("not cached: " + m.Id);
            var model = await RemoteClassificationModelService.LoadCachedAsync(m.Id);
            Log($"  native trees={model.Trees.Count} acc≈{model.TrainAccuracy:P1}");

            var cloud = MakeDemoCloud("remote-infer");
            var res = PointCloudClassifier.Classify(cloud, ClassificationMethodId.TrainedModel, model);
            Log($"  infer: {res.Summary}");
            if (res.Counts.Count == 0) throw new Exception("empty inference for " + m.Id);
            nativeOk++;
            continue;
        }

        // OSS hub: sidecar + bridge (pełne wagi ONNX tylko z --oss-weights)
        bool isLarge = m.Tags.Any(t => t.Equals("large", StringComparison.OrdinalIgnoreCase));
        if (downloadOssWeights && !isLarge)
        {
            await RemoteClassificationModelService.DownloadAsync(m, new Progress<double>(p =>
            {
                if (p is > 0 and < 1 && (int)(p * 20) != (int)((p - 0.01) * 20))
                    Log($"  download {m.Id} {p:P0}");
            }), new Progress<string>(Log));
            if (!RemoteClassificationModelService.IsFullyCached(m))
                throw new Exception("OSS not fully cached: " + m.Id);
        }
        else if (!string.IsNullOrWhiteSpace(m.SidecarUrl))
        {
            // lekki smoke: pobierz tylko sidecar do temp i zweryfikuj SHA / etykiety
            string tmpDir = Path.Combine(Path.GetTempPath(), "geoapp-oss-smoke", m.Id);
            Directory.CreateDirectory(tmpDir);
            string scName = Path.GetFileName(new Uri(m.SidecarUrl).AbsolutePath);
            string scPath = Path.Combine(tmpDir, scName);
            using (var http = new System.Net.Http.HttpClient())
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP-smoke/0.3.7");
                byte[] bytes = await http.GetByteArrayAsync(m.SidecarUrl);
                await File.WriteAllBytesAsync(scPath, bytes);
            }
            if (!string.IsNullOrWhiteSpace(m.SidecarSha256))
            {
                await using var fs = File.OpenRead(scPath);
                byte[] hash = await System.Security.Cryptography.SHA256.HashDataAsync(fs);
                string actual = Convert.ToHexString(hash).ToLowerInvariant();
                if (!string.Equals(actual, m.SidecarSha256, StringComparison.OrdinalIgnoreCase))
                    throw new Exception($"sidecar SHA mismatch {m.Id}: {actual}");
            }
            // seed cache dir with sidecar only → bridge open
            string cacheDir = RemoteClassificationModelService.ModelDirectory(m.Id);
            Directory.CreateDirectory(cacheDir);
            string destSc = Path.Combine(cacheDir, scName);
            File.Copy(scPath, destSc, overwrite: true);
        }

        var bridge = await RemoteClassificationModelService.LoadBridgeAsync(m);
        Log($"  bridge labels={bridge.LabelNames.Count} weights={bridge.WeightsPresent} note={bridge.AdapterNote[..Math.Min(80, bridge.AdapterNote.Length)]}…");
        var cloudB = MakeDemoCloud("oss-bridge");
        var infer = OssClassificationBridge.Infer(cloudB, bridge);
        Log($"  bridge-infer: {infer.Classification.Summary}");
        if (infer.Classification.Counts.Count == 0) throw new Exception("empty bridge inference for " + m.Id);
        bridgeOk++;
    }

    if (nativeOk < 3) throw new Exception("expected ≥3 native models");
    if (bridgeOk < 1) throw new Exception("expected ≥1 OSS bridge model");
    Log($"REMOTE_CLS_OK native={nativeOk} bridge={bridgeOk} catalog={catalog.Models.Count}");
    return 0;
}

// Custom model training pipeline (no F: drive needed)
if (args.Any(a => a.Equals("--train-cls", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP custom classification training smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    var trainCloud = MakeDemoCloud("train-demo");
    // pseudo-labels: ground / building / vegetation by height
    trainCloud.FillClassification(AsprsClassification.Unclassified);
    for (int i = 0; i < trainCloud.Count; i++)
    {
        double z = trainCloud.OriginZ + trainCloud.Z[i];
        trainCloud.SetClassification(i, z < 0.25
            ? AsprsClassification.Ground
            : z < 6
                ? AsprsClassification.Building
                : AsprsClassification.HighVegetation);
    }

    var trainOpts = new ClassificationTrainOptions
    {
        ModelName = "smoke-user-rf",
        TreeCount = 32,
        MaxSamples = 8_000,
        Seed = 7,
        ValidationHoldout = 0.25,
        UseGeometricFeatures = true,
        StratifyByClass = true,
        SkipUnlabeled = true
    };
    var fractions = new List<double>();
    var trainProgress = new Progress<PointCloudJobProgress>(p => fractions.Add(p.ClampedFraction));
    var trainRes = ClassificationModelTrainer.TrainFromLabeledCloud(trainCloud, trainOpts, trainProgress);
    Log(trainRes.Summary);
    if (trainRes.Model.Trees.Count != 32) throw new Exception("tree count mismatch");
    if (trainRes.Model.FeatureCount != 7) throw new Exception("expected geometric FeatureCount=7");
    if (trainRes.Model.TrainAccuracy < 0.5) throw new Exception("train accuracy too low: " + trainRes.Model.TrainAccuracy);
    if (fractions.Count == 0 || fractions.Max() < 0.99) throw new Exception("progress did not reach ~100%");

    string libPath = await UserClassificationModelLibrary.SaveAsync(trainRes.Model, trainRes.Model.Name);
    Log("library=" + libPath);
    var listed = await UserClassificationModelLibrary.ListAsync();
    if (listed.All(e => e.Id != UserClassificationModelLibrary.SanitizeId(trainRes.Model.Name)))
        throw new Exception("model missing from library list");

    var loadedUser = await UserClassificationModelLibrary.LoadAsync(trainRes.Model.Name);
    if (loadedUser.Trees.Count != trainRes.Model.Trees.Count) throw new Exception("reload tree mismatch");

    string exportPath = Path.Combine(Path.GetTempPath(), "geoapp_train_cls_export.geoapp-cls.json");
    await UserClassificationModelLibrary.ExportAsync(loadedUser, exportPath);
    var imported = await UserClassificationModelLibrary.ImportAsync(exportPath, alsoSaveToLibrary: true);
    Log($"export/import ok feat={imported.Model.FeatureCount} val={imported.Model.ValidationAccuracy:P1}");

    var inferCloud = MakeDemoCloud("infer-demo");
    var infer = PointCloudClassifier.Classify(inferCloud, ClassificationMethodId.TrainedModel, imported.Model);
    Log(infer.Summary);
    if (!inferCloud.HasClassification || infer.Counts.Count == 0)
        throw new Exception("inference produced no classes");

    // classic (no PCA) still works + backward-compatible save
    var classic = ClassificationModelTrainer.TrainFromLabeledCloud(
        trainCloud, "smoke-classic", treeCount: 16, maxSamples: 4_000);
    if (classic.Model.FeatureCount != 4 && classic.Model.FeatureCount != 7)
        throw new Exception("unexpected classic feature count");
    // force classic via options
    var classic2 = ClassificationModelTrainer.TrainFromLabeledCloud(trainCloud, new ClassificationTrainOptions
    {
        ModelName = "smoke-classic-4",
        TreeCount = 16,
        MaxSamples = 4_000,
        UseGeometricFeatures = false,
        ValidationHoldout = 0.15
    });
    if (classic2.Model.FeatureCount != 4) throw new Exception("expected FeatureCount=4");
    var inferClassic = MakeDemoCloud("infer-classic");
    PointCloudClassifier.Classify(inferClassic, ClassificationMethodId.TrainedModel, classic2.Model);

    Log("TRAIN_CLS_OK " +
        $"acc={trainRes.Model.TrainAccuracy:P1} val={trainRes.Model.ValidationAccuracy:P1} " +
        $"feat={trainRes.Model.FeatureCount} lib={listed.Count}");
    return 0;
}

// Project archive scan cloud + trajectory polyline smoke (no F: drive)
if (args.Any(a => a.Equals("--project-scan", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP project-scan archive + trajectory smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    string tmpRoot = Path.Combine(Path.GetTempPath(), "GeoAPP", "project-scan-smoke-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmpRoot);
    string prj = Path.Combine(tmpRoot, "scan-smoke.prj");
    ProjectArchiveStore.Create(prj, "scan-smoke");

    var cloud = MakeDemoCloud("result-cloud");
    cloud.ScannerKind = ScannerKind.Mls;
    var traj = new List<TrajectoryPose>();
    for (int i = 0; i < 12; i++)
    {
        traj.Add(new TrajectoryPose
        {
            Time = i,
            X = i * 2.5,
            Y = Math.Sin(i * 0.4) * 3,
            Z = 1.2,
            Label = $"p{i}"
        });
    }

    var entry = await ProjectScanCloudStore.SaveAsync(prj, cloud, traj, "smoke pipeline summary");
    Log($"saved id={entry.Id} laz={entry.LazEntry} traj={entry.TrajectoryEntry} pts={entry.PointCount}");
    if (entry.TrajectoryEntry is null) throw new Exception("expected trajectory entry in archive");

    ProjectScanIndex index = ProjectArchiveStore.ReadScanIndex(prj);
    if (index.Clouds.Count != 1) throw new Exception("expected 1 cloud in index, got " + index.Clouds.Count);

    // LAZ round-trip (writer previously left npr=1 — verify fix)
    string directLaz = Path.Combine(tmpRoot, "direct.laz");
    await PointCloudLazIo.SaveLazAsync(cloud, directLaz, compress: true);
    var directLoad = await PointCloudIo.LoadAsync(directLaz);
    Log($"direct laz reload pts={directLoad.Count}");
    if (directLoad.Count < cloud.Count * 0.9)
        throw new Exception($"LAZ round-trip lost points: {directLoad.Count}/{cloud.Count}");

    var loaded = await ProjectScanCloudStore.LoadAsync(prj, entry.Id);
    Log($"loaded pts={loaded.Cloud.Count} traj={loaded.Trajectory.Count} name={loaded.Entry.Name}");
    if (loaded.Cloud.Count < 1000) throw new Exception("reloaded cloud too small");
    if (loaded.Trajectory.Count != traj.Count) throw new Exception("trajectory pose count mismatch");

    // trajectory polyline — headless software path (bez WriteableBitmap / Avalonia UI)
    var octree = new PointCloudOctree(loaded.Cloud);
    await octree.BuildAsync();
    var camera = new PointCloudCamera();
    camera.ViewportWidth = 640;
    camera.ViewportHeight = 360;
    camera.Fit(loaded.Cloud.Bounds);
    camera.Orbit(0.4, -0.2);
    int projected = 0;
    for (int i = 1; i < loaded.Trajectory.Count; i++)
    {
        var a = loaded.Trajectory[i - 1];
        var b = loaded.Trajectory[i];
        bool pa = camera.ProjectWorld(a.X, a.Y, a.Z, out _, out _, out _);
        bool pb = camera.ProjectWorld(b.X, b.Y, b.Z, out _, out _, out _);
        if (pa || pb) projected++;
    }
    if (projected == 0) throw new Exception("trajectory polyline: no projected segments");

    // also exercise engine trajectory API (size deferred — Avalonia needs UI host)
    using var engine = new PointCloudRenderEngine();
    engine.SetTrajectory(loaded.Trajectory);
    engine.ShowTrajectory = true;
    if (engine.TrajectoryPoseCount != traj.Count)
        throw new Exception("engine trajectory count mismatch");

    string csvRoundtrip = PointCloudIo.SerializeTrajectoryCsv(loaded.Trajectory);
    var parsed = PointCloudIo.ParseTrajectoryCsv(csvRoundtrip);
    if (parsed.Count != traj.Count) throw new Exception("CSV roundtrip failed");

    Log($"PROJECT_SCAN_OK pts={loaded.Cloud.Count} traj={loaded.Trajectory.Count} segs={projected} archive={prj}");
    try { Directory.Delete(tmpRoot, recursive: true); } catch { /* ignore */ }
    return 0;
}

// Synthetic multi-algorithm classification (no F: drive needed)
if (args.Any(a => a.Equals("--synthetic-cls", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP synthetic classification smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    var cloud = new PointCloudBuffer { Name = "synthetic" };
    var rng = new Random(42);
    // ground plane + building box + vegetation blob
    for (int i = 0; i < 8000; i++)
    {
        double x = rng.NextDouble() * 40;
        double y = rng.NextDouble() * 40;
        cloud.AddWorldPoint(x, y, rng.NextDouble() * 0.08, intensity: 120 + (float)rng.NextDouble() * 40);
    }
    for (int i = 0; i < 3000; i++)
    {
        double x = 10 + rng.NextDouble() * 8;
        double y = 10 + rng.NextDouble() * 8;
        double z = 0.5 + rng.NextDouble() * 12;
        cloud.AddWorldPoint(x, y, z, intensity: 160 + (float)rng.NextDouble() * 30);
    }
    for (int i = 0; i < 4000; i++)
    {
        double x = 25 + rng.NextDouble() * 10;
        double y = 20 + rng.NextDouble() * 10;
        double z = 0.3 + rng.NextDouble() * 8;
        cloud.AddWorldPoint(x, y, z, intensity: 40 + (float)rng.NextDouble() * 50);
    }

    foreach (ClassificationMethodId alg in Enum.GetValues<ClassificationMethodId>())
    {
        if (alg == ClassificationMethodId.TrainedModel) continue;
        var c = new PointCloudBuffer { Name = "copy" };
        for (int i = 0; i < cloud.Count; i++)
            c.AddWorldPoint(cloud.OriginX + cloud.X[i], cloud.OriginY + cloud.Y[i], cloud.OriginZ + cloud.Z[i], cloud.Intensity[i]);
        var res = PointCloudClassifier.Classify(c, alg);
        Log($"{alg}: {res.Summary}");
        if (c.Count == 0 || res.Counts.Count == 0)
            throw new Exception("empty classification for " + alg);
    }
    Log("SYNTHETIC_CLS_OK");
    return 0;
}

string classifiedLaz = Arg(args, "--classified",
    @"F:\New folder (2)\CHMURY_2000\SKLASYFIKOWANE_POLITECHNIKA\CAR_POLITECHNIKA_10.12.2025_13.20_1.laz");
string rawLaz = Arg(args, "--raw",
    @"F:\New folder (2)\CHMURY_2000\POLITECHNIKA\POLITECHNIKA_10.12.2025_6.50_1.laz");
string continuous = Arg(args, "--continuous",
    @"F:\New folder (2)\Skany poskladane\8.12.2025\6.50-8.20\continousScanning_0152");
string outDir = Arg(args, "--out",
    Path.Combine(Path.GetTempPath(), "geoapp_fdrive_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")));
Directory.CreateDirectory(outDir);

Log($"GeoAPP F: smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
Log($"out={outDir}");

var sw = Stopwatch.StartNew();

// 1) LAZ classified load + class histogram
Log("\n=== 1) LAZ sklasyfikowany (odczyt) ===");
if (!File.Exists(classifiedLaz)) { Log("MISSING: " + classifiedLaz); return 2; }
var labeled = PointCloudLazIo.LoadSync(classifiedLaz, everyNth: 15, maxPoints: 120_000);
var hist = PointCloudClassifier.CountClasses(labeled);
Log($"pkt={labeled.Count:N0} hasClass={labeled.HasClassification} bboxDiag={labeled.Bounds.Diagonal:F1}m");
foreach (var kv in hist.OrderByDescending(k => k.Value).Take(8))
    Log($"  class {kv.Key} ({AsprsClassification.NameFor(kv.Key)}): {kv.Value:N0}");

// 2) Train model on labeled
Log("\n=== 2) Trening modelu użytkownika ===");
var train = ClassificationModelTrainer.TrainFromLabeledCloud(labeled, "politechnika-car", treeCount: 40, maxSamples: 40_000);
Log(train.Summary);
string modelPath = Path.Combine(outDir, "politechnika-car.geoapp-cls.json");
await train.Model.SaveAsync(modelPath);
Log("model=" + modelPath);

// 3) Auto classify — all built-in methods (+ model); compare to labels when source is labeled
Log("\n=== 3) Klasyfikacja automatyczna (multi-alg) ===");
string classifySource = File.Exists(rawLaz) ? rawLaz : classifiedLaz;
var work = PointCloudLazIo.LoadSync(classifySource, everyNth: 40, maxPoints: 80_000);
bool sameAsLabeled = Path.GetFullPath(classifySource) == Path.GetFullPath(classifiedLaz);
byte[]? referenceLabels = sameAsLabeled && work.HasClassification
    ? (byte[])work.Classification.Clone()
    : null;
work.FillClassification(AsprsClassification.Unclassified);

ClassificationMethodId[] algs =
[
    ClassificationMethodId.GeoAppHybrid,
    ClassificationMethodId.CsfHeightIntensity,
    ClassificationMethodId.ProgressiveMorphological,
    ClassificationMethodId.SmrfStyle,
    ClassificationMethodId.ProgressiveTinLite,
    ClassificationMethodId.EigenGeometric,
    ClassificationMethodId.HeightStrata,
    ClassificationMethodId.IntensityHeight,
];
foreach (var alg in algs)
{
    var clone = PointCloudLazIo.LoadSync(classifySource, everyNth: 40, maxPoints: 80_000);
    clone.FillClassification(AsprsClassification.Unclassified);
    var res = PointCloudClassifier.Classify(clone, alg);
    Log($"{alg}: {res.Summary}");
    report.AppendLine($"cls_{alg}_ground={res.GroundFraction:F4}");
    if (referenceLabels is not null)
    {
        int okAlg = 0;
        int n = Math.Min(clone.Count, referenceLabels.Length);
        for (int i = 0; i < n; i++)
            if (clone.Classification[i] == referenceLabels[i]) okAlg++;
        double a = n == 0 ? 0 : okAlg / (double)n;
        Log($"  agree vs TerraScan: {a:P1}");
        report.AppendLine($"cls_{alg}_agree={a:F4}");
    }
    if (alg == ClassificationMethodId.GeoAppHybrid)
        work = clone; // keep hybrid result for export / paint
}

{
    var work2 = PointCloudLazIo.LoadSync(sameAsLabeled ? classifiedLaz : classifySource, everyNth: 40, maxPoints: 80_000);
    var original = work2.HasClassification ? (byte[])work2.Classification.Clone() : null;
    work2.FillClassification(AsprsClassification.Unclassified);
    var modelRes = PointCloudClassifier.Classify(work2, ClassificationMethodId.TrainedModel, train.Model);
    Log("Model: " + modelRes.Summary);
    if (original is not null)
    {
        int ok = 0;
        for (int i = 0; i < work2.Count; i++)
            if (work2.Classification[i] == original[i]) ok++;
        double agree = ok / (double)work2.Count;
        Log($"Zgodność model vs TerraScan (subsample): {agree:P1}");
        report.AppendLine($"agreement_model_vs_terrascan={agree:F4}");
    }
}

string outLaz = Path.Combine(outDir, "classified_smoke.laz");
PointCloudLazIo.SaveLazSync(work, outLaz, compress: true);
Log("exported=" + outLaz);

// 4) Manual paint smoke
Log("\n=== 4) Ręczne malowanie ===");
int painted = PointCloudClassifier.PaintCylinder(work,
    (work.Bounds.MinX + work.Bounds.MaxX) * 0.5,
    (work.Bounds.MinY + work.Bounds.MaxY) * 0.5,
    (work.Bounds.MinZ + work.Bounds.MaxZ) * 0.5,
    5, 8, AsprsClassification.Building);
Log($"Paint cylinder building: {painted:N0} pkt");

// 5) Continuous assemble GeoAPP
Log("\n=== 5) Składanie continuousScanning (GeoAPP) ===");
if (!Directory.Exists(continuous)) { Log("MISSING: " + continuous); return 3; }
var assemble = ContinuousScanAssembler.AssembleSync(continuous, new ContinuousScanAssembler.AssembleOptions
{
    MaxFrames = 24,
    EveryNthPoint = 30,
    MaxPointsPerFrame = 25_000,
    UseImuPrior = true,
    Lio = LioMethodId.GeoAppHybrid,
    Slam = SlamMethodId.PoseGraphBatch
}, new Progress<string>(msg => Log("  " + msg)), default);
Log(assemble.Summary);
string trajPath = Path.Combine(outDir, "trajectory_geoapp.csv");
await PointCloudIo.SaveTrajectoryCsvAsync(assemble.Trajectory, trajPath);
Log($"traj={trajPath} L={assemble.TrajectoryLengthMeters:F2} refL={assemble.ReferenceLengthMeters} stepRmse={assemble.PoseRmseVsReferenceMeters}");

// 6) HDMapping poses assemble (subset)
Log("\n=== 6) Referencja HDMapping poses.reg ===");
var hdm = ContinuousScanAssembler.AssembleSync(continuous, new ContinuousScanAssembler.AssembleOptions
{
    MaxFrames = 24,
    EveryNthPoint = 30,
    MaxPointsPerFrame = 25_000,
    AssembleFromHdMappingPoses = true
}, new Progress<string>(msg => Log("  " + msg)), default);
Log(hdm.Summary);

sw.Stop();
Log($"\nDONE in {sw.Elapsed.TotalSeconds:F1}s");
string reportPath = Path.Combine(outDir, "report.txt");
await File.WriteAllTextAsync(reportPath, report.ToString());
Log("report=" + reportPath);
Console.WriteLine("REPORT_PATH=" + reportPath);
return 0;

