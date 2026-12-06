using System.Collections.Generic;
using GeoAPP.Models.Geoportale;

namespace GeoAPP.Models;

public class AppSettings
{
    // Ustawienia okna
    public double WindowWidth { get; set; } = 1024;
    public double WindowHeight { get; set; } = 768;
    public bool IsFullScreen { get; set; } = false;
    public string SelectedMonitorId { get; set; } = "";

    // Limity sprzętowe — egzekwowane przez ComputeResourceBudget (CPU Parallel / OpenCL / DX12)
    public int CpuLimitPercent { get; set; } = 100; // 100 = Max wątków
    public int RamLimitGb { get; set; } = 0;        // 0 = Max dostępny (soft budget punktów)
    /// <summary>0 = wyłącz GPU compute (CPU only); 100 = pełny OpenCL/DX12.</summary>
    public int GpuComputeLimitPercent { get; set; } = 100;
    /// <summary>
    /// Tryb compute: <c>native</c> (OpenCL — AMD APP / Adreno Snapdragon; domyślny)
    /// lub <c>emu</c> (DX12 ComputeSharp / WARP).
    /// Legacy: auto/opencl → native, dx12 → emu, cpu → cpu.
    /// </summary>
    public string ComputeBackend { get; set; } = "native";
    public int GpuMaxFps { get; set; } = 60;
    public bool IsGpuFpsLimitEnabled { get; set; } = true;
    public bool IsVSyncEnabled { get; set; } = false;
    public string LanguageCode { get; set; } = "pl-PL";
    public string DecimalSeparator { get; set; } = ",";

    /// <summary>Opcjonalny klucz API do usług sieciowych (WFS/WMS) — bez hardcode w kodzie.</summary>
    public string NetworkApiKey { get; set; } = "";

    /// <summary>
    /// Poświadczenia geoportali powiatowych (login / API key per portal) — lokalnie w appsettings, bez hardcode.
    /// </summary>
    public List<PowiatPortalCredential> PowiatPortalCredentials { get; set; } = new();
}