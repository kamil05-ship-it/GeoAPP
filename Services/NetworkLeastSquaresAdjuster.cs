using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Services;

/// <summary>
/// Wyrównanie parametryczne 2D metodą najmniejszych kwadratów (obserwacje: odległości, kąty poziome, kierunki).
/// </summary>
public static class NetworkLeastSquaresAdjuster
{
    public enum ObservationKind
    {
        Distance,
        HorizontalAngle,
        Direction
    }

    public readonly record struct Point(string Number, double X, double Y, bool IsFixed);

    public readonly record struct Observation(
        ObservationKind Kind,
        string Station,
        string Target,
        string? Reference,
        double Value,
        double Sigma);

    public readonly record struct AdjustedPoint(string Number, double X, double Y, double Dx, double Dy, bool IsFixed);

    public readonly record struct Residual(
        ObservationKind Kind,
        string Station,
        string Target,
        string? Reference,
        double Value,
        double Computed,
        double Correction,
        double Sigma);

    public readonly record struct Result(
        IReadOnlyList<AdjustedPoint> Points,
        IReadOnlyList<Residual> Residuals,
        int ObservationCount,
        int UnknownCount,
        int Redundancy,
        double Sigma0,
        string Summary);

    public static int CountUnknowns(IReadOnlyList<Point> points, IReadOnlyList<Observation> observations)
    {
        int freePoints = points.Count(p => !p.IsFixed);
        int orientationUnknowns = observations
            .Where(o => o.Kind == ObservationKind.Direction)
            .Select(o => o.Station)
            .Distinct(StringComparer.Ordinal)
            .Count();
        return freePoints * 2 + orientationUnknowns;
    }

    public static int CountRedundancy(IReadOnlyList<Point> points, IReadOnlyList<Observation> observations) =>
        observations.Count - CountUnknowns(points, observations);

    public static Result Adjust(
        IReadOnlyList<Point> points,
        IReadOnlyList<Observation> observations,
        int maxIterations = 12,
        double coordinateToleranceMeters = 1e-5)
    {
        if (points.Count < 2)
            throw new ArgumentException("Sieć musi zawierać co najmniej dwa punkty.");
        if (observations.Count == 0)
            throw new ArgumentException("Brak obserwacji do wyrównania.");

        ValidateObservationPoints(points, observations);

        int redundancy = CountRedundancy(points, observations);
        if (redundancy <= 0)
            throw new InvalidOperationException(
                $"Brak obserwacji nadliczbowych (r = {redundancy}). MNW wymaga r > 0.");

        var coords = points.ToDictionary(
            p => p.Number,
            p => (X: p.X, Y: p.Y, p.IsFixed),
            StringComparer.Ordinal);

        var directionStations = observations
            .Where(o => o.Kind == ObservationKind.Direction)
            .Select(o => o.Station)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

        var orientations = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string station in directionStations)
            orientations[station] = EstimateInitialOrientation(station, coords, observations);

        var freePointNumbers = points.Where(p => !p.IsFixed).Select(p => p.Number).ToList();
        int unknownCount = freePointNumbers.Count * 2 + directionStations.Count;
        if (unknownCount == 0)
            throw new InvalidOperationException("Brak niewiadomych — wszystkie punkty są stałe.");

        for (int iter = 0; iter < maxIterations; iter++)
        {
            var (a, pWeights, l, _) = BuildDesign(
                freePointNumbers, directionStations, coords, orientations, observations);

            var nMatrix = new double[unknownCount, unknownCount];
            var nVector = new double[unknownCount];
            for (int i = 0; i < observations.Count; i++)
            {
                double w = pWeights[i];
                for (int c = 0; c < unknownCount; c++)
                {
                    nVector[c] += a[i, c] * w * l[i];
                    for (int r = 0; r < unknownCount; r++)
                        nMatrix[r, c] += a[i, r] * w * a[i, c];
                }
            }

            double[] dx = DenseLinearAlgebra.SolveSymmetricPositiveDefinite(nMatrix, nVector);
            double maxCorr = 0;
            int idx = 0;
            foreach (string number in freePointNumbers)
            {
                double dX = dx[idx++];
                double dY = dx[idx++];
                var cur = coords[number];
                coords[number] = (cur.X + dX, cur.Y + dY, cur.IsFixed);
                maxCorr = Math.Max(maxCorr, Math.Max(Math.Abs(dX), Math.Abs(dY)));
            }

            foreach (string station in directionStations)
            {
                orientations[station] = IntersectionCalculator.NormalizeAzimuth(orientations[station] + dx[idx++]);
            }

            if (maxCorr < coordinateToleranceMeters)
            {
                var (_, _, _, finalResiduals) = BuildDesign(
                    freePointNumbers, directionStations, coords, orientations, observations);

                double vtpv = 0;
                foreach (var residual in finalResiduals)
                    vtpv += residual.Correction * residual.Correction / (residual.Sigma * residual.Sigma);

                double sigma0 = Math.Sqrt(vtpv / redundancy);
                var adjusted = points.Select(p =>
                {
                    var c = coords[p.Number];
                    return new AdjustedPoint(p.Number, c.X, c.Y, c.X - p.X, c.Y - p.Y, p.IsFixed);
                }).ToList();

                return new Result(
                    adjusted,
                    finalResiduals,
                    observations.Count,
                    unknownCount,
                    redundancy,
                    sigma0,
                    $"MNW OK — n={observations.Count}, u={unknownCount}, r={redundancy}, m₀={sigma0:F4}");
            }
        }

