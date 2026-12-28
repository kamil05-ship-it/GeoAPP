using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Wspólny runner LIO + SLAM dla MLS (i opcjonalnie TLS/ALS).
/// Wybór metody zmienia profil ICP / mapę / pętle — bez wpinania zewnętrznych binarek 1:1.
/// </summary>
public static class LioSlamPipeline
{
    public static PointCloudProcessingResult RunMls(
        PointCloudBuffer cloud,
        LioMethodId lioId,
        SlamMethodId slamId,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null)
    {
        var lioOpt = PipelineMethodCatalog.FindLio(lioId);
        var slamOpt = PipelineMethodCatalog.FindSlam(slamId);
        var profile = LioOdometryProfile.For(lioId);
        var log = new List<string>
        {
            $"LIO: {lioOpt.DisplayName}",
            $"SLAM: {slamOpt.DisplayName}",
            SlamLioPublicationQa.LioMethodCard(lioId),
            SlamLioPublicationQa.HybridNoMrpDeskewNote(),
            NdtAndTlsRegistration.HonestMetricName(lioOpt.DisplayName)
        };
        PointCloudProgress.Report(progress, log[0], 0.03, "mls");
        PointCloudProgress.Report(progress, log[1], 0.04, "mls");

        var chunks = PointCloudProcessingPipeline.SplitStationsPublic(cloud, preferTime: true, profile.TargetChunkPoints);
        log.Add($"Okna odometrii: {chunks.Count}");
        PointCloudProgress.Report(progress, log[^1], 0.06, "mls");

        var trajectory = new List<TrajectoryPose>(chunks.Count);
        var world = new PointCloudBuffer { Name = cloud.Name + "_mls", ScannerKind = ScannerKind.Mls };
        PointCloudBuffer? localMap = null;
        PointCloudBuffer? prevChunk = null;
        var abs = PointCloudIcp.RigidTransform.Identity;
        var poseList = new List<PointCloudIcp.RigidTransform>(chunks.Count);
        double rmseSum = 0;
        int rmseN = 0;
        int rmseFailN = 0;

        for (int i = 0; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double frac = 0.08 + 0.62 * ((i + 1) / (double)Math.Max(1, chunks.Count));
            double rem = JobEtaManual.Assemble.RemainingOdom(i + 1, chunks.Count)
                         + JobEtaManual.Assemble.RemainingAfterOdom(chunks.Count, slamId);
            PointCloudProgress.Report(progress, $"LIO {lioOpt.ShortLabel}: okno {i + 1}/{chunks.Count}…", frac, "mls", rem);

            var chunk = chunks[i];
            var delta = EstimateDelta(chunk, prevChunk, localMap, profile, abs, i);
            bool deltaOk = i == 0 || double.IsFinite(delta.Rmse);

            if (i > 0)
            {
                if (!deltaOk)
                {
                    // Inf/NaN = brak korespondencji. Nie wliczaj do średniej i nie aplikuj „refine”
                    // (ContinuousTimeSplit potrafił złożyć Inf+finite → ruch z etykietą Inf).
                    rmseFailN++;
                    log.Add($"LIO okno {i}: ICP FAIL (RMSE non-finite) — Identity, bez LC.");
                    delta = PointCloudIcp.RigidTransform.Identity;
                }
                else
                {
                    rmseSum += delta.Rmse;
                    rmseN++;
                }
            }

            abs = PointCloudProcessingPipeline.ComposePublic(abs, delta);
            poseList.Add(abs);
            double time = cloud.HasTime && chunk.HasTime && chunk.Count > 0 ? chunk.Time![0] : i;
            trajectory.Add(abs.ToPose(time, $"mls_{i}_{lioOpt.ShortLabel}"));

            if (profile.ScanToMap || localMap is null)
                localMap = PointCloudProcessingPipeline.MergeLocalMapPublic(localMap, chunk, abs, profile.LocalMapMaxPoints, profile.LocalMapVoxel);
            prevChunk = chunk;

            // Online LC tylko przy zdrowym kroku — Inf→Identity zbija pozycje w (0,0) i LC warpuje mapę.
            int tried = rmseN + rmseFailN;
            bool odomHealthyEnough = rmseFailN == 0 || (tried >= 3 && rmseFailN * 3 < tried);
            if (i > 8 && deltaOk && odomHealthyEnough && UsesOnlineLoops(slamId))
            {
                PointCloudProcessingPipeline.TryLoopClosurePublic(trajectory, i, chunks, ref abs, log, radiusMeters: 5);
                poseList[^1] = abs;
            }
        }

        int odomTried = rmseN + rmseFailN;
        // ≥1/3 FAIL albo same FAIL → nie ruszaj global refine / hierarchii / Laplace (Hybrid★, sesja*, Survey*).
        bool odomBroken = odomTried > 0 && (rmseN == 0 || rmseFailN * 3 >= odomTried);
        if (odomBroken)
        {
            log.Add(
                $"SLAM pominięty: odometria ICP FAIL {rmseFailN}/{odomTried} (Inf/NaN) — " +
                "bez global refine / LC batch (zachowuję trajektorię odometrii).");
        }
        else
        {
            var beforeLoop = trajectory.Select(t => new TrajectoryPose
            {
                Time = t.Time, X = t.X, Y = t.Y, Z = t.Z, Yaw = t.Yaw, Pitch = t.Pitch, Roll = t.Roll, Label = t.Label
            }).ToList();
            ApplySlam(slamId, chunks, poseList, trajectory, log, progress, ct, gpsTrack);
            var two = SlamLioPublicationQa.MeasureLoopDrift(beforeLoop, trajectory);
            log.Add(two.Summary);
            log.Add(SlamLioPublicationQa.FactorLog(icpMoved: true, loopMoved: slamId != SlamMethodId.None, gnssMoved: gpsTrack is { Count: >= 3 }));
            log.Add(SlamLioPublicationQa.LoopConstraintNote(two.GlobalErrorM));
        }

        PointCloudProgress.Report(progress, "MLS: składanie chmury (CPU Parallel)…", 0.92, "mls");
        world = new PointCloudBuffer { Name = cloud.Name + "_mls", ScannerKind = ScannerKind.Mls };
        for (int i = 0; i < chunks.Count; i++)
            PointCloudProcessingPipeline.AppendTransformedPublic(world, chunks[i], poseList[i], ct);
        world.Trim();
        world.RecalculateBounds();

        // synchronizuj trajectory z finalnymi pozami
        for (int i = 0; i < poseList.Count; i++)
        {
            var t = trajectory[i];
            trajectory[i] = poseList[i].ToPose(t.Time, t.Label);
        }

        // Nigdy nie raportuj RMSE=∞ / pustego „RMSE= m” — tylko skończona średnia albo FAIL.
        double rmse = rmseN > 0 ? rmseSum / rmseN : double.NaN;
        string rmseText = FormatRmseText(rmse, rmseFailN, odomTried);
        string summary =
            $"MLS · {lioOpt.ShortLabel} + {slamOpt.ShortLabel}: {chunks.Count} pose, RMSE={rmseText}, pkt={world.Count}" +
            (odomBroken ? " · refine OFF" : "") +
            (lioOpt.IsRecommended && slamOpt.IsRecommended ? " · ★ zestaw zalecany" : "");
        log.Add(summary);
        PointCloudProgress.Report(progress, summary, 1, "mls");

        return new PointCloudProcessingResult
        {
            AlignedCloud = world,
            Trajectory = trajectory,
            ScannerKind = ScannerKind.Mls,
            Summary = summary,
            Rmse = rmse,
            StationCount = chunks.Count,
            LogLines = log,
            LioMethod = lioId,
            SlamMethod = slamId,
            LioDisplayName = lioOpt.DisplayName,
            SlamDisplayName = slamOpt.DisplayName,
            RefineRejected = odomBroken
        };
    }

