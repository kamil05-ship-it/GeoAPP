using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Wcięcie przestrzenne (3D): punkt nieznany z obserwacji kierunek + zenit ± odległość skośna
/// do/z punktów znanych; wariant stanowiska 3D (wolne stanowisko z H) jak w obliczenia geodezyjne.
/// </summary>
public static class SpatialIntersectionCalculator
{
    public enum Mode
    {
        /// <summary>Wcięcie: znane stanowiska → nieznany punkt P (X,Y,H).</summary>
        Intersection,
        /// <summary>Stanowisko 3D: nieznane stanowisko S (X,Y,H[,z₀]) z obserwacji do znanych punktów.</summary>
        FreeStation3D
    }

    public enum ObservationKind
    {
        Direction,
        Zenith,
        SlopeDistance
    }

    public readonly record struct ControlPoint3D(string Name, double X, double Y, double H);

    /// <param name="InstrumentHeight">Wysokość instrumentu i [m] na stanowisku (dla Intersection = na znanym; FreeStation = na S).</param>
    /// <param name="TargetHeight">Wysokość sygnału t [m] na celu.</param>
    /// <param name="HorizontalDirectionRadians">
    /// Dla Intersection: azymut absolutny od północy.
    /// Dla FreeStation3D: kierunek limbusa (orientacja z₀ jest niewiadomą).
    /// Null = brak obserwacji kierunkowej.
    /// </param>
    public readonly record struct SpatialObservation(
        string ControlName,
        double? HorizontalDirectionRadians,
        double? ZenithRadians,
        double? SlopeDistance,
        double InstrumentHeight,
        double TargetHeight,
        double SigmaDirection,
        double SigmaZenith,
        double SigmaSlope);

    public readonly record struct Residual(
        ObservationKind Kind,
        string ControlName,
        double Observed,
        double Computed,
        double Correction,
        double Sigma);

    public readonly record struct Result(
        Mode Mode,
        double X,
        double Y,
        double H,
        double? OrientationRadians,
        double Sigma0,
        int ObservationCount,
        int UnknownCount,
        int Redundancy,
        double Mx,
        double My,
        double Mh,
        double Mp,
        IReadOnlyList<Residual> Residuals,
        string Protocol,
        string Summary);

