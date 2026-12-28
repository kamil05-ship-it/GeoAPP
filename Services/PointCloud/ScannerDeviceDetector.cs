using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Auto-detekcja skanera 3D z ścieżki / metadanych LAS / geometrii chmury / folderu continuousScanning.
/// Nie mylić z <c>DroneCameraPresetDetector</c> (kalibracja kamer / UAS).
/// </summary>
public static class ScannerDeviceDetector
{
    public static ScannerDeviceHit? MatchText(string? haystack)
    {
        string hay = Normalize(haystack);
        if (string.IsNullOrWhiteSpace(hay)) return null;

        ScannerDeviceHit? best = null;
        foreach (var preset in ScannerDeviceCatalog.All)
        {
            int score = ScorePreset(preset, hay);
            if (score < 10) continue;
            if (best is null || score > best.Score)
            {
                best = new ScannerDeviceHit
                {
                    Preset = preset,
                    Score = score,
                    Evidence = "tekst/ścieżka",
                    InferredKind = preset.Kind
                };
            }
        }

        return best;
    }

    public static async Task<ScannerDeviceHit?> DetectAsync(
        string? pathOrFolder,
        PointCloudBuffer? cloud = null,
        CancellationToken ct = default)
    {
        var evidence = new StringBuilder();
        ScannerDeviceHit? best = null;

        void Consider(ScannerDeviceHit? hit, string tag)
        {
            if (hit is null) return;
            if (best is null || hit.Score > best.Score)
            {
                best = new ScannerDeviceHit
                {
                    Preset = hit.Preset,
                    Score = hit.Score,
                    Evidence = string.IsNullOrWhiteSpace(hit.Evidence) ? tag : $"{tag}: {hit.Evidence}",
                    InferredKind = hit.InferredKind == ScannerKind.Auto ? hit.Preset.Kind : hit.InferredKind
                };
            }
            else if (hit.Score == best.Score && hit.Preset.Id != best.Preset.Id)
            {
                evidence.Append($"|remis {hit.Preset.Id}={hit.Score}");
            }
        }

        if (!string.IsNullOrWhiteSpace(pathOrFolder))
        {
            Consider(MatchText(pathOrFolder), "ścieżka");

            if (Directory.Exists(pathOrFolder))
            {
                Consider(DetectContinuousFolder(pathOrFolder), "folder");
                // próbka plików w folderze
                foreach (var f in SampleFiles(pathOrFolder))
                {
                    ct.ThrowIfCancellationRequested();
                    Consider(MatchText(f), "plik");
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext is ".las" or ".laz")
                    {
                        var meta = await LasScanMetadata.TryReadAsync(f, ct).ConfigureAwait(false);
                        if (meta.IsValid)
                        {
                            string metaHay = $"{meta.SystemIdentifier} {meta.GeneratingSoftware}";
                            var metaHit = MatchText(metaHay);
                            if (metaHit is not null)
                            {
                                Consider(new ScannerDeviceHit
                                {
                                    Preset = metaHit.Preset,
                                    Score = metaHit.Score + 6,
                                    Evidence = $"LAS sys='{meta.SystemIdentifier}' sw='{meta.GeneratingSoftware}'",
                                    InferredKind = metaHit.Preset.Kind
                                }, "LAS header");
                            }
                            else
                                evidence.Append($"|LAS:{meta.GeneratingSoftware}");
                        }
                    }
                }
            }
            else if (File.Exists(pathOrFolder))
            {
                string ext = Path.GetExtension(pathOrFolder).ToLowerInvariant();
                if (ext is ".las" or ".laz")
                {
                    var meta = await LasScanMetadata.TryReadAsync(pathOrFolder, ct).ConfigureAwait(false);
                    if (meta.IsValid)
                    {
                        var metaHit = MatchText($"{meta.SystemIdentifier} {meta.GeneratingSoftware}");
                        if (metaHit is not null)
                        {
                            Consider(new ScannerDeviceHit
                            {
                                Preset = metaHit.Preset,
                                Score = metaHit.Score + 6,
                                Evidence = $"LAS sys='{meta.SystemIdentifier}' sw='{meta.GeneratingSoftware}'",
                                InferredKind = metaHit.Preset.Kind
                            }, "LAS header");
                        }
                    }
                }
            }
        }

