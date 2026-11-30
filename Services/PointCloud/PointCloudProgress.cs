using System;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>Pomocnicze raportowanie postępu jobów chmury.</summary>
public static class PointCloudProgress
{
    public static void Report(IProgress<PointCloudJobProgress>? progress, string message, double fraction, string stage = "")
    {
        progress?.Report(PointCloudJobProgress.Of(message, fraction, stage));
    }

    public static IProgress<PointCloudLoadProgress> AdaptLoad(IProgress<PointCloudJobProgress>? job)
    {
        return new Progress<PointCloudLoadProgress>(p =>
        {
            if (job is null) return;
            job.Report(PointCloudJobProgress.Of(
                $"Wczytano {p.PointsLoaded:N0} pkt ({p.Fraction:P0}) — {System.IO.Path.GetFileName(p.Path)}",
                p.Fraction,
                "import"));
        });
    }
}
