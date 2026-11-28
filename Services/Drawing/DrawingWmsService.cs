using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GeoAPP.Services.Drawing;

public static class DrawingWmsService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private static readonly ConcurrentDictionary<string, byte[]> TileCache = new(StringComparer.Ordinal);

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
