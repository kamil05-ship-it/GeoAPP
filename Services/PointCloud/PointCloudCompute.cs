using System;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Backend obliczeń na chmurze (transformacje / warpy).
///
/// GPU — dlaczego NIE w 0.3.x (zostajemy przy CPU Parallel):
/// 1) ComputeSharp = DX12 / Windows-only → psuje oficjalne buildy Linux (release.yml).
/// 2) Silk.NET OpenGL point sprites wymaga osobnego kontekstu GL poza WriteableBitmap
///    Avalonia (cross-platform interop + shadery + fallback software) — duża zmiana toru
///    viewportu; kandydat na późniejszy 0.3.x / 0.4, nie bezpieczny drop-in tutaj.
/// 3) OpenCL / ILGPU = natywne runtime (CUDA/OpenCL) spoza domyślnego pakietu Avalonia;
///    CI i maszyny bez GPU i tak wracają do CPU.
///
/// Dlatego hotspoty (warp punktów, georef, append po ICP) idą przez Parallel.For na CPU —
/// ten sam kod działa na Windows i Linux bez dodatkowych zależności.
/// </summary>
public static class PointCloudCompute
{
    public const string BackendName = "CPU Parallel (GPU odłożone — patrz komentarz klasy)";

    /// <summary>
    /// Równoległa transformacja chmury do nowego bufora (world → transform → SoA).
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
                    $"Transformacja CPU Parallel {i:N0}/{n:N0}…", frac, "transform");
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
    /// Równoległe zastosowanie sztywnej transformacji (ICP pose) → dopisanie do dest.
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
        Parallel.For(0, n, new ParallelOptions { CancellationToken = ct }, i =>
        {
            double x = src.OriginX + src.X[i];
            double y = src.OriginY + src.Y[i];
            double z = src.OriginZ + src.Z[i];
            pose.Apply(x, y, z, out wx[i], out wy[i], out wz[i]);
        });

        for (int i = 0; i < n; i++)
        {
            dest.AddWorldPoint(wx[i], wy[i], wz[i], src.Intensity[i], src.R[i], src.G[i], src.B[i],
                src.HasTime ? src.Time![i] : null,
                src.HasClassification ? src.Classification[i] : null);
        }
    }
}
