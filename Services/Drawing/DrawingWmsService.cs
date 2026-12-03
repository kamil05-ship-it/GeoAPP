using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace GeoAPP.Services.Drawing;

public sealed class WmsCapabilitiesInfo
{
    public string Title { get; set; } = "";
    public string Version { get; set; } = "1.3.0";
    public string Message { get; set; } = "";
    public string? RawFingerprint { get; set; }
    public List<WmsLayerCaps> Layers { get; } = new();
}

public sealed class WmsLayerCaps
{
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
}

public static class DrawingWmsService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private static readonly ConcurrentDictionary<string, byte[]> TileCache = new(StringComparer.Ordinal);

    public static async Task<WmsCapabilitiesInfo> GetCapabilitiesAsync(
        string endpoint,
        CancellationToken cancellationToken = default)
    {
        string url = AppendQuery(endpoint, "SERVICE=WMS&REQUEST=GetCapabilities");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using HttpResponseMessage response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return new WmsCapabilitiesInfo
            {
                Message = $"WMS GetCapabilities HTTP {(int)response.StatusCode}"
            };
        }
        return ParseCapabilities(body);
    }

    /// <summary>Offline / test: parse WMS capabilities bez sieci.</summary>
    public static WmsCapabilitiesInfo ParseCapabilities(string xml)
    {
        var info = new WmsCapabilitiesInfo
        {
            RawFingerprint = ShortHash(xml)
        };
        if (string.IsNullOrWhiteSpace(xml))
        {
            info.Message = "Pusta odpowiedź WMS GetCapabilities.";
            return info;
        }

        try
        {
            XDocument doc = XDocument.Parse(xml);
            info.Title = doc.Descendants().FirstOrDefault(e => e.Name.LocalName is "Title" or "ServiceTitle")?.Value?.Trim() ?? "";
            info.Version = doc.Root?.Attribute("version")?.Value ?? "1.3.0";
            foreach (XElement layer in doc.Descendants().Where(e => e.Name.LocalName == "Layer"))
            {
                string? name = layer.Elements().FirstOrDefault(e => e.Name.LocalName == "Name")?.Value?.Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (info.Layers.Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
                string title = layer.Elements().FirstOrDefault(e => e.Name.LocalName == "Title")?.Value?.Trim() ?? name;
                info.Layers.Add(new WmsLayerCaps { Name = name, Title = title });
            }
            info.Message = info.Layers.Count == 0
                ? "Brak warstw Named Layer w capabilities WMS."
                : $"OK · {info.Layers.Count} warstw(y) WMS · {info.Title}";
        }
        catch (Exception ex)
        {
            info.Message = "Błąd parsowania WMS capabilities: " + ex.Message;
        }
        return info;
    }

    public static async Task<byte[]> GetMapPngAsync(
        string endpoint,
        string layers,
        string crs,
        double minX, double minY, double maxX, double maxY,
        int width, int height,
        bool useCache,
        CancellationToken cancellationToken = default)
    {
        string url = BuildGetMapUrl(endpoint, layers, crs, minX, minY, maxX, maxY, width, height);
        if (useCache && TileCache.TryGetValue(url, out byte[]? cached))
            return cached;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using HttpResponseMessage response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (useCache)
        {
            if (TileCache.Count > 64)
                TileCache.Clear();
            TileCache[url] = bytes;
        }

        return bytes;
    }

    public static void ClearCache() => TileCache.Clear();

    private static string AppendQuery(string endpoint, string query)
    {
        string baseUrl = endpoint.Trim();
        char join = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return baseUrl + join + query;
    }

    private static string? ShortHash(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(s));
        return Convert.ToHexString(hash.AsSpan(0, 8));
    }

    private static string BuildGetMapUrl(
        string endpoint,
        string layers,
        string crs,
        double minX, double minY, double maxX, double maxY,
        int width, int height)
    {
        string baseUrl = endpoint.Trim();
        char join = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var builder = new StringBuilder(baseUrl);
        builder.Append(join);
        builder.Append("SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap");
        builder.Append("&LAYERS=").Append(Uri.EscapeDataString(layers));
        builder.Append("&STYLES=");
        builder.Append("&CRS=").Append(Uri.EscapeDataString(crs));
        // WMS 1.3.0 axis order for EPSG:2180 is X,Y (northing,easting) = minX,minY,maxX,maxY
        builder.Append("&BBOX=")
            .Append(F(minX)).Append(',').Append(F(minY)).Append(',')
            .Append(F(maxX)).Append(',').Append(F(maxY));
        builder.Append("&WIDTH=").Append(width);
        builder.Append("&HEIGHT=").Append(height);
        builder.Append("&FORMAT=image%2Fpng");
        builder.Append("&TRANSPARENT=TRUE");
        return builder.ToString();
    }

    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
}
