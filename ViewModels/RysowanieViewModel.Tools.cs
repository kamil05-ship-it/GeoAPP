using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    public void HandleCanvasMove(double sx, double sy)
    {
        MapVertex raw = Viewport.ScreenToWorld(sx, sy);
        MapVertex? reference = RubberBandVertices.Count > 0 ? RubberBandVertices[^1] : null;
        SnapResult snap = SnapEngine.Snap(raw, Viewport, Document, ProjectPointVertices(), reference);
        LastSnap = snap;
        CursorWorld = snap.Hit ? snap.World : raw;

        if (ToolMode is MapToolMode.Circle or MapToolMode.ArcCenter && RubberBandVertices.Count == 1 && CursorWorld is MapVertex c)
            RubberBandRadius = DrawingGeometry.Distance(RubberBandVertices[0], c);
        else if (ToolMode != MapToolMode.Circle && ToolMode != MapToolMode.ArcCenter)
            RubberBandRadius = null;

        RequestMapInvalidate();
    }

    public void HandleCanvasClick(double sx, double sy, bool ctrl, bool shift)
    {
        MapVertex raw = Viewport.ScreenToWorld(sx, sy);
        MapVertex? reference = RubberBandVertices.Count > 0 ? RubberBandVertices[^1] : null;
        SnapResult snap = SnapEngine.Snap(raw, Viewport, Document, ProjectPointVertices(), reference);
        MapVertex world = snap.Hit ? snap.World : raw;
        LastSnap = snap;
        CursorWorld = world;

        if (Document.PreviewPointsOnly && ToolMode is not (MapToolMode.Select or MapToolMode.Pan))
        {
            StatusMessage = "Tryb podglądu punktów — wyłącz „tylko punkty”, aby rysować.";
            return;
        }

        switch (ToolMode)
        {
            case MapToolMode.Pan:
                return;
            case MapToolMode.Select:
                SelectAt(world, ctrl);
                break;
            case MapToolMode.Line:
                AddVertexAndMaybeCommit(world, 2, DrawingEntityKind.Line);
                break;
            case MapToolMode.Polyline:
                RubberBandVertices.Add(world.Clone());
                RubberBandClosed = false;
                StatusMessage = $"Polilinia: {RubberBandVertices.Count} wierzchołków (Enter=zakończ).";
                break;
            case MapToolMode.Polygon:
                RubberBandVertices.Add(world.Clone());
                RubberBandClosed = true;
                StatusMessage = $"Wielokąt: {RubberBandVertices.Count} (Enter=zamknij, ≥3).";
                break;
            case MapToolMode.Rectangle:
                AddVertexAndMaybeCommitRectangle(world);
                break;
            case MapToolMode.Circle:
                AddCircleClick(world);
                break;
            case MapToolMode.Arc3Point:
                AddArc3Click(world);
                break;
            case MapToolMode.ArcCenter:
                AddArcCenterClick(world);
                break;
            case MapToolMode.Text:
                CommitText(world);
                break;
            case MapToolMode.Dimension:
                AddVertexAndMaybeCommitDimension(world);
                break;
            case MapToolMode.DimensionAngle:
                AddVertexAndMaybeCommitAngleDimension(world);
                break;
            case MapToolMode.Parcel:
                RubberBandVertices.Add(world.Clone());
                RubberBandClosed = true;
                StatusMessage = $"Działka {PendingParcelNumber}: {RubberBandVertices.Count} wierzchołków (Enter=zamknij).";
                break;
            case MapToolMode.Offset:
                ApplyOffsetToSelected();
                break;
            case MapToolMode.Symbol:
                CommitSymbol(world);
                break;
            case MapToolMode.Point:
                RubberBandVertices.Clear();
                RubberBandVertices.Add(world.Clone());
                RubberBandClosed = false;
                StatusMessage = "Punkt GML: Enter/PPM = zapisz + atrybuty.";
                _ = FinishCurrentToolAsync();
                break;
            case MapToolMode.Szafur:
                RubberBandVertices.Add(world.Clone());
                RubberBandClosed = true;
                StatusMessage =
                    $"Szafura ({SelectedSzafurPattern.Label}): {RubberBandVertices.Count} (Enter=zamknij, ≥3).";
                break;
            case MapToolMode.EditSzafurShape:
                // Drag start handled by MapCanvasControl.BeginSzafurShapeEdit
                break;
        }

        RequestMapInvalidate();
    }

    public bool CanFinishCurrentTool()
    {
        return ToolMode switch
        {
            MapToolMode.Polyline => RubberBandVertices.Count >= 2,
            MapToolMode.Polygon => RubberBandVertices.Count >= 3,
            MapToolMode.Szafur => RubberBandVertices.Count >= 3,
            MapToolMode.Parcel => RubberBandVertices.Count >= 3,
            MapToolMode.Point => RubberBandVertices.Count >= 1,
            _ => false
        };
    }

    /// <summary>
    /// Enter / PPM: dla obiektu GML → potwierdzenie zapisu + dialog atrybutów; inaczej commit jak wcześniej.
    /// </summary>
    public async Task FinishCurrentToolAsync()
    {
        if (!CanFinishCurrentTool())
        {
            StatusMessage = "Brak wystarczającej liczby punktów do zakończenia.";
            RequestMapInvalidate();
            return;
        }

        if (ToolMode == MapToolMode.Parcel)
        {
            CommitParcel();
            RequestMapInvalidate();
            return;
        }

        DrawingEntity? draft = BuildDraftEntityFromRubber();
        if (draft is null)
        {
            StatusMessage = "Brak wystarczającej liczby punktów do zakończenia.";
            RequestMapInvalidate();
            return;
        }

        bool wantsGmlPrompt = DrawAsGmlObject &&
                              PromptGmlDrawFinishAsync is not null &&
                              ToolMode is MapToolMode.Polyline or MapToolMode.Polygon or MapToolMode.Point;

        if (wantsGmlPrompt)
        {
            IReadOnlyDictionary<string, string>? attrs =
                await PromptGmlDrawFinishAsync!(draft, SelectedObjectDefinition).ConfigureAwait(true);
            if (attrs is null)
            {
                ClearRubber();
                StatusMessage = "Odrzucono zapis obiektu GML.";
                RequestMapInvalidate();
                return;
            }

            CommitEntity(draft, attrs);
            ClearRubber();
            RequestMapInvalidate();
            return;
        }

        CommitEntity(draft);
        ClearRubber();
        if (ToolMode == MapToolMode.Szafur)
            StatusMessage = $"Dodano szafurę: {SelectedSzafurPattern.Label}";
        RequestMapInvalidate();
    }

    public void FinishCurrentTool() => _ = FinishCurrentToolAsync();

    private DrawingEntity? BuildDraftEntityFromRubber()
    {
        if (ToolMode == MapToolMode.Polyline && RubberBandVertices.Count >= 2)
        {
            return new DrawingEntity
            {
                LayerId = RequireActiveLayerId(),
                Kind = DrawingEntityKind.Polyline,
                Vertices = RubberBandVertices.Select(v => v.Clone()).ToList()
            };
        }

        if (ToolMode == MapToolMode.Polygon && RubberBandVertices.Count >= 3)
        {
            return new DrawingEntity
            {
                LayerId = RequireActiveLayerId(),
                Kind = DrawingEntityKind.Polygon,
                Vertices = RubberBandVertices.Select(v => v.Clone()).ToList()
            };
        }

        if (ToolMode == MapToolMode.Point && RubberBandVertices.Count >= 1)
        {
            return new DrawingEntity
            {
                LayerId = RequireActiveLayerId(),
                Kind = DrawingEntityKind.Point,
                Vertices = [RubberBandVertices[0].Clone()]
            };
        }

        if (ToolMode == MapToolMode.Szafur && RubberBandVertices.Count >= 3)
        {
            EnsureSzafuryLayer();
            return DrawingSzafurService.CreateEntity(
                RequireActiveLayerId(preferName: "Szafury"),
                RubberBandVertices,
                SelectedSzafurPattern.Pattern);
        }

        return null;
    }

    public void CancelCurrentTool(bool keepMode = false)
    {
        ClearRubber();
        SelectionBox = null;
        if (!keepMode)
            StatusMessage = "Anulowano.";
        RequestMapInvalidate();
    }

    public void SetSelectionBox(double x0, double y0, double x1, double y1)
    {
        SelectionBox = NormalizeRect(x0, y0, x1, y1);
    }

    public void FinishSelectionBox(double x0, double y0, double x1, double y1, bool add)
    {
        Rect r = NormalizeRect(x0, y0, x1, y1);
        SelectionBox = null;
        if (r.Width < 3 && r.Height < 3)
            return;

        if (!add)
        {
            foreach (DrawingEntity e in Document.Entities)
                e.IsSelected = false;
        }

        foreach (DrawingEntity entity in Document.Entities)
        {
            if (Document.FindLayer(entity.LayerId) is { IsVisible: false }) continue;
            if (EntityHitsRect(entity, r))
                entity.IsSelected = true;
        }

        // project points in box
        foreach (SurveyPoint sp in ProjectPoints)
        {
            if (!TryParsePoint(sp, out MapVertex v)) continue;
            Point s = Viewport.WorldToScreen(v);
            if (!r.Contains(s)) continue;
            EnsureProjectPointSelection(sp.Number, v, selected: true);
        }

        StatusMessage = $"Zaznaczono: {Document.Entities.Count(e => e.IsSelected)} obiektów.";
        RequestMapInvalidate();
    }

    public void DeleteSelected()
    {
        if (!Document.Entities.Any(e => e.IsSelected) && !Document.Parcels.Any())
        {
            // also allow deleting selected parcels stored as selected via attribute? keep simple: delete selected entities
        }

        PushUndo();
        var selected = Document.Entities.Where(e => e.IsSelected).ToList();
        int gmlDeleted = 0;
        foreach (DrawingEntity e in selected)
        {
            if (GmlChangeTracking.IsRegulatoryEntity(e, Document) &&
                GmlChangeTracking.GetOperation(e) != GmlChangeOperation.Insert)
            {
                // Soft-delete dla eksportu różnicowego (operacja D); Insert usuwamy bez śladu.
                DrawingEntity tomb = e.Clone();
                tomb.IsSelected = false;
                GmlChangeTracking.MarkDelete(tomb);
                Document.DeletedGmlEntities.Add(tomb);
                gmlDeleted++;
            }
        }

        Document.Entities.RemoveAll(e => e.IsSelected);
        RefreshGmlDiffStatus();
        StatusMessage = gmlDeleted > 0
            ? $"Usunięto zaznaczone obiekty (GML D: {gmlDeleted})."
            : "Usunięto zaznaczone obiekty.";
        RequestMapInvalidate();
    }

    public void CopySelected()
    {
        _clipboard = Document.Entities.Where(e => e.IsSelected).Select(e => e.Clone()).ToList();
        foreach (DrawingEntity e in _clipboard)
        {
            e.Id = Guid.NewGuid().ToString("N");
            e.IsSelected = false;
            foreach (MapVertex v in e.Vertices)
            {
                v.X += 2;
                v.Y += 2;
            }
        }

        StatusMessage = $"Skopiowano {_clipboard.Count}. Wklej: Ctrl+V niedostępne w canvas — użyj „Wklej”.";
    }

    public void PasteClipboard()
    {
        if (_clipboard.Count == 0) return;
        PushUndo();
        foreach (DrawingEntity e in Document.Entities)
            e.IsSelected = false;
        foreach (DrawingEntity e in _clipboard)
        {
            DrawingEntity copy = e.Clone();
            copy.Id = Guid.NewGuid().ToString("N");
            copy.IsSelected = true;
            if (GmlChangeTracking.IsRegulatoryEntity(copy, Document))
            {
                copy.Attributes.Remove(GmlChangeTracking.AttrLokalnyId);
                GmlChangeTracking.MarkInsert(copy);
            }

            Document.Entities.Add(copy);
        }

        CopySelected(); // prepare next paste offset again from new selection
        RefreshGmlDiffStatus();
        StatusMessage = "Wklejono obiekty.";
        RequestMapInvalidate();
    }

    public void MoveSelected(double dx, double dy)
    {
        if (!Document.Entities.Any(e => e.IsSelected)) return;
        PushUndo();
        foreach (DrawingEntity e in Document.Entities.Where(e => e.IsSelected))
        {
            foreach (MapVertex v in e.Vertices)
            {
                v.X += dx;
                v.Y += dy;
            }

            MarkGmlEntityEdited(e);
        }

        StatusMessage = $"Przesunięto o ΔX={dx:0.###}, ΔY={dy:0.###}.";
        RequestMapInvalidate();
    }

    public void ApplyOffsetToSelected()
    {
        var targets = Document.Entities.Where(e => e.IsSelected &&
            e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Polygon).ToList();
        if (targets.Count == 0)
        {
            StatusMessage = "Zaznacz linię/polilinię do offsetu.";
            return;
        }

        PushUndo();
        foreach (DrawingEntity e in targets)
        {
            var offset = new DrawingEntity
            {
                LayerId = e.LayerId,
                Kind = e.Kind == DrawingEntityKind.Polygon ? DrawingEntityKind.Polygon : DrawingEntityKind.Polyline,
                Vertices = DrawingGeometry.OffsetPolyline(e.Vertices, OffsetDistance)
            };
            Document.Entities.Add(offset);
        }

        StatusMessage = $"Offset {OffsetDistance:0.###} m.";
        RequestMapInvalidate();
    }

    private void SelectAt(MapVertex world, bool add)
    {
        double tol = Document.SnapTolerancePixels * Viewport.MetersPerPixel;
        DrawingEntity? hit = null;
        double best = tol;

        foreach (DrawingEntity entity in Document.Entities)
        {
            if (Document.FindLayer(entity.LayerId) is { IsVisible: false }) continue;
            double d = DistanceToEntity(entity, world);
            if (d <= best)
            {
                best = d;
                hit = entity;
            }
        }

        SurveyPoint? hitPoint = null;
        foreach (SurveyPoint sp in ProjectPoints)
        {
            if (!TryParsePoint(sp, out MapVertex v)) continue;
            double d = DrawingGeometry.Distance(world, v);
            if (d <= best)
            {
                best = d;
                hit = null;
                hitPoint = sp;
            }
        }

        if (!add)
        {
            foreach (DrawingEntity e in Document.Entities)
                e.IsSelected = false;
        }

        if (hit is not null)
        {
            hit.IsSelected = true;
            StatusMessage = $"Zaznaczono: {hit.Kind}";
        }
        else if (hitPoint is not null && TryParsePoint(hitPoint, out MapVertex pv))
        {
            EnsureProjectPointSelection(hitPoint.Number, pv, selected: true);
            StatusMessage = $"Punkt projektu: {hitPoint.Number}";
        }
        else if (!add)
        {
            StatusMessage = "Brak obiektu.";
        }
    }

    private void EnsureProjectPointSelection(string number, MapVertex v, bool selected)
    {
        DrawingEntity? existing = Document.Entities.FirstOrDefault(e =>
            e.Kind == DrawingEntityKind.Point &&
            string.Equals(e.LinkedPointNumber, number, StringComparison.OrdinalIgnoreCase));
        DrawingLayer? layer = Document.Layers.FirstOrDefault(l => l.IsProjectPointsLayer);
        if (existing is null)
        {
            existing = new DrawingEntity
            {
                LayerId = layer?.Id ?? RequireActiveLayerId(),
                Kind = DrawingEntityKind.Point,
                Vertices = [v.Clone()],
                LinkedPointNumber = number,
                Text = number
            };
            Document.Entities.Add(existing);
        }

        existing.IsSelected = selected;
        existing.Vertices = [v.Clone()];
    }

    private void AddVertexAndMaybeCommit(MapVertex world, int needed, DrawingEntityKind kind)
    {
        RubberBandVertices.Add(world.Clone());
        RubberBandClosed = false;
        if (RubberBandVertices.Count >= needed)
        {
            CommitEntity(new DrawingEntity
            {
                LayerId = RequireActiveLayerId(),
                Kind = kind,
                Vertices = RubberBandVertices.Select(v => v.Clone()).ToList()
            });
            ClearRubber();
        }
        else
        {
            StatusMessage = $"{kind}: punkt {RubberBandVertices.Count}/{needed}";
        }
    }

    private void AddVertexAndMaybeCommitRectangle(MapVertex world)
    {
        RubberBandVertices.Add(world.Clone());
        RubberBandClosed = true;
        if (RubberBandVertices.Count < 2)
        {
            StatusMessage = "Prostokąt: wskaż przeciwległy róg.";
            return;
        }

        MapVertex a = RubberBandVertices[0];
        MapVertex b = RubberBandVertices[1];
        var verts = new List<MapVertex>
        {
            new(a.X, a.Y),
            new(a.X, b.Y),
            new(b.X, b.Y),
            new(b.X, a.Y)
        };
        CommitEntity(new DrawingEntity
        {
            LayerId = RequireActiveLayerId(),
            Kind = DrawingEntityKind.Rectangle,
            Vertices = verts
        });
        ClearRubber();
    }

    private void AddVertexAndMaybeCommitDimension(MapVertex world)
    {
        RubberBandVertices.Add(world.Clone());
        if (RubberBandVertices.Count < 2)
        {
            StatusMessage = "Wymiar długości: wskaż drugi punkt.";
            return;
        }

        double len = DrawingGeometry.Distance(RubberBandVertices[0], RubberBandVertices[1]);
        CommitEntity(new DrawingEntity
        {
            LayerId = RequireActiveLayerId(),
            Kind = DrawingEntityKind.Dimension,
            Vertices = RubberBandVertices.Select(v => v.Clone()).ToList(),
            Text = $"{len:0.000} m",
            DimensionKind = "Length"
        });
        ClearRubber();
    }

    /// <summary>Wymiar kątowy: 1=ramię A, 2=wierzchołek, 3=ramię B.</summary>
    private void AddVertexAndMaybeCommitAngleDimension(MapVertex world)
    {
        RubberBandVertices.Add(world.Clone());
        if (RubberBandVertices.Count == 1)
        {
            StatusMessage = "Wymiar kąta: wskaż wierzchołek kąta.";
            return;
        }

        if (RubberBandVertices.Count == 2)
        {
            StatusMessage = "Wymiar kąta: wskaż drugie ramię.";
            return;
        }

        MapVertex a = RubberBandVertices[0];
        MapVertex vertex = RubberBandVertices[1];
        MapVertex b = RubberBandVertices[2];
        double gon = DrawingGeometry.IncludedAngleGon(a, vertex, b);
        double deg = DrawingGeometry.IncludedAngleRadians(a, vertex, b) * 180.0 / Math.PI;
        CommitEntity(new DrawingEntity
        {
            LayerId = RequireActiveLayerId(),
            Kind = DrawingEntityKind.Dimension,
            Vertices = [a.Clone(), vertex.Clone(), b.Clone()],
            Text = $"{gon:0.0000}ᵍ ({deg:0.000}°)",
            DimensionKind = "Angle"
        });
        ClearRubber();
        StatusMessage = $"Wymiar kąta: {gon:0.0000}ᵍ";
    }

    private void AddCircleClick(MapVertex world)
    {
        if (RubberBandVertices.Count == 0)
        {
            RubberBandVertices.Add(world.Clone());
            StatusMessage = "Okrąg: wskaż punkt na obwodzie.";
            return;
        }

        double r = DrawingGeometry.Distance(RubberBandVertices[0], world);
        CommitEntity(new DrawingEntity
        {
            LayerId = RequireActiveLayerId(),
            Kind = DrawingEntityKind.Circle,
            Vertices = [RubberBandVertices[0].Clone()],
            Radius = r
        });
        ClearRubber();
    }

    private void AddArc3Click(MapVertex world)
    {
        RubberBandVertices.Add(world.Clone());
        if (RubberBandVertices.Count < 3)
        {
            StatusMessage = $"Łuk 3P: punkt {RubberBandVertices.Count}/3";
            return;
        }

        if (!DrawingGeometry.TryCircleFrom3Points(RubberBandVertices[0], RubberBandVertices[1], RubberBandVertices[2],
                out MapVertex center, out double radius))
        {
            StatusMessage = "Punkty współliniowe — nie utworzono łuku.";
            ClearRubber();
            return;
        }

        CommitEntity(new DrawingEntity
        {
            LayerId = RequireActiveLayerId(),
            Kind = DrawingEntityKind.Arc,
            Vertices = [center],
            Radius = radius,
            StartAngleDeg = DrawingGeometry.AngleDeg(center, RubberBandVertices[0]),
            EndAngleDeg = DrawingGeometry.AngleDeg(center, RubberBandVertices[2])
        });
        ClearRubber();
    }

    private void AddArcCenterClick(MapVertex world)
    {
        if (RubberBandVertices.Count == 0)
        {
            RubberBandVertices.Add(world.Clone());
            StatusMessage = "Łuk środek: wskaż początek łuku.";
            return;
        }

        if (RubberBandVertices.Count == 1)
        {
            RubberBandVertices.Add(world.Clone());
            RubberBandRadius = DrawingGeometry.Distance(RubberBandVertices[0], world);
            StatusMessage = "Łuk środek: wskaż koniec łuku.";
            return;
        }

        MapVertex center = RubberBandVertices[0];
        double radius = DrawingGeometry.Distance(center, RubberBandVertices[1]);
        CommitEntity(new DrawingEntity
        {
            LayerId = RequireActiveLayerId(),
            Kind = DrawingEntityKind.Arc,
            Vertices = [center.Clone()],
            Radius = radius,
            StartAngleDeg = DrawingGeometry.AngleDeg(center, RubberBandVertices[1]),
            EndAngleDeg = DrawingGeometry.AngleDeg(center, world)
        });
        ClearRubber();
    }

    private void CommitText(MapVertex world)
    {
        DrawingLayer? active = Document.ActiveLayer();
        string layerId = active is { AllowsFreeGeometry: true } || !DrawAsGmlObject
            ? RequireActiveLayerId()
            : RequireActiveLayerId(preferName: "Teksty");
        CommitEntity(new DrawingEntity
        {
            LayerId = layerId,
            Kind = DrawingEntityKind.Text,
            Vertices = [world.Clone()],
            Text = PendingText,
            TextHeight = Document.FindLayer(layerId)?.Style.TextHeight ?? 2.5
        });
    }

    private void CommitSymbol(MapVertex world)
    {
        MapSymbolDefinition? def = MapSymbolCatalog.Find(PendingSymbolCode);
        string code = string.IsNullOrWhiteSpace(PendingSymbolCode) ? "NORTH" : PendingSymbolCode.Trim();
        string glyph = def?.Glyph ?? "Circle";
        double size = def?.DefaultSizeMeters ?? 5;

        DrawingLayer? target = null;
        if (def?.PreferredDatabase is GmlDatabaseKind preferred)
            target = Document.FindGmlLayer(preferred);
        target ??= Document.Layers.FirstOrDefault(l =>
            l.Name.Equals("Symbole", StringComparison.OrdinalIgnoreCase));
        target ??= Document.ActiveLayer();

        var entity = new DrawingEntity
        {
            LayerId = target?.Id ?? RequireActiveLayerId(),
            Kind = DrawingEntityKind.Symbol,
            Vertices = [world.Clone()],
            SymbolCode = code,
            Text = def?.DisplayName ?? code,
            TextHeight = size,
            Attributes =
            {
                ["symbolCode"] = code,
                ["glyph"] = glyph
            }
        };
        if (target?.Style is { } style)
            style.Symbol = glyph;

        CommitEntity(entity);
        StatusMessage = $"Symbol {code} na warstwie {target?.Name ?? "?"}";
    }

    private void CommitParcel()
    {
        double snapTol = Math.Max(0.01, Document.SnapTolerancePixels * Viewport.MetersPerPixel);
        ParcelTopology.SnapResult snapped = ParcelTopology.SnapSharedVertices(
            RubberBandVertices, Document.Parcels, snapTol);
        IReadOnlyList<MapVertex> ring = snapped.Vertices;

        if (!ParcelTopology.TryValidateParcelRing(ring, out string error))
        {
            StatusMessage = error;
            return;
        }

        DrawingLayer? parcelLayer = Document.Layers.FirstOrDefault(l =>
            l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase)) ?? Document.ActiveLayer();
        var linked = new List<string?>();
        foreach (MapVertex v in ring)
        {
            string? num = null;
            double best = snapTol;
            foreach (SurveyPoint sp in ProjectPoints)
            {
                if (!TryParsePoint(sp, out MapVertex pv)) continue;
                double d = DrawingGeometry.Distance(v, pv);
                if (d <= best)
                {
                    best = d;
                    num = sp.Number;
                }
            }

            linked.Add(num);
        }

        PushUndo();
        Document.Parcels.Add(new DrawingParcel
        {
            Number = PendingParcelNumber,
            LayerId = parcelLayer?.Id ?? RequireActiveLayerId(),
            Vertices = ring.Select(v => v.Clone()).ToList(),
            LinkedPointNumbers = linked
        });
        ClearRubber();
        string topo = snapped.SnappedCount > 0 ? $" {snapped.Message}" : "";
        StatusMessage = $"Dodano działkę {PendingParcelNumber}.{topo}";
    }

    private void CommitEntity(
        DrawingEntity entity,
        IReadOnlyDictionary<string, string>? attributeOverrides = null)
    {
        ApplyObjectMetadata(entity, attributeOverrides);
        PushUndo();
        Document.Entities.Add(entity);
        string suffix = string.IsNullOrWhiteSpace(entity.ObjectCode)
            ? (entity.Attributes.ContainsKey("freeGeometry") ? " (bez obiektu bazy)" : "")
            : $" [{entity.ObjectCode}]";
        if (entity.Kind == DrawingEntityKind.Symbol)
            suffix = $" [{entity.SymbolCode}]";
        StatusMessage = $"Dodano: {entity.Kind}{suffix}";
    }

    private void ClearRubber()
    {
        RubberBandVertices.Clear();
        RubberBandClosed = false;
        RubberBandRadius = null;
    }

    private string RequireActiveLayerId(string? preferName = null)
    {
        if (preferName is not null)
        {
            DrawingLayer? preferred = Document.Layers.FirstOrDefault(l =>
                l.Name.Equals(preferName, StringComparison.OrdinalIgnoreCase) && !l.IsProjectPointsLayer);
            if (preferred is not null)
            {
                Document.ActiveLayerId = preferred.Id;
                MarkActiveLayer();
                return preferred.Id;
            }
        }

        DrawingLayer? active = Document.ActiveLayer();
        if (active is null || active.IsProjectPointsLayer || active.IsLocked)
        {
            active = Document.Layers.FirstOrDefault(l => !l.IsProjectPointsLayer && !l.IsLocked)
                     ?? throw new InvalidOperationException("Brak warstwy do rysowania.");
            Document.ActiveLayerId = active.Id;
            MarkActiveLayer();
        }

        return active.Id;
    }

    private static Rect NormalizeRect(double x0, double y0, double x1, double y1)
    {
        double left = Math.Min(x0, x1);
        double top = Math.Min(y0, y1);
        return new Rect(left, top, Math.Abs(x1 - x0), Math.Abs(y1 - y0));
    }

    private bool EntityHitsRect(DrawingEntity entity, Rect r)
    {
        foreach (MapVertex v in entity.Vertices)
        {
            if (r.Contains(Viewport.WorldToScreen(v)))
                return true;
        }

        return false;
    }

    private double DistanceToEntity(DrawingEntity entity, MapVertex world)
    {
        switch (entity.Kind)
        {
            case DrawingEntityKind.Point:
            case DrawingEntityKind.Text:
            case DrawingEntityKind.Symbol:
                return entity.Vertices.Count == 0
                    ? double.PositiveInfinity
                    : DrawingGeometry.Distance(world, entity.Vertices[0]);
            case DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double radius:
                return Math.Abs(DrawingGeometry.Distance(world, entity.Vertices[0]) - radius);
            default:
            {
                double best = double.PositiveInfinity;
                foreach ((MapVertex a, MapVertex b) in DrawingGeometry.EnumerateSegments(entity))
                {
                    MapVertex p = DrawingGeometry.ProjectPointOntoSegment(world, a, b);
                    best = Math.Min(best, DrawingGeometry.Distance(world, p));
                }

                return best;
            }
        }
    }
}
