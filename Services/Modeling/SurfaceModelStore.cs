using System.Text.Json;
using GeoAPP.Models.Modeling;
using GeoAPP.Services;

namespace GeoAPP.Services.Modeling;

public static class SurfaceModelStore
{
    public const string IndexEntryName = "modeling/index.json";
    public const string DocumentsPrefix = "modeling/surfaces/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(SurfaceModel m) => JsonSerializer.SerializeToUtf8Bytes(m, JsonOptions);
    public static SurfaceModel Deserialize(byte[] content) =>
        JsonSerializer.Deserialize<SurfaceModel>(content, JsonOptions) ?? new SurfaceModel();

    public static byte[] SerializeIndex(SurfaceModelIndex index) =>
        JsonSerializer.SerializeToUtf8Bytes(index, JsonOptions);

    public static SurfaceModelIndex DeserializeIndex(byte[]? content)
    {
        if (content is null || content.Length == 0) return new SurfaceModelIndex();
        try { return JsonSerializer.Deserialize<SurfaceModelIndex>(content, JsonOptions) ?? new SurfaceModelIndex(); }
        catch { return new SurfaceModelIndex(); }
    }

    public static SurfaceModelIndex ReadIndex(string projectPath) =>
        ProjectArchiveStore.ReadSurfaceModelIndex(projectPath);

    public static SurfaceModel? Read(string projectPath, string id) =>
        ProjectArchiveStore.ReadSurfaceModel(projectPath, id);

    public static void Save(string projectPath, SurfaceModel model) =>
        ProjectArchiveStore.SaveSurfaceModel(projectPath, model);
}
