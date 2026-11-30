using System;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private double _selectDistanceMeters = 5.0;
    public double SelectDistanceMeters
    {
        get => _selectDistanceMeters;
        set => SetProperty(ref _selectDistanceMeters, Math.Max(0.01, value));
    }

    public void RunDissolve() => RunToolbox(GeoprocessingOp.Union, "Dissolve",
        id => VectorToolboxService.DissolveLayer(Document, id, id /* replaced below */, ProjectPoints.ToList()));

    public void RunBufferDissolved()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do bufora+dissolve."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Bufor dissolve", GeoprocessingOp.Buffer);
            var r = VectorToolboxService.BufferDissolved(
                Document, InputLayer.Id, BufferDistanceMeters, result.Id, ProjectPoints.ToList(),
                side: CurrentBufferSide);
            ApplyToolbox(result, r);
        }
        catch (Exception ex) { StatusMessage = $"Buffer dissolve: {ex.Message}"; }
    }

    public void RunCentroids()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do centroidów."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Centroidy", GeoprocessingOp.Buffer);
            result.Name = "Centroidy";
            var r = VectorToolboxService.Centroids(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, r);
        }
        catch (Exception ex) { StatusMessage = $"Centroidy: {ex.Message}"; }
    }

    public void RunPolesOfInaccessibility()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę poligonów (pole niedostępności)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Pola niedostępności", GeoprocessingOp.Buffer);
            result.Name = "Pola niedostępności";
            var r = VectorToolboxService.PolesOfInaccessibility(
                Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, r);
        }
        catch (Exception ex) { StatusMessage = $"Pole niedostępności: {ex.Message}"; }
    }

    public void RunVoronoi()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę punktów / projekt."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Voronoi", GeoprocessingOp.Union);
            result.Name = "Voronoi";
            var r = VoronoiDelaunayService.VoronoiCells(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Voronoi: {ex.Message}"; }
    }

    public void RunDelaunay()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę punktów."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Delaunay", GeoprocessingOp.Buffer);
            result.Name = "Delaunay";
            var r = VoronoiDelaunayService.DelaunayEdges(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Delaunay: {ex.Message}"; }
    }

    public void RunDensify()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do densify."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Densify", GeoprocessingOp.Buffer);
            var r = VectorToolboxService.DensifyLayer(Document, InputLayer.Id, ProfileStepMeters, result.Id);
            ApplyToolbox(result, r);
        }
        catch (Exception ex) { StatusMessage = $"Densify: {ex.Message}"; }
    }

    public void RunSimplifyLayer()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do simplify."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Simplify", GeoprocessingOp.Buffer);
            var r = VectorToolboxService.SimplifyLayer(Document, InputLayer.Id, Math.Max(0.001, SimplifyToleranceMeters), result.Id);
            ApplyToolbox(result, r);
        }
        catch (Exception ex) { StatusMessage = $"Simplify: {ex.Message}"; }
    }

    public void RunMultipartToSingle()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę multipart."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Singleparts", GeoprocessingOp.Difference);
            var r = VectorToolboxService.MultipartToSingleparts(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, r);
        }
        catch (Exception ex) { StatusMessage = $"Multipart→single: {ex.Message}"; }
    }

    public void RunSingleToMultipart()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę singleparts."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Multipart", GeoprocessingOp.Union);
            var r = VectorToolboxService.SinglepartsToMultipart(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, r);
        }
        catch (Exception ex) { StatusMessage = $"Single→multipart: {ex.Message}"; }
    }

    public void RunSelectIntersect() => RunSelect(SpatialSelectService.SelectMode.Intersect);
    public void RunSelectWithin() => RunSelect(SpatialSelectService.SelectMode.Within);
    public void RunSelectTouches() => RunSelect(SpatialSelectService.SelectMode.Touches);
    public void RunSelectWithinDistance() => RunSelect(SpatialSelectService.SelectMode.WithinDistance, SelectDistanceMeters);

    private void RunSelect(SpatialSelectService.SelectMode mode, double? dist = null)
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Wybierz warstwę wejściową i overlay (odniesienie).";
                return;
            }

            var r = SpatialSelectService.SelectByLocation(
                Document, InputLayer.Id, OverlayLayer.Id, mode, dist, ProjectPoints.ToList());
            Results.Clear();
            ClearHighlights();
            foreach (string id in r.EntityIds)
                HighlightedEntityIds.Add(id);
            foreach (AnalysisResultRow row in r.Rows)
            {
                if (!string.IsNullOrEmpty(row.ParcelId)) HighlightedParcelIds.Add(row.ParcelId);
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = r.Summary;
            StatusMessage = r.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Select: {ex.Message}"; }
    }

    private void RunToolbox(
        GeoprocessingOp styleOp, string name,
        Func<string, VectorToolboxService.ToolboxResult> unused)
    {
        try
        {
            if (InputLayer is null) { StatusMessage = $"Wybierz warstwę do {name}."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, name, styleOp);
            result.Name = name;
            var r = VectorToolboxService.DissolveLayer(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, r);
        }
        catch (Exception ex) { StatusMessage = $"{name}: {ex.Message}"; }
    }

    private void ApplyToolbox(DrawingLayer resultLayer, VectorToolboxService.ToolboxResult r)
    {
        AnalysisResultStore.ReplaceLayerEntities(Document, resultLayer.Id, r.Entities);
        _lastGeoprocessingEntities = r.Entities.ToList();
        ClearHighlights();
        foreach (DrawingEntity e in r.Entities)
            HighlightedEntityIds.Add(e.Id);
        Results.Clear();
        foreach (AnalysisResultRow row in r.Rows)
        {
            row.IsHighlighted = true;
            Results.Add(row);
        }

        SummaryText = r.Summary;
        StatusMessage = r.Summary;
        SelectedResult = Results.FirstOrDefault();
        RebuildLayerOptions();
        FitToGeoprocessingResult(resultLayer.Id);
        RequestMapInvalidate();
    }
}
