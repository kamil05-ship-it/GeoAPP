using System;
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
/// - Windows: DX12 ComputeSharp — AMD (RX 6700 XT), NVIDIA, Intel bez CUDA/ROCm.
///   To jest warstwa vendor-neutral na Windows (nie port CUDA; ZLUDA/HIP zbędne dla tych kernelów).
/// - Linux RID / brak DX12: CPU Parallel (jak wcześniej).
/// - Próg MinPointsForGpu — poniżej GPU upload nie opłaca się vs Parallel.For.
/// </summary>
public static class PointCloudCompute
{
    static string? _backendCached;

    public static string BackendName => _backendCached ??= ResolveBackendName();

    public static bool GpuAvailable
    {
        get
        {
#if GEOAPP_GPU_DX12
            return PointCloudGpuDx12.IsAvailable;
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
            return PointCloudGpuDx12.DeviceName;
#else
            return "(CPU-only build)";
#endif
        }
    }

    static string ResolveBackendName()
    {
#if GEOAPP_GPU_DX12
        if (PointCloudGpuDx12.IsAvailable)
            return "DX12 ComputeSharp (" + PointCloudGpuDx12.DeviceName + ")";
#endif
        return "CPU Parallel";
    }

    /// <summary>
    /// Równoległa transformacja chmury do nowego bufora (world → transform → SoA).
    /// Dla dowolnego Func zostaje CPU; dla sztywnych pose użyj <see cref="AppendTransformedParallel"/>.
    /// </summary>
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

        Parallel.For(0, n, new ParallelOptions { CancellationToken = ct }, i =>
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

    /// <summary>
    /// Sztywna transformacja (ICP pose) → dopisanie do dest.
    /// Preferuje DX12 GPU gdy dostępne i n ≥ progu; inaczej CPU Parallel.
    /// </summary>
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
        usedGpu = PointCloudGpuDx12.TryRigidTransform(
            src, pose.Yaw, pose.Pitch, pose.Roll, pose.Tx, pose.Ty, pose.Tz, wx, wy, wz, ct);
#endif
        if (!usedGpu)
        {
            Parallel.For(0, n, new ParallelOptions { CancellationToken = ct }, i =>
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

    /// <summary>Eksport probe dla smoke / Phase1Cycles.</summary>
    public static string ProbeGpu()
    {
#if GEOAPP_GPU_DX12
        return PointCloudGpuDx12.ProbeSummary();
#else
        return "CPU-only build (GEOAPP_GPU_DX12 off)";
#endif
    }
}