    public static Result Adjust(
        Mode mode,
        IReadOnlyList<ControlPoint3D> controls,
        IReadOnlyList<SpatialObservation> observations,
        int maxIterations = 25,
        double toleranceMeters = 1e-5)
    {
        if (controls.Count < 2)
            throw new ArgumentException("Wcięcie przestrzenne wymaga co najmniej 2 punktów znanych.");
        if (observations.Count == 0)
            throw new ArgumentException("Brak obserwacji.");

        var map = controls.ToDictionary(c => c.Name, c => c, StringComparer.Ordinal);
        foreach (SpatialObservation o in observations)
        {
            if (!map.ContainsKey(o.ControlName))
                throw new ArgumentException($"Punkt „{o.ControlName}” nie ma współrzędnych 3D.");
            if (o.HorizontalDirectionRadians is null && o.ZenithRadians is null && o.SlopeDistance is null)
                throw new ArgumentException($"Obserwacja do „{o.ControlName}” nie ma żadnej wielkości.");
            if (o.HorizontalDirectionRadians is not null && (!(o.SigmaDirection > 0) || !double.IsFinite(o.SigmaDirection)))
                throw new ArgumentException($"σ kierunku do „{o.ControlName}” musi być dodatnia.");
            if (o.ZenithRadians is not null && (!(o.SigmaZenith > 0) || !double.IsFinite(o.SigmaZenith)))
                throw new ArgumentException($"σ zenitu do „{o.ControlName}” musi być dodatnia.");
            if (o.SlopeDistance is not null &&
                (!(o.SlopeDistance > 0) || !(o.SigmaSlope > 0) || !double.IsFinite(o.SigmaSlope)))
                throw new ArgumentException($"Odległość skośna / σ do „{o.ControlName}” muszą być dodatnie.");
        }

        int obsCount = CountEquations(observations);
        bool useOrientation = mode == Mode.FreeStation3D &&
                              observations.Any(o => o.HorizontalDirectionRadians is not null);
        int unknownCount = mode == Mode.Intersection ? 3 : (useOrientation ? 4 : 3);
        if (obsCount < unknownCount)
            throw new InvalidOperationException(
                $"Za mało obserwacji (n={obsCount}) względem niewiadomych (u={unknownCount}).");

        double x, y, h, z0 = 0.0;
        if (mode == Mode.Intersection)
            (x, y, h) = ApproximateIntersection(map, observations);
        else
            (x, y, h, z0) = ApproximateFreeStation(map, observations, useOrientation);

        for (int iter = 0; iter < maxIterations; iter++)
        {
            var (n, t, _) = mode == Mode.Intersection
                ? BuildNormalsIntersection(x, y, h, observations, map)
                : BuildNormalsFreeStation(x, y, h, z0, useOrientation, observations, map);

            double[] dx = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(n, t);
            x += dx[0];
            y += dx[1];
            h += dx[2];
            if (useOrientation)
                z0 = IntersectionCalculator.NormalizeAzimuth(z0 + dx[3]);

            double step = Math.Sqrt(dx[0] * dx[0] + dx[1] * dx[1] + dx[2] * dx[2]);
            double angStep = useOrientation ? Math.Abs(dx[3]) : 0.0;
            if (step < toleranceMeters && angStep < 1e-10)
                break;
        }

        var (nFinal, _, residuals) = mode == Mode.Intersection
            ? BuildNormalsIntersection(x, y, h, observations, map)
            : BuildNormalsFreeStation(x, y, h, z0, useOrientation, observations, map);

        int redundancy = obsCount - unknownCount;
        double vtpv = residuals.Sum(r =>
        {
            double w = 1.0 / (r.Sigma * r.Sigma);
            return w * r.Correction * r.Correction;
        });
        double sigma0 = redundancy > 0 ? Math.Sqrt(vtpv / redundancy) : Math.Sqrt(Math.Max(0, vtpv));

        double mx = 0, my = 0, mh = 0, mp = 0;
        try
        {
            double[,] q = DenseLinearAlgebra.InvertSymmetricPositiveDefinite(nFinal);
            double s2 = sigma0 * sigma0;
            mx = Math.Sqrt(Math.Max(0, q[0, 0] * s2));
            my = Math.Sqrt(Math.Max(0, q[1, 1] * s2));
            mh = Math.Sqrt(Math.Max(0, q[2, 2] * s2));
            mp = Math.Sqrt(mx * mx + my * my + mh * mh);
        }
        catch (InvalidOperationException)
        {
            // Osobliwa — bez mX/mY/mH
        }

        string protocol = BuildProtocol(
            mode, x, y, h, useOrientation ? z0 : null, sigma0, obsCount, unknownCount, redundancy,
            mx, my, mh, mp, residuals);
        string modeLabel = mode == Mode.Intersection ? "wcięcie" : "stanowisko 3D";
        string summary =
            $"Wcięcie przestrzenne ({modeLabel}) — P=({x:F3}; {y:F3}; H={h:F3}), " +
            $"n={obsCount} u={unknownCount} r={redundancy} m₀={sigma0:F4}";

        return new Result(
            mode, x, y, h, useOrientation ? z0 : null, sigma0,
            obsCount, unknownCount, redundancy,
            mx, my, mh, mp, residuals, protocol, summary);
    }

    private static int CountEquations(IReadOnlyList<SpatialObservation> observations)
    {
        int n = 0;
        foreach (SpatialObservation o in observations)
        {
            if (o.HorizontalDirectionRadians is not null) n++;
            if (o.ZenithRadians is not null) n++;
            if (o.SlopeDistance is not null) n++;
        }
        return n;
    }

