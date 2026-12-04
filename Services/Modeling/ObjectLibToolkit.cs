using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.Modeling;

/// <summary>
/// 76 narzędzi: biblioteki obiektów + BIM/IFC-lite + autowykrywanie + automodelowanie
/// (w tym tory / stal / podesty estradowe).
/// </summary>
public static class ObjectLibToolkit
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed class ToolResult
    {
        public ObjectLibToolId Id { get; init; }
        public bool Ok { get; init; }
        public string Message { get; init; } = "";
        public object? Payload { get; init; }
    }

    public static ToolResult Run(
        ObjectLibToolId id,
        ObjectLibModel model,
        DrawingDocument? drawing = null,
        SurfaceModel? surface = null,
        PointCloudBuffer? cloud = null,
        IReadOnlyList<SurveyPoint>? points = null,
        string? workDir = null)
    {
        model.LastTool = id.ToString();
        return id switch
        {
            ObjectLibToolId.LibBrowseBuiltIn => LibBrowseBuiltIn(model),
            ObjectLibToolId.LibSearchByName => LibSearchByName(model),
            ObjectLibToolId.LibFilterByCategory => LibFilterByCategory(model),
            ObjectLibToolId.LibFilterByTag => LibFilterByTag(model),
            ObjectLibToolId.LibAddCustomTemplate => LibAddCustomTemplate(model),
            ObjectLibToolId.LibEditTemplateParams => LibEditTemplateParams(model),
            ObjectLibToolId.LibDeleteTemplate => LibDeleteTemplate(model),
            ObjectLibToolId.LibDuplicateTemplate => LibDuplicateTemplate(model),
            ObjectLibToolId.LibFavoriteToggle => LibFavoriteToggle(model),
            ObjectLibToolId.LibExportJson => LibExportJson(model, workDir),
            ObjectLibToolId.LibImportJson => LibImportJson(model, workDir),
            ObjectLibToolId.LibPlaceInstance => LibPlaceInstance(model, drawing, points),
            ObjectLibToolId.LibPlaceArray => LibPlaceArray(model, drawing, points),
            ObjectLibToolId.LibReplaceInstance => LibReplaceInstance(model),
            ObjectLibToolId.LibScheduleFromLibrary => LibScheduleFromLibrary(model),
            ObjectLibToolId.LibVersionBump => LibVersionBump(model),
            ObjectLibToolId.LibValidateParams => LibValidateParams(model),
            ObjectLibToolId.LibSeedDefaults => LibSeedDefaults(model),
            ObjectLibToolId.BimAssignSemanticType => BimAssignSemanticType(model),
            ObjectLibToolId.BimSetPropertySet => BimSetPropertySet(model),
            ObjectLibToolId.BimGenerateGlobalId => BimGenerateGlobalId(model),
            ObjectLibToolId.BimLinkToLevel => BimLinkToLevel(model),
            ObjectLibToolId.BimIfcExportLite => BimIfcExportLite(model, workDir),
            ObjectLibToolId.BimIfcImportLite => BimIfcImportLite(model, workDir),
            ObjectLibToolId.BimIfcExportWalls => BimIfcExportWalls(model, workDir),
            ObjectLibToolId.BimIfcExportRoofs => BimIfcExportRoofs(model, workDir),
            ObjectLibToolId.BimIfcExportPipes => BimIfcExportPipes(model, workDir),
            ObjectLibToolId.BimIfcExportTerrain => BimIfcExportTerrain(model, workDir),
            ObjectLibToolId.BimQuantityByType => BimQuantityByType(model),
            ObjectLibToolId.BimClassifyExistingSolids => BimClassifyExistingSolids(model),
            ObjectLibToolId.BimSpaceFromFootprint => BimSpaceFromFootprint(model, drawing, points),
            ObjectLibToolId.BimOpeningHost => BimOpeningHost(model),
            ObjectLibToolId.BimMaterialLayerSet => BimMaterialLayerSet(model),
            ObjectLibToolId.BimTypeCatalogSync => BimTypeCatalogSync(model),
            ObjectLibToolId.BimValidateSemantics => BimValidateSemantics(model),
            ObjectLibToolId.BimRelAggregates => BimRelAggregates(model),
            ObjectLibToolId.DetectWallPlanes => DetectWallPlanes(model, cloud, surface, workDir),
            ObjectLibToolId.DetectFloorPlanes => DetectFloorPlanes(model, cloud, surface, workDir),
            ObjectLibToolId.DetectRoofPlanes => DetectRoofPlanes(model, cloud, surface, workDir),
            ObjectLibToolId.DetectPipeCylinders => DetectPipeCylinders(model, cloud, surface, workDir),
            ObjectLibToolId.DetectTerrainGround => DetectTerrainGround(model, cloud, surface, workDir),
            ObjectLibToolId.DetectColumns => DetectColumns(model, cloud, surface, workDir),
            ObjectLibToolId.DetectCurbs => DetectCurbs(model, cloud, surface, workDir),
            ObjectLibToolId.DetectOpenings => DetectOpenings(model, cloud, surface, workDir),
            ObjectLibToolId.DetectBuildingFootprint => DetectBuildingFootprint(model, cloud, surface, workDir),
            ObjectLibToolId.DetectBreaklinesTin => DetectBreaklinesTin(model, cloud, surface, workDir),
            ObjectLibToolId.DetectVegetationClusters => DetectVegetationClusters(model, cloud, surface, workDir),
            ObjectLibToolId.DetectVehicleBoxes => DetectVehicleBoxes(model, cloud, surface, workDir),
            ObjectLibToolId.DetectEdgeRails => DetectEdgeRails(model, cloud, surface, workDir),
            ObjectLibToolId.DetectCeilingPlanes => DetectCeilingPlanes(model, cloud, surface, workDir),
            ObjectLibToolId.DetectRampSlopes => DetectRampSlopes(model, cloud, surface, workDir),
            ObjectLibToolId.DetectClusterMerge => DetectClusterMerge(model, cloud, surface, workDir),
            ObjectLibToolId.DetectConfidenceFilter => DetectConfidenceFilter(model, cloud, surface, workDir),
            ObjectLibToolId.DetectExportCandidatesCsv => DetectExportCandidatesCsv(model, workDir),
            ObjectLibToolId.AutoModelWalls => AutoModelWalls(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelFloors => AutoModelFloors(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelRoofsFlat => AutoModelRoofsFlat(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelRoofsGable => AutoModelRoofsGable(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelRoofsHip => AutoModelRoofsHip(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelPipes => AutoModelPipes(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelTerrainTin => AutoModelTerrainTin(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelColumns => AutoModelColumns(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelCurbs => AutoModelCurbs(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelBuildingMass => AutoModelBuildingMass(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelByTypeBatch => AutoModelByTypeBatch(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelLodSet => AutoModelLodSet(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelAcceptAll => AutoModelAcceptAll(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelRejectLowConf => AutoModelRejectLowConf(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelCommitToBim => AutoModelCommitToBim(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelReportProvenance => AutoModelReportProvenance(model, workDir),
            ObjectLibToolId.DetectTrackRails => DetectTrackRails(model, cloud, surface, workDir),
            ObjectLibToolId.DetectSteelElements => DetectSteelElements(model, cloud, surface, workDir),
            ObjectLibToolId.DetectSteelPlatforms => DetectSteelPlatforms(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelTracks => AutoModelTracks(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelSteel => AutoModelSteel(model, cloud, surface, workDir),
            ObjectLibToolId.AutoModelSteelPlatforms => AutoModelSteelPlatforms(model, cloud, surface, workDir),
            _ => new ToolResult { Id = id, Ok = false, Message = "Nieznane narzędzie." }
        };
    }

    public static IReadOnlyList<ToolResult> RunCatalogSmoke(
        ObjectLibModel model,
        DrawingDocument drawing,
        SurfaceModel surface,
        PointCloudBuffer cloud,
        IReadOnlyList<SurveyPoint> points,
        string workDir)
    {
        EnsureSeed(model);
        EnsureLevels(model);
        var results = new List<ToolResult>();
        foreach (var entry in ObjectLibToolCatalog.All)
            results.Add(Run(entry.Id, model, drawing, surface, cloud, points, workDir));
        return results;
    }

    private static ToolResult Ok(ObjectLibToolId id, string msg, object? payload = null) =>
        new() { Id = id, Ok = true, Message = msg, Payload = payload };

    private static ToolResult Fail(ObjectLibToolId id, string msg) =>
        new() { Id = id, Ok = false, Message = msg };

    private static void EnsureSeed(ObjectLibModel model)
    {
        if (model.Templates.Count == 0)
            SeedDefaults(model);
    }

    private static void EnsureLevels(ObjectLibModel model)
    {
        if (model.Levels.Count > 0) return;
        model.Levels.Add(new ObjectLibLevel { Name = "L0", Elevation = 100 });
        model.Levels.Add(new ObjectLibLevel { Name = "L1", Elevation = 103.2 });
    }

    private static string NewGuid22() => Guid.NewGuid().ToString("N")[..22];

    private static string IfcTypeFor(ObjectLibCategory c) => c switch
    {
        ObjectLibCategory.Wall => "IfcWall",
        ObjectLibCategory.Floor => "IfcSlab",
        ObjectLibCategory.Roof => "IfcRoof",
        ObjectLibCategory.Pipe => "IfcPipeSegment",
        ObjectLibCategory.Terrain => "IfcGeographicElement",
        ObjectLibCategory.Column => "IfcColumn",
        ObjectLibCategory.Curb => "IfcBuildingElementProxy",
        ObjectLibCategory.Opening => "IfcOpeningElement",
        ObjectLibCategory.Space => "IfcSpace",
        ObjectLibCategory.Mass => "IfcBuildingElementProxy",
        ObjectLibCategory.Ceiling => "IfcCovering",
        ObjectLibCategory.Ramp => "IfcRamp",
        ObjectLibCategory.Rail => "IfcRailing",
        ObjectLibCategory.Track => "IfcRail",
        ObjectLibCategory.Steel => "IfcBeam",
        ObjectLibCategory.SteelPlatform => "IfcSlab",
        _ => "IfcBuildingElementProxy"
    };

    private static ObjectLibTemplate? FindTemplate(ObjectLibModel m, ObjectLibCategory? cat = null) =>
        cat is null ? m.Templates.FirstOrDefault() : m.Templates.FirstOrDefault(t => t.Category == cat) ?? m.Templates.FirstOrDefault();

    private static ObjectLibSemanticSolid AddSolid(ObjectLibModel m, ObjectLibCategory cat, string name, List<MapVertex> fp, double z0, double z1, string source, string? detId = null)
    {
        double area = ElementAutoDetector.PolygonArea(fp);
        double vol = area * Math.Max(0.05, z1 - z0);
        var s = new ObjectLibSemanticSolid
        {
            Name = name,
            Category = cat,
            IfcType = IfcTypeFor(cat),
            GlobalId = NewGuid22(),
            LevelId = m.Levels.FirstOrDefault()?.Id,
            DetectionId = detId,
            Footprint = fp,
            BottomZ = z0,
            TopZ = z1,
            AreaM2 = area,
            VolumeM3 = vol,
            Source = source
        };
        m.Solids.Add(s);
        return s;
    }

    private static void AppendDetections(ObjectLibModel m, IEnumerable<ObjectLibDetection> items)
    {
        foreach (var d in items)
            m.Detections.Add(d);
    }

    private static List<ObjectLibDetection> EnsureDetections(ObjectLibModel m, ObjectLibCategory cat, PointCloudBuffer? cloud, SurfaceModel? surface)
    {
        var existing = m.Detections.Where(d => d.Category == cat && d.Status != "rejected").ToList();
        if (existing.Count > 0) return existing;
        var r = ElementAutoDetector.Detect(cat, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return r.Items.ToList();
    }

    private static string WriteIfc(ObjectLibModel m, string path, Func<ObjectLibSemanticSolid, bool>? filter = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine($"<!-- CRS: {m.CrsCode} -->");
        sb.AppendLine("<IfcLiteExchange geoappSchema=\"object-lib\" version=\"1\">");
        sb.AppendLine("  <IfcSite Name=\"GeoAPP_ObjectLib\">");
        sb.AppendLine("    <IfcBuilding Name=\"AsBuilt\">");
        foreach (var lvl in m.Levels.OrderBy(l => l.Elevation))
            sb.AppendLine($"      <IfcBuildingStorey Name=\"{Esc(lvl.Name)}\" Elevation=\"{F(lvl.Elevation)}\" id=\"{Esc(lvl.GlobalId ?? lvl.Id)}\" />");
        foreach (var s in m.Solids.Where(x => filter?.Invoke(x) ?? true))
        {
            sb.AppendLine($"      <{s.IfcType} Name=\"{Esc(s.Name)}\" id=\"{Esc(s.GlobalId ?? s.Id)}\" BottomZ=\"{F(s.BottomZ)}\" TopZ=\"{F(s.TopZ)}\">");
            sb.AppendLine("        <FootPrint>");
            foreach (var v in s.Footprint)
                sb.AppendLine($"          <IfcCartesianPoint X=\"{F(v.X)}\" Y=\"{F(v.Y)}\" Z=\"{F(s.BottomZ)}\" />");
            sb.AppendLine("        </FootPrint>");
            foreach (var kv in s.PropertySet)
                sb.AppendLine($"        <Property Name=\"{Esc(kv.Key)}\" Value=\"{Esc(kv.Value)}\" />");
            sb.AppendLine($"      </{s.IfcType}>");
        }
        foreach (var sp in m.Spaces)
        {
            sb.AppendLine($"      <IfcSpace Name=\"{Esc(sp.Name)}\" id=\"{Esc(sp.GlobalId ?? sp.Id)}\">");
            sb.AppendLine("        <Outline>");
            foreach (var v in sp.Outline)
                sb.AppendLine($"          <IfcCartesianPoint X=\"{F(v.X)}\" Y=\"{F(v.Y)}\" Z=\"0\" />");
            sb.AppendLine("        </Outline>");
            sb.AppendLine("      </IfcSpace>");
        }
        sb.AppendLine("    </IfcBuilding>");
        sb.AppendLine("  </IfcSite>");
        sb.AppendLine("</IfcLiteExchange>");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        return path;
    }

    private static string Esc(string? s) => (s ?? "").Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;");
    private static string F(double v) => v.ToString("G6", Inv);

    private static ToolResult SeedDefaults(ObjectLibModel model)
    {
        var seeds = new (string Name, ObjectLibCategory Cat, string Ifc, double[] Pars, string[] Tags)[]
        {
            ("Ściana standard 0.24", ObjectLibCategory.Wall, "IfcWall", new[]{0.24, 2.8}, new[]{"ściana","wall"}),
            ("Ściana zewnętrzna 0.38", ObjectLibCategory.Wall, "IfcWall", new[]{0.38, 3.0}, new[]{"ściana","ext"}),
            ("Posadzka 0.20", ObjectLibCategory.Floor, "IfcSlab", new[]{0.20}, new[]{"posadzka","floor"}),
            ("Dach płaski", ObjectLibCategory.Roof, "IfcRoof", new[]{0.30, 0.0}, new[]{"dach","flat"}),
            ("Dach dwuspadowy 30°", ObjectLibCategory.Roof, "IfcRoof", new[]{0.30, 30.0}, new[]{"dach","gable"}),
            ("Rura PVC ⌀110", ObjectLibCategory.Pipe, "IfcPipeSegment", new[]{0.11, 0.004}, new[]{"rura","pipe"}),
            ("Rura stal ⌀200", ObjectLibCategory.Pipe, "IfcPipeSegment", new[]{0.20, 0.008}, new[]{"rura","steel"}),
            ("Teren / grunt", ObjectLibCategory.Terrain, "IfcGeographicElement", new[]{1.0}, new[]{"teren","ground"}),
            ("Słup ∅0.30", ObjectLibCategory.Column, "IfcColumn", new[]{0.30, 3.0}, new[]{"słup","column"}),
            ("Krawężnik 15×30", ObjectLibCategory.Curb, "IfcBuildingElementProxy", new[]{0.15, 0.30}, new[]{"krawężnik","curb"}),
            ("Okno 1.2×1.4", ObjectLibCategory.Opening, "IfcOpeningElement", new[]{1.2, 1.4}, new[]{"otwór","window"}),
            ("Drzwi 0.9×2.1", ObjectLibCategory.Opening, "IfcOpeningElement", new[]{0.9, 2.1}, new[]{"otwór","door"}),
            ("Ramp 8%", ObjectLibCategory.Ramp, "IfcRamp", new[]{0.08, 6.0}, new[]{"rampa"}),
            ("Balustrada", ObjectLibCategory.Rail, "IfcRailing", new[]{1.1, 0.05}, new[]{"balustrada"}),
            ("Bryła budynku", ObjectLibCategory.Mass, "IfcBuildingElementProxy", new[]{3.0}, new[]{"mass","budynek"}),
            ("Tor 1435 mm", ObjectLibCategory.Track, "IfcRail", new[]{1.435, 0.15}, new[]{"tor","track","kolej"}),
            ("Tor wąski 1000 mm", ObjectLibCategory.Track, "IfcRail", new[]{1.000, 0.12}, new[]{"tor","tramwaj"}),
            ("Belka stalowa HEB", ObjectLibCategory.Steel, "IfcBeam", new[]{0.3, 6.0}, new[]{"stal","beam","HEB"}),
            ("Słup stalowy HEA", ObjectLibCategory.Steel, "IfcColumn", new[]{0.2, 3.5}, new[]{"stal","column"}),
            ("Podest estradowy 2×1", ObjectLibCategory.SteelPlatform, "IfcSlab", new[]{2.0, 1.0, 1.0}, new[]{"podest","estrada","stage"}),
            ("Podpora estradowa", ObjectLibCategory.SteelPlatform, "IfcColumn", new[]{0.15, 1.2}, new[]{"podpora","leg","stage"}),
        };
        int added = 0;
        foreach (var s in seeds)
        {
            if (model.Templates.Any(t => t.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase)))
                continue;
            var t = new ObjectLibTemplate
            {
                Name = s.Name,
                Category = s.Cat,
                IfcType = s.Ifc,
                IsBuiltIn = true,
                Tags = s.Tags.ToList()
            };
            if (s.Pars.Length >= 1) t.Params["thicknessOrRadius"] = s.Pars[0];
            if (s.Pars.Length >= 2) t.Params["heightOrAngle"] = s.Pars[1];
            if (s.Pars.Length >= 3) t.Params["depthOrGauge"] = s.Pars[2];
            model.Templates.Add(t);
            added++;
        }
        return Ok(ObjectLibToolId.LibSeedDefaults, $"Seed: +{added}, łącznie {model.Templates.Count} szablonów");
    }


    private static ToolResult LibBrowseBuiltIn(ObjectLibModel m)
    {
        EnsureSeed(m);
        int n = m.Templates.Count(t => t.IsBuiltIn);
        return Ok(ObjectLibToolId.LibBrowseBuiltIn, $"Wbudowane: {n}/{m.Templates.Count}");
    }

    private static ToolResult LibSearchByName(ObjectLibModel m)
    {
        EnsureSeed(m);
        string q = string.IsNullOrWhiteSpace(m.LastSearchQuery) ? "ścian" : m.LastSearchQuery;
        m.LastSearchQuery = q;
        var hits = m.Templates.Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || t.Tags.Any(tag => tag.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        return Ok(ObjectLibToolId.LibSearchByName, $"Szukaj '{q}': {hits.Count} trafień");
    }

    private static ToolResult LibFilterByCategory(ObjectLibModel m)
    {
        EnsureSeed(m);
        var cat = string.IsNullOrWhiteSpace(m.LastFilterCategory)
            ? ObjectLibCategory.Wall
            : Enum.TryParse(m.LastFilterCategory, true, out ObjectLibCategory c) ? c : ObjectLibCategory.Wall;
        m.LastFilterCategory = cat.ToString();
        int n = m.Templates.Count(t => t.Category == cat);
        return Ok(ObjectLibToolId.LibFilterByCategory, $"Kategoria {cat}: {n} szablonów");
    }

    private static ToolResult LibFilterByTag(ObjectLibModel m)
    {
        EnsureSeed(m);
        string tag = string.IsNullOrWhiteSpace(m.LastFilterTag) ? "rura" : m.LastFilterTag;
        m.LastFilterTag = tag;
        int n = m.Templates.Count(t => t.Tags.Any(x => x.Contains(tag, StringComparison.OrdinalIgnoreCase)));
        return Ok(ObjectLibToolId.LibFilterByTag, $"Tag '{tag}': {n}");
    }

    private static ToolResult LibAddCustomTemplate(ObjectLibModel m)
    {
        EnsureSeed(m);
        var t = new ObjectLibTemplate
        {
            Name = $"Custom_{m.Templates.Count + 1}",
            Category = ObjectLibCategory.Generic,
            IfcType = "IfcBuildingElementProxy",
            IsBuiltIn = false,
            Tags = ["custom"],
            Params = { ["thicknessOrRadius"] = 0.2, ["heightOrAngle"] = 2.5 }
        };
        m.Templates.Add(t);
        return Ok(ObjectLibToolId.LibAddCustomTemplate, $"Dodano {t.Name}");
    }

    private static ToolResult LibEditTemplateParams(ObjectLibModel m)
    {
        EnsureSeed(m);
        var t = m.Templates.LastOrDefault(x => !x.IsBuiltIn) ?? m.Templates.Last();
        t.Params["thicknessOrRadius"] = t.Params.GetValueOrDefault("thicknessOrRadius", 0.2) + 0.01;
        t.Revision++;
        return Ok(ObjectLibToolId.LibEditTemplateParams, $"{t.Name} rev={t.Revision} thk={t.Params["thicknessOrRadius"]:F3}");
    }

    private static ToolResult LibDeleteTemplate(ObjectLibModel m)
    {
        EnsureSeed(m);
        var t = m.Templates.LastOrDefault(x => !x.IsBuiltIn);
        if (t is null)
            return Ok(ObjectLibToolId.LibDeleteTemplate, "Brak custom do usunięcia (OK)");
        m.Templates.Remove(t);
        m.FavoriteTemplateIds.Remove(t.Id);
        return Ok(ObjectLibToolId.LibDeleteTemplate, $"Usunięto {t.Name}");
    }

    private static ToolResult LibDuplicateTemplate(ObjectLibModel m)
    {
        EnsureSeed(m);
        var src = m.Templates[0];
        var copy = new ObjectLibTemplate
        {
            Name = src.Name + " (kopia)",
            Category = src.Category,
            IfcType = src.IfcType,
            IsBuiltIn = false,
            Tags = src.Tags.ToList(),
            Params = new Dictionary<string, double>(src.Params, StringComparer.OrdinalIgnoreCase)
        };
        m.Templates.Add(copy);
        return Ok(ObjectLibToolId.LibDuplicateTemplate, $"Skopiowano → {copy.Name}");
    }

    private static ToolResult LibFavoriteToggle(ObjectLibModel m)
    {
        EnsureSeed(m);
        var t = m.Templates[0];
        if (m.FavoriteTemplateIds.Contains(t.Id))
        {
            m.FavoriteTemplateIds.Remove(t.Id);
            return Ok(ObjectLibToolId.LibFavoriteToggle, $"Usunięto z ulubionych: {t.Name}");
        }
        m.FavoriteTemplateIds.Add(t.Id);
        return Ok(ObjectLibToolId.LibFavoriteToggle, $"Ulubione: {t.Name} (Σ{m.FavoriteTemplateIds.Count})");
    }

    private static ToolResult LibExportJson(ObjectLibModel m, string? workDir)
    {
        EnsureSeed(m);
        string dir = workDir ?? Path.GetTempPath();
        string path = Path.Combine(dir, "object-lib-export.json");
        File.WriteAllBytes(path, ObjectLibStore.Serialize(m));
        return Ok(ObjectLibToolId.LibExportJson, $"Eksport JSON: {path} ({m.Templates.Count} szablonów)");
    }

    private static ToolResult LibImportJson(ObjectLibModel m, string? workDir)
    {
        string dir = workDir ?? Path.GetTempPath();
        string path = Path.Combine(dir, "object-lib-export.json");
        if (!File.Exists(path))
        {
            EnsureSeed(m);
            File.WriteAllBytes(path, ObjectLibStore.Serialize(m));
        }
        var imported = ObjectLibStore.Deserialize(File.ReadAllBytes(path));
        int before = m.Templates.Count;
        foreach (var t in imported.Templates)
        {
            if (m.Templates.Any(x => x.Name.Equals(t.Name, StringComparison.OrdinalIgnoreCase))) continue;
            t.Id = Guid.NewGuid().ToString("N");
            m.Templates.Add(t);
        }
        return Ok(ObjectLibToolId.LibImportJson, $"Import: +{m.Templates.Count - before} (łącznie {m.Templates.Count})");
    }

    private static ToolResult LibPlaceInstance(ObjectLibModel m, DrawingDocument? drawing, IReadOnlyList<SurveyPoint>? points)
    {
        EnsureSeed(m);
        var t = FindTemplate(m, ObjectLibCategory.Column) ?? m.Templates[0];
        double x = 5, y = 5;
        if (points is { Count: > 0 })
        {
            double.TryParse(points[0].X.Replace(',', '.'), NumberStyles.Float, Inv, out x);
            double.TryParse(points[0].Y.Replace(',', '.'), NumberStyles.Float, Inv, out y);
        }
        var inst = new ObjectLibInstance
        {
            TemplateId = t.Id,
            TemplateName = t.Name,
            Category = t.Category,
            Insertion = new MapVertex(x, y),
            Source = "library"
        };
        m.Instances.Add(inst);
        drawing?.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Point,
            Text = t.Name,
            Vertices = [inst.Insertion],
            ObjectCode = "OBJLIB"
        });
        return Ok(ObjectLibToolId.LibPlaceInstance, $"Wstawiono {t.Name} @ {x:F2},{y:F2}");
    }

    private static ToolResult LibPlaceArray(ObjectLibModel m, DrawingDocument? drawing, IReadOnlyList<SurveyPoint>? points)
    {
        EnsureSeed(m);
        var t = FindTemplate(m, ObjectLibCategory.Column) ?? m.Templates[0];
        int placed = 0;
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 2; j++)
        {
            m.Instances.Add(new ObjectLibInstance
            {
                TemplateId = t.Id,
                TemplateName = t.Name,
                Category = t.Category,
                Insertion = new MapVertex(2 + i * 3.0, 2 + j * 4.0),
                Source = "library-array"
            });
            placed++;
        }
        return Ok(ObjectLibToolId.LibPlaceArray, $"Array 3×2: {placed} instancji {t.Name}");
    }

    private static ToolResult LibReplaceInstance(ObjectLibModel m)
    {
        EnsureSeed(m);
        if (m.Instances.Count == 0)
            LibPlaceInstance(m, null, null);
        var inst = m.Instances[^1];
        var alt = m.Templates.FirstOrDefault(t => t.Id != inst.TemplateId && t.Category == inst.Category)
                  ?? m.Templates.First(t => t.Id != inst.TemplateId);
        string old = inst.TemplateName;
        inst.TemplateId = alt.Id;
        inst.TemplateName = alt.Name;
        return Ok(ObjectLibToolId.LibReplaceInstance, $"Zamieniono '{old}' → '{alt.Name}'");
    }

    private static ToolResult LibScheduleFromLibrary(ObjectLibModel m)
    {
        EnsureSeed(m);
        if (m.Instances.Count == 0) LibPlaceArray(m, null, null);
        var sched = m.Instances.GroupBy(i => i.TemplateName)
            .Select(g => $"{g.Key}: {g.Count()}")
            .ToList();
        return Ok(ObjectLibToolId.LibScheduleFromLibrary, $"Schedule: {string.Join("; ", sched)}");
    }

    private static ToolResult LibVersionBump(ObjectLibModel m)
    {
        m.LibraryVersion++;
        foreach (var t in m.Templates.Where(t => !t.IsBuiltIn))
            t.Revision++;
        return Ok(ObjectLibToolId.LibVersionBump, $"Library v{m.LibraryVersion}");
    }

    private static ToolResult LibValidateParams(ObjectLibModel m)
    {
        EnsureSeed(m);
        int bad = 0;
        foreach (var t in m.Templates)
        {
            foreach (var kv in t.Params)
                if (double.IsNaN(kv.Value) || kv.Value < 0) bad++;
            if (string.IsNullOrWhiteSpace(t.Name)) bad++;
        }
        return Ok(ObjectLibToolId.LibValidateParams, bad == 0 ? $"OK: {m.Templates.Count} szablonów" : $"Uwagi: {bad}");
    }

    private static ToolResult LibSeedDefaults(ObjectLibModel m) => SeedDefaults(m);

    private static ToolResult BimAssignSemanticType(ObjectLibModel m)
    {
        EnsureSeed(m); EnsureLevels(m);
        if (m.Solids.Count == 0)
            AddSolid(m, ObjectLibCategory.Wall, "Wall-1", [new(0,0), new(10,0), new(10,0.24), new(0,0.24)], 100, 103, "manual");
        var s = m.Solids[^1];
        s.Category = ObjectLibCategory.Wall;
        s.IfcType = IfcTypeFor(s.Category);
        return Ok(ObjectLibToolId.BimAssignSemanticType, $"{s.Name} → {s.IfcType}");
    }

    private static ToolResult BimSetPropertySet(ObjectLibModel m)
    {
        if (m.Solids.Count == 0) BimAssignSemanticType(m);
        var s = m.Solids[^1];
        s.PropertySet["Pset_WallCommon.IsExternal"] = "true";
        s.PropertySet["Pset_WallCommon.LoadBearing"] = "true";
        s.PropertySet["GeoAPP.Source"] = s.Source;
        return Ok(ObjectLibToolId.BimSetPropertySet, $"{s.Name}: {s.PropertySet.Count} props");
    }

    private static ToolResult BimGenerateGlobalId(ObjectLibModel m)
    {
        if (m.Solids.Count == 0) BimAssignSemanticType(m);
        int n = 0;
        foreach (var s in m.Solids.Where(x => string.IsNullOrWhiteSpace(x.GlobalId)))
        {
            s.GlobalId = NewGuid22();
            n++;
        }
        foreach (var lvl in m.Levels.Where(x => string.IsNullOrWhiteSpace(x.GlobalId)))
            lvl.GlobalId = NewGuid22();
        return Ok(ObjectLibToolId.BimGenerateGlobalId, $"Nadano GlobalId: {n} brył + poziomy");
    }

    private static ToolResult BimLinkToLevel(ObjectLibModel m)
    {
        EnsureLevels(m);
        if (m.Solids.Count == 0) BimAssignSemanticType(m);
        var lvl = m.Levels.OrderBy(l => Math.Abs(l.Elevation - m.Solids[^1].BottomZ)).First();
        m.Solids[^1].LevelId = lvl.Id;
        return Ok(ObjectLibToolId.BimLinkToLevel, $"{m.Solids[^1].Name} → {lvl.Name} ({lvl.Elevation:F2})");
    }

    private static ToolResult BimIfcExportLite(ObjectLibModel m, string? workDir)
    {
        EnsureSeed(m); EnsureLevels(m);
        if (m.Solids.Count == 0) BimAssignSemanticType(m);
        BimGenerateGlobalId(m);
        string path = Path.Combine(workDir ?? Path.GetTempPath(), "objectlib-asbuilt.ifc.xml");
        WriteIfc(m, path);
        m.LastIfcExportPath = path;
        return Ok(ObjectLibToolId.BimIfcExportLite, $"IFC-lite: {path} ({m.Solids.Count} brył)");
    }

    private static ToolResult BimIfcImportLite(ObjectLibModel m, string? workDir)
    {
        string dir = workDir ?? Path.GetTempPath();
        string path = Path.Combine(dir, "objectlib-asbuilt.ifc.xml");
        if (!File.Exists(path))
            BimIfcExportLite(m, dir);
        var doc = XDocument.Load(path);
        int walls = 0;
        foreach (var el in doc.Descendants().Where(e => e.Name.LocalName is "IfcWall" or "IfcRoof" or "IfcPipeSegment" or "IfcSlab" or "IfcGeographicElement" or "IfcColumn"))
        {
            string name = el.Attribute("Name")?.Value ?? el.Name.LocalName;
            var fp = new List<MapVertex>();
            foreach (var pt in el.Descendants().Where(x => x.Name.LocalName == "IfcCartesianPoint"))
            {
                double.TryParse(pt.Attribute("X")?.Value, NumberStyles.Float, Inv, out double x);
                double.TryParse(pt.Attribute("Y")?.Value, NumberStyles.Float, Inv, out double y);
                fp.Add(new MapVertex(x, y));
            }
            if (fp.Count < 2) continue;
            var cat = el.Name.LocalName switch
            {
                "IfcWall" => ObjectLibCategory.Wall,
                "IfcRoof" => ObjectLibCategory.Roof,
                "IfcPipeSegment" => ObjectLibCategory.Pipe,
                "IfcSlab" => ObjectLibCategory.Floor,
                "IfcGeographicElement" => ObjectLibCategory.Terrain,
                "IfcColumn" => ObjectLibCategory.Column,
                _ => ObjectLibCategory.Generic
            };
            double.TryParse(el.Attribute("BottomZ")?.Value, NumberStyles.Float, Inv, out double z0);
            double.TryParse(el.Attribute("TopZ")?.Value, NumberStyles.Float, Inv, out double z1);
            AddSolid(m, cat, name + " (ifc)", fp, z0, z1 <= z0 ? z0 + 1 : z1, "ifc");
            walls++;
        }
        m.LastIfcImportPath = path;
        return Ok(ObjectLibToolId.BimIfcImportLite, $"Import IFC-lite: {walls} elementów z {path}");
    }

    private static ToolResult BimIfcExportWalls(ObjectLibModel m, string? workDir)
    {
        if (!m.Solids.Any(s => s.Category == ObjectLibCategory.Wall))
            AddSolid(m, ObjectLibCategory.Wall, "Wall-export", [new(0,0), new(8,0), new(8,0.25), new(0,0.25)], 100, 103, "manual");
        string path = Path.Combine(workDir ?? Path.GetTempPath(), "objectlib-walls.ifc.xml");
        WriteIfc(m, path, s => s.Category == ObjectLibCategory.Wall);
        return Ok(ObjectLibToolId.BimIfcExportWalls, $"IFC Walls: {path}");
    }

    private static ToolResult BimIfcExportRoofs(ObjectLibModel m, string? workDir)
    {
        if (!m.Solids.Any(s => s.Category == ObjectLibCategory.Roof))
            AddSolid(m, ObjectLibCategory.Roof, "Roof-export", [new(0,0), new(10,0), new(10,8), new(0,8)], 103, 105, "manual");
        string path = Path.Combine(workDir ?? Path.GetTempPath(), "objectlib-roofs.ifc.xml");
        WriteIfc(m, path, s => s.Category == ObjectLibCategory.Roof);
        return Ok(ObjectLibToolId.BimIfcExportRoofs, $"IFC Roofs: {path}");
    }

    private static ToolResult BimIfcExportPipes(ObjectLibModel m, string? workDir)
    {
        if (!m.Solids.Any(s => s.Category == ObjectLibCategory.Pipe))
            AddSolid(m, ObjectLibCategory.Pipe, "Pipe-export", [new(0,1), new(12,1), new(12,1.2), new(0,1.2)], 100.5, 100.7, "manual");
        string path = Path.Combine(workDir ?? Path.GetTempPath(), "objectlib-pipes.ifc.xml");
        WriteIfc(m, path, s => s.Category == ObjectLibCategory.Pipe);
        return Ok(ObjectLibToolId.BimIfcExportPipes, $"IFC Pipes: {path}");
    }

    private static ToolResult BimIfcExportTerrain(ObjectLibModel m, string? workDir)
    {
        if (!m.Solids.Any(s => s.Category == ObjectLibCategory.Terrain))
            AddSolid(m, ObjectLibCategory.Terrain, "Terrain-export", [new(0,0), new(40,0), new(40,30), new(0,30)], 99.5, 100.2, "manual");
        string path = Path.Combine(workDir ?? Path.GetTempPath(), "objectlib-terrain.ifc.xml");
        WriteIfc(m, path, s => s.Category == ObjectLibCategory.Terrain);
        return Ok(ObjectLibToolId.BimIfcExportTerrain, $"IFC Terrain: {path}");
    }

    private static ToolResult BimQuantityByType(ObjectLibModel m)
    {
        if (m.Solids.Count == 0) BimAssignSemanticType(m);
        var q = m.Solids.GroupBy(s => s.Category)
            .Select(g => $"{g.Key}: n={g.Count()} A={g.Sum(x => x.AreaM2):F1}m² V={g.Sum(x => x.VolumeM3):F1}m³");
        return Ok(ObjectLibToolId.BimQuantityByType, string.Join(" | ", q));
    }

    private static ToolResult BimClassifyExistingSolids(ObjectLibModel m)
    {
        if (m.Solids.Count == 0)
        {
            AddSolid(m, ObjectLibCategory.Generic, "Unk-1", [new(0,0), new(5,0), new(5,0.2), new(0,0.2)], 100, 103, "manual");
            AddSolid(m, ObjectLibCategory.Generic, "Unk-2", [new(0,0), new(6,0), new(6,5), new(0,5)], 103, 104.5, "manual");
        }
        int n = 0;
        foreach (var s in m.Solids.Where(x => x.Category == ObjectLibCategory.Generic))
        {
            double h = s.TopZ - s.BottomZ;
            double aspect = s.AreaM2 / Math.Max(0.01, h);
            s.Category = aspect < 2 ? ObjectLibCategory.Wall : (h < 1.2 ? ObjectLibCategory.Floor : ObjectLibCategory.Roof);
            s.IfcType = IfcTypeFor(s.Category);
            n++;
        }
        return Ok(ObjectLibToolId.BimClassifyExistingSolids, $"Sklasyfikowano {n} brył");
    }

    private static ToolResult BimSpaceFromFootprint(ObjectLibModel m, DrawingDocument? drawing, IReadOnlyList<SurveyPoint>? points)
    {
        EnsureLevels(m);
        var outline = new List<MapVertex> { new(1,1), new(9,1), new(9,7), new(1,7) };
        var poly = drawing?.Entities.FirstOrDefault(e => e.Kind == DrawingEntityKind.Polygon && e.Vertices.Count >= 3);
        if (poly is not null) outline = poly.Vertices.ToList();
        var space = new ObjectLibSpace
        {
            Name = $"Space_{m.Spaces.Count + 1}",
            LevelId = m.Levels.First().Id,
            GlobalId = NewGuid22(),
            Outline = outline,
            AreaM2 = ElementAutoDetector.PolygonArea(outline)
        };
        m.Spaces.Add(space);
        return Ok(ObjectLibToolId.BimSpaceFromFootprint, $"{space.Name} A={space.AreaM2:F1} m²");
    }

    private static ToolResult BimOpeningHost(ObjectLibModel m)
    {
        if (!m.Solids.Any(s => s.Category == ObjectLibCategory.Wall))
            AddSolid(m, ObjectLibCategory.Wall, "HostWall", [new(0,0), new(10,0), new(10,0.24), new(0,0.24)], 100, 103, "manual");
        var host = m.Solids.First(s => s.Category == ObjectLibCategory.Wall);
        var c = ElementAutoDetector.Centroid(host.Footprint);
        var op = new ObjectLibOpening
        {
            HostSolidId = host.Id,
            Kind = "window",
            WidthM = 1.2,
            HeightM = 1.4,
            GlobalId = NewGuid22(),
            Outline = [new(c.X - 0.6, c.Y - 0.05), new(c.X + 0.6, c.Y - 0.05), new(c.X + 0.6, c.Y + 0.05), new(c.X - 0.6, c.Y + 0.05)]
        };
        m.Openings.Add(op);
        return Ok(ObjectLibToolId.BimOpeningHost, $"Opening {op.Kind} w {host.Name}");
    }

    private static ToolResult BimMaterialLayerSet(ObjectLibModel m)
    {
        var set = new ObjectLibMaterialLayerSet
        {
            Name = "Wall_ext_0.38",
            Category = ObjectLibCategory.Wall,
            Layers =
            [
                new ObjectLibMaterialLayer { Name = "Tynk", ThicknessM = 0.015, Material = "Plaster" },
                new ObjectLibMaterialLayer { Name = "Pustak", ThicknessM = 0.25, Material = "Clay" },
                new ObjectLibMaterialLayer { Name = "Ocieplenie", ThicknessM = 0.10, Material = "EPS" },
                new ObjectLibMaterialLayer { Name = "Elewacja", ThicknessM = 0.015, Material = "ThinCoat" }
            ]
        };
        m.MaterialSets.Add(set);
        double thk = set.Layers.Sum(l => l.ThicknessM);
        return Ok(ObjectLibToolId.BimMaterialLayerSet, $"{set.Name}: {set.Layers.Count} warstw, Σ{thk:F3} m");
    }

    private static ToolResult BimTypeCatalogSync(ObjectLibModel m)
    {
        EnsureSeed(m);
        int synced = 0;
        foreach (var t in m.Templates)
        {
            foreach (var s in m.Solids.Where(x => x.TemplateId == t.Id || x.Name.Contains(t.Category.ToString(), StringComparison.OrdinalIgnoreCase)))
            {
                s.TemplateId = t.Id;
                s.IfcType = t.IfcType;
                synced++;
            }
        }
        // also attach untyped solids of matching category
        foreach (var s in m.Solids.Where(x => string.IsNullOrEmpty(x.TemplateId)))
        {
            var t = FindTemplate(m, s.Category);
            if (t is null) continue;
            s.TemplateId = t.Id;
            s.IfcType = t.IfcType;
            synced++;
        }
        return Ok(ObjectLibToolId.BimTypeCatalogSync, $"Sync typów: {synced} powiązań");
    }

    private static ToolResult BimValidateSemantics(ObjectLibModel m)
    {
        int issues = 0;
        foreach (var s in m.Solids)
        {
            if (string.IsNullOrWhiteSpace(s.IfcType)) issues++;
            if (s.Footprint.Count < 2) issues++;
            if (s.TopZ < s.BottomZ) issues++;
        }
        return Ok(ObjectLibToolId.BimValidateSemantics, issues == 0 ? $"Semantyka OK ({m.Solids.Count} brył)" : $"Uwagi: {issues}");
    }

    private static ToolResult BimRelAggregates(ObjectLibModel m)
    {
        EnsureLevels(m);
        if (m.Solids.Count < 2)
        {
            AddSolid(m, ObjectLibCategory.Wall, "W-A", [new(0,0), new(5,0), new(5,0.2), new(0,0.2)], 100, 103, "manual");
            AddSolid(m, ObjectLibCategory.Floor, "F-A", [new(0,0), new(5,0), new(5,4), new(0,4)], 100, 100.2, "manual");
        }
        var agg = new ObjectLibAggregate
        {
            Name = "BuildingStoreyAggregate",
            ParentId = m.Levels[0].Id,
            ChildIds = m.Solids.Take(5).Select(s => s.Id).ToList(),
            Relation = "IfcRelAggregates"
        };
        m.Aggregates.Add(agg);
        return Ok(ObjectLibToolId.BimRelAggregates, $"{agg.Name}: {agg.ChildIds.Count} dzieci");
    }

    private static ToolResult DetectWallPlanes(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Wall, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectWallPlanes, r.Summary);
    }
    private static ToolResult DetectFloorPlanes(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Floor, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectFloorPlanes, r.Summary);
    }
    private static ToolResult DetectRoofPlanes(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Roof, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectRoofPlanes, r.Summary);
    }
    private static ToolResult DetectPipeCylinders(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Pipe, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectPipeCylinders, r.Summary);
    }
    private static ToolResult DetectTerrainGround(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Terrain, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectTerrainGround, r.Summary);
    }
    private static ToolResult DetectColumns(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Column, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectColumns, r.Summary);
    }
    private static ToolResult DetectCurbs(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Curb, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectCurbs, r.Summary);
    }
    private static ToolResult DetectOpenings(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Opening, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectOpenings, r.Summary);
    }
    private static ToolResult DetectBuildingFootprint(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Mass, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectBuildingFootprint, r.Summary);
    }
    private static ToolResult DetectVegetationClusters(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Vegetation, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectVegetationClusters, r.Summary);
    }
    private static ToolResult DetectVehicleBoxes(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Vehicle, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectVehicleBoxes, r.Summary);
    }
    private static ToolResult DetectEdgeRails(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Rail, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectEdgeRails, r.Summary);
    }
    private static ToolResult DetectCeilingPlanes(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Ceiling, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectCeilingPlanes, r.Summary);
    }
    private static ToolResult DetectRampSlopes(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Ramp, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectRampSlopes, r.Summary);
    }
    private static ToolResult DetectBreaklinesTin(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        if (surface is null || surface.Triangles.Count == 0)
            return Ok(ObjectLibToolId.DetectBreaklinesTin, "Brak TIN — 0 breaklines (OK demo skip)");
        var items = ElementAutoDetector.DetectBreaklines(surface);
        AppendDetections(m, items);
        return Ok(ObjectLibToolId.DetectBreaklinesTin, $"Breaklines TIN: {items.Count}");
    }

    private static ToolResult DetectClusterMerge(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        if (m.Detections.Count < 2)
        {
            DetectWallPlanes(m, cloud, surface, workDir);
            DetectColumns(m, cloud, surface, workDir);
        }
        var merged = ElementAutoDetector.MergeClose(m.Detections.Where(d => d.Status != "rejected"), 3.0);
        int before = m.Detections.Count;
        m.Detections.RemoveAll(d => d.Status == "proposed");
        AppendDetections(m, merged);
        return Ok(ObjectLibToolId.DetectClusterMerge, $"Merge: {before} → {m.Detections.Count}");
    }

    private static ToolResult DetectConfidenceFilter(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        if (m.Detections.Count == 0)
            DetectWallPlanes(m, cloud, surface, workDir);
        int rejected = 0;
        foreach (var d in m.Detections.Where(d => d.Confidence < m.ConfidenceThreshold && d.Status == "proposed"))
        {
            d.Status = "rejected";
            rejected++;
        }
        return Ok(ObjectLibToolId.DetectConfidenceFilter, $"Filtrowanie conf<{m.ConfidenceThreshold:F2}: rejected={rejected}");
    }

    private static ToolResult DetectExportCandidatesCsv(ObjectLibModel m, string? workDir)
    {
        if (m.Detections.Count == 0)
            return Ok(ObjectLibToolId.DetectExportCandidatesCsv, "Brak detekcji — pusty CSV pominięty");
        string path = Path.Combine(workDir ?? Path.GetTempPath(), "objectlib-detections.csv");
        var sb = new StringBuilder();
        sb.AppendLine("Id;Category;Label;Confidence;Status;Method;ZMin;ZMax");
        foreach (var d in m.Detections)
            sb.AppendLine($"{d.Id};{d.Category};{Esc(d.Label)};{d.Confidence.ToString("F3", Inv)};{d.Status};{Esc(d.Method)};{F(d.ZMin)};{F(d.ZMax)}");
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        m.LastCsvExportPath = path;
        return Ok(ObjectLibToolId.DetectExportCandidatesCsv, $"CSV: {path} ({m.Detections.Count} wierszy)");
    }

    private static ToolResult AutoModelFromCat(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, ObjectLibCategory cat, ObjectLibToolId id, string namePrefix, Func<ObjectLibDetection, List<MapVertex>>? footprintFn = null)
    {
        var dets = EnsureDetections(m, cat, cloud, surface);
        int n = 0;
        foreach (var d in dets.Where(x => x.Status is "proposed" or "accepted").Take(12))
        {
            var fp = footprintFn?.Invoke(d) ?? (d.Contour.Count >= 3 ? d.Contour : ExpandLine(d.Contour, 0.2));
            AddSolid(m, cat, $"{namePrefix}-{++n}", fp, d.ZMin, Math.Max(d.ZMin + 0.2, d.ZMax), "auto", d.Id);
            d.Status = "accepted";
        }
        return Ok(id, $"Auto {cat}: {n} brył");
    }

    private static List<MapVertex> ExpandLine(List<MapVertex> line, double halfW)
    {
        if (line.Count < 2) return [new(0,0), new(1,0), new(1, halfW*2), new(0, halfW*2)];
        var a = line[0]; var b = line[^1];
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len = Math.Sqrt((dx)*(dx)+(dy)*(dy));
        if (len < 1e-6) return [a, new(a.X+1, a.Y), new(a.X+1, a.Y+halfW*2), new(a.X, a.Y+halfW*2)];
        double nx = -dy / len * halfW, ny = dx / len * halfW;
        return [new(a.X+nx, a.Y+ny), new(b.X+nx, b.Y+ny), new(b.X-nx, b.Y-ny), new(a.X-nx, a.Y-ny)];
    }

    private static ToolResult AutoModelWalls(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.Wall, ObjectLibToolId.AutoModelWalls, "Wall");

    private static ToolResult AutoModelFloors(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.Floor, ObjectLibToolId.AutoModelFloors, "Floor");

    private static ToolResult AutoModelRoofsFlat(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.Roof, ObjectLibToolId.AutoModelRoofsFlat, "RoofFlat");

    private static ToolResult AutoModelRoofsGable(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var dets = EnsureDetections(m, ObjectLibCategory.Roof, cloud, surface);
        int n = 0;
        foreach (var d in dets.Take(6))
        {
            var fp = d.Contour.Count >= 3 ? d.Contour : [new(0,0), new(10,0), new(10,6), new(0,6)];
            var c = ElementAutoDetector.Centroid(fp);
            // two roof halves as separate solids
            AddSolid(m, ObjectLibCategory.Roof, $"GableL-{++n}", fp.Take(Math.Max(2, fp.Count/2)).Concat([c]).ToList(), d.ZMin, d.ZMax + 1.2, "auto-gable", d.Id);
            AddSolid(m, ObjectLibCategory.Roof, $"GableR-{n}", fp.Skip(fp.Count/2).Concat([c]).ToList(), d.ZMin, d.ZMax + 1.2, "auto-gable", d.Id);
            d.Status = "accepted";
        }
        return Ok(ObjectLibToolId.AutoModelRoofsGable, $"Gable roofs: {n} detekcji → {n*2} połaci");
    }

    private static ToolResult AutoModelRoofsHip(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var dets = EnsureDetections(m, ObjectLibCategory.Roof, cloud, surface);
        int n = 0;
        foreach (var d in dets.Take(4))
        {
            var fp = d.Contour.Count >= 3 ? d.Contour : [new(0,0), new(12,0), new(12,8), new(0,8)];
            var c = ElementAutoDetector.Centroid(fp);
            for (int i = 0; i < fp.Count; i++)
            {
                var a = fp[i];
                var b = fp[(i + 1) % fp.Count];
                AddSolid(m, ObjectLibCategory.Roof, $"Hip-{++n}-{i+1}", [a, b, c], d.ZMin, d.ZMax + 1.5, "auto-hip", d.Id);
            }
            d.Status = "accepted";
        }
        return Ok(ObjectLibToolId.AutoModelRoofsHip, $"Hip roofs: {n} detekcji");
    }

    private static ToolResult AutoModelPipes(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.Pipe, ObjectLibToolId.AutoModelPipes, "Pipe", d => ExpandLine(d.Contour, d.Attributes.TryGetValue("radiusM", out var r) && double.TryParse(r, NumberStyles.Float, Inv, out var rv) ? rv : 0.1));

    private static ToolResult AutoModelTerrainTin(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var dets = EnsureDetections(m, ObjectLibCategory.Terrain, cloud, surface);
        int n = 0;
        foreach (var d in dets.Take(5))
        {
            var fp = d.Contour.Count >= 3 ? d.Contour : [new(0,0), new(40,0), new(40,30), new(0,30)];
            AddSolid(m, ObjectLibCategory.Terrain, $"Terrain-{++n}", fp, d.ZMin, d.ZMax, "auto-terrain", d.Id);
            d.Status = "accepted";
        }
        if (surface is not null)
            m.Notes = (m.Notes + $" TIN:{surface.Triangles.Count}tris").Trim();
        return Ok(ObjectLibToolId.AutoModelTerrainTin, $"Terrain solids: {n}");
    }

    private static ToolResult AutoModelColumns(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.Column, ObjectLibToolId.AutoModelColumns, "Column");

    private static ToolResult AutoModelCurbs(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.Curb, ObjectLibToolId.AutoModelCurbs, "Curb", d => ExpandLine(d.Contour, 0.075));

    private static ToolResult AutoModelBuildingMass(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.Mass, ObjectLibToolId.AutoModelBuildingMass, "Mass");

    private static ToolResult AutoModelByTypeBatch(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var cats = new[]
        {
            ObjectLibCategory.Wall, ObjectLibCategory.Floor, ObjectLibCategory.Roof,
            ObjectLibCategory.Pipe, ObjectLibCategory.Terrain, ObjectLibCategory.Column, ObjectLibCategory.Mass,
            ObjectLibCategory.Track, ObjectLibCategory.Steel, ObjectLibCategory.SteelPlatform
        };
        int total = 0;
        foreach (var cat in cats)
        {
            var before = m.Solids.Count;
            AutoModelFromCat(m, cloud, surface, cat, ObjectLibToolId.AutoModelByTypeBatch, cat.ToString());
            total += m.Solids.Count - before;
        }
        return Ok(ObjectLibToolId.AutoModelByTypeBatch, $"Batch typów: +{total} brył (Σ{m.Solids.Count})");
    }

    private static ToolResult DetectTrackRails(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Track, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectTrackRails, r.Summary);
    }

    private static ToolResult DetectSteelElements(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.Steel, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectSteelElements, r.Summary);
    }

    private static ToolResult DetectSteelPlatforms(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        var r = ElementAutoDetector.Detect(ObjectLibCategory.SteelPlatform, cloud, surface, m.ConfidenceThreshold * 0.5);
        AppendDetections(m, r.Items);
        return Ok(ObjectLibToolId.DetectSteelPlatforms, r.Summary);
    }

    private static ToolResult AutoModelTracks(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.Track, ObjectLibToolId.AutoModelTracks, "Track",
            d =>
            {
                double halfGauge = 0.72;
                if (d.Attributes.TryGetValue("gaugeM", out var g) &&
                    double.TryParse(g, NumberStyles.Float, Inv, out var gauge) && gauge > 0.3)
                    halfGauge = gauge * 0.5;
                return ExpandLine(d.Contour, halfGauge);
            });

    private static ToolResult AutoModelSteel(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.Steel, ObjectLibToolId.AutoModelSteel, "Steel",
            d => d.Contour.Count >= 3 ? d.Contour : ExpandLine(d.Contour, 0.12));

    private static ToolResult AutoModelSteelPlatforms(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir) =>
        AutoModelFromCat(m, cloud, surface, ObjectLibCategory.SteelPlatform, ObjectLibToolId.AutoModelSteelPlatforms, "Platform");

    private static ToolResult AutoModelLodSet(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        string[] lods = ["LOD100", "LOD200", "LOD300"];
        int idx = Array.IndexOf(lods, m.LodTarget);
        m.LodTarget = lods[(idx + 1) % lods.Length];
        foreach (var s in m.Solids)
            s.Attributes["lod"] = m.LodTarget;
        return Ok(ObjectLibToolId.AutoModelLodSet, $"LOD → {m.LodTarget} ({m.Solids.Count} brył)");
    }

    private static ToolResult AutoModelAcceptAll(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        if (m.Detections.Count == 0)
            DetectWallPlanes(m, cloud, surface, workDir);
        int n = 0;
        foreach (var d in m.Detections.Where(d => d.Status == "proposed"))
        {
            d.Status = "accepted";
            n++;
        }
        return Ok(ObjectLibToolId.AutoModelAcceptAll, $"Accepted: {n}");
    }

    private static ToolResult AutoModelRejectLowConf(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        if (m.Detections.Count == 0)
            DetectWallPlanes(m, cloud, surface, workDir);
        int n = 0;
        foreach (var d in m.Detections.Where(d => d.Confidence < m.ConfidenceThreshold))
        {
            d.Status = "rejected";
            n++;
        }
        return Ok(ObjectLibToolId.AutoModelRejectLowConf, $"Rejected low-conf: {n}");
    }

    private static ToolResult AutoModelCommitToBim(ObjectLibModel m, PointCloudBuffer? cloud, SurfaceModel? surface, string? workDir)
    {
        int n = 0;
        foreach (var d in m.Detections.Where(d => d.Status == "accepted"))
        {
            if (m.Solids.Any(s => s.DetectionId == d.Id)) { d.Status = "committed"; n++; continue; }
            var fp = d.Contour.Count >= 3 ? d.Contour : ExpandLine(d.Contour, 0.15);
            AddSolid(m, d.Category, d.Label, fp, d.ZMin, Math.Max(d.ZMin + 0.2, d.ZMax), "auto-commit", d.Id);
            d.Status = "committed";
            n++;
        }
        BimGenerateGlobalId(m);
        return Ok(ObjectLibToolId.AutoModelCommitToBim, $"Commit→BIM: {n} (solids={m.Solids.Count})");
    }

    private static ToolResult AutoModelReportProvenance(ObjectLibModel m, string? workDir)
    {
        var sb = new StringBuilder();
        sb.AppendLine("GeoAPP ObjectLib provenance");
        sb.AppendLine($"LibraryVersion={m.LibraryVersion} LOD={m.LodTarget}");
        sb.AppendLine($"Templates={m.Templates.Count} Instances={m.Instances.Count}");
        sb.AppendLine($"Detections={m.Detections.Count} Solids={m.Solids.Count} Spaces={m.Spaces.Count}");
        foreach (var g in m.Solids.GroupBy(s => s.Source))
            sb.AppendLine($"  source:{g.Key} = {g.Count()}");
        foreach (var g in m.Detections.GroupBy(d => d.Status))
            sb.AppendLine($"  detection:{g.Key} = {g.Count()}");
        m.LastProvenanceReport = sb.ToString();
        string path = Path.Combine(workDir ?? Path.GetTempPath(), "objectlib-provenance.txt");
        File.WriteAllText(path, m.LastProvenanceReport, Encoding.UTF8);
        return Ok(ObjectLibToolId.AutoModelReportProvenance, $"Provenance → {path}");
    }
}
