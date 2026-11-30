namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Postęp długiego joba chmury (import / pipeline / georef / oktree).
/// Fraction ∈ [0,1]; Message — status dla UI i logu.
/// </summary>
public readonly record struct PointCloudJobProgress(string Message, double Fraction, string Stage = "")
{
    public double ClampedFraction => Fraction < 0 ? 0 : Fraction > 1 ? 1 : Fraction;

    public string PercentLabel => $"{ClampedFraction * 100:0}%";

    public static PointCloudJobProgress Of(string message, double fraction, string stage = "") =>
        new(message, fraction, stage);
}
