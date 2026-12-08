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
/// Katalog, pobieranie i lokalny cache modeli klasyfikacji z publicznych hubów OSS
/// (Hugging Face, GitHub raw, bundled GeoAPP). Formaty: .geoapp-cls.json (native)
/// oraz ONNX / torch z jasnym bridge adapterem.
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
            string beside = Path.Combine(AppContext.BaseDirectory, "models", "classification");
            if (Directory.Exists(beside)) return beside;
            string cwd = Path.Combine(Directory.GetCurrentDirectory(), "models", "classification");
            if (Directory.Exists(cwd)) return cwd;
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

    public static string ModelDirectory(string modelId) =>
        Path.Combine(CacheDirectory, SanitizeId(modelId));

    public static string LocalPathFor(string modelId) =>
        Path.Combine(CacheDirectory, SanitizeId(modelId) + ".geoapp-cls.json");

    public static string WeightsPath(RemoteClassificationModelInfo model)
    {
        if (model.IsNativeGeoApp)
            return LocalPathFor(model.Id);
        return Path.Combine(ModelDirectory(model.Id), string.IsNullOrWhiteSpace(model.FileName) ? "model.onnx" : model.FileName);
    }

    public static string? SidecarPath(RemoteClassificationModelInfo model)
    {
        if (string.IsNullOrWhiteSpace(model.SidecarUrl)) return null;
        string name = GuessSidecarFileName(model.SidecarUrl);
        return Path.Combine(ModelDirectory(model.Id), name);
    }

    public static bool IsCached(string modelId)
    {
        if (File.Exists(LocalPathFor(modelId))) return true;
        string dir = ModelDirectory(modelId);
        if (!Directory.Exists(dir)) return false;
        // katalog z wagami lub przynajmniej sidecar+manifest (częściowy cache)
        return Directory.EnumerateFiles(dir).Any();
    }

    public static bool IsFullyCached(RemoteClassificationModelInfo model)
    {
        if (model.IsNativeGeoApp)
            return File.Exists(LocalPathFor(model.Id));
        if (!File.Exists(WeightsPath(model))) return false;
        string? sc = SidecarPath(model);
        if (sc is not null && !File.Exists(sc)) return false;
        return true;
    }

    public static void EnsureCacheDirectory() => Directory.CreateDirectory(CacheDirectory);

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

        string bundled = Path.Combine(BundledModelsDirectory, CatalogFileName);
        if (File.Exists(bundled))
        {
            try
            {
                string json = await File.ReadAllTextAsync(bundled, ct).ConfigureAwait(false);
                var parsed = ParseCatalog(json);
                var rewritten = parsed.Models.Select(RewriteToBundledIfPresent).ToList();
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

        return new CatalogLoadResult
        {
            Models = BuiltInCatalog(),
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

        if (model.IsNativeGeoApp)
        {
            await DownloadNativeAsync(model, progress, status, ct).ConfigureAwait(false);
            return;
        }

        await DownloadOssBundleAsync(model, progress, status, ct).ConfigureAwait(false);
    }

    public static Task<ClassificationModel> LoadCachedAsync(string modelId, CancellationToken ct = default)
    {
        string path = LocalPathFor(modelId);
        if (!File.Exists(path))
            throw new FileNotFoundException(
                $"Model natywny „{modelId}” nie jest w cache (ONNX/torch → użyj OssClassificationBridge).", path);
        return ClassificationModel.LoadAsync(path, ct);
    }

    public static async Task<OssClassificationBridge.BridgeContext> LoadBridgeAsync(
        RemoteClassificationModelInfo model,
        CancellationToken ct = default)
    {
        if (!IsCached(model.Id))
            throw new FileNotFoundException($"Model „{model.Id}” nie jest w cache lokalnym.");
        var ctx = OssClassificationBridge.Open(model);
        await OssClassificationBridge.WriteManifestAsync(ctx, ct).ConfigureAwait(false);
        return ctx;
    }

    /// <summary>Skopiuj bundled → cache bez sieci (pierwszy start / smoke) — tylko native.</summary>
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
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(CacheDirectory, "*.geoapp-cls.json"))
            ids.Add(Path.GetFileNameWithoutExtension(f)!);
        foreach (var d in Directory.GetDirectories(CacheDirectory))
        {
            string name = Path.GetFileName(d);
            if (!string.IsNullOrEmpty(name) && Directory.EnumerateFiles(d).Any())
                ids.Add(name);
        }
        return ids.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void DeleteCached(string modelId)
    {
        string path = LocalPathFor(modelId);
        if (File.Exists(path)) File.Delete(path);
        string dir = ModelDirectory(modelId);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    private static async Task DownloadNativeAsync(
        RemoteClassificationModelInfo model,
        IProgress<double>? progress,
        IProgress<string>? status,
        CancellationToken ct)
    {
        string dest = LocalPathFor(model.Id);
        string temp = dest + ".partial";
        status?.Report($"Pobieranie „{model.Name}”…");
        progress?.Report(0);

        if (TryResolveLocalSource(model.DownloadUrl, out string localSrc))
            await CopyLocalAsync(localSrc, temp, progress, ct).ConfigureAwait(false);
        else
            await DownloadHttpAsync(model.DownloadUrl, temp, progress, ct).ConfigureAwait(false);

        await VerifySha256Async(temp, model.Sha256, ct).ConfigureAwait(false);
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

    private static async Task DownloadOssBundleAsync(
        RemoteClassificationModelInfo model,
        IProgress<double>? progress,
        IProgress<string>? status,
        CancellationToken ct)
    {
        string dir = ModelDirectory(model.Id);
        Directory.CreateDirectory(dir);
        string weightsDest = WeightsPath(model);
        string weightsTemp = weightsDest + ".partial";

        status?.Report($"Pobieranie wag OSS „{model.Name}” ({model.Hub})…");
        progress?.Report(0);

        bool hasSidecar = !string.IsNullOrWhiteSpace(model.SidecarUrl);
        double weightShare = hasSidecar ? 0.85 : 1.0;

        var weightProgress = new Progress<double>(p => progress?.Report(p * weightShare));
        if (TryResolveLocalSource(model.DownloadUrl, out string localW))
            await CopyLocalAsync(localW, weightsTemp, weightProgress, ct).ConfigureAwait(false);
        else
            await DownloadHttpAsync(model.DownloadUrl, weightsTemp, weightProgress, ct).ConfigureAwait(false);

        await VerifySha256Async(weightsTemp, model.Sha256, ct).ConfigureAwait(false);
        if (File.Exists(weightsDest)) File.Delete(weightsDest);
        File.Move(weightsTemp, weightsDest);

        if (hasSidecar)
        {
            string? scPath = SidecarPath(model)
                             ?? throw new InvalidOperationException("Brak ścieżki sidecara.");
            string scTemp = scPath + ".partial";
            status?.Report($"Pobieranie sidecar (meta) „{model.Name}”…");
            var scProgress = new Progress<double>(p => progress?.Report(weightShare + p * (1 - weightShare)));
            if (TryResolveLocalSource(model.SidecarUrl!, out string localSc))
                await CopyLocalAsync(localSc, scTemp, scProgress, ct).ConfigureAwait(false);
            else
                await DownloadHttpAsync(model.SidecarUrl!, scTemp, scProgress, ct).ConfigureAwait(false);
            await VerifySha256Async(scTemp, model.SidecarSha256, ct).ConfigureAwait(false);
            if (File.Exists(scPath)) File.Delete(scPath);
            File.Move(scTemp, scPath);
        }

        var ctx = OssClassificationBridge.Open(model);
        await OssClassificationBridge.WriteManifestAsync(ctx, ct).ConfigureAwait(false);

        progress?.Report(1);
        status?.Report($"OSS cache: {dir} (adapter={model.Adapter})");
    }

    private static RemoteClassificationModelInfo RewriteToBundledIfPresent(RemoteClassificationModelInfo m)
    {
        if (!m.IsNativeGeoApp) return m;
        string local = Path.Combine(BundledModelsDirectory, SanitizeId(m.Id) + ".geoapp-cls.json");
        if (!File.Exists(local)) return m;
        return CloneWith(m, downloadUrl: new Uri(local).AbsoluteUri,
            sizeBytes: m.SizeBytes > 0 ? m.SizeBytes : new FileInfo(local).Length);
    }

    private static RemoteClassificationModelInfo CloneWith(
        RemoteClassificationModelInfo m,
        string? downloadUrl = null,
        long? sizeBytes = null) =>
        new()
        {
            Id = m.Id,
            Name = m.Name,
            Description = m.Description,
            License = m.License,
            Source = m.Source,
            DownloadUrl = downloadUrl ?? m.DownloadUrl,
            Sha256 = m.Sha256,
            SizeBytes = sizeBytes ?? m.SizeBytes,
            Format = m.Format,
            Version = m.Version,
            Tags = m.Tags,
            Hub = m.Hub,
            HomepageUrl = m.HomepageUrl,
            Adapter = m.Adapter,
            SidecarUrl = m.SidecarUrl,
            SidecarSha256 = m.SidecarSha256,
            SidecarSizeBytes = m.SidecarSizeBytes,
            FileName = m.FileName,
            AsprsMap = m.AsprsMap
        };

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
        var buffer = new byte[256 * 1024];
        long copied = 0;
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            copied += read;
            if (total is > 0) progress?.Report(copied / (double)total.Value);
            else progress?.Report(Math.Min(0.95, copied / 5_000_000.0));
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

    private static string GuessSidecarFileName(string url)
    {
        try
        {
            string path = new Uri(url).AbsolutePath;
            string name = Path.GetFileName(path);
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        catch { /* ignore */ }
        return "sidecar.meta.json";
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
            string format = string.IsNullOrWhiteSpace(m.Format) ? "geoapp-cls-json" : m.Format!;
            string adapter = string.IsNullOrWhiteSpace(m.Adapter)
                ? (format.Contains("onnx", StringComparison.OrdinalIgnoreCase)
                    ? ClassificationModelAdapters.OnnxRuntimeBridge
                    : format.Contains("torch", StringComparison.OrdinalIgnoreCase) || format.Contains("tensorrt", StringComparison.OrdinalIgnoreCase)
                        ? ClassificationModelAdapters.TorchBridge
                        : ClassificationModelAdapters.NativeGeoAppCls)
                : m.Adapter!;
            string fileName = string.IsNullOrWhiteSpace(m.FileName)
                ? (adapter == ClassificationModelAdapters.NativeGeoAppCls ? "model.geoapp-cls.json" : "model.onnx")
                : m.FileName!;
            list.Add(new RemoteClassificationModelInfo
            {
                Id = m.Id.Trim(),
                Name = string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name!,
                Description = m.Description ?? "",
                License = m.License ?? "unknown",
                Source = m.Source ?? "open weights",
                DownloadUrl = m.DownloadUrl!,
                Sha256 = m.Sha256,
                SizeBytes = m.SizeBytes,
                Format = format,
                Version = string.IsNullOrWhiteSpace(m.Version) ? "1" : m.Version!,
                Tags = m.Tags ?? [],
                Hub = string.IsNullOrWhiteSpace(m.Hub) ? "geoapp" : m.Hub!,
                HomepageUrl = m.HomepageUrl,
                Adapter = adapter,
                SidecarUrl = m.SidecarUrl,
                SidecarSha256 = m.SidecarSha256,
                SidecarSizeBytes = m.SidecarSizeBytes,
                FileName = fileName,
                AsprsMap = m.AsprsMap ?? new Dictionary<string, byte>()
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
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP-ClassificationModelDownloader/0.3.7");
        return c;
    }

    private static string EmbeddedCatalogJson() => """
    {
      "catalogVersion": "2.3",
      "updatedUtc": "2026-12-08T22:15:00Z",
      "notes": "GeoAPP + publiczne huby OSS (Hugging Face). Native .geoapp-cls.json + ONNX/torch z bridge (nie port 1:1). Urban v2 + one-class specialists (F1+≥90%, hillclimb 0.8.6).",
      "models": [
        {
          "id": "geoapp-als-hag-v1",
          "name": "GeoAPP ALS HAG v1",
          "description": "Native GeoAPP: ALS / lotnicze — HAG + intensywność.",
          "license": "MIT",
          "source": "GeoAPP synthetic ALS open weights",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/geoapp-als-hag-v1.geoapp-cls.json",
          "sha256": "566eafafa920ae8180f8121f6b794ac8a6ed0db85871e2883715ea9f79985999",
          "sizeBytes": 371444,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-als-hag-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["als", "hag", "native"]
        },
        {
          "id": "geoapp-mls-urban-v1",
          "name": "GeoAPP MLS Urban v1",
          "description": "Native GeoAPP: MLS miejski.",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS open weights",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/geoapp-mls-urban-v1.geoapp-cls.json",
          "sha256": "7d1ef40846790040c8939d72eb36ce4d849731865027f9fc04735b2bd7fa7018",
          "sizeBytes": 594241,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-mls-urban-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["mls", "urban", "native"]
        },
        {
          "id": "geoapp-mls-urban-v2",
          "name": "GeoAPP MLS Urban v2 (semantic F1)",
          "description": "Native GeoAPP: MLS urban F1 — grunt/chodnik/pojazd/płot/roślinność/drzewa/budynek.",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS urban semantic open weights",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/geoapp-mls-urban-v2.geoapp-cls.json",
          "sha256": "c00a04c4fae36c15f26a95d39a5a8b4f5df5549b00bc59be2db19bad392c6ea3",
          "sizeBytes": 1232936,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-mls-urban-v2.geoapp-cls.json",
          "version": "2",
          "tags": ["mls", "urban", "vehicle", "fence", "sidewalk", "tree", "f1", "native"]
        },
        {
          "id": "geoapp-tls-scene-v1",
          "name": "GeoAPP TLS Scene v1",
          "description": "Native GeoAPP: TLS scena.",
          "license": "MIT",
          "source": "GeoAPP synthetic TLS open weights",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/geoapp-tls-scene-v1.geoapp-cls.json",
          "sha256": "c8da9d1ed2547e8e0df2407263c7de092d7e8f9d2d96e5f9c60e9ffde26abb85",
          "sizeBytes": 399358,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-tls-scene-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["tls", "scene", "native"]
        },
        {
          "id": "geoapp-spec-ground-v1",
          "name": "GeoAPP Specialist Grunt v1",
          "description": "One-class: grunt vs rest (F1+≥90%).",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS urban one-class",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/specialists/geoapp-spec-ground-v1.geoapp-cls.json",
          "sha256": "344b5c2434ef836a89b085e71033536a8a2f21b71b75e2601a3de66d412ea9be",
          "sizeBytes": 986958,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-spec-ground-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["specialist", "one-class", "ground", "native"]
        },
        {
          "id": "geoapp-spec-vehicle-v1",
          "name": "GeoAPP Specialist Pojazd v1",
          "description": "One-class: pojazd vs rest (F1+≥90%).",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS urban one-class",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/specialists/geoapp-spec-vehicle-v1.geoapp-cls.json",
          "sha256": "88c700b12ec75fabb1b1c54aad04e16d4f895aa3227869081c9c435babd5cc61",
          "sizeBytes": 1880083,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-spec-vehicle-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["specialist", "one-class", "vehicle", "native"]
        },
        {
          "id": "geoapp-spec-lowveg-v1",
          "name": "GeoAPP Specialist Niska roślinność v1",
          "description": "One-class: niska roślinność vs rest (F1+≥90%).",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS urban one-class",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/specialists/geoapp-spec-lowveg-v1.geoapp-cls.json",
          "sha256": "336f3089d45696f734fb1c8b48a6d2526c7a55eb1c4fe87630d71ea6fa7057c5",
          "sizeBytes": 225734,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-spec-lowveg-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["specialist", "one-class", "lowveg", "native"]
        },
        {
          "id": "geoapp-spec-trees-v1",
          "name": "GeoAPP Specialist Drzewa v1",
          "description": "One-class: drzewa vs rest (F1+≥90%).",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS urban one-class",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/specialists/geoapp-spec-trees-v1.geoapp-cls.json",
          "sha256": "7f75f870b035143784a044056509f3dd5b56037b8b9751a676c5ddd6890202fd",
          "sizeBytes": 230254,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-spec-trees-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["specialist", "one-class", "trees", "native"]
        },
        {
          "id": "geoapp-spec-building-v1",
          "name": "GeoAPP Specialist Budynek v1",
          "description": "One-class: budynek vs rest (F1+≥90%).",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS urban one-class",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/specialists/geoapp-spec-building-v1.geoapp-cls.json",
          "sha256": "374ca2502fde7599b6c21f2be8daf981d040cac455f0819693f4d9203aa6cc90",
          "sizeBytes": 392278,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-spec-building-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["specialist", "one-class", "building", "native"]
        },
        {
          "id": "geoapp-spec-sidewalk-v1",
          "name": "GeoAPP Specialist Chodnik v1",
          "description": "One-class: chodnik vs rest (F1+≥90%).",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS urban one-class",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/specialists/geoapp-spec-sidewalk-v1.geoapp-cls.json",
          "sha256": "7883f493166a056f2776e7bf879b0afef669dc768c51c6c90650922ed39d1aac",
          "sizeBytes": 3242477,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-spec-sidewalk-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["specialist", "one-class", "sidewalk", "native"]
        },
        {
          "id": "geoapp-spec-fence-v1",
          "name": "GeoAPP Specialist Płot v1",
          "description": "One-class: płot vs rest (F1+≥90%).",
          "license": "MIT",
          "source": "GeoAPP synthetic MLS urban one-class",
          "hub": "geoapp",
          "adapter": "native-geoapp-cls",
          "downloadUrl": "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/classification/specialists/geoapp-spec-fence-v1.geoapp-cls.json",
          "sha256": "d9d40ea5116a80b5c358312896269654b6573a4642f2ecbc5e249fb2b3d22c0f",
          "sizeBytes": 1174180,
          "format": "geoapp-cls-json",
          "fileName": "geoapp-spec-fence-v1.geoapp-cls.json",
          "version": "1",
          "tags": ["specialist", "one-class", "fence", "native"]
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
