using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Katalog płatowców DJI Enterprise / Matrice (detekcja z XMP DroneModel).
/// Osobno od kalibracji kamery i od skanerów LiDAR.
/// </summary>
public static class DroneAircraftCatalog
{
    private static readonly Lazy<IReadOnlyList<DroneAircraftHit>> LazyAll = new(Build);

    public static IReadOnlyList<DroneAircraftHit> All => LazyAll.Value;

    public static DroneAircraftHit? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return All.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<DroneAircraftHit> Build() =>
    [
        A("dji-matrice-300-rtk", "DJI Matrice 300 RTK", "Matrice",
            ["matrice 300 rtk", "matrice 300", "m300 rtk", "m300"]),
        A("dji-matrice-350-rtk", "DJI Matrice 350 RTK", "Matrice",
            ["matrice 350 rtk", "matrice 350", "m350 rtk", "m350"]),
        A("dji-matrice-400", "DJI Matrice 400", "Matrice",
            ["matrice 400", "m400"]),
        A("dji-matrice-30", "DJI Matrice 30", "Matrice",
            ["matrice 30", "m30 enterprise"]),
        A("dji-matrice-30t", "DJI Matrice 30T", "Matrice",
            ["matrice 30t", "m30t"]),
        A("dji-matrice-3d", "DJI Matrice 3D", "Matrice",
            ["matrice 3d", "m3d"]),
        A("dji-matrice-3td", "DJI Matrice 3TD", "Matrice",
            ["matrice 3td", "m3td"]),
        A("dji-matrice-4e", "DJI Matrice 4E", "Matrice",
            ["matrice 4e", "m4e", "matrice 4 ent"]),
        A("dji-matrice-4t", "DJI Matrice 4T", "Matrice",
            ["matrice 4t", "m4t", "matrice 4 thermal"]),
        A("dji-mavic-3-enterprise", "DJI Mavic 3 Enterprise", "Mavic Enterprise",
            ["mavic 3 enterprise", "mavic 3e", "m3e"]),
        A("dji-mavic-3-thermal", "DJI Mavic 3 Thermal", "Mavic Enterprise",
            ["mavic 3 thermal", "mavic 3t", "m3t"]),
        A("dji-mavic-3-multispectral", "DJI Mavic 3 Multispectral", "Mavic Enterprise",
            ["mavic 3 multispectral", "mavic 3m", "m3m"]),
        A("dji-mavic-2-enterprise", "DJI Mavic 2 Enterprise", "Mavic Enterprise",
            ["mavic 2 enterprise", "m2e", "mavic2enterprise"]),
        A("dji-mavic-2-enterprise-dual", "DJI Mavic 2 Enterprise Dual", "Mavic Enterprise",
            ["mavic 2 enterprise dual", "m2ed", "enterprise dual"]),
        A("dji-mavic-2-enterprise-advanced", "DJI Mavic 2 Enterprise Advanced", "Mavic Enterprise",
            ["mavic 2 enterprise advanced", "m2ea", "mavic2-enterprise-advanced"]),
    ];

    private static DroneAircraftHit A(string id, string name, string family, string[] tokens) => new()
    {
        Id = id,
        DisplayName = name,
        Family = family,
        Source = "XMP/EXIF",
        MatchTokens = tokens
    };
}
