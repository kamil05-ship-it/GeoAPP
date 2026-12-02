using System.Text.Json;
using GeoAPP.Models.Modeling;
using GeoAPP.Services;

namespace GeoAPP.Services.Modeling;

public static class CadMsStore
{
    public const string EntryName = "modeling/cad-ms.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(CadMsModel m) =>
        JsonSerializer.SerializeToUtf8Bytes(m, JsonOptions);

    public static CadMsModel Deserialize(byte[]? content)
    {
        if (content is null || content.Length == 0) return new CadMsModel();
        try { return JsonSerializer.Deserialize<CadMsModel>(content, JsonOptions) ?? new CadMsModel(); }
        catch { return new CadMsModel(); }
    }

    public static CadMsModel Read(string projectPath) =>
        ProjectArchiveStore.ReadCadMsModel(projectPath);

    public static void Save(string projectPath, CadMsModel model) =>
        ProjectArchiveStore.SaveCadMsModel(projectPath, model);
}
