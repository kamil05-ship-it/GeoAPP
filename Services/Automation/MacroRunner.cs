using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models;
using GeoAPP.Models.Automation;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Drone;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Automation;

/// <summary>Wykonanie makro — tylko MacroActionIds z whitelisty.</summary>
public sealed class MacroRunner
{
    public sealed class StepLog
    {
        public string ActionId { get; init; } = "";
        public bool Success { get; init; }
        public string Message { get; init; } = "";
    }

    public sealed class RunResult
    {
        public List<StepLog> Logs { get; init; } = [];
        public bool Cancelled { get; init; }
        public bool Success => !Cancelled && Logs.Count > 0 && Logs.All(l => l.Success);
        public string Summary { get; init; } = "";
    }

    public sealed class Context
    {
        public string? ProjectPath { get; init; }
        public PointCloudBuffer? Cloud { get; init; }
        public SurfaceModel? Surface { get; init; }
        public ObjectLibModel? ObjectLib { get; init; }
        public string WorkDir { get; init; } = Path.GetTempPath();
    }

    private readonly Context _ctx;

    public MacroRunner(Context ctx) => _ctx = ctx ?? new Context();

    public async Task<RunResult> RunAsync(
        MacroDefinition macro,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        macro.Validate();
        var logs = new List<StepLog>();
        int total = macro.Steps.Count;

        for (int i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(i / (double)total);
            StepLog log = await ExecuteAsync(macro.Steps[i], ct).ConfigureAwait(false);
            logs.Add(log);
            if (!log.Success)
            {
                return new RunResult
                {
                    Logs = logs,
                    Summary = $"Makro «{macro.Name}» przerwane na {log.ActionId}: {log.Message}"
                };
            }
        }

        progress?.Report(1);
        return new RunResult
        {
            Logs = logs,
            Summary = $"Makro «{macro.Name}»: {logs.Count} kroków OK"
        };
    }

