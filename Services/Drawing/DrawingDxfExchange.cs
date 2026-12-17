using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Drawing;

public static class DrawingDxfExchange
{
    public static (List<string> Layers, int HatchCount) Inspect(Stream stream, bool isDwg)
    {
        CadDocument document = isDwg ? DwgReader.Read(stream) : DxfReader.Read(stream);
        var layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int hatches = 0;
        foreach (Entity entity in document.Entities)
        {
            string layerName = string.IsNullOrWhiteSpace(entity.Layer?.Name) ? "0" : entity.Layer!.Name;
            layers.Add(layerName);
            if (entity is Hatch) hatches++;
        }

        foreach (Layer layer in document.Layers)
        {
            if (!string.IsNullOrWhiteSpace(layer.Name))
                layers.Add(layer.Name);
        }

        return (layers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(), hatches);
    }

    public static (List<DrawingEntity> Entities, List<string> SourceLayers) Import(
        Stream stream,
        bool isDwg,
        IReadOnlyList<DrawingLayerMapping>? mappings = null,
        bool importHatches = true)
    {
        CadDocument document = isDwg ? DwgReader.Read(stream) : DxfReader.Read(stream);
        var entities = new List<DrawingEntity>();
        var layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Dictionary<string, DrawingLayerMapping>? mapBySource = mappings?
            .Where(m => m.Import)
            .ToDictionary(m => m.SourceLayer, StringComparer.OrdinalIgnoreCase);

        foreach (Entity entity in document.Entities)
        {
            string layerName = string.IsNullOrWhiteSpace(entity.Layer?.Name) ? "0" : entity.Layer!.Name;
            layers.Add(layerName);
            if (mapBySource is not null &&
                (!mapBySource.TryGetValue(layerName, out DrawingLayerMapping? mapping) || !mapping.Import))
                continue;

            string targetLayerId = mapBySource is not null && mapBySource.TryGetValue(layerName, out DrawingLayerMapping? m)
                ? m.TargetLayerId
                : layerName;

            if (entity is Hatch hatch)
            {
                if (!importHatches) continue;
                foreach (DrawingEntity convertedHatch in ConvertHatch(hatch, targetLayerId))
                {
                    convertedHatch.Attributes["sourceLayer"] = layerName;
                    entities.Add(convertedHatch);
                }
                continue;
            }

            DrawingEntity? converted = ConvertEntity(entity, targetLayerId);
            if (converted is not null)
            {
                converted.Attributes["sourceLayer"] = layerName;
                entities.Add(converted);
            }
        }

        return (entities, layers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList());
    }

    public static void Export(string filePath, DrawingDocument drawing, ACadVersion? version = null)
    {
        ACadVersion targetVersion = version ?? CadExportVersions.DefaultVersion;
        DrawingCadFileConverter.EnsureDwgVersionSupported(Path.GetExtension(filePath), targetVersion);

        var document = new CadDocument(targetVersion);
        document.Header.Version = targetVersion;
        var cadLayers = new Dictionary<string, Layer>(StringComparer.OrdinalIgnoreCase);

        Layer GetOrCreateLayer(string name)
        {
            string safe = string.IsNullOrWhiteSpace(name) ? "0" : Sanitize(name);
            if (cadLayers.TryGetValue(safe, out Layer? existing))
                return existing;
            // CadDocument ma już warstwę „0” — nie dodawaj drugi raz.
            foreach (Layer builtIn in document.Layers)
            {
                if (builtIn.Name.Equals(safe, StringComparison.OrdinalIgnoreCase))
                {
                    cadLayers[safe] = builtIn;
                    return builtIn;
                }
            }

            var layer = new Layer(safe);
            document.Layers.Add(layer);
            cadLayers[safe] = layer;
            return layer;
        }

        foreach (DrawingLayer layer in drawing.Layers.Where(l => !l.IsProjectPointsLayer))
            GetOrCreateLayer(layer.Name);

        foreach (DrawingEntity entity in drawing.Entities)
        {
            DrawingLayer? layer = drawing.FindLayer(entity.LayerId);
            Layer cadLayer = GetOrCreateLayer(layer?.Name ?? "0");
            Entity? cad = ConvertToCad(entity);
            if (cad is null) continue;
            cad.Layer = cadLayer;
            document.Entities.Add(cad);
        }

        foreach (DrawingParcel parcel in drawing.Parcels)
        {
            if (parcel.Vertices.Count < 3) continue;
            DrawingLayer? layer = drawing.FindLayer(parcel.LayerId);
            var pl = new LwPolyline { IsClosed = true, Layer = GetOrCreateLayer(layer?.Name ?? "Dzialki") };
            foreach (MapVertex v in parcel.Vertices)
                pl.Vertices.Add(new LwPolyline.Vertex(new XY(v.X, v.Y)));
            document.Entities.Add(pl);
            if (!string.IsNullOrWhiteSpace(parcel.Number))
            {
                MapVertex c = Centroid(parcel.Vertices);
                document.Entities.Add(new TextEntity
                {
                    Layer = GetOrCreateLayer(layer?.Name ?? "Dzialki"),
                    Value = parcel.Number,
                    InsertPoint = new XYZ(c.X, c.Y, 0),
                    Height = 2.5
                });
            }
        }

        string ext = Path.GetExtension(filePath);
        if (ext.Equals(".dwg", StringComparison.OrdinalIgnoreCase))
            DwgWriter.Write(filePath, document);
        else
            DxfWriter.Write(filePath, document, binary: false);
    }

