using System.Text.Json;
using GeoAPP.Models.Modeling;
using GeoAPP.Services;

namespace GeoAPP.Services.Modeling;

public static class ExtraCadStore
{
    public const string EntryName = "modeling/extra-cad.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(ExtraCadModel m) =>
        JsonSerializer.SerializeToUtf8Bytes(m, JsonOptions);

    public static ExtraCadModel Deserialize(byte[]? content)
    {
        if (content is null || content.Length == 0) return new ExtraCadModel();
        try { return JsonSerializer.Deserialize<ExtraCadModel>(content, JsonOptions) ?? new ExtraCadModel(); }
        catch { return new ExtraCadModel(); }
    }

    public static ExtraCadModel Read(string projectPath) =>
        ProjectArchiveStore.ReadExtraCadModel(projectPath);

    public static void Save(string projectPath, ExtraCadModel model) =>
        ProjectArchiveStore.SaveExtraCadModel(projectPath, model);
}
