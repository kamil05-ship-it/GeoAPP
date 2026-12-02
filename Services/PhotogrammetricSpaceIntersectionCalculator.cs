using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Fotogrametryczne wcięcie przestrzenne: przecięcie promieni obrazowych z znanym EO/IO
/// (środek kamery + ωφκ lub R, f, punkt główny; opcjonalnie Brown–Conrady).
/// </summary>
public static class PhotogrammetricSpaceIntersectionCalculator
{
    public readonly record struct Distortion(
        double K1 = 0,
        double K2 = 0,
        double K3 = 0,
        double P1 = 0,
        double P2 = 0);

    /// <summary>
    /// Jedna wiązka obrazowa. Współrzędne obrazu w tej samej jednostce co f i (cx,cy)
    /// (mm lub px — byle konsekwentnie).
    /// </summary>
    public readonly record struct ImageRay(
        string Name,
        double CameraX,
        double CameraY,
        double CameraZ,
        /// <summary>ω [rad] — obrót wokół X obiektu.</summary>
        double OmegaRadians,
        /// <summary>φ [rad] — obrót wokół Y.</summary>
        double PhiRadians,
        /// <summary>κ [rad] — obrót wokół Z.</summary>
        double KappaRadians,
        double Focal,
        double PrincipalX,
        double PrincipalY,
        double ImageX,
        double ImageY,
        Distortion? Distortion = null,
        /// <summary>Opcjonalna macierz kamery→obiekt 3×3 (row-major 9); gdy podana, zastępuje ωφκ.</summary>
        double[]? RotationCameraToObject = null,
        double Weight = 1.0);

    public readonly record struct RayResidual(
        string Name,
        double PerpendicularDistanceMeters,
        double ImageResidualApprox);

    public readonly record struct Result(
        double X,
        double Y,
        double Z,
        double Sigma0,
        int RayCount,
        int Redundancy,
        double Mx,
        double My,
        double Mz,
        double Mp,
        double RmsPerpendicularMeters,
        IReadOnlyList<RayResidual> Residuals,
        string Protocol,
        string Summary);