    private static DrawingEntity? ConvertEntity(Entity entity, string targetLayerId)
    {
        switch (entity)
        {
            case Line line:
                return new DrawingEntity
                {
                    LayerId = targetLayerId,
                    Kind = DrawingEntityKind.Line,
                    Vertices =
                    [
                        new MapVertex(line.StartPoint.X, line.StartPoint.Y),
                        new MapVertex(line.EndPoint.X, line.EndPoint.Y)
                    ]
                };
            case LwPolyline lw:
            {
                var verts = lw.Vertices.Select(v => new MapVertex(v.Location.X, v.Location.Y)).ToList();
                return new DrawingEntity
                {
                    LayerId = targetLayerId,
                    Kind = lw.IsClosed ? DrawingEntityKind.Polygon : DrawingEntityKind.Polyline,
                    Vertices = verts
                };
            }
            case Arc arc:
                return new DrawingEntity
                {
                    LayerId = targetLayerId,
                    Kind = DrawingEntityKind.Arc,
                    Vertices = [new MapVertex(arc.Center.X, arc.Center.Y)],
                    Radius = arc.Radius,
                    StartAngleDeg = arc.StartAngle * 180.0 / Math.PI,
                    EndAngleDeg = arc.EndAngle * 180.0 / Math.PI
                };
            case Circle circle:
                return new DrawingEntity
                {
                    LayerId = targetLayerId,
                    Kind = DrawingEntityKind.Circle,
                    Vertices = [new MapVertex(circle.Center.X, circle.Center.Y)],
                    Radius = circle.Radius
                };
            case TextEntity text:
                return new DrawingEntity
                {
                    LayerId = targetLayerId,
                    Kind = DrawingEntityKind.Text,
                    Vertices = [new MapVertex(text.InsertPoint.X, text.InsertPoint.Y)],
                    Text = text.Value,
                    TextHeight = text.Height > 0 ? text.Height : 2.5
                };
            case MText mtext:
                return new DrawingEntity
                {
                    LayerId = targetLayerId,
                    Kind = DrawingEntityKind.Text,
                    Vertices = [new MapVertex(mtext.InsertPoint.X, mtext.InsertPoint.Y)],
                    Text = mtext.Value,
                    TextHeight = mtext.Height > 0 ? mtext.Height : 2.5
                };
            case Point point:
                return new DrawingEntity
                {
                    LayerId = targetLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [new MapVertex(point.Location.X, point.Location.Y)]
                };
            default:
                return null;
        }
    }

    /// <summary>HATCH → poligony szafury (zewnętrzne pierścienie boundary).</summary>
    private static IEnumerable<DrawingEntity> ConvertHatch(Hatch hatch, string targetLayerId)
    {
        SzafurPattern pattern = MapHatchPattern(hatch);
        foreach (Hatch.BoundaryPath path in hatch.Paths)
        {
            List<MapVertex>? ring = ExtractBoundaryRing(path);
            if (ring is null || ring.Count < 3) continue;

            var entity = new DrawingEntity
            {
                LayerId = targetLayerId,
                Kind = DrawingEntityKind.Polygon,
                Vertices = ring
            };
            DrawingSzafurService.SetPattern(entity, pattern);
            entity.Attributes["fromCadHatch"] = "1";
            if (!string.IsNullOrWhiteSpace(hatch.Pattern?.Name))
                entity.Attributes["cadHatchPattern"] = hatch.Pattern!.Name;
            yield return entity;
        }
    }

