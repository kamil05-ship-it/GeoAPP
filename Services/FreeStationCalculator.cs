using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Wolne stanowisko / resekcja: kątowa (kierunki), liniowa (odległości), mieszana,
/// z wyrównaniem lokalnym MNW (m₀, elipsa) oraz polarami do punktów nowych.
/// </summary>
public static class FreeStationCalculator
{
    public enum ObservationKind
    {
        Direction,
        Distance,
        Angle
    }

    public enum Mode
    {
        Angular,
        Linear,
        Mixed
    }

    public readonly record struct ControlTarget(string Name, double X, double Y);

    public readonly record struct Observation(
        ObservationKind Kind,
        string Target,
        string? ReferenceTarget,
        double Value,
        double Sigma);

    public readonly record struct PolarShot(
        string Number,
        string Code,
        double HorizontalAngleOrAzimuthRadians,
        double HorizontalDistance,
        double? Height);

    public readonly record struct Residual(
        ObservationKind Kind,
        string Target,
        string? ReferenceTarget,
        double Observed,
        double Computed,
        double Correction,
        double Sigma);

    public readonly record struct ErrorEllipse(
        double SemiMajorMeters,
        double SemiMinorMeters,
        double OrientationRadians,
        double Mp);

    public readonly record struct NewPoint(string Number, string Code, double X, double Y, double? H);

    public readonly record struct Result(
        double StationX,
        double StationY,
        double? OrientationRadians,
        double Sigma0,
        int ObservationCount,
        int UnknownCount,
        int Redundancy,
        ErrorEllipse? Ellipse,
        IReadOnlyList<Residual> Residuals,
        IReadOnlyList<NewPoint> NewPoints,
        string Protocol,
        string Summary);

    /// <summary>
    /// Wyrównanie wolnego stanowiska. Kąty/kierunki w radianach, odległości w metrach.
    /// Dla <see cref="ObservationKind.Direction"/> Value = kierunek od zera limbusa.
    /// Dla <see cref="ObservationKind.Angle"/> Value = kąt ∠(Ref, Station, Target).
    /// </summary>
    public static Result Adjust(
        Mode mode,
        IReadOnlyList<ControlTarget> controls,
        IReadOnlyList<Observation> observations,
        IReadOnlyList<PolarShot>? newPointShots = null,
        bool shotsAreAzimuthFromNorth = false,
        int maxIterations = 20,
        double toleranceMeters = 1e-5)
    {
        if (controls.Count < 2)
            throw new ArgumentException("Wolne stanowisko wymaga co najmniej 2 punktów nawiązania.");
        if (observations.Count == 0)
            throw new ArgumentException("Brak obserwacji do stanowiska.");

        var controlMap = controls.ToDictionary(c => c.Name, c => c, StringComparer.Ordinal);
        ValidateObservations(mode, observations, controlMap);

        bool useOrientation = observations.Any(o => o.Kind == ObservationKind.Direction);
        int unknownCount = useOrientation ? 3 : 2;

        if (observations.Count < unknownCount)
            throw new InvalidOperationException(
                $"Za mało obserwacji ({observations.Count}) względem niewiadomych (u={unknownCount}).");

        var (sx0, sy0) = EstimateApproximateStation(controls, observations, controlMap);
        double z0 = 0.0;
        if (useOrientation)
            z0 = EstimateInitialOrientation(sx0, sy0, observations, controlMap);

        double sx = sx0, sy = sy0, z = z0;
        for (int iter = 0; iter < maxIterations; iter++)
        {
            var (n, t, residuals) = BuildNormals(sx, sy, z, useOrientation, observations, controlMap);
            double[] dx = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(n, t);
            sx += dx[0];
            sy += dx[1];
            if (useOrientation)
                z = IntersectionCalculator.NormalizeAzimuth(z + dx[2]);

            double step = Math.Sqrt(dx[0] * dx[0] + dx[1] * dx[1]);
            if (step < toleranceMeters && (!useOrientation || Math.Abs(dx[2]) < 1e-10))
                break;
        }

        var (nFinal, _, residualList) = BuildNormals(sx, sy, z, useOrientation, observations, controlMap);
        int redundancy = observations.Count - unknownCount;
        double vtpv = residualList.Sum(r =>
        {
            double w = 1.0 / (r.Sigma * r.Sigma);
            return w * r.Correction * r.Correction;
        });
        double sigma0 = redundancy > 0 ? Math.Sqrt(vtpv / redundancy) : Math.Sqrt(vtpv);

        ErrorEllipse? ellipse = null;
        try
        {
            double[,] q = DenseLinearAlgebra.InvertSymmetricPositiveDefinite(nFinal);
            // Qxx podjednostkowe (przy σ=1); skalujemy m₀²
            double qxx = q[0, 0] * sigma0 * sigma0;
            double qyy = q[1, 1] * sigma0 * sigma0;
            double qxy = q[0, 1] * sigma0 * sigma0;
            ellipse = ComputeEllipse(qxx, qyy, qxy);
        }
        catch (InvalidOperationException)
        {
            // Osobliwa — bez elipsy
        }

        var newPoints = ComputeNewPoints(sx, sy, z, useOrientation, newPointShots, shotsAreAzimuthFromNorth);
        string protocol = BuildProtocol(
            mode, sx, sy, useOrientation ? z : null, sigma0, unknownCount, redundancy,
            ellipse, residualList, newPoints);
        string summary =
            $"Wolne stanowisko ({ModeLabel(mode)}) — S=({sx:F3}; {sy:F3}), " +
            $"n={observations.Count} u={unknownCount} r={redundancy} m₀={sigma0:F4}";

        return new Result(
            sx, sy, useOrientation ? z : null, sigma0,
            observations.Count, unknownCount, redundancy,
            ellipse, residualList, newPoints, protocol, summary);
    }

