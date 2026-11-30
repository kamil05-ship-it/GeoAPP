using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Exchange;

/// <summary>CityJSON lite LOD0-1: footprint + wysokość budynków.</summary>
public static class CityJsonLiteExchange
{
    public sealed class ImportResult
    {
        public List<DrawingEntity> Buildings { get; init; } = [];
        public ExchangeLossReport Loss { get; init; } = new();
        public string VerticesNote { get; set; } = "";
    }

    public static ImportResult Import(string filePath)
    {
        var loss = new ExchangeLossReport();
        var result = new ImportResult { Loss = loss };
        string json = File.ReadAllText(filePath);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        List<(double X, double Y, double Z)>? vertices = null;
        if (root.TryGetProperty("vertices", out JsonElement vertsArr))
        {
            vertices = [];
            foreach (JsonElement v in vertsArr.EnumerateArray())
            {
                if (v.GetArrayLength() >= 2)
                {
                    double x = v[0].GetDouble();
                    double y = v[1].GetDouble();
                    double z = v.GetArrayLength() > 2 ? v[2].GetDouble() : 0;
                    vertices.Add((x, y, z));
                }
            }
            result.VerticesNote = $"{vertices.Count} wierzchołków CityJSON";
        }

        if (!root.TryGetProperty("CityObjects", out JsonElement cityObjects))
        {
            loss.Warnings.Add("Brak CityObjects");
            return result;
        }

        foreach (JsonProperty prop in cityObjects.EnumerateObject())
        {
            JsonElement obj = prop.Value;
            string type = obj.TryGetProperty("type", out JsonElement t) ? t.GetString() ?? "Building" : "Building";
            if (!type.Contains("Building", StringComparison.OrdinalIgnoreCase))
            {
                loss.AddSkipped($"CityObject {prop.Name}: typ {type}");
                continue;
            }

            double height = 0;
            if (obj.TryGetProperty("attributes", out JsonElement attrs) &&
                attrs.TryGetProperty("height", out JsonElement hEl))
                height = hEl.TryGetDouble(out double hv) ? hv : 0;

            if (!obj.TryGetProperty("geometry", out JsonElement geoms)) continue;
            foreach (JsonElement geom in geoms.EnumerateArray())
            {
                string lod = geom.TryGetProperty("lod", out JsonElement lodEl) ? lodEl.GetString() ?? "0" : "0";
                if (!geom.TryGetProperty("boundaries", out JsonElement bounds)) continue;
                foreach (JsonElement ring in bounds.EnumerateArray())
                {
                    var footprint = ExtractRing(ring, vertices);
                    if (footprint.Count < 3)
                    {
                        loss.AddSkipped($"Building {prop.Name}: ring LOD{lod}");
                        continue;
                    }
                    var entity = new DrawingEntity
                    {
                        Kind = DrawingEntityKind.Polygon,
                        Text = prop.Name,
                        Vertices = footprint,
                        ObjectCode = "CITYJSON_BUILDING"
                    };
                    entity.Attributes["LOD"] = lod;
                    entity.Attributes["Height"] = height.ToString(CultureInfo.InvariantCulture);
                    result.Buildings.Add(entity);
                    loss.EntitiesImported++;
                }
            }
        }
        return result;
    }

    public static void Export(string filePath, DrawingDocument drawing, int lod = 0)
    {
        var vertices = new List<double[]>();
        var cityObjects = new Dictionary<string, object>();

        foreach (DrawingEntity e in drawing.Entities.Where(x =>
                     x.Kind == DrawingEntityKind.Polygon && x.Vertices.Count >= 3))
        {
            var idxRing = new List<int>();
            foreach (MapVertex v in e.Vertices)
            {
                int idx = vertices.Count;
                vertices.Add([v.X, v.Y, 0.0]);
                idxRing.Add(idx);
            }
            cityObjects[e.Text ?? Guid.NewGuid().ToString("N")[..8]] = new
            {
                type = "Building",
                attributes = new { height = 10.0, @class = "geoapp_lod" + lod },
                geometry = new[]
                {
                    new
                    {
                        type = "Solid",
                        lod = lod.ToString(CultureInfo.InvariantCulture),
                        boundaries = new[] { new[] { idxRing.ToArray() } }
                    }
                }
            };
        }

        var doc = new Dictionary<string, object>
        {
            ["type"] = "CityJSON",
            ["version"] = "2.0",
            ["metadata"] = new { referenceSystem = drawing.CrsCode, geoapp = "0.7.0" },
            ["vertices"] = vertices,
            ["CityObjects"] = cityObjects
        };

        var opts = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(filePath, JsonSerializer.Serialize(doc, opts));
    }

    private static List<MapVertex> ExtractRing(JsonElement ring, List<(double X, double Y, double Z)>? vertices)
    {
        if (ring.ValueKind == JsonValueKind.Array && ring.GetArrayLength() > 0)
        {
            JsonElement first = ring[0];
            if (first.ValueKind == JsonValueKind.Array && first.GetArrayLength() > 0 &&
                first[0].ValueKind == JsonValueKind.Number)
                ring = first;
            else if (first.ValueKind == JsonValueKind.Array)
                ring = first;
        }
        var result = new List<MapVertex>();
        foreach (JsonElement item in ring.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && vertices is not null)
            {
                int idx = item.GetInt32();
                if (idx >= 0 && idx < vertices.Count)
                    result.Add(new MapVertex(vertices[idx].X, vertices[idx].Y));
            }
            else if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 2 &&
                     item[0].ValueKind == JsonValueKind.Number)
            {
                result.Add(new MapVertex(item[0].GetDouble(), item[1].GetDouble()));
            }
        }
        return result;
    }
}