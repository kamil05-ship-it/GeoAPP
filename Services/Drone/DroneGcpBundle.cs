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
/// Georeferencja nalotu: triangulacja GCP ze zdjęć → Umeyama local→projekt → raport check points.
/// Reuse <see cref="UmeyamaSimilarity3D"/> ze Skanerów.
/// </summary>
public static class DroneGcpBundle
{
    public static async Task<DroneGcpBundleResult> ApplyAsync(
        IList<DroneGcp> gcps,
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto> photos,
        IReadOnlyList<DroneSparsePoint>? sparse = null,
        bool allowScale = true,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(
                () => Apply(gcps, cameras, photos, sparse, allowScale, progress, ct), ct)
            .ConfigureAwait(false);
    }

    public static DroneGcpBundleResult Apply(
        IList<DroneGcp> gcps,
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DronePhoto> photos,
        IReadOnlyList<DroneSparsePoint>? sparse = null,
        bool allowScale = true,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (gcps.Count == 0)
            return Fail("Brak GCP — zaimportuj CSV lub punkty projektu.");

        PointCloudProgress.Report(progress, "Triangulacja GCP…", 0.1, "gcp");
        var camByPhoto = cameras
            .Where(c => c.Aligned)
            .GroupBy(c => c.PhotoId)
            .ToDictionary(g => g.Key, g => g.First());
        var camByName = cameras
            .Where(c => c.Aligned)
            .GroupBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var photoById = photos.ToDictionary(p => p.Id);

        int triangulated = 0;
        foreach (var gcp in gcps)
        {
            ct.ThrowIfCancellationRequested();
            if (gcp.LocalX is not null && gcp.LocalY is not null && gcp.LocalZ is not null)
                continue;
            if (TryTriangulate(gcp, camByPhoto, camByName, photoById, out double lx, out double ly, out double lz))
            {
                gcp.LocalX = lx;
                gcp.LocalY = ly;
                gcp.LocalZ = lz;
                triangulated++;
            }
        }

        var control = gcps
            .Where(g => !g.IsCheckPoint
                        && g.LocalX is not null && g.LocalY is not null && g.LocalZ is not null)
            .ToList();
        var checks = gcps
            .Where(g => g.IsCheckPoint
                        && g.LocalX is not null && g.LocalY is not null && g.LocalZ is not null)
            .ToList();

        if (control.Count < 3)
        {
            return Fail(
                $"Za mało GCP kontrolnych z lokalnymi XYZ ({control.Count}/3). " +
                "Dodaj pomiary na ≥2 zdjęciach lub local_x/y/z w CSV.");
        }

        PointCloudProgress.Report(progress, $"Umeyama na {control.Count} GCP…", 0.4, "gcp");
        var pairs = control.Select(g => new UmeyamaSimilarity3D.Pair(
            g.LocalX!.Value, g.LocalY!.Value, g.LocalZ!.Value,
            g.GeoX, g.GeoY, g.GeoZ,
            g.Weight)).ToList();
        var xf = UmeyamaSimilarity3D.Fit(pairs, allowScale: allowScale);

        var residuals = new List<DroneGcpResidual>();
        double ctrlSse = 0;
        foreach (var g in control)
        {
            var r = MeasureResidual(g, xf);
            residuals.Add(r);
            ctrlSse += r.Delta3D * r.Delta3D;
        }
        double ctrlRmse = Math.Sqrt(ctrlSse / control.Count);

        double checkSse = 0, maxCheck = 0;
        foreach (var g in checks)
        {
            var r = MeasureResidual(g, xf);
            residuals.Add(r);
            checkSse += r.Delta3D * r.Delta3D;
            if (r.Delta3D > maxCheck) maxCheck = r.Delta3D;
        }
        double checkRmse = checks.Count > 0 ? Math.Sqrt(checkSse / checks.Count) : 0;

        PointCloudProgress.Report(progress, "Transformacja kamer i sparse…", 0.7, "gcp");
        var xCameras = cameras.Select(c =>
        {
            xf.Apply(c.X, c.Y, c.Z, out double ox, out double oy, out double oz);
            return new DroneCameraPose
            {
                PhotoId = c.PhotoId,
                FileName = c.FileName,
                X = ox, Y = oy, Z = oz,
                YawRad = c.YawRad,
                PitchRad = c.PitchRad,
                RollRad = c.RollRad,
                Aligned = c.Aligned,
                MatchCount = c.MatchCount,
                ResidualPx = c.ResidualPx
            };
        }).ToList();

        var xSparse = (sparse ?? [])
            .Select(p =>
            {
                xf.Apply(p.X, p.Y, p.Z, out double ox, out double oy, out double oz);
                return new DroneSparsePoint
                {
                    X = ox, Y = oy, Z = oz,
                    R = p.R, G = p.G, B = p.B,
                    TrackLength = p.TrackLength
                };
            }).ToList();

        var report = new StringBuilder();
        report.AppendLine("=== Georeferencja GCP (Umeyama) ===");
        report.AppendLine(xf.Summary);
        report.AppendLine($"Kontrolne: {control.Count} · Check: {checks.Count} · Triangulacja: {triangulated}");
        report.AppendLine($"RMSE control: {ctrlRmse:F4} m · RMSE check: {checkRmse:F4} m · max Δ check: {maxCheck:F4} m");
        report.AppendLine();
        report.AppendLine("Id           Role     ΔX[m]    ΔY[m]    ΔZ[m]    Δ3D[m]  #obs");
        foreach (var r in residuals.OrderBy(x => x.IsCheckPoint).ThenBy(x => x.Id))
        {
            report.AppendLine(
                $"{r.Id,-12} {(r.IsCheckPoint ? "CHECK" : "CTRL"),-6} " +
                $"{r.DeltaX,8:F4} {r.DeltaY,8:F4} {r.DeltaZ,8:F4} {r.Delta3D,8:F4}  {r.ObservationCount,3}");
        }

        PointCloudProgress.Report(progress, "GCP OK", 1, "gcp");
        return new DroneGcpBundleResult
        {
            Success = true,
            ReportText = report.ToString(),
            Summary =
                $"Umeyama · CTRL {control.Count} RMSE={ctrlRmse:F3} m · CHECK {checks.Count} RMSE={checkRmse:F3} m",
            ControlCount = control.Count,
            CheckCount = checks.Count,
            TriangulatedCount = triangulated,
            ControlRmseM = ctrlRmse,
            CheckRmseM = checkRmse,
            MaxCheckDeltaM = maxCheck,
            Residuals = residuals,
            TransformedCameras = xCameras,
            TransformedSparse = xSparse,
            Transform = xf
        };
    }

