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
/// Katalog / cache / download publicznych modeli scene AI (ONNX + classical).
/// Wzorowane na <see cref="RemoteClassificationModelService"/>.
/// </summary>
public static class SceneAiModelCatalogService
{
    public const string DefaultCatalogUrl =
        "https://raw.githubusercontent.com/kamil05-ship-it/GeoAPP/main/models/scene-ai/catalog.json";

    public const string CatalogFileName = "catalog.json";
    public const string CustomLocalId = "local-custom";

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
            return Path.Combine(root, "GeoAPP", "SceneAiModels");
        }
    }

    public static string BundledDirectory
    {
        get
        {
            string beside = Path.Combine(AppContext.BaseDirectory, "models", "scene-ai");
            if (Directory.Exists(beside)) return beside;
            string cwd = Path.Combine(Directory.GetCurrentDirectory(), "models", "scene-ai");
            if (Directory.Exists(cwd)) return cwd;
            string? dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && dir is not null; i++)
            {
                string candidate = Path.Combine(dir, "models", "scene-ai");
                if (Directory.Exists(candidate)) return candidate;
                dir = Directory.GetParent(dir)?.FullName;
            }
            return beside;
        }
    }

    public static string ModelDirectory(string modelId) =>
        Path.Combine(CacheDirectory, SanitizeId(modelId));

    public static string WeightsPath(SceneAiModelInfo model)
    {
        if (model.IsClassical) return "";
        if (!string.IsNullOrWhiteSpace(model.DownloadUrl) && model.DownloadUrl.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (TryResolveLocalSource(model.DownloadUrl, out string local))
                return local;
        }
        return Path.Combine(ModelDirectory(model.Id),
            string.IsNullOrWhiteSpace(model.FileName) ? "model.onnx" : model.FileName);
    }

    public static bool IsCached(SceneAiModelInfo model)
    {
        if (model.IsClassical) return true;
        if (string.Equals(model.Id, CustomLocalId, StringComparison.OrdinalIgnoreCase))
            return File.Exists(WeightsPath(model));
        string path = WeightsPath(model);
        return !string.IsNullOrEmpty(path) && File.Exists(path);
    }

    public static void EnsureCacheDirectory() => Directory.CreateDirectory(CacheDirectory);

    public static IReadOnlyList<SceneAiModelInfo> BuiltInCatalog() =>
        ParseCatalog(EmbeddedCatalogJson()).Models;

    public static SceneAiModelInfo CreateLocalCustom(string localPath)
    {
        if (string.IsNullOrWhiteSpace(localPath) || !File.Exists(localPath))
            throw new FileNotFoundException("Brak lokalnego modelu scene AI.", localPath);

        string ext = Path.GetExtension(localPath).ToLowerInvariant();
        bool geoapp = ext is ".json" || localPath.EndsWith(".geoapp-v2c.json", StringComparison.OrdinalIgnoreCase);
        return new SceneAiModelInfo
        {
            Id = CustomLocalId,
            Name = "Lokalny: " + Path.GetFileName(localPath),
            Description = "Model wskazany przez użytkownika: " + localPath,
            License = "użytkownik / zewnętrzna",
            LicenseNote = "Licencja zależy od pliku lokalnego — sprawdź źródło wag.",
            Source = localPath,
            Hub = "local",
            Adapter = geoapp ? SceneAiModelAdapters.GeoAppV2c : SceneAiModelAdapters.LocalOnnx,
            Kind = SceneAiModelKind.CustomLocal,
            DownloadUrl = "file://" + localPath.Replace('\\', '/'),
            Format = geoapp ? "geoapp-v2c-json" : "onnx",
            FileName = Path.GetFileName(localPath),
            Version = "local",
            Tags = ["local", "custom"]
        };
    }

    public static async Task<CatalogLoadResult> LoadCatalogAsync(
        bool preferRemote = true,
        CancellationToken ct = default)
    {
        EnsureCacheDirectory();
        var errors = new List<string>();

        if (preferRemote)
        {
            try
            {
                using var resp = await Http.GetAsync(DefaultCatalogUrl, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var parsed = ParseCatalog(json);
                await File.WriteAllTextAsync(Path.Combine(CacheDirectory, CatalogFileName), json, ct)
                    .ConfigureAwait(false);
                return new CatalogLoadResult
                {
                    Models = parsed.Models,
                    Source = "remote:" + DefaultCatalogUrl,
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

        string bundled = Path.Combine(BundledDirectory, CatalogFileName);
        if (File.Exists(bundled))
        {
            try
            {
                string json = await File.ReadAllTextAsync(bundled, ct).ConfigureAwait(false);
                var parsed = ParseCatalog(json);
                return new CatalogLoadResult
                {
                    Models = parsed.Models,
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
            Notes = "Wbudowany katalog scene AI.",
            Warnings = errors
        };
    }

    public static async Task DownloadAsync(
        SceneAiModelInfo model,
        IProgress<double>? progress = null,
        IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.IsClassical)
        {
            progress?.Report(1);
            status?.Report("Classical — bez pobierania.");
            return;
        }
        if (string.IsNullOrWhiteSpace(model.DownloadUrl))
            throw new ArgumentException("Brak DownloadUrl.");
        if (model.DownloadUrl.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            progress?.Report(1);
            status?.Report("Lokalny plik — już dostępny.");
            return;
        }

        EnsureCacheDirectory();
        string dir = ModelDirectory(model.Id);
        Directory.CreateDirectory(dir);
        string dest = WeightsPath(model);
        string temp = dest + ".partial";

        status?.Report($"Pobieranie scene AI „{model.Name}” ({model.License})…");
        progress?.Report(0);

        if (TryResolveLocalSource(model.DownloadUrl, out string localSrc))
            await CopyLocalAsync(localSrc, temp, progress, ct).ConfigureAwait(false);
        else
            await DownloadHttpAsync(model.DownloadUrl, temp, progress, ct).ConfigureAwait(false);

        await VerifySha256Async(temp, model.Sha256, ct).ConfigureAwait(false);
        if (File.Exists(dest)) File.Delete(dest);
        File.Move(temp, dest);

        if (!string.IsNullOrWhiteSpace(model.SidecarUrl))
        {
            string scName = Path.GetFileName(new Uri(model.SidecarUrl).AbsolutePath);
            if (string.IsNullOrWhiteSpace(scName)) scName = "sidecar.meta.json";
            string scPath = Path.Combine(dir, scName);
            string scTemp = scPath + ".partial";
            status?.Report("Pobieranie sidecar…");
            await DownloadHttpAsync(model.SidecarUrl, scTemp, null, ct).ConfigureAwait(false);
            await VerifySha256Async(scTemp, model.SidecarSha256, ct).ConfigureAwait(false);
            if (File.Exists(scPath)) File.Delete(scPath);
            File.Move(scTemp, scPath);
        }

        progress?.Report(1);
        status?.Report($"Zapisano w cache: {dest}");
    }

    public static void DeleteCached(string modelId)
    {
        string dir = ModelDirectory(modelId);
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }

    private static async Task DownloadHttpAsync(
        string url, string dest, IProgress<double>? progress, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long? len = resp.Content.Headers.ContentLength;
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = File.Create(dest);
        var buf = new byte[1024 * 256];
        long done = 0;
        int n;
        while ((n = await src.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            if (len is > 0)
                progress?.Report(Math.Clamp(done / (double)len.Value, 0, 1));
        }
        progress?.Report(1);
    }

    private static async Task CopyLocalAsync(
        string src, string dest, IProgress<double>? progress, CancellationToken ct)
    {
        await using var s = File.OpenRead(src);
        await using var d = File.Create(dest);
        long len = s.Length;
        var buf = new byte[1024 * 256];
        long done = 0;
        int n;
        while ((n = await s.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false)) > 0)
        {
            await d.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            if (len > 0) progress?.Report(done / (double)len);
        }
        progress?.Report(1);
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

    private static bool TryResolveLocalSource(string urlOrPath, out string path)
    {
        path = "";
        if (string.IsNullOrWhiteSpace(urlOrPath)) return false;
        if (urlOrPath.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            path = Uri.UnescapeDataString(urlOrPath["file://".Length..]);
            if (OperatingSystem.IsWindows() && path.StartsWith('/'))
                path = path.TrimStart('/');
            return File.Exists(path);
        }
        if (File.Exists(urlOrPath))
        {
            path = urlOrPath;
            return true;
        }
        return false;
    }

    private static (string? CatalogVersion, string? Notes, List<SceneAiModelInfo> Models) ParseCatalog(string json)
    {
        var dto = JsonSerializer.Deserialize<SceneAiCatalogDto>(json, JsonOpts)
                  ?? throw new InvalidDataException("Pusty katalog scene AI.");
        var list = new List<SceneAiModelInfo>();
        foreach (var m in dto.Models ?? [])
        {
            if (string.IsNullOrWhiteSpace(m.Id)) continue;
            string adapter = string.IsNullOrWhiteSpace(m.Adapter)
                ? SceneAiModelAdapters.OnnxRuntime
                : m.Adapter!;
            var kind = ParseKind(m.Kind, adapter);
            if (kind != SceneAiModelKind.Classical && string.IsNullOrWhiteSpace(m.DownloadUrl) &&
                !string.Equals(adapter, SceneAiModelAdapters.ClassicalCues, StringComparison.OrdinalIgnoreCase))
                continue;

            list.Add(new SceneAiModelInfo
            {
                Id = m.Id.Trim(),
                Name = string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name!,
                Description = m.Description ?? "",
                License = m.License ?? "unknown",
                LicenseNote = m.LicenseNote ?? "",
                Source = m.Source ?? "open weights",
                DownloadUrl = m.DownloadUrl,
                Sha256 = m.Sha256,
                SizeBytes = m.SizeBytes,
                Format = string.IsNullOrWhiteSpace(m.Format) ? "onnx" : m.Format!,
                Version = string.IsNullOrWhiteSpace(m.Version) ? "1" : m.Version!,
                Tags = m.Tags ?? [],
                Hub = string.IsNullOrWhiteSpace(m.Hub) ? "geoapp" : m.Hub!,
                HomepageUrl = m.HomepageUrl,
                Adapter = adapter,
                Kind = kind,
                FileName = string.IsNullOrWhiteSpace(m.FileName) ? "model.onnx" : m.FileName!,
                SidecarUrl = m.SidecarUrl,
                SidecarSha256 = m.SidecarSha256,
                SidecarSizeBytes = m.SidecarSizeBytes,
                InputHeight = m.InputHeight,
                InputWidth = m.InputWidth,
                InputName = m.InputName,
                OutputName = m.OutputName
            });
        }
        if (list.Count == 0)
            throw new InvalidDataException("Katalog scene AI jest pusty.");
        return (dto.CatalogVersion, dto.Notes, list);
    }

    private static SceneAiModelKind ParseKind(string? kind, string adapter)
    {
        if (string.Equals(adapter, SceneAiModelAdapters.ClassicalCues, StringComparison.OrdinalIgnoreCase))
            return SceneAiModelKind.Classical;
        if (Enum.TryParse<SceneAiModelKind>(kind, ignoreCase: true, out var k))
            return k;
        return SceneAiModelKind.Monocular;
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
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(45) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP-SceneAiDownloader/0.7.15");
        return c;
    }

    private static string EmbeddedCatalogJson() => """
    {
      "catalogVersion": "1.0",
      "notes": "Builtin scene AI catalog.",
      "models": [
        {
          "id": "geoapp-classical-scene",
          "name": "GeoAPP Classical (cue'y)",
          "description": "Wbudowane cue'y depth/semantic bez pobierania.",
          "license": "MIT",
          "licenseNote": "Natywny kod GeoAPP — MIT.",
          "source": "GeoAPP",
          "hub": "geoapp",
          "adapter": "classical-cues",
          "kind": "Classical",
          "downloadUrl": "",
          "format": "builtin",
          "fileName": "",
          "version": "1",
          "tags": ["classical"]
        },
        {
          "id": "hf-depth-anything-v2-small",
          "name": "Depth Anything V2 Small (HF ONNX)",
          "description": "Monocular depth ONNX Apache-2.0.",
          "license": "Apache-2.0",
          "licenseNote": "Depth-Anything-V2-Small Apache-2.0.",
          "source": "onnx-community/depth-anything-v2-small",
          "hub": "huggingface",
          "homepageUrl": "https://huggingface.co/onnx-community/depth-anything-v2-small",
          "adapter": "onnx-runtime",
          "kind": "Depth",
          "downloadUrl": "https://huggingface.co/onnx-community/depth-anything-v2-small/resolve/main/onnx/model.onnx",
          "sha256": "afb6a5c28f3b6bf1618c6e43f02073ef9dfdc70e937502d51603e57b0a1df10c",
          "sizeBytes": 103915616,
          "format": "onnx",
          "fileName": "model.onnx",
          "version": "1",
          "inputHeight": 518,
          "inputWidth": 518,
          "inputName": "pixel_values",
          "outputName": "predicted_depth",
          "tags": ["depth", "onnx"]
        },
        {
          "id": "onnx-fcn-resnet50-coco",
          "name": "FCN-ResNet50 COCO (ONNX Zoo)",
          "description": "Semantic FCN Apache-2.0.",
          "license": "Apache-2.0",
          "source": "onnx/models FCN",
          "hub": "github",
          "adapter": "onnx-runtime",
          "kind": "Semantic",
          "downloadUrl": "https://github.com/onnx/models/raw/main/validated/vision/object_detection_segmentation/fcn/model/fcn-resnet50-12.onnx",
          "sizeBytes": 141193555,
          "format": "onnx",
          "fileName": "fcn-resnet50-12.onnx",
          "version": "12",
          "inputHeight": 224,
          "inputWidth": 224,
          "tags": ["semantic", "onnx"]
        },
        {
          "id": "hf-deeplabv3-mobilenetv2-voc",
          "name": "DeepLabV3-MobileNetV2 VOC (HF)",
          "description": "Semantic DeepLab VOC Apache-2.0.",
          "license": "Apache-2.0",
          "source": "ketiswp DeepLabV3-MobileNetV2",
          "hub": "huggingface",
          "adapter": "onnx-runtime",
          "kind": "Semantic",
          "downloadUrl": "https://huggingface.co/ketiswp/google-coral-DeepLabV3-MobileNetV2-1.0-PascalVOC-fp32-onnx/resolve/main/model.onnx",
          "format": "onnx",
          "fileName": "model.onnx",
          "version": "1",
          "inputHeight": 513,
          "inputWidth": 513,
          "tags": ["semantic", "deeplab", "onnx"]
        }
      ]
    }
    """;

    public sealed class CatalogLoadResult
    {
        public required IReadOnlyList<SceneAiModelInfo> Models { get; init; }
        public required string Source { get; init; }
        public string? CatalogVersion { get; init; }
        public string? Notes { get; init; }
        public IReadOnlyList<string> Warnings { get; init; } = [];
    }
}