    private static SzafurPattern MapHatchPattern(Hatch hatch)
    {
        if (hatch.IsSolid) return SzafurPattern.Solid;
        string name = hatch.Pattern?.Name?.Trim() ?? "";
        return DrawingSzafurService.ParsePattern(name) switch
        {
            SzafurPattern.Diagonal45 when name.Length == 0 =>
                Math.Abs(hatch.PatternAngle % Math.PI) < 0.2 ? SzafurPattern.Horizontal :
                Math.Abs(Math.Abs(hatch.PatternAngle % Math.PI) - Math.PI / 2) < 0.2 ? SzafurPattern.Vertical :
                SzafurPattern.Diagonal45,
            var p => string.IsNullOrEmpty(name) ? GuessFromAngle(hatch.PatternAngle) : p
        };
    }

    private static SzafurPattern GuessFromAngle(double radians)
    {
        double deg = radians * 180.0 / Math.PI;
        deg = ((deg % 180) + 180) % 180;
        if (deg < 20 || deg > 160) return SzafurPattern.Horizontal;
        if (Math.Abs(deg - 90) < 20) return SzafurPattern.Vertical;
        if (deg is > 100 and < 160) return SzafurPattern.Diagonal135;
        return SzafurPattern.Diagonal45;
    }

    private static List<MapVertex>? ExtractBoundaryRing(Hatch.BoundaryPath path)
    {
        foreach (Hatch.BoundaryPath.Edge edge in path.Edges)
        {
            if (edge is Hatch.BoundaryPath.Polyline poly && poly.Vertices.Count >= 3)
            {
                var verts = poly.Vertices
                    .Select(v => new MapVertex(v.X, v.Y))
                    .ToList();
                return CloseAndSanitizeRing(verts);
            }
        }

        // Złóż z odcinków Line (kolejność jak w path)
        var lines = path.Edges.OfType<Hatch.BoundaryPath.Line>().ToList();
        if (lines.Count >= 3)
        {
            var ring = new List<MapVertex> { new(lines[0].Start.X, lines[0].Start.Y) };
            foreach (Hatch.BoundaryPath.Line line in lines)
                ring.Add(new MapVertex(line.End.X, line.End.Y));
            return CloseAndSanitizeRing(ring);
        }

        // Line + Arc + Ellipse + Spline: gęstsze próbkowanie
        var sampled = new List<MapVertex>();
        foreach (Hatch.BoundaryPath.Edge edge in path.Edges)
        {
            switch (edge)
            {
                case Hatch.BoundaryPath.Line ln:
                    if (sampled.Count == 0)
                        sampled.Add(new MapVertex(ln.Start.X, ln.Start.Y));
                    sampled.Add(new MapVertex(ln.End.X, ln.End.Y));
                    break;
                case Hatch.BoundaryPath.Arc arc:
                    AppendArcSamples(sampled, arc);
                    break;
                case Hatch.BoundaryPath.Ellipse ell:
                    AppendEllipseSamples(sampled, ell);
                    break;
                case Hatch.BoundaryPath.Spline spl:
                    AppendSplineSamples(sampled, spl);
                    break;
                case Hatch.BoundaryPath.Polyline poly2 when poly2.Vertices.Count >= 2:
                    foreach (XYZ v in poly2.Vertices)
                        sampled.Add(new MapVertex(v.X, v.Y));
                    break;
            }
        }

        return CloseAndSanitizeRing(sampled);
    }

    private static List<MapVertex>? CloseAndSanitizeRing(List<MapVertex> verts)
    {
        if (verts.Count < 3) return null;
        if (Math.Abs(verts[0].X - verts[^1].X) < 1e-9 &&
            Math.Abs(verts[0].Y - verts[^1].Y) < 1e-9)
            verts.RemoveAt(verts.Count - 1);
        // usuń kolejne duplikaty
        for (int i = verts.Count - 1; i > 0; i--)
        {
            if (Math.Abs(verts[i].X - verts[i - 1].X) < 1e-9 &&
                Math.Abs(verts[i].Y - verts[i - 1].Y) < 1e-9)
                verts.RemoveAt(i);
        }

        return verts.Count >= 3 ? verts : null;
    }

