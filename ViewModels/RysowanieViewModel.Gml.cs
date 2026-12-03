using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    public ObservableCollection<GmlObjectDefinition> ObjectCatalogItems { get; } = new();
    public ObservableCollection<MapSymbolDefinition> SymbolCatalogItems { get; } = new();

    private GmlDatabaseKind _objectDatabaseFilter = GmlDatabaseKind.Bdot;
    public GmlDatabaseKind ObjectDatabaseFilter
    {
        get => _objectDatabaseFilter;
        set
        {
            if (!SetProperty(ref _objectDatabaseFilter, value)) return;
            RebuildObjectCatalog();
            ActivateLayerForDatabase(value);
        }
    }

    private GmlObjectDefinition? _selectedObjectDefinition;
    public GmlObjectDefinition? SelectedObjectDefinition
    {
        get => _selectedObjectDefinition;
        set
        {
            if (!SetProperty(ref _selectedObjectDefinition, value)) return;
            PendingObjectCode = value?.Code ?? "";
            OnPropertyChanged(nameof(PendingObjectCode));
        }
    }

    private string _pendingObjectCode = "";
    public string PendingObjectCode
    {
        get => _pendingObjectCode;
        set => SetProperty(ref _pendingObjectCode, value ?? "");
    }

    private string _pendingSymbolCode = "NORTH";
    public string PendingSymbolCode
    {
        get => _pendingSymbolCode;
        set => SetProperty(ref _pendingSymbolCode, value ?? "");
    }

    private bool _drawAsGmlObject = true;
    /// <summary>
    /// Gdy true i warstwa jest bazą GML — nowy obiekt dostaje kod/atrybuty rozporządzenia.
    /// Gdy false lub warstwa własna — linia/tekst bez obiektu bazy.
    /// </summary>
    public bool DrawAsGmlObject
    {
        get => _drawAsGmlObject;
        set => SetProperty(ref _drawAsGmlObject, value);
    }

    private string _gmlSchemaStatus = "Schematy GUGiK: nie sprawdzono.";
    public string GmlSchemaStatus
    {
        get => _gmlSchemaStatus;
        set => SetProperty(ref _gmlSchemaStatus, value);
    }

    public bool GmlSchemaUpdateAvailable { get; private set; }

    private bool _gmlDiffKeepLocalOnConflict = true;
    /// <summary>
    /// Przy imporcie GML różnicowym: true = zachowaj lokalne edycje przy konflikcie; false = zastąp z pliku.
    /// </summary>
    public bool GmlDiffKeepLocalOnConflict
    {
        get => _gmlDiffKeepLocalOnConflict;
        set
        {
            if (!SetProperty(ref _gmlDiffKeepLocalOnConflict, value)) return;
            OnPropertyChanged(nameof(GmlDiffStatusSummary));
        }
    }

    public string GmlDiffStatusSummary
    {
        get
        {
            int inserts = Document.Entities.Count(e =>
                GmlChangeTracking.GetOperation(e) == GmlChangeOperation.Insert);
            int updates = Document.Entities.Count(e =>
                GmlChangeTracking.GetOperation(e) == GmlChangeOperation.Update);
            int deletes = Document.DeletedGmlEntities.Count;
            string baseline = string.IsNullOrWhiteSpace(Document.GmlDiffBaselineUtc)
                ? "brak bazy"
                : Document.GmlDiffBaselineUtc!;
            return $"GML różnicowy: +{inserts} / ~{updates} / −{deletes} (baza: {baseline})";
        }
    }

    public IReadOnlyList<GmlDatabaseKind> DatabaseFilterOptions { get; } =
    [
        GmlDatabaseKind.Bdot,
        GmlDatabaseKind.Gesut,
        GmlDatabaseKind.Egib,
        GmlDatabaseKind.Dzialki,
        GmlDatabaseKind.Custom
    ];

    private void InitGmlUi()
    {
        foreach (MapSymbolDefinition s in MapSymbolCatalog.All)
            SymbolCatalogItems.Add(s);
        RebuildObjectCatalog();
        SelectedObjectDefinition = ObjectCatalogItems.FirstOrDefault();
        _ = CheckGmlSchemaOnOpenAsync();
    }

    private void RebuildObjectCatalog()
    {
        ObjectCatalogItems.Clear();
        IEnumerable<GmlObjectDefinition> items = ObjectDatabaseFilter == GmlDatabaseKind.Custom
            ? []
            : GmlObjectCatalog.ForDatabase(ObjectDatabaseFilter);
        foreach (GmlObjectDefinition def in items)
            ObjectCatalogItems.Add(def);
        if (SelectedObjectDefinition is null ||
            ObjectCatalogItems.All(o => o.Code != SelectedObjectDefinition.Code))
            SelectedObjectDefinition = ObjectCatalogItems.FirstOrDefault();
    }

    private void ActivateLayerForDatabase(GmlDatabaseKind kind)
    {
        if (kind == GmlDatabaseKind.Custom)
        {
            DrawingLayer? sketch = Document.Layers.FirstOrDefault(l =>
                l.AllowsFreeGeometry && !l.IsProjectPointsLayer);
            if (sketch is not null)
            {
                Document.ActiveLayerId = sketch.Id;
                MarkActiveLayer();
            }

            return;
        }

        DrawingLayer? layer = Document.FindGmlLayer(kind);
        if (layer is null) return;
        Document.ActiveLayerId = layer.Id;
        MarkActiveLayer();
    }

    public async Task CheckGmlSchemaOnOpenAsync(CancellationToken cancellationToken = default)
    {
        GmlSchemaCheckResult result = await GmlSchemaUpdateChecker.CheckAsync(cancellationToken).ConfigureAwait(true);
        GmlSchemaUpdateAvailable = result.UpdateAvailable;
        GmlSchemaStatus = result.Message;
        OnPropertyChanged(nameof(GmlSchemaUpdateAvailable));
        if (result.UpdateAvailable)
            StatusMessage = result.Message;
    }

    public void ImportGml(string path)
    {
        List<DrawingLayerMapping>? mappings = ImportMappings.Count > 0 ? ImportMappings.ToList() : null;
        (List<DrawingEntity> entities, List<DrawingParcel> parcels, List<string> layers, GmlDatabaseKind detected) =
            DrawingGmlExchange.Import(path, mappings);
        PushUndo();
        EnsureGmlLayersPresent();
        EnsureLayersForImport(layers, entities);
        RemapEntityLayers(entities);
        AssignGmlLayers(entities, parcels, detected);
        DrawingGmlDifferentialExchange.MarkImportedAsBaseline(Document, entities);
        Document.Entities.AddRange(entities);
        Document.Parcels.AddRange(parcels);
        RefreshGmlDiffStatus();
        StatusMessage =
            $"Import GML ({detected}): {entities.Count} obiektów, {parcels.Count} działek → warstwy {string.Join(", ", layers)}.";
        FitToContent();
    }

    public void ExportGml(string path, GmlDatabaseKind? onlyDatabase = null)
    {
        DrawingGmlExchange.Export(path, Document, onlyDatabase);
        string scope = onlyDatabase is null ? "wszystkie bazy" : onlyDatabase.Value.ToString();
        StatusMessage = $"Eksport GML ({scope}): {path}";
    }

    /// <summary>
    /// Import GML różnicowy — scala nowy plik z ODGiK z mapą (nowe / zmienione / usunięte / konflikty).
    /// </summary>
    public void ImportGmlDifferential(string path)
    {
        List<DrawingLayerMapping>? mappings = ImportMappings.Count > 0 ? ImportMappings.ToList() : null;
        var policy = GmlDiffKeepLocalOnConflict
            ? DrawingGmlDifferentialExchange.ConflictPolicy.KeepLocal
            : DrawingGmlDifferentialExchange.ConflictPolicy.ReplaceWithIncoming;

        PushUndo();
        EnsureGmlLayersPresent();

        (List<DrawingEntity> incoming, List<DrawingParcel> parcels, List<string> layers, GmlDatabaseKind detected) =
            DrawingGmlExchange.Import(path, mappings);
        EnsureLayersForImport(layers, incoming);
        RemapEntityLayers(incoming);
        AssignGmlLayers(incoming, parcels, detected);

        DrawingGmlDifferentialExchange.DiffImportResult result =
            DrawingGmlDifferentialExchange.ImportParsedInto(
                Document, incoming, parcels, layers, detected, policy);

        RefreshGmlDiffStatus();
        StatusMessage = result.Summary;
        FitToContent();
        RequestMapInvalidate();
    }

    /// <summary>Eksport GML różnicowy — tylko obiekty I/U/D od bazy / daty modyfikacji.</summary>
    public void ExportGmlDifferential(string path, GmlDatabaseKind? onlyDatabase = null)
    {
        DrawingGmlDifferentialExchange.DiffExportResult result =
            DrawingGmlDifferentialExchange.Export(path, Document, onlyDatabase);
        string scope = onlyDatabase is null ? "wszystkie bazy" : onlyDatabase.Value.ToString();
        StatusMessage =
            $"Eksport GML różnicowy ({scope}): I={result.Inserted}, U={result.Updated}, D={result.Deleted} → {path}";
        RefreshGmlDiffStatus();
    }

    /// <summary>Ustawia bieżący stan mapy jako bazę dla kolejnego eksportu różnicowego.</summary>
    public void ResetGmlDiffBaseline()
    {
        PushUndo();
        foreach (DrawingEntity e in Document.Entities)
        {
            if (GmlChangeTracking.IsRegulatoryEntity(e, Document))
                GmlChangeTracking.MarkUnchanged(e);
        }

        Document.DeletedGmlEntities.Clear();
        Document.GmlDiffBaselineUtc = GmlChangeTracking.FormatUtc(DateTime.UtcNow);
        RefreshGmlDiffStatus();
        StatusMessage = "Ustawiono bazę GML różnicowego (bez lokalnych I/U/D).";
    }

    internal void RefreshGmlDiffStatus() => OnPropertyChanged(nameof(GmlDiffStatusSummary));

    /// <summary>Oznacza edycję geometrii/atrybutów obiektu bazy jako Update (lub zostawia Insert).</summary>
    internal void MarkGmlEntityEdited(DrawingEntity entity)
    {
        if (!GmlChangeTracking.IsRegulatoryEntity(entity, Document))
            return;
        GmlChangeTracking.MarkUpdate(entity);
        RefreshGmlDiffStatus();
    }

    public void AddCustomSketchLayer(string? name = null)
    {
        PushUndo();
        int order = Document.Layers.Count == 0 ? 1 : Document.Layers.Max(l => l.DrawOrder) + 1;
        var layer = new DrawingLayer
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Szkic " + DateTime.Now.ToString("HHmmss") : name.Trim(),
            GeometryKind = DrawingGeometryKind.Mixed,
            DrawOrder = order,
            GmlDatabase = GmlDatabaseKind.Custom,
            AllowsFreeGeometry = true,
            GroupId = "szkic",
            GroupName = "Warstwy własne",
            Style = new DrawingStyle { StrokeColor = "#90A4AE", StrokeWidth = 1.2 }
        };
        Document.Layers.Add(layer);
        Document.ActiveLayerId = layer.Id;
        RebuildLayerItems();
        DrawAsGmlObject = false;
        StatusMessage = $"Warstwa własna „{layer.Name}” — linie/tekst bez obiektów bazy.";
        RequestMapInvalidate();
    }

    private void EnsureGmlLayersPresent() => DrawingDocumentStore.EnsureDefaults(Document);

    private void AssignGmlLayers(
        List<DrawingEntity> entities, List<DrawingParcel> parcels, GmlDatabaseKind detectedFallback)
    {
        foreach (DrawingEntity entity in entities)
        {
            GmlDatabaseKind db = detectedFallback;
            if (entity.Attributes.TryGetValue("baza", out string? baza) &&
                Enum.TryParse(baza, true, out GmlDatabaseKind parsed))
                db = parsed;
            else if (!string.IsNullOrWhiteSpace(entity.ObjectCode))
            {
                GmlObjectDefinition? def = GmlObjectCatalog.Find(entity.ObjectCode);
                if (def is not null) db = def.Database;
            }
            else if (entity.Attributes.TryGetValue("gmlElement", out string? el))
                db = GmlObjectCatalog.DetectDatabaseFromFeature(el,
                    entity.Attributes.GetValueOrDefault("gmlNamespace"));

            if (entity.Attributes.TryGetValue("sourceLayer", out string? src) &&
                src.Contains("Dział", StringComparison.OrdinalIgnoreCase))
                db = GmlDatabaseKind.Dzialki;

            DrawingLayer? layer = Document.FindGmlLayer(db)
                                  ?? Document.Layers.FirstOrDefault(l =>
                                      l.Name.Equals(GmlObjectCatalog.LayerNameFor(db),
                                          StringComparison.OrdinalIgnoreCase));
            if (layer is not null)
                entity.LayerId = layer.Id;
        }

        foreach (DrawingParcel parcel in parcels)
        {
            DrawingLayer? layer = Document.FindGmlLayer(GmlDatabaseKind.Dzialki)
                                  ?? Document.Layers.FirstOrDefault(l =>
                                      l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase));
            if (layer is not null)
                parcel.LayerId = layer.Id;
        }
    }

    /// <summary>Dołącza atrybuty obiektu rozporządzenia albo zostawia geometrię „wolną”.</summary>
    internal void ApplyObjectMetadata(DrawingEntity entity)
    {
        DrawingLayer? layer = Document.FindLayer(entity.LayerId);
        bool regulatory = layer is { GmlDatabase: GmlDatabaseKind.Bdot or GmlDatabaseKind.Gesut
            or GmlDatabaseKind.Egib or GmlDatabaseKind.Dzialki };

        if (!DrawAsGmlObject || layer is { AllowsFreeGeometry: true } && !regulatory)
        {
            entity.Attributes["freeGeometry"] = "true";
            return;
        }

        if (!regulatory && string.IsNullOrWhiteSpace(PendingObjectCode))
        {
            entity.Attributes["freeGeometry"] = "true";
            return;
        }

        GmlObjectDefinition? def = SelectedObjectDefinition
                                   ?? GmlObjectCatalog.Find(PendingObjectCode);
        if (def is null && !string.IsNullOrWhiteSpace(PendingObjectCode))
        {
            entity.ObjectCode = PendingObjectCode.Trim();
            entity.Attributes["kodObiektu"] = entity.ObjectCode;
            entity.Attributes["baza"] = (layer?.GmlDatabase ?? ObjectDatabaseFilter).ToString();
            GmlChangeTracking.MarkInsert(entity);
            RefreshGmlDiffStatus();
            return;
        }

        if (def is null) return;

        entity.ObjectCode = def.Code;
        foreach ((string k, string v) in def.DefaultAttributes)
            entity.Attributes[k] = v;
        entity.Attributes["gmlElement"] = def.GmlElementName;
        if (!string.IsNullOrWhiteSpace(def.NamespaceUri))
            entity.Attributes["gmlNamespace"] = def.NamespaceUri;
        entity.Attributes["baza"] = def.Database.ToString();
        GmlChangeTracking.MarkInsert(entity);

        if (layer is null || layer.GmlDatabase != def.Database)
        {
            DrawingLayer? target = Document.FindGmlLayer(def.Database);
            if (target is not null)
                entity.LayerId = target.Id;
        }

        RefreshGmlDiffStatus();
    }
}
