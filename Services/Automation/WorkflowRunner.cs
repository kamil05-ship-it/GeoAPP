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
using GeoAPP.Models.Drone;
using GeoAPP.Services.Drone;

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

        int skipped = 0;
        for (int i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();
            WorkflowStep step = template.Steps[i];
            progress?.Report(i / (double)Math.Max(1, total));
            bool optional = step.Optional ?? WorkflowStepIds.IsDefaultOptional(step.StepId);
            StepLog log;
            try
            {
                log = await ExecuteStepAsync(step).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (optional)
            {
                log = Ok(step.StepId, "SKIP (optional): " + SoftMessage(ex.Message));
            }

            if (!log.Success && optional)
            {
                log = Ok(step.StepId, "SKIP (optional): " + SoftMessage(log.Message));
            }

            if (log.Message.StartsWith("SKIP", StringComparison.OrdinalIgnoreCase))
                skipped++;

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
        string skipNote = skipped > 0 ? $" · opcjonalne SKIP={skipped}" : "";
        return new RunResult
        {
            Logs = logs,
            Summary = $"Workflow «{template.Name}»: {logs.Count} kroków OK{skipNote}"
        };
    }

    private static string SoftMessage(string msg) =>
        string.IsNullOrWhiteSpace(msg) ? "brak danych" :
        msg.Length > 180 ? msg[..180] + "…" : msg;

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
                WorkflowStepIds.DroneAlignPhotos => await RunDroneAlignAsync(step).ConfigureAwait(false),
                WorkflowStepIds.DroneApplyGcpBundle => RunDroneGcp(step),
                WorkflowStepIds.DroneDenseProducts => await RunDroneDenseAsync(step).ConfigureAwait(false),
                WorkflowStepIds.DroneQaProtocol => await RunDroneQaAsync(step).ConfigureAwait(false),
                WorkflowStepIds.DronePlanFlight => RunDronePlanFlight(step),
                WorkflowStepIds.DroneExportProducts => RunDroneExport(step),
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

    private async Task<StepLog> RunDroneAlignAsync(WorkflowStep step)
    {
        _ct.ThrowIfCancellationRequested();
        DroneFlightSession? session = DroneFlightSessionStore.TryLoad(_projectPath);
        bool useDemo = step.Parameters.TryGetValue("demo", out string? d) &&
                       d.Equals("1", StringComparison.OrdinalIgnoreCase);

        if (step.Parameters.TryGetValue("photosDir", out string? photosDir) &&
            !string.IsNullOrWhiteSpace(photosDir))
        {
            if (!Directory.Exists(photosDir))
            {
                if (useDemo) { /* fall through to demo */ }
                else
                    return Fail(WorkflowStepIds.DroneAlignPhotos,
                        $"photosDir nie istnieje: {photosDir}");
            }
            else
            {
                var paths = Directory.EnumerateFiles(photosDir)
                    .Where(f =>
                    {
                        string e = Path.GetExtension(f);
                        return e.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                               || e.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                               || e.Equals(".tif", StringComparison.OrdinalIgnoreCase)
                               || e.Equals(".tiff", StringComparison.OrdinalIgnoreCase)
                               || e.Equals(".png", StringComparison.OrdinalIgnoreCase);
                    })
                    .Where(f =>
                    {
                        try { return new FileInfo(f).Length >= 64; }
                        catch { return false; }
                    })
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .Take(500)
                    .ToList();
                if (paths.Count >= 2)
                {
                    var imported = await DronePhotoImporter.ImportAsync(paths, ct: _ct).ConfigureAwait(false);
                    var alignDir = await PhotogrammetryAligner.AlignAsync(imported, ct: _ct).ConfigureAwait(false);
                    if (!alignDir.Success)
                        return Fail(WorkflowStepIds.DroneAlignPhotos, alignDir.ReportText);
                    session = DroneFlightSessionStore.FromAlignment(
                        "workflow-" + Path.GetFileName(photosDir), imported, alignDir);
                    DroneFlightSessionStore.Save(_projectPath, session);
                    return Ok(WorkflowStepIds.DroneAlignPhotos,
                        $"{alignDir.Method}: {alignDir.AlignedPhotoCount}/{alignDir.PhotoCount} · dir={photosDir}");
                }

                if (!useDemo && (session is null || session.Photos.Count < 2))
                    return Fail(WorkflowStepIds.DroneAlignPhotos,
                        $"photosDir ma <2 obrazów (≥64 B): {photosDir}");
            }
        }

        if ((session is null || session.Photos.Count < 2) && useDemo)
        {
            var demo = PhotogrammetryAligner.CreateSyntheticDemo();
            var photos = PhotogrammetryAligner.CreateSyntheticDemoPhotos();
            session = DroneFlightSessionStore.FromAlignment("workflow-demo", photos, demo);
            DroneFlightSessionStore.Save(_projectPath, session);
            return Ok(WorkflowStepIds.DroneAlignPhotos,
                $"Demo Hybrid: {demo.AlignedPhotoCount} cam · sparse={demo.SparsePointCount}");
        }

        if (session is null || session.Photos.Count < 2)
            return Fail(WorkflowStepIds.DroneAlignPhotos,
                "Brak sesji drone-flight.json (≥2 zdjęcia). Param demo=1 lub photosDir=…");

        var active = session.Photos.Where(p => !p.Rejected).ToList();
        var align = await PhotogrammetryAligner.AlignAsync(active, ct: _ct).ConfigureAwait(false);
        if (!align.Success)
            return Fail(WorkflowStepIds.DroneAlignPhotos, align.ReportText);

        session.CameraPoses = new List<DroneCameraPose>(align.Cameras);
        session.SparsePoints = new List<DroneSparsePoint>(align.SparsePoints);
        session.LastAlignment = new DroneAlignmentSummary
        {
            Method = align.Method,
            PhotoCount = align.PhotoCount,
            AlignedPhotoCount = align.AlignedPhotoCount,
            RejectedPairCount = align.RejectedPairCount,
            SparsePointCount = align.SparsePointCount,
            MeanResidualPx = align.MeanResidualPx,
            CoverageRatio = align.CoverageRatio,
            ReportText = align.ReportText
        };
        DroneFlightSessionStore.Save(_projectPath, session);
        return Ok(WorkflowStepIds.DroneAlignPhotos,
            $"{align.Method}: {align.AlignedPhotoCount}/{align.PhotoCount} · sparse={align.SparsePointCount}");
    }

    private StepLog RunDroneGcp(WorkflowStep step)
    {
        DroneFlightSession? session = DroneFlightSessionStore.TryLoad(_projectPath);
        if (session is null)
            return Fail(WorkflowStepIds.DroneApplyGcpBundle, "Brak sesji drone-flight.");
        if (session.Gcps.Count < 3)
            return Fail(WorkflowStepIds.DroneApplyGcpBundle,
                $"Brak GCP (n={session.Gcps.Count}) — krok opcjonalny.");
        if (session.CameraPoses.Count < 2)
            return Fail(WorkflowStepIds.DroneApplyGcpBundle, "Brak kamer po align.");

        var bundle = DroneGcpBundle.Apply(session.Gcps, session.CameraPoses, session.Photos, session.SparsePoints);
        if (!bundle.Success)
            return Fail(WorkflowStepIds.DroneApplyGcpBundle, bundle.Summary);

        session.CameraPoses = new List<DroneCameraPose>(bundle.TransformedCameras);
        session.SparsePoints = new List<DroneSparsePoint>(bundle.TransformedSparse);
        session.LastGcpGeoref = new DroneGcpGeorefSummary
        {
            ControlCount = bundle.ControlCount,
            CheckCount = bundle.CheckCount,
            ControlRmseM = bundle.ControlRmseM,
            CheckRmseM = bundle.CheckRmseM,
            MaxCheckDeltaM = bundle.MaxCheckDeltaM,
            ReportText = bundle.ReportText,
            Summary = bundle.Summary
        };
        DroneFlightSessionStore.Save(_projectPath, session);
        return Ok(WorkflowStepIds.DroneApplyGcpBundle, bundle.Summary);
    }

    private async Task<StepLog> RunDroneDenseAsync(WorkflowStep step)
    {
        _ct.ThrowIfCancellationRequested();
        DroneFlightSession? session = DroneFlightSessionStore.TryLoad(_projectPath);
        if (session is null)
            return Fail(WorkflowStepIds.DroneDenseProducts,
                "Brak sesji drone-flight — uruchom align (demo=1 lub photosDir).");
        if (session.SparsePoints.Count < 20 || session.CameraPoses.Count(c => c.Aligned) < 2)
            return Fail(WorkflowStepIds.DroneDenseProducts,
                $"Za mało sparse/kamer do dense (sparse={session.SparsePoints.Count}, " +
                $"aligned={session.CameraPoses.Count(c => c.Aligned)}).");

        var quality = DenseQualityTier.Preview;
        if (step.Parameters.TryGetValue("quality", out string? q))
        {
            quality = q.ToLowerInvariant() switch
            {
                "high" => DenseQualityTier.High,
                "medium" => DenseQualityTier.Medium,
                _ => DenseQualityTier.Preview
            };
        }

        var dense = await DroneDenseReconstruction.BuildAsync(
            session.CameraPoses, session.SparsePoints, session.Photos,
            quality: quality, ct: _ct).ConfigureAwait(false);
        if (!dense.Success)
            return Fail(WorkflowStepIds.DroneDenseProducts, dense.Summary);

        session.LastDense = new DroneDenseSummary
        {
            DensePointCount = dense.DensePointCount,
            GroundPointCount = dense.GroundPointCount,
            CellSizeM = dense.CellSizeM,
            Summary = dense.Summary,
            ReportText = dense.ReportText
        };
        DroneFlightSessionStore.Save(_projectPath, session);

        // Cache products next to project for export step
        string dir = Path.Combine(Path.GetDirectoryName(_projectPath)!, "workflow-drone");
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, "dense-report.txt"), dense.ReportText, _ct)
            .ConfigureAwait(false);
        if (dense.Ortho is not null)
        {
            string png = Path.Combine(dir, "ortho.png");
            string tfw = Path.Combine(dir, "ortho.pgw");
            await DroneProductExporter.WriteOrthoPngAsync(dense.Ortho, png, tfw, _ct)
                .ConfigureAwait(false);
        }

        return Ok(WorkflowStepIds.DroneDenseProducts, dense.Summary);
    }

    private async Task<StepLog> RunDroneQaAsync(WorkflowStep step)
    {
        _ct.ThrowIfCancellationRequested();
        DroneFlightSession? session = DroneFlightSessionStore.TryLoad(_projectPath);
        if (session is null)
            return Fail(WorkflowStepIds.DroneQaProtocol,
                "Brak sesji drone-flight — uruchom align najpierw.");
        if (session.CameraPoses.Count(c => c.Aligned) < 2)
            return Fail(WorkflowStepIds.DroneQaProtocol,
                $"Brak kamer aligned (n={session.CameraPoses.Count}).");

        var qa = await DroneQaService.BuildAsync(
            session.CameraPoses, session.Photos, session.Gcps, ct: _ct)
            .ConfigureAwait(false);
        if (!qa.Success)
            return Fail(WorkflowStepIds.DroneQaProtocol, qa.Summary);

        session.LastQa = new DroneQaSummary
        {
            MeanGsdCm = qa.MeanGsdCm,
            MedianOverlapPct = qa.MedianOverlapPct,
            CoverageRatio = qa.CoverageRatio,
            GcpControlRmseM = qa.GcpControlRmseM,
            GcpCheckRmseM = qa.GcpCheckRmseM,
            DsmControlRmseM = qa.DsmControlRmseM,
            FootprintCount = qa.FootprintCount,
            Summary = qa.Summary,
            ReportText = qa.ReportText
        };
        DroneFlightSessionStore.Save(_projectPath, session);
        string dir = Path.Combine(Path.GetDirectoryName(_projectPath)!, "workflow-drone");
        Directory.CreateDirectory(dir);
        await DroneQaService.ExportProtocolAsync(qa, dir, _ct).ConfigureAwait(false);
        return Ok(WorkflowStepIds.DroneQaProtocol, qa.Summary);
    }

    private StepLog RunDronePlanFlight(WorkflowStep step)
    {
        double w = ParseD(step, "widthM", 120);
        double h = ParseD(step, "heightM", 90);
        double alt = ParseD(step, "altM", 80);
        bool corridor = step.Parameters.TryGetValue("mode", out string? mode) &&
                        mode.Equals("corridor", StringComparison.OrdinalIgnoreCase);

        DroneFlightSession? session = DroneFlightSessionStore.TryLoad(_projectPath);
        DronePhoto? sample = session?.Photos.FirstOrDefault(p => p.WidthPx > 0);
        DroneCameraPreset? preset = null;
        if (!string.IsNullOrWhiteSpace(session?.CameraPresetId))
            preset = DroneCameraPresetCatalog.All.FirstOrDefault(p =>
                p.Id.Equals(session!.CameraPresetId, StringComparison.OrdinalIgnoreCase));
        DroneFlightPlanner.ResolveCameraOptics(preset, sample,
            out double sw, out double fl, out int iw, out int ih);

        DroneFlightPlan plan = corridor
            ? DroneFlightPlanner.PlanCorridor(0, 0, w, Math.Max(20, h * 0.25), alt,
                sensorWidthMm: sw, focalMm: fl, imageWidthPx: iw, imageHeightPx: ih)
            : DroneFlightPlanner.PlanGrid(0, 0, w, h, alt,
                sensorWidthMm: sw, focalMm: fl, imageWidthPx: iw, imageHeightPx: ih,
                edgePaddingM: 2);

        string dir = Path.Combine(Path.GetDirectoryName(_projectPath)!, "workflow-drone");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "flight-plan.csv"), DroneFlightPlanner.ExportWaypointsCsv(plan));
        File.WriteAllText(Path.Combine(dir, "flight-plan.txt"), plan.Summary);
        return Ok(WorkflowStepIds.DronePlanFlight, plan.Summary);
    }

    private StepLog RunDroneExport(WorkflowStep step)
    {
        DroneFlightSession? session = DroneFlightSessionStore.TryLoad(_projectPath);
        if (session is null)
            return Fail(WorkflowStepIds.DroneExportProducts, "Brak sesji.");
        string dir = step.Parameters.TryGetValue("dir", out string? d)
            ? d
            : Path.Combine(Path.GetDirectoryName(_projectPath)!, "workflow-drone");
        Directory.CreateDirectory(dir);
        string cams = Path.Combine(dir, "cameras.csv");
        var sb = new StringBuilder();
        sb.AppendLine("photo,x,y,z,yaw,pitch,aligned,matches,residual");
        foreach (var c in session.CameraPoses)
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{c.FileName},{c.X:F4},{c.Y:F4},{c.Z:F4},{c.YawRad:F6},{c.PitchRad:F6},{c.Aligned},{c.MatchCount},{c.ResidualPx:F3}"));
        }
        File.WriteAllText(cams, sb.ToString());
        File.WriteAllText(Path.Combine(dir, "session-notes.txt"),
            session.LastAlignment?.ReportText ?? session.Notes);
        return Ok(WorkflowStepIds.DroneExportProducts,
            $"Eksport: {session.CameraPoses.Count} kamer → {dir}");
    }

    private static double ParseD(WorkflowStep step, string key, double fallback)
    {
        if (!step.Parameters.TryGetValue(key, out string? raw)) return fallback;
        return double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
            ? v : fallback;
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