    private static void ValidateObservations(
        Mode mode,
        IReadOnlyList<Observation> observations,
        Dictionary<string, ControlTarget> controlMap)
    {
        foreach (Observation o in observations)
        {
            if (!controlMap.ContainsKey(o.Target))
                throw new ArgumentException($"Cel „{o.Target}” nie ma współrzędnych nawiązania.");
            if (o.Kind == ObservationKind.Angle)
            {
                if (string.IsNullOrWhiteSpace(o.ReferenceTarget))
                    throw new ArgumentException($"Kąt do „{o.Target}” wymaga punktu odniesienia.");
                if (!controlMap.ContainsKey(o.ReferenceTarget!))
                    throw new ArgumentException($"Odniesienie „{o.ReferenceTarget}” nie ma współrzędnych.");
            }
            if (!(o.Sigma > 0) || !double.IsFinite(o.Sigma) || !double.IsFinite(o.Value))
                throw new ArgumentException($"Nieprawidłowa wartość/σ dla obserwacji do „{o.Target}”.");
        }

        bool hasDirOrAngle = observations.Any(o => o.Kind is ObservationKind.Direction or ObservationKind.Angle);
        bool hasDist = observations.Any(o => o.Kind == ObservationKind.Distance);
        switch (mode)
        {
            case Mode.Angular when !hasDirOrAngle:
                throw new ArgumentException("Tryb kątowy wymaga kierunków lub kątów.");
            case Mode.Angular when hasDist:
                throw new ArgumentException("Tryb kątowy nie przyjmuje odległości — użyj mieszanego.");
            case Mode.Linear when !hasDist:
                throw new ArgumentException("Tryb liniowy wymaga odległości.");
            case Mode.Linear when hasDirOrAngle:
                throw new ArgumentException("Tryb liniowy nie przyjmuje kątów/kierunków — użyj mieszanego.");
            case Mode.Mixed when !(hasDirOrAngle && hasDist):
                throw new ArgumentException("Tryb mieszany wymaga zarówno kątów/kierunków, jak i odległości.");
        }
    }

    private static (double X, double Y) EstimateApproximateStation(
        IReadOnlyList<ControlTarget> controls,
        IReadOnlyList<Observation> observations,
        Dictionary<string, ControlTarget> controlMap)
    {
        var distances = observations.Where(o => o.Kind == ObservationKind.Distance).ToList();
        if (distances.Count >= 2)
        {
            // Przecięcie dwóch okręgów (pierwsza para)
            var d0 = distances[0];
            var d1 = distances[1];
            var a = controlMap[d0.Target];
            var b = controlMap[d1.Target];
            var pts = ResectionCalculator.IntersectCircles(a.X, a.Y, d0.Value, b.X, b.Y, d1.Value);
            if (pts.Length > 0)
            {
                double cx = controls.Average(c => c.X);
                double cy = controls.Average(c => c.Y);
                var best = pts.OrderBy(p => Hypot(p.X - cx, p.Y - cy)).First();
                return (best.X, best.Y);
            }
        }

        // Środek ciężkości celów (dobre przybliżenie na start kątowy)
        return (controls.Average(c => c.X), controls.Average(c => c.Y));
    }

