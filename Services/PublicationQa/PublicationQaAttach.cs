using System.Collections.Generic;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.PublicationQa;

public static class PublicationQaAttach
{
    public static PointCloudProcessingResult WithReports(PointCloudProcessingResult result, PointCloudBuffer source)
    {
        var log = new List<string>(result.LogLines);
        var card = PublicationQaReports.BuildMlsSessionCard(
            hasLidar: true,
            hasImu: source.HasTime,
            hasGnss: false,
            hasImage: source.HasRgb,
            poseSource: result.ScannerKind == ScannerKind.Mls ? "LIO/MRP" : result.ScannerKind.ToString(),
            colorSource: source.HasRgb ? "RGB w chmurze" : "brak",
            controlSource: "GCP/GNSS jeśli podane");
        log.Add(card.Summary);
        var dens = PublicationQaReports.MeasureDensityAndCoverage(result.AlignedCloud);
        log.Add(dens.Summary);
        log.Add(PublicationQaReports.ProfileFor("City").Summary);
        log.Add(SlamLioPublicationQa.LioMethodCard(result.LioMethod ?? LioMethodId.GeoAppHybrid));
        log.Add(SlamLioPublicationQa.HybridNoMrpDeskewNote());
        log.Add(SlamLioPublicationQa.LoopConstraintNote(FirstLast(result)));
        log.Add("Raport: najpierw prostowanie, potem graf.");
        if (result.ScannerKind == ScannerKind.Als)
        {
            log.Add(VehicleAlsUasQa.AlsModeNote(source.HasStation));
            foreach (var m in VehicleAlsUasQa.KeepStripMetadata(source, "project"))
                log.Add(m.Summary);
            log.Add(VehicleAlsUasQa.DensityMapBeforeDsm(result.AlignedCloud));
            log.Add(VehicleAlsUasQa.DtmFilterReport("SMRF*/Hybrid", 1.0, 2.0));
        }
        if (result.ScannerKind == ScannerKind.Tls)
        {
            log.Add(NdtAndTlsRegistration.HonestMetricName("GICP / point-to-plane"));
            log.Add("TLS: import wielu plików = stanowiska (kanał Station); klastry tylko przy jednej chmurze.");
            log.Add("Kolejność TLS: zgrubne złożenie (NDT/global) → ICP / point-to-plane.");
        }
        log.Add(VehicleAlsUasQa.ClassificationOrderNote(PublicationQaReports.CloudLooksSharp(result.AlignedCloud, 0.40)));
        return new PointCloudProcessingResult
        {
            AlignedCloud = result.AlignedCloud,
            Trajectory = result.Trajectory,
            ScannerKind = result.ScannerKind,
            Summary = result.Summary + " · QA publikacji",
            Rmse = result.Rmse,
            StationCount = result.StationCount,
            LogLines = log,
            LioMethod = result.LioMethod,
            SlamMethod = result.SlamMethod,
            LioDisplayName = result.LioDisplayName,
            SlamDisplayName = result.SlamDisplayName,
            RefineRejected = result.RefineRejected
        };
    }

    static double FirstLast(PointCloudProcessingResult r)
    {
        if (r.Trajectory.Count < 2) return 0;
        var a = r.Trajectory[0];
        var b = r.Trajectory[^1];
        double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
        return System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}
