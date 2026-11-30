using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Services;

namespace GeoAPP.Services.Drawing;

public enum NetworkServiceKind
{
    Wms = 0,
    Wmts = 1,
    Wfs = 2,
    Wcs = 3
}

/// <summary>Wpis katalogu usług sieciowych (Geoportal / GUGiK).</summary>
public sealed class NetworkServiceEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public NetworkServiceKind Kind { get; init; }
    public string Endpoint { get; init; } = "";
    public string DefaultLayersOrTypeNames { get; init; } = "";
    public string Crs { get; init; } = "EPSG:2180";
    public string? Notes { get; init; }
}

/// <summary>
/// Wbudowany katalog usług Geoportal / GUGiK — wzorowany na przeglądarce warstw QGIS,
/// nie port 1:1 katalogu QGIS.
/// </summary>
public static class NetworkServiceCatalog
{
    public static IReadOnlyList<NetworkServiceEntry> BuiltIn { get; } =
    [
        new NetworkServiceEntry
        {
            Id = "orto-wms",
            Name = "Ortofotomapa (WMS)",
            Description = "Ortofotomapa standardowa GUGiK",
            Kind = NetworkServiceKind.Wms,
            Endpoint = "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMS/StandardResolution",
            DefaultLayersOrTypeNames = "Raster",
            Crs = "EPSG:2180"
        },
        new NetworkServiceEntry
        {
            Id = "orto-wmts",
            Name = "Ortofotomapa (WMTS)",
            Description = "Kafelki ortofotomapy (gdy endpoint WMTS dostępny)",
            Kind = NetworkServiceKind.Wmts,
            Endpoint = "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMTS/StandardResolution",
            DefaultLayersOrTypeNames = "ORTOFOTOMAPA",
            Crs = "EPSG:2180",
            Notes = "WMTS — używany jako podkład; klient kafelkowy opcjonalny"
        },
        new NetworkServiceEntry
        {
            Id = "osnowa-poz-wfs",
            Name = "Osnowa pozioma (WFS)",
            Description = "Punkty osnowy poziomej — GetFeature",
            Kind = NetworkServiceKind.Wfs,
            Endpoint = GeoportalOsnowaService.PoziomaEndpoint,
            DefaultLayersOrTypeNames = "ms:Fundamentalna_pozioma,ms:Bazowa_pozioma",
            Crs = "EPSG:2180"
        },
        new NetworkServiceEntry
        {
            Id = "osnowa-wys-wfs",
            Name = "Osnowa wysokościowa (WFS)",
            Description = "Punkty osnowy wysokościowej — GetFeature",
            Kind = NetworkServiceKind.Wfs,
            Endpoint = GeoportalOsnowaService.WysokosciowaEndpoint,
            DefaultLayersOrTypeNames = "ms:Fundamentalna_wysokosciowa,ms:Bazowa_wysokosciowa",
            Crs = "EPSG:2180"
        },
        new NetworkServiceEntry
        {
            Id = "egib-dzialki-wfs",
            Name = "EGiB działki (WFS — konfiguracja)",
            Description = "Fragment działek EGiB po bbox / poligonie projektu (endpoint użytkownika lub integracja)",
            Kind = NetworkServiceKind.Wfs,
            Endpoint = "https://integracja.gugik.gov.pl/cgi-bin/KrajowaIntegracjaEGiB",
            DefaultLayersOrTypeNames = "dzialki",
            Crs = "EPSG:2180",
            Notes = "Endpoint integracyjny — wymaga poprawnego typeName lokalnego WFS; filtr atrybutowy opcjonalny"
        },
        new NetworkServiceEntry
        {
            Id = "nmt-wcs",
            Name = "NMT / raster wysokości (WCS) · P2",
            Description = "Raster wysokości GUGiK → DEM do Analiz (opcjonalnie)",
            Kind = NetworkServiceKind.Wcs,
            Endpoint = "https://mapy.geoportal.gov.pl/wss/service/PZGIK/NMT/WCS",
            DefaultLayersOrTypeNames = "NMT",
            Crs = "EPSG:2180",
            Notes = "P2 — nie wymagane w 0.5.1"
        }
    ];

    public static IEnumerable<NetworkServiceEntry> OfKind(NetworkServiceKind kind) =>
        BuiltIn.Where(e => e.Kind == kind);

    public static NetworkServiceEntry? Find(string id) =>
        BuiltIn.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
}
