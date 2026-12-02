using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Lokalna biblioteka wytrenowanych modeli użytkownika
/// (%LocalAppData%/GeoAPP/UserClassificationModels) + export/import .geoapp-cls.json.
/// </summary>
public static class UserClassificationModelLibrary
{
    public const string FileExtension = ".geoapp-cls.json";

    public static string LibraryDirectory
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root))
                root = Path.GetTempPath();
            return Path.Combine(root, "GeoAPP", "UserClassificationModels");
        }
    }

    public sealed class Entry
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public required string Path { get; init; }
        public DateTime TrainedUtc { get; init; }
        public int TreeCount { get; init; }
        public int SampleCount { get; init; }
        public int FeatureCount { get; init; }
        public int MaxDepth { get; init; }
        public double TrainAccuracy { get; init; }
        public double ValidationAccuracy { get; init; }
        public string SummaryLine =>
            $"{Name} · drzewa={TreeCount}, depth≤{(MaxDepth > 0 ? MaxDepth : 1)}, feat={FeatureCount}, acc≈{TrainAccuracy:P0}" +
            (ValidationAccuracy > 0 ? $", val≈{ValidationAccuracy:P0}" : "");
    }

    public static void EnsureLibrary()
    {
        Directory.CreateDirectory(LibraryDirectory);
    }

    public static string PathForId(string id) =>
        Path.Combine(LibraryDirectory, SanitizeId(id) + FileExtension);

    public static async Task<string> SaveAsync(ClassificationModel model, string? preferredId = null, CancellationToken ct = default)
    {
        EnsureLibrary();
        string id = SanitizeId(preferredId ?? model.Name);
        if (string.IsNullOrWhiteSpace(id)) id = "user-model";
        string path = PathForId(id);
        await model.SaveAsync(path, ct).ConfigureAwait(false);
        return path;
    }

    public static async Task<ClassificationModel> LoadAsync(string idOrPath, CancellationToken ct = default)
    {
        string path = File.Exists(idOrPath) ? idOrPath : PathForId(idOrPath);
        if (!File.Exists(path))
            throw new FileNotFoundException("Brak modelu w bibliotece.", path);
        return await ClassificationModel.LoadAsync(path, ct).ConfigureAwait(false);
    }

    public static async Task<string> ExportAsync(ClassificationModel model, string destinationPath, CancellationToken ct = default)
    {
        string dir = Path.GetDirectoryName(destinationPath) ?? ".";
        Directory.CreateDirectory(dir);
        if (!destinationPath.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase) &&
            !destinationPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            destinationPath += FileExtension;
        await model.SaveAsync(destinationPath, ct).ConfigureAwait(false);
        return destinationPath;
    }

    public static async Task<(ClassificationModel Model, string LibraryPath)> ImportAsync(
        string sourcePath, bool alsoSaveToLibrary = true, CancellationToken ct = default)
    {
        var model = await ClassificationModel.LoadAsync(sourcePath, ct).ConfigureAwait(false);
        string libPath = sourcePath;
        if (alsoSaveToLibrary)
            libPath = await SaveAsync(model, model.Name, ct).ConfigureAwait(false);
        return (model, libPath);
    }

    public static bool Delete(string id)
    {
        string path = PathForId(id);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public static async Task<IReadOnlyList<Entry>> ListAsync(CancellationToken ct = default)
    {
        EnsureLibrary();
        var files = Directory.GetFiles(LibraryDirectory, "*" + FileExtension)
            .Concat(Directory.GetFiles(LibraryDirectory, "*.json"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();

        var list = new List<Entry>();
        foreach (string path in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var m = await ClassificationModel.LoadAsync(path, ct).ConfigureAwait(false);
                string id = Path.GetFileName(path);
                if (id.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase))
                    id = id[..^FileExtension.Length];
                else
                    id = Path.GetFileNameWithoutExtension(path);
                list.Add(new Entry
                {
                    Id = id,
                    Name = m.Name,
                    Path = path,
                    TrainedUtc = m.TrainedUtc,
                    TreeCount = m.Trees.Count,
                    SampleCount = m.SampleCount,
                    FeatureCount = m.FeatureCount,
                    MaxDepth = m.MaxDepth,
                    TrainAccuracy = m.TrainAccuracy,
                    ValidationAccuracy = m.ValidationAccuracy
                });
            }
            catch
            {
                // pomiń uszkodzone pliki
            }
        }
        return list;
    }

    public static string SanitizeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "user-model";
        var chars = raw.Trim().Select(c =>
            char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-').ToArray();
        string s = new string(chars).Trim('-');
        return string.IsNullOrWhiteSpace(s) ? "user-model" : s.Length > 80 ? s[..80] : s;
    }
}
