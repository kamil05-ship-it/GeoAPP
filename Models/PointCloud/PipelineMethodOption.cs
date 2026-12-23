using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Models.PointCloud;

public sealed class PipelineMethodOption
{
    public required string Key { get; init; }
    public required string DisplayName { get; init; }
    public required string ShortLabel { get; init; }
    public required string Description { get; init; }
    public bool IsRecommended { get; init; }
    public LioMethodId? LioId { get; init; }
    public SlamMethodId? SlamId { get; init; }
}

public static class PipelineMethodCatalog
{
    public static IReadOnlyList<PipelineMethodOption> LioMethods { get; } =
    [
        new PipelineMethodOption
        {
            Key = "lio-hybrid",
            LioId = LioMethodId.GeoAppHybrid,
            IsRecommended = true,
            ShortLabel = "Hybrid LIO",
            DisplayName = "★ GeoAPP Hybrid LIO (zalecane)",
            Description =
                "Najlepszy domyślny front-end: scan-to-map point-to-plane, adaptive voxel, gęstsza mapa lokalna. " +
                "Inspiracja SOTA LIO (FAST-LIO / HDMapping), zoptymalizowany pod MLS w GeoAPP. " +
                "Składaj: z ★ RAW×MRP ON + session_poses.mrp → remesh (0.8.46); inaczej ta odometria."
        },
        new PipelineMethodOption
        {
            Key = "lio-s2m",
            LioId = LioMethodId.ScanToMapIcp,
            ShortLabel = "Scan→Map",
            DisplayName = "Scan-to-Map ICP",
            Description = "Klasyczna odometria do mapy lokalnej (point-to-plane). Stabilna, umiarkowanie kosztowna."
        },
        new PipelineMethodOption
        {
            Key = "lio-s2s",
            LioId = LioMethodId.ScanToScanIcp,
            ShortLabel = "Scan→Scan",
            DisplayName = "Scan-to-Scan ICP",
            Description = "Szybkie dopasowanie do poprzedniego skanu. Szybsze, ale bardziej podatne na drift."
        },
        new PipelineMethodOption
        {
            Key = "lio-kiss",
            LioId = LioMethodId.KissIcpStyle,
            ShortLabel = "KISS-ICP*",
            DisplayName = "KISS-ICP style",
            Description =
                "Wariant inspirowany KISS-ICP: voxel + point-to-point scan-to-map, mniej parametrów. " +
                "*nie jest portem 1:1. Źródło: MapsHD LO/LIO benchmark."
        },
        new PipelineMethodOption
        {
            Key = "lio-fast",
            LioId = LioMethodId.FastLioStyle,
            ShortLabel = "FAST-LIO*",
            DisplayName = "FAST-LIO style",
            Description =
                "Wariant inspirowany FAST-LIO: gęstsza mapa, mniejsze voxele, więcej iteracji point-to-plane. " +
                "*nie jest portem 1:1. Źródło: MapsHD/HDMapping benchmark."
        },
        new PipelineMethodOption
        {
            Key = "lio-cticp",
            LioId = LioMethodId.CtIcpStyle,
            ShortLabel = "CT-ICP*",
            DisplayName = "CT-ICP style",
            Description =
                "Wariant continuous-time: podział okna na pod-skany i interpolacja pozy. Lepszy przy ruchu w trakcie skanu. " +
                "*nie jest portem 1:1. Źródło: MapsHD benchmark."
        },
        new PipelineMethodOption
        {
            Key = "lio-ndt",
            LioId = LioMethodId.NdtLite,
            ShortLabel = "NDT",
            DisplayName = "NDT → ICP",
            Description = "NDT: średnia i kowariancja w voxelu jako start rejestracji, potem ICP point-to-plane. Dawna etykieta NDT-lite była grubszym voxel ICP."
        },
        new PipelineMethodOption
        {
            Key = "lio-gicp",
            LioId = LioMethodId.GicpPointToPlane,
            ShortLabel = "P2Plane",
            DisplayName = "Point-to-plane ICP",
            Description = "Silniejsze point-to-plane ICP z większą liczbą próbek — wolniejsze, dokładniejsze lokalnie. To nie jest GICP płaszczyzna–płaszczyzna."
        },
        new PipelineMethodOption
        {
            Key = "lio-point",
            LioId = LioMethodId.PointLioStyle,
            ShortLabel = "Point-LIO*",
            DisplayName = "Point-LIO style",
            Description =
                "Gęstsza mapa lokalna + silniejszy prior ruchu (mniej lokalnego dryfu). " +
                "*inspiracja Point-LIO z MapsHD LO/LIO benchmark — nie port 1:1."
        },
        new PipelineMethodOption
        {
            Key = "lio-dlio",
            LioId = LioMethodId.DlioStyle,
            ShortLabel = "DLIO*",
            DisplayName = "DLIO style",
            Description =
                "Szybkie adaptive scan-to-map, umiarkowane iteracje. " +
                "*inspiracja DLIO (MapsHD benchmark) — nie port 1:1."
        },
        new PipelineMethodOption
        {
            Key = "lio-faster-voxel",
            LioId = LioMethodId.FasterLioVoxelMapStyle,
            ShortLabel = "Faster-LIO*",
            DisplayName = "Faster-LIO / VoxelMap style",
            Description =
                "Grubszy voxel mapy i mniej próbek — szybsze składanie continuous. " +
                "*inspiracja Faster-LIO / VoxelMap (MapsHD benchmark)."
        },
        new PipelineMethodOption
        {
            Key = "lio-genz",
            LioId = LioMethodId.GenZIcpStyle,
            ShortLabel = "GenZ-ICP*",
            DisplayName = "GenZ-ICP style",
            Description =
                "Point-to-point + adaptive voxel (mniej plane). " +
                "*inspiracja GenZ-ICP (MapsHD benchmark)."
        },
        new PipelineMethodOption
        {
            Key = "lio-hdm-li0",
            LioId = LioMethodId.HdMappingLi0Style,
            ShortLabel = "HDM LI0*",
            DisplayName = "HDMapping LI0 style",
            Description =
                "IMU-heavy + continuous-time split + point-to-plane — najbliżej HDMapping_LI0 w uproszczeniu GeoAPP. " +
                "Źródło: github.com/MapsHD/HDMapping (LI0 / lidar_odometry_step_1)."
        },
        new PipelineMethodOption
        {
            Key = "lio-leica",
            LioId = LioMethodId.LeicaLikeMls,
            ShortLabel = "Leica-like",
            DisplayName = "Leica-like MLS (survey)",
            Description =
                "Ścieżka inna niż ★ Hybrid: silny blend IMU, krótkie keyframe’y (wysoki overlap), damping ruchu, " +
                "gęste point-to-plane — styl survey MMS / REGISTER. Nie jest oprogramowaniem Leica; metryki jak w paperze TLS HDMapping."
        }
    ];

