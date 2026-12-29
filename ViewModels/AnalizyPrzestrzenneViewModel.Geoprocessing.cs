using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    public ObservableCollection<AnalysisLayerOption> LayerOptions { get; } = new();

    private AnalysisLayerOption? _inputLayer;
    public AnalysisLayerOption? InputLayer
    {
        get => _inputLayer;
        set => SetProperty(ref _inputLayer, value);
    }

    private AnalysisLayerOption? _overlayLayer;
    public AnalysisLayerOption? OverlayLayer
    {
        get => _overlayLayer;
        set => SetProperty(ref _overlayLayer, value);
    }

    private double _bufferDistanceMeters = 5;
    public double BufferDistanceMeters
    {
        get => _bufferDistanceMeters;
        set => SetProperty(ref _bufferDistanceMeters, Math.Max(0.001, value));
    }

    /// <summary>0=dwustronny, 1=lewa, 2=prawa (linie); P/A zawsze dwustronny.</summary>
    private int _bufferSideIndex;
    public int BufferSideIndex
    {
        get => _bufferSideIndex;
        set => SetProperty(ref _bufferSideIndex, Math.Clamp(value, 0, 2));
    }

    public SpatialBufferService.BufferSide CurrentBufferSide => BufferSideIndex switch
    {
        1 => SpatialBufferService.BufferSide.Left,
        2 => SpatialBufferService.BufferSide.Right,
        _ => SpatialBufferService.BufferSide.Both
    };

    private string _geoprocessingLayerName = "Bufor";
    public string GeoprocessingLayerName
    {
        get => _geoprocessingLayerName;
        set => SetProperty(ref _geoprocessingLayerName, value);
    }

    private List<DrawingEntity> _lastGeoprocessingEntities = [];

    public void RebuildLayerOptions()
    {
        string? keepIn = InputLayer?.Id;
        string? keepOv = OverlayLayer?.Id;
        LayerOptions.Clear();

        foreach (DrawingLayer layer in Document.Layers.OrderBy(l => l.DrawOrder))
        {
            int count = layer.IsProjectPointsLayer
                ? ProjectPoints.Count
                : Document.Entities.Count(e => e.LayerId == layer.Id) +
                  Document.Parcels.Count(p => p.LayerId == layer.Id);

            LayerOptions.Add(new AnalysisLayerOption
            {
                Id = layer.Id,
                Name = layer.Name,
                FeatureCount = count
            });
        }

        InputLayer = LayerOptions.FirstOrDefault(l => l.Id == keepIn)
                     ?? LayerOptions.FirstOrDefault(l => l.FeatureCount > 0)
                     ?? LayerOptions.FirstOrDefault();
        OverlayLayer = LayerOptions.FirstOrDefault(l => l.Id == keepOv && l.Id != InputLayer?.Id)
                       ?? LayerOptions.FirstOrDefault(l => l.Id != InputLayer?.Id);
        RefreshDisplayLists();
    }

    public void RunBuffer() => RunGeoprocessing(GeoprocessingOp.Buffer);

    public void RunIntersection() => RunGeoprocessing(GeoprocessingOp.Intersection);

    public void RunClip() => RunGeoprocessing(GeoprocessingOp.Clip);

    public void RunUnion() => RunGeoprocessing(GeoprocessingOp.Union);

    public void RunDifference() => RunGeoprocessing(GeoprocessingOp.Difference);

    private void RunGeoprocessing(GeoprocessingOp op)
    {
        try
        {
            if (InputLayer is null)
            {
                StatusMessage = "Wybierz warstwę wejściową (geoprocessing).";
                return;
            }

            if (op != GeoprocessingOp.Buffer && OverlayLayer is null)
            {
                StatusMessage = "Wybierz warstwę overlay / clip.";
                return;
            }

            if (op != GeoprocessingOp.Buffer &&
                OverlayLayer is not null &&
                OverlayLayer.Id == InputLayer.Id)
            {
                StatusMessage = "Warstwa wejściowa i overlay muszą być różne.";
                return;
            }

            string preferred = string.IsNullOrWhiteSpace(GeoprocessingLayerName)
                ? AnalysisResultStore.DefaultLayerName(op)
                : GeoprocessingLayerName;
            DrawingLayer resultLayer = AnalysisResultStore.EnsureResultLayer(Document, preferred, op);
            GeoprocessingLayerName = resultLayer.Name;

            IReadOnlyList<SurveyPoint> points = ProjectPoints.ToList();
            IReadOnlyList<DrawingEntity> entities;
            IReadOnlyList<AnalysisResultRow> rows;
            string summary;

            switch (op)
            {
                case GeoprocessingOp.Buffer:
                {
                    var r = SpatialBufferService.BufferLayer(
                        Document, InputLayer.Id, BufferDistanceMeters, resultLayer.Id, points,
                        side: CurrentBufferSide);
                    entities = r.Entities; rows = r.Rows; summary = r.Summary;
                    break;
                }
                case GeoprocessingOp.Intersection:
                {
                    var r = SpatialOverlayService.Intersect(
                        Document, InputLayer.Id, OverlayLayer!.Id, resultLayer.Id, points);
                    entities = r.Entities; rows = r.Rows; summary = r.Summary;
                    break;
                }
                case GeoprocessingOp.Clip:
                {
                    var r = SpatialOverlayService.Clip(
                        Document, InputLayer.Id, OverlayLayer!.Id, resultLayer.Id, points);
                    entities = r.Entities; rows = r.Rows; summary = r.Summary;
                    break;
                }
                case GeoprocessingOp.Union:
                {
                    var r = SpatialOverlayService.Union(
                        Document, InputLayer.Id, OverlayLayer!.Id, resultLayer.Id, points);
                    entities = r.Entities; rows = r.Rows; summary = r.Summary;
                    break;
                }
                case GeoprocessingOp.Difference:
                {
                    var r = SpatialOverlayService.Difference(
                        Document, InputLayer.Id, OverlayLayer!.Id, resultLayer.Id, points);
                    entities = r.Entities; rows = r.Rows; summary = r.Summary;
                    break;
                }
                default:
                    StatusMessage = "Nieznana operacja geoprocessingu.";
                    return;
            }

            AnalysisResultStore.ReplaceLayerEntities(Document, resultLayer.Id, entities);
            _lastGeoprocessingEntities = entities.ToList();

            ClearHighlights();
            foreach (DrawingEntity e in entities)
                HighlightedEntityIds.Add(e.Id);

            Results.Clear();
            foreach (AnalysisResultRow row in rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = summary;
            StatusMessage = summary;
            SelectedResult = Results.FirstOrDefault();
            RebuildLayerOptions();
            FitToGeoprocessingResult(resultLayer.Id);
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Geoprocessing: {ex.Message}";
        }
    }

    /// <summary>Zapisuje wynik ostatniego geoprocessingu jako warstwę w drawing.json projektu.</summary>
    public void SaveGeoprocessingLayerToDrawing()
    {
        if (_lastGeoprocessingEntities.Count == 0)
        {
            // Fallback: istniejący zapis wyróżnień z 0.2.0
            SaveResultLayerToDrawing();
            return;
        }

        if (string.IsNullOrWhiteSpace(_projectPath) || !System.IO.File.Exists(_projectPath))
        {
            StatusMessage = "Brak projektu — nie można zapisać warstwy wynikowej.";
            return;
        }

        try
        {
            AnalysisResultStore.SaveDocument(_projectPath, Document);
            StatusMessage =
                $"Zapisano warstwę geoprocessingu: {_lastGeoprocessingEntities.Count} obiekt(ów) → {System.IO.Path.GetFileName(_projectPath)}.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Zapis warstwy: {ex.Message}";
        }
    }

    private void FitToGeoprocessingResult(string layerId)
    {
        var verts = Document.Entities.Where(e => e.LayerId == layerId).SelectMany(e => e.Vertices).ToList();
        if (DrawingGeometry.TryGetExtent(verts, out double minX, out double minY, out double maxX, out double maxY))
            Viewport.FitToExtent(minX, minY, maxX, maxY);
        else
            FitToContent();
        UpdateScaleText();
    }
}
