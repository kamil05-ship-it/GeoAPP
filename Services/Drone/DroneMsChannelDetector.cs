using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Detekcja kanałów multispektralnych z presetu / nazwy pliku / XMP.
/// Własna heurystyka C# — nie port fotogrametria reflectance workflow.
/// </summary>
public static class DroneMsChannelDetector
{
    private static readonly (DroneSpectralBandKind Kind, string Label, string[] Tokens)[] BandTokens =
    [
        (DroneSpectralBandKind.Blue, "Blue", ["_blu", "_blue", " band1", " band_1", "_b.", " blue"]),
        (DroneSpectralBandKind.Green, "Green", ["_gre", "_green", "green", " band2", " band_2", "_g."]),
        (DroneSpectralBandKind.Red, "Red", ["_red", "red", " band3", " band_3", "_r."]),
        (DroneSpectralBandKind.RedEdge, "RedEdge",
            ["_rede", "_rededge", "rededge", "red-edge", "_re", " re ", " band4", " band_4"]),
        (DroneSpectralBandKind.Nir, "NIR", ["_nir", "nir", "nearir", "near-ir", " band5", " band_5"]),
        (DroneSpectralBandKind.Panchromatic, "Panchromatic", ["_pan", "panchro", "panchromatic"]),
        (DroneSpectralBandKind.Lwir, "LWIR", ["_lwir", "lwir", "thermal", "_tir"]),
        (DroneSpectralBandKind.Coastal, "Coastal", ["_coastal", "coastal"])
    ];

    public static IReadOnlyList<DroneSpectralBandDef> ParseBandSummary(string? summary)
    {
        if (string.IsNullOrWhiteSpace(summary))
            return Array.Empty<DroneSpectralBandDef>();

        var list = new List<DroneSpectralBandDef>();
        string n = summary.ToUpperInvariant();
        void Add(DroneSpectralBandKind k, string label, params string[] keys)
        {
            if (list.Any(b => b.Kind == k)) return;
            foreach (string key in keys)
            {
                if (n.Contains(key, StringComparison.Ordinal))
                {
                    list.Add(new DroneSpectralBandDef { Kind = k, Label = label });
                    return;
                }
            }
        }

        Add(DroneSpectralBandKind.Blue, "Blue", "B/", "BLUE", "B+");
        Add(DroneSpectralBandKind.Green, "Green", "G/", "GREEN", "G+");
        Add(DroneSpectralBandKind.Red, "Red", "R/", "RED", "/R ", "R+");
        Add(DroneSpectralBandKind.RedEdge, "RedEdge", "RE/", "REDEDGE", "RE+", "/RE");
        Add(DroneSpectralBandKind.Nir, "NIR", "NIR", "NEAR");
        Add(DroneSpectralBandKind.Panchromatic, "Panchromatic", "PAN");
        Add(DroneSpectralBandKind.Lwir, "LWIR", "LWIR", "IR");
        return list;
    }

    public static IReadOnlyList<DroneSpectralBandDef> BandsForPreset(DroneCameraPreset? preset)
    {
        if (preset is null) return Array.Empty<DroneSpectralBandDef>();
        if (preset.SpectralBands.Count > 0) return preset.SpectralBands;
        return ParseBandSummary(preset.BandSummary);
    }

    public static DroneMsChannelAssignment DetectFromPhoto(DronePhoto photo, DroneCameraPreset? preset = null)
    {
        preset ??= (!string.IsNullOrWhiteSpace(photo.CameraPresetId)
            ? DroneCameraPresetCatalog.FindById(photo.CameraPresetId)
            : null);

        string stem = Path.GetFileNameWithoutExtension(photo.FileName);
        if (string.IsNullOrWhiteSpace(stem))
            stem = Path.GetFileNameWithoutExtension(photo.FilePath);
        string hay = Normalize(
            $"{stem} {photo.FileName} {photo.Make} {photo.Model} {photo.LensModel} {photo.XmpCameraModel} {photo.BandSummary}");

        var (band, label, conf, src) = DetectBand(hay);

        // Jeśli preset MS ma jednoznaczne pasma i nazwa nie mówi — zostaw Unknown (stos budowany z grupy)
        if (band == DroneSpectralBandKind.Unknown && photo.ImagingKind == DroneImagingKind.Multispectral)
        {
            var bands = BandsForPreset(preset);
            if (bands.Count == 1)
            {
                band = bands[0].Kind;
                label = bands[0].Label;
                conf = 0.4;
                src = "preset-single-band";
            }
        }

        photo.DetectedBand = band;
        photo.DetectedBandLabel = band == DroneSpectralBandKind.Unknown ? null : label;
        if (band != DroneSpectralBandKind.Unknown && string.IsNullOrWhiteSpace(photo.BandSummary))
            photo.BandSummary = label;
        if (band != DroneSpectralBandKind.Unknown)
            photo.ImagingKind = DroneImagingKind.Multispectral;

        return new DroneMsChannelAssignment
        {
            PhotoId = photo.Id,
            FilePath = photo.FilePath,
            FileName = photo.FileName,
            Band = band,
            BandLabel = label,
            DetectionSource = src,
            Confidence = conf
        };
    }

