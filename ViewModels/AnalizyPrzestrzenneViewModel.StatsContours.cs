using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private double _contourIntervalMeters = 1.0;
    public double ContourIntervalMeters
    {
        get => _contourIntervalMeters;
        set => SetProperty(ref _contourIntervalMeters, Math.Max(0.001, value));
    }

    public void RunLayerStatistics()
    {
        try
        {
            if (InputLayer is null)
            {
                StatusMessage = "Wybierz warstwę do statystyk.";
                return;
            }

            var rows = LayerStatisticsService.ComputeLayerStats(Document, InputLayer.Id, ProjectPoints.ToList());
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = $"Statystyki warstwy „{InputLayer.Name}”: {rows.Count} wskaźników.";
            StatusMessage = SummaryText;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Statystyki: {ex.Message}";
        }
    }

    public void RunAllLayerStatistics()
    {
        try
        {
            var rows = LayerStatisticsService.ComputeAllLayers(Document, ProjectPoints.ToList());
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = $"Statystyki wszystkich warstw: {rows.Count} wskaźników.";
            StatusMessage = SummaryText;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Statystyki: {ex.Message}";
        }
    }

    public void RunContours()
    {
        try
        {
            DrawingLayer resultLayer = AnalysisResultStore.EnsureResultLayer(
                Document, "Warstwice", GeoprocessingOp.Buffer);
            // reuse store with custom name/style — set teal-ish already via Buffer style; rename
            resultLayer.Name = "Warstwice";
            resultLayer.Style = new DrawingStyle
            {
                StrokeColor = "#4DB6AC",
                StrokeWidth = 1.6,
                FillEnabled = false
            };

            var result = ContourService.GenerateFromProjectPoints(
                ProjectPoints.ToList(), resultLayer.Id, ContourIntervalMeters);

            AnalysisResultStore.ReplaceLayerEntities(Document, resultLayer.Id, result.Polylines);
            _lastGeoprocessingEntities = result.Polylines.ToList();

            ClearHighlights();
            foreach (DrawingEntity e in result.Polylines)
                HighlightedEntityIds.Add(e.Id);

            Results.Clear();
            foreach (AnalysisResultRow row in result.Rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = result.Summary;
            StatusMessage = result.Summary;
            SelectedResult = Results.FirstOrDefault();
            RebuildLayerOptions();
            FitToGeoprocessingResult(resultLayer.Id);
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Warstwice: {ex.Message}";
        }
    }
}