    public static Result Intersect(IReadOnlyList<ImageRay> rays)
    {
        if (rays is null || rays.Count < 2)
            throw new ArgumentException("Fotogrametryczne wcięcie wymaga co najmniej 2 wiązek.");

        var prepared = new List<(string Name, double Cx, double Cy, double Cz, double Dx, double Dy, double Dz, double W)>();
        foreach (ImageRay ray in rays)
        {
            if (!(ray.Focal > 0) || !double.IsFinite(ray.Focal))
                throw new ArgumentException($"Wiązka „{ray.Name}”: ogniskowa f musi być dodatnia.");
            if (!(ray.Weight > 0) || !double.IsFinite(ray.Weight))
                throw new ArgumentException($"Wiązka „{ray.Name}”: waga musi być dodatnia.");

            double ix = ray.ImageX;
            double iy = ray.ImageY;
            if (ray.Distortion is Distortion d)
                (ix, iy) = UndistortBrownConrady(ix, iy, ray.PrincipalX, ray.PrincipalY, d);

            // Wektor w układzie kamery: oś optyczna +Z w stronę obiektu (fotogrametria).
            double camX = ix - ray.PrincipalX;
            double camY = iy - ray.PrincipalY;
            double camZ = ray.Focal;

            double[,] r = ray.RotationCameraToObject is { Length: 9 } m
                ? MatrixFromRowMajor(m)
                : RotationOmegaPhiKappa(ray.OmegaRadians, ray.PhiRadians, ray.KappaRadians);

            // Kierunek w obiekcie: R · d_cam
            double dx = r[0, 0] * camX + r[0, 1] * camY + r[0, 2] * camZ;
            double dy = r[1, 0] * camX + r[1, 1] * camY + r[1, 2] * camZ;
            double dz = r[2, 0] * camX + r[2, 1] * camY + r[2, 2] * camZ;
            double norm = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (norm < 1e-18)
                throw new InvalidOperationException($"Wiązka „{ray.Name}”: zerowy kierunek.");
            dx /= norm;
            dy /= norm;
            dz /= norm;

            prepared.Add((ray.Name, ray.CameraX, ray.CameraY, ray.CameraZ, dx, dy, dz, ray.Weight));
        }

        // Liniowe LS: Σ w (I − d dᵀ) P = Σ w (I − d dᵀ) C
        var n = new double[3, 3];
        var rhs = new double[3];
        foreach (var p in prepared)
        {
            double[,] proj =
            {
                { 1 - p.Dx * p.Dx, -p.Dx * p.Dy, -p.Dx * p.Dz },
                { -p.Dy * p.Dx, 1 - p.Dy * p.Dy, -p.Dy * p.Dz },
                { -p.Dz * p.Dx, -p.Dz * p.Dy, 1 - p.Dz * p.Dz }
            };
            double[] c = [p.Cx, p.Cy, p.Cz];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    n[i, j] += p.W * proj[i, j];
                    rhs[i] += p.W * proj[i, j] * c[j];
                }
            }
        }

        // Macierz (I−ddᵀ) jest osobliwa w kierunku d; suma ≥2 nierównoległych wiązek → SPD w praktyce.
        // Stabilizacja: drobny ridge gdy det mały.
        double trace = n[0, 0] + n[1, 1] + n[2, 2];
        if (trace < 1e-18)
            throw new InvalidOperationException("Wiązki są zdegenerowane (równoległe / pokrywające się).");

        double[] sol;
        try
        {
            sol = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(n, rhs);
        }
        catch (InvalidOperationException)
        {
            // Ridge
            double ridge = 1e-9 * Math.Max(1.0, trace);
            n[0, 0] += ridge;
            n[1, 1] += ridge;
            n[2, 2] += ridge;
            sol = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(n, rhs);
        }

        double x = sol[0], y = sol[1], z = sol[2];

        var residuals = new List<RayResidual>();
        double sumWVtv = 0;
        double sumW = 0;
        foreach (var p in prepared)
        {
            double vx = x - p.Cx, vy = y - p.Cy, vz = z - p.Cz;
            double along = vx * p.Dx + vy * p.Dy + vz * p.Dz;
            double ox = vx - along * p.Dx;
            double oy = vy - along * p.Dy;
            double oz = vz - along * p.Dz;
            double dist = Math.Sqrt(ox * ox + oy * oy + oz * oz);
            sumWVtv += p.W * dist * dist;
            sumW += p.W;
            residuals.Add(new RayResidual(p.Name, dist, dist)); // image residual stub ≈ object perp. dist
        }

        int rayCount = prepared.Count;
        int redundancy = Math.Max(0, 2 * rayCount - 3); // każda wiązka ~2 równania (płaszczyzna)
        double sigma0 = redundancy > 0
            ? Math.Sqrt(sumWVtv / redundancy)
            : Math.Sqrt(sumWVtv / Math.Max(1e-12, sumW));
        double rms = Math.Sqrt(sumWVtv / Math.Max(1e-12, sumW));

        double mx = 0, my = 0, mz = 0, mp = 0;
        try
        {
            double[,] q = DenseLinearAlgebra.InvertSymmetricPositiveDefinite(Clone3(n));
            double s2 = sigma0 * sigma0;
            mx = Math.Sqrt(Math.Max(0, q[0, 0] * s2));
            my = Math.Sqrt(Math.Max(0, q[1, 1] * s2));
            mz = Math.Sqrt(Math.Max(0, q[2, 2] * s2));
            mp = Math.Sqrt(mx * mx + my * my + mz * mz);
        }
        catch (InvalidOperationException)
        {
            // bez elipsoidy
        }

        string protocol = BuildProtocol(x, y, z, sigma0, rayCount, redundancy, mx, my, mz, mp, rms, residuals);
        string summary =
            $"Fotogrametryczne wcięcie przestrzenne — P=({x:F3}; {y:F3}; Z={z:F3}), " +
            $"wiązki={rayCount} r={redundancy} RMS⊥={rms:F4} m m₀={sigma0:F4}";

        return new Result(x, y, z, sigma0, rayCount, redundancy, mx, my, mz, mp, rms, residuals, protocol, summary);
    }

    /// <summary>R = R_z(κ)·R_y(φ)·R_x(ω) — kamera → obiekt (konwencja fotogrametryczna).</summary>
    public static double[,] RotationOmegaPhiKappa(double omega, double phi, double kappa)
    {
        double co = Math.Cos(omega), so = Math.Sin(omega);
        double cp = Math.Cos(phi), sp = Math.Sin(phi);
        double ck = Math.Cos(kappa), sk = Math.Sin(kappa);

        // Rx(ω)
        double[,] rx = { { 1, 0, 0 }, { 0, co, -so }, { 0, so, co } };
        // Ry(φ)
        double[,] ry = { { cp, 0, sp }, { 0, 1, 0 }, { -sp, 0, cp } };
        // Rz(κ)
        double[,] rz = { { ck, -sk, 0 }, { sk, ck, 0 }, { 0, 0, 1 } };

        return Multiply(Multiply(rz, ry), rx);
    }

    public static (double X, double Y) UndistortBrownConrady(
        double x, double y, double cx, double cy, Distortion d, int iterations = 8)
    {
        // Wejście = współrzędne z dystorsją; szukamy idealnych (xd,yd).
        double xd = x - cx;
        double yd = y - cy;
        for (int i = 0; i < iterations; i++)
        {
            double r2 = xd * xd + yd * yd;
            double r4 = r2 * r2;
            double r6 = r4 * r2;
            double radial = 1.0 + d.K1 * r2 + d.K2 * r4 + d.K3 * r6;
            double tx = 2.0 * d.P1 * xd * yd + d.P2 * (r2 + 2.0 * xd * xd);
            double ty = d.P1 * (r2 + 2.0 * yd * yd) + 2.0 * d.P2 * xd * yd;
            // distorted = ideal * radial + tangential; invert iteratively
            double ox = x - cx;
            double oy = y - cy;
            xd = (ox - tx) / radial;
            yd = (oy - ty) / radial;
        }

        return (xd + cx, yd + cy);
    }

    private static string BuildProtocol(
        double x, double y, double z, double sigma0, int rayCount, int redundancy,
        double mx, double my, double mz, double mp, double rms,
        IReadOnlyList<RayResidual> residuals)
    {
        var sb = new StringBuilder();
        sb.AppendLine("FOTOGRAMETRYCZNE WCIĘCIE PRZESTRZENNE — PROTOKÓŁ");
        sb.AppendLine($"Punkt obiektu: X={x:F4}  Y={y:F4}  Z={z:F4}");
        sb.AppendLine($"Wiązki={rayCount}  r≈{redundancy}  m₀={sigma0.ToString("F5", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"RMS odległości prostopadłych={rms.ToString("F5", CultureInfo.InvariantCulture)} m");
        sb.AppendLine($"mX={mx:F4}  mY={my:F4}  mZ={mz:F4}  mP={mp:F4}");
        sb.AppendLine();
        sb.AppendLine("Residua (odległość ⊥ do wiązki):");
        foreach (RayResidual r in residuals)
        {
            sb.AppendLine(
                $"  {r.Name}: ⊥={r.PerpendicularDistanceMeters.ToString("F5", CultureInfo.InvariantCulture)} m");
        }

        return sb.ToString();
    }

    private static double[,] MatrixFromRowMajor(double[] m) =>
        new[,]
        {
            { m[0], m[1], m[2] },
            { m[3], m[4], m[5] },
            { m[6], m[7], m[8] }
        };

    private static double[,] Multiply(double[,] a, double[,] b)
    {
        var c = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                c[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
        return c;
    }

    private static double[,] Clone3(double[,] a)
    {
        var c = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                c[i, j] = a[i, j];
        return c;
    }
}