    private static (double X, double Y, double H) ApproximateIntersection(
        Dictionary<string, ControlPoint3D> map,
        IReadOnlyList<SpatialObservation> observations)
    {
        var withAz = observations.Where(o => o.HorizontalDirectionRadians is not null).ToList();
        double x = map.Values.Average(c => c.X);
        double y = map.Values.Average(c => c.Y);
        if (withAz.Count >= 2)
        {
            // Przecięcie dwóch prostych z azymutów absolutnych ze stanowisk A i B.
            var a = map[withAz[0].ControlName];
            var b = map[withAz[1].ControlName];
            double azA = withAz[0].HorizontalDirectionRadians!.Value;
            double azB = withAz[1].HorizontalDirectionRadians!.Value;
            double dax = Math.Cos(azA), day = Math.Sin(azA);
            double dbx = Math.Cos(azB), dby = Math.Sin(azB);
            double den = dax * dby - day * dbx;
            if (Math.Abs(den) > 1e-12)
            {
                double tParam = ((b.X - a.X) * dby - (b.Y - a.Y) * dbx) / den;
                x = a.X + tParam * dax;
                y = a.Y + tParam * day;
            }
        }
        else if (withAz.Count == 1 && withAz[0].SlopeDistance is double s0 && withAz[0].ZenithRadians is double z0)
        {
            var c = map[withAz[0].ControlName];
            double dHoriz = s0 * Math.Sin(z0);
            double az = withAz[0].HorizontalDirectionRadians!.Value;
            x = c.X + dHoriz * Math.Cos(az);
            y = c.Y + dHoriz * Math.Sin(az);
        }

        var heights = new List<double>();
        foreach (SpatialObservation o in observations)
        {
            var c = map[o.ControlName];
            if (o.SlopeDistance is double s && o.ZenithRadians is double z)
            {
                // Intersection: instrument on known control; H_P = H_c + i − t + S·cos(z)
                heights.Add(c.H + o.InstrumentHeight - o.TargetHeight + s * Math.Cos(z));
            }
            else if (o.ZenithRadians is double zz)
            {
                double dxy = Hypot(x - c.X, y - c.Y);
                if (Math.Abs(Math.Tan(zz)) > 1e-12)
                {
                    double deltaH = dxy / Math.Tan(zz);
                    heights.Add(c.H + o.InstrumentHeight - o.TargetHeight + deltaH);
                }
            }
        }

        double h = heights.Count > 0 ? heights.Average() : map.Values.Average(c => c.H);
        return (x, y, h);
    }

    private static (double X, double Y, double H, double Z0) ApproximateFreeStation(
        Dictionary<string, ControlPoint3D> map,
        IReadOnlyList<SpatialObservation> observations,
        bool useOrientation)
    {
        double x = map.Values.Average(c => c.X);
        double y = map.Values.Average(c => c.Y);
        var withSlope = observations.Where(o => o.SlopeDistance is not null && o.ZenithRadians is not null).ToList();
        if (withSlope.Count >= 2)
        {
            double d0 = withSlope[0].SlopeDistance!.Value * Math.Sin(withSlope[0].ZenithRadians!.Value);
            double d1 = withSlope[1].SlopeDistance!.Value * Math.Sin(withSlope[1].ZenithRadians!.Value);
            var a = map[withSlope[0].ControlName];
            var b = map[withSlope[1].ControlName];
            var pts = ResectionCalculator.IntersectCircles(a.X, a.Y, d0, b.X, b.Y, d1);
            if (pts.Length > 0)
            {
                var best = pts.OrderBy(p => Hypot(p.X - x, p.Y - y)).First();
                x = best.X;
                y = best.Y;
            }
        }

        var heights = new List<double>();
        foreach (SpatialObservation o in observations)
        {
            var c = map[o.ControlName];
            if (o.SlopeDistance is double s && o.ZenithRadians is double z)
            {
                // H_S + i − t + S·cos(z) = H_target  →  H_S = H_t − i + t − S·cos(z)
                heights.Add(c.H - o.InstrumentHeight + o.TargetHeight - s * Math.Cos(z));
            }
            else if (o.ZenithRadians is double zz)
            {
                double dxy = Hypot(x - c.X, y - c.Y);
                if (Math.Abs(Math.Sin(zz)) > 1e-9)
                {
                    double deltaH = dxy / Math.Tan(zz); // H_target − (H_S + i − t)
                    heights.Add(c.H - o.InstrumentHeight + o.TargetHeight - deltaH);
                }
            }
        }

        double h = heights.Count > 0 ? heights.Average() : map.Values.Average(c => c.H);
        double z0 = 0.0;
        if (useOrientation)
        {
            foreach (SpatialObservation o in observations.Where(o => o.HorizontalDirectionRadians is not null))
            {
                var t = map[o.ControlName];
                double az = IntersectionCalculator.AzimuthRadians(t.X - x, t.Y - y);
                z0 = IntersectionCalculator.NormalizeAzimuth(az - o.HorizontalDirectionRadians!.Value);
                break;
            }
        }

        return (x, y, h, z0);
    }

