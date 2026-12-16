using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Models.PointCloud;

/// <summary>Tryb kolorowania chmury w viewportcie (spektrometry / atrybuty).</summary>
public enum PointCloudColorMode
{
    Height = 0,
    Intensity = 1,
    Rgb = 2,
    Uniform = 3,
    Classification = 4,
    Station = 5,
    Epoch = 6,
    GpsTime = 7,
    ReturnNumber = 8,
    ScanAngle = 9,
    Density = 10
}

public sealed class PointCloudColorModeOption
{
    public required PointCloudColorMode Mode { get; init; }
    public required string DisplayName { get; init; }
    public required string Description { get; init; }
}

/// <summary>Polskie etykiety trybów koloru dla Skanery / Modelowanie 3D.</summary>
public static class PointCloudColorModeCatalog
{
    public static IReadOnlyList<PointCloudColorModeOption> Modes { get; } =
    [
        new()
        {
            Mode = PointCloudColorMode.Height,
            DisplayName = "Elewacja (Z)",
            Description = "Rampy wysokości względem zakresu Z chmury."
        },
        new()
        {
            Mode = PointCloudColorMode.Intensity,
            DisplayName = "Intensywność",
            Description = "Odcienie szarości → białego po kanale intensywności LAS/LAZ."
        },
        new()
        {
            Mode = PointCloudColorMode.Rgb,
            DisplayName = "RGB (true color)",
            Description = "Kolor z kanału RGB (import lub koloryzacja ze zdjęć/360/wideo)."
        },
        new()
        {
            Mode = PointCloudColorMode.Classification,
            DisplayName = "Klasyfikacja",
            Description = "Paleta ASPRS (grunt, budynek, roślinność…)."
        },
        new()
        {
            Mode = PointCloudColorMode.Station,
            DisplayName = "Stanowisko",
            Description = "Kolor po ID stanowiska / point source (TLS/MLS)."
        },
        new()
        {
            Mode = PointCloudColorMode.Epoch,
            DisplayName = "Epoka",
            Description = "Kolor po numerze epoki (monitoring / multi-epoch)."
        },
        new()
        {
            Mode = PointCloudColorMode.GpsTime,
            DisplayName = "Czas GPS",
            Description = "Rampy po czasie GPS / trajektorii."
        },
        new()
        {
            Mode = PointCloudColorMode.ReturnNumber,
            DisplayName = "Numer powrotu",
            Description = "Kolor dyskretny po numerze powrotu lasera."
        },
        new()
        {
            Mode = PointCloudColorMode.ScanAngle,
            DisplayName = "Kąt skanowania",
            Description = "Rampy po |kącie skanowania| (°)."
        },
        new()
        {
            Mode = PointCloudColorMode.Density,
            DisplayName = "Gęstość lokalna",
            Description = "Szacunek gęstości w sąsiedztwie (hash przestrzenny)."
        },
        new()
        {
            Mode = PointCloudColorMode.Uniform,
            DisplayName = "Jednolity",
            Description = "Stały kolor podglądu (cyjan)."
        }
    ];

    public static PointCloudColorModeOption Default => Modes[0];

    public static PointCloudColorModeOption Find(PointCloudColorMode mode) =>
        Modes.FirstOrDefault(m => m.Mode == mode) ?? Default;
}
