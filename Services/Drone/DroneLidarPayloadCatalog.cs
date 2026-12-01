using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Katalog payloadów LiDAR / skanerów montowanych na dronie.
/// Osobno od <see cref="DroneCameraPresetCatalog"/> (kalibracja kamery) i od TLS/MLS w module Skanery.
/// </summary>
public static class DroneLidarPayloadCatalog
{
    private static readonly Lazy<IReadOnlyList<DroneLidarPayloadPreset>> LazyAll = new(Build);
    public static IReadOnlyList<DroneLidarPayloadPreset> All => LazyAll.Value;

    public static DroneLidarPayloadPreset? FindById(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static DroneLidarPayloadPreset? Match(params string?[] hints)
    {
        string hay = Normalize(string.Join(' ', hints.Where(h => !string.IsNullOrWhiteSpace(h))));
        if (hay.Length == 0) return null;
        DroneLidarPayloadPreset? best = null;
        int bestScore = 0;
        foreach (var p in All)
        {
            int score = 0;
            foreach (string t in p.MatchTokens)
            {
                string nt = Normalize(t);
                if (nt.Length == 0) continue;
                if (TokenHit(hay, nt))
                    score = Math.Max(score, 10 + nt.Length);
            }
            if (score > bestScore)
            {
                bestScore = score;
                best = p;
            }
        }
        return bestScore >= 10 ? best : null;
    }

    private static IReadOnlyList<DroneLidarPayloadPreset> Build() =>
    [
        new()
        {
            Id = "dji-zenmuse-l1-lidar",
            DisplayName = "DJI Zenmuse L1 (LiDAR)",
            Vendor = "DJI",
            MatchTokens = ["zenmuse l1", "l1 lidar", "livox", "ep800 lidar", "zenmusel1"],
            HasRgbMappingCamera = true,
            RelatedRgbCameraPresetId = "dji-zenmuse-l1-rgb",
            Notes = "Drone-mounted LiDAR product path — RGB mapping camera is a separate camera preset."
        },
        new()
        {
            Id = "dji-zenmuse-l2-lidar",
            DisplayName = "DJI Zenmuse L2 (LiDAR)",
            Vendor = "DJI",
            MatchTokens = ["zenmuse l2", "l2 lidar", "zenmusel2"],
            HasRgbMappingCamera = true,
            RelatedRgbCameraPresetId = "dji-zenmuse-l2-rgb",
            Notes = "Drone-mounted LiDAR; not TLS/MLS scanner session."
        },
        new()
        {
            Id = "rock-r3-pro",
            DisplayName = "Rock Robotic R3 Pro",
            Vendor = "Rock Robotic",
            MatchTokens = ["rock r3", "r3 pro", "rock robotic"],
            HasRgbMappingCamera = false,
            Notes = "UAV LiDAR payload products → GeoAPP drone pipeline."
        },
        new()
        {
            Id = "yellowscan-mapper",
            DisplayName = "YellowScan Mapper / Surveyor",
            Vendor = "YellowScan",
            MatchTokens = ["yellowscan", "mapper+", "surveyor ultra"],
            HasRgbMappingCamera = false
        },
        new()
        {
            Id = "geodetics-geohog",
            DisplayName = "Geodetics Geo-Hog / LidarPod",
            Vendor = "Geodetics",
            MatchTokens = ["geohog", "geo-hog", "lidarpod", "geodetics"],
            HasRgbMappingCamera = false
        },
        new()
        {
            Id = "livox-mid-360-uas",
            DisplayName = "Livox Mid-360 (UAS)",
            Vendor = "Livox",
            MatchTokens = ["mid-360", "mid360", "livox mid"],
            HasRgbMappingCamera = false,
            Notes = "Common OEM unit on custom drone mounts."
        }
    ];

    private static bool TokenHit(string hay, string token)
    {
        if (token.Length >= 5 && hay.Contains(token, StringComparison.Ordinal))
            return true;
        string pattern = $@"(?:^|\s){Regex.Escape(token)}(?:$|\s)";
        return Regex.IsMatch(hay, pattern, RegexOptions.CultureInvariant);
    }

    private static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        return Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9.+]+", " ").Trim();
    }
}
