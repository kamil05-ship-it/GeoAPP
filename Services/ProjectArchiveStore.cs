using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Drone;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.Monitoring;
using GeoAPP.Models.Operaty;
using GeoAPP.Services.Drawing;
using GeoAPP.Services.Drone;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.Monitoring;
using GeoAPP.Services.Operaty;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Writers;

namespace GeoAPP.Services;

public static class ProjectArchiveStore
{
    private const string StateEntryName = "state.json";
    private const string PointsEntryName = "points.csv";
    private const string OperationHistoryEntryName = "operation-history.json";
    private const string DrawingEntryName = DrawingDocumentStore.DrawingEntryName;
    private const string DroneFlightEntryName = DroneFlightSessionStore.EntryName;
    public const string ScanningIndexEntryName = "scanning/index.json";
    public const string ScanningCloudsPrefix = "scanning/clouds/";
    public const string OperatyIndexEntryName = OperatDocumentStore.IndexEntryName;
    public const string OperatyDocumentsPrefix = OperatDocumentStore.DocumentsPrefix;
    private const string LegacyPointsMarker = "# GEOAPP_POINTS_V1";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static void Create(string projectPath, string projectName)
    {
        if (!Path.GetExtension(projectPath).Equals(".prj", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Plik projektu musi mieć rozszerzenie .prj.", nameof(projectPath));
        }

        if (File.Exists(projectPath))
        {
            throw new IOException($"Plik już istnieje: {projectPath}");
        }

        WriteArchive(projectPath, new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [StateEntryName] = SerializeState(new ProjectState(0, projectName, DateTime.Now)),
            [PointsEntryName] = Encoding.UTF8.GetBytes(SerializePointsCsv([])),
            [OperationHistoryEntryName] = SerializeOperationHistory([]),
            [DrawingEntryName] = DrawingDocumentStore.Serialize(DrawingDocument.CreateDefault())
        });
    }

