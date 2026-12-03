using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

public static class DrawingDocumentStore
{
    public const string DrawingEntryName = "drawing.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static DrawingDocument Deserialize(byte[] content)
    {
        DrawingDocument? doc = JsonSerializer.Deserialize<DrawingDocument>(content, JsonOptions);
        if (doc is null)
            throw new InvalidDataException("drawing.json jest pusty lub nieprawidłowy.");
        EnsureDefaults(doc);
        return doc;
    }

    public static DrawingDocument Deserialize(string json) =>
        Deserialize(Encoding.UTF8.GetBytes(json));

    public static byte[] Serialize(DrawingDocument document) =>
        JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions);

    public static DrawingDocument LoadFromProject(string projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            return DrawingDocument.CreateDefault();

        return ProjectArchiveStore.ReadDrawing(projectPath);
    }

    public static void SaveToProject(string projectPath, DrawingDocument document)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
            throw new InvalidOperationException("Brak ścieżki projektu — zapisz projekt przed zapisem rysunku.");
        ProjectArchiveStore.SaveDrawing(projectPath, document);
    }

    public static void EnsureDefaults(DrawingDocument doc)
    {
        if (doc.Layers.Count == 0)
        {
            DrawingDocument fresh = DrawingDocument.CreateDefault();
            doc.Layers = fresh.Layers;
            doc.ActiveLayerId = fresh.ActiveLayerId;
        }

        if (doc.Layers.TrueForAll(l => !l.IsProjectPointsLayer))
        {
            doc.Layers.Add(new DrawingLayer
            {
                Name = "Punkty projektu",
                GeometryKind = DrawingGeometryKind.Point,
                IsProjectPointsLayer = true,
                IsSystem = true,
                DrawOrder = 1000,
                Style = new DrawingStyle
                {
                    StrokeColor = "#FFEB3B",
                    FillColor = "#AAFFEB3B",
                    FillEnabled = true,
                    Symbol = "Cross",
                    SymbolSize = 7
                }
            });
        }

        EnsureGmlLayer(doc, "BDOT", GmlDatabaseKind.Bdot, 12, "#66BB6A", fill: true);
        EnsureGmlLayer(doc, "GESUT", GmlDatabaseKind.Gesut, 11, "#42A5F5", fill: false);
        EnsureGmlLayer(doc, "EGiB", GmlDatabaseKind.Egib, 10, "#FFA726", fill: true);
        EnsureGmlLayer(doc, "Działki", GmlDatabaseKind.Dzialki, 8, "#EF5350", fill: true);
        EnsureCustomLayer(doc, "Szkic", 15, "#B0BEC5");
        EnsureCustomLayer(doc, "Symbole", 25, "#CE93D8");

        if (string.IsNullOrWhiteSpace(doc.ActiveLayerId) || doc.FindLayer(doc.ActiveLayerId) is null)
            doc.ActiveLayerId = doc.Layers.FirstNonProject()?.Id ?? doc.Layers[0].Id;

        doc.Wms ??= new DrawingWmsSettings();
        doc.Raster ??= new DrawingRasterUnderlay();
        doc.Entities ??= [];
        doc.Parcels ??= [];
        doc.DeletedGmlEntities ??= [];
    }

    private static void EnsureGmlLayer(
        DrawingDocument doc, string name, GmlDatabaseKind kind, int order, string color, bool fill)
    {
        DrawingLayer? existing = doc.Layers.FirstOrDefault(l =>
            l.GmlDatabase == kind || l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.GmlDatabase = kind;
            existing.IsSystem = true;
            existing.GroupId ??= "gml";
            existing.GroupName ??= "Bazy GML";
            return;
        }

        doc.Layers.Add(new DrawingLayer
        {
            Name = name,
            GeometryKind = kind == GmlDatabaseKind.Dzialki ? DrawingGeometryKind.Area : DrawingGeometryKind.Mixed,
            DrawOrder = order,
            GmlDatabase = kind,
            IsSystem = true,
            GroupId = "gml",
            GroupName = "Bazy GML",
            Style = new DrawingStyle
            {
                StrokeColor = color,
                StrokeWidth = 1.5,
                FillColor = "#" + "33" + color.TrimStart('#'),
                FillEnabled = fill
            }
        });
    }

    private static void EnsureCustomLayer(DrawingDocument doc, string name, int order, string color)
    {
        if (doc.Layers.Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return;
        doc.Layers.Add(new DrawingLayer
        {
            Name = name,
            GeometryKind = DrawingGeometryKind.Mixed,
            DrawOrder = order,
            GmlDatabase = GmlDatabaseKind.Custom,
            AllowsFreeGeometry = true,
            GroupId = "szkic",
            GroupName = "Warstwy własne",
            Style = new DrawingStyle { StrokeColor = color, StrokeWidth = 1.2, SymbolSize = 10 }
        });
    }

    private static DrawingLayer? FirstNonProject(this List<DrawingLayer> layers) =>
        layers.Find(l => !l.IsProjectPointsLayer);
}
