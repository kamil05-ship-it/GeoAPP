using System.Text.Json;
using GeoAPP.Models.Modeling;
using GeoAPP.Services;

namespace GeoAPP.Services.Modeling;

public static class ObjectLibStore
{
    public const string EntryName = "modeling/object-lib.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(ObjectLibModel m) =>
        JsonSerializer.SerializeToUtf8Bytes(m, JsonOptions);

    public static ObjectLibModel Deserialize(byte[]? content)
    {
        if (content is null || content.Length == 0) return new ObjectLibModel();
        try { return JsonSerializer.Deserialize<ObjectLibModel>(content, JsonOptions) ?? new ObjectLibModel(); }
        catch { return new ObjectLibModel(); }
    }

    public static ObjectLibModel Read(string projectPath) =>
        ProjectArchiveStore.ReadObjectLibModel(projectPath);

    public static void Save(string projectPath, ObjectLibModel model) =>
        ProjectArchiveStore.SaveObjectLibModel(projectPath, model);
}