    /// <summary>
    /// Demo: syntetyczny nalot + 5 GCP (3 control + 2 check) z lokalnymi XYZ i znaną prawdą Helmerta.
    /// </summary>
    public static (DroneAlignmentResult Align, List<DroneGcp> Gcps, DroneGcpBundleResult Bundle)
        CreateSyntheticGcpDemo()
    {
        var align = PhotogrammetryAligner.CreateSyntheticDemo();
        var photos = PhotogrammetryAligner.CreateSyntheticDemoPhotos();
        // Sync IDs from demo cameras
        for (int i = 0; i < Math.Min(photos.Count, align.Cameras.Count); i++)
        {
            photos[i].Id = align.Cameras[i].PhotoId;
            photos[i].FileName = align.Cameras[i].FileName;
        }

        // Truth: small yaw + translation into "project" coords
        double yaw = 1.5 * Math.PI / 180.0;
        double c = Math.Cos(yaw), s = Math.Sin(yaw);
        var truth = new SimilarityTransform3D
        {
            Scale = 1.0001,
            Tx = 6_501_000.0, Ty = 5_550_000.0, Tz = 120.0,
            R00 = c, R01 = -s, R02 = 0,
            R10 = s, R11 = c, R12 = 0,
            R20 = 0, R21 = 0, R22 = 1,
            AllowScale = true
        };

        var localPts = new (string Id, double X, double Y, double Z, bool Check)[]
        {
            ("GCP1", -30, -40, 0.1, false),
            ("GCP2",  40, -35, 0.2, false),
            ("GCP3",  35,  45, 0.0, false),
            ("CP1",  -25,  40, 0.15, true),
            ("CP2",    5,   5, 0.05, true)
        };

        var gcps = new List<DroneGcp>();
        foreach (var (id, lx, ly, lz, check) in localPts)
        {
            truth.Apply(lx, ly, lz, out double gx, out double gy, out double gz);
            var gcp = new DroneGcp
            {
                Id = id,
                LocalX = lx, LocalY = ly, LocalZ = lz,
                GeoX = gx, GeoY = gy, GeoZ = gz,
                IsCheckPoint = check,
                Note = "demo"
            };
            // Observations from all cameras where the point projects into (or near) the frame
            foreach (var cam in align.Cameras)
            {
                var photo = photos.First(p => p.Id == cam.PhotoId);
                if (!ProjectToImage(cam, photo, lx, ly, lz, out double u, out double v))
                    continue;
                if (u < -photo.WidthPx * 0.25 || u > photo.WidthPx * 1.25) continue;
                if (v < -photo.HeightPx * 0.25 || v > photo.HeightPx * 1.25) continue;
                gcp.Observations.Add(new DroneGcpObservation
                {
                    PhotoId = cam.PhotoId,
                    FileName = cam.FileName,
                    U = u,
                    V = v
                });
            }
            gcps.Add(gcp);
        }

        // Exercise triangulation on 2 CTRL that have ≥2 obs; keep ≥1 CTRL with known local
        foreach (var g in gcps.Where(x => !x.IsCheckPoint && x.Observations.Count >= 2).Take(2))
        {
            g.LocalX = null;
            g.LocalY = null;
            g.LocalZ = null;
        }

        var bundle = Apply(gcps, align.Cameras, photos, align.SparsePoints, allowScale: true);
        return (align, gcps, bundle);
    }

