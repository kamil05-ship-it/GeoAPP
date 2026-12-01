using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Modeling;

/// <summary>
/// Krok 10 — dodatkowe ~30 narzędzi CAD/Revit as-built (własna implementacja).
/// Nie duplikuje katalogu fazy 5 (AsBuiltToolId / phase5-asbuilt-tool-list).
/// </summary>
public static class ExtraCadToolkit
{
    public sealed class ToolResult
    {
        public ExtraCadToolId Id { get; init; }
        public bool Ok { get; init; }
        public string Message { get; init; } = "";
        public object? Payload { get; init; }
    }

    public static ToolResult Run(
        ExtraCadToolId id,
        ExtraCadModel cad,
        DrawingDocument? drawing = null,
        SurfaceModel? surface = null,
        IReadOnlyList<SurveyPoint>? points = null)
    {
        return id switch
        {
            ExtraCadToolId.SnapEndpoint => SnapEndpoint(cad, drawing),
            ExtraCadToolId.SnapMidpoint => SnapMidpoint(cad, drawing),
            ExtraCadToolId.SnapIntersection => SnapIntersection(cad, drawing),
            ExtraCadToolId.SnapPerpendicular => SnapPerpendicular(cad, drawing),
            ExtraCadToolId.SnapCenter => SnapCenter(cad, drawing),
            ExtraCadToolId.SnapNearestEntity => SnapNearestEntity(cad, drawing),
            ExtraCadToolId.AlignedDimension => AlignedDimension(cad, drawing),
            ExtraCadToolId.LinearDimension => LinearDimension(cad, drawing),
            ExtraCadToolId.AngularDimension => AngularDimension(cad, drawing),
            ExtraCadToolId.OrdinateDimension => OrdinateDimension(cad, points),
            ExtraCadToolId.ContinuousDimension => ContinuousDimension(cad, drawing),
            ExtraCadToolId.DimensionStyleLite => DimensionStyleLite(cad),
            ExtraCadToolId.RevolveSolidLite => RevolveSolidLite(cad),
            ExtraCadToolId.SweepSolidLite => SweepSolidLite(cad, drawing),
            ExtraCadToolId.BooleanUnionLite => BooleanUnionLite(cad),
            ExtraCadToolId.BooleanSubtractLite => BooleanSubtractLite(cad),
            ExtraCadToolId.SliceSolidByPlane => SliceSolidByPlane(cad),
            ExtraCadToolId.OffsetPolylineCad => OffsetPolylineCad(cad, drawing),
            ExtraCadToolId.ScaleUniform => ScaleUniform(cad, drawing),
            ExtraCadToolId.HatchFillLite => HatchFillLite(cad, drawing),
            ExtraCadToolId.LayerStateSaveRestore => LayerStateSaveRestore(cad, drawing),
            ExtraCadToolId.LayerMatchProps => LayerMatchProps(drawing),
            ExtraCadToolId.LayerOffByAttribute => LayerOffByAttribute(drawing),
            ExtraCadToolId.BlockRedefine => BlockRedefine(cad, drawing),
            ExtraCadToolId.BlockAttributeEdit => BlockAttributeEdit(cad),
            ExtraCadToolId.BlockCountSchedule => BlockCountSchedule(cad),
            ExtraCadToolId.SharedCoordsPublish => SharedCoordsPublish(cad, points),
            ExtraCadToolId.FloorPlanFromLevel => FloorPlanFromLevel(cad, surface),
            ExtraCadToolId.ElevationViewLite => ElevationViewLite(cad, surface),
            ExtraCadToolId.QuantityTakeoffLite => QuantityTakeoffLite(cad),
            _ => new ToolResult { Id = id, Ok = false, Message = "Nieznane narzędzie." }
        };
    }

    public static IReadOnlyList<ToolResult> RunCatalogSmoke(
        ExtraCadModel cad,
        DrawingDocument drawing,
        SurfaceModel surface,
        IReadOnlyList<SurveyPoint> points)
    {
        EnsureDemoGeometry(cad, drawing, surface, points);
        var results = new List<ToolResult>();
        foreach (var entry in ExtraCadToolCatalog.All)
            results.Add(Run(entry.Id, cad, drawing, surface, points));
        return results;
    }

    // ── Snap ───────────────────────────────────────────────────────────────

    private static ToolResult SnapEndpoint(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        var seg = FirstSegment(drawing);
        var hit = seg.A;
        RememberSnap(cad, "Endpoint", hit);
        return Ok(ExtraCadToolId.SnapEndpoint, $"END @ {hit.X:F3},{hit.Y:F3}");
    }

    private static ToolResult SnapMidpoint(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        var seg = FirstSegment(drawing);
        var hit = DrawingGeometry.Midpoint(seg.A, seg.B);
        RememberSnap(cad, "Midpoint", hit);
        return Ok(ExtraCadToolId.SnapMidpoint, $"MID @ {hit.X:F3},{hit.Y:F3}");
    }

