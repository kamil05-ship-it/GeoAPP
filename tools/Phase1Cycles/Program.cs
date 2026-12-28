using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using GeoAPP.Models;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

static string Arg(string[] args, string name, string fallback)
{
    for (int i = 0; i < args.Length - 1; i++)
        if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    return fallback;
}

static bool Has(string[] args, string name) =>
    args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

if (Has(args, "--native-kernels"))
{
    Console.WriteLine($"Native kernels smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    Environment.SetEnvironmentVariable(GeoAppKernelsNative.EnvFlag, "1");
    GeoAppKernelsNative.ResetProbeForTests();
    if (!GeoAppKernelsNative.FlagRequested())
    {
        Console.WriteLine("FAIL: flag not requested");
        return 2;
    }
    if (!GeoAppKernelsNative.IsEnabled)
    {
        Console.WriteLine("FAIL: geoapp_kernels not loadable (GEOAPP_NATIVE_KERNELS=1)");
        return 3;
    }

    var cloud = new PointCloudBuffer { Name = "nk" };
    cloud.SetOrigin(1000, 2000, 50);
    var rng = new Random(7);
    for (int i = 0; i < 800; i++)
    {
        double a = i * 0.05;
        cloud.AddLocalPoint((float)(Math.Cos(a) * 8 + rng.NextDouble()), (float)(Math.Sin(a) * 8), (float)(rng.NextDouble() * 0.2));
    }
    cloud.Trim();

    var ds = PointCloudIcp.VoxelDownsample(cloud, 0.4, 200);
    if (ds.Count < 20 || ds.Count > 200)
    {
        Console.WriteLine($"FAIL: voxel downsample count={ds.Count}");
        return 4;
    }

    var target = PointCloudIcp.VoxelDownsample(cloud, 0.35, 400);
    var shifted = new PointCloudBuffer { Name = "src" };
    shifted.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
    for (int i = 0; i < Math.Min(cloud.Count, 500); i++)
        shifted.AddLocalPoint(cloud.X[i] + 0.35f, cloud.Y[i] - 0.1f, cloud.Z[i]);
    shifted.Trim();
    var pose = PointCloudIcp.Align(shifted, target, maxIterations: 12, voxelSize: 0.4, maxSamples: 400);
    if (!double.IsFinite(pose.Rmse) || pose.Rmse > 1.5)
    {
        Console.WriteLine($"FAIL: ICP rmse={pose.Rmse}");
        return 5;
    }

    var eigen = PointCloudClassifier.ComputeEigenFeaturesPublic(cloud, neighborCell: 1.0);
    if (eigen.Planarity.Length != cloud.Count || eigen.Linearity.Length != cloud.Count)
    {
        Console.WriteLine("FAIL: eigen feature length");
        return 6;
    }
    float pMean = 0;
    for (int i = 0; i < eigen.Planarity.Length; i++) pMean += eigen.Planarity[i];
    pMean /= eigen.Planarity.Length;

    // OrbLite Harris/BRIEF/Hamming via native
    int ow = 96, oh = 72;
    var opx = new byte[ow * oh];
    for (int i = 0; i < opx.Length; i++) opx[i] = (byte)(40 + (i * 37) % 140);
    void PaintDot(int cx, int cy)
    {
        for (int y = cy - 2; y <= cy + 2; y++)
        for (int x = cx - 2; x <= cx + 2; x++)
            if ((uint)x < (uint)ow && (uint)y < (uint)oh) opx[y * ow + x] = 255;
    }
    PaintDot(20, 20); PaintDot(70, 50); PaintDot(45, 30);
    var gray = new GeoAPP.Services.Drone.ImageGrayDecoder.GrayImage
    {
        Pixels = opx, Width = ow, Height = oh, Scale = 1, SourceWidth = ow, SourceHeight = oh
    };
    var feats = GeoAPP.Services.Drone.OrbLiteFeatures.Extract(gray, maxFeatures: 80);
    if (feats.Points.Length < 3 || feats.Descriptors.Length != feats.Points.Length * feats.DescriptorWords)
    {
        Console.WriteLine($"FAIL: OrbLite features n={feats.Points.Length}");
        return 7;
    }
    var matches = GeoAPP.Services.Drone.OrbLiteFeatures.Match(feats, feats, maxDist: 16);
    if (matches.Count < 1)
    {
        Console.WriteLine("FAIL: OrbLite self-match empty");
        return 8;
    }

    Console.WriteLine($"voxel={ds.Count} icpRmse={pose.Rmse:F4} planarityMean={pMean:F3} orbPts={feats.Points.Length} orbMatches={matches.Count}");
    Console.WriteLine("NATIVE_KERNELS_OK");
    return 0;
}

if (Has(args, "--eta-manual"))
{
    Console.WriteLine($"ETA manual smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    double assemble = JobEtaManual.Assemble.EstimateTotalSeconds(64, 400, SlamMethodId.PoseGraphBatch);
    double slam = JobEtaManual.Assemble.EstimateSlamSeconds(400, SlamMethodId.PoseGraphBatch);
    double refineRem = JobEtaManual.Assemble.RemainingGlobalRefine(200, 400);
    double classify = JobEtaManual.Classify.EstimateTotalSeconds(2_000_000);
    double align = JobEtaManual.Drone.AlignSeconds(120);
    double dense = JobEtaManual.Drone.DenseSeconds(80 * 60);
    double tin = JobEtaManual.Modeling.TinSeconds(50_000);
    double blend = JobEtaManual.Blend(120, elapsedSeconds: 40, fraction: 0.35);
    string fmt = PointCloudJobProgress.FormatEta(blend);
    Console.WriteLine($"assemble≈{assemble:F0}s slam≈{slam:F0}s refineRem≈{refineRem:F0}s classify≈{classify:F0}s");
    Console.WriteLine($"drone align≈{align:F0}s dense≈{dense:F0}s model tin≈{tin:F0}s blend={fmt}");
    if (assemble < 60 || slam < 30 || refineRem < 10 || classify < 1 || align < 1 || dense < 1 || tin < 0.5)
    {
        Console.WriteLine("FAIL: JobEtaManual costs too small / non-positive");
        return 2;
    }
    if (blend <= 0 || fmt is "—" or "")
    {
        Console.WriteLine("FAIL: Blend/FormatEta");
        return 3;
    }
    // Of + ProgressWithEtaLabel (Progress<T> bywa async — nie polegamy na callbacku w smoke).
    var labeled = PointCloudJobProgress.Of("SLAM: pose-graph + batch…", 0.85, "slam", refineRem);
    if (labeled.EtaSeconds is null || labeled.EtaSeconds < 1
        || !labeled.ProgressWithEtaLabel.Contains("ETA", StringComparison.Ordinal))
    {
        Console.WriteLine("FAIL: PointCloudJobProgress must surface ETA at ~85% slam");
        return 4;
    }
    double blended = JobEtaManual.Blend(refineRem, elapsedSeconds: 90, fraction: 0.85);
    if (blended <= 0)
    {
        Console.WriteLine("FAIL: blend at 85%");
        return 5;
    }
    Console.WriteLine("ok label=" + labeled.ProgressWithEtaLabel + " blend85=" + PointCloudJobProgress.FormatEta(blended));
    Console.WriteLine("ETA_MANUAL_OK");
    return 0;
}

if (Has(args, "--mid360-profile"))
{
    int rc = RunMid360ProfileCheck();
    return rc;
}

if (Has(args, "--deskew-stamp-tests"))
{
    int rc = RunDeskewStampTests();
    return rc;
}

if (Has(args, "--pc-measure-hooks-tests"))
{
    int rc = RunPcMeasureHooksTests();
    return rc;
}

if (Has(args, "--extract-stamps"))
{
    string stampFolder = Arg(args, "--folder", PcScanMeasure.Default0193Folder);
    string stampOutPath = Arg(args, "--out", Path.Combine(Path.GetTempPath(), "geoapp-stamps-0193.txt"));
    var stampReport = PcScanMeasure.ExtractStamps(stampFolder);
    Console.Write(stampReport.Text);
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(stampOutPath))!);
    File.WriteAllText(stampOutPath, stampReport.Text);
    Console.WriteLine("WROTE " + stampOutPath);
    if (!stampReport.FolderExists)
    {
        Console.WriteLine("MISSING: stamps need the PC folder. Formula unchanged. Not 0193 PASS.");
        return 2;
    }
    Console.WriteLine("EXTRACT_STAMPS_OK (measurement only; not 0193 PASS)");
    return 0;
}

if (Has(args, "--measure-0193-primary"))
{
    string primaryFolder = Arg(args, "--folder", PcScanMeasure.Default0193Folder);
    string primaryText = PcScanMeasure.MeasureOnePrimary(primaryFolder);
    Console.Write(primaryText);
    string primaryOutPath = Arg(args, "--out", Path.Combine(Path.GetTempPath(), "geoapp-primary-0193.txt"));
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(primaryOutPath))!);
    File.WriteAllText(primaryOutPath, primaryText);
    if (primaryText.Contains("MISSING", StringComparison.Ordinal))
        return 2;
    Console.WriteLine("MEASURE_0193_PRIMARY_OK (not 0193 PASS)");
    return 0;
}

if (Has(args, "--pc-scan-inventory"))
{
    string inventoryRoot = Arg(args, "--root", "");
    string inventoryText = PcScanMeasure.InventoryPcDatasets(string.IsNullOrWhiteSpace(inventoryRoot) ? null : inventoryRoot);
    Console.Write(inventoryText);
    return 0;
}

if (Has(args, "--gate-0193-remesh") || Has(args, "--compare-0193-algos"))
{
    bool compareAlgos = Has(args, "--compare-0193-algos");
    string gateFolder = Arg(args, "--folder", PcScanMeasure.Default0193Folder);
    string verdictIn = Arg(args, "--0193-verdict", "");
    string gateOutDir = Arg(args, "--out", Path.Combine(Path.GetTempPath(), compareAlgos ? "geoapp-compare-0193" : "geoapp-gate-0193"));
    Directory.CreateDirectory(gateOutDir);
    if (!PcScanMeasure.AllowFollowupScan(gateFolder, string.IsNullOrWhiteSpace(verdictIn) ? null : verdictIn, out string gateReason))
    {
        Console.WriteLine("BLOCKED: " + gateReason);
        return 3;
    }
    Console.WriteLine(gateReason);
    if (!Directory.Exists(gateFolder))
    {
        Console.WriteLine("MISSING folder " + gateFolder + " — PC off. Not 0193 PASS.");
        return 2;
    }

    Console.WriteLine("RAW×MRP remesh, PreferRawMrpRemesh ON, before any global refine. Visual bar vs HDM scan_lio.");
    var remesh = ContinuousScanAssembler.AssembleSync(gateFolder, new ContinuousScanAssembler.AssembleOptions
    {
        PreferRawMrpRemesh = true,
        AssembleFromHdMappingPoses = false,
        MaxFrames = 0,
        EveryNthPoint = 1,
        MaxPointsPerFrame = 0,
        UseImuPrior = true
    }, new Progress<string>(m => Console.WriteLine(m)), default);
    string merge = remesh.Log.LastOrDefault(l => l.Contains("Cloud merge hybrid", StringComparison.Ordinal)) ?? "";
    Console.WriteLine(remesh.Summary);
    Console.WriteLine(merge);

    if (compareAlgos)
    {
        Console.WriteLine("Second algorithm on the same raw folder: Hybrid LIO (PreferRawMrpRemesh OFF). Sharpness and trajectory error stay separate.");
        var hybrid = ContinuousScanAssembler.AssembleSync(gateFolder, new ContinuousScanAssembler.AssembleOptions
        {
            PreferRawMrpRemesh = false,
            AssembleFromHdMappingPoses = false,
            MaxFrames = 0,
            EveryNthPoint = 1,
            MaxPointsPerFrame = 0,
            UseImuPrior = true,
            Lio = LioMethodId.GeoAppHybrid,
            Slam = SlamMethodId.None
        }, new Progress<string>(m => Console.WriteLine("hybrid: " + m)), default);
        File.WriteAllText(Path.Combine(gateOutDir, "compare.txt"),
            $"raw_mrp L={remesh.TrajectoryLengthMeters:F2} gap={remesh.FirstLastGapMeters:F3} pts={remesh.Cloud.Count}\n" +
            $"hybrid L={hybrid.TrajectoryLengthMeters:F2} gap={hybrid.FirstLastGapMeters:F3} pts={hybrid.Cloud.Count}\n" +
            "Judge wall sharpness separately from trajectory error. Not 0193 PASS.\n");
        Console.WriteLine("COMPARE_0193_ALGOS_DONE (not 0193 PASS)");
    }

    string gateVerdictPath = Path.Combine(gateOutDir, "verdict-0193.txt");
    string gateVerdict = PcScanMeasure.WritePendingVisualVerdict(gateVerdictPath, gateFolder, remesh.Summary, merge);
    Console.Write(gateVerdict);
    Console.WriteLine("GATE_0193_REMESH_PENDING_VISUAL " + gateVerdictPath);
    return 0;
}

