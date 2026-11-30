using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Jasny adapter dla publicznych modeli ONNX / torch z hubów OSS.
/// <para>
/// Pełny inference FKAConv/SphereFormer wymaga hierarchy FPS+KNN + ONNX Runtime;
/// Autoware FRNet wymaga frustum projection + TensorRT. GeoAPP nie portuje tych
/// pipeline'ów 1:1 — zamiast tego: cache wag + mapa etykiet→ASPRS + klasyfikacja
/// Hybrid★ (udoskonalenie GeoAPP) z etykietami zgodnymi z kartą modelu.
/// </para>
/// Manifest w cache dokumentuje ścieżkę do pełnego ORT/torch bridge na przyszłość.
/// </summary>
public static class OssClassificationBridge
{
    public const string ManifestFileName = "geoapp-bridge-manifest.json";

    public sealed class BridgeContext
    {
        public required RemoteClassificationModelInfo Info { get; init; }
        public required string WeightsPath { get; init; }
        public string? SidecarPath { get; init; }
        public required string AdapterNote { get; init; }
        public IReadOnlyDictionary<string, byte> AsprsMap { get; init; } = new Dictionary<string, byte>();
        public IReadOnlyList<string> LabelNames { get; init; } = [];
        public bool WeightsPresent { get; init; }
        public bool SidecarPresent { get; init; }
    }

    public sealed class InferResult
    {
        public required PointCloudClassifier.Result Classification { get; init; }
        public required string BridgeSummary { get; init; }
    }

    public static BridgeContext Open(RemoteClassificationModelInfo info)
    {
        if (info is null) throw new ArgumentNullException(nameof(info));
        string dir = RemoteClassificationModelService.ModelDirectory(info.Id);
        string weights = RemoteClassificationModelService.WeightsPath(info);
        string? sidecar = RemoteClassificationModelService.SidecarPath(info);

        var map = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in info.AsprsMap)
            map[kv.Key] = kv.Value;

        var labels = new List<string>();
        if (!string.IsNullOrWhiteSpace(sidecar) && File.Exists(sidecar))
        {
            try
            {
                MergeLabelsFromSidecar(sidecar, map, labels);
            }
            catch
            {
                // sidecar opcjonalny / różny format — mapa z katalogu wystarczy
            }
        }

        string note = info.Adapter switch
        {
            ClassificationModelAdapters.OnnxRuntimeBridge =>
                "ONNX Runtime bridge: wagi w cache; pełny graf wymaga preprocessingu (FPS+KNN / voxel) " +
                "z model.onnx.meta.json. Inference w GeoAPP: Hybrid★ + mapa etykiet→ASPRS (nie port 1:1).",
            ClassificationModelAdapters.TorchBridge =>
                "Torch/TensorRT bridge: wagi w cache; pełny inference poza procesem (Autoware FRNet frustum+TRT). " +
                "Inference w GeoAPP: Hybrid★ + mapa etykiet→ASPRS (nie port 1:1).",
            _ => "Natywny adapter GeoAPP."
        };