    private static double EstimateInitialOrientation(
        double sx, double sy,
        IReadOnlyList<Observation> observations,
        Dictionary<string, ControlTarget> controlMap)
    {
        foreach (Observation o in observations.Where(o => o.Kind == ObservationKind.Direction))
        {
            var t = controlMap[o.Target];
            double az = IntersectionCalculator.AzimuthRadians(t.X - sx, t.Y - sy);
            return IntersectionCalculator.NormalizeAzimuth(az - o.Value);
        }
        return 0.0;
    }

    private static (double[,] N, double[] T, List<Residual> Residuals) BuildNormals(
        double sx, double sy, double z, bool useOrientation,
        IReadOnlyList<Observation> observations,
        Dictionary<string, ControlTarget> controlMap)
    {
        int u = useOrientation ? 3 : 2;
        var n = new double[u, u];
        var t = new double[u];
        var residuals = new List<Residual>();

        foreach (Observation o in observations)
        {
            double[] a = new double[u];
            double v;
            double computed;

            if (o.Kind == ObservationKind.Distance)
            {
                var tgt = controlMap[o.Target];
                double dx = tgt.X - sx;
                double dy = tgt.Y - sy;
                double d = Hypot(dx, dy);
                if (d < 1e-9)
                    throw new InvalidOperationException($"Stanowisko pokrywa się z celem „{o.Target}”.");
                computed = d;
                v = o.Value - d;
                // ∂d/∂Xs = -(X_t - Xs)/d ; ∂d/∂Ys = -(Y_t - Ys)/d
                a[0] = -dx / d;
                a[1] = -dy / d;
            }
            else if (o.Kind == ObservationKind.Direction)
            {
                var tgt = controlMap[o.Target];
                double dx = tgt.X - sx;
                double dy = tgt.Y - sy;
                double d2 = dx * dx + dy * dy;
                if (d2 < 1e-18)
                    throw new InvalidOperationException($"Stanowisko pokrywa się z celem „{o.Target}”.");
                double az = IntersectionCalculator.AzimuthRadians(dx, dy);
                computed = IntersectionCalculator.NormalizeAzimuth(az - z);
                v = NormalizeAngleDiff(o.Value - computed);
                // ∂az/∂Xs = +dy/d² ; ∂az/∂Ys = -dx/d² ; ∂/∂z = -1
                a[0] = dy / d2;
                a[1] = -dx / d2;
                if (useOrientation) a[2] = -1.0;
            }
            else // Angle
            {
                var tgt = controlMap[o.Target];
                var rf = controlMap[o.ReferenceTarget!];
                double azT = IntersectionCalculator.AzimuthRadians(tgt.X - sx, tgt.Y - sy);
                double azR = IntersectionCalculator.AzimuthRadians(rf.X - sx, rf.Y - sy);
                computed = NormalizeAngleDiff(azT - azR);
                // kąt obserwowany jako wartość dodatnia 0..2π
                if (computed < 0) computed += 2.0 * Math.PI;
                v = NormalizeAngleDiff(o.Value - computed);

                double dxt = tgt.X - sx, dyt = tgt.Y - sy;
                double dxr = rf.X - sx, dyr = rf.Y - sy;
                double d2t = dxt * dxt + dyt * dyt;
                double d2r = dxr * dxr + dyr * dyr;
                if (d2t < 1e-18 || d2r < 1e-18)
                    throw new InvalidOperationException("Stanowisko pokrywa się z celem kąta.");
                a[0] = dyt / d2t - dyr / d2r;
                a[1] = -dxt / d2t + dxr / d2r;
            }

            double w = 1.0 / (o.Sigma * o.Sigma);
            for (int i = 0; i < u; i++)
            {
                t[i] += w * a[i] * v;
                for (int j = 0; j < u; j++)
                    n[i, j] += w * a[i] * a[j];
            }

            residuals.Add(new Residual(o.Kind, o.Target, o.ReferenceTarget, o.Value, computed, v, o.Sigma));
        }

        return (n, t, residuals);
    }