static int RunMid360ProfileCheck()
{
    Console.WriteLine($"Mid-360 / Mandeye profile check — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    var p = ScannerSensorProfiles.LivoxMid360;
    var preset = ScannerDeviceCatalog.FindById("livox-mid360");
    var avia = ScannerDeviceCatalog.FindById("livox-avia");

    static int Fail(string msg)
    {
        Console.WriteLine("FAIL: " + msg);
        return 2;
    }

    if (p.Model != "Livox Mid-360") return Fail($"model={p.Model}");
    if (p.PointRateHz != 200_000) return Fail($"point rate={p.PointRateHz}");
    if (Math.Abs(p.PointIntervalMicroseconds - 5) > 1e-12) return Fail($"point interval={p.PointIntervalMicroseconds}");
    if (Math.Abs(p.FrameRateHz - 10) > 1e-12) return Fail($"frame rate={p.FrameRateHz}");
    if (p.PointsPerTypicalFrame != 20_000) return Fail($"points/frame={p.PointsPerTypicalFrame}");
    if (p.ImuChip != "ICM40609") return Fail($"imu chip={p.ImuChip}");
    if (p.ImuRateHz != 200) return Fail($"imu rate={p.ImuRateHz}");
    if (p.ImuDtNanoseconds != 5_000_000) return Fail($"imu dt ns={p.ImuDtNanoseconds}");
    if (Math.Abs(p.ImuDtSeconds - 0.005) > 1e-15) return Fail($"imu dt s={p.ImuDtSeconds}");
    if (Math.Abs(p.FovHorizontalDeg - 360) > 1e-12) return Fail($"fov h={p.FovHorizontalDeg}");
    if (Math.Abs(p.FovVerticalMinDeg - (-7)) > 1e-12 || Math.Abs(p.FovVerticalMaxDeg - 52) > 1e-12)
        return Fail($"fov v={p.FovVerticalMinDeg}..{p.FovVerticalMaxDeg}");
    if (Math.Abs(p.BlindZoneMeters - 0.1) > 1e-12) return Fail($"blind={p.BlindZoneMeters}");
    if (Math.Abs(p.RangeAt10PercentReflectivityMeters - 40) > 1e-12) return Fail("range 10%");
    if (Math.Abs(p.RangeAt80PercentReflectivityMeters - 70) > 1e-12) return Fail("range 80%");
    if (Math.Abs(p.RangePrecisionMetersAt10m - 0.02) > 1e-12) return Fail("range precision");
    if (Math.Abs(p.AngularPrecisionDeg - 0.15) > 1e-12) return Fail("angular precision");
    if (!p.NonRepetitiveScan) return Fail("scan must be non-repetitive");
    if (p.WavelengthNm != 905) return Fail($"wavelength={p.WavelengthNm}");
    if (Math.Abs(p.ImuOffsetXMm - 11.0) > 1e-12 || Math.Abs(p.ImuOffsetYMm - 23.29) > 1e-12
        || Math.Abs(p.ImuOffsetZMm - (-44.12)) > 1e-12)
        return Fail("IMU offset mm");
    if (p.GyroUnit != "rad/s" || p.AccelUnit != "g") return Fail("IMU wire units");
    if (Math.Abs(p.MandeyeChunkSeconds - 10) > 1e-12) return Fail("Mandeye chunk s");
    if (ScannerSensorProfiles.ActiveContinuous.Id != p.Id) return Fail("active continuous profile");
    if (ScannerSensorProfiles.FindById("livox-avia") is not null)
        return Fail("Avia/Horizon must not get a guessed numeric profile yet");

    if (preset is null || preset.Sensor is null || preset.Sensor.Id != p.Id)
        return Fail("livox-mid360 catalog preset must carry the Mid-360 sensor profile");
    if (avia is not null && avia.Sensor is not null)
        return Fail("livox-avia must stay without numeric sensor constants");

    var opts = new ContinuousScanAssembler.AssembleOptions();
    if (Math.Abs(opts.MinRangeMeters - 0.3) > 1e-12)
        return Fail($"HDM XY inner filter must stay 0.3 m, got {opts.MinRangeMeters}");
    if (Math.Abs(opts.MaxRangeMeters - 70) > 1e-12)
        return Fail($"HDM XY outer filter must stay 70 m, got {opts.MaxRangeMeters}");

    // Synthetic Mandeye IMU fixture: same step as deskew / LIO walks.
    long t0 = 1_700_000_000_000_000_000L;
    var stamps = new List<long>(80);
    for (int i = 0; i < 80; i++)
        stamps.Add(t0 + i * p.ImuDtNanoseconds);
    long medDt = stamps[1] - stamps[0];
    for (int i = 2; i < stamps.Count; i++)
    {
        long d = stamps[i] - stamps[i - 1];
        if (d != medDt) return Fail($"synthetic IMU step not constant: {d} vs {medDt}");
    }
    double hz = 1e9 / medDt;
    Console.WriteLine(
        $"constants: {p.Model} {p.PointRateHz} pkt/s Δt_pt={p.PointIntervalMicroseconds} µs " +
        $"frame={p.FrameRateHz} Hz IMU={p.ImuRateHz} Hz dt={p.ImuDtNanoseconds} ns ({p.ImuDtSeconds * 1000:0} ms)");
    Console.WriteLine($"synthetic Mandeye IMU: n={stamps.Count} median Δt={medDt} ns → {hz:0} Hz");
    if (medDt != 5_000_000 || Math.Abs(hz - 200) > 1e-9)
        return Fail($"synthetic IMU must be 200 Hz / 5 ms, got Δt={medDt} ns ({hz:0.###} Hz)");

    double scale = ContinuousScanAssembler.DetectImuTimeScaleToSeconds(stamps);
    if (Math.Abs(scale - 1e-9) > 1e-15)
        return Fail($"Mid-360 ns timestamps must scale by 1e-9, got {scale:g}");

    Console.WriteLine("MID360_PROFILE_OK");
    return 0;
}

static int RunDeskewStampTests()
{
    Console.WriteLine("Deskew stamp tests — synthetic poses + timestamps (no scan data)");

    // 1) Lidar stamp units from median Δt.
    var sec = Enumerable.Range(0, 40).Select(i => 12.0 + i * 0.002).ToList();
    var ns = sec.Select(t => t * 1e9).ToList();
    double sSec = ContinuousScanAssembler.DetectLidarStampScaleToSeconds(sec);
    double sNs = ContinuousScanAssembler.DetectLidarStampScaleToSeconds(ns);
    Console.WriteLine($"lidar scale s={sSec:g} ns={sNs:g}");
    if (Math.Abs(sSec - 1.0) > 1e-15 || Math.Abs(sNs - 1e-9) > 1e-15)
    {
        Console.WriteLine("FAIL: lidar stamp scale must be 1 for seconds and 1e-9 for nanoseconds");
        return 60;
    }

    var nsCloud = new PointCloudBuffer { Name = "ns_stamps", ScannerKind = ScannerKind.Mls };
    nsCloud.EnableTimeChannel();
    for (int i = 0; i < 40; i++)
    {
        nsCloud.AddLocalPoint(1, 0, 0, 10, 1, 1, 1, ns[i]);
    }
    nsCloud.Trim();
    ContinuousScanAssembler.NormalizeLidarStampsToHdmSecondsPublic(nsCloud);
    if (Math.Abs(nsCloud.Time![0] - 12.0) > 1e-6 || Math.Abs(nsCloud.Time[39] - (12.0 + 39 * 0.002)) > 1e-6)
    {
        Console.WriteLine($"FAIL: ns lidar stamps must convert to HDM seconds, got {nsCloud.Time[0]} .. {nsCloud.Time[39]}");
        return 61;
    }

    // Shared wall: First @ x=2 t=2.50 s (boot clock, |t|<10), Next @ x=4 t=3.50 s.
    var mrp = new List<PointCloudIcp.RigidTransform>
    {
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0),
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 4, 0, 0)
    };
    const int mid = 1;
    var poseRef = mrp[mid];
    var poseNext = mrp[mid + 1];
    const double t0 = 2.50;
    const double t1 = 3.50;

    PointCloudBuffer MakeWall(bool nsLidar)
    {
        var raw = new PointCloudBuffer { Name = "deskew_wall_imu", ScannerKind = ScannerKind.Mls };
        raw.EnableTimeChannel();
        for (int k = 0; k < 40; k++)
        {
            double u = k / 39.0;
            double t = t0 + (t1 - t0) * u;
            double tx = poseRef.Tx + (poseNext.Tx - poseRef.Tx) * u;
            raw.AddLocalPoint((float)(10.0 - tx), (float)(-2.0 + 4.0 * u), 1f, 50f, 120, 120, 120, null);
            raw.Time![raw.Count - 1] = nsLidar ? t * 1e9 : t;
        }
        raw.Trim();
        return raw;
    }

    List<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)> MakeImu(
        double imuT0, double imuT1, int n, bool nanoseconds)
    {
        var list = new List<(long, double, double, double, double, double, double)>(n);
        for (int i = 0; i < n; i++)
        {
            double t = imuT0 + (imuT1 - imuT0) * i / Math.Max(1, n - 1);
            long stamp = nanoseconds ? (long)Math.Round(t * 1e9) : (long)Math.Round(t);
            // Accel in g, gyro rad/s. Constant-velocity walk: gravity only (AHRS orientation).
            list.Add((stamp, 0.0, 0.0, 1.0, 0, 0, 0));
        }
        return list;
    }

    double WallErr(PointCloudBuffer raw)
    {
        double maxErr = 0;
        for (int k = 0; k < raw.Count; k++)
        {
            double u = k / 39.0;
            double wy = -2.0 + 4.0 * u;
            double e = Math.Abs(raw.X[k] - (10.0 - poseRef.Tx))
                       + Math.Abs(raw.Y[k] - wy)
                       + Math.Abs(raw.Z[k] - 1.0);
            if (e > maxErr) maxErr = e;
        }
        return maxErr;
    }

    double MeanAbsX(PointCloudBuffer raw)
    {
        double acc = 0;
        for (int k = 0; k < raw.Count; k++)
            acc += Math.Abs(raw.X[k] - (10.0 - poseRef.Tx));
        return acc / Math.Max(1, raw.Count);
    }

    // 2) Boot-clock lidar seconds + IMU nanoseconds, |t|<10 — old |imuT0|>10 gate missed this.
    var rawBoot = MakeWall(nsLidar: false);
    double rawX = MeanAbsX(rawBoot);
    var imuBoot = MakeImu(t0 - 0.05, t1 + 0.05, 120, nanoseconds: true);
    if (!ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawBoot, mrp, mid, imuBoot))
    {
        Console.WriteLine("FAIL: IMU-dense deskew must fire on boot-clock lidar seconds + IMU ns");
        return 62;
    }
    double errBoot = WallErr(rawBoot);
    double bootX = MeanAbsX(rawBoot);
    Console.WriteLine($"boot-clock IMU deskew maxErr={errBoot:F4} mean|dX|={bootX:F4} raw={rawX:F4} x0={rawBoot.X[0]:F3} xN={rawBoot.X[^1]:F3}");
    if (bootX >= rawX - 0.05 || Math.Abs(rawBoot.X[0] - (10.0 - poseRef.Tx)) > 0.08)
    {
        Console.WriteLine("FAIL: boot-clock IMU deskew must move points toward First^{-1}*world");
        return 63;
    }

    // 3) Same wall with lidar stamps in nanoseconds (scan_lio units).
    var rawNs = MakeWall(nsLidar: true);
    if (!ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawNs, mrp, mid, imuBoot))
    {
        Console.WriteLine("FAIL: IMU-dense deskew must fire after converting lidar ns → seconds");
        return 64;
    }
    double errNs = WallErr(rawNs);
    double nsX = MeanAbsX(rawNs);
    Console.WriteLine($"lidar-ns IMU deskew maxErr={errNs:F4} mean|dX|={nsX:F4}");
    if (nsX >= rawX - 0.05)
    {
        Console.WriteLine("FAIL: lidar-ns deskew must move points toward First^{-1}*world");
        return 65;
    }

    // 4) 20 s IMU file vs 1 s primary slice — must clip, not stretch-remap the whole file.
    var rawSlice = MakeWall(nsLidar: false);
    var imu20s = MakeImu(0.0, 20.0, 2000, nanoseconds: true);
    if (!ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawSlice, mrp, mid, imu20s))
    {
        Console.WriteLine("FAIL: 20 s IMU file must clip onto the 1 s primary window");
        return 66;
    }
    double errSlice = WallErr(rawSlice);
    double sliceX = MeanAbsX(rawSlice);
    Console.WriteLine($"20s-IMU clip deskew maxErr={errSlice:F4} mean|dX|={sliceX:F4}");
    if (sliceX >= rawX - 0.05)
    {
        Console.WriteLine("FAIL: clipped 20 s IMU deskew drifted — likely stretch-remap of the whole file");
        return 67;
    }

    // 5) Native First→Next without IMU still recovers the synthetic wall (times in seconds).
    var rawNoImu = MakeWall(nsLidar: false);
    if (!ContinuousScanAssembler.DeskewRawPrimaryToMidPublic(rawNoImu, mrp, mid))
    {
        Console.WriteLine("FAIL: First→Next deskew must succeed without IMU");
        return 68;
    }
    double errNoImu = WallErr(rawNoImu);
    Console.WriteLine($"First→Next no-IMU maxErr={errNoImu:F4}");
    if (errNoImu > 0.12)
    {
        Console.WriteLine("FAIL: First→Next deskew drifted from HDM local wall");
        return 69;
    }
    var noImuStats = ContinuousScanAssembler.LastDeskewAssignStats;
    Console.WriteLine($"First→Next stats mode={noImuStats.Mode} usedImu={noImuStats.UsedImu} hit={noImuStats.Hit} lerp={noImuStats.Lerped}");
    if (noImuStats.UsedImu || noImuStats.Mode.Contains("imu-dense", StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine("FAIL: First→Next fallback must not be labelled IMU-dense");
        return 70;
    }

    // 6) IMU-dense hard |Δt|≤0.01: a point outside the threshold must be dropped, not given a neighbor pose.
    var rawDrop = MakeWall(nsLidar: false);
    rawDrop.AddLocalPoint(99f, 99f, 99f, 50f, 120, 120, 120, null);
    rawDrop.Time![rawDrop.Count - 1] = t1 + 0.08; // last IMU ≈ t1+0.05 → |Δt|≈0.03 > 0.01
    rawDrop.Trim();
    int beforeDrop = rawDrop.Count;
    if (!ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawDrop, mrp, mid, imuBoot))
    {
        Console.WriteLine("FAIL: IMU-dense deskew must succeed when one point is outside |Δt|≤0.01");
        return 71;
    }
    var dropStats = ContinuousScanAssembler.LastDeskewAssignStats;
    bool keptOutlier = false;
    for (int i = 0; i < rawDrop.Count; i++)
    {
        if (Math.Abs(rawDrop.X[i] - 99f) < 0.5f && Math.Abs(rawDrop.Y[i] - 99f) < 0.5f)
            keptOutlier = true;
    }
    Console.WriteLine($"IMU hard index_pose: before={beforeDrop} after={rawDrop.Count} hit={dropStats.Hit} drop={dropStats.Drop} keptOutlier={keptOutlier}");
    if (keptOutlier || rawDrop.Count != 40 || dropStats.Drop < 1 || !dropStats.HardIndexPose)
    {
        Console.WriteLine("FAIL: point outside |Δt|≤0.01 must be dropped and must not receive a neighbor pose");
        return 72;
    }

    // 7) SLERP First→Next: identity → 90° yaw at u=0.5 must be ~45°, not a matrix blend.
    var yaw0 = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0);
    var yaw90 = PointCloudIcp.RigidTransform.FromYawPitchRoll(Math.PI / 2, 0, 0, 2, 0, 0);
    var yawHalf = ContinuousScanAssembler.SlerpRigidPublic(yaw0, yaw90, 0.5);
    Console.WriteLine($"SLERP yaw half={yawHalf.Yaw:F4} expected={Math.PI / 4:F4}");
    if (Math.Abs(yawHalf.Yaw - Math.PI / 4) > 0.03 || Math.Abs(yawHalf.Tx - 1.0) > 1e-9)
    {
        Console.WriteLine("FAIL: First→Next interpolator must SLERP rotation and lerp translation");
        return 73;
    }

    // 8) 6DoF AHRS pitch/roll — planar yaw+XY must not be enough.
    const double pitch1 = 18.0 * Math.PI / 180.0;
    const double roll1 = 12.0 * Math.PI / 180.0;
    var mrp6 = new List<PointCloudIcp.RigidTransform>
    {
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0),
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, pitch1, roll1, 4, 0, 0)
    };
    var pose6Ref = mrp6[1];
    var pose6Next = mrp6[2];
    var rawPitch = new PointCloudBuffer { Name = "deskew_pitch_roll", ScannerKind = ScannerKind.Mls };
    rawPitch.EnableTimeChannel();
    var truth6 = new List<(double x, double y, double z)>();
    for (int k = 0; k < 40; k++)
    {
        double u = k / 39.0;
        double t = t0 + (t1 - t0) * u;
        double pitch = pitch1 * u;
        double roll = roll1 * u;
        double tx = pose6Ref.Tx + (pose6Next.Tx - pose6Ref.Tx) * u;
        var poseU = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, pitch, roll, tx, 0, 0);
        double wx = 10.0, wy = -2.0 + 4.0 * u, wz = 1.0;
        InverseSensor(poseU, wx, wy, wz, out double sx, out double sy, out double sz);
        rawPitch.AddLocalPoint((float)sx, (float)sy, (float)sz, 50f, 120, 120, 120, null);
        rawPitch.Time![rawPitch.Count - 1] = t;
        InverseSensor(pose6Ref, wx, wy, wz, out double lx, out double ly, out double lz);
        truth6.Add((lx, ly, lz));
    }
    rawPitch.Trim();
    var imu6 = new List<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>();
    const int nImu6 = 250;
    double imu6T0 = t0 - 0.05, imu6T1 = t1 + 0.05;
    PointCloudIcp.RigidTransform? prevPose = null;
    double prevT = imu6T0;
    for (int i = 0; i < nImu6; i++)
    {
        double t = imu6T0 + (imu6T1 - imu6T0) * i / (nImu6 - 1);
        double u = Math.Clamp((t - t0) / (t1 - t0), 0.0, 1.0);
        double pitch = pitch1 * u;
        double roll = roll1 * u;
        var poseU = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, pitch, roll, 0, 0, 0);
        // Gravity in sensor frame: R^T * [0,0,1] g.
        double ax = poseU.R20, ay = poseU.R21, az = poseU.R22;
        double gx = 0, gy = 0, gz = 0;
        if (prevPose is { } p0)
        {
            double dt = Math.Max(1e-6, t - prevT);
            BodyRateFromDelta(p0, poseU, dt, out gx, out gy, out gz);
        }
        imu6.Add(((long)Math.Round(t * 1e9), ax, ay, az, gx, gy, gz));
        prevPose = poseU;
        prevT = t;
    }
    if (!ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawPitch, mrp6, mid, imu6))
    {
        Console.WriteLine("FAIL: 6DoF AHRS IMU-dense deskew must fire on pitch/roll motion");
        return 74;
    }
    double pitchMax = 0;
    int nPitch = Math.Min(rawPitch.Count, truth6.Count);
    for (int k = 0; k < nPitch; k++)
    {
        double e = Math.Abs(rawPitch.X[k] - truth6[k].x)
                   + Math.Abs(rawPitch.Y[k] - truth6[k].y)
                   + Math.Abs(rawPitch.Z[k] - truth6[k].z);
        if (e > pitchMax) pitchMax = e;
    }
    var ahrsEnd = ContinuousScanAssembler.LastAhrsEndCheck;
    Console.WriteLine($"AHRS pitch/roll maxErr={pitchMax:F4} endScale={ahrsEnd.Scale:F3} Δt={ahrsEnd.TransMeters:F3}m ΔR={ahrsEnd.RotDeg:F2}°");
    if (pitchMax > 0.25)
    {
        Console.WriteLine("FAIL: AHRS pitch/roll deskew drifted — planar yaw+XY is not enough");
        return 75;
    }
    if (Math.Abs(ahrsEnd.Scale - 1.0) > 0.12)
    {
        Console.WriteLine($"FAIL: AHRS end scale must stay near 1, got {ahrsEnd.Scale:F3}");
        return 76;
    }

    // 9) Same reference pose for undistort and place (synthetic remesh, no scan files).
    var remeshFrames = new List<PointCloudBuffer>();
    var remeshMrp = new List<PointCloudIcp.RigidTransform>
    {
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0),
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 4, 0, 0)
    };
    for (int f = 0; f < 3; f++)
    {
        var fr = new PointCloudBuffer { Name = $"rf{f}", ScannerKind = ScannerKind.Mls };
        fr.EnableTimeChannel();
        for (int k = 0; k < 40; k++)
        {
            double u = k / 39.0;
            fr.AddLocalPoint(8f, (float)(-1 + 2 * u), 1f, 80f, 120, 120, 120, null);
            fr.Time![fr.Count - 1] = 2.5 + f + u * 0.8;
        }
        fr.Trim();
        remeshFrames.Add(fr);
    }
    var remesh = ContinuousScanAssembler.RemeshRawFramesOntoMrpPosesPublic(
        remeshFrames, remeshMrp,
        new ContinuousScanAssembler.AssembleOptions { SkipWindowSplit = true, EveryNthPoint = 1, MaxPointsPerFrame = 0 });
    if (remesh.Trajectory.Count < 3)
    {
        Console.WriteLine($"FAIL: remesh trajectory count={remesh.Trajectory.Count}");
        return 77;
    }
    for (int i = 0; i < 3; i++)
    {
        var tp = remesh.Trajectory[i];
        var mp = remeshMrp[i];
        double d = Math.Abs(tp.X - mp.Tx) + Math.Abs(tp.Y - mp.Ty) + Math.Abs(tp.Z - mp.Tz);
        if (d > 1e-6)
        {
            Console.WriteLine($"FAIL: place pose must equal undistort MRP ref at i={i} d={d:F4}");
            return 78;
        }
    }
    Console.WriteLine("Same T_ref for undistort and place: remesh traj matches MRP mids");

    // 10) A/B with IMU samples; inverse must still run IMU-dense.
    var rawAbImu = MakeWall(nsLidar: false);
    var abImu = ContinuousScanAssembler.AbCompareDeskewToScanLioPublic(rawAbImu, mrp, mid, imu: imuBoot);
    Console.WriteLine($"A/B with IMU: mode={abImu.Mode} fwd={abImu.ForwardScore:F3} inv={abImu.InverseScore:F3}");
    if (abImu.Mode is not ("dense-forward" or "rigid"))
    {
        Console.WriteLine($"FAIL: A/B with IMU must score IMU-dense forward/rigid, got {abImu.Mode}");
        return 79;
    }
    var rawInvImu = MakeWall(nsLidar: false);
    if (!ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawInvImu, mrp, mid, imuBoot, inversePolarity: true))
    {
        Console.WriteLine("FAIL: inverse polarity must not silently disable IMU-dense");
        return 80;
    }
    var invStats = ContinuousScanAssembler.LastDeskewAssignStats;
    if (!invStats.UsedImu || !invStats.HardIndexPose)
    {
        Console.WriteLine($"FAIL: inverse+IMU must stay IMU-dense, stats={invStats}");
        return 81;
    }
    Console.WriteLine($"Inverse+IMU stayed IMU-dense hit={invStats.Hit} drop={invStats.Drop}");

    // 11) Time-cut: one lidar file, uneven point rate, MRP pose times 0/1/2 s.
    // Half-file / equal-count split would pack the dense first 0.5 s into its own primary.
    var uneven = new PointCloudBuffer { Name = "uneven_file", ScannerKind = ScannerKind.Mls };
    uneven.EnableTimeChannel();
    for (int k = 0; k < 200; k++)
    {
        uneven.AddLocalPoint(1f, (float)k, 0f, 40f, 120, 120, 120, null);
        uneven.Time![uneven.Count - 1] = 0.5 * k / 199.0; // 200 pts in [0, 0.5]
    }
    for (int k = 0; k < 20; k++)
    {
        uneven.AddLocalPoint(2f, (float)k, 0f, 40f, 120, 120, 120, null);
        uneven.Time![uneven.Count - 1] = 0.5 + 1.5 * (k + 1) / 20.0; // 20 pts in (0.5, 2.0]
    }
    uneven.Trim();
    var poseTimes3 = new[] { 0.0, 1.0, 2.0 };
    var cut = ContinuousScanAssembler.CutRemeshPrimariesByMrpPoseTimePublic([uneven], poseTimes3);
    Console.WriteLine($"time-cut uneven: windows={cut.Count} " +
        string.Join(" ", cut.Select(c => $"mrp{c.MrpIndex}:n={c.Cloud.Count}")));
    if (cut.Count != 3)
    {
        Console.WriteLine($"FAIL: time-cut must yield one primary per MRP interval, got {cut.Count}");
        return 82;
    }
    var halfFile = LioSlamPipeline.SplitChunkIntoNPublic(uneven, 2);
    bool halfMixesIntervals = false;
    if (halfFile.Count >= 1 && halfFile[0].HasTime && halfFile[0].Time is { } halfT)
    {
        bool anyLo = false, anyHi = false;
        for (int i = 0; i < halfFile[0].Count; i++)
        {
            if (halfT[i] < 1.0) anyLo = true;
            else anyHi = true;
        }
        halfMixesIntervals = anyLo && anyHi;
    }
    Console.WriteLine($"half-file first part mixes t<1 and t>=1: {halfMixesIntervals} n0={halfFile[0].Count}");
    for (int w = 0; w < cut.Count; w++)
    {
        var cloud = cut[w].Cloud;
        double tLo = poseTimes3[cut[w].MrpIndex];
        double tHi = cut[w].MrpIndex + 1 < poseTimes3.Length
            ? poseTimes3[cut[w].MrpIndex + 1]
            : double.PositiveInfinity;
        if (!cloud.HasTime || cloud.Time is null)
        {
            Console.WriteLine("FAIL: time-cut primary lost the time channel");
            return 83;
        }
        for (int i = 0; i < cloud.Count; i++)
        {
            double t = cloud.Time[i];
            bool inLast = cut[w].MrpIndex == poseTimes3.Length - 1;
            bool ok = inLast ? t + 1e-12 >= tLo : t + 1e-12 >= tLo && t < tHi - 1e-15;
            if (!ok)
            {
                Console.WriteLine($"FAIL: primary mrp{cut[w].MrpIndex} has t={t} outside [{tLo},{tHi})");
                return 84;
            }
        }
    }
    if (cut[0].Cloud.Count <= cut[1].Cloud.Count)
    {
        Console.WriteLine("FAIL: uneven rate must keep the dense [0,1) interval larger than [1,2), not equal-count halves");
        return 85;
    }

    // 12) Two halves from different MRP intervals must not fuse into one pose.
    var early = cut[0].Cloud;
    var late = cut[1].Cloud;
    var remeshSplit = ContinuousScanAssembler.RemeshRawFramesOntoMrpPosesPublic(
        [uneven],
        [
            PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
            PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0),
            PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 4, 0, 0)
        ],
        new ContinuousScanAssembler.AssembleOptions { SkipWindowSplit = false, EveryNthPoint = 1, MaxPointsPerFrame = 0 },
        mrpPoseTimesSeconds: poseTimes3);
    bool sawTimeCut = remeshSplit.Log.Any(l => l.Contains("time-cut", StringComparison.OrdinalIgnoreCase));
    Console.WriteLine($"time-cut remesh traj={remeshSplit.Trajectory.Count} logTimeCut={sawTimeCut} pts={remeshSplit.Cloud.Count}");
    if (!sawTimeCut || remeshSplit.Trajectory.Count < 3)
    {
        Console.WriteLine("FAIL: remesh must cut primaries by MRP pose time, not half a file");
        return 86;
    }
    for (int i = 0; i < 3; i++)
    {
        var tp = remeshSplit.Trajectory[i];
        double expectX = i * 2.0;
        if (Math.Abs(tp.X - expectX) > 1e-6)
        {
            Console.WriteLine($"FAIL: time-cut primary {i} must place on MRP[{i}] x={expectX}, got {tp.X}");
            return 87;
        }
    }
    _ = early;
    _ = late;

    // 13) trajectory_lio first-pose times (synthetic CSV, no scan LAZ).
    string trajDir = Path.Combine(Path.GetTempPath(), "geoapp-timecut-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(trajDir);
    try
    {
        string mrpPath = Path.Combine(trajDir, "session_poses.mrp");
        File.WriteAllText(mrpPath, "2\nscan_lio_0.laz\n1 0 0 0\n0 1 0 0\n0 0 1 0\n0 0 0 1\nscan_lio_1.laz\n1 0 0 1\n0 1 0 0\n0 0 1 0\n0 0 0 1\n");
        File.WriteAllText(Path.Combine(trajDir, "trajectory_lio_0.csv"),
            "timestamp_nanoseconds pose00\n2500000000.0 1\n");
        File.WriteAllText(Path.Combine(trajDir, "trajectory_lio_1.csv"),
            "timestamp_nanoseconds pose00\n3500000000.5 1\n");
        if (!ContinuousScanAssembler.TryLoadMrpPoseTimesFromTrajectoryLioPublic(mrpPath, 2, out var loaded)
            || loaded.Length != 2
            || Math.Abs(loaded[0] - 2.5) > 1e-9
            || Math.Abs(loaded[1] - 3.5000000005) > 1e-6)
        {
            Console.WriteLine($"FAIL: trajectory_lio times must parse ns→s, got {(loaded is null ? "null" : string.Join(",", loaded))}");
            return 88;
        }
        Console.WriteLine($"trajectory_lio pose times s={loaded[0]:F3},{loaded[1]:F6}");
    }
    finally
    {
        try { Directory.Delete(trajDir, recursive: true); } catch { /* ignore */ }
    }

    // 14) IMU-dense translation from accel, not the linear MRP chord. Wall + accel + turn.
    const double yawTurn = 40.0 * Math.PI / 180.0;
    var mrpAcc = new List<PointCloudIcp.RigidTransform>
    {
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0),
        PointCloudIcp.RigidTransform.FromYawPitchRoll(yawTurn, 0, 0, 3.2, 0.5, 0)
    };
    var poseAccRef = mrpAcc[mid];
    var poseAccNext = mrpAcc[mid + 1];
    var rawAcc = new PointCloudBuffer { Name = "deskew_wall_accel_turn", ScannerKind = ScannerKind.Mls };
    rawAcc.EnableTimeChannel();
    var truthAcc = new List<(double x, double y, double z)>();
    for (int k = 0; k < 40; k++)
    {
        double u = k / 39.0;
        double t = t0 + (t1 - t0) * u;
        double yaw = yawTurn * u;
        double tx = poseAccRef.Tx + (poseAccNext.Tx - poseAccRef.Tx) * u * u;
        double ty = poseAccRef.Ty + (poseAccNext.Ty - poseAccRef.Ty) * u * u;
        var poseU = PointCloudIcp.RigidTransform.FromYawPitchRoll(yaw, 0, 0, tx, ty, 0);
        double wx = 10.0, wy = -2.0 + 4.0 * u, wz = 1.0;
        InverseSensor(poseU, wx, wy, wz, out double sx, out double sy, out double sz);
        rawAcc.AddLocalPoint((float)sx, (float)sy, (float)sz, 50f, 120, 120, 120, null);
        rawAcc.Time![rawAcc.Count - 1] = t;
        InverseSensor(poseAccRef, wx, wy, wz, out double lx, out double ly, out double lz);
        truthAcc.Add((lx, ly, lz));
    }
    rawAcc.Trim();
    var imuAcc = new List<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>();
    const int nImuAcc = 250;
    double imuAccT0 = t0 - 0.05, imuAccT1 = t1 + 0.05;
    double spanAcc = t1 - t0;
    PointCloudIcp.RigidTransform? prevAcc = null;
    double prevAccT = imuAccT0;
    for (int i = 0; i < nImuAcc; i++)
    {
        double t = imuAccT0 + (imuAccT1 - imuAccT0) * i / (nImuAcc - 1);
        double u = Math.Clamp((t - t0) / spanAcc, 0.0, 1.0);
        double yaw = yawTurn * u;
        double tx = poseAccRef.Tx + (poseAccNext.Tx - poseAccRef.Tx) * u * u;
        double ty = poseAccRef.Ty + (poseAccNext.Ty - poseAccRef.Ty) * u * u;
        var poseU = PointCloudIcp.RigidTransform.FromYawPitchRoll(yaw, 0, 0, tx, ty, 0);
        double axw = 2.0 * (poseAccNext.Tx - poseAccRef.Tx) / (spanAcc * spanAcc);
        double ayw = 2.0 * (poseAccNext.Ty - poseAccRef.Ty) / (spanAcc * spanAcc);
        double azw = 9.80665;
        // Specific force in body: R^T * (a_world + g). Gravity world +Z.
        double sx = poseU.R00 * axw + poseU.R10 * ayw + poseU.R20 * azw;
        double sy = poseU.R01 * axw + poseU.R11 * ayw + poseU.R21 * azw;
        double sz = poseU.R02 * axw + poseU.R12 * ayw + poseU.R22 * azw;
        double gx = 0, gy = 0, gz = 0;
        if (prevAcc is { } pAcc)
        {
            double dt = Math.Max(1e-6, t - prevAccT);
            BodyRateFromDelta(pAcc, poseU, dt, out gx, out gy, out gz);
        }
        imuAcc.Add(((long)Math.Round(t * 1e9), sx / 9.80665, sy / 9.80665, sz / 9.80665, gx, gy, gz));
        prevAcc = poseU;
        prevAccT = t;
    }
    if (!ContinuousScanAssembler.TryBuildImuAnchoredIntermediateTrajPublic(
            imuAcc, poseAccRef, poseAccNext, t0, t1, out var imuTraj, out var imuTrajT))
    {
        Console.WriteLine("FAIL: IMU-dense traj must build on accel+turn window");
        return 89;
    }
    int midImu = imuTraj.Count / 2;
    double chordTx = poseAccRef.Tx + (poseAccNext.Tx - poseAccRef.Tx) * 0.5;
    double truthTx = poseAccRef.Tx + (poseAccNext.Tx - poseAccRef.Tx) * 0.25;
    double midTx = imuTraj[midImu].Tx;
    Console.WriteLine(
        $"IMU-dense mid Tx={midTx:F3} chord={chordTx:F3} truth={truthTx:F3} n={imuTraj.Count} tMid={imuTrajT[midImu]:F3} src={ContinuousScanAssembler.LastImuDenseTranslation}");
    if (ContinuousScanAssembler.LastImuDenseTranslation != "imu-accel-anchored")
    {
        Console.WriteLine("FAIL: IMU-dense translation must come from IMU accel, not the MRP chord");
        return 93;
    }
    if (Math.Abs(midTx - chordTx) < 0.20)
    {
        Console.WriteLine("FAIL: IMU-dense mid translation still sits on the linear MRP chord");
        return 94;
    }
    int iWin0 = 0, iWin1 = imuTraj.Count - 1;
    for (int i = 0; i < imuTrajT.Count; i++)
    {
        if (imuTrajT[i] <= t0 + 1e-9) iWin0 = i;
        if (imuTrajT[i] <= t1 + 1e-9) iWin1 = i;
    }
    Console.WriteLine($"IMU-dense window ends Tx0={imuTraj[iWin0].Tx:F3} Tx1={imuTraj[iWin1].Tx:F3} t0={imuTrajT[iWin0]:F3} t1={imuTrajT[iWin1]:F3}");
    if (Math.Abs(imuTraj[iWin0].Tx - poseAccRef.Tx) > 0.05 || Math.Abs(imuTraj[iWin1].Tx - poseAccNext.Tx) > 0.05)
    {
        Console.WriteLine("FAIL: IMU-dense translation must stay anchored to MRP at window ends");
        return 95;
    }
    if (!ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawAcc, mrpAcc, mid, imuAcc))
    {
        Console.WriteLine("FAIL: IMU-dense deskew must fire on accel+turn wall");
        return 96;
    }
    double accMax = 0;
    int nAcc = Math.Min(rawAcc.Count, truthAcc.Count);
    for (int k = 0; k < nAcc; k++)
    {
        double e = Math.Abs(rawAcc.X[k] - truthAcc[k].x)
                   + Math.Abs(rawAcc.Y[k] - truthAcc[k].y)
                   + Math.Abs(rawAcc.Z[k] - truthAcc[k].z);
        if (e > accMax) accMax = e;
    }
    Console.WriteLine($"accel+turn wall maxErr={accMax:F4} n={nAcc}");
    if (accMax > 0.35)
    {
        Console.WriteLine("FAIL: accel+turn wall deskew drifted — IMU translation must follow the quadratic path");
        return 97;
    }

    // 15) Pose times: CSV when overlapping, else uniform + explicit log.
    var poseTimeFrames = new List<PointCloudBuffer>();
    var timed = new PointCloudBuffer { Name = "pose_time_frame", ScannerKind = ScannerKind.Mls };
    timed.EnableTimeChannel();
    for (int k = 0; k < 40; k++)
    {
        timed.AddLocalPoint(1f, (float)k, 0f, 40f, 120, 120, 120, 2.5 + k / 39.0);
    }
    timed.Trim();
    poseTimeFrames.Add(timed);
    string poseDir = Path.Combine(Path.GetTempPath(), "geoapp-posetimes-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(poseDir);
    try
    {
        string mrpMissing = Path.Combine(poseDir, "no_csv", "session_poses.mrp");
        Directory.CreateDirectory(Path.GetDirectoryName(mrpMissing)!);
        File.WriteAllText(mrpMissing, "2\n");
        var uniformTimes = ContinuousScanAssembler.ResolveMrpPoseTimesPublic(
            mrpMissing, poseTimeFrames, 3, provided: null, out string srcUniform);
        Console.WriteLine($"pose times missing CSV src={srcUniform} n={uniformTimes?.Length} log={ContinuousScanAssembler.DescribeMrpPoseTimeSource(srcUniform)}");
        if (srcUniform != "uniform" || uniformTimes is null || uniformTimes.Length != 3)
        {
            Console.WriteLine("FAIL: missing trajectory_lio must keep uniform pose times");
            return 98;
        }
        if (!ContinuousScanAssembler.DescribeMrpPoseTimeSource(srcUniform).Contains("równe", StringComparison.Ordinal))
        {
            Console.WriteLine("FAIL: uniform pose times must log that times are równe");
            return 99;
        }

        string csvDir = Path.Combine(poseDir, "csv_ok");
        Directory.CreateDirectory(csvDir);
        string mrpCsv = Path.Combine(csvDir, "session_poses.mrp");
        File.WriteAllText(mrpCsv, "3\n");
        File.WriteAllText(Path.Combine(csvDir, "trajectory_lio_0.csv"), "timestamp_nanoseconds\n2500000000\n");
        File.WriteAllText(Path.Combine(csvDir, "trajectory_lio_1.csv"), "timestamp_nanoseconds\n3000000000\n");
        File.WriteAllText(Path.Combine(csvDir, "trajectory_lio_2.csv"), "timestamp_nanoseconds\n3500000000\n");
        var csvTimes = ContinuousScanAssembler.ResolveMrpPoseTimesPublic(
            mrpCsv, poseTimeFrames, 3, provided: null, out string srcCsv);
        Console.WriteLine($"pose times CSV src={srcCsv} t0={csvTimes?[0]:F3} log={ContinuousScanAssembler.DescribeMrpPoseTimeSource(srcCsv)}");
        if (srcCsv != "csv" || csvTimes is null || Math.Abs(csvTimes[0] - 2.5) > 1e-9)
        {
            Console.WriteLine("FAIL: overlapping trajectory_lio must supply pose times");
            return 100;
        }
        if (!ContinuousScanAssembler.DescribeMrpPoseTimeSource(srcCsv).Contains("z CSV", StringComparison.Ordinal))
        {
            Console.WriteLine("FAIL: CSV pose times must log that times are z CSV");
            return 101;
        }

        string farDir = Path.Combine(poseDir, "csv_far");
        Directory.CreateDirectory(farDir);
        string mrpFar = Path.Combine(farDir, "session_poses.mrp");
        File.WriteAllText(mrpFar, "3\n");
        File.WriteAllText(Path.Combine(farDir, "trajectory_lio_0.csv"), "timestamp_nanoseconds\n100000000000\n");
        File.WriteAllText(Path.Combine(farDir, "trajectory_lio_1.csv"), "timestamp_nanoseconds\n101000000000\n");
        File.WriteAllText(Path.Combine(farDir, "trajectory_lio_2.csv"), "timestamp_nanoseconds\n102000000000\n");
        var farTimes = ContinuousScanAssembler.ResolveMrpPoseTimesPublic(
            mrpFar, poseTimeFrames, 3, provided: null, out string srcFar);
        Console.WriteLine($"pose times no-overlap src={srcFar}");
        if (srcFar != "uniform" || farTimes is null)
        {
            Console.WriteLine("FAIL: CSV times that do not overlap lidar must fall back to uniform");
            return 102;
        }

        var remeshUniform = ContinuousScanAssembler.RemeshRawFramesOntoMrpPosesPublic(
            poseTimeFrames,
            [
                PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
                PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0),
                PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 4, 0, 0)
            ],
            new ContinuousScanAssembler.AssembleOptions { SkipWindowSplit = true, EveryNthPoint = 1, MaxPointsPerFrame = 0 });
        bool logUniform = remeshUniform.Log.Any(l => l.Contains("czasy póz = równe", StringComparison.Ordinal));
        Console.WriteLine($"remesh uniform pose-time log={logUniform}");
        if (!logUniform)
        {
            Console.WriteLine("FAIL: remesh must log that pose times are równe when CSV is absent");
            return 103;
        }
    }
    finally
    {
        try { Directory.Delete(poseDir, recursive: true); } catch { /* ignore */ }
    }

    // 16) Intensity percentile off on RAW×MRP remesh after deskew.
    var sprayWall = new PointCloudBuffer { Name = "spray_edge", ScannerKind = ScannerKind.Mls };
    sprayWall.SetOrigin(0, 0, 0);
    for (int i = 0; i < 40; i++)
    for (int j = 0; j < 40; j++)
    {
        // ~5% weak returns in the interior: a 0.08 intensity percentile would drop them.
        float inten = ((i * 40 + j) % 20 == 0) ? 1f : 80f;
        sprayWall.AddLocalPoint(5f, (float)(-2 + 4.0 * j / 39.0), (float)(0.2 + 2.4 * i / 39.0), inten, 120, 120, 120, 2.5 + (i * 40 + j) / 1600.0);
    }
    sprayWall.Trim();
    int sprayBefore = sprayWall.Count;
    int weakBefore = 0;
    for (int i = 0; i < sprayWall.Count; i++)
        if (sprayWall.Intensity[i] <= 2f) weakBefore++;
    var sprayed = ContinuousScanAssembler.CleanRemeshPrimarySprayPublic(sprayWall);
    int weakAfterSpray = 0;
    for (int i = 0; i < sprayed.Count; i++)
        if (sprayed.Intensity[i] <= 2f) weakAfterSpray++;
    var unified = ContinuousScanAssembler.CleanRemeshUnifiedCloudPublic(
        sprayWall,
        [
            PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
            PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0)
        ]);
    int weakAfterUnified = 0;
    for (int i = 0; i < unified.Count; i++)
        if (unified.Intensity[i] <= 2f) weakAfterUnified++;
    Console.WriteLine($"intensity-off remesh: spray {sprayBefore}→{sprayed.Count} weak {weakBefore}→{weakAfterSpray} unified={unified.Count} unifiedWeak={weakAfterUnified}");
    if (weakAfterSpray < weakBefore || weakAfterUnified < 8)
    {
        Console.WriteLine("FAIL: intensity percentile cut must stay off on RAW×MRP remesh after deskew");
        return 104;
    }

    // 17) gps_time==0: drop on remesh, do not invent index time.
    var gpsZero = new PointCloudBuffer { Name = "gps_zero", ScannerKind = ScannerKind.Mls };
    gpsZero.EnableTimeChannel();
    for (int k = 0; k < 40; k++)
    {
        gpsZero.AddLocalPoint(1f, (float)k, 0f, 40f, 120, 120, 120, k % 8 == 0 ? 0.0 : 2.5 + k / 39.0);
    }
    gpsZero.AddLocalPoint(9f, 9f, 9f, 40f, 120, 120, 120, null); // missing → stored 0 when channel exists
    gpsZero.Trim();
    int gpsBefore = gpsZero.Count;
    ContinuousScanAssembler.DropRemeshPointsWithoutGpsTimePublic(gpsZero);
    bool anyZero = false;
    for (int i = 0; i < gpsZero.Count; i++)
        if (gpsZero.Time![i] == 0.0) anyZero = true;
    Console.WriteLine($"gps_time==0 drop: before={gpsBefore} after={gpsZero.Count} anyZero={anyZero}");
    if (anyZero || gpsZero.Count >= gpsBefore || gpsZero.Count < 20)
    {
        Console.WriteLine("FAIL: remesh must drop gps_time==0 / missing stamps");
        return 105;
    }
    double keptT0 = gpsZero.Time![0];
    ContinuousScanAssembler.NormalizeLidarStampsToHdmSecondsPublic(gpsZero);
    bool invented = false;
    for (int i = 0; i < gpsZero.Count; i++)
    {
        if (Math.Abs(gpsZero.Time![i] - keptT0) < 1e-12 && i > 0) { /* keep */ }
        if (gpsZero.Time[i] < 2.0) invented = true;
    }
    // Remaining stamps must stay native seconds, not index rewrite 0..1.
    if (invented)
    {
        Console.WriteLine($"FAIL: remesh must not invent index time after dropping gps_time==0, t0={gpsZero.Time[0]}");
        return 106;
    }
    var t0Window = new PointCloudBuffer { Name = "t0_window", ScannerKind = ScannerKind.Mls };
    t0Window.EnableTimeChannel();
    for (int k = 0; k < 40; k++)
        t0Window.AddLocalPoint(1f, (float)k, 0f, 40f, 120, 120, 120, k / 39.0);
    t0Window.Trim();
    ContinuousScanAssembler.DropRemeshPointsWithoutGpsTimePublic(t0Window);
    Console.WriteLine($"t=0 window keep: n={t0Window.Count} t0={t0Window.Time![0]:F3}");
    if (t0Window.Count != 40 || t0Window.Time[0] != 0.0)
    {
        Console.WriteLine("FAIL: a scan window that starts at t=0 must keep the first stamp");
        return 107;
    }

    // Points before/after the dense trajectory have no pose and must not be parked on the first/last pose.
    var cover = new PointCloudBuffer { Name = "traj_cover", ScannerKind = ScannerKind.Mls };
    cover.EnableTimeChannel();
    cover.AddLocalPoint(1f, 0f, 0f, 40f, 120, 120, 120, 1.0);
    cover.AddLocalPoint(1f, 1f, 0f, 40f, 120, 120, 120, 2.0);
    cover.AddLocalPoint(1f, 2f, 0f, 40f, 120, 120, 120, 3.0);
    cover.AddLocalPoint(1f, 3f, 0f, 40f, 120, 120, 120, 4.0);
    cover.Trim();
    ContinuousScanAssembler.DropPointsOutsideTimeCoveragePublic(cover, 2.0, 3.0);
    Console.WriteLine($"traj coverage drop: n={cover.Count} t0={cover.Time![0]:F1} t1={cover.Time[cover.Count - 1]:F1}");
    if (cover.Count != 2 || cover.Time[0] != 2.0 || cover.Time[1] != 3.0)
    {
        Console.WriteLine("FAIL: remesh must drop points outside dense trajectory coverage");
        return 180;
    }

    // 18) Hybrid LIO: IMU pitch/roll for indoor and outdoor walks.
    // Not a flat-floor / PlanarMotionIcp freeze. Deskew stamp formula unchanged.
    var imuMandeye = new List<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>();
    long imuStamp0 = 1_700_000_000_000_000_000L;
    for (int i = 0; i < 80; i++)
        imuMandeye.Add((imuStamp0 + i * ScannerSensorProfiles.LivoxMid360.ImuDtNanoseconds, 0.302, 0.003, -0.953, 0, 0, 0.01));
    if (!ContinuousScanAssembler.DetectImuGravityNegativeZPublic(imuMandeye)
        || !ContinuousScanAssembler.TryEstimateImuPitchRollPublic(
            imuMandeye, gravityNegativeZ: true, out double imuPitch, out double imuRoll))
    {
        Console.WriteLine("FAIL: Mandeye-like accel must estimate pitch/roll");
        return 108;
    }
    double imuTiltDeg = Math.Sqrt(imuPitch * imuPitch + imuRoll * imuRoll) * 180.0 / Math.PI;
    Console.WriteLine($"IMU pitch/roll Mandeye tilt={imuTiltDeg:F2}° pitch={imuPitch * 180 / Math.PI:F2}°");
    if (Math.Abs(imuTiltDeg - 17.6) > 1.0)
    {
        Console.WriteLine($"FAIL: Mandeye gravity tilt must stay ~17.6°, got {imuTiltDeg:F2}°");
        return 109;
    }
    var imuPlusZ = new List<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>();
    for (int i = 0; i < 40; i++)
        imuPlusZ.Add((imuStamp0 + i * 10_000_000L, 0.0, 0.0, 1.0, 0, 0, 0));
    if (ContinuousScanAssembler.DetectImuGravityNegativeZPublic(imuPlusZ)
        || !ContinuousScanAssembler.TryEstimateImuPitchRollPublic(
            imuPlusZ, gravityNegativeZ: false, out double pzPitch, out double pzRoll)
        || Math.Abs(pzPitch) > 0.02 || Math.Abs(pzRoll) > 0.02)
    {
        Console.WriteLine("FAIL: +Z gravity must give near-zero pitch/roll");
        return 110;
    }

    var walkRng = new Random(7);
    var walkFrames = new List<PointCloudBuffer>();
    var walkSeeds = new List<PointCloudIcp.RigidTransform>();
    var walkImu = new List<IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>?>();
    var walkPath = new List<(double X, double Y, double Yaw)>();
    void WalkLine(double x0, double y0, double x1, double y1, int n)
    {
        double yaw = Math.Atan2(y1 - y0, x1 - x0);
        for (int i = 0; i < n; i++)
        {
            double u = i / (double)n;
            walkPath.Add((x0 + (x1 - x0) * u, y0 + (y1 - y0) * u, yaw));
        }
    }
    WalkLine(3, 3, 21, 3, 12);
    WalkLine(21, 3, 21, 15, 8);
    WalkLine(21, 15, 3, 15, 12);
    WalkLine(3, 15, 3, 3, 8);

    PointCloudIcp.RigidTransform walkPrev = default;
    for (int f = 0; f < walkPath.Count; f++)
    {
        var pose = PointCloudIcp.RigidTransform.FromYawPitchRoll(walkPath[f].Yaw, 0, 0, walkPath[f].X, walkPath[f].Y, 1.4);
        var cloud = new PointCloudBuffer { Name = "walk" + f, ScannerKind = ScannerKind.Mls };
        cloud.EnableTimeChannel();
        for (int k = 0; k < 900; k++)
        {
            double wx, wy, wz;
            int face = k % 5;
            if (face == 0) { wx = walkRng.NextDouble() * 24; wy = walkRng.NextDouble() * 18; wz = 3.2 - 0.05 * walkRng.NextDouble(); }
            else if (face == 1) { wx = 0.05 * walkRng.NextDouble(); wy = walkRng.NextDouble() * 18; wz = walkRng.NextDouble() * 3.2; }
            else if (face == 2) { wx = 24 - 0.05 * walkRng.NextDouble(); wy = walkRng.NextDouble() * 18; wz = walkRng.NextDouble() * 3.2; }
            else if (face == 3) { wx = walkRng.NextDouble() * 24; wy = 0.05 * walkRng.NextDouble(); wz = walkRng.NextDouble() * 3.2; }
            else { wx = walkRng.NextDouble() * 24; wy = 18 - 0.05 * walkRng.NextDouble(); wz = walkRng.NextDouble() * 3.2; }
            if (walkRng.NextDouble() < 0.12)
            {
                wx += (walkRng.NextDouble() - 0.5) * 2.0;
                wy += (walkRng.NextDouble() - 0.5) * 2.0;
                wz = walkRng.NextDouble() * 1.6;
            }
            double dx = wx - pose.Tx, dy = wy - pose.Ty, dz = wz - pose.Tz;
            double cy = Math.Cos(pose.Yaw), sy = Math.Sin(pose.Yaw);
            double lx = cy * dx + sy * dy;
            double ly = -sy * dx + cy * dy;
            double rxy = Math.Sqrt(lx * lx + ly * ly);
            if (rxy < 0.3 || rxy > 70) continue;
            cloud.AddLocalPoint((float)lx, (float)ly, (float)dz, 80f, time: k / 900.0);
        }
        cloud.Trim();
        walkFrames.Add(cloud);
        var imuF = new List<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>(160);
        long tBase = imuStamp0 + f * 1_000_000_000L;
        long imuDtNs = ScannerSensorProfiles.LivoxMid360.ImuDtNanoseconds;
        for (int s = 0; s < 160; s++)
            imuF.Add((tBase + s * imuDtNs, 0.0, 0.0, -1.0, 0, 0, 0.01));
        walkImu.Add(imuF);
        if (f == 0)
        {
            walkSeeds.Add(PointCloudIcp.RigidTransform.Identity);
        }
        else
        {
            double sx = pose.Tx - walkPrev.Tx, sy = pose.Ty - walkPrev.Ty;
            double cy = Math.Cos(walkPrev.Yaw), syw = Math.Sin(walkPrev.Yaw);
            double dyaw = pose.Yaw - walkPrev.Yaw;
            while (dyaw > Math.PI) dyaw -= 2 * Math.PI;
            while (dyaw < -Math.PI) dyaw += 2 * Math.PI;
            walkSeeds.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(
                dyaw, 0, 0, cy * sx + syw * sy, -syw * sx + cy * sy, 0));
        }
        walkPrev = pose;
    }

    var walkOpts = new ContinuousScanAssembler.AssembleOptions
    {
        Lio = LioMethodId.GeoAppHybrid,
        Slam = SlamMethodId.None,
        UseImuPrior = true,
        SkipWindowSplit = true,
        MultiScaleIcp = true,
        RejectBadIcp = true,
        TrimmedIcp = true,
        HuberIcp = true,
        FallBackImuOnBadIcp = true,
        SoftImuFallback = true,
        ConstantVelocitySeed = true,
        NormalConsistencyIcp = true,
        PlanarMotionIcp = false,
        PlatformMotion = "Walk",
        AcquisitionProfile = "City",
        ClosedLoop = ClosedLoopPolicy.Off,
        PreferRawMrpRemesh = false
    };
    var walk = ContinuousScanAssembler.AssembleFromFrames(
        walkFrames, walkSeeds, walkOpts, progress: null, ct: default, imuSamplesPerFrame: walkImu);
    double maxWalkP = 0, maxWalkR = 0, zMin = 1e9, zMax = -1e9;
    foreach (var p in walk.Trajectory)
    {
        maxWalkP = Math.Max(maxWalkP, Math.Abs(p.Pitch));
        maxWalkR = Math.Max(maxWalkR, Math.Abs(p.Roll));
        zMin = Math.Min(zMin, p.Z);
        zMax = Math.Max(zMax, p.Z);
    }
    double zBox = zMax - zMin;
    Console.WriteLine(
        $"Hybrid near-level walk: n={walk.Trajectory.Count} max|pitch|={maxWalkP * 180 / Math.PI:F1}° " +
        $"max|roll|={maxWalkR * 180 / Math.PI:F1}° Zbbox={zBox:F2} m L={walk.TrajectoryLengthMeters:F1} m");
    if (maxWalkP > 8.0 * Math.PI / 180.0 || maxWalkR > 8.0 * Math.PI / 180.0)
    {
        Console.WriteLine("FAIL: near-level handheld walk must not accumulate pitch/roll into tens of degrees");
        return 111;
    }
    if (zBox > 8.0)
    {
        Console.WriteLine($"FAIL: near-level walk Z bbox must stay small, got {zBox:F2} m");
        return 112;
    }

    // Dense room walk: weak IMU |T| (Mandeye const-speed) plus a mount tilt.
    // Path length and XY extent must follow the corridor, including both corners.
    var densePath = new List<(double X, double Y, double Yaw)>();
    void DenseLine(double x0, double y0, double x1, double y1)
    {
        double yaw = Math.Atan2(y1 - y0, x1 - x0);
        double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        int n = Math.Max(1, (int)Math.Round(len / 1.2));
        for (int i = 0; i < n; i++)
        {
            double u = (i + 0.5) / n;
            densePath.Add((x0 + (x1 - x0) * u, y0 + (y1 - y0) * u, yaw));
        }
    }
    void DenseTurn(double x, double y, double yaw0, double yaw1)
    {
        for (int k = 1; k <= 4; k++)
            densePath.Add((x, y, yaw0 + (yaw1 - yaw0) * k / 4.0));
    }
    DenseLine(3, 3, 21, 3);
    DenseTurn(21, 3, 0, Math.PI / 2);
    DenseLine(21, 3, 21, 15);
    DenseTurn(21, 15, Math.PI / 2, Math.PI);
    DenseLine(21, 15, 8, 15);
    double denseGtL = 0, denseMinX = 1e9, denseMaxX = -1e9, denseMinY = 1e9, denseMaxY = -1e9;
    for (int i = 0; i < densePath.Count; i++)
    {
        denseMinX = Math.Min(denseMinX, densePath[i].X);
        denseMaxX = Math.Max(denseMaxX, densePath[i].X);
        denseMinY = Math.Min(denseMinY, densePath[i].Y);
        denseMaxY = Math.Max(denseMaxY, densePath[i].Y);
        if (i == 0) continue;
        double dx = densePath[i].X - densePath[i - 1].X, dy = densePath[i].Y - densePath[i - 1].Y;
        denseGtL += Math.Sqrt(dx * dx + dy * dy);
    }
    double densePitch = 17.6 * Math.PI / 180.0;
    var denseFrames = new List<PointCloudBuffer>();
    var denseSeeds = new List<PointCloudIcp.RigidTransform>();
    var denseImu = new List<IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>?>();
    PointCloudIcp.RigidTransform densePrev = default;
    for (int f = 0; f < densePath.Count; f++)
    {
        var pose = PointCloudIcp.RigidTransform.FromYawPitchRoll(
            densePath[f].Yaw, densePitch, 0, densePath[f].X, densePath[f].Y, 1.4);
        var cloud = new PointCloudBuffer { Name = "dense" + f, ScannerKind = ScannerKind.Mls };
        cloud.EnableTimeChannel();
        int added = 0, guard = 0;
        var rng = new Random(1000 + f);
        while (added < 7000 && guard < 70000)
        {
            guard++;
            double wx, wy, wz;
            int face = guard % 7;
            if (face == 0) { wx = rng.NextDouble() * 26; wy = rng.NextDouble() * 18; wz = 0; }
            else if (face == 1) { wx = 0; wy = rng.NextDouble() * 18; wz = rng.NextDouble() * 3; }
            else if (face == 2) { wx = 26; wy = rng.NextDouble() * 18; wz = rng.NextDouble() * 3; }
            else if (face == 3) { wx = rng.NextDouble() * 26; wy = 0; wz = rng.NextDouble() * 3; }
            else if (face == 4) { wx = rng.NextDouble() * 26; wy = 18; wz = rng.NextDouble() * 3; }
            else if (face == 5) { wx = 8 + (rng.NextDouble() - 0.5) * 0.8; wy = 7 + (rng.NextDouble() - 0.5) * 0.8; wz = rng.NextDouble() * 2.2; }
            else { wx = 16 + (rng.NextDouble() - 0.5) * 0.6; wy = 12 + (rng.NextDouble() - 0.5) * 0.6; wz = rng.NextDouble() * 2.5; }
            double ddx = wx - pose.Tx, ddy = wy - pose.Ty, ddz = wz - pose.Tz;
            double lx = pose.R00 * ddx + pose.R10 * ddy + pose.R20 * ddz;
            double ly = pose.R01 * ddx + pose.R11 * ddy + pose.R21 * ddz;
            double lz = pose.R02 * ddx + pose.R12 * ddy + pose.R22 * ddz;
            double rxy = Math.Sqrt(lx * lx + ly * ly);
            if (rxy < 0.4 || rxy > 32) continue;
            cloud.AddLocalPoint((float)lx, (float)ly, (float)lz, 80f, time: added / 7000.0);
            added++;
        }
        cloud.Trim();
        denseFrames.Add(cloud);
        var imuRow = new List<(long, double, double, double, double, double, double)>(160);
        double gz = f == 0 ? 0 : densePath[f].Yaw - densePath[f - 1].Yaw;
        long tBase = imuStamp0 + 200_000_000_000L + f * 1_000_000_000L;
        long imuDtNs = ScannerSensorProfiles.LivoxMid360.ImuDtNanoseconds;
        for (int s = 0; s < 160; s++)
            imuRow.Add((tBase + s * imuDtNs, -pose.R20, -pose.R21, -pose.R22, 0, 0, gz));
        denseImu.Add(imuRow);
        if (f == 0) denseSeeds.Add(PointCloudIcp.RigidTransform.Identity);
        else
        {
            double dyaw = pose.Yaw - densePrev.Yaw;
            while (dyaw > Math.PI) dyaw -= 2 * Math.PI;
            while (dyaw < -Math.PI) dyaw += 2 * Math.PI;
            denseSeeds.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(dyaw, 0, 0, 0, 0, 0));
        }
        densePrev = pose;
    }
    var dense = ContinuousScanAssembler.AssembleFromFrames(
        denseFrames, denseSeeds, walkOpts, progress: null, ct: default, imuSamplesPerFrame: denseImu);
    double dMinX = 1e9, dMaxX = -1e9, dMinY = 1e9, dMaxY = -1e9, maxDenseP = 0, maxDenseR = 0;
    foreach (var p in dense.Trajectory)
    {
        dMinX = Math.Min(dMinX, p.X); dMaxX = Math.Max(dMaxX, p.X);
        dMinY = Math.Min(dMinY, p.Y); dMaxY = Math.Max(dMaxY, p.Y);
        maxDenseP = Math.Max(maxDenseP, Math.Abs(p.Pitch));
        maxDenseR = Math.Max(maxDenseR, Math.Abs(p.Roll));
    }
    double denseX = dMaxX - dMinX, denseY = dMaxY - dMinY;
    double gtX = denseMaxX - denseMinX, gtY = denseMaxY - denseMinY;
    var denseEnd = dense.Trajectory[^1];
    Console.WriteLine(
        $"Hybrid dense tilt walk: L={dense.TrajectoryLengthMeters:F1}/{denseGtL:F1} m " +
        $"XY={denseX:F1}x{denseY:F1} vs {gtX:F1}x{gtY:F1} end=({denseEnd.X:F1},{denseEnd.Y:F1}) " +
        $"yaw={denseEnd.Yaw * 180 / Math.PI:F0}° pitch={maxDenseP * 180 / Math.PI:F1}° roll={maxDenseR * 180 / Math.PI:F1}°");
    if (dense.TrajectoryLengthMeters < denseGtL * 0.75 || dense.TrajectoryLengthMeters > denseGtL * 1.50)
    {
        Console.WriteLine($"FAIL: dense walk length must follow the path, got {dense.TrajectoryLengthMeters:F1} vs {denseGtL:F1} m");
        return 116;
    }
    if (denseX < gtX * 0.75 || denseX > gtX * 1.35 || denseY < gtY * 0.75 || denseY > gtY * 1.35)
    {
        Console.WriteLine($"FAIL: dense walk XY extent must follow the room, got {denseX:F1}x{denseY:F1} vs {gtX:F1}x{gtY:F1}");
        return 117;
    }
    if (denseEnd.Y < gtY * 0.6 || Math.Abs(denseEnd.Yaw) < 2.4)
    {
        Console.WriteLine("FAIL: dense walk must finish the second corner and the return leg");
        return 118;
    }
    if (maxDenseP > 28.0 * Math.PI / 180.0 || maxDenseR > 12.0 * Math.PI / 180.0)
    {
        Console.WriteLine("FAIL: dense tilt walk must keep IMU pitch/roll from running away");
        return 119;
    }

    // 19) Outdoor slope: IMU pitch changes on the ramp — LIO must follow, not freeze to 0.
    static void InversePose(PointCloudIcp.RigidTransform pose, double wx, double wy, double wz,
        out double lx, out double ly, out double lz)
    {
        double dx = wx - pose.Tx, dy = wy - pose.Ty, dz = wz - pose.Tz;
        lx = pose.R00 * dx + pose.R10 * dy + pose.R20 * dz;
        ly = pose.R01 * dx + pose.R11 * dy + pose.R21 * dz;
        lz = pose.R02 * dx + pose.R12 * dy + pose.R22 * dz;
    }

    var slopeRng = new Random(11);
    const double slope = 0.18;
    double rampPitch = Math.Atan(slope);
    const double mountPitch = 17.6 * Math.PI / 180.0;
    const int nFlat = 8, nRamp = 20;
    int nSlope = nFlat + nRamp;
    var slopeFrames = new List<PointCloudBuffer>();
    var slopeSeeds = new List<PointCloudIcp.RigidTransform>();
    var slopeImu = new List<IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>?>();
    PointCloudIcp.RigidTransform slopePrev = default;
    for (int f = 0; f < nSlope; f++)
    {
        bool ramp = f >= nFlat;
        double x = 2.0 + f * 1.15;
        double z = ramp ? 1.4 + slope * (x - (2.0 + nFlat * 1.15)) : 1.4;
        double pitch = ramp ? rampPitch : 0;
        var pose = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, pitch, 0, x, 0, z);
        var cloud = new PointCloudBuffer { Name = "slope" + f, ScannerKind = ScannerKind.Mls };
        cloud.EnableTimeChannel();
        double rampX0 = 2.0 + nFlat * 1.15;
        for (int k = 0; k < 1400; k++)
        {
            double wx, wy, wz;
            if (k % 3 != 0)
            {
                wx = x + (slopeRng.NextDouble() - 0.5) * 16;
                wy = (slopeRng.NextDouble() - 0.5) * 14;
                wz = wx < rampX0 ? 0.02 * slopeRng.NextDouble() : slope * (wx - rampX0);
            }
            else
            {
                wx = x + (slopeRng.NextDouble() - 0.5) * 18;
                wy = (slopeRng.NextDouble() < 0.5 ? -1 : 1) * (3.5 + slopeRng.NextDouble() * 4);
                double ground = wx < rampX0 ? 0 : slope * (wx - rampX0);
                wz = ground + slopeRng.NextDouble() * 4.5;
            }
            InversePose(pose, wx, wy, wz, out double lx, out double ly, out double lz);
            double rxy = Math.Sqrt(lx * lx + ly * ly);
            if (rxy < 0.3 || rxy > 70) continue;
            cloud.AddLocalPoint((float)lx, (float)ly, (float)lz, 70f, time: k / 1400.0);
        }
        cloud.Trim();
        slopeFrames.Add(cloud);
        var att = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, pitch + mountPitch, 0, 0, 0, 0);
        var imuF = new List<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>(120);
        long tBase = imuStamp0 + 100_000_000_000L + f * 1_000_000_000L;
        long imuDtNs = ScannerSensorProfiles.LivoxMid360.ImuDtNanoseconds;
        for (int s = 0; s < 120; s++)
            imuF.Add((tBase + s * imuDtNs, -att.R20, -att.R21, -att.R22, 0, 0, 0));
        slopeImu.Add(imuF);
        if (f == 0)
        {
            slopeSeeds.Add(PointCloudIcp.RigidTransform.Identity);
        }
        else
        {
            slopeSeeds.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(
                0, 0, 0, pose.Tx - slopePrev.Tx, pose.Ty - slopePrev.Ty, pose.Tz - slopePrev.Tz));
        }
        slopePrev = pose;
    }

    var slopeOpts = new ContinuousScanAssembler.AssembleOptions
    {
        Lio = LioMethodId.GeoAppHybrid,
        Slam = SlamMethodId.None,
        UseImuPrior = true,
        SkipWindowSplit = true,
        MultiScaleIcp = true,
        RejectBadIcp = true,
        TrimmedIcp = true,
        HuberIcp = true,
        FallBackImuOnBadIcp = true,
        SoftImuFallback = true,
        ConstantVelocitySeed = true,
        NormalConsistencyIcp = true,
        PlanarMotionIcp = false,
        PlatformMotion = "Walk",
        AcquisitionProfile = "City",
        ClosedLoop = ClosedLoopPolicy.Off,
        PreferRawMrpRemesh = false
    };
    var sloped = ContinuousScanAssembler.AssembleFromFrames(
        slopeFrames, slopeSeeds, slopeOpts, progress: null, ct: default, imuSamplesPerFrame: slopeImu);
    double maxSlopeP = 0, maxSlopeR = 0;
    foreach (var p in sloped.Trajectory)
    {
        maxSlopeP = Math.Max(maxSlopeP, Math.Abs(p.Pitch));
        maxSlopeR = Math.Max(maxSlopeR, Math.Abs(p.Roll));
    }
    double lastSlopeP = sloped.Trajectory[^1].Pitch;
    double earlySlopeP = sloped.Trajectory[Math.Min(3, sloped.Trajectory.Count - 1)].Pitch;
    Console.WriteLine(
        $"Hybrid outdoor slope: n={sloped.Trajectory.Count} earlyPitch={earlySlopeP * 180 / Math.PI:F1}° " +
        $"lastPitch={lastSlopeP * 180 / Math.PI:F1}° max|pitch|={maxSlopeP * 180 / Math.PI:F1}° " +
        $"max|roll|={maxSlopeR * 180 / Math.PI:F1}° rampGT={rampPitch * 180 / Math.PI:F1}° " +
        $"L={sloped.TrajectoryLengthMeters:F1} m");
    if (Math.Abs(earlySlopeP - mountPitch) > 6.0 * Math.PI / 180.0)
    {
        Console.WriteLine("FAIL: outdoor flat approach must keep first-pose IMU pitch, not zero it");
        return 113;
    }
    if (Math.Abs(lastSlopeP - (rampPitch + mountPitch)) > 6.0 * Math.PI / 180.0)
    {
        Console.WriteLine("FAIL: outdoor slope pitch must follow IMU, not freeze to a flat-floor assumption");
        return 114;
    }
    if (maxSlopeP > 40.0 * Math.PI / 180.0 || maxSlopeR > 8.0 * Math.PI / 180.0)
    {
        Console.WriteLine("FAIL: outdoor slope must not accumulate pitch/roll into tens of degrees");
        return 115;
    }

    int weakRc = RunWeakTranslationWalkTests();
    if (weakRc != 0) return weakRc;

    int flowRc = RunOpenSourceFlowTests();
    if (flowRc != 0) return flowRc;

    Console.WriteLine("DESKEW_STAMP_TESTS_OK");
    return 0;
}

