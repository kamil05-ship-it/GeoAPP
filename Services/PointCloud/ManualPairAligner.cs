using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Ręczne dopasowanie dwóch pozycji lidar (A=ref, B=ruchoma) → T_AB jako hard edge / seed Składaj.
/// </summary>
public static class ManualPairAligner
{
    public sealed class FrameItem
    {
        public required string FilePath { get; init; }
        public int Ordinal { get; init; }
        public int NameIndex { get; init; }
        public string DisplayName => System.IO.Path.GetFileName(FilePath) ?? $"frame_{Ordinal}";
        public override string ToString() => $"{Ordinal}: {DisplayName}";
    }

    /// <summary>Lista lidar*.laz (kolejność numeryczna) z folderu continuousScanning.</summary>
    public static IReadOnlyList<FrameItem> ListFrames(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return Array.Empty<FrameItem>();
        var files = ContinuousScanAssembler.OrderContinuousFramePaths(
            Directory.GetFiles(folder, "lidar*.laz")).ToList();
        if (files.Count == 0)
        {
            files = ContinuousScanAssembler.OrderContinuousFramePaths(
                Directory.GetFiles(folder, "scan_lio_*.laz")).ToList();
        }
        var list = new List<FrameItem>(files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            list.Add(new FrameItem
            {
                FilePath = files[i],
                Ordinal = i,
                NameIndex = ContinuousScanAssembler.ExtractFrameIndex(files[i])
            });
        }
        return list;
    }

    public static PointCloudBuffer LoadFramePreview(
        string path,
        int everyNth = 40,
        int maxPoints = 25_000)
    {
        var cloud = PointCloudLazIo.LoadSync(path, everyNth: Math.Max(1, everyNth), maxPoints: maxPoints);
        cloud.ScannerKind = ScannerKind.Mls;
        cloud.Name = System.IO.Path.GetFileNameWithoutExtension(path);
        return cloud;
    }

