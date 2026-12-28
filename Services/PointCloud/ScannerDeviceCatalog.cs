using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Katalog presetów skanerów 3D (TLS/MLS/ALS/handheld).
/// Celowo osobny od <c>DroneCameraPresetCatalog</c> / payloadów UAS LiDAR.
/// </summary>
public static class ScannerDeviceCatalog
{
    private static readonly Lazy<IReadOnlyList<ScannerDevicePreset>> LazyAll = new(Build);

    public static IReadOnlyList<ScannerDevicePreset> All => LazyAll.Value;

    public static ScannerDevicePreset GenericAuto { get; } = new()
    {
        Id = "auto-generic",
        DisplayName = "Auto / nieznany",
        Vendor = "GeoAPP",
        Kind = ScannerKind.Auto,
        MatchTokens = [],
        RecommendedLio = LioMethodId.GeoAppHybrid,
        RecommendedSlam = SlamMethodId.PoseGraphBatch,
        Notes = "Brak dopasowania urządzenia — ★ Hybrid LIO + Pose-graph."
    };

    public static ScannerDevicePreset? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (GenericAuto.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            return GenericAuto;
        return All.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<ScannerDevicePreset> Build() =>
    [
        // —— Leica Geosystems (TLS / MLS survey) ——
        P("leica-blk360", "Leica BLK360", "Leica", ScannerKind.Tls,
            ["blk360", "blk 360", "leica blk"],
            LioMethodId.SurveyMls, SlamMethodId.SurveyPairwiseStyle,
            "TLS panoramiczny — ścieżka survey ◎ Survey."),
        P("leica-blk2go", "Leica BLK2GO", "Leica", ScannerKind.Mls,
            ["blk2go", "blk 2go", "leica blk2"],
            LioMethodId.SurveyMls, SlamMethodId.SurveyPairwiseStyle,
            "Handheld MLS — IMU-heavy + pairwise-like."),
        P("leica-rtc360", "Leica RTC360", "Leica", ScannerKind.Tls,
            ["rtc360", "rtc 360", "leica rtc"],
            LioMethodId.SurveyMls, SlamMethodId.SurveyPairwiseStyle),
        P("leica-p40", "Leica ScanStation P40/P50", "Leica", ScannerKind.Tls,
            ["scanstation p40", "scanstation p50", "leica p40", "leica p50", "p40", "p50"],
            LioMethodId.SurveyMls, SlamMethodId.SurveyPairwiseStyle),
        P("leica-pegasus", "Leica Pegasus / TRK MLS", "Leica", ScannerKind.Mls,
            ["pegasus", "leica trk", "leica mls", "pegasus two", "pegasus ultimate"],
            LioMethodId.SurveyMls, SlamMethodId.PoseGraphGnssAware,
            "MMS z GNSS — Survey MLS LIO + PG+GNSS."),

        // —— Faro ——
        P("faro-focus", "FARO Focus", "FARO", ScannerKind.Tls,
            ["faro focus", "focus3d", "focus 3d", "faro s150", "faro s350", "faro m70"],
            LioMethodId.GicpPointToPlane, SlamMethodId.GlobalIcpRefine,
            "TLS stacyjny — silne point-to-plane + global refine."),
        P("faro-swift", "FARO Orbis / Swift", "FARO", ScannerKind.Mls,
            ["faro orbis", "faro swift", "orbis"],
            LioMethodId.DenseLocalMapLioStyle, SlamMethodId.PoseGraphBatch),

        // —— RIEGL ——
        P("riegl-vz", "RIEGL VZ-series TLS", "RIEGL", ScannerKind.Tls,
            ["riegl vz", "vz-400", "vz-600", "vz400", "vz600", "riegl tls"],
            LioMethodId.GicpPointToPlane, SlamMethodId.HierarchicalMultiView),
        P("riegl-vms", "RIEGL VMY/VUX MLS", "RIEGL", ScannerKind.Mls,
            ["riegl vmy", "riegl vux", "vux-1", "vmy-2", "riegl mls"],
            LioMethodId.Li0ContinuousStyle, SlamMethodId.PoseGraphGnssAware,
            "MLS RIEGL — LI0* + GNSS-aware."),
        P("riegl-vq", "RIEGL VQ ALS", "RIEGL", ScannerKind.Als,
            ["riegl vq", "vq-780", "vq-1560", "riegl als"],
            LioMethodId.NdtLite, SlamMethodId.GlobalIcpRefine,
            "ALS strip — NDT → ICP + global refine."),

        // —— Trimble ——
        P("trimble-x7", "Trimble X7 / X9 / SX12", "Trimble", ScannerKind.Tls,
            ["trimble x7", "trimble x9", "trimble sx12", "trimble tls", "x7 ", " x9"],
            LioMethodId.GicpPointToPlane, SlamMethodId.SurveyPairwiseStyle),
        P("trimble-mx", "Trimble MX50/MX9 MLS", "Trimble", ScannerKind.Mls,
            ["trimble mx", "mx50", "mx9", "trimble mls"],
            LioMethodId.DenseMapLioStyle, SlamMethodId.PoseGraphGnssAware),

        // —— Zeb / Horizon ——
        P("zeb-horizon", "Zeb / Horizon", "Zeb", ScannerKind.Mls,
            ["geoslam", "zeb horizon", "zeb recon", "zeb go", "faro zeb"],
            LioMethodId.Li0ContinuousStyle, SlamMethodId.SoftProximityLoops,
            "Handheld SLAM — IMU-heavy LI0* + soft loops."),

        // —— NavVis ——
        P("navvis-vlx", "NavVis VLX / M6", "NavVis", ScannerKind.Mls,
            ["navvis", "vlx", "navvis m6", "navvis vlx"],
            LioMethodId.DenseLocalMapLioStyle, SlamMethodId.SessionRefineStyle),

        // —— Stonex / CHC / Alpha ——
        P("stonex-x300", "Stonex X300 / X120GO", "Stonex", ScannerKind.Tls,
            ["stonex x300", "stonex x120", "x120go", "stonex tls"],
            LioMethodId.SurveyMls, SlamMethodId.SurveyPairwiseStyle),
        P("chc-rs10", "CHCNAV RS10 / AlphaUni", "CHCNAV", ScannerKind.Mls,
            ["chcnav", "chc rs10", "alphauni", "alpha uni", "rs10"],
            LioMethodId.DenseMapLioStyle, SlamMethodId.PoseGraphBatch),

        // —— Livox (handheld / ground — nie UAS payload) ——
        // Confirmed Mandeye head is Mid-360. Avia/Horizon stay a detect-only preset
        // until a later profile fills guessed FOV/range/rates.
        P("livox-mid360", "Livox Mid-360 (naziemny)", "Livox", ScannerKind.Mls,
            ["livox mid-360", "livox mid360", "mid-360", "mid360"],
            LioMethodId.CoarseVoxelMapStyle, SlamMethodId.SoftProximityLoops,
            "Solid-state Mid-360: 360° × (−7°…+52°), 200 000 pkt/s, ramka 10 Hz, IMU ICM40609 200 Hz. Payload UAS → moduł Drony.",
            ScannerSensorProfiles.LivoxMid360),
        P("livox-avia", "Livox Avia / Horizon (naziemny)", "Livox", ScannerKind.Mls,
            ["livox avia", "livox horizon", "avia", "horizon livox"],
            LioMethodId.AdaptiveScanToMapStyle, SlamMethodId.PoseGraphBatch),

        // —— Velodyne / Ouster / Hesai (MLS automotive-like) ——
        P("velodyne-vlp", "Velodyne VLP-16 / HDL", "Velodyne", ScannerKind.Mls,
            ["velodyne", "vlp-16", "vlp16", "hdl-32", "hdl32", "hdl-64"],
            LioMethodId.DenseMapLioStyle, SlamMethodId.PoseGraphBatch),
        P("ouster-os", "Ouster OS0 / OS1", "Ouster", ScannerKind.Mls,
            ["ouster", "os0-", "os1-", "os-1", "os-0"],
            LioMethodId.DenseLocalMapLioStyle, SlamMethodId.PoseGraphBatch),
        P("hesai-xt", "Hesai XT32 / Pandar", "Hesai", ScannerKind.Mls,
            ["hesai", "xt32", "pandar64", "pandarqt", "pandar"],
            LioMethodId.DenseMapLioStyle, SlamMethodId.PoseGraphGnssAware),

        // —— sesja FOSS continuousScanning (generic folder pattern) ——
        // Prefer ★ Hybrid+PoseGraph: LI0*+Multi-session na real MLS dawał L≈4 km / 24 klatki i rozjechane klastry.
        P("continuous-scan-session", "sesja FOSS continuousScanning", "FOSS", ScannerKind.Mls,
            ["continuousscanning", "continousscanning", "lidar_", "imu.csv", "poses.reg", "scan_lio"],
            LioMethodId.GeoAppHybrid, SlamMethodId.PoseGraphBatch,
            "Sesja continuousScanning (lidar*.laz + imu) — ★ Hybrid LIO + Pose-graph (LI0* jako probe/alt)."),

        // —— Generic kind fallbacks (low-score tokens) ——
        P("generic-tls", "TLS (ogólny)", "Generic", ScannerKind.Tls,
            ["tls", "terrestrial", "scanstation", "station_"],
            LioMethodId.GicpPointToPlane, SlamMethodId.GlobalIcpRefine),
        P("generic-mls", "MLS (ogólny)", "Generic", ScannerKind.Mls,
            ["mls", "mobile mapping", "mms", "lidar"],
            LioMethodId.GeoAppHybrid, SlamMethodId.PoseGraphBatch),
        P("generic-als", "ALS (ogólny)", "Generic", ScannerKind.Als,
            ["als", "airborne lidar", "strip"],
            LioMethodId.NdtLite, SlamMethodId.GlobalIcpRefine)
    ];

    private static ScannerDevicePreset P(
        string id, string name, string vendor, ScannerKind kind,
        string[] tokens, LioMethodId lio, SlamMethodId slam, string notes = "",
        ScannerSensorProfile? sensor = null) =>
        new()
        {
            Id = id,
            DisplayName = name,
            Vendor = vendor,
            Kind = kind,
            MatchTokens = tokens,
            RecommendedLio = lio,
            RecommendedSlam = slam,
            Notes = notes,
            Sensor = sensor
        };
}