    private static bool TryTriangulate(
        DroneGcp gcp,
        Dictionary<string, DroneCameraPose> camByPhoto,
        Dictionary<string, DroneCameraPose> camByName,
        Dictionary<string, DronePhoto> photoById,
        out double lx, out double ly, out double lz)
    {
        lx = ly = lz = 0;
        var rays = new List<(double Ox, double Oy, double Oz, double Dx, double Dy, double Dz)>();
        foreach (var obs in gcp.Observations)
        {
            if (!camByPhoto.TryGetValue(obs.PhotoId, out var cam)
                && !camByName.TryGetValue(obs.FileName, out cam))
                continue;
            if (!photoById.TryGetValue(cam.PhotoId, out var photo))
            {
                photo = photoById.Values.FirstOrDefault(p =>
                    p.FileName.Equals(obs.FileName, StringComparison.OrdinalIgnoreCase));
            }
            if (photo is null) continue;

            BuildRay(cam, photo, obs.U, obs.V, out double ox, out double oy, out double oz,
                out double dx, out double dy, out double dz);
            rays.Add((ox, oy, oz, dx, dy, dz));
        }
        if (rays.Count < 2) return false;
        return IntersectRays(rays, out lx, out ly, out lz);
    }

    /// <summary>Nadir pinhole: u = cx + f*(X-cx_cam)/Zrel … w układzie kamery ENU z yaw.</summary>
    public static void BuildRay(
        DroneCameraPose cam, DronePhoto photo, double u, double v,
        out double ox, out double oy, out double oz,
        out double dx, out double dy, out double dz)
    {
        ox = cam.X; oy = cam.Y; oz = cam.Z;
        int w = Math.Max(1, photo.WidthPx);
        int h = Math.Max(1, photo.HeightPx);
        double fPx = EstimateFocalPx(photo, w);
        double cx = w * 0.5;
        double cy = h * 0.5;
        // Camera frame: x right, y down, z forward (down for nadir)
        double xCam = (u - cx) / fPx;
        double yCam = (v - cy) / fPx;
        double zCam = 1.0;

        // Nadir + yaw: world ENU — camera looks −Z_up ≈ down; map cam→ENU
        double yaw = cam.YawRad;
        double cyaw = Math.Cos(yaw), syaw = Math.Sin(yaw);
        // For nadir: cam X → East (rotated by yaw), cam Y → South, cam Z → Down
        double dE = cyaw * xCam - syaw * yCam;
        double dN = syaw * xCam + cyaw * yCam;
        double dU = -zCam; // looking down
        // Prefer pitch≈-90: blend toward looking down
        double len = Math.Sqrt(dE * dE + dN * dN + dU * dU);
        dx = dE / len; dy = dN / len; dz = dU / len;
    }

