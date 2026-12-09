using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Estymacja podobieństwa 3D metodą Umeyamy (SVD / Kabsch + skala).
/// Własna implementacja C# — nie port zewnętrznego solvera 1:1.
/// Ulepszenia: opcjonalny rigid (s=1), wagowanie punktów, det(R)=+1 (odrzucenie odbicia).
/// </summary>
public static class UmeyamaSimilarity3D
{
    public readonly record struct Pair(double Sx, double Sy, double Sz, double Tx, double Ty, double Tz, double Weight = 1.0);

    public static SimilarityTransform3D Fit(IReadOnlyList<Pair> pairs, bool allowScale = true)
    {
        if (pairs.Count < 3)
            throw new ArgumentException("Helmert / Umeyama 3D wymaga co najmniej 3 par punktów.");

        double wSum = 0;
        double msx = 0, msy = 0, msz = 0, mtx = 0, mty = 0, mtz = 0;
        foreach (var p in pairs)
        {
            double w = Math.Max(1e-12, p.Weight);
            wSum += w;
            msx += w * p.Sx; msy += w * p.Sy; msz += w * p.Sz;
            mtx += w * p.Tx; mty += w * p.Ty; mtz += w * p.Tz;
        }
        msx /= wSum; msy /= wSum; msz /= wSum;
        mtx /= wSum; mty /= wSum; mtz /= wSum;

        // H = Σ (src−μs)(tgt−μt)^T  → Kabsch: SVD(H)=U S V^T, R = V U^T
        double h00 = 0, h01 = 0, h02 = 0, h10 = 0, h11 = 0, h12 = 0, h20 = 0, h21 = 0, h22 = 0;
        double srcVar = 0;
        foreach (var p in pairs)
        {
            double w = Math.Max(1e-12, p.Weight);
            double sx = p.Sx - msx, sy = p.Sy - msy, sz = p.Sz - msz;
            double tx = p.Tx - mtx, ty = p.Ty - mty, tz = p.Tz - mtz;
            h00 += w * sx * tx; h01 += w * sx * ty; h02 += w * sx * tz;
            h10 += w * sy * tx; h11 += w * sy * ty; h12 += w * sy * tz;
            h20 += w * sz * tx; h21 += w * sz * ty; h22 += w * sz * tz;
            srcVar += w * (sx * sx + sy * sy + sz * sz);
        }
        double invW = 1.0 / wSum;
        h00 *= invW; h01 *= invW; h02 *= invW;
        h10 *= invW; h11 *= invW; h12 *= invW;
        h20 *= invW; h21 *= invW; h22 *= invW;
        srcVar *= invW;

        var h = new[,]
        {
            { h00, h01, h02 },
            { h10, h11, h12 },
            { h20, h21, h22 }
        };
        Svd3x3(h, out double[,] u, out double[] singular, out double[,] vt);

        // R = V U^T = (V^T)^T · U^T
        double[,] v = Transpose3(vt);
        double[,] uT = Transpose3(u);
        double[,] r = Multiply3(v, uT);
        if (Det3(r) < 0)
        {
            // odbicie: odwróć ostatnią kolumnę V
            v[0, 2] = -v[0, 2];
            v[1, 2] = -v[1, 2];
            v[2, 2] = -v[2, 2];
            r = Multiply3(v, uT);
        }

        double scale = 1.0;
        if (allowScale && srcVar > 1e-18)
        {
            // Umeyama: Σ_xy = Hᵀ (H=Σ x yᵀ) → s = Tr(R Σ_xyᵀ) / σ²_x = Tr(R H) / σ²_x
            double[,] rh = Multiply3(r, h);
            double tr = rh[0, 0] + rh[1, 1] + rh[2, 2];
            scale = tr / srcVar;
            if (!double.IsFinite(scale) || scale <= 1e-9)
                scale = 1.0;
            _ = singular;
        }

        double txOut = mtx - scale * (r[0, 0] * msx + r[0, 1] * msy + r[0, 2] * msz);
        double tyOut = mty - scale * (r[1, 0] * msx + r[1, 1] * msy + r[1, 2] * msz);
        double tzOut = mtz - scale * (r[2, 0] * msx + r[2, 1] * msy + r[2, 2] * msz);

        var xf = new SimilarityTransform3D
        {
            Scale = scale,
            Tx = txOut, Ty = tyOut, Tz = tzOut,
            R00 = r[0, 0], R01 = r[0, 1], R02 = r[0, 2],
            R10 = r[1, 0], R11 = r[1, 1], R12 = r[1, 2],
            R20 = r[2, 0], R21 = r[2, 1], R22 = r[2, 2],
            PairCount = pairs.Count,
            AllowScale = allowScale
        };

        double sse = 0;
        foreach (var p in pairs)
        {
            xf.Apply(p.Sx, p.Sy, p.Sz, out double ox, out double oy, out double oz);
            double dx = ox - p.Tx, dy = oy - p.Ty, dz = oz - p.Tz;
            sse += p.Weight * (dx * dx + dy * dy + dz * dz);
        }
        double rmse = Math.Sqrt(sse / wSum);

        return new SimilarityTransform3D
        {
            Scale = xf.Scale,
            Tx = xf.Tx, Ty = xf.Ty, Tz = xf.Tz,
            R00 = xf.R00, R01 = xf.R01, R02 = xf.R02,
            R10 = xf.R10, R11 = xf.R11, R12 = xf.R12,
            R20 = xf.R20, R21 = xf.R21, R22 = xf.R22,
            PairCount = pairs.Count,
            AllowScale = allowScale,
            Rmse = rmse
        };
    }

