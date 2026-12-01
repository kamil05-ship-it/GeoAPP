using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using SkiaSharp;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// EKSPERYMENTALNE: video/360 → chmura z cue'ami scene AI (classical / ONNX depth / semantic).
/// Zagęszcza i stabilizuje kolorową chmurę względem <see cref="VideoToPointCloudService"/>.
/// </summary>
public static class VideoAiPointCloudService
{
    public sealed class Options
    {
        public SceneAiModelInfo? Model { get; init; }
        public bool Densify { get; init; } = true;
        public bool Stabilize { get; init; } = true;
        public bool DropSky { get; init; } = true;
        public bool SphericalIfPossible { get; init; } = true;
        public int MaxFrames { get; init; } = 24;
        public int RaysPerFrame { get; init; } = 5000;
        public double NearMeters { get; init; } = 1.5;
        public double FarMeters { get; init; } = 40;
        public PointCloudBuffer? DepthProxyCloud { get; init; }
        /// <summary>Gdy true — pobierz wagi jeśli brak w cache.</summary>
        public bool AutoDownload { get; init; } = true;
    }

    public sealed class Result
    {
        public required PointCloudBuffer Cloud { get; init; }
        public string Summary { get; init; } = "";
        public bool Experimental { get; init; } = true;
        public string ModelId { get; init; } = "";
        public string ModelLicense { get; init; } = "";
        public string CueSource { get; init; } = "";
        public IReadOnlyList<string> LogLines { get; init; } = [];
    }

