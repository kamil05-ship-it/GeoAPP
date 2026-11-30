using System;

namespace GeoAPP.Models.PointCloud;

/// <summary>Podobieństwo 3D (Umeyama): p' = s · R · p + t.</summary>
public readonly struct SimilarityTransform3D
{
    public double Scale { get; init; }
    public double Tx { get; init; }
    public double Ty { get; init; }
    public double Tz { get; init; }
    /// <summary>Macierz rotacji 3×3, wierszami: R00..R02, R10..R12, R20..R22.</summary>
    public double R00 { get; init; }
    public double R01 { get; init; }
    public double R02 { get; init; }
    public double R10 { get; init; }
    public double R11 { get; init; }
    public double R12 { get; init; }
    public double R20 { get; init; }
    public double R21 { get; init; }
    public double R22 { get; init; }
    public double Rmse { get; init; }
    public int PairCount { get; init; }
    public bool AllowScale { get; init; }

    public static SimilarityTransform3D Identity => new()
    {
        Scale = 1,
        R00 = 1, R11 = 1, R22 = 1,
        AllowScale = true
    };

    public void Apply(double x, double y, double z, out double ox, out double oy, out double oz)
    {
        double sx = Scale * (R00 * x + R01 * y + R02 * z) + Tx;
        double sy = Scale * (R10 * x + R11 * y + R12 * z) + Ty;
        double sz = Scale * (R20 * x + R21 * y + R22 * z) + Tz;
        ox = sx;
        oy = sy;
        oz = sz;
    }

    public TrajectoryPose ToApproximatePose(string label = "georef")
    {
        // ekstrakcja yaw/pitch/roll z R (przybliżenie — do logów / trajektorii)
        double yaw = Math.Atan2(R10, R00);
        double pitch = Math.Atan2(-R20, Math.Sqrt(R21 * R21 + R22 * R22));
        double roll = Math.Atan2(R21, R22);
        return new TrajectoryPose
        {
            X = Tx, Y = Ty, Z = Tz, Yaw = yaw, Pitch = pitch, Roll = roll, Label = label
        };
    }

    public string Summary =>
        $"Helmert3D{(AllowScale ? "" : " rigid")}: s={Scale:F8}, Tx={Tx:F3}, Ty={Ty:F3}, Tz={Tz:F3}, " +
        $"RMSE={Rmse:F4} m, n={PairCount}";
}
