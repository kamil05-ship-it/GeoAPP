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
        var lines = new DrawingLayer
        {
            Name = "Linie",
            GeometryKind = DrawingGeometryKind.Line,
            DrawOrder = 10,
            Style = new DrawingStyle { StrokeColor = "#4FC3F7", StrokeWidth = 1.5 }
        };
        var areas = new DrawingLayer
        {
            Name = "Powierzchnie",
            GeometryKind = DrawingGeometryKind.Area,
            DrawOrder = 5,
            Style = new DrawingStyle
            {
                StrokeColor = "#81C784",
                FillColor = "#3381C784",
                FillEnabled = true,
                StrokeWidth = 1.5
            }
        };
        var parcels = new DrawingLayer
        {
            Name = "Działki",
            GeometryKind = DrawingGeometryKind.Area,
            DrawOrder = 8,
            GroupId = "ewidencja",
            GroupName = "Ewidencja",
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
            Style = new DrawingStyle { StrokeColor = "#ECEFF1", TextHeight = 2.5 }
        };

        return new DrawingDocument
        {
            Layers = [projectPoints, lines, areas, parcels, texts],
            ActiveLayerId = lines.Id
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
        SavedCenterX = SavedCenterX,
        SavedCenterY = SavedCenterY,
        SavedMetersPerPixel = SavedMetersPerPixel
    };

    public DrawingLayer? FindLayer(string id) =>
        Layers.FirstOrDefault(l => l.Id == id);

    public DrawingLayer? ActiveLayer() =>
        FindLayer(ActiveLayerId) ?? Layers.FirstOrDefault(l => !l.IsProjectPointsLayer);
}