    /// <summary>Tekst RMSE do UI — bez ∞ / Inf (Avalonia czasem renderuje „RMSE= m”).</summary>
    public static string FormatRmseText(double rmse, int failN = 0, int triedN = 0)
    {
        if (double.IsFinite(rmse))
            return failN > 0 ? $"{rmse:F3} m ({failN}/{Math.Max(triedN, failN)} FAIL)" : $"{rmse:F3} m";
        return failN > 0 || triedN > 0 ? $"FAIL ({failN}/{Math.Max(triedN, failN)})" : "FAIL";
    }

    private static PointCloudIcp.RigidTransform EstimateDelta(
        PointCloudBuffer chunk,
        PointCloudBuffer? prevChunk,
        PointCloudBuffer? localMap,
        LioOdometryProfile profile,
        PointCloudIcp.RigidTransform currentAbs,
        int index)
    {
        if (index == 0)
            return PointCloudIcp.RigidTransform.Identity;

        double voxel = profile.VoxelSize;
        if (profile.AdaptiveVoxel && prevChunk is not null)
        {
            // większy ruch → nieco grubszy voxel (stabilność), mały ruch → gęstszy
            double motion = Math.Abs(currentAbs.Tx) + Math.Abs(currentAbs.Ty); // rough scale
            voxel = Math.Clamp(profile.VoxelSize * (0.85 + Math.Min(0.5, motion * 0.002)), 0.15, 1.2);
        }

        PointCloudIcp.RigidTransform raw;
        if (profile.ContinuousTimeSplit && chunk.Count > 400)
        {
            var (a, b) = SplitChunkInHalf(chunk);
            PointCloudBuffer target = profile.ScanToMap && localMap is not null ? localMap : prevChunk!;
            var d1 = PointCloudIcp.Align(a, target, profile.MaxIterations / 2 + 1, voxel, profile.PointToPlane, profile.MaxSamples / 2,
                multiScale: true, trimmed: true, huber: true);
            // Pół-okno Inf: nie Compose(Inf, finite) — Max(Rmse)=Inf + ruch z drugiej połowy psuł mapę (LI0*).
            if (!double.IsFinite(d1.Rmse))
                return PointCloudIcp.RigidTransform.Identity with { Rmse = double.PositiveInfinity, Iterations = d1.Iterations };
            var mid = PointCloudProcessingPipeline.ComposePublic(PointCloudIcp.RigidTransform.Identity, d1);
            var bMoved = PointCloudProcessingPipeline.TransformCopyPublic(b, mid);
            var d2 = PointCloudIcp.Align(bMoved, target, profile.MaxIterations / 2 + 1, voxel, profile.PointToPlane, profile.MaxSamples / 2,
                multiScale: true, trimmed: true, huber: true);
            if (!double.IsFinite(d2.Rmse))
                return PointCloudIcp.RigidTransform.Identity with { Rmse = double.PositiveInfinity, Iterations = d1.Iterations + d2.Iterations };
            raw = PointCloudProcessingPipeline.ComposePublic(d1, d2);
        }
        else
        {
            PointCloudBuffer refCloud;
            if (profile.ScanToMap && localMap is not null)
                refCloud = localMap;
            else if (prevChunk is not null)
                refCloud = prevChunk;
            else
                return PointCloudIcp.RigidTransform.Identity;

            raw = PointCloudIcp.Align(chunk, refCloud, profile.MaxIterations, voxel, profile.PointToPlane, profile.MaxSamples,
                multiScale: true, trimmed: true, huber: true);
        }

        if (!double.IsFinite(raw.Rmse))
            return PointCloudIcp.RigidTransform.Identity with { Rmse = double.PositiveInfinity, Iterations = raw.Iterations };

        return DampMotion(raw, profile.MotionDamping);
    }

    /// <summary>Miesza delta ICP z Identity — większe damping = mniej skoków (ścieżka survey / Survey MLS).</summary>
    internal static PointCloudIcp.RigidTransform DampMotion(PointCloudIcp.RigidTransform delta, double damping)
    {
        double d = Math.Clamp(damping, 0, 0.95);
        if (d <= 1e-9) return delta;
        double keep = 1.0 - d;
        return new PointCloudIcp.RigidTransform
        {
            Tx = delta.Tx * keep,
            Ty = delta.Ty * keep,
            Tz = delta.Tz * keep,
            Yaw = delta.Yaw * keep,
            Pitch = delta.Pitch * keep,
            Roll = delta.Roll * keep,
            Rmse = delta.Rmse,
            Iterations = delta.Iterations
        };
    }

    internal static bool UsesOnlineLoops(SlamMethodId slamId) => slamId is
        SlamMethodId.SoftProximityLoops or
        SlamMethodId.PoseGraphBatch or
        SlamMethodId.SessionRefineStyle or
        SlamMethodId.MultiSessionStyle or
        SlamMethodId.SurveyPairwiseStyle or
        SlamMethodId.PoseGraphGnssAware;

    public static (PointCloudBuffer A, PointCloudBuffer B) SplitChunkInHalfPublic(PointCloudBuffer chunk) =>
        SplitChunkInHalf(chunk);

    /// <summary>
    /// Time-ordered equal split into N parts (N≥2). Used by RAW×MRP remesh to match MRP density
    /// so each primary CT-arc is ~1 pose step (korytarz thin walls).
    /// </summary>
    public static List<PointCloudBuffer> SplitChunkIntoNPublic(PointCloudBuffer chunk, int parts) =>
        SplitChunkIntoN(chunk, parts);

    private static (PointCloudBuffer A, PointCloudBuffer B) SplitChunkInHalf(PointCloudBuffer chunk)
    {
        var parts = SplitChunkIntoN(chunk, 2);
        if (parts.Count >= 2) return (parts[0], parts[1]);
        if (parts.Count == 1) return (parts[0], new PointCloudBuffer { Name = chunk.Name + "_b", ScannerKind = chunk.ScannerKind });
        return (
            new PointCloudBuffer { Name = chunk.Name + "_a", ScannerKind = chunk.ScannerKind },
            new PointCloudBuffer { Name = chunk.Name + "_b", ScannerKind = chunk.ScannerKind });
    }

    private static List<PointCloudBuffer> SplitChunkIntoN(PointCloudBuffer chunk, int parts)
    {
        parts = Math.Clamp(parts, 1, 32);
        var result = new List<PointCloudBuffer>(parts);
        if (chunk.Count == 0 || parts <= 1)
        {
            result.Add(chunk);
            return result;
        }

        int[] order;
        if (chunk.HasTime && chunk.Time is not null && chunk.Count >= 2)
        {
            order = new int[chunk.Count];
            for (int i = 0; i < chunk.Count; i++) order[i] = i;
            Array.Sort(order, (ia, ib) => chunk.Time[ia].CompareTo(chunk.Time[ib]));
        }
        else
        {
            order = new int[chunk.Count];
            for (int i = 0; i < chunk.Count; i++) order[i] = i;
        }

        for (int p = 0; p < parts; p++)
        {
            var buf = new PointCloudBuffer
            {
                Name = chunk.Name + "_p" + p,
                ScannerKind = chunk.ScannerKind
            };
            buf.SetOrigin(chunk.OriginX, chunk.OriginY, chunk.OriginZ);
            result.Add(buf);
        }

        for (int k = 0; k < order.Length; k++)
        {
            int destIdx = Math.Min(parts - 1, (int)((long)k * parts / order.Length));
            int i = order[k];
            result[destIdx].AddLocalPoint(
                chunk.X[i], chunk.Y[i], chunk.Z[i], chunk.Intensity[i],
                chunk.R[i], chunk.G[i], chunk.B[i],
                chunk.HasTime ? chunk.Time![i] : null);
        }
        for (int p = 0; p < result.Count; p++)
            result[p].Trim();
        result.RemoveAll(b => b.Count == 0);
        return result.Count > 0 ? result : [chunk];
    }

    public static void ApplySlamPublic(
        SlamMethodId slamId,
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        IProgress<string> progress,
        CancellationToken ct,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null,
        ClosedLoopPolicy closedLoop = ClosedLoopPolicy.CharacteristicPoint) =>
        ApplySlamPublic(slamId, chunks, poses, trajectory, log,
            PointCloudProgress.FromString(progress), ct, gpsTrack, closedLoop);