    public static IReadOnlyList<DroneMsChannelAssignment> DetectMany(
        IEnumerable<DronePhoto> photos,
        DroneCameraPreset? preset = null)
    {
        var list = new List<DroneMsChannelAssignment>();
        foreach (var p in photos)
            list.Add(DetectFromPhoto(p, preset));
        return list;
    }

    public static string Summarize(IReadOnlyList<DroneMsChannelAssignment> assignments)
    {
        if (assignments.Count == 0) return "MS: brak kanałów";
        var groups = assignments
            .Where(a => a.Band != DroneSpectralBandKind.Unknown)
            .GroupBy(a => a.Band)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.First().BandLabel}×{g.Count()}");
        int unknown = assignments.Count(a => a.Band == DroneSpectralBandKind.Unknown);
        string known = string.Join(", ", groups);
        if (string.IsNullOrEmpty(known))
            return $"MS: {assignments.Count} plików bez rozpoznanego kanału";
        return unknown > 0
            ? $"MS: {known} · ?={unknown}"
            : $"MS: {known}";
    }

    private static (DroneSpectralBandKind Band, string Label, double Confidence, string Source) DetectBand(string hay)
    {
        // RedEdge / NIR przed Red/Green (żeby „re” / „nir” nie kolidowały z „red”)
        var order = BandTokens
            .OrderByDescending(t => t.Kind switch
            {
                DroneSpectralBandKind.RedEdge => 3,
                DroneSpectralBandKind.Nir => 2,
                _ => 1
            });
        foreach (var (kind, label, tokens) in order)
        {
            foreach (string token in tokens)
            {
                string nt = Normalize(token);
                if (nt.Length == 0) continue;
                // krótkie tokeny (re, nir) — granice słów / kropka rozszerzenia
                if (nt.Length <= 3)
                {
                    if (Regex.IsMatch(hay, $@"(?:^|\s){Regex.Escape(nt)}(?:$|\s|\.)", RegexOptions.CultureInvariant))
                        return (kind, label, 0.85, "filename/meta:" + token.Trim());
                    continue;
                }
                if (hay.Contains(nt, StringComparison.Ordinal))
                    return (kind, label, 0.85, "filename/meta:" + token.Trim());
            }
        }

        // MicaSense / Sequoia numeric suffixes: IMG_xxxx_1.tif … _5.tif
        var m = Regex.Match(hay, @"(?:^|[\s_/])(?:img|band)?[_\-]?(\d)(?:\.|$)");
        if (m.Success && int.TryParse(m.Groups[1].Value, out int n))
        {
            return n switch
            {
                1 => (DroneSpectralBandKind.Blue, "Blue", 0.55, "index:1"),
                2 => (DroneSpectralBandKind.Green, "Green", 0.55, "index:2"),
                3 => (DroneSpectralBandKind.Red, "Red", 0.55, "index:3"),
                4 => (DroneSpectralBandKind.RedEdge, "RedEdge", 0.55, "index:4"),
                5 => (DroneSpectralBandKind.Nir, "NIR", 0.55, "index:5"),
                _ => (DroneSpectralBandKind.Unknown, "", 0, "")
            };
        }

        return (DroneSpectralBandKind.Unknown, "", 0, "");
    }

    private static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        return Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9.+]+", " ").Trim();
    }
}
