using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Wyrównanie zdjęć nalotu (SfM lite / Hybrid GNSS+features).
/// Wyrównanie własne C#.
/// ★ Hybrid: kamery z GNSS ENU + yaw z trajektorii + nadir; sparse z triangulacji matchy.
/// Fallback Relative: łańcuch relative orientation bez GNSS (skala względna).
/// </summary>
public static class PhotogrammetryAligner
{
    public static async Task<DroneAlignmentResult> AlignAsync(
        IReadOnlyList<DronePhoto> photos,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        var active = photos.Where(p => !p.Rejected).ToList();
        if (active.Count < 2)
        {
            return Fail("Potrzeba co najmniej 2 aktywnych zdjęć.");
        }

        PointCloudProgress.Report(progress, "Przygotowanie wyrównania…", 0.02, "align");
        var frame = GnssLocalFrame.FromPhotos(active);
        bool useHybrid = frame is not null && active.Count(p => p.HasGnss) >= 2;

        return useHybrid
            ? await AlignHybridAsync(active, frame!, progress, ct).ConfigureAwait(false)
            : await AlignRelativeAsync(active, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Demo syntetycznego nalotu 3×4 z GNSS + cechami — bez plików obrazów.</summary>
    public static DroneAlignmentResult CreateSyntheticDemo()
    {
        var photos = new List<DronePhoto>();
        var cameras = new List<DroneCameraPose>();
        var sparse = new List<DroneSparsePoint>();
        const double lat0 = 52.2297;
        const double lon0 = 21.0122;
        const double alt = 120.0;
        double mPerDegLat = 111_320.0;
        double mPerDegLon = 111_320.0 * Math.Cos(lat0 * Math.PI / 180.0);

        int idx = 0;
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 4; col++)
        {
            double e = (col - 1.5) * 25.0;
            double n = (row - 1.0) * 30.0;
            double lat = lat0 + n / mPerDegLat;
            double lon = lon0 + e / mPerDegLon;
            var photo = new DronePhoto
            {
                Id = $"demo-{idx:D2}",
                FileName = $"DEMO_{idx:D3}.JPG",
                FilePath = "",
                WidthPx = 4000,
                HeightPx = 3000,
                FocalLengthMm = 8.8,
                FocalLength35mm = 24,
                SensorWidthMm = 13.2,
                HasExif = true,
                HasGnss = true,
                LatitudeDeg = lat,
                LongitudeDeg = lon,
                AltitudeM = alt,
                GnssSource = "demo",
                CapturedAt = DateTimeOffset.Now.AddSeconds(idx),
                StatusNotes = "OK (demo)"
            };
            photos.Add(photo);

            double yaw = col < 3 ? 0 : Math.PI; // serpentine
            cameras.Add(new DroneCameraPose
            {
                PhotoId = photo.Id,
                FileName = photo.FileName,
                X = e,
                Y = n,
                Z = alt - 60, // relative to ground ~60 m AGL so neighboring demo cameras overlap
                YawRad = yaw,
                PitchRad = -Math.PI / 2,
                Aligned = true,
                MatchCount = 120,
                ResidualPx = 0.4 + 0.05 * idx
            });
            idx++;
        }

        var rng = new Random(7);
        for (int i = 0; i < 900; i++)
        {
            double x = (rng.NextDouble() - 0.5) * 100;
            double y = (rng.NextDouble() - 0.5) * 80;
            double z = (rng.NextDouble() - 0.3) * 8;
            sparse.Add(new DroneSparsePoint
            {
                X = x, Y = y, Z = z,
                R = (byte)(80 + rng.Next(120)),
                G = (byte)(100 + rng.Next(100)),
                B = (byte)(140 + rng.Next(80)),
                TrackLength = 3 + rng.Next(5)
            });
        }

        // Camera markers as bright points
        foreach (var cam in cameras)
        {
            sparse.Add(new DroneSparsePoint
            {
                X = cam.X, Y = cam.Y, Z = cam.Z + 0.5,
                R = 255, G = 80, B = 40, TrackLength = 1
            });
        }

        var cloud = ToSparseCloud(sparse, "demo-sparse");
        var report = new StringBuilder();
        report.AppendLine("=== Raport wyrównania (DEMO) ===");
        report.AppendLine("Metoda: ★ Hybrid GNSS + synthetic tracks");
        report.AppendLine($"Zdjęcia: {photos.Count} / wyrównane: {cameras.Count}");
        report.AppendLine($"Pary: {photos.Count - 1} · odrzucone: 0");
        report.AppendLine($"Sparse: {sparse.Count} pkt · residual średni: 0.55 px");
        report.AppendLine($"Pokrycie: 100%");
        report.AppendLine("Uwaga: demo bez plików obrazów — do testu viewportu i raportu.");

        return new DroneAlignmentResult
        {
            Success = true,
            Method = "★ Hybrid GNSS+features (demo)",
            ReportText = report.ToString(),
            PhotoCount = photos.Count,
            AlignedPhotoCount = cameras.Count,
            MatchedPairCount = photos.Count - 1,
            RejectedPairCount = 0,
            SparsePointCount = sparse.Count,
            MeanResidualPx = 0.55,
            CoverageRatio = 1.0,
            Cameras = cameras,
            SparsePoints = sparse,
            SparseCloud = cloud
        };
    }

    public static List<DronePhoto> CreateSyntheticDemoPhotos()
    {
        // Photos metadata only (for UI list in demo)
        var result = AlignDemoPhotosOnly();
        return result;
    }

    private static List<DronePhoto> AlignDemoPhotosOnly()
    {
        var demo = CreateSyntheticDemo();
        // Rebuild photo list matching cameras
        var photos = new List<DronePhoto>();
        const double lat0 = 52.2297;
        const double lon0 = 21.0122;
        double mPerDegLat = 111_320.0;
        double mPerDegLon = 111_320.0 * Math.Cos(lat0 * Math.PI / 180.0);
        int idx = 0;
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 4; col++)
        {
            double e = (col - 1.5) * 25.0;
            double n = (row - 1.0) * 30.0;
            photos.Add(new DronePhoto
            {
                Id = demo.Cameras[idx].PhotoId,
                FileName = demo.Cameras[idx].FileName,
                WidthPx = 4000,
                HeightPx = 3000,
                FocalLengthMm = 8.8,
                FocalLength35mm = 24,
                SensorWidthMm = 13.2,
                HasExif = true,
                HasGnss = true,
                LatitudeDeg = lat0 + n / mPerDegLat,
                LongitudeDeg = lon0 + e / mPerDegLon,
                AltitudeM = 120,
                GnssSource = "demo",
                CapturedAt = DateTimeOffset.Now.AddSeconds(idx),
                StatusNotes = "OK (demo)"
            });
            idx++;
        }
        return photos;
    }

    private static async Task<DroneAlignmentResult> AlignHybridAsync(
        List<DronePhoto> photos,
        GnssLocalFrame frame,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct)
    {
        PointCloudProgress.Report(progress, "★ Hybrid: pozycje kamer z GNSS…", 0.08, "align");

        var ordered = photos
            .OrderBy(p => p.CapturedAt ?? DateTimeOffset.MinValue)
            .ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var cameras = new List<DroneCameraPose>();
        var enu = new List<(double E, double N, double U)>();
        foreach (var p in ordered)
        {
            if (!frame.TryPhotoEnu(p, out double e, out double n, out double u))
            {
                cameras.Add(new DroneCameraPose
                {
                    PhotoId = p.Id, FileName = p.FileName, Aligned = false
                });
                enu.Add((0, 0, 0));
                continue;
            }
            enu.Add((e, n, u));
            cameras.Add(new DroneCameraPose
            {
                PhotoId = p.Id,
                FileName = p.FileName,
                X = e, Y = n, Z = u,
                PitchRad = -Math.PI / 2,
                Aligned = true
            });
        }

        // Yaw: gimbal XMP when present, otherwise path heading. ENU yaw 0 = east.
        for (int i = 0; i < cameras.Count; i++)
        {
            if (!cameras[i].Aligned) continue;
            if (ordered[i].GimbalYawDeg is double gimbalYaw)
            {
                cameras[i].YawRad = HeadingDegToEnuYawRad(gimbalYaw);
                if (ordered[i].GimbalPitchDeg is double gp)
                    cameras[i].PitchRad = gp * Math.PI / 180.0;
                if (ordered[i].GimbalRollDeg is double gr)
                    cameras[i].RollRad = gr * Math.PI / 180.0;
                continue;
            }
            int j = i + 1 < cameras.Count && cameras[i + 1].Aligned ? i + 1
                : i - 1 >= 0 && cameras[i - 1].Aligned ? i - 1 : i;
            if (j != i)
            {
                double de = enu[j].E - enu[i].E;
                double dn = enu[j].N - enu[i].N;
                if (de * de + dn * dn > 1e-2)
                    cameras[i].YawRad = Math.Atan2(dn, de);
            }
        }

        // Feature extraction + sequential matching
        var features = new OrbLiteFeatures.FeatureSet?[ordered.Count];
        var grays = new ImageGrayDecoder.GrayImage?[ordered.Count];
        int decoded = 0;
        for (int i = 0; i < ordered.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(ordered[i].FilePath) || !System.IO.File.Exists(ordered[i].FilePath))
                continue;
            PointCloudProgress.Report(progress,
                $"Cechy: {ordered[i].FileName}",
                0.1 + 0.45 * (i + 1) / ordered.Count,
                "features");
            try
            {
                var extracted = await ExtractNorthUpFeaturesAsync(ordered[i], ct).ConfigureAwait(false);
                features[i] = extracted.Features;
                grays[i] = extracted.Gray;
                decoded++;
            }
            catch
            {
                features[i] = null;
            }
        }