        throw new InvalidOperationException("Wyrównanie nie zbiegło się w zadanej liczbie iteracji.");
    }

    /// <summary>
    /// Elipsy błędów 1σ z Q = N⁻¹ po ostatniej iteracji (współrzędne jak po <see cref="Adjust"/>).
    /// </summary>
    public static (IReadOnlyList<ClassicalReportBuilder.ErrorEllipse> Ellipses, double[,] Qxx)
        ComputeErrorEllipses(
            IReadOnlyList<Point> points,
            IReadOnlyList<Observation> observations,
            double sigma0)
    {
        var (ellipses, qxx, _) = ComputeErrorEllipsesWithIndex(points, observations, sigma0);
        return (ellipses, qxx);
    }

    /// <summary>
    /// Jak <see cref="ComputeErrorEllipses"/>, plus indeks wolnych punktów (kolejność bloków Qxx).
    /// </summary>
    public static (
        IReadOnlyList<ClassicalReportBuilder.ErrorEllipse> Ellipses,
        double[,] Qxx,
        IReadOnlyList<string> FreePointNumbers)
        ComputeErrorEllipsesWithIndex(
            IReadOnlyList<Point> points,
            IReadOnlyList<Observation> observations,
            double sigma0)
    {
        var (a, pWeights, freePointNumbers, unknownCount) =
            BuildDesignAtCurrent(points, observations);
        if (unknownCount == 0)
            return ([], new double[0, 0], freePointNumbers);

        double[,] qxx = InvertNormals(a, pWeights, observations.Count, unknownCount);
        double s0 = Math.Max(sigma0, 0);
        var ellipses = new List<ClassicalReportBuilder.ErrorEllipse>(freePointNumbers.Count);

        for (int i = 0; i < freePointNumbers.Count; i++)
        {
            int ix = i * 2;
            int iy = i * 2 + 1;
            double qxxVal = qxx[ix, ix];
            double qyyVal = qxx[iy, iy];
            double qxyVal = qxx[ix, iy];

            double mx = s0 * Math.Sqrt(Math.Max(0, qxxVal));
            double my = s0 * Math.Sqrt(Math.Max(0, qyyVal));
            double mp = Math.Sqrt(mx * mx + my * my);

            double trace = qxxVal + qyyVal;
            double disc = Math.Sqrt(Math.Max(0, (qxxVal - qyyVal) * (qxxVal - qyyVal) + 4.0 * qxyVal * qxyVal));
            double l1 = 0.5 * (trace + disc);
            double l2 = 0.5 * (trace - disc);
            double aAxis = s0 * Math.Sqrt(Math.Max(0, l1));
            double bAxis = s0 * Math.Sqrt(Math.Max(0, l2));
            double orientation = 0.5 * Math.Atan2(2.0 * qxyVal, qxxVal - qyyVal);

            ellipses.Add(new ClassicalReportBuilder.ErrorEllipse(
                freePointNumbers[i], aAxis, bAxis, orientation, mx, my, mp));
        }

        return (ellipses, qxx, freePointNumbers);
    }

    /// <summary>
    /// Diagonalne elementy Qvv = P⁻¹ − A N⁻¹ Aᵀ (w jednostkach obserwacji²) do Baardy / data snooping.
    /// </summary>
    public static double[] ComputeObservationQvv(
        IReadOnlyList<Point> points,
        IReadOnlyList<Observation> observations)
    {
        var (a, pWeights, _, unknownCount) = BuildDesignAtCurrent(points, observations);
        int nObs = observations.Count;
        if (unknownCount == 0)
        {
            var q = new double[nObs];
            for (int i = 0; i < nObs; i++)
                q[i] = 1.0 / pWeights[i];
            return q;
        }

        double[,] qxx = InvertNormals(a, pWeights, nObs, unknownCount);
        var qvv = new double[nObs];
        for (int i = 0; i < nObs; i++)
        {
            // (A Q Aᵀ)_ii
            double aqa = 0;
            for (int c = 0; c < unknownCount; c++)
            {
                double sum = 0;
                for (int r = 0; r < unknownCount; r++)
                    sum += a[i, r] * qxx[r, c];
                aqa += sum * a[i, c];
            }
            qvv[i] = Math.Max(0, 1.0 / pWeights[i] - aqa);
        }
        return qvv;
    }

    private static (
        double[,] A,
        double[] Weights,
        List<string> FreePointNumbers,
        int UnknownCount)
        BuildDesignAtCurrent(
            IReadOnlyList<Point> points,
            IReadOnlyList<Observation> observations)
    {
        ValidateObservationPoints(points, observations);

        var coords = points.ToDictionary(
            p => p.Number,
            p => (X: p.X, Y: p.Y, p.IsFixed),
            StringComparer.Ordinal);

        var directionStations = observations
            .Where(o => o.Kind == ObservationKind.Direction)
            .Select(o => o.Station)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

        var orientations = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string station in directionStations)
            orientations[station] = EstimateInitialOrientation(station, coords, observations);

        var freePointNumbers = points.Where(p => !p.IsFixed).Select(p => p.Number).ToList();
        int unknownCount = freePointNumbers.Count * 2 + directionStations.Count;
        if (unknownCount == 0)
            return (new double[observations.Count, 0],
                observations.Select(o => 1.0 / (o.Sigma * o.Sigma)).ToArray(),
                freePointNumbers, 0);

        var (a, pWeights, _, _) = BuildDesign(
            freePointNumbers, directionStations, coords, orientations, observations);
        return (a, pWeights, freePointNumbers, unknownCount);
    }

    private static double[,] InvertNormals(
        double[,] a, double[] pWeights, int nObs, int unknownCount)
    {
        var nMatrix = new double[unknownCount, unknownCount];
        for (int i = 0; i < nObs; i++)
        {
            double w = pWeights[i];
            for (int c = 0; c < unknownCount; c++)
            {
                for (int r = 0; r < unknownCount; r++)
                    nMatrix[r, c] += a[i, r] * w * a[i, c];
            }
        }
        return DenseLinearAlgebra.InvertSymmetricPositiveDefinite(nMatrix);
    }

    private static void ValidateObservationPoints(
        IReadOnlyList<Point> points,
        IReadOnlyList<Observation> observations)
    {
        var set = new HashSet<string>(points.Select(p => p.Number), StringComparer.Ordinal);
        foreach (Observation obs in observations)
        {
            if (!set.Contains(obs.Station))
                throw new ArgumentException($"Stanowisko {obs.Station} nie należy do ciągu/sieci.");
            if (!set.Contains(obs.Target))
                throw new ArgumentException($"Punkt celowany {obs.Target} nie należy do ciągu/sieci.");
            if (obs.Kind == ObservationKind.HorizontalAngle)
            {
                if (string.IsNullOrWhiteSpace(obs.Reference) || !set.Contains(obs.Reference))
                    throw new ArgumentException(
                        $"Kąt na stanowisku {obs.Station}: brak punktu odniesienia zgodnego z ciągiem.");
            }
        }
    }

    private static double EstimateInitialOrientation(
        string station,
        IReadOnlyDictionary<string, (double X, double Y, bool IsFixed)> coords,
        IReadOnlyList<Observation> observations)
    {
        foreach (Observation obs in observations)
        {
            if (obs.Kind != ObservationKind.Direction) continue;
            if (!string.Equals(obs.Station, station, StringComparison.Ordinal)) continue;
            var s = coords[obs.Station];
            var t = coords[obs.Target];
            double az = TraverseCalculator.AzimuthBetween(s.X, s.Y, t.X, t.Y);
            return IntersectionCalculator.NormalizeAzimuth(az - obs.Value);
        }

        return 0;
    }

    private static (
        double[,] A,
        double[] Weights,
        double[] L,
        List<Residual> Residuals)
        BuildDesign(
            IReadOnlyList<string> freePointNumbers,
            IReadOnlyList<string> directionStations,
            IReadOnlyDictionary<string, (double X, double Y, bool IsFixed)> coords,
            IReadOnlyDictionary<string, double> orientations,
            IReadOnlyList<Observation> observations)
    {
        int nObs = observations.Count;
        int nUnk = freePointNumbers.Count * 2 + directionStations.Count;
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < freePointNumbers.Count; i++)
            index[freePointNumbers[i]] = i * 2;
        var orientIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < directionStations.Count; i++)
            orientIndex[directionStations[i]] = freePointNumbers.Count * 2 + i;

        var a = new double[nObs, nUnk];
        var weights = new double[nObs];
        var l = new double[nObs];
        var residuals = new List<Residual>(nObs);

        for (int i = 0; i < nObs; i++)
        {
            Observation obs = observations[i];
            if (!(obs.Sigma > 0) || !double.IsFinite(obs.Sigma))
                throw new ArgumentException("Odchylenie standardowe σ musi być dodatnie.");

            weights[i] = 1.0 / (obs.Sigma * obs.Sigma);
            double computed;
            double misclosure;

            switch (obs.Kind)
            {
                case ObservationKind.Distance:
                {
                    var s = coords[obs.Station];
                    var t = coords[obs.Target];
                    double dx = t.X - s.X;
                    double dy = t.Y - s.Y;
                    computed = Math.Sqrt(dx * dx + dy * dy);
                    if (computed < 1e-9)
                        throw new InvalidOperationException(
                            $"Punkty {obs.Station} i {obs.Target} pokrywają się — odległość nieokreślona.");
                    misclosure = obs.Value - computed;
                    double dXdS = -dx / computed;
                    double dYdS = -dy / computed;
                    double dXdT = dx / computed;
                    double dYdT = dy / computed;
                    AccumulatePoint(a, i, index, obs.Station, dXdS, dYdS);
                    AccumulatePoint(a, i, index, obs.Target, dXdT, dYdT);
                    break;
                }
                case ObservationKind.HorizontalAngle:
                {
                    string reference = obs.Reference!;
                    var s = coords[obs.Station];
                    var r = coords[reference];
                    var f = coords[obs.Target];
                    double azR = TraverseCalculator.AzimuthBetween(s.X, s.Y, r.X, r.Y);
                    double azF = TraverseCalculator.AzimuthBetween(s.X, s.Y, f.X, f.Y);
                    computed = IntersectionCalculator.NormalizeAzimuth(azF - azR);
                    misclosure = NormalizeAngleResidual(obs.Value - computed);
                    ApplyAzimuthPartials(a, i, index, obs.Station, obs.Target, s, f, +1);
                    ApplyAzimuthPartials(a, i, index, obs.Station, reference, s, r, -1);
                    break;
                }
                case ObservationKind.Direction:
                {
                    var s = coords[obs.Station];
                    var t = coords[obs.Target];
                    double az = TraverseCalculator.AzimuthBetween(s.X, s.Y, t.X, t.Y);
                    double orient = orientations[obs.Station];
                    computed = IntersectionCalculator.NormalizeAzimuth(az - orient);
                    misclosure = NormalizeAngleResidual(obs.Value - computed);
                    ApplyAzimuthPartials(a, i, index, obs.Station, obs.Target, s, t, +1);
                    if (orientIndex.TryGetValue(obs.Station, out int oIdx))
                        a[i, oIdx] = -1.0;
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException();
            }

            l[i] = misclosure;
            residuals.Add(new Residual(
                obs.Kind, obs.Station, obs.Target, obs.Reference,
                obs.Value, computed, misclosure, obs.Sigma));
        }

        return (a, weights, l, residuals);
    }

    private static void AccumulatePoint(
        double[,] a, int row, Dictionary<string, int> index,
        string point, double dX, double dY)
    {
        if (!index.TryGetValue(point, out int baseIdx)) return;
        a[row, baseIdx] += dX;
        a[row, baseIdx + 1] += dY;
    }

    private static void ApplyAzimuthPartials(
        double[,] a, int row, Dictionary<string, int> index,
        string from, string to,
        (double X, double Y, bool IsFixed) f,
        (double X, double Y, bool IsFixed) t,
        double sign)
    {
        double dx = t.X - f.X;
        double dy = t.Y - f.Y;
        double dist2 = dx * dx + dy * dy;
        if (dist2 < 1e-18)
            throw new InvalidOperationException($"Punkty {from} i {to} pokrywają się — kąt/kierunek nieokreślony.");

        // ∂az/∂X_from = dy/d², ∂az/∂Y_from = -dx/d², ∂az/∂X_to = -dy/d², ∂az/∂Y_to = dx/d²
        // (az = atan2(dy, dx) w układzie X-północ, Y-wschód)
        double dAzDXf = dy / dist2;
        double dAzDYf = -dx / dist2;
        double dAzDXt = -dy / dist2;
        double dAzDYt = dx / dist2;
        AccumulatePoint(a, row, index, from, sign * dAzDXf, sign * dAzDYf);
        AccumulatePoint(a, row, index, to, sign * dAzDXt, sign * dAzDYt);
    }

    private static double NormalizeAngleResidual(double radians)
    {
        double value = IntersectionCalculator.NormalizeAzimuth(radians);
        if (value > Math.PI)
            value -= 2.0 * Math.PI;
        return value;
    }
}