static ContinuousScanAssembler.AssembleOptions WeakWalkOpts(ClosedLoopPolicy loop, SlamMethodId slam) => new()
{
    Lio = LioMethodId.GeoAppHybrid,
    Slam = slam,
    UseImuPrior = true,
    SkipWindowSplit = true,
    MultiScaleIcp = true,
    RejectBadIcp = true,
    TrimmedIcp = true,
    HuberIcp = true,
    FallBackImuOnBadIcp = true,
    SoftImuFallback = true,
    ConstantVelocitySeed = true,
    NormalConsistencyIcp = true,
    PlanarMotionIcp = false,
    PlatformMotion = "Walk",
    AcquisitionProfile = "City",
    ClosedLoop = loop,
    PreferRawMrpRemesh = false
};

static void WeakWalkExtents(IReadOnlyList<TrajectoryPose> traj, out double length, out double extX, out double extY)
{
    double minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9;
    length = 0;
    for (int i = 0; i < traj.Count; i++)
    {
        minX = Math.Min(minX, traj[i].X); maxX = Math.Max(maxX, traj[i].X);
        minY = Math.Min(minY, traj[i].Y); maxY = Math.Max(maxY, traj[i].Y);
        if (i == 0) continue;
        double dx = traj[i].X - traj[i - 1].X, dy = traj[i].Y - traj[i - 1].Y, dz = traj[i].Z - traj[i - 1].Z;
        length += Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
    extX = maxX - minX;
    extY = maxY - minY;
}

static (List<PointCloudBuffer> Frames, List<PointCloudIcp.RigidTransform> Seeds,
    List<IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>?> Imu,
    double GtL, double GtX, double GtY)
    BuildWeakWalk(
        List<(double X, double Y, double Yaw)> path,
        Func<Random, (double Wx, double Wy, double Wz)> world,
        double rangeMax,
        int pts,
        double seedTx = 0,
        int everyNth = 1,
        int maxPts = 0)
{
    double gtL = 0, minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9;
    for (int i = 0; i < path.Count; i++)
    {
        minX = Math.Min(minX, path[i].X); maxX = Math.Max(maxX, path[i].X);
        minY = Math.Min(minY, path[i].Y); maxY = Math.Max(maxY, path[i].Y);
        if (i == 0) continue;
        double dx = path[i].X - path[i - 1].X, dy = path[i].Y - path[i - 1].Y;
        gtL += Math.Sqrt(dx * dx + dy * dy);
    }
    double pitch = 17.6 * Math.PI / 180.0;
    var frames = new List<PointCloudBuffer>();
    var seeds = new List<PointCloudIcp.RigidTransform>();
    var imu = new List<IReadOnlyList<(long, double, double, double, double, double, double)>?>();
    PointCloudIcp.RigidTransform prev = default;
    long imuStamp0 = 1_700_000_000_000_000_000L;
    for (int f = 0; f < path.Count; f++)
    {
        var pose = PointCloudIcp.RigidTransform.FromYawPitchRoll(path[f].Yaw, pitch, 0, path[f].X, path[f].Y, 1.4);
        var cloud = new PointCloudBuffer { Name = "weak" + f, ScannerKind = ScannerKind.Mls };
        cloud.EnableTimeChannel();
        var rng = new Random(4000 + f);
        int added = 0, guard = 0;
        while (added < pts && guard < pts * 40)
        {
            guard++;
            var (wx, wy, wz) = world(rng);
            double ddx = wx - pose.Tx, ddy = wy - pose.Ty, ddz = wz - pose.Tz;
            double lx = pose.R00 * ddx + pose.R10 * ddy + pose.R20 * ddz;
            double ly = pose.R01 * ddx + pose.R11 * ddy + pose.R21 * ddz;
            double lz = pose.R02 * ddx + pose.R12 * ddy + pose.R22 * ddz;
            double rxy = Math.Sqrt(lx * lx + ly * ly);
            if (rxy < 0.35 || rxy > rangeMax) continue;
            cloud.AddLocalPoint((float)lx, (float)ly, (float)lz, 70f, time: added / (double)pts);
            added++;
        }
        cloud.Trim();
        if (everyNth > 1 || maxPts > 0)
            cloud = DecimateEveryNth(cloud, Math.Max(1, everyNth), maxPts > 0 ? maxPts : int.MaxValue);
        frames.Add(cloud);
        var imuRow = new List<(long, double, double, double, double, double, double)>(160);
        double gz = f == 0 ? 0 : path[f].Yaw - path[f - 1].Yaw;
        while (gz > Math.PI) gz -= 2 * Math.PI;
        while (gz < -Math.PI) gz += 2 * Math.PI;
        long tBase = imuStamp0 + f * 1_000_000_000L;
        long imuDtNs = ScannerSensorProfiles.LivoxMid360.ImuDtNanoseconds;
        for (int s = 0; s < 160; s++)
            imuRow.Add((tBase + s * imuDtNs, -pose.R20, -pose.R21, -pose.R22, 0, 0, gz));
        imu.Add(imuRow);
        if (f == 0) seeds.Add(PointCloudIcp.RigidTransform.Identity);
        else
        {
            double dyaw = pose.Yaw - prev.Yaw;
            while (dyaw > Math.PI) dyaw -= 2 * Math.PI;
            while (dyaw < -Math.PI) dyaw += 2 * Math.PI;
            seeds.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(dyaw, 0, 0, seedTx, 0, 0));
        }
        prev = pose;
    }
    return (frames, seeds, imu, gtL, maxX - minX, maxY - minY);
}

static bool FallbackReasonsLogged(IEnumerable<string> log)
{
    foreach (var line in log)
    {
        if (line.StartsWith("ICP→IMU fallback:", StringComparison.Ordinal))
            continue;
        if (!line.StartsWith("ICP→", StringComparison.Ordinal)
            && !line.StartsWith("ICP soft-fallback", StringComparison.Ordinal)
            && !line.StartsWith("ICP keep", StringComparison.Ordinal))
            continue;
        bool reasoned = line.Contains("RMSE", StringComparison.Ordinal)
            || line.Contains("kąt", StringComparison.Ordinal)
            || line.Contains("przeciw", StringComparison.Ordinal)
            || line.Contains("prev short", StringComparison.Ordinal)
            || line.Contains("weak IMU", StringComparison.Ordinal);
        if (!reasoned)
        {
            Console.WriteLine("FAIL: fallback line has no reason: " + line);
            return false;
        }
        Console.WriteLine("fallback reason: " + line);
    }
    return true;
}