    public static void ApplySlamPublic(
        SlamMethodId slamId,
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null,
        ClosedLoopPolicy closedLoop = ClosedLoopPolicy.CharacteristicPoint) =>
        ApplySlam(slamId, chunks, poses, trajectory, log, progress, ct, gpsTrack, closedLoop);

    /// <summary>
    /// Domknięcie first↔last (ICP + rozkład luki + pin) — np. po NeighborPosePolish.
    /// No-op gdy polityka Off / Auto bez wykrytego powrotu.
    /// maxGap ≤ ~120 m — bezpieczne przed merge chmury (duży rozkład = non-rigid morph).
    /// </summary>
    public static void ApplyClosedLoopPublic(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        ClosedLoopPolicy closedLoop,
        string tag = "ReClose")
    {
        if (!ResolveClosedLoop(closedLoop, poses, log)) return;
        CloseLoopFirstLast(chunks, poses, trajectory, log, tag);
    }

    /// <summary>
    /// Domknięcie first↔last TYLKO na trajektorii (bez ICP map) — survey close pre-merge (remesh)
    /// albo po locku chmury. Większy maxGap niż <see cref="ApplyClosedLoopPublic"/>.
    /// ★ CharacteristicPoint: nie skipuj LooksFolded (anti-fold blokuje LC w SLAM; tu poza→remesh).
    /// Auto: nadal ResolveClosedLoop (fold / brak powrotu → no-op).
    /// </summary>
    public static void ApplyTrajOnlyClosedLoopPublic(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        ClosedLoopPolicy closedLoop,
        string tag = "TrajOnly")
    {
        if (closedLoop == ClosedLoopPolicy.Off)
        {
            log.Add("ClosedLoop=Off — bez return-pin first↔last.");
            return;
        }
        if (closedLoop == ClosedLoopPolicy.CharacteristicPoint)
        {
            if (!LooksLikeRealReturn(poses, out double gap, out double len))
            {
                LooksFolded(poses, out double ext, out _);
                log.Add(
                    $"ClosedLoop=★ traj-only skip: not a real return (gap={gap:F2} m, L≈{len:F1} m, XY≈{ext:F1}). " +
                    "Pin stays off while the path is open or LooksFolded.");
                return;
            }
            log.Add("ClosedLoop=★ CharacteristicPoint — real return, pin pozycji (yaw słaby).");
            CloseLoopTrajOnly(poses, trajectory, log, tag);
            return;
        }
        if (!ResolveClosedLoop(closedLoop, poses, log)) return;
        CloseLoopTrajOnly(poses, trajectory, log, tag);
    }