        var sparse = new List<DroneSparsePoint>();
        var observations = new List<TieObservation>();
        int matchedPairs = 0, rejectedPairs = 0;
        double residualSum = 0;
        int residualCount = 0;
        var rejectedLabels = new List<string>();
        var matchCounts = new int[ordered.Count];

        PointCloudProgress.Report(progress, "Korekta yaw z par zdjęć…", 0.56, "yaw");
        string yawNote = CorrectHybridCameraYaw(features, grays, cameras, ordered);
        PointCloudProgress.Report(progress, "Matching + RANSAC + triangulacja…", 0.6, "match");
        var pairSet = BuildHybridPairIndices(cameras, maxSequential: 2, maxSpatialNeighbors: 3);
        int seqPairsTried = 0, spatialPairsTried = 0, seqOk = 0, spatialOk = 0;
        foreach (var (i, j) in pairSet)
        {
            ct.ThrowIfCancellationRequested();
            bool sequential = j - i <= 2 && j > i;
            if (sequential) seqPairsTried++; else spatialPairsTried++;
            if (features[i] is null || features[j] is null) continue;
            if (!cameras[i].Aligned || !cameras[j].Aligned) continue;

            var raw = MatchPairGuided(features[i]!, features[j]!, cameras[i], cameras[j], ordered[i], ordered[j]);
            raw = FilterMatchesByNccAndFlow(raw, features[i]!, features[j]!, grays[i], grays[j], cameras[i], cameras[j]);
            var ransac = OrbLiteFeatures.FilterHomographyRansac(
                features[i]!, features[j]!, raw, iterations: 128, threshPx: 4.0, minInliers: 6);
            var matches = ransac.Count >= 5 ? ransac : raw;

            const int minInliers = 5;
            int inliers = TriangulatePair(
                features[i]!, features[j]!, matches,
                cameras[i], cameras[j],
                ordered[i], ordered[j],
                i, j,
                sparse, observations, out double meanRes);

            if (inliers < minInliers)
            {
                rejectedPairs++;
                rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[j].FileName} (inliers={inliers}, ransac={ransac.Count}, raw={raw.Count})");
                DropLastPairPoints(sparse, observations, inliers);
            }
            else
            {
                matchedPairs++;
                if (sequential) seqOk++; else spatialOk++;
                matchCounts[i] += inliers;
                matchCounts[j] += inliers;
                cameras[i].MatchCount = matchCounts[i];
                cameras[j].MatchCount = matchCounts[j];
                cameras[i].ResidualPx = meanRes;
                cameras[j].ResidualPx = Math.Max(cameras[j].ResidualPx, meanRes);
                residualSum += meanRes;
                residualCount++;
            }
        }
        // If no image features (metadata-only), seed sparse from GNSS grid before refine
        if (decoded == 0)
        {
            PointCloudProgress.Report(progress, "Brak cech z plików — sparse z footprintów GNSS…", 0.8, "align");
            SeedSparseFromGnssFootprints(cameras, ordered, sparse);
        }

        PointCloudProgress.Report(progress, "Refine pose z residuali zdjęć + miękki GNSS…", 0.86, "refine");
        var gnssPrior = cameras.Select(c => (c.X, c.Y, c.YawRad)).ToList();
        var refineSparse = sparse.Where(p => p.TrackLength >= 2).ToList();
        if (refineSparse.Count < 8) refineSparse = sparse.ToList();
        string refineNote = observations.Count >= 8
            ? RefineHybridPosesFromObservations(
                cameras, ordered, sparse, observations, gnssPrior, iterations: 8)
            : RefineHybridPosesFromScene(
                cameras, ordered, refineSparse, gnssPrior, iterations: 8);
        // Retrangulate after cameras leave the GNSS prior
        if (decoded > 0)
        {
            sparse.RemoveAll(p => p.TrackLength >= 2);
            observations.Clear();
            matchedPairs = 0; rejectedPairs = 0; residualSum = 0; residualCount = 0;
            rejectedLabels.Clear();
            Array.Clear(matchCounts);
            seqOk = 0; spatialOk = 0;
            foreach (var (i, j) in pairSet)
            {
                ct.ThrowIfCancellationRequested();
                bool sequential = j - i <= 2 && j > i;
                if (features[i] is null || features[j] is null) continue;
                if (!cameras[i].Aligned || !cameras[j].Aligned) continue;
                var raw = MatchPairGuided(features[i]!, features[j]!, cameras[i], cameras[j], ordered[i], ordered[j]);
                raw = FilterMatchesByNccAndFlow(raw, features[i]!, features[j]!, grays[i], grays[j], cameras[i], cameras[j]);
                var ransac = OrbLiteFeatures.FilterHomographyRansac(
                    features[i]!, features[j]!, raw, iterations: 128, threshPx: 4.0, minInliers: 6);
                var matches = ransac.Count >= 5 ? ransac : raw;
                int inliers = TriangulatePair(
                    features[i]!, features[j]!, matches,
                    cameras[i], cameras[j],
                    ordered[i], ordered[j],
                    i, j,
                    sparse, observations, out double meanRes);
                if (inliers < 5)
                {
                    rejectedPairs++;
                    rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[j].FileName} (inliers={inliers}, ransac={ransac.Count}, raw={raw.Count})");
                    DropLastPairPoints(sparse, observations, inliers);
                }
                else
                {
                    matchedPairs++;
                    if (sequential) seqOk++; else spatialOk++;
                    matchCounts[i] += inliers;
                    matchCounts[j] += inliers;
                    cameras[i].MatchCount = matchCounts[i];
                    cameras[j].MatchCount = matchCounts[j];
                    cameras[i].ResidualPx = meanRes;
                    cameras[j].ResidualPx = Math.Max(cameras[j].ResidualPx, meanRes);
                    residualSum += meanRes;
                    residualCount++;
                }
            }
            if (observations.Count >= 8)
                refineNote += " · " + RefineHybridPosesFromObservations(
                    cameras, ordered, sparse, observations, gnssPrior, iterations: 4);

            // Final triangulation on the refined poses so sparse matches the cameras.
            sparse.RemoveAll(p => p.TrackLength >= 2);
            observations.Clear();
            matchedPairs = 0; rejectedPairs = 0; residualSum = 0; residualCount = 0;
            rejectedLabels.Clear();
            Array.Clear(matchCounts);
            seqOk = 0; spatialOk = 0;
            foreach (var (i, j) in pairSet)
            {
                ct.ThrowIfCancellationRequested();
                bool sequential = j - i <= 2 && j > i;
                if (features[i] is null || features[j] is null) continue;
                if (!cameras[i].Aligned || !cameras[j].Aligned) continue;
                var raw = MatchPairGuided(features[i]!, features[j]!, cameras[i], cameras[j], ordered[i], ordered[j]);
                raw = FilterMatchesByNccAndFlow(raw, features[i]!, features[j]!, grays[i], grays[j], cameras[i], cameras[j]);
                var ransac = OrbLiteFeatures.FilterHomographyRansac(
                    features[i]!, features[j]!, raw, iterations: 128, threshPx: 4.0, minInliers: 6);
                var matches = ransac.Count >= 5 ? ransac : raw;
                int inliers = TriangulatePair(
                    features[i]!, features[j]!, matches,
                    cameras[i], cameras[j],
                    ordered[i], ordered[j],
                    i, j,
                    sparse, observations, out double meanRes);
                if (inliers < 5)
                {
                    rejectedPairs++;
                    rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[j].FileName} (inliers={inliers}, ransac={ransac.Count}, raw={raw.Count})");
                    DropLastPairPoints(sparse, observations, inliers);
                }
                else
                {
                    matchedPairs++;
                    if (sequential) seqOk++; else spatialOk++;
                    matchCounts[i] += inliers;
                    matchCounts[j] += inliers;
                    cameras[i].MatchCount = matchCounts[i];
                    cameras[j].MatchCount = matchCounts[j];
                    cameras[i].ResidualPx = meanRes;
                    cameras[j].ResidualPx = Math.Max(cameras[j].ResidualPx, meanRes);
                    residualSum += meanRes;
                    residualCount++;
                }
            }
        }
        string pairGraphNote =
            $"Pary graf: seq {seqOk}/{seqPairsTried} · spatial/cross-strip {spatialOk}/{spatialPairsTried} · " +
            $"kandydatów={pairSet.Count} · RANSAC thresh adapt (diag×0.4%)";

        // Camera markers (after refine so markers match final poses)
        foreach (var cam in cameras.Where(c => c.Aligned))
        {
            sparse.Add(new DroneSparsePoint
            {
                X = cam.X, Y = cam.Y, Z = cam.Z,
                R = 255, G = 90, B = 40, TrackLength = 1
            });
        }

        int aligned = cameras.Count(c => c.Aligned);
        double coverage = ordered.Count == 0 ? 0 : (double)aligned / ordered.Count;
        double meanResidual = residualCount > 0 ? residualSum / residualCount : 0;

        var cloud = ToSparseCloud(sparse, "drone-sparse");
        var report = BuildReport(
            "★ Hybrid GNSS + ORB-lite features",
            ordered.Count, aligned, matchedPairs, rejectedPairs,
            sparse.Count, meanResidual, coverage, rejectedLabels, decoded);
        report += pairGraphNote + Environment.NewLine;
        if (!string.IsNullOrWhiteSpace(yawNote))
            report += yawNote + Environment.NewLine;
        if (!string.IsNullOrWhiteSpace(refineNote))
            report += refineNote + Environment.NewLine;
        report += DescribeWeakCameras(cameras) + Environment.NewLine;
        var alignDraft = new DroneAlignmentResult
        {
            Success = aligned >= 2,
            Method = "★ Hybrid GNSS+features (refine)",
            ReportText = report,
            PhotoCount = ordered.Count,
            AlignedPhotoCount = aligned,
            MatchedPairCount = matchedPairs,
            RejectedPairCount = rejectedPairs,
            SparsePointCount = sparse.Count,
            MeanResidualPx = meanResidual,
            CoverageRatio = coverage,
            Cameras = cameras,
            SparsePoints = sparse,
            SparseCloud = cloud,
            RejectedPairLabels = rejectedLabels
        };
        report += PhotogrammetryProductQa.AlignmentHonestyReport(
            alignDraft, cameraParamSource: "EXIF/preset (szachownica nadpisuje)", bundleAdjustmentRan: true);
        report += PhotogrammetryProductQa.GcpInBundleHonesty(gcpInBa: false) + Environment.NewLine;

        PointCloudProgress.Report(progress, "Wyrównanie Hybrid gotowe.", 1.0, "align");
        return new DroneAlignmentResult
        {
            Success = aligned >= 2,
            Method = "★ Hybrid GNSS+features (refine)",
            ReportText = report,
            PhotoCount = ordered.Count,
            AlignedPhotoCount = aligned,
            MatchedPairCount = matchedPairs,
            RejectedPairCount = rejectedPairs,
            SparsePointCount = sparse.Count,
            MeanResidualPx = meanResidual,
            CoverageRatio = coverage,
            Cameras = cameras,
            SparsePoints = sparse,
            SparseCloud = cloud,
            RejectedPairLabels = rejectedLabels
        };
    }

    private static async Task<DroneAlignmentResult> AlignRelativeAsync(
        List<DronePhoto> photos,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct)
    {
        PointCloudProgress.Report(progress, "Relative SfM (bez GNSS)…", 0.08, "align");
        var ordered = photos
            .OrderBy(p => p.CapturedAt ?? DateTimeOffset.MinValue)
            .ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var features = new OrbLiteFeatures.FeatureSet?[ordered.Count];
        for (int i = 0; i < ordered.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(ordered[i].FilePath) || !System.IO.File.Exists(ordered[i].FilePath))
                continue;
            double featFrac = 0.1 + 0.4 * i / ordered.Count;
            PointCloudProgress.Report(progress, $"Cechy: {ordered[i].FileName}", featFrac, "features",
                JobEtaManual.Drone.RemainingFeatures(i + 1, ordered.Count));
            try
            {
                var gray = await ImageGrayDecoder.LoadDownscaledAsync(ordered[i].FilePath, 640, ct)
                    .ConfigureAwait(false);
                features[i] = OrbLiteFeatures.Extract(gray);
            }
            catch { features[i] = null; }
        }

        var cameras = ordered.Select(p => new DroneCameraPose
        {
            PhotoId = p.Id,
            FileName = p.FileName,
            PitchRad = -Math.PI / 2
        }).ToList();

        // Place first camera at origin; chain relative translations from match parallax
        if (cameras.Count > 0)
        {
            cameras[0].Aligned = features[0] is not null;
            cameras[0].X = 0; cameras[0].Y = 0; cameras[0].Z = 0;
        }

        var sparse = new List<DroneSparsePoint>();
        int matchedPairs = 0, rejectedPairs = 0;
        double residualSum = 0;
        int residualCount = 0;
        var rejectedLabels = new List<string>();

        double cursorX = 0, cursorY = 0;
        for (int i = 0; i < ordered.Count - 1; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (features[i] is null || features[i + 1] is null)
            {
                rejectedPairs++;
                rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[i + 1].FileName} (brak cech)");
                continue;
            }

            var raw = OrbLiteFeatures.Match(features[i]!, features[i + 1]!, maxDist: 80, ratio: 0.9);
            var matches = OrbLiteFeatures.FilterHomographyRansac(
                features[i]!, features[i + 1]!, raw, iterations: 48, threshPx: 5.0, minInliers: 6,
                keepRawOnFail: true);
            if (matches.Count < 6)
            {
                rejectedPairs++;
                rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[i + 1].FileName} (matches={matches.Count}/{raw.Count})");
                continue;
            }

            // 2D placement: median disparity on both axes (pixels → relative units)
            var dxList = matches.Select(m =>
                features[i + 1]!.Points[m.J].X - features[i]!.Points[m.I].X).OrderBy(v => v).ToList();
            var dyList = matches.Select(m =>
                features[i + 1]!.Points[m.J].Y - features[i]!.Points[m.I].Y).OrderBy(v => v).ToList();
            double medDx = dxList[dxList.Count / 2];
            double medDy = dyList[dyList.Count / 2];
            double stepX = Math.Abs(medDx) * 0.15;
            double stepY = Math.Abs(medDy) * 0.15;
            // Prefer dominant axis for baseline scale; keep secondary for strip offset
            if (stepX < 0.5 && stepY < 0.5) stepX = 2.0;
            cursorX += Math.Sign(medDx == 0 ? 1 : medDx) * Math.Max(stepX, 0.5);
            cursorY += Math.Sign(medDy) * stepY;
            cameras[i + 1].X = cursorX;
            cameras[i + 1].Y = cursorY;
            cameras[i + 1].Z = 0;
            cameras[i + 1].YawRad = Math.Atan2(
                cameras[i + 1].Y - cameras[i].Y,
                cameras[i + 1].X - cameras[i].X);
            cameras[i + 1].Aligned = true;
            cameras[i].Aligned = true;
            cameras[i].MatchCount = matches.Count;
            cameras[i + 1].MatchCount = matches.Count;

            var relativeObs = new List<TieObservation>();
            int inliers = TriangulatePair(
                features[i]!, features[i + 1]!, matches,
                cameras[i], cameras[i + 1],
                ordered[i], ordered[i + 1],
                i, i + 1,
                sparse, relativeObs, out double meanRes);
            // Relative: keep camera chain even with few triangulated points (poses from disparity)
            matchedPairs++;
            residualSum += meanRes;
            residualCount++;
            cameras[i].ResidualPx = meanRes;
            cameras[i + 1].ResidualPx = meanRes;
            if (inliers < 4)
                rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[i + 1].FileName} (weak inliers={inliers})");
        }

        foreach (var cam in cameras.Where(c => c.Aligned))
        {
            sparse.Add(new DroneSparsePoint
            {
                X = cam.X, Y = cam.Y, Z = cam.Z + 0.2,
                R = 255, G = 90, B = 40, TrackLength = 1
            });
        }

        int aligned = cameras.Count(c => c.Aligned);
        double coverage = ordered.Count == 0 ? 0 : (double)aligned / ordered.Count;
        double meanResidual = residualCount > 0 ? residualSum / residualCount : 0;
        var cloud = ToSparseCloud(sparse, "drone-sparse-rel");
        string report = BuildReport(
            "Relative SfM (ORB-lite, bez GNSS)",
            ordered.Count, aligned, matchedPairs, rejectedPairs,
            sparse.Count, meanResidual, coverage, rejectedLabels,
            features.Count(f => f is not null));
        report += PhotogrammetryProductQa.AlignmentHonestyReport(
            new DroneAlignmentResult
            {
                Success = aligned >= 2,
                PhotoCount = ordered.Count,
                AlignedPhotoCount = aligned,
                CoverageRatio = coverage,
                MeanResidualPx = meanResidual,
                Cameras = cameras
            },
            cameraParamSource: "EXIF/preset (szachownica nadpisuje)",
            bundleAdjustmentRan: false);

        PointCloudProgress.Report(progress, "Wyrównanie relative gotowe.", 1.0, "align");
        await Task.CompletedTask;
        return new DroneAlignmentResult
        {
            Success = aligned >= 2 && sparse.Count > 0,
            Method = "Relative SfM",
            ReportText = report,
            PhotoCount = ordered.Count,
            AlignedPhotoCount = aligned,
            MatchedPairCount = matchedPairs,
            RejectedPairCount = rejectedPairs,
            SparsePointCount = sparse.Count,
            MeanResidualPx = meanResidual,
            CoverageRatio = coverage,
            Cameras = cameras,
            SparsePoints = sparse,
            SparseCloud = cloud,
            RejectedPairLabels = rejectedLabels
        };
    }

    /// <summary>
    /// Lekki refine: GNSS prior (twardy clamp) + plane disagreement → XY/yaw.
    /// priorW↑, maxΔXY, damping per-iter — nie odlatuje od GNSS.
    /// </summary>
    private static string RefineHybridPoses(
        List<DroneCameraPose> cameras,
        List<DronePhoto> photos,
        List<DroneSparsePoint> sparse,
        List<(double X, double Y, double Yaw)> prior,
        int iterations)
    {
        var alignedIdx = new List<int>();
        for (int i = 0; i < cameras.Count; i++)
            if (cameras[i].Aligned) alignedIdx.Add(i);
        if (alignedIdx.Count < 2 || sparse.Count < 8)
            return "Refine: pominięty (za mało kamer/sparse).";

        var photoById = photos
            .GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.First());

        // Snapshot GNSS Z before any edits (prior tuple is XY+yaw only)
        var priorZ = new double[cameras.Count];
        for (int i = 0; i < cameras.Count; i++)
            priorZ[i] = cameras[i].Z;

        const double priorW = 0.82;
        const double maxDeltaXyM = 2.5;
        const double stepDamp = 0.45;
        const double maxYawRad = 0.12;

        double meanShift = 0;
        int shiftN = 0;
        double pullBefore = 0, pullAfter = 0;
        int pullSamples = 0;

        for (int iter = 0; iter < iterations; iter++)
        {
            double iterDamp = stepDamp * (1.0 - 0.12 * iter);
            foreach (int i in alignedIdx)
            {
                var cam = cameras[i];
                int bestJ = -1;
                double bestD = double.PositiveInfinity;
                foreach (int j in alignedIdx)
                {
                    if (j == i) continue;
                    double d = (cameras[j].X - cam.X) * (cameras[j].X - cam.X)
                               + (cameras[j].Y - cam.Y) * (cameras[j].Y - cam.Y);
                    if (d < bestD) { bestD = d; bestJ = j; }
                }
                if (bestJ < 0) continue;
                if (!photoById.TryGetValue(cam.PhotoId, out var photo)) continue;

                double rad = Math.Max(12.0, Math.Sqrt(bestD) * 1.5);
                double rad2 = rad * rad;
                double pullX = 0, pullY = 0;
                int pullN = 0;
                double sinAcc = 0, cosAcc = 0;
                int yawN = 0;
                var nearZ = new List<double>(32);

                foreach (var p in sparse)
                {
                    double dx = p.X - cam.X, dy = p.Y - cam.Y;
                    if (dx * dx + dy * dy > rad2) continue;
                    nearZ.Add(p.Z);
                    if (!DroneGcpBundle.ProjectToImage(cam, photo, p.X, p.Y, p.Z, out double u, out double v))
                        continue;
                    if (u < 0 || v < 0 || u >= photo.WidthPx || v >= photo.HeightPx) continue;

                    DroneGcpBundle.BuildRay(cam, photo, u, v,
                        out _, out _, out _, out double rdx, out double rdy, out double rdz);
                    if (Math.Abs(rdz) < 1e-9) continue;
                    double t = (p.Z - cam.Z) / rdz;
                    if (t < 0.05) continue;
                    double gx = cam.X + t * rdx;
                    double gy = cam.Y + t * rdy;
                    pullX += p.X - gx;
                    pullY += p.Y - gy;
                    pullN++;
                    double bearing = Math.Atan2(dy, dx);
                    sinAcc += Math.Sin(bearing);
                    cosAcc += Math.Cos(bearing);
                    yawN++;
                }

                var (px, py, pyaw) = prior[i];
                double fx = cam.X, fy = cam.Y;
                if (pullN >= 3)
                {
                    double meanPull = Math.Sqrt(
                        (pullX / pullN) * (pullX / pullN) + (pullY / pullN) * (pullY / pullN));
                    if (iter == 0) { pullBefore += meanPull; pullSamples++; }
                    fx = cam.X + iterDamp * (pullX / pullN);
                    fy = cam.Y + iterDamp * (pullY / pullN);
                    if (iter == iterations - 1)
                        pullAfter += meanPull * (1.0 - iterDamp * 0.5);
                }
                // Always blend toward GNSS prior + hard clamp (even without feature pulls)
                double nx = priorW * px + (1 - priorW) * fx;
                double ny = priorW * py + (1 - priorW) * fy;
                double ddx = nx - px, ddy = ny - py;
                double dist = Math.Sqrt(ddx * ddx + ddy * ddy);
                if (dist > maxDeltaXyM && dist > 1e-9)
                {
                    nx = px + ddx * (maxDeltaXyM / dist);
                    ny = py + ddy * (maxDeltaXyM / dist);
                }
                meanShift += Math.Sqrt((nx - cam.X) * (nx - cam.X) + (ny - cam.Y) * (ny - cam.Y));
                shiftN++;
                cam.X = nx;
                cam.Y = ny;

                // Soft Z: stay near GNSS prior; mild nudge from median ground + AGL
                if (nearZ.Count >= 5)
                {
                    nearZ.Sort();
                    double medGround = nearZ[nearZ.Count / 2];
                    double agl = Math.Clamp(priorZ[i] - medGround, 10, 250);
                    double zFeat = medGround + agl;
                    double nz = 0.88 * priorZ[i] + 0.12 * zFeat;
                    cam.Z = Math.Clamp(nz, priorZ[i] - 3.0, priorZ[i] + 3.0);
                }

                double pathYaw = Math.Atan2(cameras[bestJ].Y - cam.Y, cameras[bestJ].X - cam.X);
                double featYaw = yawN >= 3 ? Math.Atan2(sinAcc, cosAcc) : pathYaw;
                double blended = priorW * pyaw + 0.12 * pathYaw + 0.06 * featYaw;
                double dYaw = blended - pyaw;
                while (dYaw > Math.PI) dYaw -= 2 * Math.PI;
                while (dYaw < -Math.PI) dYaw += 2 * Math.PI;
                cam.YawRad = pyaw + Math.Clamp(dYaw, -maxYawRad, maxYawRad);

                // Soft pitch toward nadir (−π/2) — keep small; aerial surveys are near-nadir
                const double nadir = -Math.PI / 2;
                double dPitch = cam.PitchRad - nadir;
                cam.PitchRad = nadir + Math.Clamp(dPitch * 0.85, -0.08, 0.08);
            }
        }

        double avg = shiftN > 0 ? meanShift / shiftN : 0;
        double pb = pullSamples > 0 ? pullBefore / pullSamples : 0;
        double pa = pullSamples > 0 ? pullAfter / pullSamples : 0;
        return $"Refine: {iterations} iter · |ΔXY|̄={avg:F3} m · priorW={priorW:F2} · " +
               $"clamp={maxDeltaXyM:F1} m · Z±3 m · pitch→nadir · pull {pb:F3}→{pa:F3} m · kamery={alignedIdx.Count}";
    }

    /// <summary>
    /// Smoke/helper: apply refine to already-posed cameras (mutates list).
    /// Optional <paramref name="gnssPrior"/> = true GNSS; when null, snapshots current pose.
    /// </summary>
    public static string RefinePosesForSmoke(
        List<DroneCameraPose> cameras,
        List<DronePhoto> photos,
        List<DroneSparsePoint> sparse,
        int iterations = 4,
        IReadOnlyList<(double X, double Y, double Yaw)>? gnssPrior = null)
    {
        var prior = gnssPrior?.ToList()
                    ?? cameras.Select(c => (c.X, c.Y, c.YawRad)).ToList();
        return RefineHybridPoses(cameras, photos, sparse, prior, iterations);
    }

    /// <summary>
    /// Pary: sekwencyjne ±1…maxSequential + sąsiedzi GNSS (cross-strip), bez duplikatów.
    /// </summary>
    private static List<(int I, int J)> BuildHybridPairIndices(
        List<DroneCameraPose> cameras, int maxSequential, int maxSpatialNeighbors)
    {
        var set = new HashSet<(int, int)>();
        int n = cameras.Count;
        for (int i = 0; i < n; i++)
        {
            if (!cameras[i].Aligned) continue;
            for (int d = 1; d <= maxSequential; d++)
            {
                int j = i + d;
                if (j < n && cameras[j].Aligned)
                    set.Add((i, j));
            }
        }

        // Spatial k-NN in XY (cross-strip / loop edges)
        for (int i = 0; i < n; i++)
        {
            if (!cameras[i].Aligned) continue;
            var neigh = new List<(int J, double D2)>();
            for (int j = 0; j < n; j++)
            {
                if (j == i || !cameras[j].Aligned) continue;
                double dx = cameras[i].X - cameras[j].X;
                double dy = cameras[i].Y - cameras[j].Y;
                neigh.Add((j, dx * dx + dy * dy));
            }
            neigh.Sort((a, b) => a.D2.CompareTo(b.D2));
            int taken = 0;
            foreach (var (j, _) in neigh)
            {
                if (taken >= maxSpatialNeighbors) break;
                int a = Math.Min(i, j), b = Math.Max(i, j);
                if (set.Add((a, b))) taken++;
                else taken++; // already sequential — still counts as neighbor slot
            }
        }

        return set.OrderBy(p => p.Item1).ThenBy(p => p.Item2).ToList();
    }

    private readonly record struct TieObservation(
        int CamA, int CamB, int PointIndex,
        float Ua, float Va, float Ub, float Vb);

    private static void DropLastPairPoints(
        List<DroneSparsePoint> sparse, List<TieObservation> observations, int inliers)
    {
        if (inliers <= 0) return;
        if (sparse.Count >= inliers)
            sparse.RemoveRange(sparse.Count - inliers, inliers);
        if (observations.Count >= inliers)
            observations.RemoveRange(observations.Count - inliers, inliers);
    }

    private static int TriangulatePair(
        OrbLiteFeatures.FeatureSet fa, OrbLiteFeatures.FeatureSet fb,
        List<(int I, int J, int Dist)> matches,
        DroneCameraPose ca, DroneCameraPose cb,
        DronePhoto pa, DronePhoto pb,
        int camA, int camB,
        List<DroneSparsePoint> sparse,
        List<TieObservation> observations,
        out double meanResidualPx)
    {
        meanResidualPx = 0;
        if (matches.Count == 0) return 0;

        // Map full-res optics onto feature image size (avoid WidthPx=0 blow-ups)
        int fullWA = Math.Max(pa.WidthPx, fa.Width);
        int fullHA = Math.Max(pa.HeightPx, fa.Height);
        int fullWB = Math.Max(pb.WidthPx, fb.Width);
        int fullHB = Math.Max(pb.HeightPx, fb.Height);
        double scaleA = fa.Width / (double)fullWA;
        double scaleB = fb.Width / (double)fullWB;
        var photoA = ScalePhotoOptics(pa, scaleA, fa.Width, Math.Max(1, (int)Math.Round(fullHA * scaleA)));
        var photoB = ScalePhotoOptics(pb, scaleB, fb.Width, Math.Max(1, (int)Math.Round(fullHB * scaleB)));
        double toFullA = fullWA / (double)Math.Max(1, fa.Width);
        double toFullB = fullWB / (double)Math.Max(1, fb.Width);

        double midCamZ = 0.5 * (ca.Z + cb.Z);
        double agl = EstimateAgl(pa, pb, ca, cb);
        double groundZ = midCamZ - agl;
        double minZ = midCamZ - Math.Max(agl * 2.4, agl + 25);
        double maxZ = midCamZ - Math.Max(4.0, agl * 0.25);

        int kept = 0;
        double resSum = 0;
        var rng = new Random(ca.FileName.GetHashCode() ^ cb.FileName.GetHashCode());

        foreach (var (i, j, _) in matches)
        {
            var ka = fa.Points[i];
            var kb = fb.Points[j];

            DroneGcpBundle.BuildRay(ca, photoA, ka.X, ka.Y,
                out double ax, out double ay, out double az, out double adx, out double ady, out double adz);
            DroneGcpBundle.BuildRay(cb, photoB, kb.X, kb.Y,
                out double bx, out double by, out double bz, out double bdx, out double bdy, out double bdz);

            if (!TryIntersectRays(ax, ay, az, adx, ady, adz, bx, by, bz, bdx, bdy, bdz,
                    out double px, out double py, out double pz))
                continue;

            if (pz > maxZ || pz < minZ) continue;

            if (!DroneGcpBundle.ProjectToImage(ca, photoA, px, py, pz, out double ua, out double va))
                continue;
            if (!DroneGcpBundle.ProjectToImage(cb, photoB, px, py, pz, out double ub, out double vb))
                continue;
            double raPx = Math.Sqrt((ua - ka.X) * (ua - ka.X) + (va - ka.Y) * (va - ka.Y)) * toFullA;
            double rbPx = Math.Sqrt((ub - kb.X) * (ub - kb.X) + (vb - kb.Y) * (vb - kb.Y)) * toFullB;
            double reprojFeat = 0.5 * (
                Math.Sqrt((ua - ka.X) * (ua - ka.X) + (va - ka.Y) * (va - ka.Y)) +
                Math.Sqrt((ub - kb.X) * (ub - kb.X) + (vb - kb.Y) * (vb - kb.Y)));
            double reprojPx = 0.5 * (raPx + rbPx);
            if (reprojFeat > 8.0) continue;

            kept++;
            resSum += reprojPx;
            int pointIndex = sparse.Count;
            sparse.Add(new DroneSparsePoint
            {
                X = px, Y = py, Z = pz,
                R = (byte)(100 + rng.Next(100)),
                G = (byte)(120 + rng.Next(80)),
                B = (byte)(160 + rng.Next(70)),
                TrackLength = 2
            });
            observations.Add(new TieObservation(
                camA, camB, pointIndex,
                (float)(ka.X * toFullA), (float)(ka.Y * toFullA),
                (float)(kb.X * toFullB), (float)(kb.Y * toFullB)));
        }

        _ = groundZ;
        meanResidualPx = kept > 0 ? resSum / kept : 0;
        return kept;
    }

    private static DronePhoto ScalePhotoOptics(DronePhoto src, double scale, int widthPx, int heightPx)
    {
        return new DronePhoto
        {
            Id = src.Id,
            FileName = src.FileName,
            WidthPx = Math.Max(1, widthPx),
            HeightPx = Math.Max(1, heightPx),
            FocalLengthMm = src.FocalLengthMm,
            FocalLength35mm = src.FocalLength35mm,
            SensorWidthMm = src.SensorWidthMm,
            SensorHeightMm = src.SensorHeightMm,
            PrincipalPointXPx = src.PrincipalPointXPx is double cx ? cx * scale : widthPx * 0.5,
            PrincipalPointYPx = src.PrincipalPointYPx is double cy ? cy * scale : heightPx * 0.5,
            DistortionModel = src.DistortionModel,
            DistortionK1 = src.DistortionK1,
            DistortionK2 = src.DistortionK2,
            DistortionK3 = src.DistortionK3,
            DistortionP1 = src.DistortionP1,
            DistortionP2 = src.DistortionP2,
            AltitudeM = src.AltitudeM
        };
    }

    private static bool TryRayPlane(
        double ox, double oy, double oz, double dx, double dy, double dz, double planeZ,
        out double px, out double py)
    {
        px = py = 0;
        if (Math.Abs(dz) < 1e-9) return false;
        double t = (planeZ - oz) / dz;
        if (t < 0.05) return false;
        px = ox + t * dx;
        py = oy + t * dy;
        return double.IsFinite(px) && double.IsFinite(py);
    }

    private static (double dx, double dy, double dz) NadirRay(double yaw, double xNorm, double yNorm)
    {
        // Camera looks −U; x → right (E' after yaw), y → forward (N' after yaw)
        double cos = Math.Cos(yaw), sin = Math.Sin(yaw);
        double rx = xNorm;
        double ry = -yNorm; // image y down → −forward
        double rz = -1.0;
        double len = Math.Sqrt(rx * rx + ry * ry + rz * rz);
        rx /= len; ry /= len; rz /= len;
        // Rotate by yaw around U
        double dx = rx * cos - ry * sin;
        double dy = rx * sin + ry * cos;
        return (dx, dy, rz);
    }

    private static bool TryIntersectRays(
        double ax, double ay, double az, double adx, double ady, double adz,
        double bx, double by, double bz, double bdx, double bdy, double bdz,
        out double px, out double py, out double pz)
    {
        // Closest point between skew lines
        px = py = pz = 0;
        double cx = ax - bx, cy = ay - by, cz = az - bz;
        double aa = adx * adx + ady * ady + adz * adz;
        double bb = bdx * bdx + bdy * bdy + bdz * bdz;
        double ab = adx * bdx + ady * bdy + adz * bdz;
        double ac = adx * cx + ady * cy + adz * cz;
        double bc = bdx * cx + bdy * cy + bdz * cz;
        double denom = aa * bb - ab * ab;
        if (Math.Abs(denom) < 1e-12) return false;
        double t = (ab * bc - bb * ac) / denom;
        double s = (aa * bc - ab * ac) / denom;
        if (t < 0.05 || s < 0.05) return false;
        double pax = ax + t * adx, pay = ay + t * ady, paz = az + t * adz;
        double pbx = bx + s * bdx, pby = by + s * bdy, pbz = bz + s * bdz;
        px = 0.5 * (pax + pbx);
        py = 0.5 * (pay + pby);
        pz = 0.5 * (paz + pbz);
        return double.IsFinite(px) && double.IsFinite(py) && double.IsFinite(pz);
    }

    private static void SeedSparseFromGnssFootprints(
        List<DroneCameraPose> cameras, List<DronePhoto> photos, List<DroneSparsePoint> sparse)
    {
        var rng = new Random(3);
        foreach (var cam in cameras.Where(c => c.Aligned))
        {
            for (int k = 0; k < 40; k++)
            {
                double ang = rng.NextDouble() * Math.PI * 2;
                double rad = 5 + rng.NextDouble() * 18;
                sparse.Add(new DroneSparsePoint
                {
                    X = cam.X + Math.Cos(ang) * rad,
                    Y = cam.Y + Math.Sin(ang) * rad,
                    Z = cam.Z - (15 + rng.NextDouble() * 25),
                    R = (byte)(90 + rng.Next(100)),
                    G = (byte)(110 + rng.Next(90)),
                    B = (byte)(140 + rng.Next(80)),
                    TrackLength = 2
                });
            }
        }
    }

    public static PointCloudBuffer ToSparseCloud(IReadOnlyList<DroneSparsePoint> points, string name)
    {
        var cloud = new PointCloudBuffer
        {
            Name = name,
            ScannerKind = ScannerKind.Als // aerial-like
        };
        foreach (var p in points)
            cloud.AddWorldPoint(p.X, p.Y, p.Z, intensity: Math.Min(1f, p.TrackLength / 8f), r: p.R, g: p.G, b: p.B);
        return cloud;
    }

    private static string BuildReport(
        string method, int photos, int aligned, int pairs, int rejected,
        int sparse, double meanRes, double coverage, List<string> rejectedLabels, int decoded)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Raport wyrównania zdjęć (GeoAPP Drony) ===");
        sb.AppendLine($"Metoda: {method}");
        sb.AppendLine($"Zdjęcia: {photos} · wyrównane: {aligned} · zdekodowane: {decoded}");
        sb.AppendLine($"Pary sparowane: {pairs} · odrzucone: {rejected}");
        sb.AppendLine($"Sparse: {sparse} pkt · residual średni: {meanRes:F2} px");
        sb.AppendLine($"Pokrycie kamer: {coverage:P0}");
        if (rejectedLabels.Count > 0)
        {
            sb.AppendLine("Odrzucone pary:");
            foreach (var label in rejectedLabels.Take(20))
                sb.AppendLine("  · " + label);
            if (rejectedLabels.Count > 20)
                sb.AppendLine($"  … +{rejectedLabels.Count - 20} więcej");
        }
        return sb.ToString();
    }

    /// <summary>Flag cameras with few tie matches after Hybrid (diagnostic, does not drop).</summary>
    private static string DescribeWeakCameras(IReadOnlyList<DroneCameraPose> cameras, int minMatches = 3)
    {
        var weak = cameras.Where(c => c.Aligned && c.MatchCount < minMatches)
            .OrderBy(c => c.MatchCount)
            .ThenBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (weak.Count == 0)
            return $"Weak cameras: 0 (MatchCount≥{minMatches})";
        var sample = string.Join(", ", weak.Take(6).Select(c => $"{c.FileName}({c.MatchCount})"));
        string more = weak.Count > 6 ? $" …+{weak.Count - 6}" : "";
        return $"Weak cameras: {weak.Count}/{cameras.Count(c => c.Aligned)} MatchCount<{minMatches} · {sample}{more}";
    }

    private static DroneAlignmentResult Fail(string msg) => new()
    {
        Success = false,
        Method = "—",
        ReportText = msg,
        PhotoCount = 0
    };

    /// <summary>DJI heading: 0 = north, clockwise. ENU yaw: 0 = east, CCW.</summary>
    internal static double HeadingDegToEnuYawRad(double headingDeg)
        => Math.PI / 2.0 - headingDeg * Math.PI / 180.0;

    /// <summary>
    /// Gimbal yaw can be a few degrees off, and some strips store the image 180° from that yaw.
    /// Search a shared pair offset that lets the matched rays triangulate, then apply it.
    /// </summary>
    private static string CorrectHybridCameraYaw(
        OrbLiteFeatures.FeatureSet?[] features,
        ImageGrayDecoder.GrayImage?[] grays,
        List<DroneCameraPose> cameras,
        List<DronePhoto> ordered)
    {
        int n = ordered.Count;
        var pairOff = new double[n];
        var pairScore = new int[n];
        Array.Fill(pairScore, -1);
        int correctedPairs = 0;
        for (int i = 0; i + 1 < n; i++)
        {
            if (features[i] is null || features[i + 1] is null) continue;
            if (!cameras[i].Aligned || !cameras[i + 1].Aligned) continue;
            double dyaw = Math.Abs(cameras[i].YawRad - cameras[i + 1].YawRad);
            while (dyaw > Math.PI) dyaw = Math.Abs(dyaw - 2 * Math.PI);
            if (dyaw > 0.70) continue;
            var raw = MatchPairGuided(features[i]!, features[i + 1]!, cameras[i], cameras[i + 1], ordered[i], ordered[i + 1]);
            raw = FilterMatchesByNccAndFlow(raw, features[i]!, features[i + 1]!, grays[i], grays[i + 1], cameras[i], cameras[i + 1]);
            var ransac = OrbLiteFeatures.FilterHomographyRansac(
                features[i]!, features[i + 1]!, raw, iterations: 96, threshPx: 4.0, minInliers: 6);
            var matches = ransac.Count >= 8 ? ransac : raw;
            if (matches.Count < 8) continue;

            int bestN = -1;
            double bestOff = 0;
            double bestRes = double.PositiveInfinity;
            foreach (double baseOff in new[] { 0.0, Math.PI })
            {
                for (int deg = -15; deg <= 15; deg++)
                {
                    double off = baseOff + deg * Math.PI / 180.0;
                    int nin = CountPairInliers(
                        features[i]!, features[i + 1]!, matches,
                        cameras[i], cameras[i + 1], ordered[i], ordered[i + 1],
                        off, out double meanRes);
                    if (nin > bestN || (nin == bestN && meanRes < bestRes))
                    {
                        bestN = nin;
                        bestOff = off;
                        bestRes = meanRes;
                    }
                }
            }
            if (bestN < 8) continue;
            pairOff[i] = bestOff;
            pairScore[i] = bestN;
            if (Math.Abs(bestOff) > 0.5 * Math.PI / 180.0) correctedPairs++;
        }

        var camOff = new double[n];
        var camScore = new int[n];
        Array.Fill(camScore, -1);
        for (int i = 0; i + 1 < n; i++)
        {
            if (pairScore[i] < 0) continue;
            if (pairScore[i] > camScore[i]) { camScore[i] = pairScore[i]; camOff[i] = pairOff[i]; }
            if (pairScore[i] > camScore[i + 1]) { camScore[i + 1] = pairScore[i]; camOff[i + 1] = pairOff[i]; }
        }
        int correctedCams = 0;
        for (int i = 0; i < n; i++)
        {
            if (camScore[i] >= 0 && Math.Abs(camOff[i]) >= 1e-9)
            {
                cameras[i].YawRad += camOff[i];
                correctedCams++;
            }
            cameras[i].YawRad = WrapPi(cameras[i].YawRad);
        }

        // A strip-end camera can miss the pair vote. Re-check neighbours and flip yaw when that restores triangulation.
        for (int i = 0; i + 1 < n; i++)
        {
            if (features[i] is null || features[i + 1] is null) continue;
            if (!cameras[i].Aligned || !cameras[i + 1].Aligned) continue;
            double dyaw = Math.Abs(cameras[i].YawRad - cameras[i + 1].YawRad);
            while (dyaw > Math.PI) dyaw = Math.Abs(dyaw - 2 * Math.PI);
            if (dyaw > 0.70) continue;
            var raw = MatchPairGuided(features[i]!, features[i + 1]!, cameras[i], cameras[i + 1], ordered[i], ordered[i + 1]);
            raw = FilterMatchesByNccAndFlow(raw, features[i]!, features[i + 1]!, grays[i], grays[i + 1], cameras[i], cameras[i + 1]);
            var ransac = OrbLiteFeatures.FilterHomographyRansac(
                features[i]!, features[i + 1]!, raw, iterations: 96, threshPx: 4.0, minInliers: 6);
            var matches = ransac.Count >= 8 ? ransac : raw;
            if (matches.Count < 8) continue;
            int now = CountPairInliers(
                features[i]!, features[i + 1]!, matches,
                cameras[i], cameras[i + 1], ordered[i], ordered[i + 1],
                0, out _);
            if (now >= 8) continue;
            int bestN = now;
            double bestOff = 0;
            foreach (double baseOff in new[] { 0.0, Math.PI })
            {
                for (int deg = -15; deg <= 15; deg++)
                {
                    double off = baseOff + deg * Math.PI / 180.0;
                    int nin = CountPairInliers(
                        features[i]!, features[i + 1]!, matches,
                        cameras[i], cameras[i + 1], ordered[i], ordered[i + 1],
                        off, out _);
                    if (nin > bestN) { bestN = nin; bestOff = off; }
                }
            }
            double yawI = cameras[i].YawRad;
            double yawJ = cameras[i + 1].YawRad;
            int bestMode = 0;
            foreach (double baseOff in new[] { 0.0, Math.PI })
            {
                for (int deg = -15; deg <= 15; deg++)
                {
                    double off = baseOff + deg * Math.PI / 180.0;
                    if (Math.Abs(off) < 1e-9) continue;
                    for (int mode = 1; mode <= 3; mode++)
                    {
                        cameras[i].YawRad = mode == 2 ? yawI : WrapPi(yawI + off);
                        cameras[i + 1].YawRad = mode == 1 ? yawJ : WrapPi(yawJ + off);
                        int nin = CountPairInliers(
                            features[i]!, features[i + 1]!, matches,
                            cameras[i], cameras[i + 1], ordered[i], ordered[i + 1],
                            0, out _);
                        if (nin > bestN) { bestN = nin; bestOff = off; bestMode = mode; }
                    }
                }
            }
            cameras[i].YawRad = yawI;
            cameras[i + 1].YawRad = yawJ;
            if (bestN < 8 || bestMode == 0) continue;
            if (bestMode != 2) cameras[i].YawRad = WrapPi(yawI + bestOff);
            if (bestMode != 1) cameras[i + 1].YawRad = WrapPi(yawJ + bestOff);
            correctedCams++;
        }
        return $"Yaw: skorygowano {correctedCams}/{n} kamer z {correctedPairs} par (siatka ±15° oraz 180°).";
    }

    private static double WrapPi(double yaw)
    {
        while (yaw > Math.PI) yaw -= 2 * Math.PI;
        while (yaw < -Math.PI) yaw += 2 * Math.PI;
        return yaw;
    }

    private static int CountPairInliers(
        OrbLiteFeatures.FeatureSet fa, OrbLiteFeatures.FeatureSet fb,
        List<(int I, int J, int Dist)> matches,
        DroneCameraPose ca, DroneCameraPose cb,
        DronePhoto pa, DronePhoto pb,
        double yawOff,
        out double meanResidualPx)
    {
        meanResidualPx = 0;
        int fullWA = Math.Max(pa.WidthPx, fa.Width);
        int fullHA = Math.Max(pa.HeightPx, fa.Height);
        int fullWB = Math.Max(pb.WidthPx, fb.Width);
        int fullHB = Math.Max(pb.HeightPx, fb.Height);
        double scaleA = fa.Width / (double)fullWA;
        double scaleB = fb.Width / (double)fullWB;
        var photoA = ScalePhotoOptics(pa, scaleA, fa.Width, Math.Max(1, (int)Math.Round(fullHA * scaleA)));
        var photoB = ScalePhotoOptics(pb, scaleB, fb.Width, Math.Max(1, (int)Math.Round(fullHB * scaleB)));
        var camA = new DroneCameraPose { X = ca.X, Y = ca.Y, Z = ca.Z, YawRad = ca.YawRad + yawOff, PitchRad = ca.PitchRad, Aligned = true };
        var camB = new DroneCameraPose { X = cb.X, Y = cb.Y, Z = cb.Z, YawRad = cb.YawRad + yawOff, PitchRad = cb.PitchRad, Aligned = true };
        double midCamZ = 0.5 * (ca.Z + cb.Z);
        double agl = EstimateAgl(pa, pb, ca, cb);
        double minZ = midCamZ - Math.Max(agl * 2.4, agl + 25);
        double maxZ = midCamZ - Math.Max(4.0, agl * 0.25);
        int kept = 0;
        double resSum = 0;
        foreach (var (i, j, _) in matches)
        {
            var ka = fa.Points[i];
            var kb = fb.Points[j];
            DroneGcpBundle.BuildRay(camA, photoA, ka.X, ka.Y,
                out double ax, out double ay, out double az, out double adx, out double ady, out double adz);
            DroneGcpBundle.BuildRay(camB, photoB, kb.X, kb.Y,
                out double bx, out double by, out double bz, out double bdx, out double bdy, out double bdz);
            if (!TryIntersectRays(ax, ay, az, adx, ady, adz, bx, by, bz, bdx, bdy, bdz,
                    out double px, out double py, out double pz))
                continue;
            if (pz > maxZ || pz < minZ) continue;
            if (!DroneGcpBundle.ProjectToImage(camA, photoA, px, py, pz, out double ua, out double va))
                continue;
            if (!DroneGcpBundle.ProjectToImage(camB, photoB, px, py, pz, out double ub, out double vb))
                continue;
            double reprojFeat = 0.5 * (
                Math.Sqrt((ua - ka.X) * (ua - ka.X) + (va - ka.Y) * (va - ka.Y)) +
                Math.Sqrt((ub - kb.X) * (ub - kb.X) + (vb - kb.Y) * (vb - kb.Y)));
            if (reprojFeat > 8.0) continue;
            kept++;
            resSum += reprojFeat;
        }
        meanResidualPx = kept > 0 ? resSum / kept : 0;
        return kept;
    }

    private static List<(int I, int J, int Dist)> MatchPairGuided(
        OrbLiteFeatures.FeatureSet fa, OrbLiteFeatures.FeatureSet fb,
        DroneCameraPose ca, DroneCameraPose cb,
        DronePhoto pa, DronePhoto pb)
    {
        int fullWA = Math.Max(pa.WidthPx, fa.Width);
        int fullHA = Math.Max(pa.HeightPx, fa.Height);
        int fullWB = Math.Max(pb.WidthPx, fb.Width);
        int fullHB = Math.Max(pb.HeightPx, fb.Height);
        double scaleA = fa.Width / (double)fullWA;
        double scaleB = fb.Width / (double)fullWB;
        var photoA = ScalePhotoOptics(pa, scaleA, fa.Width, Math.Max(1, (int)Math.Round(fullHA * scaleA)));
        var photoB = ScalePhotoOptics(pb, scaleB, fb.Width, Math.Max(1, (int)Math.Round(fullHB * scaleB)));
        double agl = EstimateAgl(pa, pb, ca, cb);
        double groundZ = 0.5 * (ca.Z + cb.Z) - agl;
        float radius = Math.Max(28f, 0.08f * Math.Max(fa.Width, fa.Height));

        var guided = OrbLiteFeatures.MatchGuided(fa, fb, i =>
        {
            var kp = fa.Points[i];
            DroneGcpBundle.BuildRay(ca, photoA, kp.X, kp.Y,
                out double ox, out double oy, out double oz, out double dx, out double dy, out double dz);
            if (!TryRayPlane(ox, oy, oz, dx, dy, dz, groundZ, out double gx, out double gy))
                return null;
            if (!DroneGcpBundle.ProjectToImage(cb, photoB, gx, gy, groundZ, out double u, out double v))
                return null;
            return ((float)u, (float)v);
        }, radius, maxDist: 84, ratio: 0.92);

        var ung = OrbLiteFeatures.Match(fa, fb, maxDist: 72, ratio: 0.88);
        var guidedR = guided.Count >= 6
            ? OrbLiteFeatures.FilterHomographyRansac(fa, fb, guided, iterations: 64, threshPx: 4.0, minInliers: 6)
            : guided;
        var ungR = ung.Count >= 6
            ? OrbLiteFeatures.FilterHomographyRansac(fa, fb, ung, iterations: 64, threshPx: 4.0, minInliers: 6)
            : ung;
        if (ungR.Count > guidedR.Count) return ung;
        if (guidedR.Count >= 6) return guided;
        if (ung.Count > guided.Count) return ung;
        return guided.Count > 0 ? guided : ung;
    }

    private static double EstimateAgl(DronePhoto pa, DronePhoto pb, DroneCameraPose ca, DroneCameraPose cb)
    {
        var vals = new List<double>(2);
        if (pa.RelativeAltitudeM is double ra && ra > 5 && ra < 400) vals.Add(ra);
        if (pb.RelativeAltitudeM is double rb && rb > 5 && rb < 400) vals.Add(rb);
        if (vals.Count > 0) return vals.Average();
        double baseline = Math.Sqrt((ca.X - cb.X) * (ca.X - cb.X) + (ca.Y - cb.Y) * (ca.Y - cb.Y));
        return Math.Clamp(Math.Max(15.0, baseline * 2.5), 15.0, 250.0);
    }

    private static async Task<(OrbLiteFeatures.FeatureSet Features, ImageGrayDecoder.GrayImage Gray)> ExtractNorthUpFeaturesAsync(
        DronePhoto photo, CancellationToken ct)
    {
        var gray = await ImageGrayDecoder.LoadDownscaledAsync(photo.FilePath, 1280, ct)
            .ConfigureAwait(false);
        ImageGrayDecoder.GrayImage work = gray;
        double yaw = photo.GimbalYawDeg ?? photo.FlightYawDeg ?? double.NaN;
        bool rotated = double.IsFinite(yaw);
        if (rotated)
            work = ImageGrayDecoder.RotateClockwise(gray, yaw);

        var extracted = OrbLiteFeatures.Extract(work, maxFeatures: 2000, oriented: true);
        if (!rotated)
            return (extracted, gray);

        var mapped = new OrbLiteFeatures.Keypoint[extracted.Points.Length];
        for (int i = 0; i < extracted.Points.Length; i++)
        {
            ImageGrayDecoder.MapRotatedToOriginal(
                gray, work, yaw, extracted.Points[i].X, extracted.Points[i].Y,
                out float ox, out float oy);
            mapped[i] = new OrbLiteFeatures.Keypoint(ox, oy, extracted.Points[i].Score);
        }

        var features = new OrbLiteFeatures.FeatureSet
        {
            Points = mapped,
            Descriptors = extracted.Descriptors,
            DescriptorWords = extracted.DescriptorWords,
            Width = gray.Width,
            Height = gray.Height,
            ScaleToFull = gray.Scale <= 1e-9 ? 1.0 : 1.0 / gray.Scale,
            Angles = extracted.Angles
        };
        return (features, gray);
    }

    private static List<(int I, int J, int Dist)> FilterMatchesByNccAndFlow(
        List<(int I, int J, int Dist)> matches,
        OrbLiteFeatures.FeatureSet fa, OrbLiteFeatures.FeatureSet fb,
        ImageGrayDecoder.GrayImage? ga, ImageGrayDecoder.GrayImage? gb,
        DroneCameraPose ca, DroneCameraPose cb)
    {
        if (matches.Count == 0) return matches;
        double dyaw = Math.Abs(ca.YawRad - cb.YawRad);
        while (dyaw > Math.PI) dyaw = Math.Abs(dyaw - 2 * Math.PI);
        bool similarYaw = dyaw < 0.45;

        var kept = new List<(int I, int J, int Dist)>(matches.Count);
        foreach (var m in matches)
        {
            if (similarYaw && ga is not null && gb is not null)
            {
                double ncc = PatchNcc(ga, fa.Points[m.I].X, fa.Points[m.I].Y, gb, fb.Points[m.J].X, fb.Points[m.J].Y, 8);
                // Beach texture is weak; keep the match when NCC is inconclusive rather than dropping the pair.
                if (ncc >= 0 && ncc < 0.25) continue;
            }
            kept.Add(m);
        }
        if (kept.Count < 6) return kept;
        if (!similarYaw) return kept;

        var dx = kept.Select(m => (double)(fb.Points[m.J].X - fa.Points[m.I].X)).OrderBy(v => v).ToList();
        var dy = kept.Select(m => (double)(fb.Points[m.J].Y - fa.Points[m.I].Y)).OrderBy(v => v).ToList();
        double mdx = dx[dx.Count / 2], mdy = dy[dy.Count / 2];
        var flow = kept.Where(m =>
        {
            double ddx = (fb.Points[m.J].X - fa.Points[m.I].X) - mdx;
            double ddy = (fb.Points[m.J].Y - fa.Points[m.I].Y) - mdy;
            return ddx * ddx + ddy * ddy <= 28 * 28;
        }).ToList();
        return flow.Count >= 6 ? flow : kept;
    }

    private static double PatchNcc(
        ImageGrayDecoder.GrayImage a, float ax, float ay,
        ImageGrayDecoder.GrayImage b, float bx, float by,
        int rad)
    {
        int acx = (int)Math.Round(ax), acy = (int)Math.Round(ay);
        int bcx = (int)Math.Round(bx), bcy = (int)Math.Round(by);
        double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
        int n = 0;
        for (int dy = -rad; dy <= rad; dy++)
        for (int dx = -rad; dx <= rad; dx++)
        {
            int xa = acx + dx, ya = acy + dy, xb = bcx + dx, yb = bcy + dy;
            if ((uint)xa >= (uint)a.Width || (uint)ya >= (uint)a.Height) return -1;
            if ((uint)xb >= (uint)b.Width || (uint)yb >= (uint)b.Height) return -1;
            double va = a.Pixels[ya * a.Width + xa];
            double vb = b.Pixels[yb * b.Width + xb];
            sa += va; sb += vb; saa += va * va; sbb += vb * vb; sab += va * vb;
            n++;
        }
        if (n < 8) return -1;
        double ma = sa / n, mb = sb / n;
        double va2 = saa / n - ma * ma, vb2 = sbb / n - mb * mb;
        if (va2 < 4 || vb2 < 4) return -1;
        return (sab / n - ma * mb) / Math.Sqrt(va2 * vb2);
    }

    /// <summary>
    /// Refine XY from photo observations. GNSS is a soft prior so cameras can leave it
    /// when reprojection residuals support a shift. Note keeps Refine:/clamp= for smoke.
    /// </summary>
    private static string RefineHybridPosesFromObservations(
        List<DroneCameraPose> cameras,
        List<DronePhoto> photos,
        List<DroneSparsePoint> sparse,
        List<TieObservation> observations,
        List<(double X, double Y, double Yaw)> prior,
        int iterations)
    {
        var alignedIdx = new List<int>();
        for (int i = 0; i < cameras.Count; i++)
            if (cameras[i].Aligned) alignedIdx.Add(i);
        if (alignedIdx.Count < 2 || observations.Count < 8)
            return "Refine: pominięty (za mało kamer/obserwacji). clamp=0.0 m";

        var photoById = photos.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        const double priorW = 0.28;
        const double maxDeltaXyM = 12.0;
        const double stepDamp = 0.45;
        const double maxYawRad = 0.35;

        double meanShift = 0;
        int shiftN = 0;
        double pullBefore = 0, pullAfter = 0;
        int pullSamples = 0;
        var priorZ = cameras.Select(c => c.Z).ToArray();

        var obsByCam = new List<int>[cameras.Count];
        for (int i = 0; i < cameras.Count; i++)
            obsByCam[i] = new List<int>();
        for (int k = 0; k < observations.Count; k++)
        {
            var o = observations[k];
            if ((uint)o.CamA < (uint)obsByCam.Length) obsByCam[o.CamA].Add(k);
            if ((uint)o.CamB < (uint)obsByCam.Length) obsByCam[o.CamB].Add(k);
        }

        for (int iter = 0; iter < iterations; iter++)
        {
            double iterDamp = stepDamp * (1.0 - 0.08 * iter);
            foreach (int i in alignedIdx)
            {
                var cam = cameras[i];
                if (!photoById.TryGetValue(cam.PhotoId, out var photo)) continue;

                double pullE = 0, pullN = 0;
                int pullNCount = 0;
                double resSum = 0;
                var nearZ = new List<double>(64);
                double fPx = DroneCameraOptics.FocalPx(photo, Math.Max(1, photo.WidthPx));
                foreach (int k in obsByCam[i])
                {
                    var o = observations[k];
                    if ((uint)o.PointIndex >= (uint)sparse.Count) continue;
                    var p = sparse[o.PointIndex];
                    if (p.TrackLength < 2) continue;
                    bool isA = o.CamA == i;
                    double obsU = isA ? o.Ua : o.Ub;
                    double obsV = isA ? o.Va : o.Vb;
                    if (!DroneGcpBundle.ProjectToImage(cam, photo, p.X, p.Y, p.Z, out double u, out double v))
                        continue;
                    double zCam = -(p.Z - cam.Z);
                    if (zCam < 1.0 || fPx < 1) continue;
                    double du = u - obsU;
                    double dv = v - obsV;
                    double dxCam = du / fPx * zCam;
                    double dyCam = dv / fPx * zCam;
                    double cyaw = Math.Cos(cam.YawRad), syaw = Math.Sin(cam.YawRad);
                    pullE += syaw * dxCam - cyaw * dyCam;
                    pullN += -cyaw * dxCam - syaw * dyCam;
                    resSum += Math.Sqrt(du * du + dv * dv);
                    pullNCount++;
                    nearZ.Add(p.Z);
                }

                var (px, py, pyaw) = prior[i];
                double fx = cam.X, fy = cam.Y;
                if (pullNCount >= 6)
                {
                    double meanPull = Math.Sqrt(
                        (pullE / pullNCount) * (pullE / pullNCount) +
                        (pullN / pullNCount) * (pullN / pullNCount));
                    if (iter == 0) { pullBefore += meanPull; pullSamples++; }
                    fx = cam.X + iterDamp * (pullE / pullNCount);
                    fy = cam.Y + iterDamp * (pullN / pullNCount);
                    if (iter == iterations - 1)
                        pullAfter += meanPull;
                    cam.ResidualPx = resSum / pullNCount;
                }

                double w = pullNCount >= 12 ? priorW : 0.72;
                double nx = w * px + (1 - w) * fx;
                double ny = w * py + (1 - w) * fy;
                double ddx = nx - px, ddy = ny - py;
                double dist = Math.Sqrt(ddx * ddx + ddy * ddy);
                double clamp = pullNCount >= 12 ? maxDeltaXyM : 2.5;
                if (dist > clamp && dist > 1e-9)
                {
                    nx = px + ddx * (clamp / dist);
                    ny = py + ddy * (clamp / dist);
                }
                meanShift += Math.Sqrt((nx - cam.X) * (nx - cam.X) + (ny - cam.Y) * (ny - cam.Y));
                shiftN++;
                cam.X = nx;
                cam.Y = ny;

                // Relative altitude is height above takeoff, not local AGL. Keep camera Z on the GNSS prior.
                cam.Z = priorZ[i];

                cam.YawRad = w * pyaw + (1 - w) * cam.YawRad;
                double dYaw = cam.YawRad - pyaw;
                while (dYaw > Math.PI) dYaw -= 2 * Math.PI;
                while (dYaw < -Math.PI) dYaw += 2 * Math.PI;
                cam.YawRad = pyaw + Math.Clamp(dYaw, -maxYawRad, maxYawRad);
            }
        }

        double avg = shiftN > 0 ? meanShift / shiftN : 0;
        double pb = pullSamples > 0 ? pullBefore / pullSamples : 0;
        double pa = pullSamples > 0 ? pullAfter / pullSamples : 0;
        return $"Refine: {iterations} iter · |ΔXY|̄={avg:F3} m · priorW={priorW:F2} · " +
               $"clamp={maxDeltaXyM:F1} m · pull {pb:F3}→{pa:F3} m · obs={observations.Count} · kamery={alignedIdx.Count}";
    }

    /// <summary>
    /// Refine XY/yaw from sparse agreement. GNSS is a soft prior so cameras can leave it
    /// when the photos support a shift. Note keeps Refine:/clamp= for smoke.
    /// </summary>
    private static string RefineHybridPosesFromScene(
        List<DroneCameraPose> cameras,
        List<DronePhoto> photos,
        List<DroneSparsePoint> sparse,
        List<(double X, double Y, double Yaw)> prior,
        int iterations)
    {
        var alignedIdx = new List<int>();
        for (int i = 0; i < cameras.Count; i++)
            if (cameras[i].Aligned) alignedIdx.Add(i);
        if (alignedIdx.Count < 2 || sparse.Count < 8)
            return "Refine: pominięty (za mało kamer/sparse). clamp=0.0 m";

        var photoById = photos.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        const double priorW = 0.28;
        const double maxDeltaXyM = 12.0;
        const double stepDamp = 0.55;
        const double maxYawRad = 0.35;

        double meanShift = 0;
        int shiftN = 0;
        double pullBefore = 0, pullAfter = 0;
        int pullSamples = 0;
        var priorZ = cameras.Select(c => c.Z).ToArray();

        for (int iter = 0; iter < iterations; iter++)
        {
            double iterDamp = stepDamp * (1.0 - 0.08 * iter);
            foreach (int i in alignedIdx)
            {
                var cam = cameras[i];
                if (!photoById.TryGetValue(cam.PhotoId, out var photo)) continue;

                double pullX = 0, pullY = 0;
                int pullN = 0;
                var nearZ = new List<double>(64);
                foreach (var p in sparse)
                {
                    if (!DroneGcpBundle.ProjectToImage(cam, photo, p.X, p.Y, p.Z, out double u, out double v))
                        continue;
                    if (u < 0 || v < 0 || u >= photo.WidthPx || v >= photo.HeightPx) continue;
                    DroneGcpBundle.BuildRay(cam, photo, u, v,
                        out _, out _, out _, out double rdx, out double rdy, out double rdz);
                    if (Math.Abs(rdz) < 1e-9) continue;
                    double t = (p.Z - cam.Z) / rdz;
                    if (t < 1.0) continue;
                    pullX += p.X - (cam.X + t * rdx);
                    pullY += p.Y - (cam.Y + t * rdy);
                    pullN++;
                    nearZ.Add(p.Z);
                }

                var (px, py, pyaw) = prior[i];
                double fx = cam.X, fy = cam.Y;
                if (pullN >= 6)
                {
                    double meanPull = Math.Sqrt(
                        (pullX / pullN) * (pullX / pullN) + (pullY / pullN) * (pullY / pullN));
                    if (iter == 0) { pullBefore += meanPull; pullSamples++; }
                    fx = cam.X + iterDamp * (pullX / pullN);
                    fy = cam.Y + iterDamp * (pullY / pullN);
                    if (iter == iterations - 1)
                        pullAfter += meanPull;
                }

                double w = pullN >= 12 ? priorW : 0.72;
                double nx = w * px + (1 - w) * fx;
                double ny = w * py + (1 - w) * fy;
                double ddx = nx - px, ddy = ny - py;
                double dist = Math.Sqrt(ddx * ddx + ddy * ddy);
                double clamp = pullN >= 12 ? maxDeltaXyM : 2.5;
                if (dist > clamp && dist > 1e-9)
                {
                    nx = px + ddx * (clamp / dist);
                    ny = py + ddy * (clamp / dist);
                }
                meanShift += Math.Sqrt((nx - cam.X) * (nx - cam.X) + (ny - cam.Y) * (ny - cam.Y));
                shiftN++;
                cam.X = nx;
                cam.Y = ny;

                // Relative altitude is height above takeoff, not local AGL. Keep camera Z on the GNSS prior.
                cam.Z = priorZ[i];

                double pathYaw = pyaw;
                cam.YawRad = w * pyaw + (1 - w) * cam.YawRad;
                double dYaw = cam.YawRad - pyaw;
                while (dYaw > Math.PI) dYaw -= 2 * Math.PI;
                while (dYaw < -Math.PI) dYaw += 2 * Math.PI;
                cam.YawRad = pyaw + Math.Clamp(dYaw, -maxYawRad, maxYawRad);
                _ = pathYaw;
            }
        }

        double avg = shiftN > 0 ? meanShift / shiftN : 0;
        double pb = pullSamples > 0 ? pullBefore / pullSamples : 0;
        double pa = pullSamples > 0 ? pullAfter / pullSamples : 0;
        return $"Refine: {iterations} iter · |ΔXY|̄={avg:F3} m · priorW={priorW:F2} · " +
               $"clamp={maxDeltaXyM:F1} m · pull {pb:F3}→{pa:F3} m · kamery={alignedIdx.Count}";
    }

    private static double Median(List<double> values)
    {
        values.Sort();
        return values[values.Count / 2];
    }
}
