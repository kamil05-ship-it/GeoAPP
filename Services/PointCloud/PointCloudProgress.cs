using System;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>Pomocnicze raportowanie postępu jobów chmury (+ ETA z manuala / wall-clock).</summary>
public static class PointCloudProgress
{
    public static void Report(
        IProgress<PointCloudJobProgress>? progress,
        string message,
        double fraction,
        string stage = "",
        double? etaSeconds = null)
    {
        progress?.Report(PointCloudJobProgress.Of(message, fraction, stage, etaSeconds));
    }

    /// <summary>
    /// Raport z ETA: preferuj <paramref name="manualRemainingSec"/> z <see cref="JobEtaManual"/>,
    /// zblenduj z tempem gdy podano elapsed.
    /// </summary>
    public static void ReportWithEta(
        IProgress<PointCloudJobProgress>? progress,
        string message,
        double fraction,
        string stage,
        double? manualRemainingSec,
        double elapsedSeconds = 0)
    {
        if (progress is null) return;
        double? eta = null;
        if (manualRemainingSec is double || elapsedSeconds > 0)
            eta = JobEtaManual.Blend(manualRemainingSec, elapsedSeconds, fraction);
        progress.Report(PointCloudJobProgress.Of(message, fraction, stage, eta));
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

    /// <summary>Mostek string → job (smoke / probe): tylko Message, fraction nieznany.</summary>
    public static IProgress<string> AsStringProgress(IProgress<PointCloudJobProgress>? job) =>
        new Progress<string>(msg =>
        {
            if (job is null || string.IsNullOrWhiteSpace(msg)) return;
            job.Report(PointCloudJobProgress.Of(msg, 0, "log"));
        });

    /// <summary>Mostek job → string (legacy Assemble/probe callers).</summary>
    public static IProgress<PointCloudJobProgress>? FromString(IProgress<string>? text) =>
        text is null
            ? null
            : new Progress<PointCloudJobProgress>(p =>
            {
                if (!string.IsNullOrWhiteSpace(p.Message))
                    text.Report(p.Message);
            });
}