    public static async Task<Result> BuildAsync(
        IReadOnlyList<TrajectoryPose> trajectory,
        string videoOrFramesPath,
        Options? options = null,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        options ??= new Options();
        var model = options.Model ?? SceneAiModelCatalogService.BuiltInCatalog()[0];
        var log = new List<string>
        {
            "EKSPERYMENTALNE: AI video/360 → chmura (scene/surroundings).",
            $"Preset: {model.Name} [{model.Id}] · {model.License} · {model.Kind}"
        };
        if (!string.IsNullOrWhiteSpace(model.LicenseNote))
            log.Add("Licencja: " + model.LicenseNote);

        if (trajectory.Count == 0)
        {
            return new Result
            {
                Cloud = new PointCloudBuffer { Name = "video_ai_empty" },
                Summary = "Brak trajektorii — nie zbudowano chmury.",
                ModelId = model.Id,
                ModelLicense = model.License,
                LogLines = log
            };
        }

        SceneAiOnnxInfer? ort = null;
        SceneAiCustomModel? custom = null;
        try
        {
            if (!model.IsClassical)
            {
                if (options.AutoDownload && model.RequiresDownload &&
                    !SceneAiModelCatalogService.IsCached(model))
                {
                    PointCloudProgress.Report(progress, "Pobieranie modelu scene AI…", 0.02, "video-ai");
                    var dlStatus = new Progress<string>(s => log.Add(s));
                    await SceneAiModelCatalogService.DownloadAsync(model, status: dlStatus, ct: ct)
                        .ConfigureAwait(false);
                }

                string weights = SceneAiModelCatalogService.WeightsPath(model);
                if (string.Equals(model.Adapter, SceneAiModelAdapters.GeoAppV2c, StringComparison.OrdinalIgnoreCase)
                    || weights.EndsWith(".geoapp-v2c.json", StringComparison.OrdinalIgnoreCase)
                    || (weights.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                        && File.Exists(weights)))
                {
                    custom = await LoadCustomAsync(weights, ct).ConfigureAwait(false);
                    log.Add($"Wczytano .geoapp-v2c „{custom.Name}” (acc≈{custom.TrainAccuracy:P0}).");
                }
                else if (File.Exists(weights))
                {
                    try
                    {
                        bool preferDepth = model.Kind is SceneAiModelKind.Depth or SceneAiModelKind.Monocular;
                        ort = SceneAiOnnxInfer.Open(
                            weights,
                            model.InputHeight,
                            model.InputWidth,
                            model.InputName,
                            model.OutputName,
                            preferDepth);
                        log.Add($"ORT OK: {Path.GetFileName(weights)} in={ort.InputName} {ort.InputWidth}x{ort.InputHeight} out={ort.OutputName}");
                    }
                    catch (Exception ex)
                    {
                        log.Add("ORT niedostępny/niepasujący — fallback classical: " + ex.Message);
                        ort = null;
                    }
                }
                else
                {
                    log.Add("Brak wag w cache — classical cues.");
                }
            }

            PointCloudProgress.Report(progress, "AI video→chmura: klatki…", 0.05, "video-ai");
            var extracted = await VideoFrameSampler.ExtractFramesAsync(
                videoOrFramesPath, options.MaxFrames, ct).ConfigureAwait(false);
            log.AddRange(extracted.LogLines);
            if (extracted.Frames.Count == 0)
            {
                return new Result
                {
                    Cloud = new PointCloudBuffer { Name = "video_ai_empty" },
                    Summary = "Brak klatek (ffmpeg / sekwencja).",
                    ModelId = model.Id,
                    ModelLicense = model.License,
                    LogLines = log
                };
            }

            var cloud = new PointCloudBuffer
            {
                Name = "video_ai_colored_experimental",
                ScannerKind = ScannerKind.Mls,
                SourcePath = videoOrFramesPath
            };
            cloud.EnableTimeChannel();
            cloud.EnableStationChannel();
            cloud.EnableClassificationChannel();

            float[,]? prevDepth = null;
            string cueSource = model.IsClassical ? "classical" : model.Adapter;
            int baseRays = Math.Clamp(options.RaysPerFrame, 500, 50_000);

            for (int fi = 0; fi < extracted.Frames.Count; fi++)
            {
                ct.ThrowIfCancellationRequested();
                double frac = extracted.Frames.Count == 1 ? 0 : fi / (double)(extracted.Frames.Count - 1);
                double t = trajectory[0].Time + (trajectory[^1].Time - trajectory[0].Time) * frac;
                var pose = NearestPose(trajectory, t);
                var bmp = extracted.Frames[fi];
                bool spherical = options.SphericalIfPossible && bmp.Width >= (int)(bmp.Height * 1.8);

                PointCloudProgress.Report(progress,
                    $"AI video→chmura: klatka {fi + 1}/{extracted.Frames.Count}…",
                    0.08 + 0.85 * frac, "video-ai");

                var cues = BuildCues(bmp, model, ort, custom, log);
                cueSource = cues.Source;
                if (options.Stabilize)
                    VideoSceneRecognition.StabilizeDepth(cues, prevDepth);
                prevDepth = (float[,])cues.Depth01.Clone();

                int rays = baseRays;
                if (options.Densify)
                    rays = (int)(baseRays * 1.35);

                EmitFrame(cloud, bmp, pose, (ushort)fi, t, rays, spherical, cues, options, ct);

                if (fi > 0 && !spherical && options.Densify)
                {
                    try
                    {
                        await SparsePairBoostAsync(
                            cloud, extracted.Frames[fi - 1], bmp,
                            NearestPose(trajectory,
                                trajectory[0].Time + (trajectory[^1].Time - trajectory[0].Time)
                                * ((fi - 1) / (double)Math.Max(1, extracted.Frames.Count - 1))),
                            pose, (ushort)fi, cues, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        log.Add("OrbLite densify: " + ex.Message);
                    }
                }
            }

            cloud.Trim();
            cloud.RecalculateBounds();
            string summary =
                $"EKSPERYMENTALNE AI video→chmura: {cloud.Count:N0} pkt · preset {model.Name} ({model.License}) · cues={cueSource}" +
                (options.DepthProxyCloud is null ? "" : " · +proxy LiDAR");
            log.Add(summary);
            PointCloudProgress.Report(progress, summary, 1, "video-ai");
            return new Result
            {
                Cloud = cloud,
                Summary = summary,
                ModelId = model.Id,
                ModelLicense = model.License,
                CueSource = cueSource,
                LogLines = log
            };
        }
        finally
        {
            ort?.Dispose();
        }
    }

    private static VideoSceneRecognition.FrameCues BuildCues(
        SKBitmap bmp,
        SceneAiModelInfo model,
        SceneAiOnnxInfer? ort,
        SceneAiCustomModel? custom,
        List<string> log)
    {
        if (custom is not null)
        {
            var classic = VideoSceneRecognition.ComputeClassical(bmp);
            int h = classic.Height, w = classic.Width;
            var sem = new byte[h, w];
            for (int y = 0; y < h; y += 2)
            for (int x = 0; x < w; x += 2)
            {
                var c = bmp.GetPixel(x, y);
                float edge = classic.Edge[y, x];
                byte lab = custom.Predict(c.Red / 255f, c.Green / 255f, c.Blue / 255f, y / (float)h, edge);
                sem[y, x] = lab;
                if (y + 1 < h) sem[y + 1, x] = lab;
                if (x + 1 < w) sem[y, x + 1] = lab;
                if (y + 1 < h && x + 1 < w) sem[y + 1, x + 1] = lab;
            }
            return new VideoSceneRecognition.FrameCues
            {
                Depth01 = classic.Depth01,
                Semantic = sem,
                Edge = classic.Edge,
                Width = w,
                Height = h,
                Source = "geoapp-v2c"
            };
        }

        if (ort is null)
            return VideoSceneRecognition.ComputeClassical(bmp);

        try
        {
            if (model.Kind == SceneAiModelKind.Semantic || (!ort.DepthLike && model.Kind != SceneAiModelKind.Depth))
            {
                var map = ort.InferMap(bmp, asSemanticClassIds: true);
                return VideoSceneRecognition.FromOnnxSemantic(bmp, map);
            }
            var depth = ort.InferMap(bmp, asSemanticClassIds: false);
            return VideoSceneRecognition.FromOnnxDepth(bmp, depth);
        }
        catch (Exception ex)
        {
            log.Add("Infer ORT failed → classical: " + ex.Message);
            return VideoSceneRecognition.ComputeClassical(bmp);
        }
    }

    private static void EmitFrame(
        PointCloudBuffer cloud,
        SKBitmap bmp,
        TrajectoryPose pose,
        ushort station,
        double time,
        int rays,
        bool spherical,
        VideoSceneRecognition.FrameCues cues,
        Options options,
        CancellationToken ct)
    {
        int w = bmp.Width, h = bmp.Height;
        int nU = Math.Max(8, (int)Math.Sqrt(rays * (spherical ? 2.0 : 1.0)));
        int nV = Math.Max(4, rays / nU);
        double f = Math.Max(w, h) * 0.95;

        for (int iv = 0; iv < nV; iv++)
        for (int iu = 0; iu < nU; iu++)
        {
            ct.ThrowIfCancellationRequested();
            double u = (iu + 0.5) / nU;
            double v = (iv + 0.5) / nV;
            int px = Math.Clamp((int)(u * (w - 1)), 0, w - 1);
            int py = Math.Clamp((int)(v * (h - 1)), 0, h - 1);
            byte sem = cues.Semantic[py, px];
            if (!VideoSceneRecognition.KeepForCloud(sem, options.DropSky)) continue;

            float weight = VideoSceneRecognition.DensifyWeight(sem, cues.Edge[py, px]);
            // adaptive skip when not densifying interesting regions
            if (options.Densify && weight < 0.5f && ((iu + iv) & 1) == 1) continue;

            var c = bmp.GetPixel(px, py);
            if (c.Alpha < 8) continue;

            double dirX, dirY, dirZ;
            if (spherical)
            {
                double yaw = (u - 0.5) * 2 * Math.PI;
                double pitch = (0.5 - v) * Math.PI;
                double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
                double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
                double lx = sy * cp, ly = sp, lz = cy * cp;
                pose.TransformPoint(lx, ly, lz, out dirX, out dirY, out dirZ);
            }
            else
            {
                double x = (px - (w - 1) * 0.5) / f;
                double y = -(py - (h - 1) * 0.5) / f;
                double z = 1.0;
                double len = Math.Sqrt(x * x + y * y + z * z);
                x /= len; y /= len; z /= len;
                pose.TransformPoint(x, y, z, out dirX, out dirY, out dirZ);
            }
            dirX -= pose.X; dirY -= pose.Y; dirZ -= pose.Z;
            double lenD = Math.Sqrt(dirX * dirX + dirY * dirY + dirZ * dirZ);
            if (lenD < 1e-9) continue;
            dirX /= lenD; dirY /= lenD; dirZ /= lenD;

            double depthM = ResolveDepth(pose, dirX, dirY, dirZ, cues, px, py, options);
            cloud.AddWorldPoint(
                pose.X + dirX * depthM,
                pose.Y + dirY * depthM,
                pose.Z + dirZ * depthM,
                (float)Math.Clamp(80 + weight * 40, 1, 255),
                c.Red, c.Green, c.Blue, time,
                classification: MapCueToAsprs(sem),
                station: station);
        }
    }

    private static double ResolveDepth(
        TrajectoryPose pose,
        double dirX, double dirY, double dirZ,
        VideoSceneRecognition.FrameCues cues,
        int px, int py,
        Options options)
    {
        if (options.DepthProxyCloud is { Count: > 0 })
        {
            var proxy = options.DepthProxyCloud;
            double best = double.PositiveInfinity;
            double depthHit = 0;
            int step = Math.Max(1, proxy.Count / 8000);
            for (int i = 0; i < proxy.Count; i += step)
            {
                double pxw = proxy.OriginX + proxy.X[i] - pose.X;
                double pyw = proxy.OriginY + proxy.Y[i] - pose.Y;
                double pzw = proxy.OriginZ + proxy.Z[i] - pose.Z;
                double depth = pxw * dirX + pyw * dirY + pzw * dirZ;
                if (depth < 0.5 || depth > 120) continue;
                double ox = pxw - dirX * depth, oy = pyw - dirY * depth, oz = pzw - dirZ * depth;
                double lat2 = ox * ox + oy * oy + oz * oz;
                if (lat2 > best || lat2 > (0.15 * depth) * (0.15 * depth)) continue;
                best = lat2;
                depthHit = depth;
            }
            if (best < double.PositiveInfinity)
                return depthHit;
        }

        return VideoSceneRecognition.SampleDepthMeters(cues, px, py, options.NearMeters, options.FarMeters);
    }

    private static byte MapCueToAsprs(byte cue) => cue switch
    {
        (byte)VideoSceneRecognition.SemanticCue.Ground => AsprsClassification.Ground,
        (byte)VideoSceneRecognition.SemanticCue.Vegetation => AsprsClassification.MediumVegetation,
        (byte)VideoSceneRecognition.SemanticCue.Building => AsprsClassification.Building,
        (byte)VideoSceneRecognition.SemanticCue.Sky => AsprsClassification.Unclassified,
        _ => AsprsClassification.Unclassified
    };

    private static async Task SparsePairBoostAsync(
        PointCloudBuffer cloud,
        SKBitmap a, SKBitmap b,
        TrajectoryPose poseA, TrajectoryPose poseB,
        ushort station,
        VideoSceneRecognition.FrameCues cuesB,
        CancellationToken ct)
    {
        string tmpA = Path.Combine(Path.GetTempPath(), "GeoAPP", Guid.NewGuid().ToString("N") + "a.png");
        string tmpB = Path.Combine(Path.GetTempPath(), "GeoAPP", Guid.NewGuid().ToString("N") + "b.png");
        Directory.CreateDirectory(Path.GetDirectoryName(tmpA)!);
        try
        {
            await Task.Run(() =>
            {
                using var ia = SKImage.FromBitmap(a);
                using var ib = SKImage.FromBitmap(b);
                using var da = ia.Encode(SKEncodedImageFormat.Png, 80);
                using var db = ib.Encode(SKEncodedImageFormat.Png, 80);
                File.WriteAllBytes(tmpA, da.ToArray());
                File.WriteAllBytes(tmpB, db.ToArray());
            }, ct).ConfigureAwait(false);

            var ga = await ImageGrayDecoder.LoadDownscaledAsync(tmpA, 480, ct).ConfigureAwait(false);
            var gb = await ImageGrayDecoder.LoadDownscaledAsync(tmpB, 480, ct).ConfigureAwait(false);
            var fa = OrbLiteFeatures.Extract(ga, 700);
            var fb = OrbLiteFeatures.Extract(gb, 700);
            var matches = OrbLiteFeatures.Match(fa, fb);
            if (matches.Count > 250) matches = matches.GetRange(0, 250);
            double fA = Math.Max(ga.Width, ga.Height) * 0.95;
            double fB = Math.Max(gb.Width, gb.Height) * 0.95;
            foreach (var (ia, ib, _) in matches)
            {
                ct.ThrowIfCancellationRequested();
                var pa = fa.Points[ia];
                var pb = fb.Points[ib];
                int sx = Math.Clamp((int)(pb.X * fb.ScaleToFull), 0, b.Width - 1);
                int sy = Math.Clamp((int)(pb.Y * fb.ScaleToFull), 0, b.Height - 1);
                byte sem = cuesB.Semantic[Math.Clamp(sy, 0, cuesB.Height - 1), Math.Clamp(sx, 0, cuesB.Width - 1)];
                if (!VideoSceneRecognition.KeepForCloud(sem)) continue;

                double ax = (pa.X - ga.Width * 0.5) / fA;
                double ay = -(pa.Y - ga.Height * 0.5) / fA;
                double bx = (pb.X - gb.Width * 0.5) / fB;
                double by = -(pb.Y - gb.Height * 0.5) / fB;
                poseA.TransformPoint(ax, ay, 1, out double dax, out double day, out double daz);
                poseB.TransformPoint(bx, by, 1, out double dbx, out double dby, out double dbz);
                dax -= poseA.X; day -= poseA.Y; daz -= poseA.Z;
                dbx -= poseB.X; dby -= poseB.Y; dbz -= poseB.Z;
                double midX = (poseA.X + poseB.X) * 0.5;
                double midY = (poseA.Y + poseB.Y) * 0.5;
                double midZ = (poseA.Z + poseB.Z) * 0.5;
                float depthCue = VideoSceneRecognition.SampleDepthMeters(
                    cuesB, sx, sy, 2, 35);
                double baseline = Math.Sqrt(
                    (poseA.X - poseB.X) * (poseA.X - poseB.X) +
                    (poseA.Y - poseB.Y) * (poseA.Y - poseB.Y));
                double depth = Math.Max(1.0, 0.55 * depthCue + 0.45 * Math.Max(1.0, baseline * 2.5));
                double nx = midX + (dax + dbx) * 0.5 * depth;
                double ny = midY + (day + dby) * 0.5 * depth;
                double nz = midZ + (daz + dbz) * 0.5 * depth;
                var col = b.GetPixel(sx, sy);
                cloud.AddWorldPoint(nx, ny, nz, 90, col.Red, col.Green, col.Blue, poseB.Time, station: station);
            }
        }
        finally
        {
            try { File.Delete(tmpA); } catch { /* ignore */ }
            try { File.Delete(tmpB); } catch { /* ignore */ }
        }
    }

    private static async Task<SceneAiCustomModel> LoadCustomAsync(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        var model = await JsonSerializer.DeserializeAsync<SceneAiCustomModel>(fs, cancellationToken: ct)
            .ConfigureAwait(false)
            ?? throw new InvalidDataException("Pusty .geoapp-v2c.json");
        return model;
    }

    private static TrajectoryPose NearestPose(IReadOnlyList<TrajectoryPose> traj, double time)
    {
        int best = 0;
        double bestD = double.PositiveInfinity;
        for (int i = 0; i < traj.Count; i++)
        {
            double d = Math.Abs(traj[i].Time - time);
            if (d < bestD) { bestD = d; best = i; }
        }
        return traj[best];
    }
}