    public static SimilarityTransform3D FitFromGcps(IReadOnlyList<GroundControlPoint> gcps, bool allowScale = true)
    {
        var pairs = new List<Pair>(gcps.Count);
        foreach (var g in gcps)
            pairs.Add(new Pair(g.LocalX, g.LocalY, g.LocalZ, g.GeoX, g.GeoY, g.GeoZ, g.Weight));
        return Fit(pairs, allowScale);
    }

    public readonly record struct RobustFitResult(SimilarityTransform3D Transform, int InlierCount, int RansacIterations);

    /// <summary>
    /// Hillclimb C1/C2/C3: opcjonalny RANSAC (odrzut outlierów) + Huber IRLS na inlierach.
    /// C3: adaptiveThreshold — próg z MAD residuali po wstępnym fit (zamiast stałego).
    /// </summary>
    public static RobustFitResult FitRobust(
        IReadOnlyList<Pair> pairs,
        bool allowScale = true,
        bool useRansac = true,
        bool useHuber = true,
        double residualThresholdMeters = 0.75,
        int ransacIterations = 48,
        int? seed = 42,
        bool adaptiveThreshold = false)
    {
        if (pairs.Count < 3)
            throw new ArgumentException("Helmert / Umeyama 3D wymaga co najmniej 3 par punktów.");

        IReadOnlyList<Pair> working = pairs;
        int inliers = pairs.Count;
        int usedIters = 0;

        double threshold = Math.Max(1e-3, residualThresholdMeters);

        if (useRansac && pairs.Count >= 4)
        {
            var rng = new Random(seed ?? 42);
            double bestScore = double.NegativeInfinity;
            List<Pair>? bestInliers = null;
            SimilarityTransform3D? bestCand = null;
            int maxIters = Math.Clamp(ransacIterations, 8, 512);
            if (adaptiveThreshold)
                maxIters = Math.Min(512, Math.Max(maxIters, pairs.Count * 16));

            // Pass 1: consensus. Adaptive → LMedS score (min median residual); else MSAC count.
            for (int iter = 0; iter < maxIters; iter++)
            {
                usedIters = iter + 1;
                var pick = new HashSet<int>();
                while (pick.Count < 3) pick.Add(rng.Next(pairs.Count));
                var sample = pick.Select(i => pairs[i]).ToList();
                SimilarityTransform3D cand;
                try { cand = Fit(sample, allowScale); }
                catch { continue; }

                var kept = new List<Pair>();
                var allD = new double[pairs.Count];
                double inlierSse = 0;
                for (int pi = 0; pi < pairs.Count; pi++)
                {
                    var p = pairs[pi];
                    cand.Apply(p.Sx, p.Sy, p.Sz, out double ox, out double oy, out double oz);
                    double d2 = (ox - p.Tx) * (ox - p.Tx) + (oy - p.Ty) * (oy - p.Ty) + (oz - p.Tz) * (oz - p.Tz);
                    double d = Math.Sqrt(d2);
                    allD[pi] = d;
                    if (d <= threshold)
                    {
                        kept.Add(p);
                        inlierSse += d2;
                    }
                }
                if (kept.Count < 3) continue;

                double score;
                if (adaptiveThreshold)
                {
                    // LMedS: minimize median residual (majority inliers).
                    var sorted = (double[])allD.Clone();
                    Array.Sort(sorted);
                    int h = Math.Max(2, (pairs.Count + 1) / 2);
                    double med = sorted[Math.Min(h - 1, sorted.Length - 1)];
                    score = -med; // higher is better
                }
                else
                {
                    double inlierRmse = Math.Sqrt(inlierSse / kept.Count);
                    score = kept.Count - 0.15 * inlierRmse;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestInliers = kept;
                    bestCand = cand;
                }
            }

            // Pass 2 (C3): LMedS-style scale from sorted residuals of best model → tight re-filter.
            if (adaptiveThreshold && bestCand is { } consensus)
            {
                var allRes = new double[pairs.Count];
                for (int i = 0; i < pairs.Count; i++)
                {
                    var p = pairs[i];
                    consensus.Apply(p.Sx, p.Sy, p.Sz, out double ox, out double oy, out double oz);
                    allRes[i] = Math.Sqrt((ox - p.Tx) * (ox - p.Tx) + (oy - p.Ty) * (oy - p.Ty) + (oz - p.Tz) * (oz - p.Tz));
                }
                Array.Sort(allRes);
                // Assume ≥50% inliers: residual at h-quantile ≈ noise scale.
                int h = Math.Max(2, (pairs.Count + 1) / 2);
                double medScale = allRes[Math.Min(h - 1, allRes.Length - 1)];
                // Lower-half MAD for robustness when contamination ≈ 50%.
                int halfN = Math.Max(2, h);
                double loc = allRes[halfN / 2];
                double madAcc = 0;
                for (int i = 0; i < halfN; i++)
                    madAcc += Math.Abs(allRes[i] - loc);
                double mad = Math.Max(1e-6, madAcc / halfN);
                double tight = Math.Clamp(Math.Max(2.5 * mad, 2.2 * medScale), 0.04, threshold);

                var refined = new List<Pair>();
                foreach (var p in pairs)
                {
                    consensus.Apply(p.Sx, p.Sy, p.Sz, out double ox, out double oy, out double oz);
                    double d = Math.Sqrt((ox - p.Tx) * (ox - p.Tx) + (oy - p.Ty) * (oy - p.Ty) + (oz - p.Tz) * (oz - p.Tz));
                    if (d <= tight)
                        refined.Add(p);
                }
                if (refined.Count >= 3)
                {
                    bestInliers = refined;
                    threshold = tight;
                }
            }

            if (bestInliers is { Count: >= 3 })
            {
                working = bestInliers;
                inliers = bestInliers.Count;
            }
        }
        else if (adaptiveThreshold && pairs.Count >= 4)
        {
            // No RANSAC: LMedS-ish soft-reject before Huber.
            try
            {
                var pre = Fit(pairs, allowScale);
                var res = new double[pairs.Count];
                for (int i = 0; i < pairs.Count; i++)
                {
                    var p = pairs[i];
                    pre.Apply(p.Sx, p.Sy, p.Sz, out double ox, out double oy, out double oz);
                    res[i] = Math.Sqrt((ox - p.Tx) * (ox - p.Tx) + (oy - p.Ty) * (oy - p.Ty) + (oz - p.Tz) * (oz - p.Tz));
                }
                var sorted = res.OrderBy(v => v).ToArray();
                int h = Math.Max(2, (pairs.Count + 1) / 2);
                double medScale = sorted[Math.Min(h - 1, sorted.Length - 1)];
                threshold = Math.Clamp(2.2 * medScale, 0.04, residualThresholdMeters);
                var kept = new List<Pair>();
                for (int i = 0; i < pairs.Count; i++)
                {
                    if (res[i] <= threshold)
                        kept.Add(pairs[i]);
                }
                if (kept.Count >= 3)
                {
                    working = kept;
                    inliers = kept.Count;
                }
            }
            catch { /* keep all */ }
        }

        SimilarityTransform3D xf = Fit(working, allowScale);
        if (useHuber && working.Count >= 3)
        {
            double huberDelta = adaptiveThreshold
                ? Math.Max(0.05, threshold * 0.9)
                : residualThresholdMeters;
            xf = FitHuber(working, allowScale, iterations: adaptiveThreshold ? 12 : 8, delta: huberDelta);
            // C4: Tukey biweight after Huber when adaptive LMedS — hard-rejects gross residuals.
            if (adaptiveThreshold)
            {
                xf = FitTukey(working, allowScale, iterations: 8, cutoff: Math.Max(0.06, huberDelta * 1.45));
                // Second Tukey pass with slightly tighter cutoff on survivors.
                xf = FitTukey(working, allowScale, iterations: 4, cutoff: Math.Max(0.05, huberDelta * 1.25));
                // Third pass: very tight polish on remaining inliers.
                xf = FitTukey(working, allowScale, iterations: 3, cutoff: Math.Max(0.04, huberDelta * 1.10));
            }
        }

        return new RobustFitResult(xf, inliers, usedIters);
    }

