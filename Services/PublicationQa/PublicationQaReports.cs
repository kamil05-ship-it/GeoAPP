using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using GeoAPP.Services.Monitoring;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.PublicationQa;

/// <summary>
/// Raporty i bramki z checklisty publikacji (punkty [kod+syntetyka]).
/// Bez F:, bez 0193, bez zmiany jednostek stempli.
/// </summary>
public static class PublicationQaReports
{
    public enum StreamRole { Pose, Color, Control }

    public sealed class MlsSessionCard
    {
        public List<(string Stream, StreamRole Role, string Note)> Streams { get; init; } = [];
        public string Summary { get; init; } = "";
    }

    public static MlsSessionCard BuildMlsSessionCard(
        bool hasLidar, bool hasImu, bool hasGnss, bool hasImage,
        string poseSource, string colorSource, string controlSource)
    {
        var streams = new List<(string, StreamRole, string)>();
        if (hasLidar) streams.Add(("lidar", StreamRole.Pose, "geometria / odometria"));
        if (hasImu) streams.Add(("IMU", StreamRole.Pose, "prostowanie i prior pozy"));
        if (hasGnss) streams.Add(("GNSS", StreamRole.Control, "kontrola / georef, nie kolor"));
        if (hasImage) streams.Add(("obraz", StreamRole.Color, "kolor po ostrej chmurze"));
        var sb = new StringBuilder();
        sb.Append($"Karta sesji MLS: poza={poseSource}; kolor={colorSource}; kontrola={controlSource}. ");
        foreach (var s in streams)
            sb.Append($"{s.Item1}→{s.Item2}; ");
        return new MlsSessionCard { Streams = streams, Summary = sb.ToString().Trim() };
    }

    public sealed class DensityCoverageReport
    {
        public double MeanDensityPerM2 { get; init; }
        public double HoleFraction { get; init; }
        public double WallThicknessM { get; init; }
        public string DefectKind { get; init; } = "";
        public string Summary { get; init; } = "";
    }

