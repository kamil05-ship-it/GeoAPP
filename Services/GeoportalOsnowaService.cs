using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using GeoAPP.Models;

namespace GeoAPP.Services;

public static class GeoportalOsnowaService
{
    public const string PoziomaEndpoint =
        "https://mapy.geoportal.gov.pl/wss/service/PZGIK/PodstawowaOsnowaGeodezyjnaPozioma";
    public const string WysokosciowaEndpoint =
        "https://mapy.geoportal.gov.pl/wss/service/PZGIK/PodstawowaOsnowaGeodezyjnaWysokosciowa";
    public const string SzczegolowaEndpoint =
        "https://integracja.gugik.gov.pl/cgi-bin/KrajowaIntegracjaSzczegolowychOsnowGeodezyjnych";
    public const string OrtoEndpoint =
        "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMS/StandardResolution";

    public const string LayerPozioma = "pozioma";
    public const string LayerWysokosciowa = "wysokosciowa";
    public const string LayerSzczegolowa = "szczegolowa";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP/0.0.16 (Geoportal WMS client)");
        return client;
    }

    public static async Task<byte[]> GetOrtoMapAsync(
        double minX, double minY, double maxX, double maxY, int width, int height,
        CancellationToken cancellationToken = default)
    {
        string url = BuildWmsGetMapUrl(
            OrtoEndpoint,
            "Raster",
            minX, minY, maxX, maxY,
            width, height,
            transparent: false);
        return await Http.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<byte[]> GetOsnowaMapAsync(
        string layerId,
        double minX, double minY, double maxX, double maxY, int width, int height,
        CancellationToken cancellationToken = default)
    {
        var (endpoint, layers) = ResolveWmsLayers(layerId);
        string url = BuildWmsGetMapUrl(
            endpoint,
            layers,
            minX, minY, maxX, maxY,
            width, height,
            transparent: true);
        return await Http.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<IReadOnlyList<OsnowaFeatureInfo>> GetFeatureInfoAsync(
        IEnumerable<string> selectedLayerIds,
        double minX, double minY, double maxX, double maxY,
        int width, int height, int i, int j,
        CancellationToken cancellationToken = default)
    {
        var results = new List<OsnowaFeatureInfo>();
        foreach (string layerId in selectedLayerIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (endpoint, layers) = ResolveWmsLayers(layerId);
            foreach (string layerName in layers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string url = BuildWmsGetFeatureInfoUrl(
                    endpoint, layerName, minX, minY, maxX, maxY, width, height, i, j);
                string payload = await Http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
                foreach (OsnowaFeatureInfo feature in ParseFeatureInfo(payload, layerId, layerName))
                    results.Add(feature);
            }
        }

        return Deduplicate(results);
    }

    public static async Task<IReadOnlyList<SurveyPoint>> FetchPointsInExtentAsync(
        IEnumerable<string> selectedLayerIds,
        double minX, double minY, double maxX, double maxY,
        int maxPerLayer = 500,
        CancellationToken cancellationToken = default)
    {
        var points = new List<SurveyPoint>();
        foreach (string layerId in selectedLayerIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (layerId == LayerSzczegolowa)
                continue; // KISOG is WMS-only; use click GetFeatureInfo for szczegółowa.

            foreach (string typeName in ResolveWfsTypeNames(layerId))
            {
                string url =
                    $"{ResolveEndpoint(layerId)}?SERVICE=WFS&VERSION=2.0.0&REQUEST=GetFeature" +
                    $"&TYPENAMES={Uri.EscapeDataString(typeName)}" +
                    "&SRSNAME=EPSG:2180" +
                    $"&BBOX={Format(minX)},{Format(minY)},{Format(maxX)},{Format(maxY)},EPSG:2180" +
                    $"&COUNT={maxPerLayer}";
                string gml = await Http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
                points.AddRange(ParseWfsPoints(gml, layerId));
            }
        }

        return points
            .GroupBy(point => point.Number, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
    }

    public static async Task<byte[]?> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            return null;
        if (uri.Scheme is not ("http" or "https"))
            return null;

        return await Http.GetByteArrayAsync(uri, cancellationToken).ConfigureAwait(false);
    }

    private static (string Endpoint, string Layers) ResolveWmsLayers(string layerId) =>
        layerId switch
        {
            LayerPozioma => (PoziomaEndpoint, "Fundamentalna_pozioma,Bazowa_pozioma"),
            LayerWysokosciowa => (WysokosciowaEndpoint, "Fundamentalna_wysokosciowa,Bazowa_wysokosciowa"),
            LayerSzczegolowa => (SzczegolowaEndpoint, "osnowa-XY,osnowa-H"),
            _ => throw new ArgumentOutOfRangeException(nameof(layerId), layerId, "Nieznana warstwa osnowy.")
        };

    private static string ResolveEndpoint(string layerId) =>
        layerId switch
        {
            LayerPozioma => PoziomaEndpoint,
            LayerWysokosciowa => WysokosciowaEndpoint,
            LayerSzczegolowa => SzczegolowaEndpoint,
            _ => throw new ArgumentOutOfRangeException(nameof(layerId), layerId, "Nieznana warstwa osnowy.")
        };

    private static IEnumerable<string> ResolveWfsTypeNames(string layerId) =>
        layerId switch
        {
            LayerPozioma => ["ms:Fundamentalna_pozioma", "ms:Bazowa_pozioma"],
            LayerWysokosciowa => ["ms:Fundamentalna_wysokosciowa", "ms:Bazowa_wysokosciowa"],
            _ => []
        };

    private static string BuildWmsGetMapUrl(
        string endpoint,
        string layers,
        double minX, double minY, double maxX, double maxY,
        int width, int height,
        bool transparent)
    {
        var builder = new StringBuilder(endpoint);
        builder.Append("?SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap");
        builder.Append("&LAYERS=").Append(Uri.EscapeDataString(layers));
        builder.Append("&STYLES=");
        builder.Append("&CRS=EPSG:2180");
        builder.Append("&BBOX=")
            .Append(Format(minX)).Append(',').Append(Format(minY)).Append(',')
            .Append(Format(maxX)).Append(',').Append(Format(maxY));
        builder.Append("&WIDTH=").Append(width);
        builder.Append("&HEIGHT=").Append(height);
        builder.Append("&FORMAT=image%2Fpng");
        if (transparent)
            builder.Append("&TRANSPARENT=TRUE");
        return builder.ToString();
    }

    private static string BuildWmsGetFeatureInfoUrl(
        string endpoint,
        string layerName,
        double minX, double minY, double maxX, double maxY,
        int width, int height,
        int i, int j)
    {
        var builder = new StringBuilder(endpoint);
        builder.Append("?SERVICE=WMS&VERSION=1.3.0&REQUEST=GetFeatureInfo");
        builder.Append("&LAYERS=").Append(Uri.EscapeDataString(layerName));
        builder.Append("&QUERY_LAYERS=").Append(Uri.EscapeDataString(layerName));
        builder.Append("&STYLES=");
        builder.Append("&CRS=EPSG:2180");
        builder.Append("&BBOX=")
            .Append(Format(minX)).Append(',').Append(Format(minY)).Append(',')
            .Append(Format(maxX)).Append(',').Append(Format(maxY));
        builder.Append("&WIDTH=").Append(width);
        builder.Append("&HEIGHT=").Append(height);
        builder.Append("&I=").Append(i);
        builder.Append("&J=").Append(j);
        builder.Append("&INFO_FORMAT=").Append(Uri.EscapeDataString("application/vnd.ogc.gml"));
        builder.Append("&FEATURE_COUNT=10");
        return builder.ToString();
    }

    private static IEnumerable<OsnowaFeatureInfo> ParseFeatureInfo(string payload, string layerId, string layerName)
    {
        if (string.IsNullOrWhiteSpace(payload) ||
            payload.Contains("no features", StringComparison.OrdinalIgnoreCase) ||
            payload.Contains("ServiceException", StringComparison.OrdinalIgnoreCase))
            yield break;

        XDocument? document = null;
        try
        {
            document = XDocument.Parse(payload);
        }
        catch (System.Xml.XmlException)
        {
            yield break;
        }

        foreach (XElement feature in document.Descendants()
                     .Where(element => element.Name.LocalName.EndsWith("_feature", StringComparison.OrdinalIgnoreCase) ||
                                       element.Name.LocalName.Contains("PUNKT", StringComparison.OrdinalIgnoreCase) ||
                                       element.Name.LocalName.Contains("featureMember", StringComparison.OrdinalIgnoreCase) ||
                                       element.Name.LocalName.Equals("member", StringComparison.OrdinalIgnoreCase)))
        {
            Dictionary<string, string> attributes = ExtractAttributes(feature);
            if (attributes.Count == 0) continue;

            OsnowaFeatureInfo? parsed = BuildFeature(attributes, layerId, layerName);
            if (parsed is not null)
                yield return parsed;
        }

        // Flat GML/XML with attributes directly under a layer wrapper.
        if (!document.Descendants().Any(element =>
                element.Name.LocalName.EndsWith("_feature", StringComparison.OrdinalIgnoreCase)))
        {
            Dictionary<string, string> flat = ExtractAttributes(document.Root!);
            OsnowaFeatureInfo? parsed = BuildFeature(flat, layerId, layerName);
            if (parsed is not null)
                yield return parsed;
        }
    }

    private static IEnumerable<SurveyPoint> ParseWfsPoints(string gml, string layerId)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(gml);
        }
        catch (System.Xml.XmlException)
        {
            yield break;
        }

        foreach (XElement member in document.Descendants()
                     .Where(element => element.Name.LocalName is "member" or "featureMember"))
        {
            XElement? feature = member.Elements().FirstOrDefault();
            if (feature is null) continue;
            Dictionary<string, string> attributes = ExtractAttributes(feature);
            OsnowaFeatureInfo? info = BuildFeature(attributes, layerId, feature.Name.LocalName);
            if (info?.X is null || info.Y is null || string.IsNullOrWhiteSpace(info.Number))
                continue;

            string h = info.HEvrf2007 ?? info.HKron86 ?? "";
            string heightSystem = !string.IsNullOrWhiteSpace(info.HEvrf2007)
                ? "PL-EVRF2007-NH"
                : !string.IsNullOrWhiteSpace(info.HKron86)
                    ? "PL-KRON86-NH"
                    : info.HeightSystemName;
            string code = string.IsNullOrWhiteSpace(info.ClassName)
                ? LayerCode(layerId)
                : $"{LayerCode(layerId)}/{info.ClassName}";
            yield return new SurveyPoint(info.Number, info.X, info.Y, h, code, "EPSG:2180", heightSystem);
        }
    }

    private static OsnowaFeatureInfo? BuildFeature(
        Dictionary<string, string> attributes,
        string layerId,
        string layerName)
    {
        if (attributes.Count == 0) return null;

        string? number = FindAttribute(attributes,
            "nr_punktu", "nr", "numer", "number", "id_punktu", "nazwa");
        string? x = FindAttribute(attributes,
            "x1992", "x", "x_1992", "wsp_x", "northing");
        string? y = FindAttribute(attributes,
            "y1992", "y", "y_1992", "wsp_y", "easting");
        string? hEvrf = FindAttribute(attributes,
            "h_plevrf2007nh", "h_evrf2007", "h", "wysokosc", "height");
        string? hKron = FindAttribute(attributes,
            "h_plkron86nh", "h_kron86");
        string? klasa = FindAttribute(attributes,
            "klasa_osnowy", "klasa", "class");
        string? stab = FindAttribute(attributes, "typ_stabilizacji", "stabilizacja");
        string? stan = FindAttribute(attributes, "stan_znaku", "stan");
        string? sketch = FindSketchUrl(attributes);

        if (string.IsNullOrWhiteSpace(number) && x is null && y is null)
            return null;

        return new OsnowaFeatureInfo
        {
            Number = number?.Trim() ?? "",
            ClassName = klasa?.Trim() ?? "",
            LayerTitle = LayerTitle(layerId, layerName),
            X = NormalizeNumber(x),
            Y = NormalizeNumber(y),
            HEvrf2007 = NormalizeNumber(hEvrf),
            HKron86 = NormalizeNumber(hKron),
            Stabilization = stab?.Trim(),
            MarkerState = stan?.Trim(),
            SketchUrl = sketch,
            Attributes = attributes
        };
    }

    private static Dictionary<string, string> ExtractAttributes(XElement root)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement element in root.Descendants().Where(child => !child.HasElements))
        {
            string name = element.Name.LocalName;
            if (name is "pos" or "coordinates" or "boundedBy" or "Null" or "null")
                continue;
            string value = element.Value?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(value)) continue;
            attributes[name] = value;
        }

        return attributes;
    }

    private static string? FindAttribute(Dictionary<string, string> attributes, params string[] keys)
    {
        foreach (string key in keys)
        {
            foreach ((string name, string value) in attributes)
            {
                if (name.Equals(key, StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(key, StringComparison.OrdinalIgnoreCase))
                    return value;
            }
        }

        return null;
    }

    private static string? FindSketchUrl(Dictionary<string, string> attributes)
    {
        foreach ((string name, string value) in attributes)
        {
            if (name.Contains("opis", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("szkic", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("topograf", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("zdjec", StringComparison.OrdinalIgnoreCase))
            {
                string? url = ExtractUrl(value);
                if (url is not null) return url;
            }
        }

        foreach (string value in attributes.Values)
        {
            string? url = ExtractUrl(value);
            if (url is not null &&
                (url.Contains("Opis", StringComparison.OrdinalIgnoreCase) ||
                 url.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                 url.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                 url.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
                return url;
        }

        return null;
    }

    private static string? ExtractUrl(string value)
    {
        Match match = Regex.Match(value, @"https?://[^\s""'<>]+", RegexOptions.IgnoreCase);
        return match.Success ? match.Value.TrimEnd(')', ',', ';') : null;
    }

    private static string? NormalizeNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string trimmed = value.Trim().Replace(',', '.');
        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ||
            !double.IsFinite(parsed))
            return null;
        return parsed.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string LayerTitle(string layerId, string layerName) =>
        layerId switch
        {
            LayerPozioma => $"Osnowa pozioma ({layerName})",
            LayerWysokosciowa => $"Osnowa wysokościowa ({layerName})",
            LayerSzczegolowa => $"Osnowa szczegółowa ({layerName})",
            _ => layerName
        };

    private static string LayerCode(string layerId) =>
        layerId switch
        {
            LayerPozioma => "OSP",
            LayerWysokosciowa => "OSH",
            LayerSzczegolowa => "OSS",
            _ => "OSN"
        };

    private static IReadOnlyList<OsnowaFeatureInfo> Deduplicate(List<OsnowaFeatureInfo> features) =>
        features
            .GroupBy(feature =>
                    $"{feature.Number}|{feature.X}|{feature.Y}|{feature.LayerTitle}",
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();

    private static string Format(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);
}