    private static (double[,] N, double[] T, List<Residual> Residuals) BuildNormalsIntersection(
        double px, double py, double ph,
        IReadOnlyList<SpatialObservation> observations,
        Dictionary<string, ControlPoint3D> map)
    {
        const int u = 3;
        var n = new double[u, u];
        var t = new double[u];
        var residuals = new List<Residual>();

        foreach (SpatialObservation o in observations)
        {
            var c = map[o.ControlName];
            // Instrument on known control; target heights at P
            double sx = c.X, sy = c.Y;
            double instrumentH = c.H + o.InstrumentHeight;
            double targetH = ph + o.TargetHeight;
            double dx = px - sx;
            double dy = py - sy;
            double dh = targetH - instrumentH; // = ph + t − (H_c + i)
            double dxy = Hypot(dx, dy);
            double s3 = Math.Sqrt(dxy * dxy + dh * dh);
            if (s3 < 1e-9)
                throw new InvalidOperationException($"Punkt pokrywa się ze stanowiskiem „{o.ControlName}”.");

            if (o.HorizontalDirectionRadians is double azObs)
            {
                if (dxy < 1e-9)
                    throw new InvalidOperationException($"Brak bazy poziomej do „{o.ControlName}” (kierunek).");
                double az = IntersectionCalculator.AzimuthRadians(dx, dy);
                double v = NormalizeAngleDiff(azObs - az);
                // ∂az/∂Px = −dy/d², ∂az/∂Py = dx/d², ∂az/∂Ph = 0
                double[] a = [-dy / (dxy * dxy), dx / (dxy * dxy), 0.0];
                Accumulate(n, t, a, v, o.SigmaDirection);
                residuals.Add(new Residual(ObservationKind.Direction, o.ControlName, azObs, az, v, o.SigmaDirection));
            }

            if (o.ZenithRadians is double zObs)
            {
                double z = Math.Atan2(dxy, dh);
                double v = NormalizeAngleDiff(zObs - z);
                // z = atan2(dxy, dh); ∂z/∂dxy = dh/s², ∂z/∂dh = −dxy/s²
                double s2 = s3 * s3;
                double dzDdxy = dh / s2;
                double dzDdh = -dxy / s2;
                double ddxyDx = dxy > 1e-12 ? dx / dxy : 0.0;
                double ddxyDy = dxy > 1e-12 ? dy / dxy : 0.0;
                double[] a =
                [
                    dzDdxy * ddxyDx,
                    dzDdxy * ddxyDy,
                    dzDdh // ∂dh/∂Ph = 1 (target moves with Ph)
                ];
                Accumulate(n, t, a, v, o.SigmaZenith);
                residuals.Add(new Residual(ObservationKind.Zenith, o.ControlName, zObs, z, v, o.SigmaZenith));
            }

            if (o.SlopeDistance is double sObs)
            {
                double v = sObs - s3;
                // ∂S/∂Px = dx/S, ∂S/∂Py = dy/S, ∂S/∂Ph = dh/S
                double[] a = [dx / s3, dy / s3, dh / s3];
                Accumulate(n, t, a, v, o.SigmaSlope);
                residuals.Add(new Residual(ObservationKind.SlopeDistance, o.ControlName, sObs, s3, v, o.SigmaSlope));
            }
        }

        return (n, t, residuals);
    }

    private static (double[,] N, double[] T, List<Residual> Residuals) BuildNormalsFreeStation(
        double sx, double sy, double sh, double z0, bool useOrientation,
        IReadOnlyList<SpatialObservation> observations,
        Dictionary<string, ControlPoint3D> map)
    {
        int u = useOrientation ? 4 : 3;
        var n = new double[u, u];
        var t = new double[u];
        var residuals = new List<Residual>();

        foreach (SpatialObservation o in observations)
        {
            var c = map[o.ControlName];
            double instrumentH = sh + o.InstrumentHeight;
            double targetH = c.H + o.TargetHeight;
            double dx = c.X - sx;
            double dy = c.Y - sy;
            double dh = targetH - instrumentH; // = H_c + t − (H_s + i)
            double dxy = Hypot(dx, dy);
            double s3 = Math.Sqrt(dxy * dxy + dh * dh);
            if (s3 < 1e-9)
                throw new InvalidOperationException($"Stanowisko pokrywa się z celem „{o.ControlName}”.");

            if (o.HorizontalDirectionRadians is double dirObs)
            {
                if (dxy < 1e-9)
                    throw new InvalidOperationException($"Brak bazy poziomej do „{o.ControlName}”.");
                double az = IntersectionCalculator.AzimuthRadians(dx, dy);
                double computed = useOrientation
                    ? IntersectionCalculator.NormalizeAzimuth(az - z0)
                    : az;
                double v = NormalizeAngleDiff(dirObs - computed);
                // ∂az/∂Xs = +dy/d², ∂az/∂Ys = −dx/d² (bo dx=Xc−Xs)
                double[] a = new double[u];
                a[0] = dy / (dxy * dxy);
                a[1] = -dx / (dxy * dxy);
                a[2] = 0.0;
                if (useOrientation) a[3] = -1.0;
                Accumulate(n, t, a, v, o.SigmaDirection);
                residuals.Add(new Residual(ObservationKind.Direction, o.ControlName, dirObs, computed, v, o.SigmaDirection));
            }

            if (o.ZenithRadians is double zObs)
            {
                double z = Math.Atan2(dxy, dh);
                double v = NormalizeAngleDiff(zObs - z);
                double s2 = s3 * s3;
                double dzDdxy = dh / s2;
                double dzDdh = -dxy / s2;
                double ddxyDx = dxy > 1e-12 ? -dx / dxy : 0.0; // ∂dxy/∂Xs
                double ddxyDy = dxy > 1e-12 ? -dy / dxy : 0.0;
                double ddhDhs = -1.0;
                double[] a = new double[u];
                a[0] = dzDdxy * ddxyDx;
                a[1] = dzDdxy * ddxyDy;
                a[2] = dzDdh * ddhDhs;
                Accumulate(n, t, a, v, o.SigmaZenith);
                residuals.Add(new Residual(ObservationKind.Zenith, o.ControlName, zObs, z, v, o.SigmaZenith));
            }

            if (o.SlopeDistance is double sObs)
            {
                double v = sObs - s3;
                // ∂S/∂Xs = −dx/S, ∂S/∂Ys = −dy/S, ∂S/∂Hs = −dh/S  (dh depends on Hs)
                double[] a = new double[u];
                a[0] = -dx / s3;
                a[1] = -dy / s3;
                a[2] = -dh / s3;
                Accumulate(n, t, a, v, o.SigmaSlope);
                residuals.Add(new Residual(ObservationKind.SlopeDistance, o.ControlName, sObs, s3, v, o.SigmaSlope));
            }
        }

        return (n, t, residuals);
    }