    public static bool ProjectToImage(
        DroneCameraPose cam, DronePhoto photo,
        double x, double y, double z,
        out double u, out double v)
    {
        u = v = 0;
        double dx = x - cam.X, dy = y - cam.Y, dz = z - cam.Z;
        // Inverse of BuildRay for nadir
        double yaw = cam.YawRad;
        double cyaw = Math.Cos(yaw), syaw = Math.Sin(yaw);
        // ENU → cam: looking down
        double xCam = cyaw * dx + syaw * dy;
        double yCam = -syaw * dx + cyaw * dy;
        double zCam = -dz; // down positive in cam Z
        if (zCam < 1e-3) return false;
        int w = Math.Max(1, photo.WidthPx);
        int h = Math.Max(1, photo.HeightPx);
        double fPx = EstimateFocalPx(photo, w);
        u = w * 0.5 + fPx * xCam / zCam;
        v = h * 0.5 + fPx * yCam / zCam;
        return u >= -w && u <= 2 * w && v >= -h && v <= 2 * h;
    }

    private static double EstimateFocalPx(DronePhoto photo, int widthPx)
    {
        if (photo.FocalLength35mm is > 0)
            return widthPx * (photo.FocalLength35mm.Value / 36.0);
        if (photo.FocalLengthMm is > 0 && photo.SensorWidthMm is > 0)
            return widthPx * (photo.FocalLengthMm.Value / photo.SensorWidthMm.Value);
        return widthPx * 0.9; // ~24mm-equiv guess
    }

    private static bool IntersectRays(
        List<(double Ox, double Oy, double Oz, double Dx, double Dy, double Dz)> rays,
        out double x, out double y, out double z)
    {
        // Least-squares closest point to skew rays
        double[,] ata = new double[3, 3];
        double[] atb = new double[3];
        foreach (var r in rays)
        {
            // (I - ddᵀ) p = (I - ddᵀ) o
            double d0 = r.Dx, d1 = r.Dy, d2 = r.Dz;
            double[,] a =
            {
                { 1 - d0 * d0, -d0 * d1, -d0 * d2 },
                { -d1 * d0, 1 - d1 * d1, -d1 * d2 },
                { -d2 * d0, -d2 * d1, 1 - d2 * d2 }
            };
            double bx = a[0, 0] * r.Ox + a[0, 1] * r.Oy + a[0, 2] * r.Oz;
            double by = a[1, 0] * r.Ox + a[1, 1] * r.Oy + a[1, 2] * r.Oz;
            double bz = a[2, 0] * r.Ox + a[2, 1] * r.Oy + a[2, 2] * r.Oz;
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                ata[i, j] += a[i, j];
            atb[0] += bx; atb[1] += by; atb[2] += bz;
        }
        return Solve3(ata, atb, out x, out y, out z);
    }

    private static bool Solve3(double[,] a, double[] b, out double x, out double y, out double z)
    {
        x = y = z = 0;
        double det =
            a[0, 0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1])
            - a[0, 1] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0])
            + a[0, 2] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]);
        if (Math.Abs(det) < 1e-12) return false;
        double inv = 1.0 / det;
        x = inv * (
            b[0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1])
            - a[0, 1] * (b[1] * a[2, 2] - a[1, 2] * b[2])
            + a[0, 2] * (b[1] * a[2, 1] - a[1, 1] * b[2]));
        y = inv * (
            a[0, 0] * (b[1] * a[2, 2] - a[1, 2] * b[2])
            - b[0] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0])
            + a[0, 2] * (a[1, 0] * b[2] - b[1] * a[2, 0]));
        z = inv * (
            a[0, 0] * (a[1, 1] * b[2] - b[1] * a[2, 1])
            - a[0, 1] * (a[1, 0] * b[2] - b[1] * a[2, 0])
            + b[0] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]));
        return double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(z);
    }

    private static DroneGcpResidual MeasureResidual(DroneGcp g, SimilarityTransform3D xf)
    {
        xf.Apply(g.LocalX!.Value, g.LocalY!.Value, g.LocalZ!.Value, out double ox, out double oy, out double oz);
        double dx = ox - g.GeoX, dy = oy - g.GeoY, dz = oz - g.GeoZ;
        return new DroneGcpResidual
        {
            Id = g.Id,
            IsCheckPoint = g.IsCheckPoint,
            DeltaX = dx,
            DeltaY = dy,
            DeltaZ = dz,
            Delta3D = Math.Sqrt(dx * dx + dy * dy + dz * dz),
            ObservationCount = g.Observations.Count
        };
    }

    private static DroneGcpBundleResult Fail(string msg) => new()
    {
        Success = false,
        ReportText = msg,
        Summary = msg
    };
}
