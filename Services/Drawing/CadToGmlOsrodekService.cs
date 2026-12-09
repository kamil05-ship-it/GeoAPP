using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ACadSharp;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services.Operaty;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// CAD (DWG/DXF) → mapowanie warstw na kody GML → import do rysunku + paczka ośrodka.
/// </summary>
public static class CadToGmlOsrodekService
{
    public sealed class Result
    {
        public bool Success { get; set; }
        public string Summary { get; set; } = "";
        public int ImportedEntities { get; set; }
        public int GmlTagged { get; set; }
        public int SzafurCount { get; set; }
        public int SkippedLayers { get; set; }
        public List<string> Files { get; set; } = new();
        public string? OutputDirectory { get; set; }
    }

    public static (List<string> Layers, int HatchCount) InspectCad(string path)
    {
        using var fs = File.OpenRead(path);
        bool isDwg = path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase);
        return DrawingDxfExchange.Inspect(fs, isDwg);
    }

    public static List<CadGmlLayerMapping> ProposeMappings(
        string cadPath,
        string? presetName = null)
    {
        (List<string> layers, _) = InspectCad(cadPath);
        CadGmlMappingPreset? preset = CadGmlMappingPresetStore.Find(presetName);
        return CadGmlLayerHeuristics.ProposeWithPreset(layers, preset);
    }

    /// <summary>
    /// Import CAD z zatwierdzonym mapowaniem do dokumentu + opcjonalna paczka ośrodka.
    /// </summary>
    public static Result ImportAndBuild(
        string cadPath,
        DrawingDocument drawing,
        IReadOnlyList<CadGmlLayerMapping> mappings,
        IReadOnlyList<SurveyPoint>? projectPoints = null,
        string? outputDirectory = null,
        string? projectTitle = null,
        string? officeId = null,
        ACadVersion? dxfVersion = null,
        bool mergeIntoDrawing = true)
    {
        using var fs = File.OpenRead(cadPath);
        bool isDwg = cadPath.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase);

        var mapBySource = mappings
            .Where(m => !string.IsNullOrWhiteSpace(m.SourceLayer))
            .GroupBy(m => m.SourceLayer, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        (List<DrawingEntity> entities, List<string> sourceLayers) =
            DrawingDxfExchange.Import(fs, isDwg, mappings: null, importHatches: true);

        int skippedLayers = 0;
        int gmlTagged = 0;
        int szafury = 0;
        var accepted = new List<DrawingEntity>();

        foreach (DrawingEntity entity in entities)
        {
            string source = entity.Attributes.GetValueOrDefault("sourceLayer") ?? entity.LayerId;
            if (!mapBySource.TryGetValue(source, out CadGmlLayerMapping? row))
            {
                // warstwa nie na liście — importuj jako szkic
                row = new CadGmlLayerMapping { SourceLayer = source, Import = true };
            }

            if (!row.Import)
            {
                skippedLayers++;
                continue;
            }

            bool isHatch = entity.Attributes.GetValueOrDefault("fromCadHatch") == "1"
                           || DrawingSzafurService.IsSzafur(entity);

            if (isHatch)
            {
                if (!row.ImportHatchesAsSzafur)
                    continue;
                if (!string.IsNullOrWhiteSpace(row.SzafurPatternHint) &&
                    !DrawingSzafurService.IsSzafur(entity))
                    DrawingSzafurService.SetPattern(
                        entity, DrawingSzafurService.ParsePattern(row.SzafurPatternHint));
                else if (!DrawingSzafurService.IsSzafur(entity))
                    DrawingSzafurService.SetPattern(entity, SzafurPattern.Diagonal45);
                szafury++;
            }

            if (!string.IsNullOrWhiteSpace(row.GmlObjectCode) && !isHatch)
            {
                if (TryTagGml(entity, drawing, row.GmlObjectCode.Trim()))
                    gmlTagged++;
                else
                    PlaceOnSketch(entity, drawing);
            }
            else if (isHatch)
            {
                EnsureSzafuryLayer(drawing);
                DrawingLayer? szafurLayer = drawing.Layers.FirstOrDefault(l =>
                    l.Name.Equals("Szafury", StringComparison.OrdinalIgnoreCase));
                entity.LayerId = szafurLayer?.Id ?? drawing.ActiveLayerId;
            }
            else
            {
                PlaceOnSketch(entity, drawing);
            }

            accepted.Add(entity);
        }

        if (mergeIntoDrawing)
            drawing.Entities.AddRange(accepted);

        var files = new List<string>();
        string? outDir = outputDirectory;
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
            var packDoc = mergeIntoDrawing ? drawing : CloneWithEntities(drawing, accepted);
            var pack = AutoMapFromProjectService.Create(
                outputDirectory,
                packDoc,
                projectPoints ?? [],
                projectTitle: projectTitle ?? Path.GetFileNameWithoutExtension(cadPath),
                officeId: officeId,
                dxfVersion: dxfVersion);
            files.AddRange(pack.Files);
            outDir = pack.OutputDirectory;

            string mapReport = Path.Combine(outputDirectory, "cad_gml_mapping.txt");
            File.WriteAllLines(mapReport, BuildMappingReport(cadPath, mappings, accepted.Count, gmlTagged, szafury));
            files.Add(mapReport);
        }

        return new Result
        {
            Success = accepted.Count > 0 || files.Count > 0,
            Summary =
                $"CAD→GML: import {accepted.Count} (GML={gmlTagged}, szafury={szafury}, pominięte warstwy≈{skippedLayers})"
                + (outDir is null ? "" : $" · paczka → {outDir}"),
            ImportedEntities = accepted.Count,
            GmlTagged = gmlTagged,
            SzafurCount = szafury,
            SkippedLayers = skippedLayers,
            Files = files,
            OutputDirectory = outDir
        };
    }

    private static bool TryTagGml(DrawingEntity entity, DrawingDocument drawing, string code)
    {
        GmlObjectDefinition? def = GmlObjectCatalog.Find(code);
        if (def is null) return false;

        DrawingLayer? target = drawing.FindGmlLayer(def.Database)
                               ?? drawing.Layers.FirstOrDefault(l =>
                                   l.GmlDatabase == def.Database);
        if (target is not null)
            entity.LayerId = target.Id;

        entity.ObjectCode = def.Code;
        foreach ((string k, string v) in def.DefaultAttributes)
            entity.Attributes[k] = v;
        entity.Attributes["gmlElement"] = def.GmlElementName;
        if (!string.IsNullOrWhiteSpace(def.NamespaceUri))
            entity.Attributes["gmlNamespace"] = def.NamespaceUri;
        entity.Attributes["baza"] = def.Database.ToString();
        entity.Attributes.Remove("freeGeometry");

        // Obszary: zamknij polilinię jeśli katalog oczekuje Area
        if (def.GeometryKind == DrawingGeometryKind.Area &&
            entity.Kind is DrawingEntityKind.Polyline or DrawingEntityKind.Line &&
            entity.Vertices.Count >= 3)
            entity.Kind = DrawingEntityKind.Polygon;

        GmlChangeTracking.MarkInsert(entity);
        return true;
    }

    private static void PlaceOnSketch(DrawingEntity entity, DrawingDocument drawing)
    {
        DrawingLayer? sketch = drawing.Layers.FirstOrDefault(l =>
            l.Name.Equals("Szkic", StringComparison.OrdinalIgnoreCase))
            ?? drawing.Layers.FirstOrDefault(l => l.AllowsFreeGeometry && !l.IsProjectPointsLayer);
        if (sketch is not null)
            entity.LayerId = sketch.Id;
        entity.Attributes["freeGeometry"] = "true";
    }

    private static void EnsureSzafuryLayer(DrawingDocument drawing)
    {
        if (drawing.Layers.Any(l => l.Name.Equals("Szafury", StringComparison.OrdinalIgnoreCase)))
            return;
        drawing.Layers.Add(new DrawingLayer
        {
            Name = "Szafury",
            GeometryKind = DrawingGeometryKind.Area,
            DrawOrder = 14,
            GmlDatabase = GmlDatabaseKind.Custom,
            AllowsFreeGeometry = true,
            GroupId = "szkic",
            GroupName = "Warstwy własne",
            Style = new DrawingStyle
            {
                StrokeColor = "#90A4AE",
                StrokeWidth = 1.4,
                FillColor = "#3390A4AE",
                FillEnabled = true
            }
        });
    }

    private static DrawingDocument CloneWithEntities(DrawingDocument template, List<DrawingEntity> entities)
    {
        DrawingDocument doc = template.Clone();
        doc.Entities = entities.Select(e => e.Clone()).ToList();
        return doc;
    }

    private static IEnumerable<string> BuildMappingReport(
        string cadPath,
        IReadOnlyList<CadGmlLayerMapping> mappings,
        int imported,
        int gmlTagged,
        int szafury)
    {
        yield return "CAD → GML (ośrodek) — raport mapowania";
        yield return $"Źródło: {cadPath}";
        yield return $"Import: {imported} obiektów · GML: {gmlTagged} · szafury: {szafury}";
        yield return "";
        yield return "Warstwa CAD → GML / szafur:";
        foreach (CadGmlLayerMapping m in mappings.OrderBy(x => x.SourceLayer, StringComparer.OrdinalIgnoreCase))
        {
            string gml = string.IsNullOrWhiteSpace(m.GmlObjectCode) ? "—" : m.GmlObjectCode;
            string hatch = m.ImportHatchesAsSzafur ? "hatch→szafur" : "hatch-off";
            yield return
                $"  [{(m.Import ? "ON" : "off")}] {m.SourceLayer} → {gml} · {hatch} · {m.HeuristicNote} (p={m.Confidence:0.00})";
        }
    }
}
