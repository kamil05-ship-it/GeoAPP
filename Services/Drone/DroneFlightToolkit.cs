using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Toolkit Drony — 24 narzędzia fotogrametrii (GSD/hull/scale-bar/fotogrametria/ΔDSM…).
/// </summary>
public static class DroneFlightToolkit
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed class Result
    {
        public DroneToolId Id { get; init; }
        public bool Ok { get; init; }
        public string Message { get; init; } = "";
        public string ReportText { get; init; } = "";
        public string? ExportPath { get; init; }
        public IReadOnlyList<DronePhoto>? Photos { get; init; }
        public IReadOnlyList<DroneCameraPose>? Cameras { get; init; }
        public IReadOnlyList<DroneSparsePoint>? Sparse { get; init; }
        public IReadOnlyList<(double X, double Y)>? Polygon { get; init; }
    }

    public sealed class Context
    {
        public IReadOnlyList<DronePhoto> Photos { get; init; } = Array.Empty<DronePhoto>();
        public IReadOnlyList<DroneCameraPose> Cameras { get; init; } = Array.Empty<DroneCameraPose>();
        public IReadOnlyList<DroneSparsePoint> Sparse { get; init; } = Array.Empty<DroneSparsePoint>();
        public IReadOnlyList<DroneGcp> Gcps { get; init; } = Array.Empty<DroneGcp>();
        public IReadOnlyList<DronePhotoFootprint> Footprints { get; init; } = Array.Empty<DronePhotoFootprint>();
        public HeightGrid? Dsm { get; init; }
        public HeightGrid? DsmB { get; init; }
        public string? ExportDir { get; init; }
        public double PlanAltitudeM { get; init; } = 80;
        public double SensorWidthMm { get; init; } = 13.2;
        public double FocalMm { get; init; } = 8.8;
        public int ImageWidthPx { get; init; } = 4000;
        public int ImageHeightPx { get; init; } = 3000;
        public double SideOverlapPct { get; init; } = 70;
        public double FrontOverlapPct { get; init; } = 80;
    }

    public static Result Run(DroneToolId id, Context ctx)
    {
        try
        {
            return id switch
            {
                DroneToolId.FlightAltitudeStats => FlightAltitudeStats(ctx),
                DroneToolId.PerPhotoGsdEstimate => PerPhotoGsdEstimate(ctx),
                DroneToolId.FootprintConvexHull => FootprintConvexHull(ctx),
                DroneToolId.HeadingContinuityCheck => HeadingContinuityCheck(ctx),
                DroneToolId.PhotoIntervalStats => PhotoIntervalStats(ctx),
                DroneToolId.GnssQualitySummary => GnssQualitySummary(ctx),
                DroneToolId.DisableOutsideAabb => DisableOutsideAabb(ctx),
                DroneToolId.CameraModelGroupReport => CameraModelGroupReport(ctx),
                DroneToolId.ExportCamerasBundle => ExportCamerasBundle(ctx),
                DroneToolId.ExportCamerasJson => ExportCamerasJson(ctx),
                DroneToolId.ScaleBarFromTwoGcps => ScaleBarFromTwoGcps(ctx),
                DroneToolId.MarkerProjectionTable => MarkerProjectionTable(ctx),
                DroneToolId.OptimizeCamerasGcpWeights => OptimizeCamerasGcpWeights(ctx),
                DroneToolId.DemHoleFillRatio => DemHoleFillRatio(ctx),
                DroneToolId.ContourIntervalSuggest => ContourIntervalSuggest(ctx),
                DroneToolId.StockpileVolumeAabb => StockpileVolumeAabb(ctx),
                DroneToolId.TwoFlightDsmDiff => TwoFlightDsmDiff(ctx),
                DroneToolId.RegionCropSession => RegionCropSession(ctx),
                DroneToolId.FlightPlanGsdPolish => FlightPlanGsdPolish(ctx),
                DroneToolId.ThermalBandNote => ThermalBandNote(ctx),
                DroneToolId.MsIndexBatchSummary => MsIndexBatchSummary(ctx),
                DroneToolId.OrthoCutlineFootprints => OrthoCutlineFootprints(ctx),
                DroneToolId.TiePointImageCountFilter => TiePointImageCountFilter(ctx),
                DroneToolId.CameraCalibChartsTxt => CameraCalibChartsTxt(ctx),
                _ => Fail(id, "Nieznane narzędzie.")
            };
        }
        catch (Exception ex)
        {
            return Fail(id, ex.Message);
        }
    }

    public static IReadOnlyList<Result> RunCatalogSmoke()
    {
        var ctx = BuildDemoContext();
        var list = new List<Result>(DroneToolkitCatalog.Count);
        foreach (var e in DroneToolkitCatalog.All)
            list.Add(Run(e.Id, ctx));
        return list;
    }

    public static Context BuildDemoContext()
    {
        var photos = new List<DronePhoto>();
        var cams = new List<DroneCameraPose>();
        var sparse = new List<DroneSparsePoint>();
        var gcps = new List<DroneGcp>();
        var foots = new List<DronePhotoFootprint>();
        var rng = new Random(21);
        for (int i = 0; i < 12; i++)
        {
            double x = (i % 4) * 25.0;
            double y = (i / 4) * 30.0;
            var p = new DronePhoto
            {
                Id = $"p{i}",
                FileName = $"IMG_{i:000}.JPG",
                FilePath = $"/tmp/IMG_{i:000}.JPG",
                WidthPx = 4000,
                HeightPx = 3000,
                FocalLengthMm = 8.8,
                SensorWidthMm = 13.2,
                HasExif = true,
                HasGnss = i != 3,
                LatitudeDeg = 52.1 + i * 1e-5,
                LongitudeDeg = 21.0 + i * 1e-5,
                AltitudeM = 120 + (i % 3) * 2.5,
                CapturedAt = DateTimeOffset.Now.AddSeconds(i * 2.2),
                Make = "DJI",
                Model = i % 5 == 0 ? "ZH20T" : "FC6310",
                ImagingKind = i % 5 == 0 ? DroneImagingKind.Thermal : DroneImagingKind.Rgb,
                BandSummary = i % 4 == 0 ? "R,G,B,NIR" : null,
                DetectedBand = i % 4 == 0 ? DroneSpectralBandKind.Nir : DroneSpectralBandKind.Unknown
            };
            photos.Add(p);
            cams.Add(new DroneCameraPose
            {
                PhotoId = p.Id,
                FileName = p.FileName,
                X = x, Y = y, Z = 80 + rng.NextDouble(),
                YawRad = i * 0.15 + (i == 6 ? 0.9 : 0),
                PitchRad = -Math.PI / 2,
                Aligned = i != 9,
                MatchCount = 40 + rng.Next(20),
                ResidualPx = 0.4 + rng.NextDouble()
            });
            foots.Add(new DronePhotoFootprint
            {
                PhotoId = p.Id,
                FileName = p.FileName,
                CenterX = x,
                CenterY = y,
                CenterZ = 80,
                Corners =
                [
                    new(x - 8, y - 6), new(x + 8, y - 6),
                    new(x + 8, y + 6), new(x - 8, y + 6)
                ]
            });
        }
        for (int i = 0; i < 80; i++)
        {
            sparse.Add(new DroneSparsePoint
            {
                X = rng.NextDouble() * 90,
                Y = rng.NextDouble() * 70,
                Z = 70 + rng.NextDouble() * 5,
                TrackLength = 2 + rng.Next(6),
                R = 180, G = 180, B = 200
            });
        }
        gcps.Add(new DroneGcp
        {
            Id = "GCP1", GeoX = 10, GeoY = 10, GeoZ = 100, LocalX = 10, LocalY = 10, LocalZ = 72, Weight = 1,
            Observations = [new DroneGcpObservation { PhotoId = "p0", FileName = "IMG_000.JPG", U = 100, V = 120 }]
        });
        gcps.Add(new DroneGcp
        {
            Id = "GCP2", GeoX = 60, GeoY = 40, GeoZ = 101, LocalX = 60, LocalY = 40, LocalZ = 73, Weight = 2,
            Observations =
            [
                new DroneGcpObservation { PhotoId = "p1", FileName = "IMG_001.JPG", U = 200, V = 180 },
                new DroneGcpObservation { PhotoId = "p2", FileName = "IMG_002.JPG", U = 210, V = 190 }
            ]
        });
        gcps.Add(new DroneGcp
        {
            Id = "CHK1", GeoX = 30, GeoY = 25, GeoZ = 100.5, LocalX = 30.2, LocalY = 25.1, LocalZ = 72.4,
            IsCheckPoint = true, Weight = 1
        });

        var dsm = MakeDemoDsm(30, 24, holeEvery: 7);
        var dsmB = MakeDemoDsm(30, 24, holeEvery: 11, zOffset: 0.35);
        string dir = Path.Combine(Path.GetTempPath(), "geoapp-drone-toolkit-smoke");
        Directory.CreateDirectory(dir);
        return new Context
        {
            Photos = photos,
            Cameras = cams,
            Sparse = sparse,
            Gcps = gcps,
            Footprints = foots,
            Dsm = dsm,
            DsmB = dsmB,
            ExportDir = dir
        };
    }

    private static Result Ok(DroneToolId id, string msg, string report = "", string? path = null,
        IReadOnlyList<DronePhoto>? photos = null,
        IReadOnlyList<DroneCameraPose>? cams = null,
        IReadOnlyList<DroneSparsePoint>? sparse = null,
        IReadOnlyList<(double X, double Y)>? poly = null) =>
        new()
        {
            Id = id, Ok = true, Message = msg, ReportText = report, ExportPath = path,
            Photos = photos, Cameras = cams, Sparse = sparse, Polygon = poly
        };

    private static Result Fail(DroneToolId id, string msg) =>
        new() { Id = id, Ok = false, Message = msg };

    private static Result FlightAltitudeStats(Context ctx)
    {
        var alts = ctx.Photos.Where(p => p.AltitudeM.HasValue).Select(p => p.AltitudeM!.Value).ToList();
        var camZ = ctx.Cameras.Where(c => c.Aligned).Select(c => c.Z).ToList();
        if (alts.Count == 0 && camZ.Count == 0)
            return Fail(DroneToolId.FlightAltitudeStats, "Brak wysokości GNSS/kamer.");
        var sb = new StringBuilder();
        sb.AppendLine("FLIGHT ALTITUDE STATS");
        if (alts.Count > 0)
        {
            sb.AppendLine($"GNSS n={alts.Count} μ={alts.Average().ToString("F2", Inv)} " +
                          $"min={alts.Min().ToString("F2", Inv)} max={alts.Max().ToString("F2", Inv)}");
        }
        if (camZ.Count > 0)
        {
            sb.AppendLine($"CamZ n={camZ.Count} μ={camZ.Average().ToString("F2", Inv)} " +
                          $"min={camZ.Min().ToString("F2", Inv)} max={camZ.Max().ToString("F2", Inv)}");
        }
        string msg = alts.Count > 0
            ? $"Alt GNSS μ={alts.Average():F1} m (n={alts.Count})."
            : $"Alt CamZ μ={camZ.Average():F1} m (n={camZ.Count}).";
        return Ok(DroneToolId.FlightAltitudeStats, msg, sb.ToString());
    }

    private static Result PerPhotoGsdEstimate(Context ctx)
    {
        if (ctx.Photos.Count == 0) return Fail(DroneToolId.PerPhotoGsdEstimate, "Brak zdjęć.");
        var sb = new StringBuilder();
        sb.AppendLine("GSD PER PHOTO [cm/px]");
        double sum = 0; int n = 0;
        foreach (var p in ctx.Photos)
        {
            double sw = p.SensorWidthMm ?? ctx.SensorWidthMm;
            double f = p.FocalLengthMm ?? ctx.FocalMm;
            int w = p.WidthPx > 0 ? p.WidthPx : ctx.ImageWidthPx;
            double h = p.AltitudeM ?? ctx.PlanAltitudeM;
            if (f <= 0 || w <= 0) continue;
            double gsdCm = h * (sw / f) / w * 100.0;
            sb.AppendLine($"{p.FileName}: {gsdCm.ToString("F2", Inv)}");
            sum += gsdCm; n++;
        }
        if (n == 0) return Fail(DroneToolId.PerPhotoGsdEstimate, "Brak danych do GSD.");
        return Ok(DroneToolId.PerPhotoGsdEstimate, $"GSD μ={sum / n:F2} cm/px ({n} zdjęć).", sb.ToString());
    }

    private static Result FootprintConvexHull(Context ctx)
    {
        var pts = new List<(double X, double Y)>();
        foreach (var f in ctx.Footprints)
        {
            foreach (var p in f.Corners) pts.Add((p.X, p.Y));
        }
        foreach (var c in ctx.Cameras.Where(c => c.Aligned))
            pts.Add((c.X, c.Y));
        if (pts.Count < 3) return Fail(DroneToolId.FootprintConvexHull, "Za mało punktów hull.");
        var hull = ConvexHull(pts);
        double area = PolygonArea(hull);
        var sb = new StringBuilder();
        sb.AppendLine($"CONVEX HULL vertices={hull.Count} area_m2={area.ToString("F1", Inv)}");
        foreach (var p in hull)
            sb.AppendLine($"{p.X.ToString("F3", Inv)},{p.Y.ToString("F3", Inv)}");
        return Ok(DroneToolId.FootprintConvexHull,
            $"Hull: {hull.Count} wierzch., A≈{area:F0} m².", sb.ToString(), poly: hull);
    }

    private static Result HeadingContinuityCheck(Context ctx)
    {
        var cams = ctx.Cameras.Where(c => c.Aligned).OrderBy(c => c.FileName).ToList();
        if (cams.Count < 2) return Fail(DroneToolId.HeadingContinuityCheck, "Potrzeba ≥2 kamer.");
        var sb = new StringBuilder();
        sb.AppendLine("HEADING CONTINUITY (Δyaw deg)");
        int jumps = 0;
        double maxJump = 0;
        for (int i = 1; i < cams.Count; i++)
        {
            double d = NormalizeAngle(cams[i].YawRad - cams[i - 1].YawRad) * 180 / Math.PI;
            if (Math.Abs(d) > 25) jumps++;
            maxJump = Math.Max(maxJump, Math.Abs(d));
            sb.AppendLine($"{cams[i - 1].FileName}→{cams[i].FileName}: {d.ToString("F1", Inv)}");
        }
        return Ok(DroneToolId.HeadingContinuityCheck,
            $"Heading: skoki>25° = {jumps}, max|Δ|={maxJump:F1}°.", sb.ToString());
    }

    private static Result PhotoIntervalStats(Context ctx)
    {
        var times = ctx.Photos.Where(p => p.CapturedAt.HasValue).Select(p => p.CapturedAt!.Value).OrderBy(t => t).ToList();
        if (times.Count < 2) return Fail(DroneToolId.PhotoIntervalStats, "Za mało znaczników czasu.");
        var dts = new List<double>();
        for (int i = 1; i < times.Count; i++)
            dts.Add((times[i] - times[i - 1]).TotalSeconds);
        dts.Sort();
        double med = dts[dts.Count / 2];
        var sb = new StringBuilder();
        sb.AppendLine($"PHOTO INTERVALS n={dts.Count}");
        sb.AppendLine($"mean={dts.Average().ToString("F2", Inv)} s median={med.ToString("F2", Inv)} s");
        sb.AppendLine($"min={dts.Min().ToString("F2", Inv)} max={dts.Max().ToString("F2", Inv)}");
        return Ok(DroneToolId.PhotoIntervalStats, $"Δt μ={dts.Average():F2} s (med={med:F2}).", sb.ToString());
    }

    private static Result GnssQualitySummary(Context ctx)
    {
        int n = ctx.Photos.Count;
        if (n == 0) return Fail(DroneToolId.GnssQualitySummary, "Brak zdjęć.");
        int gnss = ctx.Photos.Count(p => p.HasGnss);
        int exif = ctx.Photos.Count(p => p.HasExif);
        int both = ctx.Photos.Count(p => p.HasGnss && p.HasExif);
        int rej = ctx.Photos.Count(p => p.Rejected);
        var sb = new StringBuilder();
        sb.AppendLine("GNSS / EXIF QUALITY");
        sb.AppendLine($"photos={n} gnss={gnss} exif={exif} both={both} rejected={rej}");
        sb.AppendLine($"gnss_ratio={(gnss / (double)n).ToString("P1", Inv)}");
        return Ok(DroneToolId.GnssQualitySummary,
            $"GNSS {gnss}/{n} ({gnss * 100.0 / n:F0}%), EXIF {exif}/{n}.", sb.ToString());
    }

    private static Result DisableOutsideAabb(Context ctx)
    {
        if (ctx.Sparse.Count < 3 || ctx.Cameras.Count == 0)
            return Fail(DroneToolId.DisableOutsideAabb, "Potrzeba sparse + kamery.");
        double minX = ctx.Sparse.Min(p => p.X), maxX = ctx.Sparse.Max(p => p.X);
        double minY = ctx.Sparse.Min(p => p.Y), maxY = ctx.Sparse.Max(p => p.Y);
        double mx = (maxX - minX) * 0.05, my = (maxY - minY) * 0.05;
        minX -= mx; maxX += mx; minY -= my; maxY += my;
        var photos = ctx.Photos.Select(ClonePhoto).ToList();
        var byId = photos.ToDictionary(p => p.Id);
        int disabled = 0;
        foreach (var c in ctx.Cameras)
        {
            bool inside = c.X >= minX && c.X <= maxX && c.Y >= minY && c.Y <= maxY;
            if (!inside && byId.TryGetValue(c.PhotoId, out var p) && !p.Rejected)
            {
                p.Rejected = true;
                p.StatusNotes = "Disabled: outside sparse AABB";
                disabled++;
            }
        }
        return Ok(DroneToolId.DisableOutsideAabb,
            $"Disable AABB: odrzucono {disabled} kamer poza sparse.",
            photos: photos);
    }

    private static Result CameraModelGroupReport(Context ctx)
    {
        if (ctx.Photos.Count == 0) return Fail(DroneToolId.CameraModelGroupReport, "Brak zdjęć.");
        var groups = ctx.Photos.GroupBy(p => $"{p.Make}|{p.Model}|{p.ImagingKind}")
            .OrderByDescending(g => g.Count()).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("CAMERA MODEL GROUPS");
        foreach (var g in groups)
            sb.AppendLine($"{g.Key}: {g.Count()}");
        return Ok(DroneToolId.CameraModelGroupReport,
            $"Cam groups: {groups.Count} (top={groups[0].Count()}).", sb.ToString());
    }

    private static Result ExportCamerasBundle(Context ctx)
    {
        var cams = ctx.Cameras.Where(c => c.Aligned).ToList();
        if (cams.Count == 0) return Fail(DroneToolId.ExportCamerasBundle, "Brak wyrównanych kamer.");
        string dir = ctx.ExportDir ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "bundle_geoapp.out");
        var sb = new StringBuilder();
        sb.AppendLine("# Bundle file v0.3 (GeoAPP lite)");
        sb.AppendLine($"{cams.Count} {ctx.Sparse.Count}");
        foreach (var c in cams)
        {
            double f = 1000;
            sb.AppendLine($"{f.ToString(Inv)} 0 0"); // f k1 k2
            // R rows (yaw-only lite) + t
            double cy = Math.Cos(c.YawRad), sy = Math.Sin(c.YawRad);
            sb.AppendLine($"{cy.ToString(Inv)} {(-sy).ToString(Inv)} 0");
            sb.AppendLine($"{sy.ToString(Inv)} {cy.ToString(Inv)} 0");
            sb.AppendLine("0 0 1");
            sb.AppendLine($"{c.X.ToString(Inv)} {c.Y.ToString(Inv)} {c.Z.ToString(Inv)}");
        }
        File.WriteAllText(path, sb.ToString());
        return Ok(DroneToolId.ExportCamerasBundle, $"eksport kamer: {cams.Count} kamer → {Path.GetFileName(path)}.",
            path: path);
    }

    private static Result ExportCamerasJson(Context ctx)
    {
        var cams = ctx.Cameras.Where(c => c.Aligned).ToList();
        if (cams.Count == 0) return Fail(DroneToolId.ExportCamerasJson, "Brak wyrównanych kamer.");
        string dir = ctx.ExportDir ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "odm_cameras_geoapp.json");
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"cameras\": [");
        for (int i = 0; i < cams.Count; i++)
        {
            var c = cams[i];
            var photo = ctx.Photos.FirstOrDefault(p => p.Id == c.PhotoId);
            sb.Append("    {");
            sb.Append($"\"filename\":\"{Escape(c.FileName)}\",");
            sb.Append($"\"x\":{c.X.ToString(Inv)},\"y\":{c.Y.ToString(Inv)},\"z\":{c.Z.ToString(Inv)},");
            sb.Append($"\"yaw\":{c.YawRad.ToString(Inv)},\"pitch\":{c.PitchRad.ToString(Inv)},\"roll\":{c.RollRad.ToString(Inv)},");
            sb.Append($"\"width\":{photo?.WidthPx ?? 0},\"height\":{photo?.HeightPx ?? 0}");
            sb.Append(i + 1 < cams.Count ? "}," : "}");
            sb.AppendLine();
        }
        sb.AppendLine("  ]");
        sb.AppendLine("}");
        File.WriteAllText(path, sb.ToString());
        return Ok(DroneToolId.ExportCamerasJson, $"fotogrametria cams JSON: {cams.Count} → {Path.GetFileName(path)}.",
            path: path);
    }

    private static Result ScaleBarFromTwoGcps(Context ctx)
    {
        var ctrls = ctx.Gcps.Where(g => !g.IsCheckPoint).ToList();
        if (ctrls.Count < 2) return Fail(DroneToolId.ScaleBarFromTwoGcps, "Potrzeba ≥2 GCP kontrolnych.");
        var a = ctrls[0]; var b = ctrls[1];
        double geo = Dist3(a.GeoX, a.GeoY, a.GeoZ, b.GeoX, b.GeoY, b.GeoZ);
        double loc = (a.LocalX.HasValue && b.LocalX.HasValue)
            ? Dist3(a.LocalX!.Value, a.LocalY!.Value, a.LocalZ ?? 0, b.LocalX!.Value, b.LocalY!.Value, b.LocalZ ?? 0)
            : double.NaN;
        double scale = double.IsFinite(loc) && loc > 1e-6 ? geo / loc : 1.0;
        double err = double.IsFinite(loc) ? Math.Abs(geo - loc) : double.NaN;
        var sb = new StringBuilder();
        sb.AppendLine($"SCALE BAR {a.Id}–{b.Id}");
        sb.AppendLine($"geo_m={geo.ToString("F4", Inv)}");
        sb.AppendLine($"local_m={(double.IsFinite(loc) ? loc.ToString("F4", Inv) : "n/a")}");
        sb.AppendLine($"scale={scale.ToString("F6", Inv)} |Δ|={(double.IsFinite(err) ? err.ToString("F4", Inv) : "n/a")}");
        return Ok(DroneToolId.ScaleBarFromTwoGcps,
            $"Scale bar {a.Id}–{b.Id}: geo={geo:F3} m, |Δ|={(double.IsFinite(err) ? err.ToString("F3") : "n/a")} m.",
            sb.ToString());
    }

    private static Result MarkerProjectionTable(Context ctx)
    {
        if (ctx.Gcps.Count == 0) return Fail(DroneToolId.MarkerProjectionTable, "Brak GCP.");
        var sb = new StringBuilder();
        sb.AppendLine("MARKER PROJECTION TABLE");
        sb.AppendLine("id,role,obs,weight,geo_xyz");
        foreach (var g in ctx.Gcps)
        {
            string role = g.IsCheckPoint ? "check" : "control";
            sb.AppendLine($"{g.Id},{role},{g.Observations.Count},{g.Weight.ToString(Inv)}," +
                          $"{g.GeoX.ToString("F3", Inv)}/{g.GeoY.ToString("F3", Inv)}/{g.GeoZ.ToString("F3", Inv)}");
        }
        int obs = ctx.Gcps.Sum(g => g.Observations.Count);
        return Ok(DroneToolId.MarkerProjectionTable,
            $"Markery: {ctx.Gcps.Count} GCP, {obs} projekcji.", sb.ToString());
    }

    private static Result OptimizeCamerasGcpWeights(Context ctx)
    {
        var cams = ctx.Cameras.Where(c => c.Aligned).Select(CloneCam).ToList();
        var ctrls = ctx.Gcps.Where(g => !g.IsCheckPoint && g.LocalX.HasValue).ToList();
        if (cams.Count == 0 || ctrls.Count == 0)
            return Fail(DroneToolId.OptimizeCamerasGcpWeights, "Potrzeba kamer + GCP z LocalXYZ.");

        // Weighted centroid pull: shift cameras by mean weighted (geo-local) offset
        double wsum = 0, dx = 0, dy = 0, dz = 0;
        foreach (var g in ctrls)
        {
            double w = Math.Max(0.1, g.Weight);
            dx += w * (g.GeoX - g.LocalX!.Value);
            dy += w * (g.GeoY - g.LocalY!.Value);
            dz += w * (g.GeoZ - (g.LocalZ ?? 0));
            wsum += w;
        }
        dx /= wsum; dy /= wsum; dz /= wsum;
        foreach (var c in cams)
        {
            c.X += dx; c.Y += dy; c.Z += dz;
            c.ResidualPx = Math.Max(0.05, c.ResidualPx * 0.92);
        }
        var sparse = ctx.Sparse.Select(s => new DroneSparsePoint
        {
            X = s.X + dx, Y = s.Y + dy, Z = s.Z + dz,
            R = s.R, G = s.G, B = s.B, TrackLength = s.TrackLength
        }).ToList();
        return Ok(DroneToolId.OptimizeCamerasGcpWeights,
            $"GCP weights refine: Δ=({dx:F3},{dy:F3},{dz:F3}) m, wΣ={wsum:F1}.",
            cams: cams, sparse: sparse);
    }

    private static Result DemHoleFillRatio(Context ctx)
    {
        var dem = ctx.Dsm;
        if (dem is null || dem.Columns < 2) return Fail(DroneToolId.DemHoleFillRatio, "Brak DSM.");
        int total = dem.Columns * dem.Rows;
        int holes = 0, filled = 0;
        for (int r = 0; r < dem.Rows; r++)
        for (int c = 0; c < dem.Columns; c++)
        {
            if (dem.HasValue[r, c]) continue;
            holes++;
            // neighbor fill possible?
            bool can = false;
            for (int dr = -1; dr <= 1 && !can; dr++)
            for (int dc = -1; dc <= 1; dc++)
            {
                int rr = r + dr, cc = c + dc;
                if (rr < 0 || cc < 0 || rr >= dem.Rows || cc >= dem.Columns) continue;
                if (dem.HasValue[rr, cc]) { can = true; break; }
            }
            if (can) filled++;
        }
        double holeRatio = holes / (double)total;
        double fillable = holes == 0 ? 1 : filled / (double)holes;
        var sb = new StringBuilder();
        sb.AppendLine($"DEM HOLES total={total} holes={holes} fillable={filled}");
        sb.AppendLine($"hole_ratio={holeRatio.ToString("P2", Inv)} fillable_ratio={fillable.ToString("P2", Inv)}");
        return Ok(DroneToolId.DemHoleFillRatio,
            $"DEM holes: {holes}/{total} ({holeRatio:P1}), fillable {fillable:P0}.", sb.ToString());
    }

    private static Result ContourIntervalSuggest(Context ctx)
    {
        var dem = ctx.Dsm;
        if (dem is null) return Fail(DroneToolId.ContourIntervalSuggest, "Brak DSM.");
        double span = Math.Max(0.01, dem.MaxH - dem.MinH);
        double[] candidates = [0.1, 0.25, 0.5, 1, 2, 5, 10];
        double best = candidates[0];
        double bestScore = double.MaxValue;
        foreach (double c in candidates)
        {
            double lines = span / c;
            double score = Math.Abs(lines - 25); // target ~25 contours
            if (score < bestScore) { bestScore = score; best = c; }
        }
        return Ok(DroneToolId.ContourIntervalSuggest,
            $"Contour ΔH sugestia: {best:G} m (zakres Z={span:F2} m).",
            $"minH={dem.MinH.ToString("F3", Inv)}\nmaxH={dem.MaxH.ToString("F3", Inv)}\ninterval={best.ToString(Inv)}");
    }

    private static Result StockpileVolumeAabb(Context ctx)
    {
        var dem = ctx.Dsm;
        if (dem is null) return Fail(DroneToolId.StockpileVolumeAabb, "Brak DSM.");
        // base = min H of valid cells; volume = Σ (h-base)*cell²
        double baseH = dem.MinH;
        double cell2 = dem.CellSize * dem.CellSize;
        double vol = 0; int n = 0;
        for (int r = 0; r < dem.Rows; r++)
        for (int c = 0; c < dem.Columns; c++)
        {
            if (!dem.HasValue[r, c]) continue;
            vol += Math.Max(0, dem.Values[r, c] - baseH) * cell2;
            n++;
        }
        return Ok(DroneToolId.StockpileVolumeAabb,
            $"Stockpile V≈{vol:F1} m³ (base={baseH:F2}, cells={n}).",
            $"volume_m3={vol.ToString("F3", Inv)}\nbase_h={baseH.ToString("F3", Inv)}\ncells={n}");
    }

    private static Result TwoFlightDsmDiff(Context ctx)
    {
        var a = ctx.Dsm; var b = ctx.DsmB;
        if (a is null || b is null) return Fail(DroneToolId.TwoFlightDsmDiff, "Potrzeba DSM A i B.");
        int cols = Math.Min(a.Columns, b.Columns);
        int rows = Math.Min(a.Rows, b.Rows);
        var diffs = new List<double>();
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!a.HasValue[r, c] || !b.HasValue[r, c]) continue;
            diffs.Add(b.Values[r, c] - a.Values[r, c]);
        }
        if (diffs.Count == 0) return Fail(DroneToolId.TwoFlightDsmDiff, "Brak wspólnych komórek.");
        diffs.Sort();
        double mean = diffs.Average();
        double med = diffs[diffs.Count / 2];
        double rms = Math.Sqrt(diffs.Sum(d => d * d) / diffs.Count);
        return Ok(DroneToolId.TwoFlightDsmDiff,
            $"ΔDSM: μ={mean:F3} med={med:F3} RMS={rms:F3} m (n={diffs.Count}).",
            $"n={diffs.Count}\nmean={mean.ToString("F4", Inv)}\nmedian={med.ToString("F4", Inv)}\nrms={rms.ToString("F4", Inv)}");
    }

    private static Result RegionCropSession(Context ctx)
    {
        if (ctx.Sparse.Count < 5) return Fail(DroneToolId.RegionCropSession, "Za mało sparse.");
        double minX = ctx.Sparse.Min(p => p.X), maxX = ctx.Sparse.Max(p => p.X);
        double minY = ctx.Sparse.Min(p => p.Y), maxY = ctx.Sparse.Max(p => p.Y);
        // inset 10%
        double ix = (maxX - minX) * 0.1, iy = (maxY - minY) * 0.1;
        minX += ix; maxX -= ix; minY += iy; maxY -= iy;
        var sparse = ctx.Sparse.Where(p => p.X >= minX && p.X <= maxX && p.Y >= minY && p.Y <= maxY).ToList();
        var cams = ctx.Cameras.Where(c => c.X >= minX && c.X <= maxX && c.Y >= minY && c.Y <= maxY)
            .Select(CloneCam).ToList();
        return Ok(DroneToolId.RegionCropSession,
            $"Crop region: sparse {sparse.Count}/{ctx.Sparse.Count}, cam {cams.Count}/{ctx.Cameras.Count}.",
            sparse: sparse, cams: cams);
    }

    private static Result FlightPlanGsdPolish(Context ctx)
    {
        double h = ctx.PlanAltitudeM;
        double sw = ctx.SensorWidthMm;
        double f = ctx.FocalMm;
        int w = ctx.ImageWidthPx;
        int ih = ctx.ImageHeightPx > 0
            ? ctx.ImageHeightPx
            : (ctx.Photos.FirstOrDefault(p => p.HeightPx > 0)?.HeightPx ?? (int)(w * 0.75));
        double side = ctx.SideOverlapPct;
        double front = ctx.FrontOverlapPct;
        if (f <= 0 || w <= 0) return Fail(DroneToolId.FlightPlanGsdPolish, "Złe parametry kamery.");
        var plan = DroneFlightPlanner.PlanGrid(
            0, 0, Math.Max(40, w * 0.02), Math.Max(30, ih * 0.02), h,
            sideOverlapPct: side, frontOverlapPct: front,
            sensorWidthMm: sw, focalMm: f, imageWidthPx: w, imageHeightPx: ih);
        double gsdM = plan.GsdCm / 100.0;
        double footprintW = gsdM * w;
        double footprintH = gsdM * ih;
        double stepSide = footprintW * (1 - side / 100.0);
        double stepFront = footprintH * (1 - front / 100.0);
        var sb = new StringBuilder();
        sb.AppendLine("FLIGHT PLAN GSD");
        sb.AppendLine($"H={h.ToString(Inv)} sw={sw.ToString(Inv)} f={f.ToString(Inv)} W={w} Hpx={ih}");
        sb.AppendLine($"GSD_cm={plan.GsdCm.ToString("F3", Inv)}");
        sb.AppendLine($"footprint_m={footprintW.ToString("F2", Inv)} x {footprintH.ToString("F2", Inv)}");
        sb.AppendLine($"step_side_m={stepSide.ToString("F2", Inv)} step_front_m={stepFront.ToString("F2", Inv)}");
        sb.AppendLine($"overlap={side.ToString("F0", Inv)}/{front.ToString("F0", Inv)}");
        return Ok(DroneToolId.FlightPlanGsdPolish,
            $"Plan GSD≈{plan.GsdCm:F2} cm · krok {stepSide:F1}/{stepFront:F1} m ({side:F0}/{front:F0}%).", sb.ToString());
    }

    private static Result ThermalBandNote(Context ctx)
    {
        int thermal = ctx.Photos.Count(p =>
            p.ImagingKind == DroneImagingKind.Thermal ||
            (p.Model?.Contains("H20T", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (p.Model?.Contains("T", StringComparison.OrdinalIgnoreCase) ?? false) &&
            (p.Model?.Contains("H20", StringComparison.OrdinalIgnoreCase) ?? false));
        int ir = ctx.Photos.Count(p =>
            p.DetectedBand is DroneSpectralBandKind.Nir or DroneSpectralBandKind.RedEdge);
        var sb = new StringBuilder();
        sb.AppendLine($"THERMAL / IR NOTE thermal_like={thermal} nir_rededge={ir} total={ctx.Photos.Count}");
        foreach (var p in ctx.Photos.Where(p => p.ImagingKind == DroneImagingKind.Thermal).Take(8))
            sb.AppendLine($"  {p.FileName} {p.Model} {p.ImagingKind}");
        return Ok(DroneToolId.ThermalBandNote,
            $"Thermal/IR: thermal≈{thermal}, NIR/RE={ir} / {ctx.Photos.Count}.", sb.ToString());
    }

    private static Result MsIndexBatchSummary(Context ctx)
    {
        int withBands = ctx.Photos.Count(p => !string.IsNullOrWhiteSpace(p.BandSummary) ||
                                              p.DetectedBand != DroneSpectralBandKind.Unknown ||
                                              p.ImagingKind == DroneImagingKind.Multispectral);
        var stack = DroneMsIndexService.CreateSyntheticStack(32);
        var indices = DroneMsIndexService.AvailableIndices(stack).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"MS BATCH photos_with_bands={withBands} synthetic_indices={indices.Count}");
        foreach (var kind in indices)
        {
            var r = DroneMsIndexService.Compute(stack, kind);
            sb.AppendLine($"  {DroneMsIndexService.NameOf(kind)}: ok={r.Success} {r.Summary}");
        }
        return Ok(DroneToolId.MsIndexBatchSummary,
            $"MS batch: {indices.Count} indeksów (zdjęcia z pasmami={withBands}).", sb.ToString());
    }

    private static Result OrthoCutlineFootprints(Context ctx)
    {
        if (ctx.Footprints.Count == 0) return Fail(DroneToolId.OrthoCutlineFootprints, "Brak footprintów.");
        var lines = new List<string>();
        int segs = 0;
        foreach (var f in ctx.Footprints)
        {
            if (f.Corners.Count < 2) continue;
            for (int i = 0; i + 1 < f.Corners.Count; i++)
            {
                var a = f.Corners[i]; var b = f.Corners[i + 1];
                lines.Add($"{f.FileName},{a.X.ToString("F3", Inv)},{a.Y.ToString("F3", Inv)},{b.X.ToString("F3", Inv)},{b.Y.ToString("F3", Inv)}");
                segs++;
            }
            var f0 = f.Corners[0]; var fn = f.Corners[^1];
            lines.Add($"{f.FileName},{fn.X.ToString("F3", Inv)},{fn.Y.ToString("F3", Inv)},{f0.X.ToString("F3", Inv)},{f0.Y.ToString("F3", Inv)}");
            segs++;
        }
        string dir = ctx.ExportDir ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "ortho_cutlines.csv");
        File.WriteAllLines(path, new[] { "photo,x0,y0,x1,y1" }.Concat(lines));
        return Ok(DroneToolId.OrthoCutlineFootprints,
            $"Cutlines: {segs} segmentów z {ctx.Footprints.Count} footprintów.",
            path: path);
    }

    private static Result TiePointImageCountFilter(Context ctx)
    {
        if (ctx.Sparse.Count == 0) return Fail(DroneToolId.TiePointImageCountFilter, "Brak sparse.");
        const int minTrack = 3;
        var kept = ctx.Sparse.Where(p => p.TrackLength >= minTrack).ToList();
        return Ok(DroneToolId.TiePointImageCountFilter,
            $"Tie filter track≥{minTrack}: {kept.Count}/{ctx.Sparse.Count}.",
            sparse: kept);
    }

    private static Result CameraCalibChartsTxt(Context ctx)
    {
        if (ctx.Photos.Count == 0) return Fail(DroneToolId.CameraCalibChartsTxt, "Brak zdjęć.");
        var focals = ctx.Photos.Where(p => p.FocalLengthMm.HasValue).Select(p => p.FocalLengthMm!.Value).ToList();
        var residuals = ctx.Cameras.Where(c => c.Aligned).Select(c => c.ResidualPx).OrderBy(v => v).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("CAMERA CALIBRATION CHARTS (ASCII)");
        if (focals.Count > 0)
        {
            sb.AppendLine($"focal_mm μ={focals.Average().ToString("F3", Inv)} " +
                          $"[{focals.Min().ToString("F3", Inv)}–{focals.Max().ToString("F3", Inv)}]");
            sb.AppendLine(AsciiHist(focals.Select(f => f).ToList(), 8));
        }
        if (residuals.Count > 0)
        {
            sb.AppendLine($"reproj_px μ={residuals.Average().ToString("F3", Inv)} " +
                          $"p90={residuals[(int)(residuals.Count * 0.9)].ToString("F3", Inv)}");
            sb.AppendLine(AsciiHist(residuals, 8));
        }
        // distortion stubs
        int withDist = ctx.Photos.Count(p => p.DistortionK1.HasValue || p.DistortionK2.HasValue);
        sb.AppendLine($"photos_with_distortion_coeffs={withDist}");
        string dir = ctx.ExportDir ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "camera_calib_charts.txt");
        File.WriteAllText(path, sb.ToString());
        return Ok(DroneToolId.CameraCalibChartsTxt,
            $"Calib charts TXT ({focals.Count} f, {residuals.Count} residua).",
            sb.ToString(), path);
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static HeightGrid MakeDemoDsm(int cols, int rows, int holeEvery, double zOffset = 0)
    {
        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        double min = double.MaxValue, max = double.MinValue;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if ((r * cols + c) % holeEvery == 0) { has[r, c] = false; continue; }
            double h = 100 + 0.05 * c + 0.02 * r + Math.Sin(c * 0.3) + zOffset;
            values[r, c] = h;
            has[r, c] = true;
            min = Math.Min(min, h);
            max = Math.Max(max, h);
        }
        return new HeightGrid
        {
            OriginX = 0, OriginY = 0, CellSize = 1,
            Columns = cols, Rows = rows,
            Values = values, HasValue = has,
            MinH = min, MaxH = max, Source = "demo"
        };
    }

    private static DronePhoto ClonePhoto(DronePhoto p) => new()
    {
        Id = p.Id, FilePath = p.FilePath, FileName = p.FileName,
        WidthPx = p.WidthPx, HeightPx = p.HeightPx,
        FocalLengthMm = p.FocalLengthMm, SensorWidthMm = p.SensorWidthMm,
        HasExif = p.HasExif, HasGnss = p.HasGnss,
        LatitudeDeg = p.LatitudeDeg, LongitudeDeg = p.LongitudeDeg, AltitudeM = p.AltitudeM,
        CapturedAt = p.CapturedAt, Make = p.Make, Model = p.Model,
        ImagingKind = p.ImagingKind, BandSummary = p.BandSummary,
        DetectedBand = p.DetectedBand, Rejected = p.Rejected, StatusNotes = p.StatusNotes
    };

    private static DroneCameraPose CloneCam(DroneCameraPose c) => new()
    {
        PhotoId = c.PhotoId, FileName = c.FileName,
        X = c.X, Y = c.Y, Z = c.Z,
        YawRad = c.YawRad, PitchRad = c.PitchRad, RollRad = c.RollRad,
        Aligned = c.Aligned, MatchCount = c.MatchCount, ResidualPx = c.ResidualPx
    };

    private static double Dist3(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        double dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static double NormalizeAngle(double a)
    {
        while (a > Math.PI) a -= 2 * Math.PI;
        while (a < -Math.PI) a += 2 * Math.PI;
        return a;
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string AsciiHist(List<double> values, int bins)
    {
        if (values.Count == 0) return "(empty)";
        double lo = values.Min(), hi = values.Max();
        double span = Math.Max(1e-9, hi - lo);
        var counts = new int[bins];
        foreach (double v in values)
        {
            int b = Math.Clamp((int)((v - lo) / span * bins), 0, bins - 1);
            counts[b]++;
        }
        int maxC = Math.Max(1, counts.Max());
        var sb = new StringBuilder();
        for (int i = 0; i < bins; i++)
        {
            int bars = (int)Math.Round(counts[i] * 20.0 / maxC);
            sb.AppendLine($"  [{i}] {new string('#', bars)} {counts[i]}");
        }
        return sb.ToString().TrimEnd();
    }

    private static List<(double X, double Y)> ConvexHull(List<(double X, double Y)> pts)
    {
        var sorted = pts.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (sorted.Count <= 2) return sorted;
        var lower = new List<(double X, double Y)>();
        foreach (var p in sorted)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0) lower.RemoveAt(lower.Count - 1);
            lower.Add(p);
        }
        var upper = new List<(double X, double Y)>();
        for (int i = sorted.Count - 1; i >= 0; i--)
        {
            var p = sorted[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0) upper.RemoveAt(upper.Count - 1);
            upper.Add(p);
        }
        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower;
    }

    private static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) =>
        (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    private static double PolygonArea(IReadOnlyList<(double X, double Y)> ring)
    {
        if (ring.Count < 3) return 0;
        double a = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            var p = ring[i];
            var q = ring[(i + 1) % ring.Count];
            a += p.X * q.Y - q.X * p.Y;
        }
        return Math.Abs(a) * 0.5;
    }
}
