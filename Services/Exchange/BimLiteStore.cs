using System;
using System.Text.Json;
using GeoAPP.Models.Exchange;
using GeoAPP.Services;

namespace GeoAPP.Services.Exchange;

public static class BimLiteStore
{
    public const string EntryName = "exchange/bim-lite.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(BimLiteDocument doc) =>
        JsonSerializer.SerializeToUtf8Bytes(doc, JsonOptions);

    public static BimLiteDocument Deserialize(byte[]? content)
    {
        if (content is null || content.Length == 0) return new BimLiteDocument();
        try
        {
            return JsonSerializer.Deserialize<BimLiteDocument>(content, JsonOptions) ?? new BimLiteDocument();
        }
        catch
        {
            return new BimLiteDocument();
        }
    }

    public static BimLiteDocument Read(string projectPath) =>
        ProjectArchiveStore.ReadBimLiteDocument(projectPath);

    public static void Save(string projectPath, BimLiteDocument doc)
    {
        doc.UpdatedAt = DateTimeOffset.Now;
        doc.SchemaVersion = BimLiteDocument.CurrentSchemaVersion;
        ProjectArchiveStore.SaveBimLiteDocument(projectPath, doc);
    }
}