    private static ErrorEllipse ComputeEllipse(double qxx, double qyy, double qxy)
    {
        double trace = qxx + qyy;
        double det = qxx * qyy - qxy * qxy;
        double disc = Math.Sqrt(Math.Max(0, trace * trace / 4.0 - det));
        double l1 = trace / 2.0 + disc;
        double l2 = trace / 2.0 - disc;
        double a = Math.Sqrt(Math.Max(0, l1));
        double b = Math.Sqrt(Math.Max(0, l2));
        double phi = 0.5 * Math.Atan2(2.0 * qxy, qxx - qyy);
        double mp = Math.Sqrt(Math.Max(0, qxx + qyy));
        return new ErrorEllipse(a, b, phi, mp);
    }

    private static List<NewPoint> ComputeNewPoints(
        double sx, double sy, double z, bool hasOrientation,
        IReadOnlyList<PolarShot>? shots,
        bool shotsAreAzimuthFromNorth)
    {
        var list = new List<NewPoint>();
        if (shots is null || shots.Count == 0) return list;

        foreach (PolarShot shot in shots)
        {
            if (!(shot.HorizontalDistance > 0) || string.IsNullOrWhiteSpace(shot.Number))
                continue;
            double az = shotsAreAzimuthFromNorth || !hasOrientation
                ? shot.HorizontalAngleOrAzimuthRadians
                : IntersectionCalculator.NormalizeAzimuth(z + shot.HorizontalAngleOrAzimuthRadians);
            double x = sx + shot.HorizontalDistance * Math.Cos(az);
            double y = sy + shot.HorizontalDistance * Math.Sin(az);
            list.Add(new NewPoint(shot.Number.Trim(), shot.Code?.Trim() ?? "WS", x, y, shot.Height));
        }
        return list;
    }

    private static string BuildProtocol(
        Mode mode, double sx, double sy, double? orientation, double sigma0,
        int unknownCount, int redundancy, ErrorEllipse? ellipse,
        IReadOnlyList<Residual> residuals, IReadOnlyList<NewPoint> newPoints)
    {
        var sb = new StringBuilder();
        sb.AppendLine("WOLNE STANOWISKO — PROTOKÓŁ");
        sb.AppendLine($"Tryb: {ModeLabel(mode)}");
        sb.AppendLine($"Stanowisko S: X={sx:F4}  Y={sy:F4}");
        if (orientation is double z)
            sb.AppendLine($"Orientacja z₀: {z * 200.0 / Math.PI:F4}ᵍ");
        sb.AppendLine($"n={residuals.Count}  u={unknownCount}  r={redundancy}  m₀={sigma0:F5}");
        if (ellipse is ErrorEllipse e)
        {
            sb.AppendLine(
                $"Elipsa: a={e.SemiMajorMeters:F4} m  b={e.SemiMinorMeters:F4} m  " +
                $"φ={e.OrientationRadians * 200.0 / Math.PI:F2}ᵍ  mP={e.Mp:F4} m");
        }
        sb.AppendLine();
        sb.AppendLine("Residua:");
        foreach (Residual r in residuals)
        {
            string kind = r.Kind switch
            {
                ObservationKind.Distance => "d",
                ObservationKind.Direction => "kier.",
                _ => "kąt"
            };
            string val = r.Kind == ObservationKind.Distance
                ? $"v={r.Correction:F4} m"
                : $"v={r.Correction * 200.0 / Math.PI:F4}ᵍ";
            string refPart = r.ReferenceTarget is null ? "" : $" (ref {r.ReferenceTarget})";
            sb.AppendLine($"  {kind} → {r.Target}{refPart}: {val}  (σ={FormatSigma(r)})");
        }
        if (newPoints.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Punkty nowe (polarne ze stanowiska):");
            foreach (NewPoint p in newPoints)
            {
                string h = p.H is double hh ? $"  H={hh:F3}" : "";
                sb.AppendLine($"  {p.Number} [{p.Code}]  X={p.X:F3}  Y={p.Y:F3}{h}");
            }
        }
        return sb.ToString();
    }

    private static string FormatSigma(Residual r) =>
        r.Kind == ObservationKind.Distance
            ? $"{r.Sigma:F3} m"
            : $"{r.Sigma * 200.0 / Math.PI:F3}ᵍ";

    private static string ModeLabel(Mode mode) => mode switch
    {
        Mode.Angular => "kątowa",
        Mode.Linear => "liniowa",
        _ => "mieszana"
    };

    private static double NormalizeAngleDiff(double radians)
    {
        double v = radians;
        while (v > Math.PI) v -= 2.0 * Math.PI;
        while (v < -Math.PI) v += 2.0 * Math.PI;
        return v;
    }

    private static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);
}
