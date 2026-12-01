using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private string _joinFieldName = "nr";
    public string JoinFieldName
    {
        get => _joinFieldName;
        set => SetProperty(ref _joinFieldName, value ?? "nr");
    }

    private int _reprojectTargetEpsg = 2178;
    public int ReprojectTargetEpsg
    {
        get => _reprojectTargetEpsg;
        set => SetProperty(ref _reprojectTargetEpsg, value);
    }

    private double _rasterizeCellMeters = 1.0;
    public double RasterizeCellMeters
    {
        get => _rasterizeCellMeters;
        set => SetProperty(ref _rasterizeCellMeters, Math.Max(0.05, value));
    }

    public void RunMergeLayers()
    {
        try
        {
            if (InputLayer is null)
            {
                StatusMessage = "Merge: wybierz warstwę wejściową (+ opcjonalnie overlay).";
                return;
            }

            var ids = new List<string> { InputLayer.Id };
            if (OverlayLayer is not null && OverlayLayer.Id != InputLayer.Id)
                ids.Add(OverlayLayer.Id);

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Merge", GeoprocessingOp.Union);
            result.Name = "Merge";
            var r = Phase2VectorToolsService.MergeLayers(Document, ids, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Merge: {ex.Message}"; }
    }

    public void RunFixGeometries()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Fix: wybierz warstwę."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "FixGeom", GeoprocessingOp.Clip);
            result.Name = "FixGeom";
            var r = Phase2VectorToolsService.FixGeometries(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Fix: {ex.Message}"; }
    }

    public void RunJoinByField()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Join by field: docelowa (wejście) + źródło (overlay).";
                return;
            }

            var r = Phase2VectorToolsService.JoinByField(
                Document, InputLayer.Id, OverlayLayer.Id, JoinFieldName);
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in r.Rows)
            {
                if (!string.IsNullOrEmpty(row.EntityId)) HighlightedEntityIds.Add(row.EntityId);
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = r.Summary;
            StatusMessage = r.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Join field: {ex.Message}"; }
    }

    public void RunCountPointsInPolygon()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Count points: poligony (wejście) + punkty (overlay / warstwa punktów).";
                return;
            }

            var rows = Phase2VectorToolsService.CountPointsInPolygon(
                Document, InputLayer.Id, OverlayLayer.Id, ProjectPoints.ToList());
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = rows.FirstOrDefault()?.Details ?? $"Count points: {rows.Count} wierszy.";
            StatusMessage = SummaryText;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Count points: {ex.Message}"; }
    }

    public void RunReprojectLayer()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Reproject: wybierz warstwę."; return; }
            int src = Phase2VectorToolsService.ParseEpsg(Document.CrsCode);
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Reproject", GeoprocessingOp.Buffer);
            result.Name = $"Reproject EPSG:{ReprojectTargetEpsg}";
            var r = Phase2VectorToolsService.ReprojectLayer(
                Document, InputLayer.Id, src, ReprojectTargetEpsg, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Reproject: {ex.Message}"; }
    }

    public void RunAspect()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            _lastDem = SurfaceVolumeService.ComputeAspect(dem);
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in SurfaceVolumeService.AspectSummary(_lastDem))
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = _lastDem.Source;
            StatusMessage = SummaryText;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Aspect: {ex.Message}"; }
    }

    public void RunWarpRaster()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            int src = Phase2VectorToolsService.ParseEpsg(Document.CrsCode);
            _lastDem = RasterConvertService.Warp(dem, src, ReprojectTargetEpsg);
            ShowDemRows("Warp");
        }
        catch (Exception ex) { StatusMessage = $"Warp: {ex.Message}"; }
    }

    public void RunRasterize()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Rasterize: wybierz warstwę wektorową."; return; }
            _lastDem = RasterConvertService.Rasterize(
                Document, InputLayer.Id, RasterizeCellMeters, burnValue: 1.0);
            ShowDemRows("Rasterize");
        }
        catch (Exception ex) { StatusMessage = $"Rasterize: {ex.Message}"; }
    }

    public void RunPolygonize()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Polygonize", GeoprocessingOp.Union);
            result.Name = "Polygonize";
            var r = RasterConvertService.Polygonize(dem, result.Id);
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Polygonize: {ex.Message}"; }
    }

    public void RunFillDemHoles()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            _lastDem = RasterConvertService.FillHoles(dem);
            ShowDemRows("HoleFill");
        }
        catch (Exception ex) { StatusMessage = $"Hole fill: {ex.Message}"; }
    }
}
