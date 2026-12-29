using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Services;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel : ViewModelBase
{
    private readonly string _projectPath;
    private readonly DrawingUndoStack _undoStack = new();
    private CancellationTokenSource? _wmsCts;
    private List<DrawingEntity> _clipboard = [];

    public event EventHandler? MapInvalidated;

    /// <summary>Host (Interfejs) przełącza na Analizy i odpala raport działek bez duplikacji logiki.</summary>
    public Action? RequestOpenAnalizyParcelReport { get; set; }

    public void OpenAnalizyParcelReport()
    {
        try
        {
            SaveDrawing();
        }
        catch
        {
            // nawet bez zapisu spróbuj przejść — Analizy wczytają drawing z archiwum jeśli jest
        }

        if (RequestOpenAnalizyParcelReport is null)
        {
            StatusMessage = "Raport działek: otwórz moduł Analizy przestrzenne (menu).";
            return;
        }

        RequestOpenAnalizyParcelReport.Invoke();
    }

    public MapViewport Viewport { get; } = new();
    public DrawingDocument Document { get; private set; } = DrawingDocument.CreateDefault();
    public ObservableCollection<DrawingLayerListItem> LayerItems { get; } = new();
    public ObservableCollection<LayerLegendItem> LegendItems { get; } = new();
    public ObservableCollection<SurveyPoint> ProjectPoints { get; } = new();
    public ObservableCollection<DrawingLayerMapping> ImportMappings { get; } = new();

    public IReadOnlyList<CadExportVersionOption> CadExportVersionOptions => CadExportVersions.All;

    private CadExportVersionOption _selectedCadExportVersion = CadExportVersions.Default;
    public CadExportVersionOption SelectedCadExportVersion
    {
        get => _selectedCadExportVersion;
        set
        {
            if (value is null) return;
            SetProperty(ref _selectedCadExportVersion, value);
        }
    }

    public List<MapVertex> RubberBandVertices { get; } = [];
    public bool RubberBandClosed { get; private set; }
    public double? RubberBandRadius { get; private set; }
    public MapVertex? CursorWorld { get; private set; }
    public SnapResult? LastSnap { get; private set; }
    public Rect? SelectionBox { get; private set; }

    private MapToolMode _toolMode = MapToolMode.Select;
    public MapToolMode ToolMode
    {
        get => _toolMode;
        set
        {
            if (!SetProperty(ref _toolMode, value)) return;
            CancelCurrentTool(keepMode: true);
            OnPropertyChanged(nameof(IsSelectTool));
            OnPropertyChanged(nameof(IsPanTool));
            StatusMessage = $"Narzędzie: {value}";
            RequestMapInvalidate();
        }
    }

    public bool IsSelectTool => ToolMode == MapToolMode.Select;
    public bool IsPanTool => ToolMode == MapToolMode.Pan;

    private string _statusMessage = "Widok mapy — punkty projektu (MVP).";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private string _pendingText = "Tekst";
    public string PendingText
    {
        get => _pendingText;
        set => SetProperty(ref _pendingText, value);
    }

    private string _pendingParcelNumber = "1";
    public string PendingParcelNumber
    {
        get => _pendingParcelNumber;
        set => SetProperty(ref _pendingParcelNumber, value);
    }

    private double _offsetDistance = 1.0;
    public double OffsetDistance
    {
        get => _offsetDistance;
        set => SetProperty(ref _offsetDistance, value);
    }

    private Bitmap? _wmsBitmap;
    public Bitmap? WmsBitmap
    {
        get => _wmsBitmap;
        private set
        {
            Bitmap? old = _wmsBitmap;
            if (!SetProperty(ref _wmsBitmap, value)) return;
            old?.Dispose();
            RequestMapInvalidate();
        }
    }

    private Bitmap? _rasterBitmap;
    public Bitmap? RasterBitmap
    {
        get => _rasterBitmap;
        private set
        {
            Bitmap? old = _rasterBitmap;
            if (!SetProperty(ref _rasterBitmap, value)) return;
            old?.Dispose();
            RequestMapInvalidate();
        }
    }

    public string WmsUrl
    {
        get => Document.Wms.Url;
        set
        {
            Document.Wms.Url = value;
            OnPropertyChanged();
        }
    }

    public string WmsLayers
    {
        get => Document.Wms.Layers;
        set
        {
            Document.Wms.Layers = value;
            OnPropertyChanged();
        }
    }

    public bool WmsEnabled
    {
        get => Document.Wms.Enabled;
        set
        {
            Document.Wms.Enabled = value;
            OnPropertyChanged();
            _ = RefreshWmsAsync();
        }
    }

    public double WmsOpacity
    {
        get => Document.Wms.Opacity;
        set
        {
            Document.Wms.Opacity = Math.Clamp(value, 0, 1);
            OnPropertyChanged();
            RequestMapInvalidate();
        }
    }

    public bool ShowAxes
    {
        get => Document.ShowAxes;
        set { Document.ShowAxes = value; OnPropertyChanged(); RequestMapInvalidate(); }
    }

    public bool ShowGrid
    {
        get => Document.ShowGrid;
        set { Document.ShowGrid = value; OnPropertyChanged(); RequestMapInvalidate(); }
    }

    public bool PreviewPointsOnly
    {
        get => Document.PreviewPointsOnly;
        set
        {
            Document.PreviewPointsOnly = value;
            OnPropertyChanged();
            StatusMessage = value
                ? "Tryb podglądu punktów projektu (MVP)."
                : "Pełna edycja CAD.";
            RequestMapInvalidate();
        }
    }

    public double SnapTolerancePixels
    {
        get => Document.SnapTolerancePixels;
        set
        {
            Document.SnapTolerancePixels = Math.Clamp(value, 2, 40);
            OnPropertyChanged();
        }
    }

    public bool SnapEndpoint
    {
        get => Document.SnapModes.HasFlag(SnapModeFlags.Endpoint);
        set { SetSnapFlag(SnapModeFlags.Endpoint, value); OnPropertyChanged(); }
    }

    public bool SnapMidpoint
    {
        get => Document.SnapModes.HasFlag(SnapModeFlags.Midpoint);
        set { SetSnapFlag(SnapModeFlags.Midpoint, value); OnPropertyChanged(); }
    }

    public bool SnapIntersection
    {
        get => Document.SnapModes.HasFlag(SnapModeFlags.Intersection);
        set { SetSnapFlag(SnapModeFlags.Intersection, value); OnPropertyChanged(); }
    }

    public bool SnapPerpendicular
    {
        get => Document.SnapModes.HasFlag(SnapModeFlags.Perpendicular);
        set { SetSnapFlag(SnapModeFlags.Perpendicular, value); OnPropertyChanged(); }
    }

    public bool SnapParallel
    {
        get => Document.SnapModes.HasFlag(SnapModeFlags.Parallel);
        set { SetSnapFlag(SnapModeFlags.Parallel, value); OnPropertyChanged(); }
    }

    public bool SnapPoint
    {
        get => Document.SnapModes.HasFlag(SnapModeFlags.Point);
        set { SetSnapFlag(SnapModeFlags.Point, value); OnPropertyChanged(); }
    }

    public PlotPaperSize PlotPaper { get; set; } = PlotPaperSize.A4;
    public PlotOrientation PlotOrientation { get; set; } = PlotOrientation.Portrait;
    public string PlotTitle { get; set; } = "GeoAPP — mapa";

    public bool CanUndo => _undoStack.CanUndo;
    public bool CanRedo => _undoStack.CanRedo;

    public string ScaleText
    {
        get
        {
            double d = Viewport.ScreenScaleDenominator();
            return $"1:{d:0}";
        }
    }

    public string CrsText => Document.CrsCode;

    public RysowanieViewModel(string projectPath = "")
    {
        _projectPath = projectPath ?? "";
        LoadFromProject();
        SyncProjectPoints();
        LoadBimLiteFromProject();
        RebuildLayerItems();
        FitToContent();
        ToolMode = MapToolMode.Select;
        InitGmlUi();
        RefreshCadGmlPresetNames();
        LoadNetworkApiKeyFromSettings();
        if (Document.PreviewPointsOnly)
            StatusMessage = "Tryb podglądu punktów projektu (MVP) — włącz pełny CAD, aby rysować.";
    }

    public void RequestMapInvalidate()
    {
        OnPropertyChanged(nameof(ScaleText));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        MapInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public void SetPixelSize(double width, double height)
    {
        Viewport.SetPixelSize(width, height);
        if (Document.Wms.Enabled)
            _ = RefreshWmsAsync();
    }

    public IEnumerable<DrawingLayer> OrderedVisibleLayers() =>
        Document.Layers.Where(l => l.IsVisible).OrderBy(l => l.DrawOrder);

    public IEnumerable<(string Number, MapVertex Point, bool Selected)> GetProjectPointMarkers()
    {
        DrawingLayer? layer = Document.Layers.FirstOrDefault(l => l.IsProjectPointsLayer);
        if (layer is { IsVisible: false }) yield break;
        foreach (SurveyPoint sp in ProjectPoints)
        {
            if (!TryParsePoint(sp, out MapVertex v)) continue;
            bool selected = Document.Entities.Any(e =>
                e.IsSelected && e.Kind == DrawingEntityKind.Point &&
                string.Equals(e.LinkedPointNumber, sp.Number, StringComparison.OrdinalIgnoreCase));
            yield return (sp.Number, v, selected);
        }
    }

    public void SetTool(MapToolMode mode) => ToolMode = mode;

    public void FitToContent()
    {
        var verts = new List<MapVertex>();
        foreach (SurveyPoint sp in ProjectPoints)
        {
            if (TryParsePoint(sp, out MapVertex v))
                verts.Add(v);
        }

        foreach (DrawingEntity e in Document.Entities)
            verts.AddRange(e.Vertices);
        foreach (DrawingParcel p in Document.Parcels)
            verts.AddRange(p.Vertices);
        if (Document.Raster.Enabled
            && Document.Raster.MaxX > Document.Raster.MinX
            && Document.Raster.MaxY > Document.Raster.MinY)
        {
            verts.Add(new MapVertex(Document.Raster.MinX, Document.Raster.MinY));
            verts.Add(new MapVertex(Document.Raster.MaxX, Document.Raster.MaxY));
        }

        if (DrawingGeometry.TryGetExtent(verts, out double minX, out double minY, out double maxX, out double maxY))
            Viewport.FitToExtent(minX, minY, maxX, maxY);
        else if (Document.SavedCenterX is double cx && Document.SavedCenterY is double cy &&
                 Document.SavedMetersPerPixel is double mpp)
            Viewport.SetView(cx, cy, mpp);
        else
            Viewport.SetView(500000, 650000, 2);

        RequestMapInvalidate();
        _ = RefreshWmsAsync();
    }

    public void ZoomAt(double factor, double sx, double sy)
    {
        double scale = Viewport.ScreenScaleDenominator();
        double next = scale * factor;
        if (Document.Wms.Enabled)
        {
            if (next < Document.Wms.MinZoomScale) factor = Document.Wms.MinZoomScale / scale;
            if (next > Document.Wms.MaxZoomScale) factor = Document.Wms.MaxZoomScale / scale;
        }

        Viewport.ZoomAt(factor, sx, sy);
        RequestMapInvalidate();
        _ = RefreshWmsAsync();
    }

    public void PanPixels(double dx, double dy)
    {
        Viewport.PanPixels(dx, dy);
        RequestMapInvalidate();
        _ = RefreshWmsAsync();
    }

    public void Undo()
    {
        DrawingDocument? prev = _undoStack.Undo(Document);
        if (prev is null) return;
        Document = prev;
        RebuildLayerItems();
        RefreshBoundProps();
        RequestMapInvalidate();
        StatusMessage = "Cofnięto.";
    }

    public void Redo()
    {
        DrawingDocument? next = _undoStack.Redo(Document);
        if (next is null) return;
        Document = next;
        RebuildLayerItems();
        RefreshBoundProps();
        RequestMapInvalidate();
        StatusMessage = "Ponowiono.";
    }

    public void SaveDrawing()
    {
        try
        {
            Document.SavedCenterX = Viewport.CenterX;
            Document.SavedCenterY = Viewport.CenterY;
            Document.SavedMetersPerPixel = Viewport.MetersPerPixel;
            DrawingDocumentStore.SaveToProject(_projectPath, Document);
            StatusMessage = "Rysunek zapisany w projekcie.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Zapis rysunku: {ex.Message}";
        }
    }

    public void ReloadProjectPoints()
    {
        SyncProjectPoints();
        FitToContent();
        StatusMessage = $"Zsynchronizowano {ProjectPoints.Count} punktów projektu.";
    }

    private void LoadFromProject()
    {
        try
        {
            Document = DrawingDocumentStore.LoadFromProject(_projectPath);
            DrawingDocumentStore.EnsureDefaults(Document);
            if (Document.SavedCenterX is double cx && Document.SavedCenterY is double cy &&
                Document.SavedMetersPerPixel is double mpp)
                Viewport.SetView(cx, cy, mpp);
            if (!string.IsNullOrWhiteSpace(Document.Raster.FilePath) && File.Exists(Document.Raster.FilePath))
                TryLoadRaster(Document.Raster.FilePath, applyWorld: false);
        }
        catch (Exception ex)
        {
            Document = DrawingDocument.CreateDefault();
            StatusMessage = $"Wczytanie rysunku: {ex.Message}";
        }
    }

    private void SyncProjectPoints()
    {
        ProjectPoints.Clear();
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
            return;
        try
        {
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            foreach (SurveyPoint p in data.Points)
                ProjectPoints.Add(p);
            if (data.Points.Length > 0 && !string.IsNullOrWhiteSpace(data.Points[0].CrsCode))
                Document.CrsCode = data.Points[0].CrsCode;
            OnPropertyChanged(nameof(CrsText));
        }
        catch (Exception ex)
        {
            StatusMessage = $"Punkty projektu: {ex.Message}";
        }
    }

    private string _rendererField = "ObjectCode";
    public string RendererField
    {
        get => _rendererField;
        set => SetProperty(ref _rendererField, value ?? "");
    }

    public void ApplySingleRenderer() => ApplyRenderer(LayerRendererMode.SingleSymbol);
    public void ApplyCategorizedRenderer() => ApplyRenderer(LayerRendererMode.Categorized);
    public void ApplyGraduatedRenderer() => ApplyRenderer(LayerRendererMode.Graduated);

    public void ToggleLayerLabels()
    {
        DrawingLayer? layer = Document.Layers.FirstOrDefault(l => l.Id == Document.ActiveLayerId);
        if (layer is null) return;
        layer.ShowLabels = !layer.ShowLabels;
        StatusMessage = layer.ShowLabels ? $"Etykiety: {layer.Name}" : $"Etykiety wyłączone: {layer.Name}";
        RequestMapInvalidate();
    }

    private void ApplyRenderer(LayerRendererMode mode)
    {
        DrawingLayer? layer = Document.Layers.FirstOrDefault(l => l.Id == Document.ActiveLayerId)
                              ?? Document.Layers.FirstOrDefault();
        if (layer is null) return;
        layer.RendererMode = mode;
        layer.RendererField = RendererField;
        RebuildLegend();
        StatusMessage = $"Renderer {mode}: {layer.Name}";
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

    private void RebuildLayerItems()
    {
        LayerItems.Clear();
        foreach (DrawingLayer layer in Document.Layers.OrderByDescending(l => l.DrawOrder))
        {
            var item = new DrawingLayerListItem(layer);
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(DrawingLayerListItem.Opacity) or nameof(DrawingLayerListItem.IsVisible))
                    RequestMapInvalidate();
            };
            LayerItems.Add(item);
        }

        MarkActiveLayer();
        RebuildLegend();
    }

    private void MarkActiveLayer()
    {
        foreach (DrawingLayerListItem item in LayerItems)
            item.IsSelected = item.Id == Document.ActiveLayerId;
    }

    private void SetSnapFlag(SnapModeFlags flag, bool enabled)
    {
        if (enabled) Document.SnapModes |= flag;
        else Document.SnapModes &= ~flag;
    }

    private void RefreshBoundProps()
    {
        OnPropertyChanged(nameof(ShowAxes));
        OnPropertyChanged(nameof(ShowGrid));
        OnPropertyChanged(nameof(PreviewPointsOnly));
        OnPropertyChanged(nameof(WmsEnabled));
        OnPropertyChanged(nameof(WmsUrl));
        OnPropertyChanged(nameof(WmsLayers));
        OnPropertyChanged(nameof(WmsOpacity));
        OnPropertyChanged(nameof(SnapTolerancePixels));
        OnPropertyChanged(nameof(SnapEndpoint));
        OnPropertyChanged(nameof(SnapMidpoint));
        OnPropertyChanged(nameof(SnapIntersection));
        OnPropertyChanged(nameof(SnapPerpendicular));
        OnPropertyChanged(nameof(SnapParallel));
        OnPropertyChanged(nameof(SnapPoint));
        OnPropertyChanged(nameof(CrsText));
    }

    private void PushUndo() => _undoStack.PushBeforeChange(Document);

    private static bool TryParsePoint(SurveyPoint sp, out MapVertex v)
    {
        v = new MapVertex();
        if (!double.TryParse(sp.X.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double x))
            return false;
        if (!double.TryParse(sp.Y.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
            return false;
        v = new MapVertex(x, y);
        return true;
    }

    private List<MapVertex> ProjectPointVertices()
    {
        var list = new List<MapVertex>();
        foreach (SurveyPoint sp in ProjectPoints)
        {
            if (TryParsePoint(sp, out MapVertex v))
                list.Add(v);
        }

        return list;
    }
}
