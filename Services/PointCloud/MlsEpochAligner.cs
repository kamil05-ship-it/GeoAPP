using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Wyrównanie między epokami MLS (multi-temporal): epoka ruchoma → epoka referencyjna.
/// Pipeline: centroid + PCA (grube) → Umeyama na próbkach voxel → ICP dopracowanie.
/// Ulepszenie względem gołego ICP: odporność na duży offset początkowy i raport Δ średni.
/// </summary>
public static class MlsEpochAligner
{
    public sealed class EpochAlignmentResult
    {
        public required PointCloudBuffer ReferenceCloud { get; init; }
        public required PointCloudBuffer AlignedMovingCloud { get; init; }
        public required PointCloudBuffer MergedPreview { get; init; }
        public required SimilarityTransform3D CoarseTransform { get; init; }
        public required PointCloudIcp.RigidTransform FineIcp { get; init; }
        public double MeanDisplacementMeters { get; init; }
        public string Summary { get; init; } = "";
        public IReadOnlyList<string> LogLines { get; init; } = [];
    }

    public static async Task<EpochAlignmentResult> AlignAsync(
        PointCloudBuffer reference,
        PointCloudBuffer moving,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() => Align(reference, moving, progress, ct), ct).ConfigureAwait(false);
    }

    public static EpochAlignmentResult Align(
        PointCloudBuffer reference,
        PointCloudBuffer moving,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default,
        bool robustIcp = true,
        bool symmetricPolish = false)
    {
        if (reference.Count < 100 || moving.Count < 100)
            throw new ArgumentException("Epoki MLS wymagają ≥ 100 punktów każda.");

        var log = new List<string>();
        PointCloudProgress.Report(progress, "MLS epoki: grube wyrównanie (centroid + PCA yaw)…", 0.1, "epochs");

        var refSamples = SampleWorld(reference, 4000);
        var movSamples = SampleWorld(moving, 4000);

        var (rcx, rcy, rcz) = Centroid(refSamples);
        var (mcx, mcy, mcz) = Centroid(movSamples);

        // PCA osie XY — dopasuj yaw (dwie orientacje ±180°)
        var refAxis = PrincipalAxisXy(refSamples, rcx, rcy);
        var movAxis = PrincipalAxisXy(movSamples, mcx, mcy);
        double yaw0 = Math.Atan2(refAxis.Y, refAxis.X) - Math.Atan2(movAxis.Y, movAxis.X);
        double bestYaw = yaw0;
        double bestScore = double.PositiveInfinity;
        foreach (double yawCand in new[] { yaw0, yaw0 + Math.PI, yaw0 - Math.PI })
        {
            double score = CoarseOverlapScore(movSamples, refSamples, mcx, mcy, mcz, rcx, rcy, rcz, yawCand);
            if (score < bestScore)
            {
                bestScore = score;
                bestYaw = yawCand;
            }
        }

        // rigid: p' = R_z(yaw)·(p − c_m) + c_r
        double cy = Math.Cos(bestYaw), sy = Math.Sin(bestYaw);
        var coarse = new SimilarityTransform3D
        {
            Scale = 1,
            R00 = cy, R01 = -sy, R02 = 0,
            R10 = sy, R11 = cy, R12 = 0,
            R20 = 0, R21 = 0, R22 = 1,
            Tx = rcx - (cy * mcx - sy * mcy),
            Ty = rcy - (sy * mcx + cy * mcy),
            Tz = rcz - mcz,
            AllowScale = false,
            PairCount = movSamples.Count,
            Rmse = Math.Sqrt(Math.Max(0, bestScore))
        };
        log.Add($"Grube: yaw={bestYaw * 180 / Math.PI:F2}°, score={coarse.Rmse:F3} m");
        PointCloudProgress.Report(progress, log[^1], 0.35, "epochs");

        ct.ThrowIfCancellationRequested();
        var preAligned = PointCloudCompute.TransformParallel(moving, (x, y, z) =>
        {
            coarse.Apply(x, y, z, out double ox, out double oy, out double oz);
            return (ox, oy, oz);
        }, progress, ct);
        preAligned.Name = moving.Name + "_epoch_pre";
        preAligned.ScannerKind = ScannerKind.Mls;

        PointCloudProgress.Report(progress, "MLS epoki: ICP dopracowanie…", 0.55, "epochs");
        bool ms = robustIcp, trim = robustIcp, hub = robustIcp, nrm = robustIcp;
        var fine = PointCloudIcp.Align(preAligned, reference, maxIterations: 30, voxelSize: 0.3, pointToPlane: true, maxSamples: 6000,
            multiScale: ms, trimmed: trim, huber: hub, normalConsistency: nrm);
        foreach (double vox in new[] { 0.12, 0.16, 0.22, 0.28, 0.35 })
        {
            bool p2p = robustIcp && vox <= 0.22;
            var cand = PointCloudIcp.Align(preAligned, reference, maxIterations: 20, voxelSize: vox, pointToPlane: p2p, maxSamples: 5000,
                multiScale: ms, trimmed: trim, huber: hub, normalConsistency: nrm);
            if (cand.Rmse < fine.Rmse)
                fine = cand;
        }

        // Fine-voxel catch-up (TLS E3 / ALS G1 analogue) on the current best.
        if (robustIcp && fine.Rmse < 0.45)
        {
            var mid = PointCloudProcessingPipeline.TransformCopyPublic(preAligned, fine);
            var polish = PointCloudIcp.Align(mid, reference, maxIterations: 12, voxelSize: 0.14, pointToPlane: true, maxSamples: 5000,
                multiScale: false, trimmed: true, huber: true, normalConsistency: true);
            if (polish.Rmse <= fine.Rmse * 1.08)
            {
                fine = PointCloudProcessingPipeline.ComposePublic(fine, polish);
                log.Add($"ICP fine polish v0.14: RMSE={polish.Rmse:F4} m");
            }
        }

        if (symmetricPolish)
        {
            // Symmetric polish: average forward (mov→ref) with inverse of back (ref→mov).
            var fwd = fine;
            var back = PointCloudIcp.Align(reference, preAligned, maxIterations: 12, voxelSize: 0.28, pointToPlane: true, maxSamples: 4500,
                multiScale: ms, trimmed: trim, huber: hub, normalConsistency: nrm);
            if (back.Rmse < 0.55 && fwd.Rmse < 0.55)
            {
                var avg = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                    0.5 * (fwd.Yaw - back.Yaw),
                    0.5 * (fwd.Pitch - back.Pitch),
                    0.5 * (fwd.Roll - back.Roll),
                    0.5 * (fwd.Tx - back.Tx),
                    0.5 * (fwd.Ty - back.Ty),
                    0.5 * (fwd.Tz - back.Tz));
                fine = new PointCloudIcp.RigidTransform
                {
                    Tx = avg.Tx, Ty = avg.Ty, Tz = avg.Tz,
                    Yaw = avg.Yaw, Pitch = avg.Pitch, Roll = avg.Roll,
                    Rmse = 0.5 * (fwd.Rmse + back.Rmse),
                    Iterations = fwd.Iterations + back.Iterations
                };
                log.Add($"ICP symmetric polish: forward+back, RMSĒ={fine.Rmse:F4} m");
            }
        }

        PointCloudBuffer aligned;
        // Reject fine ICP if RMSE/jump look like divergence, or if the candidate
        // does not improve centroid alignment vs the coarse pre-align (keeps canopy/clutter from pulling).
        double jump = Math.Abs(fine.Tx) + Math.Abs(fine.Ty) + Math.Abs(fine.Tz);
        double rmseGate = robustIcp ? 0.28 : 0.18;
        double jumpGate = robustIcp ? 2.0 : 1.8;
        var candidate = PointCloudProcessingPipeline.TransformCopyPublic(preAligned, fine);
        candidate.RecalculateBounds();
        preAligned.RecalculateBounds();
        reference.RecalculateBounds();
        double centPre = CentroidDelta(preAligned, reference);
        double centFine = CentroidDelta(candidate, reference);
        bool centroidImproved = centFine + 0.005 < centPre;
        bool gateOk = fine.Rmse <= rmseGate && jump <= jumpGate;
        if (!(gateOk && centroidImproved))
        {
            log.Add($"ICP odrzucony (RMSE={fine.Rmse:F4}, |T|={jump:F3}, Δcent={centFine:F3}/{centPre:F3}) — zostawiam coarse.");
            fine = PointCloudIcp.RigidTransform.Identity;
            aligned = preAligned;
            aligned.Name = moving.Name + "_epoch_aligned";
        }
        else
        {
            log.Add($"ICP: RMSE={fine.Rmse:F4} m, iter={fine.Iterations}, Δcent {centPre:F3}→{centFine:F3} m");
            aligned = candidate;
            aligned.Name = moving.Name + "_epoch_aligned";
        }
        aligned.ScannerKind = ScannerKind.Mls;

        var (acx, acy, acz) = Centroid(SampleWorld(aligned, 1500));
        double meanDisp = Math.Sqrt(
            (acx - mcx) * (acx - mcx) + (acy - mcy) * (acy - mcy) + (acz - mcz) * (acz - mcz));

        var merged = new PointCloudBuffer { Name = "mls_epochs_merged", ScannerKind = ScannerKind.Mls };
        AppendCloud(merged, reference, epochId: 0);
        AppendCloud(merged, aligned, epochId: 1);
        merged.Trim();
        merged.RecalculateBounds();

        string summary =
            $"MLS epoki: Δ≈{meanDisp:F3} m, ICP RMSE={fine.Rmse:F4} m, yaw₀={bestYaw * 180 / Math.PI:F2}°";
        log.Add(summary);
        PointCloudProgress.Report(progress, summary, 1, "epochs");

        return new EpochAlignmentResult
        {
            ReferenceCloud = reference,
            AlignedMovingCloud = aligned,
            MergedPreview = merged,
            CoarseTransform = coarse,
            FineIcp = fine,
            MeanDisplacementMeters = meanDisp,
            Summary = summary,
            LogLines = log
        };
    }

    /// <summary>Łańcuch: epoki[0] = referencja, pozostałe wyrównaj do niej.</summary>
    public static EpochAlignmentResult AlignChain(
        IReadOnlyList<PointCloudBuffer> epochs,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (epochs.Count < 2)
            throw new ArgumentException("Potrzeba ≥ 2 epok MLS.");
        var current = Align(epochs[0], epochs[1], progress, ct);
        // Align już taguje 0/1 — dla łańcucha przebuduj merged z kolejnymi ID
        var merged = new PointCloudBuffer { Name = "mls_epochs_chain", ScannerKind = ScannerKind.Mls };
        AppendCloud(merged, epochs[0], epochId: 0);
        AppendCloud(merged, current.AlignedMovingCloud, epochId: 1);
        for (int i = 2; i < epochs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            PointCloudProgress.Report(progress, $"MLS epoki: wyrównanie epoki {i + 1}/{epochs.Count}…", (i + 1) / (double)epochs.Count, "epochs");
            current = Align(epochs[0], epochs[i], progress, ct);
            AppendCloud(merged, current.AlignedMovingCloud, epochId: (ushort)i);
        }
        merged.Trim();
        merged.RecalculateBounds();
        return new EpochAlignmentResult
        {
            ReferenceCloud = epochs[0],
            AlignedMovingCloud = current.AlignedMovingCloud,
            MergedPreview = merged,
            CoarseTransform = current.CoarseTransform,
            FineIcp = current.FineIcp,
            MeanDisplacementMeters = current.MeanDisplacementMeters,
            Summary = $"MLS łańcuch {epochs.Count} epok → {merged.Count:N0} pkt; " + current.Summary,
            LogLines = current.LogLines
        };
    }

    /// <summary>Demo: epoka B = epoka A + znany offset + szum.</summary>
    public static (PointCloudBuffer EpochA, PointCloudBuffer EpochB) CreateSyntheticEpochPair(int points = 80_000)
    {
        var a = PointCloudBuffer.CreateSynthetic(points, seed: 7, kind: ScannerKind.Mls);
        a.Name = "mls_epoch_A";
        double yaw = 1.2 * Math.PI / 180.0;
        double c = Math.Cos(yaw), s = Math.Sin(yaw);
        double tx = 0.85, ty = -0.42, tz = 0.08;
        var rng = new Random(99);
        var b = a.CloneTransformed((x, y, z) =>
        {
            double nx = c * x - s * y + tx + (rng.NextDouble() - 0.5) * 0.02;
            double ny = s * x + c * y + ty + (rng.NextDouble() - 0.5) * 0.02;
            double nz = z + tz + (rng.NextDouble() - 0.5) * 0.01;
            return (nx, ny, nz);
        });
        b.Name = "mls_epoch_B";
        b.ScannerKind = ScannerKind.Mls;
        return (a, b);
    }

    private static double CentroidDelta(PointCloudBuffer a, PointCloudBuffer b)
    {
        var sa = SampleWorld(a, 2000);
        var sb = SampleWorld(b, 2000);
        var (ax, ay, az) = Centroid(sa);
        var (bx, by, bz) = Centroid(sb);
        double dx = ax - bx, dy = ay - by, dz = az - bz;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static List<(double X, double Y, double Z)> SampleWorld(PointCloudBuffer cloud, int max)
    {
        var list = new List<(double, double, double)>(Math.Min(cloud.Count, max));
        int step = Math.Max(1, cloud.Count / max);
        for (int i = 0; i < cloud.Count; i += step)
            list.Add((cloud.OriginX + cloud.X[i], cloud.OriginY + cloud.Y[i], cloud.OriginZ + cloud.Z[i]));
        return list;
    }

    private static (double X, double Y, double Z) Centroid(List<(double X, double Y, double Z)> pts)
    {
        double x = 0, y = 0, z = 0;
        foreach (var p in pts) { x += p.X; y += p.Y; z += p.Z; }
        double inv = 1.0 / Math.Max(1, pts.Count);
        return (x * inv, y * inv, z * inv);
    }

    private static (double X, double Y) PrincipalAxisXy(List<(double X, double Y, double Z)> pts, double cx, double cy)
    {
        double cxx = 0, cxy = 0, cyy = 0;
        foreach (var p in pts)
        {
            double dx = p.X - cx, dy = p.Y - cy;
            cxx += dx * dx; cxy += dx * dy; cyy += dy * dy;
        }
        // największy wektor własny 2×2
        double trace = cxx + cyy;
        double det = cxx * cyy - cxy * cxy;
        double lambda = trace / 2 + Math.Sqrt(Math.Max(0, trace * trace / 4 - det));
        double vx = cxy, vy = lambda - cxx;
        if (Math.Abs(vx) + Math.Abs(vy) < 1e-12) { vx = 1; vy = 0; }
        double len = Math.Sqrt(vx * vx + vy * vy) + 1e-18;
        return (vx / len, vy / len);
    }

    /// <summary>Średni kwadrat NN po sztywnym yaw+centroid — do wyboru ±180°.</summary>
    private static double CoarseOverlapScore(
        List<(double X, double Y, double Z)> moving,
        List<(double X, double Y, double Z)> reference,
        double mcx, double mcy, double mcz,
        double rcx, double rcy, double rcz,
        double yaw)
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
        double acc = 0;
        int used = 0;
        int step = Math.Max(1, moving.Count / 400);
        for (int i = 0; i < moving.Count; i += step)
        {
            var m = moving[i];
            double lx = m.X - mcx, ly = m.Y - mcy, lz = m.Z - mcz;
            double rx = cy * lx - sy * ly + rcx;
            double ry = sy * lx + cy * ly + rcy;
            double rz = lz + rcz;
            double best = double.PositiveInfinity;
            foreach (var r in reference)
            {
                double dx = r.X - rx, dy = r.Y - ry, dz = r.Z - rz;
                double d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < best) best = d2;
            }
            if (best < 100) // 10 m
            {
                acc += best;
                used++;
            }
        }
        return used > 10 ? acc / used : double.PositiveInfinity;
    }

    private static void AppendCloud(PointCloudBuffer dest, PointCloudBuffer src, ushort? epochId = null)
    {
        if (!dest.HasOrigin && src.HasOrigin)
            dest.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        int start = dest.Count;
        for (int i = 0; i < src.Count; i++)
            dest.AddWorldPoint(src.OriginX + src.X[i], src.OriginY + src.Y[i], src.OriginZ + src.Z[i],
                src.Intensity[i], src.R[i], src.G[i], src.B[i],
                src.HasTime ? src.Time![i] : null,
                src.HasClassification ? src.Classification[i] : null,
                src.HasStation ? src.Station![i] : null,
                src.HasEpoch ? src.Epoch![i] : null,
                src.HasReturnNumber ? src.ReturnNumber![i] : null,
                src.HasScanAngle ? src.ScanAngle![i] : null);
        if (epochId is not null)
            dest.FillEpochRange(start, dest.Count, epochId.Value);
    }
}
