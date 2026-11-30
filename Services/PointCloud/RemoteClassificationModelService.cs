using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Katalog, pobieranie i lokalny cache gotowych modeli klasyfikacji (open weights).
/// Format wag: .geoapp-cls.json (ensemble drzew GeoAPP) — publiczne, MIT.
/// </summary>
public static class RemoteClassificationModelService
{
    public const string DefaultCatalogUrl =
        "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/catalog.json";

    public const string CatalogFileName = "catalog.json";

    private static readonly HttpClient Http = CreateHttp();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static string CacheDirectory
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root))
                root = Path.GetTempPath();
            return Path.Combine(root, "GeoAPP", "ClassificationModels");
        }
    }

    public static string BundledModelsDirectory
    {
        get
        {
            // repo checkout / next to app: models/classification
            string beside = Path.Combine(AppContext.BaseDirectory, "models", "classification");
            if (Directory.Exists(beside)) return beside;
            string cwd = Path.Combine(Directory.GetCurrentDirectory(), "models", "classification");
            if (Directory.Exists(cwd)) return cwd;
            // walk up from BaseDirectory looking for repo root
            string? dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && dir is not null; i++)
            {
                string candidate = Path.Combine(dir, "models", "classification");
                if (Directory.Exists(candidate)) return candidate;
                dir = Directory.GetParent(dir)?.FullName;
            }
            return beside;
        }
    }

    public static string LocalPathFor(string modelId) =>
        Path.Combine(CacheDirectory, SanitizeId(modelId) + ".geoapp-cls.json");

    public static bool IsCached(string modelId) => File.Exists(LocalPathFor(modelId));

    public static void EnsureCacheDirectory() => Directory.CreateDirectory(CacheDirectory);

    /// <summary>Wbudowany katalog (offline + bootstrap przed pierwszym fetch).</summary>
    public static IReadOnlyList<RemoteClassificationModelInfo> BuiltInCatalog() =>
        ParseCatalog(EmbeddedCatalogJson()).Models;

    public static async Task<CatalogLoadResult> LoadCatalogAsync(
        string? catalogUrl = null,
        bool preferRemote = true,
        CancellationToken ct = default)
    {
        EnsureCacheDirectory();
        var errors = new List<string>();

        if (preferRemote)
        {
            string url = string.IsNullOrWhiteSpace(catalogUrl) ? DefaultCatalogUrl : catalogUrl!;
            try
            {
                using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var parsed = ParseCatalog(json);
                string cachePath = Path.Combine(CacheDirectory, CatalogFileName);
                await File.WriteAllTextAsync(cachePath, json, ct).ConfigureAwait(false);
                return new CatalogLoadResult
                {
                    Models = parsed.Models,
                    Source = "remote:" + url,
                    CatalogVersion = parsed.CatalogVersion,
                    Notes = parsed.Notes
                };
            }
            catch (Exception ex)
            {
                errors.Add("remote: " + ex.Message);
            }
        }

        // lokalny cache katalogu
        string localCatalog = Path.Combine(CacheDirectory, CatalogFileName);
        if (File.Exists(localCatalog))
        {
            try
            {
                string json = await File.ReadAllTextAsync(localCatalog, ct).ConfigureAwait(false);
                var parsed = ParseCatalog(json);
                return new CatalogLoadResult
                {
                    Models = parsed.Models,
                    Source = "cache:" + localCatalog,
                    CatalogVersion = parsed.CatalogVersion,
                    Notes = parsed.Notes,
                    Warnings = errors
                };
            }
            catch (Exception ex)
            {
                errors.Add("cache: " + ex.Message);
            }
        }

        // bundled models/classification/catalog.json
        string bundled = Path.Combine(BundledModelsDirectory, CatalogFileName);
        if (File.Exists(bundled))
        {
            try
            {
                string json = await File.ReadAllTextAsync(bundled, ct).ConfigureAwait(false);
                var parsed = ParseCatalog(json);
                // rewrite URLs to file:// when possible so download works offline from checkout
                var rewritten = parsed.Models.Select(m => RewriteToBundledIfPresent(m)).ToList();
                return new CatalogLoadResult
                {
                    Models = rewritten,
                    Source = "bundled:" + bundled,
                    CatalogVersion = parsed.CatalogVersion,
                    Notes = parsed.Notes,
                    Warnings = errors
                };
            }
            catch (Exception ex)
            {
                errors.Add("bundled: " + ex.Message);
            }
        }

        var fallback = BuiltInCatalog();
        return new CatalogLoadResult
        {
            Models = fallback,
            Source = "builtin",
            CatalogVersion = "builtin",
            Notes = "Wbudowany katalog (brak sieci / pliku).",
            Warnings = errors
        };
    }

    public static async Task DownloadAsync(
        RemoteClassificationModelInfo model,
        IProgress<double>? progress = null,
        IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        if (model is null) throw new ArgumentNullException(nameof(model));
        if (string.IsNullOrWhiteSpace(model.Id)) throw new ArgumentException("Brak Id modelu.");
        if (string.IsNullOrWhiteSpace(model.DownloadUrl)) throw new ArgumentException("Brak DownloadUrl.");

        EnsureCacheDirectory();
        string dest = LocalPathFor(model.Id);
        string temp = dest + ".partial";

        status?.Report($"Pobieranie „{model.Name}”…");
        progress?.Report(0);

        // file:// lub lokalna ścieżka (bundled / smoke)
        if (TryResolveLocalSource(model.DownloadUrl, out string localSrc))
        {
            await CopyLocalAsync(localSrc, temp, progress, ct).ConfigureAwait(false);
        }
        else
        {
            await DownloadHttpAsync(model.DownloadUrl, temp, progress, ct).ConfigureAwait(false);
        }

        await VerifySha256Async(temp, model.Sha256, ct).ConfigureAwait(false);
        // szybka walidacja formatu
        await using (var fs = File.OpenRead(temp))
        {
            var probe = await JsonSerializer.DeserializeAsync<ClassificationModelProbe>(fs, JsonOpts, ct)
                .ConfigureAwait(false);
            if (probe?.Trees is null || probe.Trees.Count == 0)
                throw new InvalidDataException("Pobrany plik nie wygląda na model .geoapp-cls.json (brak drzew).");
        }

        if (File.Exists(dest)) File.Delete(dest);
        File.Move(temp, dest);
        progress?.Report(1);
        status?.Report($"Zapisano w cache: {dest}");
    }

    public static Task<ClassificationModel> LoadCachedAsync(string modelId, CancellationToken ct = default)
    {
        string path = LocalPathFor(modelId);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Model „{modelId}” nie jest w cache lokalnym.", path);
        return ClassificationModel.LoadAsync(path, ct);
    }

    /// <summary>Skopiuj bundled → cache bez sieci (pierwszy start / smoke).</summary>
    public static async Task<bool> TrySeedFromBundledAsync(string modelId, CancellationToken ct = default)
    {
        string bundledFile = Path.Combine(BundledModelsDirectory, SanitizeId(modelId) + ".geoapp-cls.json");
        if (!File.Exists(bundledFile)) return false;
        EnsureCacheDirectory();
        string dest = LocalPathFor(modelId);
        await using var src = File.OpenRead(bundledFile);
        await using var dst = File.Create(dest);
        await src.CopyToAsync(dst, ct).ConfigureAwait(false);
        return true;
    }

    public static IReadOnlyList<string> ListCachedModelIds()
    {
        EnsureCacheDirectory();
        return Directory.GetFiles(CacheDirectory, "*.geoapp-cls.json")
            .Select(f => Path.GetFileNameWithoutExtension(f)!)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static void DeleteCached(string modelId)
    {
        string path = LocalPathFor(modelId);
        if (File.Exists(path)) File.Delete(path);
    }

    private static RemoteClassificationModelInfo RewriteToBundledIfPresent(RemoteClassificationModelInfo m)
    {
        string local = Path.Combine(BundledModelsDirectory, SanitizeId(m.Id) + ".geoapp-cls.json");
        if (!File.Exists(local)) return m;
        return new RemoteClassificationModelInfo
        {
            Id = m.Id,
            Name = m.Name,
            Description = m.Description,
            License = m.License,
            Source = m.Source,
            DownloadUrl = new Uri(local).AbsoluteUri,
            Sha256 = m.Sha256,
            SizeBytes = m.SizeBytes > 0 ? m.SizeBytes : new FileInfo(local).Length,
            Format = m.Format,
            Version = m.Version,
            Tags = m.Tags
        };
    }

    private static bool TryResolveLocalSource(string urlOrPath, out string localPath)
    {
        localPath = "";
        if (string.IsNullOrWhiteSpace(urlOrPath)) return false;
        if (urlOrPath.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            localPath = new Uri(urlOrPath).LocalPath;
            return File.Exists(localPath);
        }
        if (File.Exists(urlOrPath))
        {
            localPath = urlOrPath;
            return true;
        }
        // relative to bundled dir
        string bundled = Path.Combine(BundledModelsDirectory, urlOrPath);
        if (File.Exists(bundled))
        {
            localPath = bundled;
            return true;
        }
        return false;
    }

    private static async Task CopyLocalAsync(string src, string dest, IProgress<double>? progress, CancellationToken ct)
    {
        await using var input = File.OpenRead(src);
        long total = input.Length;
        await using var output = File.Create(dest);
        var buffer = new byte[64 * 1024];
        long copied = 0;
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            copied += read;
            if (total > 0) progress?.Report(copied / (double)total);
        }
    }

    private static async Task DownloadHttpAsync(string url, string dest, IProgress<double>? progress, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long? total = resp.Content.Headers.ContentLength;
        await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = File.Create(dest);
        var buffer = new byte[64 * 1024];
        long copied = 0;
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            copied += read;
            if (total is > 0) progress?.Report(copied / (double)total.Value);
            else progress?.Report(Math.Min(0.95, copied / 50_000.0));
        }
    }

    private static async Task VerifySha256Async(string path, string? expectedHex, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expectedHex)) return;
        await using var fs = File.OpenRead(path);
        byte[] hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        string actual = Convert.ToHexString(hash).ToLowerInvariant();
        string expected = expectedHex.Trim().ToLowerInvariant().Replace("-", "", StringComparison.Ordinal);
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
            throw new InvalidDataException($"SHA-256 niezgodne: oczekiwano {expected}, jest {actual}.");
    }

    private static (string? CatalogVersion, string? Notes, List<RemoteClassificationModelInfo> Models) ParseCatalog(string json)
    {
        var dto = JsonSerializer.Deserialize<RemoteClassificationCatalogDto>(json, JsonOpts)
                  ?? throw new InvalidDataException("Pusty katalog modeli.");
        var list = new List<RemoteClassificationModelInfo>();
        foreach (var m in dto.Models ?? [])
        {
            if (string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.DownloadUrl))
                continue;
            list.Add(new RemoteClassificationModelInfo
            {
                Id = m.Id.Trim(),
                Name = string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name!,
                Description = m.Description ?? "",
                License = m.License ?? "MIT",
                Source = m.Source ?? "open weights",
                DownloadUrl = m.DownloadUrl!,
                Sha256 = m.Sha256,
                SizeBytes = m.SizeBytes,
                Format = string.IsNullOrWhiteSpace(m.Format) ? "geoapp-cls-json" : m.Format!,
                Version = string.IsNullOrWhiteSpace(m.Version) ? "1" : m.Version!,
                Tags = m.Tags ?? []
            });
        }
        if (list.Count == 0)
            throw new InvalidDataException("Katalog nie zawiera żadnego modelu.");
        return (dto.CatalogVersion, dto.Notes, list);
    }

    private static string SanitizeId(string id)
    {
        var sb = new StringBuilder(id.Length);
        foreach (char c in id)
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_' or '.')
                sb.Append(c);
            else
                sb.Append('_');
        }
        return sb.Length == 0 ? "model" : sb.ToString();
    }

    private static HttpClient CreateHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP-ClassificationModelDownloader/0.3");
        return c;
    }

    private static string EmbeddedCatalogJson() => """
    {
      "catalogVersion": "1.0",
      "updatedUtc": "2026-11-30T00:00:00Z",
      "notes": "GeoAPP open-weights classification models (ensemble). MIT. Udoskonalone profile ALS/MLS/TLS — nie port 1:1 zewnętrznych sieci.",
      "models": [
        {
          "id": "geoapp-als-hag-v1",
          "name": "GeoAPP ALS HAG v1",
          "description": "Open weights: ALS / lotnicze — warstwy HAG + intensywność (grunt, roślinność, budynek). Ensemble drzew na cechach GeoAPP.",
          "license": "MIT",
          "source": "GeoAPP synthetic ALS open weights",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/geoapp-als-hag-v1.geoapp-cls.json",
          "sha256": "42697f35b694be5c18e802e43d0c34646b34022a4a3537d53d8cf1570fd800ca",
          "sizeBytes": 6360,
          "format": "geoapp-cls-json",
          "version": "1",
          "tags": ["als", "hag", "open-weights"]
        },
        {
          "id": "geoapp-mls-urban-v1",
          "name": "GeoAPP MLS Urban v1",
          "description": "Open weights: MLS miejski — nawierzchnia / grunt / fasady / roślinność. Ensemble + cechy intensywność/HAG.",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS open weights",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/geoapp-mls-urban-v1.geoapp-cls.json",
          "sha256": "7e63a06d9e9557d05e57d5b2c68b4fc7334d7a93b557c8fcbedff9d13508def8",
          "sizeBytes": 6432,
          "format": "geoapp-cls-json",
          "version": "1",
          "tags": ["mls", "urban", "open-weights"]
        },
        {
          "id": "geoapp-tls-scene-v1",
          "name": "GeoAPP TLS Scene v1",
          "description": "Open weights: TLS scena (teren + obiekty) — klasy ASPRS z cech HAG/intensywność. Udoskonalenie GeoAPP.",
          "license": "MIT",
          "source": "GeoAPP synthetic TLS open weights",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/geoapp-tls-scene-v1.geoapp-cls.json",
          "sha256": "0baf2761267c848018a86992330e5a2d2c74a8a6403e77db916f639eed1790f4",
          "sizeBytes": 6372,
          "format": "geoapp-cls-json",
          "version": "1",
          "tags": ["tls", "scene", "open-weights"]
        }
      ]
    }
    """;

    private sealed class ClassificationModelProbe
    {
        public List<object>? Trees { get; set; }
    }

    public sealed class CatalogLoadResult
    {
        public required IReadOnlyList<RemoteClassificationModelInfo> Models { get; init; }
        public required string Source { get; init; }
        public string? CatalogVersion { get; init; }
        public string? Notes { get; init; }
        public IReadOnlyList<string> Warnings { get; init; } = [];
    }
}
