using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private static readonly CultureInfo Phase6Inv = CultureInfo.InvariantCulture;

    private string _phase6FieldName = "code";
    public string Phase6FieldName
    {
        get => _phase6FieldName;
        set => SetProperty(ref _phase6FieldName, value ?? "");
    }

    private string _bufferAttrName = "buffer_m";
    public string BufferAttrName
    {
        get => _bufferAttrName;
        set => SetProperty(ref _bufferAttrName, value ?? "");
    }

    private double _phase6ToleranceMeters = 0.1;
    public double Phase6ToleranceMeters
    {
        get => _phase6ToleranceMeters;
        set => SetProperty(ref _phase6ToleranceMeters, Math.Max(0.001, value));
    }

    private double _phase6OffsetMeters = 2;
    public double Phase6OffsetMeters
    {
        get => _phase6OffsetMeters;
        set => SetProperty(ref _phase6OffsetMeters, value);
    }

    private double _eliminateMaxArea = 5;
    public double EliminateMaxArea
    {
        get => _eliminateMaxArea;
        set => SetProperty(ref _eliminateMaxArea, Math.Max(0.01, value));
    }

    private double _regularSpacingMeters = 5;
    public double RegularSpacingMeters
    {
        get => _regularSpacingMeters;
        set => SetProperty(ref _regularSpacingMeters, Math.Max(0.1, value));
    }

    private int _randomPointCount = 20;
    public int RandomPointCount
    {
        get => _randomPointCount;
        set => SetProperty(ref _randomPointCount, Math.Max(1, value));
    }

    private double _concaveFactor = 0.35;
    public double ConcaveFactor
    {
        get => _concaveFactor;
        set => SetProperty(ref _concaveFactor, Math.Clamp(value, 0, 1));
    }

    private double _networkCostMeters = 50;
    public double NetworkCostMeters
    {
        get => _networkCostMeters;
        set => SetProperty(ref _networkCostMeters, Math.Max(0.1, value));
    }

    private string _networkStartXy = "0;0";
    public string NetworkStartXy
    {
        get => _networkStartXy;
        set => SetProperty(ref _networkStartXy, value ?? "");
    }

    private string _networkEndXy = "20;0";
    public string NetworkEndXy
    {
        get => _networkEndXy;
        set => SetProperty(ref _networkEndXy, value ?? "");
    }

    private string _rasterDeepExpression = "abs(A)";
    public string RasterDeepExpression
    {
        get => _rasterDeepExpression;
        set => SetProperty(ref _rasterDeepExpression, value ?? "");
    }

    private HeightGrid? _lastDemB;

    public void RunTopologyCheck()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do topologii."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Topology", GeoprocessingOp.Buffer);
            result.Name = "Topology";
            var r = TopologyCheckerService.Run(
                Document, InputLayer.Id,
                [
                    TopologyCheckerService.Rule.MustBeValid,
                    TopologyCheckerService.Rule.MustNotOverlap,
                    TopologyCheckerService.Rule.MustNotHaveGaps,
                    TopologyCheckerService.Rule.MustNotHaveDangles,
                    TopologyCheckerService.Rule.EndpointsMustBeCoveredBy
                ],
                result.Id,
                gapToleranceMeters: Phase6ToleranceMeters,
                dangleToleranceMeters: Phase6ToleranceMeters,
                coverLayerId: OverlayLayer?.Id,
                projectPoints: ProjectPoints.ToList());
            AnalysisResultStore.ReplaceLayerEntities(Document, result.Id, r.ErrorMarkers);
            ApplyRowsOnly(r.Rows, r.Summary);
            foreach (DrawingEntity e in r.ErrorMarkers)
                HighlightedEntityIds.Add(e.Id);
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Topology: {ex.Message}"; }
    }

    public void RunShortestPath()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę sieci (linie)."; return; }
            if (!TryParseXy(NetworkStartXy, out MapVertex start) || !TryParseXy(NetworkEndXy, out MapVertex end))
            {
                StatusMessage = "Shortest path: podaj start/koniec jako x;y.";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Shortest", GeoprocessingOp.Clip);
            result.Name = "Shortest";
            var r = NetworkPathService.ShortestPath(
                Document, InputLayer.Id, start, end, result.Id, Phase6ToleranceMeters * 50);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Shortest path: {ex.Message}"; }
    }

    public void RunServiceArea()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę sieci (linie)."; return; }
            if (!TryParseXy(NetworkStartXy, out MapVertex center))
            {
                StatusMessage = "Service area: podaj centrum jako x;y (pole start).";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ServiceArea", GeoprocessingOp.Buffer);
            result.Name = "ServiceArea";
            var r = NetworkPathService.ServiceArea(
                Document, InputLayer.Id, center, NetworkCostMeters, result.Id, Phase6ToleranceMeters * 50);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Service area: {ex.Message}"; }
    }

    public void RunBufferByAttribute()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do buffer-by-attr."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BuforAttr", GeoprocessingOp.Buffer);
            result.Name = "BuforAttr";
            var r = Phase6AdvancedVectorService.BufferByAttribute(
                Document, InputLayer.Id, BufferAttrName, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Buffer-by-attr: {ex.Message}"; }
    }

    public void RunSplitByField()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do split by field."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Split", GeoprocessingOp.Union);
            result.Name = "Split";
            var r = Phase6AdvancedVectorService.SplitByField(
                Document, InputLayer.Id, Phase6FieldName, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Split: {ex.Message}"; }
    }

    public void RunSnapBatch()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Snap: wejście = źródło, overlay = referencja.";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Snap", GeoprocessingOp.Clip);
            result.Name = "Snap";
            var r = Phase6AdvancedVectorService.SnapGeometriesToLayer(
                Document, InputLayer.Id, OverlayLayer.Id, Phase6ToleranceMeters, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Snap: {ex.Message}"; }
    }

    public void RunStatsByCategories()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do stats by categories."; return; }
            var rows = Phase6AdvancedVectorService.StatisticsByCategories(
                Document, InputLayer.Id, Phase6FieldName);
            ApplyRowsOnly(rows, $"Stats by „{Phase6FieldName}”: {rows.Count} kategorii.");
        }
        catch (Exception ex) { StatusMessage = $"StatsByCat: {ex.Message}"; }
    }

    public void RunAggregateByField()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do aggregate."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Aggregate", GeoprocessingOp.Union);
            result.Name = "Aggregate";
            var r = Phase6AdvancedVectorService.AggregateByField(
                Document, InputLayer.Id, Phase6FieldName, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Aggregate: {ex.Message}"; }
    }

    public void RunOffsetLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii do offset."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Offset", GeoprocessingOp.Buffer);
            result.Name = "Offset";
            var r = Phase6AdvancedVectorService.OffsetLines(
                Document, InputLayer.Id, Phase6OffsetMeters, result.Id);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Offset: {ex.Message}"; }
    }

    public void RunEliminate()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę poligonów do eliminate."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Eliminate", GeoprocessingOp.Union);
            result.Name = "Eliminate";
            var r = Phase6AdvancedVectorService.EliminatePolygons(
                Document, InputLayer.Id, EliminateMaxArea, result.Id);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Eliminate: {ex.Message}"; }
    }

    public void RunMeanCoordinates()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do mean XY."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MeanXY", GeoprocessingOp.Buffer);
            result.Name = "MeanXY";
            var r = Phase6AdvancedVectorService.MeanCoordinates(
                Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Mean XY: {ex.Message}"; }
    }

    public void RunRegularPoints()
    {
        try
        {
            if (!TryLayerExtent(out double minX, out double minY, out double maxX, out double maxY))
            {
                StatusMessage = "Regular points: wybierz warstwę z zasięgiem.";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "RegularPts", GeoprocessingOp.Buffer);
            result.Name = "RegularPts";
            var r = Phase6AdvancedVectorService.RegularPoints(
                minX, minY, maxX, maxY, RegularSpacingMeters, result.Id);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Regular points: {ex.Message}"; }
    }

    public void RunRandomPoints()
    {
        try
        {
            if (!TryLayerExtent(out double minX, out double minY, out double maxX, out double maxY))
            {
                StatusMessage = "Random points: wybierz warstwę z zasięgiem.";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "RandomPts", GeoprocessingOp.Buffer);
            result.Name = "RandomPts";
            var r = Phase6AdvancedVectorService.RandomPoints(
                minX, minY, maxX, maxY, RandomPointCount, result.Id, seed: 42);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Random points: {ex.Message}"; }
    }

    public void RunOrientedBBox()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do OMBB."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "OMBB", GeoprocessingOp.Union);
            result.Name = "OMBB";
            var r = Phase6AdvancedVectorService.OrientedMinimumBoundingBox(
                Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"OMBB: {ex.Message}"; }
    }

    public void RunConcaveHull()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do concave hull."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Concave", GeoprocessingOp.Union);
            result.Name = "Concave";
            var r = Phase6AdvancedVectorService.ConcaveHull(
                Document, InputLayer.Id, result.Id, ConcaveFactor, ProjectPoints.ToList());
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Concave: {ex.Message}"; }
    }

    public void RunExtendShorten()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Extend", GeoprocessingOp.Buffer);
            result.Name = "Extend";
            var r = Phase6AdvancedVectorService.ExtendShortenLines(
                Document, InputLayer.Id, Phase6OffsetMeters, result.Id);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Extend: {ex.Message}"; }
    }

    public void RunExplodeLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Explode", GeoprocessingOp.Buffer);
            result.Name = "Explode";
            var r = Phase6AdvancedVectorService.ExplodeLines(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Explode: {ex.Message}"; }
    }

    public void RunCollectLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Collect", GeoprocessingOp.Buffer);
            result.Name = "Collect";
            var r = Phase6AdvancedVectorService.CollectLines(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Collect: {ex.Message}"; }
    }

    public void RunMergeRasters()
    {
        try
        {
            HeightGrid a = EnsureDem();
            // drugi raster = przesunięty klon do smoke/demo gdy brak B
            HeightGrid b = _lastDemB ?? ShiftGrid(a, a.CellSize * 2, a.CellSize * 2);
            _lastDemB = b;
            _lastDem = Phase6RasterDeepService.MergeRasters([a, b], Phase6RasterDeepService.MosaicMode.Mean);
            ApplyDemSummary($"Merge rasters: {_lastDem.Columns}×{_lastDem.Rows} ({_lastDem.Source}).");
        }
        catch (Exception ex) { StatusMessage = $"Merge rasters: {ex.Message}"; }
    }

    public void RunClipRasterExtent()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            if (!TryLayerExtent(out double minX, out double minY, out double maxX, out double maxY))
            {
                StatusMessage = "Clip extent: wybierz warstwę z zasięgiem.";
                return;
            }

            _lastDem = Phase6RasterDeepService.ClipByExtent(dem, minX, minY, maxX, maxY);
            ApplyDemSummary($"Clip by extent: {_lastDem.Columns}×{_lastDem.Rows}.");
        }
        catch (Exception ex) { StatusMessage = $"Clip extent: {ex.Message}"; }
    }

    public void RunRasterPixelsToPoints()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "RasterPts", GeoprocessingOp.Buffer);
            result.Name = "RasterPts";
            var r = Phase6RasterDeepService.RasterPixelsToPoints(dem, result.Id, stride: 2);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"Raster→points: {ex.Message}"; }
    }

    public void RunRasterDeepCalc()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            string expr = RasterDeepExpression.Trim();
            bool needsB = expr.Contains('B', StringComparison.OrdinalIgnoreCase);
            HeightGrid? b = needsB
                ? (_lastDemB ?? ShiftGrid(dem, dem.CellSize, 0))
                : null;
            if (b is not null) _lastDemB = b;
            _lastDem = Phase6RasterDeepService.EvaluateExtended(dem, expr, b);
            ApplyDemSummary($"Raster deep „{expr}”: H {_lastDem.MinH:F2}…{_lastDem.MaxH:F2}.");
        }
        catch (Exception ex) { StatusMessage = $"Raster deep: {ex.Message}"; }
    }

    public void RunContoursToDem()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Contours→DEM: wybierz warstwę warstwic."; return; }
            var r = Phase6InterpolationService.ContoursToDem(
                Document, InputLayer.Id, cellSizeMeters: Math.Max(0.5, RegularSpacingMeters),
                heightAttribute: "h");
            if (r.Grid is not null) _lastDem = r.Grid;
            ApplyRowsOnly(r.Rows, r.Summary);
        }
        catch (Exception ex) { StatusMessage = $"Contours→DEM: {ex.Message}"; }
    }

    public void RunLabeledContoursFromDem()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ContourH", GeoprocessingOp.Buffer);
            result.Name = "ContourH";
            var r = Phase6InterpolationService.ContoursFromDemLabeled(
                dem, Math.Max(0.1, ContourIntervalMeters), result.Id);
            ApplyToolbox(result, ToTb(r));
        }
        catch (Exception ex) { StatusMessage = $"ContourH: {ex.Message}"; }
    }

    private void ApplyDemSummary(string summary)
    {
        if (_lastDem is null) return;
        Results.Clear();
        ClearHighlights();
        foreach (AnalysisResultRow row in DemHeightService.GridSummary(_lastDem))
        {
            row.IsHighlighted = true;
            Results.Add(row);
        }

        SummaryText = summary;
        StatusMessage = summary;
        SelectedResult = Results.FirstOrDefault();
        RequestMapInvalidate();
    }

    private void ApplyRowsOnly(IReadOnlyList<AnalysisResultRow> rows, string summary)
    {
        Results.Clear();
        ClearHighlights();
        foreach (AnalysisResultRow row in rows)
        {
            row.IsHighlighted = true;
            Results.Add(row);
        }

        SummaryText = summary;
        StatusMessage = summary;
        SelectedResult = Results.FirstOrDefault();
        RequestMapInvalidate();
    }

    private bool TryLayerExtent(out double minX, out double minY, out double maxX, out double maxY)
    {
        minX = minY = maxX = maxY = 0;
        if (InputLayer is null) return false;
        var pts = new List<MapVertex>();
        foreach (DrawingEntity e in Document.Entities.Where(e => e.LayerId == InputLayer.Id))
            pts.AddRange(e.Vertices);
        foreach (DrawingParcel p in Document.Parcels.Where(p => p.LayerId == InputLayer.Id))
            pts.AddRange(p.Vertices);
        if (Document.FindLayer(InputLayer.Id)?.IsProjectPointsLayer == true)
        {
            foreach (SurveyPoint sp in ProjectPoints)
            {
                if (SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v))
                    pts.Add(v);
            }
        }

        if (pts.Count == 0) return false;
        minX = pts.Min(p => p.X); maxX = pts.Max(p => p.X);
        minY = pts.Min(p => p.Y); maxY = pts.Max(p => p.Y);
        if (Math.Abs(maxX - minX) < 1e-6) { minX -= 1; maxX += 1; }
        if (Math.Abs(maxY - minY) < 1e-6) { minY -= 1; maxY += 1; }
        return true;
    }

    private static bool TryParseXy(string text, out MapVertex v)
    {
        v = new MapVertex(0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        string[] parts = text.Split([';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        if (!double.TryParse(parts[0].Replace(',', '.'), NumberStyles.Float, Phase6Inv, out double x)) return false;
        if (!double.TryParse(parts[1].Replace(',', '.'), NumberStyles.Float, Phase6Inv, out double y)) return false;
        v = new MapVertex(x, y);
        return true;
    }

    private static HeightGrid ShiftGrid(HeightGrid g, double dx, double dy) => new()
    {
        OriginX = g.OriginX + dx,
        OriginY = g.OriginY + dy,
        CellSize = g.CellSize,
        Columns = g.Columns,
        Rows = g.Rows,
        Values = g.Values,
        HasValue = g.HasValue,
        MinH = g.MinH,
        MaxH = g.MaxH,
        Source = g.Source + "+shift"
    };

    private static VectorToolboxService.ToolboxResult ToTb(
        Phase6AdvancedVectorService.ToolboxResult r) =>
        new(r.Entities, r.Rows, r.Summary);

    private static VectorToolboxService.ToolboxResult ToTb(
        NetworkPathService.ToolboxResult r) =>
        new(r.Entities, r.Rows, r.Summary);

    private static VectorToolboxService.ToolboxResult ToTb(
        Phase6RasterDeepService.ToolboxResult r) =>
        new(r.Entities, r.Rows, r.Summary);

    private static VectorToolboxService.ToolboxResult ToTb(
        Phase6InterpolationService.ToolboxResult r) =>
        new(r.Entities, r.Rows, r.Summary);
}
