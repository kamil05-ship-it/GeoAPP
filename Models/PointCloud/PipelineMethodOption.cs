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
                "Inspiracja SOTA LIO (FAST-LIO / HDMapping), zoptymalizowany pod MLS w GeoAPP."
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
                "*nie jest portem 1:1."
        },
        new PipelineMethodOption
        {
            Key = "lio-fast",
            LioId = LioMethodId.FastLioStyle,
            ShortLabel = "FAST-LIO*",
            DisplayName = "FAST-LIO style",
            Description =
                "Wariant inspirowany FAST-LIO: gęstsza mapa, mniejsze voxele, więcej iteracji point-to-plane. " +
                "*nie jest portem 1:1."
        },
        new PipelineMethodOption
        {
            Key = "lio-cticp",
            LioId = LioMethodId.CtIcpStyle,
            ShortLabel = "CT-ICP*",
            DisplayName = "CT-ICP style",
            Description =
                "Wariant continuous-time: podział okna na pod-skany i interpolacja pozy. Lepszy przy ruchu w trakcie skanu. " +
                "*nie jest portem 1:1."
        },
        new PipelineMethodOption
        {
            Key = "lio-ndt",
            LioId = LioMethodId.NdtLite,
            ShortLabel = "NDT-lite",
            DisplayName = "NDT-lite",
            Description = "Lekki NDT: grubsze voxele / dopasowanie do centroidów (aproksymacja point-to-plane)."
        },
        new PipelineMethodOption
        {
            Key = "lio-gicp",
            LioId = LioMethodId.GicpPointToPlane,
            ShortLabel = "GICP-ish",
            DisplayName = "GICP / point-to-plane",
            Description = "Silniejsze point-to-plane ICP z większą liczbą próbek — wolniejsze, dokładniejsze lokalnie."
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
        }
    ];

    public static PipelineMethodOption DefaultLio => LioMethods[0];
    public static PipelineMethodOption DefaultSlam => SlamMethods[0];

    public static PipelineMethodOption FindLio(LioMethodId id) =>
        LioMethods.FirstOrDefault(m => m.LioId == id) ?? DefaultLio;

    public static PipelineMethodOption FindSlam(SlamMethodId id) =>
        SlamMethods.FirstOrDefault(m => m.SlamId == id) ?? DefaultSlam;
}