    public static DrawingDocument ReadDrawing(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(DrawingEntryName, out byte[]? content) || content.Length == 0)
            return DrawingDocument.CreateDefault();
        return DrawingDocumentStore.Deserialize(content);
    }

    public static void SaveDrawing(string projectPath, DrawingDocument document)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[DrawingEntryName] = DrawingDocumentStore.Serialize(document);
        WriteArchive(projectPath, entries);
    }

    public static DroneFlightSession? ReadDroneFlight(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(DroneFlightEntryName, out byte[]? content) || content.Length == 0)
            return null;
        return DroneFlightSessionStore.Deserialize(content);
    }

    public static void SaveDroneFlight(string projectPath, DroneFlightSession session)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[DroneFlightEntryName] = DroneFlightSessionStore.Serialize(session);
        WriteArchive(projectPath, entries);
    }

    public static OperatIndex ReadOperatIndex(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(OperatyIndexEntryName, out byte[]? content) || content.Length == 0)
            return new OperatIndex();
        return OperatDocumentStore.DeserializeIndex(content);
    }

    public static OperatDocument? ReadOperatDocument(string projectPath, string id)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        OperatIndex index = OperatDocumentStore.DeserializeIndex(
            entries.TryGetValue(OperatyIndexEntryName, out byte[]? idx) ? idx : null);
        OperatIndexEntry? meta = index.Items.FirstOrDefault(i =>
            i.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (meta is null || string.IsNullOrWhiteSpace(meta.EntryName))
            return null;
        if (!entries.TryGetValue(meta.EntryName, out byte[]? content) || content.Length == 0)
            return null;
        return OperatDocumentStore.Deserialize(content);
    }

    public static void SaveOperatDocument(string projectPath, OperatDocument doc)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        if (string.IsNullOrWhiteSpace(doc.Id))
            doc.Id = Guid.NewGuid().ToString("N");

        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        OperatIndex index = OperatDocumentStore.DeserializeIndex(
            entries.TryGetValue(OperatyIndexEntryName, out byte[]? idx) ? idx : null);

        string entryName = OperatyDocumentsPrefix + doc.Id + ".json";
        entries[entryName] = OperatDocumentStore.Serialize(doc);

        OperatIndexEntry? existing = index.Items.FirstOrDefault(i =>
            i.Id.Equals(doc.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            index.Items.Add(new OperatIndexEntry
            {
                Id = doc.Id,
                Title = doc.Title,
                Type = doc.Type,
                Status = doc.Status,
                EntryName = entryName,
                UpdatedAt = doc.UpdatedAt,
                Version = doc.Version
            });
        }
        else
        {
            existing.Title = doc.Title;
            existing.Type = doc.Type;
            existing.Status = doc.Status;
            existing.EntryName = entryName;
            existing.UpdatedAt = doc.UpdatedAt;
            existing.Version = doc.Version;
        }

        entries[OperatyIndexEntryName] = OperatDocumentStore.SerializeIndex(index);
        WriteArchive(projectPath, entries);
    }

    public static SurfaceModelIndex ReadSurfaceModelIndex(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(SurfaceModelStore.IndexEntryName, out byte[]? content) || content.Length == 0)
            return new SurfaceModelIndex();
        return SurfaceModelStore.DeserializeIndex(content);
    }

    public static SurfaceModel? ReadSurfaceModel(string projectPath, string id)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        SurfaceModelIndex index = SurfaceModelStore.DeserializeIndex(
            entries.TryGetValue(SurfaceModelStore.IndexEntryName, out byte[]? idx) ? idx : null);
        SurfaceModelIndexEntry? meta = index.Items.FirstOrDefault(i =>
            i.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (meta is null || string.IsNullOrWhiteSpace(meta.EntryName))
            return null;
        if (!entries.TryGetValue(meta.EntryName, out byte[]? content) || content.Length == 0)
            return null;
        return SurfaceModelStore.Deserialize(content);
    }

    public static void SaveSurfaceModel(string projectPath, SurfaceModel model)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        if (string.IsNullOrWhiteSpace(model.Id))
            model.Id = Guid.NewGuid().ToString("N");

        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        SurfaceModelIndex index = SurfaceModelStore.DeserializeIndex(
            entries.TryGetValue(SurfaceModelStore.IndexEntryName, out byte[]? idx) ? idx : null);

        string entryName = SurfaceModelStore.DocumentsPrefix + model.Id + ".json";
        entries[entryName] = SurfaceModelStore.Serialize(model);

        SurfaceModelIndexEntry? existing = index.Items.FirstOrDefault(i =>
            i.Id.Equals(model.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            index.Items.Add(new SurfaceModelIndexEntry
            {
                Id = model.Id,
                Name = model.Name,
                EntryName = entryName,
                SourceKind = model.SourceKind,
                VertexCount = model.Vertices.Count,
                TriangleCount = model.Triangles.Count,
                UpdatedAt = DateTimeOffset.Now
            });
        }
        else
        {
            existing.Name = model.Name;
            existing.EntryName = entryName;
            existing.SourceKind = model.SourceKind;
            existing.VertexCount = model.Vertices.Count;
            existing.TriangleCount = model.Triangles.Count;
            existing.UpdatedAt = DateTimeOffset.Now;
        }

        entries[SurfaceModelStore.IndexEntryName] = SurfaceModelStore.SerializeIndex(index);
        WriteArchive(projectPath, entries);
    }

    public static ExtraCadModel ReadExtraCadModel(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(ExtraCadStore.EntryName, out byte[]? content) || content.Length == 0)
            return new ExtraCadModel();
        return ExtraCadStore.Deserialize(content);
    }

    public static void SaveExtraCadModel(string projectPath, ExtraCadModel model)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        if (string.IsNullOrWhiteSpace(model.Id))
            model.Id = Guid.NewGuid().ToString("N");
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[ExtraCadStore.EntryName] = ExtraCadStore.Serialize(model);
        WriteArchive(projectPath, entries);
    }

    public static CadMsModel ReadCadMsModel(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(CadMsStore.EntryName, out byte[]? content) || content.Length == 0)
            return new CadMsModel();
        return CadMsStore.Deserialize(content);
    }

    public static void SaveCadMsModel(string projectPath, CadMsModel model)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        if (string.IsNullOrWhiteSpace(model.Id))
            model.Id = Guid.NewGuid().ToString("N");
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[CadMsStore.EntryName] = CadMsStore.Serialize(model);
        WriteArchive(projectPath, entries);
    }

    public static ObjectLibModel ReadObjectLibModel(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(ObjectLibStore.EntryName, out byte[]? content) || content.Length == 0)
            return new ObjectLibModel();
        return ObjectLibStore.Deserialize(content);
    }

    public static void SaveObjectLibModel(string projectPath, ObjectLibModel model)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        if (string.IsNullOrWhiteSpace(model.Id))
            model.Id = Guid.NewGuid().ToString("N");
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[ObjectLibStore.EntryName] = ObjectLibStore.Serialize(model);
        WriteArchive(projectPath, entries);
    }

    public static AiProposalSet ReadAiProposalSet(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(AiProposalStore.EntryName, out byte[]? content) || content.Length == 0)
            return new AiProposalSet();
        return AiProposalStore.Deserialize(content);
    }

    public static void SaveAiProposalSet(string projectPath, AiProposalSet set)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[AiProposalStore.EntryName] = AiProposalStore.Serialize(set);
        WriteArchive(projectPath, entries);
    }

    public static BimLiteModel ReadBimLiteModel(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(BimLiteStore.EntryName, out byte[]? content) || content.Length == 0)
            return new BimLiteModel();
        return BimLiteStore.Deserialize(content);
    }

    public static void SaveBimLiteModel(string projectPath, BimLiteModel model)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        if (string.IsNullOrWhiteSpace(model.Id))
            model.Id = Guid.NewGuid().ToString("N");
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[BimLiteStore.EntryName] = BimLiteStore.Serialize(model);
        WriteArchive(projectPath, entries);
    }

    public static EpochRegistry ReadEpochRegistry(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(EpochRegistryStore.EntryName, out byte[]? content) || content.Length == 0)
            return new EpochRegistry();
        return EpochRegistryStore.Deserialize(content);
    }

    public static void SaveEpochRegistry(string projectPath, EpochRegistry registry)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[EpochRegistryStore.EntryName] = EpochRegistryStore.Serialize(registry);
        WriteArchive(projectPath, entries);
    }

    public static Models.Exchange.BimLiteDocument ReadBimLiteDocument(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        if (!entries.TryGetValue(Exchange.BimLiteStore.EntryName, out byte[]? content) || content.Length == 0)
            return new Models.Exchange.BimLiteDocument();
        return Exchange.BimLiteStore.Deserialize(content);
    }

    public static void SaveBimLiteDocument(string projectPath, Models.Exchange.BimLiteDocument doc)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[Exchange.BimLiteStore.EntryName] = Exchange.BimLiteStore.Serialize(doc);
        WriteArchive(projectPath, entries);
    }

    public static ProjectScanIndex ReadScanIndex(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        return ReadScanIndex(entries);
    }

    /// <summary>
    /// Zapisuje chmurę wynikową (LAZ) + opcjonalną trajektorię CSV do archiwum .prj.
    /// </summary>
    public static ProjectScanCloudEntry SaveScanCloud(
        string projectPath,
        byte[] lazBytes,
        byte[]? trajectoryCsvUtf8,
        string name,
        int pointCount,
        string scannerKind,
        string? summary = null)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new FileNotFoundException("Brak otwartego pliku projektu (.prj).", projectPath);
        if (lazBytes is null || lazBytes.Length == 0)
            throw new ArgumentException("Pusta chmura LAZ.", nameof(lazBytes));

        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        ProjectScanIndex index = ReadScanIndex(entries);

        string id = DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N")[..8];
        string lazEntry = ScanningCloudsPrefix + id + ".laz";
        string? trajEntry = trajectoryCsvUtf8 is { Length: > 0 }
            ? ScanningCloudsPrefix + id + "_trajectory.csv"
            : null;

        foreach (ProjectScanCloudEntry existing in index.Clouds)
            existing.IsLatest = false;

        var entry = new ProjectScanCloudEntry
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? "cloud" : name.Trim(),
            LazEntry = lazEntry,
            TrajectoryEntry = trajEntry,
            PointCount = pointCount,
            ScannerKind = string.IsNullOrWhiteSpace(scannerKind) ? "Auto" : scannerKind,
            Summary = summary,
            SavedAtUtc = DateTime.UtcNow,
            IsLatest = true
        };
        index.Clouds.Add(entry);
        entries[lazEntry] = lazBytes;
        if (trajEntry is not null && trajectoryCsvUtf8 is not null)
            entries[trajEntry] = trajectoryCsvUtf8;
        entries[ScanningIndexEntryName] = JsonSerializer.SerializeToUtf8Bytes(index, JsonOptions);
        WriteArchive(projectPath, entries);
        return entry;
    }

    public static byte[] ReadScanCloudBytes(string projectPath, string cloudId)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        ProjectScanCloudEntry meta = FindScanEntry(ReadScanIndex(entries), cloudId);
        if (!entries.TryGetValue(meta.LazEntry, out byte[]? bytes) || bytes.Length == 0)
            throw new InvalidDataException($"Brak pliku chmury w archiwum: {meta.LazEntry}");
        return bytes;
    }

    public static byte[]? ReadScanTrajectoryBytes(string projectPath, string cloudId)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        ProjectScanCloudEntry meta = FindScanEntry(ReadScanIndex(entries), cloudId);
        if (string.IsNullOrWhiteSpace(meta.TrajectoryEntry))
            return null;
        return entries.TryGetValue(meta.TrajectoryEntry, out byte[]? bytes) ? bytes : null;
    }

    public static ProjectScanCloudEntry? TryGetLatestScanCloud(string projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            return null;
        ProjectScanIndex index = ReadScanIndex(projectPath);
        return index.Clouds.LastOrDefault(c => c.IsLatest) ?? index.Clouds.LastOrDefault();
    }

    private static ProjectScanIndex ReadScanIndex(IReadOnlyDictionary<string, byte[]> entries)
    {
        if (!entries.TryGetValue(ScanningIndexEntryName, out byte[]? content) || content.Length == 0)
            return new ProjectScanIndex();
        try
        {
            return JsonSerializer.Deserialize<ProjectScanIndex>(content) ?? new ProjectScanIndex();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Indeks skanowania (scanning/index.json) jest uszkodzony.", ex);
        }
    }

    private static ProjectScanCloudEntry FindScanEntry(ProjectScanIndex index, string cloudId)
    {
        ProjectScanCloudEntry? meta = index.Clouds.FirstOrDefault(c =>
            c.Id.Equals(cloudId, StringComparison.OrdinalIgnoreCase));
        if (meta is null || string.IsNullOrWhiteSpace(meta.LazEntry))
            throw new InvalidDataException($"Nie znaleziono chmury w archiwum projektu: {cloudId}");
        return meta;
    }

    public static ProjectData Open(string projectPath)
    {
        if (Path.GetExtension(projectPath).Equals(".txt", StringComparison.OrdinalIgnoreCase))
        {
            ProjectData legacyProject = ReadLegacyTextProject(projectPath);
            string archivePath = Path.ChangeExtension(projectPath, ".prj");
            if (File.Exists(archivePath))
            {
                throw new IOException($"Istnieje już archiwum projektu: {archivePath}. Otwórz plik .prj zamiast starego pliku TXT.");
            }

            WriteArchive(archivePath, CreateEntries(legacyProject.State, legacyProject.Points));
            return legacyProject;
        }

        return ReadArchive(projectPath);
    }

    public static ProjectData ReadArchive(string projectPath)
    {
        if (!File.Exists(projectPath))
        {
            throw new FileNotFoundException("Nie znaleziono pliku projektu.", projectPath);
        }

        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        if (!entries.TryGetValue(PointsEntryName, out byte[]? pointsContent))
        {
            throw new InvalidDataException("W archiwum projektu brakuje pliku points.csv.");
        }

        ProjectState state = ReadState(entries);
        return new ProjectData(state, ParsePointsCsv(Encoding.UTF8.GetString(pointsContent)));
    }

    public static void SaveModuleIndex(string projectPath, int moduleIndex)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        entries[StateEntryName] = SerializeState(ReadState(entries) with { CurrentModuleIndex = moduleIndex });
        WriteArchive(projectPath, entries);
    }

    public static void SavePoints(string projectPath, SurveyPoint[] points)
    {
        SavePoints(projectPath, points, null);
    }

    public static void SavePoints(
        string projectPath,
        SurveyPoint[] points,
        OperationHistoryEntry? operation)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        entries[PointsEntryName] = Encoding.UTF8.GetBytes(SerializePointsCsv(points));
        if (operation is not null)
        {
            List<OperationHistoryEntry> history = ReadOperationHistory(entries);
            history.Add(operation);
            entries[OperationHistoryEntryName] = SerializeOperationHistory(history);
        }
        WriteArchive(projectPath, entries);
    }

    public static IReadOnlyList<OperationHistoryEntry> ReadOperationHistory(string projectPath)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        return ReadOperationHistory(entries);
    }

    public static void AppendOperationHistory(string projectPath, OperationHistoryEntry operation)
    {
        Dictionary<string, byte[]> entries = ReadEntries(projectPath);
        ReadState(entries);
        List<OperationHistoryEntry> history = ReadOperationHistory(entries);
        history.Add(operation);
        entries[OperationHistoryEntryName] = SerializeOperationHistory(history);
        WriteArchive(projectPath, entries);
    }

    private static List<OperationHistoryEntry> ReadOperationHistory(IReadOnlyDictionary<string, byte[]> entries)
    {
        if (!entries.TryGetValue(OperationHistoryEntryName, out byte[]? content))
        {
            return [];
        }

        try
        {
            List<OperationHistoryEntry> history = JsonSerializer.Deserialize<List<OperationHistoryEntry>>(content)
                ?? throw new InvalidDataException("Historia operacji w projekcie jest pusta lub nieprawidłowa.");
            if (history.Any(operation => operation is null ||
                                         string.IsNullOrWhiteSpace(operation.Id) ||
                                         string.IsNullOrWhiteSpace(operation.OperationType) ||
                                         string.IsNullOrWhiteSpace(operation.Summary) ||
                                         operation.Details is null))
            {
                throw new InvalidDataException("Historia operacji w projekcie zawiera nieprawidłowy wpis.");
            }

            return history;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Historia operacji w projekcie jest uszkodzona.", ex);
        }
    }

    private static byte[] SerializeOperationHistory(IEnumerable<OperationHistoryEntry> history) =>
        JsonSerializer.SerializeToUtf8Bytes(history, JsonOptions);

    private static ProjectData ReadLegacyTextProject(string projectPath)
    {
        string[] lines = File.ReadAllLines(projectPath);
        int moduleIndex = 0;
        if (lines.Length > 0 && int.TryParse(lines[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedIndex))
        {
            moduleIndex = parsedIndex;
        }

        string name = Path.GetFileNameWithoutExtension(projectPath);
        int nameLine = Array.FindIndex(lines, line => line.StartsWith("Nazwa projektu:", StringComparison.OrdinalIgnoreCase));
        if (nameLine >= 0)
        {
            name = lines[nameLine]["Nazwa projektu:".Length..].Trim();
        }

        DateTime createdAt = File.GetCreationTime(projectPath);
        int dateLine = Array.FindIndex(lines, line => line.StartsWith("Data utworzenia:", StringComparison.OrdinalIgnoreCase));
        if (dateLine >= 0 &&
            DateTime.TryParse(lines[dateLine]["Data utworzenia:".Length..].Trim(),
                CultureInfo.CurrentCulture, DateTimeStyles.None, out DateTime parsedDate))
        {
            createdAt = parsedDate;
        }

        int markerIndex = Array.IndexOf(lines, LegacyPointsMarker);
        SurveyPoint[] points = [];
        if (markerIndex >= 0 && markerIndex + 1 < lines.Length)
        {
            points = JsonSerializer.Deserialize<SurveyPoint[]>(lines[markerIndex + 1])
                ?? throw new InvalidDataException("Lista punktów w starym pliku TXT jest nieprawidłowa.");
        }

        var state = new ProjectState(moduleIndex, name, createdAt);
        ValidateState(state);
        return new ProjectData(state, points);
    }

    private static Dictionary<string, byte[]> CreateEntries(ProjectState state, SurveyPoint[] points) =>
        new(StringComparer.Ordinal)
        {
            [StateEntryName] = SerializeState(state),
            [PointsEntryName] = Encoding.UTF8.GetBytes(SerializePointsCsv(points)),
            [OperationHistoryEntryName] = SerializeOperationHistory([]),
            [DrawingEntryName] = DrawingDocumentStore.Serialize(DrawingDocument.CreateDefault())
        };

    private static byte[] SerializeState(ProjectState state) =>
        JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);

    private static ProjectState ReadState(IReadOnlyDictionary<string, byte[]> entries)
    {
        if (!entries.TryGetValue(StateEntryName, out byte[]? content))
        {
            throw new InvalidDataException("W archiwum projektu brakuje pliku state.json.");
        }

        ProjectState state = JsonSerializer.Deserialize<ProjectState>(content)
            ?? throw new InvalidDataException("Plik state.json w archiwum jest pusty lub nieprawidłowy.");
        ValidateState(state);
        return state;
    }

    private static Dictionary<string, byte[]> ReadEntries(string projectPath)
    {
        using var archive = ArchiveFactory.OpenArchive(projectPath);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries.Where(item => !item.IsDirectory))
        {
            if (string.IsNullOrEmpty(entry.Key))
            {
                throw new InvalidDataException("Archiwum projektu zawiera wpis bez nazwy.");
            }

            using Stream input = entry.OpenEntryStream();
            using var output = new MemoryStream();
            input.CopyTo(output);
            entries[entry.Key] = output.ToArray();
        }

        return entries;
    }

    private static void WriteArchive(string projectPath, Dictionary<string, byte[]> entries)
    {
        string? directory = Path.GetDirectoryName(projectPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryPath = projectPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var fileStream = File.Create(temporaryPath))
            using (var writer = WriterFactory.OpenWriter(fileStream, ArchiveType.SevenZip,
                       new WriterOptions(CompressionType.LZMA) { LeaveStreamOpen = true }))
            {
                foreach ((string entryName, byte[] content) in entries)
                {
                    using var entryStream = new MemoryStream(content);
                    writer.Write(entryName, entryStream, DateTime.UtcNow);
                }
            }

            File.Move(temporaryPath, projectPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static string SerializePointsCsv(IEnumerable<SurveyPoint> points)
    {
        var result = new StringBuilder("Number,X,Y,H,Code,CrsCode,HeightSystem\r\n");
        foreach (SurveyPoint point in points)
        {
            result.Append(EncodeCsvField(point.Number)).Append(',')
                .Append(EncodeCsvField(point.X)).Append(',')
                .Append(EncodeCsvField(point.Y)).Append(',')
                .Append(EncodeCsvField(point.H)).Append(',')
                .Append(EncodeCsvField(point.Code)).Append(',')
                .Append(EncodeCsvField(point.CrsCode)).Append(',')
                .Append(EncodeCsvField(point.HeightSystem)).Append("\r\n");
        }

        return result.ToString();
    }

    private static SurveyPoint[] ParsePointsCsv(string csv)
    {
        List<string[]> rows = ParseCsv(csv);
        if (rows.Count == 0)
        {
            throw new InvalidDataException("Nagłówek pliku points.csv w projekcie jest nieprawidłowy.");
        }

        string[] header = rows[0];
        bool hasReferenceColumns =
            header.SequenceEqual(["Number", "X", "Y", "H", "Code", "CrsCode", "HeightSystem"], StringComparer.Ordinal);
        bool isLegacyHeader =
            header.SequenceEqual(["Number", "X", "Y", "H", "Code"], StringComparer.Ordinal);
        if (!hasReferenceColumns && !isLegacyHeader)
        {
            throw new InvalidDataException("Nagłówek pliku points.csv w projekcie jest nieprawidłowy.");
        }

        int expectedColumns = hasReferenceColumns ? 7 : 5;
        var points = new List<SurveyPoint>(Math.Max(0, rows.Count - 1));
        for (int i = 1; i < rows.Count; i++)
        {
            string[] row = rows[i];
            if (row.Length != expectedColumns)
            {
                throw new InvalidDataException(
                    $"Wiersz {i + 1} w points.csv nie zawiera {expectedColumns} kolumn.");
            }

            points.Add(hasReferenceColumns
                ? new SurveyPoint(row[0], row[1], row[2], row[3], row[4], row[5], row[6])
                : new SurveyPoint(row[0], row[1], row[2], row[3], row[4]));
        }

        return points.ToArray();
    }

    private static string EncodeCsvField(string value)
    {
        if (!value.Contains(',') && !value.Contains('"') && !value.Contains('\r') && !value.Contains('\n'))
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    private static List<string[]> ParseCsv(string csv)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < csv.Length; i++)
        {
            char current = csv[i];
            if (inQuotes)
            {
                if (current == '"' && i + 1 < csv.Length && csv[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (current == '"')
                {
                    inQuotes = false;
                }
                else
                {
                    field.Append(current);
                }
            }
            else if (current == '"' && field.Length == 0)
            {
                inQuotes = true;
            }
            else if (current == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (current is '\r' or '\n')
            {
                if (current == '\r' && i + 1 < csv.Length && csv[i + 1] == '\n') i++;
                row.Add(field.ToString());
                field.Clear();
                if (row.Count > 1 || row[0].Length > 0) rows.Add(row.ToArray());
                row.Clear();
            }
            else
            {
                field.Append(current);
            }
        }

        if (inQuotes)
        {
            throw new InvalidDataException("Plik points.csv zawiera niedomknięte pole CSV.");
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }

        return rows;
    }

    private static void ValidateState(ProjectState state)
    {
        if (state.CurrentModuleIndex is < 0 or > 7)
        {
            throw new InvalidDataException("Indeks modułu w projekcie jest poza dozwolonym zakresem.");
        }
    }
}