    private static void AppendArcSamples(List<MapVertex> sink, Hatch.BoundaryPath.Arc arc)
    {
        double start = arc.StartAngle;
        double end = arc.EndAngle;
        if (!arc.CounterClockWise && end > start)
            (start, end) = (end, start);
        if (end < start) end += Math.PI * 2;
        int steps = Math.Max(16, (int)((end - start) / (Math.PI / 24)));
        for (int i = 0; i <= steps; i++)
        {
            double a = start + (end - start) * i / steps;
            sink.Add(new MapVertex(
                arc.Center.X + arc.Radius * Math.Cos(a),
                arc.Center.Y + arc.Radius * Math.Sin(a)));
        }
    }

    private static void AppendEllipseSamples(List<MapVertex> sink, Hatch.BoundaryPath.Ellipse ell)
    {
        double start = ell.StartAngle;
        double end = ell.EndAngle;
        if (!ell.CounterClockWise && end > start)
            (start, end) = (end, start);
        if (end < start) end += Math.PI * 2;
        double majLen = Math.Sqrt(
            ell.MajorAxisEndPoint.X * ell.MajorAxisEndPoint.X +
            ell.MajorAxisEndPoint.Y * ell.MajorAxisEndPoint.Y);
        double major = ell.MajorAxis > 0 ? ell.MajorAxis : Math.Max(1e-6, majLen);
        double minor = major * (ell.RadiusRatio > 0 ? ell.RadiusRatio : 0.5);
        double rot = ell.Rotation;
        int steps = Math.Max(24, (int)((end - start) / (Math.PI / 24)));
        for (int i = 0; i <= steps; i++)
        {
            double a = start + (end - start) * i / steps;
            double x0 = major * Math.Cos(a);
            double y0 = minor * Math.Sin(a);
            double x = ell.Center.X + x0 * Math.Cos(rot) - y0 * Math.Sin(rot);
            double y = ell.Center.Y + x0 * Math.Sin(rot) + y0 * Math.Cos(rot);
            sink.Add(new MapVertex(x, y));
        }
    }

    private static void AppendSplineSamples(List<MapVertex> sink, Hatch.BoundaryPath.Spline spl)
    {
        // Fit points gdy są; inaczej control points (przybliżenie polyline)
        if (spl.FitPoints is { Count: >= 3 })
        {
            foreach (var p in spl.FitPoints)
                sink.Add(new MapVertex(p.X, p.Y));
            return;
        }

        if (spl.ControlPoints is { Count: >= 3 })
        {
            foreach (var p in spl.ControlPoints)
                sink.Add(new MapVertex(p.X, p.Y));
        }
    }

    private static Entity? ConvertToCad(DrawingEntity entity)
    {
        // Zgodnie z CadPointReader / PointExportService: CAD X/Y = mapowe X/Y (PL).
        // Szafury → prawdziwy HATCH (nie tylko LWPOLYLINE).
        if (DrawingSzafurService.IsSzafur(entity) && entity.Vertices.Count >= 3)
            return CreateHatchFromSzafur(entity);

        switch (entity.Kind)
        {
            case DrawingEntityKind.Line when entity.Vertices.Count >= 2:
                return new Line
                {
                    StartPoint = new XYZ(entity.Vertices[0].X, entity.Vertices[0].Y, 0),
                    EndPoint = new XYZ(entity.Vertices[1].X, entity.Vertices[1].Y, 0)
                };
            case DrawingEntityKind.Polyline:
            case DrawingEntityKind.Polygon:
            case DrawingEntityKind.Rectangle:
            {
                if (entity.Vertices.Count < 2) return null;
                var pl = new LwPolyline
                {
                    IsClosed = entity.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle
                };
                foreach (MapVertex v in entity.Vertices)
                    pl.Vertices.Add(new LwPolyline.Vertex(new XY(v.X, v.Y)));
                return pl;
            }
            case DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double r:
                return new Circle
                {
                    Center = new XYZ(entity.Vertices[0].X, entity.Vertices[0].Y, 0),
                    Radius = r
                };
            case DrawingEntityKind.Arc when entity.Vertices.Count >= 1 && entity.Radius is double ar:
                return new Arc
                {
                    Center = new XYZ(entity.Vertices[0].X, entity.Vertices[0].Y, 0),
                    Radius = ar,
                    StartAngle = (entity.StartAngleDeg ?? 0) * Math.PI / 180.0,
                    EndAngle = (entity.EndAngleDeg ?? 90) * Math.PI / 180.0
                };
            case DrawingEntityKind.Text when entity.Vertices.Count >= 1:
                return new TextEntity
                {
                    InsertPoint = new XYZ(entity.Vertices[0].X, entity.Vertices[0].Y, 0),
                    Value = entity.Text ?? "",
                    Height = entity.TextHeight > 0 ? entity.TextHeight : 2.5
                };
            case DrawingEntityKind.Point when entity.Vertices.Count >= 1:
                return new Point
                {
                    Location = new XYZ(entity.Vertices[0].X, entity.Vertices[0].Y, 0)
                };
            case DrawingEntityKind.Dimension when entity.Vertices.Count >= 2:
            {
                var pl = new LwPolyline();
                foreach (MapVertex v in entity.Vertices)
                    pl.Vertices.Add(new LwPolyline.Vertex(new XY(v.X, v.Y)));
                return pl;
            }
            default:
                return null;
        }
    }

