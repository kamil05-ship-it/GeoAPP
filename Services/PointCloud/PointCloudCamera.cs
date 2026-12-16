using System;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>Kamera orbitalna z frustuem (FOV + near/far) pod culling i projekcję.</summary>
public sealed class PointCloudCamera
{
    public double TargetX { get; set; }
    public double TargetY { get; set; }
    public double TargetZ { get; set; }
    public double Distance { get; set; } = 50;
    public double Yaw { get; set; } = 0.6;
    public double Pitch { get; set; } = 0.45;
    public double FovYDegrees { get; set; } = 55;
    public double Near { get; set; } = 0.05;
    public double Far { get; set; } = 5000;
    public int ViewportWidth { get; set; } = 800;
    public int ViewportHeight { get; set; } = 600;

    public void Fit(PointCloudBounds bounds, double padding = 1.25)
    {
        if (!bounds.IsValid) return;
        TargetX = bounds.CenterX;
        TargetY = bounds.CenterY;
        TargetZ = bounds.CenterZ;
        // Cap distance so absurd diagonals (IMU timestamp-as-X ≈ 1e10 m) do not push Near
        // into the 1e8 m range and empty the viewport.
        double diag = Math.Min(bounds.Diagonal, PointCloudBounds.AbsurdDiagonalMeters);
        Distance = Math.Clamp(Math.Max(1.0, diag * padding * 0.55), 1.0, 1e7);
        Far = Math.Clamp(Math.Max(Distance * 20, diag * 10), Distance * 2, 5e7);
        Near = Math.Clamp(Distance * 0.0005, 0.01, Math.Max(0.05, Distance * 0.01));
    }

    /// <summary>Orto z góry (nadir): Pitch≈max, Yaw=0 — czysty top-down jak FLAI/MANUAL map.</summary>
    public void FitTopDown(PointCloudBounds bounds, double padding = 1.35)
    {
        Fit(bounds, padding);
        Yaw = 0;
        Pitch = 1.45; // clamp max in Orbit — nearly straight down (+Z up)
        // Prefer XY extent for distance so the whole footprint fills the view.
        if (bounds.IsValid)
        {
            double xy = Math.Max(bounds.MaxX - bounds.MinX, bounds.MaxY - bounds.MinY);
            if (xy > 1 && xy < PointCloudBounds.AbsurdDiagonalMeters)
                Distance = Math.Clamp(xy * padding * 0.65, 1.0, 1e7);
        }
    }

    public void Orbit(double dYaw, double dPitch)
    {
        Yaw += dYaw;
        Pitch = Math.Clamp(Pitch + dPitch, -1.45, 1.45);
    }

    public void Pan(double dxPixels, double dyPixels)
    {
        GetBasis(out _, out _, out _, out var rightX, out var rightY, out var rightZ, out var upX, out var upY, out var upZ);
        double scale = Distance * 0.0025;
        TargetX -= (rightX * dxPixels + upX * dyPixels) * scale;
        TargetY -= (rightY * dxPixels + upY * dyPixels) * scale;
        TargetZ -= (rightZ * dxPixels + upZ * dyPixels) * scale;
    }

    public void Zoom(double factor)
    {
        Distance = Math.Clamp(Distance * factor, 0.05, 1e7);
    }

    public void GetEye(out double ex, out double ey, out double ez)
    {
        double cp = Math.Cos(Pitch), sp = Math.Sin(Pitch);
        double cy = Math.Cos(Yaw), sy = Math.Sin(Yaw);
        ex = TargetX + Distance * cp * cy;
        ey = TargetY + Distance * cp * sy;
        ez = TargetZ + Distance * sp;
    }

    public void GetBasis(out double fx, out double fy, out double fz,
        out double rx, out double ry, out double rz,
        out double ux, out double uy, out double uz)
    {
        GetEye(out double ex, out double ey, out double ez);
        fx = TargetX - ex;
        fy = TargetY - ey;
        fz = TargetZ - ez;
        Normalize(ref fx, ref fy, ref fz);

        // world up ~ Z
        Cross(fx, fy, fz, 0, 0, 1, out rx, out ry, out rz);
        if (rx * rx + ry * ry + rz * rz < 1e-10)
            Cross(fx, fy, fz, 0, 1, 0, out rx, out ry, out rz);
        Normalize(ref rx, ref ry, ref rz);
        Cross(rx, ry, rz, fx, fy, fz, out ux, out uy, out uz);
        Normalize(ref ux, ref uy, ref uz);
    }

