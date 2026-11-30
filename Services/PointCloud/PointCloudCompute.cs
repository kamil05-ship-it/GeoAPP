using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
#if GEOAPP_GPU_DX12
using GeoAPP.Services.PointCloud.Gpu;
#endif

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Backend obliczeń na chmurze (transformacje / warpy).
///
/// GPU (0.7.2+):
/// - Windows: OpenCL (AMD APP / NVIDIA / Intel) + DX12 ComputeSharp.
/// - Auto-kalibracja: jeśli GPU &lt; CPU na rigid transform → zostaje CPU Parallel.
/// - ZLUDA/CUDA wymagają HIP SDK + kerneli CUDA — na tym PC HIP nieobecny; OpenCL jest natywne.
/// - Linux RID: CPU Parallel.
/// </summary>
public static class PointCloudCompute
{
    public enum GpuBackendKind { Auto, Cpu, OpenCl, Dx12 }

    static string? _backendCached;
    static bool _calibrated;
    static GpuBackendKind _chosen = GpuBackendKind.Cpu;

    /// <summary>GEOAPP_FORCE_CPU=1 — wymusza CPU. GEOAPP_GPU=opencl|dx12|auto|cpu.</summary>
    public static bool ForceCpu { get; set; } =
        string.Equals(Environment.GetEnvironmentVariable("GEOAPP_FORCE_CPU"), "1", StringComparison.Ordinal)
        || string.Equals(Environment.GetEnvironmentVariable("GEOAPP_FORCE_CPU"), "true", StringComparison.OrdinalIgnoreCase);

    public static GpuBackendKind PreferredBackend { get; set; } = ParsePreferred(
        Environment.GetEnvironmentVariable("GEOAPP_GPU"));

    static GpuBackendKind ParsePreferred(string? v) => (v ?? "auto").Trim().ToLowerInvariant() switch
    {
        "cpu" => GpuBackendKind.Cpu,
        "opencl" or "ocl" => GpuBackendKind.OpenCl,
        "dx12" or "d3d12" => GpuBackendKind.Dx12,
        _ => GpuBackendKind.Auto
    };

    public static string BackendName
    {
        get
        {
            if (ForceCpu || PreferredBackend == GpuBackendKind.Cpu) return "CPU Parallel (forced)";
            EnsureCalibrated();
            return _backendCached ??= Describe(_chosen);
        }
    }

    public static bool GpuAvailable
    {
        get
        {
            if (ForceCpu) return false;
#if GEOAPP_GPU_DX12
            return PointCloudGpuOpenCl.IsAvailable || PointCloudGpuDx12.IsAvailable;
#else
            return false;
#endif
        }
    }

    public static string GpuDeviceName
    {
        get
        {
#if GEOAPP_GPU_DX12
            if (PointCloudGpuOpenCl.IsAvailable) return "OpenCL:" + PointCloudGpuOpenCl.DeviceName;
            if (PointCloudGpuDx12.IsAvailable) return "DX12:" + PointCloudGpuDx12.DeviceName;
#endif
            return "(CPU-only)";
        }
    }

    static string Describe(GpuBackendKind k) => k switch
    {
#if GEOAPP_GPU_DX12
        GpuBackendKind.OpenCl => "OpenCL (" + PointCloudGpuOpenCl.DeviceName + ")",
        GpuBackendKind.Dx12 => "DX12 ComputeSharp (" + PointCloudGpuDx12.DeviceName + ")",
#endif
        _ => "CPU Parallel"
    };

