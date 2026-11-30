using System.Collections.ObjectModel;

namespace GeoAPP.Models.PointCloud;

/// <summary>Wpis katalogu gotowych modeli open-weights (pobieranych z internetu).</summary>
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

    public string DetailLine =>
        $"{License} · {Source} · v{Version}" +
        (SizeBytes > 0 ? $" · {FormatSize(SizeBytes)}" : "");

    private static string FormatSize(long bytes) =>
        bytes < 1024 ? $"{bytes} B" :
        bytes < 1024 * 1024 ? $"{bytes / 1024.0:F1} KB" :
        $"{bytes / (1024.0 * 1024):F1} MB";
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
}
