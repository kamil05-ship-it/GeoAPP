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
                "Inspiracja SOTA LIO (dense LIO / sesja FOSS), zoptymalizowany pod MLS w GeoAPP. " +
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
            LioId = LioMethodId.VoxelIcpStyle,
            ShortLabel = "Voxel ICP*",
            DisplayName = "Voxel ICP style",
            Description =
                "Wariant inspirowany voxel ICP: voxel + point-to-point scan-to-map, mniej parametrów. " +
                "*nie jest portem 1:1. Źródło: benchmark LIO."
        },
        new PipelineMethodOption
        {
            Key = "lio-fast",
            LioId = LioMethodId.DenseMapLioStyle,
            ShortLabel = "Dense LIO*",
            DisplayName = "Dense map LIO style",
            Description =
                "Wariant inspirowany dense LIO: gęstsza mapa, mniejsze voxele, więcej iteracji point-to-plane. " +
                "*nie jest portem 1:1. Źródło: źródło FOSS benchmark."
        },
        new PipelineMethodOption
        {
            Key = "lio-cticp",
            LioId = LioMethodId.ContinuousTimeIcpStyle,
            ShortLabel = "CT ICP*",
            DisplayName = "Continuous-time ICP style",
            Description =
                "Wariant continuous-time: podział okna na pod-skany i interpolacja pozy. Lepszy przy ruchu w trakcie skanu. " +
                "*nie jest portem 1:1. Źródło: benchmark LIO."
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
            LioId = LioMethodId.DenseLocalMapLioStyle,
            ShortLabel = "Dense LIO*",
            DisplayName = "Dense local-map LIO style",
            Description =
                "Gęstsza mapa lokalna + silniejszy prior ruchu (mniej lokalnego dryfu). " +
                "*inspiracja dense local-map LIO z benchmark LIO — nie port 1:1."
        },
        new PipelineMethodOption
        {
            Key = "lio-dlio",
            LioId = LioMethodId.AdaptiveScanToMapStyle,
            ShortLabel = "Adaptive LIO*",
            DisplayName = "Adaptive scan-to-map style",
            Description =
                "Szybkie adaptive scan-to-map, umiarkowane iteracje. " +
                "*adaptive scan-to-map, nie port 1:1."
        },
        new PipelineMethodOption
        {
            Key = "lio-faster-voxel",
            LioId = LioMethodId.CoarseVoxelMapStyle,
            ShortLabel = "Coarse voxel*",
            DisplayName = "Coarse voxel map style",
            Description =
                "Grubszy voxel mapy i mniej próbek — szybsze składanie continuous. " +
                "*inspiracja coarse voxel LIO / voxel map (benchmark LIO)."
        },
        new PipelineMethodOption
        {
            Key = "lio-genz",
            LioId = LioMethodId.AdaptiveP2pIcpStyle,
            ShortLabel = "P2P adaptive*",
            DisplayName = "Point-to-point adaptive style",
            Description =
                "Point-to-point + adaptive voxel (mniej plane). " +
                "*inspiracja adaptive P2P ICP (benchmark LIO)."
        },
        new PipelineMethodOption
        {
            Key = "lio-li0",
            LioId = LioMethodId.Li0ContinuousStyle,
            ShortLabel = "LI0*",
            DisplayName = "LI0 continuous style",
            Description =
                "IMU-heavy + continuous-time split + point-to-plane — najbliżej LI0 w uproszczeniu GeoAPP. " +
                "Źródło: https://github.com/MapsHD/HDMapping (LI0 / lidar_odometry_step_1)."
        },
        new PipelineMethodOption
        {
            Key = "lio-survey",
            LioId = LioMethodId.SurveyMls,
            ShortLabel = "Survey MLS",
            DisplayName = "Survey MLS",
            Description =
                "Ścieżka inna niż ★ Hybrid: silny blend IMU, krótkie keyframe’y (wysoki overlap), damping ruchu, " +
                "gęste point-to-plane — styl survey MMS. Ścieżka survey, nie preset ★."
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
                "Najbliżej workflow pose-graph SLAM w uproszczeniu GeoAPP."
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
            Key = "slam-session",
            SlamId = SlamMethodId.SessionRefineStyle,
            ShortLabel = "Session*",
            DisplayName = "Session refine",
            Description =
                "Sesyjne dopracowanie: soft loops + global refine + lekki batch. " +
                "*inspiracja LIO, nie port 1:1."
        },
        new PipelineMethodOption
        {
            Key = "slam-multi",
            SlamId = SlamMethodId.MultiSessionStyle,
            ShortLabel = "Multi-session*",
            DisplayName = "Multi-session",
            Description =
                "Bloki sesji + soft loops + global refine (bez Laplace). " +
                "*inspiracja multi-session: https://github.com/MapsHD/HDMapping"
        },
        new PipelineMethodOption
        {
            Key = "slam-survey-pair",
            SlamId = SlamMethodId.SurveyPairwiseStyle,
            ShortLabel = "Survey pair*",
            DisplayName = "Survey pairwise refine",
            Description =
                "High-overlap pairwise refine → strict global ICP (twardszy próg RMSE), bez wygładzania Laplace — " +
                "ścieżka survey obok ★ Pose-graph+. Nie jest survey register."
        },
        new PipelineMethodOption
        {
            Key = "slam-pg-gnss",
            SlamId = SlamMethodId.PoseGraphGnssAware,
            ShortLabel = "PG+GNSS*",
            DisplayName = "Pose-graph + GNSS-aware",
            Description =
                "Pose-graph+ z soft-pull do śladu GPS (NMEA/GPX/CSV z 0.7.17): ENU→Umeyama→LIO. " +
                "Fallback: etykiety gps/gnss/rtk. *inspiracja hd_mapper odo+GNSS (źródło FOSS)."
        }
    ];

    public static PipelineMethodOption DefaultLio => LioMethods[0];
    public static PipelineMethodOption DefaultSlam => SlamMethods[0];

    public static PipelineMethodOption SurveyLio => FindLio(LioMethodId.SurveyMls);
    public static PipelineMethodOption SurveySlam => FindSlam(SlamMethodId.SurveyPairwiseStyle);

    public static PipelineMethodOption FindLio(LioMethodId id) =>
        LioMethods.FirstOrDefault(m => m.LioId == id) ?? DefaultLio;

    public static PipelineMethodOption FindSlam(SlamMethodId id) =>
        SlamMethods.FirstOrDefault(m => m.SlamId == id) ?? DefaultSlam;
}