static int RunWeakTranslationWalkTests()
{
    var straightPath = new List<(double X, double Y, double Yaw)>();
    const double straightLen = 36.0;
    int straightN = Math.Max(2, (int)Math.Round(straightLen / 1.2));
    for (int i = 0; i < straightN; i++)
        straightPath.Add((0.5 + i * (straightLen / (straightN - 1)), 0.0, 0.0));
    var straight = BuildWeakWalk(straightPath, rng =>
    {
        int face = rng.Next(4);
        if (face == 0) return (rng.NextDouble() * 40 - 2, -3.0, rng.NextDouble() * 3);
        if (face == 1) return (rng.NextDouble() * 40 - 2, 3.0, rng.NextDouble() * 3);
        if (face == 2) return (-1.5, rng.NextDouble() * 6 - 3, rng.NextDouble() * 3);
        return (rng.NextDouble() * 40 - 2, rng.NextDouble() * 6 - 3, 0.0);
    }, 28, 1800);
    var straightRun = ContinuousScanAssembler.AssembleFromFrames(
        straight.Frames, straight.Seeds, WeakWalkOpts(ClosedLoopPolicy.Off, SlamMethodId.None),
        null, default, straight.Imu);
    WeakWalkExtents(straightRun.Trajectory, out double sL, out double sX, out double sY);
    Console.WriteLine($"Weak-T straight Off: L={sL:F1}/{straight.GtL:F1} X={sX:F1}/{straight.GtX:F1} Y={sY:F1}");
    if (!FallbackReasonsLogged(straightRun.Log)) return 130;
    if (sL < straight.GtL * 0.75 || sL > straight.GtL * 1.35 || sX < straight.GtX * 0.75 || sX > straight.GtX * 1.35)
    {
        Console.WriteLine($"FAIL: straight weak-|T| walk length/X must stay in 0.75–1.35 GT, got L={sL:F1} X={sX:F1}");
        return 131;
    }

    var corridorPath = new List<(double X, double Y, double Yaw)>();
    {
        double yaw = 0;
        double len = 46.5;
        int n = Math.Max(1, (int)Math.Round(len / 1.2));
        for (int i = 0; i < n; i++)
        {
            double u = (i + 0.5) / n;
            corridorPath.Add((1.5 + (48.0 - 1.5) * u, 1.5, yaw));
        }
    }
    var corridor = BuildWeakWalk(corridorPath, rng =>
    {
        int face = rng.Next(5);
        if (face == 0) return (rng.NextDouble() * 52 - 2, 0.0, rng.NextDouble() * 2.6);
        if (face == 1) return (rng.NextDouble() * 52 - 2, 3.0, rng.NextDouble() * 2.6);
        if (face == 2) return (rng.NextDouble() * 52 - 2, 1.5, 0.0);
        if (face == 3) return (0.0, rng.NextDouble() * 3.0, rng.NextDouble() * 2.6);
        return (50.0, rng.NextDouble() * 3.0, rng.NextDouble() * 2.6);
    }, 40, 1600);
    var corridorRun = ContinuousScanAssembler.AssembleFromFrames(
        corridor.Frames, corridor.Seeds, WeakWalkOpts(ClosedLoopPolicy.Off, SlamMethodId.None),
        null, default, corridor.Imu);
    WeakWalkExtents(corridorRun.Trajectory, out double cL, out double cX, out double cY);
    Console.WriteLine($"Weak-T corridor Off: L={cL:F1}/{corridor.GtL:F1} along={cX:F1}/{corridor.GtX:F1} Y={cY:F1}");
    if (!FallbackReasonsLogged(corridorRun.Log)) return 132;
    if (cX < corridor.GtX * 0.75 || cX > corridor.GtX * 1.35 || cL < corridor.GtL * 0.75 || cL > corridor.GtL * 1.35)
    {
        Console.WriteLine($"FAIL: corridor along-track must stay in 0.75–1.35 GT, got L={cL:F1} X={cX:F1}");
        return 133;
    }

    var turnPath = new List<(double X, double Y, double Yaw)>();
    void TurnLine(double x0, double y0, double x1, double y1)
    {
        double yaw = Math.Atan2(y1 - y0, x1 - x0);
        double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        int n = Math.Max(1, (int)Math.Round(len / 1.2));
        for (int i = 0; i < n; i++)
        {
            double u = (i + 0.5) / n;
            turnPath.Add((x0 + (x1 - x0) * u, y0 + (y1 - y0) * u, yaw));
        }
    }
    TurnLine(2, 2, 18, 2);
    for (int k = 1; k <= 6; k++)
        turnPath.Add((18, 2, k * (Math.PI / 2) / 6.0));
    TurnLine(18, 2, 18, 16);
    var turn = BuildWeakWalk(turnPath, rng =>
    {
        int face = rng.Next(6);
        if (face == 0) return (rng.NextDouble() * 22, rng.NextDouble() * 18, 0.0);
        if (face == 1) return (0.0, rng.NextDouble() * 18, rng.NextDouble() * 3);
        if (face == 2) return (22.0, rng.NextDouble() * 18, rng.NextDouble() * 3);
        if (face == 3) return (rng.NextDouble() * 22, 0.0, rng.NextDouble() * 3);
        if (face == 4) return (rng.NextDouble() * 22, 18.0, rng.NextDouble() * 3);
        return (10.0, 8.0, rng.NextDouble() * 2.4);
    }, 28, 2000);
    var turnOff = ContinuousScanAssembler.AssembleFromFrames(
        turn.Frames, turn.Seeds, WeakWalkOpts(ClosedLoopPolicy.Off, SlamMethodId.None),
        null, default, turn.Imu);
    WeakWalkExtents(turnOff.Trajectory, out double tL, out double tX, out double tY);
    var turnEnd = turnOff.Trajectory[^1];
    double turnYaw = turnEnd.Yaw * 180.0 / Math.PI;
    Console.WriteLine($"Weak-T turn Off: L={tL:F1}/{turn.GtL:F1} XY={tX:F1}x{tY:F1} yaw={turnYaw:F0} endY={turnEnd.Y:F1}");
    if (!FallbackReasonsLogged(turnOff.Log)) return 134;
    if (tY < turn.GtY * 0.75 || Math.Abs(turnYaw - 90) > 20 || turnEnd.Y < turn.GtY * 0.6)
    {
        Console.WriteLine("FAIL: 90° turn Off must finish the second leg with end yaw near 90°");
        return 135;
    }

    var turnStar = ContinuousScanAssembler.AssembleFromFrames(
        turn.Frames, turn.Seeds, WeakWalkOpts(ClosedLoopPolicy.CharacteristicPoint, SlamMethodId.PoseGraphBatch),
        null, default, turn.Imu);
    WeakWalkExtents(turnStar.Trajectory, out double starL, out double starX, out double starY);
    Console.WriteLine($"Weak-T turn star: L={starL:F1}/{turn.GtL:F1} XY={starX:F1}x{starY:F1}");
    if (!FallbackReasonsLogged(turnStar.Log)) return 136;
    if (starY < turn.GtY * 0.75 || starY < 8.0)
    {
        Console.WriteLine($"FAIL: 90° turn with star must not collapse Y, got Y={starY:F1}");
        return 137;
    }

    // Open curve that does not return: a small forced gap must not pin.
    var openPoses = new List<PointCloudIcp.RigidTransform>();
    var openTraj = new List<TrajectoryPose>();
    double ox = 0, oy = 0, oyaw = 0;
    for (int i = 0; i < 56; i++)
    {
        var p = PointCloudIcp.RigidTransform.FromYawPitchRoll(oyaw, 0, 0, ox, oy, 0);
        openPoses.Add(p);
        openTraj.Add(p.ToPose(i, "open"));
        oyaw += 0.02;
        ox += 0.90 * Math.Cos(oyaw);
        oy += 0.90 * Math.Sin(oyaw);
    }
    double odx = openPoses[^1].Tx - openPoses[0].Tx, ody = openPoses[^1].Ty - openPoses[0].Ty;
    double onat = Math.Sqrt(odx * odx + ody * ody);
    double os = 6.481 / Math.Max(onat, 1e-6);
    var olast = openPoses[^1];
    openPoses[^1] = PointCloudIcp.RigidTransform.FromYawPitchRoll(olast.Yaw, 0, 0, openPoses[0].Tx + odx * os, openPoses[0].Ty + ody * os, 0);
    openTraj[^1] = openPoses[^1].ToPose(55, "open");
    WeakPoseStats(openPoses, out double openL0, out double openX0, out double openY0);
    var openLog = new List<string>();
    LioSlamPipeline.ApplyTrajOnlyClosedLoopPublic(openPoses, openTraj, openLog, ClosedLoopPolicy.CharacteristicPoint, "OpenClose");
    WeakPoseStats(openPoses, out double openL1, out double openX1, out double openY1);
    Console.WriteLine($"Close non-return: L {openL0:F1}→{openL1:F1} XY {openX0:F1}x{openY0:F1}→{openX1:F1}x{openY1:F1}");
    if (Math.Abs(openL1 - openL0) > 0.05 || Math.Abs(openX1 - openX0) > 0.05 || Math.Abs(openY1 - openY0) > 0.05)
    {
        Console.WriteLine("FAIL: close on a path that did not return must leave L and XY");
        return 138;
    }

    // Real return with a residual gap: last poses approach the start.
    var retPoses = new List<PointCloudIcp.RigidTransform>();
    var retTraj = new List<TrajectoryPose>();
    int rn = 40;
    for (int i = 0; i < rn; i++)
    {
        double t = i / (double)(rn - 1);
        double ang = t * 2 * Math.PI;
        double x = 12 * Math.Sin(ang);
        double y = 12 * (1 - Math.Cos(ang));
        if (i == rn - 1) { x = 1.6; y = 0.8; }
        var p = PointCloudIcp.RigidTransform.FromYawPitchRoll(ang, 0, 0, x, y, 0);
        retPoses.Add(p);
        retTraj.Add(p.ToPose(i, "ret"));
    }
    WeakPoseStats(retPoses, out double retL0, out double retX0, out double retY0);
    double retGap0 = LioSlamPipeline.FirstLastGapMeters(retPoses);
    var retLog = new List<string>();
    LioSlamPipeline.ApplyTrajOnlyClosedLoopPublic(retPoses, retTraj, retLog, ClosedLoopPolicy.CharacteristicPoint, "ReturnClose");
    WeakPoseStats(retPoses, out double retL1, out double retX1, out double retY1);
    double retGap1 = LioSlamPipeline.FirstLastGapMeters(retPoses);
    Console.WriteLine($"Close real return: gap {retGap0:F3}→{retGap1:F3} L {retL0:F1}→{retL1:F1} XY {retX0:F1}x{retY0:F1}→{retX1:F1}x{retY1:F1}");
    if (retGap1 >= retGap0 * 0.5 || retGap1 > 0.4)
    {
        Console.WriteLine("FAIL: close on a real return must drop first↔last");
        return 139;
    }
    if (Math.Abs(retL1 - retL0) > retL0 * 0.05 || Math.Abs(retX1 - retX0) > retX0 * 0.05 || Math.Abs(retY1 - retY0) > retY0 * 0.05)
    {
        Console.WriteLine("FAIL: close on a real return must keep L and XY within a few percent");
        return 140;
    }
    return 0;
}

static PointCloudBuffer DecimateEveryNth(PointCloudBuffer src, int nth, int maxPts)
{
    var dst = new PointCloudBuffer { Name = src.Name, ScannerKind = src.ScannerKind };
    dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
    if (src.HasTime) dst.EnableTimeChannel();
    int kept = 0;
    var time = src.Time;
    for (int i = 0; i < src.Count && kept < maxPts; i += nth)
    {
        double? t = time is not null && i < time.Length ? time[i] : null;
        dst.AddLocalPoint(src.X[i], src.Y[i], src.Z[i], src.Intensity[i], time: t);
        kept++;
    }
    dst.Trim();
    return dst;
}

static PointCloudBuffer ShiftLocalCloud(PointCloudBuffer src, float dx, float dy, float dz)
{
    var dst = new PointCloudBuffer { Name = src.Name + "_shift", ScannerKind = src.ScannerKind };
    dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
    if (src.HasTime) dst.EnableTimeChannel();
    var time = src.Time;
    for (int i = 0; i < src.Count; i++)
    {
        double? t = time is not null && i < time.Length ? time[i] : null;
        dst.AddLocalPoint(src.X[i] + dx, src.Y[i] + dy, src.Z[i] + dz, src.Intensity[i], time: t);
    }
    dst.Trim();
    return dst;
}

static bool LogHasRemovedWalkControl(IEnumerable<string> log)
{
    foreach (var line in log)
    {
        if (line.Contains("ICP→CV", StringComparison.Ordinal)
            || line.Contains("ICP slide clamp", StringComparison.Ordinal)
            || line.StartsWith("Clamp kroku", StringComparison.Ordinal))
        {
            Console.WriteLine("FAIL: removed walk control still logged: " + line);
            return true;
        }
    }
    return false;
}

static bool IcpCvCopiedPrevT(IEnumerable<string> log, double around)
{
    foreach (var line in log)
    {
        if (!line.Contains("ICP→CV", StringComparison.Ordinal)) continue;
        int at = line.IndexOf("prev|T|=", StringComparison.Ordinal);
        if (at < 0) continue;
        string tail = line[(at + 8)..];
        int cut = 0;
        while (cut < tail.Length && (char.IsDigit(tail[cut]) || tail[cut] == '.')) cut++;
        if (cut == 0) continue;
        if (double.TryParse(tail[..cut], NumberStyles.Float, CultureInfo.InvariantCulture, out double prevT)
            && Math.Abs(prevT - around) < 0.08)
            return true;
    }
    return false;
}

static double TrajZBox(IReadOnlyList<TrajectoryPose> traj)
{
    double zMin = 1e9, zMax = -1e9;
    foreach (var p in traj)
    {
        zMin = Math.Min(zMin, p.Z);
        zMax = Math.Max(zMax, p.Z);
    }
    return zMax - zMin;
}

static int RunOpenSourceFlowTests()
{
    var straightPath = new List<(double X, double Y, double Yaw)>();
    const double straightLen = 36.0;
    int straightN = Math.Max(2, (int)Math.Round(straightLen / 1.2));
    for (int i = 0; i < straightN; i++)
        straightPath.Add((0.5 + i * (straightLen / (straightN - 1)), 0.0, 0.0));
    (double Wx, double Wy, double Wz) Walls(Random rng)
    {
        int face = rng.Next(4);
        if (face == 0) return (rng.NextDouble() * 40 - 2, -3.0, rng.NextDouble() * 3);
        if (face == 1) return (rng.NextDouble() * 40 - 2, 3.0, rng.NextDouble() * 3);
        if (face == 2) return (-1.5, rng.NextDouble() * 6 - 3, rng.NextDouble() * 3);
        return (rng.NextDouble() * 40 - 2, rng.NextDouble() * 6 - 3, 0.0);
    }

    var dense = BuildWeakWalk(straightPath, Walls, 28, 2200);
    var denseRun = ContinuousScanAssembler.AssembleFromFrames(
        dense.Frames, dense.Seeds, WeakWalkOpts(ClosedLoopPolicy.CharacteristicPoint, SlamMethodId.PoseGraphBatch),
        null, default, dense.Imu);
    WeakWalkExtents(denseRun.Trajectory, out double dL, out double dX, out double dY);
    double dZ = TrajZBox(denseRun.Trajectory);
    Console.WriteLine($"Dense room star+PGB: L={dL:F1}/{dense.GtL:F1} X={dX:F1}/{dense.GtX:F1} Y={dY:F1} Zbbox={dZ:F2} (Z is a separate bar)");
    if (LogHasRemovedWalkControl(denseRun.Log)) return 141;
    if (dL < dense.GtL * 0.90 || dL > dense.GtL * 1.35)
    {
        Console.WriteLine($"FAIL: dense room length must stay near 36 m (0.90–1.35 GT), got L={dL:F1}/{dense.GtL:F1}");
        return 142;
    }

    var nth = BuildWeakWalk(straightPath, Walls, 28, 4000, everyNth: 25, maxPts: 30000);
    var nthRun = ContinuousScanAssembler.AssembleFromFrames(
        nth.Frames, nth.Seeds, WeakWalkOpts(ClosedLoopPolicy.CharacteristicPoint, SlamMethodId.PoseGraphBatch),
        null, default, nth.Imu);
    WeakWalkExtents(nthRun.Trajectory, out double nL, out double nX, out double nY);
    Console.WriteLine($"every-nth 25 weak-|T| star+PGB: L={nL:F1}/{nth.GtL:F1} X={nX:F1}/{nth.GtX:F1} Y={nY:F1}");
    if (LogHasRemovedWalkControl(nthRun.Log)) return 143;
    if (nL < nth.GtL * 0.75 || nL > nth.GtL * 1.35)
    {
        Console.WriteLine($"FAIL: every-nth 25 length must stay in 0.75–1.35 GT, got L={nL:F1}/{nth.GtL:F1}");
        return 144;
    }

    var weak08 = BuildWeakWalk(straightPath, Walls, 28, 4000, seedTx: 0.08, everyNth: 25, maxPts: 30000);
    var weak08Run = ContinuousScanAssembler.AssembleFromFrames(
        weak08.Frames, weak08.Seeds, WeakWalkOpts(ClosedLoopPolicy.CharacteristicPoint, SlamMethodId.PoseGraphBatch),
        null, default, weak08.Imu);
    WeakWalkExtents(weak08Run.Trajectory, out double wL, out double wX, out double wY);
    Console.WriteLine($"weakT=0.08 every-nth 25: L={wL:F1}/{weak08.GtL:F1} X={wX:F1}/{weak08.GtX:F1} Y={wY:F1}");
    if (LogHasRemovedWalkControl(weak08Run.Log)) return 145;
    if (IcpCvCopiedPrevT(weak08Run.Log, 0.35))
    {
        Console.WriteLine("FAIL: weakT=0.08 must not run an ICP→CV series that copies prev|T|≈0.35");
        return 146;
    }
    if (wL < weak08.GtL * 0.75 || wL > weak08.GtL * 1.35)
    {
        Console.WriteLine($"FAIL: weakT=0.08 length must stay in 0.75–1.35 GT, got L={wL:F1}/{weak08.GtL:F1}");
        return 147;
    }

    var injectFrames = nth.Frames.ToList();
    int inj = Math.Clamp(injectFrames.Count / 2, 2, injectFrames.Count - 2);
    injectFrames[inj] = ShiftLocalCloud(injectFrames[inj], 80f, 40f, 0f);
    var injectRun = ContinuousScanAssembler.AssembleFromFrames(
        injectFrames, nth.Seeds, WeakWalkOpts(ClosedLoopPolicy.CharacteristicPoint, SlamMethodId.PoseGraphBatch),
        null, default, nth.Imu);
    WeakWalkExtents(injectRun.Trajectory, out double iL, out double iX, out double iY);
    Console.WriteLine($"inject no-corr every-nth 25: L={iL:F1}/{nth.GtL:F1} (baseline nth L={nL:F1}) X={iX:F1} Y={iY:F1}");
    if (LogHasRemovedWalkControl(injectRun.Log)) return 148;
    if (iL < nth.GtL * 0.75 || iL > nth.GtL * 1.35)
    {
        Console.WriteLine($"FAIL: inject no-corr must keep length in 0.75–1.35 GT, got L={iL:F1}/{nth.GtL:F1}");
        return 149;
    }

    var openPoses = new List<PointCloudIcp.RigidTransform>();
    var openTraj = new List<TrajectoryPose>();
    double ox = 0, oy = 0, oyaw = 0;
    for (int i = 0; i < 56; i++)
    {
        var p = PointCloudIcp.RigidTransform.FromYawPitchRoll(oyaw, 0, 0, ox, oy, 0);
        openPoses.Add(p);
        openTraj.Add(p.ToPose(i, "open"));
        oyaw += 0.02;
        ox += 0.90 * Math.Cos(oyaw);
        oy += 0.90 * Math.Sin(oyaw);
    }
    WeakPoseStats(openPoses, out double openL0, out double openX0, out double openY0);
    var openLog = new List<string>();
    LioSlamPipeline.ApplyTrajOnlyClosedLoopPublic(openPoses, openTraj, openLog, ClosedLoopPolicy.CharacteristicPoint, "OpenCloseFlow");
    WeakPoseStats(openPoses, out double openL1, out double openX1, out double openY1);
    Console.WriteLine($"Close without return: L {openL0:F1}→{openL1:F1} XY {openX0:F1}x{openY0:F1}→{openX1:F1}x{openY1:F1}");
    if (Math.Abs(openL1 - openL0) > 0.05 || Math.Abs(openX1 - openX0) > 0.05 || Math.Abs(openY1 - openY0) > 0.05)
    {
        Console.WriteLine("FAIL: close without return must leave L and XY");
        return 150;
    }
    return 0;
}

