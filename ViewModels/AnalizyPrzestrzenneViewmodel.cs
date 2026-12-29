using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel : ViewModelBase
{
    private readonly string _projectPath;

    public event EventHandler? MapInvalidated;

    public MapViewport Viewport { get; } = new();
    public DrawingDocument Document { get; private set; } = DrawingDocument.CreateDefault();
    public ObservableCollection<SurveyPoint> ProjectPoints { get; } = new();
    public ObservableCollection<AnalysisResultRow> Results { get; } = new();

    public HashSet<string> HighlightedEntityIds { get; } = new(StringComparer.Ordinal);
    public HashSet<string> HighlightedParcelIds { get; } = new(StringComparer.Ordinal);
    public HashSet<string> HighlightedPointNumbers { get; } = new(StringComparer.OrdinalIgnoreCase);

    private AnalysisToolMode _toolMode = AnalysisToolMode.Pan;
    public AnalysisToolMode ToolMode
    {
        get => _toolMode;
        set
        {
            if (!SetProperty(ref _toolMode, value)) return;
            StatusMessage = ToolHint(value);
            RequestMapInvalidate();
        }
    }

    private string _statusMessage = "Analizy przestrzenne — wczytaj projekt z rysunkiem i punktami.";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private string _crsText = "CRS: —";
    public string CrsText
    {
        get => _crsText;
        private set => SetProperty(ref _crsText, value);
    }

    private string _scaleText = "Skala: —";
    public string ScaleText
    {
        get => _scaleText;
        private set => SetProperty(ref _scaleText, value);
    }

    private string _summaryText = "Brak wyników.";
    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    private double _rangeDistanceMeters = 50;
    public double RangeDistanceMeters
    {
        get => _rangeDistanceMeters;
        set => SetProperty(ref _rangeDistanceMeters, Math.Max(0.001, value));
    }

    private AnalysisResultRow? _selectedResult;
    public AnalysisResultRow? SelectedResult
    {
        get => _selectedResult;
        set
        {
            if (!SetProperty(ref _selectedResult, value)) return;
            ApplyHighlightFromSelection(value);
        }
    }

    public MapVertex? CursorWorld { get; private set; }

    public AnalizyPrzestrzenneViewModel(string? projectPath = null)
    {
        _projectPath = projectPath ?? "";
        ReloadFromProject();
    }

    public void ReloadFromProject()
    {
        ClearHighlights();
        Results.Clear();
        ProjectPoints.Clear();

        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
        {
            Document = DrawingDocument.CreateDefault();
            CrsText = "CRS: (brak projektu)";
            StatusMessage = "Brak otwartego projektu — otwórz/zapisz projekt, aby analizować rysunek i punkty.";
            SummaryText = "Brak danych.";
            RebuildLayerOptions();
            RefreshDisplayLists();
            RequestMapInvalidate();
            return;
        }

        try
        {
            Document = DrawingDocumentStore.LoadFromProject(_projectPath);
            DrawingDocumentStore.EnsureDefaults(Document);

            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            foreach (SurveyPoint p in data.Points)
                ProjectPoints.Add(p);

            if (data.Points.Length > 0 && !string.IsNullOrWhiteSpace(data.Points[0].CrsCode))
                Document.CrsCode = data.Points[0].CrsCode;

            CrsText = $"CRS: {Document.CrsCode}";
            StatusMessage =
                $"Wczytano rysunek: {Document.Entities.Count} obiektów, {Document.Parcels.Count} działek, {ProjectPoints.Count} punktów.";
            SummaryText = StatusMessage;
            RebuildLayerOptions();
            RefreshDisplayLists();
            FitToContent();
        }
        catch (Exception ex)
        {
            Document = DrawingDocument.CreateDefault();
            StatusMessage = $"Nie udało się wczytać danych projektu: {ex.Message}";
            SummaryText = StatusMessage;
            RefreshDisplayLists();
        }

        RequestMapInvalidate();
    }

    public IEnumerable<DrawingLayer> OrderedVisibleLayers() =>
        Document.Layers.Where(l => l.IsVisible).OrderBy(l => l.DrawOrder);

    public IEnumerable<(string Number, MapVertex Point, bool Highlighted)> GetProjectPointMarkers()
    {
        foreach (SurveyPoint sp in ProjectPoints)
        {
            if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
            yield return (sp.Number, v, HighlightedPointNumbers.Contains(sp.Number));
        }
    }

    public void SetPixelSize(double w, double h)
    {
        Viewport.SetPixelSize(w, h);
        UpdateScaleText();
    }

    public void ZoomAt(double factor, double sx, double sy)
    {
        Viewport.ZoomAt(factor, sx, sy);
        UpdateScaleText();
        RequestMapInvalidate();
    }

    public void PanPixels(double dx, double dy)
    {
        Viewport.PanPixels(dx, dy);
        RequestMapInvalidate();
    }

    public void FitToContent()
    {
        var verts = new List<MapVertex>();
        foreach (DrawingEntity e in Document.Entities)
            verts.AddRange(e.Vertices);
        foreach (DrawingParcel p in Document.Parcels)
            verts.AddRange(p.Vertices);
        foreach (SurveyPoint sp in ProjectPoints)
        {
            if (SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v))
                verts.Add(v);
        }

        if (DrawingGeometry.TryGetExtent(verts, out double minX, out double minY, out double maxX, out double maxY))
            Viewport.FitToExtent(minX, minY, maxX, maxY);
        else if (Document.SavedCenterX is double cx && Document.SavedCenterY is double cy &&
                 Document.SavedMetersPerPixel is double mpp)
            Viewport.SetView(cx, cy, mpp);

        UpdateScaleText();
        RequestMapInvalidate();
    }

    public void HandleCursorMove(double sx, double sy)
    {
        CursorWorld = Viewport.ScreenToWorld(sx, sy);
        RequestMapInvalidate();
    }

    public void HandleCanvasClick(double sx, double sy)
    {
        MapVertex world = Viewport.ScreenToWorld(sx, sy);
        CursorWorld = world;
        double tol = Math.Max(0.05, Viewport.MetersPerPixel * 8);

        switch (ToolMode)
        {
            case AnalysisToolMode.MeasurePick:
                PickMeasure(world, tol);
                break;
            case AnalysisToolMode.NearestPoint:
                RunNearestAt(world);
                break;
            case AnalysisToolMode.SelectInPolygon:
                PickSelectInPolygon(world, tol);
                break;
            case AnalysisToolMode.SelectWithinRange:
                RunWithinRangeAt(world);
                break;
            default:
                break;
        }

        RequestMapInvalidate();
    }

    public void RunMeasureLengths()
    {
        var rows = SpatialAnalysisEngine.MeasureLineLengths(Document);
        SetResults(rows, $"Zmierzono długości: {rows.Count} odcinków/polilinii.");
    }

    public void RunMeasureAreas()
    {
        var rows = SpatialAnalysisEngine.MeasurePolygonAreas(Document);
        SetResults(rows, $"Powierzchnie/obwody: {rows.Count(r => r.Category == "Powierzchnia")} poligonów.");
    }

    public void RunParcelReport()
    {
        var rows = SpatialAnalysisEngine.ParcelReport(Document);
        SetResults(rows, rows.Count == 0
            ? "Brak działek na rysunku — dodaj je w module Rysowanie."
            : $"Raport działek: {rows.Count} pozycji (P [m²]).");
    }

    public void RunMeasureAll()
    {
        var rows = new List<AnalysisResultRow>();
        rows.AddRange(SpatialAnalysisEngine.MeasureLineLengths(Document));
        rows.AddRange(SpatialAnalysisEngine.MeasurePolygonAreas(Document));
        rows.AddRange(SpatialAnalysisEngine.ParcelReport(Document));
        SetResults(rows, $"Pomiary zbiorcze: {rows.Count} wierszy.");
    }

    public void ClearResults()
    {
        Results.Clear();
        ClearHighlights();
        SummaryText = "Wyczyszczono wyniki.";
        StatusMessage = SummaryText;
        RequestMapInvalidate();
    }

    public void ExportResultsCsv(string filePath)
    {
        AnalysisTableExporter.ExportCsv(filePath, Results);
        StatusMessage = $"Zapisano CSV: {Path.GetFileName(filePath)} ({Results.Count} wierszy).";
    }

    public void ExportResultsXlsx(string filePath)
    {
        AnalysisTableExporter.ExportXlsx(filePath, Results);
        StatusMessage = $"Zapisano XLSX: {Path.GetFileName(filePath)} ({Results.Count} wierszy).";
    }

    /// <summary>Zapisuje wyróżnione wyniki jako warstwę wynikową w rysunku projektu.</summary>
    public void SaveResultLayerToDrawing()
    {
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
        {
            StatusMessage = "Brak projektu — nie można zapisać warstwy wynikowej.";
            return;
        }

        var highlightEntities = Document.Entities
            .Where(e => HighlightedEntityIds.Contains(e.Id))
            .Select(e => e.Clone())
            .ToList();
        var highlightParcels = Document.Parcels
            .Where(p => HighlightedParcelIds.Contains(p.Id))
            .ToList();

        if (highlightEntities.Count == 0 && highlightParcels.Count == 0 && HighlightedPointNumbers.Count == 0)
        {
            // Jeśli nic nie wyróżniono — zapisz wszystkie obiekty z bieżących wyników
            foreach (AnalysisResultRow row in Results)
            {
                if (!string.IsNullOrEmpty(row.EntityId))
                {
                    DrawingEntity? e = Document.Entities.FirstOrDefault(x => x.Id == row.EntityId);
                    if (e is not null && highlightEntities.All(h => h.Id != e.Id))
                        highlightEntities.Add(e.Clone());
                }

                if (!string.IsNullOrEmpty(row.ParcelId))
                {
                    DrawingParcel? p = Document.Parcels.FirstOrDefault(x => x.Id == row.ParcelId);
                    if (p is not null && highlightParcels.All(h => h.Id != p.Id))
                        highlightParcels.Add(p);
                }
            }
        }

        if (highlightEntities.Count == 0 && highlightParcels.Count == 0 && HighlightedPointNumbers.Count == 0)
        {
            StatusMessage = "Brak geometrii do zapisania — uruchom analizę.";
            return;
        }

        try
        {
            DrawingDocument doc = DrawingDocumentStore.LoadFromProject(_projectPath);
            DrawingDocumentStore.EnsureDefaults(doc);

            DrawingLayer? layer = doc.Layers.FirstOrDefault(l =>
                l.Name.Equals("Wyniki analiz", StringComparison.OrdinalIgnoreCase));
            if (layer is null)
            {
                layer = new DrawingLayer
                {
                    Name = "Wyniki analiz",
                    GeometryKind = DrawingGeometryKind.Mixed,
                    DrawOrder = 50,
                    Style = new DrawingStyle
                    {
                        StrokeColor = "#FF9800",
                        StrokeWidth = 2.2,
                        FillColor = "#55FF9800",
                        FillEnabled = true
                    }
                };
                doc.Layers.Add(layer);
            }

            // Usuń poprzednie encje tej warstwy
            doc.Entities.RemoveAll(e => e.LayerId == layer.Id);

            foreach (DrawingEntity src in highlightEntities)
            {
                DrawingEntity copy = src.Clone();
                copy.Id = Guid.NewGuid().ToString("N");
                copy.LayerId = layer.Id;
                copy.IsSelected = false;
                doc.Entities.Add(copy);
            }

            foreach (DrawingParcel parcel in highlightParcels)
            {
                doc.Entities.Add(new DrawingEntity
                {
                    LayerId = layer.Id,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = parcel.Vertices.Select(v => v.Clone()).ToList(),
                    Text = parcel.Number,
                    ObjectCode = "ANALIZA_DZIALKA"
                });
            }

            foreach (string num in HighlightedPointNumbers)
            {
                SurveyPoint? sp = ProjectPoints.FirstOrDefault(p =>
                    p.Number.Equals(num, StringComparison.OrdinalIgnoreCase));
                if (sp is null || !SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex pt)) continue;
                doc.Entities.Add(new DrawingEntity
                {
                    LayerId = layer.Id,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [pt],
                    LinkedPointNumber = sp.Number,
                    Text = sp.Number
                });
            }

            DrawingDocumentStore.SaveToProject(_projectPath, doc);
            Document = doc;
            StatusMessage =
                $"Zapisano warstwę „Wyniki analiz”: {highlightEntities.Count + highlightParcels.Count + HighlightedPointNumbers.Count} obiektów.";
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Nie udało się zapisać warstwy wynikowej: {ex.Message}";
        }
    }

    private void PickMeasure(MapVertex world, double tol)
    {
        DrawingParcel? parcel = SpatialAnalysisEngine.HitParcel(Document, world, tol);
        if (parcel is not null)
        {
            AnalysisResultRow? row = SpatialAnalysisEngine.MeasureParcel(parcel, Document);
            if (row is not null)
            {
                SetResults([row], $"Działka {row.Name}: P={row.Value} m².");
                return;
            }
        }

        DrawingEntity? entity = SpatialAnalysisEngine.HitEntity(Document, world, tol);
        if (entity is null)
        {
            StatusMessage = "Nie trafiono obiektu do pomiaru — kliknij linię/poligon/działkę.";
            return;
        }

        var rows = SpatialAnalysisEngine.MeasureEntity(entity, Document).ToList();
        if (rows.Count == 0)
        {
            StatusMessage = $"Obiekt {entity.Kind} nie ma mierzalnej długości/powierzchni.";
            return;
        }

        SetResults(rows, $"Pomiar: {rows[0].Category} = {rows[0].Value} {rows[0].Unit}.");
    }

    private void RunNearestAt(MapVertex world)
    {
        var rows = SpatialAnalysisEngine.NearestProjectPoint(world, ProjectPoints, _ => true).ToList();
        if (rows.Count == 0)
        {
            StatusMessage = "Brak punktów projektu do zapytania „najbliższy”.";
            return;
        }

        SetResults(rows, $"Najbliższy punkt: {rows[0].Name} ({rows[0].Value} m).");
    }

    private void PickSelectInPolygon(MapVertex world, double tol)
    {
        DrawingParcel? parcel = SpatialAnalysisEngine.HitParcel(Document, world, tol);
        IReadOnlyList<MapVertex>? poly = null;
        string label = "";
        string? parcelId = null;
        string? entityId = null;

        if (parcel is not null)
        {
            poly = parcel.Vertices;
            label = $"działka {parcel.Number}";
            parcelId = parcel.Id;
        }
        else
        {
            DrawingEntity? entity = SpatialAnalysisEngine.HitEntity(Document, world, tol);
            if (entity is not null &&
                entity.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle &&
                entity.Vertices.Count >= 3)
            {
                poly = entity.Vertices;
                label = entity.ObjectCode ?? entity.Kind.ToString();
                entityId = entity.Id;
            }
        }

        if (poly is null)
        {
            StatusMessage = "Kliknij poligon lub działkę jako obszar selekcji.";
            return;
        }

        var rows = new List<AnalysisResultRow>();
        rows.AddRange(SpatialAnalysisEngine.SelectPointsInPolygon(poly, ProjectPoints, label));
        rows.AddRange(SpatialAnalysisEngine.SelectEntitiesInPolygon(poly, Document, label)
            .Where(r => r.EntityId != entityId));

        ClearHighlights();
        if (parcelId is not null) HighlightedParcelIds.Add(parcelId);
        if (entityId is not null) HighlightedEntityIds.Add(entityId);
        SetResults(rows, $"W poligonie ({label}): {rows.Count} obiektów.", preserveHighlights: true);
    }

    private void RunWithinRangeAt(MapVertex world)
    {
        string label = $"punkt X={world.X:F2}, Y={world.Y:F2}";
        var rows = SpatialAnalysisEngine.SelectWithinDistance(
            world, RangeDistanceMeters, ProjectPoints, Document, label).ToList();
        SetResults(rows, $"W zasięgu {RangeDistanceMeters:F1} m: {rows.Count} trafień.");
    }

    private void SetResults(IReadOnlyList<AnalysisResultRow> rows, string summary, bool preserveHighlights = false)
    {
        Results.Clear();
        if (!preserveHighlights)
            ClearHighlights();

        foreach (AnalysisResultRow row in rows)
        {
            Results.Add(row);
            if (!string.IsNullOrEmpty(row.EntityId)) HighlightedEntityIds.Add(row.EntityId);
            if (!string.IsNullOrEmpty(row.ParcelId)) HighlightedParcelIds.Add(row.ParcelId);
            if (!string.IsNullOrEmpty(row.PointNumber)) HighlightedPointNumbers.Add(row.PointNumber);
            row.IsHighlighted = true;
        }

        SummaryText = summary;
        StatusMessage = summary;
        SelectedResult = Results.FirstOrDefault();
        RequestMapInvalidate();
    }

    private void ApplyHighlightFromSelection(AnalysisResultRow? row)
    {
        foreach (AnalysisResultRow r in Results)
            r.IsHighlighted = false;

        // Zachowaj wyróżnienie wszystkich wyników na mapie; dodatkowo fokus na wybranym
        if (row is not null)
            row.IsHighlighted = true;

        RequestMapInvalidate();
    }

    private void ClearHighlights()
    {
        HighlightedEntityIds.Clear();
        HighlightedParcelIds.Clear();
        HighlightedPointNumbers.Clear();
    }

    private void UpdateScaleText()
    {
        double scale = Viewport.ScreenScaleDenominator();
        ScaleText = double.IsFinite(scale) ? $"Skala ≈ 1:{scale:0}" : "Skala: —";
    }

    private void RequestMapInvalidate() => MapInvalidated?.Invoke(this, EventArgs.Empty);

    public void RequestMapInvalidatePublic() => RequestMapInvalidate();

    private static string ToolHint(AnalysisToolMode mode) => mode switch
    {
        AnalysisToolMode.Pan => "Pan / zoom — przeglądanie mapy.",
        AnalysisToolMode.MeasurePick => "Kliknij linię, poligon lub działkę, aby zmierzyć.",
        AnalysisToolMode.NearestPoint => "Kliknij na mapie — znajdź najbliższy punkt projektu.",
        AnalysisToolMode.SelectInPolygon => "Kliknij poligon/działkę — wybierz obiekty wewnątrz.",
        AnalysisToolMode.SelectWithinRange => "Kliknij punkt — obiekty w zadanym zasięgu.",
        _ => ""
    };
}