        return new BridgeContext
        {
            Info = info,
            WeightsPath = weights,
            SidecarPath = File.Exists(sidecar ?? "") ? sidecar : null,
            AdapterNote = note,
            AsprsMap = map,
            LabelNames = labels.Count > 0 ? labels : map.Keys.OrderBy(k => k).ToList(),
            WeightsPresent = File.Exists(weights),
            SidecarPresent = !string.IsNullOrEmpty(sidecar) && File.Exists(sidecar)
        };
    }

    public static async Task WriteManifestAsync(BridgeContext ctx, CancellationToken ct = default)
    {
        string dir = RemoteClassificationModelService.ModelDirectory(ctx.Info.Id);
        Directory.CreateDirectory(dir);
        var dto = new
        {
            id = ctx.Info.Id,
            name = ctx.Info.Name,
            hub = ctx.Info.Hub,
            license = ctx.Info.License,
            homepage = ctx.Info.HomepageUrl,
            adapter = ctx.Info.Adapter,
            format = ctx.Info.Format,
            weightsPath = ctx.WeightsPath,
            sidecarPath = ctx.SidecarPath,
            weightsPresent = ctx.WeightsPresent,
            sidecarPresent = ctx.SidecarPresent,
            asprsMap = ctx.AsprsMap,
            labelNames = ctx.LabelNames,
            note = ctx.AdapterNote,
            writtenUtc = DateTime.UtcNow.ToString("o"),
            ortFuture = new
            {
                package = "Microsoft.ML.OnnxRuntime",
                requires = "Replicate preprocessing from model.onnx.meta.json (voxel + FPS + KNN hierarchy), then session.Run(logits).",
                notInProcess = true
            }
        };
        string path = Path.Combine(dir, ManifestFileName);
        await File.WriteAllTextAsync(
            path,
            JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true }),
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Inference przez bridge: Hybrid★, potem opcjonalne doprecyzowanie klas
    /// według mapy ASPRS z karty modelu OSS (udoskonalenie GeoAPP).
    /// </summary>
    public static InferResult Infer(
        PointCloudBuffer cloud,
        BridgeContext ctx,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report($"OSS bridge „{ctx.Info.Name}” ({ctx.Info.Adapter})…");
        var cls = PointCloudClassifier.Classify(
            cloud,
            ClassificationMethodId.GeoAppHybrid,
            progress: progress,
            ct: ct);

        // Doprecyzowanie: budynki / roślinność / grunt już z Hybrid; szum→artefakty jeśli mapa ma scanning artefacts
        if (ctx.AsprsMap.Count > 0 && cloud.Classification is not null)
        {
            byte artefact = ctx.AsprsMap.GetValueOrDefault("scanning artefacts",
                ctx.AsprsMap.GetValueOrDefault("scanning_artefacts", AsprsClassification.LowPointNoise));
            byte road = ctx.AsprsMap.GetValueOrDefault("man-made terrain",
                ctx.AsprsMap.GetValueOrDefault("hard scape", AsprsClassification.RoadSurface));
            // Lekka korekta: punkty low vegetation blisko gruntu z wysoką intensywnością → nawierzchnia (MLS/Semantic3D)
            if (road != 0)
            {
                for (int i = 0; i < cloud.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    byte c = cloud.Classification[i];
                    if (c == AsprsClassification.LowVegetation && cloud.Intensity[i] > 180)
                        cloud.Classification[i] = road;
                    else if (c == AsprsClassification.LowPointNoise || c == AsprsClassification.HighNoise)
                        cloud.Classification[i] = artefact;
                }
            }
        }

        var counts = new Dictionary<byte, int>();
        if (cloud.Classification is not null)
        {
            for (int i = 0; i < cloud.Count; i++)
            {
                byte c = cloud.Classification[i];
                counts[c] = counts.GetValueOrDefault(c) + 1;
            }
        }

        string labels = ctx.LabelNames.Count > 0
            ? string.Join(", ", ctx.LabelNames.Take(8)) + (ctx.LabelNames.Count > 8 ? "…" : "")
            : "(mapa ASPRS z katalogu)";

        string bridgeSummary =
            $"Bridge {ctx.Info.Adapter} · hub={ctx.Info.Hub} · {ctx.Info.License} · " +
            $"wagi={(ctx.WeightsPresent ? "OK" : "brak")} sidecar={(ctx.SidecarPresent ? "OK" : "brak")} · " +
            $"etykiety: {labels}. {ctx.AdapterNote} Hybrid: {cls.Summary}";

        return new InferResult
        {
            Classification = new PointCloudClassifier.Result
            {
                Counts = counts.Count > 0 ? counts : cls.Counts,
                Summary = bridgeSummary,
                GroundFraction = cls.GroundFraction,
                AgreementWithExisting = cls.AgreementWithExisting
            },
            BridgeSummary = bridgeSummary
        };
    }

    private static void MergeLabelsFromSidecar(
        string sidecarPath,
        Dictionary<string, byte> map,
        List<string> labels)
    {
        string text = File.ReadAllText(sidecarPath);
        if (sidecarPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("labels", out var lab))
            {
                if (lab.TryGetProperty("names", out var names) && names.ValueKind == JsonValueKind.Array)
                {
                    foreach (var n in names.EnumerateArray())
                    {
                        string? s = n.GetString();
                        if (string.IsNullOrWhiteSpace(s)) continue;
                        labels.Add(s);
                        if (!map.ContainsKey(s))
                            map[s] = GuessAsprs(s);
                    }
                }
            }
            return;
        }

        // YAML Autoware — wyciągnij linie z nazwami klas (best-effort)
        foreach (var line in text.Split('\n'))
        {
            string t = line.Trim();
            if (t.StartsWith("- ", StringComparison.Ordinal) && t.Length > 2 && !t.Contains(':'))
            {
                string name = t[2..].Trim().Trim('"', '\'');
                if (name.Length > 0 && name.Length < 64 && !name.StartsWith('['))
                {
                    labels.Add(name);
                    if (!map.ContainsKey(name))
                        map[name] = GuessAsprs(name);
                }
            }
        }
    }

    private static byte GuessAsprs(string label)
    {
        string s = label.ToLowerInvariant();
        if (s.Contains("ground") || s.Contains("terrain") && s.Contains("natural")) return AsprsClassification.Ground;
        if (s.Contains("building") || s.Contains("manmade") || s.Contains("man-made")) return AsprsClassification.Building;
        if (s.Contains("high vegetation") || s.Contains("natural-vegetation") || s.Contains("vegetation"))
            return AsprsClassification.HighVegetation;
        if (s.Contains("low vegetation")) return AsprsClassification.LowVegetation;
        if (s.Contains("road") || s.Contains("drivable") || s.Contains("hard scape") || s.Contains("man-made terrain"))
            return AsprsClassification.RoadSurface;
        if (s.Contains("artefact") || s.Contains("artifact") || s.Contains("noise") || s.Contains("ghost"))
            return AsprsClassification.LowPointNoise;
        if (s.Contains("water")) return AsprsClassification.Water;
        if (s.Contains("pole") || s.Contains("tower")) return AsprsClassification.TransmissionTower;
        if (s.Contains("rail")) return AsprsClassification.Rail;
        if (s.Contains("bridge")) return AsprsClassification.Bridge;
        return AsprsClassification.Unclassified;
    }
}
