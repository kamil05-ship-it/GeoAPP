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
using GeoAPP.Services.Exchange;

namespace GeoAPP.Services.Modeling;

/// <summary>
/// ~30 narzędzi Revit/AutoCAD-wzorcowych pod geodezję / as-built (własna implementacja).
/// </summary>
public static class AsBuiltCadToolkit
{
    public sealed class ToolResult
    {
        public AsBuiltToolId Id { get; init; }
        public bool Ok { get; init; }
        public string Message { get; init; } = "";
        public object? Payload { get; init; }
    }

    public static ToolResult Run(
        AsBuiltToolId id,
        BimLiteModel bim,
        DrawingDocument? drawing = null,
        SurfaceModel? surface = null,
        PointCloudBuffer? cloud = null,
        IReadOnlyList<SurveyPoint>? points = null,
        string? exportDir = null)
    {
        return id switch
        {
            AsBuiltToolId.Levels => Levels(bim),
            AsBuiltToolId.ProjectBasePoint => ProjectBasePoint(bim, points),
            AsBuiltToolId.SurveyPoint => SurveyPointAnchor(bim, points),
            AsBuiltToolId.ConstructionGrid => ConstructionGrid(bim, surface, points),
            AsBuiltToolId.ReferencePlane => ReferencePlane(bim),
            AsBuiltToolId.ExtrudeSolid => ExtrudeSolid(bim),
            AsBuiltToolId.WallSlab => WallSlab(bim, drawing),
            AsBuiltToolId.FloorSlab => FloorSlab(bim, drawing),
            AsBuiltToolId.MassBoxFromCloud => MassBoxFromCloud(bim, cloud),
            AsBuiltToolId.RoomFootprint => RoomFootprint(bim, drawing),
            AsBuiltToolId.ComponentInsert => ComponentInsert(bim),
            AsBuiltToolId.AlignToLevel => AlignToLevel(bim),
            AsBuiltToolId.SpotElevation => SpotElevation(surface, points),
            AsBuiltToolId.SectionBox => SectionBox(bim, surface, cloud),
            AsBuiltToolId.ExportIfcLiteLevels => ExportIfcLite(bim, exportDir),
            AsBuiltToolId.SnapNearestOnTin => SnapNearestOnTin(surface, points),
            AsBuiltToolId.SnapSurveyNode => SnapSurveyNode(points),
            AsBuiltToolId.LayerFreezeByCode => LayerFreezeByCode(drawing),
            AsBuiltToolId.LayerIsolate => LayerIsolate(drawing),
            AsBuiltToolId.BlockDefine => BlockDefine(bim, drawing),
            AsBuiltToolId.BlockInsert => BlockInsert(bim),
            AsBuiltToolId.BlockExplode => BlockExplode(bim, drawing),
            AsBuiltToolId.ArrayRect => ArrayRect(drawing),
            AsBuiltToolId.MoveBasePoint => MoveBasePoint(drawing),
            AsBuiltToolId.CopyBasePoint => CopyBasePoint(drawing),
            AsBuiltToolId.RotateZ => RotateZ(drawing),
            AsBuiltToolId.Mirror => Mirror(drawing),
            AsBuiltToolId.JoinPolylines => JoinPolylines(drawing),
            AsBuiltToolId.TrimExtendLite => TrimExtendLite(drawing),
            AsBuiltToolId.MeasureTinArea => MeasureTinArea(surface, drawing),
            _ => new ToolResult { Id = id, Ok = false, Message = "Nieznane narzędzie." }
        };
    }

    public static IReadOnlyList<ToolResult> RunCatalogSmoke(
        BimLiteModel bim,
        DrawingDocument drawing,
        SurfaceModel surface,
        PointCloudBuffer cloud,
        IReadOnlyList<SurveyPoint> points,
        string exportDir)
    {
        EnsureDemoGeometry(bim, drawing, surface, points);
        var results = new List<ToolResult>();
        foreach (var entry in AsBuiltToolCatalog.All)
            results.Add(Run(entry.Id, bim, drawing, surface, cloud, points, exportDir));
        return results;
    }

    // ── Revit-inspired ─────────────────────────────────────────────────────

    private static ToolResult Levels(BimLiteModel bim)
    {
        if (bim.Levels.Count == 0)
        {
            bim.Levels.Add(new BimLiteLevel { Name = "L0 / teren", Elevation = 100 });
            bim.Levels.Add(new BimLiteLevel { Name = "L1", Elevation = 103.2 });
            bim.Levels.Add(new BimLiteLevel { Name = "L2", Elevation = 106.4 });
        }
        return Ok(AsBuiltToolId.Levels, $"Poziomy: {bim.Levels.Count} ({string.Join(", ", bim.Levels.Select(l => $"{l.Name}={l.Elevation:F2}"))})");
    }

