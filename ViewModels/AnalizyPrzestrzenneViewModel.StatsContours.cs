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

    private HeightGrid? _lastDem;

    public void RunBuildDem()
    {
        try
        {
            _lastDem = DemHeightService.BuildIdwGrid(ProjectPoints.ToList());
            var rows = new List<AnalysisResultRow>();
            rows.AddRange(DemHeightService.GridSummary(_lastDem));
            rows.AddRange(DemHeightService.SlopeAspectSummary(_lastDem));
            rows.AddRange(DemHeightService.SamplePointsOnGrid(_lastDem, ProjectPoints.ToList()));

            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText =
                $"DEM IDW: {_lastDem.Columns}×{_lastDem.Rows}, cell={_lastDem.CellSize:F2} m, H {_lastDem.MinH:F2}…{_lastDem.MaxH:F2}.";
            StatusMessage = SummaryText;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"DEM: {ex.Message}";
        }
    }

    public void RunZonalStatistics()
    {
        try
        {
            if (InputLayer is null)
            {
                StatusMessage = "Wybierz warstwę stref (poligony / działki).";
                return;
            }

            HeightGrid? dem = _lastDem;
            if (dem is null && ProjectPoints.Count >= 3)
                dem = DemHeightService.BuildIdwGrid(ProjectPoints.ToList());

            var rows = ZonalStatisticsService.ComputeForZones(
                Document, InputLayer.Id, dem, ProjectPoints.ToList());

            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in rows)
            {
                if (!string.IsNullOrEmpty(row.ParcelId)) HighlightedParcelIds.Add(row.ParcelId);
                if (!string.IsNullOrEmpty(row.EntityId)) HighlightedEntityIds.Add(row.EntityId);
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = $"Zonal statistics: {rows.Count} stref (warstwa „{InputLayer.Name}”).";
            StatusMessage = SummaryText;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Zonal: {ex.Message}";
        }
    }
}