    private static Hatch CreateHatchFromSzafur(DrawingEntity entity)
    {
        SzafurPattern pattern = DrawingSzafurService.GetPattern(entity);
        var hatch = new Hatch
        {
            IsSolid = pattern == SzafurPattern.Solid,
            Pattern = BuildHatchPattern(pattern),
            PatternAngle = PatternAngleRad(pattern),
            PatternScale = 1.0
        };

        var path = new Hatch.BoundaryPath();
        var poly = new Hatch.BoundaryPath.Polyline { IsClosed = true };
        foreach (MapVertex v in entity.Vertices)
            poly.Vertices.Add(new XYZ(v.X, v.Y, 0));
        path.Edges.Add(poly);
        hatch.Paths.Add(path);
        return hatch;
    }

    private static HatchPattern BuildHatchPattern(SzafurPattern pattern)
    {
        if (pattern == SzafurPattern.Solid)
            return HatchPattern.Solid;

        // Własne linie wzoru (ANSI-like) — nazwa + kąt/offset
        string name = pattern switch
        {
            SzafurPattern.Diagonal45 or SzafurPattern.Building => "ANSI31",
            SzafurPattern.Diagonal135 => "ANSI32",
            SzafurPattern.CrossHatch or SzafurPattern.Pavement => "ANSI37",
            SzafurPattern.Horizontal => "LINE",
            SzafurPattern.Vertical => "LINE",
            SzafurPattern.Dots => "DOTS",
            SzafurPattern.Water => "AR-RROOF",
            _ => "ANSI31"
        };

        var hp = new HatchPattern(name);
        double angle = PatternAngleRad(pattern);
        hp.Lines.Add(new HatchPattern.Line
        {
            Angle = angle,
            BasePoint = new XY(0, 0),
            Offset = new XY(Math.Cos(angle + Math.PI / 2) * 2.5, Math.Sin(angle + Math.PI / 2) * 2.5)
        });
        if (pattern is SzafurPattern.CrossHatch or SzafurPattern.Pavement)
        {
            double a2 = angle + Math.PI / 2;
            hp.Lines.Add(new HatchPattern.Line
            {
                Angle = a2,
                BasePoint = new XY(0, 0),
                Offset = new XY(Math.Cos(a2 + Math.PI / 2) * 2.5, Math.Sin(a2 + Math.PI / 2) * 2.5)
            });
        }

        return hp;
    }

    private static double PatternAngleRad(SzafurPattern p) => p switch
    {
        SzafurPattern.Horizontal => 0,
        SzafurPattern.Vertical => Math.PI / 2,
        SzafurPattern.Diagonal135 => 3 * Math.PI / 4,
        SzafurPattern.Water => Math.PI / 6,
        _ => Math.PI / 4
    };

    private static MapVertex Centroid(IReadOnlyList<MapVertex> verts)
    {
        double x = 0, y = 0;
        foreach (MapVertex v in verts)
        {
            x += v.X;
            y += v.Y;
        }

        return new MapVertex(x / verts.Count, y / verts.Count);
    }

    private static string Sanitize(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || c is '<' or '>' or '/' or '\\' or '"' ? '_' : c).ToArray();
        string s = new(chars);
        return string.IsNullOrWhiteSpace(s) ? "0" : s[..Math.Min(s.Length, 100)];
    }
}
