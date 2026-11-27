using System.Collections.Generic;
using GeoAPP.Models;

namespace GeoAPP.Services;

public static class CoordinateReferenceCatalog
{
    public static IReadOnlyList<CoordinateSystemOption> CoordinateSystems { get; } =
    [
        new("EPSG:2180", "PL-1992", 2180),
        new("EPSG:2176", "PL-2000 strefa 5", 2176),
        new("EPSG:2177", "PL-2000 strefa 6", 2177),
        new("EPSG:2178", "PL-2000 strefa 7", 2178),
        new("EPSG:2179", "PL-2000 strefa 8", 2179),
        new("EPSG:4326", "WGS 84", 4326),
        new("EPSG:3857", "Web Mercator", 3857)
    ];

    public static IReadOnlyList<HeightSystemOption> HeightSystems { get; } =
    [
        new("PL-EVRF2007-NH", "PL-EVRF2007-NH"),
        new("PL-KRON86-NH", "PL-KRON86-NH"),
        new("ellipsoidal", "Wysokość elipsoidalna"),
        new("unknown", "Nieokreślony")
    ];

    public static CoordinateSystemOption DefaultCrs => CoordinateSystems[0];

    public static HeightSystemOption DefaultHeightSystem => HeightSystems[0];

    public static CoordinateSystemOption FindCrs(string? codeOrName) =>
        FindCrsOrDefault(codeOrName, DefaultCrs);

    public static CoordinateSystemOption FindCrsOrDefault(string? codeOrName, CoordinateSystemOption fallback)
    {
        if (string.IsNullOrWhiteSpace(codeOrName)) return fallback;
        foreach (CoordinateSystemOption option in CoordinateSystems)
        {
            if (option.Code.Equals(codeOrName, System.StringComparison.OrdinalIgnoreCase) ||
                option.DisplayName.Equals(codeOrName, System.StringComparison.OrdinalIgnoreCase) ||
                option.Name.Equals(codeOrName, System.StringComparison.OrdinalIgnoreCase) ||
                option.Epsg.ToString().Equals(codeOrName, System.StringComparison.OrdinalIgnoreCase) ||
                $"EPSG:{option.Epsg}".Equals(codeOrName, System.StringComparison.OrdinalIgnoreCase))
            {
                return option;
            }
        }

        return fallback;
    }

    public static HeightSystemOption FindHeightSystem(string? codeOrName) =>
        FindHeightSystemOrDefault(codeOrName, DefaultHeightSystem);

    public static HeightSystemOption FindHeightSystemOrDefault(string? codeOrName, HeightSystemOption fallback)
    {
        if (string.IsNullOrWhiteSpace(codeOrName)) return fallback;
        foreach (HeightSystemOption option in HeightSystems)
        {
            if (option.Code.Equals(codeOrName, System.StringComparison.OrdinalIgnoreCase) ||
                option.Name.Equals(codeOrName, System.StringComparison.OrdinalIgnoreCase) ||
                option.DisplayName.Equals(codeOrName, System.StringComparison.OrdinalIgnoreCase))
            {
                return option;
            }
        }

        return fallback;
    }
}
