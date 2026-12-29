using System.Collections.Generic;

namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Fala narzędzi Skanery 3D (chmury MLS/ALS/TLS) — poza pipeline LIO/SLAM/klasyfikacją.
/// Własna C#; wzorce chmura punktów / PDAL / sesja FOSS, nie port 1:1.
/// </summary>
public enum ScanToolId
{
    StatisticalOutlierRemoval = 1,
    RadiusOutlierRemoval = 2,
    VoxelDownsample = 3,
    RandomSubsample = 4,
    CropAabbPercentile = 5,
    CropHeightSlice = 6,
    CropVerticalCylinder = 7,
    TranslateToCentroid = 8,
    RotateYaw90 = 9,
    UniformScale = 10,
    DeduplicateGrid = 11,
    SpikeZMedianFilter = 12,
    EstimateNormalsRgb = 13,
    FitGroundPlaneRansac = 14,
    RemoveGroundByPlane = 15,
    FitVerticalFacadePlane = 16,
    KeepGroundClass = 17,
    ColorByHeightBands = 18,
    LocalDensityReport = 19,
    IntensityStretch = 20,
    ColorByHeightRamp = 21,
    ColorByIntensity = 22,
    ExtentCovarianceReport = 23,
    SectionSlabExtract = 24,
    PoseGraphGlobalLite = 25,
    ImuPriorLioRefineLite = 26,
    /// <summary>Odbicia okienne / glass bounce wewnątrz fasady.</summary>
    WindowReflectionDenoise = 27,
    /// <summary>Punkty za wysoko (HAG lub Z z linii).</summary>
    ClipTooHigh = 28,
    /// <summary>Punkty poniżej gruntu (HAG lub Z z linii).</summary>
    ClipBelowGround = 29,
    /// <summary>Obiekt / NMPT-buffer: wierzchołek gęstego obiektu + bufor → clip powyżej.</summary>
    ObjectNmptBufferDenoise = 30,
}

public sealed record ScanToolEntry(ScanToolId Id, string Name, string Tip);

public static class ScanToolkitCatalog
{
    public static IReadOnlyList<ScanToolEntry> All { get; } =
    [
        new(ScanToolId.StatisticalOutlierRemoval, "SOR outliers", "Statistical outlier removal (μ+kσ)"),
        new(ScanToolId.RadiusOutlierRemoval, "Radius outliers", "Usuń punkty z mało sąsiadów w promieniu"),
        new(ScanToolId.VoxelDownsample, "Voxel downsample", "Próbkowanie wokselowe"),
        new(ScanToolId.RandomSubsample, "Random subsample", "Losowe przerzedzenie do limitu"),
        new(ScanToolId.CropAabbPercentile, "Crop AABB %", "Przytnij do 5–95% percentyli XYZ"),
        new(ScanToolId.CropHeightSlice, "Crop H slice", "Wycinek wysokości (środkowe 60% Z)"),
        new(ScanToolId.CropVerticalCylinder, "Crop cylinder", "Cylinder pionowy wokół centroidu"),
        new(ScanToolId.TranslateToCentroid, "→Centroid", "Przenieś środek masy do lokalnego 0"),
        new(ScanToolId.RotateYaw90, "Yaw +90°", "Obrót wokół Z o 90°"),
        new(ScanToolId.UniformScale, "Scale ×2", "Jednorodne skalowanie ×2 wokół centroidu"),
        new(ScanToolId.DeduplicateGrid, "Dedup grid", "Usuń duplikaty w siatce 1 cm"),
        new(ScanToolId.SpikeZMedianFilter, "Z-spike filter", "Odrzuć skoki Z względem mediany lokalnej"),
        new(ScanToolId.EstimateNormalsRgb, "Normals→RGB", "PCA normals zakodowane w RGB"),
        new(ScanToolId.FitGroundPlaneRansac, "Ground RANSAC", "Płaszczyzna gruntu (RANSAC)"),
        new(ScanToolId.RemoveGroundByPlane, "Cut ground", "Usuń punkty blisko płaszczyzny gruntu"),
        new(ScanToolId.FitVerticalFacadePlane, "Facade plane", "Pionowa fasada (RANSAC)"),
        new(ScanToolId.KeepGroundClass, "Keep ground", "Zostaw klasę Ground (ASPRS 2)"),
        new(ScanToolId.ColorByHeightBands, "H bands color", "Koloruj pasma wysokości + raport"),
        new(ScanToolId.LocalDensityReport, "Density report", "Raport gęstości lokalnej"),
        new(ScanToolId.IntensityStretch, "Intensity stretch", "Rozciągnij histogram intensywności"),
        new(ScanToolId.ColorByHeightRamp, "Height ramp", "Paleta wysokości → RGB"),
        new(ScanToolId.ColorByIntensity, "Intensity RGB", "Intensywność → skala szarości RGB"),
        new(ScanToolId.ExtentCovarianceReport, "Extent/PCA", "AABB + osie PCA kowariancji"),
        new(ScanToolId.SectionSlabExtract, "Section slab", "Cienki przekrój (slab) → chmura"),
        new(ScanToolId.PoseGraphGlobalLite, "Pose-graph lite", "Wygładzenie trajektorii (pose-graph-lite)"),
        new(ScanToolId.ImuPriorLioRefineLite, "IMU LIO lite", "Doprecyzowanie LIO prior IMU (lite)"),
        new(ScanToolId.WindowReflectionDenoise, "Okna / odbicia", "Usuń duchy za fasadą (glass bounce)"),
        new(ScanToolId.ClipTooHigh, "Za wysoko", "Obetnij punkty powyżej HAG / linii Z"),
        new(ScanToolId.ClipBelowGround, "Poniżej gruntu", "Obetnij punkty poniżej HAG / linii Z"),
        new(ScanToolId.ObjectNmptBufferDenoise, "Obiekt NMPT-buffer", "Siatka gęstych obiektów + bufor → usuń powyżej"),
    ];

    public static int Count => All.Count;
}
