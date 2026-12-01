using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private string _multiRingDistances = "2;5;10";
    public string MultiRingDistances
    {
        get => _multiRingDistances;
        set => SetProperty(ref _multiRingDistances, value ?? "");
    }

    private double _wrapUpGridCellMeters = 10;
    public double WrapUpGridCellMeters
    {
        get => _wrapUpGridCellMeters;
        set => SetProperty(ref _wrapUpGridCellMeters, Math.Max(0.1, value));
    }

    private double _heatmapRadiusMeters = 25;
    public double HeatmapRadiusMeters
    {
        get => _heatmapRadiusMeters;
        set => SetProperty(ref _heatmapRadiusMeters, Math.Max(0.1, value));
    }

    private double _pointsAlongStepMeters = 5;
    public double PointsAlongStepMeters
    {
        get => _pointsAlongStepMeters;
        set => SetProperty(ref _pointsAlongStepMeters, Math.Max(0.01, value));
    }

    public void RunMultiRingBuffer()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do multi-ring buffer."; return; }
            var dists = ParseDistances(MultiRingDistances);
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Multi-ring", GeoprocessingOp.Buffer);
            result.Name = "Multi-ring";
            var r = WrapUpVectorToolsService.MultiRingBuffer(
                Document, InputLayer.Id, dists, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Multi-ring: {ex.Message}"; }
    }

    public void RunSymDifference()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Wybierz warstwę A (wejście) i B (overlay) do sym. różnicy.";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SymDiff", GeoprocessingOp.Difference);
            result.Name = "SymDiff";
            var r = SpatialOverlayService.SymmetricalDifference(
                Document, InputLayer.Id, OverlayLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"SymDiff: {ex.Message}"; }
    }

    public void RunExtractVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do extract vertices."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Wierzchołki", GeoprocessingOp.Buffer);
            result.Name = "Wierzchołki";
            var r = WrapUpVectorToolsService.ExtractVertices(
                Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Extract vertices: {ex.Message}"; }
    }

    public void RunPointsAlong()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii do punktów wzdłuż."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Punkty wzdłuż", GeoprocessingOp.Buffer);
            result.Name = "Punkty wzdłuż";
            var r = WrapUpVectorToolsService.PointsAlongGeometry(
                Document, InputLayer.Id, PointsAlongStepMeters, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Points along: {ex.Message}"; }
    }

    public void RunCreateGrid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (zasięg) do siatki."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Siatka", GeoprocessingOp.Union);
            result.Name = "Siatka";
            var r = WrapUpVectorToolsService.CreateGridFromLayer(
                Document, InputLayer.Id, WrapUpGridCellMeters, WrapUpGridCellMeters, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Create grid: {ex.Message}"; }
    }

    public void RunDistanceMatrix()
    {
        try
        {
            var rows = WrapUpVectorToolsService.DistanceMatrix(ProjectPoints.ToList());
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = $"Distance matrix: {rows.Count} par punktów.";
            StatusMessage = SummaryText;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Distance matrix: {ex.Message}"; }
    }

    public void RunJoinNearest()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Wybierz target (wejście) i join (overlay) do Join nearest.";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Join nearest", GeoprocessingOp.Clip);
            result.Name = "Join nearest";
            var r = WrapUpVectorToolsService.JoinByNearest(
                Document, InputLayer.Id, OverlayLayer.Id, result.Id);
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Join nearest: {ex.Message}"; }
    }

    public void RunHeatmap()
    {
        try
        {
            HeatmapService.HeatmapResult r;
            if (InputLayer is not null)
            {
                r = HeatmapService.BuildFromLayerPoints(
                    Document, InputLayer.Id, HeatmapRadiusMeters, ProjectPoints.ToList());
            }
            else
            {
                r = HeatmapService.BuildFromProjectPoints(ProjectPoints.ToList(), HeatmapRadiusMeters);
            }

            _lastDem = r.Grid;
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in r.Rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = r.Summary;
            StatusMessage = r.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Heatmap: {ex.Message}"; }
    }

    public void RunTpiRoughness()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            var r = TerrainMorphometryService.Compute(dem);
            _lastDem = r.Tpi;
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in r.Rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = r.Summary + " (TPI w _lastDem; Roughness w wierszach).";
            StatusMessage = r.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"TPI/Roughness: {ex.Message}"; }
    }

    private static List<double> ParseDistances(string text)
    {
        var list = new List<double>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (string part in text.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (double.TryParse(part.Trim().Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double d) && d > 0)
                list.Add(d);
        }

        return list;
    }
}
