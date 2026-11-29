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

namespace GeoAPP.Services.Drawing;

public static class DrawingDxfExchange
{
    public static (List<DrawingEntity> Entities, List<string> SourceLayers) Import(
        Stream stream,
        bool isDwg,
        IReadOnlyList<DrawingLayerMapping>? mappings = null)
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

    private static Entity? ConvertToCad(DrawingEntity entity)
    {
        // Zgodnie z CadPointReader / PointExportService: CAD X/Y = mapowe X/Y (PL).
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
