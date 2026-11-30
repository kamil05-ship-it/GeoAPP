using System;
using System.Threading.Tasks;
using GeoAPP.Models;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Egzekwuje limity CPU / RAM / GPU z <see cref="AppSettings"/> dla jobów chmury.
/// Dwa tryby użytkownika: <b>native</b> (OpenCL) i <b>emu</b> (DX12 ComputeSharp).
/// </summary>
public static class ComputeResourceBudget
{
    public const string ModeNative = "native";
    public const string ModeEmu = "emu";

    static readonly object Gate = new();
    static int _cpuLimitPercent = 100;
    static int _ramLimitGb;
    static int _gpuLimitPercent = 100;
    static string _computeBackend = ModeNative;
    static string _lastAppliedNote = "defaults";

    public static int CpuLimitPercent => _cpuLimitPercent;
    public static int RamLimitGb => _ramLimitGb;
    public static int GpuLimitPercent => _gpuLimitPercent;
    public static string ComputeBackend => _computeBackend;
    public static string LastAppliedNote => _lastAppliedNote;

    /// <summary>Normalizacja legacy (auto/opencl/dx12) → native|emu|cpu.</summary>
    public static string NormalizeMode(string? raw)
    {
        string v = (raw ?? ModeNative).Trim().ToLowerInvariant();
        return v switch
        {
            "native" or "opencl" or "ocl" or "auto" => ModeNative,
            "emu" or "dx12" or "d3d12" or "portable" or "emulation" => ModeEmu,
            "cpu" => "cpu",
            _ => ModeNative
        };
    }

    public static void ApplyFromSettings(AppSettings s)
    {
        lock (Gate)
        {
            _cpuLimitPercent = Math.Clamp(s.CpuLimitPercent, 1, 100);
            _ramLimitGb = Math.Max(0, s.RamLimitGb);
            _gpuLimitPercent = Math.Clamp(s.GpuComputeLimitPercent, 0, 100);
            _computeBackend = NormalizeMode(s.ComputeBackend);
            // zapisz znormalizowane id z powrotem (UI / JSON spójne)
            s.ComputeBackend = _computeBackend;
            _lastAppliedNote =
                $"cpu={_cpuLimitPercent}% ram={(_ramLimitGb == 0 ? "max" : _ramLimitGb + "GB")} gpu={_gpuLimitPercent}% mode={_computeBackend}";
        }

        PointCloudCompute.ForceCpu = _gpuLimitPercent == 0 || _computeBackend == "cpu";
        PointCloudCompute.PreferredBackend = _computeBackend switch
        {
            ModeNative => PointCloudCompute.GpuBackendKind.OpenCl,
            ModeEmu => PointCloudCompute.GpuBackendKind.Dx12,
            "cpu" => PointCloudCompute.GpuBackendKind.Cpu,
            _ => PointCloudCompute.GpuBackendKind.OpenCl
        };
        PointCloudCompute.ResetCalibration();
    }

    public static void ReloadFromDisk()
    {
        try { ApplyFromSettings(SettingsManager.LoadSettings()); }
        catch { /* keep previous */ }
    }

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

    public static bool AllowGpuCompute => _gpuLimitPercent > 0 && _computeBackend != "cpu";

    public static int MaxPointsBudget
    {
        get
        {
            if (_ramLimitGb <= 0) return int.MaxValue;
            long bytes = (long)_ramLimitGb * 1024L * 1024L * 1024L;
            long usable = (long)(bytes * 0.75);
            long pts = usable / 64L;
            return (int)Math.Clamp(pts, 50_000, int.MaxValue);
        }
    }

    public static int ClampPointBudget(int requested) =>
        MaxPointsBudget == int.MaxValue ? requested : Math.Min(requested, MaxPointsBudget);

    public static string UserFacingLabel => _computeBackend switch
    {
        ModeEmu => "Emulacja DX12 (ComputeSharp)",
        "cpu" => "CPU Parallel",
        _ => "Natywny OpenCL"
    };
}
