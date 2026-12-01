using System.Text.Json;
using GeoAPP.Models.Modeling;
using GeoAPP.Services;

namespace GeoAPP.Services.Modeling;

public static class BimLiteStore
{
    public const string EntryName = "modeling/bim-lite.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(BimLiteModel m) =>
        JsonSerializer.SerializeToUtf8Bytes(m, JsonOptions);

    public static BimLiteModel Deserialize(byte[]? content)
    {
        if (content is null || content.Length == 0) return new BimLiteModel();
        try { return JsonSerializer.Deserialize<BimLiteModel>(content, JsonOptions) ?? new BimLiteModel(); }
        catch { return new BimLiteModel(); }
    }

    public static BimLiteModel Read(string projectPath) =>
        ProjectArchiveStore.ReadBimLiteModel(projectPath);

    public static void Save(string projectPath, BimLiteModel model) =>
        ProjectArchiveStore.SaveBimLiteModel(projectPath, model);
}
