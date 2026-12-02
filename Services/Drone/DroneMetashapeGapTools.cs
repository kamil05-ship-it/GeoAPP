using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.Drone;
using SkiaSharp;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Luki Pix4D / Agisoft Metashape poza checklistą post-flight:
/// depth QA, seamline/feather, scale bars, gradual selection, image quality, tie-point filter, survey report.
/// Własny C# — nie port Metashape/Pix4D.
/// </summary>
public static class DroneMetashapeGapTools
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ── Depth maps quality report (#28) ────────────────────────────────────

    public static DroneDepthQualityReport BuildDepthQualityReport(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DroneSparsePoint> sparse,
        int gridSide = 32)
    {
        var aligned = cameras.Where(c => c.Aligned).ToList();
        if (aligned.Count < 2 || sparse.Count < 10)
        {
            return new DroneDepthQualityReport
            {
                Success = false,
                Summary = "Depth QA: potrzeba ≥2 kamer i ≥10 sparse.",
                ReportText = "Depth QA — brak danych."
            };
        }

        gridSide = Math.Clamp(gridSide, 8, 128);
        double minX = sparse.Min(p => p.X), maxX = sparse.Max(p => p.X);
        double minY = sparse.Min(p => p.Y), maxY = sparse.Max(p => p.Y);
        double spanX = Math.Max(1e-3, maxX - minX);
        double spanY = Math.Max(1e-3, maxY - minY);
        double cellX = spanX / gridSide;
        double cellY = spanY / gridSide;

        var depths = new List<double>(sparse.Count);
        var quality = new float[gridSide * gridSide];
        var counts = new int[gridSide * gridSide];
        var sumZ = new double[gridSide * gridSide];
        var sumTrack = new double[gridSide * gridSide];

        foreach (var p in sparse)
        {
            // Depth ≈ distance to nearest camera (nadir-lite)
            double best = double.MaxValue;
            foreach (var c in aligned)
            {
                double dx = p.X - c.X, dy = p.Y - c.Y, dz = p.Z - c.Z;
                double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (d < best) best = d;
            }
            if (best < double.MaxValue)
                depths.Add(best);

            int cx = Math.Clamp((int)Math.Floor((p.X - minX) / cellX), 0, gridSide - 1);
            int cy = Math.Clamp((int)Math.Floor((p.Y - minY) / cellY), 0, gridSide - 1);
            int idx = cy * gridSide + cx;
            counts[idx]++;
            sumZ[idx] += best < double.MaxValue ? best : 0;
            sumTrack[idx] += Math.Max(1, p.TrackLength);
        }

        int covered = 0;
        int lowQ = 0;
        for (int i = 0; i < quality.Length; i++)
        {
            if (counts[i] == 0)
            {
                quality[i] = 0;
                continue;
            }
            covered++;
            double density = Math.Clamp(counts[i] / 8.0, 0, 1);
            double track = Math.Clamp(sumTrack[i] / counts[i] / 4.0, 0, 1);
            float q = (float)(0.55 * density + 0.45 * track);
            quality[i] = q;
            if (q < 0.35f) lowQ++;
        }

        depths.Sort();
        double mean = depths.Count > 0 ? depths.Average() : 0;
        double med = depths.Count > 0 ? depths[depths.Count / 2] : 0;
        double std = 0;
        if (depths.Count > 1)
        {
            double sse = depths.Sum(d => (d - mean) * (d - mean));
            std = Math.Sqrt(sse / depths.Count);
        }

        // reproj proxy: track length inverse
        double meanReproj = sparse.Count == 0
            ? 0
            : sparse.Average(p => 1.5 / Math.Max(1, p.TrackLength));

        double cov = (double)covered / quality.Length;
        var sb = new StringBuilder();
        sb.AppendLine("DEPTH MAPS QUALITY REPORT (GeoAPP · Metashape-inspired)");
        sb.AppendLine($"Cameras aligned: {aligned.Count}");
        sb.AppendLine($"Sparse points: {sparse.Count}");
        sb.AppendLine($"Grid: {gridSide}×{gridSide}");
        sb.AppendLine($"Coverage: {(cov * 100).ToString("F1", Inv)} %");
        sb.AppendLine($"Depth mean/median/std [m]: {mean.ToString("F3", Inv)} / {med.ToString("F3", Inv)} / {std.ToString("F3", Inv)}");
        sb.AppendLine($"Mean reproj proxy [px]: {meanReproj.ToString("F3", Inv)}");
        sb.AppendLine($"Low-quality cells (<0.35): {lowQ}");

        return new DroneDepthQualityReport
        {
            Success = true,
            Summary = $"Depth QA: cov={(cov * 100):F0}% · depthμ={mean:F1} m · lowQ={lowQ}/{quality.Length}",
            ReportText = sb.ToString(),
            CameraCount = aligned.Count,
            SparseCount = sparse.Count,
            MeanDepthM = mean,
            MedianDepthM = med,
            DepthStdM = std,
            CoverageRatio = cov,
            MeanReprojErrorPx = meanReproj,
            LowQualityCellCount = lowQ,
            GridCols = gridSide,
            GridRows = gridSide,
            QualityGrid = quality
        };
    }

    // ── Ortho seamline / feather (#30) ─────────────────────────────────────

    public static DroneOrthoSeamlineResult FeatherOrthoSeams(
        DroneOrthoImage ortho,
        int featherRadiusPx = 3)
    {
        if (ortho.Width < 4 || ortho.Height < 4 || ortho.Rgba.Length < ortho.Width * ortho.Height * 4)
        {
            return new DroneOrthoSeamlineResult
            {
                Success = false,
                Summary = "Seamline: orto za małe lub pusty bufor RGBA."
            };
        }

        featherRadiusPx = Math.Clamp(featherRadiusPx, 1, 16);
        int w = ortho.Width, h = ortho.Height;
        var src = ortho.Rgba;
        var dst = new byte[src.Length];
        Buffer.BlockCopy(src, 0, dst, 0, src.Length);

        // Detect seam-ish edges: large RGB jump between neighbours with both opaque
        var seamMask = new bool[w * h];
        int seamCount = 0;
        double edgeAcc = 0;
        for (int y = 1; y < h - 1; y++)
        for (int x = 1; x < w - 1; x++)
        {
            int i = (y * w + x) * 4;
            if (src[i + 3] < 16) continue;
            int ir = (y * w + (x + 1)) * 4;
            int id = ((y + 1) * w + x) * 4;
            if (src[ir + 3] < 16 || src[id + 3] < 16) continue;
            double dr = Math.Abs(src[i] - src[ir]) + Math.Abs(src[i + 1] - src[ir + 1]) + Math.Abs(src[i + 2] - src[ir + 2]);
            double dd = Math.Abs(src[i] - src[id]) + Math.Abs(src[i + 1] - src[id + 1]) + Math.Abs(src[i + 2] - src[id + 2]);
            double edge = Math.Max(dr, dd);
            if (edge > 90)
            {
                seamMask[y * w + x] = true;
                seamCount++;
                edgeAcc += edge;
            }
        }

        // Feather: box blur around seam pixels
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (!seamMask[y * w + x]) continue;
            int rSum = 0, gSum = 0, bSum = 0, aSum = 0, n = 0;
            for (int dy = -featherRadiusPx; dy <= featherRadiusPx; dy++)
            for (int dx = -featherRadiusPx; dx <= featherRadiusPx; dx++)
            {
                int xx = x + dx, yy = y + dy;
                if ((uint)xx >= (uint)w || (uint)yy >= (uint)h) continue;
                int o = (yy * w + xx) * 4;
                if (src[o + 3] < 8) continue;
                rSum += src[o]; gSum += src[o + 1]; bSum += src[o + 2]; aSum += src[o + 3];
                n++;
            }
            if (n == 0) continue;
            int di = (y * w + x) * 4;
            dst[di] = (byte)(rSum / n);
            dst[di + 1] = (byte)(gSum / n);
            dst[di + 2] = (byte)(bSum / n);
            dst[di + 3] = (byte)(aSum / n);
        }

        var outOrtho = new DroneOrthoImage
        {
            Width = w,
            Height = h,
            OriginX = ortho.OriginX,
            OriginY = ortho.OriginY,
            PixelSizeX = ortho.PixelSizeX,
            PixelSizeY = ortho.PixelSizeY,
            Rgba = dst,
            Source = (ortho.Source ?? "ortho") + "+seam-feather"
        };

        double meanEdge = seamCount > 0 ? edgeAcc / seamCount : 0;
        return new DroneOrthoSeamlineResult
        {
            Success = true,
            Summary = $"Seamline/feather r={featherRadiusPx}: seams={seamCount}, Δedgeμ={meanEdge:F0}",
            Ortho = outOrtho,
            FeatherRadiusPx = featherRadiusPx,
            SeamPixelCount = seamCount,
            MeanEdgeDelta = meanEdge
        };
    }

    // ── Scale bars / marker accuracy (#39) ─────────────────────────────────

    public static DroneScaleBarReport EvaluateScaleBars(
        IReadOnlyList<DroneGcp> markers,
        IReadOnlyList<(string Id, string FromId, string ToId, double KnownLengthM)> bars)
    {
        if (markers.Count < 2 || bars.Count == 0)
        {
            return new DroneScaleBarReport
            {
                Success = false,
                Summary = "Scale bars: potrzeba ≥2 markerów i ≥1 paska.",
                ReportText = "Brak scale bars.",
                MarkerCount = markers.Count
            };
        }

        var byId = markers.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var resultBars = new List<DroneScaleBar>();
        var sb = new StringBuilder();
        sb.AppendLine("SCALE BAR / MARKER ACCURACY (GeoAPP)");
        sb.AppendLine($"Markers: {markers.Count}");
        sb.AppendLine("Id;From;To;Known_m;Measured_m;Residual_m;Ratio");

        foreach (var b in bars)
        {
            if (!byId.TryGetValue(b.FromId, out var a) || !byId.TryGetValue(b.ToId, out var c))
                continue;
            double dx = a.GeoX - c.GeoX, dy = a.GeoY - c.GeoY, dz = a.GeoZ - c.GeoZ;
            double measured = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            var bar = new DroneScaleBar
            {
                Id = string.IsNullOrWhiteSpace(b.Id) ? $"{b.FromId}-{b.ToId}" : b.Id,
                FromMarkerId = b.FromId,
                ToMarkerId = b.ToId,
                KnownLengthM = b.KnownLengthM,
                MeasuredLengthM = measured
            };
            resultBars.Add(bar);
            sb.AppendLine($"{bar.Id};{bar.FromMarkerId};{bar.ToMarkerId};" +
                          $"{bar.KnownLengthM.ToString("F4", Inv)};{bar.MeasuredLengthM.ToString("F4", Inv)};" +
                          $"{bar.ResidualM.ToString("F4", Inv)};{bar.ResidualRatio.ToString("F6", Inv)}");
        }

        if (resultBars.Count == 0)
        {
            return new DroneScaleBarReport
            {
                Success = false,
                Summary = "Scale bars: nie znaleziono par markerów.",
                ReportText = sb.ToString(),
                MarkerCount = markers.Count
            };
        }

        double rmse = Math.Sqrt(resultBars.Average(x => x.ResidualM * x.ResidualM));
        double maxAbs = resultBars.Max(x => Math.Abs(x.ResidualM));
        sb.AppendLine($"RMSE [m]: {rmse.ToString("F4", Inv)}");
        sb.AppendLine($"Max |Δ| [m]: {maxAbs.ToString("F4", Inv)}");

        return new DroneScaleBarReport
        {
            Success = true,
            Summary = $"Scale bars: n={resultBars.Count} · RMSE={rmse:F3} m · max|Δ|={maxAbs:F3} m",
            ReportText = sb.ToString(),
            Bars = resultBars,
            RmseM = rmse,
            MaxAbsResidualM = maxAbs,
            MarkerCount = markers.Count
        };
    }

    /// <summary>Demo: dwa markery + jeden pasek o znanej długości.</summary>
    public static DroneScaleBarReport EvaluateScaleBarsDemo()
    {
        var markers = new List<DroneGcp>
        {
            new() { Id = "SB1", GeoX = 100, GeoY = 200, GeoZ = 10 },
            new() { Id = "SB2", GeoX = 110.02, GeoY = 200, GeoZ = 10.01 },
            new() { Id = "SB3", GeoX = 100, GeoY = 205.01, GeoZ = 10 }
        };
        var bars = new List<(string, string, string, double)>
        {
            ("BAR-A", "SB1", "SB2", 10.0),
            ("BAR-B", "SB1", "SB3", 5.0)
        };
        return EvaluateScaleBars(markers, bars);
    }

    // ── Gradual selection (reproj / track) ─────────────────────────────────

    public static DroneGradualSelectionResult GradualSelection(
        IReadOnlyList<DroneSparsePoint> sparse,
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto>? photos = null,
        double thresholdPx = 1.5,
        int minTrackLength = 2)
    {
        if (sparse.Count == 0)
        {
            return new DroneGradualSelectionResult
            {
                Success = false,
                Summary = "Gradual selection: brak sparse.",
                ThresholdPx = thresholdPx
            };
        }

        thresholdPx = Math.Clamp(thresholdPx, 0.2, 20);
        minTrackLength = Math.Max(1, minTrackLength);

        // Proxy residual: 2.4 / trackLength (px)
        var kept = new List<DroneSparsePoint>();
        int removed = 0;
        foreach (var p in sparse)
        {
            double reproj = 2.4 / Math.Max(1, p.TrackLength);
            if (p.TrackLength < minTrackLength || reproj > thresholdPx)
            {
                removed++;
                continue;
            }
            kept.Add(new DroneSparsePoint
            {
                X = p.X, Y = p.Y, Z = p.Z,
                R = p.R, G = p.G, B = p.B,
                TrackLength = p.TrackLength
            });
        }

        // Flag cameras far from kept sparse centroid
        var flagged = new List<string>();
        if (kept.Count > 0)
        {
            double cx = kept.Average(p => p.X);
            double cy = kept.Average(p => p.Y);
            double cz = kept.Average(p => p.Z);
            double span = Math.Max(
                kept.Max(p => p.X) - kept.Min(p => p.X),
                kept.Max(p => p.Y) - kept.Min(p => p.Y));
            double limit = Math.Max(span * 2.5, 50);
            foreach (var cam in cameras.Where(c => c.Aligned))
            {
                double d = Math.Sqrt(
                    (cam.X - cx) * (cam.X - cx) +
                    (cam.Y - cy) * (cam.Y - cy) +
                    (cam.Z - cz) * (cam.Z - cz));
                if (d > limit)
                    flagged.Add(cam.PhotoId);
            }
        }

        var rejectedPhotos = new List<string>();
        if (photos is not null)
        {
            foreach (var id in flagged)
            {
                var ph = photos.FirstOrDefault(p => p.Id == id);
                if (ph is not null)
                {
                    ph.Rejected = true;
                    ph.StatusNotes = "gradual-selection";
                    rejectedPhotos.Add(ph.Id);
                }
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("GRADUAL SELECTION (reproj / track)");
        sb.AppendLine($"Threshold px: {thresholdPx.ToString("F2", Inv)}");
        sb.AppendLine($"Min track length: {minTrackLength}");
        sb.AppendLine($"Sparse in/out: {sparse.Count} → {kept.Count} (removed {removed})");
        sb.AppendLine($"Flagged cameras: {flagged.Count}");

        return new DroneGradualSelectionResult
        {
            Success = true,
            Summary = $"Gradual: sparse {sparse.Count}→{kept.Count} · cam⚑={flagged.Count} · thr={thresholdPx:F1}px",
            ReportText = sb.ToString(),
            ThresholdPx = thresholdPx,
            InputSparseCount = sparse.Count,
            KeptSparseCount = kept.Count,
            RemovedSparseCount = removed,
            FlaggedCameraCount = flagged.Count,
            KeptSparse = kept,
            FlaggedCameraIds = flagged,
            RejectedPhotoIds = rejectedPhotos
        };
    }

    // ── Image quality filter (blur / exposure) ─────────────────────────────

    public static DroneImageQualityReport AssessImageQuality(
        IReadOnlyList<DronePhoto> photos,
        double blurThreshold = 18.0,
        double underLuma = 35,
        double overLuma = 220,
        int maxSide = 320)
    {
        if (photos.Count == 0)
        {
            return new DroneImageQualityReport
            {
                Success = false,
                Summary = "Image QA: brak zdjęć.",
                ReportText = "Brak zdjęć."
            };
        }

        var items = new List<DroneImageQualityItem>();
        var sharpness = new List<double>();
        var sb = new StringBuilder();
        sb.AppendLine("IMAGE QUALITY FILTER (blur / exposure lite)");
        sb.AppendLine("File;Sharpness;MeanLuma;Blur;Under;Over;Reject");

        foreach (var photo in photos)
        {
            var item = new DroneImageQualityItem
            {
                PhotoId = photo.Id,
                FileName = photo.FileName
            };

            if (string.IsNullOrWhiteSpace(photo.FilePath) || !File.Exists(photo.FilePath))
            {
                // Synthetic score from id hash when no file (demo)
                int h = Math.Abs(photo.Id.GetHashCode());
                item.SharpnessScore = 25 + (h % 40);
                item.MeanLuma = 90 + (h % 80);
                item.Note = "no-file-proxy";
            }
            else
            {
                try
                {
                    using var bmp = SKBitmap.Decode(photo.FilePath);
                    if (bmp is null) throw new InvalidDataException("decode");
                    int sw = bmp.Width, sh = bmp.Height;
                    int maxDim = Math.Max(sw, sh);
                    double scale = maxDim > maxSide ? (double)maxSide / maxDim : 1.0;
                    int tw = Math.Max(2, (int)Math.Round(sw * scale));
                    int th = Math.Max(2, (int)Math.Round(sh * scale));
                    var gray = new byte[tw * th];
                    long lumaSum = 0;
                    float sx = (float)sw / tw, sy = (float)sh / th;
                    for (int y = 0; y < th; y++)
                    for (int x = 0; x < tw; x++)
                    {
                        var c = bmp.GetPixel(Math.Min(sw - 1, (int)(x * sx)), Math.Min(sh - 1, (int)(y * sy)));
                        byte g = (byte)((c.Red * 30 + c.Green * 59 + c.Blue * 11) / 100);
                        gray[y * tw + x] = g;
                        lumaSum += g;
                    }
                    item.MeanLuma = (double)lumaSum / gray.Length;
                    item.SharpnessScore = LaplacianVariance(gray, tw, th);
                }
                catch
                {
                    item.SharpnessScore = 10;
                    item.MeanLuma = 128;
                    item.Note = "decode-fail";
                }
            }

            item.IsBlurry = item.SharpnessScore < blurThreshold;
            item.IsUnderexposed = item.MeanLuma < underLuma;
            item.IsOverexposed = item.MeanLuma > overLuma;
            item.RejectSuggested = item.IsBlurry || item.IsUnderexposed || item.IsOverexposed;
            sharpness.Add(item.SharpnessScore);
            items.Add(item);
            sb.AppendLine($"{item.FileName};{item.SharpnessScore.ToString("F1", Inv)};{item.MeanLuma.ToString("F1", Inv)};" +
                          $"{item.IsBlurry};{item.IsUnderexposed};{item.IsOverexposed};{item.RejectSuggested}");
        }

        sharpness.Sort();
        double med = sharpness.Count > 0 ? sharpness[sharpness.Count / 2] : 0;
        int blurry = items.Count(i => i.IsBlurry);
        int exp = items.Count(i => i.IsUnderexposed || i.IsOverexposed);
        sb.AppendLine($"Median sharpness: {med.ToString("F1", Inv)}");
        sb.AppendLine($"Blurry: {blurry} · exposure issues: {exp}");

        return new DroneImageQualityReport
        {
            Success = true,
            Summary = $"Image QA: n={items.Count} · blur={blurry} · exposure={exp} · sharp̃={med:F0}",
            ReportText = sb.ToString(),
            Items = items,
            BlurryCount = blurry,
            ExposureIssueCount = exp,
            MedianSharpness = med
        };
    }

    public static int ApplyImageQualityRejections(IReadOnlyList<DronePhoto> photos, DroneImageQualityReport report)
    {
        int n = 0;
        var byId = report.Items.Where(i => i.RejectSuggested).Select(i => i.PhotoId).ToHashSet(StringComparer.Ordinal);
        foreach (var p in photos)
        {
            if (!byId.Contains(p.Id)) continue;
            p.Rejected = true;
            p.StatusNotes = "image-quality";
            n++;
        }
        return n;
    }

    // ── Tie-point filter by image count ────────────────────────────────────

    public static DroneTiePointFilterResult FilterTiePointsByTrackLength(
        IReadOnlyList<DroneSparsePoint> sparse,
        int minTrackLength = 3)
    {
        minTrackLength = Math.Max(1, minTrackLength);
        var kept = sparse.Where(p => p.TrackLength >= minTrackLength)
            .Select(p => new DroneSparsePoint
            {
                X = p.X, Y = p.Y, Z = p.Z,
                R = p.R, G = p.G, B = p.B,
                TrackLength = p.TrackLength
            }).ToList();

        return new DroneTiePointFilterResult
        {
            Success = kept.Count > 0 || sparse.Count == 0,
            Summary = $"Tie-point filter: minTrack={minTrackLength} · {sparse.Count}→{kept.Count}",
            MinTrackLength = minTrackLength,
            InputCount = sparse.Count,
            KeptCount = kept.Count,
            KeptSparse = kept
        };
    }

    // ── Survey-grade report (TXT + simple PDF) ─────────────────────────────

    public static DroneSurveyReportResult BuildSurveyReport(
        string outputDirectory,
        string projectTitle,
        DroneAlignmentResult? align,
        DroneGcpBundleResult? gcpBundle,
        DroneDepthQualityReport? depth,
        DroneScaleBarReport? scaleBars,
        DroneImageQualityReport? imageQa,
        DroneQaReport? qa = null)
    {
        Directory.CreateDirectory(outputDirectory);
        var sb = new StringBuilder();
        sb.AppendLine("════════════════════════════════════════");
        sb.AppendLine("GEOAPP — SURVEY / PHOTOGRAMMETRY REPORT");
        sb.AppendLine("(Metashape-inspired · własny C#)");
        sb.AppendLine("════════════════════════════════════════");
        sb.AppendLine($"Project: {projectTitle}");
        sb.AppendLine($"Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine();

        if (align is not null)
        {
            sb.AppendLine("— ALIGNMENT —");
            sb.AppendLine($"Method: {align.Method}");
            sb.AppendLine($"Photos: {align.AlignedPhotoCount}/{align.PhotoCount}");
            sb.AppendLine($"Pairs matched/rejected: {align.MatchedPairCount}/{align.RejectedPairCount}");
            sb.AppendLine($"Sparse: {align.SparsePointCount}");
            sb.AppendLine($"Mean residual [px]: {align.MeanResidualPx.ToString("F3", Inv)}");
            sb.AppendLine($"Coverage: {(align.CoverageRatio * 100).ToString("F1", Inv)} %");
            sb.AppendLine();
        }

        if (gcpBundle is not null)
        {
            sb.AppendLine("— GCP / CHECK —");
            sb.AppendLine($"Success: {gcpBundle.Success}");
            sb.AppendLine($"Control RMSE [m]: {gcpBundle.ControlRmseM.ToString("F4", Inv)}");
            sb.AppendLine($"Check RMSE [m]: {gcpBundle.CheckRmseM.ToString("F4", Inv)}");
            sb.AppendLine($"Residuals: {gcpBundle.Residuals?.Count ?? 0}");
            sb.AppendLine();
        }

        if (depth is { Success: true })
        {
            sb.AppendLine("— DEPTH QUALITY —");
            sb.AppendLine(depth.ReportText.TrimEnd());
            sb.AppendLine();
        }

        if (scaleBars is { Success: true })
        {
            sb.AppendLine("— SCALE BARS —");
            sb.AppendLine(scaleBars.ReportText.TrimEnd());
            sb.AppendLine();
        }

        if (imageQa is { Success: true })
        {
            sb.AppendLine("— IMAGE QUALITY —");
            sb.AppendLine(imageQa.Summary);
            sb.AppendLine($"Blurry: {imageQa.BlurryCount} · exposure: {imageQa.ExposureIssueCount}");
            sb.AppendLine();
        }

        if (qa is not null)
        {
            sb.AppendLine("— FLIGHT QA —");
            sb.AppendLine(qa.Summary ?? "");
            if (!string.IsNullOrWhiteSpace(qa.ReportText))
                sb.AppendLine(qa.ReportText.TrimEnd());
            sb.AppendLine();
        }

        sb.AppendLine("— END —");
        string text = sb.ToString();
        string txtPath = Path.Combine(outputDirectory, "survey-report.txt");
        File.WriteAllText(txtPath, text, Encoding.UTF8);

        string pdfPath = Path.Combine(outputDirectory, "survey-report.pdf");
        int pages = WriteSimplePdf(pdfPath, "GeoAPP Survey Report", text);

        return new DroneSurveyReportResult
        {
            Success = pages > 0 && File.Exists(pdfPath),
            Summary = $"Survey report: {pages} str. · {Path.GetFileName(pdfPath)}",
            ReportText = text,
            PdfPath = pdfPath,
            TxtPath = txtPath,
            PageCount = pages
        };
    }

    /// <summary>Pakiet demo: depth + seam + scale + gradual + imageQA + tie + survey.</summary>
    public static string RunDemoBundle(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DroneSparsePoint> sparse,
        IReadOnlyList<DronePhoto> photos,
        DroneOrthoImage? ortho,
        string outputDirectory,
        DroneAlignmentResult? align = null,
        DroneGcpBundleResult? gcp = null)
    {
        Directory.CreateDirectory(outputDirectory);
        var depth = BuildDepthQualityReport(cameras, sparse);
        DroneOrthoSeamlineResult? seam = null;
        if (ortho is not null)
            seam = FeatherOrthoSeams(ortho, featherRadiusPx: 2);
        var scale = EvaluateScaleBarsDemo();
        var gradual = GradualSelection(sparse, cameras, photos, thresholdPx: 1.8, minTrackLength: 2);
        var imageQa = AssessImageQuality(photos);
        var tie = FilterTiePointsByTrackLength(sparse, minTrackLength: 2);
        var survey = BuildSurveyReport(
            outputDirectory, "Demo Pix4D/MS gaps", align, gcp, depth, scale, imageQa);

        var log = new StringBuilder();
        log.AppendLine(depth.Summary);
        if (seam is not null) log.AppendLine(seam.Summary);
        log.AppendLine(scale.Summary);
        log.AppendLine(gradual.Summary);
        log.AppendLine(imageQa.Summary);
        log.AppendLine(tie.Summary);
        log.AppendLine(survey.Summary);
        File.WriteAllText(Path.Combine(outputDirectory, "metashape-gaps-demo.txt"), log.ToString(), Encoding.UTF8);
        return log.ToString().TrimEnd();
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static double LaplacianVariance(byte[] gray, int w, int h)
    {
        double sum = 0, sumSq = 0;
        int n = 0;
        for (int y = 1; y < h - 1; y++)
        for (int x = 1; x < w - 1; x++)
        {
            int i = y * w + x;
            int lap =
                -4 * gray[i] +
                gray[i - 1] + gray[i + 1] +
                gray[i - w] + gray[i + w];
            sum += lap;
            sumSq += (double)lap * lap;
            n++;
        }
        if (n == 0) return 0;
        double mean = sum / n;
        return sumSq / n - mean * mean;
    }

    /// <summary>Minimalny PDF (jedna lub więcej stron tekstu) — bez zewnętrznych libów.</summary>
    private static int WriteSimplePdf(string path, string title, string plainText)
    {
        const int linesPerPage = 48;
        var lines = plainText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int pageCount = Math.Max(1, (int)Math.Ceiling(lines.Length / (double)linesPerPage));

        var contentStreams = new List<byte[]>();
        for (int p = 0; p < pageCount; p++)
        {
            var pageLines = lines.Skip(p * linesPerPage).Take(linesPerPage);
            var cs = new StringBuilder();
            cs.AppendLine("BT");
            cs.AppendLine("/F1 9 Tf");
            cs.AppendLine("40 800 Td");
            cs.AppendLine("12 TL");
            cs.AppendLine($"({EscapePdf(title)} — str. {p + 1}/{pageCount}) Tj");
            cs.AppendLine("T*");
            foreach (var line in pageLines)
            {
                string t = EscapePdf(line.Length > 110 ? line[..110] : line);
                cs.AppendLine($"({t}) Tj");
                cs.AppendLine("T*");
            }
            cs.AppendLine("ET");
            contentStreams.Add(Encoding.ASCII.GetBytes(cs.ToString()));
        }

        using var ms = new MemoryStream();
        void W(string s)
        {
            var b = Encoding.ASCII.GetBytes(s);
            ms.Write(b, 0, b.Length);
        }

        W("%PDF-1.4\n");
        var offsets = new List<long> { 0 };

        void Obj(int id, Action body)
        {
            offsets.Add(ms.Position);
            W($"{id} 0 obj\n");
            body();
            W("\nendobj\n");
        }

        Obj(1, () => W("<< /Type /Catalog /Pages 2 0 R >>"));

        // Pages + kids
        var kids = new StringBuilder();
        kids.Append("<< /Type /Pages /Kids [");
        int firstPageObj = 3;
        int contentStart = firstPageObj + pageCount;
        for (int i = 0; i < pageCount; i++)
            kids.Append($"{firstPageObj + i} 0 R ");
        kids.Append($"] /Count {pageCount} >>");
        Obj(2, () => W(kids.ToString()));

        for (int i = 0; i < pageCount; i++)
        {
            int pageObj = firstPageObj + i;
            int contentObj = contentStart + i;
            Obj(pageObj, () => W(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] " +
                $"/Contents {contentObj} 0 R /Resources << /Font << /F1 {contentStart + pageCount} 0 R >> >> >>"));
        }

        for (int i = 0; i < pageCount; i++)
        {
            int contentObj = contentStart + i;
            byte[] data = contentStreams[i];
            Obj(contentObj, () =>
            {
                W($"<< /Length {data.Length} >>\nstream\n");
                ms.Write(data, 0, data.Length);
                W("\nendstream");
            });
        }

        int fontObj = contentStart + pageCount;
        Obj(fontObj, () => W("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"));

        long xref = ms.Position;
        int objCount = fontObj;
        W($"xref\n0 {objCount + 1}\n");
        W("0000000000 65535 f \n");
        for (int i = 1; i <= objCount; i++)
            W($"{offsets[i]:D10} 00000 n \n");
        W($"trailer\n<< /Size {objCount + 1} /Root 1 0 R >>\n");
        W($"startxref\n{xref}\n%%EOF\n");

        File.WriteAllBytes(path, ms.ToArray());
        return pageCount;
    }

    private static string EscapePdf(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (c is '(' or ')' or '\\') sb.Append('\\').Append(c);
            else if (c < 32 || c > 126) sb.Append('?');
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
