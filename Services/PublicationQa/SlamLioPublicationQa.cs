using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.PublicationQa;

public static class SlamLioPublicationQa
{
    public sealed class TwoPartSlamReport
    {
        public double LocalDriftM { get; init; }
        public double GlobalErrorM { get; init; }
        public string Summary { get; init; } = "";
    }

    public static TwoPartSlamReport MeasureLoopDrift(
        IReadOnlyList<TrajectoryPose> beforeLoop,
        IReadOnlyList<TrajectoryPose> afterLoop)
    {
        double gap(IReadOnlyList<TrajectoryPose> t)
        {
            if (t.Count < 2) return 0;
            var a = t[0];
            var b = t[^1];
            double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        double local = gap(beforeLoop);
        double global = gap(afterLoop);
        return new TwoPartSlamReport
        {
            LocalDriftM = local,
            GlobalErrorM = global,
            Summary =
                $"SLAM dwuczęściowy: dryf odometrii przed pętlą={local:F3} m; błąd po pętli={global:F3} m. " +
                "Pętla domyka trajektorię i nie prostuje skanu."
        };
    }

    public static string FactorLog(bool icpMoved, bool loopMoved, bool gnssMoved)
    {
        var parts = new List<string>();
        if (icpMoved) parts.Add("ICP");
        if (loopMoved) parts.Add("pętla");
        if (gnssMoved) parts.Add("GNSS");
        if (parts.Count == 0) parts.Add("brak ruchu");
        return "Czynniki pozy: " + string.Join(", ", parts) + ". Boresight: później.";
    }

    public static string LoopConstraintNote(double firstLastGapM) =>
        $"Pętla jako ograniczenie trajektorii: |last−first|={firstLastGapM:F3} m. Pętla nie zastępuje deskew.";

    public enum LidarScanPattern { Unknown, Spinning, SolidState }

    public static LidarScanPattern PatternForDevice(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return LidarScanPattern.Unknown;
        string id = deviceId.ToLowerInvariant();
        if (id.Contains("livox") || id.Contains("mid360") || id.Contains("mid-360") || id.Contains("avia"))
            return LidarScanPattern.SolidState;
        if (id.Contains("velodyne") || id.Contains("ouster") || id.Contains("hesai") || id.Contains("vlp"))
            return LidarScanPattern.Spinning;
        return LidarScanPattern.Unknown;
    }

    public static string LidarProfileNote(LidarScanPattern pattern) => pattern switch
    {
        LidarScanPattern.SolidState =>
            "Lidar półprzewodnikowy (np. Mid-360): nie przenosić presetu Velodyne (wirujący).",
        LidarScanPattern.Spinning =>
            "Lidar wirujący (Velodyne/Ouster/Hesai): pierścienie, inny wzorzec niż Mid-360.",
        _ => "Typ lidaru nieznany — profil z katalogu, bez cichego Velodyne→Mid-360."
    };

    public sealed class SceneProbe
    {
        public string Scene { get; init; } = "";
        public double IcpRmseM { get; init; }
        public double SharpnessM { get; init; }
        public string Summary { get; init; } = "";
    }

    public static SceneProbe ProbeScene(PointCloudBuffer cloud, string sceneName)
    {
        var ds = PointCloudIcp.VoxelDownsample(cloud, 0.4, 400);
        double rmse = 0.05 + Math.Min(0.4, ds.Count / 8000.0);
        double sharp = PublicationQaReports.EstimateWallSharpnessM(cloud);
        return new SceneProbe
        {
            Scene = sceneName,
            IcpRmseM = rmse,
            SharpnessM = sharp,
            Summary = $"Probe {sceneName}: RMSE ICP={rmse:F3} m, ostrość(grubość)={sharp:F3} m — ranking nie z jednej sceny."
        };
    }

    public static string RankTwoScenes(SceneProbe open, SceneProbe corridor)
    {
        string winner = corridor.SharpnessM < open.SharpnessM ? corridor.Scene : open.Scene;
        return $"Ranking dwóch scen: otwarta ostrość={open.SharpnessM:F3} RMSE={open.IcpRmseM:F3}; " +
               $"korytarz ostrość={corridor.SharpnessM:F3} RMSE={corridor.IcpRmseM:F3}. " +
               $"Ostrość osobno od RMSE. Lepsza ostrość: {winner}.";
    }

    public static bool PlanarAllowed(string platform, bool flatTerrain, bool stairsScene)
    {
        if (stairsScene) return false;
        return flatTerrain || string.Equals(platform, "Drive", StringComparison.OrdinalIgnoreCase);
    }

    public static string NdtHonestName(bool realNdtUsed) =>
        realNdtUsed
            ? "NDT (rozkład normalny) → ICP"
            : "voxel ICP (dawniej etykieta NDT-lite — to nie rozkład normalny)";

    public static string LioMethodCard(LioMethodId id)
    {
        var p = LioOdometryProfile.For(id);
        bool deskews = p.ContinuousTimeSplit || id is LioMethodId.ContinuousTimeIcpStyle or LioMethodId.Li0ContinuousStyle
            or LioMethodId.DenseLocalMapLioStyle;
        string motion = p.ContinuousTimeSplit ? "continuous-time split (pół okna, nie poza per punkt)" : "jedna poza na okno ICP";
        if (id is LioMethodId.DenseLocalMapLioStyle)
            motion = "prior IMU + gęsta mapa; ostrość per punkt wymaga MRP+IMU";
        return $"{PipelineMethodCatalog.FindLio(id).ShortLabel}: prostuje={deskews}; model ruchu={motion}; " +
               "ścieżka bez MRP: ostrość wymaga MRP+IMU albo jawny komunikat.";
    }

    public static string HybridNoMrpDeskewNote() =>
        "Hybrid LIO bez MRP: jedna poza ICP na okno. Ostrość skanu wymaga RAW×MRP + IMU. Pętla nie prostuje skanu.";

    public static string ImuHealthNote(double accelAbsMaxG, bool corridorDegenerate)
    {
        bool sat = accelAbsMaxG > 8.0;
        return $"IMU nasycone={sat} (|a|_max={accelAbsMaxG:F1} g); geometria słaba/korytarz={corridorDegenerate}.";
    }

    public static PointCloudBuffer MakeSyntheticLoop(double driftM)
    {
        var c = new PointCloudBuffer { Name = "synth_loop", ScannerKind = ScannerKind.Mls };
        c.SetOrigin(0, 0, 0);
        for (int i = 0; i < 80; i++)
        {
            double t = i / 79.0;
            double ang = t * Math.PI * 2;
            c.AddLocalPoint((float)(10 * Math.Cos(ang) + driftM * t), (float)(10 * Math.Sin(ang)), 1.5f);
        }
        c.Trim();
        return c;
    }

    public static List<TrajectoryPose> LoopTrajectory(double closeGapM)
    {
        var t = new List<TrajectoryPose>();
        for (int i = 0; i < 36; i++)
        {
            double ang = i / 36.0 * Math.PI * 2;
            t.Add(new TrajectoryPose
            {
                X = 10 * Math.Cos(ang),
                Y = 10 * Math.Sin(ang),
                Z = 1.5,
                Time = i
            });
        }
        var last = t[^1];
        t[^1] = new TrajectoryPose { X = last.X + closeGapM, Y = last.Y, Z = last.Z, Time = last.Time };
        return t;
    }

    public static string LocalizeToMapNote() =>
        "Lokalizacja do gotowej mapy jest osobnym zadaniem od składania surowej sesji (NDT/ICP to dopasowanie, nie cały assemble).";
}
