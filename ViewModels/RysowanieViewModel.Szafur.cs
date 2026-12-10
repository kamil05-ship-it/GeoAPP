using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services.Drawing;
using GeoAPP.Services.Operaty;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    public IReadOnlyList<DrawingSzafurService.PatternOption> SzafurPatternOptions =>
        DrawingSzafurService.PatternOptions;

    public ObservableCollection<PodgikOffice> OfficeOptions { get; } = new(
        PodgikOfficeCatalog.All.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase));

    private DrawingSzafurService.PatternOption _selectedSzafurPattern =
        DrawingSzafurService.PatternOptions.First(p => p.Pattern == SzafurPattern.Diagonal45);

    public DrawingSzafurService.PatternOption SelectedSzafurPattern
    {
        get => _selectedSzafurPattern;
        set
        {
            if (value is null) return;
            if (!SetProperty(ref _selectedSzafurPattern, value)) return;
            StatusMessage = $"Wzór szafury: {value.Label}";
        }
    }

    private PodgikOffice? _selectedOffice;
    public PodgikOffice? SelectedOffice
    {
        get => _selectedOffice;
        set => SetProperty(ref _selectedOffice, value);
    }

    public string? ShapeEditEntityId { get; private set; }
    public int ShapeEditVertexIndex { get; private set; } = -1;
    public bool ShapeEditDragging { get; private set; }

    public void ApplySzafurToSelected()
    {
        if (!Document.Entities.Any(e =>
                e.IsSelected &&
                e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle &&
                e.Vertices.Count >= 3))
        {
            StatusMessage = "Zaznacz poligon/prostokąt, aby edytować szafurę.";
            return;
        }

        PushUndo();
        var result = DrawingSzafurService.ApplyToSelected(Document, SelectedSzafurPattern.Pattern);
        foreach (DrawingEntity e in Document.Entities.Where(e => e.IsSelected))
            MarkGmlEntityEdited(e);
        StatusMessage = result.Summary;
        RequestMapInvalidate();
    }

    public void ClearSzafurOnSelected()
    {
        if (!Document.Entities.Any(e => e.IsSelected && DrawingSzafurService.IsSzafur(e)))
        {
            StatusMessage = "Zaznacz szafurę, aby usunąć wzór.";
            return;
        }

        PushUndo();
        int n = DrawingSzafurService.ClearSelected(Document);
        foreach (DrawingEntity e in Document.Entities.Where(e => e.IsSelected))
            MarkGmlEntityEdited(e);
        StatusMessage = $"Usunięto wzór szafury z {n} obiekt(ów).";
        RequestMapInvalidate();
    }

    public bool BeginSzafurShapeEdit(double sx, double sy)
    {
        MapVertex world = Viewport.ScreenToWorld(sx, sy);
        double tol = Document.SnapTolerancePixels * Viewport.MetersPerPixel;

        DrawingEntity? target = Document.Entities.FirstOrDefault(e =>
            e.IsSelected && DrawingSzafurService.IsSzafur(e));
        if (target is null)
        {
            // klik w szafurę → zaznacz i chwyć wierzchołek
            DrawingEntity? hit = null;
            double best = tol * 2;
            foreach (DrawingEntity e in Document.Entities.Where(DrawingSzafurService.IsSzafur))
            {
                if (Document.FindLayer(e.LayerId) is { IsVisible: false }) continue;
                if (DrawingSzafurService.PointInPolygon(world, e.Vertices) ||
                    DistanceToEntity(e, world) <= best)
                {
                    best = DistanceToEntity(e, world);
                    hit = e;
                }
            }

            if (hit is null)
            {
                StatusMessage = "Edycja kształtu: kliknij szafurę / wierzchołek.";
                return false;
            }

            foreach (DrawingEntity e in Document.Entities)
                e.IsSelected = e.Id == hit.Id;
            target = hit;
        }

        if (!DrawingSzafurService.TryFindNearestVertex(target, world, tol * 1.5, out int idx, out _))
        {
            StatusMessage = "Chwyć uchwyt wierzchołka szafury.";
            ShapeEditEntityId = target.Id;
            ShapeEditVertexIndex = -1;
            ShapeEditDragging = false;
            RequestMapInvalidate();
            return false;
        }

        PushUndo();
        ShapeEditEntityId = target.Id;
        ShapeEditVertexIndex = idx;
        ShapeEditDragging = true;
        StatusMessage = $"Edycja kształtu szafury: wierzchołek {idx + 1}/{target.Vertices.Count}";
        RequestMapInvalidate();
        return true;
    }

    public void UpdateSzafurShapeEdit(double sx, double sy)
    {
        if (!ShapeEditDragging || ShapeEditEntityId is null || ShapeEditVertexIndex < 0)
            return;

        DrawingEntity? entity = Document.Entities.FirstOrDefault(e => e.Id == ShapeEditEntityId);
        if (entity is null) return;

        MapVertex raw = Viewport.ScreenToWorld(sx, sy);
        SnapResult snap = SnapEngine.Snap(raw, Viewport, Document, ProjectPointVertices(), null);
        MapVertex world = snap.Hit ? snap.World : raw;
        DrawingSzafurService.MoveVertex(entity, ShapeEditVertexIndex, world);
        LastSnap = snap;
        CursorWorld = world;
        RequestMapInvalidate();
    }

    public void EndSzafurShapeEdit()
    {
        if (ShapeEditDragging && ShapeEditEntityId is not null)
        {
            DrawingEntity? entity = Document.Entities.FirstOrDefault(e => e.Id == ShapeEditEntityId);
            if (entity is not null)
                MarkGmlEntityEdited(entity);
            StatusMessage = "Zapisano edycję kształtu szafury (modyfikacja GML, jeśli obiekt bazy).";
        }

        ShapeEditDragging = false;
        ShapeEditVertexIndex = -1;
        RequestMapInvalidate();
    }

    public IEnumerable<MapVertex> GetShapeEditGrips()
    {
        DrawingEntity? entity = null;
        if (ShapeEditEntityId is not null)
            entity = Document.Entities.FirstOrDefault(e => e.Id == ShapeEditEntityId);
        entity ??= Document.Entities.FirstOrDefault(e => e.IsSelected && DrawingSzafurService.IsSzafur(e));
        if (entity is null) yield break;
        foreach (MapVertex v in entity.Vertices)
            yield return v;
    }

    public void CreateAutoMapFromProject(string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var result = AutoMapFromProjectService.Create(
            outputDirectory,
            Document,
            ProjectPoints.ToList(),
            projectTitle: string.IsNullOrWhiteSpace(PlotTitle) ? "Mapa z projektu" : PlotTitle,
            officeId: SelectedOffice?.Id,
            dxfVersion: SelectedCadExportVersion.Version);
        StatusMessage = result.Summary + " → " + result.OutputDirectory;
        SaveDrawing();
    }

    private void EnsureSzafuryLayer()
    {
        if (Document.Layers.Any(l => l.Name.Equals("Szafury", StringComparison.OrdinalIgnoreCase)))
            return;

        var layer = new DrawingLayer
        {
            Name = "Szafury",
            GeometryKind = DrawingGeometryKind.Area,
            DrawOrder = 14,
            GmlDatabase = GmlDatabaseKind.Custom,
            AllowsFreeGeometry = true,
            GroupId = "szkic",
            GroupName = "Warstwy własne",
            Style = new DrawingStyle
            {
                StrokeColor = "#90A4AE",
                StrokeWidth = 1.4,
                FillColor = "#3390A4AE",
                FillEnabled = true
            }
        };
        Document.Layers.Add(layer);
        RebuildLayerItems();
    }
}
