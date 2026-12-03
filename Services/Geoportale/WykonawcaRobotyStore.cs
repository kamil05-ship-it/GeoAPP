using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GeoAPP.Models.Geoportale;

namespace GeoAPP.Services.Geoportale;

/// <summary>
/// Lokalny rejestr robót wykonawcy (%LocalAppData%/GeoAPP/wykonawca-roboty.json).
/// Nie jest to synchronizacja z Portalem Geodety — brak publicznego REST;
/// statusy utrzymuje użytkownik / akcje w GeoAPP.
/// </summary>
public static class WykonawcaRobotyStore
{
    private static readonly object Gate = new();
    private static List<WykonawcaRobota>? _cache;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string StorePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoAPP", "wykonawca-roboty.json");

    /// <summary>Opcjonalna ścieżka projektu — gdy podana, preferuj plik w _data/geoportale.</summary>
    public static string ResolvePath(string? projectPath)
    {
        if (!string.IsNullOrWhiteSpace(projectPath) && File.Exists(projectPath))
        {
            string root = Path.Combine(
                Path.GetDirectoryName(projectPath) ?? Path.GetTempPath(),
                Path.GetFileNameWithoutExtension(projectPath) + "_data",
                "geoportale");
            Directory.CreateDirectory(root);
            return Path.Combine(root, "wykonawca-roboty.json");
        }
        return StorePath;
    }

    public static IReadOnlyList<WykonawcaRobota> All(string? projectPath = null)
    {
        lock (Gate)
        {
            return Load(projectPath)
                .OrderByDescending(r => r.UpdatedAt)
                .Select(Clone)
                .ToList();
        }
    }

    public static IReadOnlyList<WykonawcaRobota> Search(
        string? query,
        RobotyStatus? statusFilter = null,
        string? portalId = null,
        string? projectPath = null)
    {
        IEnumerable<WykonawcaRobota> q = All(projectPath);
        if (statusFilter is { } st)
            q = q.Where(r => r.Status == st);
        if (!string.IsNullOrWhiteSpace(portalId))
            q = q.Where(r => r.PortalId.Equals(portalId, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(query))
        {
            string s = query.Trim();
            q = q.Where(r =>
                r.Tytul.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.NumerZgloszenia.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.Obiekt.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.PortalName.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.Wykonawca.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.ZakresPrac.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.StatusLabel.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.Id.Contains(s, StringComparison.OrdinalIgnoreCase));
        }
        return q.ToList();
    }

    public static WykonawcaRobota? Find(string id, string? projectPath = null)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (Gate)
        {
            return Load(projectPath)
                .Select(Clone)
                .FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public static WykonawcaRobota Upsert(WykonawcaRobota robota, string? projectPath = null)
    {
        if (string.IsNullOrWhiteSpace(robota.Id))
            robota.Id = "rob-" + Guid.NewGuid().ToString("N")[..10];
        robota.UpdatedAt = DateTimeOffset.Now;
        if (robota.CreatedAt == default)
            robota.CreatedAt = robota.UpdatedAt;
        lock (Gate)
        {
            var list = Load(projectPath).ToList();
            int idx = list.FindIndex(r => r.Id.Equals(robota.Id, StringComparison.OrdinalIgnoreCase));
            var copy = Clone(robota);
            if (idx >= 0) list[idx] = copy;
            else list.Add(copy);
            Persist(list, projectPath);
            return Clone(copy);
        }
    }

    public static bool Remove(string id, string? projectPath = null)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        lock (Gate)
        {
            var list = Load(projectPath).ToList();
            int removed = list.RemoveAll(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (removed == 0) return false;
            Persist(list, projectPath);
            return true;
        }
    }

    public static WykonawcaRobota SetStatus(string id, RobotyStatus status, string? projectPath = null)
    {
        var r = Find(id, projectPath)
                ?? throw new InvalidOperationException("Nie znaleziono roboty: " + id);
        r.Status = status;
        return Upsert(r, projectPath);
    }

    /// <summary>Czyści cache po zapisie zewnętrznym / teście (smoke).</summary>
    public static void InvalidateCache()
    {
        lock (Gate) _cache = null;
    }

    private static List<WykonawcaRobota> Load(string? projectPath)
    {
        // Per-path cache is simplified: reload when path changes via Invalidate or always from file key
        string path = ResolvePath(projectPath);
        try
        {
            if (!File.Exists(path))
                return new List<WykonawcaRobota>();
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<List<WykonawcaRobota>>(json, JsonOpts)
                   ?? new List<WykonawcaRobota>();
        }
        catch
        {
            return new List<WykonawcaRobota>();
        }
    }

    private static void Persist(List<WykonawcaRobota> list, string? projectPath)
    {
        string path = ResolvePath(projectPath);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(list, JsonOpts));
        _cache = list;
    }

    private static WykonawcaRobota Clone(WykonawcaRobota r) => new()
    {
        Id = r.Id,
        Tytul = r.Tytul,
        NumerZgloszenia = r.NumerZgloszenia,
        PortalId = r.PortalId,
        PortalName = r.PortalName,
        TerytPowiat = r.TerytPowiat,
        Status = r.Status,
        Obiekt = r.Obiekt,
        ZakresPrac = r.ZakresPrac,
        Wykonawca = r.Wykonawca,
        BboxOrPolygonWkt = r.BboxOrPolygonWkt,
        Uwagi = r.Uwagi,
        LastPackagePath = r.LastPackagePath,
        LastMaterialsGuidePath = r.LastMaterialsGuidePath,
        LastGmlPath = r.LastGmlPath,
        DifferentialGmlHookHint = r.DifferentialGmlHookHint,
        CreatedAt = r.CreatedAt,
        UpdatedAt = r.UpdatedAt
    };
}