    static void EnsureCalibrated()
    {
        if (_calibrated) return;
        lock (typeof(PointCloudCompute))
        {
            if (_calibrated) return;
#if GEOAPP_GPU_DX12
            if (PreferredBackend == GpuBackendKind.OpenCl && PointCloudGpuOpenCl.IsAvailable)
                _chosen = GpuBackendKind.OpenCl;
            else if (PreferredBackend == GpuBackendKind.Dx12 && PointCloudGpuDx12.IsAvailable)
                _chosen = GpuBackendKind.Dx12;
            else if (PreferredBackend == GpuBackendKind.Cpu || ForceCpu)
                _chosen = GpuBackendKind.Cpu;
            else
                _chosen = CalibrateAuto();
#else
            _chosen = GpuBackendKind.Cpu;
#endif
            _backendCached = Describe(_chosen);
            _calibrated = true;
        }
    }

#if GEOAPP_GPU_DX12
    /// <summary>Krótki microbench 200k pkt — wybór OpenCL / DX12 / CPU.</summary>
    static GpuBackendKind CalibrateAuto()
    {
        var cloud = new PointCloudBuffer { Name = "calib" };
        var rng = new Random(3);
        for (int i = 0; i < 200_000; i++)
            cloud.AddWorldPoint(rng.NextDouble() * 40, rng.NextDouble() * 40, rng.NextDouble() * 5);
        var pose = PointCloudIcp.RigidTransform.FromYawPitchRoll(0.1, 0.02, -0.01, 1, -1, 0.2);

        double cpuMs = TimeCpu(cloud, pose);
        double oclMs = PointCloudGpuOpenCl.IsAvailable ? TimeOpenCl(cloud, pose) : double.PositiveInfinity;
        double dxMs = PointCloudGpuDx12.IsAvailable ? TimeDx12(cloud, pose) : double.PositiveInfinity;

        // GPU musi wygrać o ≥5% — inaczej CPU (upload overhead).
        double bestGpu = Math.Min(oclMs, dxMs);
        if (bestGpu < cpuMs * 0.95)
            return oclMs <= dxMs ? GpuBackendKind.OpenCl : GpuBackendKind.Dx12;
        return GpuBackendKind.Cpu;
    }

    static double TimeCpu(PointCloudBuffer cloud, PointCloudIcp.RigidTransform pose)
    {
        var wx = new double[cloud.Count];
        var wy = new double[cloud.Count];
        var wz = new double[cloud.Count];
        var sw = Stopwatch.StartNew();
        Parallel.For(0, cloud.Count, i =>
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            pose.Apply(x, y, z, out wx[i], out wy[i], out wz[i]);
        });
        sw.Stop();
        return sw.Elapsed.TotalMilliseconds;
    }

    static double TimeOpenCl(PointCloudBuffer cloud, PointCloudIcp.RigidTransform pose)
    {
        var wx = new double[cloud.Count];
        var wy = new double[cloud.Count];
        var wz = new double[cloud.Count];
        PointCloudGpuOpenCl.TryRigidTransform(cloud, pose.Yaw, pose.Pitch, pose.Roll, pose.Tx, pose.Ty, pose.Tz, wx, wy, wz);
        var sw = Stopwatch.StartNew();
        bool ok = PointCloudGpuOpenCl.TryRigidTransform(cloud, pose.Yaw, pose.Pitch, pose.Roll, pose.Tx, pose.Ty, pose.Tz, wx, wy, wz);
        sw.Stop();
        return ok ? sw.Elapsed.TotalMilliseconds : double.PositiveInfinity;
    }

    static double TimeDx12(PointCloudBuffer cloud, PointCloudIcp.RigidTransform pose)
    {
        var wx = new double[cloud.Count];
        var wy = new double[cloud.Count];
        var wz = new double[cloud.Count];
        PointCloudGpuDx12.TryRigidTransform(cloud, pose.Yaw, pose.Pitch, pose.Roll, pose.Tx, pose.Ty, pose.Tz, wx, wy, wz);
        var sw = Stopwatch.StartNew();
        bool ok = PointCloudGpuDx12.TryRigidTransform(cloud, pose.Yaw, pose.Pitch, pose.Roll, pose.Tx, pose.Ty, pose.Tz, wx, wy, wz);
        sw.Stop();
        return ok ? sw.Elapsed.TotalMilliseconds : double.PositiveInfinity;
    }