    /// <summary>
    /// Heurystyka powrotu: start≈end względem długości trasy (nie hard-pin globalnie).
    /// </summary>
    public static bool LooksLikeClosedLoop(
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        out double gapMeters,
        out double pathLenMeters)
    {
        gapMeters = 0;
        pathLenMeters = 0;
        if (poses.Count < 8) return false;
        for (int i = 1; i < poses.Count; i++)
        {
            double dx = poses[i].Tx - poses[i - 1].Tx;
            double dy = poses[i].Ty - poses[i - 1].Ty;
            double dz = poses[i].Tz - poses[i - 1].Tz;
            pathLenMeters += Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        var a = poses[0];
        var b = poses[^1];
        double gx = b.Tx - a.Tx, gy = b.Ty - a.Ty, gz = b.Tz - a.Tz;
        gapMeters = Math.Sqrt(gx * gx + gy * gy + gz * gz);
        if (pathLenMeters < 20) return false;
        // Powrót: mały gap absolutny LUB gap ≪ długość (out-and-back / pętla).
        if (gapMeters <= 8.0) return true;
        if (gapMeters <= 18.0 && gapMeters / pathLenMeters <= 0.12) return true;
        return false;
    }

    /// <summary>
    /// Real return: the end is near the start, the path left the start, the approach is continuous,
    /// and the trajectory is not LooksFolded. A small gap alone is not a return.
    /// </summary>
    public static bool LooksLikeRealReturn(
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        out double gapMeters,
        out double pathLenMeters)
    {
        gapMeters = 0;
        pathLenMeters = 0;
        if (poses.Count < 8) return false;
        if (LooksFolded(poses, out _, out pathLenMeters))
        {
            gapMeters = FirstLastGapMeters(poses);
            return false;
        }
        if (!LooksLikeClosedLoop(poses, out gapMeters, out pathLenMeters))
            return false;

        var start = poses[0];
        double far = 0;
        var steps = new List<double>(poses.Count);
        for (int i = 0; i < poses.Count; i++)
        {
            double dx = poses[i].Tx - start.Tx;
            double dy = poses[i].Ty - start.Ty;
            double dz = poses[i].Tz - start.Tz;
            far = Math.Max(far, Math.Sqrt(dx * dx + dy * dy + dz * dz));
            if (i == 0) continue;
            double sx = poses[i].Tx - poses[i - 1].Tx;
            double sy = poses[i].Ty - poses[i - 1].Ty;
            double sz = poses[i].Tz - poses[i - 1].Tz;
            steps.Add(Math.Sqrt(sx * sx + sy * sy + sz * sz));
        }
        if (far < Math.Max(12.0, gapMeters * 3.0))
            return false;

        steps.Sort();
        double med = steps.Count > 0 ? steps[steps.Count / 2] : 0;
        int approachIdx = Math.Max(1, poses.Count * 7 / 8);
        var ap = poses[approachIdx];
        double ax = ap.Tx - start.Tx, ay = ap.Ty - start.Ty, az = ap.Tz - start.Tz;
        double approach = Math.Sqrt(ax * ax + ay * ay + az * az);
        // A teleported last pose leaves the previous stretch far from the start.
        if (approach > gapMeters + Math.Max(4.0, med * 6.0) && approach > gapMeters * 2.5)
            return false;
        return true;
    }

    /// <summary>Max(ΔX, ΔY) poz trajektorii — rozciągłość w planie (nie L ścieżki).</summary>
    public static double PathExtentXyMeters(IReadOnlyList<PointCloudIcp.RigidTransform> poses)
    {
        if (poses.Count == 0) return 0;
        double minX = poses[0].Tx, maxX = poses[0].Tx;
        double minY = poses[0].Ty, maxY = poses[0].Ty;
        for (int i = 1; i < poses.Count; i++)
        {
            double x = poses[i].Tx, y = poses[i].Ty;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        return Math.Max(maxX - minX, maxY - minY);
    }

    /// <summary>
    /// Ostatnia ćwiartka trajektorii — jedyne miejsce, gdzie LC może domykać do startu (★/Auto).
    /// </summary>
    public static bool IsReturnToStartWindow(int index, int count)
    {
        if (count < 8 || index < 0) return false;
        return index >= (count * 3) / 4;
    }

    /// <summary>
    /// Wir / kłębek / smeared blob: długa ścieżka przy małym extent XY.
    /// Out-and-back zdrowe ≈0.25–0.5; czysty spiral &lt;0.10; smeared blob 0193 często &lt;0.18
    /// albo kompaktowy extent mimo zygzaka L.
    /// Przy fold LC+pin zbija chmurę w jednym miejscu.
    /// </summary>
    public static bool LooksFolded(
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        out double extentXyMeters,
        out double pathLenMeters)
    {
        extentXyMeters = 0;
        pathLenMeters = 0;
        if (poses.Count < 10) return false;
        for (int i = 1; i < poses.Count; i++)
        {
            double dx = poses[i].Tx - poses[i - 1].Tx;
            double dy = poses[i].Ty - poses[i - 1].Ty;
            double dz = poses[i].Tz - poses[i - 1].Tz;
            pathLenMeters += Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        extentXyMeters = PathExtentXyMeters(poses);
        if (pathLenMeters < 40) return false;
        double ratio = extentXyMeters / pathLenMeters;
        // 0.18: łapie smeared blob (L≈275, XY≪L) bez false-positive na sesja (~306/1198≈0.26).
        if (ratio < 0.18) return true;
        // Compact wander in the same pose frame as Tx/Ty. Expected span grows with L.
        // trial-2 GT in the first-pose frame is extent ≈ 33.35 m at L ≈ 136.36 m (ratio ≈ 0.245).
        // The old absolute extent < 55 m treated that loop as folded and disabled SLAM/pin.
        if (pathLenMeters >= 100 && extentXyMeters < 0.22 * pathLenMeters)
            return true;
        return false;
    }

    private static bool ResolveClosedLoop(
        ClosedLoopPolicy policy,
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        List<string> log)
    {
        if (policy == ClosedLoopPolicy.Off)
        {
            log.Add("ClosedLoop=Off — bez return-pin first↔last.");
            return false;
        }
        if (LooksFolded(poses, out double ext, out double len))
        {
            log.Add(
                $"ClosedLoop=skip anti-fold: XY≈{ext:F1} m / L≈{len:F1} m (ratio={ext / Math.Max(len, 1e-6):F3}) — " +
                "napraw odometrię/IMU, nie pin. Znane XYH = Georef po składaniu.");
            return false;
        }
        if (policy == ClosedLoopPolicy.CharacteristicPoint)
        {
            if (!LooksLikeRealReturn(poses, out double starGap, out double starLen))
            {
                log.Add(
                    $"ClosedLoop=★ skip: not a real return (gap={starGap:F2} m / L≈{starLen:F1} m). " +
                    "Open or folded path is not pinned.");
                return false;
            }
            log.Add("ClosedLoop=★ CharacteristicPoint — real return, pin pozycji (yaw słaby).");
            return true;
        }
        bool hit = LooksLikeClosedLoop(poses, out double gap, out double pathLen);
        log.Add(hit
            ? $"ClosedLoop=Auto: wykryty powrót |Δ|={gap:F2} m / L≈{pathLen:F1} m → pin pozycji."
            : $"ClosedLoop=Auto: brak powrotu (|Δ|={gap:F2} m / L≈{pathLen:F1} m) — otwarta trasa.");
        return hit;
    }

    private static void ApplySlam(
        SlamMethodId slamId,
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null,
        ClosedLoopPolicy closedLoop = ClosedLoopPolicy.CharacteristicPoint)
    {
        bool closeLoop = ResolveClosedLoop(closedLoop, poses, log);
        if (LooksFolded(poses, out double foldExt, out double foldLen))
        {
            log.Add(
                $"SLAM anti-fold: zachowaj odometrię bez LC/refine/pin " +
                $"(XY≈{foldExt:F1} m / L≈{foldLen:F1} m). Znane XYH = Georef po składaniu.");
            PointCloudProgress.Report(progress, "SLAM: anti-fold — odometria bez LC", 0.915, "slam",
                poses.Count * JobEtaManual.Assemble.MergePerWindowSec);
            return;
        }
        switch (slamId)
        {
            case SlamMethodId.None:
                log.Add("SLAM: pominięty (sama odometria).");
                if (closeLoop)
                    CloseLoopFirstLast(chunks, poses, trajectory, log, "OdomOnly");
                return;

            case SlamMethodId.SoftProximityLoops:
                // Online already ran; second pass wider radius from mid-trajectory,
                // then a closing pass on the last poses (out-and-back return).
                PointCloudProgress.Report(progress, "SLAM: soft proximity loops…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                int mid = Math.Max(6, poses.Count / 3);
                for (int i = mid; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    bool ret = closeLoop && IsReturnToStartWindow(i, poses.Count);
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 18, allowReturnToStart: ret);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                PointCloudProgress.Report(progress, "SLAM: soft proximity close…", 0.82, "slam",
                    JobEtaManual.Assemble.SlamFinishSec * 2);
                int closeFrom = Math.Max(mid, poses.Count - 5);
                for (int i = closeFrom; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 24, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                int ultraFrom = Math.Max(closeFrom, poses.Count - 3);
                for (int i = ultraFrom; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 30, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                if (closeLoop)
                    CloseLoopFirstLast(chunks, poses, trajectory, log, "SoftProximity");
                log.Add(closeLoop
                    ? "SLAM: soft proximity loops + first↔last ICP + closed-loop pin."
                    : "SLAM: soft proximity loops (online + wide second; bez return-pin first≠last).");
                PointCloudProgress.Report(progress, "SLAM: soft proximity gotowy", 0.915, "slam",
                    poses.Count * JobEtaManual.Assemble.MergePerWindowSec);
                return;

            case SlamMethodId.GlobalIcpRefine:
                PointCloudProgress.Report(progress, "SLAM: global ICP refine…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: true, progress: progress);
                break;

            case SlamMethodId.HierarchicalMultiView:
                PointCloudProgress.Report(progress, "SLAM: hierarchiczny multi-view…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                HierarchicalRefine(chunks, poses, trajectory, log, ct, progress);
                break;

            case SlamMethodId.SessionRefineStyle:
                PointCloudProgress.Report(progress, "SLAM: session session-style…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                ReportSlamLoops(progress, poses.Count, 0.72, 0.78, "session loops");
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    bool ret = closeLoop && IsReturnToStartWindow(i, poses.Count);
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 8, allowReturnToStart: ret);
                    poses[i] = abs;
                    if ((i % 16) == 0 || i + 1 == poses.Count)
                        ReportSlamLoopTick(progress, i + 1, poses.Count, 0.72, 0.78, slamId);
                }
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false, progress: progress);
                if (closeLoop)
                    CloseLoopFirstLast(chunks, poses, trajectory, log, "Session-refine");
                break;

            case SlamMethodId.MultiSessionStyle:
                PointCloudProgress.Report(progress, "SLAM: multi-session session-style…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                HierarchicalRefine(chunks, poses, trajectory, log, ct, progress);
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    bool ret = closeLoop && IsReturnToStartWindow(i, poses.Count);
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 10, allowReturnToStart: ret);
                    poses[i] = abs;
                }
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false, progress: progress);
                if (closeLoop)
                    CloseLoopFirstLast(chunks, poses, trajectory, log, "Multi-session");
                log.Add("Multi-session: hierarchia + soft loops + global (bez Laplace).");
                break;

            case SlamMethodId.SurveyPairwiseStyle:
                PointCloudProgress.Report(progress, "SLAM: Survey pairwise refine…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                HighOverlapPairwise(chunks, poses, trajectory, log, ct, progress);
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false, maxRmseAccept: 0.35, progress: progress);
                if (closeLoop)
                    CloseLoopFirstLast(chunks, poses, trajectory, log, "Survey-pairwise");
                log.Add("Survey pairwise refine: pairwise overlap + strict global (bez Laplace).");
                break;

            case SlamMethodId.PoseGraphGnssAware:
                PointCloudProgress.Report(progress, "SLAM: pose-graph + GNSS-aware…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    bool ret = closeLoop && IsReturnToStartWindow(i, poses.Count);
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 6, allowReturnToStart: ret);
                    poses[i] = abs;
                    if ((i % 16) == 0 || i + 1 == poses.Count)
                        ReportSlamLoopTick(progress, i + 1, poses.Count, 0.72, 0.78, slamId);
                }
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false, progress: progress);
                ApplyGnssAnchors(poses, trajectory, log, gpsTrack);
                PointCloudProgress.Report(progress, "SLAM: batch smooth + GNSS…", 0.90, "slam",
                    JobEtaManual.Assemble.SlamFinishSec);
                BatchSmooth(poses, log);
                if (closeLoop)
                    CloseLoopFirstLast(chunks, poses, trajectory, log, "PG+GNSS");
                break;

            default: // PoseGraphBatch ★
                PointCloudProgress.Report(progress, "SLAM: pose-graph + batch…", 0.72, "slam",
                    JobEtaManual.Assemble.EstimateSlamSeconds(poses.Count, slamId));
                for (int i = 0; i < poses.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var abs = poses[i];
                    bool ret = closeLoop && IsReturnToStartWindow(i, poses.Count);
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 10, allowReturnToStart: ret);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                    // Co 16 (nie 8) — mniej Progress flood (PC cbfc577: Progress+StringBuilder race).
                    if ((i % 16) == 0 || i + 1 == poses.Count)
                        ReportSlamLoopTick(progress, i + 1, poses.Count, 0.72, 0.78, slamId, "pętle");
                }
                // Mid + closing passes (SoftProximity-style) before global refine.
                int pgMid = Math.Max(6, poses.Count / 3);
                PointCloudProgress.Report(progress, "SLAM: pose-graph mid loops…", 0.78, "slam",
                    JobEtaManual.Assemble.RemainingGlobalRefine(1, poses.Count)
                    + (poses.Count - pgMid) * JobEtaManual.Assemble.SlamLoopPerPoseSec);
                for (int i = pgMid; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    bool ret = closeLoop && IsReturnToStartWindow(i, poses.Count);
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 16, allowReturnToStart: ret);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                int pgClose = Math.Max(pgMid, poses.Count - 5);
                PointCloudProgress.Report(progress, "SLAM: pose-graph close loops…", 0.80, "slam",
                    JobEtaManual.Assemble.RemainingGlobalRefine(1, poses.Count));
                for (int i = pgClose; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    // Closing pass: always in return window by index selection.
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 22, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                // Global refine = główny koszt przy ~85% — raportuj co pozę.
                // Przy zamkniętej pętli akceptuj residual ~0.5–0.7 m (wcześniej 0.6 gubił refine).
                GlobalRefine(chunks, poses, trajectory, log, ct, toAnchorOnly: false,
                    maxRmseAccept: closeLoop ? 0.78 : 0.60, progress: progress,
                    fracFrom: 0.81, fracTo: 0.90);
                // Re-close after global: Laplace can re-open the return gap slightly.
                PointCloudProgress.Report(progress, "SLAM: pose-graph re-close…", 0.90, "slam",
                    JobEtaManual.Assemble.SlamFinishSec);
                for (int i = pgClose; i < poses.Count; i++)
                {
                    var abs = poses[i];
                    PointCloudProcessingPipeline.TryLoopClosurePublic(
                        trajectory, i, chunks, ref abs, log, radiusMeters: 24, allowReturnToStart: closeLoop);
                    poses[i] = abs;
                    trajectory[i] = abs.ToPose(trajectory[i].Time, trajectory[i].Label);
                }
                BatchSmooth(poses, log);
                if (closeLoop)
                {
                    // ICP first↔last + rozkład luki + pin pozycji (yaw słaby).
                    CloseLoopFirstLast(chunks, poses, trajectory, log, "PoseGraph");
                    log.Add("PoseGraph: first↔last ICP + closed-loop pin (Auto/★ CharacteristicPoint).");
                }
                else
                {
                    log.Add("PoseGraph: bez return-pin (założenie: first≠last / trajektoria otwarta).");
                }
                PointCloudProgress.Report(progress, "SLAM: pose-graph gotowy", 0.915, "slam",
                    poses.Count * JobEtaManual.Assemble.MergePerWindowSec);
                break;
        }
    }

    private static void ReportSlamLoops(
        IProgress<PointCloudJobProgress>? progress, int poses, double from, double to, string label) =>
        PointCloudProgress.Report(progress, $"SLAM: {label}…", from, "slam",
            JobEtaManual.Assemble.RemainingGlobalRefine(1, poses));

    private static void ReportSlamLoopTick(
        IProgress<PointCloudJobProgress>? progress,
        int done,
        int total,
        double fracFrom,
        double fracTo,
        SlamMethodId _,
        string label = "loops")
    {
        double t = done / (double)Math.Max(1, total);
        double frac = fracFrom + (fracTo - fracFrom) * t;
        double remLoops = Math.Max(0, total - done) * JobEtaManual.Assemble.SlamLoopPerPoseSec;
        double rem = remLoops + JobEtaManual.Assemble.RemainingGlobalRefine(1, total);
        PointCloudProgress.Report(progress, $"SLAM: {label} {done}/{total}…", frac, "slam", rem);
    }

    private static void GlobalRefine(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        CancellationToken ct,
        bool toAnchorOnly,
        double maxRmseAccept = 0.6,
        IProgress<PointCloudJobProgress>? progress = null,
        double fracFrom = 0.81,
        double fracTo = 0.90)
    {
        if (chunks.Count < 2) return;
        var anchorCloud = PointCloudProcessingPipeline.TransformCopyPublic(chunks[0], poses[0]);
        PointCloudBuffer? globalMap = PointCloudIcp.VoxelDownsample(anchorCloud, 0.35, 80_000);
        int n = chunks.Count;

        for (int i = 1; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double t = i / (double)Math.Max(1, n - 1);
            double frac = fracFrom + (fracTo - fracFrom) * t;
            double rem = JobEtaManual.Assemble.RemainingGlobalRefine(i, n);
            if ((i % 4) == 0 || i + 1 == chunks.Count || i == 1)
            {
                PointCloudProgress.Report(progress,
                    $"SLAM: global refine {i}/{n - 1}…", frac, "slam", rem);
            }
            var current = PointCloudProcessingPipeline.TransformCopyPublic(chunks[i], poses[i]);
            var target = toAnchorOnly || globalMap is null ? anchorCloud : globalMap;
            var corr = PointCloudIcp.Align(current, target, maxIterations: 10, voxelSize: 0.35, pointToPlane: true, maxSamples: 3000,
                multiScale: true, trimmed: true, huber: true, normalConsistency: true);
            if (!double.IsFinite(corr.Rmse) || corr.Rmse > maxRmseAccept) continue;
            if (corr.Rmse < 1e-6
                && Math.Abs(corr.Tx) + Math.Abs(corr.Ty) + Math.Abs(corr.Tz) < 1e-6)
                continue; // degeneracja Align (brak matchy → kiedyś RMSE=0)
            // Soft-α by RMSE so a noisy global pull doesn't undo loop closures.
            double a = Math.Clamp(0.90 - 0.85 * corr.Rmse, 0.35, 0.85);
            var soft = new PointCloudIcp.RigidTransform
            {
                Tx = corr.Tx * a, Ty = corr.Ty * a, Tz = corr.Tz * a,
                Yaw = corr.Yaw * a, Pitch = corr.Pitch * a, Roll = corr.Roll * a,
                Rmse = corr.Rmse, Iterations = corr.Iterations
            };
            poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], soft);
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_gr");
            log.Add($"Global refine {i}: RMSE={corr.Rmse:F3} α={a:F2}");
            if (!toAnchorOnly)
                globalMap = PointCloudProcessingPipeline.MergeLocalMapPublic(globalMap, chunks[i], poses[i], 90_000, 0.35);
        }
    }