    private static ToolResult ProjectBasePoint(BimLiteModel bim, IReadOnlyList<SurveyPoint>? points)
    {
        if (TryFirstPoint(points, out double x, out double y, out double z))
            bim.ProjectBasePoint = new BimLitePoint { X = x, Y = y, Z = z, Label = "PBP" };
        else
            bim.ProjectBasePoint ??= new BimLitePoint { X = 0, Y = 0, Z = 100, Label = "PBP" };
        var p = bim.ProjectBasePoint;
        return Ok(AsBuiltToolId.ProjectBasePoint, $"Project Base Point: {p.X:F3},{p.Y:F3},{p.Z:F3}");
    }

    private static ToolResult SurveyPointAnchor(BimLiteModel bim, IReadOnlyList<SurveyPoint>? points)
    {
        if (points is { Count: > 0 } && TryParse(points[0].X, out double x) && TryParse(points[0].Y, out double y) && TryParse(points[0].H, out double z))
            bim.SurveyPoint = new BimLitePoint { X = x, Y = y, Z = z, Label = points[0].Number };
        else
            bim.SurveyPoint ??= new BimLitePoint { X = 6500000, Y = 5500000, Z = 120, Label = "SP" };
        bim.CrsCode = string.IsNullOrWhiteSpace(bim.CrsCode) ? "EPSG:2178" : bim.CrsCode;
        var p = bim.SurveyPoint;
        return Ok(AsBuiltToolId.SurveyPoint, $"Survey Point / CRS {bim.CrsCode}: {p.Label} @ {p.X:F3},{p.Y:F3}");
    }

    private static ToolResult ConstructionGrid(BimLiteModel bim, SurfaceModel? surface, IReadOnlyList<SurveyPoint>? points)
    {
        double minX = 0, minY = 0, maxX = 40, maxY = 30;
        if (surface is { Vertices.Count: > 0 })
        {
            minX = surface.Vertices.Min(v => v.X); maxX = surface.Vertices.Max(v => v.X);
            minY = surface.Vertices.Min(v => v.Y); maxY = surface.Vertices.Max(v => v.Y);
        }
        else if (TryBounds(points, out minX, out minY, out maxX, out maxY)) { /* ok */ }

        bim.GridLines.Clear();
        string[] names = ["A", "B", "C", "1", "2", "3"];
        double[] xs = [minX, (minX + maxX) / 2, maxX];
        double[] ys = [minY, (minY + maxY) / 2, maxY];
        for (int i = 0; i < 3; i++)
            bim.GridLines.Add(new BimLiteGridLine { Name = names[i], A = new MapVertex(xs[i], minY), B = new MapVertex(xs[i], maxY) });
        for (int i = 0; i < 3; i++)
            bim.GridLines.Add(new BimLiteGridLine { Name = names[3 + i], A = new MapVertex(minX, ys[i]), B = new MapVertex(maxX, ys[i]) });
        return Ok(AsBuiltToolId.ConstructionGrid, $"Siatka: {bim.GridLines.Count} osi");
    }

    private static ToolResult ReferencePlane(BimLiteModel bim)
    {
        var origin = bim.ProjectBasePoint is { } p
            ? new MapVertex(p.X, p.Y)
            : new MapVertex(0, 0);
        bim.RefPlanes.Add(new BimLiteRefPlane { Name = "Ref-N", Origin = origin, AzimuthDeg = 0 });
        return Ok(AsBuiltToolId.ReferencePlane, $"Ref plane „Ref-N” az=0° @ {origin.X:F2},{origin.Y:F2}");
    }

    private static ToolResult ExtrudeSolid(BimLiteModel bim)
    {
        var fp = DemoRect(bim);
        var solid = new BimLiteSolid
        {
            Name = "Extrude-1",
            Kind = "extrude",
            Footprint = fp,
            BottomZ = bim.Levels.FirstOrDefault()?.Elevation ?? 100,
            TopZ = (bim.Levels.FirstOrDefault()?.Elevation ?? 100) + 3.0,
            Source = "manual",
            LevelId = bim.Levels.FirstOrDefault()?.Id
        };
        bim.Solids.Add(solid);
        return Ok(AsBuiltToolId.ExtrudeSolid, $"Extrude {solid.Name}: H={solid.TopZ - solid.BottomZ:F2} m");
    }

    private static ToolResult WallSlab(BimLiteModel bim, DrawingDocument? drawing)
    {
        List<MapVertex> axis;
        if (drawing?.Entities.FirstOrDefault(e =>
                (e.Kind is DrawingEntityKind.Polyline or DrawingEntityKind.Line) && e.Vertices.Count >= 2) is { } line)
            axis = line.Vertices.Select(v => v.Clone()).ToList();
        else
            axis = [new MapVertex(0, 0), new MapVertex(20, 0)];

        double width = 0.3;
        var left = OffsetPolyline(axis, width / 2);
        var right = OffsetPolyline(axis, -width / 2);
        right.Reverse();
        var fp = left.Concat(right).ToList();
        double z0 = bim.Levels.FirstOrDefault()?.Elevation ?? 100;
        bim.Solids.Add(new BimLiteSolid
        {
            Name = "Wall-1",
            Kind = "wall",
            Footprint = fp,
            BottomZ = z0,
            TopZ = z0 + 2.8,
            Source = "manual"
        });
        return Ok(AsBuiltToolId.WallSlab, $"Wall slab L={Length(axis):F1} m, grubość={width:F2}");
    }

