using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Automation;

namespace GeoAPP.Services.Automation;

public static class WorkflowCatalog
{
    public static IReadOnlyList<WorkflowTemplate> BuiltIn { get; } = CreateBuiltIn();

    private static List<WorkflowTemplate> CreateBuiltIn()
    {
        var raport = WorkflowTemplate.FromSteps("Raport działek",
        [
            WorkflowStepIds.ImportPointsCsv,
            WorkflowStepIds.RunParcelTable,
            WorkflowStepIds.ExportOperatPdf
        ]);
        raport.Description = "Import punktów → tabela działek z rysunku → szkic PDF operatu.";

        var orto = WorkflowTemplate.FromSteps("Orto→DEM→objętość (lite)",
        [
            WorkflowStepIds.ImportPointsCsv,
            WorkflowStepIds.BuildTinFromPoints,
            WorkflowStepIds.ComputeSection
        ]);
        orto.Description = "Punkty → TIN → przekrój (stub workflow fotogrametrii).";

        var mon = WorkflowTemplate.FromSteps("Monitoring epok demo",
        [
            WorkflowStepIds.AlignEpochsDemo,
            WorkflowStepIds.ComputeSection
        ]);
        mon.Description = "Wyrównanie epok MLS (demo) + przekrój TIN.";

        var phase2 = WorkflowTemplate.FromSteps("Faza2 Analizy/BIM-lite",
        [
            WorkflowStepIds.ImportPointsCsv,
            WorkflowStepIds.CountPointsInPolygon,
            WorkflowStepIds.BuildAspectFromDem,
            WorkflowStepIds.ExtrudeFootprintSolid
        ]);
        phase2.Description = "QGIS/Revit P0 hooks: count points · Aspect DEM · extrude solid.";

        return [raport, orto, mon, phase2];
    }

    public static WorkflowTemplate? FindByName(string name) =>
        BuiltIn.FirstOrDefault(t => t.Name.Equals(name, System.StringComparison.OrdinalIgnoreCase));

    public static WorkflowTemplate? FindById(string id) =>
        BuiltIn.FirstOrDefault(t => t.Id.Equals(id, System.StringComparison.OrdinalIgnoreCase));
}