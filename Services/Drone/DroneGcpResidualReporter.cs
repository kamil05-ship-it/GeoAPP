using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Raport residuali GCP (wzorzec Metashape marker accuracy table) — RMSE XYZ, CE90/LE90-lite, histogram.
/// </summary>
public static class DroneGcpResidualReporter
{
    public static DroneGcpResidualReport Build(
        DroneGcpBundleResult? bundle,
        IReadOnlyList<DroneGcp>? gcps = null)
    {
        var residuals = bundle?.Residuals?.ToList() ?? new List<DroneGcpResidual>();
        if (residuals.Count == 0 && gcps is { Count: > 0 } && bundle is { Success: true })
        {
            // Fall back: zeros if bundle has no residual rows (should be rare)
            foreach (var g in gcps)
            {
                residuals.Add(new DroneGcpResidual
                {
                    Id = g.Id,
                    IsCheckPoint = g.IsCheckPoint,
                    ObservationCount = g.Observations.Count
                });
            }
        }

        if (residuals.Count == 0)
        {
            return new DroneGcpResidualReport
            {
                Success = false,
                Summary = "Brak residuali GCP — uruchom Georef.",
                ReportText = "Brak residuali GCP."
            };
        }

        var ctrl = residuals.Where(r => !r.IsCheckPoint).ToList();
        var check = residuals.Where(r => r.IsCheckPoint).ToList();

        double Rmse(IEnumerable<double> vals)
        {
            var arr = vals.ToList();
            if (arr.Count == 0) return 0;
            return Math.Sqrt(arr.Average(v => v * v));
        }

        var src = ctrl.Count > 0 ? ctrl : residuals;
        double rmseX = Rmse(src.Select(r => r.DeltaX));
        double rmseY = Rmse(src.Select(r => r.DeltaY));
        double rmseZ = Rmse(src.Select(r => r.DeltaZ));
        double rmse3 = Rmse(src.Select(r => r.Delta3D));
        double checkRmse = check.Count > 0 ? Rmse(check.Select(r => r.Delta3D)) : 0;
        double max3 = residuals.Max(r => r.Delta3D);

        // CE90 / LE90 lite from sorted planar / vertical absolute residuals
        double ce90 = Percentile(src.Select(r => Math.Sqrt(r.DeltaX * r.DeltaX + r.DeltaY * r.DeltaY)), 0.90);
        double le90 = Percentile(src.Select(r => Math.Abs(r.DeltaZ)), 0.90);

        var hist = BuildHistogram(residuals.Select(r => r.Delta3D).ToList());

        var sb = new StringBuilder();
        sb.AppendLine("=== Raport residuali GCP (Metashape-inspired) ===");
        sb.AppendLine($"Data: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"CTRL={ctrl.Count} · CHECK={check.Count} · łącznie={residuals.Count}");
        sb.AppendLine();
        sb.AppendLine("Statystyki CTRL (lub all jeśli brak CTRL):");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"  RMSE X={rmseX:F4} m  Y={rmseY:F4} m  Z={rmseZ:F4} m  3D={rmse3:F4} m"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"  CE90≈{ce90:F4} m  LE90≈{le90:F4} m  max Δ3D={max3:F4} m"));
        if (check.Count > 0)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  CHECK RMSE 3D={checkRmse:F4} m"));
        sb.AppendLine();
        sb.AppendLine("Histogram |Δ3D|:");
        foreach (var (bucket, count) in hist)
            sb.AppendLine($"  {bucket,-16} {count,4}");
        sb.AppendLine();
        sb.AppendLine("Id           Role     ΔX[m]    ΔY[m]    ΔZ[m]    Δ3D[m]  #obs");
        foreach (var r in residuals.OrderBy(x => x.IsCheckPoint).ThenBy(x => x.Id))
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{r.Id,-12} {(r.IsCheckPoint ? "CHECK" : "CTRL"),-6} {r.DeltaX,8:F4} {r.DeltaY,8:F4} {r.DeltaZ,8:F4} {r.Delta3D,8:F4}  {r.ObservationCount,3}"));
        }

        if (bundle is not null && !string.IsNullOrWhiteSpace(bundle.Summary))
        {
            sb.AppendLine();
            sb.AppendLine("Bundle: " + bundle.Summary);
        }

        return new DroneGcpResidualReport
        {
            Success = true,
            ControlCount = ctrl.Count,
            CheckCount = check.Count,
            RmseX = rmseX,
            RmseY = rmseY,
            RmseZ = rmseZ,
            Rmse3D = rmse3,
            CheckRmse3D = checkRmse,
            Ce90M = ce90,
            Le90M = le90,
            MaxDelta3D = max3,
            Residuals = residuals,
            Histogram3D = hist,
            Summary =
                $"GCP residuals · CTRL {ctrl.Count} RMSE3D={rmse3:F3} m · CE90={ce90:F3} · LE90={le90:F3}" +
                (check.Count > 0 ? $" · CHECK={checkRmse:F3} m" : ""),
            ReportText = sb.ToString()
        };
    }

    public static async Task ExportAsync(
        DroneGcpResidualReport report, string directory, CancellationToken ct = default)
    {
        Directory.CreateDirectory(directory);
        string txt = Path.Combine(directory, "gcp-residual-report.txt");
        await File.WriteAllTextAsync(txt, report.ReportText, Encoding.UTF8, ct).ConfigureAwait(false);

        string csv = Path.Combine(directory, "gcp-residual-report.csv");
        await using (var w = new StreamWriter(csv, false, Encoding.UTF8))
        {
            await w.WriteLineAsync("id,role,dx_m,dy_m,dz_m,d3d_m,obs").ConfigureAwait(false);
            foreach (var r in report.Residuals)
            {
                ct.ThrowIfCancellationRequested();
                await w.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{r.Id},{(r.IsCheckPoint ? "CHECK" : "CTRL")},{r.DeltaX:F6},{r.DeltaY:F6},{r.DeltaZ:F6},{r.Delta3D:F6},{r.ObservationCount}"))
                    .ConfigureAwait(false);
            }
        }

        string summary = Path.Combine(directory, "gcp-residual-summary.csv");
        string body =
            "metric,value\n" +
            FormattableString.Invariant($"control_count,{report.ControlCount}\n") +
            FormattableString.Invariant($"check_count,{report.CheckCount}\n") +
            FormattableString.Invariant($"rmse_x_m,{report.RmseX:F6}\n") +
            FormattableString.Invariant($"rmse_y_m,{report.RmseY:F6}\n") +
            FormattableString.Invariant($"rmse_z_m,{report.RmseZ:F6}\n") +
            FormattableString.Invariant($"rmse_3d_m,{report.Rmse3D:F6}\n") +
            FormattableString.Invariant($"check_rmse_3d_m,{report.CheckRmse3D:F6}\n") +
            FormattableString.Invariant($"ce90_m,{report.Ce90M:F6}\n") +
            FormattableString.Invariant($"le90_m,{report.Le90M:F6}\n") +
            FormattableString.Invariant($"max_d3d_m,{report.MaxDelta3D:F6}\n");
        await File.WriteAllTextAsync(summary, body, ct).ConfigureAwait(false);
    }

    private static double Percentile(IEnumerable<double> values, double p)
    {
        var sorted = values.OrderBy(v => v).ToList();
        if (sorted.Count == 0) return 0;
        double idx = Math.Clamp(p, 0, 1) * (sorted.Count - 1);
        int lo = (int)Math.Floor(idx);
        int hi = Math.Min(sorted.Count - 1, lo + 1);
        double t = idx - lo;
        return sorted[lo] * (1 - t) + sorted[hi] * t;
    }

    private static List<(string Bucket, int Count)> BuildHistogram(List<double> deltas)
    {
        var edges = new[] { 0.01, 0.02, 0.05, 0.10, 0.25, 0.50, 1.0, double.PositiveInfinity };
        var labels = new[]
        {
            "<0.01 m", "0.01–0.02 m", "0.02–0.05 m", "0.05–0.10 m",
            "0.10–0.25 m", "0.25–0.50 m", "0.50–1.0 m", "≥1.0 m"
        };
        var counts = new int[edges.Length];
        foreach (double d in deltas)
        {
            double a = Math.Abs(d);
            for (int i = 0; i < edges.Length; i++)
            {
                if (a < edges[i] || i == edges.Length - 1)
                {
                    counts[i]++;
                    break;
                }
            }
        }
        var list = new List<(string, int)>();
        for (int i = 0; i < labels.Length; i++)
            list.Add((labels[i], counts[i]));
        return list;
    }
}
