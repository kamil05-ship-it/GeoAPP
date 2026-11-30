using System.Text.Json;
using GeoAPP.Models.Monitoring;

namespace GeoAPP.Services.Monitoring;

public static class EpochRegistryStore
{
    public const string EntryName = "monitoring/epochs.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(EpochRegistry registry) =>
        JsonSerializer.SerializeToUtf8Bytes(registry, JsonOptions);

    public static EpochRegistry Deserialize(byte[]? content)
    {
        if (content is null || content.Length == 0) return new EpochRegistry();
        try { return JsonSerializer.Deserialize<EpochRegistry>(content, JsonOptions) ?? new EpochRegistry(); }
        catch { return new EpochRegistry(); }
    }

    public static EpochRegistry Read(string projectPath) =>
        ProjectArchiveStore.ReadEpochRegistry(projectPath);

    public static void Save(string projectPath, EpochRegistry registry) =>
        ProjectArchiveStore.SaveEpochRegistry(projectPath, registry);
}