using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    public ObservableCollection<DrawingLayerListItem> LayerItems { get; } = new();
    public ObservableCollection<LayerLegendItem> LegendItems { get; } = new();
    public ObservableCollection<HistogramBin> HistogramBins { get; } = new();

    public HeightGrid? LastDem => _lastDem;

    private bool _showDemOverlay = true;
    public bool ShowDemOverlay
    {
        get => _showDemOverlay;
        set
        {
            if (!SetProperty(ref _showDemOverlay, value)) return;
            RequestMapInvalidate();
        }
    }

    private string _demOverlayMode = "relief";
    public string DemOverlayMode
    {
        get => _demOverlayMode;
        set
        {
            if (!SetProperty(ref _demOverlayMode, value ?? "relief")) return;
            RequestMapInvalidate();
        }
    }

    private bool _isMap3D;
    public bool IsMap3D
    {
        get => _isMap3D;
        set
        {
            if (!SetProperty(ref _isMap3D, value)) return;
            OnPropertyChanged(nameof(IsMap2D));
            RequestMapInvalidate();
        }
    }

    public bool IsMap2D => !IsMap3D;

    private double _terrainExaggeration = 2.0;
    public double TerrainExaggeration
    {
        get => _terrainExaggeration;
        set
        {
            if (!SetProperty(ref _terrainExaggeration, Math.Clamp(value, 0.2, 20))) return;
            RequestMapInvalidate();
        }
    }

    private string _histogramTitle = "Histogram";
    public string HistogramTitle
    {
        get => _histogramTitle;
        private set => SetProperty(ref _histogramTitle, value);
    }

    private string _rendererField = "ObjectCode";
    public string RendererField
    {
        get => _rendererField;
        set => SetProperty(ref _rendererField, value ?? "");
    }

    private double _layerOpacity = 1.0;
    public double LayerOpacity
    {
        get => _layerOpacity;
        set => SetProperty(ref _layerOpacity, Math.Clamp(value, 0, 1));
    }

    private double _dbscanEpsMeters = 5;
    public double DbscanEpsMeters
    {
        get => _dbscanEpsMeters;
        set => SetProperty(ref _dbscanEpsMeters, Math.Max(0.05, value));
    }

    private int _dbscanMinPoints = 3;
    public int DbscanMinPoints
    {
        get => _dbscanMinPoints;
        set => SetProperty(ref _dbscanMinPoints, Math.Max(2, value));
    }

    private double _lineDensityRadius = 10;
    public double LineDensityRadius
    {
        get => _lineDensityRadius;
        set => SetProperty(ref _lineDensityRadius, Math.Max(0.5, value));
    }

    private double _observerHeight = 1.7;
    public double ObserverHeight
    {
        get => _observerHeight;
        set => SetProperty(ref _observerHeight, Math.Max(0, value));
    }

    private double _lineDistanceMeters = 10;
    public double LineDistanceMeters
    {
        get => _lineDistanceMeters;
        set => SetProperty(ref _lineDistanceMeters, Math.Max(0, value));
    }

    public void RefreshDisplayLists()
    {
        LayerItems.Clear();
        foreach (DrawingLayer layer in Document.Layers.OrderBy(l => l.DrawOrder))
        {
            var item = new DrawingLayerListItem(layer);
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(DrawingLayerListItem.Opacity) or nameof(DrawingLayerListItem.IsVisible))
                    RequestMapInvalidate();
            };
            LayerItems.Add(item);
        }

        RebuildLegend();
    }

    public void ToggleLayerVisibility(DrawingLayerListItem item)
    {
        item.IsVisible = !item.IsVisible;
        RequestMapInvalidate();
    }

    public void ApplyLayerOpacity()
    {
        if (InputLayer is null) return;
        DrawingLayer? layer = Document.Layers.FirstOrDefault(l => l.Id == InputLayer.Id);
        if (layer is null) return;
        layer.Opacity = LayerOpacity;
        RefreshDisplayLists();
        RequestMapInvalidate();
    }

    public void ApplyCategorizedRenderer()
    {
        ApplyRenderer(LayerRendererMode.Categorized);
    }

    public void ApplyGraduatedRenderer()
    {
        ApplyRenderer(LayerRendererMode.Graduated);
    }

    public void ApplySingleRenderer()
    {
        ApplyRenderer(LayerRendererMode.SingleSymbol);
    }

    public void ToggleLayerLabels()
    {
        if (InputLayer is null) return;
        DrawingLayer? layer = Document.Layers.FirstOrDefault(l => l.Id == InputLayer.Id);
        if (layer is null) return;
        layer.ShowLabels = !layer.ShowLabels;
        StatusMessage = layer.ShowLabels ? $"Etykiety: {layer.Name}" : $"Etykiety wyłączone: {layer.Name}";
        RequestMapInvalidate();
    }

    public void ShowDemHistogram()
    {
        try
        {
            HeightGrid dem = RequireDem();
            SetHistogram(HistogramService.FromDem(dem), "Histogram DEM");
            ShowDemOverlay = true;
            DemOverlayMode = "relief";
        }
        catch (Exception ex) { StatusMessage = $"Histogram DEM: {ex.Message}"; }
    }

    public void ShowVectorHistogram()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Histogram: wybierz warstwę."; return; }
            string field = string.IsNullOrWhiteSpace(RendererField) ? "ObjectCode" : RendererField;
            var bins = HistogramService.FromLayerField(Document, InputLayer.Id, field);
            if (bins.Count == 0)
            {
                StatusMessage = $"Histogram: brak liczb w polu „{field}”.";
                return;
            }

            SetHistogram(bins, $"Histogram {field}");
        }
        catch (Exception ex) { StatusMessage = $"Histogram: {ex.Message}"; }
    }

    public void ShowMap3D()
    {
        try
        {
            _ = RequireDem();
            IsMap3D = true;
            StatusMessage = "Mapa 3D: przeciągnij, aby obrócić; kółko przybliża.";
        }
        catch (Exception ex) { StatusMessage = $"Mapa 3D: {ex.Message}"; }
    }

    public void ShowMap2D()
    {
        IsMap3D = false;
        StatusMessage = "Mapa 2D.";
    }

    public void RunSlopeRaster() => RunRaster("Slope", dem => MapProcessingGapService.ComputeSlopeRaster(dem));
    public void RunFillSinks() => RunRaster("Fill sinks", dem => MapProcessingGapService.FillSinks(dem));
    public void RunRescaleRaster() => RunRaster("Rescale", dem => MapProcessingGapService.RescaleRaster(dem, 0, 255));
    public void RunRoundRaster() => RunRaster("Round", dem => MapProcessingGapService.RoundRaster(dem));

    public void RunViewshed()
    {
        try
        {
            HeightGrid dem = RequireDem();
            MapVertex obs = ObserverPoint();
            _lastDem = MapProcessingGapService.Viewshed(dem, obs.X, obs.Y, ObserverHeight);
            AfterRaster("Viewshed");
        }
        catch (Exception ex) { StatusMessage = $"Viewshed: {ex.Message}"; }
    }

    public void RunProximity()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Proximity: wybierz warstwę."; return; }
            HeightGrid dem = RequireDem();
            _lastDem = MapProcessingGapService.ProximityRaster(Document, InputLayer.Id, dem);
            AfterRaster("Proximity");
        }
        catch (Exception ex) { StatusMessage = $"Proximity: {ex.Message}"; }
    }

    public void RunLineDensity()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Gęstość linii: wybierz warstwę."; return; }
            HeightGrid dem = RequireDem();
            _lastDem = MapProcessingGapService.LineDensity(Document, InputLayer.Id, dem, LineDensityRadius);
            AfterRaster("Line density");
        }
        catch (Exception ex) { StatusMessage = $"Gęstość linii: {ex.Message}"; }
    }

    public void RunDbscan() => RunVector("DBSCAN", (layer, result) =>
        MapProcessingGapService.Dbscan(Document, layer, result, DbscanEpsMeters, DbscanMinPoints));

    public void RunPixelsToPolygons()
    {
        try
        {
            HeightGrid dem = RequireDem();
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "PixPoly", GeoprocessingOp.Union);
            result.Name = "PixPoly";
            var r = MapProcessingGapService.RasterPixelsToPolygons(dem, result.Id);
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Pixels→polygons: {ex.Message}"; }
    }

    public void RunZonalHistogram()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Histogram strefowy: wybierz warstwę stref."; return; }
            HeightGrid dem = RequireDem();
            var rows = MapProcessingGapService.ZonalHistogram(dem, Document, InputLayer.Id);
            ApplyRowsOnly(rows, $"Histogram strefowy: {rows.Count} wierszy.");
        }
        catch (Exception ex) { StatusMessage = $"Histogram strefowy: {ex.Message}"; }
    }

    public void RunTopologicalColoring() => RunVector("TopoColor", (layer, result) =>
        MapProcessingGapService.TopologicalColoring(Document, layer, result));

    public void RunUniqueValues()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Unikalne wartości: wybierz warstwę."; return; }
            string field = string.IsNullOrWhiteSpace(RendererField) ? "ObjectCode" : RendererField;
            var rows = MapProcessingGapService.UniqueValues(Document, InputLayer.Id, field);
            ApplyRowsOnly(rows, $"Unikalne wartości „{field}”: {rows.Count}.");
        }
        catch (Exception ex) { StatusMessage = $"Unique: {ex.Message}"; }
    }

    public void RunRasterUnique()
    {
        try
        {
            HeightGrid dem = RequireDem();
            var rows = MapProcessingGapService.RasterUniqueValues(dem);
            ApplyRowsOnly(rows, $"Unikalne wartości rastra: {rows.Count}.");
        }
        catch (Exception ex) { StatusMessage = $"Raster unique: {ex.Message}"; }
    }

    public void RunNearestNeighbour()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "NNI: wybierz warstwę punktów."; return; }
            var rows = MapProcessingGapService.NearestNeighbourIndex(Document, InputLayer.Id);
            ApplyRowsOnly(rows, "Nearest neighbour index.");
        }
        catch (Exception ex) { StatusMessage = $"NNI: {ex.Message}"; }
    }

    public void RunShortestLine()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Najkrótsza linia: warstwa wejściowa i overlay.";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Shortest", GeoprocessingOp.Union);
            result.Name = "Shortest";
            var r = MapProcessingGapService.ShortestLineBetween(Document, InputLayer.Id, OverlayLayer.Id, result.Id);
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
        }
        catch (Exception ex) { StatusMessage = $"Shortest line: {ex.Message}"; }
    }

    public void RunPointOnSurface() => RunVector("PtSurf", (layer, result) =>
        MapProcessingGapService.PointOnSurface(Document, layer, result));

    public void RunInterpolatePoint() => RunVector("InterpLn", (layer, result) =>
        MapProcessingGapService.InterpolatePointOnLine(Document, layer, result, LineDistanceMeters));

    public void RunLineSubstring() => RunVector("Substring", (layer, result) =>
        MapProcessingGapService.LineSubstring(Document, layer, result, 0, LineDistanceMeters));

    public void RunRightHandRule() => RunVector("RHR", (layer, result) =>
        MapProcessingGapService.ForceRightHandRule(Document, layer, result));

    private void ApplyRenderer(LayerRendererMode mode)
    {
        if (InputLayer is null) { StatusMessage = "Renderer: wybierz warstwę."; return; }
        DrawingLayer? layer = Document.Layers.FirstOrDefault(l => l.Id == InputLayer.Id);
        if (layer is null) return;
        layer.RendererMode = mode;
        layer.RendererField = RendererField;
        RebuildLegend();
        StatusMessage = $"Renderer {mode}: {layer.Name} / {RendererField}";
        RequestMapInvalidate();
    }

    private void RebuildLegend()
    {
        LegendItems.Clear();
        foreach (DrawingLayer layer in Document.Layers.Where(l => l.IsVisible).OrderBy(l => l.DrawOrder))
        {
            foreach (LayerLegendItem item in LayerDisplayService.BuildLegend(Document, layer))
                LegendItems.Add(item);
        }
    }

    private void SetHistogram(IReadOnlyList<HistogramBin> bins, string title)
    {
        HistogramBins.Clear();
        foreach (HistogramBin b in bins)
            HistogramBins.Add(b);
        HistogramTitle = title;
        StatusMessage = $"{title}: {bins.Sum(b => b.Count)} wartości, {bins.Count} klas.";
        OnPropertyChanged(nameof(HistogramBins));
    }

    private HeightGrid RequireDem()
    {
        if (_lastDem is not null) return _lastDem;
        if (ProjectPoints.Count >= 3)
        {
            _lastDem = DemHeightService.BuildIdwGrid(ProjectPoints.ToList());
            return _lastDem;
        }

        throw new InvalidOperationException("Brak DEM — zbuduj DEM z punktów albo wczytaj raster.");
    }

    private MapVertex ObserverPoint()
    {
        if (CursorWorld is MapVertex c) return c;
        if (ProjectPoints.Count > 0 && SpatialAnalysisEngine.TryParsePoint(ProjectPoints[0], out MapVertex p))
            return p;
        HeightGrid dem = RequireDem();
        return new MapVertex(dem.OriginX + dem.Columns * dem.CellSize * 0.5, dem.OriginY + dem.Rows * dem.CellSize * 0.5);
    }

    private void RunRaster(string label, Func<HeightGrid, HeightGrid> op)
    {
        try
        {
            HeightGrid dem = RequireDem();
            _lastDem = op(dem);
            AfterRaster(label);
        }
        catch (Exception ex) { StatusMessage = $"{label}: {ex.Message}"; }
    }

    private void AfterRaster(string label)
    {
        if (_lastDem is null) return;
        ShowDemOverlay = true;
        DemOverlayMode = label.Contains("hill", StringComparison.OrdinalIgnoreCase) ? "hillshade" : "relief";
        SetHistogram(HistogramService.FromDem(_lastDem), $"Histogram {label}");
        ApplyDemSummary($"{label}: {_lastDem.Columns}×{_lastDem.Rows}, {_lastDem.MinH:0.###}…{_lastDem.MaxH:0.###} ({_lastDem.Source}).");
    }

    private void RunVector(string name, Func<string, string, MapProcessingGapService.ToolboxResult> op)
    {
        try
        {
            if (InputLayer is null) { StatusMessage = $"{name}: wybierz warstwę."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, name, GeoprocessingOp.Union);
            result.Name = name;
            var r = op(InputLayer.Id, result.Id);
            ApplyToolbox(result, new VectorToolboxService.ToolboxResult(r.Entities, r.Rows, r.Summary));
            if (name is "DBSCAN" or "TopoColor")
            {
                result.RendererMode = LayerRendererMode.Categorized;
                result.RendererField = name == "DBSCAN" ? "cluster" : "color";
            }

            RefreshDisplayLists();
        }
        catch (Exception ex) { StatusMessage = $"{name}: {ex.Message}"; }
    }
}