    public static IReadOnlyList<PipelineMethodOption> SlamMethods { get; } =
    [
        new PipelineMethodOption
        {
            Key = "slam-pg-batch",
            SlamId = SlamMethodId.PoseGraphBatch,
            IsRecommended = true,
            ShortLabel = "Pose-graph+",
            DisplayName = "★ Pose-graph + batch (zalecane)",
            Description =
                "Najlepszy domyślny back-end: pętle po bliskości + końcowe dopracowanie batch ICP. " +
                "Najbliżej workflow HDMapping pose-graph SLAM w uproszczeniu GeoAPP."
        },
        new PipelineMethodOption
        {
            Key = "slam-none",
            SlamId = SlamMethodId.None,
            ShortLabel = "Brak",
            DisplayName = "Bez SLAM (tylko odometria)",
            Description = "Zostawia surową trajektorię LIO/ICP bez zamykania pętli — szybkie, z dryftem."
        },
        new PipelineMethodOption
        {
            Key = "slam-soft",
            SlamId = SlamMethodId.SoftProximityLoops,
            ShortLabel = "Soft loops",
            DisplayName = "Miękkie pętle (proximity)",
            Description = "Delikatne korekty przy powrocie w okolice wcześniejszych poz (jak dotychczasowy MLS loop)."
        },
        new PipelineMethodOption
        {
            Key = "slam-global",
            SlamId = SlamMethodId.GlobalIcpRefine,
            ShortLabel = "Global ICP",
            DisplayName = "Global ICP refine",
            Description = "Po odometrii: ponowne ICP każdej stacji do kotwicy / mapy globalnej."
        },
        new PipelineMethodOption
        {
            Key = "slam-hier",
            SlamId = SlamMethodId.HierarchicalMultiView,
            ShortLabel = "Hierarchiczny",
            DisplayName = "Hierarchiczny multi-view",
            Description = "Najpierw lokalne pętle, potem dopasowanie bloków stacji (multi-view) do wspólnego układu."
        },
        new PipelineMethodOption
        {
            Key = "slam-hdm",
            SlamId = SlamMethodId.SessionHdMappingStyle,
            ShortLabel = "Session HDM*",
            DisplayName = "Session refine (HDMapping-style)",
            Description =
                "Sesyjne dopracowanie: soft loops + global refine + lekki batch. " +
                "*inspiracja HDMapping, nie port 1:1."
        },
        new PipelineMethodOption
        {
            Key = "slam-multi",
            SlamId = SlamMethodId.MultiSessionHdmStyle,
            ShortLabel = "Multi-session*",
            DisplayName = "Multi-session (HDMapping-style)",
            Description =
                "Bloki sesji + soft loops + global refine (bez Laplace). " +
                "*inspiracja apps/multi_session_registration w MapsHD/HDMapping."
        },
        new PipelineMethodOption
        {
            Key = "slam-leica-reg",
            SlamId = SlamMethodId.LeicaRegisterStyle,
            ShortLabel = "Leica REGISTER*",
            DisplayName = "Leica REGISTER-like",
            Description =
                "High-overlap pairwise refine → strict global ICP (twardszy próg RMSE), bez wygładzania Laplace — " +
                "ścieżka survey obok ★ Pose-graph+. Nie jest Cyclone REGISTER."
        },
        new PipelineMethodOption
        {
            Key = "slam-pg-gnss",
            SlamId = SlamMethodId.PoseGraphGnssAware,
            ShortLabel = "PG+GNSS*",
            DisplayName = "Pose-graph + GNSS-aware",
            Description =
                "Pose-graph+ z soft-pull do śladu GPS (NMEA/GPX/CSV z 0.7.17): ENU→Umeyama→LIO. " +
                "Fallback: etykiety gps/gnss/rtk. *inspiracja hd_mapper odo+GNSS (MapsHD/HDMapping)."
        }
    ];

    public static PipelineMethodOption DefaultLio => LioMethods[0];
    public static PipelineMethodOption DefaultSlam => SlamMethods[0];

    public static PipelineMethodOption LeicaLio => FindLio(LioMethodId.LeicaLikeMls);
    public static PipelineMethodOption LeicaSlam => FindSlam(SlamMethodId.LeicaRegisterStyle);

    public static PipelineMethodOption FindLio(LioMethodId id) =>
        LioMethods.FirstOrDefault(m => m.LioId == id) ?? DefaultLio;

    public static PipelineMethodOption FindSlam(SlamMethodId id) =>
        SlamMethods.FirstOrDefault(m => m.SlamId == id) ?? DefaultSlam;
}
