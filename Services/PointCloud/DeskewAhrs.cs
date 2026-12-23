using System;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Madgwick IMU AHRS + quaternion SLERP for RAW×MRP deskew.
/// Gyro in rad/s; accelerometer in g (unit gravity). Full 6DoF orientation.
/// </summary>
internal static class DeskewAhrs
{
    public readonly struct Quat
    {
        public readonly double W, X, Y, Z;
        public Quat(double w, double x, double y, double z)
        {
            W = w; X = x; Y = y; Z = z;
        }

        public Quat Normalized()
        {
            double n = Math.Sqrt(W * W + X * X + Y * Y + Z * Z);
            if (n < 1e-18) return new Quat(1, 0, 0, 0);
            return new Quat(W / n, X / n, Y / n, Z / n);
        }

        public Quat Conjugate() => new(W, -X, -Y, -Z);

        public static Quat operator *(Quat a, Quat b) => new(
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z,
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W);
    }

    public static Quat FromRigid(PointCloudIcp.RigidTransform t)
    {
        double r00 = t.R00, r01 = t.R01, r02 = t.R02;
        double r10 = t.R10, r11 = t.R11, r12 = t.R12;
        double r20 = t.R20, r21 = t.R21, r22 = t.R22;
        if (!t.HasMatrix)
        {
            var rebuilt = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                t.Yaw, t.Pitch, t.Roll, t.Tx, t.Ty, t.Tz);
            r00 = rebuilt.R00; r01 = rebuilt.R01; r02 = rebuilt.R02;
            r10 = rebuilt.R10; r11 = rebuilt.R11; r12 = rebuilt.R12;
            r20 = rebuilt.R20; r21 = rebuilt.R21; r22 = rebuilt.R22;
        }

