using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Models.Drawing;

public sealed class DrawingDocument
{
    public string CrsCode { get; set; } = "EPSG:2180";
    public bool ShowAxes { get; set; } = true;
    public bool ShowGrid { get; set; } = true;
    public double GridSpacingMeters { get; set; } = 50;
    public bool PreviewPointsOnly { get; set; }
    public double SnapTolerancePixels { get; set; } = 12;
    public SnapModeFlags SnapModes { get; set; } = SnapModeFlags.All;
    public string ActiveLayerId { get; set; } = "";
    public DrawingWmsSettings Wms { get; set; } = new();
    public DrawingRasterUnderlay Raster { get; set; } = new();
    public List<DrawingLayer> Layers { get; set; } = [];
    public List<DrawingEntity> Entities { get; set; } = [];
    public List<DrawingParcel> Parcels { get; set; } = [];
    /// <summary>
    /// Obiekty GML usunięte lokalnie (operacja D) — ukryte na mapie, eksportowane w GML różnicowym.
    /// </summary>
    public List<DrawingEntity> DeletedGmlEntities { get; set; } = [];
    /// <summary>Znacznik czasu bazowego dla eksportu różnicowego („od daty modyfikacji”).</summary>
    public string? GmlDiffBaselineUtc { get; set; }
    public double? SavedCenterX { get; set; }
    public double? SavedCenterY { get; set; }
    public double? SavedMetersPerPixel { get; set; }

    public static DrawingDocument CreateDefault()
    {
        var projectPoints = new DrawingLayer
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
        };
        var sketch = new DrawingLayer
        {
            Name = "Szkic",
            GeometryKind = DrawingGeometryKind.Mixed,
            DrawOrder = 15,
            GmlDatabase = GmlDatabaseKind.Custom,
            AllowsFreeGeometry = true,
            GroupId = "szkic",
            GroupName = "Warstwy własne",
            Style = new DrawingStyle { StrokeColor = "#B0BEC5", StrokeWidth = 1.2 }
        };
        var bdot = new DrawingLayer
        {
            Name = "BDOT",
            GeometryKind = DrawingGeometryKind.Mixed,
            DrawOrder = 12,
            GmlDatabase = GmlDatabaseKind.Bdot,
            IsSystem = true,
            GroupId = "gml",
            GroupName = "Bazy GML",
            Style = new DrawingStyle { StrokeColor = "#66BB6A", StrokeWidth = 1.5, FillColor = "#3366BB6A", FillEnabled = true }
        };
        var gesut = new DrawingLayer
        {
            Name = "GESUT",
            GeometryKind = DrawingGeometryKind.Mixed,
            DrawOrder = 11,
            GmlDatabase = GmlDatabaseKind.Gesut,
            IsSystem = true,
            GroupId = "gml",
            GroupName = "Bazy GML",
            Style = new DrawingStyle { StrokeColor = "#42A5F5", StrokeWidth = 1.8 }
        };
        var egib = new DrawingLayer
        {
            Name = "EGiB",
            GeometryKind = DrawingGeometryKind.Mixed,
            DrawOrder = 10,
            GmlDatabase = GmlDatabaseKind.Egib,
            IsSystem = true,
            GroupId = "gml",
            GroupName = "Bazy GML",
            Style = new DrawingStyle
            {
                StrokeColor = "#FFA726",
                StrokeWidth = 1.5,
                FillColor = "#33FFA726",
                FillEnabled = true
            }
        };
        var parcels = new DrawingLayer
        {
            Name = "Działki",
            GeometryKind = DrawingGeometryKind.Area,
            DrawOrder = 8,
            GmlDatabase = GmlDatabaseKind.Dzialki,
            IsSystem = true,
            GroupId = "gml",
            GroupName = "Bazy GML",
            Style = new DrawingStyle
            {
                StrokeColor = "#EF5350",
                FillColor = "#22EF5350",
                FillEnabled = true,
                StrokeWidth = 2
            }
        };
        var texts = new DrawingLayer
        {
            Name = "Teksty",
            GeometryKind = DrawingGeometryKind.Mixed,
            DrawOrder = 20,
            GmlDatabase = GmlDatabaseKind.Custom,
            AllowsFreeGeometry = true,
            GroupId = "szkic",
            GroupName = "Warstwy własne",
            Style = new DrawingStyle { StrokeColor = "#ECEFF1", TextHeight = 2.5 }
        };
        var symbols = new DrawingLayer
        {
            Name = "Symbole",
            GeometryKind = DrawingGeometryKind.Point,
            DrawOrder = 25,
            GmlDatabase = GmlDatabaseKind.Custom,
            AllowsFreeGeometry = true,
            GroupId = "szkic",
            GroupName = "Warstwy własne",
            Style = new DrawingStyle { StrokeColor = "#CE93D8", Symbol = "NorthArrow", SymbolSize = 10 }
        };

        return new DrawingDocument
        {
            Layers = [projectPoints, sketch, bdot, gesut, egib, parcels, texts, symbols],
            ActiveLayerId = sketch.Id
        };
    }

    public DrawingDocument Clone() => new()
    {
        CrsCode = CrsCode,
        ShowAxes = ShowAxes,
        ShowGrid = ShowGrid,
        GridSpacingMeters = GridSpacingMeters,
        PreviewPointsOnly = PreviewPointsOnly,
        SnapTolerancePixels = SnapTolerancePixels,
        SnapModes = SnapModes,
        ActiveLayerId = ActiveLayerId,
        Wms = Wms.Clone(),
        Raster = Raster.Clone(),
        Layers = Layers.Select(l => l.Clone()).ToList(),
        Entities = Entities.Select(e => e.Clone()).ToList(),
        Parcels = Parcels.Select(p => p.Clone()).ToList(),
        DeletedGmlEntities = DeletedGmlEntities.Select(e => e.Clone()).ToList(),
        GmlDiffBaselineUtc = GmlDiffBaselineUtc,
        SavedCenterX = SavedCenterX,
        SavedCenterY = SavedCenterY,
        SavedMetersPerPixel = SavedMetersPerPixel
    };

    public DrawingLayer? FindLayer(string id) =>
        Layers.FirstOrDefault(l => l.Id == id);

    public DrawingLayer? ActiveLayer() =>
        FindLayer(ActiveLayerId) ?? Layers.FirstOrDefault(l => !l.IsProjectPointsLayer);

    public DrawingLayer? FindGmlLayer(GmlDatabaseKind kind) =>
        Layers.FirstOrDefault(l => l.GmlDatabase == kind);
}
