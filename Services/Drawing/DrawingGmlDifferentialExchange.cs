using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Import / eksport GML różnicowego (BDOT / GESUT / EGiB) — cykl życia GUGiK
/// (I/U/D przez startObiekt, startWersjaObiekt, koniecObiekt, koniecWersjaObiekt).
/// </summary>
public static class DrawingGmlDifferentialExchange
{
    public sealed class DiffImportResult
    {
        public int Inserted { get; init; }
        public int Updated { get; init; }
        public int Deleted { get; init; }
        public int ConflictsKeptLocal { get; init; }
        public int ConflictsReplaced { get; init; }
        public int UnchangedSkipped { get; init; }
        public GmlDatabaseKind DetectedDatabase { get; init; }
        public IReadOnlyList<string> SourceLayers { get; init; } = [];

        public string Summary =>
            $"GML różnicowy ({DetectedDatabase}): +{Inserted} / ~{Updated} / −{Deleted}" +
            (ConflictsKeptLocal + ConflictsReplaced > 0
                ? $", konflikty: lokalnie={ConflictsKeptLocal}, zastąpione={ConflictsReplaced}"
                : "") +
            (UnchangedSkipped > 0 ? $", pominięte bez zmian={UnchangedSkipped}" : "") +
            (SourceLayers.Count > 0 ? $" → {string.Join(", ", SourceLayers)}" : ".");
    }

    public sealed class DiffExportResult
    {
        public int Inserted { get; init; }
        public int Updated { get; init; }
        public int Deleted { get; init; }
        public int Total => Inserted + Updated + Deleted;
    }

    /// <summary>
    /// Konflikt lokalny: obiekt zmodyfikowany lokalnie (gmlLocalDirty) i jednocześnie obecny w pliku różnicowym.
    /// </summary>
    public enum ConflictPolicy
    {
        /// <summary>Zachowaj lokalną edycję geodety.</summary>
        KeepLocal = 0,
        /// <summary>Zastąp wersją z pliku (ośrodek).</summary>
        ReplaceWithIncoming = 1
    }

    public static DiffImportResult ImportInto(
        DrawingDocument document,
        string path,
        ConflictPolicy conflictPolicy = ConflictPolicy.KeepLocal,
        IReadOnlyList<DrawingLayerMapping>? mappings = null)
    {
        string xml = File.ReadAllText(path, Encoding.UTF8);
        return ImportXmlInto(document, xml, conflictPolicy, mappings);
    }

    public static DiffImportResult ImportXmlInto(
        DrawingDocument document,
        string xml,
        ConflictPolicy conflictPolicy = ConflictPolicy.KeepLocal,
        IReadOnlyList<DrawingLayerMapping>? mappings = null)
    {
        (List<DrawingEntity> incoming, List<DrawingParcel> parcels, List<string> layers, GmlDatabaseKind detected) =
            DrawingGmlExchange.ImportXml(xml, mappings);
        return ImportParsedInto(document, incoming, parcels, layers, detected, conflictPolicy);
    }

