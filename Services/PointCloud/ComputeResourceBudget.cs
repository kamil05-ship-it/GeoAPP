using System;
using System.Threading.Tasks;
using GeoAPP.Models;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Egzekwuje limity CPU / RAM / GPU z <see cref="AppSettings"/> dla jobów chmury.
/// Slider GPU % = ile „mocy” compute (0 = off/CPU, 100 = pełny OpenCL/DX12).
/// </summary>
public static class ComputeResourceBudget
{
    static readonly object Gate = new();
    static int _cpuLimitPercent = 100;
    static int _ramLimitGb; // 0 = bez limitu
    static int _gpuLimitPercent = 100;
    static string _computeBackend = "auto"; // auto|opencl|dx12|cpu
    static string _lastAppliedNote = "defaults";

    public static int CpuLimitPercent => _cpuLimitPercent;
    public static int RamLimitGb => _ramLimitGb;
    public static int GpuLimitPercent => _gpuLimitPercent;
    public static string ComputeBackend => _computeBackend;
    public static string LastAppliedNote => _lastAppliedNote;

    public static void ApplyFromSettings(AppSettings s)
    {
        lock (Gate)
        {
            _cpuLimitPercent = Math.Clamp(s.CpuLimitPercent, 1, 100);
            _ramLimitGb = Math.Max(0, s.RamLimitGb);
            _gpuLimitPercent = Math.Clamp(s.GpuComputeLimitPercent, 0, 100);
            _computeBackend = string.IsNullOrWhiteSpace(s.ComputeBackend) ? "auto" : s.ComputeBackend.Trim().ToLowerInvariant();
            _lastAppliedNote =
                $"cpu={_cpuLimitPercent}% ram={(_ramLimitGb == 0 ? "max" : _ramLimitGb + "GB")} gpu={_gpuLimitPercent}% backend={_computeBackend}";
        }

        // Sync live compute path
        PointCloudCompute.ForceCpu = _gpuLimitPercent == 0 || _computeBackend == "cpu";
        PointCloudCompute.PreferredBackend = _computeBackend switch
        {
            "opencl" or "ocl" => PointCloudCompute.GpuBackendKind.OpenCl,
            "dx12" or "d3d12" => PointCloudCompute.GpuBackendKind.Dx12,
            "cpu" => PointCloudCompute.GpuBackendKind.Cpu,
            _ => PointCloudCompute.GpuBackendKind.Auto
        };
        PointCloudCompute.ResetCalibration();
    }

    public static void ReloadFromDisk()
    {
        try { ApplyFromSettings(SettingsManager.LoadSettings()); }
        catch { /* keep previous */ }
    }

    /// <summary>MaxDegreeOfParallelism z limitu CPU % (min 1).</summary>
    public static int MaxDegreeOfParallelism
    {
        get
        {
            int procs = Math.Max(1, Environment.ProcessorCount);
            int n = (int)Math.Round(procs * (_cpuLimitPercent / 100.0));
            return Math.Clamp(n, 1, procs);
        }
    }

    public static ParallelOptions ParallelOptions(System.Threading.CancellationToken ct = default) => new()
    {
        MaxDegreeOfParallelism = MaxDegreeOfParallelism,
        CancellationToken = ct
    };

    /// <summary>Czy wolno użyć GPU compute (OpenCL/DX12) przy obecnym suwaku.</summary>
    public static bool AllowGpuCompute => _gpuLimitPercent > 0 && _computeBackend != "cpu";

    /// <summary>
    /// Soft limit RAM: ile punktów (przybliżenie) wolno trzymać w jobie.
    /// ~48 B/pkt SoA float xyz+i + overhead → używamy 64 B.
    /// </summary>
    public static int MaxPointsBudget
    {
        get
        {
            if (_ramLimitGb <= 0) return int.MaxValue;
            long bytes = (long)_ramLimitGb * 1024L * 1024L * 1024L;
            // zostaw ~25% na OS / inne bufory
            long usable = (long)(bytes * 0.75);
            long pts = usable / 64L;
            return (int)Math.Clamp(pts, 50_000, int.MaxValue);
        }
    }

    public static int ClampPointBudget(int requested) =>
        MaxPointsBudget == int.MaxValue ? requested : Math.Min(requested, MaxPointsBudget);
}
