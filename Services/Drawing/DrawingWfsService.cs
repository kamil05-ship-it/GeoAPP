using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

public sealed class WfsCapabilitiesInfo
{
    public string Title { get; set; } = "";
    public string Version { get; set; } = "2.0.0";
    public List<string> TypeNames { get; set; } = new();
    public string RawFingerprint { get; set; } = "";
    public string Message { get; set; } = "";
}

public sealed class WfsFetchResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public List<DrawingEntity> Entities { get; init; } = new();
    public List<DrawingParcel> Parcels { get; init; } = new();
    public int FeatureCount { get; init; }
    public bool FromCache { get; init; }
    public string? GmlPayload { get; init; }
}

/// <summary>
/// Klient WFS lite (GetCapabilities / GetFeature) → obiekty Rysowania.
/// Inspiracja QGIS WFS — własna implementacja, nie port.
/// </summary>
public static class DrawingWfsService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, string Body)> Cache = new(StringComparer.Ordinal);
    private static TimeSpan CacheTtl = TimeSpan.FromMinutes(15);
    private static int MaxFeaturesDefault = 500;

    public static string? ApiKey { get; set; }
    public static TimeSpan Timeout
    {
        get => Http.Timeout;
        set => Http.Timeout = value;
    }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP/0.5.1 (WFS client)");
        return c;
    }

    public static void ClearCache() => Cache.Clear();

    public static void Configure(int? maxFeatures = null, TimeSpan? cacheTtl = null, string? apiKey = null)
    {
        if (maxFeatures is > 0) MaxFeaturesDefault = maxFeatures.Value;
        if (cacheTtl is { } ttl) CacheTtl = ttl;
        if (apiKey is not null) ApiKey = apiKey;
    }

    public static async Task<WfsCapabilitiesInfo> GetCapabilitiesAsync(
        string endpoint,
        CancellationToken ct = default)
    {
        string url = AppendQuery(endpoint, "SERVICE=WFS&REQUEST=GetCapabilities");
        url = AppendApiKey(url);
        string body = await GetStringCachedAsync(url, ct).ConfigureAwait(false);
        return ParseCapabilities(body);
    }

    /// <summary>Offline / test: parse capabilities XML bez sieci.</summary>
    public static WfsCapabilitiesInfo ParseCapabilities(string xml)
    {
        var info = new WfsCapabilitiesInfo
        {
            RawFingerprint = ShortHash(xml)
        };
        if (string.IsNullOrWhiteSpace(xml))
        {
            info.Message = "Pusta odpowiedź GetCapabilities.";
            return info;
        }

        try
        {
            XDocument doc = XDocument.Parse(xml);
            info.Title = doc.Descendants().FirstOrDefault(e => e.Name.LocalName is "Title" or "ServiceTitle")?.Value?.Trim() ?? "";
            info.Version = doc.Root?.Attribute("version")?.Value
                           ?? doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "ServiceTypeVersion")?.Value
                           ?? "2.0.0";
            foreach (XElement ft in doc.Descendants().Where(e => e.Name.LocalName is "FeatureType" or "Layer"))
            {
                string? name = ft.Elements().FirstOrDefault(e => e.Name.LocalName == "Name")?.Value?.Trim();
                if (!string.IsNullOrWhiteSpace(name) && !info.TypeNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                    info.TypeNames.Add(name);
            }
            info.Message = info.TypeNames.Count == 0
                ? "Brak FeatureType w capabilities (albo nietypowy schemat)."
                : $"OK · {info.TypeNames.Count} typ(ów) · {info.Title}";
        }
        catch (Exception ex)
        {
            info.Message = "Błąd parsowania capabilities: " + ex.Message;
        }
        return info;
    }

    public static async Task<WfsFetchResult> GetFeatureAsync(
        string endpoint,
        string typeNames,
        string crs,
        double minX, double minY, double maxX, double maxY,
        string? attributeFilter = null,
        int? maxFeatures = null,
        bool useCache = true,
        CancellationToken ct = default)
    {
        try
        {
            string url = BuildGetFeatureUrl(endpoint, typeNames, crs, minX, minY, maxX, maxY, attributeFilter, maxFeatures ?? MaxFeaturesDefault);
            url = AppendApiKey(url);
            bool fromCache = false;
            string gml;
            if (useCache && Cache.TryGetValue(url, out var cached) && DateTimeOffset.UtcNow - cached.At < CacheTtl)
            {
                gml = cached.Body;
                fromCache = true;
            }
            else
            {
                gml = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
                if (useCache)
                {
                    if (Cache.Count > 48) Cache.Clear();
                    Cache[url] = (DateTimeOffset.UtcNow, gml);
                }
            }

            if (gml.Contains("ExceptionReport", StringComparison.OrdinalIgnoreCase) ||
                gml.Contains("ServiceException", StringComparison.OrdinalIgnoreCase))
            {
                return new WfsFetchResult
                {
                    Success = false,
                    Message = "Serwer WFS zwrócił wyjątek: " + Truncate(StripTags(gml), 240),
                    GmlPayload = gml
                };
            }

            var (entities, parcels) = ParseGmlToDrawing(gml);
            return new WfsFetchResult
            {
                Success = true,
                Message = fromCache
                    ? $"Z cache: {entities.Count + parcels.Count} obiektów ({typeNames})."
                    : $"Pobrano {entities.Count + parcels.Count} obiektów ({typeNames}).",
                Entities = entities,
                Parcels = parcels,
                FeatureCount = entities.Count + parcels.Count,
                FromCache = fromCache,
                GmlPayload = gml
            };
        }
        catch (TaskCanceledException)
        {
            return new WfsFetchResult { Success = false, Message = "Timeout połączenia WFS." };
        }
        catch (HttpRequestException ex)
        {
            return new WfsFetchResult { Success = false, Message = "Błąd sieci WFS: " + ex.Message };
        }
        catch (Exception ex)
        {
            return new WfsFetchResult { Success = false, Message = "Błąd WFS: " + ex.Message };
        }
    }

    /// <summary>Offline parse GML GetFeature → rysunek.</summary>
    public static (List<DrawingEntity> Entities, List<DrawingParcel> Parcels) ParseGmlToDrawing(string gml)
    {
        var entities = new List<DrawingEntity>();
        var parcels = new List<DrawingParcel>();
        if (string.IsNullOrWhiteSpace(gml)) return (entities, parcels);

        XDocument doc;
        try { doc = XDocument.Parse(gml); }
        catch { return (entities, parcels); }

        foreach (XElement feature in doc.Descendants().Where(IsFeatureLike))
        {
            string id = feature.Attributes().FirstOrDefault(a => a.Name.LocalName is "id" or "fid")?.Value
                        ?? Guid.NewGuid().ToString("N")[..8];
            string? number = feature.Descendants().FirstOrDefault(e =>
                e.Name.LocalName is "idDzialki" or "numer" or "NR" or "name" or "Name" or "numerPunktu")?.Value?.Trim();

            var coords = ExtractCoordinates(feature);
            if (coords.Count == 0) continue;

            if (coords.Count == 1)
            {
                entities.Add(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Point,
                    Vertices = [new MapVertex(coords[0].X, coords[0].Y)],
                    Text = number ?? id,
                    ObjectCode = "WFS",
                    Attributes = { ["wfs_id"] = id, ["source"] = "wfs" }
                });
            }
            else if (coords.Count == 2)
            {
                entities.Add(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Line,
                    Vertices = coords.Select(c => new MapVertex(c.X, c.Y)).ToList(),
                    ObjectCode = "WFS",
                    Attributes = { ["wfs_id"] = id, ["source"] = "wfs" }
                });
            }
            else
            {
                bool closed = Dist(coords[0], coords[^1]) < 1e-6;
                var ring = closed ? coords.Take(coords.Count - 1).ToList() : coords;
                if (ring.Count >= 3 && (closed || LooksLikePolygon(feature)))
                {
                    var parcel = new DrawingParcel
                    {
                        Number = number ?? id,
                        Vertices = ring.Select(c => new MapVertex(c.X, c.Y)).ToList()
                    };
                    var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["wfs_id"] = id,
                        ["source"] = "wfs"
                    };
                    foreach (XElement child in feature.Elements())
                    {
                        if (!child.HasElements && !string.IsNullOrWhiteSpace(child.Value))
                            attrs[child.Name.LocalName] = child.Value.Trim();
                    }
                    string? kw = feature.Descendants().FirstOrDefault(e =>
                        e.Name.LocalName is "numerKW" or "nrKW" or "KW" or "idKW"
                            or "numerKsiegiWieczystej")?.Value?.Trim();
                    if (!string.IsNullOrWhiteSpace(kw))
                        attrs["numerKW"] = kw;
                    ParcelEkwHelpers.ApplyEwidencjaAttrs(parcel, attrs);
                    parcels.Add(parcel);
                }
                else
                {
                    entities.Add(new DrawingEntity
                    {
                        Kind = DrawingEntityKind.Polyline,
                        Vertices = coords.Select(c => new MapVertex(c.X, c.Y)).ToList(),
                        ObjectCode = "WFS",
                        Attributes = { ["wfs_id"] = id, ["source"] = "wfs" }
                    });
                }
            }
        }

        return (entities, parcels);
    }

    public static void ExportFetchedGml(string path, string gml) =>
        File.WriteAllText(path, gml ?? "", new UTF8Encoding(true));

    public static string BuildGetFeatureUrl(
        string endpoint,
        string typeNames,
        string crs,
        double minX, double minY, double maxX, double maxY,
        string? attributeFilter,
        int count)
    {
        var sb = new StringBuilder();
        string baseUrl = endpoint.Trim();
        char join = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        sb.Append(baseUrl).Append(join);
        sb.Append("SERVICE=WFS&VERSION=2.0.0&REQUEST=GetFeature");
        sb.Append("&TYPENAMES=").Append(Uri.EscapeDataString(typeNames));
        sb.Append("&SRSNAME=").Append(Uri.EscapeDataString(string.IsNullOrWhiteSpace(crs) ? "EPSG:2180" : crs));
        sb.Append("&BBOX=")
            .Append(F(minX)).Append(',').Append(F(minY)).Append(',')
            .Append(F(maxX)).Append(',').Append(F(maxY)).Append(',')
            .Append(Uri.EscapeDataString(string.IsNullOrWhiteSpace(crs) ? "EPSG:2180" : crs));
        sb.Append("&COUNT=").Append(Math.Clamp(count, 1, 5000));
        if (!string.IsNullOrWhiteSpace(attributeFilter))
            sb.Append("&FILTER=").Append(Uri.EscapeDataString(attributeFilter));
        return sb.ToString();
    }

    private static async Task<string> GetStringCachedAsync(string url, CancellationToken ct)
    {
        if (Cache.TryGetValue(url, out var cached) && DateTimeOffset.UtcNow - cached.At < CacheTtl)
            return cached.Body;
        string body = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
        if (Cache.Count > 48) Cache.Clear();
        Cache[url] = (DateTimeOffset.UtcNow, body);
        return body;
    }

    private static string AppendQuery(string endpoint, string query)
    {
        string baseUrl = endpoint.Trim();
        char join = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return baseUrl + join + query;
    }

    private static string AppendApiKey(string url)
    {
        if (string.IsNullOrWhiteSpace(ApiKey)) return url;
        char join = url.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return url + join + "apiKey=" + Uri.EscapeDataString(ApiKey);
    }

    private static bool IsFeatureLike(XElement e)
    {
        if (e.Name.LocalName is "FeatureCollection" or "boundedBy" or "Envelope" or "Box" or "member" or "featureMember")
            return false;
        if (e.Parent?.Name.LocalName is "member" or "featureMember")
            return true;
        // GML3: wfs:member/* 
        return e.Descendants().Any(c => c.Name.LocalName is "posList" or "pos" or "coordinates")
               && e.Parent is not null
               && e.Parent.Name.LocalName is not ("posList" or "pos" or "coordinates" or "Point" or "LineString" or "Polygon" or "LinearRing" or "exterior" or "interior");
    }

    private static bool LooksLikePolygon(XElement feature) =>
        feature.Descendants().Any(e => e.Name.LocalName is "Polygon" or "Surface" or "MultiSurface" or "exterior");

    private static List<(double X, double Y)> ExtractCoordinates(XElement feature)
    {
        var list = new List<(double X, double Y)>();
        foreach (XElement el in feature.Descendants().Where(e => e.Name.LocalName is "posList" or "pos" or "coordinates"))
        {
            string raw = (el.Value ?? "").Replace(',', ' ');
            string[] parts = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            // GML often: X Y X Y … (northing easting in EPSG:2180) — keep as-is for map X/Y
            for (int i = 0; i + 1 < parts.Length; i += 2)
            {
                if (double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
                    double.TryParse(parts[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                    list.Add((x, y));
            }
            if (el.Name.LocalName == "pos" && list.Count > 0)
                break; // single point
        }
        return list;
    }

    private static double Dist((double X, double Y) a, (double X, double Y) b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string ShortHash(string s)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(s ?? ""));
        return Convert.ToHexString(hash)[..12].ToLowerInvariant();
    }

    private static string StripTags(string s)
    {
        var sb = new StringBuilder();
        bool skip = false;
        foreach (char c in s)
        {
            if (c == '<') { skip = true; continue; }
            if (c == '>') { skip = false; continue; }
            if (!skip) sb.Append(c);
        }
        return sb.ToString();
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}
