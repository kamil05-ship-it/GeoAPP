using System;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private double _simplifyToleranceMeters = 0.25;
    public double SimplifyToleranceMeters
    {
        get => _simplifyToleranceMeters;
        set => SetProperty(ref _simplifyToleranceMeters, Math.Max(0, value));
    }

    public void RunTinDem()
    {
        try
        {
            _lastDem = TinInterpolationService.BuildGrid(
                ProjectPoints.ToList(), TinInterpolationService.Method.Tin);
            ShowDemRows("TIN");
        }
        catch (Exception ex)
        {
            StatusMessage = $"TIN: {ex.Message}";
        }
    }

    public void RunNaturalNeighborDem()
    {
        try
        {
            _lastDem = TinInterpolationService.BuildGrid(
                ProjectPoints.ToList(), TinInterpolationService.Method.NaturalNeighborLite);
            ShowDemRows("NN");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Natural neighbor: {ex.Message}";
        }
    }

    public void RunContoursFromDem()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            DrawingLayer resultLayer = AnalysisResultStore.EnsureResultLayer(
                Document, "Warstwice", GeoprocessingOp.Buffer);
            resultLayer.Name = "Warstwice";
            resultLayer.Style = new DrawingStyle
            {
                StrokeColor = "#4DB6AC",
                StrokeWidth = 1.6,
                FillEnabled = false
            };

            var result = ContourService.GenerateFromGrid(
                dem, resultLayer.Id, ContourIntervalMeters, SimplifyToleranceMeters > 0 ? SimplifyToleranceMeters : null);
            ApplyContourResult(resultLayer, result);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Isolines DEM: {ex.Message}";
        }
    }

    public void RunContourPolygons()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            DrawingLayer resultLayer = AnalysisResultStore.EnsureResultLayer(
                Document, "Strefy warstwic", GeoprocessingOp.Union);
            resultLayer.Name = "Strefy warstwic";
            resultLayer.Style = new DrawingStyle
            {
                StrokeColor = "#00897B",
                StrokeWidth = 1.4,
                FillColor = "#3300897B",
                FillEnabled = true
            };

            var result = ContourPolygonService.GenerateFromGrid(
                dem, resultLayer.Id, ContourIntervalMeters);
            AnalysisResultStore.ReplaceLayerEntities(Document, resultLayer.Id, result.Polygons);
            _lastGeoprocessingEntities = result.Polygons.ToList();

            ClearHighlights();
            foreach (DrawingEntity e in result.Polygons)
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
            StatusMessage = $"Contour polygons: {ex.Message}";
        }
    }

    public void RunSmoothContours()
    {
        try
        {
            if (InputLayer is null)
            {
                StatusMessage = "Wybierz warstwę warstwic / polilinii do simplify.";
                return;
            }

            var source = Document.Entities
                .Where(e => e.LayerId == InputLayer.Id &&
                            (e.Kind is DrawingEntityKind.Polyline or DrawingEntityKind.Line))
                .ToList();
            if (source.Count == 0)
            {
                StatusMessage = "Warstwa nie zawiera polilinii.";
                return;
            }

            DrawingLayer resultLayer = AnalysisResultStore.EnsureResultLayer(
                Document, "Warstwice smooth", GeoprocessingOp.Buffer);
            resultLayer.Name = "Warstwice smooth";
            var result = ContourService.SmoothPolylines(source, resultLayer.Id, SimplifyToleranceMeters);
            ApplyContourResult(resultLayer, result);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Simplify: {ex.Message}";
        }
    }

    private void ShowDemRows(string label)
    {
        if (_lastDem is null) return;
        var rows = DemHeightService.GridSummary(_lastDem)
            .Concat(DemHeightService.SlopeAspectSummary(_lastDem))
            .ToList();
        Results.Clear();
        ClearHighlights();
        foreach (AnalysisResultRow row in rows)
        {
            row.IsHighlighted = true;
            Results.Add(row);
        }

        SummaryText =
            $"DEM {label}: {_lastDem.Columns}×{_lastDem.Rows}, cell={_lastDem.CellSize:F2} m ({_lastDem.Source}).";
        StatusMessage = SummaryText;
        SelectedResult = Results.FirstOrDefault();
        RequestMapInvalidate();
    }

    private void ApplyContourResult(DrawingLayer resultLayer, ContourService.ContourResult result)
    {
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
}