    private static void HighOverlapPairwise(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        CancellationToken ct,
        IProgress<PointCloudJobProgress>? progress = null)
    {
        for (int i = 1; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if ((i % 5) == 0 || i + 1 == chunks.Count)
            {
                double frac = 0.72 + 0.08 * (i / (double)Math.Max(1, chunks.Count - 1));
                double rem = Math.Max(0, chunks.Count - i) * JobEtaManual.Assemble.PairwisePerPoseSec
                             + JobEtaManual.Assemble.RemainingGlobalRefine(1, chunks.Count);
                PointCloudProgress.Report(progress, $"SLAM: Survey pairwise {i}/{chunks.Count - 1}…", frac, "slam", rem);
            }
            var moved = PointCloudProcessingPipeline.TransformCopyPublic(chunks[i], poses[i]);
            var prev = PointCloudProcessingPipeline.TransformCopyPublic(chunks[i - 1], poses[i - 1]);
            var corr = PointCloudIcp.Align(moved, prev, maxIterations: 16, voxelSize: 0.22, pointToPlane: true, maxSamples: 5000,
                multiScale: true, trimmed: true, huber: true);
            if (!double.IsFinite(corr.Rmse) || corr.Rmse > 0.45) continue;
            poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], corr);
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_reg");
            log.Add($"Survey pairwise {i - 1}→{i}: RMSE={corr.Rmse:F3}");
        }
    }

    /// <summary>
    /// Kotwice GNSS: (1) ślad GPS → ENU → Umeyama do układu LIO → soft-pull XY;
    /// (2) fallback: etykiety gps/gnss/rtk w trajektorii (pull sąsiadów).
    /// Inspiracja: sesja FOSS hd_mapper odo+GNSS fusion — własne C#, nie port.
    /// </summary>
    private static void ApplyGnssAnchors(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        IReadOnlyList<GpsTrackSample>? gpsTrack = null)
    {
        if (gpsTrack is { Count: >= 2 } && poses.Count >= 2)
        {
            if (TryApplyGpsTrackAnchors(poses, trajectory, gpsTrack, log))
                return;
        }

        var anchors = new List<int>();
        for (int i = 0; i < trajectory.Count; i++)
        {
            string lab = trajectory[i].Label ?? "";
            if (lab.Contains("gps", StringComparison.OrdinalIgnoreCase) ||
                lab.Contains("gnss", StringComparison.OrdinalIgnoreCase) ||
                lab.Contains("rtk", StringComparison.OrdinalIgnoreCase))
                anchors.Add(i);
        }
        if (anchors.Count == 0)
        {
            log.Add("GNSS-aware: brak śladu GPS / kotwic w etykietach — sam pose-graph.");
            return;
        }

        foreach (int a in anchors)
        {
            var pa = poses[a];
            for (int j = Math.Max(0, a - 2); j <= Math.Min(poses.Count - 1, a + 2); j++)
            {
                if (j == a) continue;
                var p = poses[j];
                double w = 0.15 / (1 + Math.Abs(j - a));
                poses[j] = new PointCloudIcp.RigidTransform
                {
                    Tx = p.Tx * (1 - w) + pa.Tx * w,
                    Ty = p.Ty * (1 - w) + pa.Ty * w,
                    Tz = p.Tz,
                    Yaw = p.Yaw,
                    Pitch = p.Pitch,
                    Roll = p.Roll,
                    Rmse = p.Rmse,
                    Iterations = p.Iterations
                };
                trajectory[j] = poses[j].ToPose(trajectory[j].Time, trajectory[j].Label + "_gnss");
            }
        }
        log.Add($"GNSS-aware (etykiety): {anchors.Count} kotwic, pull sąsiadów XY.");
    }

    /// <summary>
    /// Mapuje GPS→ENU, dopasowuje czasowo do poz LIO, Umeyama (GPS→LIO), soft-pull translacji.
    /// </summary>
    internal static bool TryApplyGpsTrackAnchors(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        IReadOnlyList<GpsTrackSample> gpsTrack,
        List<string> log,
        double pullWeight = 0.35)
    {
        try
        {
            var frame = new GnssLocalFrame(
                gpsTrack[0].LatitudeDeg, gpsTrack[0].LongitudeDeg, gpsTrack[0].AltitudeM);
            var gpsEnu = GpsTrajectoryAligner.ToEnuTrajectory(gpsTrack, frame);
            if (gpsEnu.Count < 3) return false;

            var pairs = new List<UmeyamaSimilarity3D.Pair>();
            var matchedLocalIdx = new List<int>();
            var matchedGps = new List<TrajectoryPose>();

            for (int i = 0; i < trajectory.Count; i++)
            {
                double t = trajectory[i].Time;
                int best = 0;
                double bestDt = double.PositiveInfinity;
                for (int g = 0; g < gpsEnu.Count; g++)
                {
                    double dt = Math.Abs(gpsEnu[g].Time - t);
                    if (dt < bestDt) { bestDt = dt; best = g; }
                }
                // odrzuć skrajnie złe dopasowanie czasu (poza zakresem toru)
                if (bestDt > 30) continue;
                var lp = poses[i];
                var gp = gpsEnu[best];
                pairs.Add(new UmeyamaSimilarity3D.Pair(gp.X, gp.Y, gp.Z, lp.Tx, lp.Ty, lp.Tz));
                matchedLocalIdx.Add(i);
                matchedGps.Add(gp);
            }

            if (pairs.Count < 2)
            {
                // fallback arc-length: równomierne próbki
                pairs.Clear();
                matchedLocalIdx.Clear();
                matchedGps.Clear();
                int take = Math.Min(Math.Max(2, poses.Count), Math.Min(gpsEnu.Count, 24));
                for (int k = 0; k < take; k++)
                {
                    double f = take == 1 ? 0 : k / (double)(take - 1);
                    int li = (int)Math.Round(f * (poses.Count - 1));
                    int gi = (int)Math.Round(f * (gpsEnu.Count - 1));
                    var lp = poses[li];
                    var gp = gpsEnu[gi];
                    pairs.Add(new UmeyamaSimilarity3D.Pair(gp.X, gp.Y, gp.Z, lp.Tx, lp.Ty, lp.Tz));
                    matchedLocalIdx.Add(li);
                    matchedGps.Add(gp);
                }
                log.Add($"GNSS-aware: pairing=arc ({pairs.Count} par) — czasy nie pokrywały się.");
            }
            else
            {
                log.Add($"GNSS-aware: pairing=time ({pairs.Count} par GPS↔LIO).");
            }

            if (pairs.Count < 2) return false;

            SimilarityTransform3D xf;
            if (pairs.Count >= 3)
            {
                // Rigid (s=1): swobodna skala na out-and-back ściska trajektorię.
                // Znane XYH osnowy ≠ GPS track — Georef po składaniu.
                xf = UmeyamaSimilarity3D.Fit(pairs, allowScale: false);
                log.Add("GNSS-aware Umeyama GPS→LIO (rigid): " + xf.Summary);
            }
            else
            {
                // 2 pary: sam offset translacji (średnia GPS→LIO), s=1, R=I
                double dtx = 0, dty = 0, dtz = 0;
                foreach (var p in pairs)
                {
                    dtx += p.Tx - p.Sx;
                    dty += p.Ty - p.Sy;
                    dtz += p.Tz - p.Sz;
                }
                dtx /= pairs.Count; dty /= pairs.Count; dtz /= pairs.Count;
                xf = new SimilarityTransform3D
                {
                    Scale = 1, Tx = dtx, Ty = dty, Tz = dtz,
                    R00 = 1, R11 = 1, R22 = 1,
                    PairCount = pairs.Count, AllowScale = false
                };
                log.Add($"GNSS-aware translate-only GPS→LIO: Δ=({dtx:F2},{dty:F2},{dtz:F2}) n={pairs.Count}");
            }

            double w = Math.Clamp(pullWeight, 0.05, 0.85);
            int pulled = 0;
            for (int k = 0; k < matchedLocalIdx.Count; k++)
            {
                int i = matchedLocalIdx[k];
                var gp = matchedGps[k];
                xf.Apply(gp.X, gp.Y, gp.Z, out double tx, out double ty, out double tz);
                var p = poses[i];
                poses[i] = new PointCloudIcp.RigidTransform
                {
                    Tx = p.Tx * (1 - w) + tx * w,
                    Ty = p.Ty * (1 - w) + ty * w,
                    Tz = p.Tz * (1 - w * 0.5) + tz * (w * 0.5),
                    Yaw = p.Yaw,
                    Pitch = p.Pitch,
                    Roll = p.Roll,
                    Rmse = p.Rmse,
                    Iterations = p.Iterations
                };
                trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_gps");
                pulled++;
            }
            log.Add($"GNSS-aware: soft-pull {pulled} poz (w={w:F2}) ze śladu GPS ({gpsTrack.Count} próbek).");
            return pulled > 0;
        }
        catch (Exception ex)
        {
            log.Add("GNSS-aware: ślad GPS pominięty (" + ex.Message + ").");
            return false;
        }
    }

    private static void HierarchicalRefine(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        CancellationToken ct,
        IProgress<PointCloudJobProgress>? progress = null)
    {
        int block = Math.Max(2, chunks.Count / 4);
        int blockIdx = 0;
        int blockCount = Math.Max(1, (chunks.Count + block - 1) / block);
        for (int start = 0; start < chunks.Count; start += block)
        {
            ct.ThrowIfCancellationRequested();
            int end = Math.Min(chunks.Count, start + block);
            blockIdx++;
            double frac = 0.72 + 0.08 * (blockIdx / (double)blockCount);
            double rem = Math.Max(0, blockCount - blockIdx) * block * JobEtaManual.Assemble.PairwisePerPoseSec
                         + JobEtaManual.Assemble.RemainingGlobalRefine(1, chunks.Count);
            PointCloudProgress.Report(progress,
                $"SLAM: hierarchia blok {start}–{end - 1}…", frac, "slam", rem);
            // lokalne pętle w bloku
            for (int i = start + 1; i < end; i++)
            {
                var abs = poses[i];
                PointCloudProcessingPipeline.TryLoopClosurePublic(trajectory, i, chunks, ref abs, log, radiusMeters: 4);
                poses[i] = abs;
            }
            if (start == 0) continue;
            // dopnij blok do poprzedniego
            var corr = PointCloudIcp.Align(
                PointCloudProcessingPipeline.TransformCopyPublic(chunks[start], poses[start]),
                PointCloudProcessingPipeline.TransformCopyPublic(chunks[start - 1], poses[start - 1]),
                maxIterations: 12, voxelSize: 0.4, pointToPlane: true, maxSamples: 3500,
                multiScale: true, trimmed: true, huber: true);
            if (!double.IsFinite(corr.Rmse) || corr.Rmse > 0.7) continue;
            for (int i = start; i < end; i++)
            {
                poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], corr);
                trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_hier");
            }
            log.Add($"Hierarchia blok {start}–{end - 1}: RMSE={corr.Rmse:F3}");
        }
    }

    /// <summary>
    /// Zamknięcie pętli: ICP first↔last → rozkład residualnej luki wzdłuż trajektorii → pin pozycji.
    /// Nie hardcoduje skanów; wywoływane gdy <see cref="ClosedLoopPolicy"/> ≠ Off.
    /// maxGap ≤ 120 — przed merge chmury (większy rozkład psuje rejestrację LAZ).
    /// </summary>
    private static void CloseLoopFirstLast(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        string tag)
    {
        if (poses.Count < 8) return;
        double gapBefore = FirstLastGapMeters(poses);
        double gapXyBefore = FirstLastGapXyMeters(poses);
        double ext = PathExtentXyMeters(poses);
        // Zdrowa rozciągłość XY (droga ~300 m): maxGap ∈ [60,120] — nie 0.30×L (58c36ab
        // podbiło maxGap→~280 i PC first↔last 233→508; lateral fix = MRP soft-align, nie pin).
        // Duże luki po rigid-only sesja (~292 m) → ApplyTrajOnlyClosedLoopPublic po merge.
        double maxGap = 40;
        if (ext >= 150)
            maxGap = Math.Clamp(ext * 0.45, 60, 120);
        TryFirstLastIcpAlign(chunks, poses, trajectory, log, tag);
        DistributeReturnGap(poses, trajectory, log, tag, maxGapMeters: maxGap);
        TryReturnPin(poses, trajectory, log, tag, maxPasses: 10, positionPriority: true, maxGapMeters: maxGap);
        double gapAfter = FirstLastGapMeters(poses);
        log.Add($"{tag} closed-loop: first↔last |Δ| {gapBefore:F3}→{gapAfter:F3} m " +
                $"(XY {gapXyBefore:F1}→{FirstLastGapXyMeters(poses):F1}, maxGap={maxGap:F0}, XY≈{ext:F0})");
    }

    /// <summary>
    /// Survey ★ close: rozkład + pin first↔last. Live raw (0193/0194) zostawia residual
    /// ~388–700 m gdy Umeyama skip + arc-pull OFF — stary cap max(0.32·L,450) nie domykał
    /// (gap&gt;maxGap → no-op, soft-scale jeszcze powiększał lukę).
    /// Domknij residual ≪ L (≤0.55·L); otwarta trasa gap≈L zostaje nietknięta.
    /// </summary>
    private static void CloseLoopTrajOnly(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        string tag)
    {
        if (poses.Count < 8) return;
        double gapBefore = FirstLastGapMeters(poses);
        double gapXyBefore = FirstLastGapXyMeters(poses);
        double ext = PathExtentXyMeters(poses);
        double pathLen = 0;
        for (int i = 1; i < poses.Count; i++)
        {
            double dx = poses[i].Tx - poses[i - 1].Tx;
            double dy = poses[i].Ty - poses[i - 1].Ty;
            double dz = poses[i].Tz - poses[i - 1].Tz;
            pathLen += Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        // ★ survey: pokryj obserwowaną lukę gdy wygląda na residual pętli (nie open corridor).
        // 0.8.40 bug: maxGap=clamp(max(ext·1.1, 0.32·L),80,450) → 0193 392>376, 0194 704>450.
        double maxGap = 40;
        if (ext >= 80 || pathLen >= 200)
        {
            double fromGeom = Math.Max(ext * 1.10, pathLen * 0.40);
            maxGap = Math.Clamp(fromGeom, 80, Math.Max(450, pathLen * 0.50));
            if (gapBefore > maxGap && gapBefore <= pathLen * 0.55)
                maxGap = gapBefore * 1.05;
        }
        DistributeReturnGap(poses, trajectory, log, tag, maxGapMeters: maxGap);
        TryReturnPin(poses, trajectory, log, tag, maxPasses: 12, positionPriority: true, maxGapMeters: maxGap);
        double gapAfter = FirstLastGapMeters(poses);
        log.Add($"{tag} traj-only close: first↔last |Δ| {gapBefore:F3}→{gapAfter:F3} m " +
                $"(XY {gapXyBefore:F1}→{FirstLastGapXyMeters(poses):F1}, maxGap={maxGap:F0}, " +
                $"XY≈{ext:F0}, L≈{pathLen:F0}) — poses only (remesh if pre-merge)");
    }

    /// <summary>|pozycja last − first| tylko XY [m] — pin przy Z-drift.</summary>
    public static double FirstLastGapXyMeters(IReadOnlyList<PointCloudIcp.RigidTransform> poses)
    {
        if (poses.Count < 2) return 0;
        var a = poses[0];
        var b = poses[^1];
        double dx = b.Tx - a.Tx, dy = b.Ty - a.Ty;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>|pozycja last − first| [m].</summary>
    public static double FirstLastGapMeters(IReadOnlyList<PointCloudIcp.RigidTransform> poses)
    {
        if (poses.Count < 2) return 0;
        var a = poses[0];
        var b = poses[^1];
        double dx = b.Tx - a.Tx, dy = b.Ty - a.Ty, dz = b.Tz - a.Tz;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    /// <summary>
    /// ICP mapa końca → mapa początku (kilka okien, nie single-frame) w world-frame;
    /// korekta rozłożona wzdłuż trajektorii (krawędź zamykająca). Yaw słaby.
    /// Cel: ostrojsze obiekty na powrocie, nie tylko pin pozycji.
    /// </summary>
    private static bool TryFirstLastIcpAlign(
        List<PointCloudBuffer> chunks,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        string tag)
    {
        if (chunks.Count < 8 || chunks.Count != poses.Count) return false;
        int last = poses.Count - 1;
        int span = Math.Clamp(poses.Count / 8, 2, 5); // 2–5 okien na końcach

        PointCloudBuffer? startMap = null;
        for (int i = 0; i < span; i++)
            startMap = PointCloudProcessingPipeline.MergeLocalMapPublic(
                startMap, chunks[i], poses[i], 80_000, 0.25);
        PointCloudBuffer? endMap = null;
        for (int i = last - span + 1; i <= last; i++)
            endMap = PointCloudProcessingPipeline.MergeLocalMapPublic(
                endMap, chunks[i], poses[i], 80_000, 0.25);
        if (startMap is null || endMap is null) return false;

        // Coarse → fine na mapach powrotu (więcej overlap niż single window).
        var corr = PointCloudIcp.Align(
            endMap, startMap,
            maxIterations: 20, voxelSize: 0.32, pointToPlane: true, maxSamples: 6000,
            multiScale: true, trimmed: true, huber: true, normalConsistency: true);
        if (double.IsFinite(corr.Rmse) && corr.Rmse < 0.85)
        {
            var endMoved = PointCloudProcessingPipeline.TransformCopyPublic(endMap, corr);
            var fine = PointCloudIcp.Align(
                endMoved, startMap,
                maxIterations: 14, voxelSize: 0.18, pointToPlane: true, maxSamples: 7000,
                multiScale: true, trimmed: true, huber: true, normalConsistency: true);
            if (double.IsFinite(fine.Rmse) && fine.Rmse <= corr.Rmse * 1.12)
                corr = PointCloudProcessingPipeline.ComposePublic(corr, fine);
        }

        if (!double.IsFinite(corr.Rmse) || corr.Rmse > 0.90)
        {
            log.Add($"{tag} first↔last ICP skip: RMSE={(double.IsFinite(corr.Rmse) ? corr.Rmse.ToString("F3") : "FAIL")}");
            return false;
        }

        double jump = Math.Abs(corr.Tx) + Math.Abs(corr.Ty) + Math.Abs(corr.Tz)
                      + 2.0 * (Math.Abs(corr.Yaw) + Math.Abs(corr.Pitch) + Math.Abs(corr.Roll));
        if (jump > 8.0 || jump < 1e-6)
        {
            log.Add($"{tag} first↔last ICP skip: |Δicp|={jump:F3} (RMSE={corr.Rmse:F3})");
            return false;
        }

        // Pełna korekta na końcu; wcześniej proporcjonalnie (start nieruchomy). Yaw ×0.18.
        double aMax = Math.Clamp(0.95 - 0.40 * corr.Rmse, 0.45, 0.95);
        for (int i = 1; i <= last; i++)
        {
            double t = i / (double)last;
            // Mocniej w drugiej połowie trasy (gdzie dryf narasta).
            double a = aMax * (0.35 * t + 0.65 * t * t);
            double yawA = a * 0.18;
            var soft = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                corr.Yaw * yawA, corr.Pitch * yawA * 0.30, corr.Roll * yawA * 0.30,
                corr.Tx * a, corr.Ty * a, corr.Tz * a * 0.88);
            poses[i] = PointCloudProcessingPipeline.ComposePublic(poses[i], soft);
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_fl");
        }

        log.Add($"{tag} first↔last ICP(maps×{span}): RMSE={corr.Rmse:F3} |Δicp|={jump:F3} αmax={aMax:F2}");
        return true;
    }

    /// <summary>
    /// Liniowy rozkład residualnej luki translacji first←last wzdłuż poz (start nieruchomy).
    /// </summary>
    private static void DistributeReturnGap(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        string tag,
        double maxGapMeters = 40)
    {
        if (poses.Count < 8) return;
        var start = poses[0];
        int last = poses.Count - 1;
        var end = poses[last];
        double gx = start.Tx - end.Tx, gy = start.Ty - end.Ty, gz = start.Tz - end.Tz;
        double gap = Math.Sqrt(gx * gx + gy * gy + gz * gz);
        if (gap < 0.02 || gap > maxGapMeters) return;

        for (int i = 1; i <= last; i++)
        {
            double w = i / (double)last;
            var p = poses[i];
            poses[i] = new PointCloudIcp.RigidTransform
            {
                Tx = p.Tx + w * gx,
                Ty = p.Ty + w * gy,
                Tz = p.Tz + w * gz * 0.85,
                Yaw = p.Yaw,
                Pitch = p.Pitch,
                Roll = p.Roll,
                Rmse = p.Rmse,
                Iterations = p.Iterations
            };
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label);
        }

        log.Add($"{tag} distribute gap: {gap:F2} m wzdłuż {last} poz (start fixed)");
    }

    /// <summary>
    /// Soft-pull last pose toward pose[0] when return is near start.
    /// Gated to |Δ| ∈ (0.001, maxGap) m so open trajectories stay untouched.
    /// <paramref name="positionPriority"/>: mocny pin XY/Z, bardzo słaby yaw (delikatny obrót start/end OK).
    /// </summary>
    private static void TryReturnPin(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        string tag,
        int maxPasses = 1,
        bool positionPriority = false,
        double maxGapMeters = 0)
    {
        if (poses.Count < 8) return;
        // CharacteristicPoint: większy próg (dryf odometrii zanim pin domknie osnowę).
        if (maxGapMeters <= 0)
            maxGapMeters = positionPriority ? 40.0 : 18.0;
        maxPasses = Math.Clamp(maxPasses, 1, 12);
        for (int pass = 0; pass < maxPasses; pass++)
        {
            var start = poses[0];
            int last = poses.Count - 1;
            var end = poses[last];
            double edx = end.Tx - start.Tx, edy = end.Ty - start.Ty, edz = end.Tz - start.Tz;
            double er = Math.Sqrt(edx * edx + edy * edy + edz * edz);
            double erXy = Math.Sqrt(edx * edx + edy * edy);
            // Gate na XY gdy Z jest zepsute (blowup) — inaczej 3D gap blokuje pin przy dobrym XY.
            double erGate = positionPriority ? erXy : er;
            if (erGate <= 0.001 || erGate >= maxGapMeters) return;
            double pin = Math.Clamp(0.99 - 0.012 * erGate, 0.45, 0.995);
            if (erGate < 0.80) pin = Math.Min(1.0, pin + 0.03); // near-return: snap harder
            // Survey closed-loop: pozycja musi się stykać; yaw tylko lekko (start/end może mieć obrót).
            double yawPin = positionPriority ? pin * 0.10 : pin * 0.65;
            double zPin = positionPriority ? Math.Min(1.0, pin + 0.05) : pin * 0.35;
            double dyaw = start.Yaw - end.Yaw;
            while (dyaw > Math.PI) dyaw -= 2 * Math.PI;
            while (dyaw < -Math.PI) dyaw += 2 * Math.PI;
            poses[last] = new PointCloudIcp.RigidTransform
            {
                Tx = end.Tx * (1 - pin) + start.Tx * pin,
                Ty = end.Ty * (1 - pin) + start.Ty * pin,
                Tz = end.Tz * (1 - zPin) + start.Tz * zPin,
                Yaw = end.Yaw + yawPin * dyaw,
                Pitch = end.Pitch, Roll = end.Roll,
                Rmse = end.Rmse, Iterations = end.Iterations
            };
            trajectory[last] = poses[last].ToPose(trajectory[last].Time, trajectory[last].Label + "_pin");
            log.Add($"{tag} return pin[{pass}]: |Δ|={er:F2} m → pin={pin:F2} yawPin={yawPin:F2} posPri={positionPriority}");
        }
    }

    private static void BatchSmooth(List<PointCloudIcp.RigidTransform> poses, List<string> log)
    {
        if (poses.Count < 3) return;
        // lekki Laplace na translacjach + yaw (zachowaj końce)
        var smoothed = poses.ToArray();
        for (int pass = 0; pass < 3; pass++)
        {
            for (int i = 1; i < poses.Count - 1; i++)
            {
                var p = poses[i];
                var a = smoothed[i - 1];
                var b = smoothed[i + 1];
                // unwrap-ish yaw blend via shortest-arc average of neighbors
                double yawA = a.Yaw, yawB = b.Yaw;
                double dy = yawB - yawA;
                while (dy > Math.PI) dy -= 2 * Math.PI;
                while (dy < -Math.PI) dy += 2 * Math.PI;
                double yawNeigh = yawA + 0.5 * dy;
                double dyP = yawNeigh - p.Yaw;
                while (dyP > Math.PI) dyP -= 2 * Math.PI;
                while (dyP < -Math.PI) dyP += 2 * Math.PI;
                poses[i] = new PointCloudIcp.RigidTransform
                {
                    Tx = p.Tx * 0.5 + (a.Tx + b.Tx) * 0.25,
                    Ty = p.Ty * 0.5 + (a.Ty + b.Ty) * 0.25,
                    Tz = p.Tz * 0.5 + (a.Tz + b.Tz) * 0.25,
                    Yaw = p.Yaw + 0.35 * dyP,
                    Pitch = p.Pitch,
                    Roll = p.Roll,
                    Rmse = p.Rmse,
                    Iterations = p.Iterations
                };
            }
            smoothed = poses.ToArray();
        }
        log.Add("Batch smooth: Laplace translacji+yaw (3 przebiegi).");
    }
}
