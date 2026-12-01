using System.Collections.ObjectModel;
using System.Collections.Generic;

namespace GeoAPP.Models.PointCloud;

/// <summary>Rodzaj presetu scene/surroundings AI (video→chmura).</summary>
public enum SceneAiModelKind
{
    /// <summary>Wbudowane cue'y klasyczne (bez pobierania wag).</summary>
    Classical = 0,
    /// <summary>Monocular depth (ONNX, np. Depth Anything).</summary>
    Depth = 1,
    /// <summary>Semantic segmentation (ONNX, np. FCN).</summary>
    Semantic = 2,
    /// <summary>Monocular ogólny / mieszany (depth+stabilizacja).</summary>
    Monocular = 3,
    /// <summary>Lokalny plik ONNX / .geoapp-v2c.json wybrany przez użytkownika.</summary>
    CustomLocal = 4
}

/// <summary>Adapter inference dla modelu scene AI.</summary>
public static class SceneAiModelAdapters
{
    public const string ClassicalCues = "classical-cues";
    public const string OnnxRuntime = "onnx-runtime";
    public const string GeoAppV2c = "geoapp-v2c";
    public const string LocalOnnx = "local-onnx";
}

/// <summary>Wpis katalogu modeli scene/surroundings (publiczne ONNX + classical).</summary>
public sealed class SceneAiModelInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string License { get; init; }
    public required string Source { get; init; }
    public string? DownloadUrl { get; init; }
    public string? Sha256 { get; init; }
    public long SizeBytes { get; init; }
    public string Format { get; init; } = "onnx";
    public string Version { get; init; } = "1";
    public string[] Tags { get; init; } = [];
    public string Hub { get; init; } = "geoapp";
    public string? HomepageUrl { get; init; }
    public string Adapter { get; init; } = SceneAiModelAdapters.OnnxRuntime;
    public SceneAiModelKind Kind { get; init; } = SceneAiModelKind.Depth;
    public string FileName { get; init; } = "model.onnx";
    public string? SidecarUrl { get; init; }
    public string? SidecarSha256 { get; init; }
    public long SidecarSizeBytes { get; init; }
    /// <summary>Oczekiwany rozmiar wejścia (0 = auto z grafu ONNX).</summary>
    public int InputHeight { get; init; }
    public int InputWidth { get; init; }
    public string? InputName { get; init; }
    public string? OutputName { get; init; }
    /// <summary>Notatka licencyjna / ograniczenia (pokazywana w UI).</summary>
    public string LicenseNote { get; init; } = "";

    public bool RequiresDownload =>
        !string.Equals(Adapter, SceneAiModelAdapters.ClassicalCues, System.StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(DownloadUrl);

    public bool IsClassical =>
        Kind == SceneAiModelKind.Classical
        || string.Equals(Adapter, SceneAiModelAdapters.ClassicalCues, System.StringComparison.OrdinalIgnoreCase);

    public string DetailLine =>
        $"{License} · {Kind} · {Hub} · {Adapter} · v{Version}" +
        (SizeBytes > 0 ? $" · {FormatSize(SizeBytes)}" : "");

    private static string FormatSize(long bytes) =>
        bytes < 1024 ? $"{bytes} B" :
        bytes < 1024 * 1024 ? $"{bytes / 1024.0:F1} KB" :
        bytes < 1024L * 1024 * 1024 ? $"{bytes / (1024.0 * 1024):F1} MB" :
        $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
}

public sealed class SceneAiCatalogDto
{
    public string? CatalogVersion { get; set; }
    public string? UpdatedUtc { get; set; }
    public string? Notes { get; set; }
    public Collection<SceneAiModelDto>? Models { get; set; }
}

public sealed class SceneAiModelDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? License { get; set; }
    public string? Source { get; set; }
    public string? DownloadUrl { get; set; }
    public string? Sha256 { get; set; }
    public long SizeBytes { get; set; }
    public string? Format { get; set; }
    public string? Version { get; set; }
    public string[]? Tags { get; set; }
    public string? Hub { get; set; }
    public string? HomepageUrl { get; set; }
    public string? Adapter { get; set; }
    public string? Kind { get; set; }
    public string? FileName { get; set; }
    public string? SidecarUrl { get; set; }
    public string? SidecarSha256 { get; set; }
    public long SidecarSizeBytes { get; set; }
    public int InputHeight { get; set; }
    public int InputWidth { get; set; }
    public string? InputName { get; set; }
    public string? OutputName { get; set; }
    public string? LicenseNote { get; set; }
}

/// <summary>Natywny model GeoAPP scene AI (RF na cechach piksela) — .geoapp-v2c.json.</summary>
public sealed class SceneAiCustomModel
{
    public string Name { get; set; } = "scene-user";
    public System.DateTime TrainedUtc { get; set; } = System.DateTime.UtcNow;
    public int SampleCount { get; set; }
    public double TrainAccuracy { get; set; }
    public string Notes { get; set; } = "";
    public List<SceneAiStumpDto> Trees { get; set; } = new();
    public Dictionary<string, int> ClassHistogram { get; set; } = new();

    public byte Predict(float r, float g, float b, float vNorm, float edge)
    {
        if (Trees.Count == 0) return 0;
        var votes = new Dictionary<byte, int>();
        foreach (var t in Trees)
        {
            float f = t.Feature switch
            {
                0 => r,
                1 => g,
                2 => b,
                3 => vNorm,
                _ => edge
            };
            byte c = f <= t.Threshold ? t.Left : t.Right;
            votes[c] = votes.GetValueOrDefault(c) + 1;
        }
        byte best = 0;
        int bestN = -1;
        foreach (var kv in votes)
        {
            if (kv.Value > bestN)
            {
                bestN = kv.Value;
                best = kv.Key;
            }
        }
        return best;
    }
}

public sealed class SceneAiStumpDto
{
    public int Feature { get; set; }
    public float Threshold { get; set; }
    public byte Left { get; set; }
    public byte Right { get; set; }
}