    public void GetFrustumPlanes(Span<double> planes)
    {
        // 6 planes * 4 coeffs (nx,ny,nz,d) where nx*x+ny*y+nz*z+d >= 0 is inside
        if (planes.Length < 24) throw new ArgumentException("Need 24 doubles for frustum planes.");

        GetEye(out double ex, out double ey, out double ez);
        GetBasis(out double fx, out double fy, out double fz,
            out double rx, out double ry, out double rz,
            out double ux, out double uy, out double uz);

        double aspect = ViewportHeight <= 0 ? 1 : ViewportWidth / (double)ViewportHeight;
        double tanHalf = Math.Tan(FovYDegrees * Math.PI / 360.0);
        double nh = Near * tanHalf;
        double nw = nh * aspect;

        // near center
        double ncx = ex + fx * Near;
        double ncy = ey + fy * Near;
        double ncz = ez + fz * Near;
        SetPlane(planes, 0, fx, fy, fz, -(fx * ncx + fy * ncy + fz * ncz)); // near

        double fcx = ex + fx * Far;
        double fcy = ey + fy * Far;
        double fcz = ez + fz * Far;
        SetPlane(planes, 1, -fx, -fy, -fz, -(-fx * fcx - fy * fcy - fz * fcz)); // far

        // left / right / top / bottom via plane through eye and edges
        // left normal = normalize(cross(nearLeftEdgeDir? better: combine)
        double lfx = fx * Near + ux * 0 - rx * nw;
        double lfy = fy * Near + uy * 0 - ry * nw;
        double lfz = fz * Near + uz * 0 - rz * nw;
        Cross(ux, uy, uz, lfx, lfy, lfz, out double lnx, out double lny, out double lnz);
        Normalize(ref lnx, ref lny, ref lnz);
        SetPlane(planes, 2, lnx, lny, lnz, -(lnx * ex + lny * ey + lnz * ez));

        double rfx = fx * Near + rx * nw;
        double rfy = fy * Near + ry * nw;
        double rfz = fz * Near + rz * nw;
        Cross(rfx, rfy, rfz, ux, uy, uz, out double rnx, out double rny, out double rnz);
        Normalize(ref rnx, ref rny, ref rnz);
        SetPlane(planes, 3, rnx, rny, rnz, -(rnx * ex + rny * ey + rnz * ez));

        double tfx = fx * Near + ux * nh;
        double tfy = fy * Near + uy * nh;
        double tfz = fz * Near + uz * nh;
        Cross(rx, ry, rz, tfx, tfy, tfz, out double tnx, out double tny, out double tnz);
        Normalize(ref tnx, ref tny, ref tnz);
        SetPlane(planes, 4, tnx, tny, tnz, -(tnx * ex + tny * ey + tnz * ez));

        double bfx = fx * Near - ux * nh;
        double bfy = fy * Near - uy * nh;
        double bfz = fz * Near - uz * nh;
        Cross(bfx, bfy, bfz, rx, ry, rz, out double bnx, out double bny, out double bnz);
        Normalize(ref bnx, ref bny, ref bnz);
        SetPlane(planes, 5, bnx, bny, bnz, -(bnx * ex + bny * ey + bnz * ez));
    }

    public bool ProjectWorld(double x, double y, double z, out float sx, out float sy, out float depth)
    {
        GetEye(out double ex, out double ey, out double ez);
        GetBasis(out double fx, out double fy, out double fz,
            out double rx, out double ry, out double rz,
            out double ux, out double uy, out double uz);

        double dx = x - ex, dy = y - ey, dz = z - ez;
        double camZ = dx * fx + dy * fy + dz * fz;
        if (camZ <= Near || camZ >= Far)
        {
            sx = sy = depth = 0;
            return false;
        }

        double camX = dx * rx + dy * ry + dz * rz;
        double camY = dx * ux + dy * uy + dz * uz;
        double aspect = ViewportHeight <= 0 ? 1 : ViewportWidth / (double)ViewportHeight;
        double tanHalf = Math.Tan(FovYDegrees * Math.PI / 360.0);
        double ndcX = camX / (camZ * tanHalf * aspect);
        double ndcY = camY / (camZ * tanHalf);
        sx = (float)((ndcX * 0.5 + 0.5) * ViewportWidth);
        sy = (float)((1.0 - (ndcY * 0.5 + 0.5)) * ViewportHeight);
        depth = (float)camZ;
        return sx >= -2 && sy >= -2 && sx <= ViewportWidth + 2 && sy <= ViewportHeight + 2;
    }

    private static void SetPlane(Span<double> planes, int index, double nx, double ny, double nz, double d)
    {
        int o = index * 4;
        planes[o] = nx;
        planes[o + 1] = ny;
        planes[o + 2] = nz;
        planes[o + 3] = d;
    }

    private static void Cross(double ax, double ay, double az, double bx, double by, double bz,
        out double cx, out double cy, out double cz)
    {
        cx = ay * bz - az * by;
        cy = az * bx - ax * bz;
        cz = ax * by - ay * bx;
    }

    private static void Normalize(ref double x, ref double y, ref double z)
    {
        double len = Math.Sqrt(x * x + y * y + z * z);
        if (len < 1e-12)
        {
            x = 0; y = 0; z = 1;
            return;
        }
        x /= len; y /= len; z /= len;
    }
}
