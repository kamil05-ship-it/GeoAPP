using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Models.Automation;

/// <summary>Moduł UI, w którym makro jest oferowane (Shared = wszędzie).</summary>
public enum MacroModule
{
    Shared = 0,
    Operaty = 1,
    Modelowanie = 2,
    Drony = 3,
    Skanery = 4,
    Analizy = 5
}

/// <summary>Whitelist akcji makro — bez arbitralnego kodu (jak WorkflowStepIds).</summary>
public static class MacroActionIds
{
    public const string RunWorkflowByName = "RunWorkflowByName";
    public const string ObjectLibDetectCategory = "ObjectLibDetectCategory";
    public const string ObjectLibDetectBatch = "ObjectLibDetectBatch";
    public const string ObjectLibAutoModelCategory = "ObjectLibAutoModelCategory";
    public const string ObjectLibDetectThenAutoModel = "ObjectLibDetectThenAutoModel";
    public const string ChessboardCalibDemo = "ChessboardCalibDemo";
    public const string PostFlightProductsDemo = "PostFlightProductsDemo";
    public const string ClassifyCloudHybrid = "ClassifyCloudHybrid";
    public const string DetectImproveSmoke = "DetectImproveSmoke";
    public const string ExportMacroCatalogJson = "ExportMacroCatalogJson";
    public const string ObjectLibMergeClose = "ObjectLibMergeClose";

    public static readonly HashSet<string> Whitelist = new(StringComparer.OrdinalIgnoreCase)
    {
        RunWorkflowByName,
        ObjectLibDetectCategory,
        ObjectLibDetectBatch,
        ObjectLibAutoModelCategory,
        ObjectLibDetectThenAutoModel,
        ChessboardCalibDemo,
        PostFlightProductsDemo,
        ClassifyCloudHybrid,
        DetectImproveSmoke,
        ExportMacroCatalogJson,
        ObjectLibMergeClose
    };

    public static bool IsAllowed(string id) =>
        !string.IsNullOrWhiteSpace(id) && Whitelist.Contains(id.Trim());
}

public sealed class MacroStep
{
    public string ActionId { get; set; } = "";
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class MacroDefinition
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "Makro";
    public string Description { get; set; } = "";
    public MacroModule Module { get; set; } = MacroModule.Shared;
    public List<MacroStep> Steps { get; set; } = [];

    public void Validate()
    {
        if (Steps.Count == 0)
            throw new InvalidOperationException("Makro wymaga co najmniej jednego kroku.");
        foreach (MacroStep s in Steps)
        {
            if (!MacroActionIds.IsAllowed(s.ActionId))
                throw new InvalidOperationException($"Akcja makro niedozwolona: {s.ActionId}");
        }
    }

    public static MacroDefinition From(
        string name,
        MacroModule module,
        string description,
        params (string ActionId, Dictionary<string, string>? Params)[] steps) =>
        new()
        {
            Name = name,
            Module = module,
            Description = description,
            Steps = steps
                .Where(s => MacroActionIds.IsAllowed(s.ActionId))
                .Select(s => new MacroStep
                {
                    ActionId = s.ActionId,
                    Parameters = s.Params ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                })
                .ToList()
        };
}