    public static DensityCoverageReport MeasureDensityAndCoverage(
        PointCloudBuffer cloud, double cellM = 0.5, double wallAxisX = 10.0)
    {
        if (cloud.Count == 0)
            return new DensityCoverageReport { Summary = "pusta chmura", DefectKind = "empty" };

        var b = cloud.Bounds;
        int cols = Math.Max(1, (int)Math.Ceiling(Math.Max(0.1, b.SizeX) / cellM));
        int rows = Math.Max(1, (int)Math.Ceiling(Math.Max(0.1, b.SizeY) / cellM));
        var occ = new int[rows, cols];
        double minX = b.MinX, minY = b.MinY;
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            int c = Math.Clamp((int)((x - minX) / cellM), 0, cols - 1);
            int r = Math.Clamp((int)((y - minY) / cellM), 0, rows - 1);
            occ[r, c]++;
        }
        int filled = 0, holes = 0, cells = rows * cols;
        double densSum = 0;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (occ[r, c] == 0) holes++;
            else { filled++; densSum += occ[r, c] / (cellM * cellM); }
        }

        // Local wall thickness: median XY scatter inside occupied cells (not scene width).
        var cellPts = new Dictionary<(int, int), List<(float x, float y)>>();
        for (int i = 0; i < cloud.Count; i++)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            int c = Math.Clamp((int)((x - minX) / cellM), 0, cols - 1);
            int r = Math.Clamp((int)((y - minY) / cellM), 0, rows - 1);
            var key = (r, c);
            if (!cellPts.TryGetValue(key, out var list))
            {
                list = [];
                cellPts[key] = list;
            }
            list.Add((cloud.X[i], cloud.Y[i]));
        }
        var thicks = new List<double>();
        foreach (var kv in cellPts)
        {
            if (kv.Value.Count < 8) continue;
            float minx = kv.Value[0].x, maxx = minx, miny = kv.Value[0].y, maxy = miny;
            foreach (var p in kv.Value)
            {
                if (p.x < minx) minx = p.x; if (p.x > maxx) maxx = p.x;
                if (p.y < miny) miny = p.y; if (p.y > maxy) maxy = p.y;
            }
            thicks.Add(Math.Min(maxx - minx, maxy - miny));
        }
        thicks.Sort();
        double thickness = thicks.Count > 0 ? thicks[thicks.Count / 2] : 0;
        double holeFrac = cells > 0 ? holes / (double)cells : 1;
        double meanD = filled > 0 ? densSum / filled : 0;
        string kind = holeFrac > 0.25 ? "dziura"
            : thickness > 0.25 ? "gruba-sciana"
            : "cienka-sciana";
        return new DensityCoverageReport
        {
            MeanDensityPerM2 = meanD,
            HoleFraction = holeFrac,
            WallThicknessM = thickness,
            DefectKind = kind,
            Summary =
                $"Gęstość {meanD:F0} pkt/m² · luki {holeFrac:P0} · grubość ściany {thickness:F3} m · defekt={kind} " +
                $"(osobno od ostrości; oś≈{wallAxisX:F1})"
        };
    }

    public sealed class AcquisitionProfile
    {
        public required string Name { get; init; }
        public double MinDensityPerM2 { get; init; }
        public string PoseSource { get; init; } = "GNSS";
        public string Summary { get; init; } = "";
    }

    public static AcquisitionProfile ProfileFor(string name) => name switch
    {
        "ForestCanopy" or "las" or "okap" => new AcquisitionProfile
        {
            Name = "ForestCanopy",
            MinDensityPerM2 = 40,
            PoseSource = "SLAM",
            Summary = "Las/okap: GNSS nie jest wzorcem; poza ze SLAM; niższy próg gęstości koron."
        },
        "Indoor" or "wnetrze" => new AcquisitionProfile
        {
            Name = "Indoor",
            MinDensityPerM2 = 200,
            PoseSource = "SLAM",
            Summary = "Wnętrze: SLAM, wysoka gęstość, PlanarMotionIcp wyłączone (schody)."
        },
        "Vehicle" or "pojazd" => new AcquisitionProfile
        {
            Name = "Vehicle",
            MinDensityPerM2 = 80,
            PoseSource = "GNSS+LIO",
            Summary = "Pojazd: dłuższe okna, mocniejszy GNSS, prior ruchu jazdy."
        },
        _ => new AcquisitionProfile
        {
            Name = "City",
            MinDensityPerM2 = 120,
            PoseSource = "GNSS",
            Summary = "Miasto: GNSS+LIO, gęstość elewacji, ocena ostrości ścian."
        }
    };

    public sealed class PlatformMotionProfile
    {
        public required string Name { get; init; }
        public bool PlanarMotion { get; init; }
        public double ImuPrior { get; init; }
        public string Summary { get; init; } = "";
    }

    public static PlatformMotionProfile MotionFor(string platform) => platform switch
    {
        "Drive" or "jazda" or "Vehicle" => new PlatformMotionProfile
        {
            Name = "Drive", PlanarMotion = true, ImuPrior = 0.85,
            Summary = "Jazda: model planarny na płaskim terenie, dłuższe okna, GNSS."
        },
        "Boat" or "lodz" => new PlatformMotionProfile
        {
            Name = "Boat", PlanarMotion = false, ImuPrior = 0.55,
            Summary = "Łódź: 6-DOF, słaby GNSS, filtr wody; nie przenosić presetu handheld."
        },
        _ => new PlatformMotionProfile
        {
            Name = "Walk", PlanarMotion = false, ImuPrior = 0.75,
            Summary = "Chód: 6-DOF (schody/budynek), bez założenia płaskiego gruntu."
        }
    };

    public sealed class MlsExportQuality
    {
        public string ControlPoints { get; init; } = "";
        public string QualityProcedure { get; init; } = "";
        public string Summary { get; init; } = "";
    }

    public static MlsExportQuality BuildMlsExport(string controlPoints, string procedure) =>
        new()
        {
            ControlPoints = string.IsNullOrWhiteSpace(controlPoints) ? "(brak — uzupełnij punkty kontrolne)" : controlPoints,
            QualityProcedure = string.IsNullOrWhiteSpace(procedure) ? "(brak opisu procedury jakości)" : procedure,
            Summary = $"Eksport MLS: GCP=[{controlPoints}] · procedura=[{procedure}]"
        };

    public sealed class ColorizeGate
    {
        public bool Allowed { get; init; }
        public string Reason { get; init; } = "";
    }

    public static ColorizeGate CheckColorizeReadiness(
        bool boresightKnown, bool manualMode, bool cloudSharpEnough)
    {
        if (!cloudSharpEnough)
            return new ColorizeGate { Allowed = false, Reason = "Kolor po ostrej chmurze — ostrość jeszcze niepotwierdzona." };
        if (!boresightKnown && !manualMode)
            return new ColorizeGate { Allowed = false, Reason = "Brak znanego ustawienia lidar–kamera i brak trybu ręcznego." };
        return new ColorizeGate
        {
            Allowed = true,
            Reason = manualMode && !boresightKnown
                ? "Tryb ręczny: kolor nie poprawia geometrii."
                : "Boresight znany; kolor po geometrii."
        };
    }

    public static double EstimateWallSharpnessM(PointCloudBuffer cloud)
    {
        var d = MeasureDensityAndCoverage(cloud);
        return d.WallThicknessM;
    }

    public static bool CloudLooksSharp(PointCloudBuffer cloud, double maxThicknessM = 0.20) =>
        EstimateWallSharpnessM(cloud) <= maxThicknessM;
}
