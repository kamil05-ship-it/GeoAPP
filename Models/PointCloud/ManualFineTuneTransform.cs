using System;

namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Ręczna poprawka sztywna po automatycznym wyrównaniu (translate + rotate).
/// Pivot = punkt wokół którego obracamy (zwykle centroid ruchomej chmury / target kamery).
/// </summary>
public sealed class ManualFineTuneTransform
{
    public double Tx { get; set; }
    public double Ty { get; set; }
    public double Tz { get; set; }
    public double Yaw { get; set; }
    public double Pitch { get; set; }
    public double Roll { get; set; }
    public double PivotX { get; set; }
    public double PivotY { get; set; }
    public double PivotZ { get; set; }

    public bool IsIdentity =>
        Math.Abs(Tx) + Math.Abs(Ty) + Math.Abs(Tz) < 1e-12 &&
        Math.Abs(Yaw) + Math.Abs(Pitch) + Math.Abs(Roll) < 1e-12;

    public void ResetTranslationRotation()
    {
        Tx = Ty = Tz = 0;
        Yaw = Pitch = Roll = 0;
    }

    public void Apply(double x, double y, double z, out double ox, out double oy, out double oz)
    {
        // obrót wokół pivota, potem translacja
        double lx = x - PivotX, ly = y - PivotY, lz = z - PivotZ;
        PointCloudCameraMath.ApplyEuler(lx, ly, lz, Yaw, Pitch, Roll, out double rx, out double ry, out double rz);
        ox = rx + PivotX + Tx;
        oy = ry + PivotY + Ty;
        oz = rz + PivotZ + Tz;
    }

    public string Summary =>
        $"Ręcznie: T=({Tx:F3},{Ty:F3},{Tz:F3}) m, " +
        $"R=({Yaw * 180 / Math.PI:F2}°,{Pitch * 180 / Math.PI:F2}°,{Roll * 180 / Math.PI:F2}°)";
}

/// <summary>Wspólna matematyka Euler bez zależności od silnika renderu.</summary>
internal static class PointCloudCameraMath
{
    public static void ApplyEuler(double x, double y, double z, double yaw, double pitch, double roll,
        out double ox, out double oy, out double oz)
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
        double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        double cr = Math.Cos(roll), sr = Math.Sin(roll);
        double r00 = cy * cp;
        double r01 = cy * sp * sr - sy * cr;
        double r02 = cy * sp * cr + sy * sr;
        double r10 = sy * cp;
        double r11 = sy * sp * sr + cy * cr;
        double r12 = sy * sp * cr - cy * sr;
        double r20 = -sp;
        double r21 = cp * sr;
        double r22 = cp * cr;
        ox = r00 * x + r01 * y + r02 * z;
        oy = r10 * x + r11 * y + r12 * z;
        oz = r20 * x + r21 * y + r22 * z;
    }
}