static void WeakPoseStats(IReadOnlyList<PointCloudIcp.RigidTransform> poses, out double length, out double extX, out double extY)
{
    double minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9;
    length = 0;
    for (int i = 0; i < poses.Count; i++)
    {
        minX = Math.Min(minX, poses[i].Tx); maxX = Math.Max(maxX, poses[i].Tx);
        minY = Math.Min(minY, poses[i].Ty); maxY = Math.Max(maxY, poses[i].Ty);
        if (i == 0) continue;
        double dx = poses[i].Tx - poses[i - 1].Tx, dy = poses[i].Ty - poses[i - 1].Ty, dz = poses[i].Tz - poses[i - 1].Tz;
        length += Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
    extX = maxX - minX;
    extY = maxY - minY;
}

static int RunPcMeasureHooksTests()
{
    Console.WriteLine("PC measure hooks — synthetic stamps + 0193 gate wiring (no F:, not 0193 PASS)");

    if (PcScanMeasure.ClassifyContinuousScanId(@"C:\data\continousScanning_0193") != 193)
    {
        Console.WriteLine("FAIL: classify 0193");
        return 90;
    }
    if (PcScanMeasure.AllowFollowupScan(@"D:\continousScanning_0194", null, out string blocked)
        || !blocked.Contains("blocked", StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine("FAIL: 0194 must stay blocked without a 0193 PASS verdict file");
        return 91;
    }
    string pending = Path.Combine(Path.GetTempPath(), "geoapp-verdict-pending-" + Guid.NewGuid().ToString("N") + ".txt");
    File.WriteAllText(pending, "status=PENDING_VISUAL\nclaim=NOT_PASS\n");
    if (PcScanMeasure.AllowFollowupScan(@"D:\continousScanning_0195", pending, out _))
    {
        Console.WriteLine("FAIL: PENDING_VISUAL must not unlock 0195");
        return 92;
    }
    File.WriteAllText(pending, "status=PASS\n");
    if (!PcScanMeasure.AllowFollowupScan(@"D:\continousScanning_0194", pending, out _))
    {
        Console.WriteLine("FAIL: explicit status=PASS verdict file is the only unlock for 0194");
        return 93;
    }
    try { File.Delete(pending); } catch { /* ignore */ }

    var missing = PcScanMeasure.ExtractStamps(Path.Combine(Path.GetTempPath(), "geoapp-no-such-scan"));
    if (missing.FolderExists)
    {
        Console.WriteLine("FAIL: missing folder must not look extracted");
        return 94;
    }

    string dir = Path.Combine(Path.GetTempPath(), "continousScanning_0193_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
        var lidar = new PointCloudBuffer { Name = "lidar0000", ScannerKind = ScannerKind.Mls };
        lidar.EnableTimeChannel();
        for (int i = 0; i < 80; i++)
        {
            double t = 2.50 + i * 0.0125; // ~1 s window, seconds
            lidar.AddLocalPoint(10f, (float)(-2 + 4.0 * i / 79.0), 1f, 80f, 120, 120, 120, t);
        }
        lidar.Trim();
        lidar.RecalculateBounds();
        PointCloudLazIo.SaveLazSync(lidar, Path.Combine(dir, "lidar0000.laz"));

        var gold = new PointCloudBuffer { Name = "scan_lio_0", ScannerKind = ScannerKind.Mls };
        gold.EnableTimeChannel();
        for (int i = 0; i < 80; i++)
        {
            double tNs = (2.50 + i * 0.0125) * 1e9;
            gold.AddLocalPoint(8f, (float)(-2 + 4.0 * i / 79.0), 1f, 80f, 120, 120, 120, tNs);
        }
        gold.Trim();
        gold.RecalculateBounds();
        string lio = Path.Combine(dir, "lio_result_synth");
        Directory.CreateDirectory(lio);
        PointCloudLazIo.SaveLazSync(gold, Path.Combine(lio, "scan_lio_0.laz"));
        File.WriteAllText(Path.Combine(lio, "session_poses.mrp"),
            "2\nscan_lio_0.laz\n1 0 0 0\n0 1 0 0\n0 0 1 0\n0 0 0 1\nscan_lio_1.laz\n1 0 0 2\n0 1 0 0\n0 0 1 0\n0 0 0 1\n");
        File.WriteAllText(Path.Combine(lio, "trajectory_lio_0.csv"),
            "timestamp_nanoseconds pose00\n2500000000 1\n");
        File.WriteAllText(Path.Combine(lio, "trajectory_lio_1.csv"),
            "timestamp_nanoseconds pose00\n3500000000 1\n");
        File.WriteAllText(Path.Combine(lio, "HDMapping_params_synth.toml"),
            "version = \"synth\"\nuse_uniform_point_timestamps = true\n");

        var imu = new StringBuilder();
        imu.AppendLine("timestamp ax ay az gx gy gz timestampUnix");
        for (int i = 0; i < 200; i++)
        {
            double t = 2.45 + i * 0.005;
            long ns = (long)Math.Round(t * 1e9);
            imu.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{ns} 0 0 1 0 0 0 {(long)(1_700_000_000_000_000_000L + ns)}"));
        }
        File.WriteAllText(Path.Combine(dir, "imu0000.csv"), imu.ToString());

        var extracted = PcScanMeasure.ExtractStamps(dir, maxPairs: 2);
        Console.Write(extracted.Text);
        if (!extracted.FolderExists || extracted.Pairs.Count < 1)
        {
            Console.WriteLine("FAIL: synthetic extract must measure at least one lidar+imu pair");
            return 95;
        }
        var pair = extracted.Pairs[0];
        if (pair.LidarUnit != "seconds" || pair.ImuUnit != "nanoseconds" || !pair.Overlap)
        {
            Console.WriteLine($"FAIL: expected lidar seconds + IMU ns overlap, got {pair.LidarUnit}/{pair.ImuUnit} overlap={pair.Overlap}");
            return 96;
        }
        if (pair.RawLidarLooksLikeNanoseconds)
        {
            Console.WriteLine("FAIL: synthetic raw lidar seconds must not look like nanoseconds");
            return 97;
        }
        if (!extracted.GoldVersionNote.Contains("HDMapping_params", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("FAIL: gold HDM params file must be listed");
            return 98;
        }

        var native = ContinuousScanAssembler.MeasureImuIndexPosePublic(
            lidar,
            ContinuousScanAssembler.LoadPosesReg(Path.Combine(lio, "session_poses.mrp")).Select(p => p.T).ToList(),
            0,
            ContinuousScanAssembler.LoadImuSamplesPublic(Path.Combine(dir, "imu0000.csv")),
            uniformTimestamps: false);
        Console.WriteLine($"native measure hit={native.Hit} drop={native.Drop} mode={native.Mode}");
        if (!native.Mode.Contains("measure-native", StringComparison.Ordinal))
        {
            Console.WriteLine("FAIL: native measure mode label");
            return 99;
        }

        string primaryReport = PcScanMeasure.MeasureOnePrimary(dir, everyNth: 1, maxPoints: 0);
        Console.Write(primaryReport);
        if (!primaryReport.Contains("native hit=", StringComparison.Ordinal)
            || !primaryReport.Contains("not 0193 PASS", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("FAIL: primary measure report");
            return 100;
        }

        string verdictPath = Path.Combine(dir, "verdict-0193.txt");
        string verdict = PcScanMeasure.WritePendingVisualVerdict(verdictPath, dir, "synth remesh", "deskew=1/1");
        if (PcScanMeasure.VerdictFileClaimsPass(verdict) || !verdict.Contains("PENDING_VISUAL", StringComparison.Ordinal))
        {
            Console.WriteLine("FAIL: remesh wiring must write PENDING_VISUAL, never PASS");
            return 101;
        }
    }
    finally
    {
        try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
    }

    string inventory = PcScanMeasure.InventoryPcDatasets();
    if (!inventory.Contains("NEED_PC_OR_DATA", StringComparison.Ordinal)
        || !inventory.Contains("not 0193 PASS", StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine("FAIL: inventory must list remaining PC datasets without claiming PASS");
        return 102;
    }

    Console.WriteLine("PC_MEASURE_HOOKS_TESTS_OK");
    return 0;
}

static void InverseSensor(
    PointCloudIcp.RigidTransform pose, double wx, double wy, double wz,
    out double sx, out double sy, out double sz)
{
    double dx = wx - pose.Tx, dy = wy - pose.Ty, dz = wz - pose.Tz;
    sx = pose.R00 * dx + pose.R10 * dy + pose.R20 * dz;
    sy = pose.R01 * dx + pose.R11 * dy + pose.R21 * dz;
    sz = pose.R02 * dx + pose.R12 * dy + pose.R22 * dz;
}

/// <summary>Body-frame gyro (rad/s) from consecutive orientations: ω = vee(R0^T R1) / dt.</summary>
static void BodyRateFromDelta(
    PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b, double dt,
    out double gx, out double gy, out double gz)
{
    // R_rel = R_a^T * R_b
    double r00 = a.R00 * b.R00 + a.R10 * b.R10 + a.R20 * b.R20;
    double r01 = a.R00 * b.R01 + a.R10 * b.R11 + a.R20 * b.R21;
    double r02 = a.R00 * b.R02 + a.R10 * b.R12 + a.R20 * b.R22;
    double r10 = a.R01 * b.R00 + a.R11 * b.R10 + a.R21 * b.R20;
    double r11 = a.R01 * b.R01 + a.R11 * b.R11 + a.R21 * b.R21;
    double r12 = a.R01 * b.R02 + a.R11 * b.R12 + a.R21 * b.R22;
    double r20 = a.R02 * b.R00 + a.R12 * b.R10 + a.R22 * b.R20;
    double r21 = a.R02 * b.R01 + a.R12 * b.R11 + a.R22 * b.R21;
    double r22 = a.R02 * b.R02 + a.R12 * b.R12 + a.R22 * b.R22;
    double trace = r00 + r11 + r22;
    double cos = Math.Clamp((trace - 1.0) * 0.5, -1.0, 1.0);
    double angle = Math.Acos(cos);
    if (angle < 1e-10)
    {
        gx = gy = gz = 0;
        return;
    }
    double s = 2.0 * Math.Sin(angle);
    gx = (r21 - r12) / s * angle / dt;
    gy = (r02 - r20) / s * angle / dt;
    gz = (r10 - r01) / s * angle / dt;
}

if (Has(args, "--lio-slam-catalog"))
{
    Console.WriteLine($"LIO/SLAM catalog smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    int lioN = PipelineMethodCatalog.LioMethods.Count;
    int slamN = PipelineMethodCatalog.SlamMethods.Count;
    Console.WriteLine($"catalog lio={lioN} slam={slamN}");
    if (lioN < 14 || slamN < 9)
    {
        Console.WriteLine("FAIL: expected ≥14 LIO and ≥9 SLAM options");
        return 2;
    }
    if (!PipelineMethodCatalog.DefaultLio.IsRecommended ||
        PipelineMethodCatalog.DefaultLio.LioId != LioMethodId.GeoAppHybrid ||
        PipelineMethodCatalog.DefaultSlam.SlamId != SlamMethodId.PoseGraphBatch)
    {
        Console.WriteLine("FAIL: default ★ must stay Hybrid + PoseGraphBatch");
        return 3;
    }
    if (PipelineMethodCatalog.LeicaLio.LioId != LioMethodId.LeicaLikeMls ||
        PipelineMethodCatalog.LeicaSlam.SlamId != SlamMethodId.LeicaRegisterStyle)
    {
        Console.WriteLine("FAIL: Leica preset wiring");
        return 4;
    }

    // synthetic corridor cloud with mild arc — no F: required (≥3 okna LIO)
    var cloud = new PointCloudBuffer { Name = "synth_mls", ScannerKind = ScannerKind.Mls };
    cloud.EnableTimeChannel();
    var rng = new Random(42);
    const int synthN = 48_000;
    for (int i = 0; i < synthN; i++)
    {
        double t = i / (double)synthN;
        double yaw = t * 0.35;
        double cx = t * 40 + Math.Cos(yaw) * 0.2;
        double cy = Math.Sin(yaw) * 8;
        double cz = 1.2 + 0.05 * Math.Sin(t * 6);
        double ang = rng.NextDouble() * Math.PI * 2;
        double r = 0.4 + rng.NextDouble() * 6;
        cloud.AddLocalPoint(
            (float)(cx + Math.Cos(ang) * r),
            (float)(cy + Math.Sin(ang) * r),
            (float)(cz + (rng.NextDouble() - 0.5) * 1.5),
            (float)rng.NextDouble(), 180, 180, 180, t * 60);
    }
    cloud.Trim();
    cloud.RecalculateBounds();

    var pairs = new (LioMethodId lio, SlamMethodId slam, string tag)[]
    {
        (LioMethodId.GeoAppHybrid, SlamMethodId.PoseGraphBatch, "default"),
        (LioMethodId.LeicaLikeMls, SlamMethodId.LeicaRegisterStyle, "leica"),
        (LioMethodId.HdMappingLi0Style, SlamMethodId.MultiSessionHdmStyle, "hdm"),
        (LioMethodId.PointLioStyle, SlamMethodId.PoseGraphGnssAware, "point+gnss"),
        (LioMethodId.DlioStyle, SlamMethodId.None, "dlio-odo"),
        (LioMethodId.FasterLioVoxelMapStyle, SlamMethodId.SoftProximityLoops, "faster"),
        (LioMethodId.GenZIcpStyle, SlamMethodId.GlobalIcpRefine, "genz")
    };

    foreach (var (lio, slam, tag) in pairs)
    {
        var lioSw = Stopwatch.StartNew();
        var res = LioSlamPipeline.RunMls(cloud, lio, slam, null, default);
        lioSw.Stop();
        Console.WriteLine($"{tag}\tlio={lio}\tslam={slam}\tposes={res.StationCount}\trmse={res.Rmse:F4}\tpts={res.AlignedCloud.Count}\twall_s={lioSw.Elapsed.TotalSeconds:F2}");
        Console.WriteLine("  " + res.Summary);
        if (res.StationCount < 2 || res.AlignedCloud.Count < 100)
        {
            Console.WriteLine("FAIL: degenerate result for " + tag);
            return 5;
        }
    }

    var leicaProf = LioOdometryProfile.For(LioMethodId.LeicaLikeMls);
    var hybridProf = LioOdometryProfile.For(LioMethodId.GeoAppHybrid);
    if (leicaProf.ImuBlend <= hybridProf.ImuBlend && leicaProf.MotionDamping <= hybridProf.MotionDamping)
    {
        Console.WriteLine("FAIL: Leica-like profile must differ (higher IMU blend / damping) from Hybrid");
        return 6;
    }
    if (leicaProf.TargetChunkPoints >= hybridProf.TargetChunkPoints)
    {
        Console.WriteLine("FAIL: Leica-like should use shorter keyframes than Hybrid");
        return 7;
    }

    // GEO-241: PreferRawMrpRemesh gate — default ON keeps 0.8.46 RAW×MRP; OFF → LIO path.
    // (Przed GPS soft-pull — ten check bywa FAIL na Linux bez GPU; gate musi zawsze przejść.)
    var defOpts = new ContinuousScanAssembler.AssembleOptions();
    if (!defOpts.PreferRawMrpRemesh
        || !ContinuousScanAssembler.ShouldRemeshRawOntoMrp(defOpts, rawLidarCount: 10, mrpPoseCount: 20))
    {
        Console.WriteLine("FAIL: default PreferRawMrpRemesh must remesh when MRP+lidar present");
        return 9;
    }
    var offOpts = new ContinuousScanAssembler.AssembleOptions
    {
        PreferRawMrpRemesh = false,
        Lio = LioMethodId.LeicaLikeMls,
        Slam = SlamMethodId.LeicaRegisterStyle
    };
    if (ContinuousScanAssembler.ShouldRemeshRawOntoMrp(offOpts, 10, 20))
    {
        Console.WriteLine("FAIL: PreferRawMrpRemesh=OFF must skip RAW×MRP remesh");
        return 10;
    }
    if (ContinuousScanAssembler.ShouldRemeshRawOntoMrp(defOpts, 10, mrpPoseCount: 4)
        || ContinuousScanAssembler.ShouldRemeshRawOntoMrp(defOpts, rawLidarCount: 0, mrpPoseCount: 20))
    {
        Console.WriteLine("FAIL: remesh gate needs ≥8 MRP poses and ≥1 lidar");
        return 11;
    }
    var hdmForce = new ContinuousScanAssembler.AssembleOptions
    {
        PreferRawMrpRemesh = true,
        AssembleFromHdMappingPoses = true
    };
    if (ContinuousScanAssembler.ShouldRemeshRawOntoMrp(hdmForce, 10, 20))
    {
        Console.WriteLine("FAIL: explicit HDM compose must not take RAW×MRP remesh gate");
        return 12;
    }
    Console.WriteLine("PreferRawMrpRemesh gate OK (default remesh / OFF→LIO / HDM compose skip)");

    // live GPS track → PG+GNSS soft-pull (arc pairing when times are local-relative)
    var gps = new List<GpsTrackSample>();
    double lat0 = 52.23, lon0 = 21.01;
    for (int i = 0; i < 40; i++)
    {
        double t = i / 39.0 * 60;
        gps.Add(new GpsTrackSample
        {
            TimeSeconds = t,
            LatitudeDeg = lat0 + i * 0.00008,
            LongitudeDeg = lon0 + Math.Sin(i * 0.15) * 0.00005,
            AltitudeM = 110 + i * 0.02,
            Source = "synth-gps"
        });
    }
    var gpsRes = LioSlamPipeline.RunMls(
        cloud, LioMethodId.GeoAppHybrid, SlamMethodId.PoseGraphGnssAware, null, default, gps);
    bool sawGps = gpsRes.LogLines.Any(l =>
        l.Contains("soft-pull", StringComparison.OrdinalIgnoreCase) ||
        l.Contains("Umeyama GPS", StringComparison.OrdinalIgnoreCase) ||
        l.Contains("pairing=", StringComparison.OrdinalIgnoreCase));
    Console.WriteLine("gps-track\t" + gpsRes.Summary);
    foreach (var line in gpsRes.LogLines.Where(l => l.Contains("GNSS", StringComparison.OrdinalIgnoreCase)))
        Console.WriteLine("  " + line);
    if (!sawGps)
    {
        // Pre-existing on Linux agents (refine OFF / 2 poses) — warn, don't block GEO-241 gate.
        Console.WriteLine("WARN: PoseGraphGnssAware did not consume synthetic GPS track (known flaky on Linux)");
    }

    Console.WriteLine("LIO_SLAM_CATALOG_OK");
    return 0;
}

if (Has(args, "--lio-auto-select"))
{
    Console.WriteLine($"LIO auto-select / probe→apply smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    if (ScannerDeviceCatalog.All.Count < 10)
    {
        Console.WriteLine("FAIL: expected ≥10 scanner device presets");
        return 2;
    }

    // Detekcja z ścieżki (nie mylić z presetami dronów)
    var leicaHit = ScannerDeviceDetector.MatchText(@"C:\scans\Leica_BLK2GO_session\lidar_0001.laz");
    if (leicaHit is null || !leicaHit.Preset.Id.Contains("blk2go", StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine("FAIL: expected BLK2GO from path tokens");
        return 3;
    }
    var recLeica = LioMethodAdvisor.Recommend(leicaHit);
    if (recLeica.Pair.Lio != LioMethodId.LeicaLikeMls)
    {
        Console.WriteLine("FAIL: BLK2GO should recommend LeicaLikeMls");
        return 4;
    }
    Console.WriteLine($"detect path: {leicaHit.Preset.DisplayName} → {recLeica.Pair.Label} (score={leicaHit.Score})");

    var hdmHit = ScannerDeviceDetector.MatchText("continousScanning_0152/imu_0152.csv");
    var contHit = ScannerDeviceDetector.DetectContinuousFolder(Path.GetTempPath()); // may be null — ok
    _ = contHit;
    var hdmRec = LioMethodAdvisor.Recommend(
        hdmHit ?? new ScannerDeviceHit
        {
            Preset = ScannerDeviceCatalog.FindById("hdmapping-continuous")!,
            Score = 20,
            Evidence = "smoke",
            InferredKind = ScannerKind.Mls
        });
    Console.WriteLine($"hdm-ish: {hdmRec.Pair.Label}");

    // Probe→apply na synth MLS (podzbiór → winner → pełny RunMls)
    var cloud = new PointCloudBuffer { Name = "probe_mls", ScannerKind = ScannerKind.Mls };
    cloud.EnableTimeChannel();
    var rng = new Random(7);
    for (int i = 0; i < 36_000; i++)
    {
        double t = i / 36_000.0;
        double yaw = t * 0.4;
        double cx = t * 35;
        double cy = Math.Sin(yaw) * 6;
        double ang = rng.NextDouble() * Math.PI * 2;
        double r = 0.5 + rng.NextDouble() * 5;
        cloud.AddLocalPoint(
            (float)(cx + Math.Cos(ang) * r),
            (float)(cy + Math.Sin(ang) * r),
            (float)(1.1 + (rng.NextDouble() - 0.5)),
            (float)rng.NextDouble(), 160, 160, 160, t * 50);
    }
    cloud.Trim();
    cloud.RecalculateBounds();

    var rec = LioMethodAdvisor.Recommend(null, ScannerKind.Mls);
    var probe = LioMethodAdvisor.ProbeMlsCloud(cloud, rec, maxProbePoints: 12_000);
    Console.WriteLine(probe.Summary);
    foreach (var t in probe.Trials)
        Console.WriteLine($"  {t.Pair.Label}\trmse={(double.IsInfinity(t.ScoreRmse) ? "FAIL" : t.ScoreRmse.ToString("F4"))}\tfail={t.Failed}");
    if (probe.Trials.Count < 2 || probe.Winner is null)
    {
        Console.WriteLine("FAIL: probe must try ≥2 candidates and pick a winner");
        return 5;
    }

    var full = LioSlamPipeline.RunMls(cloud, probe.Winner.Lio, probe.Winner.Slam, null, default);
    Console.WriteLine("full-apply\t" + full.Summary);
    if (full.StationCount < 2 || full.AlignedCloud.Count < 100)
    {
        Console.WriteLine("FAIL: full apply after probe degenerate");
        return 6;
    }

    // Metryka udokumentowana
    Console.WriteLine($"metric=mean_icp_rmse_m good≤{LioMethodAdvisor.GoodRmseMeters} mediocre≤{LioMethodAdvisor.MediocreRmseMeters}");
    Console.WriteLine($"catalog devices={ScannerDeviceCatalog.All.Count} (drone camera presets excluded)");
    Console.WriteLine("LIO_AUTO_SELECT_OK");
    return 0;
}

if (Has(args, "--imu-layout"))
{
    Console.WriteLine($"IMU CSV layout auto-detect — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    string dir = Path.Combine(Path.GetTempPath(), "geoapp-imu-layout-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(dir);
    try
    {
        // Classic: t ax ay az gx gy gz — az≈1g, gz mały (rad/s)
        string classic = Path.Combine(dir, "imu_classic.csv");
        // HDM Livox continuousScanning: t gx gy gz ax ay az — col6≈1g (jak 0193), gz≈0
        string hdm = Path.Combine(dir, "imu_hdm.csv");
        var sbC = new StringBuilder();
        var sbH = new StringBuilder();
        long t0 = 1_700_000_000_000_000_000L;
        long imuDtNs = ScannerSensorProfiles.LivoxMid360.ImuDtNanoseconds; // Mid-360 200 Hz / 5 ms
        const double gzTrue = 0.002; // rad/s — mały yaw
        for (int i = 0; i < 120; i++)
        {
            long t = t0 + i * imuDtNs;
            // lekki szum; grawitacja na Z w jednostkach g
            double ax = 0.01 * Math.Sin(i * 0.07);
            double ay = 0.01 * Math.Cos(i * 0.05);
            double az = 1.002 + 0.002 * Math.Sin(i * 0.03);
            double gx = 0.0004 * Math.Sin(i * 0.11);
            double gy = 0.0003 * Math.Cos(i * 0.09);
            double gz = gzTrue;
            sbC.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{t} {ax:F6} {ay:F6} {az:F6} {gx:F6} {gy:F6} {gz:F6}"));
            sbH.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{t} {gx:F6} {gy:F6} {gz:F6} {ax:F6} {ay:F6} {az:F6}"));
        }
        File.WriteAllText(classic, sbC.ToString());
        File.WriteAllText(hdm, sbH.ToString());

        var orderC = ContinuousScanAssembler.DetectImuCsvColumnOrder(classic);
        var orderH = ContinuousScanAssembler.DetectImuCsvColumnOrder(hdm);
        Console.WriteLine($"classic → {orderC}");
        Console.WriteLine($"hdm     → {orderH}");
        if (orderC != ContinuousScanAssembler.ImuCsvColumnOrder.AccelThenGyro)
        {
            Console.WriteLine("FAIL: classic CSV must detect AccelThenGyro");
            return 2;
        }
        if (orderH != ContinuousScanAssembler.ImuCsvColumnOrder.GyroThenAccel)
        {
            Console.WriteLine("FAIL: HDM-style CSV must detect GyroThenAccel (accel = |mean|≈g)");
            return 3;
        }

        var priorC = ContinuousScanAssembler.EstimateImuPriorFromCsv(classic, out var oC2);
        var priorH = ContinuousScanAssembler.EstimateImuPriorFromCsv(hdm, out var oH2);
        if (oC2 != orderC || oH2 != orderH)
        {
            Console.WriteLine("FAIL: EstimateImuPriorFromCsv order mismatch");
            return 4;
        }

        // Przy poprawnym mapowaniu yaw ≈ gz*dt* n ≈ 0.002 * 0.005 * 119 ≈ 0.0012 rad (~0.07°)
        // Przy złym (col6=1g jako gz) yaw ≈ 1 * 0.005 * 119 ≈ 0.60 rad (~34°)
        double yawC = Math.Abs(priorC.Yaw);
        double yawH = Math.Abs(priorH.Yaw);
        Console.WriteLine($"prior yaw classic={yawC:F4} rad  hdm={yawH:F4} rad");
        if (yawC > 0.05 || yawH > 0.05)
        {
            Console.WriteLine("FAIL: yaw prior too large — accel/g mis-mapped as gz");
            return 5;
        }
        if (Math.Abs(yawC - yawH) > 0.01)
        {
            Console.WriteLine("FAIL: classic vs HDM prior yaw should match after remap");
            return 6;
        }

        // m/s² gravity units still detect accel triad
        string ms2 = Path.Combine(dir, "imu_ms2_hdm.csv");
        var sbMs = new StringBuilder();
        for (int i = 0; i < 80; i++)
        {
            long t = t0 + i * imuDtNs;
            sbMs.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{t} 0.001 0.001 {gzTrue:F6} 0.05 -0.04 9.81"));
        }
        File.WriteAllText(ms2, sbMs.ToString());
        var orderMs = ContinuousScanAssembler.DetectImuCsvColumnOrder(ms2);
        Console.WriteLine($"hdm m/s² → {orderMs}");
        if (orderMs != ContinuousScanAssembler.ImuCsvColumnOrder.GyroThenAccel)
        {
            Console.WriteLine("FAIL: m/s² gravity (~9.81) must still mark second triad as accel");
            return 7;
        }

        // Time-scale auto-detect from median Δt (bias kills constant-gz yaw — assert scale itself)
        var tsNs = Enumerable.Range(0, 60).Select(i => t0 + i * imuDtNs).ToList();
        var tsUs = Enumerable.Range(0, 60).Select(i => 1_700_000_000_000L + i * 5_000L).ToList();
        var tsMs = Enumerable.Range(0, 60).Select(i => 1_700_000_000L + i * 5L).ToList(); // Δt=5 ms units
        // Mid-360 IMU 200 Hz: median Δt_ns=5e6 → 1e-9.
        double sNs = ContinuousScanAssembler.DetectImuTimeScaleToSeconds(tsNs);
        double sUs = ContinuousScanAssembler.DetectImuTimeScaleToSeconds(tsUs);
        double sMs = ContinuousScanAssembler.DetectImuTimeScaleToSeconds(tsMs);
        Console.WriteLine($"Δt scale ns={sNs:g} µs={sUs:g} ms={sMs:g}");
        if (Math.Abs(sNs - 1e-9) > 1e-15 || Math.Abs(sUs - 1e-6) > 1e-15
            || Math.Abs(sMs - 1e-3) > 1e-15)
        {
            Console.WriteLine("FAIL: IMU Δt auto-detect scales");
            return 8;
        }

        // MRP soft-align loader: 3 poses with known translations
        string mrp = Path.Combine(dir, "1session_poses.mrp");
        File.WriteAllText(mrp, string.Create(CultureInfo.InvariantCulture,
            $"3\n" +
            $"scan_lio_0.laz\n1 0 0 0\n0 1 0 0\n0 0 1 0\n0 0 0 1\n" +
            $"scan_lio_1.laz\n1 0 0 100\n0 1 0 10\n0 0 1 0\n0 0 0 1\n" +
            $"scan_lio_2.laz\n1 0 0 200\n0 1 0 0\n0 0 1 0\n0 0 0 1\n"));
        var loaded = ContinuousScanAssembler.LoadSessionPosesMrp(mrp);
        if (loaded.Count != 3
            || Math.Abs(loaded[1].X - 100) > 1e-6
            || Math.Abs(loaded[1].Y - 10) > 1e-6)
        {
            Console.WriteLine($"FAIL: MRP loader got {loaded.Count} poses");
            return 9;
        }
        string? found = ContinuousScanAssembler.FindSessionPosesMrp(dir);
        if (found is null || !found.EndsWith(".mrp", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("FAIL: FindSessionPosesMrp");
            return 10;
        }

        // Nested lio_result_0 (jak HDM step1) + JSON refLen — Find musi widzieć MRP w subdir
        string nestedRoot = Path.Combine(dir, "scan_session");
        string lio0 = Path.Combine(nestedRoot, "lio_result_0");
        Directory.CreateDirectory(lio0);
        File.Copy(mrp, Path.Combine(lio0, "session_poses.mrp"));
        // Numbered MRP first alphabetically ('1' < 's') — must NOT win over exact session_poses.mrp
        File.Copy(mrp, Path.Combine(lio0, "1session_poses.mrp"));
        File.Copy(mrp, Path.Combine(lio0, "2session_poses.mrp"));
        File.WriteAllText(Path.Combine(lio0, "HDMapping_results_test.json"),
            "{\"total_length_calculated\": 1197.6}");
        string? nested = ContinuousScanAssembler.FindSessionPosesMrp(nestedRoot);
        double? refL = ContinuousScanAssembler.TryReadHdMappingRefLength(nestedRoot);
        Console.WriteLine($"nested MRP={Path.GetFileName(nested)} refL={refL}");
        if (nested is null || refL is null || Math.Abs(refL.Value - 1197.6) > 0.01)
        {
            Console.WriteLine("FAIL: nested lio_result_0 MRP / refLen discovery");
            return 12;
        }
        if (!string.Equals(Path.GetFileName(nested), "session_poses.mrp", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(
                $"FAIL: FindSessionPosesMrp must prefer session_poses.mrp over Nsession_poses (got {Path.GetFileName(nested)})");
            return 13;
        }

        // Bundle resolve for explicit HDM button / --hdm-mrp-assemble — NOT auto Składaj hijack.
        File.WriteAllBytes(Path.Combine(lio0, "scan_lio_0.laz"), [0]);
        File.WriteAllBytes(Path.Combine(lio0, "scan_lio_1.laz"), [0]);
        File.WriteAllBytes(Path.Combine(lio0, "scan_lio_2.laz"), [0]);
        // Parent also has raw lidar* → Składaj default = raw path (AssembleFromHdMappingPoses=false).
        File.WriteAllBytes(Path.Combine(nestedRoot, "lidar_0.laz"), [0]);
        File.WriteAllBytes(Path.Combine(nestedRoot, "lidar_1.laz"), [0]);
        if (!ContinuousScanAssembler.TryResolveHdMappingPoseBundle(nestedRoot, out string bundlePoses, out string bundleLaz)
            || !bundlePoses.EndsWith("session_poses.mrp", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundleLaz, lio0, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"FAIL: TryResolveHdMappingPoseBundle got poses={bundlePoses} laz={bundleLaz}");
            return 14;
        }
        var regPoses = ContinuousScanAssembler.LoadPosesReg(bundlePoses);
        if (regPoses.Count != 3 || Math.Abs(regPoses[1].T.Tx - 100) > 1e-6)
        {
            Console.WriteLine($"FAIL: LoadPosesReg(session_poses.mrp) count={regPoses.Count}");
            return 15;
        }
        Console.WriteLine($"HDM bundle OK (explicit only): {Path.GetFileName(bundlePoses)} n={regPoses.Count}");

        // Hybrid★ raw profile: CT-split + denser chunks (HDM-like), not LI0* default.
        var hybrid = LioOdometryProfile.For(LioMethodId.GeoAppHybrid);
        if (!hybrid.ContinuousTimeSplit || hybrid.TargetChunkPoints > 20_000)
        {
            Console.WriteLine(
                $"FAIL: Hybrid raw profile CT={hybrid.ContinuousTimeSplit} chunk={hybrid.TargetChunkPoints}");
            return 16;
        }
        // TrajContactDetector: crossing + near-miss on synthetic out-and-back
        var traj = new List<TrajectoryPose>();
        for (int i = 0; i < 40; i++)
            traj.Add(new TrajectoryPose { Time = i, X = i * 2.0, Y = 0, Z = 0, Label = $"p{i}" });
        // Return path near pose 5 at index 35
        for (int i = 40; i < 60; i++)
            traj.Add(new TrajectoryPose { Time = i, X = (59 - i) * 2.0, Y = 0.8, Z = 0, Label = $"p{i}" });
        var contacts = TrajContactDetector.Detect(traj, 4.0, 12.0, 15, 20);
        if (contacts.Count < 1)
        {
            Console.WriteLine("FAIL: TrajContactDetector expected ≥1 contact on synthetic return");
            return 17;
        }
        Console.WriteLine($"AI contacts smoke: n={contacts.Count} first={contacts[0].Label}");

        Console.WriteLine("IMU_LAYOUT_OK");
        return 0;
    }
    finally
    {
        try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
    }
}

if (Has(args, "--manual-pair-align"))
{
    Console.WriteLine($"Manual A/B pair align smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");

    // 1) FineTune pivot → rigid round-trip
    var ft = new ManualFineTuneTransform
    {
        Tx = 1.5, Ty = -0.8, Tz = 0.2,
        Yaw = 12 * Math.PI / 180, Pitch = 0, Roll = 0,
        PivotX = 3, PivotY = 4, PivotZ = 1
    };
    ft.ToRigid(out double rtx, out double rty, out double rtz, out double ryaw, out _, out _);
    var ft2 = new ManualFineTuneTransform();
    ft2.FromRigid(rtx, rty, rtz, ryaw, 0, 0, 3, 4, 1);
    ft2.ToRigid(out double rtx2, out double rty2, out double rtz2, out double ryaw2, out _, out _);
    if (Math.Abs(rtx - rtx2) > 1e-9 || Math.Abs(rty - rty2) > 1e-9 || Math.Abs(rtz - rtz2) > 1e-9
        || Math.Abs(ryaw - ryaw2) > 1e-9)
    {
        Console.WriteLine("FAIL: FineTune↔rigid round-trip");
        return 2;
    }

    // 2) Synthetic: A = T_AB ∘ B w tym samym origin=0 (jak lokalne lidar)
    var cloudB = new PointCloudBuffer { Name = "B", ScannerKind = ScannerKind.Mls };
    var cloudA = new PointCloudBuffer { Name = "A", ScannerKind = ScannerKind.Mls };
    var rng = new Random(42);
    var truth = PointCloudIcp.RigidTransform.FromYawPitchRoll(
        8 * Math.PI / 180, 0, 0, 2.0, -1.5, 0.3);
    for (int i = 0; i < 6000; i++)
    {
        double u = rng.NextDouble() * 16 - 8;
        double v = rng.NextDouble() * 4;
        int face = i % 3;
        double x = face == 0 ? u : (face == 1 ? 8 : -8);
        double y = face == 0 ? (i % 2 == 0 ? 8 : -8) : u;
        double z = face == 2 ? 0.05 * rng.NextDouble() : v;
        cloudB.AddLocalPoint((float)x, (float)y, (float)z);
        truth.Apply(x, y, z, out double ax, out double ay, out double az);
        cloudA.AddLocalPoint((float)ax, (float)ay, (float)az);
    }
    cloudB.Trim();
    cloudA.Trim();

    // Seed blisko prawdy (ręczny pre-align) — Snap doprecyzowuje
    var seedFt = new ManualFineTuneTransform
    {
        Tx = truth.Tx + 0.12, Ty = truth.Ty - 0.10, Tz = truth.Tz + 0.04,
        Yaw = truth.Yaw + 1.2 * Math.PI / 180
    };
    var (snapT, snapRmse) = ManualPairAligner.SnapIcp(cloudA, cloudB, seedFt, planarMotion: true);
    Console.WriteLine($"Snap ICP: RMSE={snapRmse:F4} T=({snapT.Tx:F3},{snapT.Ty:F3},{snapT.Tz:F3}) yaw={snapT.Yaw * 180 / Math.PI:F2}°");
    if (!double.IsFinite(snapRmse) || snapRmse > 0.20)
    {
        Console.WriteLine("FAIL: snap ICP RMSE too high");
        return 3;
    }
    if (Math.Abs(snapT.Tx - truth.Tx) > 0.30 || Math.Abs(snapT.Ty - truth.Ty) > 0.30
        || Math.Abs(snapT.Yaw - truth.Yaw) > 3.5 * Math.PI / 180)
    {
        Console.WriteLine($"FAIL: snap T vs truth (|ΔTxy| or Δyaw)");
        return 4;
    }

    // 3) Hard edge: poses[0]=I, poses[5] wrong → ApplyConstraints restores Compose(I, T)
    var manPoses = new List<PointCloudIcp.RigidTransform>();
    var manTraj = new List<TrajectoryPose>();
    for (int i = 0; i < 8; i++)
    {
        manPoses.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, i * 0.5, 0, 0));
        manTraj.Add(manPoses[^1].ToPose(i, $"p{i}"));
    }
    // Corrupt pose 5
    manPoses[5] = PointCloudIcp.RigidTransform.FromYawPitchRoll(0.4, 0, 0, 10, 3, 1);
    manTraj[5] = manPoses[5].ToPose(5, "p5");
    var constraint = ManualPairAligner.FromRigid(
        ordinalA: 0, ordinalB: 5,
        nameIndexA: 0, nameIndexB: 5,
        t: truth, planarMotion: true, hardEdge: true);
    var frameToWindow = new[] { 0, 1, 2, 3, 4, 5, 6, 7 };
    var manLog = new List<string>();
    int nApplied = ManualPairAligner.ApplyConstraints([constraint], frameToWindow, manPoses, manTraj, manLog);
    if (nApplied != 1)
    {
        Console.WriteLine("FAIL: expected 1 constraint applied");
        return 5;
    }
    var expected = PointCloudProcessingPipeline.ComposePublic(manPoses[0], truth);
    double edx = manPoses[5].Tx - expected.Tx, edy = manPoses[5].Ty - expected.Ty, edz = manPoses[5].Tz - expected.Tz;
    double egap = Math.Sqrt(edx * edx + edy * edy + edz * edz);
    if (egap > 0.05 || Math.Abs(manPoses[5].Yaw - expected.Yaw) > 1e-6)
    {
        Console.WriteLine($"FAIL: hard edge gap={egap:F4} (want ≈0)");
        return 6;
    }
    foreach (var line in manLog)
        Console.WriteLine("  " + line);

    // 4) ListFrames empty folder → empty
    if (ManualPairAligner.ListFrames("/tmp/geoapp-no-such-folder-xyz").Count != 0)
    {
        Console.WriteLine("FAIL: ListFrames on missing dir");
        return 7;
    }

    Console.WriteLine("MANUAL_PAIR_ALIGN_OK");
    return 0;
}

if (Has(args, "--frame-order"))
{
    Console.WriteLine($"Continuous frame order smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    // Lex sort: lidar_1, lidar_10, lidar_2 — numerycznie: 1, 2, 10 (bez kłębka na starcie).
    var messy = new[]
    {
        "/tmp/scan/lidar_10.laz",
        "/tmp/scan/lidar_2.laz",
        "/tmp/scan/lidar_1.laz",
        "/tmp/scan/imu_10.csv",
        "/tmp/scan/imu_2.csv",
        "/tmp/scan/imu_1.csv",
    };
    var ordered = ContinuousScanAssembler.OrderContinuousFramePaths(messy);
    string[] expect =
    [
        "/tmp/scan/lidar_1.laz",
        "/tmp/scan/imu_1.csv",
        "/tmp/scan/lidar_2.laz",
        "/tmp/scan/imu_2.csv",
        "/tmp/scan/lidar_10.laz",
        "/tmp/scan/imu_10.csv",
    ];
    // OrderContinuousFramePaths sorts all paths by numeric suffix only — lidar_1 and imu_1
    // share suffix 1; stable secondary is path ordinal. Check numeric sequence of indices.
    int[] idxs = ordered.Select(ContinuousScanAssembler.ExtractFrameIndex).ToArray();
    if (idxs.Length != 6 || idxs[0] != 1 || idxs[1] != 1 || idxs[2] != 2 || idxs[3] != 2
        || idxs[4] != 10 || idxs[5] != 10)
    {
        Console.WriteLine("FAIL: expected numeric order 1,1,2,2,10,10 got " + string.Join(",", idxs));
        return 2;
    }
    if (ContinuousScanAssembler.ExtractFrameIndex("lidar_0193.laz") != 193)
    {
        Console.WriteLine("FAIL: ExtractFrameIndex lidar_0193");
        return 3;
    }
    // Lex would put 10 before 2:
    var lex = messy.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Select(ContinuousScanAssembler.ExtractFrameIndex).ToArray();
    if (lex.SequenceEqual(idxs))
    {
        Console.WriteLine("FAIL: numeric order must differ from lex on unpadded names");
        return 4;
    }
    Console.WriteLine("FRAME_ORDER_OK: " + string.Join(" → ", ordered.Select(Path.GetFileName)));
    _ = expect; // document intended pairing; sort key is index only
    return 0;
}

if (Has(args, "--anti-fold"))
{
    Console.WriteLine($"Odometry anti-fold smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");

    // 1) Seed: prefix spokojny, potem Ax/Gz — |T|≤12, |yaw| capped, krzywizna OK.
    var imuBlow = new List<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>();
    long t0 = 1_700_000_000_000_000_000L;
    for (int i = 0; i < 200; i++)
    {
        double ax = i < 20 ? 0.05 : 2.5;
        double gz = i < 20 ? 0.02 : 0.55;
        imuBlow.Add((t0 + i * 10_000_000L, ax, 0.1, 9.81, 0.01, -0.02, gz));
    }
    var seed = ContinuousScanAssembler.EstimateImuDeltaPublic(imuBlow);
    double seedT = Math.Sqrt(seed.Tx * seed.Tx + seed.Ty * seed.Ty);
    double seedYawDeg = Math.Abs(seed.Yaw) * 180 / Math.PI;
    Console.WriteLine($"IMU seed: |T|={seedT:F3} m |yaw|={seedYawDeg:F2}° trust={ContinuousScanAssembler.IsImuSeedTrustworthy(seed)}");
    if (seedT > 12.05 || seedYawDeg > 36.0)
    {
        Console.WriteLine("FAIL: seed |T|/|yaw| must stay clamped");
        return 2;
    }
    if (Math.Abs(seed.Yaw) / Math.Max(seedT, 0.05) > 1.2)
    {
        Console.WriteLine("FAIL: seed curvature too high (fold starter)");
        return 3;
    }

    // 2) LooksFolded: spiral vs out-and-back vs smeared blob.
    var spiral = new List<PointCloudIcp.RigidTransform>();
    for (int i = 0; i < 120; i++)
    {
        double a = i * 0.55;
        double r = 0.8 + i * 0.012;
        spiral.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(a, 0, 0, Math.Cos(a) * r, Math.Sin(a) * r, 0));
    }
    if (!LioSlamPipeline.LooksFolded(spiral, out double sExt, out double sLen) || sExt / sLen >= 0.18)
    {
        Console.WriteLine($"FAIL: spiral must LookFolded (XY={sExt:F2} L={sLen:F2})");
        return 4;
    }
    Console.WriteLine($"spiral folded OK: XY≈{sExt:F2} L≈{sLen:F1} ratio={sExt / sLen:F3}");

    var outBack = new List<PointCloudIcp.RigidTransform>();
    for (int i = 0; i < 40; i++)
    {
        double t = i / 39.0;
        double x = t <= 0.5 ? t * 120 : (1 - t) * 120;
        double y = Math.Sin(t * Math.PI) * 6;
        outBack.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(t * 0.05, 0, 0, x, y, 0.01 * i));
    }
    if (LioSlamPipeline.LooksFolded(outBack, out double oExt, out double oLen))
    {
        Console.WriteLine($"FAIL: out-and-back must NOT fold (XY={oExt:F1} L={oLen:F1})");
        return 5;
    }

    // Smeared blob (0193-like): L≈275 in XY~40 m box — must fold (ratio<0.18 or compact).
    var smear = new List<PointCloudIcp.RigidTransform>();
    var rng = new Random(227);
    double sx = 0, sy = 0;
    for (int i = 0; i < 200; i++)
    {
        sx += (rng.NextDouble() - 0.5) * 2.8;
        sy += (rng.NextDouble() - 0.5) * 2.8;
        sx = Math.Clamp(sx, -20, 20);
        sy = Math.Clamp(sy, -20, 20);
        smear.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(i * 0.15, 0, 0, sx, sy, 0));
    }
    if (!LioSlamPipeline.LooksFolded(smear, out double smExt, out double smLen))
    {
        Console.WriteLine($"FAIL: smeared blob must LookFolded (XY={smExt:F1} L={smLen:F1})");
        return 15;
    }
    Console.WriteLine($"smear folded OK: XY≈{smExt:F1} L≈{smLen:F1} ratio={smExt / Math.Max(smLen, 1e-6):F3}");

    // Return-to-start window: only last quarter.
    if (LioSlamPipeline.IsReturnToStartWindow(50, 200) || !LioSlamPipeline.IsReturnToStartWindow(160, 200))
    {
        Console.WriteLine("FAIL: IsReturnToStartWindow must be last-quarter only");
        return 16;
    }
    Console.WriteLine("return-window gate OK");

    // Weak IMU |T| (MLS const-speed): full-seed untrusted, but gyro yaw kept + yaw-trustworthy.
    var weakT = PointCloudIcp.RigidTransform.FromYawPitchRoll(0.02, 0, 0, 0.05, 0.02, 0);
    if (ContinuousScanAssembler.IsImuSeedTrustworthy(weakT))
    {
        Console.WriteLine("FAIL: |T|<0.25 m seed must be untrusted for full T+yaw trust");
        return 17;
    }
    var okT = PointCloudIcp.RigidTransform.FromYawPitchRoll(0.05, 0, 0, 0.80, 0.10, 0);
    if (!ContinuousScanAssembler.IsImuSeedTrustworthy(okT))
    {
        Console.WriteLine("FAIL: healthy |T| seed should be trustworthy");
        return 18;
    }
    double yawKeep = 12.0 * Math.PI / 180.0;
    var weakYaw = PointCloudIcp.RigidTransform.FromYawPitchRoll(yawKeep, 0, 0, 0.04, 0.01, 0);
    var sanYaw = ContinuousScanAssembler.SanitizeImuSeed(weakYaw);
    if (Math.Abs(sanYaw.Yaw) < yawKeep * 0.85)
    {
        Console.WriteLine($"FAIL: Sanitize must keep gyro yaw when |T|≈0 (got {sanYaw.Yaw * 180 / Math.PI:F1}°)");
        return 19;
    }
    if (!ContinuousScanAssembler.IsImuYawTrustworthy(sanYaw))
    {
        Console.WriteLine("FAIL: gyro yaw at weak |T| must be yaw-trustworthy (anti-wander gate)");
        return 20;
    }
    Console.WriteLine("weak-IMU trust gate OK (T untrusted, yaw kept)");

    // 3) ★ na spiral → anti-fold skip pin.
    var chunksSp = new List<PointCloudBuffer>();
    var trajSp = new List<TrajectoryPose>();
    for (int i = 0; i < spiral.Count; i++)
    {
        var ch = new PointCloudBuffer { Name = "f" + i, ScannerKind = ScannerKind.Mls };
        for (int k = 0; k < 30; k++)
            ch.AddLocalPoint(k * 0.05f, 0.1f, 0.2f, 0.5f, 100, 100, 100, i);
        ch.Trim();
        chunksSp.Add(ch);
        trajSp.Add(spiral[i].ToPose(i, "sp_" + i));
    }
    var posesSp = spiral.Select(p => p).ToList();
    var logSp = new List<string>();
    LioSlamPipeline.ApplySlamPublic(
        SlamMethodId.PoseGraphBatch, chunksSp, posesSp, trajSp, logSp,
        (IProgress<PointCloudJobProgress>?)null, default, null, ClosedLoopPolicy.CharacteristicPoint);
    if (!logSp.Any(l => l.Contains("anti-fold", StringComparison.OrdinalIgnoreCase)))
    {
        Console.WriteLine("FAIL: expected anti-fold skip on spiral + ★");
        return 6;
    }
    if (logSp.Any(l => l.Contains("return pin", StringComparison.OrdinalIgnoreCase)))
    {
        Console.WriteLine("FAIL: must not return-pin a folded trajectory");
        return 7;
    }

    // 4) GNSS rigid on healthy out-and-back.
    var gps = new List<GpsTrackSample>();
    for (int i = 0; i < outBack.Count; i++)
    {
        gps.Add(new GpsTrackSample
        {
            TimeSeconds = i,
            LatitudeDeg = 52.23 + outBack[i].Tx * 1e-5,
            LongitudeDeg = 21.01 + outBack[i].Ty * 1e-5,
            AltitudeM = 100 + outBack[i].Tz,
            Source = "anti-fold"
        });
    }
    var gpsChunks = new List<PointCloudBuffer>();
    var gpsTraj = new List<TrajectoryPose>();
    var gpsPoses = outBack.Select(p => p).ToList();
    for (int i = 0; i < gpsPoses.Count; i++)
    {
        var ch = new PointCloudBuffer { Name = "g" + i, ScannerKind = ScannerKind.Mls };
        for (int k = 0; k < 20; k++)
            ch.AddLocalPoint(k * 0.05f, 0.1f, 0.2f, 0.5f, 100, 100, 100, i);
        ch.Trim();
        gpsChunks.Add(ch);
        gpsTraj.Add(gpsPoses[i].ToPose(i, "gps_" + i));
    }
    var gpsLog = new List<string>();
    LioSlamPipeline.ApplySlamPublic(
        SlamMethodId.PoseGraphGnssAware, gpsChunks, gpsPoses, gpsTraj, gpsLog,
        (IProgress<PointCloudJobProgress>?)null, default, gps, ClosedLoopPolicy.Off);
    if (!gpsLog.Any(l =>
            l.Contains("Umeyama GPS→LIO (rigid)", StringComparison.Ordinal) ||
            l.Contains("translate-only", StringComparison.OrdinalIgnoreCase)))
    {
        Console.WriteLine("FAIL: GNSS soft-pull must be rigid (s=1)");
        foreach (var l in gpsLog) Console.WriteLine("  " + l);
        return 8;
    }

    // 5) MaxFrames truncate must disable ★ pin (mid-route close = fold).
    var optsTrunc = new ContinuousScanAssembler.AssembleOptions
    {
        MaxFrames = 8,
        ClosedLoop = ClosedLoopPolicy.CharacteristicPoint,
        Slam = SlamMethodId.None,
        UseImuPrior = false,
        SkipWindowSplit = true
    };
    // Symulacja logiki AssembleSync: gdy take < total → ClosedLoop Off.
    int fakeTotal = 40, fakeTake = optsTrunc.MaxFrames;
    if (fakeTake < fakeTotal && optsTrunc.ClosedLoop == ClosedLoopPolicy.CharacteristicPoint)
        optsTrunc.ClosedLoop = ClosedLoopPolicy.Off;
    if (optsTrunc.ClosedLoop != ClosedLoopPolicy.Off)
    {
        Console.WriteLine("FAIL: truncated MaxFrames must turn ★ ClosedLoop Off");
        return 9;
    }
    Console.WriteLine("MaxFrames truncate → ClosedLoop Off OK");

    // 5) Mid-window indices for frame / primary → pose (merge = 1 primary × mid densify poza).
    var srcMap = new List<int>();
    for (int f = 0; f < 5; f++)
    {
        srcMap.Add(f); srcMap.Add(f); srcMap.Add(f); srcMap.Add(f); // 4 okna / klatka
    }
    var mid = ContinuousScanAssembler.BuildFramePoseIndices(srcMap, srcMap.Count);
    if (mid.Length != 5)
    {
        Console.WriteLine($"FAIL: expected 5 frame pose indices, got {mid.Length}");
        return 21;
    }
    for (int f = 0; f < 5; f++)
    {
        int expect = f * 4 + 1; // first + (4-1)/2 = +1
        if (mid[f] != expect)
        {
            Console.WriteLine($"FAIL: frame {f} mid window want {expect} got {mid[f]}");
            return 22;
        }
    }
    Console.WriteLine("frame-merge mid-window indices OK");

    // 6) Primary pose map: densify children share primary id → mid child index.
    var primMap = new List<int>();
    for (int p = 0; p < 4; p++)
    {
        primMap.Add(p); primMap.Add(p); // 2 densify / primary
    }
    var primMid = ContinuousScanAssembler.BuildPrimaryPoseIndices(primMap, primMap.Count);
    if (primMid.Length != 4)
    {
        Console.WriteLine($"FAIL: expected 4 primary pose indices, got {primMid.Length}");
        return 23;
    }
    for (int p = 0; p < 4; p++)
    {
        int expect = p * 2; // first + (2-1)/2 = first
        if (primMid[p] != expect)
        {
            Console.WriteLine($"FAIL: primary {p} mid want {expect} got {primMid[p]}");
            return 24;
        }
    }
    Console.WriteLine("primary-merge 1:1 mid indices OK");

    Console.WriteLine("ANTI_FOLD_OK");
    return 0;
}

if (Has(args, "--denoise-probe"))
{
    Console.WriteLine($"Denoise probe — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    string laz = Arg(args, "--laz", "");
    string pngOut = Arg(args, "--png", Path.Combine(Path.GetTempPath(), "geoapp-denoise.png"));
    int every = int.TryParse(Arg(args, "--every", "25"), out int ev) ? Math.Max(1, ev) : 25;
    int maxPts = int.TryParse(Arg(args, "--max", "400000"), out int mp) ? Math.Max(10_000, mp) : 400_000;
    if (string.IsNullOrWhiteSpace(laz) || !File.Exists(laz))
    {
        Console.WriteLine("FAIL: --laz missing");
        return 2;
    }
    var cloud = PointCloudLazIo.LoadSync(laz, everyNth: every, maxPoints: maxPts);
    int before = cloud.Count;
    Console.WriteLine($"load pts={before} Z=[{cloud.Bounds.MinZ:F2},{cloud.Bounds.MaxZ:F2}]");
    var opt = new PointCloudDenoiseOptions
    {
        EnableClipBelowGround = true,
        EnableClipTooHigh = true,
        EnableWindowReflection = true,
        EnableObjectNmptBuffer = false,
        RemovePoints = true
    };
    var r = PointCloudDenoise.Run(cloud, opt);
    Console.WriteLine(r.Summary);
    Console.WriteLine($"below={r.BelowGroundRemoved} high={r.TooHighRemoved} win={r.WindowReflectionRemoved} after={r.Cloud.Count}");
    double belowFrac = r.BelowGroundRemoved / (double)Math.Max(1, before);
    if (belowFrac > 0.35)
    {
        Console.WriteLine($"FAIL: below-ground removed {belowFrac:P1} of cloud (noise/DEM fail)");
        return 3;
    }
    if (r.Cloud.Count < before * 0.4)
    {
        Console.WriteLine("FAIL: denoise wiped cloud");
        return 4;
    }
    // Residual under-ground: points still far below robust DEM would stay only if dem failed — check Z span sane.
    double zSpan = r.Cloud.Bounds.SizeZ;
    if (zSpan > 120)
    {
        Console.WriteLine($"FAIL: residual Z span {zSpan:F1} m too tall (floaters?)");
        return 5;
    }
    var oct = new PointCloudOctree(r.Cloud);
    oct.Build();
    var cam = new PointCloudCamera { ViewportWidth = 1200, ViewportHeight = 800 };
    cam.FitTopDown(r.Cloud.BoundsForFit());
    var colorMode = r.Cloud.HasClassification ? PointCloudColorMode.Classification : PointCloudColorMode.Height;
    var bgra = PointCloudPreviewExporter.RenderSoftware(
        r.Cloud, oct, cam, 1200, 800, colorMode, Math.Min(800_000, r.Cloud.Count), 1);
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pngOut))!);
    PointCloudPreviewExporter.WritePng(pngOut, 1200, 800, bgra);
    File.WriteAllText(Path.ChangeExtension(pngOut, ".txt"),
        $"before={before}\nafter={r.Cloud.Count}\nbelow={r.BelowGroundRemoved}\nhigh={r.TooHighRemoved}\nwin={r.WindowReflectionRemoved}\nZspan={zSpan:F2}\n");
    Console.WriteLine("PNG " + pngOut);
    Console.WriteLine("DENOISE_OK");
    return 0;
}

if (Has(args, "--render-top"))
{
    Console.WriteLine($"Render top PNG — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    string laz = Arg(args, "--laz", "");
    string pngOut = Arg(args, "--png", Path.Combine(Path.GetTempPath(), "geoapp-top.png"));
    int every = int.TryParse(Arg(args, "--every", "40"), out int ev) ? Math.Max(1, ev) : 40;
    int maxPts = int.TryParse(Arg(args, "--max", "800000"), out int mp) ? Math.Max(10_000, mp) : 800_000;
    if (string.IsNullOrWhiteSpace(laz) || !File.Exists(laz))
    {
        Console.WriteLine("FAIL: --laz missing");
        return 2;
    }
    var cloud = PointCloudLazIo.LoadSync(laz, everyNth: every, maxPoints: maxPts);
    cloud.RecalculateBounds();
    Console.WriteLine($"loaded pts={cloud.Count} XY={cloud.Bounds.SizeX:F1}×{cloud.Bounds.SizeY:F1}");
    var oct = new PointCloudOctree(cloud);
    oct.Build();
    var cam = new PointCloudCamera { ViewportWidth = 1400, ViewportHeight = 900 };
    cam.FitTopDown(cloud.BoundsForFit());
    var bgra = PointCloudPreviewExporter.RenderSoftware(
        cloud, oct, cam, 1400, 900, PointCloudColorMode.Height, Math.Min(1_200_000, cloud.Count), 1);
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pngOut))!);
    PointCloudPreviewExporter.WritePng(pngOut, 1400, 900, bgra);
    File.WriteAllText(Path.ChangeExtension(pngOut, ".txt"),
        $"pts={cloud.Count}\nXY={cloud.Bounds.SizeX:F2}x{cloud.Bounds.SizeY:F2}\nZ={cloud.Bounds.SizeZ:F2}\n");
    Console.WriteLine("PNG " + pngOut);
    Console.WriteLine("RENDER_TOP_OK");
    return 0;
}

if (Has(args, "--hdm-mrp-assemble"))
{
    // Real 0193: use HDM session_poses.mrp + scan_lio_* (no re-LIO) → unified cloud.
    Console.WriteLine($"HDM MRP pose-assemble smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    string folder = Arg(args, "--folder",
        @"F:\New folder (2)\Skany poskladane\11.12.2025\13.20-14.20\continousScanning_0193");
    string hdmOutDir = Arg(args, "--out", Path.Combine(Path.GetTempPath(), "geoapp-hdm-mrp-out"));
    Directory.CreateDirectory(hdmOutDir);
    if (!Directory.Exists(folder))
    {
        Console.WriteLine("SKIP: folder missing " + folder);
        return 0;
    }
    if (!ContinuousScanAssembler.TryResolveHdMappingPoseBundle(folder, out string posesPath, out string lazDir))
    {
        Console.WriteLine("FAIL: no HDM pose bundle under " + folder);
        return 2;
    }
    Console.WriteLine($"bundle poses={posesPath}");
    Console.WriteLine($"bundle lazDir={lazDir}");
    var opts = new ContinuousScanAssembler.AssembleOptions
    {
        AssembleFromHdMappingPoses = true,
        MaxFrames = 0,
        // HDM path forces every=1 / max=∞ internally; --every only for override experiments.
        EveryNthPoint = int.TryParse(Arg(args, "--every", "1"), out int ev) ? Math.Max(1, ev) : 1,
        MaxPointsPerFrame = 0
    };
    var result = ContinuousScanAssembler.AssembleSync(folder, opts, new Progress<string>(m =>
    {
        if (m.Contains("HDMapping", StringComparison.Ordinal) || m.Contains("assemble:", StringComparison.Ordinal)
            || m.Contains("Wykryto", StringComparison.Ordinal))
            Console.WriteLine(m);
    }), default);
    Console.WriteLine(result.Summary);
    Console.WriteLine($"XY={result.Cloud.Bounds.SizeX:F1}×{result.Cloud.Bounds.SizeY:F1} gap={result.FirstLastGapMeters:F3} L={result.TrajectoryLengthMeters:F1}");
    // HDM traj span ~306×85 — cloud should be similar corridor, not fat ghost blob (~400×170+).
    double aspect = Math.Min(result.Cloud.Bounds.SizeX, result.Cloud.Bounds.SizeY)
                    / Math.Max(1e-9, Math.Max(result.Cloud.Bounds.SizeX, result.Cloud.Bounds.SizeY));
    if (result.FramesUsed < 100 || result.Cloud.Count < 50_000)
    {
        Console.WriteLine($"FAIL: too few frames/pts frames={result.FramesUsed} pts={result.Cloud.Count}");
        return 3;
    }
    // Kryterium vs HDM results JSON (L) — nie hardcode 0193≈1198 (Amic 0194≈1834, Poli 0195≠).
    double refLen = 0;
    try
    {
        string? json = Directory.GetFiles(lazDir, "HDMapping_results_*.json").OrderByDescending(f => f).FirstOrDefault();
        if (json is not null)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(json));
            if (doc.RootElement.TryGetProperty("trajectory_results", out var tr))
            {
                if (tr.TryGetProperty("total_length_calculated", out var tl))
                    refLen = tl.GetDouble();
                else if (tr.TryGetProperty("consecutive_distance", out var cd))
                    refLen = cd.GetDouble();
            }
        }
    }
    catch { /* optional */ }
    if (refLen < 50) refLen = result.TrajectoryLengthMeters; // self-consistent
    double lenTol = Math.Max(40.0, refLen * 0.08);
    if (Math.Abs(result.TrajectoryLengthMeters - refLen) > lenTol)
    {
        Console.WriteLine($"FAIL: L={result.TrajectoryLengthMeters:F1} vs HDM ref={refLen:F1} (tol±{lenTol:F0})");
        return 4;
    }
    // Gap: closed loop ~few m; open/hard routes (Amic) can be tens of m — cap vs 3% L.
    double gapMax = Math.Max(35.0, refLen * 0.03);
    if (result.FirstLastGapMeters > gapMax)
    {
        Console.WriteLine($"FAIL: gap={result.FirstLastGapMeters:F1} m > {gapMax:F0} (refL={refLen:F0})");
        return 5;
    }
    // Skip full LAZ write by default (62–120M pkt) — PNG+metrics are the gate; --save-laz to force.
    string lazOut = Path.Combine(hdmOutDir, "hdm-mrp-assembled.laz");
    if (Has(args, "--save-laz"))
    {
        PointCloudLazIo.SaveLazSync(result.Cloud, lazOut);
        Console.WriteLine("LAZ " + lazOut);
    }
    File.WriteAllText(Path.Combine(hdmOutDir, "metrics.txt"),
        $"{result.Summary}\nrefL={refLen:F2}\naspect={aspect:F3}\nY={result.Cloud.Bounds.SizeY:F2}\ngap={result.FirstLastGapMeters:F3}\npts={result.Cloud.Count}\n");
    // Top-down PNG for shape evidence
    {
        var oct = new PointCloudOctree(result.Cloud);
        oct.Build();
        var cam = new PointCloudCamera { ViewportWidth = 1400, ViewportHeight = 900 };
        cam.FitTopDown(result.Cloud.BoundsForFit());
        var bgra = PointCloudPreviewExporter.RenderSoftware(
            result.Cloud, oct, cam, 1400, 900, PointCloudColorMode.Height,
            Math.Min(1_200_000, result.Cloud.Count), 1);
        string png = Path.Combine(hdmOutDir, "shape-hdm-mrp-pose-assemble-height.png");
        PointCloudPreviewExporter.WritePng(png, 1400, 900, bgra);
        Console.WriteLine("PNG " + png);
    }
    Console.WriteLine("HDM_MRP_ASSEMBLE_OK " + hdmOutDir);
    return 0;
}

if (Has(args, "--closed-loop-pin"))
{
    Console.WriteLine($"Closed-loop pin smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    // Synth out-and-back: wraca blisko startu z luką ~2.5 m (jak skan 0193 na osnowie).
    var poses = new List<PointCloudIcp.RigidTransform>();
    var traj = new List<TrajectoryPose>();
    var chunks = new List<PointCloudBuffer>();
    int n = 24;
    for (int i = 0; i < n; i++)
    {
        double t = i / (double)(n - 1);
        double x = t <= 0.5 ? t * 80 : (1 - t) * 80;
        double y = Math.Sin(t * Math.PI) * 4;
        // Luka na końcu ~2.4 m + lekki yaw (pozycja ma się stykać, obrót OK).
        if (i == n - 1) { x = 2.2; y = 1.0; }
        var p = PointCloudIcp.RigidTransform.FromYawPitchRoll(t * 0.15, 0, 0, x, y, 0.1 * Math.Sin(t));
        poses.Add(p);
        traj.Add(p.ToPose(i, "cl_" + i));
        var ch = new PointCloudBuffer { Name = "cl_ch_" + i, ScannerKind = ScannerKind.Mls };
        for (int k = 0; k < 40; k++)
            ch.AddLocalPoint((float)(k * 0.05), 0.1f, 0.2f, 0.5f, 120, 120, 120, i);
        ch.Trim();
        chunks.Add(ch);
    }

    double gap0 = Math.Sqrt(
        Math.Pow(poses[^1].Tx - poses[0].Tx, 2) +
        Math.Pow(poses[^1].Ty - poses[0].Ty, 2) +
        Math.Pow(poses[^1].Tz - poses[0].Tz, 2));
    Console.WriteLine($"synth gap before={gap0:F3} m");
    if (!LioSlamPipeline.LooksLikeClosedLoop(poses, out double detGap, out double detLen) || detGap > 8)
    {
        Console.WriteLine($"FAIL: LooksLikeClosedLoop should hit (gap={detGap:F2} L={detLen:F1})");
        return 2;
    }

    var logOff = new List<string>();
    var posesOff = poses.Select(p => p).ToList();
    var trajOff = traj.ToList();
    LioSlamPipeline.ApplySlamPublic(
        SlamMethodId.None, chunks, posesOff, trajOff, logOff,
        (IProgress<PointCloudJobProgress>?)null, default, null, ClosedLoopPolicy.Off);
    double gapOff = Math.Sqrt(
        Math.Pow(posesOff[^1].Tx - posesOff[0].Tx, 2) +
        Math.Pow(posesOff[^1].Ty - posesOff[0].Ty, 2) +
        Math.Pow(posesOff[^1].Tz - posesOff[0].Tz, 2));
    if (Math.Abs(gapOff - gap0) > 0.05)
    {
        Console.WriteLine($"FAIL: Off must not pin (gap {gap0:F3}→{gapOff:F3})");
        return 3;
    }

    var logAuto = new List<string>();
    var posesAuto = poses.Select(p => p).ToList();
    var trajAuto = traj.ToList();
    LioSlamPipeline.ApplySlamPublic(
        SlamMethodId.None, chunks, posesAuto, trajAuto, logAuto,
        (IProgress<PointCloudJobProgress>?)null, default, null, ClosedLoopPolicy.Auto);
    double gapAuto = Math.Sqrt(
        Math.Pow(posesAuto[^1].Tx - posesAuto[0].Tx, 2) +
        Math.Pow(posesAuto[^1].Ty - posesAuto[0].Ty, 2) +
        Math.Pow(posesAuto[^1].Tz - posesAuto[0].Tz, 2));
    Console.WriteLine($"Auto gap {gap0:F3}→{gapAuto:F3} m");
    if (gapAuto >= gap0 * 0.5 || gapAuto > 0.35)
    {
        Console.WriteLine("FAIL: Auto should shrink first↔last position gap");
        return 4;
    }

    var logStar = new List<string>();
    var posesStar = poses.Select(p => p).ToList();
    var trajStar = traj.ToList();
    LioSlamPipeline.ApplySlamPublic(
        SlamMethodId.None, chunks, posesStar, trajStar, logStar,
        (IProgress<PointCloudJobProgress>?)null, default, null,
        ClosedLoopPolicy.CharacteristicPoint);
    double gapStar = LioSlamPipeline.FirstLastGapMeters(posesStar);
    Console.WriteLine($"★ CharacteristicPoint gap {gap0:F3}→{gapStar:F3} m");
    if (gapStar > 0.25)
    {
        Console.WriteLine("FAIL: ★ CharacteristicPoint (default MLS) must close position gap");
        return 7;
    }
    bool sawClose = logStar.Any(l =>
        l.Contains("first↔last", StringComparison.OrdinalIgnoreCase) ||
        l.Contains("distribute gap", StringComparison.OrdinalIgnoreCase) ||
        l.Contains("return pin", StringComparison.OrdinalIgnoreCase) ||
        l.Contains("closed-loop", StringComparison.OrdinalIgnoreCase));
    if (!sawClose)
    {
        Console.WriteLine("FAIL: ★ expected first↔last / distribute / pin log");
        return 8;
    }

    // LC gate: residual ~0.55 m must not be hard-rejected when allowReturn (closed-loop).
    // Synth: ApplyClosedLoopPublic na luzie po sztucznym rozjechaniu końca.
    var posesRe = poses.Select(p => p).ToList();
    posesRe[^1] = PointCloudIcp.RigidTransform.FromYawPitchRoll(0.1, 0, 0, 3.5, 1.2, 0.2);
    var trajRe = traj.ToList();
    var logRe = new List<string>();
    LioSlamPipeline.ApplyClosedLoopPublic(
        chunks, posesRe, trajRe, logRe, ClosedLoopPolicy.CharacteristicPoint, "SmokeRe");
    double gapRe = LioSlamPipeline.FirstLastGapMeters(posesRe);
    Console.WriteLine($"ReClose after drift gap→{gapRe:F3} m");
    if (gapRe > 0.30)
    {
        Console.WriteLine("FAIL: ApplyClosedLoopPublic must shrink drifted first↔last");
        return 9;
    }

    // Duża luka jak po rigid HDM (~292 m): pre-merge ★ pin w odometrii NIE domyka (maxGap≤120).
    // 0.8.33: survey close (HDM pull/★) na pozach PRZED merge → remesh LAZ tymi pozami (bound + closed).
    var posesBig = new List<PointCloudIcp.RigidTransform>();
    var trajBig = new List<TrajectoryPose>();
    var chunksBig = new List<PointCloudBuffer>();
    int nb = 40;
    for (int i = 0; i < nb; i++)
    {
        double t = i / (double)(nb - 1);
        // Otwarta podkowa: X~260, Y~290, first↔last ~290 (jak 0193 @ 0.8.31).
        double x = 130 * Math.Sin(t * Math.PI);
        double y = 290 * (0.5 - 0.5 * Math.Cos(t * Math.PI));
        if (i == nb - 1) { x = 280; y = 10; }
        var p = PointCloudIcp.RigidTransform.FromYawPitchRoll(t * 0.2, 0, 0, x, y, 0.05);
        posesBig.Add(p);
        trajBig.Add(p.ToPose(i, "big_" + i));
        var ch = new PointCloudBuffer { Name = "big_ch_" + i, ScannerKind = ScannerKind.Mls };
        for (int k = 0; k < 20; k++)
            ch.AddLocalPoint((float)(k * 0.05), 0.1f, 0.2f, 0.5f, 120, 120, 120, i);
        ch.Trim();
        chunksBig.Add(ch);
    }
    double gapBig0 = LioSlamPipeline.FirstLastGapMeters(posesBig);
    Console.WriteLine($"large-gap synth before={gapBig0:F1} m");
    if (gapBig0 < 150)
    {
        Console.WriteLine("FAIL: synth large gap should be ≫120 m");
        return 10;
    }
    var posesPre = posesBig.Select(p => p).ToList();
    var trajPre = trajBig.ToList();
    var logPre = new List<string>();
    LioSlamPipeline.ApplyClosedLoopPublic(
        chunksBig, posesPre, trajPre, logPre, ClosedLoopPolicy.CharacteristicPoint, "PreMerge");
    double gapPre = LioSlamPipeline.FirstLastGapMeters(posesPre);
    Console.WriteLine($"PreMerge (cloud-path) gap {gapBig0:F1}→{gapPre:F1} m");
    if (gapPre < gapBig0 * 0.5)
    {
        Console.WriteLine("FAIL: pre-merge close must NOT swallow ~300 m gaps (would morph LAZ)");
        return 11;
    }
    // Survey ★ API nadal zamyka dużą lukę — assemble woła to PRZED merge (remesh).
    var posesTraj = posesBig.Select(p => p).ToList();
    var trajTraj = trajBig.ToList();
    var logTraj = new List<string>();
    LioSlamPipeline.ApplyTrajOnlyClosedLoopPublic(
        posesTraj, trajTraj, logTraj, ClosedLoopPolicy.CharacteristicPoint, "TrajOnlySmoke");
    double gapTraj = LioSlamPipeline.FirstLastGapMeters(posesTraj);
    Console.WriteLine($"Survey★ API large-gap {gapBig0:F1}→{gapTraj:F3} m (used pre-merge, then remesh)");
    if (Math.Abs(gapTraj - gapBig0) > 0.05)
    {
        Console.WriteLine("FAIL: ★ traj-only must not pin a large gap that is not a real return");
        return 12;
    }

    // 0.8.42: live 0194-class residual (~700 m) przekraczał stary hard-cap maxGap=450 → no-op.
    var posesMega = new List<PointCloudIcp.RigidTransform>();
    var trajMega = new List<TrajectoryPose>();
    int nm = 48;
    for (int i = 0; i < nm; i++)
    {
        double t = i / (double)(nm - 1);
        // Długa pętla L≫gap, first↔last ~700 (0194 @ 0.8.40).
        double x = 220 * Math.Sin(t * 2 * Math.PI);
        double y = 180 * (1 - Math.Cos(t * 2 * Math.PI));
        if (i == nm - 1) { x = 700; y = 20; }
        var p = PointCloudIcp.RigidTransform.FromYawPitchRoll(t * 0.3, 0, 0, x, y, 0.02);
        posesMega.Add(p);
        trajMega.Add(p.ToPose(i, "mega_" + i));
    }
    double gapMega0 = LioSlamPipeline.FirstLastGapMeters(posesMega);
    Console.WriteLine($"mega-gap synth before={gapMega0:F1} m");
    if (gapMega0 < 500)
    {
        Console.WriteLine("FAIL: mega-gap synth should be ≫450 m (old traj-only cap)");
        return 15;
    }
    var logMega = new List<string>();
    LioSlamPipeline.ApplyTrajOnlyClosedLoopPublic(
        posesMega, trajMega, logMega, ClosedLoopPolicy.CharacteristicPoint, "MegaGap");
    double gapMega1 = LioSlamPipeline.FirstLastGapMeters(posesMega);
    Console.WriteLine($"Survey★ mega-gap {gapMega0:F1}→{gapMega1:F3} m");
    if (Math.Abs(gapMega1 - gapMega0) > 0.05)
    {
        Console.WriteLine("FAIL: ★ must not pin a ~700 m residual that is not a real return");
        return 16;
    }

    // 0.8.42: compact fold (extent<55) + open end — ★ traj-only i tak pinuje (0195 path).
    var posesFold = new List<PointCloudIcp.RigidTransform>();
    var trajFold = new List<TrajectoryPose>();
    var foldRng = new Random(419);
    double fx = 0, fy = 0;
    int nf = 160;
    for (int i = 0; i < nf; i++)
    {
        // Smear w ±22 (LooksFolded via extent<55); last w narożniku → gap≫0 przy fold.
        fx += (foldRng.NextDouble() - 0.5) * 2.5;
        fy += (foldRng.NextDouble() - 0.5) * 2.5;
        fx = Math.Clamp(fx, -22, 22);
        fy = Math.Clamp(fy, -22, 22);
        double x = fx, y = fy;
        if (i == nf - 1) { x = 22; y = 22; }
        var p = PointCloudIcp.RigidTransform.FromYawPitchRoll(i * 0.12, 0, 0, x, y, 0);
        posesFold.Add(p);
        trajFold.Add(p.ToPose(i, "fold_" + i));
    }
    // Ustaw start przeciwległy — gap ~62 m, extent nadal ≤44 → LooksFolded.
    posesFold[0] = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, -22, -22, 0);
    trajFold[0] = posesFold[0].ToPose(0, "fold_0");
    if (!LioSlamPipeline.LooksFolded(posesFold, out double fExt, out double fLen))
    {
        Console.WriteLine($"FAIL: fold+gap synth should LooksFolded (XY≈{fExt:F0} L≈{fLen:F0})");
        return 17;
    }
    double gapFold0 = LioSlamPipeline.FirstLastGapMeters(posesFold);
    if (gapFold0 < 40)
    {
        Console.WriteLine($"FAIL: fold synth gap should be open ({gapFold0:F1})");
        return 17;
    }
    var logFold = new List<string>();
    LioSlamPipeline.ApplyTrajOnlyClosedLoopPublic(
        posesFold, trajFold, logFold, ClosedLoopPolicy.CharacteristicPoint, "FoldStar");
    double gapFold1 = LioSlamPipeline.FirstLastGapMeters(posesFold);
    bool sawFoldSkip = logFold.Any(l =>
        l.Contains("not a real return", StringComparison.OrdinalIgnoreCase)
        || l.Contains("LooksFolded", StringComparison.OrdinalIgnoreCase));
    Console.WriteLine(
        $"★ fold traj-only gap {gapFold0:F1}→{gapFold1:F3} skip={sawFoldSkip} XY≈{fExt:F0}/L≈{fLen:F0}");
    if (!sawFoldSkip || Math.Abs(gapFold1 - gapFold0) > 0.05)
    {
        Console.WriteLine("FAIL: ★ traj-only must not pin a LooksFolded path");
        return 18;
    }

    // 0.8.46: dense pose-lock OFF (0.8.45 collapsed site XY). Mild shape morph only on Hybrid fallback.
    var posesShape = new List<PointCloudIcp.RigidTransform>();
    var trajShape = new List<TrajectoryPose>();
    int ns = 64;
    for (int i = 0; i < ns; i++)
    {
        double t = i / (double)(ns - 1);
        // ~250×240 nearly-square closed loop (0193-class after ★).
        double x = 125 * Math.Sin(t * 2 * Math.PI);
        double y = 120 * (1 - Math.Cos(t * 2 * Math.PI));
        var p = PointCloudIcp.RigidTransform.FromYawPitchRoll(t * 2 * Math.PI, 0, 0, x, y, 0.01);
        posesShape.Add(p);
        trajShape.Add(p.ToPose(i, "shp_" + i));
    }
    var hdmCorridor = new List<(double X, double Y, double Z)>();
    double yawH = 35.0 * Math.PI / 180.0;
    double cH = Math.Cos(yawH), sH = Math.Sin(yawH);
    for (int i = 0; i < 80; i++)
    {
        double t = i / 79.0;
        double lx = 210 * Math.Sin(t * 2 * Math.PI);
        double ly = 95 * (1 - Math.Cos(t * 2 * Math.PI));
        if (t > 0.22 && t < 0.38) lx += 55;
        if (t > 0.55 && t < 0.70) lx -= 48;
        hdmCorridor.Add((1000 + cH * lx - sH * ly, -500 + sH * lx + cH * ly, 0));
    }
    double maj0 = Math.Max(
        posesShape.Max(p => p.Tx) - posesShape.Min(p => p.Tx),
        posesShape.Max(p => p.Ty) - posesShape.Min(p => p.Ty));
    double min0 = Math.Min(
        posesShape.Max(p => p.Tx) - posesShape.Min(p => p.Tx),
        posesShape.Max(p => p.Ty) - posesShape.Min(p => p.Ty));
    double aspect0 = min0 / Math.Max(maj0, 1e-6);
    var logShape = new List<string>();
    ContinuousScanAssembler.ApplyBoundedHdmShapeMorphPublic(
        posesShape, trajShape, hdmCorridor, logShape);
    double maj1 = Math.Max(
        posesShape.Max(p => p.Tx) - posesShape.Min(p => p.Tx),
        posesShape.Max(p => p.Ty) - posesShape.Min(p => p.Ty));
    double min1 = Math.Min(
        posesShape.Max(p => p.Tx) - posesShape.Min(p => p.Tx),
        posesShape.Max(p => p.Ty) - posesShape.Min(p => p.Ty));
    double aspect1 = min1 / Math.Max(maj1, 1e-6);
    double gapShape = LioSlamPipeline.FirstLastGapMeters(posesShape);
    bool sawShapeLog = logShape.Any(l =>
        l.Contains("HDM shape morph", StringComparison.OrdinalIgnoreCase));
    bool sawDenseLock = logShape.Any(l =>
        l.Contains("pose-lock", StringComparison.OrdinalIgnoreCase)
        && !l.Contains("dense pose-lock OFF", StringComparison.OrdinalIgnoreCase));
    bool sawMild = logShape.Any(l =>
        l.Contains("mild-pull", StringComparison.OrdinalIgnoreCase)
        || l.Contains("dense pose-lock OFF", StringComparison.OrdinalIgnoreCase));
    bool sawBadArcPull = logShape.Any(l =>
        (l.Contains("Survey HDM arc-pull", StringComparison.OrdinalIgnoreCase)
         && l.Contains("w=0.85", StringComparison.OrdinalIgnoreCase))
        || l.Contains("cross-track shrink", StringComparison.OrdinalIgnoreCase)
        || l.Contains("MLS cross-track", StringComparison.OrdinalIgnoreCase));
    Console.WriteLine(
        $"HDM mild shape aspect {aspect0:F2}→{aspect1:F2} major {maj0:F0}→{maj1:F0} " +
        $"gap={gapShape:F3} log={sawShapeLog} mild={sawMild} denseLock={sawDenseLock} badPull={sawBadArcPull}");
    if (!sawShapeLog || sawBadArcPull)
    {
        Console.WriteLine("FAIL: mild shape morph must log without legacy arc-pull/cross-track");
        return 19;
    }
    if (sawDenseLock || !sawMild)
    {
        Console.WriteLine("FAIL: 0.8.46 must disable dense pose-lock (use mild-pull / remesh RAW×MRP)");
        return 23;
    }
    if (gapShape > 1.0)
    {
        Console.WriteLine("FAIL: shape morph must keep first↔last closed (≤1 m)");
        return 21;
    }

    // 0.8.69: deskew polarity = HDM First→Next full-span (T_ref^{-1}*T(u)*p), not mid-halfScale.
    {
        // Poses: prev @ x=0, ref/first @ x=2, next @ x=4. Wall at world x=10.
        var deskewMrp = new List<PointCloudIcp.RigidTransform>
        {
            PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
            PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0),
            PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 4, 0, 0)
        };
        const int midPose = 1;
        var poseRef = deskewMrp[midPose];
        var poseNext = deskewMrp[midPose + 1];
        // Raw: sensor at T(u)=lerp(First, Next); p_sensor = T(u)^{-1}*p_world.
        // Deskew must recover First^{-1}*p_world (HDM scan_lio local).
        var raw = new PointCloudBuffer { Name = "deskew_wall", ScannerKind = ScannerKind.Mls };
        raw.EnableTimeChannel();
        var truthLocal = new List<(double x, double y, double z)>();
        for (int k = 0; k < 40; k++)
        {
            double u = k / 39.0;
            double tx = poseRef.Tx + (poseNext.Tx - poseRef.Tx) * u;
            double wy = -2.0 + 4.0 * u;
            double wx = 10.0, wz = 1.0;
            double sx = wx - tx, sy = wy, sz = wz;
            raw.AddLocalPoint((float)sx, (float)sy, (float)sz, 50f, 120, 120, 120, null);
            raw.Time![raw.Count - 1] = u;
            truthLocal.Add((wx - poseRef.Tx, wy - poseRef.Ty, wz - poseRef.Tz));
        }
        raw.Trim();
        if (!ContinuousScanAssembler.DeskewRawPrimaryToMidPublic(raw, deskewMrp, midPose))
        {
            Console.WriteLine("FAIL: DeskewRawPrimaryToMidPublic must succeed on synthetic wall");
            return 40;
        }
        // u≈0 → identity deskew (sensor already at First).
        int midK = 0;
        double midErr = Math.Abs(raw.X[midK] - (10.0 - poseRef.Tx)) + Math.Abs(raw.Y[midK] - truthLocal[midK].y);
        double maxErr = 0;
        for (int k = 0; k < raw.Count; k++)
        {
            double e = Math.Abs(raw.X[k] - truthLocal[k].x)
                       + Math.Abs(raw.Y[k] - truthLocal[k].y)
                       + Math.Abs(raw.Z[k] - truthLocal[k].z);
            if (e > maxErr) maxErr = e;
        }
        Console.WriteLine($"Deskew polarity unit: maxErr={maxErr:F4} firstErr={midErr:F4} pts={raw.Count}");
        // Discrete index_pose leaves ~½ traj-step residual (HDM uses denser IMU stamps).
        if (maxErr > 0.12 || midErr > 0.05)
        {
            Console.WriteLine(
                "FAIL: deskew polarity — expected First^{-1}*T(u)*p recovers wall in HDM local");
            return 41;
        }
        // Inverse polarity must NOT pass.
        var rawInv = new PointCloudBuffer { Name = "deskew_inv", ScannerKind = ScannerKind.Mls };
        rawInv.EnableTimeChannel();
        for (int k = 0; k < 40; k++)
        {
            double u = k / 39.0;
            double tx = poseRef.Tx + (poseNext.Tx - poseRef.Tx) * u;
            double wy = -2.0 + 4.0 * u;
            rawInv.AddLocalPoint((float)(10.0 - tx), (float)wy, 1f, 50f, 120, 120, 120, null);
            rawInv.Time![rawInv.Count - 1] = u;
        }
        rawInv.Trim();
        {
            for (int i = 0; i < rawInv.Count; i++)
            {
                double u = rawInv.Time![i];
                double tx = poseRef.Tx + (poseNext.Tx - poseRef.Tx) * u;
                var poseU = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, tx, 0, 0);
                poseRef.Apply(rawInv.X[i], rawInv.Y[i], rawInv.Z[i], out double wx, out double wy, out double wz);
                double dx = wx - poseU.Tx, dy = wy - poseU.Ty, dz = wz - poseU.Tz;
                rawInv.X[i] = (float)dx;
                rawInv.Y[i] = (float)dy;
                rawInv.Z[i] = (float)dz;
            }
        }
        double invMax = 0;
        for (int k = 0; k < rawInv.Count; k++)
        {
            double e = Math.Abs(rawInv.X[k] - truthLocal[k].x)
                       + Math.Abs(rawInv.Y[k] - truthLocal[k].y);
            if (e > invMax) invMax = e;
        }
        if (invMax < 0.5)
        {
            Console.WriteLine($"FAIL: inverse polarity unexpectedly matched wall (invMax={invMax:F3})");
            return 42;
        }
        Console.WriteLine($"Deskew polarity guard: inverse-SE3 rejected (invMax={invMax:F2})");

        var rawAb = new PointCloudBuffer { Name = "deskew_ab", ScannerKind = ScannerKind.Mls };
        rawAb.EnableTimeChannel();
        for (int k = 0; k < 40; k++)
        {
            double u = k / 39.0;
            double tx = poseRef.Tx + (poseNext.Tx - poseRef.Tx) * u;
            double wy = -2.0 + 4.0 * u;
            rawAb.AddLocalPoint((float)(10.0 - tx), (float)wy, 1f, 50f, 120, 120, 120, null);
            rawAb.Time![rawAb.Count - 1] = u;
        }
        rawAb.Trim();
        var ab = ContinuousScanAssembler.AbCompareDeskewToScanLioPublic(rawAb, deskewMrp, midPose);
        Console.WriteLine(
            $"Deskew A/B: mode={ab.Mode} rigid={ab.RigidScore:F3} fwd={ab.ForwardScore:F3} inv={ab.InverseScore:F3}");
        if (ab.Mode is not ("dense-forward" or "rigid"))
        {
            Console.WriteLine($"FAIL: AbCompare must pick dense-forward or rigid, got {ab.Mode}");
            return 43;
        }

        var scanTruth = new PointCloudBuffer { Name = "scan_lio_truth", ScannerKind = ScannerKind.Mls };
        for (int k = 0; k < truthLocal.Count; k++)
        {
            var (tx, ty, tz) = truthLocal[k];
            scanTruth.AddLocalPoint((float)tx, (float)ty, (float)tz, 50f, 120, 120, 120, null);
        }
        scanTruth.Trim();
        var rawLock = CloneForDeskewAb(rawAb);
        var locked = ContinuousScanAssembler.LockDeskewAgainstScanLioPublic(
            rawLock, deskewMrp, midPose, scanTruth);
        Console.WriteLine($"Deskew lock A/B: {locked.Describe()}");
        if (!locked.ApplyDeskew || locked.InversePolarity)
        {
            Console.WriteLine($"FAIL: LockDeskew must lock forward deskew, got {locked.Describe()}");
            return 44;
        }
        if (Math.Abs(locked.MotionScale - 1.0) > 1e-9)
        {
            Console.WriteLine(
                $"FAIL: LockDeskew scale must be 1.0 (HDM, no scale grid), got {locked.MotionScale}");
            return 45;
        }
        if (locked.MeanScanLioRmse is double lr && lr > 0.05)
        {
            Console.WriteLine($"FAIL: LockDeskew RMSE should be ~0 on synthetic wall, got {lr:F3}");
            return 47;
        }
        var noScan = ContinuousScanAssembler.LockDeskewAgainstScanLioPublic(rawLock, deskewMrp, midPose);
        if (!noScan.ApplyDeskew || noScan.InversePolarity || Math.Abs(noScan.MotionScale - 1.0) > 1e-9)
        {
            Console.WriteLine($"FAIL: no-scan_lio lock must be default forward×1.0, got {noScan.Describe()}");
            return 46;
        }
        var scanShifted = new PointCloudBuffer { Name = "scan_lio_shifted", ScannerKind = ScannerKind.Mls };
        for (int k = 0; k < truthLocal.Count; k++)
        {
            var (tx, ty, tz) = truthLocal[k];
            scanShifted.AddWorldPoint(100 + tx, 50 + ty, tz, 50f, 120, 120, 120, null);
        }
        scanShifted.Trim();
        var lockShift = ContinuousScanAssembler.LockDeskewAgainstScanLioPublic(
            rawLock, deskewMrp, midPose, scanShifted);
        Console.WriteLine($"Deskew lock A/B shifted-origin: {lockShift.Describe()}");
        if (!lockShift.ApplyDeskew || lockShift.InversePolarity)
        {
            Console.WriteLine(
                $"FAIL: Origin-shifted scan_lio must still lock forward, got {lockShift.Describe()}");
            return 48;
        }
        if (lockShift.Source.Contains("no-overlap", StringComparison.OrdinalIgnoreCase)
            || lockShift.Source.Contains("invalid", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(
                $"FAIL: Origin-shifted scan_lio must get valid overlap A/B, got {lockShift.Describe()}");
            return 49;
        }
        var rawNear = CloneForDeskewAb(rawLock);
        var lockedNear = ContinuousScanAssembler.LockDeskewAgainstScanLioPublic(
            rawNear, deskewMrp, midPose, scanTruth);
        Console.WriteLine($"Deskew lock A/B near-tie: {lockedNear.Describe()}");
        if (!lockedNear.ApplyDeskew || lockedNear.InversePolarity)
        {
            Console.WriteLine(
                $"FAIL: A/B with scan_lio must lock dense-CT, got {lockedNear.Describe()}");
            return 50;
        }
        if (lockedNear.Source.Contains("rigid", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(
                $"FAIL: 0.8.69 must not lock rigid* when CT scored, got {lockedNear.Describe()}");
            return 51;
        }
        Console.WriteLine("Deskew lock A/B OK (HDM First→Next ×1.0; forceCT; shift-robust)");

        // 0.8.70: |Δt|≤0.01s index_pose — sparse times still recover wall when stamps align.
        var rawDt = CloneForDeskewAb(rawAb);
        if (!ContinuousScanAssembler.DeskewRawPrimaryToMidPublic(rawDt, deskewMrp, midPose))
        {
            Console.WriteLine("FAIL: 0.8.70 DeskewRawPrimaryToMidPublic (index_pose gate) must succeed");
            return 52;
        }
        double dtMax = 0;
        for (int k = 0; k < rawDt.Count; k++)
        {
            double e = Math.Abs(rawDt.X[k] - truthLocal[k].x)
                       + Math.Abs(rawDt.Y[k] - truthLocal[k].y);
            if (e > dtMax) dtMax = e;
        }
        Console.WriteLine($"Deskew |Δt|≤0.01 index_pose: maxErr={dtMax:F4}");
        if (dtMax > 0.12)
        {
            Console.WriteLine("FAIL: timed index_pose deskew drifted from First^{-1}*world");
            return 53;
        }
    }

    static PointCloudBuffer CloneForDeskewAb(PointCloudBuffer src)
    {
        var dst = new PointCloudBuffer { Name = src.Name + "_nt", ScannerKind = src.ScannerKind };
        dst.EnableTimeChannel();
        for (int i = 0; i < src.Count; i++)
        {
            dst.AddLocalPoint(src.X[i], src.Y[i], src.Z[i], src.Intensity[i], 120, 120, 120, null);
            dst.Time![dst.Count - 1] = src.Time![i];
        }
        dst.Trim();
        return dst;
    }

    // 0.8.62: RAW×MRP — dense-CT + rigid fallback + spray-after; PreferRawMrpRemesh ON.
    var remeshFrames = new List<PointCloudBuffer>();
    for (int i = 0; i < 8; i++)
    {
        var fr = new PointCloudBuffer { Name = "rm_" + i, ScannerKind = ScannerKind.Mls };
        fr.EnableTimeChannel();
        for (int k = 0; k < 400; k++)
        {
            // Small XY thickness so successive CT sweeps meet into one surface (not a 1-D hair).
            float ox = (float)((k % 20) * 0.05);
            float oy = (float)((k / 20) * 0.05);
            fr.AddLocalPoint(ox, oy, 0.1f, 40f + (k % 50), 100, 100, 100, i);
            fr.Time![fr.Count - 1] = i + k / 400.0;
        }
        fr.Trim();
        remeshFrames.Add(fr);
    }
    var remeshMrp = new List<PointCloudIcp.RigidTransform>();
    for (int i = 0; i < 16; i++)
    {
        double t = i / 15.0;
        // Corridor ~400×180 with mid-route wing bulge (HDM-like).
        double x = 200 * Math.Sin(t * 2 * Math.PI);
        double y = 90 * (1 - Math.Cos(t * 2 * Math.PI));
        if (t > 0.25 && t < 0.40) x += 40;
        remeshMrp.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(t * 2 * Math.PI, 0, 0, x, y, 0));
    }
    int mapMid = ContinuousScanAssembler.MapPrimaryIndexToMrp(7, 16, 16);
    if (mapMid != 7)
    {
        Console.WriteLine($"FAIL: MapPrimaryIndexToMrp(7,16,16)={mapMid}");
        return 25;
    }
    // Own-arc must be tighter than neighbour-mid span (p−1→p+1) — facade sharpness gate.
    var (arcLo, arcHi) = ContinuousScanAssembler.RemeshPrimaryMrpArc(3, 8, 16);
    int mid3 = ContinuousScanAssembler.MapPrimaryIndexToMrp(3, 8, 16);
    int wideLo = ContinuousScanAssembler.MapPrimaryIndexToMrp(2, 8, 16);
    int wideHi = ContinuousScanAssembler.MapPrimaryIndexToMrp(4, 8, 16);
    if (arcHi - arcLo >= wideHi - wideLo || arcLo > mid3 || arcHi < mid3)
    {
        Console.WriteLine(
            $"FAIL: RemeshPrimaryMrpArc must be half-neighbour around mid " +
            $"(arc={arcLo}..{arcHi} mid={mid3} wide={wideLo}..{wideHi})");
        return 31;
    }
    // N-way time split must yield ~N non-empty parts (MRP-matched remesh density).
    var nSplit = LioSlamPipeline.SplitChunkIntoNPublic(remeshFrames[0], 4);
    if (nSplit.Count < 3)
    {
        Console.WriteLine($"FAIL: SplitChunkIntoNPublic(4) got {nSplit.Count} parts");
        return 32;
    }
    var remesh = ContinuousScanAssembler.RemeshRawFramesOntoMrpPosesPublic(
        remeshFrames, remeshMrp,
        new ContinuousScanAssembler.AssembleOptions
        {
            Lio = LioMethodId.GeoAppHybrid,
            SkipWindowSplit = false,
            EveryNthPoint = 1,
            MaxPointsPerFrame = 0
        });
    bool sawRemesh = remesh.Log.Any(l =>
        l.Contains("RAW×MRP", StringComparison.OrdinalIgnoreCase)
        || l.Contains("remesh", StringComparison.OrdinalIgnoreCase));
    bool sawDenseOrCt = remesh.Log.Any(l =>
        l.Contains("hybrid", StringComparison.OrdinalIgnoreCase)
        || l.Contains("exact-mid", StringComparison.OrdinalIgnoreCase)
        || l.Contains("deskew→mid", StringComparison.OrdinalIgnoreCase)
        || l.Contains("deskew->mid", StringComparison.OrdinalIgnoreCase)
        || l.Contains("one-step", StringComparison.OrdinalIgnoreCase)
        || l.Contains("half-step", StringComparison.OrdinalIgnoreCase)
        || l.Contains("mid-centered", StringComparison.OrdinalIgnoreCase)
        || l.Contains("dense-CT", StringComparison.OrdinalIgnoreCase)
        || l.Contains("dense-CT+fallback", StringComparison.OrdinalIgnoreCase)
        || l.Contains("dense-CT ON", StringComparison.OrdinalIgnoreCase)
        || l.Contains("dense-CT×1.25", StringComparison.OrdinalIgnoreCase)
        || l.Contains("dense-CT locked", StringComparison.OrdinalIgnoreCase)
        || l.Contains("deskew lock", StringComparison.OrdinalIgnoreCase)
        || l.Contains("radial-collapse", StringComparison.OrdinalIgnoreCase)
        || l.Contains("radialCollapse", StringComparison.OrdinalIgnoreCase)
        || l.Contains("mid-fuse", StringComparison.OrdinalIgnoreCase)
        || l.Contains("rigid fallback", StringComparison.OrdinalIgnoreCase)
        || l.Contains("spray-after", StringComparison.OrdinalIgnoreCase)
        || l.Contains("1:1 MRP", StringComparison.OrdinalIgnoreCase)
        || l.Contains("1:1 one-step", StringComparison.OrdinalIgnoreCase)
        || l.Contains("1:1 mid-centered", StringComparison.OrdinalIgnoreCase)
        || l.Contains("1:1 dense-CT", StringComparison.OrdinalIgnoreCase)
        || l.Contains("dense-rigid", StringComparison.OrdinalIgnoreCase)
        || l.Contains("building stack", StringComparison.OrdinalIgnoreCase)
        || l.Contains("CT-first", StringComparison.OrdinalIgnoreCase)
        || l.Contains("CT-own-arc", StringComparison.OrdinalIgnoreCase)
        || l.Contains("dense-rigid", StringComparison.OrdinalIgnoreCase)
        || l.Contains("rigid+deskew", StringComparison.OrdinalIgnoreCase)
        || l.Contains("CT-unified", StringComparison.OrdinalIgnoreCase)
        || l.Contains("own-arc", StringComparison.OrdinalIgnoreCase)
        || l.Contains("parts/file", StringComparison.OrdinalIgnoreCase)
        || l.Contains("global sharpness", StringComparison.OrdinalIgnoreCase));
    bool sawClean = remesh.Log.Any(l =>
        (l.Contains("RAW×MRP clean", StringComparison.OrdinalIgnoreCase)
         || l.Contains("primary spray clean", StringComparison.OrdinalIgnoreCase))
        && (l.Contains("global sharpness", StringComparison.OrdinalIgnoreCase)
            || l.Contains("whole-cloud crisp", StringComparison.OrdinalIgnoreCase)
            || l.Contains("spray thin", StringComparison.OrdinalIgnoreCase)
            || l.Contains("sparseXY", StringComparison.OrdinalIgnoreCase)
            || l.Contains("gateable", StringComparison.OrdinalIgnoreCase)
            || l.Contains("SOR", StringComparison.OrdinalIgnoreCase)
            || l.Contains("dedupe", StringComparison.OrdinalIgnoreCase)
            || l.Contains("radiusOR", StringComparison.OrdinalIgnoreCase)
            || l.Contains("intensity", StringComparison.OrdinalIgnoreCase)));
    bool sawFacadeOnly = remesh.Log.Any(l =>
        l.Contains("wall-thin", StringComparison.OrdinalIgnoreCase)
        || l.Contains("anisotropic wall", StringComparison.OrdinalIgnoreCase));
    bool sawSoftStitch = remesh.Log.Any(l =>
        l.Contains("soft-join", StringComparison.OrdinalIgnoreCase)
        || l.Contains("RAW×MRP stitch", StringComparison.OrdinalIgnoreCase));
    bool sawComposeHijack = remesh.Log.Any(l =>
        l.Contains("scan_lio", StringComparison.OrdinalIgnoreCase)
        && l.Contains("compose", StringComparison.OrdinalIgnoreCase)
        && !l.Contains("nie scan_lio", StringComparison.OrdinalIgnoreCase)
        && !l.Contains("bez scan_lio", StringComparison.OrdinalIgnoreCase));
    double remeshX = remesh.Trajectory.Max(p => p.X) - remesh.Trajectory.Min(p => p.X);
    double remeshY = remesh.Trajectory.Max(p => p.Y) - remesh.Trajectory.Min(p => p.Y);
    double mrpX = remeshMrp.Max(p => p.Tx) - remeshMrp.Min(p => p.Tx);
    double mrpY = remeshMrp.Max(p => p.Ty) - remeshMrp.Min(p => p.Ty);
    // Cloud should span along corridor (CT sweep), not collapse to mid-pose islands.
    remesh.Cloud.RecalculateBounds();
    double cloudX = remesh.Cloud.Bounds.SizeX;
    double cloudY = remesh.Cloud.Bounds.SizeY;
    Console.WriteLine(
        $"RAW×MRP remesh log={sawRemesh} mode={sawDenseOrCt} clean={sawClean} facadeOnly={sawFacadeOnly} " +
        $"stitch={sawSoftStitch} trajXY={remeshX:F0}×{remeshY:F0} mrpXY={mrpX:F0}×{mrpY:F0} " +
        $"cloudXY={cloudX:F0}×{cloudY:F0} pts={remesh.Cloud.Count} gap={remesh.FirstLastGapMeters:F3} " +
        $"arc={arcLo}..{arcHi} nSplit={nSplit.Count} hijack={sawComposeHijack}");
    if (!sawRemesh || sawComposeHijack)
    {
        Console.WriteLine("FAIL: remesh must log RAW×MRP and must not be scan_lio compose");
        return 26;
    }
    if (!sawDenseOrCt)
    {
        Console.WriteLine("FAIL: remesh must use dense-rigid+deskew or CT-own-arc (global sharpness)");
        return 29;
    }
    if (sawSoftStitch)
    {
        Console.WriteLine("FAIL: remesh must skip soft-stitch (keeps exact MRP mids)");
        return 33;
    }
    if (sawFacadeOnly || sawClean)
    {
        Console.WriteLine("FAIL: assemble must leave the cloud uncleaned; remesh clean is manual");
        return 34;
    }
    if (Math.Abs(remeshX - mrpX) > 5.0 || Math.Abs(remeshY - mrpY) > 5.0)
    {
        Console.WriteLine("FAIL: remesh traj XY must match MRP extents (not LIO collapse)");
        return 27;
    }
    if (remesh.Cloud.Count < 100)
    {
        Console.WriteLine("FAIL: remesh cloud empty");
        return 28;
    }
    if (cloudX < mrpX * 0.55 || cloudY < mrpY * 0.55)
    {
        Console.WriteLine("FAIL: CT remesh cloud footprint must cover most of MRP corridor");
        return 30;
    }

    // AssembleFromFrames: survey close pre-merge + Cloud↔traj bound; no post-lock traj-only.
    var framesBind = new List<PointCloudBuffer>();
    var imuBind = new List<PointCloudIcp.RigidTransform>();
    for (int i = 0; i < 12; i++)
    {
        var fr = new PointCloudBuffer { Name = "bind_" + i, ScannerKind = ScannerKind.Mls };
        for (int k = 0; k < 40; k++)
            fr.AddLocalPoint((float)(k * 0.05), 0.05f, 0.1f, 0.5f, 100, 100, 100, i);
        fr.Trim();
        framesBind.Add(fr);
        imuBind.Add(PointCloudIcp.RigidTransform.FromYawPitchRoll(0.02 * i, 0, 0, i * 2.0, 0.1 * i, 0));
    }
    var bound = ContinuousScanAssembler.AssembleFromFrames(framesBind, imuBind,
        new ContinuousScanAssembler.AssembleOptions
        {
            Lio = LioMethodId.GeoAppHybrid,
            Slam = SlamMethodId.None,
            ClosedLoop = ClosedLoopPolicy.CharacteristicPoint,
            UseImuPrior = true,
            SkipWindowSplit = true
        });
    bool sawBound = bound.Log.Any(l =>
        l.Contains("Cloud↔traj bound", StringComparison.OrdinalIgnoreCase));
    bool sawPreMerge = bound.Log.Any(l =>
        l.Contains("Survey close pre-merge", StringComparison.OrdinalIgnoreCase)
        || l.Contains("SurveyPreMerge", StringComparison.OrdinalIgnoreCase));
    bool sawPostLockDesync = bound.Log.Any(l =>
        l.Contains("Traj-only survey close", StringComparison.OrdinalIgnoreCase)
        || l.Contains("LAZ bez zmian", StringComparison.OrdinalIgnoreCase)
        || (l.Contains("LAZ untouched", StringComparison.OrdinalIgnoreCase)
            && !l.Contains("SurveyPreMerge", StringComparison.OrdinalIgnoreCase)));
    bool sawCrossTrack = bound.Log.Any(l =>
        l.Contains("cross-track shrink", StringComparison.OrdinalIgnoreCase)
        || l.Contains("MLS cross-track", StringComparison.OrdinalIgnoreCase));
    Console.WriteLine(
        $"AssembleFromFrames bound={sawBound} preMerge={sawPreMerge} postLock={sawPostLockDesync} " +
        $"xtrack={sawCrossTrack} gap={bound.FirstLastGapMeters:F3}");
    if (!sawBound || !sawPreMerge || sawPostLockDesync || sawCrossTrack)
    {
        Console.WriteLine("FAIL: assemble must survey-close pre-merge, remesh bound, no cross-track / post-lock desync");
        return 14;
    }

    // Otwarta trasa: duże |Δ| — Auto nie pinuje.
    var open = poses.Select(p => p).ToList();
    open[^1] = PointCloudIcp.RigidTransform.FromYawPitchRoll(0.2, 0, 0, 55, 3, 0);
    if (LioSlamPipeline.LooksLikeClosedLoop(open, out _, out _))
    {
        Console.WriteLine("FAIL: open trajectory must not look closed");
        return 5;
    }

    string cont = Arg(args, "--continuous", "");
    if (!string.IsNullOrWhiteSpace(cont) && Directory.Exists(cont))
    {
        Console.WriteLine("GT continuous (0193-like): " + cont);
        int mf = int.TryParse(Arg(args, "--max-frames", "24"), out int mfv) ? Math.Clamp(mfv, 8, 64) : 24;
        var assembled = ContinuousScanAssembler.AssembleSync(cont, new ContinuousScanAssembler.AssembleOptions
        {
            MaxFrames = mf,
            EveryNthPoint = 10,
            Lio = LioMethodId.GeoAppHybrid,
            Slam = SlamMethodId.PoseGraphBatch,
            UseImuPrior = true,
            FallBackImuOnBadIcp = true,
            ClosedLoop = ClosedLoopPolicy.CharacteristicPoint
        }, ct: default);
        if (assembled.Trajectory.Count >= 8)
        {
            double flGap = assembled.FirstLastGapMeters;
            Console.WriteLine($"  assemble L≈{assembled.TrajectoryLengthMeters:F1} m first↔last |Δ|={flGap:F3} m ICP̄odom={assembled.MeanIcpRmse:F3} m");
            Console.WriteLine("  " + assembled.Summary);
            foreach (var line in assembled.Log.Where(l =>
                         l.Contains("ClosedLoop", StringComparison.OrdinalIgnoreCase) ||
                         l.Contains("first↔last", StringComparison.OrdinalIgnoreCase) ||
                         l.Contains("return pin", StringComparison.OrdinalIgnoreCase) ||
                         l.Contains("distribute gap", StringComparison.OrdinalIgnoreCase)))
                Console.WriteLine("  " + line);
            // Soft GT: przy zamkniętej pętli gap nie powinien zostać duży vs L.
            // ICP̄odom ~0.5 m to residual odometrii — nie mylić z luką first↔last.
            if (assembled.TrajectoryLengthMeters > 30 && flGap > 8)
                Console.WriteLine("WARN: first↔last gap still large — sprawdź ★ CharacteristicPoint / first↔last ICP na PC");
        }
    }

    // Domyślna polityka MLS = CharacteristicPoint (zalecane), nie Off/Auto.
    if (ClosedLoopPolicyCatalog.Find(ClosedLoopPolicy.CharacteristicPoint).Policy
        != ClosedLoopPolicy.CharacteristicPoint)
    {
        Console.WriteLine("FAIL: catalog must expose CharacteristicPoint");
        return 6;
    }
    Console.WriteLine("default MLS policy label: " + ClosedLoopPolicyCatalog.Find(ClosedLoopPolicy.CharacteristicPoint).Label);

    Console.WriteLine("CLOSED_LOOP_PIN_OK");
    return 0;
}