#endif

    public static PointCloudBuffer TransformParallel(
        PointCloudBuffer source,
        Func<double, double, double, (double X, double Y, double Z)> transform,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        int n = source.Count;
        var dest = new PointCloudBuffer
        {
            Name = source.Name + "_xf",
            SourcePath = source.SourcePath,
            ScannerKind = source.ScannerKind
        };
        if (n == 0) return dest;

        var wx = new double[n];
        var wy = new double[n];
        var wz = new double[n];
        int reportEvery = Math.Max(1, n / 40);

        Parallel.For(0, n, ComputeResourceBudget.ParallelOptions(ct), i =>
        {
            double x = source.OriginX + source.X[i];
            double y = source.OriginY + source.Y[i];
            double z = source.OriginZ + source.Z[i];
            var (tx, ty, tz) = transform(x, y, z);
            wx[i] = tx;
            wy[i] = ty;
            wz[i] = tz;

            if (progress is not null && i % reportEvery == 0)
            {
                double frac = 0.15 + 0.8 * (i / (double)Math.Max(1, n - 1));
                PointCloudProgress.Report(progress,
                    $"Transformacja {BackendName} {i:N0}/{n:N0}…", frac, "transform");
            }
        });

        dest.SetOrigin(wx[0], wy[0], wz[0]);
        dest.EnsureCapacity(n);
        for (int i = 0; i < n; i++)
        {
            dest.AddLocalPoint(
                (float)(wx[i] - dest.OriginX),
                (float)(wy[i] - dest.OriginY),
                (float)(wz[i] - dest.OriginZ),
                source.Intensity[i], source.R[i], source.G[i], source.B[i],
                source.HasTime ? source.Time![i] : null);
        }

        dest.Trim();
        PointCloudProgress.Report(progress,
            $"Transformacja zakończona ({n:N0} pkt, {BackendName}).", 1, "transform");
        return dest;
    }

    public static void AppendTransformedParallel(
        PointCloudBuffer dest,
        PointCloudBuffer src,
        PointCloudIcp.RigidTransform pose,
        CancellationToken ct = default)
    {
        int n = src.Count;
        if (n == 0) return;

        if (!dest.HasOrigin && src.HasOrigin)
            dest.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);

        var wx = new double[n];
        var wy = new double[n];
        var wz = new double[n];

        bool usedGpu = false;
#if GEOAPP_GPU_DX12
        if (!ForceCpu && PreferredBackend != GpuBackendKind.Cpu && ComputeResourceBudget.AllowGpuCompute)
        {
            EnsureCalibrated();
            usedGpu = _chosen switch
            {
                GpuBackendKind.OpenCl => PointCloudGpuOpenCl.TryRigidTransform(
                    src, pose.Yaw, pose.Pitch, pose.Roll, pose.Tx, pose.Ty, pose.Tz, wx, wy, wz, ct),
                GpuBackendKind.Dx12 => PointCloudGpuDx12.TryRigidTransform(
                    src, pose.Yaw, pose.Pitch, pose.Roll, pose.Tx, pose.Ty, pose.Tz, wx, wy, wz, ct),
                _ => false
            };
            // Explicit preference still tries even if auto chose CPU
            if (!usedGpu && PreferredBackend == GpuBackendKind.OpenCl)
                usedGpu = PointCloudGpuOpenCl.TryRigidTransform(
                    src, pose.Yaw, pose.Pitch, pose.Roll, pose.Tx, pose.Ty, pose.Tz, wx, wy, wz, ct);
            if (!usedGpu && PreferredBackend == GpuBackendKind.Dx12)
                usedGpu = PointCloudGpuDx12.TryRigidTransform(
                    src, pose.Yaw, pose.Pitch, pose.Roll, pose.Tx, pose.Ty, pose.Tz, wx, wy, wz, ct);
        }
#endif
        if (!usedGpu)
        {
            Parallel.For(0, n, ComputeResourceBudget.ParallelOptions(ct), i =>
            {
                double x = src.OriginX + src.X[i];
                double y = src.OriginY + src.Y[i];
                double z = src.OriginZ + src.Z[i];
                pose.Apply(x, y, z, out wx[i], out wy[i], out wz[i]);
            });
        }

        for (int i = 0; i < n; i++)
        {
            dest.AddWorldPoint(wx[i], wy[i], wz[i], src.Intensity[i], src.R[i], src.G[i], src.B[i],
                src.HasTime ? src.Time![i] : null,
                src.HasClassification ? src.Classification[i] : null);
        }
    }

    public static string ProbeGpu()
    {
#if GEOAPP_GPU_DX12
        return PointCloudGpuOpenCl.ProbeSummary() + " | " + PointCloudGpuDx12.ProbeSummary();
#else
        return "CPU-only build (GEOAPP_GPU_DX12 off)";
#endif
    }

    /// <summary>Reset kalibracji (A/B harness).</summary>
    public static void ResetCalibration()
    {
        _calibrated = false;
        _backendCached = null;
        _chosen = GpuBackendKind.Cpu;
    }
}