    private static ToolResult FloorSlab(BimLiteModel bim, DrawingDocument? drawing)
    {
        List<MapVertex> fp;
        if (drawing?.Entities.FirstOrDefault(e =>
                (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) && e.Vertices.Count >= 3) is { } poly)
            fp = poly.Vertices.Select(v => v.Clone()).ToList();
        else
            fp = DemoRect(bim);

        double z = bim.Levels.ElementAtOrDefault(1)?.Elevation ?? (bim.Levels.FirstOrDefault()?.Elevation ?? 100) + 3;
        double th = 0.2;
        bim.Solids.Add(new BimLiteSolid
        {
            Name = "Floor-1",
            Kind = "slab",
            Footprint = fp,
            BottomZ = z - th,
            TopZ = z,
            Source = "manual",
            LevelId = bim.Levels.ElementAtOrDefault(1)?.Id
        });
        return Ok(AsBuiltToolId.FloorSlab, $"Floor slab @ Z={z:F2}, th={th:F2}");
    }

    private static ToolResult MassBoxFromCloud(BimLiteModel bim, PointCloudBuffer? cloud)
    {
        if (cloud is null || cloud.Count < 10)
        {
            var fp = DemoRect(bim);
            bim.Solids.Add(new BimLiteSolid
            {
                Name = "Mass-demo",
                Kind = "mass",
                Footprint = fp,
                BottomZ = 100,
                TopZ = 110,
                Source = "manual"
            });
            return Ok(AsBuiltToolId.MassBoxFromCloud, "Mass box demo (brak chmury)");
        }

        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        int step = Math.Max(1, cloud.Count / 5000);
        for (int i = 0; i < cloud.Count; i += step)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z);
        }
        bim.Solids.Add(new BimLiteSolid
        {
            Name = "Mass-cloud",
            Kind = "mass",
            Footprint =
            [
                new MapVertex(minX, minY), new MapVertex(maxX, minY),
                new MapVertex(maxX, maxY), new MapVertex(minX, maxY)
            ],
            BottomZ = minZ,
            TopZ = maxZ,
            Source = "cloud"
        });
        return Ok(AsBuiltToolId.MassBoxFromCloud, $"Mass AABB ΔX={maxX - minX:F1} ΔY={maxY - minY:F1} ΔZ={maxZ - minZ:F1}");
    }

    private static ToolResult RoomFootprint(BimLiteModel bim, DrawingDocument? drawing)
    {
        var fp = drawing?.Parcels.FirstOrDefault()?.Vertices.Select(v => v.Clone()).ToList()
                 ?? DemoRect(bim, scale: 0.4);
        bim.Solids.Add(new BimLiteSolid
        {
            Name = "Room-1",
            Kind = "room",
            Footprint = fp,
            BottomZ = bim.Levels.FirstOrDefault()?.Elevation ?? 100,
            TopZ = (bim.Levels.FirstOrDefault()?.Elevation ?? 100) + 2.7,
            Source = "manual",
            Attributes = { ["room"] = "as-built" }
        });
        return Ok(AsBuiltToolId.RoomFootprint, $"Room footprint n={fp.Count}");
    }

    private static ToolResult ComponentInsert(BimLiteModel bim)
    {
        if (bim.BlockDefs.Count == 0)
        {
            bim.BlockDefs.Add(new BimLiteBlockDef
            {
                Name = "HYDRANT",
                Entities =
                [
                    new DrawingEntity
                    {
                        Kind = DrawingEntityKind.Circle,
                        Vertices = [new MapVertex(0, 0)],
                        Radius = 0.15,
                        ObjectCode = "HYDRANT"
                    }
                ]
            });
        }
        var def = bim.BlockDefs[0];
        var insertAt = bim.ProjectBasePoint is { } p
            ? new MapVertex(p.X + 2, p.Y + 2)
            : new MapVertex(2, 2);
        bim.BlockInserts.Add(new BimLiteBlockInsert
        {
            BlockDefId = def.Id,
            Insertion = insertAt,
            Attributes = { ["mark"] = "H-1" }
        });
        return Ok(AsBuiltToolId.ComponentInsert, $"Insert „{def.Name}” @ {insertAt.X:F2},{insertAt.Y:F2}");
    }

    private static ToolResult AlignToLevel(BimLiteModel bim)
    {
        if (bim.Levels.Count == 0) Levels(bim);
        if (bim.Solids.Count == 0) ExtrudeSolid(bim);
        var level = bim.Levels[0];
        int n = 0;
        foreach (var s in bim.Solids.Where(s => s.LevelId is null || s.LevelId == level.Id))
        {
            double h = s.TopZ - s.BottomZ;
            s.BottomZ = level.Elevation;
            s.TopZ = level.Elevation + Math.Max(0.1, h);
            s.LevelId = level.Id;
            n++;
        }
        return Ok(AsBuiltToolId.AlignToLevel, $"Align {n} brył → {level.Name} ({level.Elevation:F2})");
    }

    private static ToolResult SpotElevation(SurfaceModel? surface, IReadOnlyList<SurveyPoint>? points)
    {
        if (surface is null || surface.Triangles.Count == 0)
            return Fail(AsBuiltToolId.SpotElevation, "Brak TIN do spot elevation.");
        double x, y;
        if (!TryFirstPoint(points, out x, out y, out _))
        {
            x = surface.Vertices.Average(v => v.X);
            y = surface.Vertices.Average(v => v.Y);
        }
        double z = SurfaceSectionService.InterpolateZ(surface, x, y);
        return Ok(AsBuiltToolId.SpotElevation, $"Spot elev ({x:F2},{y:F2}) H={z:F3}", z);
    }

    private static ToolResult SectionBox(BimLiteModel bim, SurfaceModel? surface, PointCloudBuffer? cloud)
    {
        double minX = 0, minY = 0, minZ = 90, maxX = 40, maxY = 30, maxZ = 120;
        if (surface is { Vertices.Count: > 0 })
        {
            minX = surface.Vertices.Min(v => v.X); maxX = surface.Vertices.Max(v => v.X);
            minY = surface.Vertices.Min(v => v.Y); maxY = surface.Vertices.Max(v => v.Y);
            minZ = surface.Vertices.Min(v => v.Z) - 1; maxZ = surface.Vertices.Max(v => v.Z) + 5;
        }
        else if (cloud is { Count: > 0 })
        {
            // sample
            minX = cloud.OriginX; minY = cloud.OriginY; minZ = cloud.OriginZ;
            maxX = minX + 50; maxY = minY + 50; maxZ = minZ + 30;
        }
        // shrink 10% as clip
        double mx = (minX + maxX) / 2, my = (minY + maxY) / 2;
        double hx = (maxX - minX) * 0.4, hy = (maxY - minY) * 0.4;
        bim.SectionBox = new BimLiteSectionBox
        {
            MinX = mx - hx, MaxX = mx + hx,
            MinY = my - hy, MaxY = my + hy,
            MinZ = minZ, MaxZ = maxZ
        };
        var b = bim.SectionBox;
        return Ok(AsBuiltToolId.SectionBox, $"Section box [{b.MinX:F1}…{b.MaxX:F1}]×[{b.MinY:F1}…{b.MaxY:F1}]");
    }

    private static ToolResult ExportIfcLite(BimLiteModel bim, string? exportDir)
    {
        string dir = exportDir ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "asbuilt_ifc_lite.xml");
        var root = new XElement("IfcLiteExchange",
            new XComment($" CRS: {bim.CrsCode} "),
            new XElement("IfcSite", new XAttribute("Name", bim.Name)));
        var site = root.Element("IfcSite")!;
        foreach (var level in bim.Levels)
        {
            site.Add(new XElement("IfcBuildingStorey",
                new XAttribute("Name", level.Name),
                new XAttribute("Elevation", level.Elevation.ToString("G17", CultureInfo.InvariantCulture))));
        }
        foreach (var s in bim.Solids)
        {
            var bld = new XElement("IfcBuilding", new XAttribute("Name", s.Name), new XAttribute("Kind", s.Kind));
            var fp = new XElement("FootPrint");
            foreach (var v in s.Footprint)
            {
                fp.Add(new XElement("IfcCartesianPoint",
                    string.Create(CultureInfo.InvariantCulture, $"{v.X:G17} {v.Y:G17} {s.BottomZ:G17}")));
            }
            bld.Add(fp);
            bld.Add(new XElement("TopZ", s.TopZ.ToString("G17", CultureInfo.InvariantCulture)));
            site.Add(bld);
        }
        if (bim.SurveyPoint is { } sp)
        {
            site.Add(new XElement("IfcCartesianPoint",
                new XAttribute("id", "SurveyPoint"),
                string.Create(CultureInfo.InvariantCulture, $"{sp.X:G17} {sp.Y:G17} {sp.Z:G17}")));
        }
        new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(path);

        // sanity: round-trip via existing importer
        var imported = IfcLiteExchange.Import(path);
        return Ok(AsBuiltToolId.ExportIfcLiteLevels,
            $"IFC-lite: {path} · storeys={bim.Levels.Count} solids={bim.Solids.Count} importEntities={imported.Entities.Count}");
    }

    // ── AutoCAD-inspired ───────────────────────────────────────────────────

    private static ToolResult SnapNearestOnTin(SurfaceModel? surface, IReadOnlyList<SurveyPoint>? points)
    {
        if (surface is null || surface.Triangles.Count == 0)
            return Fail(AsBuiltToolId.SnapNearestOnTin, "Brak TIN.");
        double x = surface.Vertices.Average(v => v.X) + 0.37;
        double y = surface.Vertices.Average(v => v.Y) - 0.21;
        if (TryFirstPoint(points, out double px, out double py, out _))
        {
            x = px + 0.5; y = py - 0.5;
        }
        double z = SurfaceSectionService.InterpolateZ(surface, x, y);
        return Ok(AsBuiltToolId.SnapNearestOnTin, $"Nearest-on-TIN → ({x:F3},{y:F3},{z:F3})", (x, y, z));
    }

    private static ToolResult SnapSurveyNode(IReadOnlyList<SurveyPoint>? points)
    {
        if (points is null || points.Count == 0)
            return Fail(AsBuiltToolId.SnapSurveyNode, "Brak punktów osnowy.");
        var p = points[0];
        return Ok(AsBuiltToolId.SnapSurveyNode, $"NODE → {p.Number} ({p.X};{p.Y};{p.H})");
    }

    private static ToolResult LayerFreezeByCode(DrawingDocument? drawing)
    {
        if (drawing is null) return Fail(AsBuiltToolId.LayerFreezeByCode, "Brak rysunku.");
        EnsureAsBuiltLayer(drawing);
        string code = "ASBUILT_WALL";
        int frozen = 0;
        foreach (var layer in drawing.Layers)
        {
            bool has = drawing.Entities.Any(e => e.LayerId == layer.Id &&
                string.Equals(e.ObjectCode, code, StringComparison.OrdinalIgnoreCase));
            if (has)
            {
                layer.IsVisible = false;
                frozen++;
            }
        }
        return Ok(AsBuiltToolId.LayerFreezeByCode, $"Freeze warstw z ObjectCode={code}: {frozen}");
    }

    private static ToolResult LayerIsolate(DrawingDocument? drawing)
    {
        if (drawing is null) return Fail(AsBuiltToolId.LayerIsolate, "Brak rysunku.");
        var active = drawing.ActiveLayer() ?? drawing.Layers.FirstOrDefault();
        if (active is null) return Fail(AsBuiltToolId.LayerIsolate, "Brak warstw.");
        foreach (var layer in drawing.Layers)
            layer.IsVisible = layer.Id == active.Id || layer.IsProjectPointsLayer;
        return Ok(AsBuiltToolId.LayerIsolate, $"LAYISO → „{active.Name}”");
    }

    private static ToolResult BlockDefine(BimLiteModel bim, DrawingDocument? drawing)
    {
        var ents = drawing?.Entities.Where(e => e.IsSelected).Select(e => e.Clone()).ToList() ?? [];
        if (ents.Count == 0)
        {
            ents =
            [
                new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polyline,
                    Vertices = [new MapVertex(0, 0), new MapVertex(1, 0), new MapVertex(1, 1), new MapVertex(0, 1)],
                    ObjectCode = "MARK"
                }
            ];
        }
        var def = new BimLiteBlockDef { Name = "BLK_" + (bim.BlockDefs.Count + 1), Entities = ents };
        bim.BlockDefs.Add(def);
        return Ok(AsBuiltToolId.BlockDefine, $"BLOCK DEFINE „{def.Name}” ents={def.Entities.Count}");
    }

    private static ToolResult BlockInsert(BimLiteModel bim)
    {
        if (bim.BlockDefs.Count == 0) BlockDefine(bim, null);
        var def = bim.BlockDefs[^1];
        bim.BlockInserts.Add(new BimLiteBlockInsert
        {
            BlockDefId = def.Id,
            Insertion = new MapVertex(5, 5),
            RotationDeg = 15,
            Scale = 1
        });
        return Ok(AsBuiltToolId.BlockInsert, $"INSERT „{def.Name}” @ 5,5 rot=15°");
    }

    private static ToolResult BlockExplode(BimLiteModel bim, DrawingDocument? drawing)
    {
        if (bim.BlockInserts.Count == 0) BlockInsert(bim);
        if (drawing is null) return Fail(AsBuiltToolId.BlockExplode, "Brak rysunku do EXPLODE.");
        var insert = bim.BlockInserts[^1];
        var def = bim.BlockDefs.FirstOrDefault(d => d.Id == insert.BlockDefId);
        if (def is null) return Fail(AsBuiltToolId.BlockExplode, "Brak definicji bloku.");
        string layerId = drawing.ActiveLayerId;
        int n = 0;
        foreach (var src in def.Entities)
        {
            var e = src.Clone();
            e.Id = Guid.NewGuid().ToString("N");
            e.LayerId = layerId;
            e.Vertices = e.Vertices.Select(v =>
                RotateScale(v, insert.RotationDeg, insert.Scale, insert.Insertion)).ToList();
            drawing.Entities.Add(e);
            n++;
        }
        bim.BlockInserts.Remove(insert);
        return Ok(AsBuiltToolId.BlockExplode, $"EXPLODE → {n} encji");
    }

    private static ToolResult ArrayRect(DrawingDocument? drawing)
    {
        if (drawing is null) return Fail(AsBuiltToolId.ArrayRect, "Brak rysunku.");
        var src = drawing.Entities.LastOrDefault(e => e.Kind == DrawingEntityKind.Point)
                  ?? new DrawingEntity { Kind = DrawingEntityKind.Point, Vertices = [new MapVertex(0, 0)], LayerId = drawing.ActiveLayerId };
        if (!drawing.Entities.Contains(src))
            drawing.Entities.Add(src);
        int rows = 2, cols = 3;
        double dx = 2, dy = 2;
        int added = 0;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (r == 0 && c == 0) continue;
            var e = src.Clone();
            e.Id = Guid.NewGuid().ToString("N");
            e.Vertices = e.Vertices.Select(v => new MapVertex(v.X + c * dx, v.Y + r * dy)).ToList();
            drawing.Entities.Add(e);
            added++;
        }
        return Ok(AsBuiltToolId.ArrayRect, $"ARRAY {rows}×{cols} (+{added})");
    }

    private static ToolResult MoveBasePoint(DrawingDocument? drawing)
    {
        if (drawing is null) return Fail(AsBuiltToolId.MoveBasePoint, "Brak rysunku.");
        var e = drawing.Entities.LastOrDefault() ?? AddDemoPoint(drawing);
        double dx = 1.5, dy = -0.5;
        foreach (var v in e.Vertices)
        {
            v.X += dx; v.Y += dy;
        }
        return Ok(AsBuiltToolId.MoveBasePoint, $"MOVE Δ=({dx:F2},{dy:F2})");
    }

    private static ToolResult CopyBasePoint(DrawingDocument? drawing)
    {
        if (drawing is null) return Fail(AsBuiltToolId.CopyBasePoint, "Brak rysunku.");
        var e = drawing.Entities.LastOrDefault() ?? AddDemoPoint(drawing);
        var copy = e.Clone();
        copy.Id = Guid.NewGuid().ToString("N");
        foreach (var v in copy.Vertices)
        {
            v.X += 3; v.Y += 1;
        }
        drawing.Entities.Add(copy);
        return Ok(AsBuiltToolId.CopyBasePoint, "COPY + (3,1)");
    }

    private static ToolResult RotateZ(DrawingDocument? drawing)
    {
        if (drawing is null) return Fail(AsBuiltToolId.RotateZ, "Brak rysunku.");
        var e = drawing.Entities.LastOrDefault(x => x.Vertices.Count > 0) ?? AddDemoPoint(drawing);
        MapVertex pivot = e.Vertices[0].Clone();
        e.Vertices = e.Vertices.Select(v => RotateScale(v, 90, 1, pivot)).ToList();
        e.RotationDeg = (e.RotationDeg + 90) % 360;
        return Ok(AsBuiltToolId.RotateZ, "ROTATE Z +90°");
    }

    private static ToolResult Mirror(DrawingDocument? drawing)
    {
        if (drawing is null) return Fail(AsBuiltToolId.Mirror, "Brak rysunku.");
        var e = drawing.Entities.LastOrDefault(x => x.Vertices.Count > 0) ?? AddDemoPoint(drawing);
        double axisX = e.Vertices[0].X;
        var mir = e.Clone();
        mir.Id = Guid.NewGuid().ToString("N");
        mir.Vertices = mir.Vertices.Select(v => new MapVertex(2 * axisX - v.X, v.Y)).ToList();
        drawing.Entities.Add(mir);
        return Ok(AsBuiltToolId.Mirror, "MIRROR względem X=const");
    }

    private static ToolResult JoinPolylines(DrawingDocument? drawing)
    {
        if (drawing is null) return Fail(AsBuiltToolId.JoinPolylines, "Brak rysunku.");
        var lines = drawing.Entities
            .Where(e => (e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline) && e.Vertices.Count >= 2)
            .Take(2).ToList();
        if (lines.Count < 2)
        {
            lines =
            [
                new DrawingEntity { Kind = DrawingEntityKind.Line, LayerId = drawing.ActiveLayerId, Vertices = [new(0, 0), new(5, 0)] },
                new DrawingEntity { Kind = DrawingEntityKind.Line, LayerId = drawing.ActiveLayerId, Vertices = [new(5, 0), new(8, 3)] }
            ];
            drawing.Entities.AddRange(lines);
        }
        var joined = new DrawingEntity
        {
            Kind = DrawingEntityKind.Polyline,
            LayerId = drawing.ActiveLayerId,
            Vertices = lines[0].Vertices.Select(v => v.Clone()).ToList()
        };
        foreach (var v in lines[1].Vertices.Skip(1))
            joined.Vertices.Add(v.Clone());
        drawing.Entities.Remove(lines[0]);
        drawing.Entities.Remove(lines[1]);
        drawing.Entities.Add(joined);
        return Ok(AsBuiltToolId.JoinPolylines, $"JOIN → polyline n={joined.Vertices.Count}");
    }

    private static ToolResult TrimExtendLite(DrawingDocument? drawing)
    {
        if (drawing is null) return Fail(AsBuiltToolId.TrimExtendLite, "Brak rysunku.");
        // cutter horizontal y=5 from x=0..10; subject vertical x=3 from y=0..8 → trim to y=5
        var cutter = new DrawingEntity
        {
            Kind = DrawingEntityKind.Line,
            LayerId = drawing.ActiveLayerId,
            Vertices = [new MapVertex(0, 5), new MapVertex(10, 5)]
        };
        var subject = new DrawingEntity
        {
            Kind = DrawingEntityKind.Line,
            LayerId = drawing.ActiveLayerId,
            Vertices = [new MapVertex(3, 0), new MapVertex(3, 8)]
        };
        drawing.Entities.Add(cutter);
        // trim: keep below cutter
        subject.Vertices[1] = new MapVertex(3, 5);
        drawing.Entities.Add(subject);
        // extend demo: short line toward cutter
        var stub = new DrawingEntity
        {
            Kind = DrawingEntityKind.Line,
            LayerId = drawing.ActiveLayerId,
            Vertices = [new MapVertex(7, 0), new MapVertex(7, 3)]
        };
        stub.Vertices[1] = new MapVertex(7, 5); // extend to cutter
        drawing.Entities.Add(stub);
        return Ok(AsBuiltToolId.TrimExtendLite, "TRIM/EXTEND lite: 1 trim + 1 extend");
    }

    private static ToolResult MeasureTinArea(SurfaceModel? surface, DrawingDocument? drawing)
    {
        if (surface is null || surface.Triangles.Count == 0)
            return Fail(AsBuiltToolId.MeasureTinArea, "Brak TIN.");
        List<MapVertex> ring;
        if (drawing?.Parcels.FirstOrDefault() is { Vertices.Count: >= 3 } parcel)
            ring = parcel.Vertices.Select(v => v.Clone()).ToList();
        else
        {
            double minX = surface.Vertices.Min(v => v.X), maxX = surface.Vertices.Max(v => v.X);
            double minY = surface.Vertices.Min(v => v.Y), maxY = surface.Vertices.Max(v => v.Y);
            ring =
            [
                new MapVertex(minX, minY), new MapVertex(maxX, minY),
                new MapVertex(maxX, maxY), new MapVertex(minX, maxY)
            ];
        }

        double area2d = Math.Abs(Shoelace(ring));
        double area3d = 0;
        // sample TIN triangles whose centroid in ring
        foreach (var t in surface.Triangles)
        {
            var a = surface.Vertices[t.A];
            var b = surface.Vertices[t.B];
            var c = surface.Vertices[t.C];
            double cx = (a.X + b.X + c.X) / 3, cy = (a.Y + b.Y + c.Y) / 3;
            if (!PointInRing(cx, cy, ring)) continue;
            area3d += TriangleArea3D(a, b, c);
        }
        return Ok(AsBuiltToolId.MeasureTinArea,
            $"MEASURE area 2D={area2d:F2} m² · 3D≈{area3d:F2} m²", (area2d, area3d));
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static void EnsureDemoGeometry(
        BimLiteModel bim, DrawingDocument drawing, SurfaceModel surface, IReadOnlyList<SurveyPoint> points)
    {
        Levels(bim);
        ProjectBasePoint(bim, points);
        EnsureAsBuiltLayer(drawing);
        if (drawing.Entities.All(e => e.Kind != DrawingEntityKind.Polyline))
        {
            drawing.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Polyline,
                LayerId = drawing.ActiveLayerId,
                ObjectCode = "ASBUILT_WALL",
                Vertices = [new(0, 0), new(20, 0), new(20, 10)]
            });
        }
        if (drawing.Entities.All(e => e.Kind != DrawingEntityKind.Polygon))
        {
            drawing.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Polygon,
                LayerId = drawing.ActiveLayerId,
                Vertices = DemoRect(bim)
            });
        }
        _ = surface;
    }

    private static void EnsureAsBuiltLayer(DrawingDocument drawing)
    {
        var layer = drawing.Layers.FirstOrDefault(l => l.Name == "As-built")
                    ?? new DrawingLayer
                    {
                        Name = "As-built",
                        AllowsFreeGeometry = true,
                        GroupId = "szkic",
                        GroupName = "Warstwy własne",
                        Style = new DrawingStyle { StrokeColor = "#FF7043", StrokeWidth = 1.5 }
                    };
        if (!drawing.Layers.Contains(layer))
            drawing.Layers.Add(layer);
        drawing.ActiveLayerId = layer.Id;
    }

    private static DrawingEntity AddDemoPoint(DrawingDocument drawing)
    {
        var e = new DrawingEntity
        {
            Kind = DrawingEntityKind.Point,
            LayerId = drawing.ActiveLayerId,
            Vertices = [new MapVertex(1, 1)]
        };
        drawing.Entities.Add(e);
        return e;
    }

    private static List<MapVertex> DemoRect(BimLiteModel bim, double scale = 1.0)
    {
        double ox = bim.ProjectBasePoint?.X ?? 0;
        double oy = bim.ProjectBasePoint?.Y ?? 0;
        double s = 10 * scale;
        return
        [
            new MapVertex(ox, oy),
            new MapVertex(ox + s, oy),
            new MapVertex(ox + s, oy + s * 0.7),
            new MapVertex(ox, oy + s * 0.7)
        ];
    }

    private static List<MapVertex> OffsetPolyline(IReadOnlyList<MapVertex> line, double dist)
    {
        var result = new List<MapVertex>();
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var a = line[i]; var b = line[i + 1];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len = Math.Sqrt((dx) * (dx) + (dy) * (dy));
            if (len < 1e-9) continue;
            double nx = -dy / len * dist, ny = dx / len * dist;
            if (i == 0) result.Add(new MapVertex(a.X + nx, a.Y + ny));
            result.Add(new MapVertex(b.X + nx, b.Y + ny));
        }
        return result.Count >= 2 ? result : line.Select(v => v.Clone()).ToList();
    }

    private static MapVertex RotateScale(MapVertex v, double deg, double scale, MapVertex pivot)
    {
        double rad = deg * Math.PI / 180.0;
        double c = Math.Cos(rad), s = Math.Sin(rad);
        double x = (v.X - pivot.X) * scale, y = (v.Y - pivot.Y) * scale;
        return new MapVertex(pivot.X + x * c - y * s, pivot.Y + x * s + y * c);
    }

    private static double Length(IReadOnlyList<MapVertex> line)
    {
        double L = 0;
        for (int i = 0; i + 1 < line.Count; i++)
            L += Math.Sqrt((line[i + 1].X - line[i].X) * (line[i + 1].X - line[i].X) + (line[i + 1].Y - line[i].Y) * (line[i + 1].Y - line[i].Y));
        return L;
    }

    private static double Shoelace(IReadOnlyList<MapVertex> ring)
    {
        double a = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            var p = ring[i];
            var q = ring[(i + 1) % ring.Count];
            a += p.X * q.Y - q.X * p.Y;
        }
        return a * 0.5;
    }

    private static bool PointInRing(double x, double y, IReadOnlyList<MapVertex> ring)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            double xi = ring[i].X, yi = ring[i].Y, xj = ring[j].X, yj = ring[j].Y;
            if (((yi > y) != (yj > y)) && (x < (xj - xi) * (y - yi) / (yj - yi + 1e-15) + xi))
                inside = !inside;
        }
        return inside;
    }

    private static double TriangleArea3D(TinVertex a, TinVertex b, TinVertex c)
    {
        double abx = b.X - a.X, aby = b.Y - a.Y, abz = b.Z - a.Z;
        double acx = c.X - a.X, acy = c.Y - a.Y, acz = c.Z - a.Z;
        double cx = aby * acz - abz * acy;
        double cy = abz * acx - abx * acz;
        double cz = abx * acy - aby * acx;
        return 0.5 * Math.Sqrt(cx * cx + cy * cy + cz * cz);
    }

    private static bool TryFirstPoint(IReadOnlyList<SurveyPoint>? points, out double x, out double y, out double z)
    {
        x = y = z = 0;
        if (points is null || points.Count == 0) return false;
        return TryParse(points[0].X, out x) && TryParse(points[0].Y, out y) && TryParse(points[0].H, out z);
    }

    private static bool TryBounds(IReadOnlyList<SurveyPoint>? points, out double minX, out double minY, out double maxX, out double maxY)
    {
        minX = minY = maxX = maxY = 0;
        if (points is null || points.Count == 0) return false;
        bool any = false;
        minX = double.MaxValue; minY = double.MaxValue;
        maxX = double.MinValue; maxY = double.MinValue;
        foreach (var p in points)
        {
            if (!TryParse(p.X, out double x) || !TryParse(p.Y, out double y)) continue;
            any = true;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        return any;
    }

    private static bool TryParse(string s, out double v) =>
        double.TryParse((s ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    private static ToolResult Ok(AsBuiltToolId id, string message, object? payload = null) =>
        new() { Id = id, Ok = true, Message = message, Payload = payload };

    private static ToolResult Fail(AsBuiltToolId id, string message) =>
        new() { Id = id, Ok = false, Message = message };
}
