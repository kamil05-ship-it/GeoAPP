using System.Text.Json;
using GeoAPP.Models.Modeling;
using GeoAPP.Services;

namespace GeoAPP.Services.Modeling;

public static class AiProposalStore
{
    public const string EntryName = "modeling/ai-proposals.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(AiProposalSet set) =>
        JsonSerializer.SerializeToUtf8Bytes(set, JsonOptions);

    public static AiProposalSet Deserialize(byte[]? content)
    {
        if (content is null || content.Length == 0) return new AiProposalSet();
        try { return JsonSerializer.Deserialize<AiProposalSet>(content, JsonOptions) ?? new AiProposalSet(); }
        catch { return new AiProposalSet(); }
    }

    public static AiProposalSet Read(string projectPath) =>
        ProjectArchiveStore.ReadAiProposalSet(projectPath);

    public static void Save(string projectPath, AiProposalSet set) =>
        ProjectArchiveStore.SaveAiProposalSet(projectPath, set);
}
