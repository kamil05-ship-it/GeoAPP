namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Postęp długiego joba chmury (import / pipeline / georef / oktree / klasyfikacja).
/// Fraction ∈ [0,1]; Message — status dla UI i logu.
/// EtaSeconds — opcjonalny szacunek pozostałego czasu (null = nieznany).
/// </summary>
public readonly record struct PointCloudJobProgress(
    string Message,
    double Fraction,
    string Stage = "",
    double? EtaSeconds = null)
{
    public double ClampedFraction => Fraction < 0 ? 0 : Fraction > 1 ? 1 : Fraction;

    public string PercentLabel => $"{ClampedFraction * 100:0}%";

    public string ProgressWithEtaLabel
    {
        get
        {
            if (EtaSeconds is null || EtaSeconds < 0 || ClampedFraction >= 0.999)
                return PercentLabel;
            return $"{PercentLabel} · ETA {FormatEta(EtaSeconds.Value)}";
        }
    }

    public static PointCloudJobProgress Of(
        string message, double fraction, string stage = "", double? etaSeconds = null) =>
        new(message, fraction, stage, etaSeconds);

    public static string FormatEta(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
            return "—";
        if (seconds < 1) return "<1s";
        if (seconds < 60) return $"{seconds:0}s";
        if (seconds < 3600) return $"{(int)(seconds / 60)}m {((int)seconds % 60)}s";
        int h = (int)(seconds / 3600);
        int m = (int)((seconds % 3600) / 60);
        return $"{h}h {m}m";
    }
}