    /// <summary>Hillclimb C1: iteracyjne wagowanie Huber na residualach Umeyama.</summary>
    public static SimilarityTransform3D FitHuber(
        IReadOnlyList<Pair> pairs,
        bool allowScale = true,
        int iterations = 8,
        double delta = 0.75)
    {
        var weighted = pairs.Select(p => p).ToList();
        SimilarityTransform3D xf = Fit(weighted, allowScale);
        delta = Math.Max(1e-3, delta);
        for (int iter = 0; iter < iterations; iter++)
        {
            for (int i = 0; i < weighted.Count; i++)
            {
                var p = weighted[i];
                xf.Apply(p.Sx, p.Sy, p.Sz, out double ox, out double oy, out double oz);
                double r = Math.Sqrt((ox - p.Tx) * (ox - p.Tx) + (oy - p.Ty) * (oy - p.Ty) + (oz - p.Tz) * (oz - p.Tz));
                double w0 = Math.Max(1e-12, pairs[i].Weight);
                double w = r <= delta ? w0 : w0 * (delta / r);
                weighted[i] = p with { Weight = w };
            }
            xf = Fit(weighted, allowScale);
        }
        return xf;
    }

    /// <summary>Hillclimb C4: Tukey biweight — w=(1-(r/c)²)² for r&lt;c, else 0.</summary>
    public static SimilarityTransform3D FitTukey(
        IReadOnlyList<Pair> pairs,
        bool allowScale = true,
        int iterations = 6,
        double cutoff = 1.0)
    {
        var weighted = pairs.Select(p => p).ToList();
        SimilarityTransform3D xf = Fit(weighted, allowScale);
        cutoff = Math.Max(1e-3, cutoff);
        for (int iter = 0; iter < iterations; iter++)
        {
            int alive = 0;
            for (int i = 0; i < weighted.Count; i++)
            {
                var p = weighted[i];
                xf.Apply(p.Sx, p.Sy, p.Sz, out double ox, out double oy, out double oz);
                double r = Math.Sqrt((ox - p.Tx) * (ox - p.Tx) + (oy - p.Ty) * (oy - p.Ty) + (oz - p.Tz) * (oz - p.Tz));
                double w0 = Math.Max(1e-12, pairs[i].Weight);
                double u = r / cutoff;
                double w = u >= 1.0 ? 1e-9 : w0 * Math.Pow(1.0 - u * u, 2);
                if (u < 1.0) alive++;
                weighted[i] = p with { Weight = w };
            }
            if (alive < 3) break;
            xf = Fit(weighted, allowScale);
        }
        return xf;
    }

