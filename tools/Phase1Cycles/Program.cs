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
        }, null, default);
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
void L(string s)
{
    Console.WriteLine(s);
    log.AppendLine(s);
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

    var opts = new ContinuousScanAssembler.AssembleOptions
    {
        MaxFrames = maxFrames,
        EveryNthPoint = everyNth,
        MaxPointsPerFrame = maxPtsFrame,
        UseImuPrior = true,
        Lio = LioMethodId.GeoAppHybrid,
        Slam = SlamMethodId.PoseGraphBatch
    };
    L($"assemble opts: frames={opts.MaxFrames} everyNth={opts.EveryNthPoint} maxPts/frame={opts.MaxPointsPerFrame}");
    var assemble = ContinuousScanAssembler.AssembleSync(
        continuous, opts, new Progress<string>(m => L("  " + m)), default);
    L(assemble.Summary);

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
log.AppendLine();
log.AppendLine("--- metrics ---");
log.AppendLine($"wall_s={wallSec:F2}");
log.AppendLine($"cpu_time_s={cpuSec:F2} cpu_avg%={cpuPct:F1}");
log.AppendLine($"ram_peak_ws_mb={snap.PeakWorkingSetMb:F1} ram_avg_ws_mb={snap.AvgWorkingSetMb:F1}");
log.AppendLine($"gpu_avg%={snap.GpuAvgPct} gpu_peak%={snap.GpuPeakPct} ({snap.GpuNote})");
await File.WriteAllTextAsync(reportPath, log.ToString());

L($"METRICS wall_s={wallSec:F2} cpu%={cpuPct:F1} ram_peak_mb={snap.PeakWorkingSetMb:F0} gpu_avg%={snap.GpuAvgPct}");
L("JSON=" + jsonPath);
L("REPORT=" + reportPath);
return 0;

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