    private static void Accumulate(double[,] n, double[] t, double[] a, double v, double sigma)
    {
        double w = 1.0 / (sigma * sigma);
        int u = a.Length;
        for (int i = 0; i < u; i++)
        {
            t[i] += w * a[i] * v;
            for (int j = 0; j < u; j++)
                n[i, j] += w * a[i] * a[j];
        }
    }

    private static string BuildProtocol(
        Mode mode, double x, double y, double h, double? orientation,
        double sigma0, int nObs, int unknownCount, int redundancy,
        double mx, double my, double mh, double mp,
        IReadOnlyList<Residual> residuals)
    {
        var sb = new StringBuilder();
        sb.AppendLine("WCIĘCIE PRZESTRZENNE — PROTOKÓŁ");
        sb.AppendLine(mode == Mode.Intersection
            ? "Tryb: wcięcie (punkt nieznany z znanych stanowisk)"
            : "Tryb: stanowisko 3D (wolne stanowisko z H)");
        sb.AppendLine($"Wynik: X={x:F4}  Y={y:F4}  H={h:F4}");
        if (orientation is double z)
            sb.AppendLine($"Orientacja z₀: {z * 200.0 / Math.PI:F4}ᵍ");
        sb.AppendLine($"n={nObs}  u={unknownCount}  r={redundancy}  m₀={sigma0.ToString("F5", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"mX={mx:F4}  mY={my:F4}  mH={mh:F4}  mP={mp:F4}");
        sb.AppendLine();
        sb.AppendLine("Residua:");
        foreach (Residual r in residuals)
        {
            string kind = r.Kind switch
            {
                ObservationKind.Direction => "kier.",
                ObservationKind.Zenith => "zenit",
                ObservationKind.SlopeDistance => "skośna",
                _ => "?"
            };
            if (r.Kind == ObservationKind.SlopeDistance)
            {
                sb.AppendLine(
                    $"  {kind} → {r.ControlName}: v={r.Correction.ToString("F4", CultureInfo.InvariantCulture)} m" +
                    $"  σ={r.Sigma.ToString("G4", CultureInfo.InvariantCulture)}");
            }
            else
            {
                double vGon = r.Correction * 200.0 / Math.PI;
                sb.AppendLine(
                    $"  {kind} → {r.ControlName}: v={vGon.ToString("F4", CultureInfo.InvariantCulture)}ᵍ" +
                    $"  σ={r.Sigma.ToString("G4", CultureInfo.InvariantCulture)}");
            }
        }

        return sb.ToString();
    }

    private static double NormalizeAngleDiff(double radians)
    {
        double v = IntersectionCalculator.NormalizeAzimuth(radians + Math.PI) - Math.PI;
        return v;
    }

    private static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);
}