    // --- 3×3 helpers ---

    private static double Det3(double[,] m) =>
        m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
        - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
        + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

    private static double[,] Transpose3(double[,] a)
    {
        var t = new double[3, 3];
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
            t[i, j] = a[j, i];
        return t;
    }

    private static double[,] Multiply3(double[,] a, double[,] b)
    {
        var c = new double[3, 3];
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
            c[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
        return c;
    }

    /// <summary>Jacobi SVD dla 3×3: A = U · diag(s) · V^T, wynik vt = V^T.</summary>
    private static void Svd3x3(double[,] a, out double[,] u, out double[] s, out double[,] vt)
    {
        // A^T A → V (eigen), potem U = A V / σ
        var ata = Multiply3(Transpose3(a), a);
        JacobiEigen3(ata, out double[,] v, out double[] eval);
        // sort descending
        int[] order = [0, 1, 2];
        Array.Sort(order, (i, j) => eval[j].CompareTo(eval[i]));
        var vSorted = new double[3, 3];
        s = new double[3];
        for (int c = 0; c < 3; c++)
        {
            int src = order[c];
            s[c] = Math.Sqrt(Math.Max(0, eval[src]));
            for (int r = 0; r < 3; r++)
                vSorted[r, c] = v[r, src];
        }

        u = new double[3, 3];
        for (int c = 0; c < 3; c++)
        {
            double vx = vSorted[0, c], vy = vSorted[1, c], vz = vSorted[2, c];
            double ux = a[0, 0] * vx + a[0, 1] * vy + a[0, 2] * vz;
            double uy = a[1, 0] * vx + a[1, 1] * vy + a[1, 2] * vz;
            double uz = a[2, 0] * vx + a[2, 1] * vy + a[2, 2] * vz;
            double inv = s[c] > 1e-12 ? 1.0 / s[c] : 0;
            u[0, c] = ux * inv;
            u[1, c] = uy * inv;
            u[2, c] = uz * inv;
        }

        // ortonormalizacja U (Gram-Schmidt) gdy σ≈0
        OrthonormalizeColumns(u);
        vt = Transpose3(vSorted);
    }

    private static void OrthonormalizeColumns(double[,] m)
    {
        for (int c = 0; c < 3; c++)
        {
            for (int k = 0; k < c; k++)
            {
                double dot = m[0, c] * m[0, k] + m[1, c] * m[1, k] + m[2, c] * m[2, k];
                m[0, c] -= dot * m[0, k];
                m[1, c] -= dot * m[1, k];
                m[2, c] -= dot * m[2, k];
            }
            double len = Math.Sqrt(m[0, c] * m[0, c] + m[1, c] * m[1, c] + m[2, c] * m[2, c]);
            if (len < 1e-12)
            {
                // dobierz oś ortogonalną
                double ax = c == 0 ? 1 : 0, ay = c == 1 ? 1 : 0, az = c == 2 ? 1 : 0;
                if (c > 0)
                {
                    // cross previous
                    double bx = m[0, 0], by = m[1, 0], bz = m[2, 0];
                    if (c == 1)
                    {
                        ax = -by; ay = bx; az = 0;
                    }
                    else
                    {
                        ax = m[1, 0] * m[2, 1] - m[2, 0] * m[1, 1];
                        ay = m[2, 0] * m[0, 1] - m[0, 0] * m[2, 1];
                        az = m[0, 0] * m[1, 1] - m[1, 0] * m[0, 1];
                    }
                }
                m[0, c] = ax; m[1, c] = ay; m[2, c] = az;
                len = Math.Sqrt(ax * ax + ay * ay + az * az) + 1e-18;
            }
            m[0, c] /= len; m[1, c] /= len; m[2, c] /= len;
        }
    }

    private static void JacobiEigen3(double[,] aIn, out double[,] vectors, out double[] values)
    {
        var a = new double[3, 3];
        Array.Copy(aIn, a, 9);
        vectors = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };

        for (int iter = 0; iter < 32; iter++)
        {
            int p = 0, q = 1;
            double max = Math.Abs(a[0, 1]);
            if (Math.Abs(a[0, 2]) > max) { max = Math.Abs(a[0, 2]); p = 0; q = 2; }
            if (Math.Abs(a[1, 2]) > max) { max = Math.Abs(a[1, 2]); p = 1; q = 2; }
            if (max < 1e-15) break;

            double app = a[p, p], aqq = a[q, q], apq = a[p, q];
            double phi = 0.5 * Math.Atan2(2 * apq, aqq - app);
            double c = Math.Cos(phi), s = Math.Sin(phi);

            for (int k = 0; k < 3; k++)
            {
                double aik = a[k, p], aiq = a[k, q];
                a[k, p] = c * aik - s * aiq;
                a[k, q] = s * aik + c * aiq;
            }
            for (int k = 0; k < 3; k++)
            {
                double akp = a[p, k], akq = a[q, k];
                a[p, k] = c * akp - s * akq;
                a[q, k] = s * akp + c * akq;
            }
            a[p, q] = 0; a[q, p] = 0;

            for (int k = 0; k < 3; k++)
            {
                double vip = vectors[k, p], viq = vectors[k, q];
                vectors[k, p] = c * vip - s * viq;
                vectors[k, q] = s * vip + c * viq;
            }
        }

        values = [a[0, 0], a[1, 1], a[2, 2]];
    }
}
