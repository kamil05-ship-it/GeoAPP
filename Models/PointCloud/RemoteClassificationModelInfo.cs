using System.Collections.ObjectModel;
using System.Collections.Generic;

namespace GeoAPP.Models.PointCloud;

/// <summary>Rodzaj adaptera inference dla modelu z hubu OSS.</summary>
public static class ClassificationModelAdapters
{
    /// <summary>Natywny ensemble GeoAPP (.geoapp-cls.json) — inference in-process.</summary>
    public const string NativeGeoAppCls = "native-geoapp-cls";

    /// <summary>
    /// Wagi ONNX z hubu (HF/GitHub). Pełny graf wymaga preprocessingu FPS+KNN / ORT —
    /// GeoAPP używa jasnego bridge (Hybrid★ + mapa etykiet→ASPRS), nie portu 1:1 sieci.
    /// </summary>
    public const string OnnxRuntimeBridge = "onnx-runtime-bridge";

    /// <summary>
    /// Model torch / TensorRT (np. Autoware FRNet). Cache wag + bridge GeoAPP;
    /// pełny inference poza procesem (torch/TRT).
    /// </summary>
    public const string TorchBridge = "torch-bridge";
}

/// <summary>Wpis katalogu gotowych modeli open-weights (pobieranych z internetu / hubów OSS).</summary>
public sealed class RemoteClassificationModelInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string License { get; init; }
    public required string Source { get; init; }
    public required string DownloadUrl { get; init; }
    public string? Sha256 { get; init; }
    public long SizeBytes { get; init; }
    public string Format { get; init; } = "geoapp-cls-json";
    public string Version { get; init; } = "1";
    public string[] Tags { get; init; } = [];

    /// <summary>Hub OSS: huggingface | github | geoapp.</summary>
    public string Hub { get; init; } = "geoapp";

    /// <summary>Strona modelu / karty (HF model card, GitHub repo).</summary>
    public string? HomepageUrl { get; init; }

    /// <summary>Adapter inference — patrz <see cref="ClassificationModelAdapters"/>.</summary>
    public string Adapter { get; init; } = ClassificationModelAdapters.NativeGeoAppCls;

    /// <summary>Opcjonalny sidecar (meta.json / yaml) z etykietami i preprocessingu.</summary>
    public string? SidecarUrl { get; init; }
    public string? SidecarSha256 { get; init; }
    public long SidecarSizeBytes { get; init; }

    /// <summary>Nazwa pliku wag w cache (np. model.onnx).</summary>
    public string FileName { get; init; } = "model.geoapp-cls.json";

    /// <summary>Mapa nazwa_etykiety → kod ASPRS (dla bridge).</summary>
    public Dictionary<string, byte> AsprsMap { get; init; } = new();

    public bool IsNativeGeoApp =>
        string.Equals(Adapter, ClassificationModelAdapters.NativeGeoAppCls, System.StringComparison.OrdinalIgnoreCase)
        || string.Equals(Format, "geoapp-cls-json", System.StringComparison.OrdinalIgnoreCase);

    public bool NeedsExternalBridge =>
        string.Equals(Adapter, ClassificationModelAdapters.OnnxRuntimeBridge, System.StringComparison.OrdinalIgnoreCase)
        || string.Equals(Adapter, ClassificationModelAdapters.TorchBridge, System.StringComparison.OrdinalIgnoreCase);

    public string DetailLine =>
        $"{License} · {Hub} · {Adapter} · v{Version}" +
        (SizeBytes > 0 ? $" · {FormatSize(SizeBytes)}" : "");

    private static string FormatSize(long bytes) =>
        bytes < 1024 ? $"{bytes} B" :
        bytes < 1024 * 1024 ? $"{bytes / 1024.0:F1} KB" :
        bytes < 1024L * 1024 * 1024 ? $"{bytes / (1024.0 * 1024):F1} MB" :
        $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
}

public sealed class RemoteClassificationCatalogDto
{
    public string? CatalogVersion { get; set; }
    public string? UpdatedUtc { get; set; }
    public string? Notes { get; set; }
    public Collection<RemoteClassificationModelDto>? Models { get; set; }
}

public sealed class RemoteClassificationModelDto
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
    public string? SidecarUrl { get; set; }
    public string? SidecarSha256 { get; set; }
    public long SidecarSizeBytes { get; set; }
    public string? FileName { get; set; }
    public Dictionary<string, byte>? AsprsMap { get; set; }
}