        double trace = r00 + r11 + r22;
        double w, x, y, z;
        if (trace > 0)
        {
            double s = Math.Sqrt(trace + 1.0) * 2.0;
            w = 0.25 * s;
            x = (r21 - r12) / s;
            y = (r02 - r20) / s;
            z = (r10 - r01) / s;
        }
        else if (r00 > r11 && r00 > r22)
        {
            double s = Math.Sqrt(1.0 + r00 - r11 - r22) * 2.0;
            w = (r21 - r12) / s;
            x = 0.25 * s;
            y = (r01 + r10) / s;
            z = (r02 + r20) / s;
        }
        else if (r11 > r22)
        {
            double s = Math.Sqrt(1.0 + r11 - r00 - r22) * 2.0;
            w = (r02 - r20) / s;
            x = (r01 + r10) / s;
            y = 0.25 * s;
            z = (r12 + r21) / s;
        }
        else
        {
            double s = Math.Sqrt(1.0 + r22 - r00 - r11) * 2.0;
            w = (r10 - r01) / s;
            x = (r02 + r20) / s;
            y = (r12 + r21) / s;
            z = 0.25 * s;
        }
        return new Quat(w, x, y, z).Normalized();
    }

    public static PointCloudIcp.RigidTransform ToRigid(Quat q, double tx, double ty, double tz)
    {
        q = q.Normalized();
        double w = q.W, x = q.X, y = q.Y, z = q.Z;
        double xx = x * x, yy = y * y, zz = z * z;
        double xy = x * y, xz = x * z, yz = y * z;
        double wx = w * x, wy = w * y, wz = w * z;
        return PointCloudIcp.RigidTransform.FromMatrixRows(
            [1 - 2 * (yy + zz), 2 * (xy - wz), 2 * (xz + wy), tx],
            [2 * (xy + wz), 1 - 2 * (xx + zz), 2 * (yz - wx), ty],
            [2 * (xz - wy), 2 * (yz + wx), 1 - 2 * (xx + yy), tz]);
    }

    public static Quat Slerp(Quat a, Quat b, double u)
    {
        u = Math.Clamp(u, 0.0, 1.0);
        a = a.Normalized();
        b = b.Normalized();
        double dot = a.W * b.W + a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        if (dot < 0)
        {
            b = new Quat(-b.W, -b.X, -b.Y, -b.Z);
            dot = -dot;
        }
        if (dot > 0.9995)
        {
            return new Quat(
                a.W + (b.W - a.W) * u,
                a.X + (b.X - a.X) * u,
                a.Y + (b.Y - a.Y) * u,
                a.Z + (b.Z - a.Z) * u).Normalized();
        }
        dot = Math.Clamp(dot, -1.0, 1.0);
        double theta = Math.Acos(dot);
        double s = Math.Sin(theta);
        double wa = Math.Sin((1.0 - u) * theta) / s;
        double wb = Math.Sin(u * theta) / s;
        return new Quat(
            a.W * wa + b.W * wb,
            a.X * wa + b.X * wb,
            a.Y * wa + b.Y * wb,
            a.Z * wa + b.Z * wb).Normalized();
    }

    /// <summary>SLERP rotation + linear translation. Shortest-path quaternion cover.</summary>
    public static PointCloudIcp.RigidTransform SlerpRigid(
        PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b, double u)
    {
        u = Math.Clamp(u, 0.0, 1.0);
        var q = Slerp(FromRigid(a), FromRigid(b), u);
        return ToRigid(q, a.Tx + (b.Tx - a.Tx) * u, a.Ty + (b.Ty - a.Ty) * u, a.Tz + (b.Tz - a.Tz) * u);
    }

    public static double RotationAngleRad(PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b)
    {
        var qa = FromRigid(a);
        var qb = FromRigid(b);
        double dot = Math.Abs(qa.W * qb.W + qa.X * qb.X + qa.Y * qb.Y + qa.Z * qb.Z);
        dot = Math.Clamp(dot, 0.0, 1.0);
        return 2.0 * Math.Acos(dot);
    }

    /// <summary>
    /// One Madgwick IMU step. Gyro rad/s; accel any consistent unit (normalized internally).
    /// </summary>
    public static Quat MadgwickUpdate(
        Quat q, double gx, double gy, double gz, double ax, double ay, double az, double dt, double beta)
    {
        q = q.Normalized();
        double q0 = q.W, q1 = q.X, q2 = q.Y, q3 = q.Z;

        double qDot0 = 0.5 * (-q1 * gx - q2 * gy - q3 * gz);
        double qDot1 = 0.5 * (q0 * gx + q2 * gz - q3 * gy);
        double qDot2 = 0.5 * (q0 * gy - q1 * gz + q3 * gx);
        double qDot3 = 0.5 * (q0 * gz + q1 * gy - q2 * gx);

        double a2 = ax * ax + ay * ay + az * az;
        if (a2 > 1e-12)
        {
            double recip = 1.0 / Math.Sqrt(a2);
            ax *= recip; ay *= recip; az *= recip;

            double _2q0 = 2.0 * q0, _2q1 = 2.0 * q1, _2q2 = 2.0 * q2, _2q3 = 2.0 * q3;
            double _4q0 = 4.0 * q0, _4q1 = 4.0 * q1, _4q2 = 4.0 * q2;
            double _8q1 = 8.0 * q1, _8q2 = 8.0 * q2;
            double q0q0 = q0 * q0, q1q1 = q1 * q1, q2q2 = q2 * q2, q3q3 = q3 * q3;

            double s0 = _4q0 * q2q2 + _2q2 * ax + _4q0 * q1q1 - _2q1 * ay;
            double s1 = _4q1 * q3q3 - _2q3 * ax + 4.0 * q0q0 * q1 - _2q0 * ay - _4q1 + _8q1 * q1q1 + _8q1 * q2q2 + _4q1 * az;
            double s2 = 4.0 * q0q0 * q2 + _2q0 * ax + _4q2 * q3q3 - _2q3 * ay - _4q2 + _8q2 * q1q1 + _8q2 * q2q2 + _4q2 * az;
            double s3 = 4.0 * q1q1 * q3 - _2q1 * ax + 4.0 * q2q2 * q3 - _2q2 * ay;
            double sn = s0 * s0 + s1 * s1 + s2 * s2 + s3 * s3;
            if (sn > 1e-18)
            {
                recip = 1.0 / Math.Sqrt(sn);
                s0 *= recip; s1 *= recip; s2 *= recip; s3 *= recip;
                qDot0 -= beta * s0;
                qDot1 -= beta * s1;
                qDot2 -= beta * s2;
                qDot3 -= beta * s3;
            }
        }

        q0 += qDot0 * dt;
        q1 += qDot1 * dt;
        q2 += qDot2 * dt;
        q3 += qDot3 * dt;
        return new Quat(q0, q1, q2, q3).Normalized();
    }
}
