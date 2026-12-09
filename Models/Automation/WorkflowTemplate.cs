using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Models.Automation;

public static class WorkflowStepIds
{
    public const string ImportPointsCsv = "ImportPointsCsv";
    public const string BuildTinFromPoints = "BuildTinFromPoints";
    public const string ComputeSection = "ComputeSection";
    public const string ExportOperatPdf = "ExportOperatPdf";
    public const string RunParcelTable = "RunParcelTable";
    public const string AlignEpochsDemo = "AlignEpochsDemo";
    public const string CountPointsInPolygon = "CountPointsInPolygon";
    public const string BuildAspectFromDem = "BuildAspectFromDem";
    public const string ExtrudeFootprintSolid = "ExtrudeFootprintSolid";

    // Drony / fotogrametria (OPTIONAL steps skip when session/inputs missing)
    public const string DroneAlignPhotos = "DroneAlignPhotos";
    public const string DroneApplyGcpBundle = "DroneApplyGcpBundle";
    public const string DroneDenseProducts = "DroneDenseProducts";
    public const string DroneQaProtocol = "DroneQaProtocol";
    public const string DronePlanFlight = "DronePlanFlight";
    public const string DroneExportProducts = "DroneExportProducts";

    public static readonly HashSet<string> Whitelist = new(StringComparer.OrdinalIgnoreCase)
    {
        ImportPointsCsv,
        BuildTinFromPoints,
        ComputeSection,
        ExportOperatPdf,
        RunParcelTable,
        AlignEpochsDemo,
        CountPointsInPolygon,
        BuildAspectFromDem,
        ExtrudeFootprintSolid,
        DroneAlignPhotos,
        DroneApplyGcpBundle,
        DroneDenseProducts,
        DroneQaProtocol,
        DronePlanFlight,
        DroneExportProducts
    };

    /// <summary>Kroki opcjonalne domyślnie — brak sesji/GCP nie psuje całego workflow.</summary>
    public static readonly HashSet<string> DefaultOptional = new(StringComparer.OrdinalIgnoreCase)
    {
        DroneApplyGcpBundle,
        DroneQaProtocol,
        DronePlanFlight,
        DroneExportProducts
    };

    public static bool IsAllowed(string id) =>
        !string.IsNullOrWhiteSpace(id) && Whitelist.Contains(id.Trim());

    public static bool IsDefaultOptional(string id) =>
        !string.IsNullOrWhiteSpace(id) && DefaultOptional.Contains(id.Trim());
}

public sealed class WorkflowStep
{
    public string StepId { get; set; } = "";
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Gdy true — brak danych / błąd soft → log Success=true z prefiksem SKIP, workflow kontynuuje.
    /// Null = użyj <see cref="WorkflowStepIds.IsDefaultOptional"/>.
    /// </summary>
    public bool? Optional { get; set; }
}

public sealed class WorkflowTemplate
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Workflow";
    public string Description { get; set; } = "";
    public List<WorkflowStep> Steps { get; set; } = [];

    public void Validate()
    {
        if (Steps.Count == 0)
            throw new InvalidOperationException("Workflow wymaga co najmniej jednego kroku.");
        foreach (WorkflowStep s in Steps)
        {
            if (!WorkflowStepIds.IsAllowed(s.StepId))
                throw new InvalidOperationException($"Krok niedozwolony: {s.StepId}");
        }
    }

    public static WorkflowTemplate FromSteps(string name, IEnumerable<string> stepIds) =>
        new()
        {
            Name = name,
            Steps = stepIds.Where(WorkflowStepIds.IsAllowed)
                .Select(id => new WorkflowStep { StepId = id }).ToList()
        };
}