        if (cloud is not null)
        {
            if (!string.IsNullOrWhiteSpace(cloud.SourcePath))
                Consider(MatchText(cloud.SourcePath), "SourcePath");
            if (!string.IsNullOrWhiteSpace(cloud.Name))
                Consider(MatchText(cloud.Name), "Name");

            var kind = cloud.ScannerKind == ScannerKind.Auto
                ? PointCloudProcessingPipeline.DetectKind(cloud)
                : cloud.ScannerKind;
            // Geometry hint — tylko gdy brak silniejszego hit (score&lt;18)
            if (best is null || best.Score < 18)
            {
                var genericId = kind switch
                {
                    ScannerKind.Tls => "generic-tls",
                    ScannerKind.Als => "generic-als",
                    _ => "generic-mls"
                };
                var generic = ScannerDeviceCatalog.FindById(genericId) ?? ScannerDeviceCatalog.GenericAuto;
                Consider(new ScannerDeviceHit
                {
                    Preset = generic,
                    Score = 12,
                    Evidence = $"geometria→{kind}",
                    InferredKind = kind
                }, "geometria");
            }
            else if (best.InferredKind == ScannerKind.Auto)
            {
                best = new ScannerDeviceHit
                {
                    Preset = best.Preset,
                    Score = best.Score,
                    Evidence = best.Evidence,
                    InferredKind = kind
                };
            }
        }

        if (best is not null && evidence.Length > 0)
        {
            best = new ScannerDeviceHit
            {
                Preset = best.Preset,
                Score = best.Score,
                Evidence = best.Evidence + evidence,
                InferredKind = best.InferredKind
            };
        }

        return best;
    }

    public static ScannerDeviceHit? DetectContinuousFolder(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        string name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var lidar = Directory.GetFiles(folder, "lidar*.laz");
        if (lidar.Length == 0)
            lidar = Directory.GetFiles(folder, "lidar*.las");
        bool hasImu = Directory.GetFiles(folder, "imu*.csv").Length > 0
                      || Directory.GetFiles(folder, "*imu*.csv").Length > 0;
        bool hasPoses = File.Exists(Path.Combine(folder, "poses.reg"))
                        || Directory.GetFiles(folder, "scan_lio*.laz").Length > 0;

        int bonus = 0;
        if (lidar.Length > 0 && hasImu) bonus += 14;
        if (hasPoses) bonus += 8;
        var hit = MatchText(folder) ?? MatchText(name);
        if (hit is null && bonus >= 14)
        {
            var hdm = ScannerDeviceCatalog.FindById("continuous-scan-session")!;
            return new ScannerDeviceHit
            {
                Preset = hdm,
                Score = 10 + bonus,
                Evidence = $"continuousScanning lidar={lidar.Length} imu={hasImu} poses={hasPoses}",
                InferredKind = ScannerKind.Mls
            };
        }

        if (hit is not null && bonus > 0)
        {
            return new ScannerDeviceHit
            {
                Preset = hit.Preset,
                Score = hit.Score + bonus,
                Evidence = $"{hit.Evidence}; continuous lidar={lidar.Length} imu={hasImu}",
                InferredKind = hit.Preset.Kind == ScannerKind.Auto ? ScannerKind.Mls : hit.Preset.Kind
            };
        }

        return hit;
    }

    private static IEnumerable<string> SampleFiles(string folder)
    {
        string[] patterns = ["*.laz", "*.las", "*.ply", "*.xyz", "imu*.csv", "poses.reg"];
        var list = new List<string>();
        foreach (var pat in patterns)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(folder, pat).Take(6))
                    list.Add(f);
            }
            catch
            {
                // ignore permission / IO
            }
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).Take(12);
    }

    private static int ScorePreset(ScannerDevicePreset preset, string hay)
    {
        int score = 0;
        foreach (string token in preset.MatchTokens)
        {
            string t = Normalize(token);
            if (t.Length == 0) continue;
            if (!TokenHit(hay, t)) continue;
            score = Math.Max(score, 10 + t.Length);
        }

        if (score == 0) return 0;
        if (!string.IsNullOrWhiteSpace(preset.Vendor) && TokenHit(hay, Normalize(preset.Vendor)))
            score += 3;
        // Preferuj konkretne modele nad generic-*
        if (preset.Id.StartsWith("generic-", StringComparison.OrdinalIgnoreCase))
            score -= 4;
        return score;
    }

    private static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else sb.Append(' ');
        }
        return sb.ToString();
    }

    private static bool TokenHit(string hay, string token)
    {
        if (token.Length == 0) return false;
        // token może mieć spacje po Normalize — szukaj sekwencji
        if (hay.Contains(token, StringComparison.Ordinal))
            return true;
        string compactHay = hay.Replace(" ", "", StringComparison.Ordinal);
        string compactTok = token.Replace(" ", "", StringComparison.Ordinal);
        return compactTok.Length >= 3 && compactHay.Contains(compactTok, StringComparison.Ordinal);
    }
}
