using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using System.Collections.Concurrent;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Składanie chmury z continuousScanning (lidar*.laz + imu*.csv) — wzorowane na HDMapping LIO,
/// ale własne: IMU prior → scan-to-map ICP → soft loop → porównanie z poses.reg / lio_result_1.
/// </summary>
public static partial class ContinuousScanAssembler
{
    public sealed class AssembleOptions
    {
        /// <summary>0 = wszystkie pliki lidar w folderze; &gt;0 = limit (nie ucinaj długich MLS).</summary>
        public int MaxFrames { get; set; }
        public int EveryNthPoint { get; set; } = 20;
        public int MaxPointsPerFrame { get; set; } = 40_000;
        /// <summary>
        /// HDM <c>filter_threshold_xy_outer</c> (m) — processing filter, not Mid-360 max range.
        /// Mid-360: 40 m @ 10% / 70 m @ 80% (<see cref="ScannerSensorProfiles.LivoxMid360"/>).
        /// </summary>
        public double MaxRangeMeters { get; set; } = 70;
        /// <summary>
        /// HDM <c>filter_threshold_xy_inner</c> (m). Processing choice (0.3), not the
        /// Mid-360 blind zone (0.1 m). Do not replace with the datasheet blind zone.
        /// </summary>
        public double MinRangeMeters { get; set; } = 0.3;
        public LioMethodId Lio { get; set; } = LioMethodId.GeoAppHybrid;
        public SlamMethodId Slam { get; set; } = SlamMethodId.PoseGraphBatch;
        public bool UseImuPrior { get; set; } = true;
        /// <summary>Składaj z scan_lio_*.laz + poses.reg (referencja HDMapping).</summary>
        public bool AssembleFromHdMappingPoses { get; set; }
        /// <summary>
        /// ★ Domyślnie ON: gdy <c>session_poses.mrp</c> + raw lidar*.laz → remesh RAW×MRP (0.8.46 baseline).
        /// OFF = zawsze wybrany LIO+SLAM (nawet przy MRP) — do A/B katalogu metod.
        /// </summary>
        public bool PreferRawMrpRemesh { get; set; } = true;
        /// <summary>Opcjonalny ślad GPS dla SLAM PoseGraphGnssAware (soft-pull po Umeyamie).</summary>
        public IReadOnlyList<GpsTrackSample>? GpsTrack { get; set; }
        /// <summary>Hillclimb B1: multi-scale ICP (coarse→mid→fine) przy odometrii.</summary>
        public bool MultiScaleIcp { get; set; } = true;
        /// <summary>Hillclimb B2: gęstsze okna czasowe (split ½) przy odometrii — lepszy overlap ICP.</summary>
        public bool RejectBadIcp { get; set; } = true;
        /// <summary>
        /// Próg RMSE ICP (m): gdy przekroczony i <see cref="FallBackImuOnBadIcp"/>,
        /// zostaw seed IMU zamiast refine (odrzut złego dopasowania).
        /// </summary>
        public double RejectBadIcpGate { get; set; } = 0.85;
        /// <summary>Hillclimb B3: trimmed ICP (odrzut najgorszych korespondencji).</summary>
        public bool TrimmedIcp { get; set; } = true;
        /// <summary>Hillclimb B3: Huber wagowanie residuali w LS ICP.</summary>
        public bool HuberIcp { get; set; } = true;
        /// <summary>Odrzut korespondencji o niskiej zgodności normalnych (dot).</summary>
        public bool NormalConsistencyIcp { get; set; } = true;
        /// <summary>
        /// 4-DOF ICP (Tx,Ty,Tz,Yaw) — zamraża pitch/roll (MLS / pojazdy naziemne).
        /// Opt-in: na hard corridor fixture pogarsza poseRMSE vs 6-DOF (B3p SKIP).
        /// Domyślnie wyłączone; włączane tylko dla profilu pojazd / płaski teren.
        /// </summary>
        public bool PlanarMotionIcp { get; set; }
        /// <summary>Platforma ruchu: Walk / Drive / Boat. Drive włącza 4-DOF na płaskim terenie.</summary>
        public string PlatformMotion { get; set; } = "Walk";
        /// <summary>Profil akwizycji: City / ForestCanopy / Indoor / Vehicle.</summary>
        public string AcquisitionProfile { get; set; } = "City";
        /// <summary>Płaski teren (jezdnia, parking) — pozwala na PlanarMotionIcp przy Drive.</summary>
        public bool FlatTerrainProfile { get; set; }
        /// <summary>Gdy ICP RMSE &gt; gate — użyj tylko seed IMU (bez refine).</summary>
        public bool FallBackImuOnBadIcp { get; set; } = true;
        /// <summary>
        /// Max kąt poprawki ICP względem seeda IMU (°). 0 = wyłączone.
        /// Gdy |yaw|/|pitch|/|roll| refine przekracza próg — odrzuć ICP, zostaw IMU.
        /// </summary>
        public double ImuMaxCorrectionAngleDeg { get; set; } = 20;
        /// <summary>
        /// Soft IMU fallback: zamiast zeroować refine, skaluj T proporcjonalnie do overflow RMSE/gate
        /// (zachowaj część ICP gdy ledwo przekroczono gate). Opt-in — na hard fixture brak KEEP vs B3n.
        /// </summary>
        public bool SoftImuFallback { get; set; }
        /// <summary>
        /// Gdy ICP RMSE &gt; 1.25× mediana recent — zwiększ MotionDamping (mniej skoków na clutter).
        /// Opt-in — na hard fixture brak KEEP vs B3n (B3d SKIP).
        /// </summary>
        public bool AdaptiveMotionDamping { get; set; }
        /// <summary>
        /// Opcjonalnie: stała prędkość — blend seed IMU z poprzednią deltą gdy IMU się rozjeżdża.
        /// Domyślnie wyłączone (na hard fixture nie poprawia poseRMSE względem B3).
        /// </summary>
        public bool ConstantVelocitySeed { get; set; }
        /// <summary>Waga poprzedniej delty w seedzie (0..1); reszta to IMU.</summary>
        public double ConstantVelocityBlend { get; set; } = 0.35;
        /// <summary>
        /// Opcjonalny polish poz względem mapy lokalnej po odometrii (trimmed+Huber).
        /// Domyślnie wyłączony — na synthetic hard fixture brak KEEP vs B3.
        /// </summary>
        public bool NeighborPosePolish { get; set; }
        /// <summary>Gdy true — nie dziel klatek na okna (używane w AssembleFromFrames / hillclimb).</summary>
        public bool SkipWindowSplit { get; set; }
        /// <summary>
        /// MLS: zamknięta pętla / punkt charakterystyczny. Domyślnie ★ CharacteristicPoint (zalecane).
        /// Off = otwarta; Auto = wykryj powrót. Pin pozycji, yaw słaby.
        /// </summary>
        public ClosedLoopPolicy ClosedLoop { get; set; } = ClosedLoopPolicy.CharacteristicPoint;
        /// <summary>
        /// Ręczne więzy A↔B (T_AB) — hard edge / seed po odometrii+SLAM.
        /// Ordinal = pozycja w liście lidar po MaxFrames (0-based).
        /// </summary>
        public IReadOnlyList<ManualPairConstraint>? ManualPairConstraints { get; set; }
    }

    public sealed class AssembleResult
    {
        public required PointCloudBuffer Cloud { get; init; }
        public required IReadOnlyList<TrajectoryPose> Trajectory { get; init; }
        public required string Summary { get; init; }
        public required IReadOnlyList<string> Log { get; init; }
        public double TrajectoryLengthMeters { get; init; }
        public double? ReferenceLengthMeters { get; init; }
        public double? PoseRmseVsReferenceMeters { get; init; }
        public int FramesUsed { get; init; }
        /// <summary>Średni residual ICP odometrii (scan-to-map) — nie luka first↔last.</summary>
        public double MeanIcpRmse { get; init; }
        /// <summary>|pozycja last − first| po SLAM/closed-loop [m].</summary>
        public double FirstLastGapMeters { get; init; }
    }

    public static Task<AssembleResult> AssembleAsync(
        string continuousScanFolder,
        AssembleOptions? options = null,
        CancellationToken ct = default) =>
        AssembleAsync(continuousScanFolder, options, (IProgress<PointCloudJobProgress>?)null, ct);

    public static Task<AssembleResult> AssembleAsync(
        string continuousScanFolder,
        AssembleOptions? options,
        IProgress<string> progress,
        CancellationToken ct = default) =>
        AssembleAsync(continuousScanFolder, options, PointCloudProgress.FromString(progress), ct);

    public static Task<AssembleResult> AssembleAsync(
        string continuousScanFolder,
        AssembleOptions? options,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct = default)
    {
        options ??= new AssembleOptions();
        return Task.Run(() => AssembleSync(continuousScanFolder, options, progress, ct), ct);
    }

    public static AssembleResult AssembleSync(
        string folder,
        AssembleOptions options,
        CancellationToken ct = default) =>
        AssembleSync(folder, options, (IProgress<PointCloudJobProgress>?)null, ct);

    public static AssembleResult AssembleSync(
        string folder,
        AssembleOptions options,
        IProgress<string> progress,
        CancellationToken ct) =>
        AssembleSync(folder, options, PointCloudProgress.FromString(progress), ct);

    public static AssembleResult AssembleSync(
        string folder,
        AssembleOptions options,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException(folder);

        var log = new List<string>();
        void Msg(string m)
        {
            log.Add(m);
            // Log-only — UI nie cofa paska (stage=log).
            PointCloudProgress.Report(progress, m, 0, "log");
        }

        // HDM compose (scan_lio × session_poses.mrp) = TYLKO na wyraźne żądanie (przycisk HDM /
        // AssembleFromHdMappingPoses). Składaj na parent continuousScanning* ≠ auto compose.
        if (options.AssembleFromHdMappingPoses)
            return AssembleFromPosesReg(folder, options, Msg, ct);

        // GEO-240 / 0.8.46 + GEO-244 / 0.8.48: gdy session_poses.mrp + raw lidar*.laz —
        // remesh RAW×MRP z CT world sweep (overlap) + stitch/SOR → jedna ciągła chmura.
        // Traj=MRP footprint; chmura z lidar (nie scan_lio compose).
        // GEO-241: PreferRawMrpRemesh (default ON) — OFF = wybrany LIO+SLAM nawet przy MRP.
        var rawLidarFiles = OrderContinuousFramePaths(Directory.GetFiles(folder, "lidar*.laz")).ToList();
        string? mrpForRemesh = FindSessionPosesMrp(folder);
        if (rawLidarFiles.Count > 0 && mrpForRemesh is not null)
        {
            var mrpPoses = LoadPosesReg(mrpForRemesh);
            if (ShouldRemeshRawOntoMrp(options, rawLidarFiles.Count, mrpPoses.Count))
            {
                var lioLbl = PipelineMethodCatalog.FindLio(options.Lio).ShortLabel;
                var slamLbl = PipelineMethodCatalog.FindSlam(options.Slam).ShortLabel;
                Msg(
                    $"session_poses.mrp wykryty ({Path.GetFileName(mrpForRemesh)}, {mrpPoses.Count} poz) — " +
                    "remesh RAW lidar*.laz×MRP (1:1 MRP dense-CT×1.25 + radial-collapse + spray-after; traj=MRP; bez Hybrid LIO / bez scan_lio compose). " +
                    $"LIO/SLAM UI={lioLbl}+{slamLbl} (nie użyte — PreferRawMrpRemesh=ON).");
                return AssembleRawLidarOntoMrp(
                    folder, rawLidarFiles, mrpForRemesh, mrpPoses, options, progress, Msg, ct);
            }
            if (mrpPoses.Count >= 8 && !options.PreferRawMrpRemesh)
            {
                Msg(
                    $"session_poses.mrp wykryty ({mrpPoses.Count} poz) — PreferRawMrpRemesh=OFF → " +
                    $"{PipelineMethodCatalog.FindLio(options.Lio).ShortLabel}+" +
                    $"{PipelineMethodCatalog.FindSlam(options.Slam).ShortLabel} (bez RAW×MRP remesh).");
            }
            else if (mrpPoses.Count < 8)
            {
                Msg(
                    $"MRP {Path.GetFileName(mrpForRemesh)} za krótki ({mrpPoses.Count} poz) — fallback LIO " +
                    $"{PipelineMethodCatalog.FindLio(options.Lio).ShortLabel}.");
            }
        }

        if (TryResolveHdMappingPoseBundle(folder, out _, out _))
        {
            Msg(
                $"HDM lio_result wykryty obok raw — Składaj idzie " +
                $"{PipelineMethodCatalog.FindLio(options.Lio).ShortLabel}+" +
                $"{PipelineMethodCatalog.FindSlam(options.Slam).ShortLabel} (brak MRP remesh). " +
                "Compose scan_lio×MRP tylko przyciskiem HDM.");
        }

        // MLS continuous: accel≈0 at const speed → IMU |T|≈0; previous-window motion
        // is only a prediction seed. Map matching owns the accepted pose.
        // Soft IMU fallback: przy słabym |T| nie zeruj ICP (PC 0193: ICP→IMU ~297/391 → blob).
        // Planar 4-DOF: PC @ 141c27c L/X OK ale Z=581 blowup + Y=242 — pitch/roll/Z muszą być uziemione.
        // (Hillclimb AssembleFromFrames leaves these as caller set.)
        if (options.UseImuPrior)
        {
            options.ConstantVelocitySeed = true;
            options.SoftImuFallback = true;
            // Planar 4-DOF only for vehicle / flat-terrain profiles (stairs and buildings need 6-DOF).
            bool planarOk = options.FlatTerrainProfile
                || string.Equals(options.PlatformMotion, "Drive", StringComparison.OrdinalIgnoreCase)
                || string.Equals(options.AcquisitionProfile, "Vehicle", StringComparison.OrdinalIgnoreCase);
            options.PlanarMotionIcp = planarOk && options.PlanarMotionIcp;
            if (!planarOk)
                options.PlanarMotionIcp = false;
        }

        // Sortowanie numeryczne po sufiksie (lidar_2 przed lidar_10) — lex OrderBy
        // dawało kłębek na początku trasy przy niezeropadowanych nazwach.
        var lidarFiles = rawLidarFiles;
        if (lidarFiles.Count == 0)
        {
            lidarFiles = OrderContinuousFramePaths(Directory.GetFiles(folder, "scan_lio_*.laz")).ToList();
        }
        if (lidarFiles.Count == 0)
            throw new InvalidOperationException("Brak lidar*.laz / scan_lio_*.laz w folderze continuousScanning.");

        int take = options.MaxFrames <= 0
            ? lidarFiles.Count
            : Math.Min(options.MaxFrames, lidarFiles.Count);
        // Szacunek wstępny (okna ≈ denser×split) — doprecyzujemy po split.
        double etaTotalHint = JobEtaManual.Assemble.EstimateTotalSeconds(take, take * 4, options.Slam);
        PointCloudProgress.Report(progress,
            $"ContinuousScan: {lidarFiles.Count} plików, biorę {take}" +
            (options.MaxFrames <= 0 ? " (wszystkie)" : "") +
            $" (co {options.EveryNthPoint}-ty pkt, max {options.MaxPointsPerFrame}/klatkę).",
            0.02, "assemble", etaTotalHint);
        Msg($"ContinuousScan: {lidarFiles.Count} plików, biorę {take}" +
            (options.MaxFrames <= 0 ? " (wszystkie)" : $" (MaxFrames={options.MaxFrames})") +
            $" (co {options.EveryNthPoint}-ty pkt, max {options.MaxPointsPerFrame}/klatkę).");
        {
            var sensor = ScannerSensorProfiles.ActiveContinuous;
            Msg($"Sensor: {sensor.Model} — {sensor.PointRateHz} pkt/s, ramka {sensor.FrameRateHz:0} Hz, " +
                $"IMU {sensor.ImuChip} {sensor.ImuRateHz} Hz (Δt {sensor.ImuDtMilliseconds:0} ms). " +
                $"Filtr XY {options.MinRangeMeters:0.##}–{options.MaxRangeMeters:0.##} m (HDM), " +
                $"ślepa strefa {sensor.BlindZoneMeters:0.##} m. Inne głowice: później.");
        }
        if (take < lidarFiles.Count)
        {
            Msg($"UWAGA: MaxFrames={options.MaxFrames} ucina trasę ({take}/{lidarFiles.Count}) — " +
                "L i kształt ≠ pełny skan (HDM ~całość). Ustaw MaxFrames=0 (wszystkie).");
            // ★ pin first↔last na niepełnym out-and-back zgniata trajektorię w start.
            if (options.ClosedLoop == ClosedLoopPolicy.CharacteristicPoint)
            {
                Msg("ClosedLoop ★ → Off na uciętej trasie (nie domykaj mid-route).");
                options.ClosedLoop = ClosedLoopPolicy.Off;
            }
        }

        var imuByIndex = LoadImuIndex(folder, out var imuLayout);
        var frames = new PointCloudBuffer[take];
        var imuDeltas = new PointCloudIcp.RigidTransform[take];
        var imuPerFrame = new List<ImuSample>?[take];
        var loadLog = new ConcurrentQueue<string>();
        if (imuLayout is ImuCsvColumnOrder layout)
        {
            string layoutMsg = layout == ImuCsvColumnOrder.GyroThenAccel
                ? "IMU CSV: auto-layout gx,gy,gz,ax,ay,az (accel = triad |mean|≈g)"
                : "IMU CSV: auto-layout ax,ay,az,gx,gy,gz (accel = triad |mean|≈g)";
            Msg(layoutMsg);
            loadLog.Enqueue(layoutMsg);
        }
        int loadedCount = 0;

        // Równoległy I/O + FilterRange — hotspot cyklu 1 (sekwencyjne LAZ zajmowało większość wall).
        var loadOpts = ComputeResourceBudget.ParallelOptions(ct);
        loadOpts.MaxDegreeOfParallelism = Math.Max(1, Math.Min(loadOpts.MaxDegreeOfParallelism, 8));
        Parallel.For(0, take, loadOpts, i =>
        {
            ct.ThrowIfCancellationRequested();
            string path = lidarFiles[i];
            loadLog.Enqueue($"Wczytuję klatkę {i + 1}/{take}: {Path.GetFileName(path)}");
            var cloud = PointCloudLazIo.LoadSync(path, everyNth: options.EveryNthPoint, maxPoints: options.MaxPointsPerFrame, ct: ct);
            // HDM filter_threshold_xy 0.3–70 od sensora (wiki / params.toml) — XY, nie 3D centroid.
            cloud = FilterRangeXyFromSensor(cloud, options.MinRangeMeters, options.MaxRangeMeters);
            cloud.ScannerKind = ScannerKind.Mls;
            DropRemeshPointsWithoutGpsTime(cloud);
            NormalizeLidarStampTime(cloud, frameIndexHint: i, inventFromIndex: false);
            frames[i] = cloud;

            // Parowanie wyłącznie po indeksie z nazwy (lidar_N ↔ imu_N). NIE używaj
            // pozycji w tablicy ani fallbacku przy Tx=Ty=0 (drgania / postój → Identity
            // jest poprawne; indeks tablicy to inna klatka po sortowaniu/ucięciu).
            int frameIdx = ExtractIndex(path);
            PointCloudIcp.RigidTransform prior = PointCloudIcp.RigidTransform.Identity;
            if (options.UseImuPrior)
            {
                if (frameIdx >= 0 && imuByIndex.TryGetValue(frameIdx, out var imu))
                {
                    prior = EstimateImuDelta(imu);
                    imuPerFrame[i] = imu;
                }
                else if (i == 0 || i + 1 == take || i % Math.Max(1, take / 6) == 0)
                    loadLog.Enqueue(
                        $"IMU↔klatka: brak imu_*{frameIdx}*.csv dla {Path.GetFileName(path)} (idx={frameIdx}) — Identity seed.");
            }
            imuDeltas[i] = prior;
            int done = Interlocked.Increment(ref loadedCount);
            if (done == take || done % Math.Max(1, take / 8) == 0)
            {
                double loadFrac = 0.02 + 0.12 * (done / (double)take);
                double rem = JobEtaManual.Assemble.RemainingLoad(done, take)
                             + JobEtaManual.Assemble.EstimateTotalSeconds(0, take * 4, options.Slam);
                PointCloudProgress.Report(progress,
                    $"Wczytywanie klatek {done}/{take}…", loadFrac, "assemble", rem);
            }
        });
        foreach (var line in loadLog.OrderBy(s => s, StringComparer.Ordinal))
            Msg(line);

        var profile = LioOdometryProfile.For(options.Lio);
        if (TryAssembleContinuousRaw(
                frames, imuPerFrame, options, profile, Msg, progress, ct, log, folder, out var continuous)
            && continuous is not null)
            return continuous;

        double imuBlend = options.UseImuPrior ? Math.Clamp(profile.ImuBlend, 0, 1) : 0;
        var imuFrameAtt = options.UseImuPrior
            ? BuildRelativeImuAttitude(imuPerFrame, Msg)
            : null;
        if (imuFrameAtt is not null)
            ApplyImuAttitudeDeltas(imuDeltas, imuFrameAtt);

        // Primary okna = partycja lidar*.laz (~TargetChunkPoints, ≈ HDM scan_lio ~2/plik).
        // Densify (½) tylko do odometrii — merge/CSV = 1 primary × 1 mid-poza (bez duplikatu LAZ).
        var windows = new List<PointCloudBuffer>();
        var windowSeeds = new List<PointCloudIcp.RigidTransform>();
        var windowSourceFrame = new List<int>();
        var windowPrimary = new List<int>();
        for (int i = 0; i < frames.Length; i++)
        {
            List<PointCloudBuffer> parts;
            if (options.SkipWindowSplit)
                parts = [frames[i]];
            else
            {
                parts = PointCloudProcessingPipeline.SplitStationsPublic(frames[i], preferTime: true, profile.TargetChunkPoints);
                if (parts.Count == 0) parts.Add(frames[i]);
            }
            var seed = SanitizeImuSeed(imuDeltas[i]);
            for (int p = 0; p < parts.Count; p++)
            {
                int primaryId = windows.Count; // przed densify: primary = self index
                windows.Add(parts[p]);
                windowSourceFrame.Add(i);
                windowPrimary.Add(primaryId);
                // File IMU |T| is already the step of this lidar file. Do not divide it
                // by part count (or by ½ at densify) and then replace a short |T| with
                // the previous window step.
                double f = imuBlend;
                double fAtt = f;
                double fT = f;
                if (!IsImuSeedTrustworthy(seed))
                {
                    fAtt *= 0.25;
                    // Weak |T| is already near zero. Do not scale that translation toward zero;
                    // the scan-to-map match supplies the step. Attitude still follows the IMU lock.
                }
                // MLS ground: yaw+XY z IMU/CV; pitch/roll/Tz ≈ 0 (ΔH trasy ~1–2 m, nie setki).
                // Gyro yaw zostaje przy słabym |T| — blend translacji nie może zjeść zakrętu.
                windowSeeds.Add(SanitizeImuSeed(PointCloudIcp.RigidTransform.FromYawPitchRoll(
                    seed.Yaw * ImuYawSeedScale(seed, fAtt),
                    options.PlanarMotionIcp ? 0 : seed.Pitch * fAtt,
                    options.PlanarMotionIcp ? 0 : seed.Roll * fAtt,
                    seed.Tx * fT, seed.Ty * fT,
                    options.PlanarMotionIcp ? 0 : seed.Tz * fT)));
            }
        }

        // Zachowaj primary cloud buffers (densify tworzy kopie ½ — merge NIE używa densify).
        var primaryWindows = windows.ToList();
        var primarySourceFrame = windowSourceFrame.ToList();
        int primaryCount = primaryWindows.Count;

        if (options.RejectBadIcp)
            (windows, windowSeeds, windowSourceFrame, windowPrimary) =
                SplitWindowsForDenserOdometry(windows, windowSeeds, windowSourceFrame, windowPrimary, log);

        // Ordinal klatki → pierwsze okno odometrii (reprezentant do hard edge A/B).
        var frameToWindow = new int[frames.Length];
        Array.Fill(frameToWindow, -1);
        for (int w = 0; w < windowSourceFrame.Count; w++)
        {
            int f = windowSourceFrame[w];
            if ((uint)f < (uint)frameToWindow.Length && frameToWindow[f] < 0)
                frameToWindow[f] = w;
        }

        var imuWindowAtt = ExpandImuAttitudeToWindows(imuFrameAtt, windowSourceFrame);

        Msg($"Okna odometrii: {windows.Count} (primary={primaryCount} z {frames.Length} plików lidar); IMU blend={imuBlend:F2}, damping={profile.MotionDamping:F2}.");
        PointCloudProgress.Report(progress,
            $"Okna odometrii: {windows.Count}…",
            0.14, "assemble",
            JobEtaManual.Assemble.EstimateTotalSeconds(0, windows.Count, options.Slam));

        var odom = RunOdometry(windows, windowSeeds, options, profile, Msg, progress, ct, log, frameToWindow, folder, imuWindowAtt, windowSourceFrame);

        // Joins NA surowej odometrii (zanim ★ close) — kontakty/adjacent widzą prawdziwy overlap sekcji.
        int contactHits = RefinePrimaryContacts(
            primaryWindows, windowPrimary, odom.Poses, odom.Trajectory, Msg, ct);
        if (contactHits > 0)
            Msg($"AI traj-contacts (raw primary): dopracowano {contactHits} par przed merge.");

        int adjHits = RefineAdjacentPrimaryJoins(
            primaryWindows, windowPrimary, odom.Poses, odom.Trajectory, Msg, ct);
        if (adjHits > 0)
            Msg($"AI adjacent joins: dopracowano {adjHits} sąsiednich primary.");

        // Survey close: ★ gap → soft-scale → mild HDM shape (pose-lock densy 0.8.45 OFF — zgniatał XY).
        // Gdy MRP był dostępny, AssembleSync idzie RAW×MRP remesh (ten Hybrid path = brak MRP).
        TrySurveyCloseBeforeMerge(folder, odom.Poses, odom.Trajectory, options.ClosedLoop, log, Msg);
        SnapPosesToImuAttitude(odom.Poses, odom.Trajectory, imuWindowAtt, log);

        // Deskew każde primary do własnego mid (HDM undistort lokalny) — NIE full-frame + first/last
        // (0.8.38 double-motion: deskew-to-mid AND place at first/last = smear).
        PointCloudProgress.Report(progress,
            "MLS: składanie chmury (CPU Parallel)…",
            0.92, "assemble",
            primaryCount * JobEtaManual.Assemble.MergePerWindowSec);

        var merge = MergeWorldByPointTimes(
            primaryWindows, primarySourceFrame, windowPrimary, odom.Poses, odom.Trajectory,
            Path.GetFileName(folder.TrimEnd('\\', '/')) + "_assembled",
            log, Msg);
        NoteCloudTrajBound(merge.Poses, log, Msg);

        TryCompareToHdMapping(folder, merge.Trajectory, out double? refLen, out double? poseRmse, log);

        double pathLen = TrajectoryLength(merge.Trajectory);
        double firstLastGap = LioSlamPipeline.FirstLastGapMeters(merge.Poses);
        var lioOpt = PipelineMethodCatalog.FindLio(options.Lio);
        var slamOpt = PipelineMethodCatalog.FindSlam(options.Slam);
        string summary =
            $"GeoAPP assemble ({lioOpt.ShortLabel}+{slamOpt.ShortLabel}): pliki={frames.Length}, primary={primaryCount}, odom={windows.Count}, pkt={merge.Cloud.Count:N0}, L≈{pathLen:F1} m, ICP RMSE≈{odom.MeanIcpRmse:F3} m" +
            $", first↔last≈{firstLastGap:F3} m, pętla={options.ClosedLoop}" +
            (refLen is double rl ? $", HDMapping L≈{rl:F1} m" : "") +
            (poseRmse is double pr ? $", ΔL-step RMSE≈{pr:F3} m" : "") +
            $", msIcp={(options.MultiScaleIcp ? 1 : 0)}, denser={(options.RejectBadIcp ? 1 : 0)}" +
            $", trim={(options.TrimmedIcp ? 1 : 0)}, huberIcp={(options.HuberIcp ? 1 : 0)}" +
            $", imuFb={(options.FallBackImuOnBadIcp ? 1 : 0)}";
        Msg(summary);
        PointCloudProgress.Report(progress, summary, 1, "assemble", 0);

        return new AssembleResult
        {
            Cloud = merge.Cloud,
            // CSV/UI traj = te same poza co merge (nie 392 densify przy 196 chunkach).
            Trajectory = merge.Trajectory,
            Summary = summary,
            Log = log,
            TrajectoryLengthMeters = pathLen,
            ReferenceLengthMeters = refLen,
            PoseRmseVsReferenceMeters = poseRmse,
            FramesUsed = frames.Length,
            MeanIcpRmse = odom.MeanIcpRmse,
            FirstLastGapMeters = firstLastGap
        };
    }

    /// <summary>In-memory assemble (hillclimb / smoke) — klatki + seed IMU bez LAZ.</summary>
    public static AssembleResult AssembleFromFrames(
        IReadOnlyList<PointCloudBuffer> frames,
        IReadOnlyList<PointCloudIcp.RigidTransform> imuSeeds,
        AssembleOptions? options = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default) =>
        AssembleFromFrames(frames, imuSeeds, options, progress, ct, imuSamplesPerFrame: null);

    /// <summary>
    /// In-memory assemble with per-frame IMU samples. Hybrid uses accel pitch/roll indoors
    /// and outdoors so ICP cannot accumulate attitude. Hillclimb keeps the seed-only overload.
    /// </summary>
    public static AssembleResult AssembleFromFrames(
        IReadOnlyList<PointCloudBuffer> frames,
        IReadOnlyList<PointCloudIcp.RigidTransform> imuSeeds,
        AssembleOptions? options,
        IProgress<string>? progress,
        CancellationToken ct,
        IReadOnlyList<IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>?>? imuSamplesPerFrame)
    {
        options ??= new AssembleOptions { SkipWindowSplit = true, Slam = SlamMethodId.None };
        options.SkipWindowSplit = true;
        var log = new List<string>();
        void Msg(string m) { log.Add(m); progress?.Report(m); }
        if (frames.Count == 0)
            throw new ArgumentException("Brak klatek do AssembleFromFrames.");
        if (imuSeeds.Count != frames.Count)
            throw new ArgumentException("imuSeeds musi mieć tyle samo elementów co frames.");
        if (imuSamplesPerFrame is not null && imuSamplesPerFrame.Count != frames.Count)
            throw new ArgumentException("imuSamplesPerFrame musi mieć tyle samo elementów co frames.");

        var profile = LioOdometryProfile.For(options.Lio);
        double imuBlend = options.UseImuPrior ? Math.Clamp(profile.ImuBlend, 0, 1) : 0;
        var seeds = imuSeeds.ToArray();
        ImuWindowAttitude[]? imuFrameAtt = null;
        if (options.UseImuPrior && imuSamplesPerFrame is not null)
        {
            var imuPerFrame = new List<ImuSample>?[frames.Count];
            for (int i = 0; i < frames.Count; i++)
                imuPerFrame[i] = ToImuSampleList(imuSamplesPerFrame[i]);
            imuFrameAtt = BuildRelativeImuAttitude(imuPerFrame, Msg);
            if (imuFrameAtt is not null)
                ApplyImuAttitudeDeltas(seeds, imuFrameAtt);
        }
        var windows = frames.ToList();
        var windowSeeds = new List<PointCloudIcp.RigidTransform>(frames.Count);
        var windowSourceFrame = new List<int>(frames.Count);
        for (int i = 0; i < frames.Count; i++)
        {
            var seed = SanitizeImuSeed(seeds[i]);
            double f = imuBlend;
            double fAtt = f;
            double fT = f;
            if (!IsImuSeedTrustworthy(seed))
            {
                fAtt *= 0.25;
                // Weak |T| stays unscaled. Map match owns translation; gyro keeps yaw.
            }
            // Gyro yaw zostaje przy słabym |T| — ICP nie odzyska zakrętu spoza promienia NN.
            windowSeeds.Add(SanitizeImuSeed(PointCloudIcp.RigidTransform.FromYawPitchRoll(
                seed.Yaw * ImuYawSeedScale(seed, fAtt), seed.Pitch * fAtt, seed.Roll * fAtt,
                seed.Tx * fT, seed.Ty * fT, seed.Tz * fT)));
            windowSourceFrame.Add(i);
        }
        var windowPrimary = new List<int>(frames.Count);
        for (int i = 0; i < frames.Count; i++) windowPrimary.Add(i);
        var primaryWindows = windows.ToList();
        var primarySourceFrame = windowSourceFrame.ToList();
        if (options.RejectBadIcp)
            (windows, windowSeeds, windowSourceFrame, windowPrimary) =
                SplitWindowsForDenserOdometry(windows, windowSeeds, windowSourceFrame, windowPrimary, log);
        var frameToWindow = new int[frames.Count];
        Array.Fill(frameToWindow, -1);
        for (int w = 0; w < windowSourceFrame.Count; w++)
        {
            int f = windowSourceFrame[w];
            if ((uint)f < (uint)frameToWindow.Length && frameToWindow[f] < 0)
                frameToWindow[f] = w;
        }
        var imuWindowAtt = ExpandImuAttitudeToWindows(imuFrameAtt, windowSourceFrame);
        Msg($"AssembleFromFrames: {windows.Count} klatek, blend={imuBlend:F2}, msIcp={options.MultiScaleIcp}, denser={options.RejectBadIcp}, trim={options.TrimmedIcp}, huber={options.HuberIcp}, imuFb={options.FallBackImuOnBadIcp}");
        var jobProgress = PointCloudProgress.FromString(progress);
        var odom = RunOdometry(windows, windowSeeds, options, profile, Msg, jobProgress, ct, log, frameToWindow, sessionFolder: null, imuWindowAtt, windowSourceFrame);
        // Bez folderu HDM: ★ gap na pozach przed merge (bez cross-track).
        TrySurveyCloseBeforeMerge(null, odom.Poses, odom.Trajectory, options.ClosedLoop, log, Msg);
        SnapPosesToImuAttitude(odom.Poses, odom.Trajectory, imuWindowAtt, log);
        var merge = MergeWorldByPointTimes(
            primaryWindows, primarySourceFrame, windowPrimary, odom.Poses, odom.Trajectory,
            "frames_assembled", log, Msg);
        var world = merge.Cloud;
        NoteCloudTrajBound(merge.Poses, log, Msg);
        double pathLen = TrajectoryLength(merge.Trajectory);
        double flGap = LioSlamPipeline.FirstLastGapMeters(merge.Poses);
        string summary =
            $"AssembleFromFrames: źródła={frames.Count}, primary={primaryWindows.Count}, odom={windows.Count}, pkt={world.Count:N0}, L≈{pathLen:F1} m, ICP̄odom={odom.MeanIcpRmse:F4} m, first↔last≈{flGap:F3} m";
        Msg(summary);
        return new AssembleResult
        {
            Cloud = world,
            Trajectory = merge.Trajectory,
            Summary = summary,
            Log = log,
            TrajectoryLengthMeters = pathLen,
            FramesUsed = frames.Count,
            MeanIcpRmse = odom.MeanIcpRmse,
            FirstLastGapMeters = flGap
        };
    }

    private sealed class PrimaryMergeResult
    {
        public required PointCloudBuffer Cloud { get; init; }
        public required List<PointCloudIcp.RigidTransform> Poses { get; init; }
        public required List<TrajectoryPose> Trajectory { get; init; }
    }

    /// <summary>
    /// Final cloud = 1 primary chunk × 1 mid-poza (HDM scan_lio density).
    /// Densify okna tylko odometria — nie merge (streak) i nie re-split full LAZ na first/last (wrong pose + dupe feel).
    /// </summary>
    private static PrimaryMergeResult MergeWorldByPrimaryWindows(
        IReadOnlyList<PointCloudBuffer> primaryWindows,
        IReadOnlyList<int> primarySourceFrame,
        IReadOnlyList<int> windowPrimary,
        IReadOnlyList<PointCloudIcp.RigidTransform> windowPoses,
        string name,
        List<string> log,
        Action<string>? msg = null)
    {
        var world = new PointCloudBuffer { Name = name, ScannerKind = ScannerKind.Mls };
        var poses = new List<PointCloudIcp.RigidTransform>();
        var traj = new List<TrajectoryPose>();
        if (primaryWindows.Count == 0 || windowPoses.Count == 0)
        {
            world.Trim();
            return new PrimaryMergeResult { Cloud = world, Poses = poses, Trajectory = traj };
        }

        var midIdx = BuildPrimaryPoseIndices(windowPrimary, windowPoses.Count);
        long expectedPts = 0;
        int merged = 0;
        for (int p = 0; p < primaryWindows.Count; p++)
        {
            int wi = p < midIdx.Length ? midIdx[p] : -1;
            if (wi < 0 || wi >= windowPoses.Count) continue;
            var cloud = primaryWindows[p];
            if (cloud is null || cloud.Count == 0) continue;

            PointCloudProcessingPipeline.AppendTransformedPublic(world, cloud, windowPoses[wi]);
            expectedPts += cloud.Count;
            poses.Add(windowPoses[wi]);
            int src = p < primarySourceFrame.Count ? primarySourceFrame[p] : p;
            traj.Add(windowPoses[wi].ToPose(merged, $"primary_{p}_f{src}"));
            merged++;
        }

        world.Trim();
        world.RecalculateBounds();
        // Guard: każdy punkt primary dokładnie raz (brak LAZ×N na jedną traj).
        if (world.Count != expectedPts)
        {
            string dup =
                $"Cloud merge GUARD FAIL: pkt={world.Count} ≠ Σprimary={expectedPts} — możliwy over-merge.";
            log.Add(dup);
            msg?.Invoke(dup);
        }
        string line =
            $"Cloud merge: {merged} primary × 1 poza (1:1; odometria {windowPoses.Count} densify-okien; " +
            $"pkt={world.Count:N0}, bez LAZ duplikatu).";
        log.Add(line);
        msg?.Invoke(line);
        return new PrimaryMergeResult { Cloud = world, Poses = poses, Trajectory = traj };
    }

    /// <summary>
    /// Deskew każde primary do własnego mid (HDM local undistort). Δ = first→last densify child / IMU klatki.
    /// </summary>
    private static void DeskewPrimaryWindowsToMid(
        IReadOnlyList<PointCloudBuffer> primaryWindows,
        IReadOnlyList<int> windowPrimary,
        IReadOnlyList<PointCloudIcp.RigidTransform> windowPoses,
        PointCloudIcp.RigidTransform[] imuDeltas,
        IReadOnlyList<int> primarySourceFrame,
        Action<string> msg)
    {
        if (primaryWindows.Count == 0) return;
        int deskewed = 0;
        for (int p = 0; p < primaryWindows.Count; p++)
        {
            var cloud = primaryWindows[p];
            if (cloud is null || cloud.Count < 200 || !cloud.HasTime || cloud.Time is null)
                continue;

            int firstW = -1, lastW = -1;
            for (int w = 0; w < windowPrimary.Count && w < windowPoses.Count; w++)
            {
                if (windowPrimary[w] != p) continue;
                if (firstW < 0) firstW = w;
                lastW = w;
            }

            PointCloudIcp.RigidTransform delta = PointCloudIcp.RigidTransform.Identity;
            if (firstW >= 0 && lastW > firstW)
            {
                var a = windowPoses[firstW];
                var b = windowPoses[lastW];
                delta = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                    NormalizeAngle(b.Yaw - a.Yaw),
                    0, 0,
                    b.Tx - a.Tx, b.Ty - a.Ty, Math.Clamp(b.Tz - a.Tz, -0.4, 0.4));
            }
            else
            {
                int src = p < primarySourceFrame.Count ? primarySourceFrame[p] : -1;
                if ((uint)src < (uint)imuDeltas.Length)
                    delta = imuDeltas[src];
            }

            // Tylko ruch wewnątrz primary (~½ pliku) — NIE full-frame first→last (za duże Δ → smear).
            double jump = Math.Abs(delta.Tx) + Math.Abs(delta.Ty) + Math.Abs(delta.Tz)
                          + 2.0 * Math.Abs(delta.Yaw);
            if (jump < 0.05 || jump > 9.0) continue;

            double tMin = cloud.Time[0], tMax = cloud.Time[0];
            for (int i = 1; i < cloud.Count; i++)
            {
                double t = cloud.Time[i];
                if (t < tMin) tMin = t;
                if (t > tMax) tMax = t;
            }
            double span = tMax - tMin;
            if (span < 1e-9) continue;

            double tMid = 0.5 * (tMin + tMax);
            for (int i = 0; i < cloud.Count; i++)
            {
                double alpha = (cloud.Time[i] - tMid) / span;
                double x = cloud.X[i] - delta.Tx * alpha;
                double y = cloud.Y[i] - delta.Ty * alpha;
                double z = cloud.Z[i] - delta.Tz * alpha * 0.5;
                double yaw = -delta.Yaw * alpha;
                double c = Math.Cos(yaw), s = Math.Sin(yaw);
                cloud.X[i] = (float)(c * x - s * y);
                cloud.Y[i] = (float)(s * x + c * y);
                cloud.Z[i] = (float)z;
            }
            deskewed++;
        }
        if (deskewed > 0)
            msg($"Deskew primary→mid: {deskewed}/{primaryWindows.Count} (local undistort; merge = mid-poza).");
    }

    /// <summary>
    /// Dla każdej klatki źródłowej — indeks środkowego okna odometrii (reprezentant poza).
    /// Publiczne pod smoke / diagnostykę.
    /// </summary>
    public static int[] BuildFramePoseIndices(IReadOnlyList<int> windowSourceFrame, int windowCount)
        => BuildGroupMidIndices(windowSourceFrame, windowCount);

    /// <summary>
    /// Dla każdego primary — indeks środkowego densify-okna (1 poza / primary chunk).
    /// </summary>
    public static int[] BuildPrimaryPoseIndices(IReadOnlyList<int> windowPrimary, int windowCount)
        => BuildGroupMidIndices(windowPrimary, windowCount);

    private static int[] BuildGroupMidIndices(IReadOnlyList<int> groupIds, int windowCount)
    {
        int maxId = -1;
        for (int i = 0; i < groupIds.Count && i < windowCount; i++)
            maxId = Math.Max(maxId, groupIds[i]);
        var indices = new int[Math.Max(0, maxId + 1)];
        Array.Fill(indices, -1);
        if (indices.Length == 0) return indices;

        var first = new int[indices.Length];
        var count = new int[indices.Length];
        Array.Fill(first, -1);
        for (int w = 0; w < groupIds.Count && w < windowCount; w++)
        {
            int g = groupIds[w];
            if ((uint)g >= (uint)indices.Length) continue;
            if (first[g] < 0) first[g] = w;
            count[g]++;
        }
        for (int g = 0; g < indices.Length; g++)
        {
            if (count[g] <= 0) continue;
            indices[g] = first[g] + (count[g] - 1) / 2;
        }
        return indices;
    }

    private sealed class OdometryRun
    {
        public required List<PointCloudIcp.RigidTransform> Poses { get; init; }
        public required List<TrajectoryPose> Trajectory { get; init; }
        public double Length { get; init; }
        public double MeanIcpRmse { get; init; }
    }

    private static OdometryRun RunOdometry(
        List<PointCloudBuffer> windows,
        List<PointCloudIcp.RigidTransform> windowSeeds,
        AssembleOptions options,
        LioOdometryProfile profile,
        Action<string> msg,
        IProgress<PointCloudJobProgress>? progress,
        CancellationToken ct,
        List<string> log,
        IReadOnlyList<int>? frameToWindow = null,
        string? sessionFolder = null,
        IReadOnlyList<ImuWindowAttitude>? imuWindowAtt = null,
        IReadOnlyList<int>? windowSourceFrame = null)
    {
        var trajectory = new List<TrajectoryPose>(windows.Count);
        var poseList = new List<PointCloudIcp.RigidTransform>(windows.Count);
        PointCloudBuffer? localMap = null;
        PointCloudBuffer? prev = null;
        var abs = PointCloudIcp.RigidTransform.Identity;
        double rmseSum = 0;
        int rmseN = 0;
        int imuFallback = 0;
        var recentRmse = new List<double>(8);
        PointCloudIcp.RigidTransform prevDelta = PointCloudIcp.RigidTransform.Identity;
        PointCloudIcp.RigidTransform lastHealthyDelta = PointCloudIcp.RigidTransform.Identity;
        double lastAlongX = 0, lastAlongY = 0, lastAlongZ = 0;
        var recentStepM = new List<double>(8);
        int nWin = Math.Max(1, windows.Count);
        bool appliedWorldPose = false;

        for (int i = 0; i < windows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if ((i % 5) == 0 || i + 1 == windows.Count)
            {
                string odomMsg = $"Odometria {i + 1}/{windows.Count}…";
                msg(odomMsg);
                double frac = 0.15 + 0.55 * ((i + 1) / (double)nWin);
                double rem = JobEtaManual.Assemble.RemainingOdom(i + 1, nWin)
                             + JobEtaManual.Assemble.RemainingAfterOdom(nWin, options.Slam);
                PointCloudProgress.Report(progress, odomMsg, frac, "assemble", rem);
            }
            var chunk = windows[i];
            PointCloudIcp.RigidTransform delta;

            appliedWorldPose = false;
            if (i == 0)
            {
                delta = PointCloudIcp.RigidTransform.Identity;
                if (TryImuAttitude(imuWindowAtt, 0, out double p0, out double r0))
                    abs = WithPitchRoll(abs, p0, r0);
            }
            else
            {
                if (TryImuAttitude(imuWindowAtt, i - 1, out double pPrev, out double rPrev))
                    abs = WithPitchRoll(abs, pPrev, rPrev);

                // HDMapping step 1 / DLIO: IMU (AHRS) predicts the world pose, points go
                // into the map with that pose, matching updates the world pose. Hillclimb
                // without IMU attitude stays on the relative map align below.
                // IMU walk stays on the world map. A folded path must not drop into the
                // old ICP→CV / clamp ladder; loop close still waits until after odometry.
                bool useWorldMapNow = profile.ScanToMap && localMap is not null;
                bool absoluteMapNow = useWorldMapNow && imuWindowAtt is not null;
                if (absoluteMapNow)
                {
                    var imuSeed = SanitizeImuSeed(windowSeeds[i]);
                    var seed = imuSeed;
                    double imuT = SeedTranslationMeters(imuSeed);
                    double lastMotionT = SeedTranslationMeters(prevDelta);
                    double healthyT = SeedTranslationMeters(lastHealthyDelta);
                    bool prevReverse = healthyT >= 0.22 && lastMotionT >= 0.12
                        && (prevDelta.Tx * lastHealthyDelta.Tx + prevDelta.Ty * lastHealthyDelta.Ty
                            + prevDelta.Tz * lastHealthyDelta.Tz) < 0;
                    // Densify splits one scan into two halves of the same pose. The second
                    // half must stay on that pose. Seeding it with the previous window step
                    // overshoots by a full frame; the map then pulls back, the accepted step
                    // shrinks, and the next seed shrinks with it until the walk stalls.
                    bool sameFrameHalf = windowSourceFrame is not null
                        && i > 0
                        && (uint)i < (uint)windowSourceFrame.Count
                        && windowSourceFrame[i] == windowSourceFrame[i - 1];
                    // Weak IMU |T|: HDMapping places the scan with the previous frame
                    // motion before the map match. A densify half that stalled is not that
                    // motion — keep the last healthy frame step so the next frame is not
                    // placed at seed 0. This is a prediction seed, not ICP→CV after a reject.
                    var motion = prevDelta;
                    double motionT = lastMotionT;
                    bool straightish = Math.Abs(NormalizeAngle(imuSeed.Yaw)) < 15.0 * Math.PI / 180.0;
                    if (imuT < 0.25 && !sameFrameHalf && i >= 2 && straightish && healthyT >= 0.18)
                    {
                        motion = lastHealthyDelta;
                        motionT = healthyT;
                    }
                    else if (imuT < 0.25 && i >= 2 && straightish
                        && (lastMotionT < 0.18 || prevReverse) && healthyT >= 0.18)
                    {
                        motion = lastHealthyDelta;
                        motionT = healthyT;
                    }
                    if (imuT < 0.25 && !sameFrameHalf && motionT >= 0.12 && i >= 2)
                    {
                        // Weak |T| has no usable IMU translation. Seed the previous frame
                        // step in full. A 0.92 blend accepted back into lastHealthy shrank
                        // every later seed (1.24 → 1.14 → 1.05) and shortened the walk.
                        seed = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                            imuSeed.Yaw,
                            imuSeed.Pitch, imuSeed.Roll,
                            motion.Tx, motion.Ty, motion.Tz);
                    }
                    var predictedAbs = PointCloudProcessingPipeline.ComposePublic(abs, seed);
                    var seeded = PointCloudProcessingPipeline.TransformCopyPublic(chunk, predictedAbs);
                    PointCloudIcp.RigidTransform AlignWorld(
                        PointCloudBuffer src) =>
                        AlignWorldCentered(
                            src, localMap!, predictedAbs,
                            profile.MaxIterations, profile.VoxelSize, profile.PointToPlane, profile.MaxSamples,
                            options.MultiScaleIcp, options.TrimmedIcp, options.HuberIcp,
                            options.NormalConsistencyIcp, options.PlanarMotionIcp);
                    PointCloudIcp.RigidTransform corr;
                    if (profile.ContinuousTimeSplit && seeded.Count > 400)
                    {
                        var (ha, hb) = LioSlamPipeline.SplitChunkInHalfPublic(seeded);
                        int halfIters = profile.MaxIterations / 2 + 1;
                        int halfSamples = Math.Max(800, profile.MaxSamples / 2);
                        var d1 = AlignWorldCentered(
                            ha, localMap!, predictedAbs,
                            halfIters, profile.VoxelSize, profile.PointToPlane, halfSamples,
                            options.MultiScaleIcp, options.TrimmedIcp, options.HuberIcp,
                            options.NormalConsistencyIcp, options.PlanarMotionIcp);
                        if (!double.IsFinite(d1.Rmse))
                        {
                            corr = AlignWorld(seeded);
                        }
                        else
                        {
                            var midAbs = PointCloudProcessingPipeline.ComposePublic(AsMatrix(d1), predictedAbs);
                            var hbMoved = PointCloudProcessingPipeline.TransformCopyPublic(hb, d1);
                            var d2 = AlignWorldCentered(
                                hbMoved, localMap!, midAbs,
                                halfIters, profile.VoxelSize, profile.PointToPlane, halfSamples,
                                options.MultiScaleIcp, options.TrimmedIcp, options.HuberIcp,
                                options.NormalConsistencyIcp, options.PlanarMotionIcp);
                            corr = !double.IsFinite(d2.Rmse)
                                ? d1
                                : PointCloudProcessingPipeline.ComposePublic(AsMatrix(d2), AsMatrix(d1)) with
                                {
                                    Rmse = 0.5 * (d1.Rmse + d2.Rmse),
                                    Iterations = d1.Iterations + d2.Iterations
                                };
                        }
                    }
                    else
                    {
                        corr = AlignWorld(seeded);
                    }

                    if (double.IsFinite(corr.Rmse))
                    {
                        // DLIO: T = T_corr * T_prior. Keep the world pose from the map.
                        abs = PointCloudProcessingPipeline.ComposePublic(AsMatrix(corr), predictedAbs);
                        // Straight gyro yaw, including a measured 0, is a heading prior.
                        // A sparse pitched half-scan can otherwise take a corridor alias
                        // of ~110° that the later relative yaw gate never sees.
                        if (poseList.Count > 0)
                        {
                            var matchedStep = RelativeRigid(poseList[^1], abs);
                            double seedYaw = SanitizeImuSeed(windowSeeds[i]).Yaw;
                            double yawErr = Math.Abs(NormalizeAngle(matchedStep.Yaw - seedYaw));
                            if (Math.Abs(NormalizeAngle(seedYaw)) < 15.0 * Math.PI / 180.0
                                && yawErr > 12.0 * Math.PI / 180.0)
                            {
                                abs = predictedAbs;
                                log.Add($"World-map yaw vs gyro {yawErr * 180.0 / Math.PI:F1}° @ okno {i} — zostaje predykcja.");
                            }
                        }
                        // Point-to-plane on two side walls does not observe along-track motion
                        // once the start wall leaves the scan. The match can slide backward
                        // with a fine RMSE. Keep the prediction on that unobserved axis:
                        // a new frame keeps the previous-frame seed, a densify half stays put.
                        if (imuT < 0.25 && straightish && poseList.Count > 0)
                        {
                            double alongX = predictedAbs.Tx - poseList[^1].Tx;
                            double alongY = predictedAbs.Ty - poseList[^1].Ty;
                            double alongZ = predictedAbs.Tz - poseList[^1].Tz;
                            if (sameFrameHalf && lastAlongX * lastAlongX + lastAlongY * lastAlongY + lastAlongZ * lastAlongZ > 0.04)
                            {
                                alongX = lastAlongX; alongY = lastAlongY; alongZ = lastAlongZ;
                            }
                            bool seesAlong = SlideChangesOverlap(seeded, localMap!, alongX, alongY, alongZ);
                            if (!seesAlong)
                            {
                                double gx = abs.Tx - predictedAbs.Tx;
                                double gy = abs.Ty - predictedAbs.Ty;
                                double gz = abs.Tz - predictedAbs.Tz;
                                if (gx * gx + gy * gy + gz * gz > 0.25 * 0.25)
                                    abs = predictedAbs;
                            }
                        }
                        recentRmse.Add(corr.Rmse);
                        if (recentRmse.Count > 8) recentRmse.RemoveAt(0);
                        rmseSum += corr.Rmse;
                        rmseN++;
                    }
                    else
                    {
                        // Map gave no motion: keep the prediction (IMU, or previous
                        // window motion already folded into the seed). Next window still matches.
                        abs = predictedAbs;
                        imuFallback++;
                        log.Add($"Map gave no motion @ okno {i} — keep IMU/previous-window prediction.");
                    }

                    delta = RelativeRigid(poseList.Count > 0 ? poseList[^1] : abs, abs);
                    prevDelta = delta;
                    double acceptedT = SeedTranslationMeters(delta);
                    // A densify half that only corrects the pose is not the frame step.
                    // Remember the last full frame step so a short half cannot shrink the seed.
                    if (!sameFrameHalf && acceptedT >= 0.22 && acceptedT < 3.5)
                    {
                        double href = SeedTranslationMeters(lastHealthyDelta);
                        bool sameWay = href < 0.22
                            || delta.Tx * lastHealthyDelta.Tx + delta.Ty * lastHealthyDelta.Ty
                               + delta.Tz * lastHealthyDelta.Tz >= 0;
                        bool turned = Math.Abs(NormalizeAngle(delta.Yaw)) >= 15.0 * Math.PI / 180.0
                                      || Math.Abs(NormalizeAngle(seed.Yaw)) >= 15.0 * Math.PI / 180.0;
                        bool fullStep = href < 0.22 || turned || acceptedT >= Math.Max(0.55, 0.88 * href);
                        if ((sameWay || turned) && fullStep)
                            lastHealthyDelta = delta;
                    }
                    if (!sameFrameHalf && poseList.Count > 0)
                    {
                        double sx = abs.Tx - poseList[^1].Tx;
                        double sy = abs.Ty - poseList[^1].Ty;
                        double sz = abs.Tz - poseList[^1].Tz;
                        if (sx * sx + sy * sy + sz * sz >= 0.20 * 0.20)
                        {
                            lastAlongX = sx; lastAlongY = sy; lastAlongZ = sz;
                        }
                    }
                    appliedWorldPose = true;
                }
                else
                {
                var imuSeedRaw = SanitizeImuSeed(windowSeeds[i]);
                var seed = imuSeedRaw;
                bool seedOk = IsImuSeedTrustworthy(seed);
                bool yawOk = IsImuYawTrustworthy(imuSeedRaw);
                double seedT0 = SeedTranslationMeters(seed);
                double prevT0 = SeedTranslationMeters(prevDelta);
                double recentMed = MedianStepMeters(recentStepM);
                double recentLow = LowerQuartileStepMeters(recentStepM);
                double healthyT = SeedTranslationMeters(lastHealthyDelta);
                // Densify pairs alternate a shorter and a longer half. A short step is one
                // well below the recent lower quartile, not merely below the median.
                bool prevReverse = healthyT >= 0.22 && prevT0 >= 0.12
                    && (prevDelta.Tx * lastHealthyDelta.Tx + prevDelta.Ty * lastHealthyDelta.Ty
                        + prevDelta.Tz * lastHealthyDelta.Tz) < 0;
                bool prevShort = prevT0 < 0.18
                    || (recentLow >= 0.22 && prevT0 < recentLow * 0.55)
                    || prevReverse;
                // Constant-velocity places the scan when IMU |T| is weak. It must not copy a
                // step that is already short — the map match owns translation after placement.
                if (options.ConstantVelocitySeed && i >= 2)
                {
                    // After a stall, place the scan with the last forward step instead of a zero seed.
                    if (seedT0 < 0.25 && prevShort && healthyT >= 0.22 && !prevReverse)
                    {
                        seed = SanitizeImuSeed(PointCloudIcp.RigidTransform.FromYawPitchRoll(
                            yawOk ? seed.Yaw : lastHealthyDelta.Yaw,
                            seed.Pitch, seed.Roll,
                            lastHealthyDelta.Tx, lastHealthyDelta.Ty, lastHealthyDelta.Tz));
                        seedOk = IsImuSeedTrustworthy(seed);
                        if (i % 25 == 0)
                            log.Add($"CV seed T from last healthy |T|={healthyT:F2} @ okno {i} (prev stalled).");
                    }
                    else if (seedT0 < 0.25 && prevT0 >= 0.12 && !prevShort)
                    {
                        double cv = Math.Clamp(0.72 + 0.20 * ((0.25 - seedT0) / 0.25), 0.70, 0.92);
                        // Yaw: lekko ku prev tylko gdy gyro milczy; inaczej trzymaj IMU yaw.
                        double yawCv = yawOk ? 0.12 : cv * 0.55;
                        // A corner is a real gyro step, not a spike versus the previous heading.
                        double yawKeep = seed.Yaw * (1 - yawCv) + prevDelta.Yaw * yawCv;
                        seed = SanitizeImuSeed(PointCloudIcp.RigidTransform.FromYawPitchRoll(
                            yawKeep,
                            seed.Pitch * (1 - cv) + prevDelta.Pitch * cv,
                            seed.Roll * (1 - cv) + prevDelta.Roll * cv,
                            seed.Tx * (1 - cv) + prevDelta.Tx * cv,
                            seed.Ty * (1 - cv) + prevDelta.Ty * cv,
                            seed.Tz * (1 - cv) + prevDelta.Tz * cv));
                        seedOk = IsImuSeedTrustworthy(seed);
                        if (i % 25 == 0)
                            log.Add($"CV seed T (weak IMU |T|={seedT0:F2}→{SeedTranslationMeters(seed):F2}, yawOk={yawOk}) @ okno {i}.");
                    }
                    else if (seedT0 < 0.25 && prevShort)
                    {
                        if (i % 25 == 0)
                            log.Add($"CV skip short prev |T|={prevT0:F2} m (median={recentMed:F2}) @ okno {i} — map match owns T.");
                    }
                    else
                    {
                        double dTx = seed.Tx - prevDelta.Tx;
                        double dTy = seed.Ty - prevDelta.Ty;
                        double dTz = seed.Tz - prevDelta.Tz;
                        double dYaw = seed.Yaw - prevDelta.Yaw;
                        double disagree = Math.Sqrt(dTx * dTx + dTy * dTy + dTz * dTz) + 4.0 * Math.Abs(dYaw);
                        if (disagree > 0.28)
                        {
                            double cv = Math.Clamp(
                                options.ConstantVelocityBlend + 0.25 * Math.Min(disagree, 1.5),
                                0.2, 0.75);
                            if (!seedOk) cv = Math.Max(cv, 0.55);
                            // A walking corner is a gyro step. Blending it toward the previous
                            // heading left the sparse synthetic loop going straight.
                            double yawKeep = seed.Yaw * (1 - cv) + prevDelta.Yaw * cv;
                            seed = SanitizeImuSeed(PointCloudIcp.RigidTransform.FromYawPitchRoll(
                                yawKeep,
                                seed.Pitch * (1 - cv) + prevDelta.Pitch * cv,
                                seed.Roll * (1 - cv) + prevDelta.Roll * cv,
                                seed.Tx * (1 - cv) + prevDelta.Tx * cv,
                                seed.Ty * (1 - cv) + prevDelta.Ty * cv,
                                seed.Tz * (1 - cv) + prevDelta.Tz * cv));
                            seedOk = IsImuSeedTrustworthy(seed);
                        }
                    }
                }
                // Local map is world-frame. A weak relative seed aligned as if it were
                // absolute counted the step twice; the 4 m clamp / IMU fallback then cut the walk.
                // Trusted translation seeds (Hillclimb) keep the previous relative map align.
                bool mapFolded = i > 30 && poseList.Count >= 10
                                 && LioSlamPipeline.LooksFolded(poseList, out _, out _);
                bool useWorldMap = profile.ScanToMap && localMap is not null && !mapFolded;
                // No IMU attitude: keep the Hillclimb relative map align. With IMU, the
                // world map must see the absolute predicted pose or the walk is double-counted.
                bool absoluteMap = useWorldMap && imuWindowAtt is not null;
                var predictedAbs = absoluteMap
                    ? PointCloudProcessingPipeline.ComposePublic(abs, seed)
                    : seed;
                var seeded = PointCloudProcessingPipeline.TransformCopyPublic(chunk, predictedAbs);
                PointCloudBuffer refCloud = useWorldMap ? localMap! : prev!;
                if (mapFolded && i % 20 == 0)
                    log.Add($"Anti-fold: scan-to-scan (nie local-map) @ okno {i}.");

                // Hybrid★ ContinuousTimeSplit: half→half Align jak LioSlamPipeline (wcześniej martwy na Składaj).
                PointCloudIcp.RigidTransform refine;
                PointCloudIcp.RigidTransform AlignPlaced(
                    PointCloudBuffer src, int iters, int samples) =>
                    absoluteMap
                        ? AlignWorldCentered(
                            src, refCloud, predictedAbs,
                            iters, profile.VoxelSize, profile.PointToPlane, samples,
                            options.MultiScaleIcp, options.TrimmedIcp, options.HuberIcp,
                            options.NormalConsistencyIcp, options.PlanarMotionIcp)
                        : PointCloudIcp.Align(
                            src, refCloud,
                            iters, profile.VoxelSize, profile.PointToPlane, samples,
                            multiScale: options.MultiScaleIcp,
                            trimmed: options.TrimmedIcp,
                            huber: options.HuberIcp,
                            normalConsistency: options.NormalConsistencyIcp,
                            planarMotion: options.PlanarMotionIcp);
                if (profile.ContinuousTimeSplit && seeded.Count > 400)
                {
                    var (ha, hb) = LioSlamPipeline.SplitChunkInHalfPublic(seeded);
                    int halfIters = profile.MaxIterations / 2 + 1;
                    int halfSamples = Math.Max(800, profile.MaxSamples / 2);
                    var d1 = AlignPlaced(ha, halfIters, halfSamples);
                    if (!double.IsFinite(d1.Rmse))
                    {
                        refine = PointCloudIcp.RigidTransform.Identity with
                        {
                            Rmse = double.PositiveInfinity,
                            Iterations = d1.Iterations
                        };
                    }
                    else
                    {
                        var mid = PointCloudProcessingPipeline.ComposePublic(
                            PointCloudIcp.RigidTransform.Identity, d1);
                        var hbMoved = PointCloudProcessingPipeline.TransformCopyPublic(hb, mid);
                        var d2 = AlignPlaced(hbMoved, halfIters, halfSamples);
                        refine = !double.IsFinite(d2.Rmse)
                            ? PointCloudIcp.RigidTransform.Identity with
                            {
                                Rmse = double.PositiveInfinity,
                                Iterations = d1.Iterations + d2.Iterations
                            }
                            : PointCloudProcessingPipeline.ComposePublic(d1, d2);
                    }
                    if (i == 1 || i % 40 == 0)
                        log.Add($"CT-split odom @ okno {i}: RMSE={(double.IsFinite(refine.Rmse) ? refine.Rmse.ToString("F3") : "Inf")} m.");
                }
                else
                {
                    refine = AlignPlaced(seeded, profile.MaxIterations, profile.MaxSamples);
                }

                // DLIO: source and target already in the world frame, T = T_corr * T_prior.
                // Compose(corr, prior) applies prior first. Keep that world pose; the relative
                // residual below is only for the existing angle/RMSE gates.
                if (absoluteMap && double.IsFinite(refine.Rmse))
                {
                    var corr = AsMatrix(refine);
                    var corrected = PointCloudProcessingPipeline.ComposePublic(corr, predictedAbs);
                    var relative = RelativeRigid(abs, corrected);
                    refine = PointCloudProcessingPipeline.ComposePublic(InverseRigid(seed), relative) with
                    {
                        Rmse = refine.Rmse,
                        Iterations = refine.Iterations
                    };
                }

                bool reject = false;
                string rejectReason = "";
                bool weakImuT = seedT0 < 0.25;
                bool pitchRollStripped = false;
                // Hybrid: after a usable IMU step, reject an ICP refine that pulls
                // backward against that seed. On sparse/cluttered windows NN can
                // slide even when RMSE looks fine; trimmed+Huber then sneaks under
                // the 20° angle gate and shrinks the trajectory (Hillclimb B3).
                if (seedT0 >= 0.25)
                {
                    double refineT = SeedTranslationMeters(refine);
                    double closing = refine.Tx * seed.Tx + refine.Ty * seed.Ty + refine.Tz * seed.Tz;
                    if (refineT > 0.12 && closing < 0)
                    {
                        reject = true;
                        rejectReason = $"refine przeciw IMU |T|={refineT:F3} m";
                    }
                }
                if (options.FallBackImuOnBadIcp)
                {
                    // Słaby IMU: wyższy próg RMSE — lepiej niedoskonały ICP niż freeze (Identity).
                    double gate = Math.Max(0.15, options.RejectBadIcpGate);
                    if (weakImuT) gate = Math.Max(gate, 1.15);
                    double med = recentRmse.Count >= 3
                        ? recentRmse.OrderBy(v => v).ElementAt(recentRmse.Count / 2)
                        : gate;
                    // Absolute gate OR relative spike vs recent median.
                    if (refine.Rmse > gate || (recentRmse.Count >= 3 && refine.Rmse > med * 2.2 && refine.Rmse > 0.35))
                    {
                        reject = true;
                        rejectReason = $"RMSE={refine.Rmse:F3} m (gate={gate:F2})";
                    }
                }

                // Weak |T| (Mandeye walk): drop disagreeing pitch/roll before the angle
                // gate. Otherwise a tilted scan rejects the step and CV shortens the walk.
                // Trusted translation keeps the later strip so a strong seed is unchanged.
                if (weakImuT
                    && TryImuAttitude(imuWindowAtt, i, out _, out _)
                    && TryImuAttitude(imuWindowAtt, i - 1, out _, out _))
                {
                    const double imuPitchRollGateDeg = 10.0;
                    double prDeg = Math.Max(Math.Abs(NormalizeAngle(refine.Pitch)), Math.Abs(NormalizeAngle(refine.Roll)))
                                   * 180.0 / Math.PI;
                    if (prDeg > imuPitchRollGateDeg)
                    {
                        refine = WithPitchRoll(refine, 0, 0);
                        pitchRollStripped = true;
                        log.Add($"ICP pitch/roll vs IMU {prDeg:F1}° > {imuPitchRollGateDeg:F0}° @ okno {i} — zostaw T, attitude z IMU.");
                    }
                }

                // Bramka kąta: ufaj gyro yaw nawet przy słabym |T| (osobno od trust T).
                // Przy weak T zacieśnij próg — ICP yaw wander → L↑ extent↓ (PC 66×108).
                // Nie ściskaj ≤8° (58c36ab) — PC: Y/close regresja; lateral → HDM soft-align.
                double maxCorrDeg = options.ImuMaxCorrectionAngleDeg;
                bool gateAngles = maxCorrDeg > 0 && (seedOk || yawOk);
                if (gateAngles && weakImuT && yawOk)
                    maxCorrDeg = Math.Min(maxCorrDeg, 12.0);
                if (!reject && gateAngles)
                {
                    double maxAbsRad = Math.Max(
                        Math.Abs(NormalizeAngle(refine.Yaw)),
                        Math.Max(Math.Abs(NormalizeAngle(refine.Pitch)), Math.Abs(NormalizeAngle(refine.Roll))));
                    double maxAbsDeg = maxAbsRad * 180.0 / Math.PI;
                    if (maxAbsDeg > maxCorrDeg)
                    {
                        reject = true;
                        rejectReason = $"kąt ICP vs IMU {maxAbsDeg:F1}° > {maxCorrDeg:F0}°";
                    }
                }
                else if (!reject && maxCorrDeg > 0 && !seedOk && !yawOk && i % 12 == 0)
                {
                    log.Add($"IMU gate skip @ okno {i}: brak yaw/T prior — ICP prowadzi.");
                }

                // Hybrid stays 6-DOF for indoor stairs and outdoor slopes. ICP pitch/roll
                // must agree with IMU attitude — not a flat-floor / PlanarMotionIcp assumption.
                if (!reject && !weakImuT
                    && TryImuAttitude(imuWindowAtt, i, out _, out _)
                    && TryImuAttitude(imuWindowAtt, i - 1, out _, out _))
                {
                    const double imuPitchRollGateDeg = 10.0;
                    double prDeg = Math.Max(Math.Abs(NormalizeAngle(refine.Pitch)), Math.Abs(NormalizeAngle(refine.Roll)))
                                   * 180.0 / Math.PI;
                    if (prDeg > imuPitchRollGateDeg)
                    {
                        refine = WithPitchRoll(refine, 0, 0);
                        pitchRollStripped = true;
                        log.Add($"ICP pitch/roll vs IMU {prDeg:F1}° > {imuPitchRollGateDeg:F0}° @ okno {i} — zostaw T, attitude z IMU.");
                    }
                }

                if (reject)
                {
                    imuFallback++;
                    double gateUsed = Math.Max(0.15, options.RejectBadIcpGate);
                    if (weakImuT) gateUsed = Math.Max(gateUsed, 1.15);
                    bool rmseReject = rejectReason.StartsWith("RMSE", StringComparison.Ordinal);
                    // Soft: lekki overflow RMSE LUB słaby IMU (nie wolno zerować ruchu).
                    if ((options.SoftImuFallback || weakImuT) && double.IsFinite(refine.Rmse) && refine.Rmse > 1e-9
                        && rmseReject)
                    {
                        // keep ∈ (0, ~0.70]: T z ICP; yaw mocniej tłumiony (anti-wander).
                        double over = refine.Rmse / gateUsed;
                        double keepMax = weakImuT ? 0.70 : 0.55;
                        double keep = Math.Clamp(1.15 / Math.Max(over, 1e-6), 0.0, keepMax);
                        if (weakImuT) keep = Math.Max(keep, 0.22);
                        double yawKeep = keep * (yawOk ? 0.30 : 0.55);
                        refine = new PointCloudIcp.RigidTransform
                        {
                            Tx = refine.Tx * keep,
                            Ty = refine.Ty * keep * (options.PlanarMotionIcp ? 0.55 : 1.0),
                            Tz = options.PlanarMotionIcp ? refine.Tz * keep * 0.20 : refine.Tz * keep,
                            Yaw = refine.Yaw * yawKeep,
                            Pitch = options.PlanarMotionIcp ? 0 : refine.Pitch * yawKeep,
                            Roll = options.PlanarMotionIcp ? 0 : refine.Roll * yawKeep,
                            Rmse = refine.Rmse,
                            Iterations = refine.Iterations
                        };
                        if (!(weakImuT && imuWindowAtt is not null))
                            refine = LioSlamPipeline.DampMotion(refine, profile.MotionDamping);
                        else
                            log.Add($"Motion damp ×{1.0 - profile.MotionDamping:F2} skipped @ okno {i} (soft-fallback, weak-T walk).");
                        log.Add($"ICP soft-fallback→IMU @ okno {i}: keep={keep:F2}/yaw={yawKeep:F2}, {rejectReason}" +
                                (weakImuT ? " (weakIMU)" : "") + ".");
                    }
                    else if (weakImuT && prevT0 >= 0.12 && !prevShort)
                    {
                        // Kątowy reject: T z CV, yaw z IMU (nie prevΔ yaw — unikaj kopiowania wander).
                        seed = SanitizeImuSeed(PointCloudIcp.RigidTransform.FromYawPitchRoll(
                            yawOk ? imuSeedRaw.Yaw : prevDelta.Yaw,
                            0, 0,
                            prevDelta.Tx,
                            options.PlanarMotionIcp ? prevDelta.Ty * 0.55 : prevDelta.Ty,
                            options.PlanarMotionIcp ? 0 : prevDelta.Tz));
                        refine = PointCloudIcp.RigidTransform.Identity;
                        log.Add($"ICP→CV @ okno {i}: {rejectReason} (weak IMU |T|, prev|T|={prevT0:F2}).");
                    }
                    else if (weakImuT && prevShort)
                    {
                        // Previous delta is already short. Copying it would freeze the shortened walk.
                        if (double.IsFinite(refine.Rmse) && refine.Rmse < 1.6)
                        {
                            log.Add($"ICP keep map T @ okno {i}: {rejectReason} (prev short |T|={prevT0:F2}, median={recentMed:F2}).");
                        }
                        else
                        {
                            refine = PointCloudIcp.RigidTransform.Identity;
                            log.Add($"ICP→IMU @ okno {i}: {rejectReason} (prev short |T|={prevT0:F2}, no map T).");
                        }
                    }
                    else if (weakImuT && double.IsFinite(refine.Rmse) && refine.Rmse < 1.6)
                    {
                        // Cold start: T z ICP, yaw stłumiony; MLS: bez pitch/roll, Tz/Ty tłumione.
                        refine = new PointCloudIcp.RigidTransform
                        {
                            Tx = refine.Tx,
                            Ty = refine.Ty * (options.PlanarMotionIcp ? 0.55 : 1.0),
                            Tz = options.PlanarMotionIcp ? refine.Tz * 0.20 : refine.Tz,
                            Yaw = refine.Yaw * 0.25,
                            Pitch = options.PlanarMotionIcp ? 0 : refine.Pitch * 0.25,
                            Roll = options.PlanarMotionIcp ? 0 : refine.Roll * 0.25,
                            Rmse = refine.Rmse, Iterations = refine.Iterations
                        };
                        refine = LioSlamPipeline.DampMotion(refine, Math.Max(profile.MotionDamping, 0.40));
                        log.Add($"ICP keep-damped @ okno {i}: {rejectReason} (weak IMU cold-start).");
                    }
                    else
                    {
                        refine = PointCloudIcp.RigidTransform.Identity;
                        log.Add($"ICP→IMU @ okno {i}: {rejectReason}.");
                    }
                }
                else
                {
                    double damp = profile.MotionDamping;
                    if (options.AdaptiveMotionDamping && recentRmse.Count >= 3)
                    {
                        double med = recentRmse.OrderBy(v => v).ElementAt(recentRmse.Count / 2);
                        if (refine.Rmse > med * 1.25 && refine.Rmse > 0.20)
                        {
                            double over = refine.Rmse / Math.Max(med, 1e-6);
                            damp = Math.Clamp(damp + 0.12 * Math.Min(over - 1.0, 2.0), 0, 0.55);
                        }
                    }
                    // Weak-T walk: yaw×0.40 used to clip a healthy map step. Log and leave the refine.
                    if (weakImuT && yawOk && imuWindowAtt is not null)
                    {
                        log.Add($"Yaw refine ×0.40 skipped @ okno {i} (weak-T walk, yaw refine kept).");
                    }
                    else if (weakImuT && yawOk)
                    {
                        refine = new PointCloudIcp.RigidTransform
                        {
                            Tx = refine.Tx,
                            Ty = refine.Ty * (options.PlanarMotionIcp ? 0.55 : 1.0),
                            Tz = options.PlanarMotionIcp ? refine.Tz * 0.25 : refine.Tz,
                            Yaw = refine.Yaw * 0.40,
                            Pitch = options.PlanarMotionIcp ? 0 : refine.Pitch * 0.40,
                            Roll = options.PlanarMotionIcp ? 0 : refine.Roll * 0.40,
                            Rmse = refine.Rmse, Iterations = refine.Iterations
                        };
                        log.Add($"Yaw refine ×0.40 @ okno {i}.");
                    }
                    else if (options.PlanarMotionIcp)
                    {
                        refine = new PointCloudIcp.RigidTransform
                        {
                            Tx = refine.Tx, Ty = refine.Ty * 0.70, Tz = refine.Tz * 0.25,
                            Yaw = refine.Yaw, Pitch = 0, Roll = 0,
                            Rmse = refine.Rmse, Iterations = refine.Iterations
                        };
                    }
                    // Damping 0.88 scales the ICP residual. On weak |T| that residual is the step.
                    if (weakImuT && imuWindowAtt is not null)
                    {
                        if (damp > 1e-9 && (i == 1 || i % 25 == 0))
                            log.Add($"Motion damp ×{1.0 - damp:F2} skipped @ okno {i} (weak-T walk).");
                    }
                    else
                    {
                        if (damp > 1e-9 && (i == 1 || i % 25 == 0))
                            log.Add($"Motion damp ×{1.0 - damp:F2} @ okno {i}.");
                        refine = LioSlamPipeline.DampMotion(refine, damp);
                    }
                    if (double.IsFinite(refine.Rmse))
                    {
                        recentRmse.Add(refine.Rmse);
                        if (recentRmse.Count > 8) recentRmse.RemoveAt(0);
                        rmseSum += refine.Rmse;
                        rmseN++;
                    }
                    else
                    {
                        // Inf bez gate'a — nie karm MeanIcpRmse ani soft-LC z fałszywą jakością.
                        refine = PointCloudIcp.RigidTransform.Identity;
                        log.Add($"ICP FAIL (RMSE non-finite) @ okno {i} — Identity.");
                    }
                }

                delta = PointCloudProcessingPipeline.ComposePublic(seed, refine);
                // A 6-DOF refine that needed a large pitch/roll correction can carry a
                // corridor slide in its translation. After attitude is stripped, keep the
                // step near the recent walking length so CV cannot copy a multi-metre jump.
                if (pitchRollStripped && weakImuT && recentStepM.Count >= 3)
                {
                    var ordered = recentStepM.OrderBy(v => v).ToList();
                    double medianStep = ordered[ordered.Count / 2];
                    double deltaT = SeedTranslationMeters(delta);
                    // Turn windows are short. Clamp only a multi-metre slide, not a normal step.
                    double slideLim = Math.Max(1.55, medianStep * 2.0);
                    if (medianStep >= 0.35 && deltaT > slideLim)
                    {
                        double scale = medianStep / deltaT;
                        delta = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                            delta.Yaw, delta.Pitch, delta.Roll,
                            delta.Tx * scale, delta.Ty * scale, delta.Tz * scale) with
                        {
                            Rmse = delta.Rmse,
                            Iterations = delta.Iterations
                        };
                        log.Add($"ICP slide clamp @ okno {i}: |T|={deltaT:F2}→{medianStep:F2} m po pitch/roll vs IMU.");
                    }
                }
                if (TryImuAttitude(imuWindowAtt, i, out double pI, out double rI)
                    && TryImuAttitude(imuWindowAtt, i - 1, out double pIm1, out double rIm1))
                {
                    delta = WithPitchRoll(
                        delta,
                        NormalizeAngle(pI - pIm1),
                        NormalizeAngle(rI - rIm1));
                }
                // Twardy limit kroku — jeden zły ICP/IMU nie wystrzeliwa trajektorii w nieskończoność.
                double yawCap = options.ImuMaxCorrectionAngleDeg > 0
                    ? options.ImuMaxCorrectionAngleDeg * Math.PI / 180.0
                    : 0.45;
                // Cap is a bound on the composed step. A trusted gyro turn can exceed 12–20°,
                // and clipping that heading left the walk going straight (XY collapsed).
                double seedYawAbs = Math.Abs(NormalizeAngle(seed.Yaw));
                if (seedYawAbs + 8.0 * Math.PI / 180.0 > yawCap)
                    yawCap = seedYawAbs + 8.0 * Math.PI / 180.0;
                if (weakImuT && yawOk)
                {
                    double refineLim = 12.0 * Math.PI / 180.0;
                    double dYaw = NormalizeAngle(delta.Yaw - seed.Yaw);
                    if (Math.Abs(dYaw) > refineLim)
                    {
                        if (imuWindowAtt is not null)
                        {
                            log.Add($"Yaw cap 12° skipped @ okno {i}: |Δyaw|={Math.Abs(dYaw) * 180.0 / Math.PI:F1}° (weak-T walk).");
                        }
                        else
                        {
                            delta = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                                NormalizeAngle(seed.Yaw + Math.Sign(dYaw) * refineLim),
                                delta.Pitch, delta.Roll,
                                delta.Tx, delta.Ty, delta.Tz) with
                            {
                                Rmse = delta.Rmse,
                                Iterations = delta.Iterations
                            };
                            log.Add($"Yaw cap 12° @ okno {i}: |Δyaw|={Math.Abs(dYaw) * 180.0 / Math.PI:F1}°.");
                        }
                    }
                }
                delta = ClampStepDelta(delta, maxTransMeters: 4.0, maxYawRad: yawCap, log, i);
                if (options.PlanarMotionIcp)
                    delta = ClampMlsGroundDelta(delta);
                // Anti-reverse: a stalled previous step used to disarm this check, and the
                // next window could flip and CV would copy the reverse.
                double holdT = healthyT >= 0.22 ? healthyT : prevT0;
                var hold = healthyT >= 0.22 ? lastHealthyDelta : prevDelta;
                if (i >= 3 && holdT >= 0.20)
                {
                    double dot = delta.Tx * hold.Tx + delta.Ty * hold.Ty + delta.Tz * hold.Tz;
                    double dt = SeedTranslationMeters(delta);
                    if (dt > 0.15 && dot < 0)
                    {
                        delta = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                            delta.Yaw, delta.Pitch, delta.Roll,
                            hold.Tx, hold.Ty, hold.Tz) with
                        {
                            Rmse = delta.Rmse,
                            Iterations = delta.Iterations
                        };
                        if (options.PlanarMotionIcp)
                            delta = ClampMlsGroundDelta(delta);
                        log.Add($"Anti-reverse hold @ okno {i}: map step reversed, keep last forward |T|={holdT:F2} m.");
                    }
                }
                prevDelta = delta;
                double acceptedStep = SeedTranslationMeters(delta);
                double healthyCap = recentMed >= 0.22 ? Math.Max(1.15, recentMed * 1.85) : 1.6;
                if (acceptedStep >= 0.22 && acceptedStep <= healthyCap)
                {
                    double href = SeedTranslationMeters(lastHealthyDelta);
                    if (href < 0.22
                        || delta.Tx * lastHealthyDelta.Tx + delta.Ty * lastHealthyDelta.Ty + delta.Tz * lastHealthyDelta.Tz >= 0)
                        lastHealthyDelta = delta;
                }
                // Include the short half of a densify pair (~0.2 m) so the median stays
                // near one window, not the longer half. Skip in-place turn steps.
                if (acceptedStep >= 0.12 && acceptedStep < 3.5)
                {
                    recentStepM.Add(acceptedStep);
                    if (recentStepM.Count > 8) recentStepM.RemoveAt(0);
                }
                }
            }

            if (!appliedWorldPose)
                abs = PointCloudProcessingPipeline.ComposePublic(abs, delta);
            // After a successful map match keep the ICP attitude. IMU pitch/roll stay
            // the prediction, not a lock that overwrites the aligned pose.
            if (!appliedWorldPose && TryImuAttitude(imuWindowAtt, i, out double pAbs, out double rAbs))
                abs = WithPitchRoll(abs, pAbs, rAbs);
            if (options.PlanarMotionIcp)
            {
                abs = new PointCloudIcp.RigidTransform
                {
                    Tx = abs.Tx, Ty = abs.Ty,
                    Tz = poseList.Count > 0
                        ? poseList[0].Tz + Math.Clamp(abs.Tz - poseList[0].Tz, -2.5, 2.5)
                        : abs.Tz,
                    Yaw = abs.Yaw, Pitch = 0, Roll = 0,
                    Rmse = abs.Rmse, Iterations = abs.Iterations
                };
            }
            poseList.Add(abs);
            double poseTime = CloudMidTimeSeconds(chunk, fallback: i);
            if (trajectory.Count > 0 && poseTime <= trajectory[^1].Time)
            {
                // Synthetic frames restart the stamp at 0. A real lidar clock already
                // increases across files; only then keep the raw stamp.
                double span = 1e-3;
                if (TryTimeSpan(chunk, out _, out double chunkSpan) && chunkSpan > 1e-6)
                    span = chunkSpan;
                poseTime = trajectory[^1].Time + span;
            }
            trajectory.Add(abs.ToPose(
                poseTime,
                $"cs_{i}_{PipelineMethodCatalog.FindLio(options.Lio).ShortLabel}"));

            if (profile.ScanToMap || localMap is null)
                localMap = PointCloudProcessingPipeline.MergeLocalMapPublic(localMap, chunk, abs, profile.LocalMapMaxPoints, profile.LocalMapVoxel);
            prev = chunk;
            // Loop close stays after odometry (SLAM). Online LC here used to pull the
            // walk before the map trajectory was finished.
        }

        if (imuFallback > 0)
            msg($"ICP→IMU fallback: {imuFallback}/{Math.Max(1, windows.Count - 1)} okien.");

        if (options.PlanarMotionIcp)
            FlattenMlsAltitude(poseList, trajectory, log);

        // Pre-SLAM: tylko log/refLen scale (w<0.5 → bez rigid). Cross-track morph OFF — psuje cloud.
        if (!string.IsNullOrWhiteSpace(sessionFolder))
            TrySoftAlignLateralToHdMapping(sessionFolder, poseList, trajectory, log, msg, pullWeight: 0.35, tag: "pre-SLAM");

        double slamRem = JobEtaManual.Assemble.RemainingAfterOdom(windows.Count, options.Slam);
        PointCloudProgress.Report(progress,
            $"SLAM: {PipelineMethodCatalog.FindSlam(options.Slam).ShortLabel}…",
            0.70, "slam", slamRem);

        LioSlamPipeline.ApplySlamPublic(
            options.Slam, windows, poseList, trajectory, log, progress, ct, options.GpsTrack,
            options.ClosedLoop);

        // Ręczne A↔B (T_AB) — hard edge / soft seed; po SLAM, przed polish (polish nie zdejmie pin B).
        if (options.ManualPairConstraints is { Count: > 0 } pairs && frameToWindow is not null)
        {
            int n = ManualPairAligner.ApplyConstraints(
                pairs, frameToWindow, poseList, trajectory, log);
            if (n > 0)
                msg($"Manual pair: zastosowano {n}/{pairs.Count} więzów A↔B.");
        }

        // ★ CharacteristicPoint: polish poz względem mapy lokalnej, potem ponowne domknięcie
        // (polish może lekko otworzyć lukę first↔last).
        bool polish = options.NeighborPosePolish
                      || options.ClosedLoop == ClosedLoopPolicy.CharacteristicPoint;
        bool starLoop = options.ClosedLoop == ClosedLoopPolicy.CharacteristicPoint;
        bool realReturn = LioSlamPipeline.LooksLikeRealReturn(poseList, out double retGap, out double retLen);
        if (polish && starLoop && !realReturn)
        {
            log.Add(
                $"Neighbor polish skip: not a real return (gap={retGap:F2} m, L={retLen:F1} m) or path LooksFolded.");
            polish = false;
        }
        if (polish && windows.Count >= 3)
        {
            PolishNeighborPoses(windows, poseList, trajectory, options, log, ct);
            // Polish ICP potrafi znowu napompować Z — uziemij przed re-close.
            if (options.PlanarMotionIcp)
                FlattenMlsAltitude(poseList, trajectory, log);
            // Po polish: ponów hard edges A/B (polish może lekko ruszyć B).
            if (options.ManualPairConstraints is { Count: > 0 } pairs2 && frameToWindow is not null)
                ManualPairAligner.ApplyConstraints(pairs2, frameToWindow, poseList, trajectory, log);
            if (options.ClosedLoop != ClosedLoopPolicy.Off)
                LioSlamPipeline.ApplyClosedLoopPublic(
                    windows, poseList, trajectory, log, options.ClosedLoop, "PostPolish");
        }

        // Final: rigid Umeyama + uniform scale (cloud-safe). Cross-track morph OFF.
        if (!string.IsNullOrWhiteSpace(sessionFolder))
            TrySoftAlignLateralToHdMapping(sessionFolder, poseList, trajectory, log, msg, pullWeight: 0.70, tag: "final");

        if (options.ClosedLoop != ClosedLoopPolicy.Off && windows.Count >= 8)
        {
            if (options.PlanarMotionIcp)
                FlattenMlsAltitude(poseList, trajectory, log);
            LioSlamPipeline.ApplyClosedLoopPublic(
                windows, poseList, trajectory, log, options.ClosedLoop, "PostAlign");
        }

        SnapPosesToImuAttitude(poseList, trajectory, imuWindowAtt, log);

        for (int i = 0; i < poseList.Count; i++)
            trajectory[i] = poseList[i].ToPose(trajectory[i].Time, trajectory[i].Label);

        double avgRmse = rmseN > 0 ? rmseSum / rmseN : 0;
        double flGap = LioSlamPipeline.FirstLastGapMeters(poseList);
        double pathLen = TrajectoryLength(trajectory);
        double xyExt = LioSlamPipeline.PathExtentXyMeters(poseList);
        string extentLine = LioSlamPipeline.LooksFolded(poseList, out _, out _)
            ? $"Anti-fold WARN: trajektoria zwinięta — XY≈{xyExt:F1} m / L≈{pathLen:F1} m (szukaj IMU scale/yaw)."
            : $"Trajektoria extent XY≈{xyExt:F1} m / L≈{pathLen:F1} m (ratio={(pathLen > 1e-6 ? xyExt / pathLen : 0):F2}).";
        msg(extentLine);
        if (options.ClosedLoop != ClosedLoopPolicy.Off)
            msg($"Closed-loop first↔last |Δ|≈{flGap:F3} m (ICP̄ odom={avgRmse:F3} m — metryka odometrii, nie luki pętli).");
        return new OdometryRun
        {
            Poses = poseList,
            Trajectory = trajectory,
            Length = pathLen,
            MeanIcpRmse = avgRmse
        };
    }

    /// <summary>B5: doprecyzowanie poz względem narastającej mapy lokalnej (world-frame ICP).</summary>
    private static void PolishNeighborPoses(
        List<PointCloudBuffer> windows,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        AssembleOptions options,
        List<string> log,
        CancellationToken ct)
    {
        int applied = 0;
        PointCloudBuffer? map = null;
        for (int i = 0; i < windows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i == 0)
            {
                map = PointCloudProcessingPipeline.MergeLocalMapPublic(
                    null, windows[0], poses[0], 60_000, 0.35);
                continue;
            }

            var moved = PointCloudProcessingPipeline.TransformCopyPublic(windows[i], poses[i]);
            var corr = PointCloudIcp.Align(
                moved, map!,
                maxIterations: 14,
                voxelSize: 0.28,
                pointToPlane: true,
                maxSamples: 4000,
                multiScale: true,
                trimmed: true,
                huber: true,
                normalConsistency: options.NormalConsistencyIcp);
            // Fine catch-up (same idea as TLS E3).
            if (corr.Rmse < 0.55)
            {
                // Scan and map are in the world frame. The ICP correction is a left multiplier.
                var mid = PointCloudProcessingPipeline.ComposePublic(corr, poses[i]);
                var moved2 = PointCloudProcessingPipeline.TransformCopyPublic(windows[i], mid);
                var fine = PointCloudIcp.Align(
                    moved2, map!,
                    maxIterations: 10,
                    voxelSize: 0.16,
                    pointToPlane: true,
                    maxSamples: 4500,
                    multiScale: false,
                    trimmed: true,
                    huber: true,
                    normalConsistency: options.NormalConsistencyIcp);
                if (fine.Rmse <= corr.Rmse * 1.08)
                    corr = PointCloudProcessingPipeline.ComposePublic(corr, fine);
            }
            double jump = Math.Abs(corr.Tx) + Math.Abs(corr.Ty) + Math.Abs(corr.Tz)
                          + 2.5 * (Math.Abs(corr.Yaw) + Math.Abs(corr.Pitch) + Math.Abs(corr.Roll));
            // Soft-accept modest corrections; scale by confidence from RMSE.
            if (corr.Rmse <= 0.55 && jump <= 1.10)
            {
                double alpha = Math.Clamp(0.85 - 0.7 * corr.Rmse, 0.30, 0.75);
                var soft = new PointCloudIcp.RigidTransform
                {
                    Tx = corr.Tx * alpha, Ty = corr.Ty * alpha, Tz = corr.Tz * alpha,
                    Yaw = corr.Yaw * alpha, Pitch = corr.Pitch * alpha, Roll = corr.Roll * alpha,
                    Rmse = corr.Rmse, Iterations = corr.Iterations
                };
                poses[i] = PointCloudProcessingPipeline.ComposePublic(soft, poses[i]);
                trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_np");
                applied++;
            }

            map = PointCloudProcessingPipeline.MergeLocalMapPublic(
                map, windows[i], poses[i], 60_000, 0.35);
        }
        if (applied > 0)
            log.Add($"Neighbor/map pose polish: applied={applied}/{windows.Count - 1}");
    }

    /// <summary>Hillclimb B2: każde okno → 2 podokna czasowe; seed IMU dzielony na pół. Primary id dziedziczony.</summary>
    private static (List<PointCloudBuffer> Windows, List<PointCloudIcp.RigidTransform> Seeds, List<int> SourceFrames, List<int> Primary)
        SplitWindowsForDenserOdometry(
            List<PointCloudBuffer> windows,
            List<PointCloudIcp.RigidTransform> seeds,
            List<int> sourceFrames,
            List<int> primaryIds,
            List<string> log)
    {
        var outW = new List<PointCloudBuffer>(windows.Count * 2);
        var outS = new List<PointCloudIcp.RigidTransform>(windows.Count * 2);
        var outF = new List<int>(windows.Count * 2);
        var outP = new List<int>(windows.Count * 2);
        for (int i = 0; i < windows.Count; i++)
        {
            int frame = i < sourceFrames.Count ? sourceFrames[i] : i;
            int primary = i < primaryIds.Count ? primaryIds[i] : i;
            var (a, b) = LioSlamPipeline.SplitChunkInHalfPublic(windows[i]);
            if (a.Count < 80 || b.Count < 80)
            {
                outW.Add(windows[i]);
                outS.Add(seeds[i]);
                outF.Add(frame);
                outP.Add(primary);
                continue;
            }
            var s = seeds[i];
            var half = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                s.Yaw * 0.5, s.Pitch * 0.5, s.Roll * 0.5,
                s.Tx * 0.5, s.Ty * 0.5, s.Tz * 0.5);
            outW.Add(a); outS.Add(half); outF.Add(frame); outP.Add(primary);
            outW.Add(b); outS.Add(half); outF.Add(frame); outP.Add(primary);
        }
        log.Add($"Denser odometry: {windows.Count} → {outW.Count} okien (split ½; primary zachowane).");
        return (outW, outS, outF, outP);
    }

    /// <summary>
    /// GEO-241: czy Składaj idzie ścieżką RAW×MRP (0.8.46) zamiast wybranego LIO/SLAM.
    /// Default options → true gdy jest MRP (≥8 poz) + raw lidar.
    /// </summary>
    public static bool ShouldRemeshRawOntoMrp(AssembleOptions options, int rawLidarCount, int mrpPoseCount) =>
        options.PreferRawMrpRemesh
        && !options.AssembleFromHdMappingPoses
        && rawLidarCount > 0
        && mrpPoseCount >= 8;

    /// <summary>
    /// Remesh raw <c>lidar*.laz</c> onto HDM <c>session_poses.mrp</c> (exact R|t) with
    /// continuous-time deskew. Product traj = MRP; cloud from raw lidar — NOT scan_lio compose.
    /// </summary>
    private static AssembleResult AssembleRawLidarOntoMrp(
        string folder,
        IReadOnlyList<string> lidarFiles,
        string mrpPath,
        IReadOnlyList<(string File, PointCloudIcp.RigidTransform T)> mrpPoses,
        AssembleOptions options,
        IProgress<PointCloudJobProgress>? progress,
        Action<string> msg,
        CancellationToken ct)
    {
        var log = new List<string>();
        void Note(string m)
        {
            log.Add(m);
            msg(m);
        }

        int take = options.MaxFrames <= 0
            ? lidarFiles.Count
            : Math.Min(options.MaxFrames, lidarFiles.Count);
        if (take < lidarFiles.Count)
        {
            Note($"UWAGA: MaxFrames={options.MaxFrames} ucina remesh ({take}/{lidarFiles.Count}).");
        }

        // Remesh fidelity (0.8.62): denser fill + FULL-FILE stride (not first-N truncate).
        // Building overlay vs HDM is a hard bar on new assembles (exact MRP mid stack).
        const int remeshMaxPtsCap = 250_000;
        int everyNthBase = Math.Max(1, options.EveryNthPoint);
        int maxPts = options.MaxPointsPerFrame;
        bool cappedDensity = string.Equals(
            Environment.GetEnvironmentVariable("GEOAPP_REMESH_FULL_DENSITY"), "0", StringComparison.Ordinal);
        if (!cappedDensity)
        {
            everyNthBase = 1;
            maxPts = 0;
            Note("RAW×MRP full density: stride 1, bez limitu punktów na plik.");
        }
        else if (everyNthBase > 1 || maxPts is <= 0 or < remeshMaxPtsCap)
        {
            int everyIn = everyNthBase;
            int maxIn = maxPts;
            everyNthBase = 1;
            maxPts = remeshMaxPtsCap;
            Note(
                $"RAW×MRP fidelity: EveryNth {everyIn}→stride(file), MaxPts " +
                $"{(maxIn <= 0 ? "∞" : maxIn.ToString("N0"))}→{maxPts:N0} " +
                "(full-file time coverage + denser fill; bez compose scan_lio).");
        }

        double etaHint = JobEtaManual.Assemble.EstimateTotalSeconds(take, mrpPoses.Count, options.Slam);
        PointCloudProgress.Report(progress,
            $"RAW×MRP remesh: {take} lidar → {mrpPoses.Count} poz MRP…", 0.02, "assemble", etaHint);
        Note(
            $"RAW×MRP remesh: lidar={take}, MRP={Path.GetFileName(mrpPath)} n={mrpPoses.Count} " +
            $"(stride+maxPts={maxPts}) — " +
            "1:1 MRP dense-CT locked via scan_lio A/B + radial-collapse + spray-after; " +
            "bez Hybrid LIO; bez scan_lio×MRP compose.");
        Note("Kolejność: najpierw prostowanie skanu (deskew), potem graf. Pętla nie zastępuje deskew.");
        Note("Filtr ostrości remeshu: XY 0,3–70 m; filtr intensywności wyłączony na tej ścieżce (krawędź syntetyczna zostaje).");
        Note("Stemple: jednostki i epoka bez zmian do pomiaru 0193 — ten przebieg nie jest PASS 0193.");

        // 0.8.70: keep full IMU samples for HDM intermediate traj (|Δt|≤0.01s assign).
        var imuByIndex = LoadImuIndex(folder, out _);
        var frames = new PointCloudBuffer[take];
        var imuPerFrame = new List<ImuSample>?[take];
        var imuDeltas = new PointCloudIcp.RigidTransform[take];
        long peekedPoints = 0;
        for (int i = 0; i < take; i++)
        {
            try { peekedPoints += Math.Max(0, PointCloudLazIo.PeekPointCount(lidarFiles[i])); }
            catch { /* peek optional */ }
        }
        bool spillFrames = CloudRamBudget.AssembleExceedsRam(peekedPoints);
        CloudLazSpill? spill = null;
        if (spillFrames)
        {
            spill = CloudLazSpill.Create("assemble");
            CloudLazSpill.Current = spill;
            Note("RAW×MRP RAM: " + CloudRamBudget.Describe(peekedPoints, assemble: true) +
                 " — przed wczytaniem zapisuję tymczasowe LAZ i składam z nich.");
        }

        var loadOpts = ComputeResourceBudget.ParallelOptions(ct);
        loadOpts.MaxDegreeOfParallelism = spillFrames
            ? 1
            : Math.Max(1, Math.Min(loadOpts.MaxDegreeOfParallelism, 8));
        int loadedCount = 0;
        AssembleResult? assembled = null;
        try
        {
        Parallel.For(0, take, loadOpts, i =>
        {
            ct.ThrowIfCancellationRequested();
            // Stride across whole LAZ so GPS time spans the full scan (0.8.61 first-N → arcs).
            int stride = everyNthBase;
            try
            {
                long nEst = PointCloudLazIo.PeekPointCount(lidarFiles[i]);
                if (nEst > maxPts && maxPts > 0)
                    stride = Math.Max(stride, (int)((nEst + maxPts - 1) / maxPts));
            }
            catch { /* peek optional — fall back to everyNthBase */ }

            var cloud = PointCloudLazIo.LoadSync(
                lidarFiles[i],
                everyNth: stride,
                maxPoints: maxPts,
                ct: ct);
            cloud = FilterRangeXyFromSensor(cloud, options.MinRangeMeters, options.MaxRangeMeters);
            // Sharpness remesh: keep the same XY range as HDM; do not drop weak edge returns by intensity.
            cloud.ScannerKind = ScannerKind.Mls;
            DropRemeshPointsWithoutGpsTime(cloud);
            NormalizeLidarStampTime(cloud, frameIndexHint: i, inventFromIndex: false);
            if (spill is not null)
            {
                spill.SaveFrame(i, cloud);
                frames[i] = new PointCloudBuffer { Name = cloud.Name, ScannerKind = ScannerKind.Mls };
            }
            else
            {
                frames[i] = cloud;
            }
            int frameIdx = ExtractIndex(lidarFiles[i]);
            if (frameIdx >= 0 && imuByIndex.TryGetValue(frameIdx, out var imuRows))
            {
                imuPerFrame[i] = imuRows;
                imuDeltas[i] = EstimateImuDelta(imuRows);
            }
            else
            {
                imuPerFrame[i] = null;
                imuDeltas[i] = PointCloudIcp.RigidTransform.Identity;
            }
            int done = Interlocked.Increment(ref loadedCount);
            if (done == 1 || done % 20 == 0 || done == take)
            {
                double loadFrac = 0.02 + 0.40 * done / Math.Max(1, take);
                PointCloudProgress.Report(progress,
                    $"RAW×MRP load {done}/{take}…", loadFrac, "assemble",
                    etaHint * (1.0 - loadFrac));
            }
        });

        // 0.8.65: lock deskew polarity from real A/B vs HDM scan_lio — no blind ×motion.
        double[]? poseTimes;
        if (spillFrames
            && TryLoadMrpPoseTimesFromTrajectoryLio(mrpPath, mrpPoses.Count, out var spilledTimes))
        {
            poseTimes = spilledTimes;
            LastMrpPoseTimeSource = "csv";
        }
        else
        {
            if (spillFrames)
                ReloadSpilledFrames(frames);
            poseTimes = ResolveMrpPoseTimesSeconds(mrpPath, frames, mrpPoses.Count);
        }
        Note(DescribeMrpPoseTimeSource(LastMrpPoseTimeSource));
        DenseLocalTrajectory?[]? denseLocal = null;
        DeskewLock deskewLock;
        if (TryLoadDenseLocalTrajectories(mrpPath, mrpPoses.Count, out var loadedDense))
        {
            denseLocal = loadedDense;
            deskewLock = DeskewLock.HdmSafeDefault with { Source = "trajectory_lio-dense" };
            Note($"RAW×MRP deskew: trajectory_lio dense p' = T(t)·p, windows={loadedDense.Count(t => t is not null)}/{loadedDense.Length}");
        }
        else
        {
            if (spillFrames)
                ReloadSpilledFrames(frames);
            deskewLock = LockDeskewFromScanLioSession(
                folder, frames, mrpPoses, Note, ct, imuPerFrame, poseTimes);
            Note($"RAW×MRP deskew lock: {deskewLock.Describe()}");
            if (spillFrames)
                DropFramePoints(frames);
        }

        var mrpOnly = new PointCloudIcp.RigidTransform[mrpPoses.Count];
        for (int i = 0; i < mrpPoses.Count; i++)
            mrpOnly[i] = mrpPoses[i].T;

        var result = RemeshRawFramesOntoMrpPoses(
            frames, mrpOnly, options, log, Note, ct,
            Path.GetFileName(folder.TrimEnd('\\', '/')) + "_raw_mrp",
            imuDeltas, deskewLock, imuPerFrame, poseTimes, denseLocal);
        TryCompareToHdMapping(folder, result.Trajectory.ToList(), out double? refLen, out double? poseRmse, log);
        PointCloudProgress.Report(progress, result.Summary, 1, "assemble", 0);

        assembled = new AssembleResult
        {
            Cloud = result.Cloud,
            Trajectory = result.Trajectory,
            Summary = result.Summary +
                      (refLen is double rl ? $", HDMapping L≈{rl:F1} m" : "") +
                      (poseRmse is double pr ? $", ΔL-step RMSE≈{pr:F3} m" : ""),
            Log = log,
            TrajectoryLengthMeters = result.TrajectoryLengthMeters,
            ReferenceLengthMeters = refLen ?? result.ReferenceLengthMeters,
            PoseRmseVsReferenceMeters = poseRmse,
            FramesUsed = take,
            MeanIcpRmse = 0,
            FirstLastGapMeters = result.FirstLastGapMeters
        };
        }
        finally
        {
            spill?.Dispose();
        }

        return assembled!;
    }

    /// <summary>
    /// In-memory remesh: raw frame clouds → MRP poses (CT deskew). Smoke / diagnostics.
    /// </summary>
    public static AssembleResult RemeshRawFramesOntoMrpPosesPublic(
        IReadOnlyList<PointCloudBuffer> frames,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        AssembleOptions? options = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        IReadOnlyList<double>? mrpPoseTimesSeconds = null)
    {
        options ??= new AssembleOptions();
        var log = new List<string>();
        void Msg(string m) { log.Add(m); progress?.Report(m); }
        var r = RemeshRawFramesOntoMrpPoses(
            frames, mrpPoses, options, log, Msg, ct, "frames_raw_mrp",
            imuDeltas: null, deskewLock: DeskewLock.HdmSafeDefault,
            imuPerFrame: null, mrpPoseTimesSeconds: mrpPoseTimesSeconds);
        return new AssembleResult
        {
            Cloud = r.Cloud,
            Trajectory = r.Trajectory,
            Summary = r.Summary,
            Log = log,
            TrajectoryLengthMeters = r.TrajectoryLengthMeters,
            ReferenceLengthMeters = r.ReferenceLengthMeters,
            FramesUsed = frames.Count,
            MeanIcpRmse = 0,
            FirstLastGapMeters = r.FirstLastGapMeters
        };
    }

    /// <summary>Map primary chunk index → MRP pose index (arc-fraction / linear). Public for smoke.</summary>
    public static int MapPrimaryIndexToMrp(int primaryIdx, int primaryCount, int mrpCount)
    {
        if (mrpCount <= 1) return 0;
        if (primaryCount <= 1) return 0;
        primaryIdx = Math.Clamp(primaryIdx, 0, primaryCount - 1);
        return (int)Math.Round(primaryIdx * (double)(mrpCount - 1) / (primaryCount - 1));
    }

    /// <summary>
    /// Cut remesh primaries by lidar point time so window <c>i</c> covers
    /// <c>[t_MRP[i], t_MRP[i+1])</c> (last window to the session end). Public for CI.
    /// </summary>
    public static List<(PointCloudBuffer Cloud, int MrpIndex, int SourceFrame)> CutRemeshPrimariesByMrpPoseTimePublic(
        IReadOnlyList<PointCloudBuffer> frames,
        IReadOnlyList<double> mrpPoseTimesSeconds)
    {
        int nMrp = mrpPoseTimesSeconds?.Count ?? 0;
        if (!TryCutPrimariesByMrpPoseTime(
                frames, mrpPoseTimesSeconds, nMrp, CancellationToken.None,
                out var windows, out var src, out var mrp, out _))
            return new();
        var list = new List<(PointCloudBuffer, int, int)>(windows.Count);
        for (int i = 0; i < windows.Count; i++)
            list.Add((windows[i], mrp[i], src[i]));
        return list;
    }

    /// <summary>Read HDM <c>trajectory_lio_N.csv</c> first-pose times next to the MRP (seconds).</summary>
    public static bool TryLoadMrpPoseTimesFromTrajectoryLioPublic(
        string mrpPath, int expectedCount, out double[] timesSeconds)
        => TryLoadMrpPoseTimesFromTrajectoryLio(mrpPath, expectedCount, out timesSeconds);

    /// <summary>
    /// Resolve MRP pose times: explicit list, else trajectory_lio CSV, else uniform over lidar span.
    /// Does not change lidar/IMU stamp units or epoch.
    /// </summary>
    private static double[]? ResolveMrpPoseTimesSeconds(
        string? mrpPath,
        IReadOnlyList<PointCloudBuffer> frames,
        int nMrp,
        IReadOnlyList<double>? provided = null)
    {
        LastMrpPoseTimeSource = "";
        if (nMrp < 2) return null;
        if (IsUsablePoseTimeList(provided, nMrp) && PoseTimesOverlapLidar(provided!, frames))
        {
            LastMrpPoseTimeSource = "provided";
            return provided as double[] ?? provided!.ToArray();
        }

        if (!string.IsNullOrWhiteSpace(mrpPath)
            && TryLoadMrpPoseTimesFromTrajectoryLio(mrpPath, nMrp, out var fromTraj)
            && PoseTimesOverlapLidar(fromTraj, frames))
        {
            LastMrpPoseTimeSource = "csv";
            return fromTraj;
        }

        var uniform = InferUniformMrpPoseTimes(frames, nMrp);
        if (uniform is not null)
            LastMrpPoseTimeSource = "uniform";
        return uniform;
    }

    /// <summary>Last pose-time source: <c>csv</c>, <c>uniform</c>, or <c>provided</c>.</summary>
    public static string LastMrpPoseTimeSource { get; private set; } = "";

    /// <summary>CI: resolve MRP pose times and report csv vs uniform vs provided.</summary>
    public static double[]? ResolveMrpPoseTimesPublic(
        string? mrpPath,
        IReadOnlyList<PointCloudBuffer> frames,
        int nMrp,
        IReadOnlyList<double>? provided,
        out string source)
    {
        var times = ResolveMrpPoseTimesSeconds(mrpPath, frames, nMrp, provided);
        source = LastMrpPoseTimeSource;
        return times;
    }

    public static string DescribeMrpPoseTimeSource(string source) => source switch
    {
        "csv" => "RAW×MRP czasy póz = z CSV (trajectory_lio).",
        "uniform" => "RAW×MRP czasy póz = równe (brak trajectory_lio albo czasy nie nachodzą na lidar).",
        "provided" => "RAW×MRP czasy póz = z listy.",
        _ => "RAW×MRP czasy póz = brak."
    };

    private static bool IsUsablePoseTimeList(IReadOnlyList<double>? times, int nMrp)
    {
        if (times is null || times.Count != nMrp) return false;
        for (int i = 0; i < times.Count; i++)
        {
            if (!double.IsFinite(times[i])) return false;
            if (i > 0 && !(times[i] > times[i - 1])) return false;
        }
        return true;
    }

    private static bool PoseTimesOverlapLidar(
        IReadOnlyList<double> poseTimes, IReadOnlyList<PointCloudBuffer> frames)
    {
        if (!TrySessionLidarTimeSpan(frames, out double tMin, out double tMax))
            return false;
        double p0 = poseTimes[0];
        double p1 = poseTimes[^1];
        const double slack = 1.0;
        return p1 >= tMin - slack && p0 <= tMax + slack;
    }

    private static double[]? InferUniformMrpPoseTimes(IReadOnlyList<PointCloudBuffer> frames, int nMrp)
    {
        if (nMrp < 2 || !TrySessionLidarTimeSpan(frames, out double tMin, out double tMax))
            return null;
        double span = tMax - tMin;
        if (span < 1e-4) return null;
        var times = new double[nMrp];
        for (int i = 0; i < nMrp; i++)
            times[i] = tMin + span * i / (nMrp - 1);
        return times;
    }

    private static bool TrySessionLidarTimeSpan(
        IReadOnlyList<PointCloudBuffer> frames, out double tMin, out double tMax)
    {
        tMin = double.PositiveInfinity;
        tMax = double.NegativeInfinity;
        bool any = false;
        for (int f = 0; f < frames.Count; f++)
        {
            var cloud = CloudLazSpill.Current is not null ? EnsureRemeshFrame(frames, f) : frames[f];
            if (cloud is null || !cloud.HasTime || cloud.Time is null || cloud.Count < 1)
            {
                if (CloudLazSpill.Current is not null)
                    DropOneFrame(frames, f);
                continue;
            }
            for (int i = 0; i < cloud.Count; i++)
            {
                double t = cloud.Time[i];
                if (!double.IsFinite(t)) continue;
                if (t < tMin) tMin = t;
                if (t > tMax) tMax = t;
                any = true;
            }
            if (CloudLazSpill.Current is not null)
                DropOneFrame(frames, f);
        }
        return any && tMax > tMin;
    }

    private static bool TryLoadMrpPoseTimesFromTrajectoryLio(
        string mrpPath, int expectedCount, out double[] timesSeconds)
    {
        timesSeconds = Array.Empty<double>();
        if (string.IsNullOrWhiteSpace(mrpPath) || expectedCount < 2) return false;
        string? dir = Path.GetDirectoryName(mrpPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
        var times = new double[expectedCount];
        for (int i = 0; i < expectedCount; i++)
        {
            string csv = Path.Combine(dir, $"trajectory_lio_{i}.csv");
            if (!File.Exists(csv)) return false;
            if (!TryReadFirstTrajectoryTimestampSeconds(csv, out times[i]))
                return false;
            if (i > 0 && !(times[i] > times[i - 1]))
                return false;
        }
        timesSeconds = times;
        return true;
    }

    private sealed class DenseLocalTrajectory
    {
        public required double[] Times { get; init; }
        public required PointCloudIcp.RigidTransform[] Poses { get; init; }
    }

    /// <summary>
    /// HDM <c>trajectory_lio_N.csv</c> is the local motion of window N, starting at identity.
    /// scan_lio is the raw window undistorted by <c>p' = T(t) · p</c> into that start frame.
    /// </summary>
    private static bool TryLoadDenseLocalTrajectories(
        string mrpPath, int expectedCount, out DenseLocalTrajectory?[] trajectories)
    {
        trajectories = Array.Empty<DenseLocalTrajectory?>();
        if (string.IsNullOrWhiteSpace(mrpPath) || expectedCount < 2) return false;
        string? dir = Path.GetDirectoryName(mrpPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
        var loaded = new DenseLocalTrajectory?[expectedCount];
        int ok = 0;
        for (int i = 0; i < expectedCount; i++)
        {
            string csv = Path.Combine(dir, $"trajectory_lio_{i}.csv");
            if (!File.Exists(csv)) continue;
            if (!TryReadDenseLocalTrajectory(csv, out var traj)) continue;
            loaded[i] = traj;
            ok++;
        }
        if (ok < expectedCount) return false;
        trajectories = loaded;
        return true;
    }

    private static bool TryReadDenseLocalTrajectory(string csvPath, out DenseLocalTrajectory traj)
    {
        traj = null!;
        var times = new List<double>();
        var poses = new List<PointCloudIcp.RigidTransform>();
        foreach (var line in File.ReadLines(csvPath))
        {
            string trim = line.Trim();
            if (trim.Length == 0) continue;
            if (trim.StartsWith("timestamp", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = trim.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 13) continue;
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double rawT))
                continue;
            double[] row = new double[12];
            bool parsed = true;
            for (int k = 0; k < 12; k++)
            {
                if (!double.TryParse(parts[k + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out row[k]))
                {
                    parsed = false;
                    break;
                }
            }
            if (!parsed) continue;
            times.Add(rawT * 1e-9);
            poses.Add(PointCloudIcp.RigidTransform.FromMatrixRows(
                [row[0], row[1], row[2], row[3]],
                [row[4], row[5], row[6], row[7]],
                [row[8], row[9], row[10], row[11]]));
        }
        if (times.Count < 2) return false;
        traj = new DenseLocalTrajectory { Times = times.ToArray(), Poses = poses.ToArray() };
        return true;
    }

    private static bool TryDeskewWithDenseLocalTrajectory(PointCloudBuffer cloud, DenseLocalTrajectory traj)
    {
        if (cloud.Count < 1 || !cloud.HasTime || cloud.Time is null || traj.Times.Length < 2)
            return false;
        for (int i = 0; i < cloud.Count; i++)
        {
            var pose = NearestDensePose(traj, cloud.Time[i]);
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            pose.Apply(x, y, z, out double ox, out double oy, out double oz);
            cloud.X[i] = (float)(ox - cloud.OriginX);
            cloud.Y[i] = (float)(oy - cloud.OriginY);
            cloud.Z[i] = (float)(oz - cloud.OriginZ);
        }
        return true;
    }

    private static PointCloudIcp.RigidTransform NearestDensePose(DenseLocalTrajectory traj, double t)
    {
        var times = traj.Times;
        int lo = 0, hi = times.Length - 1;
        if (t <= times[0]) return traj.Poses[0];
        if (t >= times[hi]) return traj.Poses[hi];
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (times[mid] <= t) lo = mid;
            else hi = mid;
        }
        return Math.Abs(times[lo] - t) <= Math.Abs(times[hi] - t) ? traj.Poses[lo] : traj.Poses[hi];
    }

    private static bool TryReadFirstTrajectoryTimestampSeconds(string csvPath, out double tSec)
    {
        tSec = 0;
        foreach (var line in File.ReadLines(csvPath))
        {
            string trim = line.Trim();
            if (trim.Length == 0) continue;
            if (trim.StartsWith("timestamp", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = trim.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double raw))
                continue;
            // HDM trajectory_lio stores LiDAR-clock nanoseconds (wiki), including boot |t|<10 s.
            tSec = raw * 1e-9;
            return true;
        }
        return false;
    }

    private static bool TryCutPrimariesByMrpPoseTime(
        IReadOnlyList<PointCloudBuffer> frames,
        IReadOnlyList<double>? poseTimes,
        int nMrp,
        CancellationToken ct,
        out List<PointCloudBuffer> windows,
        out List<int> sourceFrames,
        out List<int> mrpIndex,
        out List<List<int>> contributingFrames)
    {
        windows = new List<PointCloudBuffer>();
        sourceFrames = new List<int>();
        mrpIndex = new List<int>();
        contributingFrames = new List<List<int>>();
        if (nMrp < 2 || !IsUsablePoseTimeList(poseTimes, nMrp))
            return false;
        if (!TrySessionLidarTimeSpan(frames, out _, out _))
            return false;

        var buckets = new List<(PointCloudBuffer Cloud, int[] SrcCount, List<int> Frames)>(nMrp);
        for (int i = 0; i < nMrp; i++)
        {
            buckets.Add((
                new PointCloudBuffer { Name = $"mrp_t{i}", ScannerKind = ScannerKind.Mls },
                new int[Math.Max(1, frames.Count)],
                new List<int>()));
        }

        for (int f = 0; f < frames.Count; f++)
        {
            ct.ThrowIfCancellationRequested();
            var fr = EnsureRemeshFrame(frames, f);
            if (fr is null || fr.Count == 0 || !fr.HasTime || fr.Time is null) continue;
            // LoadSync stores Origin at the first kept return, which is not the sensor.
            // Copy sensor-frame coordinates (Origin+local). Local-only copies inherit the
            // first file's origin and shift every later window.
            for (int p = 0; p < fr.Count; p++)
            {
                double t = fr.Time[p];
                int node = PoseNodeIndexForTime(t, poseTimes!);
                var bucket = buckets[node];
                bucket.Cloud.AddWorldPoint(
                    fr.OriginX + fr.X[p], fr.OriginY + fr.Y[p], fr.OriginZ + fr.Z[p],
                    fr.HasIntensity ? fr.Intensity[p] : 0f,
                    fr.R[p], fr.G[p], fr.B[p],
                    t);
                if (f < bucket.SrcCount.Length)
                    bucket.SrcCount[f]++;
                if (!bucket.Frames.Contains(f))
                    bucket.Frames.Add(f);
            }
            if (CloudLazSpill.Current is not null)
                DropOneFrame(frames, f);
        }

        for (int i = 0; i < nMrp; i++)
        {
            var cloud = buckets[i].Cloud;
            if (cloud.Count == 0) continue;
            cloud.Trim();
            RebaseCloudToSensorOrigin(cloud);
            EnsureRemeshTimeChannel(cloud);
            int majority = 0, bestN = -1;
            for (int f = 0; f < buckets[i].SrcCount.Length; f++)
            {
                if (buckets[i].SrcCount[f] > bestN)
                {
                    bestN = buckets[i].SrcCount[f];
                    majority = f;
                }
            }
            windows.Add(cloud);
            sourceFrames.Add(majority);
            mrpIndex.Add(i);
            contributingFrames.Add(buckets[i].Frames);
        }

        return windows.Count > 0;
    }

    /// <summary>
    /// Deskew and MRP placement treat local XYZ as sensor-frame. AddWorldPoint leaves
    /// Origin on the first return, so fold Origin back into local and pin Origin at 0.
    /// </summary>
    private static void RebaseCloudToSensorOrigin(PointCloudBuffer cloud)
    {
        if (cloud.Count == 0) return;
        double ox = cloud.OriginX, oy = cloud.OriginY, oz = cloud.OriginZ;
        if (Math.Abs(ox) < 1e-9 && Math.Abs(oy) < 1e-9 && Math.Abs(oz) < 1e-9)
        {
            cloud.SetOrigin(0, 0, 0);
            return;
        }
        for (int i = 0; i < cloud.Count; i++)
        {
            cloud.X[i] = (float)(cloud.X[i] + ox);
            cloud.Y[i] = (float)(cloud.Y[i] + oy);
            cloud.Z[i] = (float)(cloud.Z[i] + oz);
        }
        cloud.SetOrigin(0, 0, 0);
    }

    /// <summary>Last MRP pose whose time is not after the point (HDM node starts at first pose).</summary>
    private static int PoseNodeIndexForTime(double t, IReadOnlyList<double> poseTimes)
    {
        int node = 0;
        for (int i = 1; i < poseTimes.Count; i++)
        {
            if (poseTimes[i] <= t) node = i;
            else break;
        }
        return node;
    }

    private static List<List<ImuSample>?>? MergeImuForTimeCutPrimaries(
        IReadOnlyList<List<ImuSample>?>? imuPerFrame,
        List<List<int>> contributingFrames)
    {
        if (imuPerFrame is null) return null;
        var list = new List<List<ImuSample>?>(contributingFrames.Count);
        for (int p = 0; p < contributingFrames.Count; p++)
            list.Add(MergeImuLists(contributingFrames[p].Select(f =>
                f >= 0 && f < imuPerFrame.Count ? imuPerFrame[f] : null)));
        return list;
    }

    private static List<ImuSample>? MergeImuLists(IEnumerable<List<ImuSample>?> parts)
    {
        List<ImuSample>? merged = null;
        foreach (var part in parts)
        {
            if (part is null || part.Count == 0) continue;
            merged ??= new List<ImuSample>();
            merged.AddRange(part);
        }
        if (merged is null || merged.Count == 0) return null;
        merged.Sort((a, b) => a.T.CompareTo(b.T));
        return merged;
    }

    private sealed class RemeshCoreResult
    {
        public required PointCloudBuffer Cloud { get; init; }
        public required List<TrajectoryPose> Trajectory { get; init; }
        public required string Summary { get; init; }
        public double TrajectoryLengthMeters { get; init; }
        public double? ReferenceLengthMeters { get; init; }
        public double FirstLastGapMeters { get; init; }
    }

    private static RemeshCoreResult RemeshRawFramesOntoMrpPoses(
        IReadOnlyList<PointCloudBuffer> frames,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        AssembleOptions options,
        List<string> log,
        Action<string> msg,
        CancellationToken ct,
        string cloudName,
        IReadOnlyList<PointCloudIcp.RigidTransform>? imuDeltas = null,
        DeskewLock? deskewLock = null,
        IReadOnlyList<List<ImuSample>?>? imuPerFrame = null,
        IReadOnlyList<double>? mrpPoseTimesSeconds = null,
        IReadOnlyList<DenseLocalTrajectory?>? denseLocal = null)
    {
        var lockParams = deskewLock ?? DeskewLock.HdmSafeDefault;
        if (frames.Count == 0)
            throw new ArgumentException("Brak klatek lidar do remesh RAW×MRP.");
        if (mrpPoses.Count < 2)
            throw new ArgumentException("MRP za krótki do remesh.");

        var profile = LioOdometryProfile.For(options.Lio);
        int targetPts = Math.Max(8_000, profile.TargetChunkPoints);
        int nMrpTarget = mrpPoses.Count;
        // Fallback only when stamps cannot support MRP-interval cuts: old half-file cadence.
        int partsPerFile = Math.Max(1, (int)Math.Ceiling(nMrpTarget / (double)Math.Max(1, frames.Count)));
        partsPerFile = Math.Clamp(partsPerFile, 1, 2);

        bool haveCoverage = TryDenseTrajectoryCoverage(denseLocal, out double coverMin, out double coverMax);
        if (haveCoverage)
        {
            msg(
                $"RAW×MRP pokrycie trajektorii: t=[{coverMin:F6},{coverMax:F6}] s — " +
                "punkty poza tym zakresem nie mają pozy i są pomijane.");
        }

        for (int i = 0; i < frames.Count; i++)
        {
            var loaded = EnsureRemeshFrame(frames, i);
            if (loaded is { Count: > 1 } frNorm)
            {
                DropRemeshPointsWithoutGpsTime(frNorm);
                NormalizeLidarStampTime(frNorm, frameIndexHint: i, inventFromIndex: false);
                if (haveCoverage)
                    DropPointsOutsideTimeCoverage(frNorm, coverMin, coverMax);
            }
            if (CloudLazSpill.Current is { } normSpill && loaded is { Count: > 0 })
            {
                normSpill.SaveFrame(i, loaded);
                DropOneFrame(frames, i);
            }
        }

        if (!(CloudLazSpill.Current is not null
              && IsUsablePoseTimeList(mrpPoseTimesSeconds, mrpPoses.Count)))
        {
            mrpPoseTimesSeconds = ResolveMrpPoseTimesSeconds(
                mrpPath: null, frames, mrpPoses.Count, mrpPoseTimesSeconds);
        }
        msg(DescribeMrpPoseTimeSource(LastMrpPoseTimeSource));

        var primaryWindows = new List<PointCloudBuffer>();
        var primarySourceFrame = new List<int>();
        var primaryMrpIndex = new List<int>();
        List<List<ImuSample>?>? imuPerPrimary = null;
        bool timeCut = false;
        int nMrp = mrpPoses.Count;

        if (!options.SkipWindowSplit
            && TryCutPrimariesByMrpPoseTime(
                frames, mrpPoseTimesSeconds, nMrp, ct,
                out var cutWindows, out var cutSrc, out var cutMrp, out var cutFrames))
        {
            timeCut = true;
            primaryWindows.AddRange(cutWindows);
            primarySourceFrame.AddRange(cutSrc);
            primaryMrpIndex.AddRange(cutMrp);
            imuPerPrimary = MergeImuForTimeCutPrimaries(imuPerFrame, cutFrames);
            msg(
                $"RAW×MRP time-cut: primary={primaryWindows.Count} z {frames.Count} lidar " +
                $"po czasie punktów vs przedziały poz MRP ({nMrp}); nie pół-pliku.");
        }
        else
        {
            for (int i = 0; i < frames.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var fr = EnsureRemeshFrame(frames, i);
                if (fr is null || fr.Count == 0) continue;
                List<PointCloudBuffer> parts;
                if (options.SkipWindowSplit)
                    parts = [fr];
                else
                {
                    // Prefer time N-way matched to MRP density — avoid SplitStations explosion.
                    if (fr.Count >= partsPerFile * 40 && partsPerFile >= 2)
                        parts = LioSlamPipeline.SplitChunkIntoNPublic(fr, partsPerFile);
                    else
                        parts = PointCloudProcessingPipeline.SplitStationsPublic(fr, preferTime: true, targetPts);
                    if (parts.Count == 0) parts.Add(fr);
                    if (parts.Count > partsPerFile)
                        parts = CoalesceCloudParts(parts, partsPerFile);
                    else if (parts.Count < partsPerFile && fr.Count >= partsPerFile * 40)
                    {
                        var nWay = LioSlamPipeline.SplitChunkIntoNPublic(fr, partsPerFile);
                        if (nWay.Count >= parts.Count)
                            parts = nWay;
                    }
                }
                for (int p = 0; p < parts.Count; p++)
                {
                    EnsureRemeshTimeChannel(parts[p]);
                    primaryWindows.Add(parts[p]);
                    primarySourceFrame.Add(i);
                }
                if (CloudLazSpill.Current is not null)
                    DropOneFrame(frames, i);
            }

            if (primaryWindows.Count == 0)
                throw new InvalidOperationException("Remesh RAW×MRP: puste okna po split.");

            if (primaryWindows.Count > nMrp)
            {
                int beforeCoalesce = primaryWindows.Count;
                CoalescePrimariesToCount(primaryWindows, primarySourceFrame, nMrp);
                msg($"RAW×MRP coalesce: primary {beforeCoalesce}→{primaryWindows.Count} (1:1 MRP; bez shared mid).");
            }
            else if (primaryWindows.Count < nMrp && primaryWindows.Count >= 2)
            {
                // Under-split (0194): densify by re-splitting largest windows until ≈nMrp.
                int before = primaryWindows.Count;
                DensifyPrimariesTowardCount(primaryWindows, primarySourceFrame, nMrp, ct);
                if (primaryWindows.Count != before)
                    msg($"RAW×MRP densify: primary {before}→{primaryWindows.Count} (→1:1 MRP).");
                if (primaryWindows.Count > nMrp)
                    CoalescePrimariesToCount(primaryWindows, primarySourceFrame, nMrp);
            }
        }

        if (primaryWindows.Count == 0)
            throw new InvalidOperationException("Remesh RAW×MRP: puste okna po split.");

        if (CloudLazSpill.Current is not null)
            DropFramePoints(frames);

        int nPri = primaryWindows.Count;
        var windowPoses = new List<PointCloudIcp.RigidTransform>(nPri);
        for (int p = 0; p < nPri; p++)
        {
            int mi = timeCut && p < primaryMrpIndex.Count
                ? Math.Clamp(primaryMrpIndex[p], 0, nMrp - 1)
                : MapPrimaryIndexToMrp(p, nPri, nMrp);
            windowPoses.Add(mrpPoses[mi]);
        }

        msg(
            timeCut
                ? $"RAW×MRP okna: primary={nPri} z {frames.Count} lidar → przedziały poz MRP {nMrp} " +
                  $"(time-cut; 1:1 dense-CT locked {lockParams.Describe()} + radial-collapse; global sharpness)."
                : $"RAW×MRP okna: primary={nPri} z {frames.Count} lidar → mapowane na {nMrp} poz MRP " +
                  $"(parts/file≈{partsPerFile}; 1:1 dense-CT locked {lockParams.Describe()} + mid-fuse + radial-collapse; global sharpness).");

        // Time-cut already assigns one window per MRP interval. Fuse halves from different
        // times only when they share the same MRP node; index-fraction mid-fuse is for fallback.
        int beforeFuse = primaryWindows.Count;
        if (timeCut)
            FusePrimariesSharingMrpIndex(
                primaryWindows, primarySourceFrame, primaryMrpIndex, windowPoses, mrpPoses, imuPerPrimary);
        else
            FusePrimariesSharingMid(primaryWindows, primarySourceFrame, windowPoses, mrpPoses);
        if (primaryWindows.Count != beforeFuse)
        {
            msg($"RAW×MRP mid-fuse: primary {beforeFuse}→{primaryWindows.Count} (one cloud / mid; collapse multi-pass ghosts).");
            nPri = primaryWindows.Count;
        }

        if (CloudLazSpill.Current is { } windowSpill)
        {
            for (int p = 0; p < primaryWindows.Count; p++)
            {
                windowSpill.SaveWindow(p, primaryWindows[p]);
                primaryWindows[p] = new PointCloudBuffer { Name = primaryWindows[p].Name, ScannerKind = ScannerKind.Mls };
            }
            msg($"RAW×MRP RAM: okna zapisane jako tymczasowe LAZ ({primaryWindows.Count}).");
        }

        // Deskew HDM IMU-dense |Δt|≤0.01s (0.8.70); spray after; rigid First/MRP place.
        var merge = MergeWorldByRemeshHybrid(
            primaryWindows, primarySourceFrame, windowPoses, mrpPoses,
            cloudName, log, msg, ct, imuDeltas, lockParams, imuPerFrame, imuPerPrimary, denseLocal);
        NoteCloudTrajBound(merge.Poses, log, msg);

        string? preClean = Environment.GetEnvironmentVariable("GEOAPP_REMESH_PRE_CLEAN");
        if (!string.IsNullOrWhiteSpace(preClean))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(preClean)!);
            PointCloudLazIo.SaveLazSync(merge.Cloud, preClean, compress: true);
            msg($"RAW×MRP pre-clean: {merge.Cloud.Count:N0} pkt → {preClean}");
        }

        msg($"RAW×MRP: chmura bez czyszczenia, pkt={merge.Cloud.Count:N0}. Czyszczenie remeshu jest ręczne w zakładce Czyszczenie.");

        double pathLen = TrajectoryLength(merge.Trajectory);
        double flGap = LioSlamPipeline.FirstLastGapMeters(merge.Poses);
        PoseXyExtents(merge.Poses, out double xExt, out double yExt);
        string summary =
            $"RAW×MRP remesh: pliki={frames.Count}, primary={nPri}, MRP={nMrp}, pkt={merge.Cloud.Count:N0}, " +
            $"L≈{pathLen:F1} m, XY≈{xExt:F0}×{yExt:F0}, first↔last≈{flGap:F3} m " +
            $"(traj=MRP; cloud=raw 1:1 dense-CT locked {lockParams.Describe()} + mid-fuse + radial-collapse; nie scan_lio compose)";
        msg(summary);
        return new RemeshCoreResult
        {
            Cloud = merge.Cloud,
            Trajectory = merge.Trajectory,
            Summary = summary,
            TrajectoryLengthMeters = pathLen,
            ReferenceLengthMeters = pathLen,
            FirstLastGapMeters = flGap
        };
    }

    /// <summary>
    /// Per-primary remesh merge (0.8.73): Madgwick AHRS IMU-dense traj + hard <c>|Δt|≤0.01s</c>
    /// index_pose (drop unmatched); First→Next SLERP fallback; A/B with IMU; same T_ref place.
    /// </summary>
    private static PrimaryMergeResult MergeWorldByRemeshHybrid(
        IReadOnlyList<PointCloudBuffer> primaryWindows,
        IReadOnlyList<int> primarySourceFrame,
        IReadOnlyList<PointCloudIcp.RigidTransform> windowPoses,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        string name,
        List<string> log,
        Action<string> msg,
        CancellationToken ct,
        IReadOnlyList<PointCloudIcp.RigidTransform>? imuDeltas = null,
        DeskewLock? deskewLock = null,
        IReadOnlyList<List<ImuSample>?>? imuPerFrame = null,
        IReadOnlyList<List<ImuSample>?>? imuPerPrimary = null,
        IReadOnlyList<DenseLocalTrajectory?>? denseLocal = null)
    {
        var lockParams = deskewLock ?? DeskewLock.HdmSafeDefault;
        var world = new PointCloudBuffer { Name = name, ScannerKind = ScannerKind.Mls };
        var poses = new List<PointCloudIcp.RigidTransform>();
        var traj = new List<TrajectoryPose>();
        if (primaryWindows.Count == 0 || windowPoses.Count == 0 || mrpPoses.Count == 0)
        {
            world.Trim();
            return new PrimaryMergeResult { Cloud = world, Poses = poses, Trajectory = traj };
        }

        int nPri = primaryWindows.Count;
        int nMrp = mrpPoses.Count;
        long expectedPts = 0;
        int merged = 0, rigidN = 0, deskewed = 0, imuDense = 0, sprayCleaned = 0;
        int imuHit = 0, imuDrop = 0, fallbackHit = 0, fallbackLerp = 0;

        for (int p = 0; p < nPri; p++)
        {
            ct.ThrowIfCancellationRequested();
            var cloud = primaryWindows[p];
            if ((cloud is null || cloud.Count == 0) && CloudLazSpill.Current is { } spillWin)
                cloud = spillWin.LoadWindow(p);
            if (cloud is null || cloud.Count == 0 || p >= windowPoses.Count) continue;

            var poseMid = p < windowPoses.Count ? windowPoses[p] : mrpPoses[MapPrimaryIndexToMrp(p, nPri, nMrp)];
            int midIdx = FindNearestMrpIndex(poseMid, mrpPoses);
            // Same MRP matrix for local undistort T_ref and for placing the primary.
            var poseRefPlace = mrpPoses[Math.Clamp(midIdx, 0, nMrp - 1)];
            DropRemeshPointsWithoutGpsTime(cloud);
            NormalizeLidarStampTime(cloud, frameIndexHint: p, inventFromIndex: false);
            if (TryDenseTrajectoryCoverage(denseLocal, out double mergeCoverMin, out double mergeCoverMax))
                DropPointsOutsideTimeCoverage(cloud, mergeCoverMin, mergeCoverMax);

            int src = p < primarySourceFrame.Count ? primarySourceFrame[p] : p;
            IReadOnlyList<ImuSample>? imu = null;
            if (imuPerPrimary is not null && p < imuPerPrimary.Count)
                imu = imuPerPrimary[p];
            else if (imuPerFrame is not null && src >= 0 && src < imuPerFrame.Count)
                imu = imuPerFrame[src];

            float[]? dbgX = null, dbgY = null, dbgZ = null;
            if (midIdx is 48 or 97)
            {
                dbgX = (float[])cloud.X.Clone();
                dbgY = (float[])cloud.Y.Clone();
                dbgZ = (float[])cloud.Z.Clone();
            }
            bool usedDenseLocal = denseLocal is not null
                && midIdx >= 0 && midIdx < denseLocal.Count
                && denseLocal[midIdx] is { } localTraj
                && TryDeskewWithDenseLocalTrajectory(cloud, localTraj);
            DeskewApplyMode mode = usedDenseLocal
                ? DeskewApplyMode.DenseForward
                : DeskewPrimaryWithLockedParams(cloud, mrpPoses, midIdx, lockParams, imu);
            if (dbgX is not null && dbgY is not null && dbgZ is not null && cloud.Count == dbgX.Length)
            {
                MeanMaxDisplacement(dbgX, dbgY, dbgZ, cloud, out double meanDisp, out double maxDisp);
                Console.WriteLine(
                    $"DESKEWDBG mid={midIdx} mode={mode} origin {cloud.OriginX:F3} {cloud.OriginY:F3} {cloud.OriginZ:F3} " +
                    $"n={cloud.Count} meanDisp={meanDisp:F3} maxDisp={maxDisp:F3}");
            }
            var stats = LastDeskewAssignStats;
            if (mode == DeskewApplyMode.ImuDense)
            {
                imuDense++;
                deskewed++;
                imuHit += stats.Hit;
                imuDrop += stats.Drop;
            }
            else if (mode == DeskewApplyMode.DenseForward || mode == DeskewApplyMode.DenseInverse)
            {
                deskewed++;
                fallbackHit += stats.Hit;
                fallbackLerp += stats.Lerped;
            }

            PointCloudProcessingPipeline.AppendTransformedPublic(world, cloud, poseRefPlace);
            string? dumpMid = Environment.GetEnvironmentVariable("GEOAPP_REMESH_DUMP_MID");
            if (dumpMid is not null
                && int.TryParse(dumpMid, out int dumpIdx)
                && midIdx == dumpIdx)
            {
                string dumpPath = Path.Combine(
                    Path.GetTempPath(),
                    $"geoapp-mid-{dumpIdx}-deskewed.laz");
                PointCloudLazIo.SaveLazSync(cloud, dumpPath, compress: true);
                Console.WriteLine($"DUMPMID mid={dumpIdx} n={cloud.Count} origin {cloud.OriginX:F3} {cloud.OriginY:F3} {cloud.OriginZ:F3} -> {dumpPath}");
            }
            rigidN++;

            expectedPts += cloud.Count;
            poses.Add(poseRefPlace);
            traj.Add(poseRefPlace.ToPose(merged, $"primary_{p}_f{src}"));
            merged++;
        }

        world.Trim();
        world.RecalculateBounds();
        if (world.Count != expectedPts)
        {
            string dup =
                $"Cloud merge GUARD FAIL: pkt={world.Count} ≠ Σprimary={expectedPts} — możliwy over-merge.";
            log.Add(dup);
            msg(dup);
        }
        if (sprayCleaned > 0)
            msg($"RAW×MRP primary spray clean: {sprayCleaned}/{merged} okien (after deskew; radiusOR, intensity off).");
        string line =
            $"Cloud merge hybrid: {merged} primary (imuDense={imuDense}, deskew={deskewed}/{rigidN}, " +
            $"imuHit={imuHit} imuDrop={imuDrop}, firstNextHit={fallbackHit} firstNextLerp={fallbackLerp}, " +
            $"1:1 HDM native-clock+|Δt|≤0.01 locked {lockParams.Describe()}+mid-fuse; pkt={world.Count:N0}).";
        log.Add(line);
        msg(line);
        _ = imuDeltas;
        return new PrimaryMergeResult { Cloud = world, Poses = poses, Trajectory = traj };
    }

    private enum DeskewApplyMode { Rigid, DenseForward, DenseInverse, ImuLocal, ImuDense }

    /// <summary>
    /// Locked dense-CT deskew params from one-primary A/B vs HDM <c>scan_lio</c>.
    /// When A/B is unavailable, <see cref="HdmSafeDefault"/> = forward×1.0 (no blind ×motion knobs).
    /// </summary>
    public readonly record struct DeskewLock(
        bool ApplyDeskew,
        bool InversePolarity,
        int SpanSteps,
        double MotionScale,
        string Source,
        double? MeanScanLioRmse = null)
    {
        public static DeskewLock HdmSafeDefault { get; } =
            new(true, false, 1, 1.0, "default-forward×1.0");

        public static DeskewLock Rigid(string source, double? rmse = null) =>
            new(false, false, 1, 0.0, source, rmse);

        public string ModeLabel =>
            !ApplyDeskew ? "rigid"
            : InversePolarity
                ? $"dense-inverse×{MotionScale:0.##}/±{SpanSteps}"
                : $"dense-forward×{MotionScale:0.##}/±{SpanSteps}";

        public string Describe() =>
            $"{ModeLabel} [{Source}]" +
            (MeanScanLioRmse is double r && !double.IsInfinity(r) ? $" RMSE={r:F3}m" : "");
    }

    /// <summary>
    /// Collapse primaries that map to the same MRP mid into one cloud (multi-pass ghosts → single place).
    /// Rebuilds <paramref name="windowPoses"/> to the exact MRP mid for each fused cloud.
    /// </summary>
    private static void FusePrimariesSharingMid(
        List<PointCloudBuffer> windows,
        List<int> sourceFrames,
        List<PointCloudIcp.RigidTransform> windowPoses,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses)
    {
        int n = windows.Count;
        int nMrp = mrpPoses.Count;
        if (n <= 1 || nMrp < 1) return;
        var buckets = new List<int>[nMrp];
        for (int p = 0; p < n; p++)
        {
            int mid = MapPrimaryIndexToMrp(p, n, nMrp);
            buckets[mid] ??= new List<int>(2);
            buckets[mid].Add(p);
        }
        bool anyMulti = false;
        for (int m = 0; m < nMrp; m++)
        {
            if (buckets[m] is { Count: > 1 })
            {
                anyMulti = true;
                break;
            }
        }
        if (!anyMulti) return;

        var newW = new List<PointCloudBuffer>(nMrp);
        var newS = new List<int>(nMrp);
        var newP = new List<PointCloudIcp.RigidTransform>(nMrp);
        for (int m = 0; m < nMrp; m++)
        {
            var idxs = buckets[m];
            if (idxs is null || idxs.Count == 0) continue;
            idxs.Sort();
            if (idxs.Count == 1)
            {
                newW.Add(windows[idxs[0]]);
                newS.Add(sourceFrames[idxs[0]]);
            }
            else
            {
                var parts = new List<PointCloudBuffer>(idxs.Count);
                foreach (int i in idxs)
                    parts.Add(windows[i]);
                var fused = ConcatCloudParts(parts, 0, parts.Count);
                fused.Name = $"mid{m}_fuse{idxs.Count}";
                EnsureRemeshTimeChannel(fused, rewriteDegenerateOnly: true);
                newW.Add(fused);
                newS.Add(sourceFrames[idxs[0]]);
            }
            newP.Add(mrpPoses[m]);
        }
        windows.Clear();
        windows.AddRange(newW);
        sourceFrames.Clear();
        sourceFrames.AddRange(newS);
        windowPoses.Clear();
        windowPoses.AddRange(newP);
    }

    /// <summary>
    /// After time-cut, fuse only primaries that already belong to the same MRP node.
    /// Halves whose times sit in different pose intervals stay separate.
    /// </summary>
    private static void FusePrimariesSharingMrpIndex(
        List<PointCloudBuffer> windows,
        List<int> sourceFrames,
        List<int> mrpIndex,
        List<PointCloudIcp.RigidTransform> windowPoses,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        List<List<ImuSample>?>? imuPerPrimary)
    {
        int n = windows.Count;
        if (n <= 1) return;
        var buckets = new Dictionary<int, List<int>>();
        for (int p = 0; p < n; p++)
        {
            int mid = p < mrpIndex.Count ? mrpIndex[p] : p;
            if (!buckets.TryGetValue(mid, out var list))
            {
                list = new List<int>(2);
                buckets[mid] = list;
            }
            list.Add(p);
        }
        bool anyMulti = buckets.Values.Any(v => v.Count > 1);
        if (!anyMulti) return;

        var newW = new List<PointCloudBuffer>(n);
        var newS = new List<int>(n);
        var newM = new List<int>(n);
        var newP = new List<PointCloudIcp.RigidTransform>(n);
        var newI = imuPerPrimary is null ? null : new List<List<ImuSample>?>(n);
        foreach (int mid in buckets.Keys.OrderBy(k => k))
        {
            var idxs = buckets[mid];
            idxs.Sort();
            if (idxs.Count == 1)
            {
                int i0 = idxs[0];
                newW.Add(windows[i0]);
                newS.Add(sourceFrames[i0]);
                newM.Add(mid);
                newP.Add(mrpPoses[Math.Clamp(mid, 0, mrpPoses.Count - 1)]);
                newI?.Add(imuPerPrimary is not null && i0 < imuPerPrimary.Count ? imuPerPrimary[i0] : null);
            }
            else
            {
                var parts = new List<PointCloudBuffer>(idxs.Count);
                foreach (int i in idxs)
                    parts.Add(windows[i]);
                var fused = ConcatCloudParts(parts, 0, parts.Count);
                fused.Name = $"mrp{mid}_fuse{idxs.Count}";
                EnsureRemeshTimeChannel(fused, rewriteDegenerateOnly: true);
                newW.Add(fused);
                newS.Add(sourceFrames[idxs[0]]);
                newM.Add(mid);
                newP.Add(mrpPoses[Math.Clamp(mid, 0, mrpPoses.Count - 1)]);
                if (newI is not null && imuPerPrimary is not null)
                    newI.Add(MergeImuLists(idxs.Select(i => i < imuPerPrimary.Count ? imuPerPrimary[i] : null)));
            }
        }
        windows.Clear();
        windows.AddRange(newW);
        sourceFrames.Clear();
        sourceFrames.AddRange(newS);
        mrpIndex.Clear();
        mrpIndex.AddRange(newM);
        windowPoses.Clear();
        windowPoses.AddRange(newP);
        if (imuPerPrimary is not null && newI is not null)
        {
            imuPerPrimary.Clear();
            imuPerPrimary.AddRange(newI);
        }
    }

    private static int FindNearestMrpIndex(
        PointCloudIcp.RigidTransform pose, IReadOnlyList<PointCloudIcp.RigidTransform> mrp)
    {
        int best = 0;
        double bestD = double.PositiveInfinity;
        for (int i = 0; i < mrp.Count; i++)
        {
            double d = PoseJump(pose, mrp[i]);
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>Last index_pose assign: IMU-dense hits/drops, or First→Next hits/lerps.</summary>
    public readonly record struct DeskewAssignStats(
        int Hit, int Drop, int Lerped, bool UsedImu, bool HardIndexPose, double MaxDt, string Mode);

    public static DeskewAssignStats LastDeskewAssignStats { get; private set; } =
        new(0, 0, 0, false, false, HdmIndexPoseMaxDtSeconds, "none");

    /// <summary>SLERP rotation + linear translation (First→Next fallback / CI).</summary>
    public static PointCloudIcp.RigidTransform SlerpRigidPublic(
        PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b, double u) =>
        DeskewAhrs.SlerpRigid(a, b, u);

    /// <summary>
    /// Public deskew for unit-test / PC A/B vs HDM <c>scan_lio</c> (chunk-first local frame).
    /// Uses HDM dense-CT: <c>p' = T_ref^{-1} * T(u) * p</c>, <c>T_ref = MRP[i]</c>,
    /// <c>u</c> full-span First→Next (0.8.69). Optional <paramref name="lockParams"/> polarity only.
    /// </summary>
    public static bool DeskewRawPrimaryToMidPublic(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        DeskewLock? lockParams = null)
    {
        var lp = lockParams ?? DeskewLock.HdmSafeDefault;
        if (!lp.ApplyDeskew)
            return false;
        return TryApplyDenseMrpDeskew(
            cloud, mrpPoses, midIdx, lp.InversePolarity, lp.SpanSteps, lp.MotionScale, imuSamples: null,
            out _);
    }

    /// <summary>
    /// Deskew with IMU samples (CI / synthetic). Tuples match Mandeye CSV after parse:
    /// <c>T</c> in native IMU units (ns/µs/ms/s); lidar <c>Time</c> in seconds or ns.
    /// Inverse polarity still uses IMU-dense when samples are present.
    /// </summary>
    public static bool DeskewRawPrimaryWithImuPublic(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)> imu,
        bool inversePolarity = false)
    {
        if (imu is null || imu.Count < 8) return false;
        var samples = new List<ImuSample>(imu.Count);
        foreach (var s in imu)
            samples.Add(new ImuSample(s.T, s.Ax, s.Ay, s.Az, s.Gx, s.Gy, s.Gz));
        return TryApplyDenseMrpDeskew(
            cloud, mrpPoses, midIdx, inversePolarity, spanSteps: 1, motionScale: 1.0,
            samples, out bool usedImu) && usedImu;
    }

    /// <summary>
    /// PC measurement only: native vs uniform <c>|Δt|≤0.01 s</c> hit/drop on one primary.
    /// Does not change the remesh formula, intensity filter, or spray.
    /// </summary>
    public static DeskewAssignStats MeasureImuIndexPosePublic(
        PointCloudBuffer rawPrimary,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)> imu,
        bool uniformTimestamps)
    {
        var fail = new DeskewAssignStats(0, 0, 0, false, true, HdmIndexPoseMaxDtSeconds, "measure-fail");
        if (rawPrimary is null || rawPrimary.Count < 20 || mrpPoses.Count < 2)
            return fail;
        var samples = MapPublicImu(imu);
        if (samples is null) return fail;

        var cloud = CloneLocalExact(rawPrimary, rawPrimary.Name + (uniformTimestamps ? "_unif" : "_native"));
        DropRemeshPointsWithoutGpsTime(cloud);
        NormalizeLidarStampTime(cloud, frameIndexHint: midIdx, inventFromIndex: false);
        if (!cloud.HasTime || cloud.Time is null) return fail;
        if (!TryTimeSpan(cloud, out double tMin, out double span) || span < 1e-12) return fail;
        midIdx = Math.Clamp(midIdx, 0, mrpPoses.Count - 1);
        if (!TryResolveChunkSpan(mrpPoses, midIdx, spanSteps: 1, out _, out int iNext, out var poseRef))
            return fail;

        double tMax = tMin + span;
        if (!TryBuildImuAnchoredIntermediateTraj(
                samples, poseRef, mrpPoses[iNext], tMin, tMax,
                out var imuPoses, out var imuTimes))
            return fail;

        if (uniformTimestamps)
            ApplyUniformPointTimestampsHdm(cloud, tMin, tMax);

        TryAssignIndexPoseDeskew(
            cloud, poseRef, imuPoses, imuTimes, inversePolarity: false,
            hardIndexPose: true, dropUnmatched: true);
        var stats = LastDeskewAssignStats;
        return stats with { Mode = uniformTimestamps ? "measure-uniform" : "measure-native" };
    }

    /// <summary>Load one <c>imu*.csv</c> as remesh tuples (native timestamp units).</summary>
    public static List<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>
        LoadImuSamplesPublic(string path)
    {
        var order = DetectImuCsvColumnOrder(path);
        var list = new List<(long, double, double, double, double, double, double)>();
        foreach (var line in File.ReadLines(path).Take(100_000))
        {
            if (!TryParseImuRow(line, out long t, out double c1, out double c2, out double c3,
                    out double c4, out double c5, out double c6))
                continue;
            var s = MapImuSample(t, c1, c2, c3, c4, c5, c6, order);
            list.Add((s.T, s.Ax, s.Ay, s.Az, s.Gx, s.Gy, s.Gz));
        }
        return list;
    }

    /// <summary>Smoke: convert lidar stamps to HDM seconds (raw LAZ = s; scan_lio = ns).</summary>
    public static void NormalizeLidarStampsToHdmSecondsPublic(PointCloudBuffer cloud) =>
        NormalizeLidarStampTime(cloud);

    /// <summary>Smoke: lidar stamp scale from median Δt (s / ms / µs / ns → seconds).</summary>
    public static double DetectLidarStampScaleToSeconds(IReadOnlyList<double> timestamps)
    {
        if (timestamps is null || timestamps.Count < 3) return 1.0;
        var dts = new List<double>(Math.Min(timestamps.Count - 1, 400));
        for (int i = 1; i < timestamps.Count && dts.Count < 400; i++)
        {
            double d = timestamps[i] - timestamps[i - 1];
            if (d > 0) dts.Add(d);
        }
        if (dts.Count == 0)
        {
            double mag = Math.Abs(timestamps[0]);
            if (mag > 1e14) return 1e-9;
            if (mag > 1e11) return 1e-6;
            return 1.0;
        }
        dts.Sort();
        double med = dts[dts.Count / 2];
        // Mid-360 first return: 5 µs (200 000 pkt/s). Seconds Δt ≪ 0.01; µs Δt ~ 5–200; ns Δt ~ 5e3–2e5.
        if (med > 1e4) return 1e-9;
        if (med > 1.0) return 1e-6;
        if (med > 0.05) return 1e-3;
        return 1.0;
    }

    /// <summary>
    /// A/B deskew modes vs optional HDM <c>scan_lio</c> local cloud at the same mid.
    /// When <paramref name="scanLioLocal"/> is present, locks winning time/SE(3)/scale by NN-RMSE
    /// (0.8.65). Without it, polarity-only at forward×1.0 (no blind ×motion).
    /// Does not mutate <paramref name="rawPrimary"/>; copies internally.
    /// </summary>
    public static (string Mode, double RigidScore, double ForwardScore, double InverseScore, double? ScanLioRmse)
        AbCompareDeskewToScanLioPublic(
            PointCloudBuffer rawPrimary,
            IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
            int midIdx,
            PointCloudBuffer? scanLioLocal = null,
            IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>? imu = null)
    {
        DropRemeshPointsWithoutGpsTime(rawPrimary);
        NormalizeLidarStampTime(rawPrimary, frameIndexHint: midIdx, inventFromIndex: false);
        double rigidScore = LocalXyRms(rawPrimary);
        var imuSamples = MapPublicImu(imu);

        var fwd = CloneLocalExact(rawPrimary, rawPrimary.Name + "_fwd");
        bool fwdOk = TryApplyDenseMrpDeskew(
            fwd, mrpPoses, midIdx, inversePolarity: false, spanSteps: 1, motionScale: 1.0, imuSamples, out _);
        double fwdScore = fwdOk ? LocalXyRms(fwd) : double.PositiveInfinity;

        var inv = CloneLocalExact(rawPrimary, rawPrimary.Name + "_inv");
        bool invOk = TryApplyDenseMrpDeskew(
            inv, mrpPoses, midIdx, inversePolarity: true, spanSteps: 1, motionScale: 1.0, imuSamples, out _);
        double invScore = invOk ? LocalXyRms(inv) : double.PositiveInfinity;

        if (scanLioLocal is { Count: > 20 })
        {
            var locked = LockDeskewAgainstScanLioPublic(rawPrimary, mrpPoses, midIdx, scanLioLocal, imu);
            return (locked.ModeLabel, rigidScore, fwdScore, invScore, locked.MeanScanLioRmse);
        }

        // No scan_lio: polarity at forward×1.0 only (stop blind ×motion knobs).
        string mode = "rigid";
        if (fwdOk && fwdScore < rigidScore * 0.98)
            mode = "dense-forward";
        if (invOk && invScore < (mode == "rigid" ? rigidScore : fwdScore) * 0.98)
            mode = "dense-inverse";
        if (fwdOk && mode == "dense-inverse" && fwdScore <= invScore * 1.02)
            mode = "dense-forward";

        return (mode, rigidScore, fwdScore, invScore, null);
    }

    /// <summary>
    /// Max absolute overlap RMSE (m) for a valid scan_lio A/B lock. Above this the match is
    /// treated as metric failure → <see cref="DeskewLock.HdmSafeDefault"/> (not blind rigid).
    /// </summary>
    private const double DeskewAbValidRmseMaxMeters = 0.85;

    /// <summary>
    /// 0.8.66: grid one-primary deskew vs HDM <c>scan_lio</c> using world-frame overlap NN
    /// (Origin+local) + hit-rate gate. Invalid/high RMSE → forward×1.0 (never garbage inverse/rigid).
    /// Does not mutate <paramref name="rawPrimary"/>.
    /// </summary>
    public static DeskewLock LockDeskewAgainstScanLioPublic(
        PointCloudBuffer rawPrimary,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        PointCloudBuffer? scanLioLocal = null,
        IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>? imu = null)
    {
        if (rawPrimary is null || rawPrimary.Count < 20 || mrpPoses.Count < 2)
            return DeskewLock.HdmSafeDefault;
        if (scanLioLocal is null || scanLioLocal.Count < 20)
            return DeskewLock.HdmSafeDefault with { Source = "default-no-scan_lio" };

        DropRemeshPointsWithoutGpsTime(rawPrimary);
        NormalizeLidarStampTime(rawPrimary, frameIndexHint: midIdx, inventFromIndex: false);
        midIdx = Math.Clamp(midIdx, 0, mrpPoses.Count - 1);

        // 0.8.69: HDM has no motionScale — only rigid / forward×1.0 / inverse×1.0 polarity.
        // (PC 0.8.68 A/B ×0.75 mid-halfScale warped 0193 worse than rigid.)
        (bool apply, bool inv, int span, double scale)[] cands =
        [
            (false, false, 1, 0.0),
            (true, false, 1, 1.0),
            (true, true, 1, 1.0)
        ];

        EstimateXyShiftForOverlap(rawPrimary, scanLioLocal, out double rigidShiftX, out double rigidShiftY);
        var rigidScore = OverlapNearestXyRmse(
            rawPrimary, scanLioLocal, maxSamples: 600, maxDistMeters: 2.0, rigidShiftX, rigidShiftY);
        if (!rigidScore.Valid)
            return DeskewLock.HdmSafeDefault with
            {
                Source = "default-ab-no-overlap",
                MeanScanLioRmse = rigidScore.Rmse
            };

        double bestRmse = rigidScore.Rmse;
        var best = DeskewLock.Rigid("scan_lio-A/B", rigidScore.Rmse);
        DeskewLock? bestFwd = null;
        double bestFwdRmse = double.PositiveInfinity;

        foreach (var (apply, inv, span, scale) in cands)
        {
            if (!apply)
                continue;

            // A/B score: apply dense-CT without arc-guard (PC 0.8.66: guard rejected CT → rigid lock).
            var trial = CloneLocalExact(rawPrimary, rawPrimary.Name + "_ab");
            if (!TryApplyDenseMrpDeskew(trial, mrpPoses, midIdx, inv, span, scale, MapPublicImu(imu), out _))
                continue;

            // Per-trial XY-shift — rigid-derived shift understates deskewed overlap.
            EstimateXyShiftForOverlap(trial, scanLioLocal, out double shiftX, out double shiftY);
            var score = OverlapNearestXyRmse(
                trial, scanLioLocal, maxSamples: 600, maxDistMeters: 2.0, shiftX, shiftY);
            if (!score.Valid)
                continue;

            var candLock = new DeskewLock(true, inv, span, scale, "scan_lio-A/B", score.Rmse);
            if (!inv && score.Rmse < bestFwdRmse)
            {
                bestFwdRmse = score.Rmse;
                bestFwd = candLock;
            }

            // Prefer forward when within 5% of inverse; always prefer valid CT over rigid (0.8.68).
            bool preferOverBest = score.Rmse < bestRmse * 0.999
                || (best.InversePolarity && !inv && score.Rmse <= bestRmse * 1.05)
                || (!best.ApplyDeskew && !inv && score.Rmse <= DeskewAbValidRmseMaxMeters);
            if (!preferOverBest)
                continue;

            bestRmse = score.Rmse;
            best = candLock;
        }

        return FinalizeDeskewLock(best, bestRmse, rigidScore.Rmse, bestFwd, "scan_lio-A/B");
    }

    /// <summary>
    /// Session-level A/B (0.8.66): match raw primary by overlap search, score world-frame NN,
    /// lock polarity/span/scale only when absolute RMSE is HDM-valid; else forward×1.0.
    /// </summary>
    private static DeskewLock LockDeskewFromScanLioSession(
        string folder,
        IReadOnlyList<PointCloudBuffer> frames,
        IReadOnlyList<(string File, PointCloudIcp.RigidTransform T)> mrpPoses,
        Action<string> msg,
        CancellationToken ct,
        IReadOnlyList<List<ImuSample>?>? imuPerFrame = null,
        IReadOnlyList<double>? mrpPoseTimesSeconds = null)
    {
        if (!TryResolveHdMappingPoseBundle(folder, out _, out string lazDir))
        {
            msg("RAW×MRP deskew lock: no scan_lio A/B — locked default forward×1.0 (no blind ×motion)");
            return DeskewLock.HdmSafeDefault with { Source = "default-no-scan_lio" };
        }

        int nMrp = mrpPoses.Count;
        if (nMrp < 3 || frames.Count == 0)
        {
            msg("RAW×MRP deskew lock: MRP/frames too short — locked default forward×1.0");
            return DeskewLock.HdmSafeDefault with { Source = "default-short-session" };
        }

        var mids = new SortedSet<int>
        {
            Math.Clamp(nMrp / 4, 1, nMrp - 2),
            Math.Clamp(nMrp / 2, 1, nMrp - 2),
            Math.Clamp((3 * nMrp) / 4, 1, nMrp - 2)
        };

        // 0.8.69: HDM First→Next ×1.0 only (no scale grid).
        (bool apply, bool inv, int span, double scale)[] cands =
        [
            (false, false, 1, 0.0),
            (true, false, 1, 1.0),
            (true, true, 1, 1.0)
        ];

        var sumRmse = new double[cands.Length];
        var hitCount = new int[cands.Length];
        int samplesUsed = 0;
        int samplesValid = 0;
        var mrpOnly = new PointCloudIcp.RigidTransform[nMrp];
        for (int i = 0; i < nMrp; i++)
            mrpOnly[i] = mrpPoses[i].T;

        foreach (int midIdx in mids)
        {
            ct.ThrowIfCancellationRequested();
            string? lazPath = ResolvePoseLazPath(mrpPoses[midIdx].File, lazDir, folder);
            if (lazPath is null || !File.Exists(lazPath))
            {
                msg($"RAW×MRP deskew A/B: skip mid={midIdx} (brak {mrpPoses[midIdx].File})");
                continue;
            }

            PointCloudBuffer scanLio;
            try
            {
                int stride = 1;
                try
                {
                    long nEst = PointCloudLazIo.PeekPointCount(lazPath);
                    if (nEst > 12_000)
                        stride = Math.Max(1, (int)((nEst + 11_999) / 12_000));
                }
                catch { /* peek optional */ }

                scanLio = PointCloudLazIo.LoadSync(lazPath, everyNth: stride, maxPoints: 12_000, ct: ct);
            }
            catch (Exception ex)
            {
                msg($"RAW×MRP deskew A/B: load fail mid={midIdx}: {ex.Message}");
                continue;
            }

            if (scanLio.Count < 20)
                continue;

            var rawPrimary = MatchRawPrimaryToScanLio(
                frames, midIdx, nMrp, scanLio, out int srcFrame, mrpPoseTimesSeconds);
            if (rawPrimary is null || rawPrimary.Count < 20)
                continue;
            IReadOnlyList<ImuSample>? imuAb = null;
            if (imuPerFrame is not null && srcFrame >= 0 && srcFrame < imuPerFrame.Count)
                imuAb = imuPerFrame[srcFrame];

            DropRemeshPointsWithoutGpsTime(rawPrimary);
            NormalizeLidarStampTime(rawPrimary, frameIndexHint: midIdx, inventFromIndex: false);
            samplesUsed++;
            EstimateXyShiftForOverlap(rawPrimary, scanLio, out double rigidShiftX, out double rigidShiftY);

            var rigidProbe = OverlapNearestXyRmse(
                rawPrimary, scanLio, maxSamples: 500, maxDistMeters: 2.0, rigidShiftX, rigidShiftY);
            msg(
                $"RAW×MRP deskew A/B sample mid={midIdx} scan_lio={Path.GetFileName(lazPath)} " +
                $"rawPts={rawPrimary.Count} scanPts={scanLio.Count} " +
                $"rigidOverlap={rigidProbe.Rmse:F3}m hit={rigidProbe.HitRate:P0} " +
                $"shift=({rigidShiftX:F2},{rigidShiftY:F2})");

            if (!rigidProbe.Valid)
            {
                msg($"RAW×MRP deskew A/B: mid={midIdx} overlap invalid — skip sample");
                continue;
            }

            samplesValid++;
            for (int c = 0; c < cands.Length; c++)
            {
                var (apply, inv, span, scale) = cands[c];
                OverlapScore score;
                if (!apply)
                {
                    score = rigidProbe;
                }
                else
                {
                    // Score without arc-guard; remesh still guards. Per-trial XY-shift.
                    var trial = CloneLocalExact(rawPrimary, rawPrimary.Name + "_ab");
                    if (!TryApplyDenseMrpDeskew(trial, mrpOnly, midIdx, inv, span, scale, imuAb, out _))
                        continue;
                    EstimateXyShiftForOverlap(trial, scanLio, out double sx, out double sy);
                    score = OverlapNearestXyRmse(
                        trial, scanLio, maxSamples: 500, maxDistMeters: 2.0, sx, sy);
                }

                if (!score.Valid)
                    continue;
                sumRmse[c] += score.Rmse;
                hitCount[c]++;
            }
        }

        if (samplesValid == 0)
        {
            msg(
                $"RAW×MRP deskew lock: A/B overlap invalid ({samplesUsed} samples) — " +
                "locked default forward×1.0 (no garbage rigid/inverse)");
            return DeskewLock.HdmSafeDefault with { Source = "default-ab-no-overlap" };
        }

        int bestC = -1;
        int bestFwdC = -1;
        double bestMean = double.PositiveInfinity;
        double rigidMean = double.PositiveInfinity;
        double bestFwdMean = double.PositiveInfinity;
        for (int c = 0; c < cands.Length; c++)
        {
            if (hitCount[c] == 0) continue;
            double mean = sumRmse[c] / hitCount[c];
            if (!cands[c].apply)
                rigidMean = mean;
            if (cands[c].apply && !cands[c].inv && mean < bestFwdMean)
            {
                bestFwdMean = mean;
                bestFwdC = c;
            }

            bool better = mean < bestMean * 0.999;
            // Prefer forward over inverse; always prefer any valid CT over rigid (0.8.68).
            if (!better && bestC >= 0 && cands[bestC].inv && !cands[c].inv && cands[c].apply
                && mean <= bestMean * 1.05)
                better = true;
            if (!better && bestC >= 0 && !cands[bestC].apply && cands[c].apply && !cands[c].inv
                && mean <= DeskewAbValidRmseMaxMeters)
                better = true;

            if (!better) continue;
            bestMean = mean;
            bestC = c;
        }

        if (bestC < 0)
        {
            msg("RAW×MRP deskew lock: no valid A/B candidate — locked default forward×1.0");
            return DeskewLock.HdmSafeDefault with { Source = "default-ab-invalid" };
        }

        var win = cands[bestC];
        var provisional = !win.apply
            ? DeskewLock.Rigid("scan_lio-A/B-session", rigidMean)
            : new DeskewLock(true, win.inv, win.span, win.scale, "scan_lio-A/B-session", bestMean);

        DeskewLock? bestFwd = bestFwdC >= 0
            ? new DeskewLock(
                true, false, cands[bestFwdC].span, cands[bestFwdC].scale,
                "scan_lio-A/B-session", bestFwdMean)
            : null;

        var locked = FinalizeDeskewLock(
            provisional, bestMean, rigidMean, bestFwd, "scan_lio-A/B-session");
        msg($"RAW×MRP deskew lock winner: {locked.Describe()} (valid={samplesValid}/{samplesUsed})");
        return locked;
    }

    /// <summary>
    /// 0.8.68/69: when any valid forward dense-CT scored on A/B, <b>always</b> lock HDM
    /// forward×1.0 over rigid (PC 0.8.67 rigidThin; 0.8.68 forceCT with wrong mid-halfScale×0.75).
    /// HDM <c>scan_lio</c> is deskewed; NN overlap understates smear. Rigid only if no CT scored.
    /// </summary>
    private static DeskewLock FinalizeDeskewLock(
        DeskewLock provisional,
        double bestRmse,
        double rigidRmse,
        DeskewLock? bestFwd,
        string sourcePrefix)
    {
        double bestFwdRmse = bestFwd?.MeanScanLioRmse ?? double.PositiveInfinity;

        // Inverse only with strong evidence; otherwise fall through to forward CT force.
        if (provisional.ApplyDeskew && provisional.InversePolarity)
        {
            bool strongInv = bestRmse <= DeskewAbValidRmseMaxMeters
                && bestRmse < 0.45
                && !double.IsInfinity(bestFwdRmse)
                && bestRmse < bestFwdRmse * 0.85;
            if (strongInv)
                return provisional with
                {
                    MotionScale = 1.0,
                    SpanSteps = 1,
                    Source = $"{sourcePrefix}-inv",
                    MeanScanLioRmse = bestRmse
                };
        }

        // Force valid forward CT ×1.0 (HDM First→Next; ignore A/B scale knobs).
        if (bestFwd is { } fwdForce && bestFwdRmse <= DeskewAbValidRmseMaxMeters)
        {
            string why = !provisional.ApplyDeskew ? "forceCT"
                : provisional.InversePolarity ? "forceCT-vsInv"
                : bestFwdRmse <= rigidRmse * 1.02 ? "CT"
                : "forceCT-near";
            return fwdForce with
            {
                MotionScale = 1.0,
                SpanSteps = 1,
                InversePolarity = false,
                Source = $"{sourcePrefix}-{why}"
            };
        }

        // No forward CT scored valid — HDM default forward×1.0 (never rigid mid smear).
        if (rigidRmse <= DeskewAbValidRmseMaxMeters || !double.IsInfinity(rigidRmse))
        {
            return DeskewLock.HdmSafeDefault with
            {
                Source = $"{sourcePrefix}-forceCT-default",
                MeanScanLioRmse = double.IsInfinity(rigidRmse) ? bestRmse : rigidRmse
            };
        }

        return DeskewLock.HdmSafeDefault with
        {
            Source = $"{sourcePrefix}-forceCT-fallback",
            MeanScanLioRmse = bestRmse
        };
    }

    /// <summary>
    /// Search nearby raw halves/frames for the window that best overlaps <paramref name="scanLio"/>
    /// (HDM cadence ≈ 2 parts/file). Falls back to index map if none overlap.
    /// </summary>
    private static PointCloudBuffer? MatchRawPrimaryToScanLio(
        IReadOnlyList<PointCloudBuffer> frames, int midIdx, int nMrp, PointCloudBuffer scanLio)
        => MatchRawPrimaryToScanLio(frames, midIdx, nMrp, scanLio, out _);

    private static PointCloudBuffer? MatchRawPrimaryToScanLio(
        IReadOnlyList<PointCloudBuffer> frames, int midIdx, int nMrp, PointCloudBuffer scanLio,
        out int sourceFrame,
        IReadOnlyList<double>? mrpPoseTimesSeconds = null)
    {
        sourceFrame = -1;
        if (frames.Count == 0 || nMrp < 1) return null;
        midIdx = Math.Clamp(midIdx, 0, nMrp - 1);

        if (TryCutPrimariesByMrpPoseTime(
                frames, mrpPoseTimesSeconds, nMrp, CancellationToken.None,
                out var cutWindows, out var cutSrc, out var cutMrp, out _))
        {
            for (int i = 0; i < cutWindows.Count; i++)
            {
                if (cutMrp[i] != midIdx || cutWindows[i].Count < 20) continue;
                sourceFrame = cutSrc[i];
                return cutWindows[i];
            }
        }

        int partsPer = frames.Count >= nMrp
            ? 1
            : Math.Max(2, (int)Math.Ceiling(nMrp / (double)frames.Count));
        int fi0 = frames.Count >= nMrp
            ? (nMrp <= 1 ? 0 : (int)Math.Round(midIdx * (frames.Count - 1) / (double)(nMrp - 1)))
            : midIdx / partsPer;
        fi0 = Math.Clamp(fi0, 0, frames.Count - 1);

        PointCloudBuffer? best = null;
        double bestRmse = double.PositiveInfinity;
        for (int dFi = -1; dFi <= 1; dFi++)
        {
            int fi = Math.Clamp(fi0 + dFi, 0, frames.Count - 1);
            var parts = partsPer <= 1
                ? new List<PointCloudBuffer> { frames[fi] }
                : LioSlamPipeline.SplitChunkIntoNPublic(frames[fi], partsPer);
            if (parts.Count == 0) continue;
            for (int p = 0; p < parts.Count; p++)
            {
                if (parts[p].Count < 20) continue;
                EstimateXyShiftForOverlap(parts[p], scanLio, out double sx, out double sy);
                var score = OverlapNearestXyRmse(
                    parts[p], scanLio, maxSamples: 350, maxDistMeters: 2.5, sx, sy);
                if (!score.Valid) continue;
                if (score.Rmse < bestRmse)
                {
                    bestRmse = score.Rmse;
                    best = parts[p];
                    sourceFrame = fi;
                }
            }
        }

        if (best is not null) return best;
        var picked = PickRawPrimaryForMrpMid(frames, midIdx, nMrp);
        sourceFrame = frames.Count >= nMrp
            ? (nMrp <= 1 ? 0 : (int)Math.Round(midIdx * (frames.Count - 1) / (double)(nMrp - 1)))
            : Math.Clamp(midIdx / Math.Max(2, (int)Math.Ceiling(nMrp / (double)frames.Count)), 0, frames.Count - 1);
        sourceFrame = Math.Clamp(sourceFrame, 0, frames.Count - 1);
        return picked;
    }

    /// <summary>Approximate raw primary window for MRP mid (HDM 2-parts/file or 1:1).</summary>
    private static PointCloudBuffer? PickRawPrimaryForMrpMid(
        IReadOnlyList<PointCloudBuffer> frames, int midIdx, int nMrp)
    {
        if (frames.Count == 0 || nMrp < 1) return null;
        midIdx = Math.Clamp(midIdx, 0, nMrp - 1);

        if (frames.Count >= nMrp)
        {
            int fi = nMrp <= 1 ? 0
                : (int)Math.Round(midIdx * (frames.Count - 1) / (double)(nMrp - 1));
            fi = Math.Clamp(fi, 0, frames.Count - 1);
            return frames[fi];
        }

        int partsPer = Math.Max(2, (int)Math.Ceiling(nMrp / (double)frames.Count));
        int fi2 = Math.Clamp(midIdx / partsPer, 0, frames.Count - 1);
        int part = midIdx % partsPer;
        var parts = LioSlamPipeline.SplitChunkIntoNPublic(frames[fi2], partsPer);
        if (parts.Count == 0) return frames[fi2];
        return parts[Math.Min(part, parts.Count - 1)];
    }

    /// <summary>
    /// 0.8.70: A/B-locked CT with IMU-dense intermediate traj when samples present.
    /// Soft arc-guard first; if rejected, still apply locked CT.
    /// </summary>
    private static DeskewApplyMode DeskewPrimaryWithLockedParams(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        DeskewLock lockParams,
        IReadOnlyList<ImuSample>? imuSamples = null)
    {
        midIdx = Math.Clamp(midIdx, 0, mrpPoses.Count - 1);
        if (!lockParams.ApplyDeskew
            || string.Equals(Environment.GetEnvironmentVariable("GEOAPP_REMESH_FORCE_RIGID"), "1", StringComparison.Ordinal))
            return DeskewApplyMode.Rigid;

        int n = cloud.Count;
        var sx = new float[n];
        var sy = new float[n];
        var sz = new float[n];
        for (int i = 0; i < n; i++)
        {
            sx[i] = cloud.X[i];
            sy[i] = cloud.Y[i];
            sz[i] = cloud.Z[i];
        }

        if (TryAcceptDenseDeskew(
                cloud, mrpPoses, midIdx, sx, sy, sz,
                lockParams.InversePolarity, lockParams.SpanSteps, lockParams.MotionScale, imuSamples,
                out bool usedImu))
        {
            return usedImu
                ? DeskewApplyMode.ImuDense
                : lockParams.InversePolarity
                    ? DeskewApplyMode.DenseInverse
                    : DeskewApplyMode.DenseForward;
        }

        RestoreXyz(cloud, sx, sy, sz);
        if (!TryApplyDenseMrpDeskew(
                cloud, mrpPoses, midIdx,
                lockParams.InversePolarity, lockParams.SpanSteps, lockParams.MotionScale, imuSamples,
                out usedImu))
        {
            RestoreXyz(cloud, sx, sy, sz);
            return DeskewApplyMode.Rigid;
        }

        if (cloud.Count == n)
        {
            MeanMaxDisplacement(sx, sy, sz, cloud, out double meanDisp, out double maxDisp);
            if (meanDisp > 25.0 || maxDisp > 60.0)
            {
                RestoreXyz(cloud, sx, sy, sz);
                return DeskewApplyMode.Rigid;
            }
        }

        return usedImu
            ? DeskewApplyMode.ImuDense
            : lockParams.InversePolarity
                ? DeskewApplyMode.DenseInverse
                : DeskewApplyMode.DenseForward;
    }

    private static bool TryAcceptDenseDeskew(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        float[] sx, float[] sy, float[] sz,
        bool inversePolarity,
        int spanSteps,
        double motionScale,
        IReadOnlyList<ImuSample>? imuSamples = null)
        => TryAcceptDenseDeskew(
            cloud, mrpPoses, midIdx, sx, sy, sz, inversePolarity, spanSteps, motionScale, imuSamples,
            out _);

    private static bool TryAcceptDenseDeskew(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        float[] sx, float[] sy, float[] sz,
        bool inversePolarity,
        int spanSteps,
        double motionScale,
        IReadOnlyList<ImuSample>? imuSamples,
        out bool usedImu)
    {
        usedImu = false;
        if (!TryApplyDenseMrpDeskew(
                cloud, mrpPoses, midIdx, inversePolarity, spanSteps, motionScale, imuSamples, out usedImu))
            return false;
        // 0.8.69: arc-guard vs HDM First→Next jump (not mid±span).
        int iPrev = midIdx < mrpPoses.Count - 1
            ? midIdx
            : Math.Max(0, midIdx - spanSteps);
        int iNext = midIdx < mrpPoses.Count - 1
            ? Math.Min(mrpPoses.Count - 1, midIdx + spanSteps)
            : midIdx;
        double jump = PoseJump(mrpPoses[iPrev], mrpPoses[iNext]);
        if (cloud.Count != sx.Length)
            return cloud.Count >= 20;
        MeanMaxDisplacement(sx, sy, sz, cloud, out double meanDisp, out double maxDisp);
        double meanCap = Math.Max(10.0, jump * 2.0);
        double maxCap = Math.Max(35.0, jump * 5.0);
        return meanDisp <= meanCap && maxDisp <= maxCap;
    }

    private static void RestoreXyz(PointCloudBuffer cloud, float[] sx, float[] sy, float[] sz)
    {
        int n = Math.Min(cloud.Count, sx.Length);
        for (int i = 0; i < n; i++)
        {
            cloud.X[i] = sx[i];
            cloud.Y[i] = sy[i];
            cloud.Z[i] = sz[i];
        }
    }

    /// <summary>
    /// Exact local-frame copy (XYZ + time + intensity). Do NOT use
    /// <see cref="PointCloudBuffer.CloneTransformed"/> — it re-bases Origin on the first
    /// world point and destroys sensor-local deskew geometry.
    /// </summary>
    private static PointCloudBuffer CloneLocalExact(PointCloudBuffer src, string name)
    {
        var dst = new PointCloudBuffer
        {
            Name = name,
            SourcePath = src.SourcePath,
            ScannerKind = src.ScannerKind
        };
        dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        dst.EnsureCapacity(src.Count);
        if (src.HasTime) dst.EnableTimeChannel();
        if (src.HasClassification) dst.EnableClassificationChannel();
        for (int i = 0; i < src.Count; i++)
        {
            dst.AddLocalPoint(
                src.X[i], src.Y[i], src.Z[i], src.Intensity[i],
                src.R[i], src.G[i], src.B[i],
                src.HasTime ? src.Time![i] : null,
                src.HasClassification ? src.Classification[i] : null);
        }
        dst.Trim();
        return dst;
    }

    private static void MeanMaxDisplacement(
        float[] sx, float[] sy, float[] sz, PointCloudBuffer after,
        out double meanDisp, out double maxDisp)
    {
        meanDisp = 0;
        maxDisp = 0;
        int n = Math.Min(sx.Length, after.Count);
        if (n == 0) return;
        int step = Math.Max(1, n / 4000);
        double acc = 0;
        int c = 0;
        for (int i = 0; i < n; i += step)
        {
            double dx = after.X[i] - sx[i], dy = after.Y[i] - sy[i], dz = after.Z[i] - sz[i];
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            acc += d;
            if (d > maxDisp) maxDisp = d;
            c++;
        }
        meanDisp = c > 0 ? acc / c : 0;
    }

    /// <summary>HDM step1: point→pose only when <c>|t − t_pose| ≤ 0.01 s</c>.</summary>
    private const double HdmIndexPoseMaxDtSeconds = 0.01;

    /// <summary>
    /// HDM/Będkowski deskew (0.8.73): lidar+IMU on the LiDAR clock in seconds.
    /// IMU-dense = Madgwick 6DoF AHRS, hard |Δt|≤0.01, drop unmatched.
    /// Fallback First→Next is SLERP+linear translation and is not IMU-dense.
    /// Keep native point stamps when they already hit IMU poses within 0.01 s;
    /// HDM <c>use_uniform_point_timestamps</c> only if native |Δt| misses.
    /// Clip IMU to the primary window — do not stretch a 20 s file onto a slice.
    /// </summary>
    private static bool TryApplyDenseMrpDeskew(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        bool inversePolarity,
        out bool usedImu)
        => TryApplyDenseMrpDeskew(
            cloud, mrpPoses, midIdx, inversePolarity, spanSteps: 1, motionScale: 1.0,
            imuSamples: null, out usedImu);

    private static bool TryApplyDenseMrpDeskew(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        bool inversePolarity,
        int spanSteps,
        double motionScale,
        IReadOnlyList<ImuSample>? imuSamples,
        out bool usedImu)
    {
        usedImu = false;
        if (cloud is null || cloud.Count < 20 || mrpPoses.Count < 2) return false;
        midIdx = Math.Clamp(midIdx, 0, mrpPoses.Count - 1);
        _ = motionScale;
        spanSteps = Math.Clamp(spanSteps, 1, 3);

        DropRemeshPointsWithoutGpsTime(cloud);
        NormalizeLidarStampTime(cloud, frameIndexHint: midIdx, inventFromIndex: false);
        if (!cloud.HasTime || cloud.Time is null) return false;
        if (!TryTimeSpan(cloud, out double tMin, out double span) || span < 1e-12) return false;

        if (!TryResolveChunkSpan(mrpPoses, midIdx, spanSteps, out int iPrev, out int iNext, out var poseRef))
            return false;

        double tMax = tMin + span;
        var native = CloneLocalExact(cloud, cloud.Name);

        void RestoreNative() => cloud.ReplaceContentsFrom(native);

        // IMU-dense AHRS when samples exist — including inverse A/B (do not silently disable).
        if (imuSamples is { Count: >= 8 }
            && TryBuildImuAnchoredIntermediateTraj(
                imuSamples, poseRef, mrpPoses[iNext], tMin, tMax,
                out var imuPoses, out var imuTimes))
        {
            if (TryAssignIndexPoseDeskew(
                    cloud, poseRef, imuPoses, imuTimes, inversePolarity,
                    hardIndexPose: true, dropUnmatched: true))
            {
                usedImu = true;
                return true;
            }
            RestoreNative();
            ApplyUniformPointTimestampsHdm(cloud, tMin, tMax);
            if (TryAssignIndexPoseDeskew(
                    cloud, poseRef, imuPoses, imuTimes, inversePolarity,
                    hardIndexPose: true, dropUnmatched: true))
            {
                usedImu = true;
                return true;
            }
            RestoreNative();
        }

        // Fallback: First→Next SLERP + linear translation. Not IMU-dense.
        const int subdiv = 64;
        var chain = new List<PointCloudIcp.RigidTransform>((iNext - iPrev) * subdiv + 1);
        var times = new List<double>((iNext - iPrev) * subdiv + 1);
        for (int s = iPrev; s < iNext; s++)
        {
            for (int k = 0; k < subdiv; k++)
            {
                double uSeg = k / (double)subdiv;
                double uGlobal = ((s - iPrev) + uSeg) / (iNext - iPrev);
                chain.Add(DeskewAhrs.SlerpRigid(mrpPoses[s], mrpPoses[s + 1], uSeg));
                times.Add(tMin + uGlobal * span);
            }
        }
        chain.Add(mrpPoses[iNext]);
        times.Add(tMax);
        RestoreNative();
        if (TryAssignIndexPoseDeskew(
                cloud, poseRef, chain, times, inversePolarity,
                hardIndexPose: false, dropUnmatched: false))
            return true;
        RestoreNative();
        ApplyUniformPointTimestampsHdm(cloud, tMin, tMax);
        return TryAssignIndexPoseDeskew(
            cloud, poseRef, chain, times, inversePolarity,
            hardIndexPose: false, dropUnmatched: false);
    }

    private static List<ImuSample>? MapPublicImu(
        IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>? imu)
    {
        if (imu is null || imu.Count < 8) return null;
        var samples = new List<ImuSample>(imu.Count);
        foreach (var s in imu)
            samples.Add(new ImuSample(s.T, s.Ax, s.Ay, s.Az, s.Gx, s.Gy, s.Gz));
        return samples;
    }

    private static void RestoreTimes(PointCloudBuffer cloud, double[] nativeTimes)
    {
        if (cloud.Time is null) return;
        int n = Math.Min(cloud.Count, nativeTimes.Length);
        for (int i = 0; i < n; i++)
            cloud.Time[i] = nativeTimes[i];
    }

    /// <summary>
    /// HDM <c>use_uniform_point_timestamps</c>: re-space point times across the window
    /// (<c>ts_begin + pp * (end-begin)/N</c>). Used only when native |Δt|≤0.01 misses.
    /// </summary>
    private static void ApplyUniformPointTimestampsHdm(
        PointCloudBuffer cloud, double tBegin, double tEnd)
    {
        if (cloud.Count < 2 || cloud.Time is null) return;
        double span = tEnd - tBegin;
        if (span < 1e-12) return;
        int n = cloud.Count;
        double tsStep = span / n;
        for (int i = 0; i < n; i++)
            cloud.Time[i] = tBegin + i * tsStep;
    }

    private static bool TryResolveChunkSpan(
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int midIdx,
        int spanSteps,
        out int iPrev,
        out int iNext,
        out PointCloudIcp.RigidTransform poseRef)
    {
        poseRef = mrpPoses[midIdx];
        if (midIdx < mrpPoses.Count - 1)
        {
            iPrev = midIdx;
            iNext = Math.Min(mrpPoses.Count - 1, midIdx + spanSteps);
        }
        else
        {
            iPrev = Math.Max(0, midIdx - spanSteps);
            iNext = midIdx;
        }
        if (iPrev == iNext)
            return false;
        double jumpOne = PoseJump(mrpPoses[iPrev], mrpPoses[iNext]) / Math.Max(1, iNext - iPrev);
        return jumpOne >= 0.03 && jumpOne <= 25.0;
    }

    /// <summary>
    /// Madgwick 6DoF AHRS intermediate traj, anchored at <paramref name="poseRef"/>.
    /// Orientation from AHRS; translation inside the window from IMU accel (gravity removed),
    /// still pinned to MRP <paramref name="poseRef"/> / <paramref name="poseNext"/> at the ends.
    /// End is checked against <paramref name="poseNext"/>; no 0.15–4 scale warp.
    /// Keep native LiDAR-clock seconds when they overlap the cloud window.
    /// </summary>
    private static bool TryBuildImuAnchoredIntermediateTraj(
        IReadOnlyList<ImuSample> imuSamples,
        PointCloudIcp.RigidTransform poseRef,
        PointCloudIcp.RigidTransform poseNext,
        double tCloudMin,
        double tCloudMax,
        out List<PointCloudIcp.RigidTransform> poses,
        out List<double> times)
    {
        poses = new List<PointCloudIcp.RigidTransform>();
        times = new List<double>();
        LastImuDenseTranslation = "";
        if (imuSamples.Count < 8 || tCloudMax <= tCloudMin) return false;

        double timeScale = DetectImuTimeScaleToSeconds(imuSamples);
        var imuSec = new double[imuSamples.Count];
        for (int i = 0; i < imuSamples.Count; i++)
            imuSec[i] = imuSamples[i].T * timeScale;

        double imuT0 = imuSec[0], imuT1 = imuSec[^1];
        double imuSpan = imuT1 - imuT0;
        double cloudSpan = tCloudMax - tCloudMin;
        const double pad = 0.05;
        bool nativeOverlap = imuSpan > 1e-6
            && !(imuT1 < tCloudMin - 1.0 || imuT0 > tCloudMax + 1.0);

        // Native overlap only. Offset / stretch remap is not a shared clock.
        LastImuClockPolicy = nativeOverlap ? "native-overlap" : "rejected-no-native-overlap";
        if (!nativeOverlap)
            return false;

        var window = new List<ImuSample>(imuSamples.Count);
        var windowT = new List<double>(imuSamples.Count);
        for (int i = 0; i < imuSamples.Count; i++)
        {
            double tNative = imuSec[i];
            if (tNative < tCloudMin - pad || tNative > tCloudMax + pad)
                continue;
            window.Add(imuSamples[i]);
            windowT.Add(tNative);
        }
        if (window.Count < 8) return false;

        int biasN = Math.Clamp(window.Count / 10, 4, 24);
        double bGx = 0, bGy = 0, bGz = 0;
        double gAx = 0, gAy = 0, gAz = 0;
        for (int i = 0; i < biasN; i++)
        {
            bGx += window[i].Gx; bGy += window[i].Gy; bGz += window[i].Gz;
            gAx += window[i].Ax; gAy += window[i].Ay; gAz += window[i].Az;
        }
        bGx /= biasN; bGy /= biasN; bGz /= biasN;
        gAx /= biasN; gAy /= biasN; gAz /= biasN;
        double gMag = Math.Sqrt(gAx * gAx + gAy * gAy + gAz * gAz);
        double accelToG = gMag > 3.0 ? 1.0 / 9.80665 : 1.0;
        double gyroBiasMag = Math.Sqrt(bGx * bGx + bGy * bGy + bGz * bGz);
        if (gyroBiasMag > 0.05)
        {
            bGx = 0; bGy = 0; bGz = 0;
        }

        var q = DeskewAhrs.FromRigid(poseRef);
        const double madgwickBeta = 0.08;
        const double gMs2 = 9.80665;
        var qHist = new List<DeskewAhrs.Quat>(window.Count) { q };
        var tHist = new List<double>(window.Count) { windowT[0] };
        var px = new List<double>(window.Count) { poseRef.Tx };
        var py = new List<double>(window.Count) { poseRef.Ty };
        var pz = new List<double>(window.Count) { poseRef.Tz };

        double vSpan = cloudSpan > 1e-9 ? cloudSpan : Math.Max(1e-9, windowT[^1] - windowT[0]);
        double vx = (poseNext.Tx - poseRef.Tx) / vSpan;
        double vy = (poseNext.Ty - poseRef.Ty) / vSpan;
        double vz = (poseNext.Tz - poseRef.Tz) / vSpan;
        double x = poseRef.Tx, y = poseRef.Ty, z = poseRef.Tz;

        for (int i = 1; i < window.Count; i++)
        {
            double dt = windowT[i] - windowT[i - 1];
            // Gap / duplicate stamp: fall back to the active Mid-360 IMU period (5 ms @ 200 Hz).
            if (dt <= 0 || dt > 0.05) dt = ScannerSensorProfiles.ActiveContinuous.ImuDtSeconds;
            double gx = window[i].Gx - bGx;
            double gy = window[i].Gy - bGy;
            double gz = window[i].Gz - bGz;
            double ax = window[i].Ax * accelToG;
            double ay = window[i].Ay * accelToG;
            double az = window[i].Az * accelToG;
            // Linear acceleration is not gravity: drop the accel correction so AHRS is not tilted.
            double aMagG = Math.Sqrt(ax * ax + ay * ay + az * az);
            double betaUse = Math.Abs(aMagG - 1.0) > 0.02 ? 0.0 : madgwickBeta;
            q = DeskewAhrs.MadgwickUpdate(q, gx, gy, gz, ax, ay, az, dt, betaUse);

            var rot = DeskewAhrs.ToRigid(q, 0, 0, 0);
            double awx = (rot.R00 * ax + rot.R01 * ay + rot.R02 * az) * gMs2;
            double awy = (rot.R10 * ax + rot.R11 * ay + rot.R12 * az) * gMs2;
            double awz = (rot.R20 * ax + rot.R21 * ay + rot.R22 * az) * gMs2 - gMs2;
            vx += awx * dt;
            vy += awy * dt;
            vz += awz * dt;
            x += vx * dt;
            y += vy * dt;
            z += vz * dt;

            qHist.Add(q);
            tHist.Add(windowT[i]);
            px.Add(x);
            py.Add(y);
            pz.Add(z);
        }
        if (qHist.Count < 8) return false;

        // poseRef / poseNext sit on the lidar window [tCloudMin, tCloudMax], not on the IMU pad.
        InterpIntegratedXyz(tHist, px, py, pz, tCloudMin, out double pMinX, out double pMinY, out double pMinZ);
        InterpIntegratedXyz(tHist, px, py, pz, tCloudMax, out double pMaxX, out double pMaxY, out double pMaxZ);
        double r0x = poseRef.Tx - pMinX, r0y = poseRef.Ty - pMinY, r0z = poseRef.Tz - pMinZ;
        double r1x = poseNext.Tx - pMaxX, r1y = poseNext.Ty - pMaxY, r1z = poseNext.Tz - pMaxZ;
        double winSpan = Math.Max(1e-12, cloudSpan);
        for (int i = 0; i < qHist.Count; i++)
        {
            double u = Math.Clamp((tHist[i] - tCloudMin) / winSpan, 0.0, 1.0);
            double tx = px[i] + r0x * (1.0 - u) + r1x * u;
            double ty = py[i] + r0y * (1.0 - u) + r1y * u;
            double tz = pz[i] + r0z * (1.0 - u) + r1z * u;
            poses.Add(DeskewAhrs.ToRigid(qHist[i], tx, ty, tz));
            times.Add(tHist[i]);
        }
        LastImuDenseTranslation = "imu-accel-anchored";
        if (poses.Count < 8) return false;

        var end = poses[^1];
        double endTrans = Math.Sqrt(
            (end.Tx - poseNext.Tx) * (end.Tx - poseNext.Tx)
            + (end.Ty - poseNext.Ty) * (end.Ty - poseNext.Ty)
            + (end.Tz - poseNext.Tz) * (end.Tz - poseNext.Tz));
        double endRotDeg = DeskewAhrs.RotationAngleRad(end, poseNext) * 180.0 / Math.PI;
        double jump = Math.Max(1e-6, PoseJump(poseRef, poseNext));
        double scale = jump > 1e-9 ? (PoseJump(poseRef, end) / jump) : 1.0;
        LastAhrsEndCheck = (scale, endTrans, endRotDeg);
        // End miss vs next MRP: reject IMU-dense on this window; caller falls back to First→Next.
        if (Math.Abs(scale - 1.0) > 0.12 || endTrans > 0.35 || endRotDeg > 12.0)
        {
            LastAhrsRejected = true;
            LastDeskewFallbackReason =
                $"IMU-dense odrzucony: koniec AHRS mija następną MRP scale={scale:F3} Δt={endTrans:F3}m ΔR={endRotDeg:F2}° → First→Next";
            System.Diagnostics.Debug.WriteLine(LastDeskewFallbackReason);
            poses = new List<PointCloudIcp.RigidTransform>();
            times = new List<double>();
            return false;
        }
        LastAhrsRejected = false;
        LastDeskewFallbackReason = "";
        return true;
    }

    private static void InterpIntegratedXyz(
        IReadOnlyList<double> times,
        IReadOnlyList<double> px,
        IReadOnlyList<double> py,
        IReadOnlyList<double> pz,
        double t,
        out double x,
        out double y,
        out double z)
    {
        int n = times.Count;
        if (n == 0)
        {
            x = y = z = 0;
            return;
        }
        if (t <= times[0] || n == 1)
        {
            x = px[0]; y = py[0]; z = pz[0];
            return;
        }
        if (t >= times[n - 1])
        {
            x = px[n - 1]; y = py[n - 1]; z = pz[n - 1];
            return;
        }
        int i = 1;
        while (i < n && times[i] < t) i++;
        int i0 = i - 1;
        double den = times[i] - times[i0];
        double u = den > 1e-15 ? (t - times[i0]) / den : 0.0;
        x = px[i0] + (px[i] - px[i0]) * u;
        y = py[i0] + (py[i] - py[i0]) * u;
        z = pz[i0] + (pz[i] - pz[i0]) * u;
    }

    /// <summary>Last AHRS end-vs-next-MRP check (CI / diagnostics).</summary>
    public static (double Scale, double TransMeters, double RotDeg) LastAhrsEndCheck { get; private set; }
    public static bool LastAhrsRejected { get; private set; }
    public static string LastDeskewFallbackReason { get; private set; } = "";
    public static string LastImuClockPolicy { get; private set; } = "";
    public static string LastImuDenseTranslation { get; private set; } = "";

    /// <summary>CI: IMU-dense intermediate traj (AHRS rotation + accel translation, MRP-anchored).</summary>
    public static bool TryBuildImuAnchoredIntermediateTrajPublic(
        IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)> imu,
        PointCloudIcp.RigidTransform poseRef,
        PointCloudIcp.RigidTransform poseNext,
        double tCloudMin,
        double tCloudMax,
        out List<PointCloudIcp.RigidTransform> poses,
        out List<double> times)
    {
        poses = new List<PointCloudIcp.RigidTransform>();
        times = new List<double>();
        var samples = MapPublicImu(imu);
        if (samples is null) return false;
        return TryBuildImuAnchoredIntermediateTraj(
            samples, poseRef, poseNext, tCloudMin, tCloudMax, out poses, out times);
    }

    /// <summary>
    /// HDM index_pose: last traj stamp at or before the point, <c>|Δt|≤0.01 s</c>.
    /// IMU-dense: hard 0.01 s, drop unmatched, no neighbor interpolation.
    /// First→Next fallback may SLERP neighbors and is not IMU-dense.
    /// </summary>
    private static bool TryAssignIndexPoseDeskew(
        PointCloudBuffer cloud,
        PointCloudIcp.RigidTransform poseRef,
        IReadOnlyList<PointCloudIcp.RigidTransform> trajPoses,
        IReadOnlyList<double> trajTimes,
        bool inversePolarity,
        bool hardIndexPose,
        bool dropUnmatched)
    {
        if (trajPoses.Count < 2 || trajPoses.Count != trajTimes.Count || cloud.Time is null)
            return false;
        if (!TryTimeSpan(cloud, out _, out double span) || span < 1e-12) return false;

        double trajSpan = trajTimes[^1] - trajTimes[0];
        double meanTrajDt = Math.Abs(trajSpan) / Math.Max(1, trajTimes.Count - 1);
        double maxDt = hardIndexPose
            ? HdmIndexPoseMaxDtSeconds
            : Math.Max(HdmIndexPoseMaxDtSeconds, meanTrajDt * 0.55);

        int n0 = cloud.Count;
        int hardMatched = 0, dropped = 0, lerped = 0;
        var keep = dropUnmatched ? new bool[n0] : null;
        for (int i = 0; i < n0; i++)
        {
            double t = cloud.Time[i];
            int k = FindLastTrajIndexAtOrBefore(trajTimes, t);
            bool matched = k >= 0 && Math.Abs(trajTimes[k] - t) <= maxDt;
            PointCloudIcp.RigidTransform poseU;
            if (matched)
            {
                hardMatched++;
                poseU = trajPoses[k];
                if (keep is not null) keep[i] = true;
            }
            else if (hardIndexPose || k < 0)
            {
                dropped++;
                if (keep is not null) keep[i] = false;
                continue;
            }
            else
            {
                int k0 = k;
                int k1 = Math.Min(trajTimes.Count - 1, k + 1);
                double den = trajTimes[k1] - trajTimes[k0];
                double u = den > 1e-15 ? Math.Clamp((t - trajTimes[k0]) / den, 0.0, 1.0) : 0.0;
                poseU = DeskewAhrs.SlerpRigid(trajPoses[k0], trajPoses[k1], u);
                lerped++;
            }

            if (!inversePolarity)
            {
                poseU.Apply(cloud.X[i], cloud.Y[i], cloud.Z[i], out double wx, out double wy, out double wz);
                InverseApplyRigid(poseRef, wx, wy, wz, out double lx, out double ly, out double lz);
                cloud.X[i] = (float)lx;
                cloud.Y[i] = (float)ly;
                cloud.Z[i] = (float)lz;
            }
            else
            {
                poseRef.Apply(cloud.X[i], cloud.Y[i], cloud.Z[i], out double wx, out double wy, out double wz);
                InverseApplyRigid(poseU, wx, wy, wz, out double lx, out double ly, out double lz);
                cloud.X[i] = (float)lx;
                cloud.Y[i] = (float)ly;
                cloud.Z[i] = (float)lz;
            }
        }

        LastDeskewAssignStats = new DeskewAssignStats(
            hardMatched, dropped, lerped, hardIndexPose, hardIndexPose, maxDt,
            hardIndexPose ? "imu-dense" : "first-next-slerp");

        bool ok = hardMatched >= Math.Max(20, (n0 * 7) / 10);
        if (ok && dropUnmatched && keep is not null && dropped > 0)
            cloud.KeepByMask(keep);
        return ok && cloud.Count >= 20;
    }

    private static int FindNearestTrajIndex(IReadOnlyList<double> times, double t)
    {
        int n = times.Count;
        if (n == 0) return -1;
        int lo = 0, hi = n - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (times[mid] < t) lo = mid + 1;
            else hi = mid;
        }
        int i = lo;
        if (i > 0 && Math.Abs(times[i - 1] - t) <= Math.Abs(times[i] - t))
            i--;
        return i;
    }

    /// <summary>HDM <c>upper_bound − 1</c>: last pose at or before <paramref name="t"/>.</summary>
    private static int FindLastTrajIndexAtOrBefore(IReadOnlyList<double> times, double t)
    {
        int n = times.Count;
        if (n == 0) return -1;
        if (t + 1e-15 < times[0]) return -1;
        int lo = 0, hi = n;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (times[mid] <= t) lo = mid + 1;
            else hi = mid;
        }
        return lo - 1;
    }

    /// <summary>Legacy IMU local undistort (subtract Δ·α) — fallback when MRP deskew rejects.</summary>
    private static bool TryApplyImuLocalDeskew(PointCloudBuffer cloud, PointCloudIcp.RigidTransform delta)
    {
        if (cloud.Count < 40 || !cloud.HasTime || cloud.Time is null) return false;
        if (!TryTimeSpan(cloud, out double tMin, out double span) || span < 1e-12) return false;
        double tMid = tMin + 0.5 * span;
        for (int i = 0; i < cloud.Count; i++)
        {
            double alpha = (cloud.Time[i] - tMid) / span;
            double x = cloud.X[i] - delta.Tx * alpha;
            double y = cloud.Y[i] - delta.Ty * alpha;
            double z = cloud.Z[i] - delta.Tz * alpha * 0.5;
            double yaw = -delta.Yaw * alpha;
            double c = Math.Cos(yaw), s = Math.Sin(yaw);
            cloud.X[i] = (float)(c * x - s * y);
            cloud.Y[i] = (float)(s * x + c * y);
            cloud.Z[i] = (float)z;
        }
        return true;
    }

    /// <summary>
    /// HDM working clock = seconds on the LiDAR clock. Raw Mandeye <c>gps_time</c> is already
    /// seconds; <c>scan_lio</c> stores nanoseconds. Convert, then keep stamps unless missing.
    /// </summary>
    private static void NormalizeLidarStampTime(
        PointCloudBuffer cloud, int frameIndexHint = 0, bool inventFromIndex = true)
    {
        if (cloud.Count < 2) return;
        if (!cloud.HasTime || cloud.Time is null)
        {
            if (!inventFromIndex) return;
            cloud.EnableTimeChannel();
            for (int i = 0; i < cloud.Count; i++)
                cloud.Time![i] = frameIndexHint + i / (double)Math.Max(1, cloud.Count - 1);
            return;
        }

        var stampView = new double[cloud.Count];
        for (int i = 0; i < cloud.Count; i++)
            stampView[i] = cloud.Time[i];
        double scale = DetectLidarStampScaleToSeconds(stampView);
        if (Math.Abs(scale - 1.0) > 1e-15)
        {
            for (int i = 0; i < cloud.Count; i++)
                cloud.Time[i] *= scale;
        }

        if (!TryTimeSpan(cloud, out _, out double span) || span < 1e-9)
        {
            if (!inventFromIndex) return;
            for (int i = 0; i < cloud.Count; i++)
                cloud.Time[i] = frameIndexHint + i / (double)Math.Max(1, cloud.Count - 1);
            return;
        }
        // Keep real GPS seconds even if a few packets invert; rewrite only when the
        // span is not a plausible scan window (index rewrite would break IMU |Δt|).
        if (span >= 0.001 && span <= 120.0)
            return;

        int inversions = 0;
        int checks = Math.Min(cloud.Count - 1, 4000);
        int step = Math.Max(1, (cloud.Count - 1) / checks);
        for (int i = 0; i + step < cloud.Count; i += step)
        {
            if (cloud.Time[i + step] + 1e-15 < cloud.Time[i])
                inversions++;
        }
        if (inversions > checks / 5)
        {
            if (!inventFromIndex) return;
            for (int i = 0; i < cloud.Count; i++)
                cloud.Time[i] = frameIndexHint + i / (double)Math.Max(1, cloud.Count - 1);
        }
    }

    /// <summary>
    /// Remesh RAW×MRP: drop points with missing / non-finite / gps_time==0 stamps.
    /// Do not invent time from the point index (HDM skips those returns).
    /// </summary>
    private static void DropRemeshPointsWithoutGpsTime(PointCloudBuffer cloud)
    {
        if (cloud is null || cloud.Count == 0) return;
        if (!cloud.HasTime || cloud.Time is null)
        {
            cloud.KeepByMask(new bool[cloud.Count]);
            return;
        }
        int n = cloud.Count;
        double tMinNz = double.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            double t = cloud.Time[i];
            if (!double.IsFinite(t) || t == 0.0) continue;
            if (t < tMinNz) tMinNz = t;
        }
        // gps_time==0 is a missing-stamp sentinel when the live clock sits away from 0.
        // A window that actually starts at t=0 (synthetic / boot) keeps that first stamp.
        bool zeroIsMissing = double.IsFinite(tMinNz) && tMinNz > 0.05;
        var keep = new bool[n];
        int kept = 0;
        for (int i = 0; i < n; i++)
        {
            double t = cloud.Time[i];
            bool ok = double.IsFinite(t) && (t != 0.0 || !zeroIsMissing);
            keep[i] = ok;
            if (ok) kept++;
        }
        if (kept != n)
            cloud.KeepByMask(keep);
    }

    /// <summary>CI: remesh path drops gps_time==0 / missing stamps instead of inventing index time.</summary>
    public static void DropRemeshPointsWithoutGpsTimePublic(PointCloudBuffer cloud) =>
        DropRemeshPointsWithoutGpsTime(cloud);

    /// <summary>
    /// Drop returns whose stamp is outside the dense trajectory span.
    /// A moving scanner cannot deskew a point that has no pose.
    /// </summary>
    private static void DropPointsOutsideTimeCoverage(PointCloudBuffer cloud, double tMin, double tMax)
    {
        if (cloud is null || cloud.Count == 0 || !cloud.HasTime || cloud.Time is null)
            return;
        if (!(tMax >= tMin) || !double.IsFinite(tMin) || !double.IsFinite(tMax))
            return;
        int n = cloud.Count;
        var keep = new bool[n];
        int kept = 0;
        for (int i = 0; i < n; i++)
        {
            double t = cloud.Time[i];
            bool ok = double.IsFinite(t) && t >= tMin && t <= tMax;
            keep[i] = ok;
            if (ok) kept++;
        }
        if (kept != n)
            cloud.KeepByMask(keep);
    }

    /// <summary>CI: remesh keeps only stamps covered by the dense trajectory.</summary>
    public static void DropPointsOutsideTimeCoveragePublic(PointCloudBuffer cloud, double tMin, double tMax) =>
        DropPointsOutsideTimeCoverage(cloud, tMin, tMax);

    private static bool TryDenseTrajectoryCoverage(
        IReadOnlyList<DenseLocalTrajectory?>? denseLocal,
        out double tMin,
        out double tMax)
    {
        tMin = double.PositiveInfinity;
        tMax = double.NegativeInfinity;
        if (denseLocal is null) return false;
        for (int i = 0; i < denseLocal.Count; i++)
        {
            var traj = denseLocal[i];
            if (traj is null || traj.Times.Length < 1) continue;
            if (traj.Times[0] < tMin) tMin = traj.Times[0];
            if (traj.Times[^1] > tMax) tMax = traj.Times[^1];
        }
        return double.IsFinite(tMin) && double.IsFinite(tMax) && tMax >= tMin;
    }

    private static bool TryTimeSpan(PointCloudBuffer cloud, out double tMin, out double span)
    {
        tMin = 0;
        span = 0;
        if (!cloud.HasTime || cloud.Time is null || cloud.Count < 2) return false;
        tMin = cloud.Time[0];
        double tMax = cloud.Time[0];
        for (int i = 1; i < cloud.Count; i++)
        {
            double t = cloud.Time[i];
            if (t < tMin) tMin = t;
            if (t > tMax) tMax = t;
        }
        span = tMax - tMin;
        return true;
    }

    private static double LocalXyRms(PointCloudBuffer cloud)
    {
        if (cloud.Count < 4) return 0;
        int n = cloud.Count;
        int step = Math.Max(1, n / 4000);
        double sx = 0, sy = 0;
        int c = 0;
        for (int i = 0; i < n; i += step)
        {
            sx += cloud.X[i];
            sy += cloud.Y[i];
            c++;
        }
        if (c < 2) return 0;
        double mx = sx / c, my = sy / c;
        double acc = 0;
        for (int i = 0; i < n; i += step)
        {
            double dx = cloud.X[i] - mx, dy = cloud.Y[i] - my;
            acc += dx * dx + dy * dy;
        }
        return Math.Sqrt(acc / c);
    }

    private readonly record struct OverlapScore(double Rmse, double HitRate, bool Valid);

    /// <summary>
    /// World-frame (Origin+local) NN overlap RMSE with max-distance gate.
    /// Optional XY shift aligns LAZ Origin rebases before scoring (0.8.66).
    /// </summary>
    private static OverlapScore OverlapNearestXyRmse(
        PointCloudBuffer a,
        PointCloudBuffer b,
        int maxSamples,
        double maxDistMeters,
        double shiftX = 0,
        double shiftY = 0)
    {
        if (a.Count < 4 || b.Count < 4)
            return new OverlapScore(double.PositiveInfinity, 0, false);

        double maxD2 = maxDistMeters * maxDistMeters;
        int stepA = Math.Max(1, a.Count / Math.Max(1, maxSamples));
        int stepB = Math.Max(1, b.Count / 8000);
        double acc = 0;
        int hits = 0;
        int samples = 0;
        for (int i = 0; i < a.Count; i += stepA)
        {
            samples++;
            double ax = a.OriginX + a.X[i] + shiftX;
            double ay = a.OriginY + a.Y[i] + shiftY;
            double best = double.PositiveInfinity;
            for (int j = 0; j < b.Count; j += stepB)
            {
                double bx = b.OriginX + b.X[j];
                double by = b.OriginY + b.Y[j];
                double dx = ax - bx, dy = ay - by;
                double d2 = dx * dx + dy * dy;
                if (d2 < best) best = d2;
            }
            if (best <= maxD2)
            {
                acc += best;
                hits++;
            }
        }

        if (samples < 8)
            return new OverlapScore(double.PositiveInfinity, 0, false);
        double hitRate = hits / (double)samples;
        // Require enough overlapping surface; else metric is garbage (PC 0.8.65 meters-scale).
        if (hitRate < 0.35 || hits < 20)
            return new OverlapScore(
                hits > 0 ? Math.Sqrt(acc / hits) : double.PositiveInfinity,
                hitRate,
                Valid: false);
        return new OverlapScore(Math.Sqrt(acc / hits), hitRate, Valid: true);
    }

    /// <summary>
    /// XY offset aligning <paramref name="a"/> onto <paramref name="b"/> in world frame
    /// (cancels AddWorldPoint Origin rebase). Prefer median NN; fall back to centroid delta.
    /// </summary>
    private static void EstimateXyShiftForOverlap(
        PointCloudBuffer a, PointCloudBuffer b, out double shiftX, out double shiftY)
    {
        shiftX = 0;
        shiftY = 0;
        if (a.Count < 20 || b.Count < 20) return;

        WorldXyCentroid(a, out double acx, out double acy);
        WorldXyCentroid(b, out double bcx, out double bcy);
        double centroidSx = bcx - acx;
        double centroidSy = bcy - acy;

        int stepA = Math.Max(1, a.Count / 250);
        int stepB = Math.Max(1, b.Count / 6000);
        var dxs = new List<double>(256);
        var dys = new List<double>(256);
        // Seed search around centroid delta so Origin-rebased clouds still pair.
        const double maxPair = 12.0;
        double maxPair2 = maxPair * maxPair;
        for (int i = 0; i < a.Count && dxs.Count < 250; i += stepA)
        {
            double ax = a.OriginX + a.X[i] + centroidSx;
            double ay = a.OriginY + a.Y[i] + centroidSy;
            double best = double.PositiveInfinity;
            double bdx = 0, bdy = 0;
            for (int j = 0; j < b.Count; j += stepB)
            {
                double bx = b.OriginX + b.X[j];
                double by = b.OriginY + b.Y[j];
                double dx = bx - ax, dy = by - ay;
                double d2 = dx * dx + dy * dy;
                if (d2 < best)
                {
                    best = d2;
                    // Full shift = centroid seed + residual NN offset.
                    bdx = centroidSx + dx;
                    bdy = centroidSy + dy;
                }
            }
            if (best <= maxPair2)
            {
                dxs.Add(bdx);
                dys.Add(bdy);
            }
        }

        if (dxs.Count < 16)
        {
            shiftX = centroidSx;
            shiftY = centroidSy;
            return;
        }
        dxs.Sort();
        dys.Sort();
        shiftX = dxs[dxs.Count / 2];
        shiftY = dys[dys.Count / 2];
    }

    private static void WorldXyCentroid(PointCloudBuffer cloud, out double cx, out double cy)
    {
        cx = 0;
        cy = 0;
        if (cloud.Count == 0) return;
        int step = Math.Max(1, cloud.Count / 2000);
        double sx = 0, sy = 0;
        int n = 0;
        for (int i = 0; i < cloud.Count; i += step)
        {
            sx += cloud.OriginX + cloud.X[i];
            sy += cloud.OriginY + cloud.Y[i];
            n++;
        }
        if (n == 0) return;
        cx = sx / n;
        cy = sy / n;
    }

    /// <summary>Legacy helper — world-frame ungated RMSE (diagnostics).</summary>
    private static double MeanNearestXyRmse(PointCloudBuffer a, PointCloudBuffer b, int maxSamples)
    {
        var s = OverlapNearestXyRmse(a, b, maxSamples, maxDistMeters: 50.0);
        return s.Rmse;
    }

    private static void CopyXyzFrom(PointCloudBuffer src, PointCloudBuffer dst)
    {
        int n = Math.Min(src.Count, dst.Count);
        for (int i = 0; i < n; i++)
        {
            dst.X[i] = src.X[i];
            dst.Y[i] = src.Y[i];
            dst.Z[i] = src.Z[i];
        }
    }

    /// <summary>SE(3) lerp: linear t + orthonormalized linear blend of R (keeps MRP matrices).</summary>
    private static PointCloudIcp.RigidTransform LerpRigidSe3(
        PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b, double u)
    {
        u = Math.Clamp(u, 0.0, 1.0);
        if (!a.HasMatrix || !b.HasMatrix)
            return LerpRigidYawXy(a, b, u);

        double r00 = a.R00 + (b.R00 - a.R00) * u;
        double r01 = a.R01 + (b.R01 - a.R01) * u;
        double r02 = a.R02 + (b.R02 - a.R02) * u;
        double r10 = a.R10 + (b.R10 - a.R10) * u;
        double r11 = a.R11 + (b.R11 - a.R11) * u;
        double r12 = a.R12 + (b.R12 - a.R12) * u;
        double r20 = a.R20 + (b.R20 - a.R20) * u;
        double r21 = a.R21 + (b.R21 - a.R21) * u;
        double r22 = a.R22 + (b.R22 - a.R22) * u;
        // Re-orthonormalize columns (Gram-Schmidt) so Apply stays rigid.
        OrthoNormalizeColumns(ref r00, ref r10, ref r20, ref r01, ref r11, ref r21, ref r02, ref r12, ref r22);
        return PointCloudIcp.RigidTransform.FromMatrixRows(
            [r00, r01, r02, a.Tx + (b.Tx - a.Tx) * u],
            [r10, r11, r12, a.Ty + (b.Ty - a.Ty) * u],
            [r20, r21, r22, a.Tz + (b.Tz - a.Tz) * u]);
    }

    private static void OrthoNormalizeColumns(
        ref double r00, ref double r10, ref double r20,
        ref double r01, ref double r11, ref double r21,
        ref double r02, ref double r12, ref double r22)
    {
        // col0
        double n0 = Math.Sqrt(r00 * r00 + r10 * r10 + r20 * r20);
        if (n0 < 1e-12) return;
        r00 /= n0; r10 /= n0; r20 /= n0;
        // col1 -= proj col0
        double d1 = r00 * r01 + r10 * r11 + r20 * r21;
        r01 -= d1 * r00; r11 -= d1 * r10; r21 -= d1 * r20;
        double n1 = Math.Sqrt(r01 * r01 + r11 * r11 + r21 * r21);
        if (n1 < 1e-12) return;
        r01 /= n1; r11 /= n1; r21 /= n1;
        // col2 = col0 × col1
        r02 = r10 * r21 - r20 * r11;
        r12 = r20 * r01 - r00 * r21;
        r22 = r00 * r11 - r10 * r01;
    }

    private static double PoseJump(PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b) =>
        Math.Abs(b.Tx - a.Tx) + Math.Abs(b.Ty - a.Ty) + Math.Abs(b.Tz - a.Tz)
        + 2.0 * Math.Abs(NormalizeAngle(b.Yaw - a.Yaw));

    /// <summary>
    /// Remesh time: keep native GPS. Drop missing / gps_time==0; do not invent time from index.
    /// </summary>
    private static void EnsureRemeshTimeChannel(PointCloudBuffer cloud, bool rewriteDegenerateOnly = true)
    {
        _ = rewriteDegenerateOnly;
        DropRemeshPointsWithoutGpsTime(cloud);
    }

    private static void DensifyPrimariesTowardCount(
        List<PointCloudBuffer> windows,
        List<int> sourceFrames,
        int targetCount,
        CancellationToken ct)
    {
        int guard = 0;
        while (windows.Count < targetCount && guard++ < targetCount)
        {
            ct.ThrowIfCancellationRequested();
            int best = -1, bestN = 0;
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i].Count > bestN)
                {
                    bestN = windows[i].Count;
                    best = i;
                }
            }
            if (best < 0 || bestN < 80) break;
            var halves = LioSlamPipeline.SplitChunkIntoNPublic(windows[best], 2);
            if (halves.Count < 2) break;
            int src = sourceFrames[best];
            windows.RemoveAt(best);
            sourceFrames.RemoveAt(best);
            for (int h = 0; h < halves.Count; h++)
            {
                EnsureRemeshTimeChannel(halves[h]);
                windows.Insert(best + h, halves[h]);
                sourceFrames.Insert(best + h, src);
            }
            if (windows.Count >= targetCount) break;
        }
    }

    private static void InverseApplyRigid(
        PointCloudIcp.RigidTransform pose, double x, double y, double z,
        out double ox, out double oy, out double oz)
    {
        double dx = x - pose.Tx, dy = y - pose.Ty, dz = z - pose.Tz;
        if (pose.HasMatrix)
        {
            ox = pose.R00 * dx + pose.R10 * dy + pose.R20 * dz;
            oy = pose.R01 * dx + pose.R11 * dy + pose.R21 * dz;
            oz = pose.R02 * dx + pose.R12 * dy + pose.R22 * dz;
            return;
        }
        double c = Math.Cos(-pose.Yaw), s = Math.Sin(-pose.Yaw);
        ox = c * dx - s * dy;
        oy = s * dx + c * dy;
        oz = dz;
    }

    /// <summary>Merge consecutive parts down to <paramref name="targetCount"/> (time order preserved).</summary>
    private static List<PointCloudBuffer> CoalesceCloudParts(List<PointCloudBuffer> parts, int targetCount)
    {
        if (parts.Count <= targetCount || targetCount < 1) return parts;
        var result = new List<PointCloudBuffer>(targetCount);
        for (int t = 0; t < targetCount; t++)
        {
            int a = t * parts.Count / targetCount;
            int b = (t + 1) * parts.Count / targetCount;
            if (b <= a) b = a + 1;
            result.Add(ConcatCloudParts(parts, a, Math.Min(b, parts.Count)));
        }
        return result;
    }

    private static void CoalescePrimariesToCount(
        List<PointCloudBuffer> windows, List<int> sourceFrames, int targetCount)
    {
        if (windows.Count <= targetCount || targetCount < 1) return;
        var newW = new List<PointCloudBuffer>(targetCount);
        var newS = new List<int>(targetCount);
        for (int t = 0; t < targetCount; t++)
        {
            int a = t * windows.Count / targetCount;
            int b = (t + 1) * windows.Count / targetCount;
            if (b <= a) b = a + 1;
            b = Math.Min(b, windows.Count);
            newW.Add(ConcatCloudParts(windows, a, b));
            newS.Add(sourceFrames[Math.Clamp((a + b - 1) / 2, 0, sourceFrames.Count - 1)]);
        }
        windows.Clear();
        windows.AddRange(newW);
        sourceFrames.Clear();
        sourceFrames.AddRange(newS);
    }

    private static PointCloudBuffer ConcatCloudParts(IReadOnlyList<PointCloudBuffer> parts, int from, int to)
    {
        to = Math.Clamp(to, from + 1, parts.Count);
        if (to - from == 1) return parts[from];
        long n = 0;
        for (int i = from; i < to; i++) n += parts[i].Count;
        var dst = new PointCloudBuffer
        {
            Name = parts[from].Name,
            ScannerKind = parts[from].ScannerKind,
            SourcePath = parts[from].SourcePath
        };
        dst.EnsureCapacity((int)Math.Min(n, int.MaxValue));
        bool needCls = false, needTime = false;
        for (int i = from; i < to; i++)
        {
            if (parts[i].HasClassification) needCls = true;
            if (parts[i].HasTime) needTime = true;
        }
        if (needCls) dst.EnableClassificationChannel();
        if (needTime) dst.EnableTimeChannel();
        for (int i = from; i < to; i++)
        {
            var src = parts[i];
            for (int p = 0; p < src.Count; p++)
            {
                dst.AddWorldPoint(
                    src.OriginX + src.X[p], src.OriginY + src.Y[p], src.OriginZ + src.Z[p],
                    src.Intensity[p], src.R[p], src.G[p], src.B[p],
                    needTime && src.HasTime && src.Time is not null ? src.Time[p] : null,
                    needCls && src.HasClassification && src.Classification is not null
                        ? src.Classification[p]
                        : null);
            }
        }
        dst.Trim();
        RebaseCloudToSensorOrigin(dst);
        return dst;
    }

    /// <summary>
    /// Own-arc MRP index span for primary <paramref name="p"/> (half-neighbour).
    /// Avoids 0.8.48 p−1 mid→p+1 mid (≈2× motion → wall smear / corner bloom).
    /// Endpoints cover full MRP ends so footprint stays continuous.
    /// </summary>
    public static (int Lo, int Hi) RemeshPrimaryMrpArc(int p, int primaryCount, int mrpCount)
    {
        if (mrpCount <= 1) return (0, 0);
        if (primaryCount <= 1) return (0, mrpCount - 1);
        p = Math.Clamp(p, 0, primaryCount - 1);
        int mid = MapPrimaryIndexToMrp(p, primaryCount, mrpCount);
        int lo;
        int hi;
        if (p <= 0)
        {
            lo = 0;
            hi = primaryCount == 1
                ? mrpCount - 1
                : (mid + MapPrimaryIndexToMrp(1, primaryCount, mrpCount)) / 2;
        }
        else if (p >= primaryCount - 1)
        {
            lo = (MapPrimaryIndexToMrp(primaryCount - 2, primaryCount, mrpCount) + mid) / 2;
            hi = mrpCount - 1;
        }
        else
        {
            int prev = MapPrimaryIndexToMrp(p - 1, primaryCount, mrpCount);
            int next = MapPrimaryIndexToMrp(p + 1, primaryCount, mrpCount);
            lo = (prev + mid) / 2;
            hi = (mid + next) / 2;
        }
        if (hi < lo) (lo, hi) = (hi, lo);
        return (lo, hi);
    }

    /// <summary>
    /// Continuous-time world remesh: each primary sweeps its own MRP arc (piecewise along
    /// dense poses) so successive frames meet at boundaries — unified cloud without
    /// neighbour-mid smear. Traj poses remain mid (MRP±soft stitch).
    /// </summary>
    private static PrimaryMergeResult MergeWorldByRemeshContinuousTime(
        IReadOnlyList<PointCloudBuffer> primaryWindows,
        IReadOnlyList<int> primarySourceFrame,
        IReadOnlyList<PointCloudIcp.RigidTransform> windowPoses,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        string name,
        List<string> log,
        Action<string> msg,
        CancellationToken ct)
    {
        var world = new PointCloudBuffer { Name = name, ScannerKind = ScannerKind.Mls };
        var poses = new List<PointCloudIcp.RigidTransform>();
        var traj = new List<TrajectoryPose>();
        if (primaryWindows.Count == 0 || windowPoses.Count == 0 || mrpPoses.Count == 0)
        {
            world.Trim();
            return new PrimaryMergeResult { Cloud = world, Poses = poses, Trajectory = traj };
        }

        long expectedPts = 0;
        int merged = 0;
        int ctSwept = 0;
        int nPri = primaryWindows.Count;
        int nMrp = mrpPoses.Count;
        for (int p = 0; p < nPri; p++)
        {
            ct.ThrowIfCancellationRequested();
            var cloud = primaryWindows[p];
            if (cloud is null || cloud.Count == 0) continue;
            if (p >= windowPoses.Count) continue;

            var poseMid = windowPoses[p];
            var (iLo, iHi) = RemeshPrimaryMrpArc(p, nPri, nMrp);
            // Soft stitch lives on windowPoses — blend endpoints toward stitched mid neighbours
            // only when arc is short (≤1 MRP step); dense MRP chain carries long arcs.
            bool usedCt = AppendTransformedContinuousTimeAlongMrp(
                world, cloud, mrpPoses, iLo, iHi, poseMid);
            if (usedCt) ctSwept++;
            expectedPts += cloud.Count;
            poses.Add(poseMid);
            int src = p < primarySourceFrame.Count ? primarySourceFrame[p] : p;
            traj.Add(poseMid.ToPose(merged, $"primary_{p}_f{src}"));
            merged++;
        }

        world.Trim();
        world.RecalculateBounds();
        if (world.Count != expectedPts)
        {
            string dup =
                $"Cloud merge GUARD FAIL: pkt={world.Count} ≠ Σprimary={expectedPts} — możliwy over-merge.";
            log.Add(dup);
            msg(dup);
        }
        string line =
            $"Cloud merge CT-unified: {merged} primary × own-arc MRP sweep (CT={ctSwept}/{merged}; " +
            $"pkt={world.Count:N0}; deskew fidelity; bez LAZ duplikatu).";
        log.Add(line);
        msg(line);
        return new PrimaryMergeResult { Cloud = world, Poses = poses, Trajectory = traj };
    }

    /// <summary>
    /// Per-point world placement along dense MRP[iLo…iHi] by timestamp (piecewise CT remesh).
    /// Falls back to rigid mid when time channel missing / degenerate / smear-risk jump.
    /// </summary>
    private static bool AppendTransformedContinuousTimeAlongMrp(
        PointCloudBuffer dest,
        PointCloudBuffer src,
        IReadOnlyList<PointCloudIcp.RigidTransform> mrpPoses,
        int iLo,
        int iHi,
        PointCloudIcp.RigidTransform poseMid)
    {
        if (src.Count == 0 || mrpPoses.Count == 0) return false;
        iLo = Math.Clamp(iLo, 0, mrpPoses.Count - 1);
        iHi = Math.Clamp(iHi, 0, mrpPoses.Count - 1);
        if (iHi < iLo) (iLo, iHi) = (iHi, iLo);

        if (!src.HasTime || src.Time is null || src.Count < 40 || iHi == iLo)
        {
            PointCloudProcessingPipeline.AppendTransformedPublic(dest, src, poseMid);
            return false;
        }

        double tMin = src.Time[0], tMax = src.Time[0];
        for (int i = 1; i < src.Count; i++)
        {
            double t = src.Time[i];
            if (t < tMin) tMin = t;
            if (t > tMax) tMax = t;
        }
        double span = tMax - tMin;
        if (span < 1e-9)
        {
            PointCloudProcessingPipeline.AppendTransformedPublic(dest, src, poseMid);
            return false;
        }

        var poseA = mrpPoses[iLo];
        var poseB = mrpPoses[iHi];
        double jump = Math.Abs(poseB.Tx - poseA.Tx) + Math.Abs(poseB.Ty - poseA.Ty)
                      + Math.Abs(poseB.Tz - poseA.Tz) + 2.0 * Math.Abs(NormalizeAngle(poseB.Yaw - poseA.Yaw));
        // Bail to exact mid when motion is short (stack) or absurd (ghosts). Matches rigid-first merge.
        if (jump < 1.0 || jump > 22.0 || iHi - iLo <= 2)
        {
            PointCloudProcessingPipeline.AppendTransformedPublic(dest, src, poseMid);
            return false;
        }

        dest.EnsureCapacity(dest.Count + src.Count);
        if (src.HasClassification) dest.EnableClassificationChannel();
        if (src.HasTime) dest.EnableTimeChannel();

        double arc = iHi - iLo;
        for (int i = 0; i < src.Count; i++)
        {
            double u = (src.Time[i] - tMin) / span;
            u = Math.Clamp(u, 0.0, 1.0);
            // Piecewise along dense MRP — preserves yaw/corners better than one long lerp.
            double f = iLo + u * arc;
            int i0 = (int)Math.Floor(f);
            int i1 = Math.Min(iHi, i0 + 1);
            i0 = Math.Clamp(i0, iLo, iHi);
            double segU = i1 > i0 ? f - i0 : 0.0;
            var pose = LerpRigidYawXy(mrpPoses[i0], mrpPoses[i1], segU);
            pose.Apply(src.X[i], src.Y[i], src.Z[i], out double wx, out double wy, out double wz);
            dest.AddWorldPoint(
                wx, wy, wz,
                src.Intensity[i], src.R[i], src.G[i], src.B[i],
                src.HasTime ? src.Time[i] : null,
                src.HasClassification ? src.Classification[i] : null);
        }
        return true;
    }

    /// <summary>
    /// Legacy 2-pose CT (smoke / callers). Prefer <see cref="AppendTransformedContinuousTimeAlongMrp"/>.
    /// </summary>
    private static bool AppendTransformedContinuousTime(
        PointCloudBuffer dest,
        PointCloudBuffer src,
        PointCloudIcp.RigidTransform poseA,
        PointCloudIcp.RigidTransform poseB,
        PointCloudIcp.RigidTransform poseMid)
    {
        // Wrap as a 2-pose MRP chain so piecewise path stays single source of truth.
        return AppendTransformedContinuousTimeAlongMrp(
            dest, src, [poseA, poseB], 0, 1, poseMid);
    }

    /// <summary>Lerp translation + yaw (pitch/roll held from A) — MLS planar remesh.</summary>
    private static PointCloudIcp.RigidTransform LerpRigidYawXy(
        PointCloudIcp.RigidTransform a, PointCloudIcp.RigidTransform b, double u)
    {
        u = Math.Clamp(u, 0.0, 1.0);
        double yawA = a.Yaw, yawB = b.Yaw;
        double dYaw = NormalizeAngle(yawB - yawA);
        return PointCloudIcp.RigidTransform.FromYawPitchRoll(
            NormalizeAngle(yawA + dYaw * u),
            a.Pitch + (b.Pitch - a.Pitch) * u,
            a.Roll + (b.Roll - a.Roll) * u,
            a.Tx + (b.Tx - a.Tx) * u,
            a.Ty + (b.Ty - a.Ty) * u,
            a.Tz + (b.Tz - a.Tz) * u);
    }

    /// <summary>
    /// Per-primary spray thin (0.8.62): run AFTER deskew on local mid frame — radiusOR.
    /// Intensity percentile is off on RAW×MRP (same as 0.8.76 load).
    /// </summary>
    private static PointCloudBuffer CleanRemeshPrimarySpray(PointCloudBuffer cloud)
    {
        if (cloud.Count < 80) return cloud;
        if (cloud.Count is < 80 or > 180_000) return cloud;
        var ror = ScanCloudToolkit.RadiusOutlierRemovalForRemesh(cloud, radius: 0.42, minNeighbors: 4);
        if (ror.Ok && ror.Cloud is { Count: > 40 } cleaned
            && cleaned.Count >= cloud.Count * 0.35
            && cleaned.Count < cloud.Count)
            return cleaned;
        return cloud;
    }

    static PointCloudBuffer EnsureRemeshFrame(IReadOnlyList<PointCloudBuffer> frames, int index)
    {
        var current = index >= 0 && index < frames.Count ? frames[index] : null;
        if (current is { Count: > 0 })
            return current;
        if (CloudLazSpill.Current is { } spill && frames is IList<PointCloudBuffer> list
            && index >= 0 && index < list.Count)
        {
            var loaded = spill.LoadFrame(index);
            loaded.ScannerKind = ScannerKind.Mls;
            list[index] = loaded;
            return loaded;
        }
        return current ?? new PointCloudBuffer();
    }

    static void DropOneFrame(IReadOnlyList<PointCloudBuffer> frames, int index)
    {
        if (frames is IList<PointCloudBuffer> list && index >= 0 && index < list.Count)
            list[index] = new PointCloudBuffer { Name = list[index]?.Name ?? "frame", ScannerKind = ScannerKind.Mls };
    }

    static void DropFramePoints(IReadOnlyList<PointCloudBuffer> frames)
    {
        for (int i = 0; i < frames.Count; i++)
            DropOneFrame(frames, i);
    }

    static void ReloadSpilledFrames(PointCloudBuffer[] frames)
    {
        if (CloudLazSpill.Current is not { } spill) return;
        for (int i = 0; i < frames.Length; i++)
        {
            if (frames[i] is { Count: > 0 }) continue;
            frames[i] = spill.LoadFrame(i);
            frames[i].ScannerKind = ScannerKind.Mls;
        }
    }

    /// <summary>
    /// Global remesh clean (0.8.67): radial ghost collapse + dedupe + sparseXY + radiusOR.
    /// Intensity percentile is off on RAW×MRP (same as 0.8.76 load).
    /// When A/B locked rigid, use tighter radial/dedupe (PC 0.8.66 ghost walls without CT).
    /// Never full radiusOR on multi-10M (0.8.52 hang).
    /// </summary>
    private static PointCloudBuffer CleanRemeshUnifiedCloud(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        Action<string> msg,
        DeskewLock? deskewLock = null)
    {
        if (cloud.Count < 200) return cloud;
        var before = cloud.Count;
        bool thinRigid = deskewLock is { ApplyDeskew: false };

        string cleanKind = thinRigid ? "intensity-off+rigidThin" : "intensity-off";

        // Collapse multi-layer walls along rays from trajectory (PC 0.8.63 thick/ghost bands).
        if (poses.Count >= 2 && cloud.Count is > 500 and <= 14_000_000)
        {
            int beforeRad = cloud.Count;
            double cell = thinRigid ? 0.14 : 0.18;
            double band = thinRigid ? 0.07 : 0.10;
            var collapsed = CollapseRadialGhostLayers(cloud, poses, cellMeters: cell, bandMeters: band);
            if (collapsed.Count > 100 && collapsed.Count < beforeRad
                && collapsed.Count >= beforeRad * 0.30)
            {
                cloud = collapsed;
                cleanKind += "+radialCollapse";
            }
        }

        if (cloud.Count <= 1_500_000)
        {
            var sor = ScanCloudToolkit.StatisticalOutlierRemovalForRemesh(
                cloud, k: 8, stdMul: thinRigid ? 0.95 : 1.05);
            if (sor.Ok && sor.Cloud is { Count: > 100 } cleaned)
            {
                cloud = cleaned;
                cleanKind += "+SOR";
            }
        }

        double dedupeStep = thinRigid
            ? (cloud.Count <= 2_000_000 ? 0.045 : cloud.Count <= 12_000_000 ? 0.055 : 0.07)
            : (cloud.Count <= 2_000_000 ? 0.055 : cloud.Count <= 12_000_000 ? 0.07 : 0.09);
        int beforeDedup = cloud.Count;
        var dedup = ScanCloudToolkit.DeduplicateGridForRemesh(cloud, stepMeters: dedupeStep);
        if (dedup.Ok && dedup.Cloud is { Count: > 100 } dCloud
            && dCloud.Count < beforeDedup)
        {
            cloud = dCloud;
            cleanKind += $"+dedupe{(int)(dedupeStep * 100)}cm";
        }

        double sparseCell = thinRigid
            ? (cloud.Count <= 3_000_000 ? 0.22 : 0.30)
            : (cloud.Count <= 3_000_000 ? 0.26 : 0.36);
        int minSparse = thinRigid ? 4 : (cloud.Count <= 3_000_000 ? 5 : 4);
        var sparse = ScanCloudToolkit.ThinSparseSprayXyForRemesh(cloud, sparseCell, minSparse);
        if (sparse.Ok && sparse.Cloud is { Count: > 100 } sCloud)
        {
            cloud = sCloud;
            cleanKind += "+sparseXY";
        }

        if (cloud.Count is > 200 and <= 3_000_000)
        {
            int beforeOr = cloud.Count;
            var ror = ScanCloudToolkit.RadiusOutlierRemovalForRemesh(
                cloud, radius: thinRigid ? 0.35 : 0.40, minNeighbors: thinRigid ? 4 : 3);
            if (ror.Ok && ror.Cloud is { Count: > 100 } orCloud
                && orCloud.Count >= beforeOr * 0.35
                && orCloud.Count < beforeOr)
            {
                cloud = orCloud;
                cleanKind += "+radiusOR";
            }
        }

        msg($"RAW×MRP clean: {cleanKind} {before:N0}→{cloud.Count:N0} (whole-cloud crisp, gateable).");
        return cloud;
    }

    /// <summary>
    /// Per XY cell, keep points whose range from nearest traj pose is near the modal band —
    /// collapses parallel ghost walls along the viewing ray without killing thin single walls.
    /// </summary>
    private static PointCloudBuffer CollapseRadialGhostLayers(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        double cellMeters,
        double bandMeters)
    {
        cellMeters = Math.Clamp(cellMeters, 0.10, 0.50);
        bandMeters = Math.Clamp(bandMeters, 0.05, 0.25);
        double inv = 1.0 / cellMeters;
        int n = cloud.Count;
        // Sample traj for nearest-pose lookup.
        int poseStep = Math.Max(1, poses.Count / 400);
        var poseXy = new List<(double x, double y)>(poses.Count / poseStep + 1);
        for (int p = 0; p < poses.Count; p += poseStep)
            poseXy.Add((poses[p].Tx, poses[p].Ty));

        var cellRanges = new Dictionary<(int, int), List<float>>(n / 16);
        for (int i = 0; i < n; i++)
        {
            double wx = cloud.OriginX + cloud.X[i];
            double wy = cloud.OriginY + cloud.Y[i];
            int gx = (int)Math.Floor(wx * inv);
            int gy = (int)Math.Floor(wy * inv);
            float range = (float)NearestPoseRange(wx, wy, poseXy);
            var key = (gx, gy);
            if (!cellRanges.TryGetValue(key, out var list))
            {
                list = new List<float>(8);
                cellRanges[key] = list;
            }
            list.Add(range);
        }

        var cellMode = new Dictionary<(int, int), float>(cellRanges.Count);
        foreach (var (key, ranges) in cellRanges)
        {
            if (ranges.Count < 4) continue;
            ranges.Sort();
            // Mode ≈ median for unimodal; for bimodal ghosts median still sits between — use densest 10cm bin.
            float bestCenter = ranges[ranges.Count / 2];
            int bestCount = 0;
            int bin = Math.Max(1, (int)(bandMeters * 100)); // cm bins approx via float compare
            for (int a = 0; a < ranges.Count; a++)
            {
                float lo = ranges[a];
                float hi = lo + (float)bandMeters;
                int c = 0;
                for (int b = a; b < ranges.Count && ranges[b] <= hi; b++)
                    c++;
                if (c > bestCount)
                {
                    bestCount = c;
                    bestCenter = lo + (float)(bandMeters * 0.5);
                }
                _ = bin;
            }
            cellMode[key] = bestCenter;
        }

        var keep = new bool[n];
        int kept = 0;
        for (int i = 0; i < n; i++)
        {
            double wx = cloud.OriginX + cloud.X[i];
            double wy = cloud.OriginY + cloud.Y[i];
            int gx = (int)Math.Floor(wx * inv);
            int gy = (int)Math.Floor(wy * inv);
            if (!cellMode.TryGetValue((gx, gy), out float mode))
            {
                keep[i] = true;
                kept++;
                continue;
            }
            float range = (float)NearestPoseRange(wx, wy, poseXy);
            if (Math.Abs(range - mode) <= bandMeters)
            {
                keep[i] = true;
                kept++;
            }
        }
        if (kept < 100 || kept >= n - 10)
            return cloud;

        var dst = new PointCloudBuffer
        {
            Name = cloud.Name + "_radial",
            SourcePath = cloud.SourcePath,
            ScannerKind = cloud.ScannerKind
        };
        dst.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
        dst.EnsureCapacity(kept);
        if (cloud.HasClassification) dst.EnableClassificationChannel();
        if (cloud.HasTime) dst.EnableTimeChannel();
        for (int i = 0; i < n; i++)
        {
            if (!keep[i]) continue;
            dst.AddLocalPoint(
                cloud.X[i], cloud.Y[i], cloud.Z[i],
                cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i],
                cloud.HasTime && cloud.Time is not null ? cloud.Time[i] : null,
                cloud.HasClassification ? cloud.Classification[i] : null);
        }
        dst.Trim();
        return dst;
    }

    private static double NearestPoseRange(double wx, double wy, List<(double x, double y)> poseXy)
    {
        double best = double.PositiveInfinity;
        for (int i = 0; i < poseXy.Count; i++)
        {
            double dx = wx - poseXy[i].x, dy = wy - poseXy[i].y;
            double d = dx * dx + dy * dy;
            if (d < best) best = d;
        }
        return Math.Sqrt(best);
    }

    /// <summary>CI: sharpness remesh load filters = XY range only (intensity off).</summary>
    public static PointCloudBuffer ApplySharpnessRemeshLoadFiltersPublic(
        PointCloudBuffer cloud, double minRangeMeters = 0.3, double maxRangeMeters = 70) =>
        FilterRangeXyFromSensor(cloud, minRangeMeters, maxRangeMeters);

    /// <summary>CI: RAW×MRP spray after deskew — intensity percentile off.</summary>
    public static PointCloudBuffer CleanRemeshPrimarySprayPublic(PointCloudBuffer cloud) =>
        CleanRemeshPrimarySpray(cloud);

    /// <summary>CI: RAW×MRP unified clean — intensity percentile off.</summary>
    public static PointCloudBuffer CleanRemeshUnifiedCloudPublic(
        PointCloudBuffer cloud,
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        bool rigidLock = false)
    {
        var lockParams = rigidLock ? DeskewLock.Rigid("ci") : DeskewLock.HdmSafeDefault;
        return CleanRemeshUnifiedCloud(cloud, poses, _ => { }, lockParams);
    }

    private static AssembleResult AssembleFromPosesReg(
        string folder, AssembleOptions options, Action<string> msg, CancellationToken ct)
    {
        if (!TryResolveHdMappingPoseBundle(folder, out string posesPath, out string lazDir))
            throw new FileNotFoundException(
                "Brak poses.reg / session_poses.mrp (+ scan_lio_*.laz) — wskaż lio_result_* albo folder continuousScanning z HDM.",
                folder);

        var poses = LoadPosesReg(posesPath);
        // HDM fidelity: scan_lio already decimated in step1; UI EveryNth/MaxPts (np. 25 / 35k)
        // wycina ściany → „ghost”. Domyślnie pełne klatki (every=1, max=0).
        int everyNth = Math.Max(1, options.EveryNthPoint);
        int maxPts = options.MaxPointsPerFrame;
        if (everyNth > 1 || maxPts is > 0 and < 200_000)
        {
            msg($"HDM fidelity: EveryNth {everyNth}→1, MaxPts {(maxPts <= 0 ? "∞" : maxPts.ToString("N0"))}→∞ " +
                "(scan_lio już po decimation HDM — nie thinnuj ponownie).");
            everyNth = 1;
            maxPts = 0;
        }

        msg($"HDMapping {Path.GetFileName(posesPath)}: {poses.Count} skanów — składanie referencyjne " +
            $"(lazDir={Path.GetFileName(lazDir.TrimEnd('\\', '/'))}, parallel load, exact R|t, bez ponownego filtra XY).");

        int take = options.MaxFrames <= 0 ? poses.Count : Math.Min(options.MaxFrames, poses.Count);
        var jobs = new (string? Path, PointCloudIcp.RigidTransform T, int Index)[take];
        for (int i = 0; i < take; i++)
        {
            var (file, T) = poses[i];
            jobs[i] = (ResolvePoseLazPath(file, lazDir, folder), T, i);
        }

        // Parallel LAZ decode (bottleneck = laszip I/O, nie parser C#). Rust rewrite LAZ ≠ win.
        var loaded = new PointCloudBuffer?[take];
        var loadOpts = ComputeResourceBudget.ParallelOptions(ct);
        loadOpts.MaxDegreeOfParallelism = Math.Max(1, Math.Min(loadOpts.MaxDegreeOfParallelism, 8));
        int done = 0;
        Parallel.For(0, take, loadOpts, i =>
        {
            ct.ThrowIfCancellationRequested();
            string? path = jobs[i].Path;
            if (path is null || !File.Exists(path))
            {
                Interlocked.Increment(ref done);
                return;
            }
            // scan_lio_* już po HDM filter_threshold_xy (0.3–70) — nie filtruj ponownie
            // (FilterRange na lokalnych X względem 1. pkt wycina ściany → „ghost”).
            var cloud = PointCloudLazIo.LoadSync(path, everyNth: everyNth, maxPoints: maxPts, ct: ct);
            loaded[i] = cloud;
            int n = Interlocked.Increment(ref done);
            if (n == 1 || n % 40 == 0)
                msg($"Pose-load {n}/{take}: {Path.GetFileName(path)}");
        });

        // AI kontakty / near-miss na traj HDM → miękkie dociągnięcie ścian na skrzyżowaniach.
        var poseList = new PointCloudIcp.RigidTransform[take];
        for (int i = 0; i < take; i++) poseList[i] = jobs[i].T;
        int refined = RefinePosesAtTrajContacts(poseList, loaded, msg, ct);
        if (refined > 0)
            msg($"AI traj-contacts: dopracowano {refined} par (crossing/near-miss).");

        var world = new PointCloudBuffer { Name = "hdm_poses_assembled", ScannerKind = ScannerKind.Mls };
        var traj = new List<TrajectoryPose>();
        int merged = 0;
        for (int i = 0; i < take; i++)
        {
            ct.ThrowIfCancellationRequested();
            var cloud = loaded[i];
            if (cloud is null)
            {
                msg($"Pominięto brakujący {poses[i].File}");
                continue;
            }
            PointCloudProcessingPipeline.AppendTransformedPublic(world, cloud, poseList[i]);
            traj.Add(poseList[i].ToPose(i, Path.GetFileNameWithoutExtension(jobs[i].Path ?? poses[i].File)));
            merged++;
            loaded[i] = null; // GC earlier on large sessions
        }
        world.Trim();
        world.RecalculateBounds();
        double length = TrajectoryLength(traj);
        string summary =
            $"HDMapping {Path.GetFileName(posesPath)} assemble: klatki={traj.Count}, pkt={world.Count:N0}, " +
            $"L≈{length:F1} m, XY≈{world.Bounds.SizeX:F0}×{world.Bounds.SizeY:F0} m";
        msg(summary);
        return new AssembleResult
        {
            Cloud = world,
            Trajectory = traj,
            Summary = summary,
            Log = new List<string> { summary },
            TrajectoryLengthMeters = length,
            ReferenceLengthMeters = length,
            FramesUsed = traj.Count,
            MeanIcpRmse = 0,
            FirstLastGapMeters = traj.Count >= 2
                ? Math.Sqrt(
                    Math.Pow(traj[^1].X - traj[0].X, 2) +
                    Math.Pow(traj[^1].Y - traj[0].Y, 2) +
                    Math.Pow(traj[^1].Z - traj[0].Z, 2))
                : 0
        };
    }

    /// <summary>
    /// Słabe łączenia kolejnych primary (overlap ~½ s) — soft ICP B→A, propagacja na densify children.
    /// </summary>
    private static int RefineAdjacentPrimaryJoins(
        IReadOnlyList<PointCloudBuffer> primaryWindows,
        IReadOnlyList<int> windowPrimary,
        List<PointCloudIcp.RigidTransform> windowPoses,
        List<TrajectoryPose> trajectory,
        Action<string> msg,
        CancellationToken ct)
    {
        if (primaryWindows.Count < 3 || windowPoses.Count < 3) return 0;
        var midIdx = BuildPrimaryPoseIndices(windowPrimary, windowPoses.Count);
        int ok = 0;
        for (int p = 1; p < primaryWindows.Count; p++)
        {
            ct.ThrowIfCancellationRequested();
            int wa = p - 1 < midIdx.Length ? midIdx[p - 1] : -1;
            int wb = p < midIdx.Length ? midIdx[p] : -1;
            if (wa < 0 || wb < 0 || wa >= windowPoses.Count || wb >= windowPoses.Count) continue;
            var ca0 = primaryWindows[p - 1];
            var cb0 = primaryWindows[p];
            if (ca0 is null || cb0 is null || ca0.Count < 120 || cb0.Count < 120) continue;

            double step = Math.Abs(windowPoses[wb].Tx - windowPoses[wa].Tx)
                          + Math.Abs(windowPoses[wb].Ty - windowPoses[wa].Ty);
            // Tylko gdy krok odom wygląda na „luźny” join (za duży jak na overlap primary).
            if (step < 0.35 || step > 8.0) continue;

            var ca = PointCloudIcp.VoxelDownsample(ca0, 0.32, 8_000);
            var cb = PointCloudIcp.VoxelDownsample(cb0, 0.32, 8_000);
            var waC = PointCloudProcessingPipeline.TransformCopyPublic(ca, windowPoses[wa]);
            var wbC = PointCloudProcessingPipeline.TransformCopyPublic(cb, windowPoses[wb]);
            var corr = PointCloudIcp.Align(
                wbC, waC,
                maxIterations: 12,
                voxelSize: 0.32,
                pointToPlane: true,
                maxSamples: 4_000,
                multiScale: true,
                trimmed: true,
                huber: true,
                normalConsistency: true,
                planarMotion: true);
            if (!double.IsFinite(corr.Rmse) || corr.Rmse > 0.65) continue;
            double jump = Math.Abs(corr.Tx) + Math.Abs(corr.Ty) + Math.Abs(corr.Tz)
                          + 2.0 * Math.Abs(corr.Yaw);
            if (jump < 1e-4 || jump > 2.5) continue;

            double alpha = Math.Clamp(0.40 - 0.25 * corr.Rmse, 0.12, 0.38);
            var soft = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                corr.Yaw * alpha, 0, 0,
                corr.Tx * alpha, corr.Ty * alpha, corr.Tz * alpha * 0.4);
            var before = windowPoses[wb];
            var after = PointCloudProcessingPipeline.ComposePublic(before, soft);
            double dYaw = NormalizeAngle(after.Yaw - before.Yaw);
            double dTx = after.Tx - before.Tx, dTy = after.Ty - before.Ty, dTz = after.Tz - before.Tz;
            for (int w = 0; w < windowPrimary.Count && w < windowPoses.Count; w++)
            {
                if (windowPrimary[w] != p) continue;
                var cur = windowPoses[w];
                windowPoses[w] = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                    NormalizeAngle(cur.Yaw + dYaw), cur.Pitch, cur.Roll,
                    cur.Tx + dTx, cur.Ty + dTy, cur.Tz + dTz);
                if (w < trajectory.Count)
                    trajectory[w] = windowPoses[w].ToPose(trajectory[w].Time, trajectory[w].Label + "_adj");
            }
            ok++;
            if (ok <= 5 || ok % 8 == 0)
                msg($"  adj {p - 1}→{p}: RMSE={corr.Rmse:F3} step={step:F2} α={alpha:F2}");
        }
        return ok;
    }

    /// <summary>
    /// Raw path: AI kontakty na primary chunkach (≈ scan_lio) — silniejsze joins między sekcjami.
    /// Δ propagowane na wszystkie densify-okna tego primary.
    /// </summary>
    private static int RefinePrimaryContacts(
        IReadOnlyList<PointCloudBuffer> primaryWindows,
        IReadOnlyList<int> windowPrimary,
        List<PointCloudIcp.RigidTransform> windowPoses,
        List<TrajectoryPose> trajectory,
        Action<string> msg,
        CancellationToken ct)
    {
        if (primaryWindows.Count < 12 || windowPoses.Count < 12) return 0;
        var poseIdx = BuildPrimaryPoseIndices(windowPrimary, windowPoses.Count);
        int n = primaryWindows.Count;
        var primaryPoses = new PointCloudIcp.RigidTransform[n];
        var primaryClouds = new PointCloudBuffer?[n];
        int mapped = 0;
        for (int p = 0; p < n; p++)
        {
            int wi = p < poseIdx.Length ? poseIdx[p] : -1;
            if (wi < 0 || wi >= windowPoses.Count) continue;
            if (primaryWindows[p] is null || primaryWindows[p].Count < 80) continue;
            primaryPoses[p] = windowPoses[wi];
            primaryClouds[p] = PointCloudIcp.VoxelDownsample(primaryWindows[p], 0.35, 12_000);
            mapped++;
        }
        if (mapped < 12) return 0;

        int ok = RefinePosesAtTrajContacts(primaryPoses, primaryClouds, msg, ct, strengthenJoins: true);
        if (ok <= 0) return 0;

        for (int p = 0; p < n; p++)
        {
            int mid = p < poseIdx.Length ? poseIdx[p] : -1;
            if (mid < 0 || mid >= windowPoses.Count) continue;
            var before = windowPoses[mid];
            var after = primaryPoses[p];
            double dYaw = NormalizeAngle(after.Yaw - before.Yaw);
            double dTx = after.Tx - before.Tx, dTy = after.Ty - before.Ty, dTz = after.Tz - before.Tz;
            if (Math.Abs(dTx) + Math.Abs(dTy) + Math.Abs(dYaw) < 1e-6) continue;
            for (int w = 0; w < windowPrimary.Count && w < windowPoses.Count; w++)
            {
                if (windowPrimary[w] != p) continue;
                var cur = windowPoses[w];
                windowPoses[w] = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                    NormalizeAngle(cur.Yaw + dYaw), cur.Pitch, cur.Roll,
                    cur.Tx + dTx, cur.Ty + dTy, cur.Tz + dTz);
                if (w < trajectory.Count)
                    trajectory[w] = windowPoses[w].ToPose(trajectory[w].Time, trajectory[w].Label + "_ai");
            }
        }
        return ok;
    }

    /// <summary>
    /// Soft ICP at traj crossings / near-miss (np. 15↔115) — dociąga ściany bez pełnego re-LIO.
    /// </summary>
    private static int RefinePosesAtTrajContacts(
        PointCloudIcp.RigidTransform[] poses,
        PointCloudBuffer?[] clouds,
        Action<string> msg,
        CancellationToken ct,
        bool strengthenJoins = false)
    {
        if (poses.Length < 12) return 0;
        double contactR = strengthenJoins ? 6.5 : 5.0;
        double nearR = strengthenJoins ? 18.0 : 14.0;
        int minGap = strengthenJoins ? 10 : 15;
        int maxPairs = strengthenJoins ? 40 : 24;
        var contacts = TrajContactDetector.DetectFromPoses(
            poses,
            contactRadiusMeters: contactR,
            nearMissRadiusMeters: nearR,
            minIndexGap: minGap,
            maxPairs: maxPairs);
        if (contacts.Count == 0)
        {
            msg("AI traj-contacts: brak crossing/near-miss (ok dla prostego traktu).");
            return 0;
        }
        msg($"AI traj-contacts: {contacts.Count} par (crossing/near-miss) — soft ICP…");
        int ok = 0;
        foreach (var c in contacts)
        {
            ct.ThrowIfCancellationRequested();
            int a = c.IndexA, b = c.IndexB;
            if ((uint)a >= (uint)poses.Length || (uint)b >= (uint)poses.Length) continue;
            if (clouds[a] is null || clouds[b] is null) continue;

            var ca = PointCloudIcp.VoxelDownsample(clouds[a]!, 0.30, 10_000);
            var cb = PointCloudIcp.VoxelDownsample(clouds[b]!, 0.30, 10_000);
            var wa = PointCloudProcessingPipeline.TransformCopyPublic(ca, poses[a]);
            var wb = PointCloudProcessingPipeline.TransformCopyPublic(cb, poses[b]);
            var corr = PointCloudIcp.Align(
                wb, wa,
                maxIterations: strengthenJoins ? 18 : 14,
                voxelSize: 0.35,
                pointToPlane: true,
                maxSamples: strengthenJoins ? 5_500 : 4_000,
                multiScale: true,
                trimmed: true,
                huber: true,
                normalConsistency: true,
                planarMotion: true);
            double rmseGate = strengthenJoins ? 0.85 : 0.72;
            if (!double.IsFinite(corr.Rmse) || corr.Rmse > rmseGate) continue;
            double jump = Math.Abs(corr.Tx) + Math.Abs(corr.Ty) + Math.Abs(corr.Tz)
                          + 2.0 * (Math.Abs(corr.Yaw) + Math.Abs(corr.Pitch) + Math.Abs(corr.Roll));
            if (jump < 1e-5 || jump > 5.0) continue;

            double alpha = c.Kind == TrajContactDetector.ContactKind.Crossing
                ? Math.Clamp((strengthenJoins ? 0.48 : 0.38) - 0.22 * corr.Rmse, strengthenJoins ? 0.16 : 0.12, strengthenJoins ? 0.45 : 0.35)
                : Math.Clamp((strengthenJoins ? 0.30 : 0.22) - 0.15 * corr.Rmse, strengthenJoins ? 0.10 : 0.06, strengthenJoins ? 0.28 : 0.18);
            var soft = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                corr.Yaw * alpha, 0, 0,
                corr.Tx * alpha, corr.Ty * alpha, corr.Tz * alpha * 0.5);
            poses[b] = PointCloudProcessingPipeline.ComposePublic(poses[b], soft);
            ok++;
            if (ok <= 6 || ok % 4 == 0)
                msg($"  {c.Label}: RMSE={corr.Rmse:F3} α={alpha:F2}");
        }
        return ok;
    }

    /// <summary>
    /// HDM 0.93+: <c>lio_result_*/session_poses.mrp</c> (+ scan_lio_*) albo klasyczny <c>poses.reg</c>.
    /// </summary>
    public static bool TryResolveHdMappingPoseBundle(
        string folder, out string posesPath, out string lazDir)
    {
        posesPath = "";
        lazDir = "";
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return false;

        // 1) Bezpośrednio w folderze (poses.reg albo session_poses.mrp obok scan_lio)
        string? direct = PreferPoseFile(
            Path.Combine(folder, "poses.reg"),
            Path.Combine(folder, "session_poses.mrp"));
        if (direct is not null && Directory.GetFiles(folder, "scan_lio_*.laz").Length > 0)
        {
            posesPath = direct;
            lazDir = folder;
            return true;
        }

        // 2) continuousScanning → lio_result_* (preferuj session_poses.mrp)
        foreach (var sub in EnumerateLioResultDirs(folder))
        {
            string? p = PreferPoseFile(
                Path.Combine(sub, "poses.reg"),
                Path.Combine(sub, "session_poses.mrp"));
            if (p is null) continue;
            if (Directory.GetFiles(sub, "scan_lio_*.laz").Length == 0) continue;
            posesPath = p;
            lazDir = sub;
            return true;
        }

        // 3) Wskazano lio_result_* bez scan w parent — szukaj MRP recursive 1 poziom
        string? mrp = FindSessionPosesMrp(folder);
        if (mrp is not null)
        {
            string dir = Path.GetDirectoryName(mrp)!;
            if (Directory.GetFiles(dir, "scan_lio_*.laz").Length > 0)
            {
                posesPath = mrp;
                lazDir = dir;
                return true;
            }
        }

        return false;
    }

    private static string? PreferPoseFile(string posesReg, string sessionMrp)
    {
        // session_poses.mrp (HDM 0.93) ≫ poses.reg gdy oba; poses.reg gdy tylko on.
        if (File.Exists(sessionMrp)) return sessionMrp;
        if (File.Exists(posesReg)) return posesReg;
        return null;
    }

    private static string? ResolvePoseLazPath(string file, string lazDir, string fallbackFolder)
    {
        if (Path.IsPathRooted(file) && File.Exists(file)) return file;
        string name = Path.GetFileName(file);
        string inLaz = Path.Combine(lazDir, name);
        if (File.Exists(inLaz)) return inLaz;
        string inFallback = Path.Combine(fallbackFolder, name);
        if (File.Exists(inFallback)) return inFallback;
        // Absolute paths from another machine (E:\MAGISTERKA\...) — try by filename only.
        return File.Exists(inLaz) ? inLaz : null;
    }

    public static List<(string File, PointCloudIcp.RigidTransform T)> LoadPosesReg(string path)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length == 0) return new();
        int.TryParse(lines[0].Trim(), out int count);
        var list = new List<(string, PointCloudIcp.RigidTransform)>();
        int i = 1;
        while (i < lines.Length && list.Count < Math.Max(count, 1))
        {
            string file = lines[i++].Trim();
            if (string.IsNullOrWhiteSpace(file)) continue;
            if (i + 2 >= lines.Length) break;
            double[] r0 = ParseRow(lines[i++]);
            double[] r1 = ParseRow(lines[i++]);
            double[] r2 = ParseRow(lines[i++]);
            if (i < lines.Length && lines[i].Trim().StartsWith("0 ", StringComparison.Ordinal))
                i++;
            list.Add((file, PointCloudIcp.RigidTransform.FromMatrixRows(r0, r1, r2)));
        }
        return list;
    }

    private static double[] ParseRow(string line)
    {
        var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var a = new double[4];
        for (int k = 0; k < 4 && k < p.Length; k++)
            double.TryParse(p[k], NumberStyles.Float, CultureInfo.InvariantCulture, out a[k]);
        return a;
    }

    /// <summary>
    /// Auto-detect: median |Δt| raw → skala do sekund (ns / µs / ms / s).
    /// HDM Mandeye Mid-360: timestamp w ns (Δ=5e6 @200 Hz → *1e-9).
    /// Scale detect still accepts 50–200 Hz so a later scanner profile can differ.
    /// </summary>
    private static double DetectImuTimeScaleToSeconds(IReadOnlyList<ImuSample> samples)
    {
        if (samples.Count < 3) return 1e-9;
        var ts = new long[samples.Count];
        for (int i = 0; i < samples.Count; i++) ts[i] = samples[i].T;
        return DetectImuTimeScaleToSeconds(ts);
    }

    /// <summary>Smoke/diagnostics: ns / µs / ms / s z mediany |Δt|.</summary>
    public static double DetectImuTimeScaleToSeconds(IReadOnlyList<long> timestamps)
    {
        if (timestamps.Count < 3) return 1e-9;
        var dts = new List<double>(Math.Min(timestamps.Count - 1, 400));
        for (int i = 1; i < timestamps.Count && dts.Count < 400; i++)
        {
            double d = timestamps[i] - timestamps[i - 1];
            if (d > 0) dts.Add(d);
        }
        if (dts.Count == 0) return 1e-9;
        dts.Sort();
        double med = dts[dts.Count / 2];
        // Mid-360 default 200 Hz → ns Δt=5e6. Band 50–200 Hz: ns≈5e6–2e7, µs≈5e3–2e4, ms≈5–20, s≈0.005–0.02
        if (med > 1e5) return 1e-9;   // nanoseconds
        if (med > 200) return 1e-6;   // microseconds
        if (med > 0.2) return 1e-3;   // milliseconds
        return 1.0;                  // already seconds
    }

    /// <summary>
    /// Przed merge (Hybrid, gdy brak MRP remesh): ★ gap → soft-scale L → mild HDM shape
    /// (bez denser pose-lock 0.8.45, bez arc-pull w=0.85 / cross-track / scan_lio compose).
    /// Gdy MRP jest na dysku, AssembleSync remeshuje RAW×MRP i tu nie wchodzi.
    /// </summary>
    private static void TrySurveyCloseBeforeMerge(
        string? folder,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        ClosedLoopPolicy policy,
        List<string> log,
        Action<string>? msg = null)
    {
        void Note(string m)
        {
            log.Add(m);
            msg?.Invoke(m);
        }

        if (poses.Count < 8 || policy == ClosedLoopPolicy.Off)
            return;

        double gap0 = LioSlamPipeline.FirstLastGapMeters(poses);
        PoseXyExtents(poses, out double x0, out double y0);
        Note(
            $"Survey close pre-merge: gap≈{gap0:F1} m, XY≈{x0:F0}×{y0:F0} — " +
            "★ gap → soft-scale → mild HDM shape (dense pose-lock OFF; legacy arc-pull OFF).");

        double? refLen = null;
        string? mrp = null;
        if (!string.IsNullOrWhiteSpace(folder))
        {
            refLen = TryReadHdMappingRefLength(folder);
            mrp = FindSessionPosesMrp(folder);
        }

        if (mrp is not null)
            Note("Survey close: HDM MRP wykryty (Hybrid fallback) — mild shape only; dense pose-lock OFF.");
        else
            Note("Survey close: brak MRP — tylko ★ gap / soft-scale na pozach.");

        // ★ first: soft-scale after close keeps start≈end (uniform scale from pose[0]).
        LioSlamPipeline.ApplyTrajOnlyClosedLoopPublic(
            poses, trajectory, log, policy, "SurveyPreMerge");

        if (refLen is double rl)
            TrySoftScalePathLength(poses, trajectory, rl, log, msg, blend: 0.40);

        if (mrp is not null)
        {
            try
            {
                var hdm = LoadSessionPosesMrp(mrp);
                if (hdm.Count >= 8)
                    ApplyBoundedHdmShapeMorph(poses, trajectory, hdm, log, msg);
                else
                    Note($"HDM shape morph skip: MRP za krótki ({hdm.Count} poz).");
            }
            catch (Exception ex)
            {
                Note($"HDM shape morph skip: {ex.Message}");
            }
        }

        double gap1 = LioSlamPipeline.FirstLastGapMeters(poses);
        PoseXyExtents(poses, out double x1, out double y1);
        Note(
            $"Survey close po ★/shape: gap {gap0:F1}→{gap1:F3} m, XY {x0:F0}×{y0:F0}→{x1:F0}×{y1:F0} " +
            "(merge użyje tych poz).");
    }

    /// <summary>
    /// Smoke / tests: bounded HDM shape morph na pozach (pre-merge, cloud↔traj bound).
    /// </summary>
    public static void ApplyBoundedHdmShapeMorphPublic(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        IReadOnlyList<(double X, double Y, double Z)> hdmXy,
        List<string> log,
        Action<string>? msg = null) =>
        ApplyBoundedHdmShapeMorph(poses, trajectory, hdmXy, log, msg);

    /// <summary>
    /// Cloud-safe mild shape toward HDM after ★ close (Hybrid fallback only).
    /// 0.8.46: dense mid-route pose-lock (0.8.45 w≤0.96 / cap=95 m) OFF — PC regress:
    /// collapsed site XY (0193 264→214, 0194 297→205) bez skrzydeł parkingu.
    /// Prefer RAW×MRP remesh when MRP exists. Here: frame-align + mild aniso + soft pull.
    /// Yaw zostaje z LIO; NIE compose scan_lio×MRP.
    /// </summary>
    private static void ApplyBoundedHdmShapeMorph(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        IReadOnlyList<(double X, double Y, double Z)> hdmXy,
        List<string> log,
        Action<string>? msg = null)
    {
        void Note(string m)
        {
            log.Add(m);
            msg?.Invoke(m);
        }

        if (poses.Count < 8 || hdmXy.Count < 8)
            return;

        PoseXyExtents(poses, out double xBefore, out double yBefore);
        double gapBefore = LioSlamPipeline.FirstLastGapMeters(poses);

        // --- 1) Frame-align HDM → LIO (translate start + rotate heading) ---
        var hdmAligned = new (double X, double Y, double Z)[hdmXy.Count];
        FrameAlignPathToLio(poses, hdmXy, hdmAligned);

        // --- 2) Mild anisotropic XY seed (prefer grow; no dense lock) ---
        PoseXyExtents(poses, out double lioX, out double lioY);
        ExtentsOfXy(hdmAligned, out double hdmX, out double hdmY);
        const double anisoBlend = 0.40;
        double sx = lioX > 40 && hdmX > 40 ? hdmX / lioX : 1.0;
        double sy = lioY > 40 && hdmY > 40 ? hdmY / lioY : 1.0;
        sx = Math.Clamp(sx, 0.94, 1.45);
        sy = Math.Clamp(sy, 0.94, 1.45);
        double sxEff = 1.0 + anisoBlend * (sx - 1.0);
        double syEff = 1.0 + anisoBlend * (sy - 1.0);
        bool didAniso = Math.Abs(sxEff - 1.0) >= 0.03 || Math.Abs(syEff - 1.0) >= 0.03;
        if (didAniso)
        {
            double cx = 0, cy = 0;
            for (int i = 0; i < poses.Count; i++)
            {
                cx += poses[i].Tx;
                cy += poses[i].Ty;
            }
            cx /= poses.Count;
            cy /= poses.Count;
            for (int i = 0; i < poses.Count; i++)
            {
                var p = poses[i];
                poses[i] = new PointCloudIcp.RigidTransform
                {
                    Tx = cx + (p.Tx - cx) * sxEff,
                    Ty = cy + (p.Ty - cy) * syEff,
                    Tz = p.Tz,
                    Yaw = p.Yaw, Pitch = 0, Roll = 0,
                    Rmse = p.Rmse, Iterations = p.Iterations
                };
                trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_aniso");
            }
        }

        var hdmArc = BuildArcLengthsXy(hdmAligned);
        double hdmLen = hdmArc[^1];

        // --- 3) Dense pose-lock OFF (0.8.45 collapse). Mild soft pull only. ---
        const double pullW = 0.32;
        const double maxDisp = 28.0;
        int pulled = 0;
        double maxApplied = 0;
        double maxWUsed = 0;
        ApplyBoundedArcPull(
            poses, trajectory, hdmAligned, hdmArc, hdmLen,
            pullW, maxDisp, labelSuffix: "_shp",
            ref pulled, ref maxApplied, ref maxWUsed);

        // --- 4) Soft contact snap (mild) ---
        int contactSnaps = ApplyTrajContactSnapAfterMorph(
            poses, trajectory, hdmAligned, hdmArc, hdmLen, out double contactMaxΔ);

        // --- 5) Soft re-pin if morph opened first↔last ---
        double gapMid = LioSlamPipeline.FirstLastGapMeters(poses);
        if (gapMid > 0.40)
        {
            LioSlamPipeline.ApplyTrajOnlyClosedLoopPublic(
                poses, trajectory, log, ClosedLoopPolicy.CharacteristicPoint, "ShapeRepin");
        }

        PoseXyExtents(poses, out double xAfter, out double yAfter);
        double gapAfter = LioSlamPipeline.FirstLastGapMeters(poses);
        Note(
            $"HDM shape morph: frame-align + " +
            (didAniso
                ? $"aniso sXY={sxEff:F3}×{syEff:F3} "
                : "aniso skip ") +
            $"mild-pull w≤{maxWUsed:F2} cap={maxDisp:F0}m n={pulled}/{poses.Count} maxΔ≈{maxApplied:F1}m" +
            $" contact-snap={contactSnaps}" +
            (contactSnaps > 0 ? $" (Δ≤{contactMaxΔ:F1}m)" : "") +
            $" — XY {xBefore:F0}×{yBefore:F0}→{xAfter:F0}×{yAfter:F0}, gap {gapBefore:F2}→{gapAfter:F3} " +
            "(cloud-safe; dense pose-lock OFF; prefer RAW×MRP remesh; legacy arc-pull OFF).");
    }

    /// <summary>
    /// Per-frame XY lock toward frame-aligned HDM. Mid-route ≈ full lock (parking wings /
    /// building blocks); ends fade (~0.12·peak) so closed-loop pin stays. Cap |Δ| only.
    /// </summary>
    private static void ApplyDenseMidRoutePoseLock(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        IReadOnlyList<(double X, double Y, double Z)> hdmAligned,
        double[] hdmArc,
        double hdmLen,
        double lockWPeak,
        double maxDisp,
        string labelSuffix,
        ref int locked,
        ref double maxApplied,
        ref double maxWUsed)
    {
        var lioArc = BuildArcLengthsXy(poses);
        double lioLen = lioArc[^1];
        if (lioLen <= 40 || hdmLen <= 40)
            return;

        for (int i = 0; i < poses.Count; i++)
        {
            double f = lioLen < 1e-6 ? 0 : lioArc[i] / lioLen;
            SampleXyAtArcFraction(hdmAligned, hdmArc, f, out double tx, out double ty);
            var p = poses[i];
            double dx = tx - p.Tx;
            double dy = ty - p.Ty;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < 0.03) continue;
            if (dist > maxDisp)
            {
                double s = maxDisp / dist;
                dx *= s;
                dy *= s;
                dist = maxDisp;
            }
            // Mid-route lock envelope: sin²(πf) → ~1 mid, ~0 ends (sharper than soft pull).
            double mid = Math.Sin(Math.PI * Math.Clamp(f, 0, 1));
            double mid2 = mid * mid;
            double wPose = lockWPeak * (0.12 + 0.88 * mid2);
            if (wPose > maxWUsed) maxWUsed = wPose;
            double ax = dx * wPose;
            double ay = dy * wPose;
            double applied = Math.Sqrt(ax * ax + ay * ay);
            if (applied > maxApplied) maxApplied = applied;
            poses[i] = new PointCloudIcp.RigidTransform
            {
                Tx = p.Tx + ax,
                Ty = p.Ty + ay,
                Tz = p.Tz,
                Yaw = p.Yaw, Pitch = 0, Roll = 0,
                Rmse = p.Rmse, Iterations = p.Iterations
            };
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + labelSuffix);
            locked++;
        }
    }

    /// <summary>
    /// After pose-lock: soft-snap near-miss / crossing pose pairs toward mutual midpoint
    /// blended with frame-aligned HDM samples — sharpens loop joins without cloud ICP /
    /// without scan_lio×MRP compose. Cap keeps ghosts off.
    /// </summary>
    private static int ApplyTrajContactSnapAfterMorph(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        IReadOnlyList<(double X, double Y, double Z)> hdmAligned,
        double[] hdmArc,
        double hdmLen,
        out double maxApplied)
    {
        maxApplied = 0;
        if (poses.Count < 24 || hdmLen <= 40)
            return 0;

        var contacts = TrajContactDetector.DetectFromPoses(
            poses,
            contactRadiusMeters: 8.0,
            nearMissRadiusMeters: 22.0,
            minIndexGap: 12,
            maxPairs: 36);
        if (contacts.Count == 0)
            return 0;

        var lioArc = BuildArcLengthsXy(poses);
        double lioLen = Math.Max(lioArc[^1], 1e-6);
        int snaps = 0;
        const double maxDisp = 12.0;

        foreach (var c in contacts)
        {
            int a = c.IndexA, b = c.IndexB;
            if ((uint)a >= (uint)poses.Count || (uint)b >= (uint)poses.Count)
                continue;

            double fa = lioArc[a] / lioLen;
            double fb = lioArc[b] / lioLen;
            SampleXyAtArcFraction(hdmAligned, hdmArc, fa, out double hax, out double hay);
            SampleXyAtArcFraction(hdmAligned, hdmArc, fb, out double hbx, out double hby);

            var pa = poses[a];
            var pb = poses[b];
            // Target = blend of mutual midpoint + HDM samples at those fractions.
            double midX = 0.5 * (pa.Tx + pb.Tx);
            double midY = 0.5 * (pa.Ty + pb.Ty);
            double hMidX = 0.5 * (hax + hbx);
            double hMidY = 0.5 * (hay + hby);
            double tx = 0.45 * midX + 0.55 * hMidX;
            double ty = 0.45 * midY + 0.55 * hMidY;

            double w = c.Kind == TrajContactDetector.ContactKind.Crossing ? 0.55 : 0.38;
            // Fade if either pose is near route ends (protect ★ pin).
            double endFade = Math.Min(
                Math.Sin(Math.PI * Math.Clamp(fa, 0, 1)),
                Math.Sin(Math.PI * Math.Clamp(fb, 0, 1)));
            w *= 0.25 + 0.75 * endFade;
            if (w < 0.08) continue;

            bool moved = false;
            foreach (int idx in new[] { a, b })
            {
                var p = poses[idx];
                double dx = tx - p.Tx;
                double dy = ty - p.Ty;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist < 0.08) continue;
                if (dist > maxDisp)
                {
                    double s = maxDisp / dist;
                    dx *= s;
                    dy *= s;
                    dist = maxDisp;
                }
                double ax = dx * w;
                double ay = dy * w;
                double applied = Math.Sqrt(ax * ax + ay * ay);
                if (applied > maxApplied) maxApplied = applied;
                poses[idx] = new PointCloudIcp.RigidTransform
                {
                    Tx = p.Tx + ax,
                    Ty = p.Ty + ay,
                    Tz = p.Tz,
                    Yaw = p.Yaw, Pitch = 0, Roll = 0,
                    Rmse = p.Rmse, Iterations = p.Iterations
                };
                trajectory[idx] = poses[idx].ToPose(
                    trajectory[idx].Time, trajectory[idx].Label + "_csnap");
                moved = true;
            }
            if (moved) snaps++;
        }
        return snaps;
    }

    /// <summary>
    /// Arc-fraction XY pull toward frame-aligned HDM with |Δ| cap and mid-route weight boost.
    /// Used as light residual after dense pose-lock; ends fade so closed-loop pin stays.
    /// </summary>
    private static void ApplyBoundedArcPull(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        IReadOnlyList<(double X, double Y, double Z)> hdmAligned,
        double[] hdmArc,
        double hdmLen,
        double pullW,
        double maxDisp,
        string labelSuffix,
        ref int pulled,
        ref double maxApplied,
        ref double maxWUsed)
    {
        var lioArc = BuildArcLengthsXy(poses);
        double lioLen = lioArc[^1];
        if (lioLen <= 40 || hdmLen <= 40)
            return;

        for (int i = 0; i < poses.Count; i++)
        {
            double f = lioLen < 1e-6 ? 0 : lioArc[i] / lioLen;
            SampleXyAtArcFraction(hdmAligned, hdmArc, f, out double tx, out double ty);
            var p = poses[i];
            double dx = tx - p.Tx;
            double dy = ty - p.Ty;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < 0.05) continue;
            if (dist > maxDisp)
            {
                double s = maxDisp / dist;
                dx *= s;
                dy *= s;
                dist = maxDisp;
            }
            // Mid-route emphasis: sin(πf) ∈ [0,1], ends keep more LIO (anti ghost / gap).
            double mid = Math.Sin(Math.PI * Math.Clamp(f, 0, 1));
            double wPose = pullW * (0.62 + 0.38 * mid);
            if (wPose > maxWUsed) maxWUsed = wPose;
            double ax = dx * wPose;
            double ay = dy * wPose;
            double applied = Math.Sqrt(ax * ax + ay * ay);
            if (applied > maxApplied) maxApplied = applied;
            poses[i] = new PointCloudIcp.RigidTransform
            {
                Tx = p.Tx + ax,
                Ty = p.Ty + ay,
                Tz = p.Tz,
                Yaw = p.Yaw, Pitch = 0, Roll = 0,
                Rmse = p.Rmse, Iterations = p.Iterations
            };
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + labelSuffix);
            pulled++;
        }
    }

    /// <summary>Przenieś ścieżkę HDM do ramy LIO: start + heading (bez skalowania).</summary>
    private static void FrameAlignPathToLio(
        IReadOnlyList<PointCloudIcp.RigidTransform> lio,
        IReadOnlyList<(double X, double Y, double Z)> hdm,
        (double X, double Y, double Z)[] dst)
    {
        double lx0 = lio[0].Tx, ly0 = lio[0].Ty;
        double hx0 = hdm[0].X, hy0 = hdm[0].Y;
        InitialHeadingXy(lio, out double lioC, out double lioS);
        InitialHeadingXy(hdm, out double hdmC, out double hdmS);
        // R = R_lio * R_hdm^{-1}: rotate HDM heading onto LIO heading
        // cos(aL−aH)=cL*cH+sL*sH, sin(aL−aH)=sL*cH−cL*sH
        double cos = lioC * hdmC + lioS * hdmS;
        double sin = lioS * hdmC - lioC * hdmS;
        for (int i = 0; i < hdm.Count; i++)
        {
            double dx = hdm[i].X - hx0;
            double dy = hdm[i].Y - hy0;
            dst[i] = (
                lx0 + cos * dx - sin * dy,
                ly0 + sin * dx + cos * dy,
                hdm[i].Z);
        }
    }

    private static void InitialHeadingXy(
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        out double cos,
        out double sin)
    {
        double x0 = poses[0].Tx, y0 = poses[0].Ty;
        for (int i = 1; i < poses.Count; i++)
        {
            double dx = poses[i].Tx - x0, dy = poses[i].Ty - y0;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d >= 2.0)
            {
                cos = dx / d;
                sin = dy / d;
                return;
            }
        }
        cos = 1;
        sin = 0;
    }

    private static void InitialHeadingXy(
        IReadOnlyList<(double X, double Y, double Z)> pts,
        out double cos,
        out double sin)
    {
        double x0 = pts[0].X, y0 = pts[0].Y;
        for (int i = 1; i < pts.Count; i++)
        {
            double dx = pts[i].X - x0, dy = pts[i].Y - y0;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d >= 2.0)
            {
                cos = dx / d;
                sin = dy / d;
                return;
            }
        }
        cos = 1;
        sin = 0;
    }

    private static void ExtentsOfXy(
        IReadOnlyList<(double X, double Y, double Z)> pts,
        out double extX,
        out double extY)
    {
        extX = 0;
        extY = 0;
        if (pts.Count == 0) return;
        double minX = pts[0].X, maxX = pts[0].X, minY = pts[0].Y, maxY = pts[0].Y;
        for (int i = 1; i < pts.Count; i++)
        {
            double x = pts[i].X, y = pts[i].Y;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        extX = maxX - minX;
        extY = maxY - minY;
    }

    private static double[] BuildArcLengthsXy(IReadOnlyList<PointCloudIcp.RigidTransform> poses)
    {
        var arc = new double[poses.Count];
        for (int i = 1; i < poses.Count; i++)
        {
            double dx = poses[i].Tx - poses[i - 1].Tx;
            double dy = poses[i].Ty - poses[i - 1].Ty;
            arc[i] = arc[i - 1] + Math.Sqrt(dx * dx + dy * dy);
        }
        return arc;
    }

    private static double[] BuildArcLengthsXy(IReadOnlyList<(double X, double Y, double Z)> pts)
    {
        var arc = new double[pts.Count];
        for (int i = 1; i < pts.Count; i++)
        {
            double dx = pts[i].X - pts[i - 1].X;
            double dy = pts[i].Y - pts[i - 1].Y;
            arc[i] = arc[i - 1] + Math.Sqrt(dx * dx + dy * dy);
        }
        return arc;
    }

    private static void SampleXyAtArcFraction(
        IReadOnlyList<(double X, double Y, double Z)> pts,
        double[] arc,
        double frac,
        out double x,
        out double y)
    {
        frac = Math.Clamp(frac, 0, 1);
        double target = frac * arc[^1];
        if (target <= 0)
        {
            x = pts[0].X;
            y = pts[0].Y;
            return;
        }
        if (target >= arc[^1])
        {
            x = pts[^1].X;
            y = pts[^1].Y;
            return;
        }
        int hi = 1;
        while (hi < arc.Length && arc[hi] < target) hi++;
        int lo = hi - 1;
        double span = arc[hi] - arc[lo];
        double t = span < 1e-9 ? 0 : (target - arc[lo]) / span;
        x = pts[lo].X + (pts[hi].X - pts[lo].X) * t;
        y = pts[lo].Y + (pts[hi].Y - pts[lo].Y) * t;
    }

    /// <summary>Po merge: potwierdź że CSV/LAZ z tych samych (już survey-closed) poz.</summary>
    private static void NoteCloudTrajBound(
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        List<string> log,
        Action<string>? msg = null)
    {
        if (poses.Count < 2) return;
        double gap = LioSlamPipeline.FirstLastGapMeters(poses);
        PoseXyExtents(poses, out double x, out double y);
        string line =
            $"Cloud↔traj bound: LAZ+CSV z tych samych poz (gap≈{gap:F1} m, XY≈{x:F0}×{y:F0}) — " +
            "remesh po survey close (nie traj-only po locku).";
        log.Add(line);
        msg?.Invoke(line);
    }

    private static void PoseXyExtents(
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        out double extX,
        out double extY)
    {
        extX = 0;
        extY = 0;
        if (poses.Count == 0) return;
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
        extX = maxX - minX;
        extY = maxY - minY;
    }

    /// <summary>
    /// Soft-pull odometrii do HDM <c>session_poses.mrp</c> (arc-length + rigid Umeyama),
    /// potem lekki scale L→refLen z JSON. Gdy brak MRP: PCA + scale z JSON.
    /// <paramref name="msg"/> = progress (Phase1Cycles) — samo log.Add było niewidoczne.
    /// </summary>
    private static void TrySoftAlignLateralToHdMapping(
        string folder,
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        Action<string>? msg = null,
        double pullWeight = 0.55,
        string tag = "align")
    {
        void Note(string m)
        {
            log.Add(m);
            msg?.Invoke(m);
        }

        if (poses.Count < 8)
        {
            Note($"HDM soft-align ({tag}): skip — poses={poses.Count}");
            return;
        }

        double? refLen = TryReadHdMappingRefLength(folder);
        string? mrp = FindSessionPosesMrp(folder);
        if (mrp is null)
        {
            Note($"HDM soft-align ({tag}): brak session_poses.mrp pod {Path.GetFileName(folder.TrimEnd('\\', '/'))} " +
                 $"(szukano folder + lio_result_* recursive) — refLen scale only (bez cross-track morph)" +
                 (refLen is double rl0 ? $", HDMapping L≈{rl0:F0} m" : "") + ".");
            if (refLen is double rlMiss)
                TrySoftScalePathLength(poses, trajectory, rlMiss, log, msg, blend: 0.55);
            return;
        }

        try
        {
            var hdm = LoadSessionPosesMrp(mrp);
            if (hdm.Count < 4)
            {
                Note($"HDM soft-align ({tag}): MRP {Path.GetFileName(mrp)} za krótki ({hdm.Count} poz) — refLen scale only.");
                if (refLen is double rlShort)
                    TrySoftScalePathLength(poses, trajectory, rlShort, log, msg, blend: 0.55);
                return;
            }

            // Arc-length pairs LIO→HDM, then ONE rigid Umeyama on all poses.
            // Per-pose pull toward HDM samples + cross-track shrink were non-rigid morphs →
            // L/extent looked OK but cloud ghosted (streaks). Uniform scale still OK.
            var pairs = new List<UmeyamaSimilarity3D.Pair>();
            int take = Math.Min(64, Math.Min(poses.Count, hdm.Count));
            for (int k = 0; k < take; k++)
            {
                double f = take == 1 ? 0 : k / (double)(take - 1);
                int li = (int)Math.Round(f * (poses.Count - 1));
                int hi = (int)Math.Round(f * (hdm.Count - 1));
                var lp = poses[li];
                var hp = hdm[hi];
                pairs.Add(new UmeyamaSimilarity3D.Pair(lp.Tx, lp.Ty, lp.Tz, hp.X, hp.Y, hp.Z));
            }

            if (pairs.Count < 3)
            {
                Note($"HDM soft-align ({tag}): za mało par ({pairs.Count}) — bez morph (cloud-safe).");
                if (refLen is double rlShort2)
                    TrySoftScalePathLength(poses, trajectory, rlShort2, log, msg, blend: 0.55);
                return;
            }

            var xf = UmeyamaSimilarity3D.Fit(pairs, allowScale: false);
            // pullWeight < 0.5 (pre-SLAM) → skip; final rigid tylko gdy Umeyama sensowny
            // (RMSE≳40 m = zła para gęsta-LIO↔MRP — nie kręć chmurą w zły świat).
            bool applyRigid = pullWeight >= 0.5 && double.IsFinite(xf.Rmse) && xf.Rmse <= 40.0;
            double yawDelta = Math.Atan2(xf.R10, xf.R00);
            int pulled = 0;
            if (applyRigid)
            {
                for (int i = 0; i < poses.Count; i++)
                {
                    var p = poses[i];
                    xf.Apply(p.Tx, p.Ty, p.Tz, out double nx, out double ny, out _);
                    poses[i] = new PointCloudIcp.RigidTransform
                    {
                        Tx = nx,
                        Ty = ny,
                        Tz = p.Tz, // Z już z flatten — nie mieszaj HDM wysokością
                        Yaw = p.Yaw + yawDelta,
                        Pitch = 0,
                        Roll = 0,
                        Rmse = p.Rmse,
                        Iterations = p.Iterations
                    };
                    trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_hdm");
                    pulled++;
                }
            }
            Note($"HDM soft-align ({tag}): {Path.GetFileName(mrp)} n={hdm.Count} → " +
                 (applyRigid
                     ? $"rigid Umeyama {pulled} poz (yawΔ={yawDelta * 180 / Math.PI:F1}°, RMSE≈{xf.Rmse:F2} m"
                     : $"skip rigid (w={pullWeight:F2}, RMSE≈{xf.Rmse:F2} m — gate 40 m") +
                 (refLen is double rlOk ? $", refL≈{rlOk:F0}" : "") + ").");

            if (refLen is double rl)
                TrySoftScalePathLength(poses, trajectory, rl, log, msg, blend: tag == "final" ? 0.55 : 0.35);

            // Cross-track shrink = non-rigid → psuje rejestrację chmury. Celowo wyłączone.
            Note($"HDM soft-align ({tag}): cross-track morph OFF (cloud-safe; Y z odometrii+rigid).");
        }
        catch (Exception ex)
        {
            Note($"HDM soft-align ({tag}) nieudany: {ex.Message}");
            if (refLen is double rlEx)
                TrySoftScalePathLength(poses, trajectory, rlEx, log, msg, blend: 0.50);
        }
    }

    /// <summary>Miękka skala XY od startu, gdy L/refLen ∈ [0.55, 1.85].</summary>
    private static void TrySoftScalePathLength(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        double refLenMeters,
        List<string> log,
        Action<string>? msg = null,
        double blend = 0.55)
    {
        if (poses.Count < 8 || refLenMeters < 80) return;
        double ourL = 0;
        for (int i = 1; i < poses.Count; i++)
        {
            double dx = poses[i].Tx - poses[i - 1].Tx;
            double dy = poses[i].Ty - poses[i - 1].Ty;
            ourL += Math.Sqrt(dx * dx + dy * dy);
        }
        if (ourL < 50) return;
        double s = refLenMeters / ourL;
        if (s < 0.55 || s > 1.85) return;
        double sEff = 1.0 + Math.Clamp(blend, 0.1, 0.9) * (s - 1.0);
        if (Math.Abs(sEff - 1.0) < 0.02) return;
        double x0 = poses[0].Tx, y0 = poses[0].Ty;
        for (int i = 0; i < poses.Count; i++)
        {
            var p = poses[i];
            poses[i] = new PointCloudIcp.RigidTransform
            {
                Tx = x0 + (p.Tx - x0) * sEff,
                Ty = y0 + (p.Ty - y0) * sEff,
                Tz = p.Tz,
                Yaw = p.Yaw, Pitch = 0, Roll = 0,
                Rmse = p.Rmse, Iterations = p.Iterations
            };
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label);
        }
        string line = $"HDM soft-scale L: {ourL:F0}→~{ourL * sEff:F0} m (ref={refLenMeters:F0}, s={sEff:F3}).";
        log.Add(line);
        msg?.Invoke(line);
    }

    /// <summary>
    /// Bez MRP: gdy minor/major XY ≫ typowy korytarz MLS (~0.30), soft-shrink osi poprzecznej PCA.
    /// </summary>
    private static void TrySoftShrinkCrossTrack(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log,
        Action<string>? msg = null,
        double targetAspect = 0.30,
        double blend = 0.70)
    {
        if (poses.Count < 12) return;
        double cx = 0, cy = 0;
        for (int i = 0; i < poses.Count; i++)
        {
            cx += poses[i].Tx;
            cy += poses[i].Ty;
        }
        cx /= poses.Count;
        cy /= poses.Count;

        double sxx = 0, sxy = 0, syy = 0;
        for (int i = 0; i < poses.Count; i++)
        {
            double dx = poses[i].Tx - cx, dy = poses[i].Ty - cy;
            sxx += dx * dx;
            sxy += dx * dy;
            syy += dy * dy;
        }
        // Eigen 2×2: λ = (tr ± √((a−d)²+4b²))/2 for [[a,b],[b,d]]
        double tr = sxx + syy;
        double detDisc = (sxx - syy) * (sxx - syy) + 4.0 * sxy * sxy;
        double disc = Math.Sqrt(Math.Max(0, detDisc));
        double l1 = 0.5 * (tr + disc);
        double l2 = 0.5 * (tr - disc);
        if (l1 < 1e-6) return;
        double major = Math.Sqrt(l1 / poses.Count) * 2.0; // ~RMS→extent-ish
        double minor = Math.Sqrt(Math.Max(l2, 0) / poses.Count) * 2.0;
        // Prefer axis-aligned extent as sanity for "fat" Y
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        for (int i = 0; i < poses.Count; i++)
        {
            minX = Math.Min(minX, poses[i].Tx);
            maxX = Math.Max(maxX, poses[i].Tx);
            minY = Math.Min(minY, poses[i].Ty);
            maxY = Math.Max(maxY, poses[i].Ty);
        }
        double extX = maxX - minX, extY = maxY - minY;
        double majorExt = Math.Max(extX, extY);
        double minorExt = Math.Min(extX, extY);
        if (majorExt < 150) return;
        double aspect = minorExt / Math.Max(majorExt, 1e-6);
        if (aspect <= targetAspect * 1.15) return; // już wąski korytarz

        // PCA eigenvectors for major (λ1)
        double vx, vy;
        if (Math.Abs(sxy) > 1e-12 || Math.Abs(sxx - l1) > 1e-12)
        {
            vx = sxy;
            vy = l1 - sxx;
            if (Math.Abs(vx) + Math.Abs(vy) < 1e-12) { vx = l1 - syy; vy = sxy; }
        }
        else
        {
            vx = 1; vy = 0;
        }
        double vlen = Math.Sqrt(vx * vx + vy * vy);
        if (vlen < 1e-12) return;
        vx /= vlen; vy /= vlen;
        double ux = -vy, uy = vx; // minor axis

        double sy = Math.Clamp(targetAspect / aspect, 0.20, 0.95);
        double sMinor = 1.0 + blend * (sy - 1.0);
        for (int i = 0; i < poses.Count; i++)
        {
            var p = poses[i];
            double dx = p.Tx - cx, dy = p.Ty - cy;
            double along = dx * vx + dy * vy;
            double across = dx * ux + dy * uy;
            across *= sMinor;
            poses[i] = new PointCloudIcp.RigidTransform
            {
                Tx = cx + along * vx + across * ux,
                Ty = cy + along * vy + across * uy,
                Tz = p.Tz,
                Yaw = p.Yaw, Pitch = 0, Roll = 0,
                Rmse = p.Rmse, Iterations = p.Iterations
            };
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label + "_xtrack");
        }
        string line = $"MLS cross-track shrink: aspect {aspect:F2}→~{targetAspect:F2} " +
                      $"(s⊥={sMinor:F2}, XY {extX:F0}×{extY:F0}, PCA major≈{major:F0}).";
        log.Add(line);
        msg?.Invoke(line);
    }

    /// <summary>Szuka <c>*session_poses.mrp</c> w folderze / lio_result_* (1 poziom + recursive).</summary>
    public static string? FindSessionPosesMrp(string folder)
    {
        if (!Directory.Exists(folder)) return null;

        static string? PickBest(IEnumerable<string> files)
        {
            var list = files
                .Where(f => f.EndsWith(".mrp", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (list.Count == 0) return null;
            // Exact session_poses.mrp ≫ numbered 1/2/3session_poses.mrp (0193: 1session yawΔ≈163° vs session ≈1.7°).
            // Alpha sort otherwise picks "1session…" first ('1' < 's') and rigid HDM mis-orients the cloud.
            return list
                .OrderBy(f => SessionPosesMrpRank(Path.GetFileName(f) ?? ""))
                .ThenBy(f => Path.GetFileName(f) ?? "", StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }

        string? direct = PickBest(
            Directory.GetFiles(folder, "*session_poses*.mrp")
                .Concat(Directory.GetFiles(folder, "*poses*.mrp"))
                .Concat(Directory.GetFiles(folder, "*.mrp")));
        if (direct is not null) return direct;

        foreach (var sub in EnumerateLioResultDirs(folder))
        {
            string? hit = PickBest(
                Directory.GetFiles(sub, "*session_poses*.mrp")
                    .Concat(Directory.GetFiles(sub, "*poses*.mrp"))
                    .Concat(Directory.GetFiles(sub, "*.mrp")));
            if (hit is not null) return hit;
        }

        // Recursive safety net (HDM czasem trzyma MRP głębiej / kopia GT).
        try
        {
            string? deep = PickBest(Directory.EnumerateFiles(folder, "*.mrp", SearchOption.AllDirectories).Take(40));
            if (deep is not null) return deep;
        }
        catch
        {
            /* ignore ACL / too deep */
        }

        return null;
    }

    /// <summary>
    /// Rank MRP for HDM align: 0 = exact <c>session_poses.mrp</c>, 1 = other unnumbered *session_poses*,
    /// 2 = <c>Nsession_poses.mrp</c> (relative/partial), 3 = *poses*, 4 = other .mrp.
    /// </summary>
    internal static int SessionPosesMrpRank(string fileName)
    {
        string n = fileName ?? "";
        if (n.Equals("session_poses.mrp", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (n.Contains("session_poses", StringComparison.OrdinalIgnoreCase))
        {
            // 1session_poses.mrp / 2session_poses.mrp — relative frames, not absolute HDM path
            char c0 = n.Length > 0 ? n[0] : '\0';
            if (c0 >= '0' && c0 <= '9')
                return 2;
            return 1;
        }
        if (n.Contains("poses", StringComparison.OrdinalIgnoreCase))
            return 3;
        return 4;
    }

    /// <summary>Odczyt <c>total_length_calculated</c> z HDMapping_results*.json (wcześnie, przed TryCompare).</summary>
    public static double? TryReadHdMappingRefLength(string folder)
    {
        foreach (var lioDir in EnumerateLioResultDirs(folder))
        {
            string? resultsJson = Directory.GetFiles(lioDir, "HDMapping_results*.json").FirstOrDefault();
            if (resultsJson is null) continue;
            try
            {
                string txt = File.ReadAllText(resultsJson);
                const string key = "\"total_length_calculated\"";
                int idx = txt.IndexOf(key, StringComparison.Ordinal);
                if (idx < 0) continue;
                int colon = txt.IndexOf(':', idx);
                int end = txt.IndexOfAny([',', '}'], colon + 1);
                if (colon > 0 && end > colon &&
                    double.TryParse(txt.AsSpan(colon + 1, end - colon - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double L)
                    && L > 1)
                    return L;
            }
            catch
            {
                /* next */
            }
        }
        return null;
    }

    private static IEnumerable<string> EnumerateLioResultDirs(string folder)
    {
        if (!Directory.Exists(folder)) yield break;
        // Prefer step1 (_0) then others
        var dirs = Directory.GetDirectories(folder, "lio_result_*")
            .OrderBy(p =>
            {
                string name = Path.GetFileName(p) ?? "";
                if (name.EndsWith("_0", StringComparison.Ordinal)) return 0;
                if (name.EndsWith("_1", StringComparison.Ordinal)) return 1;
                return 2;
            })
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase);
        foreach (var d in dirs)
            yield return d;
    }

    /// <summary>
    /// HDM MRP: count + (filename + 4×4 row-major) × N → lista translacji (tx,ty,tz).
    /// Toleruje brak nazwy pliku (od razu wiersz macierzy) oraz 16 liczb w 1–4 liniach.
    /// </summary>
    public static List<(double X, double Y, double Z)> LoadSessionPosesMrp(string path)
    {
        var list = new List<(double X, double Y, double Z)>();
        var lines = File.ReadAllLines(path);
        int i = 0;
        while (i < lines.Length && string.IsNullOrWhiteSpace(lines[i])) i++;
        if (i >= lines.Length) return list;
        // optional count line (sam integer)
        if (int.TryParse(lines[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            && !lines[i].Contains('.') && lines[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length == 1)
            i++;

        while (i < lines.Length)
        {
            while (i < lines.Length && string.IsNullOrWhiteSpace(lines[i])) i++;
            if (i >= lines.Length) break;

            // Pomiń linię nazwy pliku, jeśli nie wygląda na wiersz macierzy (≥3 liczby).
            if (!LooksLikeMatrixRow(lines[i]))
                i++;

            var nums = new List<double>(16);
            while (i < lines.Length && nums.Count < 16)
            {
                while (i < lines.Length && string.IsNullOrWhiteSpace(lines[i])) i++;
                if (i >= lines.Length) break;
                if (!LooksLikeMatrixRow(lines[i]) && nums.Count == 0)
                    break; // niespodziewana nazwa — wyjście z bloku
                if (!LooksLikeMatrixRow(lines[i]))
                    break;
                foreach (var p in lines[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                        nums.Add(v);
                    if (nums.Count >= 16) break;
                }
                i++;
            }
            if (nums.Count < 12) break;
            // row-major 3×4: tx=nums[3], ty=nums[7], tz=nums[11]
            list.Add((nums[3], nums[7], nums[11]));
        }
        return list;
    }

    private static bool LooksLikeMatrixRow(string line)
    {
        var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 3) return false;
        int ok = 0;
        foreach (var s in p.Take(4))
        {
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                ok++;
        }
        return ok >= 3;
    }

    private static void TryCompareToHdMapping(
        string folder,
        List<TrajectoryPose> trajectory,
        out double? refLen,
        out double? poseRmse,
        List<string> log)
    {
        refLen = null;
        poseRmse = null;
        refLen = TryReadHdMappingRefLength(folder);
        if (refLen is double L)
        {
            string? jsonName = EnumerateLioResultDirs(folder)
                .Select(d => Directory.GetFiles(d, "HDMapping_results*.json").FirstOrDefault())
                .FirstOrDefault(f => f is not null);
            log.Add($"HDMapping results: L={L:F2} m" +
                    (jsonName is not null ? $" ({Path.GetFileName(jsonName)})" : ""));
        }

        string posesPath = Path.Combine(folder, "poses.reg");
        if (!File.Exists(posesPath)) return;
        try
        {
            var refPoses = LoadPosesReg(posesPath);
            int n = Math.Min(trajectory.Count, refPoses.Count);
            if (n < 2) return;
            // porównanie przyrostów długości (układy lokalne mogą się różnić początkiem)
            double sum = 0;
            int pairs = 0;
            for (int i = 1; i < n; i++)
            {
                double ax = trajectory[i].X - trajectory[i - 1].X;
                double ay = trajectory[i].Y - trajectory[i - 1].Y;
                double az = trajectory[i].Z - trajectory[i - 1].Z;
                double bx = refPoses[i].T.Tx - refPoses[i - 1].T.Tx;
                double by = refPoses[i].T.Ty - refPoses[i - 1].T.Ty;
                double bz = refPoses[i].T.Tz - refPoses[i - 1].T.Tz;
                double da = Math.Sqrt(ax * ax + ay * ay + az * az);
                double db = Math.Sqrt(bx * bx + by * by + bz * bz);
                double d = da - db;
                sum += d * d;
                pairs++;
            }
            poseRmse = pairs > 0 ? Math.Sqrt(sum / pairs) : null;
            log.Add($"Porównanie kroków z poses.reg: n={pairs}, RMSE ΔL≈{poseRmse:F3} m.");
        }
        catch (Exception ex)
        {
            log.Add("Porównanie poses.reg nieudane: " + ex.Message);
        }
    }

    /// <summary>
    /// Kolejność triad w IMU CSV (po timestampie). HDM Livox continuousScanning często daje
    /// <c>t gx gy gz ax ay az</c>; inne źródła <c>t ax ay az gx gy gz</c>.
    /// </summary>
    public enum ImuCsvColumnOrder
    {
        AccelThenGyro,
        GyroThenAccel
    }

    /// <summary>
    /// Auto-detect: triada z |mean(v)| ≈ g (1 lub 9.81) to accel — bez hardcodu skanu.
    /// </summary>
    public static ImuCsvColumnOrder DetectImuCsvColumnOrder(string path)
    {
        var rows = new List<(double C1, double C2, double C3, double C4, double C5, double C6)>(256);
        foreach (var line in File.ReadLines(path).Take(800))
        {
            if (!TryParseImuRow(line, out _, out double c1, out double c2, out double c3, out double c4, out double c5, out double c6))
                continue;
            rows.Add((c1, c2, c3, c4, c5, c6));
            if (rows.Count >= 400) break;
        }
        return DetectImuCsvColumnOrder(rows);
    }

    /// <summary>Smoke/diagnostics: ładuje jeden imu*.csv z auto-layout i liczy prior Δ.</summary>
    public static PointCloudIcp.RigidTransform EstimateImuPriorFromCsv(string path, out ImuCsvColumnOrder order)
    {
        order = DetectImuCsvColumnOrder(path);
        var list = new List<ImuSample>();
        foreach (var line in File.ReadLines(path).Take(100_000))
        {
            if (!TryParseImuRow(line, out long t, out double c1, out double c2, out double c3, out double c4, out double c5, out double c6))
                continue;
            list.Add(MapImuSample(t, c1, c2, c3, c4, c5, c6, order));
        }
        return EstimateImuDelta(list);
    }

    public static ImuCsvColumnOrder DetectImuCsvColumnOrder(
        IReadOnlyList<(double C1, double C2, double C3, double C4, double C5, double C6)> rows)
    {
        if (rows.Count < 8) return ImuCsvColumnOrder.AccelThenGyro;
        double m1 = MeanVectorMagnitude(rows, firstTriad: true);
        double m2 = MeanVectorMagnitude(rows, firstTriad: false);
        double d1 = DistanceToGravityUnits(m1);
        double d2 = DistanceToGravityUnits(m2);
        // Druga triada wyraźnie bliżej g → układ HDM (gyro, potem accel).
        if (d2 + 0.12 < d1) return ImuCsvColumnOrder.GyroThenAccel;
        return ImuCsvColumnOrder.AccelThenGyro;
    }

    private static double MeanVectorMagnitude(
        IReadOnlyList<(double C1, double C2, double C3, double C4, double C5, double C6)> rows,
        bool firstTriad)
    {
        double sx = 0, sy = 0, sz = 0;
        int n = rows.Count;
        for (int i = 0; i < n; i++)
        {
            var r = rows[i];
            if (firstTriad) { sx += r.C1; sy += r.C2; sz += r.C3; }
            else { sx += r.C4; sy += r.C5; sz += r.C6; }
        }
        sx /= n; sy /= n; sz /= n;
        return Math.Sqrt(sx * sx + sy * sy + sz * sz);
    }

    /// <summary>Odległość |mean| od g w jednostkach g (~1) lub m/s² (~9.81).</summary>
    private static double DistanceToGravityUnits(double mag)
    {
        if (!double.IsFinite(mag) || mag < 0) return double.PositiveInfinity;
        return Math.Min(Math.Abs(mag - 1.0), Math.Abs(mag - 9.80665));
    }

    private static Dictionary<int, List<ImuSample>> LoadImuIndex(string folder, out ImuCsvColumnOrder? detectedOrder)
    {
        var map = new Dictionary<int, List<ImuSample>>();
        detectedOrder = null;
        ImuCsvColumnOrder? folderOrder = null;
        foreach (var path in OrderContinuousFramePaths(Directory.GetFiles(folder, "imu*.csv")))
        {
            int idx = ExtractIndex(path);
            if (idx < 0) continue;
            folderOrder ??= DetectImuCsvColumnOrder(path);
            var order = folderOrder.Value;
            var list = new List<ImuSample>();
            // Pełny plik (cap 100k ≈ 8 min @ Mid-360 200 Hz) — Take(2000) ucinało Δ IMU na długich klatkach.
            foreach (var line in File.ReadLines(path).Take(100_000))
            {
                if (!TryParseImuRow(line, out long t, out double c1, out double c2, out double c3, out double c4, out double c5, out double c6))
                    continue;
                list.Add(MapImuSample(t, c1, c2, c3, c4, c5, c6, order));
            }
            map[idx] = list;
        }
        detectedOrder = folderOrder;
        return map;
    }

    private static ImuSample MapImuSample(
        long t, double c1, double c2, double c3, double c4, double c5, double c6, ImuCsvColumnOrder order)
    {
        return order == ImuCsvColumnOrder.GyroThenAccel
            ? new ImuSample(t, Ax: c4, Ay: c5, Az: c6, Gx: c1, Gy: c2, Gz: c3)
            : new ImuSample(t, Ax: c1, Ay: c2, Az: c3, Gx: c4, Gy: c5, Gz: c6);
    }

    private static bool TryParseImuRow(
        string line,
        out long t,
        out double c1, out double c2, out double c3,
        out double c4, out double c5, out double c6)
    {
        t = 0; c1 = c2 = c3 = c4 = c5 = c6 = 0;
        if (string.IsNullOrWhiteSpace(line)) return false;
        char ch0 = line[0];
        if (ch0 is '#' or '/' or 'a' or 'A' or 't' or 'T') return false; // header / comment
        var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 7) return false;
        if (!TryParseImuTimestamp(p[0], out t)) return false;
        return TryD(p[1], out c1) && TryD(p[2], out c2) && TryD(p[3], out c3)
               && TryD(p[4], out c4) && TryD(p[5], out c5) && TryD(p[6], out c6);
    }

    /// <summary>
    /// Timestamp → long. Integer ns/µs as-is; fractional / small → sekundy×1e9 (ns),
    /// żeby EstimateImuDelta mógł auto-wykryć skalę spójnie z Mandeye.
    /// </summary>
    private static bool TryParseImuTimestamp(string raw, out long t)
    {
        t = 0;
        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out t))
            return true;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double td)
            || !double.IsFinite(td))
            return false;
        // Unix-sec / boot-sec z ułamkiem (< ~3e4 lat w ns) → zapisz jako ns.
        if (Math.Abs(td) < 1e12)
            t = (long)Math.Round(td * 1e9);
        else
            t = (long)Math.Round(td);
        return true;
    }

    /// <summary>Relative IMU pitch/roll for one odometry window (start frame = 0).</summary>
    public readonly record struct ImuWindowAttitude(double Pitch, double Roll, bool Valid);

    /// <summary>
    /// Pitch/roll from mean accelerometer gravity. <paramref name="gravityNegativeZ"/> selects
    /// Mandeye-like −Z vs deskew +Z. Yaw is unobservable from gravity alone.
    /// </summary>
    public static bool TryEstimateImuPitchRollPublic(
        IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)> samples,
        bool gravityNegativeZ,
        out double pitch,
        out double roll)
    {
        pitch = 0;
        roll = 0;
        var list = ToImuSampleList(samples);
        return list is not null && TryEstimateImuPitchRoll(list, gravityNegativeZ, out pitch, out roll);
    }

    /// <summary>True when the first usable IMU window has mean Az &lt; 0 (Mandeye / −Z gravity).</summary>
    public static bool DetectImuGravityNegativeZPublic(
        IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)> samples)
    {
        var list = ToImuSampleList(samples);
        return list is not null && TryMeanAccel(list, out _, out _, out double az) && az < 0;
    }

    /// <summary>
    /// Seed IMU (publiczny dla smoke). Gyro→yaw (bias), accel→T po odjęciu g z prefixu.
    /// Gdy |T| clampowane — yaw też (asymetria scale/yaw → spiral).
    /// </summary>
    public static PointCloudIcp.RigidTransform EstimateImuDeltaPublic(
        IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)> samples)
    {
        if (samples.Count < 2) return PointCloudIcp.RigidTransform.Identity;
        var list = new List<ImuSample>(samples.Count);
        foreach (var s in samples)
            list.Add(new ImuSample(s.T, s.Ax, s.Ay, s.Az, s.Gx, s.Gy, s.Gz));
        return EstimateImuDelta(list);
    }

    public static bool IsImuSeedTrustworthy(PointCloudIcp.RigidTransform seed)
    {
        double t = SeedTranslationMeters(seed);
        double yaw = Math.Abs(NormalizeAngle(seed.Yaw));
        // Pełny trust (T+yaw) tylko gdy jest sensowna translacja.
        if (t < 0.25) return false;
        if (yaw / Math.Max(t, 0.08) > 1.15) return false;
        return true;
    }

    /// <summary>
    /// Gyro yaw jest użyteczny także gdy |T|≈0 (MLS const-speed).
    /// Osobno od <see cref="IsImuSeedTrustworthy"/> — bramka kąta ICP vs wander.
    /// </summary>
    public static bool IsImuYawTrustworthy(PointCloudIcp.RigidTransform seed)
    {
        double yaw = Math.Abs(NormalizeAngle(seed.Yaw));
        // Pusty seed / absurd — nie gate'uj; yaw z gyro, także zakręt w rzadkiej klatce — tak.
        if (yaw < 1e-6) return false;
        if (yaw > 40.0 * Math.PI / 180.0) return false;
        return true;
    }

    /// <summary>
    /// Weak |T| still scales translation. Gyro yaw is kept: correspondence radius
    /// cannot recover a corner that the seed blend crushed.
    /// </summary>
    private static double ImuYawSeedScale(PointCloudIcp.RigidTransform seed, double translationScale)
    {
        if (IsImuSeedTrustworthy(seed))
            return translationScale;
        double yaw = Math.Abs(NormalizeAngle(seed.Yaw));
        if (yaw > 1e-4 && yaw <= 90.0 * Math.PI / 180.0)
            return 1.0;
        return translationScale;
    }

    private static double SeedTranslationMeters(PointCloudIcp.RigidTransform s) =>
        Math.Sqrt(s.Tx * s.Tx + s.Ty * s.Ty + s.Tz * s.Tz);

    /// <summary>
    /// MLS naziemne: zamroź pitch/roll, ogranicz Tz i lateral Ty (PC Z=581 / Y=242).
    /// Soft keep=0.45 — agresywne Ty×0.22+non-holonomic (58c36ab) rozdmuchało Y/close.
    /// </summary>
    private static PointCloudIcp.RigidTransform ClampMlsGroundDelta(PointCloudIcp.RigidTransform d)
    {
        const double maxTz = 0.06;
        const double lateralKeep = 0.45;
        return new PointCloudIcp.RigidTransform
        {
            Tx = d.Tx,
            Ty = d.Ty * lateralKeep,
            Tz = Math.Clamp(d.Tz, -maxTz, maxTz),
            Yaw = d.Yaw,
            Pitch = 0,
            Roll = 0,
            Rmse = d.Rmse,
            Iterations = d.Iterations
        };
    }

    /// <summary>
    /// Po odometrii: zetnij skumulowany drift wysokości do ±2.5 m od startu; pitch/roll=0.
    /// </summary>
    private static void FlattenMlsAltitude(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        List<string> log)
    {
        if (poses.Count < 2) return;
        double z0 = poses[0].Tz;
        double maxAbs = 0;
        for (int i = 0; i < poses.Count; i++)
        {
            var p = poses[i];
            double zRel = Math.Clamp(p.Tz - z0, -2.5, 2.5);
            maxAbs = Math.Max(maxAbs, Math.Abs(p.Tz - z0));
            poses[i] = new PointCloudIcp.RigidTransform
            {
                Tx = p.Tx, Ty = p.Ty, Tz = z0 + zRel,
                Yaw = p.Yaw, Pitch = 0, Roll = 0,
                Rmse = p.Rmse, Iterations = p.Iterations
            };
            trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label);
        }
        if (maxAbs > 3.0)
            log.Add($"MLS flatten Z: peak |ΔZ| vs start było {maxAbs:F1} m → clamp ±2.5 m, pitch/roll=0.");
    }

    public static PointCloudIcp.RigidTransform SanitizeImuSeed(PointCloudIcp.RigidTransform seed)
    {
        double yaw = NormalizeAngle(seed.Yaw);
        double t = SeedTranslationMeters(seed);
        double yawAbs = Math.Abs(yaw);
        // GEO-227: przy |T|≈0 (MLS const-speed) NIE tłum yaw przez t/0.08 —
        // to zabijało jedyny dobry sygnał IMU (gyro) → ICP yaw wander → L↑ extent↓.
        if (t < 0.25)
        {
            const double maxYawWeak = 45.0 * Math.PI / 180.0;
            if (yawAbs > maxYawWeak && yawAbs > 1e-9)
                yaw *= maxYawWeak / yawAbs;
            return PointCloudIcp.RigidTransform.FromYawPitchRoll(
                yaw, seed.Pitch * 0.25, seed.Roll * 0.25,
                seed.Tx, seed.Ty, seed.Tz);
        }
        // CV can lift a weak translation just over 0.25 m. Curvature trust would then
        // crush a real corner (45° → ~11°) and the walk continues straight.
        if (yawAbs >= 15.0 * Math.PI / 180.0 && t < 0.40)
        {
            const double maxYawTurn = 45.0 * Math.PI / 180.0;
            if (yawAbs > maxYawTurn && yawAbs > 1e-9)
                yaw *= maxYawTurn / yawAbs;
            return PointCloudIcp.RigidTransform.FromYawPitchRoll(
                yaw, seed.Pitch, seed.Roll, seed.Tx, seed.Ty, seed.Tz);
        }
        double trust = 1.0;
        double curv = yawAbs / Math.Max(t, 0.08);
        // A corner (|yaw| large, walking step) is not an IMU spike. Curvature trust
        // cut a 90° turn to ~47° and the scan kept translating past the corner.
        if (curv > 0.55 && !(yawAbs > 40.0 * Math.PI / 180.0 && t >= 0.45 && t <= 3.0))
            trust = Math.Clamp(0.55 / curv, 0.12, 1.0);
        const double maxYaw = 32.0 * Math.PI / 180.0;
        if (yawAbs * trust > maxYaw && yawAbs > 1e-9)
            trust *= maxYaw / (yawAbs * trust);
        if (trust >= 0.999) return seed;
        return PointCloudIcp.RigidTransform.FromYawPitchRoll(
            yaw * trust, seed.Pitch * trust, seed.Roll * trust,
            seed.Tx, seed.Ty, seed.Tz);
    }

    private static PointCloudIcp.RigidTransform EstimateImuDelta(List<ImuSample> samples)
    {
        if (samples.Count < 2) return PointCloudIcp.RigidTransform.Identity;
        int n = samples.Count;
        int biasN = Math.Clamp(n / 10, 4, 24);
        double gAx = 0, gAy = 0, gAz = 0;
        double bGx = 0, bGy = 0, bGz = 0;
        for (int i = 0; i < biasN; i++)
        {
            gAx += samples[i].Ax;
            gAy += samples[i].Ay;
            gAz += samples[i].Az;
            bGx += samples[i].Gx;
            bGy += samples[i].Gy;
            bGz += samples[i].Gz;
        }
        gAx /= biasN; gAy /= biasN; gAz /= biasN;
        bGx /= biasN; bGy /= biasN; bGz /= biasN;
        double gMag = Math.Sqrt(gAx * gAx + gAy * gAy + gAz * gAz);
        double accelToG = gMag > 3.0 ? 1.0 / 9.80665 : 1.0;
        bool negZ = gAz < 0;
        TryEstimateImuPitchRoll(samples, negZ, out double pitch0, out double roll0);

        double[] gyroAbs = new double[n];
        for (int i = 0; i < n; i++)
        {
            double gx = samples[i].Gx - bGx, gy = samples[i].Gy - bGy, gz = samples[i].Gz - bGz;
            gyroAbs[i] = Math.Sqrt(gx * gx + gy * gy + gz * gz);
        }
        var gyroSorted = (double[])gyroAbs.Clone();
        Array.Sort(gyroSorted);
        double gyroMed = gyroSorted[n / 2];
        double gyroCap = Math.Max(gyroMed * 4.5, 0.35);

        double timeScale = DetectImuTimeScaleToSeconds(samples);
        const double gMs2 = 9.80665;
        var pose = PointCloudIcp.RigidTransform.FromYawPitchRoll(0, pitch0, roll0, 0, 0, 0);
        double gWx = (pose.R00 * gAx + pose.R01 * gAy + pose.R02 * gAz) * accelToG * gMs2;
        double gWy = (pose.R10 * gAx + pose.R11 * gAy + pose.R12 * gAz) * accelToG * gMs2;
        double gWz = (pose.R20 * gAx + pose.R21 * gAy + pose.R22 * gAz) * accelToG * gMs2;
        double vx = 0, vy = 0, vz = 0;
        double x = 0, y = 0, z = 0;
        const double velLeak = 0.992;
        for (int i = 1; i < n; i++)
        {
            double dt = (samples[i].T - samples[i - 1].T) * timeScale;
            if (dt <= 0 || dt > 0.05) dt = ScannerSensorProfiles.ActiveContinuous.ImuDtSeconds;
            bool spike = gyroAbs[i] > gyroCap;
            double gx = spike ? 0 : samples[i].Gx - bGx;
            double gy = spike ? 0 : samples[i].Gy - bGy;
            double gz = spike ? 0 : samples[i].Gz - bGz;
            // Full gyro: yaw from the vertical component of ω in the current attitude,
            // not gz alone. Pitch sign stays asin(ax) for −Z gravity.
            double yawRate = pose.R20 * gx + pose.R21 * gy + pose.R22 * gz;
            double yaw = pose.Yaw + yawRate * dt;
            double pitch = pose.Pitch + (pose.R10 * gx + pose.R11 * gy + pose.R12 * gz) * dt * 0.15;
            double roll = pose.Roll + (pose.R00 * gx + pose.R01 * gy + pose.R02 * gz) * dt * 0.15;
            pose = PointCloudIcp.RigidTransform.FromYawPitchRoll(yaw, pitch, roll, x, y, z);

            double ax = samples[i].Ax * accelToG;
            double ay = samples[i].Ay * accelToG;
            double az = samples[i].Az * accelToG;
            if (spike) { ax *= 0.15; ay *= 0.15; az *= 0.15; }
            double awx = (pose.R00 * ax + pose.R01 * ay + pose.R02 * az) * gMs2;
            double awy = (pose.R10 * ax + pose.R11 * ay + pose.R12 * az) * gMs2;
            double awz = (pose.R20 * ax + pose.R21 * ay + pose.R22 * az) * gMs2;
            vx = vx * velLeak + (awx - gWx) * dt;
            vy = vy * velLeak + (awy - gWy) * dt;
            vz = vz * velLeak + (awz - gWz) * dt;
            x += vx * dt;
            y += vy * dt;
            z += vz * dt;
            pose = PointCloudIcp.RigidTransform.FromYawPitchRoll(pose.Yaw, pose.Pitch, pose.Roll, x, y, z);
        }

        double len = Math.Sqrt(x * x + y * y);
        const double maxT = 12.0;
        double scaleT = len > maxT && len > 1e-9 ? maxT / len : 1.0;
        double yawScaled = pose.Yaw * scaleT;
        const double maxYaw = 35.0 * Math.PI / 180.0;
        double yawAbs = Math.Abs(yawScaled);
        if (yawAbs > maxYaw && yawAbs > 1e-9)
            yawScaled *= maxYaw / yawAbs;
        var raw = PointCloudIcp.RigidTransform.FromYawPitchRoll(
            yawScaled, pose.Pitch - pitch0, pose.Roll - roll0,
            x * scaleT, y * scaleT, Math.Clamp(z * scaleT, -0.5, 0.5));
        return SanitizeImuSeed(raw);
    }

    private static List<ImuSample>? ToImuSampleList(
        IReadOnlyList<(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz)>? samples)
    {
        if (samples is null || samples.Count == 0) return null;
        var list = new List<ImuSample>(samples.Count);
        foreach (var s in samples)
            list.Add(new ImuSample(s.T, s.Ax, s.Ay, s.Az, s.Gx, s.Gy, s.Gz));
        return list;
    }

    private static bool TryMeanAccel(List<ImuSample> samples, out double ax, out double ay, out double az)
    {
        ax = ay = az = 0;
        if (samples.Count < 2) return false;
        int used = 0;
        double sx = 0, sy = 0, sz = 0;
        // Prefer near-|g| samples so walking linear accel does not tilt the mean.
        for (int i = 0; i < samples.Count; i++)
        {
            double x = samples[i].Ax, y = samples[i].Ay, z = samples[i].Az;
            double m = Math.Sqrt(x * x + y * y + z * z);
            if (m < 0.2) continue;
            sx += x; sy += y; sz += z;
            used++;
        }
        if (used < 2) return false;
        ax = sx / used; ay = sy / used; az = sz / used;
        double mag = Math.Sqrt(ax * ax + ay * ay + az * az);
        if (mag < 0.2) return false;
        double target = mag < 3.0 ? 1.0 : 9.81;
        // Keep direction; unit length is enough for pitch/roll.
        ax /= mag; ay /= mag; az /= mag;
        _ = target;
        return true;
    }

    private static bool TryEstimateImuPitchRoll(
        List<ImuSample> samples, bool gravityNegativeZ, out double pitch, out double roll)
    {
        pitch = 0;
        roll = 0;
        if (!TryMeanAccel(samples, out double ax, out double ay, out double az))
            return false;
        if (gravityNegativeZ)
        {
            // Mandeye: rest accel ≈ (sin tilt, 0, −cos tilt). R20=−sin(pitch) ⇒ pitch=asin(ax).
            pitch = Math.Asin(Math.Clamp(ax, -1.0, 1.0));
            roll = Math.Atan2(-ay, -az);
        }
        else
        {
            // Deskew convention: gravity in sensor = R^T [0,0,1] = (R20, R21, R22).
            pitch = Math.Asin(Math.Clamp(-ax, -1.0, 1.0));
            roll = Math.Atan2(ay, az);
        }
        return double.IsFinite(pitch) && double.IsFinite(roll);
    }

    private static ImuWindowAttitude[]? BuildRelativeImuAttitude(
        IReadOnlyList<List<ImuSample>?> imuPerFrame,
        Action<string>? msg)
    {
        if (imuPerFrame.Count == 0) return null;
        int first = -1;
        bool negZ = false;
        for (int i = 0; i < imuPerFrame.Count; i++)
        {
            var samples = imuPerFrame[i];
            if (samples is null || !TryMeanAccel(samples, out _, out _, out double az0))
                continue;
            first = i;
            negZ = az0 < 0;
            break;
        }
        if (first < 0) return null;

        var absP = new double[imuPerFrame.Count];
        var absR = new double[imuPerFrame.Count];
        var valid = new bool[imuPerFrame.Count];
        int nValid = 0;
        for (int i = 0; i < imuPerFrame.Count; i++)
        {
            var samples = imuPerFrame[i];
            if (samples is null || !TryEstimateImuPitchRoll(samples, negZ, out absP[i], out absR[i]))
                continue;
            valid[i] = true;
            nValid++;
        }
        if (nValid == 0 || !valid[first]) return null;

        double p0 = absP[first], r0 = absR[first];
        var rel = new ImuWindowAttitude[imuPerFrame.Count];
        for (int i = 0; i < imuPerFrame.Count; i++)
        {
            if (!valid[i])
            {
                rel[i] = new ImuWindowAttitude(0, 0, false);
                continue;
            }
            // Keep gravity pitch/roll in the first-sensor frame. Do not subtract the
            // first file to zero, and do not flip pitch = asin(ax) for −Z gravity.
            rel[i] = new ImuWindowAttitude(absP[i], absR[i], true);
        }
        // Fill gaps from the previous valid window so a missing csv does not drop the constraint.
        ImuWindowAttitude last = rel[first];
        for (int i = 0; i < rel.Length; i++)
        {
            if (rel[i].Valid) last = rel[i];
            else rel[i] = last;
        }
        last = rel[first];
        for (int i = first - 1; i >= 0; i--)
        {
            if (imuPerFrame[i] is not null && valid[i]) last = rel[i];
            else if (!valid[i]) rel[i] = last;
        }

        msg?.Invoke(
            $"IMU attitude: gravity {(negZ ? "−Z" : "+Z")}, pitch/roll z accel " +
            $"(start tilt≈{Math.Sqrt(p0 * p0 + r0 * r0) * 180.0 / Math.PI:F1}°, Hybrid LIO).");
        return rel;
    }

    private static void ApplyImuAttitudeDeltas(
        IList<PointCloudIcp.RigidTransform> seeds,
        IReadOnlyList<ImuWindowAttitude> att)
    {
        int n = Math.Min(seeds.Count, att.Count);
        for (int i = 1; i < n; i++)
        {
            if (!att[i].Valid || !att[i - 1].Valid) continue;
            var s = seeds[i];
            seeds[i] = PointCloudIcp.RigidTransform.FromYawPitchRoll(
                s.Yaw,
                NormalizeAngle(att[i].Pitch - att[i - 1].Pitch),
                NormalizeAngle(att[i].Roll - att[i - 1].Roll),
                s.Tx, s.Ty, s.Tz);
        }
    }

    private static ImuWindowAttitude[]? ExpandImuAttitudeToWindows(
        IReadOnlyList<ImuWindowAttitude>? frameAtt,
        IReadOnlyList<int> windowSourceFrame)
    {
        if (frameAtt is null || frameAtt.Count == 0) return null;
        var win = new ImuWindowAttitude[windowSourceFrame.Count];
        for (int w = 0; w < windowSourceFrame.Count; w++)
        {
            int f = windowSourceFrame[w];
            win[w] = (uint)f < (uint)frameAtt.Count ? frameAtt[f] : new ImuWindowAttitude(0, 0, false);
        }
        return win;
    }

    private static bool TryImuAttitude(
        IReadOnlyList<ImuWindowAttitude>? att, int index, out double pitch, out double roll)
    {
        pitch = 0;
        roll = 0;
        if (att is null || (uint)index >= (uint)att.Count || !att[index].Valid)
            return false;
        pitch = att[index].Pitch;
        roll = att[index].Roll;
        return true;
    }

    private static PointCloudIcp.RigidTransform WithPitchRoll(
        PointCloudIcp.RigidTransform t, double pitch, double roll) =>
        PointCloudIcp.RigidTransform.FromYawPitchRoll(t.Yaw, pitch, roll, t.Tx, t.Ty, t.Tz) with
        {
            Rmse = t.Rmse,
            Iterations = t.Iterations
        };

    private static PointCloudIcp.RigidTransform AsMatrix(PointCloudIcp.RigidTransform t) =>
        t.HasMatrix
            ? t
            : PointCloudIcp.RigidTransform.FromYawPitchRoll(t.Yaw, t.Pitch, t.Roll, t.Tx, t.Ty, t.Tz);

    private static double MedianStepMeters(List<double> steps)
    {
        if (steps.Count == 0) return 0;
        var ordered = steps.OrderBy(v => v).ToList();
        return ordered[ordered.Count / 2];
    }

    private static double LowerQuartileStepMeters(List<double> steps)
    {
        if (steps.Count == 0) return 0;
        var ordered = steps.OrderBy(v => v).ToList();
        return ordered[ordered.Count / 4];
    }

    /// <summary>
    /// ICP in a frame centered on the predicted world pose. Euler ICP rotates about the
    /// coordinate origin; a scan already placed tens of metres away loses the along-track step.
    /// The returned correction is the world left multiplier (DLIO T_corr).
    /// </summary>
    private static PointCloudIcp.RigidTransform AlignWorldCentered(
        PointCloudBuffer sourceWorld,
        PointCloudBuffer targetWorld,
        PointCloudIcp.RigidTransform predictedAbs,
        int maxIterations,
        double voxelSize,
        bool pointToPlane,
        int maxSamples,
        bool multiScale,
        bool trimmed,
        bool huber,
        bool normalConsistency,
        bool planarMotion)
    {
        double cx = predictedAbs.Tx, cy = predictedAbs.Ty, cz = predictedAbs.Tz;
        var src = ShiftCloud(sourceWorld, -cx, -cy, -cz);
        var dst = ShiftCloud(targetWorld, -cx, -cy, -cz);
        var centered = PointCloudIcp.Align(
            src, dst, maxIterations, voxelSize, pointToPlane, maxSamples,
            multiScale, trimmed, huber, normalConsistency, planarMotion);
        if (!double.IsFinite(centered.Rmse))
            return centered;
        return WorldCorrectionFromCentered(centered, cx, cy, cz);
    }

    /// <summary>
    /// True when sliding the placed scan along the step changes how well it overlaps the map.
    /// A corridor of two side walls looks the same after that slide; a start or end wall does not.
    /// </summary>
    private static bool SlideChangesOverlap(
        PointCloudBuffer seeded, PointCloudBuffer map, double dx, double dy, double dz)
    {
        double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (len < 0.20 || seeded.Count < 40 || map.Count < 40) return true;
        dx = dx / len * 0.45;
        dy = dy / len * 0.45;
        dz = dz / len * 0.45;
        var grid = BuildOverlapGrid(map, 0.50);
        double here = OverlapFraction(seeded, map, grid, 0, 0, 0);
        double fwd = OverlapFraction(seeded, map, grid, dx, dy, dz);
        double back = OverlapFraction(seeded, map, grid, -dx, -dy, -dz);
        // Degenerate only when the scan already overlaps the map and a slide keeps that overlap.
        // A poor overlap is not evidence that along-track is free.
        bool slideKeepsOverlap = here >= 0.96 && fwd >= 0.96 && back >= 0.96;
        return !slideKeepsOverlap;
    }

    private static Dictionary<(int, int, int), List<int>> BuildOverlapGrid(PointCloudBuffer map, double cell)
    {
        var grid = new Dictionary<(int, int, int), List<int>>();
        for (int i = 0; i < map.Count; i++)
        {
            var key = (
                (int)Math.Floor((map.OriginX + map.X[i]) / cell),
                (int)Math.Floor((map.OriginY + map.Y[i]) / cell),
                (int)Math.Floor((map.OriginZ + map.Z[i]) / cell));
            if (!grid.TryGetValue(key, out var list))
            {
                list = new List<int>(4);
                grid[key] = list;
            }
            list.Add(i);
        }
        return grid;
    }

    private static double OverlapFraction(
        PointCloudBuffer src, PointCloudBuffer map,
        Dictionary<(int, int, int), List<int>> grid,
        double dx, double dy, double dz)
    {
        int step = Math.Max(1, src.Count / 280);
        int hit = 0, n = 0;
        const double max2 = 0.38 * 0.38;
        for (int i = 0; i < src.Count; i += step)
        {
            double x = src.OriginX + src.X[i] + dx;
            double y = src.OriginY + src.Y[i] + dy;
            double z = src.OriginZ + src.Z[i] + dz;
            n++;
            int cx = (int)Math.Floor(x / 0.50);
            int cy = (int)Math.Floor(y / 0.50);
            int cz = (int)Math.Floor(z / 0.50);
            bool found = false;
            for (int ox = -1; ox <= 1 && !found; ox++)
            for (int oy = -1; oy <= 1 && !found; oy++)
            for (int oz = -1; oz <= 1 && !found; oz++)
            {
                if (!grid.TryGetValue((cx + ox, cy + oy, cz + oz), out var list)) continue;
                foreach (int j in list)
                {
                    double mx = map.OriginX + map.X[j] - x;
                    double my = map.OriginY + map.Y[j] - y;
                    double mz = map.OriginZ + map.Z[j] - z;
                    if (mx * mx + my * my + mz * mz <= max2) { found = true; break; }
                }
            }
            if (found) hit++;
        }
        return n == 0 ? 1 : hit / (double)n;
    }

    private static PointCloudBuffer ShiftCloud(PointCloudBuffer src, double dx, double dy, double dz)
    {
        var dst = new PointCloudBuffer { Name = src.Name, ScannerKind = src.ScannerKind };
        dst.SetOrigin(0, 0, 0);
        var inten = src.Intensity;
        for (int i = 0; i < src.Count; i++)
        {
            float wx = (float)(src.OriginX + src.X[i] + dx);
            float wy = (float)(src.OriginY + src.Y[i] + dy);
            float wz = (float)(src.OriginZ + src.Z[i] + dz);
            float intensity = inten is not null && i < inten.Length ? inten[i] : 0f;
            dst.AddLocalPoint(wx, wy, wz, intensity);
        }
        dst.Trim();
        return dst;
    }

    /// <summary>Centered correction C, world point p: p' = R(p - c) + t + c.</summary>
    private static PointCloudIcp.RigidTransform WorldCorrectionFromCentered(
        PointCloudIcp.RigidTransform centered, double cx, double cy, double cz)
    {
        var m = AsMatrix(centered);
        double tx = cx + m.Tx - (m.R00 * cx + m.R01 * cy + m.R02 * cz);
        double ty = cy + m.Ty - (m.R10 * cx + m.R11 * cy + m.R12 * cz);
        double tz = cz + m.Tz - (m.R20 * cx + m.R21 * cy + m.R22 * cz);
        return PointCloudIcp.RigidTransform.FromMatrixRows(
            new[] { m.R00, m.R01, m.R02, tx },
            new[] { m.R10, m.R11, m.R12, ty },
            new[] { m.R20, m.R21, m.R22, tz }) with
        {
            Rmse = centered.Rmse,
            Iterations = centered.Iterations
        };
    }

    /// <summary>Inverse rigid transform, translation in the source frame.</summary>
    private static PointCloudIcp.RigidTransform InverseRigid(PointCloudIcp.RigidTransform t)
    {
        var m = AsMatrix(t);
        double tx = -(m.R00 * m.Tx + m.R10 * m.Ty + m.R20 * m.Tz);
        double ty = -(m.R01 * m.Tx + m.R11 * m.Ty + m.R21 * m.Tz);
        double tz = -(m.R02 * m.Tx + m.R12 * m.Ty + m.R22 * m.Tz);
        return PointCloudIcp.RigidTransform.FromMatrixRows(
            new[] { m.R00, m.R10, m.R20, tx },
            new[] { m.R01, m.R11, m.R21, ty },
            new[] { m.R02, m.R12, m.R22, tz }) with
        {
            Rmse = t.Rmse,
            Iterations = t.Iterations
        };
    }

    /// <summary>Relative step δ with Compose(from, δ) = to.</summary>
    private static PointCloudIcp.RigidTransform RelativeRigid(
        PointCloudIcp.RigidTransform from, PointCloudIcp.RigidTransform to) =>
        PointCloudProcessingPipeline.ComposePublic(InverseRigid(from), to);

    private static void SnapPosesToImuAttitude(
        List<PointCloudIcp.RigidTransform> poses,
        List<TrajectoryPose> trajectory,
        IReadOnlyList<ImuWindowAttitude>? att,
        List<string> log)
    {
        if (att is null || poses.Count == 0) return;
        int snapped = 0;
        int n = Math.Min(poses.Count, att.Count);
        for (int i = 0; i < n; i++)
        {
            if (!att[i].Valid) continue;
            var p = poses[i];
            if (Math.Abs(NormalizeAngle(p.Pitch - att[i].Pitch)) < 1e-9
                && Math.Abs(NormalizeAngle(p.Roll - att[i].Roll)) < 1e-9)
                continue;
            poses[i] = WithPitchRoll(p, att[i].Pitch, att[i].Roll);
            if (i < trajectory.Count)
                trajectory[i] = poses[i].ToPose(trajectory[i].Time, trajectory[i].Label);
            snapped++;
        }
        if (snapped > 0)
            log.Add($"IMU pitch/roll: przypięto {snapped}/{n} póz do attitude accel (odrzut ICP).");
    }

    /// <summary>
    /// Filtr 3D od sensora (lokalne 0,0,0) — nie od centroidu chmury (asymetria MLS psuje ściany).
    /// </summary>
    private static PointCloudBuffer FilterRange(PointCloudBuffer cloud, double minR, double maxR) =>
        FilterRangeCore(cloud, minR, maxR, xyOnly: false);

    /// <summary>HDM <c>filter_threshold_xy_inner/outer</c> — zasięg w XY od sensora.</summary>
    private static PointCloudBuffer FilterRangeXyFromSensor(PointCloudBuffer cloud, double minXy, double maxXy) =>
        FilterRangeCore(cloud, minXy, maxXy, xyOnly: true);

    private static PointCloudBuffer FilterRangeCore(PointCloudBuffer cloud, double minR, double maxR, bool xyOnly)
    {
        if (cloud.Count == 0) return cloud;
        int n = cloud.Count;
        double min2 = minR * minR, max2 = maxR * maxR;
        // HDM filter_threshold_xy = dystans od SENSORA. AddWorldPoint ustawia Origin na
        // pierwszy zachowany punkt, więc lokalne X/Y nie są od zera pliku. Mierz Origin+local
        // (współrzędne z pliku). Mandeye zapisuje układ sensora; 0,3–70 m zostaje filtrem HDM.
        var keep = new bool[n];
        void Eval(int i)
        {
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            double r2 = xyOnly ? x * x + y * y : x * x + y * y + z * z;
            if (r2 >= min2 && r2 <= max2) keep[i] = true;
        }
        if (n >= 8_000)
            Parallel.For(0, n, ComputeResourceBudget.ParallelOptions(), Eval);
        else
            for (int i = 0; i < n; i++) Eval(i);

        int kept = 0;
        for (int i = 0; i < n; i++) if (keep[i]) kept++;
        // Do not fail-open: a short keep list is still the filtered cloud.

        var filtered = new PointCloudBuffer
        {
            Name = cloud.Name,
            SourcePath = cloud.SourcePath,
            ScannerKind = cloud.ScannerKind
        };
        filtered.SetOrigin(cloud.OriginX, cloud.OriginY, cloud.OriginZ);
        filtered.EnsureCapacity(kept);
        if (cloud.HasClassification) filtered.EnableClassificationChannel();
        if (cloud.HasTime) filtered.EnableTimeChannel();
        for (int i = 0; i < n; i++)
        {
            if (!keep[i]) continue;
            filtered.AddLocalPoint(cloud.X[i], cloud.Y[i], cloud.Z[i], cloud.Intensity[i], cloud.R[i], cloud.G[i], cloud.B[i],
                cloud.HasTime ? cloud.Time![i] : null,
                cloud.HasClassification ? cloud.Classification[i] : null);
        }
        filtered.Trim();
        return filtered;
    }

    private static double NormalizeAngle(double a)
    {
        while (a > Math.PI) a -= 2 * Math.PI;
        while (a < -Math.PI) a += 2 * Math.PI;
        return a;
    }

    private static PointCloudIcp.RigidTransform ClampStepDelta(
        PointCloudIcp.RigidTransform d,
        double maxTransMeters,
        double maxYawRad,
        List<string> log,
        int windowIndex)
    {
        double t = Math.Sqrt(d.Tx * d.Tx + d.Ty * d.Ty + d.Tz * d.Tz);
        double yaw = NormalizeAngle(d.Yaw);
        bool hit = false;
        double scaleT = 1.0;
        if (t > maxTransMeters && t > 1e-9)
        {
            scaleT = maxTransMeters / t;
            hit = true;
        }
        // Gdy skracamy |T|, skróć też yaw — inaczej clamp produkuje wir (scale≠yaw).
        double yawScale = scaleT;
        if (Math.Abs(yaw * yawScale) > maxYawRad && Math.Abs(yaw) > 1e-9)
        {
            yawScale = Math.Min(yawScale, maxYawRad / Math.Abs(yaw));
            hit = true;
        }
        else if (Math.Abs(yaw) > maxYawRad && Math.Abs(yaw) > 1e-9)
        {
            yawScale = maxYawRad / Math.Abs(yaw);
            hit = true;
        }
        if (!hit) return d;
        log.Add(
            $"Clamp kroku @{windowIndex}: |T|={t:F2}→{t * scaleT:F2} m, |yaw|={yaw * 180 / Math.PI:F1}→{yaw * yawScale * 180 / Math.PI:F1}° (spójne scale).");
        return new PointCloudIcp.RigidTransform
        {
            Tx = d.Tx * scaleT,
            Ty = d.Ty * scaleT,
            Tz = d.Tz * scaleT,
            Yaw = yaw * yawScale,
            Pitch = d.Pitch * yawScale,
            Roll = d.Roll * yawScale,
            Rmse = d.Rmse,
            Iterations = d.Iterations
        };
    }

    private static double TrajectoryLength(IReadOnlyList<TrajectoryPose> traj)
    {
        double L = 0;
        for (int i = 1; i < traj.Count; i++)
        {
            double dx = traj[i].X - traj[i - 1].X;
            double dy = traj[i].Y - traj[i - 1].Y;
            double dz = traj[i].Z - traj[i - 1].Z;
            L += Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        return L;
    }

    /// <summary>
    /// Kolejność klatek/IMU po numerze z nazwy (lidar_2 &lt; lidar_10). Publiczne dla smoke.
    /// </summary>
    public static IReadOnlyList<string> OrderContinuousFramePaths(IEnumerable<string> paths) =>
        paths.OrderBy(NumericSuffix, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Indeks z końcówki nazwy (lidar_12.laz → 12). Publiczne dla smoke.</summary>
    public static int ExtractFrameIndex(string path) => ExtractIndex(path);

    private static int ExtractIndex(string path)
    {
        string n = Path.GetFileNameWithoutExtension(path);
        int i = n.Length - 1;
        while (i >= 0 && char.IsDigit(n[i])) i--;
        return int.TryParse(n[(i + 1)..], out int v) ? v : -1;
    }

    private static string NumericSuffix(string path) => ExtractIndex(path).ToString("D8");

    private static bool TryD(string s, out double v) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    private readonly record struct ImuSample(long T, double Ax, double Ay, double Az, double Gx, double Gy, double Gz);
}