    /// <summary>
    /// Snap ICP: seed z fine-tune → Align (opcjonalnie 4-DOF) → Compose.
    /// Zwraca sztywne T_AB (B→A) + RMSE.
    /// </summary>
    public static (PointCloudIcp.RigidTransform T, double Rmse) SnapIcp(
        PointCloudBuffer cloudA,
        PointCloudBuffer cloudB,
        ManualFineTuneTransform seedFineTune,
        bool planarMotion = true)
    {
        seedFineTune.ToRigid(out double tx, out double ty, out double tz,
            out double yaw, out double pitch, out double roll);
        if (planarMotion)
        {
            pitch = 0;
            roll = 0;
        }
        var seed = PointCloudIcp.RigidTransform.FromYawPitchRoll(yaw, pitch, roll, tx, ty, tz);
        // Seed w lokalnym układzie (origin=0) — TransformCopy przebazowuje origin i psuje Compose.
        var moved = ApplyRigidLocal(cloudB, seed);
        var corr = PointCloudIcp.Align(
            moved, cloudA,
            maxIterations: 18,
            voxelSize: 0.28,
            pointToPlane: true,
            maxSamples: 5000,
            multiScale: true,
            trimmed: true,
            huber: true,
            normalConsistency: true,
            planarMotion: planarMotion);
        // 4-DOF LS bywa singularne na syntezie / mało struktury → fallback 6-DOF, potem zeruj p/r.
        if (planarMotion && !double.IsFinite(corr.Rmse))
        {
            corr = PointCloudIcp.Align(
                moved, cloudA,
                maxIterations: 18,
                voxelSize: 0.28,
                pointToPlane: true,
                maxSamples: 5000,
                multiScale: true,
                trimmed: true,
                huber: true,
                normalConsistency: true,
                planarMotion: false);
        }
        if (!double.IsFinite(corr.Rmse))
            return (seed, corr.Rmse);
        var composed = PointCloudProcessingPipeline.ComposePublic(seed, corr);
        if (planarMotion)
        {
            composed = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                composed.Yaw, 0, 0, composed.Tx, composed.Ty, composed.Tz) with
            {
                Rmse = corr.Rmse,
                Iterations = corr.Iterations
            };
        }
        else
        {
            composed = composed with { Rmse = corr.Rmse, Iterations = corr.Iterations };
        }
        return (composed, corr.Rmse);
    }

    /// <summary>p' = T·(origin+local) zapisane z powrotem jako local przy origin=0.</summary>
    private static PointCloudBuffer ApplyRigidLocal(PointCloudBuffer src, PointCloudIcp.RigidTransform t)
    {
        var dest = new PointCloudBuffer
        {
            Name = src.Name + "_seed",
            ScannerKind = src.ScannerKind
        };
        for (int i = 0; i < src.Count; i++)
        {
            double x = src.OriginX + src.X[i];
            double y = src.OriginY + src.Y[i];
            double z = src.OriginZ + src.Z[i];
            t.Apply(x, y, z, out double ox, out double oy, out double oz);
            dest.AddLocalPoint((float)ox, (float)oy, (float)oz,
                src.Intensity[i], src.R[i], src.G[i], src.B[i]);
        }
        dest.Trim();
        return dest;
    }

    public static ManualPairConstraint FromFineTune(
        int ordinalA,
        int ordinalB,
        int nameIndexA,
        int nameIndexB,
        ManualFineTuneTransform fineTune,
        bool planarMotion,
        bool hardEdge = true,
        double? snapRmse = null)
    {
        fineTune.ToRigid(out double tx, out double ty, out double tz,
            out double yaw, out double pitch, out double roll);
        if (planarMotion)
        {
            pitch = 0;
            roll = 0;
        }
        return new ManualPairConstraint
        {
            FrameOrdinalA = ordinalA,
            FrameOrdinalB = ordinalB,
            FrameNameIndexA = nameIndexA,
            FrameNameIndexB = nameIndexB,
            Tx = tx,
            Ty = ty,
            Tz = tz,
            Yaw = yaw,
            Pitch = pitch,
            Roll = roll,
            PlanarMotion = planarMotion,
            HardEdge = hardEdge,
            SnapIcpRmse = snapRmse
        };
    }

    public static ManualPairConstraint FromRigid(
        int ordinalA,
        int ordinalB,
        int nameIndexA,
        int nameIndexB,
        PointCloudIcp.RigidTransform t,
        bool planarMotion,
        bool hardEdge = true,
        double? snapRmse = null) =>
        new()
        {
            FrameOrdinalA = ordinalA,
            FrameOrdinalB = ordinalB,
            FrameNameIndexA = nameIndexA,
            FrameNameIndexB = nameIndexB,
            Tx = t.Tx,
            Ty = t.Ty,
            Tz = t.Tz,
            Yaw = t.Yaw,
            Pitch = planarMotion ? 0 : t.Pitch,
            Roll = planarMotion ? 0 : t.Roll,
            PlanarMotion = planarMotion,
            HardEdge = hardEdge,
            SnapIcpRmse = snapRmse ?? (double.IsFinite(t.Rmse) ? t.Rmse : null)
        };

    public static PointCloudIcp.RigidTransform ToRigid(ManualPairConstraint c)
    {
        double pitch = c.PlanarMotion ? 0 : c.Pitch;
        double roll = c.PlanarMotion ? 0 : c.Roll;
        return PointCloudIcp.RigidTransform.FromYawPitchRoll(
            c.Yaw, pitch, roll, c.Tx, c.Ty, c.Tz);
    }

    /// <summary>
    /// Egzekucja hard edge: pose[wb] → Compose(pose[wa], T_AB), luka rozłożona wzdłuż wa→wb.
    /// <paramref name="frameToWindow"/> mapuje ordinal klatki → indeks okna odometrii (reprezentant).
    /// </summary>
    public static int ApplyConstraints(
        IReadOnlyList<ManualPairConstraint> constraints,
        IReadOnlyList<int> frameToWindow,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log)
    {
        if (constraints.Count == 0 || poses.Count < 2) return 0;
        int applied = 0;
        foreach (var c in constraints)
        {
            if (c.FrameOrdinalA < 0 || c.FrameOrdinalB < 0) continue;
            if (c.FrameOrdinalA >= frameToWindow.Count || c.FrameOrdinalB >= frameToWindow.Count)
            {
                log.Add($"Manual pair skip {c.Label}: ordinal poza MaxFrames ({frameToWindow.Count} klatek).");
                continue;
            }
            if (c.FrameOrdinalA == c.FrameOrdinalB)
            {
                log.Add($"Manual pair skip {c.Label}: A==B.");
                continue;
            }

            int wa = frameToWindow[c.FrameOrdinalA];
            int wb = frameToWindow[c.FrameOrdinalB];
            if (wa < 0 || wb < 0 || wa >= poses.Count || wb >= poses.Count)
            {
                log.Add($"Manual pair skip {c.Label}: brak okna (wa={wa}, wb={wb}, n={poses.Count}).");
                continue;
            }

            var tAb = ToRigid(c);
            // pose_B_desired = pose_A ∘ T_AB
            var desiredB = PointCloudProcessingPipeline.ComposePublic(poses[wa], tAb);
            var curB = poses[wb];
            double dx = desiredB.Tx - curB.Tx;
            double dy = desiredB.Ty - curB.Ty;
            double dz = desiredB.Tz - curB.Tz;
            double gap = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double dyaw = desiredB.Yaw - curB.Yaw;
            while (dyaw > Math.PI) dyaw -= 2 * Math.PI;
            while (dyaw < -Math.PI) dyaw += 2 * Math.PI;

            if (!c.HardEdge)
            {
                // Soft seed: 35% pull na B.
                const double pull = 0.35;
                poses[wb] = new PointCloudIcp.RigidTransform
                {
                    Tx = curB.Tx + pull * dx,
                    Ty = curB.Ty + pull * dy,
                    Tz = curB.Tz + pull * dz,
                    Yaw = curB.Yaw + pull * dyaw,
                    Pitch = c.PlanarMotion ? curB.Pitch : curB.Pitch + pull * (desiredB.Pitch - curB.Pitch),
                    Roll = c.PlanarMotion ? curB.Roll : curB.Roll + pull * (desiredB.Roll - curB.Roll),
                    Rmse = curB.Rmse,
                    Iterations = curB.Iterations
                };
                trajectory[wb] = poses[wb].ToPose(trajectory[wb].Time, trajectory[wb].Label + "_manSoft");
                log.Add($"Manual pair soft {c.Label}: |Δ|={gap:F3} m Δyaw={dyaw * 180 / Math.PI:F2}° (pull={pull:F2})");
                applied++;
                continue;
            }

            // Hard: rozłóż lukę wzdłuż ścieżki między wa i wb (wa nieruchome), potem pin B.
            int lo = Math.Min(wa, wb);
            int hi = Math.Max(wa, wb);
            bool bIsHigh = wb == hi;
            double dPitch = c.PlanarMotion ? 0 : (desiredB.Pitch - curB.Pitch);
            double dRoll = c.PlanarMotion ? 0 : (desiredB.Roll - curB.Roll);
            for (int i = lo; i <= hi; i++)
            {
                if (i == wa) continue;
                double w = hi == lo
                    ? 1.0
                    : (bIsHigh ? (i - lo) / (double)(hi - lo) : (hi - i) / (double)(hi - lo));
                var p = poses[i];
                poses[i] = new PointCloudIcp.RigidTransform
                {
                    Tx = p.Tx + w * dx,
                    Ty = p.Ty + w * dy,
                    Tz = p.Tz + w * dz * 0.92,
                    Yaw = p.Yaw + w * dyaw,
                    Pitch = p.Pitch + w * dPitch,
                    Roll = p.Roll + w * dRoll,
                    Rmse = p.Rmse,
                    Iterations = p.Iterations
                };
                trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_man");
            }

            // Pin hard na B: pełne T_AB; przy 4-DOF zachowaj pitch/roll z odometrii.
            poses[wb] = new PointCloudIcp.RigidTransform
            {
                Tx = desiredB.Tx,
                Ty = desiredB.Ty,
                Tz = desiredB.Tz,
                Yaw = desiredB.Yaw,
                Pitch = c.PlanarMotion ? curB.Pitch : desiredB.Pitch,
                Roll = c.PlanarMotion ? curB.Roll : desiredB.Roll,
                Rmse = curB.Rmse,
                Iterations = curB.Iterations
            };
            trajectory[wb] = poses[wb].ToPose(trajectory[wb].Time, trajectory[wb].Label + "_manHard");
            log.Add(
                $"Manual pair hard {c.Label}: okna {wa}↔{wb}, |Δ| przed={gap:F3} m, " +
                $"Δyaw={dyaw * 180 / Math.PI:F2}°" +
                (c.SnapIcpRmse is double r && double.IsFinite(r) ? $", snapICP={r:F3}" : ""));
            applied++;
        }
        return applied;
    }

}
