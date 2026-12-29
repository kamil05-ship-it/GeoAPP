using System;
using System.Collections.Generic;
using System.Diagnostics;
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

static bool IsHeavyRetestRunning()
{
    try
    {
        foreach (var p in Process.GetProcesses())
        {
            string n = p.ProcessName;
            if (n.Contains("Phase1", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Zluda", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("hipcc", StringComparison.OrdinalIgnoreCase))
                return true;
            // GeoAPP UI doing GPU retest — large WS
            if (n.Equals("GeoAPP", StringComparison.OrdinalIgnoreCase) &&
                p.WorkingSet64 > 1_500_000_000L)
                return true;
        }
    }
    catch { /* ignore */ }
    return false;
}

// Empty-viewport / IMU-as-XYZ guard + short continuous assemble on real F: scan
if (args.Any(a => a.Equals("--imu-import-guard", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP imu-import-guard — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    string scanDir = Arg(args, "--continuous",
        @"F:\New folder (2)\Skany poskladane\11.12.2025\13.20-14.20\continousScanning_0193");
    if (!Directory.Exists(scanDir))
    {
        Log("MISSING continuous folder: " + scanDir);
        return 2;
    }

    string imu0 = Directory.GetFiles(scanDir, "imu*.csv").OrderBy(f => f).FirstOrDefault()
                  ?? throw new InvalidOperationException("Brak imu*.csv");
    string laz0 = Directory.GetFiles(scanDir, "lidar*.laz").OrderBy(f => f).FirstOrDefault()
                  ?? throw new InvalidOperationException("Brak lidar*.laz");

    if (!PointCloudIo.IsPointCloudSidecar(imu0) || !PointCloudIo.LooksLikeImuCsv(imu0))
    {
        Log("FAIL: imu csv not detected as sidecar/IMU format: " + imu0);
        return 3;
    }
    Log("OK sidecar+IMU detect: " + Path.GetFileName(imu0));

    try
    {
        await PointCloudIo.LoadAsync(imu0);
        Log("FAIL: LoadAsync(imu csv) should throw");
        return 4;
    }
    catch (InvalidDataException ex)
    {
        Log("OK LoadAsync rejected IMU: " + ex.Message);
    }

    var paths = Directory.GetFiles(scanDir, "lidar*.laz")
        .Concat(Directory.GetFiles(scanDir, "imu*.csv"))
        .ToArray();
    if (!PointCloudIo.TryGetContinuousScanFolder(paths, out string detected) ||
        !string.Equals(detected, scanDir, StringComparison.OrdinalIgnoreCase))
    {
        Log($"FAIL TryGetContinuousScanFolder: got '{detected}' expected '{scanDir}'");
        return 5;
    }
    Log($"OK continuous folder detect ({paths.Length} files)");

    // Synthetic blow-up: timestamp-as-X like imu row → Fit must use robust bounds
    var blown = new PointCloudBuffer { Name = "imu-as-xyz-repro" };
    blown.AddWorldPoint(43_507_208_470.0, 0.04, -0.03, 1);
    for (int i = 0; i < 2000; i++)
        blown.AddWorldPoint(i * 0.05, Math.Sin(i * 0.01) * 2, 0.1, 100);
    if (!blown.Bounds.IsAbsurdSurveySpan)
    {
        Log($"FAIL expected absurd raw diag, got {blown.Bounds.Diagonal:G}");
        return 6;
    }
    var fitB = blown.BoundsForFit();
    var cam = new PointCloudCamera();
    cam.Fit(fitB);
    Log($"OK robust Fit: rawDiag={blown.Bounds.Diagonal:G4} fitDiag={fitB.Diagonal:F1} dist={cam.Distance:F1} near={cam.Near:G4}");
    if (fitB.IsAbsurdSurveySpan || cam.Distance > 1e6 || cam.Near > 100)
    {
        Log("FAIL robust Fit still unusable");
        return 7;
    }

    int maxFrames = int.TryParse(Arg(args, "--max-frames", "8"), out var mf) ? mf : 8;
    int everyNth = int.TryParse(Arg(args, "--every-nth", "40"), out var en0) ? en0 : 40;
    Log($"\n=== Assemble continuous (frames={maxFrames}, everyNth={everyNth}) ===");
    var swA = Stopwatch.StartNew();
    var assembled = ContinuousScanAssembler.AssembleSync(scanDir, new ContinuousScanAssembler.AssembleOptions
    {
        MaxFrames = maxFrames,
        EveryNthPoint = everyNth,
        MaxPointsPerFrame = 25_000,
        UseImuPrior = true,
        Lio = LioMethodId.GeoAppHybrid,
        Slam = SlamMethodId.PoseGraphBatch
    }, new Progress<string>(Log), CancellationToken.None);
    swA.Stop();
    double diag = assembled.Cloud.Bounds.Diagonal;
    Log($"assemble: {assembled.Summary}");
    Log($"pkt={assembled.Cloud.Count:N0} traj={assembled.Trajectory.Count} diag={diag:F1} m  ({swA.Elapsed.TotalSeconds:F1}s)");
    if (assembled.Cloud.Count < 1000 || diag <= 0 || diag > 5_000)
    {
        Log($"FAIL assemble bbox/points suspicious (diag={diag:G})");
        return 8;
    }
    var cam2 = new PointCloudCamera();
    cam2.Fit(assembled.Cloud.BoundsForFit());
    Log($"OK camera after assemble: dist={cam2.Distance:F1} near={cam2.Near:G4} far={cam2.Far:G4}");
    // Degenerate ICP must not report RMSE=0 (false loop-closure fuel)
    var tinyA = new PointCloudBuffer { Name = "a" };
    var tinyB = new PointCloudBuffer { Name = "b" };
    for (int i = 0; i < 3; i++)
    {
        tinyA.AddWorldPoint(i, 0, 0, 1);
        tinyB.AddWorldPoint(1000 + i, 0, 0, 1);
    }
    var bad = PointCloudIcp.Align(tinyA, tinyB, maxIterations: 4, voxelSize: 0.4, maxSamples: 100);
    if (double.IsFinite(bad.Rmse) && bad.Rmse < 1e-3)
    {
        Log($"FAIL degenerate ICP Rmse should be Inf/large, got {bad.Rmse}");
        return 9;
    }
    Log($"OK degenerate ICP Rmse={bad.Rmse}");

    var bag = new List<string>();
    string tmpClean = Path.Combine(Path.GetTempPath(), "geoapp_temp_cleanup_" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(tmpClean);
    File.WriteAllText(Path.Combine(tmpClean, "assembled_preview.xyz"), "0 0 0");
    ProcessingTempCleanup.Remember(bag, tmpClean);
    int del = ProcessingTempCleanup.TryDeleteAll(bag);
    if (del < 1 || Directory.Exists(tmpClean))
    {
        Log("FAIL ProcessingTempCleanup");
        return 10;
    }
    Log("OK ProcessingTempCleanup");

    Log("PASS imu-import-guard");
    return 0;
}

// Overnight multi-cloud CAR train/eval on F: (CPU-ish; yields if retest heavy)
if (args.Any(a => a.Equals("--overnight-train", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP overnight classification train — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    bool retest = IsHeavyRetestRunning();
    if (retest)
        Log("NOTE: heavy retest detected — using smaller samples / fewer trees.");

    string labeledDir = Arg(args, "--labeled-dir",
        @"F:\New folder (2)\CHMURY_2000\SKLASYFIKOWANE_POLITECHNIKA");
    string rawDir = Arg(args, "--raw-dir",
        @"F:\New folder (2)\CHMURY_2000\POLITECHNIKA");
    string ovOutDir = Arg(args, "--out",
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoAPP", "OvernightClassification",
            DateTime.Now.ToString("yyyyMMdd_HHmmss")));
    Directory.CreateDirectory(ovOutDir);

    int maxTrainFiles = int.TryParse(Arg(args, "--max-train-files", retest ? "6" : "16"), out var mtf) ? mtf : 16;
    int maxTestFiles = int.TryParse(Arg(args, "--max-test-files", retest ? "2" : "4"), out var mxf) ? mxf : 4;
    int everyNth = int.TryParse(Arg(args, "--every-nth", retest ? "40" : "20"), out var en) ? en : 20;
    int maxPts = int.TryParse(Arg(args, "--max-points", retest ? "40000" : "80000"), out var mp) ? mp : 80_000;
    int treeCount = int.TryParse(Arg(args, "--trees", retest ? "48" : "96"), out var tc) ? tc : 96;
    int maxDepth = int.TryParse(Arg(args, "--depth", retest ? "5" : "8"), out var md) ? md : 8;
    int maxSamples = int.TryParse(Arg(args, "--max-samples", retest ? "60000" : "160000"), out var ms) ? ms : 160_000;

    if (!Directory.Exists(labeledDir))
    {
        Log("MISSING labeled dir: " + labeledDir);
        return 2;
    }

    static DateTime? TryParseCarDate(string path)
    {
        // CAR_POLITECHNIKA_16.12.2025_9.20_1.laz
        string name = Path.GetFileNameWithoutExtension(path);
        var parts = name.Split('_');
        foreach (var p in parts)
        {
            if (DateTime.TryParseExact(p, "d.M.yyyy", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var dt))
                return dt;
            if (DateTime.TryParseExact(p, "dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out dt))
                return dt;
        }
        return null;
    }

    var allLabeled = Directory.GetFiles(labeledDir, "CAR_*.laz")
        .OrderBy(f => TryParseCarDate(f) ?? DateTime.MinValue)
        .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
        .ToList();
    if (allLabeled.Count < 4)
    {
        Log("Need ≥4 CAR_*.laz, got " + allLabeled.Count);
        return 3;
    }

    // Hold out chronologically latest N files for independent test
    int testN = Math.Min(maxTestFiles, Math.Max(1, allLabeled.Count / 5));
    var testFiles = allLabeled.TakeLast(testN).ToList();
    var trainPool = allLabeled.Except(testFiles).ToList();
    var trainFiles = trainPool
        .Where((_, i) => i % Math.Max(1, trainPool.Count / Math.Max(1, maxTrainFiles)) == 0)
        .Take(maxTrainFiles)
        .ToList();
    if (trainFiles.Count < 2)
        trainFiles = trainPool.Take(Math.Min(maxTrainFiles, trainPool.Count)).ToList();

    Log($"labeledDir={labeledDir}");
    Log($"trainFiles={trainFiles.Count} testFiles={testFiles.Count} everyNth={everyNth} maxPts={maxPts}");
    Log($"trees={treeCount} depth={maxDepth} maxSamples={maxSamples} retestYield={retest}");
    foreach (var f in trainFiles) Log("  train " + Path.GetFileName(f));
    foreach (var f in testFiles) Log("  test  " + Path.GetFileName(f));

    var ovSw = Stopwatch.StartNew();
    var trainClouds = new List<PointCloudBuffer>();
    foreach (var f in trainFiles)
    {
        Log($"load train {Path.GetFileName(f)}…");
        var c = PointCloudLazIo.LoadSync(f, everyNth: everyNth, maxPoints: maxPts);
        var ovHist = PointCloudClassifier.CountClasses(c);
        Log($"  pts={c.Count:N0} classes={string.Join(',', ovHist.OrderByDescending(k => k.Value).Take(4).Select(k => $"{k.Key}:{k.Value}"))}");
        trainClouds.Add(c);
    }

    var opts = new ClassificationTrainOptions
    {
        ModelName = "politechnika-car-overnight",
        TreeCount = treeCount,
        MaxSamples = maxSamples,
        MaxDepth = maxDepth,
        Seed = 42,
        ValidationHoldout = 0.2,
        UseGeometricFeatures = true,
        StratifyByClass = true,
        SkipUnlabeled = true,          // auto KeepCreatedAsBackground for 0 vs 19
        KeepCreatedAsBackground = true,
        IncludeClasses = new HashSet<byte> { AsprsClassification.Created, AsprsClassification.Vehicle },
        DemCellMeters = 1.5,
        MinLeafSamples = retest ? 16 : 10
    };

    var progress = new Progress<PointCloudJobProgress>(p =>
    {
        if (p.ClampedFraction is 0 or >= 0.99 || (int)(p.ClampedFraction * 20) != (int)((p.ClampedFraction - 0.01) * 20))
            Log($"  [{p.ClampedFraction:P0}] {p.Message}");
    });

    Log("\n=== TRAIN ===");
    var ovTrain = ClassificationModelTrainer.TrainFromLabeledClouds(trainClouds, opts, progress);
    Log(ovTrain.Summary);
    if (ovTrain.ValidationEval is not null)
        Log("val " + ovTrain.ValidationEval.Summary);

    string ovModelPath = Path.Combine(ovOutDir, ovTrain.Model.Name + UserClassificationModelLibrary.FileExtension);
    await ovTrain.Model.SaveAsync(ovModelPath);
    string libPath = await UserClassificationModelLibrary.SaveAsync(ovTrain.Model, ovTrain.Model.Name);
    Log("model=" + ovModelPath);
    Log("library=" + libPath);

    // Also train a compact depth=6 variant for UI default
    Log("\n=== TRAIN compact depth=6 ===");
    opts.ModelName = "politechnika-car-v2";
    opts.TreeCount = Math.Min(64, treeCount);
    opts.MaxDepth = 6;
    opts.MaxSamples = Math.Min(100_000, maxSamples);
    var trainCompact = ClassificationModelTrainer.TrainFromLabeledClouds(trainClouds, opts, progress);
    Log(trainCompact.Summary);
    string compactLib = await UserClassificationModelLibrary.SaveAsync(trainCompact.Model, trainCompact.Model.Name);
    await trainCompact.Model.SaveAsync(Path.Combine(ovOutDir, trainCompact.Model.Name + UserClassificationModelLibrary.FileExtension));
    Log("library=" + compactLib);

    Log("\n=== HOLD-OUT TEST (independent files) ===");
    var testLines = new List<string>();
    double sumAcc = 0, sumF1Car = 0;
    int tested = 0;
    foreach (var f in testFiles)
    {
        var c = PointCloudLazIo.LoadSync(f, everyNth: everyNth, maxPoints: maxPts);
        var ev = ClassificationModelTrainer.EvaluateOnCloud(ovTrain.Model, c, demCellMeters: 1.5, maxPoints: maxPts);
        double f1Car = ev.F1.GetValueOrDefault(AsprsClassification.Vehicle);
        Log($"{Path.GetFileName(f)}: {ev.Summary} F1_vehicle={f1Car:P2}");
        testLines.Add($"{Path.GetFileName(f)}\tacc={ev.Accuracy:F4}\tF1_19={f1Car:F4}\tn={ev.Total}");
        sumAcc += ev.Accuracy;
        sumF1Car += f1Car;
        tested++;
    }
    double meanAcc = tested == 0 ? 0 : sumAcc / tested;
    double meanF1 = tested == 0 ? 0 : sumF1Car / tested;
    Log($"MEAN hold-out acc={meanAcc:P2} F1_vehicle={meanF1:P2} (n_files={tested})");

    // Optional: classify one raw cloud with model (no GT) — density check
    if (Directory.Exists(rawDir))
    {
        var rawFiles = Directory.GetFiles(rawDir, "POLITECHNIKA_*.laz").OrderBy(x => x).Take(1).ToList();
        if (rawFiles.Count > 0)
        {
            Log("\n=== RAW infer smoke ===");
            var raw = PointCloudLazIo.LoadSync(rawFiles[0], everyNth: Math.Max(everyNth, 30), maxPoints: Math.Min(maxPts, 60_000));
            raw.FillClassification(AsprsClassification.Unclassified);
            var res = PointCloudClassifier.Classify(raw, ClassificationMethodId.TrainedModel, ovTrain.Model);
            Log(Path.GetFileName(rawFiles[0]) + ": " + res.Summary);
            string ovOutLaz = Path.Combine(ovOutDir, "raw_classified_sample.laz");
            PointCloudLazIo.SaveLazSync(raw, ovOutLaz, compress: true);
            Log("exported=" + ovOutLaz);
        }
    }

    ovSw.Stop();
    var metrics = new StringBuilder();
    metrics.AppendLine($"wall_s={ovSw.Elapsed.TotalSeconds:F1}");
    metrics.AppendLine($"retest_yield={retest}");
    metrics.AppendLine($"train_files={trainFiles.Count}");
    metrics.AppendLine($"test_files={tested}");
    metrics.AppendLine($"trees={ovTrain.Model.Trees.Count}");
    metrics.AppendLine($"max_depth={ovTrain.Model.MaxDepth}");
    metrics.AppendLine($"feature_count={ovTrain.Model.FeatureCount}");
    metrics.AppendLine($"train_acc={ovTrain.Model.TrainAccuracy:F4}");
    metrics.AppendLine($"val_acc={ovTrain.Model.ValidationAccuracy:F4}");
    metrics.AppendLine($"holdout_mean_acc={meanAcc:F4}");
    metrics.AppendLine($"holdout_mean_f1_vehicle={meanF1:F4}");
    metrics.AppendLine($"library={libPath}");
    metrics.AppendLine($"compact_library={compactLib}");
    foreach (var line in testLines) metrics.AppendLine(line);
    string metricsPath = Path.Combine(ovOutDir, "metrics.txt");
    await File.WriteAllTextAsync(metricsPath, metrics.ToString());
    string ovReportPath = Path.Combine(ovOutDir, "report.txt");
    await File.WriteAllTextAsync(ovReportPath, report.ToString());
    Log("\nmetrics=" + metricsPath);
    Log("report=" + ovReportPath);
    Log($"DONE in {ovSw.Elapsed.TotalSeconds:F1}s");
    Console.WriteLine("OVERNIGHT_METRICS=" + metricsPath);
    Console.WriteLine($"OVERNIGHT_HOLD_OUT_ACC={meanAcc:F4}");
    Console.WriteLine($"OVERNIGHT_HOLD_OUT_F1_VEHICLE={meanF1:F4}");
    return 0;
}

// GPS track import (NMEA/GPX/CSV) + trajectory alignment
if (args.Any(a => a.Equals("--gps-track", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP GPS track align smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    string tmp = Path.Combine(Path.GetTempPath(), "GeoAPP", "gps-track-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmp);

    // NMEA RMC+GGA
    string nmeaPath = Path.Combine(tmp, "track.nmea");
    var nmea = new StringBuilder();
    for (int i = 0; i < 20; i++)
    {
        double sec = 12 * 3600 + 30 * 60 + i; // 12:30:00 + i
        int hh = (int)(sec / 3600), mm = (int)((sec % 3600) / 60), ss = (int)(sec % 60);
        string t = $"{hh:00}{mm:00}{ss:00}.00";
        // Warsaw-ish: 52°13.782' N, 21°00.732' E → DM
        double latDm = 5213.782 + i * 0.01;
        double lonDm = 2100.732 + i * 0.012;
        nmea.AppendLine($"$GPRMC,{t},A,{latDm:F3},N,{lonDm:F3},E,0.5,45.0,010126,,,A*00");
        nmea.AppendLine($"$GPGGA,{t},{latDm:F3},N,{lonDm:F3},E,1,08,1.0,{110 + i * 0.05:F2},M,0.0,M,,*00");
    }
    await File.WriteAllTextAsync(nmeaPath, nmea.ToString());
    var nmeaImp = GpsTrackImporter.Import(nmeaPath);
    Log(nmeaImp.Summary);
    if (nmeaImp.Samples.Count < 15) throw new Exception("NMEA sample count low: " + nmeaImp.Samples.Count);
    if (!nmeaImp.Format.Equals("NMEA", StringComparison.OrdinalIgnoreCase))
        throw new Exception("expected NMEA format");

    // GPX
    string gpxPath = Path.Combine(tmp, "track.gpx");
    var gpx = new StringBuilder();
    gpx.AppendLine("""<?xml version="1.0" encoding="UTF-8"?><gpx version="1.1"><trk><name>t</name><trkseg>""");
    for (int i = 0; i < 12; i++)
    {
        var utc = new DateTimeOffset(2026, 1, 1, 12, 30, i, TimeSpan.Zero);
        gpx.AppendLine(
            $"<trkpt lat=\"{52.2297 + i * 0.00001:F8}\" lon=\"{21.0122 + i * 0.000012:F8}\">" +
            $"<ele>{110 + i * 0.1:F2}</ele><time>{utc:yyyy-MM-ddTHH:mm:ssZ}</time></trkpt>");
    }
    gpx.AppendLine("</trkseg></trk></gpx>");
    await File.WriteAllTextAsync(gpxPath, gpx.ToString());
    var gpxImp = GpsTrackImporter.Import(gpxPath);
    Log(gpxImp.Summary);
    if (gpxImp.Samples.Count != 12) throw new Exception("GPX count mismatch");

    // CSV
    string csvPath = Path.Combine(tmp, "track.csv");
    var csv = new StringBuilder();
    csv.AppendLine("time,lat,lon,alt");
    for (int i = 0; i < 10; i++)
        csv.AppendLine($"{1700000000 + i},52.23{i:00},21.01{i:00},{100 + i}");
    await File.WriteAllTextAsync(csvPath, csv.ToString());
    var csvImp = GpsTrackImporter.Import(csvPath);
    Log(csvImp.Summary);
    if (csvImp.Samples.Count != 10) throw new Exception("CSV count mismatch");

    // Headerless CSV
    string csv2 = Path.Combine(tmp, "track_raw.csv");
    await File.WriteAllTextAsync(csv2, "1700000100,52.23,21.01,105\n1700000101,52.2301,21.0101,105.1\n");
    var csv2Imp = GpsTrackImporter.Import(csv2);
    if (csv2Imp.Samples.Count != 2) throw new Exception("headerless CSV failed");

    // Synthetic align
    var (local, gps, opts, expected) = GpsTrajectoryAligner.CreateSyntheticDemo(40, 7.5);
    var align = GpsTrajectoryAligner.Align(local, gps, opts);
    Log(align.Summary);
    if (align.AlignedTrajectory.Count != local.Count)
        throw new Exception("aligned pose count mismatch");
    if (Math.Abs(align.TimeOffsetSeconds - expected) > 1.0)
        throw new Exception($"auto Δt={align.TimeOffsetSeconds:F2} expected≈{expected:F1}");
    if (align.RmseMeters > 0.25)
        throw new Exception($"RMSE too high: {align.RmseMeters:F3}");
    if (align.Transform is null) throw new Exception("expected Umeyama transform");

    // Snap mode
    var snapOpts = new GpsTrajectoryAligner.Options
    {
        Mode = GpsTrajectoryAligner.AlignMode.SnapGps,
        AutoTimeOffset = true
    };
    var snap = GpsTrajectoryAligner.Align(local, gps, snapOpts);
    Log(snap.Summary);
    if (snap.AlignedTrajectory.Count != local.Count)
        throw new Exception("snap pose count mismatch");

    // Manual offset
    var manual = GpsTrajectoryAligner.Align(local, gps, new GpsTrajectoryAligner.Options
    {
        AutoTimeOffset = false,
        TimeOffsetSeconds = expected,
        Mode = GpsTrajectoryAligner.AlignMode.Similarity
    });
    Log(manual.Summary);
    if (manual.RmseMeters > 0.25) throw new Exception("manual offset RMSE high");

    try { Directory.Delete(tmp, recursive: true); } catch { /* ignore */ }
    Log($"GPS_TRACK_OK nmea={nmeaImp.Samples.Count} gpx={gpxImp.Samples.Count} csv={csvImp.Samples.Count} " +
        $"Δt={align.TimeOffsetSeconds:F2} RMSE={align.RmseMeters:F4} snap={snap.Mode}");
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

// Scene AI video→cloud (classical cues + catalog; no large ONNX download by default)
if (args.Any(a => a.Equals("--scene-ai", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP scene AI video→cloud smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    var catalog = await SceneAiModelCatalogService.LoadCatalogAsync(preferRemote: false);
    Log($"scene catalog source={catalog.Source} count={catalog.Models.Count} v={catalog.CatalogVersion}");
    if (catalog.Models.Count < 3)
        throw new Exception("expected ≥3 scene AI presets, got " + catalog.Models.Count);
    foreach (var m in catalog.Models)
        Log($"  preset {m.Id} kind={m.Kind} license={m.License} adapter={m.Adapter}");

    var classical = catalog.Models.FirstOrDefault(m => m.IsClassical)
                    ?? throw new Exception("missing classical preset");
    if (!SceneAiModelCatalogService.IsCached(classical))
        throw new Exception("classical should be cached/builtin");

    var traj = new List<TrajectoryPose>();
    for (int i = 0; i < 6; i++)
        traj.Add(new TrajectoryPose { Time = i, X = i * 4, Y = 0.2 * i, Z = 1.6, Yaw = i * 0.04, Label = $"p{i}" });

    string tmp = Path.Combine(Path.GetTempPath(), "GeoAPP", "scene-ai-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmp);
    string framesDir = Path.Combine(tmp, "frames");
    Directory.CreateDirectory(framesDir);
    for (int i = 0; i < 3; i++)
    {
        using var bmp = new SKBitmap(96, 64);
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 96; x++)
        {
            // top = sky-ish, bottom = ground-ish, mid = green veg
            byte r = y < 22 ? (byte)180 : (y > 44 ? (byte)110 : (byte)40);
            byte g = y < 22 ? (byte)200 : (y > 44 ? (byte)100 : (byte)160);
            byte b = y < 22 ? (byte)230 : (y > 44 ? (byte)70 : (byte)40);
            bmp.SetPixel(x, y, new SKColor(r, g, b));
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        File.WriteAllBytes(Path.Combine(framesDir, $"{i:0000}.png"), data.ToArray());
    }

    var proxy = PointCloudBuffer.CreateSynthetic(3_000, kind: ScannerKind.Mls);
    var ai = await VideoAiPointCloudService.BuildAsync(
        traj, framesDir,
        new VideoAiPointCloudService.Options
        {
            Model = classical,
            Densify = true,
            Stabilize = true,
            DropSky = true,
            MaxFrames = 3,
            RaysPerFrame = 1200,
            DepthProxyCloud = proxy,
            AutoDownload = false
        });
    Log(ai.Summary);
    if (!ai.Experimental) throw new Exception("AI video cloud must stay experimental");
    if (ai.Cloud.Count < 80) throw new Exception("AI video cloud too sparse: " + ai.Cloud.Count);
    if (!string.Equals(ai.ModelId, classical.Id, StringComparison.OrdinalIgnoreCase))
        throw new Exception("model id mismatch");

    // train custom .geoapp-v2c from labeled cloud + local path wiring
    var sceneLabeled = PointCloudBuffer.CreateSynthetic(8_000, kind: ScannerKind.Mls);
    sceneLabeled.EnableClassificationChannel();
    for (int i = 0; i < sceneLabeled.Count; i++)
    {
        sceneLabeled.Classification[i] = (i % 5) switch
        {
            0 => AsprsClassification.Ground,
            1 => AsprsClassification.Building,
            2 => AsprsClassification.MediumVegetation,
            3 => AsprsClassification.RoadSurface,
            _ => AsprsClassification.Unclassified
        };
        sceneLabeled.R[i] = (byte)(40 + (i % 200));
        sceneLabeled.G[i] = (byte)(60 + (i % 180));
        sceneLabeled.B[i] = (byte)(30 + (i % 150));
    }
    var trained = SceneAiCustomModelTrainer.TrainFromLabeledCloud(sceneLabeled, "scene-smoke", treeCount: 24, maxSamples: 5_000);
    Log(trained.Summary);
    if (trained.Model.Trees.Count < 8) throw new Exception("too few trees");
    string sceneModelPath = Path.Combine(tmp, "scene-smoke.geoapp-v2c.json");
    await SceneAiCustomModelTrainer.SaveAsync(trained.Model, sceneModelPath);
    var local = SceneAiModelCatalogService.CreateLocalCustom(sceneModelPath);
    var ai2 = await VideoAiPointCloudService.BuildAsync(
        traj, framesDir,
        new VideoAiPointCloudService.Options
        {
            Model = local,
            Densify = true,
            Stabilize = true,
            MaxFrames = 2,
            RaysPerFrame = 800,
            AutoDownload = false
        });
    Log(ai2.Summary);
    if (ai2.Cloud.Count < 40) throw new Exception("custom model cloud too sparse");

    try { Directory.Delete(tmp, recursive: true); } catch { /* ignore */ }
    Log($"SCENE_AI_OK presets={catalog.Models.Count} classicalPts={ai.Cloud.Count} customPts={ai2.Cloud.Count} acc≈{trained.Model.TrainAccuracy:P0}");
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
        SkipUnlabeled = true,
        MaxDepth = 5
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

// Local GT tree specialist (bobcat + CAR hard-neg) — self-hosted Windows PC
if (args.Any(a => a.Equals("--tree-only-train", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP tree-only train — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    string bobcatPath = Arg(args, "--bobcat",
        @"F:\New folder (2)\bobcat_klasyfikacja.las");
    string carDir = Arg(args, "--car-dir",
        @"F:\New folder (2)\CHMURY_2000\SKLASYFIKOWANE_POLITECHNIKA");
    string treeOutDir = Arg(args, "--out",
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoAPP", "TreeOnlyTrain",
            DateTime.Now.ToString("yyyyMMdd_HHmmss")));
    Directory.CreateDirectory(treeOutDir);

    int preferEvery = int.TryParse(Arg(args, "--prefer-every", "1"), out var pe) ? pe : 1;
    int restEvery = int.TryParse(Arg(args, "--rest-every", "50"), out var re) ? re : 50;
    int maxPrefer = int.TryParse(Arg(args, "--max-prefer", "60000"), out var mpv) ? mpv : 60_000;
    int maxRest = int.TryParse(Arg(args, "--max-rest", "100000"), out var mrv) ? mrv : 100_000;

    if (!File.Exists(bobcatPath))
    {
        Log("MISSING bobcat GT: " + bobcatPath);
        return 2;
    }

    // Prefer ONLY ASPRS 5 — class 4 flooded the budget and starved true trees.
    Log($"load bobcat prefer-classes 5 every={preferEvery}/{restEvery} max={maxPrefer}/{maxRest}…");
    var bobcat = await PointCloudIo.LoadLasPreferClassesAsync(
        bobcatPath,
        preferClasses:
        [
            AsprsClassification.HighVegetation,
            AsprsClassification.Tree
        ],
        preferEveryNth: preferEvery,
        restEveryNth: restEvery,
        maxPreferPoints: maxPrefer,
        maxRestPoints: maxRest);
    var bobHist = PointCloudClassifier.CountClasses(bobcat);
    Log($"bobcat pts={bobcat.Count:N0} classes=" +
        string.Join(',', bobHist.OrderByDescending(k => k.Value).Take(10)
            .Select(k => $"{k.Key}:{k.Value}")));

    // Binary remap: ASPRS 5 (+ tall med-veg) → trees; rest → Unclassified
    bobcat.EnableClassificationChannel();
    int treePos = 0, rest = 0;
    var demBob = new Dictionary<(int, int), double>();
    const double demCell = 2.0;
    for (int i = 0; i < bobcat.Count; i++)
    {
        double x = bobcat.OriginX + bobcat.X[i];
        double y = bobcat.OriginY + bobcat.Y[i];
        double z = bobcat.OriginZ + bobcat.Z[i];
        var key = ((int)Math.Floor(x / demCell), (int)Math.Floor(y / demCell));
        if (!demBob.TryGetValue(key, out double mz) || z < mz) demBob[key] = z;
    }
    for (int i = 0; i < bobcat.Count; i++)
    {
        byte c = bobcat.Classification[i];
        double x = bobcat.OriginX + bobcat.X[i];
        double y = bobcat.OriginY + bobcat.Y[i];
        double z = bobcat.OriginZ + bobcat.Z[i];
        var key = ((int)Math.Floor(x / demCell), (int)Math.Floor(y / demCell));
        double gz = demBob.TryGetValue(key, out double g) ? g : z;
        double hag = z - gz;
        bool isTree = c is AsprsClassification.HighVegetation or AsprsClassification.Tree
            || (c == AsprsClassification.MediumVegetation && hag >= 3.0);
        bobcat.Classification[i] = isTree
            ? AsprsClassification.HighVegetation
            : AsprsClassification.Unclassified;
        if (isTree) treePos++; else rest++;
    }
    Log($"binary remap: trees={treePos:N0} rest={rest:N0}");
    if (treePos < 200)
    {
        Log("WARN: very few tree positives — check bobcat class labels");
    }

    // Spatial holdout by 2×2 blocks so trees appear on both sides
    var trainCloud = new PointCloudBuffer { Name = "bobcat-train" };
    var holdCloud = new PointCloudBuffer { Name = "bobcat-hold" };
    trainCloud.EnableClassificationChannel();
    holdCloud.EnableClassificationChannel();
    double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
    double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
    for (int i = 0; i < bobcat.Count; i++)
    {
        double wx = bobcat.OriginX + bobcat.X[i];
        double wy = bobcat.OriginY + bobcat.Y[i];
        if (wx < minX) minX = wx; if (wx > maxX) maxX = wx;
        if (wy < minY) minY = wy; if (wy > maxY) maxY = wy;
    }
    double midX = 0.5 * (minX + maxX);
    double midY = 0.5 * (minY + maxY);
    for (int i = 0; i < bobcat.Count; i++)
    {
        double wx = bobcat.OriginX + bobcat.X[i];
        double wy = bobcat.OriginY + bobcat.Y[i];
        double wz = bobcat.OriginZ + bobcat.Z[i];
        // Checkerboard holdout: blocks (0,1)+(1,0) → hold
        int bx = wx < midX ? 0 : 1;
        int by = wy < midY ? 0 : 1;
        bool hold = (bx + by) == 1;
        var dest = hold ? holdCloud : trainCloud;
        dest.AddWorldPoint(wx, wy, wz, intensity: bobcat.Intensity[i]);
        dest.Classification[dest.Count - 1] = bobcat.Classification[i];
    }
    Log($"split train={trainCloud.Count:N0} hold={holdCloud.Count:N0} (checkerboard, no jitter)");

    // Centroid of bobcat train — synth/CAR must land nearby (CS2000), else DEM overflow.
    double cx = 0, cy = 0, cz = 0;
    int cn = Math.Min(trainCloud.Count, 8000);
    for (int i = 0; i < cn; i++)
    {
        cx += trainCloud.OriginX + trainCloud.X[i];
        cy += trainCloud.OriginY + trainCloud.Y[i];
        cz += trainCloud.OriginZ + trainCloud.Z[i];
    }
    cx /= Math.Max(1, cn); cy /= Math.Max(1, cn); cz /= Math.Max(1, cn);
    Log($"train centroid ≈ ({cx:F1}, {cy:F1}, {cz:F1})");

    // Enrich with synthetic urban trees (shifted into bobcat frame)
    var synth = PointCloudClassifier.CreateUrbanLabeledScene(seed: 42);
    SpecialistClassification.EnrichUrbanTraining(synth, seed: 11);
    for (int i = 0; i < synth.Count; i++)
    {
        byte c = synth.Classification[i];
        byte label = c == AsprsClassification.HighVegetation
            ? AsprsClassification.HighVegetation
            : AsprsClassification.Unclassified;
        double sx = (synth.OriginX + synth.X[i]) - 20.0; // synth scene ~[0,40]
        double sy = (synth.OriginY + synth.Y[i]) - 20.0;
        double sz = synth.OriginZ + synth.Z[i];
        trainCloud.AddWorldPoint(cx + sx, cy + sy + 40.0, cz + sz, intensity: synth.Intensity[i]);
        trainCloud.Classification[trainCloud.Count - 1] = label;
    }

    if (Directory.Exists(carDir))
    {

        var carFiles = Directory.GetFiles(carDir, "CAR_*.laz")
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList();
        int fileIdx = 0;
        foreach (var cf in carFiles)
        {
            Log($"hard-neg CAR {Path.GetFileName(cf)}…");
            var car = PointCloudLazIo.LoadSync(cf, everyNth: 40, maxPoints: 40_000);
            var clusters = new Dictionary<(int, int), List<int>>();
            for (int i = 0; i < car.Count; i++)
            {
                if (car.Classification[i] != AsprsClassification.Vehicle) continue;
                double x = car.OriginX + car.X[i];
                double y = car.OriginY + car.Y[i];
                var key = ((int)Math.Floor(x / 4.0), (int)Math.Floor(y / 4.0));
                if (!clusters.TryGetValue(key, out var list))
                {
                    list = new List<int>();
                    clusters[key] = list;
                }
                list.Add(i);
            }
            int added = 0;
            int clusterSlot = 0;
            foreach (var kv in clusters.OrderByDescending(k => k.Value.Count).Take(40))
            {
                var idxs = kv.Value;
                if (idxs.Count < 30) continue;
                double carCx = 0, carCy = 0, carCz = 0;
                foreach (int i in idxs)
                {
                    carCx += car.OriginX + car.X[i];
                    carCy += car.OriginY + car.Y[i];
                    carCz += car.OriginZ + car.Z[i];
                }
                carCx /= idxs.Count; carCy /= idxs.Count; carCz /= idxs.Count;
                double ox = cx + (fileIdx - 1.5) * 30.0 + (clusterSlot % 8) * 6.0;
                double oy = cy + 35.0 + (clusterSlot / 8) * 6.0;
                double oz = cz;
                clusterSlot++;
                foreach (int i in idxs)
                {
                    if (added >= 12_000) break;
                    double lx = (car.OriginX + car.X[i]) - carCx;
                    double ly = (car.OriginY + car.Y[i]) - carCy;
                    double lz = (car.OriginZ + car.Z[i]) - carCz;
                    if (Math.Abs(lx) > 5 || Math.Abs(ly) > 5 || Math.Abs(lz) > 3) continue;
                    trainCloud.AddWorldPoint(ox + lx, oy + ly, oz + lz, intensity: car.Intensity[i]);
                    trainCloud.Classification[trainCloud.Count - 1] = AsprsClassification.Unclassified;
                    added++;
                }
                if (added >= 12_000) break;
            }
            Log($"  +{added:N0} vehicle hard-negatives (local near bobcat)");
            fileIdx++;
        }
    }

    var treeDef = SpecialistClassification.UrbanSpecialists
        .First(d => d.ClassCode == AsprsClassification.HighVegetation);
    Log("\n=== HILLCLIMB tree specialist ===");
    Log($"pre-hc train={trainCloud.Count:N0} hold={holdCloud.Count:N0} " +
        $"trainBounds=[{trainCloud.Bounds.MinX:F1}..{trainCloud.Bounds.MaxX:F1}]×" +
        $"[{trainCloud.Bounds.MinY:F1}..{trainCloud.Bounds.MaxY:F1}]");
    SpecialistClassification.HillclimbResult hc;
    try
    {
        hc = SpecialistClassification.HillclimbSpecialist(treeDef, trainCloud, holdCloud);
    }
    catch (Exception ex)
    {
        Log("HILLCLIMB_FAIL: " + ex);
        await File.WriteAllTextAsync(Path.Combine(treeOutDir, "hillclimb_fail.txt"), ex.ToString());
        return 3;
    }
    foreach (var line in hc.Log) Log("  " + line);
    Log(hc.Best.Summary);

    var holdEval = SpecialistClassification.EvaluateSpecialist(hc.Best.Model, holdCloud, treeDef);
    Log("holdout " + holdEval.Summary);

    var synthHold = PointCloudClassifier.CreateUrbanLabeledScene(seed: 99);
    for (int i = 0; i < synthHold.Count; i++)
        synthHold.Classification[i] = synthHold.Classification[i] == AsprsClassification.HighVegetation
            ? AsprsClassification.HighVegetation
            : AsprsClassification.Unclassified;
    var synthEval = SpecialistClassification.EvaluateSpecialist(hc.Best.Model, synthHold, treeDef);
    Log("synth " + synthEval.Summary);

    // Keep calibrated thr; TreesOnly API still floors at 0.55 at inference
    string treeModelPath = Path.Combine(treeOutDir, "geoapp-spec-trees-only-v1.geoapp-cls.json");
    await hc.Best.Model.SaveAsync(treeModelPath);
    string libPath = await UserClassificationModelLibrary.SaveAsync(hc.Best.Model, "trees-only-v1");
    Log("model=" + treeModelPath);
    Log("library=" + libPath);

    Log("\n=== TreesOnly API on bobcat holdout ===");
    var holdPred = new PointCloudBuffer { Name = "hold-pred" };
    holdPred.EnableClassificationChannel();
    byte[] holdGt = new byte[holdCloud.Count];
    for (int i = 0; i < holdCloud.Count; i++)
    {
        holdPred.AddWorldPoint(
            holdCloud.OriginX + holdCloud.X[i],
            holdCloud.OriginY + holdCloud.Y[i],
            holdCloud.OriginZ + holdCloud.Z[i],
            intensity: holdCloud.Intensity[i]);
        holdGt[i] = holdCloud.Classification[i];
    }
    holdPred.FillClassification(AsprsClassification.Unclassified);
    var treesResult = PointCloudClassifier.Classify(
        holdPred, ClassificationMethodId.TreesOnly, hc.Best.Model);
    Log(treesResult.Summary);
    var maskEval = PointCloudClassifier.EvaluateAgainstLabels(
        holdPred, holdGt, [AsprsClassification.HighVegetation]);
    Log("trees-only eval " + maskEval.Summary);

    Log("\n=== Vehicle contamination (CAR) ===");
    double hybridCarAsTree = double.NaN, treesCarAsTree = double.NaN;
    if (Directory.Exists(carDir))
    {
        string carProbe = Directory.GetFiles(carDir, "CAR_*.laz")
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .First();
        var carCloud = PointCloudLazIo.LoadSync(carProbe, everyNth: 25, maxPoints: 80_000);
        byte[] carGt = (byte[])carCloud.Classification.Clone();
        int carN = carGt.Count(c => c == AsprsClassification.Vehicle);
        Log($"probe {Path.GetFileName(carProbe)} pts={carCloud.Count:N0} vehicles={carN:N0}");

        var carHybrid = PointCloudLazIo.LoadSync(carProbe, everyNth: 25, maxPoints: 80_000);
        PointCloudClassifier.Classify(carHybrid, ClassificationMethodId.GeoAppHybrid);
        int hybridHit = 0, hybridVeh = 0;
        for (int i = 0; i < carHybrid.Count; i++)
        {
            if (carGt[i] != AsprsClassification.Vehicle) continue;
            hybridVeh++;
            byte p = carHybrid.Classification[i];
            if (p is AsprsClassification.HighVegetation or AsprsClassification.MediumVegetation
                or AsprsClassification.LowVegetation or AsprsClassification.Tree)
                hybridHit++;
        }
        hybridCarAsTree = hybridVeh == 0 ? 0 : hybridHit / (double)hybridVeh;
        Log($"Hybrid: vehicle→veg rate={hybridCarAsTree:P2} ({hybridHit}/{hybridVeh})");

        var carTrees = PointCloudLazIo.LoadSync(carProbe, everyNth: 25, maxPoints: 80_000);
        PointCloudClassifier.Classify(carTrees, ClassificationMethodId.TreesOnly, hc.Best.Model);
        int treesHit = 0, treesVeh = 0;
        for (int i = 0; i < carTrees.Count; i++)
        {
            if (carGt[i] != AsprsClassification.Vehicle) continue;
            treesVeh++;
            if (carTrees.Classification[i] is AsprsClassification.HighVegetation or AsprsClassification.Tree)
                treesHit++;
        }
        treesCarAsTree = treesVeh == 0 ? 0 : treesHit / (double)treesVeh;
        Log($"TreesOnly: vehicle→tree rate={treesCarAsTree:P2} ({treesHit}/{treesVeh})");
    }

    var metrics = new StringBuilder();
    metrics.AppendLine($"tree-only-train {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    metrics.AppendLine($"bobcat={bobcatPath}");
    metrics.AppendLine($"train_pts={trainCloud.Count} hold_pts={holdCloud.Count} treePos={treePos}");
    metrics.AppendLine($"hold_F1+={holdEval.PositiveF1:F4} thr={holdEval.Threshold:F3}");
    metrics.AppendLine($"synth_F1+={synthEval.PositiveF1:F4}");
    metrics.AppendLine($"trees_only_eval={maskEval.Summary}");
    metrics.AppendLine($"hybrid_vehicle_to_veg={hybridCarAsTree:F4}");
    metrics.AppendLine($"trees_only_vehicle_to_tree={treesCarAsTree:F4}");
    metrics.AppendLine($"model={treeModelPath}");
    metrics.AppendLine($"library={libPath}");
    string treeMetricsPath = Path.Combine(treeOutDir, "metrics.txt");
    await File.WriteAllTextAsync(treeMetricsPath, metrics.ToString());
    Log("metrics=" + treeMetricsPath);
    Log("TREE_ONLY_TRAIN_OK");
    return 0;
}

// Vehicle-only train/eval vs CAR_* referencja klas GT (class 19 = car, 0 = background)
if (args.Any(a => a.Equals("--vehicle-only-train", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP vehicle-only train — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    string carDir = Arg(args, "--car-dir",
        @"F:\New folder (2)\CHMURY_2000\SKLASYFIKOWANE_POLITECHNIKA");
    string vehOutDir = Arg(args, "--out",
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoAPP", "VehicleOnlyTrain",
            DateTime.Now.ToString("yyyyMMdd_HHmmss")));
    Directory.CreateDirectory(vehOutDir);

    int everyNth = int.TryParse(Arg(args, "--every-nth", "25"), out var ven) ? ven : 25;
    int maxPts = int.TryParse(Arg(args, "--max-points", "80000"), out var vmp) ? vmp : 80_000;
    int maxTrainFiles = int.TryParse(Arg(args, "--max-train-files", "12"), out var vtf) ? vtf : 12;
    int maxTestFiles = int.TryParse(Arg(args, "--max-test-files", "4"), out var vxf) ? vxf : 4;

    if (!Directory.Exists(carDir))
    {
        Log("MISSING CAR dir: " + carDir);
        return 2;
    }

    static DateTime? TryParseCarDateVeh(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        foreach (var p in name.Split('_'))
        {
            if (DateTime.TryParseExact(p, "d.M.yyyy", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var dt))
                return dt;
            if (DateTime.TryParseExact(p, "dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out dt))
                return dt;
        }
        return null;
    }

    var allCar = Directory.GetFiles(carDir, "CAR_*.laz")
        .OrderBy(f => TryParseCarDateVeh(f) ?? DateTime.MinValue)
        .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
        .ToList();
    if (allCar.Count < 4)
    {
        Log("Need ≥4 CAR_*.laz, got " + allCar.Count);
        return 3;
    }

    int testN = Math.Min(maxTestFiles, Math.Max(1, allCar.Count / 5));
    var testFiles = allCar.TakeLast(testN).ToList();
    var trainPool = allCar.Except(testFiles).ToList();
    var trainFiles = trainPool
        .Where((_, i) => i % Math.Max(1, trainPool.Count / Math.Max(1, maxTrainFiles)) == 0)
        .Take(maxTrainFiles)
        .ToList();
    if (trainFiles.Count < 2)
        trainFiles = trainPool.Take(Math.Min(maxTrainFiles, trainPool.Count)).ToList();

    Log($"carDir={carDir} train={trainFiles.Count} test={testFiles.Count} everyNth={everyNth} maxPts={maxPts}");
    foreach (var f in trainFiles) Log("  train " + Path.GetFileName(f));
    foreach (var f in testFiles) Log("  test  " + Path.GetFileName(f));

    var trainClouds = new List<PointCloudBuffer>();
    foreach (var f in trainFiles)
    {
        var c = PointCloudLazIo.LoadSync(f, everyNth: everyNth, maxPoints: maxPts);
        c.EnableClassificationChannel();
        // Binary: 19 → Vehicle, everything else → Unclassified
        for (int i = 0; i < c.Count; i++)
        {
            c.Classification[i] = c.Classification[i] == AsprsClassification.Vehicle
                ? AsprsClassification.Vehicle
                : AsprsClassification.Unclassified;
        }
        var h = PointCloudClassifier.CountClasses(c);
        Log($"  {Path.GetFileName(f)} pts={c.Count:N0} veh={h.GetValueOrDefault(AsprsClassification.Vehicle):N0}");
        trainClouds.Add(c);
    }

    var vehDef = SpecialistClassification.UrbanSpecialists
        .First(d => d.ClassCode == AsprsClassification.Vehicle);

    // Merge train into one buffer for specialist hillclimb + holdout from first test file
    var trainMerged = new PointCloudBuffer { Name = "car-train" };
    trainMerged.EnableClassificationChannel();
    foreach (var c in trainClouds)
    {
        for (int i = 0; i < c.Count; i++)
        {
            trainMerged.AddWorldPoint(
                c.OriginX + c.X[i], c.OriginY + c.Y[i], c.OriginZ + c.Z[i],
                intensity: c.Intensity[i],
                classification: c.Classification[i]);
        }
    }

    var holdCloud = PointCloudLazIo.LoadSync(testFiles[0], everyNth: everyNth, maxPoints: maxPts);
    holdCloud.EnableClassificationChannel();
    for (int i = 0; i < holdCloud.Count; i++)
    {
        holdCloud.Classification[i] = holdCloud.Classification[i] == AsprsClassification.Vehicle
            ? AsprsClassification.Vehicle
            : AsprsClassification.Unclassified;
    }
    // Subsample for speed (stratified) — full merge can be 600k+
    static PointCloudBuffer SubsampleBinary(PointCloudBuffer src, byte pos, int maxTotal, int seed)
    {
        var rng = new Random(seed);
        var posIdx = new List<int>();
        var negIdx = new List<int>();
        for (int i = 0; i < src.Count; i++)
        {
            if (src.Classification[i] == pos) posIdx.Add(i);
            else negIdx.Add(i);
        }
        int wantPos = Math.Min(posIdx.Count, maxTotal / 2);
        int wantNeg = Math.Min(negIdx.Count, maxTotal - wantPos);
        // shuffle
        for (int i = posIdx.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (posIdx[i], posIdx[j]) = (posIdx[j], posIdx[i]); }
        for (int i = negIdx.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (negIdx[i], negIdx[j]) = (negIdx[j], negIdx[i]); }
        var dst = new PointCloudBuffer { Name = src.Name + "-sub" };
        dst.EnableClassificationChannel();
        void Take(List<int> idx, int n)
        {
            for (int k = 0; k < n; k++)
            {
                int i = idx[k];
                dst.AddWorldPoint(
                    src.OriginX + src.X[i], src.OriginY + src.Y[i], src.OriginZ + src.Z[i],
                    intensity: src.Intensity[i], classification: src.Classification[i]);
            }
        }
        Take(posIdx, wantPos);
        Take(negIdx, wantNeg);
        return dst;
    }

    var trainSub = SubsampleBinary(trainMerged, AsprsClassification.Vehicle, 50_000, 42);
    var holdSub = SubsampleBinary(holdCloud, AsprsClassification.Vehicle, 40_000, 7);
    Log($"merged train={trainMerged.Count:N0} → sub={trainSub.Count:N0}; hold={holdCloud.Count:N0} → sub={holdSub.Count:N0} ({Path.GetFileName(testFiles[0])})");

    Log("\n=== TRAIN vehicle specialist (light hillclimb) ===");
    // 3 levers instead of full 9-round hillclimb — enough for CAR binary
    SpecialistClassification.SpecialistEval? bestVeh = null;
    var vehLog = new List<string>();
    foreach (var (depth, trees, leaf) in new (int, int, int)[] { (8, 64, 8), (10, 96, 6), (12, 128, 4) })
    {
        var opts = SpecialistClassification.DefaultTrainOptions(vehDef);
        opts.MaxDepth = depth;
        opts.TreeCount = trees;
        opts.MinLeafSamples = leaf;
        opts.MaxSamples = 50_000;
        opts.Seed = 21 + depth + trees;
        var ev = SpecialistClassification.TrainSpecialist(trainSub, vehDef, opts, holdSub);
        var fine = SpecialistClassification.CalibrateThreshold(
            ev.Model, holdSub, AsprsClassification.Vehicle, fineGrid: true);
        ev.Model.DecisionThreshold = fine.Threshold;
        var measured = SpecialistClassification.EvaluateSpecialist(ev.Model, holdSub, vehDef);
        vehLog.Add($"d={depth} t={trees} leaf={leaf} thr={fine.Threshold:F3} F1+={measured.PositiveF1:F4}");
        Log("  " + vehLog[^1]);
        if (bestVeh is null || measured.PositiveF1 > bestVeh.PositiveF1)
            bestVeh = measured;
    }
    Log(bestVeh!.Summary);

    var holdEval = SpecialistClassification.EvaluateSpecialist(bestVeh.Model, holdSub, vehDef);
    Log("holdout " + holdEval.Summary);

    string vehModelPath = Path.Combine(vehOutDir, "geoapp-spec-vehicles-only-v1.geoapp-cls.json");
    await bestVeh.Model.SaveAsync(vehModelPath);
    string vehLib = await UserClassificationModelLibrary.SaveAsync(bestVeh.Model, "vehicles-only-v1");
    Log("model=" + vehModelPath);
    Log("library=" + vehLib);

    // Hold-out across all test files: precision (are predicted cars really cars?) + recall
    Log("\n=== HOLD-OUT VehiclesOnly vs CAR GT ===");
    double sumPrec = 0, sumRec = 0, sumF1 = 0, sumBgFp = 0;
    int nTested = 0;
    foreach (var tf in testFiles)
    {
        var raw = PointCloudLazIo.LoadSync(tf, everyNth: everyNth, maxPoints: maxPts);
        byte[] gt = (byte[])raw.Classification.Clone();
        for (int i = 0; i < gt.Length; i++)
            gt[i] = gt[i] == AsprsClassification.Vehicle
                ? AsprsClassification.Vehicle
                : AsprsClassification.Unclassified;

        var pred = PointCloudLazIo.LoadSync(tf, everyNth: everyNth, maxPoints: maxPts);
        pred.FillClassification(AsprsClassification.Unclassified);
        PointCloudClassifier.Classify(
            pred, ClassificationMethodId.VehiclesOnly, bestVeh.Model);

        int tp = 0, fp = 0, fn = 0, tn = 0;
        for (int i = 0; i < pred.Count; i++)
        {
            bool p = pred.Classification[i] == AsprsClassification.Vehicle;
            bool t = gt[i] == AsprsClassification.Vehicle;
            if (p && t) tp++;
            else if (p && !t) fp++;
            else if (!p && t) fn++;
            else tn++;
        }
        double prec = tp + fp == 0 ? 0 : tp / (double)(tp + fp);
        double rec = tp + fn == 0 ? 0 : tp / (double)(tp + fn);
        double f1 = prec + rec <= 0 ? 0 : 2 * prec * rec / (prec + rec);
        double bgFp = tn + fp == 0 ? 0 : fp / (double)(tn + fp); // background labeled as car
        Log($"  {Path.GetFileName(tf)}: prec={prec:P1} rec={rec:P1} F1={f1:P1} bg→car={bgFp:P2} (tp={tp} fp={fp} fn={fn})");
        sumPrec += prec; sumRec += rec; sumF1 += f1; sumBgFp += bgFp;
        nTested++;
    }
    double meanPrec = nTested == 0 ? 0 : sumPrec / nTested;
    double meanRec = nTested == 0 ? 0 : sumRec / nTested;
    double meanF1 = nTested == 0 ? 0 : sumF1 / nTested;
    double meanBgFp = nTested == 0 ? 0 : sumBgFp / nTested;
    Log($"MEAN hold-out: prec={meanPrec:P1} rec={meanRec:P1} F1={meanF1:P1} bg→car={meanBgFp:P2}");

    // Compare Hybrid contamination: background → vehicle on same probe
    Log("\n=== Hybrid vs VehiclesOnly contamination (probe) ===");
    string probe = testFiles[0];
    var probeGtCloud = PointCloudLazIo.LoadSync(probe, everyNth: everyNth, maxPoints: maxPts);
    byte[] probeGt = (byte[])probeGtCloud.Classification.Clone();
    int gtVeh = probeGt.Count(c => c == AsprsClassification.Vehicle);
    int gtBg = probeGt.Length - gtVeh;

    var hy = PointCloudLazIo.LoadSync(probe, everyNth: everyNth, maxPoints: maxPts);
    PointCloudClassifier.Classify(hy, ClassificationMethodId.GeoAppHybrid);
    int hyFp = 0, hyTp = 0;
    for (int i = 0; i < hy.Count; i++)
    {
        bool p = hy.Classification[i] == AsprsClassification.Vehicle;
        bool t = probeGt[i] == AsprsClassification.Vehicle;
        if (p && t) hyTp++;
        if (p && !t) hyFp++;
    }
    double hyPrec = hyTp + hyFp == 0 ? 0 : hyTp / (double)(hyTp + hyFp);
    double hyBgFp = gtBg == 0 ? 0 : hyFp / (double)gtBg;
    Log($"Hybrid: vehicle-prec={hyPrec:P1} bg→car={hyBgFp:P2} (tp={hyTp} fp={hyFp} gtVeh={gtVeh} gtBg={gtBg})");

    var vo = PointCloudLazIo.LoadSync(probe, everyNth: everyNth, maxPoints: maxPts);
    PointCloudClassifier.Classify(vo, ClassificationMethodId.VehiclesOnly, bestVeh.Model);
    int voFp = 0, voTp = 0, voPred = 0;
    var voOtherAsCar = new Dictionary<byte, int>();
    for (int i = 0; i < vo.Count; i++)
    {
        bool p = vo.Classification[i] == AsprsClassification.Vehicle;
        if (p) voPred++;
        bool t = probeGt[i] == AsprsClassification.Vehicle;
        if (p && t) voTp++;
        if (p && !t)
        {
            voFp++;
            byte orig = probeGtCloud.Classification[i]; // pre-remap original from reload... use probeGtCloud
            // probeGtCloud was remapped? No - probeGtCloud still has original 0/19
            byte origCls = probeGtCloud.Classification[i];
            voOtherAsCar[origCls] = voOtherAsCar.GetValueOrDefault(origCls) + 1;
        }
    }
    double voPrec = voTp + voFp == 0 ? 0 : voTp / (double)(voTp + voFp);
    double voBgFp = gtBg == 0 ? 0 : voFp / (double)gtBg;
    Log($"VehiclesOnly: vehicle-prec={voPrec:P1} bg→car={voBgFp:P2} predCars={voPred:N0} (tp={voTp} fp={voFp})");
    if (voOtherAsCar.Count > 0)
        Log("  FP by original GT class: " +
            string.Join(", ", voOtherAsCar.OrderByDescending(k => k.Value)
                .Select(k => $"{k.Key}={k.Value}")));

    var metrics = new StringBuilder();
    metrics.AppendLine($"vehicle-only-train {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    metrics.AppendLine($"carDir={carDir}");
    metrics.AppendLine($"train_files={trainFiles.Count} test_files={testFiles.Count}");
    metrics.AppendLine($"hold_F1+={holdEval.PositiveF1:F4} thr={holdEval.Threshold:F3}");
    metrics.AppendLine($"mean_prec={meanPrec:F4} mean_rec={meanRec:F4} mean_F1={meanF1:F4} mean_bg_to_car={meanBgFp:F4}");
    metrics.AppendLine($"hybrid_prec={hyPrec:F4} hybrid_bg_to_car={hyBgFp:F4}");
    metrics.AppendLine($"vehicles_only_prec={voPrec:F4} vehicles_only_bg_to_car={voBgFp:F4}");
    metrics.AppendLine($"model={vehModelPath}");
    string vehMetricsPath = Path.Combine(vehOutDir, "metrics.txt");
    await File.WriteAllTextAsync(vehMetricsPath, metrics.ToString());
    Log("metrics=" + vehMetricsPath);
    Log("VEHICLE_ONLY_TRAIN_OK");
    return 0;
}

// Trees-only: ONLY ASPRS 5, everything else Unclassified (+ optional train from local GT dir)
if (args.Any(a => a.Equals("--trees-only-smoke", StringComparison.OrdinalIgnoreCase)
               || a.Equals("--train-trees-only", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP trees-only smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    string treesLabeledDir = Arg(args, "--labeled-dir", "");
    string treesOutDir = Arg(args, "--out-trees", Path.Combine(Path.GetTempPath(), "geoapp_trees_only"));
    Directory.CreateDirectory(treesOutDir);

    ClassificationModel treesModel;
    if (!string.IsNullOrWhiteSpace(treesLabeledDir) && Directory.Exists(treesLabeledDir))
    {
        Log($"train-trees-only from local GT: {treesLabeledDir}");
        var files = Directory.GetFiles(treesLabeledDir, "*.laz")
            .Concat(Directory.GetFiles(treesLabeledDir, "*.las"))
            .OrderBy(f => f).Take(12).ToList();
        if (files.Count == 0)
            throw new Exception("Brak LAZ/LAS w --labeled-dir (uruchom na self-hosted z dyskiem użytkownika).");
        var clouds = new List<PointCloudBuffer>();
        foreach (var f in files)
        {
            Log("  load " + Path.GetFileName(f));
            var c = PointCloudLazIo.LoadSync(f, everyNth: 20, maxPoints: 80_000);
            // Binary remap so multi-class GT becomes trees vs rest
            if (c.HasClassification)
            {
                for (int i = 0; i < c.Count; i++)
                {
                    byte cls = c.Classification[i];
                    c.Classification[i] = cls is AsprsClassification.HighVegetation or AsprsClassification.Tree
                        ? AsprsClassification.HighVegetation
                        : AsprsClassification.Unclassified;
                }
            }
            clouds.Add(c);
        }
        var treesTrain = ClassificationModelTrainer.TrainFromLabeledClouds(clouds, new ClassificationTrainOptions
        {
            ModelName = "user-trees-only",
            TreeCount = 64,
            MaxDepth = 10,
            MaxSamples = 80_000,
            UseGeometricFeatures = true,
            StratifyByClass = true,
            BalancedBootstrap = true,
            SoftVoting = true,
            UseEntropySplit = true,
            BinaryPositiveClass = AsprsClassification.HighVegetation,
            BinaryRestClass = AsprsClassification.Unclassified,
            SkipUnlabeled = true,
            Seed = 17
        }, new Progress<PointCloudJobProgress>(p => Log($"  [{p.PercentLabel}] {p.Message}")));
        Log(treesTrain.Summary);
        treesModel = treesTrain.Model;
        treesModel.SpecialistPositiveClass = AsprsClassification.HighVegetation;
        treesModel.SpecialistRestClass = AsprsClassification.Unclassified;
        treesModel.DecisionThreshold = Math.Max(treesModel.DecisionThreshold, 0.55);
        string path = Path.Combine(treesOutDir, treesModel.Name + ".geoapp-cls.json");
        await treesModel.SaveAsync(path);
        await UserClassificationModelLibrary.SaveAsync(treesModel, "trees-only-v1");
        Log("saved=" + path);
    }
    else
    {
        // Synthetic path (cloud CI): bundled specialist + scrub
        string packDir = SpecialistClassification.ResolveBundledPackDir();
        string treesPath = Path.Combine(packDir, "geoapp-spec-trees-v1.geoapp-cls.json");
        if (!File.Exists(treesPath))
            throw new Exception("Brak geoapp-spec-trees-v1 — podaj --labeled-dir na self-hosted.");
        treesModel = await ClassificationModel.LoadAsync(treesPath);
        Log("using bundled " + treesPath);
    }

    var scene = PointCloudClassifier.CreateUrbanLabeledScene(seed: 99);
    byte[] gt = (byte[])scene.Classification.Clone();
    scene.FillClassification(AsprsClassification.Unclassified);
    var fractions = new List<double>();
    var job = new Progress<PointCloudJobProgress>(p => fractions.Add(p.ClampedFraction));
    var res = PointCloudClassifier.Classify(
        scene, ClassificationMethodId.TreesOnly, treesModel, jobProgress: job);
    Log(res.Summary);
    if (fractions.Count == 0 || fractions.Max() < 0.99)
        throw new Exception("trees-only progress did not reach ~100%");

    var counts = PointCloudClassifier.CountClasses(scene);
    foreach (var kv in counts)
    {
        if (kv.Key is not (AsprsClassification.HighVegetation or AsprsClassification.Unclassified or AsprsClassification.Created))
            throw new Exception($"trees-only leaked class {kv.Key}={kv.Value}");
    }
    // Recall on true trees should stay useful on synthetic
    int tp = 0, fn = 0, fp = 0;
    for (int i = 0; i < scene.Count; i++)
    {
        bool isTree = gt[i] == AsprsClassification.HighVegetation;
        bool pred = scene.Classification[i] == AsprsClassification.HighVegetation;
        if (isTree && pred) tp++;
        else if (isTree && !pred) fn++;
        else if (!isTree && pred) fp++;
    }
    double prec = tp + fp == 0 ? 0 : tp / (double)(tp + fp);
    double rec = tp + fn == 0 ? 0 : tp / (double)(tp + fn);
    Log($"trees-only prec={prec:P1} rec={rec:P1} tp={tp} fp={fp} fn={fn}");
    if (prec < 0.85)
        throw new Exception($"trees-only precision too low: {prec:F3} (non-trees dumped as green)");
    Log("TREES_ONLY_OK");
    return 0;
}

// Denoise ×4 independent tools (okna / wysoko / nisko / obiekt-NMPT)
if (args.Any(a => a.Equals("--denoise-smoke", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP denoise×4 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    var cloud = PointCloudBuffer.CreateSynthetic(4000, seed: 11);
    // inject below-ground + high spikes + interior ghosts
    var rng = new Random(3);
    for (int i = 0; i < 80; i++)
        cloud.AddWorldPoint(rng.NextDouble() * 20, rng.NextDouble() * 20, -2 - rng.NextDouble(), intensity: 30);
    for (int i = 0; i < 60; i++)
        cloud.AddWorldPoint(rng.NextDouble() * 20, rng.NextDouble() * 20, 80 + rng.NextDouble() * 10, intensity: 40);
    int before = cloud.Count;
    var opt = new PointCloudDenoiseOptions
    {
        EnableWindowReflection = true,
        EnableClipTooHigh = true,
        ClipHighHagMeters = 40,
        EnableClipBelowGround = true,
        ClipLowHagMeters = -0.35,
        RemovePoints = true
    };
    var r = PointCloudDenoise.Run(cloud, opt);
    Log(r.Summary);
    if (r.Cloud.Count >= before)
        throw new Exception("denoise removed nothing");
    if (r.BelowGroundRemoved < 10)
        throw new Exception("expected below-ground removals");
    if (r.TooHighRemoved < 10)
        throw new Exception("expected too-high removals");

    // Window ghosts behind a facade must actually be removed. A density+maxHAG
    // mask labels the ghost cell as wall, so the old cleaner dropped nothing.
    var building = new PointCloudBuffer { Name = "window-building" };
    building.SetOrigin(0, 0, 0);
    for (int ix = 0; ix <= 40; ix++)
    for (int iy = 0; iy <= 32; iy++)
        building.AddWorldPoint(ix * 0.25, iy * 0.25, 0.05, intensity: 80);
    for (int i = 0; i < 4000; i++)
    {
        double x = rng.NextDouble() * 10;
        double z = 1.0 + rng.NextDouble() * 3.2;
        building.AddWorldPoint(x, 0, z, intensity: 90);
        building.AddWorldPoint(x, 8, z, intensity: 90);
        building.AddWorldPoint(0, rng.NextDouble() * 8, z, intensity: 90);
        building.AddWorldPoint(10, rng.NextDouble() * 8, z, intensity: 90);
    }
    int ghost0 = building.Count;
    // Isolated interior ghosts: >0.5 m apart so each stays under the neighbor cap.
    for (int gx = 0; gx < 8; gx++)
    for (int gy = 0; gy < 5; gy++)
        building.AddWorldPoint(2.2 + gx * 0.7, 2.0 + gy * 0.7, 1.6, intensity: 3);
    int ghosts = building.Count - ghost0;
    var winR = PointCloudDenoise.Run(building, new PointCloudDenoiseOptions
    {
        EnableWindowReflection = true,
        WindowReflectionDepthMeters = 4.0,
        WindowMaxNeighbors = 4,
        RemovePoints = true
    });
    Log($"window-synth ghosts={ghosts} removed={winR.WindowReflectionRemoved} after={winR.Cloud.Count}");
    if (winR.WindowReflectionRemoved < ghosts / 2)
        throw new Exception($"window cleaning expected to drop interior ghosts, got {winR.WindowReflectionRemoved}/{ghosts}");

    // Object / NMPT-buffer: dense roof slab + sparse noise above
    var roof = new PointCloudBuffer { Name = "nmpt-roof" };
    roof.SetOrigin(0, 0, 0);
    for (int ix = 0; ix < 20; ix++)
    for (int iy = 0; iy < 20; iy++)
        for (int k = 0; k < 4; k++)
            roof.AddWorldPoint(ix * 0.25 + 0.02 * k, iy * 0.25, 10.0 + 0.02 * k, intensity: 120);
    int roofNoise = 0;
    for (int i = 0; i < 40; i++)
    {
        roof.AddWorldPoint(rng.NextDouble() * 5, rng.NextDouble() * 5, 12.0 + rng.NextDouble() * 8, intensity: 20);
        roofNoise++;
    }
    int roofBefore = roof.Count;
    var objOpt = new PointCloudDenoiseOptions
    {
        EnableObjectNmptBuffer = true,
        ObjectNmptBufferMeters = 0.5,
        ObjectNmptCellMeters = 0.5,
        ObjectNmptMinPointsPerCell = 6,
        ObjectNmptMinPointsPerBin = 2,
        RemovePoints = true
    };
    var objR = PointCloudDenoise.Run(roof, objOpt);
    Log(objR.Summary);
    if (objR.ObjectNmptRemoved < roofNoise / 2)
        throw new Exception($"object-NMPT expected to remove floating noise, got {objR.ObjectNmptRemoved}");
    if (objR.Cloud.Count >= roofBefore)
        throw new Exception("object-NMPT removed nothing");
    // Roof slab should largely survive (buffer 0.5 m above ~10 m top)
    if (objR.Cloud.Count < roofBefore - roofNoise - 20)
        throw new Exception("object-NMPT removed too much of the dense roof");

    // Each tool alone via toolkit catalog
    foreach (var id in new[]
             {
                 ScanToolId.WindowReflectionDenoise, ScanToolId.ClipTooHigh,
                 ScanToolId.ClipBelowGround, ScanToolId.ObjectNmptBufferDenoise
             })
    {
        var tr = ScanCloudToolkit.Run(id, cloud);
        Log($"{id}: {(tr.Ok ? "OK" : "FAIL")} {tr.Message}");
        if (!tr.Ok) throw new Exception("denoise tool fail: " + id);
    }
    if (ScanToolkitCatalog.Count < 30)
        throw new Exception("expected ≥30 scan tools");
    Log("DENOISE_OK");
    return 0;
}

// Urban multi-class F1 (ground/cars/veg/trees/buildings/sidewalks/fences) + georef residual report
if (args.Any(a => a.Equals("--urban-cls-f1", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP urban classification F1 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    var urbanGt = PointCloudClassifier.CreateUrbanLabeledScene(seed: 42);
    var urbanHist = PointCloudClassifier.CountClasses(urbanGt);
    Log($"GT pkt={urbanGt.Count:N0}");
    foreach (var kv in urbanHist.OrderByDescending(k => k.Value))
        Log($"  {kv.Key} {AsprsClassification.NameFor(kv.Key)}: {kv.Value:N0}");

    byte[] gt = (byte[])urbanGt.Classification.Clone();
    urbanGt.FillClassification(AsprsClassification.Unclassified);

    var hybrid = PointCloudClassifier.Classify(urbanGt, ClassificationMethodId.GeoAppHybrid);
    Log("Hybrid: " + hybrid.Summary);
    var evalH = PointCloudClassifier.EvaluateAgainstLabels(urbanGt, gt, AsprsClassification.UrbanTargetClasses);
    Log("Hybrid F1: " + evalH.Summary);
    foreach (byte c in AsprsClassification.UrbanTargetClasses)
        Log($"  F1 {AsprsClassification.NameFor(c)}={evalH.F1.GetValueOrDefault(c):P1}");

    // Eigen* (wire rule tightened — no facade→WireConductor)
    urbanGt.FillClassification(AsprsClassification.Unclassified);
    var eigen = PointCloudClassifier.Classify(urbanGt, ClassificationMethodId.EigenGeometric);
    Log("Eigen: " + eigen.Summary);
    var evalE = PointCloudClassifier.EvaluateAgainstLabels(urbanGt, gt, AsprsClassification.UrbanTargetClasses);
    Log("Eigen F1: " + evalE.Summary);
    foreach (byte c in AsprsClassification.UrbanTargetClasses)
        Log($"  F1 {AsprsClassification.NameFor(c)}={evalE.F1.GetValueOrDefault(c):P1}");

    // RF model on a fresh labeled copy
    var trainCloud = PointCloudClassifier.CreateUrbanLabeledScene(seed: 42);
    // SoftVoting+BalancedBootstrap (hillclimb A) — bez regresji vs baseline ~98.7%
    var urbanTrain = ClassificationModelTrainer.TrainFromLabeledCloud(trainCloud, new ClassificationTrainOptions
    {
        ModelName = "urban-semantic-v1",
        TreeCount = 48,
        MaxSamples = 40_000,
        MaxDepth = 8,
        UseGeometricFeatures = true,
        StratifyByClass = true,
        BalancedBootstrap = true,
        SoftVoting = true,
        UseEntropySplit = true,
        SkipUnlabeled = true,
        Seed = 7
    });
    Log("Train: " + urbanTrain.Summary);
    var testCloud = PointCloudClassifier.CreateUrbanLabeledScene(seed: 99);
    byte[] gt2 = (byte[])testCloud.Classification.Clone();
    testCloud.FillClassification(AsprsClassification.Unclassified);
    PointCloudClassifier.Classify(testCloud, ClassificationMethodId.TrainedModel, urbanTrain.Model);
    var evalM = PointCloudClassifier.EvaluateAgainstLabels(testCloud, gt2, AsprsClassification.UrbanTargetClasses);
    Log("Model F1: " + evalM.Summary);

    double macroH = AsprsClassification.UrbanTargetClasses.Average(c => evalH.F1.GetValueOrDefault(c));
    double macroE = AsprsClassification.UrbanTargetClasses.Average(c => evalE.F1.GetValueOrDefault(c));
    double macroM = AsprsClassification.UrbanTargetClasses.Average(c => evalM.F1.GetValueOrDefault(c));
    Log($"macroF1 hybrid={macroH:P1} eigen={macroE:P1} model={macroM:P1}");
    // Floors after 0.8.x hillclimb (baseline main ~61% hybrid / ~98.7% RF) — no regression
    if (macroH < 0.70)
        throw new Exception($"Hybrid urban macroF1 regression: {macroH:F3} < 0.70");
    if (macroE < 0.70)
        throw new Exception($"Eigen urban macroF1 regression: {macroE:F3} < 0.70");
    if (macroM < 0.95)
        throw new Exception($"RF urban macroF1 regression: {macroM:F3} < 0.95");

    // Georef exists + residual report (no CRS tag — documented gap)
    var (local, gcps, _) = PointCloudGeoreferencer.CreateSyntheticGeorefDemo(ScannerKind.Mls, 12_000);
    var geo = PointCloudGeoreferencer.Apply(local, gcps, ScannerKind.Mls);
    Log(geo.Summary);
    Log(geo.QualityNote);
    Log(geo.CrsGapNote);
    if (!geo.ResidualsOk && geo.Transform.Rmse > 0.5)
        throw new Exception("Georef RMSE unexpectedly high: " + geo.Transform.Rmse);
    string urbanGeorefReport = Path.Combine(Path.GetTempPath(), "geoapp_georef_urban_smoke.txt");
    await PointCloudGeoreferencer.SaveTransformReportAsync(geo, urbanGeorefReport);
    Log("georef_report=" + urbanGeorefReport);

    string urbanModelPath = Path.Combine(Path.GetTempPath(), "urban-semantic-v1.geoapp-cls.json");
    await urbanTrain.Model.SaveAsync(urbanModelPath);
    Log("model=" + urbanModelPath);
    Log("URBAN_CLS_F1_OK");
    return 0;
}

// One-class specialists (class vs rest) — F1+ ≥ 0.90 each on synthetic urban GT
if (args.Any(a => a.Equals("--specialist-cls-f1", StringComparison.OrdinalIgnoreCase)))
{
    Log($"GeoAPP specialist one-class F1 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    string packDir = SpecialistClassification.ResolveBundledPackDir();
    IReadOnlyList<ClassificationModel> pack;
    if (Directory.Exists(packDir)
        && File.Exists(Path.Combine(packDir, SpecialistClassification.UrbanSpecialists[0].FileName)))
    {
        Log("Loading pack: " + packDir);
        pack = await SpecialistClassification.LoadPackAsync(packDir);
    }
    else
    {
        string tmpPack = Path.Combine(Path.GetTempPath(), "geoapp_specialists_smoke");
        Log("Pack missing — training to " + tmpPack);
        pack = await SpecialistClassification.TrainExportUrbanPackAsync(
            tmpPack, hillclimb: true, progress: new Progress<string>(Log));
        packDir = tmpPack;
    }

    var holdout = PointCloudClassifier.CreateUrbanLabeledScene(seed: 99);
    bool allOk = true;
    foreach (var def in SpecialistClassification.UrbanSpecialists)
    {
        var model = pack.First(m => m.SpecialistPositiveClass == def.ClassCode);
        var ev = SpecialistClassification.EvaluateSpecialist(model, holdout, def);
        Log(ev.Summary + (ev.MeetsTarget ? " PASS" : " FAIL"));
        if (!ev.MeetsTarget) allOk = false;

        // Single-specialist API
        var oneCloud = PointCloudClassifier.CreateUrbanLabeledScene(seed: 99);
        byte[] gtOne = (byte[])oneCloud.Classification.Clone();
        // Binary GT: positive vs rest
        for (int i = 0; i < gtOne.Length; i++)
            gtOne[i] = gtOne[i] == def.ClassCode ? def.ClassCode : AsprsClassification.Unclassified;
        oneCloud.FillClassification(AsprsClassification.Unclassified);
        SpecialistClassification.ClassifyOne(oneCloud, model);
        var binEval = PointCloudClassifier.EvaluateAgainstLabels(oneCloud, gtOne, [def.ClassCode]);
        double f1One = binEval.F1.GetValueOrDefault(def.ClassCode);
        Log($"  ClassifyOne F1+={f1One:P2}");
        if (f1One + 1e-9 < SpecialistClassification.TargetPositiveF1)
            allOk = false;
    }

    var ensCloud = PointCloudClassifier.CreateUrbanLabeledScene(seed: 99);
    var ens = SpecialistClassification.ClassifyAndEvalEnsemble(ensCloud, pack);
    Log("Ensemble: " + ens.Eval?.Summary);
    Log($"Ensemble macroF1={ens.Eval?.MacroF1:P2}");

    // Multi-class urban RF must still work (no regression)
    var mcTrain = PointCloudClassifier.CreateUrbanLabeledScene(seed: 42);
    var mc = ClassificationModelTrainer.TrainFromLabeledCloud(mcTrain, new ClassificationTrainOptions
    {
        ModelName = "urban-mc-regression",
        TreeCount = 32,
        MaxSamples = 30_000,
        MaxDepth = 8,
        UseGeometricFeatures = true,
        StratifyByClass = true,
        Seed = 3
    });
    var mcTest = PointCloudClassifier.CreateUrbanLabeledScene(seed: 77);
    byte[] mcGt = (byte[])mcTest.Classification.Clone();
    mcTest.FillClassification(AsprsClassification.Unclassified);
    PointCloudClassifier.Classify(mcTest, ClassificationMethodId.TrainedModel, mc.Model);
    var mcEval = PointCloudClassifier.EvaluateAgainstLabels(mcTest, mcGt, AsprsClassification.UrbanTargetClasses);
    Log("Multi-class RF regression: " + mcEval.Summary);
    double mcMacro = AsprsClassification.UrbanTargetClasses.Average(c => mcEval.F1.GetValueOrDefault(c));
    if (mcMacro < 0.45)
        throw new Exception($"Multi-class regression failed macroF1={mcMacro:F3}");

    if (!allOk)
        throw new Exception("One or more specialists below F1 0.90 on synthetic holdout.");
    Log("SPECIALIST_CLS_F1_OK pack=" + packDir);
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
        if (alg is ClassificationMethodId.TrainedModel or ClassificationMethodId.SpecialistEnsemble
            or ClassificationMethodId.TreesOnly or ClassificationMethodId.VehiclesOnly
            or ClassificationMethodId.FencesOnly or ClassificationMethodId.PolesOnly
            or ClassificationMethodId.PeopleOnly)
            continue;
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
var train = ClassificationModelTrainer.TrainFromLabeledCloud(labeled, new ClassificationTrainOptions
{
    ModelName = "politechnika-car",
    TreeCount = 40,
    MaxSamples = 40_000,
    MaxDepth = 6,
    KeepCreatedAsBackground = true,
    SkipUnlabeled = true,
    IncludeClasses = new HashSet<byte> { AsprsClassification.Created, AsprsClassification.Vehicle },
    UseGeometricFeatures = true,
    StratifyByClass = true,
    Seed = 42
});
Log(train.Summary);
string modelPath = Path.Combine(outDir, "politechnika-car.geoapp-cls.json");
await train.Model.SaveAsync(modelPath);
await UserClassificationModelLibrary.SaveAsync(train.Model, train.Model.Name);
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
        Log($"  agree vs referencja klas: {a:P1}");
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
        Log($"Zgodność model vs referencja klas (subsample): {agree:P1}");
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

// 6) sesja FOSS poses assemble (subset)
Log("\n=== 6) Referencja sesja FOSS poses.reg ===");
var hdm = ContinuousScanAssembler.AssembleSync(continuous, new ContinuousScanAssembler.AssembleOptions
{
    MaxFrames = 24,
    EveryNthPoint = 30,
    MaxPointsPerFrame = 25_000,
    AssembleFromSessionPoses = true
}, new Progress<string>(msg => Log("  " + msg)), default);
Log(hdm.Summary);

sw.Stop();
Log($"\nDONE in {sw.Elapsed.TotalSeconds:F1}s");
string reportPath = Path.Combine(outDir, "report.txt");
await File.WriteAllTextAsync(reportPath, report.ToString());
Log("report=" + reportPath);
Console.WriteLine("REPORT_PATH=" + reportPath);
return 0;

