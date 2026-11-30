using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Analysis;

/// <summary>Zapis warstwy wynikowej geoprocessingu do rysunku projektu.</summary>
public static class AnalysisResultStore
{
    public const string ResultGroupId = "analizy";
    public const string ResultGroupName = "Wyniki analiz";

    public static DrawingLayer EnsureResultLayer(
        DrawingDocument document,
        string preferredName,
        GeoprocessingOp op)
    {
        DrawingDocumentStore.EnsureDefaults(document);
        string name = string.IsNullOrWhiteSpace(preferredName)
            ? DefaultLayerName(op)
            : preferredName.Trim();

        DrawingLayer? existing = document.Layers.FirstOrDefault(l =>
            l.GroupId == ResultGroupId &&
            l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            return existing;

        // Preferuj istniejącą warstwę MVP „Wyniki analiz” gdy nazwa domyślna
        if (name.Equals("Wyniki analiz", StringComparison.OrdinalIgnoreCase))
        {
            DrawingLayer? mvp = document.Layers.FirstOrDefault(l =>
                l.Name.Equals("Wyniki analiz", StringComparison.OrdinalIgnoreCase));
            if (mvp is not null)
            {
                mvp.GroupId ??= ResultGroupId;
                mvp.GroupName ??= ResultGroupName;
                return mvp;
            }
        }

        int order = document.Layers.Count == 0
            ? 50
            : document.Layers.Max(l => l.DrawOrder) + 1;

        var layer = new DrawingLayer
        {
            Name = name,
            GeometryKind = DrawingGeometryKind.Area,
            DrawOrder = order,
            GroupId = ResultGroupId,
            GroupName = ResultGroupName,
            AllowsFreeGeometry = true,
            Style = StyleFor(op)
        };
        document.Layers.Add(layer);
        return layer;
    }

    public static void ReplaceLayerEntities(
        DrawingDocument document,
        string layerId,
        IReadOnlyList<DrawingEntity> entities)
    {
        document.Entities.RemoveAll(e => e.LayerId == layerId);
        foreach (DrawingEntity e in entities)
        {
            e.LayerId = layerId;
            document.Entities.Add(e);
        }
    }

    public static void SaveDocument(string projectPath, DrawingDocument document)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
            throw new InvalidOperationException("Brak ścieżki projektu — zapisz projekt przed zapisem warstwy wynikowej.");
        DrawingDocumentStore.SaveToProject(projectPath, document);
    }

    public static string DefaultLayerName(GeoprocessingOp op) => op switch
    {
        GeoprocessingOp.Buffer => "Bufor",
        GeoprocessingOp.Intersection => "Przecięcie",
        GeoprocessingOp.Clip => "Clip",
        GeoprocessingOp.Union => "Suma",
        GeoprocessingOp.Difference => "Różnica",
        _ => "Wyniki analiz"
    };

    private static DrawingStyle StyleFor(GeoprocessingOp op) => op switch
    {
        GeoprocessingOp.Buffer => new DrawingStyle
        {
            StrokeColor = "#26A69A", StrokeWidth = 2, FillColor = "#5526A69A", FillEnabled = true
        },
        GeoprocessingOp.Intersection or GeoprocessingOp.Clip => new DrawingStyle
        {
            StrokeColor = "#FF7043", StrokeWidth = 2, FillColor = "#55FF7043", FillEnabled = true
        },
        GeoprocessingOp.Union => new DrawingStyle
        {
            StrokeColor = "#7E57C2", StrokeWidth = 2, FillColor = "#557E57C2", FillEnabled = true
        },
        GeoprocessingOp.Difference => new DrawingStyle
        {
            StrokeColor = "#EC407A", StrokeWidth = 2, FillColor = "#55EC407A", FillEnabled = true
        },
        _ => new DrawingStyle
        {
            StrokeColor = "#FF9800", StrokeWidth = 2.2, FillColor = "#55FF9800", FillEnabled = true
        }
    };
}