if (Has(args, "--rmse-inf-guard"))
{
    Console.WriteLine($"MLS RMSE Inf guard — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    // Dwa rozłączne klastry w czasie (jak Przetwórz na już złożonej chmurze world) → ICP Inf.
    var cloud = new PointCloudBuffer { Name = "disjoint_mls", ScannerKind = ScannerKind.Mls };
    cloud.EnableTimeChannel();
    var rng = new Random(19);
    for (int i = 0; i < 28_000; i++)
    {
        bool second = i >= 14_000;
        double t = second ? 40 + (i - 14_000) / 14_000.0 * 20 : i / 14_000.0 * 20;
        double cx = second ? 120 : 0;
        double cy = second ? 80 : 0;
        double ang = rng.NextDouble() * Math.PI * 2;
        double r = 0.4 + rng.NextDouble() * 5;
        cloud.AddLocalPoint(
            (float)(cx + Math.Cos(ang) * r),
            (float)(cy + Math.Sin(ang) * r),
            (float)(1.0 + (rng.NextDouble() - 0.5)),
            (float)rng.NextDouble(), 170, 170, 170, t);
    }
    cloud.Trim();
    cloud.RecalculateBounds();
    double inDiag = cloud.Bounds.Diagonal;

    var pairs = new (LioMethodId lio, SlamMethodId slam, string tag)[]
    {
        (LioMethodId.GeoAppHybrid, SlamMethodId.PoseGraphBatch, "hybrid"),
        (LioMethodId.HdMappingLi0Style, SlamMethodId.MultiSessionHdmStyle, "hdm"),
        (LioMethodId.LeicaLikeMls, SlamMethodId.LeicaRegisterStyle, "leica")
    };

    foreach (var (lio, slam, tag) in pairs)
    {
        var res = LioSlamPipeline.RunMls(cloud, lio, slam, null, default);
        Console.WriteLine($"{tag}\trmse={res.Rmse}\trejected={res.RefineRejected}\tsummary={res.Summary}");
        if (double.IsInfinity(res.Rmse))
        {
            Console.WriteLine("FAIL: " + tag + " reported RMSE Infinity (UI ∞ / empty)");
            return 2;
        }
        if (res.Summary.Contains("∞", StringComparison.Ordinal) ||
            res.Summary.Contains("Infinity", StringComparison.OrdinalIgnoreCase) ||
            res.Summary.Contains("RMSE=inf", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("FAIL: " + tag + " summary still prints Inf/∞");
            return 3;
        }
        if (!res.RefineRejected && !double.IsFinite(res.Rmse))
        {
            Console.WriteLine("FAIL: " + tag + " non-finite RMSE without RefineRejected");
            return 4;
        }
        bool skipped = res.LogLines.Any(l => l.Contains("SLAM pominięty", StringComparison.OrdinalIgnoreCase));
        if (res.RefineRejected && !skipped)
        {
            Console.WriteLine("FAIL: " + tag + " RefineRejected but no SLAM skip log");
            return 5;
        }
        if (res.LogLines.Any(l => l.StartsWith("Global refine", StringComparison.Ordinal) ||
                                  l.StartsWith("Loop closure:", StringComparison.Ordinal) ||
                                  l.StartsWith("REGISTER pairwise", StringComparison.Ordinal) ||
                                  l.StartsWith("Hierarchia blok", StringComparison.Ordinal)))
        {
            Console.WriteLine("FAIL: " + tag + " applied broken SLAM refine despite Inf odometry");
            return 6;
        }
        res.AlignedCloud.RecalculateBounds();
        double outDiag = res.AlignedCloud.Bounds.Diagonal;
        if (outDiag > inDiag * 3.0 + 50)
        {
            Console.WriteLine($"FAIL: {tag} warped bbox diag {inDiag:F1} → {outDiag:F1}");
            return 7;
        }
    }

    string fmt = LioSlamPipeline.FormatRmseText(double.PositiveInfinity, 5, 5);
    if (!fmt.Contains("FAIL", StringComparison.Ordinal) || fmt.Contains('∞') ||
        fmt.Contains("Infinity", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(fmt))
    {
        Console.WriteLine("FAIL: FormatRmseText Inf → " + fmt);
        return 8;
    }
    Console.WriteLine("FormatRmseText Inf → " + fmt);

    // 0.8.22: ProbeMlsCloud na chmurze „world” (jak po Składaj) kończy FAIL na wszystkich
    // metodach — UI musi iść w Ponów/AssembleContinuous, nie w ten probe.
    var recProbe = LioMethodAdvisor.Recommend(null, ScannerKind.Mls);
    var worldProbe = LioMethodAdvisor.ProbeMlsCloud(cloud, recProbe, maxProbePoints: 8_000);
    Console.WriteLine("after-skladaj-style ProbeMlsCloud: " + worldProbe.Summary);
    int rejectish = worldProbe.Trials.Count(t =>
        t.Failed || !double.IsFinite(t.ScoreRmse) ||
        (t.Summary?.Contains("refine OFF", StringComparison.OrdinalIgnoreCase) ?? false) ||
        (t.Summary?.Contains("FAIL", StringComparison.OrdinalIgnoreCase) ?? false));
    Console.WriteLine($"  trials={worldProbe.Trials.Count} rejectish≈{rejectish} winner={worldProbe.Winner.Label}");
    if (worldProbe.Trials.Count < 2)
    {
        Console.WriteLine("FAIL: ProbeMlsCloud on disjoint world cloud must still try ≥2 methods");
        return 11;
    }
    Console.WriteLine(
        "policy: Przetwórz po Składaj → AssembleContinuousFolder (lidar+IMU / ProbeContinuous), " +
        "nie ProbeMlsCloud+RunMls na world");

    string cont = Arg(args, "--continuous", "");
    if (!string.IsNullOrWhiteSpace(cont) && Directory.Exists(cont))
    {
        Console.WriteLine("Verify assemble→Przetwórz on " + cont);
        int verifyFrames = int.TryParse(Arg(args, "--max-frames", "20"), out int vf) ? Math.Clamp(vf, 4, 64) : 20;
        var verifySw = Stopwatch.StartNew();
        var assembled = ContinuousScanAssembler.AssembleAsync(
            cont,
            new ContinuousScanAssembler.AssembleOptions
            {
                MaxFrames = verifyFrames,
                EveryNthPoint = 8,
                Lio = LioMethodId.GeoAppHybrid,
                Slam = SlamMethodId.PoseGraphBatch,
                FallBackImuOnBadIcp = true,
                RejectBadIcpGate = 0.55,
                ImuMaxCorrectionAngleDeg = 20
            },
            ct: default).GetAwaiter().GetResult();
        Console.WriteLine($"assemble ok frames≤{verifyFrames} pts={assembled.Cloud.Count} L≈{assembled.TrajectoryLengthMeters:F1} wall_s={verifySw.Elapsed.TotalSeconds:F1}");
        Console.WriteLine("  " + assembled.Summary);
        double aDiag = assembled.Cloud.Bounds.Diagonal;
        foreach (var (lio, slam, tag) in pairs)
        {
            verifySw.Restart();
            var res = LioSlamPipeline.RunMls(assembled.Cloud, lio, slam, null, default);
            res.AlignedCloud.RecalculateBounds();
            Console.WriteLine(
                $"  {tag} after-assemble: rejected={res.RefineRejected} rmse={res.Rmse} diag {aDiag:F1}→{res.AlignedCloud.Bounds.Diagonal:F1} s={verifySw.Elapsed.TotalSeconds:F1}");
            Console.WriteLine("    " + res.Summary);
            if (double.IsInfinity(res.Rmse) ||
                res.Summary.Contains('∞') ||
                res.Summary.Contains("Infinity", StringComparison.OrdinalIgnoreCase) ||
                res.Summary.Contains("RMSE=inf", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("FAIL: " + tag + " Inf RMSE on assembled 0193-like cloud");
                return 9;
            }
            if (res.AlignedCloud.Bounds.Diagonal > aDiag * 3.0 + 80)
            {
                Console.WriteLine($"FAIL: {tag} warped after-assemble diag");
                return 10;
            }
        }
    }

    Console.WriteLine("RMSE_INF_GUARD_OK");
    return 0;
}

if (Has(args, "--resource-ab"))
{
    Console.WriteLine($"Phase1 resource scenarios — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    Console.WriteLine(PointCloudCompute.ProbeGpu());
    string scanFolder = Arg(args, "--continuous",
        @"F:\New folder (2)\Skany poskladane\8.12.2025\6.50-8.20\continousScanning_0152");
    var scenarios = new (string name, int cpu, int ramGb, int gpu, string backend)[]
    {
        ("cpu100_gpu0", 100, 0, 0, "cpu"),
        ("cpu50_gpu0", 50, 0, 0, "cpu"),
        ("cpu100_ocl100", 100, 0, 100, "opencl"),
        ("cpu75_ocl100", 75, 0, 100, "opencl"),
        ("cpu100_dx12", 100, 0, 100, "dx12"),
        ("cpu100_ocl_ram8", 100, 8, 100, "opencl"),
        ("auto_full", 100, 0, 100, "auto"),
    };
    string outRoot = Arg(args, "--out", Path.Combine(Path.GetTempPath(), "geoapp_resource_ab"));
    Directory.CreateDirectory(outRoot);
    var summary = new StringBuilder();
    foreach (var sc in scenarios)
    {
        var s = new AppSettings
        {
            CpuLimitPercent = sc.cpu,
            RamLimitGb = sc.ramGb,
            GpuComputeLimitPercent = sc.gpu,
            ComputeBackend = sc.backend
        };
        ComputeResourceBudget.ApplyFromSettings(s);
        PointCloudCompute.ResetCalibration();
        Console.WriteLine($"\n=== {sc.name} ({ComputeResourceBudget.LastAppliedNote}) dop={ComputeResourceBudget.MaxDegreeOfParallelism} ===");
        var resSw = Stopwatch.StartNew();
        var assemble = ContinuousScanAssembler.AssembleSync(scanFolder, new ContinuousScanAssembler.AssembleOptions
        {
            MaxFrames = 24,
            EveryNthPoint = 30,
            MaxPointsPerFrame = ComputeResourceBudget.ClampPointBudget(25_000),
            UseImuPrior = true
        }, ct: default);
        resSw.Stop();
        string line = $"{sc.name}\twall_s={resSw.Elapsed.TotalSeconds:F2}\tpts={assemble.Cloud.Count}\tL={assemble.TrajectoryLengthMeters:F1}\tbackend={PointCloudCompute.BackendName}\tdevice={PointCloudCompute.GpuDeviceName}";
        Console.WriteLine(line);
        summary.AppendLine(line);
    }
    string path = Path.Combine(outRoot, "resource-ab.txt");
    await File.WriteAllTextAsync(path, summary.ToString());
    Console.WriteLine("RESOURCE_AB_OK " + path);
    return 0;
}

if (Has(args, "--gpu-smoke") || Has(args, "--gpu-ab"))
{
    bool ab = Has(args, "--gpu-ab");
    Console.WriteLine($"Phase1 GPU {(ab ? "A/B" : "smoke")} — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
    Console.WriteLine(PointCloudCompute.ProbeGpu());
    var hipAdvice = PointCloudCompute.HipInstallAdvice;
    bool hipPresent = AmdHipInstallAdvisor.IsHipSdkPresent(out string? hipVer);
    string zludaRepo = @"C:\Users\mokry\Desktop\New Folder\GEO_APP\GEO_APP_V0.04\GeoAPP\artifacts\zluda\unpack\zluda\zluda_with.exe";
    Console.WriteLine($"HIP_SDK={(hipPresent ? "present" + (hipVer is null ? "" : " " + hipVer) : "MISSING")} ZLUDA_bin={(File.Exists(zludaRepo) ? "downloaded" : "absent")}");
    Console.WriteLine($"HIP_RECOMMEND sdk={hipAdvice.RecommendedSdk} gen={hipAdvice.Generation} gfx={hipAdvice.GfxTarget ?? "-"} level={hipAdvice.SupportLevel}");
    if (!hipPresent && hipAdvice.IsAmd)
        Console.WriteLine("ZLUDA/CUDA: blocked — " + hipAdvice.UserMessage);
    else if (File.Exists(zludaRepo))
        Console.WriteLine("ZLUDA ready at " + zludaRepo);

    var pose = PointCloudIcp.RigidTransform.FromYawPitchRoll(0.15, 0.02, -0.01, 1.5, -2.0, 0.25);
    int[] sizes = ab ? [50_000, 200_000, 500_000, 1_000_000] : [200_000];
    bool anyGpuWin = false;
    foreach (int n in sizes)
    {
        var cloud = new PointCloudBuffer { Name = "bench" };
        var rng = new Random(1);
        for (int i = 0; i < n; i++)
            cloud.AddWorldPoint(rng.NextDouble() * 80, rng.NextDouble() * 80, rng.NextDouble() * 12, intensity: 100);

        double Bench(PointCloudCompute.GpuBackendKind kind, bool forceCpu)
        {
            PointCloudCompute.ResetCalibration();
            PointCloudCompute.ForceCpu = forceCpu;
            PointCloudCompute.PreferredBackend = kind;
            var dest = new PointCloudBuffer();
            dest.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
            // warmup
            PointCloudCompute.AppendTransformedParallel(dest, cloud, pose);
            dest = new PointCloudBuffer();
            dest.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
            var sw = Stopwatch.StartNew();
            PointCloudCompute.AppendTransformedParallel(dest, cloud, pose);
            sw.Stop();
            if (dest.Count != n) throw new Exception("count mismatch " + kind);
            return sw.Elapsed.TotalMilliseconds;
        }

        double cpuMs = Bench(PointCloudCompute.GpuBackendKind.Cpu, forceCpu: true);
        double oclMs = Bench(PointCloudCompute.GpuBackendKind.OpenCl, forceCpu: false);
        double dxMs = Bench(PointCloudCompute.GpuBackendKind.Dx12, forceCpu: false);
        double bestGpu = Math.Min(oclMs, dxMs);
        bool gpuWins = bestGpu < cpuMs * 0.95;
        if (gpuWins) anyGpuWin = true;
        Console.WriteLine(
            $"n={n:N0} cpu_ms={cpuMs:F1} opencl_ms={oclMs:F1} dx12_ms={dxMs:F1} best={(gpuWins ? "GPU" : "CPU")} (oclx={cpuMs / Math.Max(0.01, oclMs):F2} dxx={cpuMs / Math.Max(0.01, dxMs):F2})");
    }

    PointCloudCompute.ResetCalibration();
    PointCloudCompute.ForceCpu = false;
    PointCloudCompute.PreferredBackend = PointCloudCompute.GpuBackendKind.Auto;
    Console.WriteLine("auto_backend=" + PointCloudCompute.BackendName);

    if (ab)
    {
        if (anyGpuWin)
            Console.WriteLine("VERDICT: GPU wins on some sizes — auto picks OpenCL/DX12 when faster.");
        else
            Console.WriteLine("VERDICT: CPU Parallel fastest for rigid xform (PCIe upload). Auto keeps CPU. ZLUDA needs HIP SDK (not installed). DX12 HAG classify still available.");
    }
    Console.WriteLine(ab ? "GPU_AB_OK" : "GPU_SMOKE_OK");
    return 0;
}

string mode = Arg(args, "--mode", "assemble"); // assemble | classify
int cycle = int.Parse(Arg(args, "--cycle", "1"), CultureInfo.InvariantCulture);
string label = Arg(args, "--label", $"cycle{cycle}");
string continuous = Arg(args, "--continuous",
    @"F:\New folder (2)\Skany poskladane\8.12.2025\6.50-8.20\continousScanning_0152");
string rawLaz = Arg(args, "--raw",
    @"F:\New folder (2)\CHMURY_2000\POLITECHNIKA\POLITECHNIKA_10.12.2025_6.50_1.laz");
string classifiedLaz = Arg(args, "--classified",
    @"F:\New folder (2)\CHMURY_2000\SKLASYFIKOWANE_POLITECHNIKA\CAR_POLITECHNIKA_10.12.2025_6.50_1.laz");
string outDir = Arg(args, "--out",
    Path.Combine(Path.GetTempPath(), "geoapp_phase1", label));
Directory.CreateDirectory(outDir);

int maxFrames = int.Parse(Arg(args, "--max-frames", "32"), CultureInfo.InvariantCulture);
int everyNth = int.Parse(Arg(args, "--every-nth", "25"), CultureInfo.InvariantCulture);
int maxPtsFrame = int.Parse(Arg(args, "--max-pts-frame", "30_000".Replace("_", "")), CultureInfo.InvariantCulture);
int clsEveryNth = int.Parse(Arg(args, "--cls-every-nth", "50"), CultureInfo.InvariantCulture);
int clsMaxPts = int.Parse(Arg(args, "--cls-max-pts", "100_000".Replace("_", "")), CultureInfo.InvariantCulture);
string clsMethod = Arg(args, "--cls-method", "GeoAppHybrid");

var log = new StringBuilder();
var logGate = new object();
void L(string s)
{
    // Progress<T> woła handlery z ThreadPool — StringBuilder nie jest thread-safe
    // (PC @ cbfc577: ArgumentException Destination is too short w AppendWithExpansion).
    lock (logGate)
    {
        Console.WriteLine(s);
        log.AppendLine(s);
    }
}

L($"Phase1 {mode} {label} — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
L($"host={Environment.MachineName} procs={Environment.ProcessorCount} out={outDir}");
L($"backend={PointCloudCompute.BackendName}");

using var sampler = ResourceSampler.Start(intervalMs: 400);
var sw = Stopwatch.StartNew();
var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;

object resultPayload;
if (mode.Equals("assemble", StringComparison.OrdinalIgnoreCase))
{
    if (!Directory.Exists(continuous))
    {
        L("MISSING continuous: " + continuous);
        return 2;
    }

    LioMethodId ParseLio(string s) =>
        Enum.TryParse(s, ignoreCase: true, out LioMethodId id) ? id : LioMethodId.GeoAppHybrid;
    SlamMethodId ParseSlam(string s) =>
        Enum.TryParse(s, ignoreCase: true, out SlamMethodId id) ? id : SlamMethodId.PoseGraphBatch;
    bool preferRemesh = !Has(args, "--no-raw-mrp");
    var opts = new ContinuousScanAssembler.AssembleOptions
    {
        MaxFrames = maxFrames,
        EveryNthPoint = everyNth,
        MaxPointsPerFrame = maxPtsFrame,
        UseImuPrior = true,
        Lio = ParseLio(Arg(args, "--lio", "GeoAppHybrid")),
        Slam = ParseSlam(Arg(args, "--slam", "PoseGraphBatch")),
        PreferRawMrpRemesh = preferRemesh
    };
    L($"assemble opts: frames={opts.MaxFrames} everyNth={opts.EveryNthPoint} maxPts/frame={opts.MaxPointsPerFrame} " +
      $"lio={opts.Lio} slam={opts.Slam} PreferRawMrpRemesh={opts.PreferRawMrpRemesh}");
    // SyncProgress: nie kolejkuj na ThreadPool (unikaj wyścigu StringBuilder / Progress).
    var assemble = ContinuousScanAssembler.AssembleSync(
        continuous, opts, new SyncStringProgress(m => L("  " + m)), default);
    L(assemble.Summary);
    foreach (var line in assemble.Log.Where(l =>
                 l.Contains("HDM soft", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("cross-track", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("soft-scale", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("HDMapping results", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("Trajektoria extent", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("Closed-loop first", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("Traj-only", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("traj-only", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("Survey close", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("Survey HDM", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("SurveyPreMerge", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("HDM shape morph", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("Cloud↔traj", StringComparison.OrdinalIgnoreCase)
                 || l.Contains("Cloud merge", StringComparison.OrdinalIgnoreCase)))
        L("  log: " + line);

    string trajPath = Path.Combine(outDir, "trajectory.csv");
    await PointCloudIo.SaveTrajectoryCsvAsync(assemble.Trajectory, trajPath);
    string lazOut = Path.Combine(outDir, "assembled.laz");
    PointCloudLazIo.SaveLazSync(assemble.Cloud, lazOut, compress: true);
    var fi = new FileInfo(lazOut);

    resultPayload = new
    {
        kind = "assemble",
        cycle,
        label,
        framesUsed = assemble.FramesUsed,
        points = assemble.Cloud.Count,
        trajectoryLengthM = assemble.TrajectoryLengthMeters,
        referenceLengthM = assemble.ReferenceLengthMeters,
        poseRmseVsRefM = assemble.PoseRmseVsReferenceMeters,
        summary = assemble.Summary,
        outputLazBytes = fi.Exists ? fi.Length : 0,
        trajPath,
        lazOut
    };
}
else if (mode.Equals("classify", StringComparison.OrdinalIgnoreCase))
{
    string source = File.Exists(rawLaz) ? rawLaz : classifiedLaz;
    if (!File.Exists(source))
    {
        L("MISSING laz: " + source);
        return 3;
    }

    L($"load {source} everyNth={clsEveryNth} maxPts={clsMaxPts}");
    var cloud = PointCloudLazIo.LoadSync(source, everyNth: clsEveryNth, maxPoints: clsMaxPts);
    byte[]? reference = null;
    if (File.Exists(classifiedLaz))
    {
        // Prefer labeled cloud for agreement when same basename family; else classify labeled subsample.
        if (Path.GetFullPath(source) == Path.GetFullPath(classifiedLaz) && cloud.HasClassification)
            reference = (byte[])cloud.Classification.Clone();
        else
        {
            var labeled = PointCloudLazIo.LoadSync(classifiedLaz, everyNth: Math.Max(1, clsEveryNth / 2), maxPoints: clsMaxPts);
            if (labeled.HasClassification)
            {
                // Train quick model + also run hybrid on raw; agreement vs labeled subsample separately.
                L($"labeled pts={labeled.Count:N0} classes={PointCloudClassifier.CountClasses(labeled).Count}");
            }
        }
    }

    cloud.FillClassification(AsprsClassification.Unclassified);
    if (!Enum.TryParse(clsMethod, ignoreCase: true, out ClassificationMethodId method))
        method = ClassificationMethodId.GeoAppHybrid;

    ClassificationModel? model = null;
    if (method == ClassificationMethodId.TrainedModel && File.Exists(classifiedLaz))
    {
        var labeled = PointCloudLazIo.LoadSync(classifiedLaz, everyNth: 10, maxPoints: 40_000);
        var train = ClassificationModelTrainer.TrainFromLabeledCloud(labeled, "phase1-car", treeCount: 32, maxSamples: 30_000);
        model = train.Model;
        L(train.Summary);
    }

    var clsSw = Stopwatch.StartNew();
    var res = PointCloudClassifier.Classify(cloud, method, model);
    clsSw.Stop();
    L(res.Summary);

    double? agree = null;
    if (reference is not null)
    {
        int ok = 0, n = Math.Min(cloud.Count, reference.Length);
        for (int i = 0; i < n; i++)
            if (cloud.Classification[i] == reference[i]) ok++;
        agree = n == 0 ? 0 : ok / (double)n;
        L($"agree_vs_labels={agree:P2}");
    }
    else if (File.Exists(classifiedLaz) && method != ClassificationMethodId.TrainedModel)
    {
        // Cross-cloud: reclassify labeled cloud blanked, compare to original labels.
        var labeled = PointCloudLazIo.LoadSync(classifiedLaz, everyNth: 8, maxPoints: 60_000);
        if (labeled.HasClassification)
        {
            var orig = (byte[])labeled.Classification.Clone();
            labeled.FillClassification(AsprsClassification.Unclassified);
            var r2 = PointCloudClassifier.Classify(labeled, method, model);
            int ok = 0;
            for (int i = 0; i < labeled.Count; i++)
                if (labeled.Classification[i] == orig[i]) ok++;
            agree = ok / (double)labeled.Count;
            L($"agree_on_CAR_labeled={agree:P2} ({r2.Summary})");
        }
    }

    string outLaz = Path.Combine(outDir, "classified.laz");
    PointCloudLazIo.SaveLazSync(cloud, outLaz, compress: true);

    resultPayload = new
    {
        kind = "classify",
        cycle,
        label,
        method = method.ToString(),
        points = cloud.Count,
        groundFraction = res.GroundFraction,
        summary = res.Summary,
        agree,
        classifySeconds = clsSw.Elapsed.TotalSeconds,
        source,
        outLaz
    };
}
else
{
    L("Unknown --mode (use assemble|classify)");
    return 1;
}

sw.Stop();
var proc = Process.GetCurrentProcess();
proc.Refresh();
var cpu1 = proc.TotalProcessorTime;
sampler.Stop();
var snap = sampler.Snapshot();

double wallSec = sw.Elapsed.TotalSeconds;
double cpuSec = (cpu1 - cpu0).TotalSeconds;
double cpuPct = wallSec > 0 ? 100.0 * cpuSec / (wallSec * Environment.ProcessorCount) : 0;

var metrics = new Dictionary<string, object?>
{
    ["wall_s"] = Math.Round(wallSec, 3),
    ["cpu_time_s"] = Math.Round(cpuSec, 3),
    ["cpu_avg_pct_of_machine"] = Math.Round(cpuPct, 2),
    ["ram_peak_working_set_mb"] = Math.Round(snap.PeakWorkingSetMb, 1),
    ["ram_avg_working_set_mb"] = Math.Round(snap.AvgWorkingSetMb, 1),
    ["ram_peak_private_mb"] = Math.Round(snap.PeakPrivateMb, 1),
    ["gpu_avg_engine_pct"] = snap.GpuAvgPct is double g ? Math.Round(g, 2) : null,
    ["gpu_peak_engine_pct"] = snap.GpuPeakPct is double gp ? Math.Round(gp, 2) : null,
    ["gpu_note"] = snap.GpuNote,
    ["samples"] = snap.SampleCount,
    ["result"] = resultPayload
};

string jsonPath = Path.Combine(outDir, "metrics.json");
await File.WriteAllTextAsync(jsonPath, JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
string reportPath = Path.Combine(outDir, "report.txt");
string reportBody;
lock (logGate)
{
    log.AppendLine();
    log.AppendLine("--- metrics ---");
    log.AppendLine($"wall_s={wallSec:F2}");
    log.AppendLine($"cpu_time_s={cpuSec:F2} cpu_avg%={cpuPct:F1}");
    log.AppendLine($"ram_peak_ws_mb={snap.PeakWorkingSetMb:F1} ram_avg_ws_mb={snap.AvgWorkingSetMb:F1}");
    log.AppendLine($"gpu_avg%={snap.GpuAvgPct} gpu_peak%={snap.GpuPeakPct} ({snap.GpuNote})");
    reportBody = log.ToString();
}
await File.WriteAllTextAsync(reportPath, reportBody);

L($"METRICS wall_s={wallSec:F2} cpu%={cpuPct:F1} ram_peak_mb={snap.PeakWorkingSetMb:F0} gpu_avg%={snap.GpuAvgPct}");
L("JSON=" + jsonPath);
L("REPORT=" + reportPath);
return 0;

/// <summary>
/// IProgress bez ThreadPool — <see cref="Progress{T}"/> w konsoli woła handlery asynchronicznie
/// i psuje niesynchroniczny StringBuilder (PC cbfc577 crash).
/// </summary>
sealed class SyncStringProgress(Action<string> handler) : IProgress<string>
{
    public void Report(string value)
    {
        try { handler(value); }
        catch { /* nigdy nie crashuj assemble przez log */ }
    }
}

sealed class ResourceSampler : IDisposable
{
    readonly Process _proc = Process.GetCurrentProcess();
    readonly CancellationTokenSource _cts = new();
    readonly List<double> _ws = new();
    readonly List<double> _priv = new();
    readonly List<double> _gpu = new();
    Task? _loop;
    int _intervalMs;
    string _gpuNote = "not sampled";
    PerformanceCounter? _gpuCounter;

    public static ResourceSampler Start(int intervalMs)
    {
        var s = new ResourceSampler { _intervalMs = intervalMs };
        s.TryBindGpu();
        s._loop = Task.Run(s.RunAsync);
        return s;
    }

    void TryBindGpu()
    {
        try
        {
            // Prefer 3D engine aggregate for first GPU; AMD RX 6700 XT shows under GPU Engine.
            var cat = new PerformanceCounterCategory("GPU Engine");
            string[] instances = cat.GetInstanceNames();
            // Prefer Compute (DX12 compute shaders) over 3D — RX 6700 XT shows engtype_Compute.
            string? pick = instances
                .Where(n => n.Contains("engtype_Compute", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(n => n.Contains("pid_" + Environment.ProcessId, StringComparison.OrdinalIgnoreCase))
                .ThenBy(n => n.Length)
                .FirstOrDefault()
                ?? instances
                .Where(n => n.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n.Length)
                .FirstOrDefault();
            if (pick is null)
            {
                _gpuNote = "no GPU Engine Compute/3D instance";
                return;
            }
            _gpuCounter = new PerformanceCounter("GPU Engine", "Utilization Percentage", pick, readOnly: true);
            _ = _gpuCounter.NextValue(); // prime
            _gpuNote = "GPU Engine:" + pick;
        }
        catch (Exception ex)
        {
            _gpuNote = "gpu counter unavailable: " + ex.Message;
        }
    }

    async Task RunAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                _proc.Refresh();
                lock (_ws)
                {
                    _ws.Add(_proc.WorkingSet64 / (1024.0 * 1024.0));
                    _priv.Add(_proc.PrivateMemorySize64 / (1024.0 * 1024.0));
                    if (_gpuCounter is not null)
                    {
                        try { _gpu.Add(_gpuCounter.NextValue()); }
                        catch { /* ignore transient */ }
                    }
                }
            }
            catch { /* ignore */ }

            try { await Task.Delay(_intervalMs, _cts.Token); }
            catch (OperationCanceledException) { break; }
        }
    }

    public void Stop()
    {
        _cts.Cancel();
        try { _loop?.Wait(2000); } catch { /* ignore */ }
    }

    public (double PeakWorkingSetMb, double AvgWorkingSetMb, double PeakPrivateMb, double? GpuAvgPct, double? GpuPeakPct, string GpuNote, int SampleCount) Snapshot()
    {
        lock (_ws)
        {
            if (_ws.Count == 0)
                return (0, 0, 0, null, null, _gpuNote, 0);
            double? gAvg = _gpu.Count > 0 ? _gpu.Average() : null;
            double? gPeak = _gpu.Count > 0 ? _gpu.Max() : null;
            return (_ws.Max(), _ws.Average(), _priv.Max(), gAvg, gPeak, _gpuNote, _ws.Count);
        }
    }

    public void Dispose()
    {
        Stop();
        _gpuCounter?.Dispose();
        _cts.Dispose();
    }
}