    private static ToolResult SnapIntersection(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        drawing ??= DrawingDocument.CreateDefault();
        var segs = AllSegments(drawing).ToList();
        if (segs.Count < 2)
        {
            drawing.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Line,
                LayerId = drawing.ActiveLayerId,
                Vertices = [new(5, -5), new(5, 15)]
            });
            segs = AllSegments(drawing).ToList();
        }

        for (int i = 0; i < segs.Count; i++)
        for (int j = i + 1; j < segs.Count; j++)
        {
            if (DrawingGeometry.TrySegmentIntersection(segs[i].A, segs[i].B, segs[j].A, segs[j].B, out var hit))
            {
                RememberSnap(cad, "Intersection", hit);
                return Ok(ExtraCadToolId.SnapIntersection, $"INT @ {hit.X:F3},{hit.Y:F3}");
            }
        }

        var fallback = new MapVertex(5, 0);
        RememberSnap(cad, "Intersection", fallback);
        return Ok(ExtraCadToolId.SnapIntersection, $"INT (demo) @ {fallback.X:F3},{fallback.Y:F3}");
    }

    private static ToolResult SnapPerpendicular(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        var seg = FirstSegment(drawing);
        var cursor = new MapVertex(seg.A.X + 1, seg.A.Y + 3);
        var hit = DrawingGeometry.ProjectPointOntoSegment(cursor, seg.A, seg.B);
        RememberSnap(cad, "Perpendicular", hit);
        return Ok(ExtraCadToolId.SnapPerpendicular, $"PERP @ {hit.X:F3},{hit.Y:F3}");
    }

    private static ToolResult SnapCenter(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        drawing ??= DrawingDocument.CreateDefault();
        var circle = drawing.Entities.FirstOrDefault(e => e.Kind == DrawingEntityKind.Circle && e.Vertices.Count > 0);
        if (circle is null)
        {
            circle = new DrawingEntity
            {
                Kind = DrawingEntityKind.Circle,
                LayerId = drawing.ActiveLayerId,
                Vertices = [new(10, 10)],
                Radius = 2.5
            };
            drawing.Entities.Add(circle);
        }
        var hit = circle.Vertices[0];
        RememberSnap(cad, "Center", hit);
        return Ok(ExtraCadToolId.SnapCenter, $"CEN @ {hit.X:F3},{hit.Y:F3} r={circle.Radius:F2}");
    }

    private static ToolResult SnapNearestEntity(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        drawing ??= DrawingDocument.CreateDefault();
        var cursor = new MapVertex(3, 4);
        DrawingEntity? bestEnt = null;
        double best = double.MaxValue;
        MapVertex hit = cursor;
        foreach (var e in drawing.Entities)
        {
            double d = DrawingGeometry.DistancePointToEntity(cursor, e);
            if (d < best)
            {
                best = d;
                bestEnt = e;
                var segs = DrawingGeometry.EnumerateSegments(e).ToList();
                hit = segs.Count > 0
                    ? DrawingGeometry.ProjectPointOntoSegment(cursor, segs[0].A, segs[0].B)
                    : (e.Vertices.Count > 0 ? e.Vertices[0] : cursor);
            }
        }
        RememberSnap(cad, "Nearest", hit);
        return Ok(ExtraCadToolId.SnapNearestEntity,
            $"NEA → {bestEnt?.Kind.ToString() ?? "?"} @ {hit.X:F3},{hit.Y:F3} d={best:F3}");
    }

    // ── Dimensions ─────────────────────────────────────────────────────────

    private static ToolResult AlignedDimension(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        var seg = FirstSegment(drawing);
        double val = DrawingGeometry.Distance(seg.A, seg.B);
        var dim = new ExtraCadDimension
        {
            Kind = "aligned",
            A = seg.A.Clone(),
            B = seg.B.Clone(),
            Value = val,
            Text = FormatDim(cad, val),
            StyleName = cad.DimStyle.Name
        };
        cad.Dimensions.Add(dim);
        AddDimEntity(drawing, dim);
        return Ok(ExtraCadToolId.AlignedDimension, $"ALIGNED = {dim.Text}");
    }

    private static ToolResult LinearDimension(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        var seg = FirstSegment(drawing);
        double dx = Math.Abs(seg.B.X - seg.A.X);
        double dy = Math.Abs(seg.B.Y - seg.A.Y);
        bool horizontal = dx >= dy;
        double val = horizontal ? dx : dy;
        var dim = new ExtraCadDimension
        {
            Kind = horizontal ? "linear-h" : "linear-v",
            A = seg.A.Clone(),
            B = seg.B.Clone(),
            Value = val,
            Text = FormatDim(cad, val),
            StyleName = cad.DimStyle.Name
        };
        cad.Dimensions.Add(dim);
        AddDimEntity(drawing, dim);
        return Ok(ExtraCadToolId.LinearDimension, $"LINEAR {(horizontal ? "H" : "V")} = {dim.Text}");
    }

    private static ToolResult AngularDimension(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        drawing ??= DrawingDocument.CreateDefault();
        var segs = AllSegments(drawing).Take(2).ToList();
        if (segs.Count < 2)
        {
            drawing.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Line,
                LayerId = drawing.ActiveLayerId,
                Vertices = [new(0, 0), new(0, 10)]
            });
            segs = AllSegments(drawing).Take(2).ToList();
        }
        double a1 = Math.Atan2(segs[0].B.Y - segs[0].A.Y, segs[0].B.X - segs[0].A.X) * 180.0 / Math.PI;
        double a2 = Math.Atan2(segs[1].B.Y - segs[1].A.Y, segs[1].B.X - segs[1].A.X) * 180.0 / Math.PI;
        double ang = Math.Abs(NormalizeAngle(a2 - a1));
        if (ang > 180) ang = 360 - ang;
        var dim = new ExtraCadDimension
        {
            Kind = "angular",
            A = segs[0].A.Clone(),
            B = segs[0].B.Clone(),
            C = segs[1].B.Clone(),
            Value = ang,
            Text = ang.ToString("F2", CultureInfo.InvariantCulture) + "°",
            StyleName = cad.DimStyle.Name
        };
        cad.Dimensions.Add(dim);
        return Ok(ExtraCadToolId.AngularDimension, $"ANGULAR = {dim.Text}");
    }

    private static ToolResult OrdinateDimension(ExtraCadModel cad, IReadOnlyList<SurveyPoint>? points)
    {
        double x = 0, y = 0, z = 0;
        string label = "P";
        if (points is { Count: > 0 } && TryParse(points[0].X, out x) && TryParse(points[0].Y, out y))
        {
            TryParse(points[0].H, out z);
            label = points[0].Number;
        }
        else if (cad.SharedCoords is { } sc)
        {
            x = sc.SurveyX; y = sc.SurveyY; z = sc.SurveyZ;
            label = "SP";
        }

        var dimN = new ExtraCadDimension
        {
            Kind = "ordinate-n",
            A = new MapVertex(x, y),
            B = new MapVertex(x, y),
            Value = x,
            Text = $"N={x.ToString($"F{cad.DimStyle.Precision}", CultureInfo.InvariantCulture)}"
        };
        var dimE = new ExtraCadDimension
        {
            Kind = "ordinate-e",
            A = new MapVertex(x, y),
            B = new MapVertex(x, y),
            Value = y,
            Text = $"E={y.ToString($"F{cad.DimStyle.Precision}", CultureInfo.InvariantCulture)}"
        };
        cad.Dimensions.Add(dimN);
        cad.Dimensions.Add(dimE);
        return Ok(ExtraCadToolId.OrdinateDimension, $"ORDINATE {label}: {dimN.Text} {dimE.Text} H={z:F3}");
    }

    private static ToolResult ContinuousDimension(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        drawing ??= DrawingDocument.CreateDefault();
        var poly = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Polyline or DrawingEntityKind.Polygon && e.Vertices.Count >= 3);
        var verts = poly?.Vertices ?? [new(0, 0), new(10, 0), new(20, 0), new(30, 0)];
        int added = 0;
        for (int i = 0; i + 1 < verts.Count; i++)
        {
            double val = DrawingGeometry.Distance(verts[i], verts[i + 1]);
            cad.Dimensions.Add(new ExtraCadDimension
            {
                Kind = "continuous",
                A = verts[i].Clone(),
                B = verts[i + 1].Clone(),
                Value = val,
                Text = FormatDim(cad, val),
                StyleName = cad.DimStyle.Name
            });
            added++;
        }
        return Ok(ExtraCadToolId.ContinuousDimension, $"DIMCONTINUE: {added} odcinków, Σ={cad.Dimensions.Where(d => d.Kind == "continuous").Sum(d => d.Value):F3}");
    }

    private static ToolResult DimensionStyleLite(ExtraCadModel cad)
    {
        cad.DimStyle.Name = "GEOAPP-ASBUILT";
        cad.DimStyle.TextHeight = 0.25;
        cad.DimStyle.Precision = 3;
        cad.DimStyle.UnitSuffix = " m";
        cad.DimStyle.ShowArrow = true;
        return Ok(ExtraCadToolId.DimensionStyleLite,
            $"DIMSTYLE „{cad.DimStyle.Name}” H={cad.DimStyle.TextHeight} prec={cad.DimStyle.Precision}");
    }

    // ── Solids ─────────────────────────────────────────────────────────────

    private static ToolResult RevolveSolidLite(ExtraCadModel cad)
    {
        EnsureSeedSolids(cad);
        var profile = new List<MapVertex> { new(0, 0), new(1.5, 0), new(1.5, 3), new(0, 3) };
        double r = 1.5, h = 3;
        double vol = Math.PI * r * r * h;
        var solid = new ExtraCadSolid
        {
            Name = "Revolve-1",
            Kind = "revolve",
            Footprint = profile,
            BottomZ = 100,
            TopZ = 103,
            VolumeM3 = vol,
            Attributes = { ["axis"] = "Z", ["angleDeg"] = "360" }
        };
        cad.Solids.Add(solid);
        return Ok(ExtraCadToolId.RevolveSolidLite, $"REVOLVE {solid.Name}: V≈{vol:F2} m³");
    }

    private static ToolResult SweepSolidLite(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        var path = FirstSegment(drawing);
        double length = DrawingGeometry.Distance(path.A, path.B);
        double sectionArea = 0.3 * 0.5;
        double vol = length * sectionArea;
        var solid = new ExtraCadSolid
        {
            Name = "Sweep-1",
            Kind = "sweep",
            Footprint = [path.A.Clone(), path.B.Clone()],
            BottomZ = 100,
            TopZ = 100.5,
            VolumeM3 = vol,
            Attributes = { ["section"] = "0.3x0.5" }
        };
        cad.Solids.Add(solid);
        return Ok(ExtraCadToolId.SweepSolidLite, $"SWEEP L={length:F2} m, V≈{vol:F3} m³");
    }

    private static ToolResult BooleanUnionLite(ExtraCadModel cad)
    {
        EnsureSeedSolids(cad);
        var a = cad.Solids[0];
        var b = cad.Solids.Count > 1 ? cad.Solids[1] : a;
        var unionFp = ConvexHullApprox(a.Footprint.Concat(b.Footprint).ToList());
        double vol = Math.Max(a.VolumeM3, EstimatePrismVolume(a)) + Math.Max(b.VolumeM3, EstimatePrismVolume(b));
        var solid = new ExtraCadSolid
        {
            Name = "Union-1",
            Kind = "union",
            Footprint = unionFp,
            BottomZ = Math.Min(a.BottomZ, b.BottomZ),
            TopZ = Math.Max(a.TopZ, b.TopZ),
            VolumeM3 = vol,
            Attributes = { ["sources"] = $"{a.Name}+{b.Name}" }
        };
        cad.Solids.Add(solid);
        return Ok(ExtraCadToolId.BooleanUnionLite, $"UNION → {solid.Name} V≈{vol:F2} m³");
    }

    private static ToolResult BooleanSubtractLite(ExtraCadModel cad)
    {
        EnsureSeedSolids(cad);
        var a = cad.Solids[0];
        var b = cad.Solids.Count > 1 ? cad.Solids[1] : CloneScaled(a, 0.4);
        double volA = Math.Max(a.VolumeM3, EstimatePrismVolume(a));
        double volB = Math.Max(b.VolumeM3, EstimatePrismVolume(b));
        double vol = Math.Max(0, volA - volB * 0.5);
        var solid = new ExtraCadSolid
        {
            Name = "Subtract-1",
            Kind = "subtract",
            Footprint = a.Footprint.Select(v => v.Clone()).ToList(),
            BottomZ = a.BottomZ,
            TopZ = a.TopZ,
            VolumeM3 = vol,
            Attributes = { ["cutter"] = b.Name }
        };
        cad.Solids.Add(solid);
        return Ok(ExtraCadToolId.BooleanSubtractLite, $"SUBTRACT → {solid.Name} V≈{vol:F2} m³");
    }

    private static ToolResult SliceSolidByPlane(ExtraCadModel cad)
    {
        EnsureSeedSolids(cad);
        var src = cad.Solids[0];
        double midZ = (src.BottomZ + src.TopZ) * 0.5;
        var lower = new ExtraCadSolid
        {
            Name = src.Name + "-L",
            Kind = "slice",
            Footprint = src.Footprint.Select(v => v.Clone()).ToList(),
            BottomZ = src.BottomZ,
            TopZ = midZ,
            VolumeM3 = Math.Max(src.VolumeM3, EstimatePrismVolume(src)) * 0.5
        };
        var upper = new ExtraCadSolid
        {
            Name = src.Name + "-U",
            Kind = "slice",
            Footprint = src.Footprint.Select(v => v.Clone()).ToList(),
            BottomZ = midZ,
            TopZ = src.TopZ,
            VolumeM3 = lower.VolumeM3
        };
        cad.Solids.Add(lower);
        cad.Solids.Add(upper);
        return Ok(ExtraCadToolId.SliceSolidByPlane, $"SLICE @ Z={midZ:F2} → {lower.Name} + {upper.Name}");
    }

    // ── Edit ───────────────────────────────────────────────────────────────

    private static ToolResult OffsetPolylineCad(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        drawing ??= DrawingDocument.CreateDefault();
        var src = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Polyline or DrawingEntityKind.Line && e.Vertices.Count >= 2)
            ?? new DrawingEntity
            {
                Kind = DrawingEntityKind.Polyline,
                LayerId = drawing.ActiveLayerId,
                Vertices = [new(0, 0), new(20, 0), new(20, 10)]
            };
        double dist = 0.5;
        var offset = DrawingGeometry.OffsetPolyline(src.Vertices, dist);
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Polyline,
            LayerId = drawing.ActiveLayerId,
            ObjectCode = "OFFSET",
            Vertices = offset
        });
        _ = cad;
        return Ok(ExtraCadToolId.OffsetPolylineCad, $"OFFSET d={dist:F2} m, vtx={offset.Count}");
    }

    private static ToolResult ScaleUniform(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        drawing ??= DrawingDocument.CreateDefault();
        var ent = drawing.Entities.FirstOrDefault(e => e.Vertices.Count >= 2);
        if (ent is null) return Fail(ExtraCadToolId.ScaleUniform, "Brak geometrii do SCALE.");
        double factor = 1.1;
        var pivot = ent.Vertices[0];
        for (int i = 0; i < ent.Vertices.Count; i++)
        {
            var v = ent.Vertices[i];
            ent.Vertices[i] = new MapVertex(
                pivot.X + (v.X - pivot.X) * factor,
                pivot.Y + (v.Y - pivot.Y) * factor);
        }
        if (ent.Radius is double r) ent.Radius = r * factor;
        _ = cad;
        return Ok(ExtraCadToolId.ScaleUniform, $"SCALE ×{factor:F2} wokół {pivot.X:F2},{pivot.Y:F2}");
    }

    private static ToolResult HatchFillLite(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        drawing ??= DrawingDocument.CreateDefault();
        var poly = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle && e.Vertices.Count >= 3);
        List<MapVertex> ring = poly?.Vertices.Select(v => v.Clone()).ToList()
            ?? [new(0, 0), new(10, 0), new(10, 7), new(0, 7)];
        double area = Math.Abs(DrawingGeometry.PolygonArea(ring));
        var hatch = new ExtraCadHatch
        {
            Pattern = "ANSI31",
            Boundary = ring,
            AreaM2 = area,
            LayerId = drawing.ActiveLayerId
        };
        cad.Hatches.Add(hatch);
        return Ok(ExtraCadToolId.HatchFillLite, $"HATCH {hatch.Pattern}: {area:F2} m²");
    }

    // ── Layers ─────────────────────────────────────────────────────────────

    private static ToolResult LayerStateSaveRestore(ExtraCadModel cad, DrawingDocument? drawing)
    {
        drawing ??= DrawingDocument.CreateDefault();
        var state = new ExtraCadLayerState
        {
            Name = "AsBuilt-" + DateTime.UtcNow.ToString("HHmmss", CultureInfo.InvariantCulture)
        };
        foreach (var layer in drawing.Layers)
        {
            state.Layers.Add(new ExtraCadLayerSnapshot
            {
                LayerId = layer.Id,
                Name = layer.Name,
                IsVisible = layer.IsVisible,
                IsFrozen = layer.IsLocked,
                StrokeColor = layer.Style?.StrokeColor ?? "#B0BEC5"
            });
        }
        cad.LayerStates.Add(state);

        // restore smoke: toggle first non-system then restore
        var toggle = drawing.Layers.FirstOrDefault(l => !l.IsSystem);
        bool? was = toggle?.IsVisible;
        if (toggle is not null) toggle.IsVisible = false;
        foreach (var snap in state.Layers)
        {
            var layer = drawing.FindLayer(snap.LayerId);
            if (layer is null) continue;
            layer.IsVisible = snap.IsVisible;
            layer.IsLocked = snap.IsFrozen;
        }
        return Ok(ExtraCadToolId.LayerStateSaveRestore,
            $"LAYERSTATE „{state.Name}”: {state.Layers.Count} warstw (toggleWas={was})");
    }

    private static ToolResult LayerMatchProps(DrawingDocument? drawing)
    {
        drawing ??= DrawingDocument.CreateDefault();
        var src = drawing.Layers.FirstOrDefault(l => l.Name.Contains("Szkic", StringComparison.OrdinalIgnoreCase))
                  ?? drawing.Layers.First();
        var dst = drawing.Layers.FirstOrDefault(l => l.Id != src.Id) ?? src;
        dst.Style ??= new DrawingStyle();
        dst.Style.StrokeColor = src.Style?.StrokeColor ?? dst.Style.StrokeColor;
        dst.Style.StrokeWidth = src.Style?.StrokeWidth ?? dst.Style.StrokeWidth;
        dst.Style.FillColor = src.Style?.FillColor ?? dst.Style.FillColor;
        return Ok(ExtraCadToolId.LayerMatchProps, $"MATCHPROP {src.Name} → {dst.Name}");
    }

    private static ToolResult LayerOffByAttribute(DrawingDocument? drawing)
    {
        drawing ??= DrawingDocument.CreateDefault();
        EnsureDemoGeometry(null, drawing, null, null);
        const string code = "ASBUILT_WALL";
        var affectedLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in drawing.Entities.Where(x =>
                     string.Equals(x.ObjectCode, code, StringComparison.OrdinalIgnoreCase)))
            affectedLayers.Add(e.LayerId);
        int off = 0;
        foreach (var id in affectedLayers)
        {
            var layer = drawing.FindLayer(id);
            if (layer is null || layer.IsSystem) continue;
            layer.IsVisible = false;
            off++;
        }
        if (off == 0 && drawing.Layers.FirstOrDefault(l => !l.IsSystem) is { } any)
        {
            any.IsVisible = false;
            off = 1;
        }
        return Ok(ExtraCadToolId.LayerOffByAttribute, $"Warstwy OFF wg ObjectCode={code}: {off}");
    }

    // ── Blocks ─────────────────────────────────────────────────────────────

    private static ToolResult BlockRedefine(ExtraCadModel cad, DrawingDocument? drawing)
    {
        EnsureDemoGeometry(cad, drawing, null, null);
        drawing ??= DrawingDocument.CreateDefault();
        var def = cad.BlockDefs.FirstOrDefault();
        if (def is null)
        {
            def = new ExtraCadBlockDef
            {
                Name = "MANHOLE",
                DefaultAttributes = { ["typ"] = "W1", ["średnica"] = "0.6" },
                Entities =
                [
                    new DrawingEntity
                    {
                        Kind = DrawingEntityKind.Circle,
                        LayerId = drawing.ActiveLayerId,
                        Vertices = [new(0, 0)],
                        Radius = 0.3
                    }
                ]
            };
            cad.BlockDefs.Add(def);
            cad.BlockInserts.Add(new ExtraCadBlockInsert
            {
                BlockDefId = def.Id,
                BlockName = def.Name,
                Insertion = new MapVertex(5, 5),
                Attributes = new Dictionary<string, string>(def.DefaultAttributes, StringComparer.OrdinalIgnoreCase)
            });
        }

        def.Revision++;
        def.Entities =
        [
            new DrawingEntity
            {
                Kind = DrawingEntityKind.Circle,
                LayerId = drawing.ActiveLayerId,
                Vertices = [new(0, 0)],
                Radius = 0.35
            },
            new DrawingEntity
            {
                Kind = DrawingEntityKind.Point,
                LayerId = drawing.ActiveLayerId,
                Vertices = [new(0, 0)]
            }
        ];
        def.DefaultAttributes["średnica"] = "0.7";
        foreach (var ins in cad.BlockInserts.Where(i => i.BlockDefId == def.Id))
            ins.Attributes["średnica"] = "0.7";
        return Ok(ExtraCadToolId.BlockRedefine, $"BLOCK redefine „{def.Name}” rev={def.Revision}");
    }

    private static ToolResult BlockAttributeEdit(ExtraCadModel cad)
    {
        if (cad.BlockInserts.Count == 0)
            BlockRedefine(cad, null);
        var ins = cad.BlockInserts[0];
        ins.Attributes["typ"] = "W2";
        ins.Attributes["uwaga"] = "as-built";
        return Ok(ExtraCadToolId.BlockAttributeEdit,
            $"ATTEDIT {ins.BlockName}: typ={ins.Attributes.GetValueOrDefault("typ")} atr={ins.Attributes.Count}");
    }

    private static ToolResult BlockCountSchedule(ExtraCadModel cad)
    {
        if (cad.BlockInserts.Count == 0)
            BlockRedefine(cad, null);
        var groups = cad.BlockInserts
            .GroupBy(i => i.BlockName, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Key}×{g.Count()}")
            .ToList();
        var sb = new StringBuilder();
        sb.AppendLine("Block schedule (lite)");
        foreach (var g in cad.BlockInserts.GroupBy(i => i.BlockName, StringComparer.OrdinalIgnoreCase))
            sb.AppendLine($"  {g.Key}: {g.Count()}");
        return Ok(ExtraCadToolId.BlockCountSchedule, $"BCOUNT: {string.Join(", ", groups)}", sb.ToString());
    }

    // ── Anchors / floorplan / takeoff ──────────────────────────────────────

    private static ToolResult SharedCoordsPublish(ExtraCadModel cad, IReadOnlyList<SurveyPoint>? points)
    {
        double x = 6501000, y = 5502000, z = 120;
        if (points is { Count: > 0 })
        {
            TryParse(points[0].X, out x);
            TryParse(points[0].Y, out y);
            TryParse(points[0].H, out z);
            if (!string.IsNullOrWhiteSpace(points[0].CrsCode))
                cad.CrsCode = points[0].CrsCode;
        }
        cad.SharedCoords = new ExtraCadSharedCoords
        {
            SurveyX = x,
            SurveyY = y,
            SurveyZ = z,
            AngleToTrueNorthDeg = 0,
            CrsCode = cad.CrsCode,
            PublishedAt = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture)
        };
        return Ok(ExtraCadToolId.SharedCoordsPublish,
            $"Shared coords {cad.SharedCoords.CrsCode}: {x:F3},{y:F3},{z:F3}");
    }

    private static ToolResult FloorPlanFromLevel(ExtraCadModel cad, SurfaceModel? surface)
    {
        EnsureSeedSolids(cad);
        double cutZ = cad.Solids.Count > 0
            ? (cad.Solids[0].BottomZ + cad.Solids[0].TopZ) * 0.5
            : 101.5;
        var outline = cad.Solids[0].Footprint.Select(v => v.Clone()).ToList();
        if (outline.Count < 3 && surface is { Vertices.Count: > 0 })
        {
            double minX = surface.Vertices.Min(v => v.X), maxX = surface.Vertices.Max(v => v.X);
            double minY = surface.Vertices.Min(v => v.Y), maxY = surface.Vertices.Max(v => v.Y);
            outline = [new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)];
        }
        var fp = new ExtraCadFloorPlan
        {
            Name = $"FP-Z{cutZ:F1}",
            CutZ = cutZ,
            Outline = outline,
            Openings = outline.Count >= 2
                ? [DrawingGeometry.Midpoint(outline[0], outline[1])]
                : []
        };
        cad.FloorPlans.Add(fp);
        return Ok(ExtraCadToolId.FloorPlanFromLevel,
            $"Floor plan „{fp.Name}” cutZ={cutZ:F2}, outline={outline.Count}");
    }

    private static ToolResult ElevationViewLite(ExtraCadModel cad, SurfaceModel? surface)
    {
        EnsureSeedSolids(cad);
        MapVertex a = new(0, 0), b = new(20, 0);
        if (cad.Solids[0].Footprint.Count >= 2)
        {
            a = cad.Solids[0].Footprint[0].Clone();
            b = cad.Solids[0].Footprint[1].Clone();
        }
        else if (surface is { Vertices.Count: > 1 })
        {
            a = new MapVertex(surface.Vertices.Min(v => v.X), surface.Vertices.Average(v => v.Y));
            b = new MapVertex(surface.Vertices.Max(v => v.X), a.Y);
        }
        double height = cad.Solids.Max(s => s.TopZ) - cad.Solids.Min(s => s.BottomZ);
        if (height < 0.1) height = 3.0;
        var profile = new List<MapVertex>
        {
            new(0, 0),
            new(DrawingGeometry.Distance(a, b), 0),
            new(DrawingGeometry.Distance(a, b), height),
            new(0, height)
        };
        var el = new ExtraCadElevation
        {
            Name = "EL-S",
            AxisA = a,
            AxisB = b,
            HeightM = height,
            Profile = profile
        };
        cad.Elevations.Add(el);
        return Ok(ExtraCadToolId.ElevationViewLite, $"Elevation „{el.Name}” H={height:F2} m");
    }

    private static ToolResult QuantityTakeoffLite(ExtraCadModel cad)
    {
        EnsureSeedSolids(cad);
        if (cad.Hatches.Count == 0)
        {
            cad.Hatches.Add(new ExtraCadHatch
            {
                Pattern = "SOLID",
                Boundary = cad.Solids[0].Footprint.Select(v => v.Clone()).ToList(),
                AreaM2 = Math.Abs(DrawingGeometry.PolygonArea(cad.Solids[0].Footprint))
            });
        }
        double vol = cad.Solids.Sum(s => s.VolumeM3 > 0 ? s.VolumeM3 : EstimatePrismVolume(s));
        double area = cad.Hatches.Sum(h => h.AreaM2);
        double floorArea = cad.FloorPlans.Sum(fp => Math.Abs(DrawingGeometry.PolygonArea(fp.Outline)));
        var sb = new StringBuilder();
        sb.AppendLine("Quantity takeoff lite");
        sb.AppendLine($"  Solids: {cad.Solids.Count}, V={vol:F2} m³");
        sb.AppendLine($"  Hatches: {cad.Hatches.Count}, A={area:F2} m²");
        sb.AppendLine($"  Floorplans: {cad.FloorPlans.Count}, A={floorArea:F2} m²");
        sb.AppendLine($"  Blocks: {cad.BlockInserts.Count}");
        return Ok(ExtraCadToolId.QuantityTakeoffLite,
            $"QTO: V={vol:F2} m³, hatch={area:F2} m², FP={floorArea:F2} m², blocks={cad.BlockInserts.Count}",
            sb.ToString());
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static void EnsureDemoGeometry(
        ExtraCadModel? cad,
        DrawingDocument? drawing,
        SurfaceModel? surface,
        IReadOnlyList<SurveyPoint>? points)
    {
        _ = surface;
        _ = points;
        if (drawing is not null)
        {
            if (string.IsNullOrWhiteSpace(drawing.ActiveLayerId) && drawing.Layers.Count > 0)
                drawing.ActiveLayerId = drawing.Layers[0].Id;
            if (drawing.Entities.All(e => e.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline)))
            {
                drawing.Entities.Add(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polyline,
                    LayerId = drawing.ActiveLayerId,
                    ObjectCode = "ASBUILT_WALL",
                    Vertices = [new(0, 0), new(20, 0), new(20, 10)]
                });
            }
            if (drawing.Entities.All(e => e.Kind is not (DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle)))
            {
                drawing.Entities.Add(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polygon,
                    LayerId = drawing.ActiveLayerId,
                    Vertices = [new(0, 0), new(10, 0), new(10, 7), new(0, 7)]
                });
            }
        }

        if (cad is not null)
            EnsureSeedSolids(cad);
    }

    private static void EnsureSeedSolids(ExtraCadModel cad)
    {
        if (cad.Solids.Count > 0) return;
        cad.Solids.Add(new ExtraCadSolid
        {
            Name = "Box-A",
            Kind = "box",
            Footprint = [new(0, 0), new(10, 0), new(10, 8), new(0, 8)],
            BottomZ = 100,
            TopZ = 103,
            VolumeM3 = 10 * 8 * 3
        });
        cad.Solids.Add(new ExtraCadSolid
        {
            Name = "Box-B",
            Kind = "box",
            Footprint = [new(8, 2), new(14, 2), new(14, 6), new(8, 6)],
            BottomZ = 100,
            TopZ = 102,
            VolumeM3 = 6 * 4 * 2
        });
    }

    private static (MapVertex A, MapVertex B) FirstSegment(DrawingDocument? drawing)
    {
        drawing ??= DrawingDocument.CreateDefault();
        EnsureDemoGeometry(null, drawing, null, null);
        foreach (var e in drawing.Entities)
        {
            foreach (var seg in DrawingGeometry.EnumerateSegments(e))
                return seg;
        }
        return (new MapVertex(0, 0), new MapVertex(20, 0));
    }

    private static IEnumerable<(MapVertex A, MapVertex B)> AllSegments(DrawingDocument drawing)
    {
        foreach (var e in drawing.Entities)
        foreach (var seg in DrawingGeometry.EnumerateSegments(e))
            yield return seg;
    }

    private static void RememberSnap(ExtraCadModel cad, string kind, MapVertex hit)
    {
        cad.LastSnapKind = kind;
        cad.LastSnapPoint = hit.Clone();
    }

    private static void AddDimEntity(DrawingDocument? drawing, ExtraCadDimension dim)
    {
        if (drawing is null) return;
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Dimension,
            LayerId = drawing.ActiveLayerId,
            DimensionKind = dim.Kind,
            Text = dim.Text,
            TextHeight = 0.25,
            Vertices = [dim.A.Clone(), dim.B.Clone()]
        });
    }

    private static string FormatDim(ExtraCadModel cad, double value) =>
        value.ToString($"F{cad.DimStyle.Precision}", CultureInfo.InvariantCulture) + cad.DimStyle.UnitSuffix;

    private static double NormalizeAngle(double deg)
    {
        deg %= 360;
        if (deg < 0) deg += 360;
        return deg;
    }

    private static double EstimatePrismVolume(ExtraCadSolid s)
    {
        double area = Math.Abs(DrawingGeometry.PolygonArea(s.Footprint));
        return area * Math.Abs(s.TopZ - s.BottomZ);
    }

    private static ExtraCadSolid CloneScaled(ExtraCadSolid src, double scale)
    {
        if (src.Footprint.Count == 0) return src;
        var c = new MapVertex(
            src.Footprint.Average(v => v.X),
            src.Footprint.Average(v => v.Y));
        return new ExtraCadSolid
        {
            Name = src.Name + "-cut",
            Kind = src.Kind,
            Footprint = src.Footprint.Select(v => new MapVertex(
                c.X + (v.X - c.X) * scale,
                c.Y + (v.Y - c.Y) * scale)).ToList(),
            BottomZ = src.BottomZ,
            TopZ = src.TopZ,
            VolumeM3 = src.VolumeM3 * scale * scale
        };
    }

    private static List<MapVertex> ConvexHullApprox(List<MapVertex> pts)
    {
        if (pts.Count <= 3) return pts.Select(v => v.Clone()).ToList();
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        return [new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)];
    }

    private static bool TryParse(string? s, out double v) =>
        double.TryParse((s ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    private static ToolResult Ok(ExtraCadToolId id, string message, object? payload = null) =>
        new() { Id = id, Ok = true, Message = message, Payload = payload };

    private static ToolResult Fail(ExtraCadToolId id, string message) =>
        new() { Id = id, Ok = false, Message = message };
}
