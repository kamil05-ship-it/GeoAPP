using System;
using System.Runtime.InteropServices;
using System.Text;

namespace GeoAPP.Services.Platform;

/// <summary>
/// Detekcja platformy (Windows ARM64 / Snapdragon) i ograniczeń natywnych zależności.
/// Używane przez GPU compute, About/UI i soft-fallback GDAL.
/// </summary>
public static class PlatformCapabilities
{
    public static Architecture ProcessArchitecture => RuntimeInformation.ProcessArchitecture;

    public static bool IsArm64 => ProcessArchitecture == Architecture.Arm64;

    public static bool IsWindows => OperatingSystem.IsWindows();

    public static bool IsWindowsArm64 => IsWindows && IsArm64;

    /// <summary>
    /// Heurystyka hosta Snapdragon / Qualcomm (ARM Windows). Nie wymaga GPU init.
    /// </summary>
    public static bool LooksSnapdragonHost
    {
        get
        {
            if (!IsWindowsArm64) return false;
            string blob = string.Join(' ',
                Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
                Environment.GetEnvironmentVariable("PROCESSOR_REVISION"),
                Environment.GetEnvironmentVariable("IDENTIFIER"),
                RuntimeInformation.OSDescription);
            return LooksQualcommToken(blob);
        }
    }

    public static bool LooksAdrenoOrQualcommGpu(string? deviceName) =>
        LooksQualcommToken(deviceName);

    public static bool LooksQualcommToken(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text;
        return t.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase)
               || t.Contains("Snapdragon", StringComparison.OrdinalIgnoreCase)
               || t.Contains("Adreno", StringComparison.OrdinalIgnoreCase)
               || t.Contains("QCOM", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// MaxRev.Gdal.WindowsRuntime.Minimal dostarcza tylko <c>runtimes/win-x64/native</c> —
    /// na natywnym win-arm64 brak gdal.dll (użyj win-x64 + Prism albo poczekaj na arm64 redist).
    /// </summary>
    public static bool GdalNativeLikelyAvailable
    {
        get
        {
            if (!IsWindows) return true; // Linux/mac packages have arm64 redist
            return !IsArm64;
        }
    }

    public static string RuntimeIdHint
    {
        get
        {
            if (IsWindowsArm64) return "win-arm64";
            if (IsWindows && ProcessArchitecture == Architecture.X64) return "win-x64";
            if (OperatingSystem.IsLinux() && IsArm64) return "linux-arm64";
            if (OperatingSystem.IsLinux()) return "linux-x64";
            return RuntimeInformation.RuntimeIdentifier;
        }
    }

    public static string SummaryLine()
    {
        var sb = new StringBuilder();
        sb.Append(RuntimeInformation.OSDescription.Trim());
        sb.Append(" · ");
        sb.Append(ProcessArchitecture);
        sb.Append(" · RID~");
        sb.Append(RuntimeIdHint);
        if (LooksSnapdragonHost)
            sb.Append(" · Snapdragon/Qualcomm host");
        if (IsWindowsArm64 && !GdalNativeLikelyAvailable)
            sb.Append(" · GDAL native: brak (win-x64 only) — GIS GDAL: win-x64/Prism");
        return sb.ToString();
    }

    public static string UserFacingPlatformNote()
    {
        if (IsWindowsArm64)
        {
            return "Windows ARM64 (Snapdragon): natywny build win-arm64. "
                   + "Render/viewport: Avalonia ANGLE/Skia na iGPU. "
                   + "Skanowanie/chmury: Natywny OpenCL (Adreno gdy dostępny) lub Emulacja DX12/WARP. "
                   + "GDAL (SHP/część analiz GIS): redist tylko win-x64 — użyj paczki x64 pod Prism albo funkcji bez GDAL.";
        }

        if (IsWindows)
        {
            return "Windows x64: pełny redist (w tym GDAL). "
                   + "GPU compute: Natywny OpenCL (domyślnie) lub Emulacja DX12/WARP.";
        }

        return "Linux: CPU Parallel dla compute chmur; GDAL z redistu linux-x64/arm64 gdy obecny.";
    }
}
