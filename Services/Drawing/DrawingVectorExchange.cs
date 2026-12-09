using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GeoAPP.Models.Drawing;
using OSGeo.OGR;
using OSGeo.OSR;

namespace GeoAPP.Services.Drawing;

public static class DrawingVectorExchange
{
    public static (List<DrawingEntity> Entities, List<DrawingParcel> Parcels, List<string> SourceLayers) Import(
        string path,
        IReadOnlyList<DrawingLayerMapping>? mappings = null)
    {
        string ext = Path.GetExtension(path);
        if (ext.Equals(".geojson", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".json", StringComparison.OrdinalIgnoreCase))
            return ImportGeoJson(path, mappings);

        return ImportOgr(path, mappings);
    }

    public static void ExportGeoJson(string path, DrawingDocument drawing)
    {
        var features = new List<object>();
        foreach (DrawingEntity entity in drawing.Entities)
        {
            object? geom = EntityToGeoJsonGeometry(entity);
            if (geom is null) continue;
            DrawingLayer? layer = drawing.FindLayer(entity.LayerId);
            features.Add(new Dictionary<string, object?>
            {
                ["type"] = "Feature",
                ["properties"] = BuildEntityProperties(entity, layer),
                ["geometry"] = geom
            });
        }

        foreach (DrawingParcel parcel in drawing.Parcels)
        {
            if (parcel.Vertices.Count < 3) continue;
            var ring = parcel.Vertices.Select(v => new[] { v.X, v.Y }).ToList();
            ring.Add([parcel.Vertices[0].X, parcel.Vertices[0].Y]);
            DrawingLayer? layer = drawing.FindLayer(parcel.LayerId);
            features.Add(new Dictionary<string, object?>
            {
                ["type"] = "Feature",
                ["properties"] = new Dictionary<string, object?>
                {
                    ["id"] = parcel.Id,
                    ["layer"] = layer?.Name,
                    ["kind"] = "Parcel",
                    ["number"] = parcel.Number
                },
                ["geometry"] = new Dictionary<string, object?>
                {
                    ["type"] = "Polygon",
                    ["coordinates"] = new[] { ring }
                }
            });
        }

        var root = new Dictionary<string, object?>
        {
            ["type"] = "FeatureCollection",
            ["crs"] = new Dictionary<string, object?>
            {
                ["type"] = "name",
                ["properties"] = new Dictionary<string, object?> { ["name"] = drawing.CrsCode }
            },
            ["features"] = features
        };

        File.WriteAllText(path, JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }

    private static Dictionary<string, object?> BuildEntityProperties(DrawingEntity entity, DrawingLayer? layer)
    {
        var props = new Dictionary<string, object?>
        {
            ["id"] = entity.Id,
            ["layer"] = layer?.Name,
            ["kind"] = entity.Kind.ToString(),
            ["text"] = entity.Text,
            ["linkedPoint"] = entity.LinkedPointNumber
        };
        if (DrawingSzafurService.IsSzafur(entity))
        {
            props["szafur"] = DrawingSzafurService.GetPattern(entity).ToString();
            props["szafurPatternId"] = DrawingSzafurService.PatternId(DrawingSzafurService.GetPattern(entity));
        }

        return props;
    }

    /// <summary>
    /// Eksport SHP. Shapefile nie miesza typów geometrii w jednej warstwie,
    /// więc zapisuje osobne pliki: {nazwa}_points / _lines / _polygons obok wskazanej ścieżki.
    /// </summary>
    public static IReadOnlyList<string> ExportShapefile(string path, DrawingDocument drawing)
    {
        Platform.GdalRuntime.Ensure();
        Driver? driver = Ogr.GetDriverByName("ESRI Shapefile");
        if (driver is null)
            throw new InvalidOperationException("Sterownik ESRI Shapefile niedostępny (GDAL).");

        string dir = Path.GetDirectoryName(path) ?? ".";
        string baseName = Path.GetFileNameWithoutExtension(path);
        Directory.CreateDirectory(dir);

        var points = new List<(Geometry Geom, string Kind, string Name, string Layer)>();
        var lines = new List<(Geometry Geom, string Kind, string Name, string Layer)>();
        var polygons = new List<(Geometry Geom, string Kind, string Name, string Layer)>();

        foreach (DrawingEntity entity in drawing.Entities)
        {
            Geometry? geom = EntityToOgr(entity);
            if (geom is null) continue;
            string kind = entity.Kind.ToString();
            string name = entity.Text ?? entity.LinkedPointNumber ?? "";
            string layerName = drawing.FindLayer(entity.LayerId)?.Name ?? "";
            wkbGeometryType type = wkbFlatten(geom.GetGeometryType());
            if (type == wkbGeometryType.wkbPoint)
                points.Add((geom, kind, name, layerName));
            else if (type == wkbGeometryType.wkbLineString)
                lines.Add((geom, kind, name, layerName));
            else if (type == wkbGeometryType.wkbPolygon)
                polygons.Add((geom, kind, name, layerName));
            else
                geom.Dispose();
        }

        foreach (DrawingParcel parcel in drawing.Parcels.Where(p => p.Vertices.Count >= 3))
        {
            var ring = new Geometry(wkbGeometryType.wkbLinearRing);
            foreach (MapVertex v in parcel.Vertices)
                ring.AddPoint_2D(v.X, v.Y);
            ring.AddPoint_2D(parcel.Vertices[0].X, parcel.Vertices[0].Y);
            var poly = new Geometry(wkbGeometryType.wkbPolygon);
            poly.AddGeometry(ring);
            polygons.Add((poly, "Parcel", parcel.Number, drawing.FindLayer(parcel.LayerId)?.Name ?? ""));
        }

        int epsg = ParseEpsg(drawing.CrsCode);
        var written = new List<string>();
        if (points.Count > 0)
            written.Add(WriteShapefileLayer(driver, dir, baseName + "_points", wkbGeometryType.wkbPoint, epsg, points));
        if (lines.Count > 0)
            written.Add(WriteShapefileLayer(driver, dir, baseName + "_lines", wkbGeometryType.wkbLineString, epsg, lines));
        if (polygons.Count > 0)
            written.Add(WriteShapefileLayer(driver, dir, baseName + "_polygons", wkbGeometryType.wkbPolygon, epsg, polygons));

        foreach (var (geom, _, _, _) in points.Concat(lines).Concat(polygons))
            geom.Dispose();

        if (written.Count == 0)
            throw new InvalidDataException("Brak geometrii do eksportu SHP (punkty/linie/poligony).");

        // Gdy jest tylko jeden typ — skopiuj też pod oryginalną nazwą dla wygody UI.
        if (written.Count == 1)
        {
            string primary = Path.Combine(dir, baseName + ".shp");
            string source = written[0];
            if (!primary.Equals(source, StringComparison.OrdinalIgnoreCase))
                CopyShapefileSidecars(source, primary);
            if (!written.Contains(primary, StringComparer.OrdinalIgnoreCase))
                written.Insert(0, primary);
        }

        return written;
    }

    private static string WriteShapefileLayer(
        Driver driver,
        string dir,
        string layerBaseName,
        wkbGeometryType geomType,
        int epsg,
        List<(Geometry Geom, string Kind, string Name, string Layer)> features)
    {
        string shpPath = Path.Combine(dir, layerBaseName + ".shp");
        if (File.Exists(shpPath))
            driver.DeleteDataSource(shpPath);

        using DataSource ds = driver.CreateDataSource(shpPath, null)
            ?? throw new InvalidOperationException("Nie utworzono DataSource SHP.");
        using SpatialReference srs = new("");
        srs.ImportFromEPSG(epsg);
        using Layer layer = ds.CreateLayer(layerBaseName, srs, geomType, null)
            ?? throw new InvalidOperationException("Nie utworzono warstwy SHP.");

        FieldDefn kindField = new("kind", FieldType.OFTString);
        kindField.SetWidth(32);
        layer.CreateField(kindField, 1);
        FieldDefn nameField = new("name", FieldType.OFTString);
        nameField.SetWidth(64);
        layer.CreateField(nameField, 1);
        FieldDefn layerField = new("layer", FieldType.OFTString);
        layerField.SetWidth(64);
        layer.CreateField(layerField, 1);

        foreach (var (geom, kind, name, layerName) in features)
        {
            using Feature feature = new(layer.GetLayerDefn());
            feature.SetGeometry(geom);
            feature.SetField("kind", kind);
            feature.SetField("name", name);
            feature.SetField("layer", layerName);
            layer.CreateFeature(feature);
        }

        ds.FlushCache();
        return shpPath;
    }

    private static void CopyShapefileSidecars(string sourceShp, string targetShp)
    {
        string srcBase = Path.Combine(
            Path.GetDirectoryName(sourceShp) ?? ".",
            Path.GetFileNameWithoutExtension(sourceShp));
        string dstBase = Path.Combine(
            Path.GetDirectoryName(targetShp) ?? ".",
            Path.GetFileNameWithoutExtension(targetShp));
        foreach (string ext in new[] { ".shp", ".shx", ".dbf", ".prj", ".cpg" })
        {
            string src = srcBase + ext;
            if (File.Exists(src))
                File.Copy(src, dstBase + ext, overwrite: true);
        }
    }

    private static (List<DrawingEntity>, List<DrawingParcel>, List<string>) ImportGeoJson(
        string path, IReadOnlyList<DrawingLayerMapping>? mappings)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var entities = new List<DrawingEntity>();
        var parcels = new List<DrawingParcel>();
        var layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, DrawingLayerMapping>? map = mappings?
            .Where(m => m.Import)
            .ToDictionary(m => m.SourceLayer, StringComparer.OrdinalIgnoreCase);

        if (!doc.RootElement.TryGetProperty("features", out JsonElement features))
            throw new InvalidDataException("GeoJSON nie zawiera features.");

        foreach (JsonElement feature in features.EnumerateArray())
        {
            string sourceLayer = "GeoJSON";
            string? kind = null;
            string? number = null;
            string? text = null;
            if (feature.TryGetProperty("properties", out JsonElement props) &&
                props.ValueKind == JsonValueKind.Object)
            {
                if (props.TryGetProperty("layer", out JsonElement layerEl))
                    sourceLayer = layerEl.GetString() ?? sourceLayer;
                if (props.TryGetProperty("kind", out JsonElement kindEl))
                    kind = kindEl.GetString();
                if (props.TryGetProperty("number", out JsonElement numEl))
                    number = numEl.GetString();
                if (props.TryGetProperty("text", out JsonElement textEl))
                    text = textEl.GetString();
                if (props.TryGetProperty("name", out JsonElement nameEl) && string.IsNullOrWhiteSpace(number))
                    number = nameEl.GetString();
            }

            layers.Add(sourceLayer);
            if (map is not null && (!map.TryGetValue(sourceLayer, out DrawingLayerMapping? mapping) || !mapping.Import))
                continue;
            string target = map is not null && map.TryGetValue(sourceLayer, out DrawingLayerMapping? m)
                ? m.TargetLayerId
                : sourceLayer;

            if (!feature.TryGetProperty("geometry", out JsonElement geometry) ||
                geometry.ValueKind == JsonValueKind.Null)
                continue;

            string gtype = geometry.GetProperty("type").GetString() ?? "";
            JsonElement coords = geometry.GetProperty("coordinates");
            if (string.Equals(kind, "Parcel", StringComparison.OrdinalIgnoreCase) ||
                gtype.Equals("Polygon", StringComparison.OrdinalIgnoreCase))
            {
                var verts = ReadPolygon(coords);
                if (verts.Count >= 3)
                {
                    parcels.Add(new DrawingParcel
                    {
                        LayerId = target,
                        Number = number ?? "",
                        Vertices = verts
                    });
                }

                continue;
            }

            DrawingEntity? entity = gtype switch
            {
                "Point" => new DrawingEntity
                {
                    LayerId = target,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [ReadCoord(coords)],
                    Text = text
                },
                "LineString" => new DrawingEntity
                {
                    LayerId = target,
                    Kind = DrawingEntityKind.Polyline,
                    Vertices = ReadLine(coords)
                },
                "Polygon" => new DrawingEntity
                {
                    LayerId = target,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = ReadPolygon(coords)
                },
                _ => null
            };
            if (entity is not null)
            {
                entity.Attributes["sourceLayer"] = sourceLayer;
                entities.Add(entity);
            }
        }

        return (entities, parcels, layers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static (List<DrawingEntity>, List<DrawingParcel>, List<string>) ImportOgr(
        string path, IReadOnlyList<DrawingLayerMapping>? mappings)
    {
        Platform.GdalRuntime.Ensure();
        using DataSource? ds = Ogr.Open(path, 0);
        if (ds is null)
            throw new InvalidDataException($"Nie można otworzyć pliku wektorowego: {path}");

        var entities = new List<DrawingEntity>();
        var parcels = new List<DrawingParcel>();
        var layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, DrawingLayerMapping>? map = mappings?
            .Where(m => m.Import)
            .ToDictionary(m => m.SourceLayer, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < ds.GetLayerCount(); i++)
        {
            Layer? layer = ds.GetLayerByIndex(i);
            if (layer is null) continue;
            string sourceLayer = layer.GetName();
            layers.Add(sourceLayer);
            if (map is not null && (!map.TryGetValue(sourceLayer, out DrawingLayerMapping? mapping) || !mapping.Import))
                continue;
            string target = map is not null && map.TryGetValue(sourceLayer, out DrawingLayerMapping? m)
                ? m.TargetLayerId
                : sourceLayer;

            layer.ResetReading();
            Feature? feature;
            while ((feature = layer.GetNextFeature()) is not null)
            {
                using (feature)
                {
                    Geometry? geom = feature.GetGeometryRef();
                    if (geom is null) continue;
                    string? name = null;
                    try
                    {
                        int idx = feature.GetFieldIndex("name");
                        if (idx < 0) idx = feature.GetFieldIndex("NUMBER");
                        if (idx < 0) idx = feature.GetFieldIndex("nr");
                        if (idx >= 0) name = feature.GetFieldAsString(idx);
                    }
                    catch
                    {
                        // ignore
                    }

                    wkbGeometryType type = wkbFlatten(geom.GetGeometryType());
                    if (type == wkbGeometryType.wkbPoint)
                    {
                        double x = geom.GetX(0);
                        double y = geom.GetY(0);
                        entities.Add(new DrawingEntity
                        {
                            LayerId = target,
                            Kind = DrawingEntityKind.Point,
                            Vertices = [new MapVertex(x, y)],
                            Text = name,
                            Attributes = { ["sourceLayer"] = sourceLayer }
                        });
                    }
                    else if (type == wkbGeometryType.wkbLineString)
                    {
                        var verts = new List<MapVertex>();
                        for (int p = 0; p < geom.GetPointCount(); p++)
                            verts.Add(new MapVertex(geom.GetX(p), geom.GetY(p)));

                        entities.Add(new DrawingEntity
                        {
                            LayerId = target,
                            Kind = DrawingEntityKind.Polyline,
                            Vertices = verts,
                            Attributes = { ["sourceLayer"] = sourceLayer }
                        });
                    }
                    else if (type == wkbGeometryType.wkbPolygon)
                    {
                        Geometry? ring = geom.GetGeometryCount() > 0 ? geom.GetGeometryRef(0) : geom;
                        var verts = new List<MapVertex>();
                        if (ring is not null)
                        {
                            int count = ring.GetPointCount();
                            for (int p = 0; p < count; p++)
                                verts.Add(new MapVertex(ring.GetX(p), ring.GetY(p)));

                            if (verts.Count > 1 &&
                                DrawingGeometry.Distance(verts[0], verts[^1]) < 1e-6)
                                verts.RemoveAt(verts.Count - 1);
                        }

                        if (verts.Count >= 3)
                        {
                            parcels.Add(new DrawingParcel
                            {
                                LayerId = target,
                                Number = name ?? "",
                                Vertices = verts
                            });
                        }
                    }
                }
            }
        }

        return (entities, parcels, layers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static object? EntityToGeoJsonGeometry(DrawingEntity entity)
    {
        // GeoJSON: [lon/easting, lat/northing] = [Y, X] for PL projected if we treat Y as easting
        // Keep consistent with ExportShapefile which uses AddPoint_2D(v.Y, v.X) for parcels...
        // For survey consistency with PointExportService: store [X, Y] as [x,y] in GeoJSON coordinates.
        return entity.Kind switch
        {
            DrawingEntityKind.Point when entity.Vertices.Count >= 1 => new Dictionary<string, object?>
            {
                ["type"] = "Point",
                ["coordinates"] = new[] { entity.Vertices[0].X, entity.Vertices[0].Y }
            },
            DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension
                when entity.Vertices.Count >= 2 => new Dictionary<string, object?>
            {
                ["type"] = "LineString",
                ["coordinates"] = entity.Vertices.Select(v => new[] { v.X, v.Y }).ToArray()
            },
            DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle when entity.Vertices.Count >= 3 =>
                MakePolygon(entity.Vertices),
            DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double r =>
                MakeCirclePolygon(entity.Vertices[0], r),
            _ => null
        };
    }

    private static Dictionary<string, object?> MakePolygon(IReadOnlyList<MapVertex> verts)
    {
        var ring = verts.Select(v => new[] { v.X, v.Y }).ToList();
        ring.Add([verts[0].X, verts[0].Y]);
        return new Dictionary<string, object?>
        {
            ["type"] = "Polygon",
            ["coordinates"] = new[] { ring }
        };
    }

    private static Dictionary<string, object?> MakeCirclePolygon(MapVertex c, double r)
    {
        var ring = new List<double[]>();
        for (int i = 0; i <= 64; i++)
        {
            double a = i / 64.0 * Math.PI * 2;
            ring.Add([c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)]);
        }

        return new Dictionary<string, object?>
        {
            ["type"] = "Polygon",
            ["coordinates"] = new[] { ring }
        };
    }

    private static Geometry? EntityToOgr(DrawingEntity entity)
    {
        switch (entity.Kind)
        {
            case DrawingEntityKind.Point when entity.Vertices.Count >= 1:
            {
                var g = new Geometry(wkbGeometryType.wkbPoint);
                g.AddPoint_2D(entity.Vertices[0].X, entity.Vertices[0].Y);
                return g;
            }
            case DrawingEntityKind.Line:
            case DrawingEntityKind.Polyline:
            case DrawingEntityKind.Dimension when entity.Vertices.Count >= 2:
            {
                var g = new Geometry(wkbGeometryType.wkbLineString);
                foreach (MapVertex v in entity.Vertices)
                    g.AddPoint_2D(v.X, v.Y);
                return g;
            }
            case DrawingEntityKind.Polygon:
            case DrawingEntityKind.Rectangle when entity.Vertices.Count >= 3:
            {
                var ring = new Geometry(wkbGeometryType.wkbLinearRing);
                foreach (MapVertex v in entity.Vertices)
                    ring.AddPoint_2D(v.X, v.Y);
                ring.AddPoint_2D(entity.Vertices[0].X, entity.Vertices[0].Y);
                var g = new Geometry(wkbGeometryType.wkbPolygon);
                g.AddGeometry(ring);
                return g;
            }
            case DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double radius:
            {
                var ring = new Geometry(wkbGeometryType.wkbLinearRing);
                MapVertex c = entity.Vertices[0];
                const int segments = 32;
                for (int i = 0; i <= segments; i++)
                {
                    double a = 2 * Math.PI * i / segments;
                    ring.AddPoint_2D(c.X + radius * Math.Cos(a), c.Y + radius * Math.Sin(a));
                }
                var g = new Geometry(wkbGeometryType.wkbPolygon);
                g.AddGeometry(ring);
                return g;
            }
            case DrawingEntityKind.Arc when entity.Vertices.Count >= 1 && entity.Radius is double arcR:
            {
                var g = new Geometry(wkbGeometryType.wkbLineString);
                MapVertex c = entity.Vertices[0];
                double start = (entity.StartAngleDeg ?? 0) * Math.PI / 180.0;
                double end = (entity.EndAngleDeg ?? 90) * Math.PI / 180.0;
                if (end < start) end += 2 * Math.PI;
                const int segments = 24;
                for (int i = 0; i <= segments; i++)
                {
                    double a = start + (end - start) * i / segments;
                    g.AddPoint_2D(c.X + arcR * Math.Cos(a), c.Y + arcR * Math.Sin(a));
                }
                return g;
            }
            default:
                return null;
        }
    }

    private static MapVertex ReadCoord(JsonElement coords)
    {
        double x = coords[0].GetDouble();
        double y = coords[1].GetDouble();
        return new MapVertex(x, y);
    }

    private static List<MapVertex> ReadLine(JsonElement coords) =>
        coords.EnumerateArray().Select(ReadCoord).ToList();

    private static List<MapVertex> ReadPolygon(JsonElement coords)
    {
        JsonElement ring = coords[0];
        var verts = ring.EnumerateArray().Select(ReadCoord).ToList();
        if (verts.Count > 1 && DrawingGeometry.Distance(verts[0], verts[^1]) < 1e-6)
            verts.RemoveAt(verts.Count - 1);
        return verts;
    }

    private static int ParseEpsg(string crsCode)
    {
        if (crsCode.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(crsCode[5..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int epsg))
            return epsg;
        return 2180;
    }

    private static wkbGeometryType wkbFlatten(wkbGeometryType type) =>
        (wkbGeometryType)((int)type & 0xFF);
}
