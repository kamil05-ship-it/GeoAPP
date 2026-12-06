using System;
using System.IO;
using System.Text.RegularExpressions;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Po wykryciu karty AMD podpowiada, którą wersję HIP SDK zainstalować
/// (gdy kiedyś włączymy ścieżkę HIP/ZLUDA). Mapowanie wg gen / LLVM target.
/// </summary>
public static class AmdHipInstallAdvisor
{
    public const string DownloadHubUrl =
        "https://www.amd.com/en/developer/resources/rocm-hub/hip-sdk.html";

    public sealed record Advice(
        string DeviceLabel,
        string Generation,
        string? GfxTarget,
        string RecommendedSdk,
        /// <summary>official | unofficial | unsupported | n/a | installed</summary>
        string SupportLevel,
        string UserMessage,
        bool IsAmd);

    /// <summary>Wykryta karta z OpenCL/DX12 + rekomendacja HIP.</summary>
    public static Advice AdviseFromDetectedGpus(string? openClName, string? dx12Name)
    {
        string label = MergeDeviceLabels(openClName, dx12Name) ?? "(brak GPU)";
        var advice = Advise(label);
        if (advice.IsAmd && IsHipSdkPresent(out string? installedVer))
        {
            string ver = string.IsNullOrEmpty(installedVer) ? "" : $" {installedVer}";
            string keep =
                " GeoAPP nadal używa 2 trybów: Natywny (OpenCL) i Emulacja (DX12) — HIP/ZLUDA nie jest ścieżką compute w aplikacji.";
            bool unofficial = advice.SupportLevel == "unofficial";
            string genPart = advice.GfxTarget is null
                             || advice.DeviceLabel.Contains(advice.GfxTarget, StringComparison.OrdinalIgnoreCase)
                ? advice.Generation
                : $"{advice.Generation}, {advice.GfxTarget}";
            return advice with
            {
                SupportLevel = "installed",
                UserMessage =
                    $"Wykryto {advice.DeviceLabel} ({genPart}). HIP/ROCm{ver} zainstalowane" +
                    (unofficial
                        ? " (dla tej karty oficjalnie nieoficjalne, ale runtime może działać)."
                        : ".") +
                    keep
            };
        }

        return advice;
    }

    /// <summary>Łączy np. OpenCL <c>gfx1031</c> + DX12 <c>AMD Radeon RX 6700 XT</c>.</summary>
    static string? MergeDeviceLabels(string? openClName, string? dx12Name)
    {
        string? a = CleanDeviceToken(openClName);
        string? b = CleanDeviceToken(dx12Name);
        if (a is null) return b;
        if (b is null) return a;
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return a;

        string? gfx = ExtractGfx(a) ?? ExtractGfx(b);
        string? market = LooksLikeMarketingName(a) ? a : LooksLikeMarketingName(b) ? b : null;
        if (market is not null && gfx is not null && !market.Contains(gfx, StringComparison.OrdinalIgnoreCase))
            return $"{market} ({gfx})";
        if (market is not null) return market;
        return gfx is not null ? gfx : FirstMeaningful(a, b);
    }

    static string? CleanDeviceToken(string? n)
    {
        if (string.IsNullOrWhiteSpace(n)) return null;
        string t = n.Trim();
        if (t.StartsWith("OpenCL:", StringComparison.OrdinalIgnoreCase))
            t = t["OpenCL:".Length..].Trim();
        if (t.StartsWith("DX12:", StringComparison.OrdinalIgnoreCase))
            t = t["DX12:".Length..].Trim();
        if (t is "no GPU" or "no platforms" or "non-windows") return null;
        if (t.Contains("unavailable", StringComparison.OrdinalIgnoreCase)) return null;
        return t;
    }

