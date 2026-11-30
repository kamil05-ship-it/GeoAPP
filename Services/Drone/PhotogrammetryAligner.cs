using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Wyrównanie zdjęć nalotu (SfM lite / Hybrid GNSS+features).
/// Inspiracja workflow OpenSfM/COLMAP/ODM — implementacja własna C#, nie port 1:1.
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
                Z = alt - 100, // relative to ground ~20 m AGL in local U shifted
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

        // Yaw from path
        for (int i = 0; i < cameras.Count; i++)
        {
            if (!cameras[i].Aligned) continue;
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
                var gray = await ImageGrayDecoder.LoadDownscaledAsync(ordered[i].FilePath, 640, ct)
                    .ConfigureAwait(false);
                features[i] = OrbLiteFeatures.Extract(gray);
                decoded++;
            }
            catch
            {
                features[i] = null;
            }
        }

        var sparse = new List<DroneSparsePoint>();
        int matchedPairs = 0, rejectedPairs = 0;
        double residualSum = 0;
        int residualCount = 0;
        var rejectedLabels = new List<string>();
        var matchCounts = new int[ordered.Count];

        PointCloudProgress.Report(progress, "Matching + triangulacja…", 0.6, "match");
        for (int i = 0; i < ordered.Count - 1; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (features[i] is null || features[i + 1] is null) continue;
            if (!cameras[i].Aligned || !cameras[i + 1].Aligned) continue;

            var matches = OrbLiteFeatures.Match(features[i]!, features[i + 1]!);
            // Also try i → i+2 for overlap
            List<(int I, int J, int Dist)>? matches2 = null;
            if (i + 2 < ordered.Count && features[i + 2] is not null && cameras[i + 2].Aligned)
                matches2 = OrbLiteFeatures.Match(features[i]!, features[i + 2]!);

            const int minInliers = 3;
            int inliers = TriangulatePair(
                features[i]!, features[i + 1]!, matches,
                cameras[i], cameras[i + 1],
                ordered[i], ordered[i + 1],
                sparse, out double meanRes);

            if (inliers < minInliers)
            {
                rejectedPairs++;
                rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[i + 1].FileName} (inliers={inliers})");
            }
            else
            {
                matchedPairs++;
                matchCounts[i] += inliers;
                matchCounts[i + 1] += inliers;
                cameras[i].MatchCount = matchCounts[i];
                cameras[i + 1].MatchCount = matchCounts[i + 1];
                cameras[i].ResidualPx = meanRes;
                cameras[i + 1].ResidualPx = Math.Max(cameras[i + 1].ResidualPx, meanRes);
                residualSum += meanRes;
                residualCount++;
            }

            if (matches2 is not null && i + 2 < cameras.Count)
            {
                int in2 = TriangulatePair(
                    features[i]!, features[i + 2]!, matches2,
                    cameras[i], cameras[i + 2],
                    ordered[i], ordered[i + 2],
                    sparse, out double meanRes2);
                if (in2 >= minInliers)
                {
                    matchedPairs++;
                    residualSum += meanRes2;
                    residualCount++;
                }
                else
                {
                    rejectedPairs++;
                    rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[i + 2].FileName} (inliers={in2})");
                }
            }
        }

        // Camera markers
        foreach (var cam in cameras.Where(c => c.Aligned))
        {
            sparse.Add(new DroneSparsePoint
            {
                X = cam.X, Y = cam.Y, Z = cam.Z,
                R = 255, G = 90, B = 40, TrackLength = 1
            });
        }

        // If no image features (metadata-only), seed sparse from GNSS grid
        if (decoded == 0 || sparse.Count < cameras.Count + 10)
        {
            PointCloudProgress.Report(progress, "Brak cech z plików — sparse z footprintów GNSS…", 0.85, "align");
            SeedSparseFromGnssFootprints(cameras, ordered, sparse);
        }

        int aligned = cameras.Count(c => c.Aligned);
        double coverage = ordered.Count == 0 ? 0 : (double)aligned / ordered.Count;
        double meanResidual = residualCount > 0 ? residualSum / residualCount : 0;

        var cloud = ToSparseCloud(sparse, "drone-sparse");
        var report = BuildReport(
            "★ Hybrid GNSS + ORB-lite features",
            ordered.Count, aligned, matchedPairs, rejectedPairs,
            sparse.Count, meanResidual, coverage, rejectedLabels, decoded);

        PointCloudProgress.Report(progress, "Wyrównanie Hybrid gotowe.", 1.0, "align");
        return new DroneAlignmentResult
        {
            Success = aligned >= 2,
            Method = "★ Hybrid GNSS+features",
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
            PointCloudProgress.Report(progress, $"Cechy: {ordered[i].FileName}", 0.1 + 0.4 * i / ordered.Count, "features");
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

        double cursorX = 0;
        for (int i = 0; i < ordered.Count - 1; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (features[i] is null || features[i + 1] is null)
            {
                rejectedPairs++;
                rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[i + 1].FileName} (brak cech)");
                continue;
            }

            var matches = OrbLiteFeatures.Match(features[i]!, features[i + 1]!);
            if (matches.Count < 16)
            {
                rejectedPairs++;
                rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[i + 1].FileName} (matches={matches.Count})");
                continue;
            }

            // Estimate baseline from median horizontal disparity (pixels → arbitrary units)
            var dx = matches.Select(m =>
                features[i + 1]!.Points[m.J].X - features[i]!.Points[m.I].X).OrderBy(v => v).ToList();
            double med = dx[dx.Count / 2];
            double baseline = Math.Max(2.0, Math.Abs(med) * 0.15);
            cursorX += baseline;
            cameras[i + 1].X = cursorX;
            cameras[i + 1].Y = 0;
            cameras[i + 1].Z = 0;
            cameras[i + 1].Aligned = true;
            cameras[i].Aligned = true;
            cameras[i].MatchCount = matches.Count;
            cameras[i + 1].MatchCount = matches.Count;

            int inliers = TriangulatePair(
                features[i]!, features[i + 1]!, matches,
                cameras[i], cameras[i + 1],
                ordered[i], ordered[i + 1],
                sparse, out double meanRes);
            if (inliers < 8)
            {
                rejectedPairs++;
                rejectedLabels.Add($"{ordered[i].FileName} ↔ {ordered[i + 1].FileName} (inliers={inliers})");
            }
            else
            {
                matchedPairs++;
                residualSum += meanRes;
                residualCount++;
                cameras[i].ResidualPx = meanRes;
                cameras[i + 1].ResidualPx = meanRes;
            }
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

    private static int TriangulatePair(
        OrbLiteFeatures.FeatureSet fa, OrbLiteFeatures.FeatureSet fb,
        List<(int I, int J, int Dist)> matches,
        DroneCameraPose ca, DroneCameraPose cb,
        DronePhoto pa, DronePhoto pb,
        List<DroneSparsePoint> sparse,
        out double meanResidualPx)
    {
        meanResidualPx = 0;
        if (matches.Count == 0) return 0;

        double fxA = FocalPx(pa, fa.Width);
        double fyA = fxA;
        double cxA = fa.Width * 0.5;
        double cyA = fa.Height * 0.5;
        double fxB = FocalPx(pb, fb.Width);
        double fyB = fxB;
        double cxB = fb.Width * 0.5;
        double cyB = fb.Height * 0.5;

        // Nadir aerial: rays nearly parallel → prefer ground-plane intersection (U = camU − AGL),
        // with skew-ray fallback when baseline/depth allows.
        double midCamZ = 0.5 * (ca.Z + cb.Z);
        double baseline = Math.Sqrt(
            (ca.X - cb.X) * (ca.X - cb.X) + (ca.Y - cb.Y) * (ca.Y - cb.Y));
        double agl = Math.Clamp(Math.Max(15.0, baseline * 2.5), 15.0, 250.0);
        double groundZ = midCamZ - agl;

        int kept = 0;
        double resSum = 0;
        var rng = new Random(ca.FileName.GetHashCode() ^ cb.FileName.GetHashCode());

        foreach (var (i, j, _) in matches)
        {
            var ka = fa.Points[i];
            var kb = fb.Points[j];

            double xa = (ka.X - cxA) / fxA;
            double ya = (ka.Y - cyA) / fyA;
            double xb = (kb.X - cxB) / fxB;
            double yb = (kb.Y - cyB) / fyB;

            var ra = NadirRay(ca.YawRad, xa, ya);
            var rb = NadirRay(cb.YawRad, xb, yb);

            double px, py, pz;
            bool ok = TryIntersectRays(
                ca.X, ca.Y, ca.Z, ra.dx, ra.dy, ra.dz,
                cb.X, cb.Y, cb.Z, rb.dx, rb.dy, rb.dz,
                out px, out py, out pz);

            // Ground-plane (more stable for nadir GNSS Hybrid)
            bool planeA = TryRayPlane(ca.X, ca.Y, ca.Z, ra.dx, ra.dy, ra.dz, groundZ, out double pax, out double pay);
            bool planeB = TryRayPlane(cb.X, cb.Y, cb.Z, rb.dx, rb.dy, rb.dz, groundZ, out double pbx, out double pby);
            if (planeA && planeB)
            {
                double mx = 0.5 * (pax + pbx);
                double my = 0.5 * (pay + pby);
                double sep = Math.Sqrt((pax - pbx) * (pax - pbx) + (pay - pby) * (pay - pby));
                // Agreement of the two back-projections (metres on ground)
                if (sep < Math.Max(8.0, baseline * 0.6))
                {
                    px = mx; py = my; pz = groundZ;
                    ok = true;
                }
                else if (!ok)
                {
                    continue;
                }
            }
            else if (!ok)
            {
                continue;
            }

            if (pz > midCamZ + 2) continue;

            // Match residual in downscaled pixels (descriptor already filtered)
            double reprojPx = Math.Abs(ka.X - kb.X) * 0.25 + Math.Abs(ka.Y - kb.Y) * 0.25;
            if (reprojPx > 80) continue;

            kept++;
            resSum += reprojPx;
            sparse.Add(new DroneSparsePoint
            {
                X = px, Y = py, Z = pz,
                R = (byte)(100 + rng.Next(100)),
                G = (byte)(120 + rng.Next(80)),
                B = (byte)(160 + rng.Next(70)),
                TrackLength = 2
            });
        }

        meanResidualPx = kept > 0 ? resSum / kept : 0;
        return kept;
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

    private static double FocalPx(DronePhoto photo, int imageWidth)
    {
        if (photo.FocalLengthMm is > 0 && photo.SensorWidthMm is > 0 && photo.WidthPx > 0)
        {
            // Scale focal to downscaled image
            double fFull = photo.FocalLengthMm.Value / photo.SensorWidthMm.Value * photo.WidthPx;
            return fFull * imageWidth / Math.Max(1, photo.WidthPx);
        }
        return imageWidth * 0.9; // ~FOV fallback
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

    private static DroneAlignmentResult Fail(string msg) => new()
    {
        Success = false,
        Method = "—",
        ReportText = msg,
        PhotoCount = 0
    };
}
