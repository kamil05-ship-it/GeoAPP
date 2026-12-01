using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models;
using GeoAPP.Models.Automation;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.Operaty;
using GeoAPP.Models.Analysis;
using GeoAPP.Services;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.Monitoring;
using GeoAPP.Services.Operaty;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Automation;

/// <summary>Wykonanie workflow — tylko whitelisted step ids, bez arbitralnego kodu.</summary>
public sealed class WorkflowRunner
{
    public sealed class StepLog
    {
        public string StepId { get; init; } = "";
        public bool Success { get; init; }
        public string Message { get; init; } = "";
        public DateTimeOffset FinishedAt { get; init; } = DateTimeOffset.Now;
    }

    public sealed class RunResult
    {
        public List<StepLog> Logs { get; init; } = [];
        public bool Cancelled { get; init; }
        public bool Success => !Cancelled && Logs.All(l => l.Success);
        public string Summary { get; init; } = "";
    }

    private readonly string _projectPath;
    private CancellationToken _ct;

    public WorkflowRunner(string projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Wymagany otwarty projekt .prj", projectPath);
        _projectPath = projectPath;
    }

    public async Task<RunResult> RunAsync(
        WorkflowTemplate template,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        template.Validate();
        _ct = ct;
        var logs = new List<StepLog>();
        int total = template.Steps.Count;

        for (int i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();
            WorkflowStep step = template.Steps[i];
            progress?.Report(i / (double)total);
            StepLog log = await ExecuteStepAsync(step).ConfigureAwait(false);
            logs.Add(log);
            if (!log.Success)
            {
                return new RunResult
                {
                    Logs = logs,
                    Summary = $"Przerwano na kroku {step.StepId}: {log.Message}"
                };
            }
        }

        progress?.Report(1);
        return new RunResult
        {
            Logs = logs,
            Summary = $"Workflow «{template.Name}»: {logs.Count} kroków OK"
        };
    }

    private async Task<StepLog> ExecuteStepAsync(WorkflowStep step)
    {
        if (!WorkflowStepIds.IsAllowed(step.StepId))
            return Fail(step.StepId, "Krok spoza whitelisty.");

        try
        {
            return step.StepId switch
            {
                WorkflowStepIds.ImportPointsCsv => RunImportPointsCsv(step),
                WorkflowStepIds.BuildTinFromPoints => await RunBuildTinAsync().ConfigureAwait(false),
                WorkflowStepIds.ComputeSection => RunComputeSection(step),
                WorkflowStepIds.ExportOperatPdf => RunExportOperatPdf(step),
                WorkflowStepIds.RunParcelTable => RunParcelTable(),
                WorkflowStepIds.AlignEpochsDemo => await RunAlignEpochsDemoAsync().ConfigureAwait(false),
                WorkflowStepIds.CountPointsInPolygon => RunCountPointsInPolygon(),
                WorkflowStepIds.BuildAspectFromDem => RunBuildAspectFromDem(),
                WorkflowStepIds.ExtrudeFootprintSolid => RunExtrudeFootprintSolid(step),
                _ => Fail(step.StepId, "Nieznany krok.")
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail(step.StepId, ex.Message);
        }
    }

    private StepLog RunImportPointsCsv(WorkflowStep step)
    {
        string path = step.Parameters.TryGetValue("path", out string? p) ? p : "";
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            // użyj points.csv z archiwum jeśli brak path
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            if (data.Points.Length == 0)
                return Fail(step.StepId, "Brak punktów w projekcie i brak pliku CSV.");
            return Ok(step.StepId, $"Punkty w projekcie: {data.Points.Length}");
        }
        var imported = SurveyFormatExchange.ImportConfigurableText(
            path, ';', hasHeader: true, colNr: 0, colX: 1, colY: 2, colH: 3, colCode: 4, decimalComma: true);
        ProjectArchiveStore.SavePoints(_projectPath, imported.ToArray());
        return Ok(step.StepId, $"Zaimportowano {imported.Count} punktów z CSV.");
    }