    private async Task<StepLog> ExecuteAsync(MacroStep step, CancellationToken ct)
    {
        if (!MacroActionIds.IsAllowed(step.ActionId))
            return Fail(step.ActionId, "Akcja spoza whitelisty.");

        try
        {
            return step.ActionId switch
            {
                MacroActionIds.RunWorkflowByName => await RunWorkflowByNameAsync(step, ct).ConfigureAwait(false),
                MacroActionIds.ObjectLibDetectCategory => RunDetectCategory(step),
                MacroActionIds.ObjectLibDetectBatch => RunDetectBatch(step),
                MacroActionIds.ObjectLibAutoModelCategory => RunAutoModelCategory(step),
                MacroActionIds.ObjectLibDetectThenAutoModel => RunDetectThenAuto(step),
                MacroActionIds.ChessboardCalibDemo => RunChessboardDemo(),
                MacroActionIds.PostFlightProductsDemo => await RunPostFlightDemoAsync(ct).ConfigureAwait(false),
                MacroActionIds.ClassifyCloudHybrid => RunClassifyHybrid(),
                MacroActionIds.DetectImproveSmoke => RunDetectImproveSmoke(),
                MacroActionIds.ExportMacroCatalogJson => RunExportMacroCatalogJson(),
                MacroActionIds.ObjectLibMergeClose => RunMergeClose(step),
                _ => Fail(step.ActionId, "Nieznana akcja.")
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail(step.ActionId, ex.Message);
        }
    }

    private async Task<StepLog> RunWorkflowByNameAsync(MacroStep step, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_ctx.ProjectPath) || !File.Exists(_ctx.ProjectPath))
            return Fail(step.ActionId, "Wymagany otwarty projekt .prj.");
        string name = step.Parameters.GetValueOrDefault("name") ?? "";
        WorkflowTemplate? template = WorkflowCatalog.FindByName(name);
        if (template is null)
            return Fail(step.ActionId, $"Brak workflow «{name}».");
        var runner = new WorkflowRunner(_ctx.ProjectPath);
        WorkflowRunner.RunResult result = await runner.RunAsync(template, ct: ct).ConfigureAwait(false);
        return result.Success
            ? Ok(step.ActionId, result.Summary)
            : Fail(step.ActionId, result.Summary);
    }

    private StepLog RunDetectCategory(MacroStep step)
    {
        ObjectLibModel model = EnsureObjectLib();
        if (!TryParseCategory(step.Parameters.GetValueOrDefault("category"), out ObjectLibCategory cat))
            return Fail(step.ActionId, "Parametr category wymagany.");
        var cloud = EnsureCloud();
        var det = ElementAutoDetector.Detect(cat, cloud, _ctx.Surface, minConfidence: 0.2);
        model.Detections.RemoveAll(d => d.Category == cat);
        model.Detections.AddRange(det.Items);
        PersistObjectLib(model);
        return Ok(step.ActionId, det.Summary);
    }

    private StepLog RunDetectBatch(MacroStep step)
    {
        ObjectLibModel model = EnsureObjectLib();
        var cats = ParseCategories(step.Parameters.GetValueOrDefault("categories"));
        if (cats.Count == 0)
            cats = [ObjectLibCategory.Wall, ObjectLibCategory.Floor, ObjectLibCategory.Roof];
        var cloud = EnsureCloud();
        var batch = ElementAutoDetector.DetectMany(cats, cloud, _ctx.Surface, minConfidence: 0.2);
        foreach (var cat in cats)
            model.Detections.RemoveAll(d => d.Category == cat);
        model.Detections.AddRange(batch.Items);
        PersistObjectLib(model);
        return Ok(step.ActionId, batch.Summary);
    }

    private StepLog RunAutoModelCategory(MacroStep step)
    {
        ObjectLibModel model = EnsureObjectLib();
        if (!TryParseCategory(step.Parameters.GetValueOrDefault("category"), out ObjectLibCategory cat))
            return Fail(step.ActionId, "Parametr category wymagany.");
        ObjectLibToolId? tool = MapAutoModelTool(cat);
        if (tool is null)
            return Fail(step.ActionId, $"Brak AutoModel dla {cat}.");
        string work = EnsureWorkDir();
        DrawingDocument drawing = LoadDrawing();
        IReadOnlyList<SurveyPoint> points = LoadPoints();
        var result = ObjectLibToolkit.Run(tool.Value, model, drawing, _ctx.Surface, EnsureCloud(), points, work);
        PersistObjectLib(model);
        PersistDrawing(drawing);
        return result.Ok ? Ok(step.ActionId, result.Message) : Fail(step.ActionId, result.Message);
    }

    private StepLog RunDetectThenAuto(MacroStep step)
    {
        ObjectLibModel model = EnsureObjectLib();
        var cats = ParseCategories(step.Parameters.GetValueOrDefault("categories"));
        if (cats.Count == 0)
            return Fail(step.ActionId, "Parametr categories wymagany.");
        var cloud = EnsureCloud();
        string work = EnsureWorkDir();
        DrawingDocument drawing = LoadDrawing();
        IReadOnlyList<SurveyPoint> points = LoadPoints();
        var messages = new List<string>();

        foreach (var cat in cats)
        {
            var det = ElementAutoDetector.Detect(cat, cloud, _ctx.Surface, minConfidence: 0.2);
            model.Detections.RemoveAll(d => d.Category == cat);
            model.Detections.AddRange(det.Items);
            messages.Add(det.Summary);

            ObjectLibToolId? detectTool = MapDetectTool(cat);
            if (detectTool is not null)
            {
                var dr = ObjectLibToolkit.Run(detectTool.Value, model, drawing, _ctx.Surface, cloud, points, work);
                messages.Add($"{detectTool}: {(dr.Ok ? "OK" : "FAIL")} {dr.Message}");
            }

            ObjectLibToolId? autoTool = MapAutoModelTool(cat);
            if (autoTool is not null)
            {
                var ar = ObjectLibToolkit.Run(autoTool.Value, model, drawing, _ctx.Surface, cloud, points, work);
                messages.Add($"{autoTool}: {(ar.Ok ? "OK" : "FAIL")} {ar.Message}");
            }
        }

        PersistObjectLib(model);
        PersistDrawing(drawing);
        return Ok(step.ActionId, string.Join(" · ", messages));
    }

    private static StepLog RunChessboardDemo()
    {
        using var board = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40, noise: 8);
        var detect = DroneChessboardCalibration.DetectFromBitmap(board, 9, 6, 0.05);
        if (!detect.Success)
        {
            // mild noise may fail older detectors; still try clean board
            using var clean = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40);
            detect = DroneChessboardCalibration.DetectFromBitmap(clean, 9, 6, 0.05);
        }
        if (!detect.Success)
            return Fail(MacroActionIds.ChessboardCalibDemo, detect.Summary);

        // second view: mild rotation improves Zhang-lite conditioning
        using var boardRot = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40, noise: 4, rotationDeg: 5);
        var detectRot = DroneChessboardCalibration.DetectFromBitmap(boardRot, 9, 6, 0.05);
        var views = new List<DroneChessboardDetectionResult> { detect };
        if (detectRot.Success)
            views.Add(detectRot);

        var solve = DroneChessboardCalibration.SolveIntrinsics(views, 640, 480, sensorWidthMm: 13.2);
        if (!solve.Success)
            return Fail(MacroActionIds.ChessboardCalibDemo, solve.Summary);
        string rotNote = detectRot.Success ? $" · rot5° {detectRot.DetectionScore:F2}" : "";
        return Ok(MacroActionIds.ChessboardCalibDemo, $"{detect.Summary}{rotNote} · views={views.Count} · {solve.Summary}");
    }

    private async Task<StepLog> RunPostFlightDemoAsync(CancellationToken ct)
    {
        string work = EnsureWorkDir();
        string pfDir = Path.Combine(work, "macro_postflight");
        Directory.CreateDirectory(pfDir);
        var dense = DroneDenseReconstruction.CreateSyntheticDenseDemo(DenseQualityTier.Preview);
        if (!dense.Success || dense.DenseCloud is null)
            return Fail(MacroActionIds.PostFlightProductsDemo, "Dense demo failed.");
        var post = await DronePostFlightProductPipeline.BuildFromDenseAsync(
            dense, exportDirectory: pfDir, ct: ct).ConfigureAwait(false);
        return post.Success
            ? Ok(MacroActionIds.PostFlightProductsDemo, post.Summary)
            : Fail(MacroActionIds.PostFlightProductsDemo, post.Summary);
    }

    private StepLog RunClassifyHybrid()
    {
        var cloud = EnsureCloud();
        var result = PointCloudClassifier.Classify(cloud, ClassificationMethodId.GeoAppHybrid);
        return Ok(MacroActionIds.ClassifyCloudHybrid,
            $"{result.Summary} · pts={cloud.Count} classified={cloud.HasClassification}");
    }

    private StepLog RunMergeClose(MacroStep step)
    {
        ObjectLibModel model = EnsureObjectLib();
        double meters = 2.0;
        if (step.Parameters.TryGetValue("meters", out string? m) &&
            double.TryParse(m.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double v))
            meters = v;
        int before = model.Detections.Count;
        var merged = ElementAutoDetector.MergeClose(model.Detections, meters);
        model.Detections.Clear();
        model.Detections.AddRange(merged);
        PersistObjectLib(model);
        return Ok(step.ActionId, $"MergeClose ≤{meters:F1}m: {before} → {merged.Count}");
    }

    private StepLog RunExportMacroCatalogJson()
    {
        string work = EnsureWorkDir();
        string path = Path.Combine(work, "macros-catalog.json");
        var payload = MacroCatalog.BuiltIn.Select(m => new
        {
            m.Id,
            m.Name,
            m.Description,
            Module = m.Module.ToString(),
            Steps = m.Steps.Select(s => new { s.ActionId, s.Parameters }).ToList()
        }).ToList();
        string json = System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions
        {
            WriteIndented = true
        });
        File.WriteAllText(path, json);
        return Ok(MacroActionIds.ExportMacroCatalogJson, $"Zapisano {payload.Count} makr → {path}");
    }

    private StepLog RunDetectImproveSmoke()
    {
        // Tracks
        var synth = new PointCloudBuffer();
        for (double x = 0; x <= 40; x += 0.15)
        {
            synth.AddWorldPoint(x, 5.0, 100.10, intensity: 210f, classification: AsprsClassification.Rail);
            synth.AddWorldPoint(x, 5.0 + ElementAutoDetector.StandardTrackGaugeM, 100.12, intensity: 220f,
                classification: AsprsClassification.Rail);
            synth.AddWorldPoint(x, 5.02, 100.11, intensity: 190f, classification: AsprsClassification.Rail);
            synth.AddWorldPoint(x, 5.0 + ElementAutoDetector.StandardTrackGaugeM - 0.02, 100.13, intensity: 200f,
                classification: AsprsClassification.Rail);
        }
        // wall + full-height door gap for Opening v3.1
        for (double y = 0; y <= 8; y += 0.1)
        for (double z = 100; z <= 103; z += 0.15)
        {
            if (y >= 3.2 && y <= 4.4) continue; // door cutout
            synth.AddWorldPoint(10.0, y, z, intensity: 120f, classification: AsprsClassification.Building);
            synth.AddWorldPoint(10.05, y, z, intensity: 118f, classification: AsprsClassification.Building);
        }
        // second façade with window cutout (sill remains → kind=window)
        for (double y = 0; y <= 8; y += 0.1)
        for (double z = 100; z <= 103; z += 0.15)
        {
            if (y >= 5.0 && y <= 6.2 && z >= 101.0 && z <= 102.4) continue; // window hole
            synth.AddWorldPoint(20.0, y, z, intensity: 125f, classification: AsprsClassification.Building);
            synth.AddWorldPoint(20.05, y, z, intensity: 122f, classification: AsprsClassification.Building);
        }
        // curb strip (road + sidewalk interface)
        for (double x = 0; x <= 20; x += 0.12)
        {
            synth.AddWorldPoint(x, 0.0, 100.05, intensity: 90f, classification: AsprsClassification.RoadSurface);
            synth.AddWorldPoint(x, 0.12, 100.22, intensity: 95f, classification: AsprsClassification.Sidewalk);
        }
        // column
        for (double z = 100; z <= 103.2; z += 0.08)
        for (double a = 0; a < Math.PI * 2; a += 0.45)
            synth.AddWorldPoint(15 + 0.18 * Math.Cos(a), 15 + 0.18 * Math.Sin(a), z, intensity: 160f,
                classification: AsprsClassification.Building);
        // floor slab
        for (double x = 12; x <= 18; x += 0.25)
        for (double y = 12; y <= 18; y += 0.25)
            synth.AddWorldPoint(x, y, 100.02, intensity: 70f, classification: AsprsClassification.Ground);
        // vehicle blob
        for (double x = 25; x <= 29.2; x += 0.15)
        for (double y = 8; y <= 10.0; y += 0.15)
        for (double z = 100.05; z <= 101.4; z += 0.2)
            synth.AddWorldPoint(x, y, z, intensity: 180f, classification: AsprsClassification.Vehicle);
        // vegetation cluster
        for (double x = 30; x <= 32; x += 0.2)
        for (double y = 14; y <= 16; y += 0.2)
        for (double z = 100.1; z <= 103.5; z += 0.25)
            synth.AddWorldPoint(x, y, z, intensity: 40f, classification: AsprsClassification.HighVegetation);
        // pitched roof plane (~25°) building class
        for (double x = 40; x <= 48; x += 0.3)
        for (double y = 20; y <= 26; y += 0.3)
        {
            double z = 105.0 + (x - 40) * Math.Tan(25.0 * Math.PI / 180.0);
            synth.AddWorldPoint(x, y, z, intensity: 140f, classification: AsprsClassification.Building);
        }
        // building mass volume (separate footprint — sparse enough not to starve GridCluster)
        for (double x = 85; x <= 95; x += 0.55)
        for (double y = 30; y <= 38; y += 0.55)
        for (double z = 100.0; z <= 108.0; z += 0.8)
            synth.AddWorldPoint(x, y, z, intensity: 130f, classification: AsprsClassification.Building);
        // horizontal pipe cylinder along X
        for (double x = 100; x <= 112; x += 0.2)
        for (double a = 0; a < Math.PI * 2; a += 0.5)
        {
            double r = 0.12;
            synth.AddWorldPoint(x, 40 + r * Math.Cos(a), 101.5 + r * Math.Sin(a), intensity: 200f,
                classification: AsprsClassification.Building);
        }
        // vertical riser pipe
        for (double z = 100.2; z <= 104.5; z += 0.12)
        for (double a = 0; a < Math.PI * 2; a += 0.5)
        {
            double r = 0.10;
            synth.AddWorldPoint(108 + r * Math.Cos(a), 45 + r * Math.Sin(a), z, intensity: 195f,
                classification: AsprsClassification.Building);
        }
        // ramp strip ~8% grade along X
        for (double x = 50; x <= 62; x += 0.25)
        for (double y = 4; y <= 6.5; y += 0.25)
        {
            double z = 100.0 + (x - 50) * 0.08;
            synth.AddWorldPoint(x, y, z, intensity: 110f, classification: AsprsClassification.Ground);
        }
        // room volume for Space (floor + ceiling above same footprint) → ~2.8 m clear
        for (double x = 70; x <= 76; x += 0.3)
        for (double y = 10; y <= 14; y += 0.3)
        {
            synth.AddWorldPoint(x, y, 100.0, intensity: 75f, classification: AsprsClassification.Ground);
            synth.AddWorldPoint(x, y, 102.8, intensity: 85f, classification: AsprsClassification.Building);
        }
        // steel I-beam (horizontal, bright intensity) along X
        for (double x = 115; x <= 125; x += 0.12)
        {
            synth.AddWorldPoint(x, 50.0, 103.0, intensity: 230f, classification: AsprsClassification.Building);
            synth.AddWorldPoint(x, 50.05, 103.0, intensity: 225f, classification: AsprsClassification.Building);
            synth.AddWorldPoint(x, 50.0, 103.15, intensity: 228f, classification: AsprsClassification.Building);
        }
        // bright vertical steel column
        for (double z = 100.0; z <= 104.0; z += 0.1)
        {
            synth.AddWorldPoint(118.0, 55.0, z, intensity: 240f, classification: AsprsClassification.Building);
            synth.AddWorldPoint(118.05, 55.0, z, intensity: 235f, classification: AsprsClassification.Building);
            synth.AddWorldPoint(118.0, 55.05, z, intensity: 238f, classification: AsprsClassification.Building);
            synth.AddWorldPoint(118.05, 55.05, z, intensity: 236f, classification: AsprsClassification.Building);
        }
        // steel platform deck + 4 legs
        for (double x = 130; x <= 136; x += 0.25)
        for (double y = 20; y <= 24; y += 0.25)
            synth.AddWorldPoint(x, y, 101.6, intensity: 210f, classification: AsprsClassification.Building);
        foreach (var (lx, ly) in new[] { (130.3, 20.3), (135.7, 20.3), (130.3, 23.7), (135.7, 23.7) })
        {
            for (double z = 100.0; z <= 101.55; z += 0.12)
                synth.AddWorldPoint(lx, ly, z, intensity: 200f, classification: AsprsClassification.Building);
        }

        var tracks = ElementAutoDetector.Detect(ObjectLibCategory.Track, synth, minConfidence: 0.2);
        if (tracks.Items.Count == 0)
            return Fail(MacroActionIds.DetectImproveSmoke, "Track detect empty on synth rails.");

        var openings = ElementAutoDetector.Detect(ObjectLibCategory.Opening, synth, minConfidence: 0.15);
        var walls = ElementAutoDetector.Detect(ObjectLibCategory.Wall, synth, minConfidence: 0.2);
        var columns = ElementAutoDetector.Detect(ObjectLibCategory.Column, synth, minConfidence: 0.2);
        var curbs = ElementAutoDetector.Detect(ObjectLibCategory.Curb, synth, minConfidence: 0.2);
        var floors = ElementAutoDetector.Detect(ObjectLibCategory.Floor, synth, minConfidence: 0.2);
        var ceilings = ElementAutoDetector.Detect(ObjectLibCategory.Ceiling, synth, minConfidence: 0.2);
        var vehicles = ElementAutoDetector.Detect(ObjectLibCategory.Vehicle, synth, minConfidence: 0.2);
        var veg = ElementAutoDetector.Detect(ObjectLibCategory.Vegetation, synth, minConfidence: 0.2);
        var roofs = ElementAutoDetector.Detect(ObjectLibCategory.Roof, synth, minConfidence: 0.2);
        var ramps = ElementAutoDetector.Detect(ObjectLibCategory.Ramp, synth, minConfidence: 0.2);
        var spaces = ElementAutoDetector.Detect(ObjectLibCategory.Space, synth, minConfidence: 0.2);
        // TIN with a steep breakline (~50% grade along Y=0 edge) for breakline-v3.1
        var tin = new SurfaceModel
        {
            Name = "smoke-breakline",
            Vertices =
            [
                new TinVertex { X = 0, Y = 0, Z = 100 },
                new TinVertex { X = 10, Y = 0, Z = 105 }, // 5 m rise / 10 m → 50%
                new TinVertex { X = 5, Y = 8, Z = 100.5 },
                new TinVertex { X = 0, Y = 8, Z = 100.2 },
                new TinVertex { X = 10, Y = 8, Z = 100.3 }
            ],
            Triangles =
            [
                new TinTriangle { A = 0, B = 1, C = 2 },
                new TinTriangle { A = 0, B = 2, C = 3 },
                new TinTriangle { A = 1, B = 4, C = 2 }
            ]
        };
        var terrain = ElementAutoDetector.Detect(ObjectLibCategory.Terrain, synth, tin, minConfidence: 0.2);
        var rails = ElementAutoDetector.Detect(ObjectLibCategory.Rail, synth, minConfidence: 0.2);
        var mass = ElementAutoDetector.Detect(ObjectLibCategory.Mass, synth, minConfidence: 0.2);
        var pipes = ElementAutoDetector.Detect(ObjectLibCategory.Pipe, synth, minConfidence: 0.2);
        var steel = ElementAutoDetector.Detect(ObjectLibCategory.Steel, synth, minConfidence: 0.2);
        var platforms = ElementAutoDetector.Detect(ObjectLibCategory.SteelPlatform, synth, minConfidence: 0.2);
        using var board = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40);
        var chess = DroneChessboardCalibration.DetectFromBitmap(board, 9, 6, 0.05);
        if (!chess.Success)
            return Fail(MacroActionIds.DetectImproveSmoke, "Chessboard auto failed on clean synth.");
        if (floors.Items.Count == 0 || floors.Items.All(f => f.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Floor detect empty on synth slab.");
        if (!floors.Items.Any(f =>
                f.Attributes.GetValueOrDefault("plane") == "floor"
                && f.Attributes.TryGetValue("areaM2", out var fa)
                && double.TryParse(fa, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var fArea)
                && fArea >= 4.0))
            return Fail(MacroActionIds.DetectImproveSmoke, "Floor plane/area missing on synth slab.");
        if (ceilings.Items.Count == 0 || ceilings.Items.All(c => c.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Ceiling detect empty on synth room soffit.");
        if (!ceilings.Items.Any(c => c.Attributes.GetValueOrDefault("plane") == "ceiling"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Ceiling plane attr missing on synth soffit.");
        if (!walls.Items.Any(w =>
                w.Method != "demo"
                && w.Attributes.GetValueOrDefault("kind") == "strip"
                && w.Attributes.TryGetValue("heightM", out var wh)
                && double.TryParse(wh, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var wallH)
                && wallH >= 2.5
                && w.Attributes.TryGetValue("thicknessM", out var wt)
                && double.TryParse(wt, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var wallT)
                && wallT <= 0.5))
            return Fail(MacroActionIds.DetectImproveSmoke, "Wall strip height/thickness missing on synth façade.");
        if (vehicles.Items.Count == 0)
            return Fail(MacroActionIds.DetectImproveSmoke, "Vehicle detect empty on synth car.");
        if (!vehicles.Items.Any(v =>
                v.Method != "demo"
                && v.Attributes.GetValueOrDefault("kind") == "car"
                && v.Attributes.TryGetValue("lengthM", out var vl)
                && double.TryParse(vl, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var vLen)
                && vLen is >= 2.5 and <= 7.0))
            return Fail(MacroActionIds.DetectImproveSmoke, "Vehicle kind=car/length missing on synth car.");
        if (veg.Items.Count == 0 || veg.Items.All(v => v.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Vegetation detect empty on synth canopy.");
        if (!veg.Items.Any(v =>
                v.Attributes.GetValueOrDefault("kind") is "tree" or "canopy" or "shrub"
                && v.Attributes.TryGetValue("heightM", out var vh)
                && double.TryParse(vh, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var vegH)
                && vegH >= 1.0))
            return Fail(MacroActionIds.DetectImproveSmoke, "Vegetation kind/height missing on synth cluster.");
        if (roofs.Items.Count == 0 || roofs.Items.All(r => r.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Roof detect empty on synth pitch.");
        if (!roofs.Items.Any(r =>
                r.Attributes.TryGetValue("tiltDeg", out var td)
                && double.TryParse(td, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var tilt)
                && tilt is >= 18 and <= 35
                && r.Attributes.GetValueOrDefault("kind") == "medium-pitch"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Roof tiltDeg/kind missing on synth ~25° pitch.");
        if (ramps.Items.Count == 0 || ramps.Items.All(r => r.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Ramp detect empty on synth grade.");
        if (!ramps.Items.Any(r =>
                r.Attributes.TryGetValue("gradePct", out var gp)
                && double.TryParse(gp, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var g)
                && g is >= 5.0 and <= 12.0
                && r.Attributes.GetValueOrDefault("access") is "accessible" or "steep" or "gentle"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Ramp gradePct/access missing on synth ~8%.");
        if (!tracks.Items.Any(t =>
                t.Attributes.TryGetValue("gaugeM", out var gm)
                && double.TryParse(gm, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var gauge)
                && Math.Abs(gauge - ElementAutoDetector.StandardTrackGaugeM) <= 0.05
                && string.Equals(t.Attributes.GetValueOrDefault("standardGauge"), "True",
                    StringComparison.OrdinalIgnoreCase)
                && t.Attributes.GetValueOrDefault("kind") == "standard"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Track gaugeM/standardGauge/kind missing on synth rails.");
        if (!curbs.Items.Any(c =>
                c.Attributes.TryGetValue("dzM", out var dzs)
                && double.TryParse(dzs, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var dz)
                && dz is >= 0.05 and <= 0.40))
            return Fail(MacroActionIds.DetectImproveSmoke, "Curb dzM missing/out of range on synth curb.");
        if (rails.Items.Count == 0 || rails.Items.All(r => r.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Rail detect empty on synth rails.");
        if (!rails.Items.Any(r =>
                r.Attributes.GetValueOrDefault("span") is "segment" or "run" or "long-run"
                && r.Attributes.TryGetValue("lengthM", out var rl)
                && double.TryParse(rl, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var railLen)
                && railLen >= 8.0))
            return Fail(MacroActionIds.DetectImproveSmoke, "Rail span/length missing on synth rails.");
        if (terrain.Items.Count == 0 || terrain.Items.All(r => r.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Terrain detect empty on synth ground.");
        if (!terrain.Items.Any(t =>
                t.Attributes.GetValueOrDefault("flatness") is "flat" or "gentle"
                && t.Attributes.TryGetValue("areaM2", out var ta)
                && double.TryParse(ta, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var tArea)
                && tArea >= 8.0))
            return Fail(MacroActionIds.DetectImproveSmoke, "Terrain flatness/area missing on synth ground.");
        if (!terrain.Items.Any(t =>
                t.Method.Contains("breakline", StringComparison.OrdinalIgnoreCase)
                && t.Attributes.GetValueOrDefault("kind") is "soft" or "moderate" or "hard"
                && t.Attributes.TryGetValue("gradePct", out var gp)
                && double.TryParse(gp, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var gPct)
                && gPct >= 8.0
                && t.Attributes.TryGetValue("lengthM", out var bl)
                && double.TryParse(bl, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var bLen)
                && bLen >= 0.8))
            return Fail(MacroActionIds.DetectImproveSmoke, "Breakline kind/gradePct missing on synth TIN.");
        if (mass.Items.Count == 0 || mass.Items.All(r => r.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Mass detect empty on synth building.");
        if (!mass.Items.Any(m =>
                m.Attributes.TryGetValue("heightM", out var hm)
                && double.TryParse(hm, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var h)
                && h is >= 5.0 and <= 12.0
                && m.Attributes.TryGetValue("storeys", out var st)
                && int.TryParse(st, out var floorsEst) && floorsEst >= 2))
            return Fail(MacroActionIds.DetectImproveSmoke, "Mass heightM/storeys missing on synth building (~8m).");
        if (!columns.Items.Any(c =>
                c.Method != "demo"
                && c.Attributes.TryGetValue("radiusM", out var rm)
                && double.TryParse(rm, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var rad)
                && rad is >= 0.10 and <= 0.45
                && c.Attributes.TryGetValue("heightM", out var ch)
                && double.TryParse(ch, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var colH)
                && colH >= 2.5
                && c.Attributes.GetValueOrDefault("size") is "slim" or "standard" or "wide"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Column radius/height/size missing on synth column.");
        if (!curbs.Items.Any(c =>
                c.Method != "demo"
                && c.Attributes.GetValueOrDefault("kind") is "low" or "standard" or "high"
                && c.Attributes.TryGetValue("dzM", out var cdz)
                && double.TryParse(cdz, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var curbDz)
                && curbDz is >= 0.04 and <= 0.45))
            return Fail(MacroActionIds.DetectImproveSmoke, "Curb kind missing on synth Road↔Sidewalk step.");
        if (pipes.Items.Count == 0 || pipes.Items.All(r => r.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Pipe detect empty on synth cylinder.");
        if (!pipes.Items.Any(p => p.Method.Contains("cylinder", StringComparison.OrdinalIgnoreCase)
                                  && p.Attributes.GetValueOrDefault("orientation") is "horizontal" or "vertical"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Pipe detect missing orientation attribute.");
        if (!pipes.Items.Any(p =>
                p.Attributes.GetValueOrDefault("orientation") == "horizontal"
                && p.Attributes.TryGetValue("radiusM", out var pr)
                && double.TryParse(pr, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var rad)
                && rad is >= 0.06 and <= 0.25
                && p.Attributes.GetValueOrDefault("size") is "medium" or "large" or "small"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Pipe radius/size missing on synth horizontal cylinder.");
        if (spaces.Items.Count == 0 || spaces.Items.All(s => s.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Space detect empty on synth room.");
        if (!spaces.Items.Any(s =>
                s.Attributes.TryGetValue("clearHeightM", out var ch)
                && double.TryParse(ch, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var h)
                && h is >= 2.4 and <= 3.3
                && s.Attributes.GetValueOrDefault("kind") == "room"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Space clearHeight/kind missing on synth room (~2.8m).");
        if (steel.Items.Count == 0 || steel.Items.All(s => s.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Steel detect empty on synth beam.");
        if (!steel.Items.Any(s => s.Attributes.GetValueOrDefault("kind") == "beam"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Steel beam kind missing on synth I-beam.");
        if (!steel.Items.Any(s => s.Attributes.GetValueOrDefault("kind") == "column"))
            return Fail(MacroActionIds.DetectImproveSmoke, "Steel column kind missing on synth bright column.");
        if (platforms.Items.Count == 0 || platforms.Items.All(p => p.Method == "demo"))
            return Fail(MacroActionIds.DetectImproveSmoke, "SteelPlatform detect empty on synth deck.");
        if (!platforms.Items.Any(p =>
                p.Attributes.TryGetValue("legs", out var legs)
                && int.TryParse(legs, out var nLegs) && nLegs >= 2
                && p.Attributes.TryGetValue("elevationM", out var em)
                && double.TryParse(em, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var elev)
                && elev is >= 0.8 and <= 3.0
                && p.Attributes.TryGetValue("areaM2", out var pa)
                && double.TryParse(pa, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var pArea)
                && pArea >= 4.0))
            return Fail(MacroActionIds.DetectImproveSmoke, "SteelPlatform elev/area/legs missing on synth deck.");

        int doors = openings.Items.Count(o => o.Attributes.GetValueOrDefault("kind") == "door");
        int windows = openings.Items.Count(o => o.Attributes.GetValueOrDefault("kind") == "window");
        int pipesH = pipes.Items.Count(p => p.Attributes.GetValueOrDefault("orientation") == "horizontal");
        int pipesV = pipes.Items.Count(p => p.Attributes.GetValueOrDefault("orientation") == "vertical");
        int steelBeams = steel.Items.Count(s => s.Attributes.GetValueOrDefault("kind") == "beam");
        int steelCols = steel.Items.Count(s => s.Attributes.GetValueOrDefault("kind") == "column");
        int rooms = spaces.Items.Count(s => s.Attributes.GetValueOrDefault("kind") == "room");
        if (doors == 0)
            return Fail(MacroActionIds.DetectImproveSmoke, "Door kind missing on synth full-height opening.");
        if (windows == 0)
            return Fail(MacroActionIds.DetectImproveSmoke, "Window kind missing on synth sill opening.");
        if (!openings.Items.Any(o =>
                o.Attributes.GetValueOrDefault("kind") == "door"
                && o.Attributes.TryGetValue("widthM", out var ow)
                && double.TryParse(ow, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var doorW)
                && doorW is >= 0.8 and <= 1.6
                && o.Attributes.TryGetValue("heightM", out var oh)
                && double.TryParse(oh, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var doorH)
                && doorH >= 1.5))
            return Fail(MacroActionIds.DetectImproveSmoke, "Door widthM/heightM missing on synth opening.");
        if (!openings.Items.Any(o =>
                o.Attributes.GetValueOrDefault("kind") == "window"
                && o.Attributes.TryGetValue("widthM", out var ww)
                && double.TryParse(ww, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var winW)
                && winW is >= 0.7 and <= 2.2
                && o.Attributes.TryGetValue("heightM", out var wh2)
                && double.TryParse(wh2, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var winH)
                && winH >= 0.8))
            return Fail(MacroActionIds.DetectImproveSmoke, "Window widthM/heightM missing on synth sill opening.");
        if (pipesV == 0)
            return Fail(MacroActionIds.DetectImproveSmoke, "Vertical pipe orientation missing on synth riser.");
        return Ok(MacroActionIds.DetectImproveSmoke,
            $"{tracks.Summary} · walls={walls.Items.Count} openings={openings.Items.Count}" +
            $"(door={doors}/win={windows}) cols={columns.Items.Count} curbs={curbs.Items.Count} " +
            $"floors={floors.Items.Count} ceil={ceilings.Items.Count} veh={vehicles.Items.Count} veg={veg.Items.Count} " +
            $"roof={roofs.Items.Count} ramp={ramps.Items.Count} space={spaces.Items.Count}(room={rooms}) " +
            $"rail={rails.Items.Count} terrain={terrain.Items.Count} mass={mass.Items.Count} " +
            $"pipe={pipes.Items.Count}(h={pipesH}/v={pipesV}) steel={steel.Items.Count}(beam={steelBeams}/col={steelCols}) " +
            $"platform={platforms.Items.Count} · {chess.Summary}");
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private ObjectLibModel EnsureObjectLib()
    {
        if (_ctx.ObjectLib is not null) return _ctx.ObjectLib;
        if (!string.IsNullOrWhiteSpace(_ctx.ProjectPath) && File.Exists(_ctx.ProjectPath))
            return ObjectLibStore.Read(_ctx.ProjectPath);
        return new ObjectLibModel { Name = "macro-object-lib" };
    }

    private void PersistObjectLib(ObjectLibModel model)
    {
        if (!string.IsNullOrWhiteSpace(_ctx.ProjectPath) && File.Exists(_ctx.ProjectPath))
            ObjectLibStore.Save(_ctx.ProjectPath, model);
    }

    private DrawingDocument LoadDrawing()
    {
        if (!string.IsNullOrWhiteSpace(_ctx.ProjectPath) && File.Exists(_ctx.ProjectPath))
            return ProjectArchiveStore.ReadDrawing(_ctx.ProjectPath);
        return DrawingDocument.CreateDefault();
    }

    private void PersistDrawing(DrawingDocument drawing)
    {
        if (!string.IsNullOrWhiteSpace(_ctx.ProjectPath) && File.Exists(_ctx.ProjectPath))
            ProjectArchiveStore.SaveDrawing(_ctx.ProjectPath, drawing);
    }

    private IReadOnlyList<SurveyPoint> LoadPoints()
    {
        if (!string.IsNullOrWhiteSpace(_ctx.ProjectPath) && File.Exists(_ctx.ProjectPath))
            return ProjectArchiveStore.ReadArchive(_ctx.ProjectPath).Points;
        return [];
    }

    private PointCloudBuffer EnsureCloud()
    {
        if (_ctx.Cloud is not null && _ctx.Cloud.Count > 0)
            return _ctx.Cloud;
        // small building-ish synth so detectors don't fall through entirely empty
        var cloud = new PointCloudBuffer();
        for (double x = 0; x <= 20; x += 0.4)
        for (double y = 0; y <= 12; y += 0.4)
        {
            cloud.AddWorldPoint(x, y, 100.0, intensity: 80f, classification: AsprsClassification.Ground);
            if (x < 0.3 || x > 19.7 || y < 0.3 || y > 11.7)
            {
                for (double z = 100.2; z <= 104; z += 0.35)
                    cloud.AddWorldPoint(x, y, z, intensity: 140f, classification: AsprsClassification.Building);
            }
            if (x > 2 && x < 18 && y > 2 && y < 10)
                cloud.AddWorldPoint(x, y, 104.2 + 0.05 * (x - 10), intensity: 100f,
                    classification: AsprsClassification.Building);
        }
        return cloud;
    }

    private string EnsureWorkDir()
    {
        string dir = _ctx.WorkDir;
        if (string.IsNullOrWhiteSpace(dir))
            dir = Path.GetTempPath();
        if (!string.IsNullOrWhiteSpace(_ctx.ProjectPath) && File.Exists(_ctx.ProjectPath))
            dir = Path.Combine(Path.GetDirectoryName(_ctx.ProjectPath) ?? dir, "macros");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static List<ObjectLibCategory> ParseCategories(string? csv)
    {
        var list = new List<ObjectLibCategory>();
        if (string.IsNullOrWhiteSpace(csv)) return list;
        foreach (string part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryParseCategory(part, out var cat))
                list.Add(cat);
        }
        return list;
    }

    private static bool TryParseCategory(string? text, out ObjectLibCategory cat)
    {
        cat = default;
        return !string.IsNullOrWhiteSpace(text) &&
               Enum.TryParse(text.Trim(), ignoreCase: true, out cat);
    }

    private static ObjectLibToolId? MapDetectTool(ObjectLibCategory cat) => cat switch
    {
        ObjectLibCategory.Wall => ObjectLibToolId.DetectWallPlanes,
        ObjectLibCategory.Floor => ObjectLibToolId.DetectFloorPlanes,
        ObjectLibCategory.Roof => ObjectLibToolId.DetectRoofPlanes,
        ObjectLibCategory.Pipe => ObjectLibToolId.DetectPipeCylinders,
        ObjectLibCategory.Column => ObjectLibToolId.DetectColumns,
        ObjectLibCategory.Opening => ObjectLibToolId.DetectOpenings,
        ObjectLibCategory.Mass => ObjectLibToolId.DetectBuildingFootprint,
        ObjectLibCategory.Track => ObjectLibToolId.DetectTrackRails,
        ObjectLibCategory.Steel => ObjectLibToolId.DetectSteelElements,
        ObjectLibCategory.SteelPlatform => ObjectLibToolId.DetectSteelPlatforms,
        ObjectLibCategory.Curb => ObjectLibToolId.DetectCurbs,
        ObjectLibCategory.Ceiling => ObjectLibToolId.DetectCeilingPlanes,
        ObjectLibCategory.Ramp => ObjectLibToolId.DetectRampSlopes,
        ObjectLibCategory.Terrain => ObjectLibToolId.DetectTerrainGround,
        ObjectLibCategory.Vegetation => ObjectLibToolId.DetectVegetationClusters,
        ObjectLibCategory.Vehicle => ObjectLibToolId.DetectVehicleBoxes,
        ObjectLibCategory.Rail => ObjectLibToolId.DetectEdgeRails,
        _ => null
    };

    private static ObjectLibToolId? MapAutoModelTool(ObjectLibCategory cat) => cat switch
    {
        ObjectLibCategory.Wall => ObjectLibToolId.AutoModelWalls,
        ObjectLibCategory.Floor => ObjectLibToolId.AutoModelFloors,
        ObjectLibCategory.Roof => ObjectLibToolId.AutoModelRoofsFlat,
        ObjectLibCategory.Pipe => ObjectLibToolId.AutoModelPipes,
        ObjectLibCategory.Track => ObjectLibToolId.AutoModelTracks,
        ObjectLibCategory.Steel => ObjectLibToolId.AutoModelSteel,
        ObjectLibCategory.SteelPlatform => ObjectLibToolId.AutoModelSteelPlatforms,
        ObjectLibCategory.Terrain => ObjectLibToolId.AutoModelTerrainTin,
        _ => null
    };

    private static StepLog Ok(string id, string msg) => new() { ActionId = id, Success = true, Message = msg };
    private static StepLog Fail(string id, string msg) => new() { ActionId = id, Success = false, Message = msg };
}
