using System;

namespace GeoAPP.Models.PointCloud;

/// <summary>Poza trajektorii (MLS/LIO) — translacja + yaw/pitch/roll w radianach.</summary>
public sealed class TrajectoryPose
{
    public double Time { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Z { get; init; }
    public double Yaw { get; init; }
    public double Pitch { get; init; }
    public double Roll { get; init; }
    public string Label { get; init; } = "";

    public void TransformPoint(double px, double py, double pz, out double ox, out double oy, out double oz)
    {
        double cy = Math.Cos(Yaw), sy = Math.Sin(Yaw);
        double cp = Math.Cos(Pitch), sp = Math.Sin(Pitch);
        double cr = Math.Cos(Roll), sr = Math.Sin(Roll);

        // R = Rz(yaw) * Ry(pitch) * Rx(roll)
        double r00 = cy * cp;
        double r01 = cy * sp * sr - sy * cr;
        double r02 = cy * sp * cr + sy * sr;
        double r10 = sy * cp;
        double r11 = sy * sp * sr + cy * cr;
        double r12 = sy * sp * cr - cy * sr;
        double r20 = -sp;
        double r21 = cp * sr;
        double r22 = cp * cr;

        ox = r00 * px + r01 * py + r02 * pz + X;
        oy = r10 * px + r11 * py + r12 * pz + Y;
        oz = r20 * px + r21 * py + r22 * pz + Z;
    }
}