    private async Task<StepLog> RunBuildTinAsync()
    {
        _ct.ThrowIfCancellationRequested();
        ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
        if (data.Points.Length < 3)
            return Fail(WorkflowStepIds.BuildTinFromPoints, "Za mało punktów do TIN.");
        var result = await Task.Run(() =>
            TinSurfaceBuilder.FromSurveyPoints(data.Points, "Workflow TIN"), _ct).ConfigureAwait(false);
        SurfaceModelStore.Save(_projectPath, result.Model);
        return Ok(WorkflowStepIds.BuildTinFromPoints, result.Summary);
    }

    private StepLog RunComputeSection(WorkflowStep step)
    {
        double stepM = 2.0;
        if (step.Parameters.TryGetValue("stepM", out string? sm) &&
            double.TryParse(sm.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            stepM = v;

        ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
        var index = SurfaceModelStore.ReadIndex(_projectPath);
        if (index.Items.Count == 0)
            return Fail(WorkflowStepIds.ComputeSection, "Brak TIN w archiwum.");
        SurfaceModel? model = SurfaceModelStore.Read(_projectPath, index.Items[^1].Id);
        if (model is null || model.Vertices.Count == 0)
            return Fail(WorkflowStepIds.ComputeSection, "Nie wczytano TIN.");

        double minX = model.Vertices.Min(v => v.X), maxX = model.Vertices.Max(v => v.X);
        double midY = (model.Vertices.Min(v => v.Y) + model.Vertices.Max(v => v.Y)) * 0.5;
        var axis = new List<MapVertex> { new(minX, midY), new(maxX, midY) };
        var sec = SurfaceSectionService.SampleAlongAxis(model, axis, stepM);
        string dir = Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath();
        File.WriteAllText(Path.Combine(dir, "workflow_przekroj.csv"), SurfaceSectionService.ToCsv(sec.Samples));
        return Ok(WorkflowStepIds.ComputeSection, sec.Summary);
    }

    private StepLog RunExportOperatPdf(WorkflowStep step)
    {
        OperatIndex idx = ProjectArchiveStore.ReadOperatIndex(_projectPath);
        OperatDocument doc;
        if (idx.Items.Count > 0)
        {
            doc = ProjectArchiveStore.ReadOperatDocument(_projectPath, idx.Items[0].Id)
                  ?? OperatDocumentStore.CreateFromTemplate(OperatType.MapaSytuacyjna, "Workflow", "", "", "", "PL-2000", "PL-EVRF2007-NH");
        }
        else
        {
            doc = OperatDocumentStore.CreateFromTemplate(OperatType.MapaSytuacyjna, "Workflow operat", "", "", "", "PL-2000", "PL-EVRF2007-NH");
            OperatDocumentStore.SaveDocument(_projectPath, doc);
        }

        string dir = step.Parameters.TryGetValue("dir", out string? d) ? d : Path.GetDirectoryName(_projectPath)!;
        Directory.CreateDirectory(dir);
        string pdf = Path.Combine(dir, "workflow_operat.pdf");
        string text = OperatDocumentStore.ComposePlainText(doc);
        ProtocolDocumentExporter.ExportText(pdf, text, "PDF");
        return Ok(WorkflowStepIds.ExportOperatPdf, "PDF: " + pdf);
    }

    private StepLog RunParcelTable()
    {
        DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
        if (drawing.Parcels.Count == 0 && drawing.Entities.All(e => e.Vertices.Count < 3))
            return Fail(WorkflowStepIds.RunParcelTable, "Brak działek na mapie.");

        OperatDocument doc = OperatDocumentStore.CreateFromTemplate(OperatType.MapaSytuacyjna, "Raport działek", "", "", "", "PL-2000", "PL-EVRF2007-NH");
        OperatComposer.InsertParcelTableFromDrawing(doc, drawing);
        OperatDocumentStore.SaveDocument(_projectPath, doc);
        return Ok(WorkflowStepIds.RunParcelTable, $"Tabela działek: {drawing.Parcels.Count} poligonów.");
    }

    private async Task<StepLog> RunAlignEpochsDemoAsync()
    {
        var (a, b) = MlsEpochAligner.CreateSyntheticEpochPair(20_000);
        var align = await MlsEpochAligner.AlignAsync(a, b, ct: _ct).ConfigureAwait(false);
        var dh = EpochCompareService.ComputeDeltaHMap(a, align.AlignedMovingCloud, maxSamples: 1000);
        var reg = EpochRegistryStore.Read(_projectPath);
        reg.Items.Add(new Models.Monitoring.EpochRecord
        {
            EpochDate = DateTimeOffset.Now.AddMonths(-1),
            Source = Models.Monitoring.EpochSourceKind.Mls,
            Notes = "workflow ref"
        });
        reg.Items.Add(new Models.Monitoring.EpochRecord
        {
            EpochDate = DateTimeOffset.Now,
            Source = Models.Monitoring.EpochSourceKind.Mls,
            Notes = "workflow mov"
        });
        EpochRegistryStore.Save(_projectPath, reg);
        return Ok(WorkflowStepIds.AlignEpochsDemo, align.Summary + " · " + dh.Summary);
    }

    private StepLog RunCountPointsInPolygon()
    {
        DrawingDocument drawing = DrawingDocumentStore.LoadFromProject(_projectPath);
        DrawingLayer? poly = drawing.Layers.FirstOrDefault(l =>
            l.GeometryKind == DrawingGeometryKind.Area ||
            l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase));
        DrawingLayer? pts = drawing.Layers.FirstOrDefault(l => l.IsProjectPointsLayer);
        if (poly is null || pts is null)
            return Fail(WorkflowStepIds.CountPointsInPolygon, "Brak warstwy działek lub punktów projektu.");

        ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
        var rows = Phase2VectorToolsService.CountPointsInPolygon(
            drawing, poly.Id, pts.Id, data.Points);
        DrawingDocumentStore.SaveToProject(_projectPath, drawing);
        double sum = rows.FirstOrDefault(r => r.Name == "SUMA")?.NumericValue ?? 0;
        return Ok(WorkflowStepIds.CountPointsInPolygon, $"Count points: suma={sum:F0}, wierszy={rows.Count}.");
    }

    private StepLog RunBuildAspectFromDem()
    {
        ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
        if (data.Points.Length < 3)
            return Fail(WorkflowStepIds.BuildAspectFromDem, "Za mało punktów z H do DEM/Aspect.");

        HeightGrid dem = DemHeightService.BuildIdwGrid(data.Points);
        HeightGrid aspect = SurfaceVolumeService.ComputeAspect(dem);
        string dir = Path.Combine(Path.GetTempPath(), "geoapp-aspect-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "aspect.asc");
        DemRasterIo.ExportAsc(aspect, path);
        return Ok(WorkflowStepIds.BuildAspectFromDem,
            $"Aspect: {aspect.Columns}×{aspect.Rows}, zapis ASC {path}");
    }

    private StepLog RunExtrudeFootprintSolid(WorkflowStep step)
    {
        double height = 3.0;
        if (step.Parameters.TryGetValue("height", out string? hRaw) &&
            double.TryParse(hRaw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double hParsed) &&
            hParsed > 0)
            height = hParsed;

        DrawingDocument drawing = DrawingDocumentStore.LoadFromProject(_projectPath);
        DrawingEntity? poly = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle && e.Vertices.Count >= 3);
        if (poly is null && drawing.Parcels.Count > 0)
        {
            var p = drawing.Parcels[0];
            poly = new DrawingEntity
            {
                Kind = DrawingEntityKind.Polygon,
                Vertices = p.Vertices.Select(v => v.Clone()).ToList(),
                Text = p.Number
            };
        }

        if (poly is null)
            return Fail(WorkflowStepIds.ExtrudeFootprintSolid, "Brak footprintu (poligon/działka).");

        var extrude = SolidExtrudeService.ExtrudeEntity(poly, baseZ: 0, heightMeters: height);
        SurfaceModelStore.Save(_projectPath, extrude.Model);
        return Ok(WorkflowStepIds.ExtrudeFootprintSolid, extrude.Summary);
    }

    private static StepLog Ok(string id, string msg) =>
        new() { StepId = id, Success = true, Message = msg };

    private static StepLog Fail(string id, string msg) =>
        new() { StepId = id, Success = false, Message = msg };

    public static string ExportTemplateJson(WorkflowTemplate t)
    {
        t.Validate();
        return System.Text.Json.JsonSerializer.Serialize(t, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    public static WorkflowTemplate ImportTemplateJson(string path)
    {
        string json = File.ReadAllText(path);
        var t = System.Text.Json.JsonSerializer.Deserialize<WorkflowTemplate>(json)
                ?? throw new InvalidOperationException("Nie można odczytać workflow JSON.");
        t.Validate();
        return t;
    }
}