    static bool LooksLikeMarketingName(string n) =>
        n.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
        || n.Contains("GeForce", StringComparison.OrdinalIgnoreCase)
        || n.Contains("Intel", StringComparison.OrdinalIgnoreCase)
        || n.Contains("Adreno", StringComparison.OrdinalIgnoreCase)
        || n.Contains("Snapdragon", StringComparison.OrdinalIgnoreCase)
        || n.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase)
        || Regex.IsMatch(n, @"\bRX\s*\d", RegexOptions.IgnoreCase);

    public static Advice Advise(string? deviceName)
    {
        string raw = (deviceName ?? "").Trim();
        if (string.IsNullOrEmpty(raw) || raw is "no GPU" or "no platforms" or "non-windows" or "(CPU-only)")
        {
            return new Advice(raw, "—", null, "—", "n/a",
                "Brak GPU AMD — HIP SDK nie jest potrzebny (używaj Natywny OpenCL / Emulacja DX12).",
                IsAmd: false);
        }

        if (LooksNvidia(raw))
        {
            return new Advice(raw, "NVIDIA", null, "CUDA Toolkit (nie HIP)", "n/a",
                $"Wykryto {raw}. HIP nie dotyczy NVIDIA — zostaw Natywny/Emulację albo CUDA.",
                IsAmd: false);
        }

        if (LooksQualcomm(raw))
        {
            return new Advice(raw, "Qualcomm Adreno", null, "—", "n/a",
                $"Wykryto {raw} (Snapdragon iGPU). HIP nie dotyczy Adreno — używaj Natywny OpenCL / Emulacja DX12.",
                IsAmd: false);
        }

        if (LooksIntel(raw) || LooksWarp(raw))
        {
            return new Advice(raw, LooksWarp(raw) ? "WARP" : "Intel", null, "—", "n/a",
                $"Wykryto {raw}. HIP SDK nie jest potrzebny.",
                IsAmd: false);
        }

        string? gfx = ExtractGfx(raw);
        var (gen, target, sdk, level, note) = Classify(raw, gfx);
        string genPart = target is null
                         || raw.Contains(target, StringComparison.OrdinalIgnoreCase)
            ? gen
            : $"{gen}, {target}";
        string msg =
            $"Wykryto {raw} ({genPart}). Jeśli włączymy HIP/ZLUDA: zainstaluj {sdk}. {note} " +
            $"Pobierz: {DownloadHubUrl}";

        return new Advice(raw, gen, target, sdk, level, msg, IsAmd: true);
    }

    public static bool IsHipSdkPresent(out string? versionFolder)
    {
        versionFolder = null;
        string? hipPath = Environment.GetEnvironmentVariable("HIP_PATH");
        if (!string.IsNullOrWhiteSpace(hipPath) && Directory.Exists(hipPath))
        {
            versionFolder = Path.GetFileName(hipPath.TrimEnd('\\', '/'));
            return true;
        }

        const string root = @"C:\Program Files\AMD\ROCm";
        if (!Directory.Exists(root)) return false;
        try
        {
            string[] dirs = Directory.GetDirectories(root);
            if (dirs.Length == 0) return true;
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            versionFolder = Path.GetFileName(dirs[^1]);
            return true;
        }
        catch
        {
            return true;
        }
    }

    static (string Gen, string? Gfx, string Sdk, string Level, string Note) Classify(string name, string? gfx)
    {
        string n = name.ToLowerInvariant();
        string? g = gfx?.ToLowerInvariant();

        // RDNA4 — RX 9000 / gfx120x → HIP 7.x
        if (g is "gfx1200" or "gfx1201"
            || Regex.IsMatch(n, @"\brx\s*90[0-9]{2}\b")
            || n.Contains("9070") || n.Contains("9060") || n.Contains("r9700"))
        {
            return ("RDNA4", g ?? "gfx120x", "HIP SDK 7.2 (Windows 11)", "official",
                "Oficjalne wsparcie w aktualnym HIP SDK.");
        }

        // RDNA3 — RX 7000 / gfx110x → HIP 7.x lub 6.4.2
        if (g is "gfx1100" or "gfx1101" or "gfx1102"
            || Regex.IsMatch(n, @"\brx\s*7[0-9]{3}\b")
            || n.Contains("7900") || n.Contains("7800") || n.Contains("7700")
            || n.Contains("7600") || n.Contains("7650")
            || n.Contains("w7900") || n.Contains("w7800") || n.Contains("w7700"))
        {
            return ("RDNA3", g ?? "gfx110x", "HIP SDK 7.2 (lub 6.4.2 na Win10)", "official",
                "Oficjalne wsparcie RDNA3.");
        }

        // RDNA2 Navi21 — RX 6800/6900 / gfx1030 → ostatni oficjalny to 6.2.4
        if (g is "gfx1030"
            || n.Contains("6950") || n.Contains("6900") || n.Contains("6800")
            || n.Contains("w6800"))
        {
            return ("RDNA2 Navi21", g ?? "gfx1030", "HIP SDK 6.2.4 (nie 7.x)", "official",
                "HIP 7.x usunął gfx1030 — bierz 6.2.4 z hubu AMD.");
        }

        // RDNA2 Navi22 — RX 6700 / gfx1031 → runtime w 6.x, HIP libs oficjalnie ❌
        if (g is "gfx1031"
            || n.Contains("6750") || n.Contains("6700"))
        {
            return ("RDNA2 Navi22", g ?? "gfx1031", "HIP SDK 6.2.4 (nieoficjalnie)", "unofficial",
                "AMD oznacza HIP libs jako ❌ dla gfx1031 — OpenCL/DX12 są pewniejsze; 6.2.4 + ZLUDA tylko eksperymentalnie.");
        }

        // RDNA2 Navi23 — RX 6600 / gfx1032
        if (g is "gfx1032"
            || n.Contains("6650") || n.Contains("6600") || n.Contains("w6600"))
        {
            return ("RDNA2 Navi23", g ?? "gfx1032", "HIP SDK 6.2.4 (nieoficjalnie)", "unofficial",
                "Brak oficjalnego HIP SDK dla tej karty — Natywny OpenCL / Emulacja DX12 zalecane.");
        }

        // RDNA1 / starsze
        if (g is not null && (g.StartsWith("gfx101") || g.StartsWith("gfx90") || g.StartsWith("gfx8"))
            || Regex.IsMatch(n, @"\brx\s*5[0-9]{3}\b")
            || n.Contains("5500") || n.Contains("5700") || n.Contains("vega") || n.Contains("vii"))
        {
            return ("starsze AMD", g, "— (brak HIP)", "unsupported",
                "HIP na Windows nie wspiera tej generacji — zostań przy OpenCL/DX12.");
        }

        if (LooksAmd(n) || g is not null)
        {
            return ("AMD (nierozpoznana gen.)", g, "HIP SDK 6.2.4 lub 7.2 wg karty", "unofficial",
                "Sprawdź tabelę GPU na stronie HIP SDK i wybierz wersję zgodną z Twoim gfx.");
        }

        return ("nieznane", g, "—", "n/a",
            "Nie rozpoznano AMD — HIP prawdopodobnie niepotrzebny.");
    }

    static string? ExtractGfx(string name)
    {
        var m = Regex.Match(name, @"gfx[0-9a-f]+", RegexOptions.IgnoreCase);
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    static string? FirstMeaningful(params string?[] names)
    {
        foreach (var n in names)
        {
            if (string.IsNullOrWhiteSpace(n)) continue;
            string t = n.Trim();
            if (t.StartsWith("OpenCL:", StringComparison.OrdinalIgnoreCase))
                t = t["OpenCL:".Length..].Trim();
            if (t.StartsWith("DX12:", StringComparison.OrdinalIgnoreCase))
                t = t["DX12:".Length..].Trim();
            if (t is "no GPU" or "no platforms" or "non-windows") continue;
            if (t.Contains("unavailable", StringComparison.OrdinalIgnoreCase)) continue;
            if (t.Contains("WARP", StringComparison.OrdinalIgnoreCase)
                && names.Length > 1) continue; // prefer real GPU over WARP if another name exists
            return t;
        }

        foreach (var n in names)
            if (!string.IsNullOrWhiteSpace(n)) return n.Trim();
        return null;
    }

    static bool LooksAmd(string n) =>
        n.Contains("radeon", StringComparison.OrdinalIgnoreCase)
        || n.Contains("amd", StringComparison.OrdinalIgnoreCase)
        || n.Contains("gfx", StringComparison.OrdinalIgnoreCase);

    static bool LooksNvidia(string n) =>
        n.Contains("nvidia", StringComparison.OrdinalIgnoreCase)
        || n.Contains("geforce", StringComparison.OrdinalIgnoreCase)
        || n.Contains("rtx", StringComparison.OrdinalIgnoreCase)
        || n.Contains("quadro", StringComparison.OrdinalIgnoreCase);

    static bool LooksIntel(string n) =>
        n.Contains("intel", StringComparison.OrdinalIgnoreCase)
        || n.Contains("arc", StringComparison.OrdinalIgnoreCase)
        || n.Contains("uhd", StringComparison.OrdinalIgnoreCase);

    static bool LooksQualcomm(string n) =>
        n.Contains("qualcomm", StringComparison.OrdinalIgnoreCase)
        || n.Contains("adreno", StringComparison.OrdinalIgnoreCase)
        || n.Contains("snapdragon", StringComparison.OrdinalIgnoreCase)
        || n.Contains("qcom", StringComparison.OrdinalIgnoreCase);

    static bool LooksWarp(string n) =>
        n.Contains("WARP", StringComparison.OrdinalIgnoreCase)
        || n.Contains("Microsoft Basic Render", StringComparison.OrdinalIgnoreCase);
}