    public static DiffImportResult ImportParsedInto(
        DrawingDocument document,
        List<DrawingEntity> incoming,
        List<DrawingParcel> parcels,
        IReadOnlyList<string> layers,
        GmlDatabaseKind detected,
        ConflictPolicy conflictPolicy = ConflictPolicy.KeepLocal)
    {
        DrawingDocumentStore.EnsureDefaults(document);

        int inserted = 0, updated = 0, deleted = 0, keepLocal = 0, replaced = 0, skipped = 0;

        // Index existing by lokalnyId
        var byLokalny = new Dictionary<string, DrawingEntity>(StringComparer.OrdinalIgnoreCase);
        foreach (DrawingEntity e in document.Entities)
        {
            string? id = GmlChangeTracking.LokalnyId(e);
            if (id is not null)
                byLokalny[id] = e;
        }

        var deletedByLokalny = new Dictionary<string, DrawingEntity>(StringComparer.OrdinalIgnoreCase);
        foreach (DrawingEntity e in document.DeletedGmlEntities)
        {
            string? id = GmlChangeTracking.LokalnyId(e);
            if (id is not null)
                deletedByLokalny[id] = e;
        }

        foreach (DrawingEntity feat in incoming)
        {
            GmlChangeTracking.InferOperationFromLifecycle(feat);
            GmlChangeOperation fileOp = GmlChangeTracking.GetOperation(feat);
            string? lokalny = GmlChangeTracking.LokalnyId(feat);
            if (string.IsNullOrWhiteSpace(lokalny))
            {
                // Brak lokalnyId — traktuj jak nowy obiekt
                GmlChangeTracking.MarkUnchanged(feat);
                document.Entities.Add(feat);
                inserted++;
                continue;
            }

            bool onMap = byLokalny.TryGetValue(lokalny, out DrawingEntity? existing);
            bool wasDeleted = deletedByLokalny.ContainsKey(lokalny);

            if (fileOp == GmlChangeOperation.Delete || GmlChangeTracking.HasEndLifecycle(feat.Attributes))
            {
                if (onMap && existing is not null)
                {
                    bool localDirty = existing.Attributes.TryGetValue(GmlChangeTracking.AttrLocalDirty, out string? d) &&
                                      d.Equals("true", StringComparison.OrdinalIgnoreCase);
                    if (localDirty && conflictPolicy == ConflictPolicy.KeepLocal)
                    {
                        keepLocal++;
                        continue;
                    }

                    document.Entities.Remove(existing);
                    byLokalny.Remove(lokalny);
                    // Usunięcie z ODGiK — nie trzymamy w DeletedGmlEntities (już zsynchronizowane).
                    deleted++;
                    if (localDirty) replaced++;
                }
                else if (wasDeleted)
                {
                    deletedByLokalny.Remove(lokalny);
                    document.DeletedGmlEntities.RemoveAll(e =>
                        string.Equals(GmlChangeTracking.LokalnyId(e), lokalny, StringComparison.OrdinalIgnoreCase));
                    deleted++;
                }
                else
                {
                    skipped++;
                }

                continue;
            }

            if (!onMap)
            {
                // Przywróć jeśli lokalnie usunięty, albo dodaj nowy
                if (wasDeleted)
                {
                    document.DeletedGmlEntities.RemoveAll(e =>
                        string.Equals(GmlChangeTracking.LokalnyId(e), lokalny, StringComparison.OrdinalIgnoreCase));
                    deletedByLokalny.Remove(lokalny);
                }

                GmlChangeTracking.MarkUnchanged(feat);
                document.Entities.Add(feat);
                byLokalny[lokalny] = feat;
                inserted++;
                continue;
            }

            // Update istniejącego
            if (existing is null) continue;
            bool dirty = existing.Attributes.TryGetValue(GmlChangeTracking.AttrLocalDirty, out string? dirtyFlag) &&
                         dirtyFlag.Equals("true", StringComparison.OrdinalIgnoreCase);
            if (dirty && conflictPolicy == ConflictPolicy.KeepLocal)
            {
                keepLocal++;
                continue;
            }

            // Zastąp geometrię i atrybuty, zachowaj Id encji mapy
            string mapId = existing.Id;
            string layerId = existing.LayerId;
            existing.Kind = feat.Kind;
            existing.Vertices = feat.Vertices.Select(v => v.Clone()).ToList();
            existing.Radius = feat.Radius;
            existing.StartAngleDeg = feat.StartAngleDeg;
            existing.EndAngleDeg = feat.EndAngleDeg;
            existing.Text = feat.Text;
            existing.TextHeight = feat.TextHeight;
            existing.ObjectCode = feat.ObjectCode;
            existing.SymbolCode = feat.SymbolCode;
            existing.RotationDeg = feat.RotationDeg;
            existing.Attributes = new Dictionary<string, string>(feat.Attributes, StringComparer.OrdinalIgnoreCase);
            existing.Id = mapId;
            existing.LayerId = string.IsNullOrWhiteSpace(feat.LayerId) ? layerId : feat.LayerId;
            GmlChangeTracking.MarkUnchanged(existing);
            updated++;
            if (dirty) replaced++;
        }

        // Działki: scal po numerze / lokalnyId
        foreach (DrawingParcel parcel in parcels)
        {
            DrawingParcel? match = document.Parcels.FirstOrDefault(p =>
                p.Number.Equals(parcel.Number, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                document.Parcels.Add(parcel);
                inserted++;
            }
            else
            {
                match.Vertices = parcel.Vertices.Select(v => v.Clone()).ToList();
                match.LayerId = parcel.LayerId;
                updated++;
            }
        }

        document.GmlDiffBaselineUtc = GmlChangeTracking.FormatUtc(DateTime.UtcNow);

        return new DiffImportResult
        {
            Inserted = inserted,
            Updated = updated,
            Deleted = deleted,
            ConflictsKeptLocal = keepLocal,
            ConflictsReplaced = replaced,
            UnchangedSkipped = skipped,
            DetectedDatabase = detected,
            SourceLayers = layers
        };
    }

    public static DiffExportResult Export(
        string path,
        DrawingDocument drawing,
        GmlDatabaseKind? onlyDatabase = null,
        DateTime? sinceUtc = null)
    {
        DateTime? baseline = sinceUtc;
        if (baseline is null &&
            !string.IsNullOrWhiteSpace(drawing.GmlDiffBaselineUtc) &&
            DateTime.TryParse(drawing.GmlDiffBaselineUtc, null,
                System.Globalization.DateTimeStyles.RoundtripKind, out DateTime parsed))
            baseline = parsed.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
                : parsed.ToUniversalTime();

        var changed = new List<DrawingEntity>();
        int nI = 0, nU = 0, nD = 0;

        foreach (DrawingEntity entity in drawing.Entities)
        {
            if (!GmlChangeTracking.IsRegulatoryEntity(entity, drawing))
                continue;
            if (!IncludeInDiffExport(entity, onlyDatabase, drawing, baseline))
                continue;
            GmlChangeOperation op = GmlChangeTracking.GetOperation(entity);
            if (op == GmlChangeOperation.Unchanged)
                continue;
            GmlChangeTracking.ApplyLifecycleToFeatureAttributes(entity);
            changed.Add(entity);
            if (op == GmlChangeOperation.Insert) nI++;
            else if (op == GmlChangeOperation.Update) nU++;
        }

        foreach (DrawingEntity entity in drawing.DeletedGmlEntities)
        {
            if (!GmlChangeTracking.IsRegulatoryEntity(entity, drawing))
                continue;
            if (onlyDatabase is { } filter)
            {
                GmlDatabaseKind db = ResolveDatabase(entity, drawing);
                if (db != filter) continue;
            }

            GmlChangeTracking.MarkDelete(entity);
            changed.Add(entity);
            nD++;
        }

        if (changed.Count == 0)
            throw new InvalidOperationException(
                "Brak zmian do eksportu GML różnicowego (I/U/D). " +
                "Dodaj/zmień/usuń obiekty bazy albo zaimportuj GML i edytuj.");

        // Temporary document for ordinary exporter
        var temp = new DrawingDocument
        {
            CrsCode = drawing.CrsCode,
            Layers = drawing.Layers.Select(l => l.Clone()).ToList(),
            Entities = changed.Where(e => GmlChangeTracking.GetOperation(e) != GmlChangeOperation.Delete)
                .Select(e => e.Clone()).ToList(),
            Parcels = [],
            DeletedGmlEntities = []
        };

        // Deleted must also be written — piggy-back via Entities with lifecycle end attrs
        foreach (DrawingEntity del in changed.Where(e => GmlChangeTracking.GetOperation(e) == GmlChangeOperation.Delete))
            temp.Entities.Add(del.Clone());

        DrawingGmlExchange.Export(path, temp, onlyDatabase);

        // Annotate root as differential collection (best-effort, non-breaking)
        try
        {
            XDocument doc = XDocument.Load(path);
            if (doc.Root is not null)
            {
                doc.Root.SetAttributeValue("differential", "true");
                doc.Root.SetAttributeValue("geoappDiff", $"I={nI};U={nU};D={nD}");
                if (baseline is DateTime b)
                    doc.Root.SetAttributeValue("since", GmlChangeTracking.FormatUtc(b));
                using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
                doc.Save(writer);
            }
        }
        catch
        {
            // plik już zapisany przez DrawingGmlExchange — adnotacja opcjonalna
        }

        return new DiffExportResult { Inserted = nI, Updated = nU, Deleted = nD };
    }

    /// <summary>
    /// Oznacza zaimportowane obiekty pełnego GML jako bazę (Unchanged) i ustawia baseline.
    /// </summary>
    public static void MarkImportedAsBaseline(DrawingDocument document, IEnumerable<DrawingEntity> imported)
    {
        foreach (DrawingEntity entity in imported)
        {
            if (!GmlChangeTracking.IsRegulatoryEntity(entity, document))
                continue;
            GmlChangeTracking.MarkUnchanged(entity);
        }

        document.GmlDiffBaselineUtc = GmlChangeTracking.FormatUtc(DateTime.UtcNow);
    }

    private static bool IncludeInDiffExport(
        DrawingEntity entity, GmlDatabaseKind? onlyDatabase, DrawingDocument drawing, DateTime? baseline)
    {
        if (onlyDatabase is { } filter)
        {
            GmlDatabaseKind db = ResolveDatabase(entity, drawing);
            if (db != filter) return false;
        }

        GmlChangeOperation op = GmlChangeTracking.GetOperation(entity);
        if (op is GmlChangeOperation.Insert or GmlChangeOperation.Update or GmlChangeOperation.Delete)
            return true;

        if (baseline is null) return false;

        DateTime? ver = GmlChangeTracking.TryParseLifecycle(
            entity.Attributes,
            GmlChangeTracking.AttrStartWersja,
            GmlChangeTracking.AttrPoczatekWersji,
            GmlChangeTracking.AttrStartObiekt);
        return ver is not null && ver.Value >= baseline.Value;
    }

    private static GmlDatabaseKind ResolveDatabase(DrawingEntity entity, DrawingDocument drawing)
    {
        DrawingLayer? layer = drawing.FindLayer(entity.LayerId);
        if (layer?.GmlDatabase is GmlDatabaseKind.Bdot or GmlDatabaseKind.Gesut
            or GmlDatabaseKind.Egib or GmlDatabaseKind.Dzialki)
            return layer.GmlDatabase;
        if (entity.Attributes.TryGetValue("baza", out string? baza) &&
            Enum.TryParse(baza, true, out GmlDatabaseKind parsed))
            return parsed;
        if (!string.IsNullOrWhiteSpace(entity.ObjectCode))
        {
            GmlObjectDefinition? def = GmlObjectCatalog.Find(entity.ObjectCode);
            if (def is not null) return def.Database;
        }

        if (entity.Attributes.TryGetValue("gmlElement", out string? el))
            return GmlObjectCatalog.DetectDatabaseFromFeature(el,
                entity.Attributes.GetValueOrDefault("gmlNamespace"));
        return GmlDatabaseKind.Custom;
    }
}
