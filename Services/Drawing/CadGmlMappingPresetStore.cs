using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>Presety mapowań CAD→GML w %LocalAppData%/GeoAPP/cad-gml-presets.json.</summary>
public static class CadGmlMappingPresetStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string StoreDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoAPP");

    public static string StorePath => Path.Combine(StoreDirectory, "cad-gml-presets.json");

    public static IReadOnlyList<CadGmlMappingPreset> LoadAll()
    {
        try
        {
            if (!File.Exists(StorePath)) return [];
            string json = File.ReadAllText(StorePath);
            var list = JsonSerializer.Deserialize<List<CadGmlMappingPreset>>(json, JsonOpts);
            return list ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static CadGmlMappingPreset? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return LoadAll().FirstOrDefault(p =>
            p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public static void Save(CadGmlMappingPreset preset)
    {
        if (string.IsNullOrWhiteSpace(preset.Name))
            preset.Name = "domyślny";
        preset.SavedUtc = DateTime.UtcNow;

        Directory.CreateDirectory(StoreDirectory);
        var all = LoadAll().ToList();
        all.RemoveAll(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        all.Insert(0, Clone(preset));
        File.WriteAllText(StorePath, JsonSerializer.Serialize(all, JsonOpts));
    }

    public static CadGmlMappingPreset FromRows(string name, IEnumerable<CadGmlLayerMapping> rows) =>
        new()
        {
            Name = string.IsNullOrWhiteSpace(name) ? "domyślny" : name.Trim(),
            SavedUtc = DateTime.UtcNow,
            Rows = rows.Select(CloneRow).ToList()
        };

    private static CadGmlMappingPreset Clone(CadGmlMappingPreset p) =>
        new()
        {
            Name = p.Name,
            SavedUtc = p.SavedUtc,
            Rows = p.Rows.Select(CloneRow).ToList()
        };

    private static CadGmlLayerMapping CloneRow(CadGmlLayerMapping r) =>
        new()
        {
            SourceLayer = r.SourceLayer,
            Import = r.Import,
            GmlObjectCode = r.GmlObjectCode,
            HeuristicNote = r.HeuristicNote,
            Confidence = r.Confidence,
            ImportHatchesAsSzafur = r.ImportHatchesAsSzafur,
            SzafurPatternHint = r.SzafurPatternHint
        };
}
