using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Klient WMTS GetTile (wzór ewMAPA / Geoportal) — własne URL + cache, nie port QGIS.
/// </summary>
public static class DrawingWmtsService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private static readonly ConcurrentDictionary<string, byte[]> TileCache = new(StringComparer.Ordinal);
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Wykrywa endpoint WMTS po ścieżce URL (Geoportal /WMTS/…).</summary>
    public static bool LooksLikeWmts(string endpoint) =>
        !string.IsNullOrWhiteSpace(endpoint) &&
        endpoint.Contains("WMTS", StringComparison.OrdinalIgnoreCase);

    public static string BuildGetTileUrl(
        string endpoint,
        string layer,
        string tileMatrixSet,
        string tileMatrix,
        int tileRow,
        int tileCol,
        string format = "image/png",
        string style = "default")
    {
        string baseUrl = endpoint.Trim();
        char join = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var b = new StringBuilder(baseUrl);
        b.Append(join);
        b.Append("SERVICE=WMTS&REQUEST=GetTile&VERSION=1.0.0");
        b.Append("&LAYER=").Append(Uri.EscapeDataString(layer));
        b.Append("&STYLE=").Append(Uri.EscapeDataString(style));
        b.Append("&FORMAT=").Append(Uri.EscapeDataString(format));
        b.Append("&TILEMATRIXSET=").Append(Uri.EscapeDataString(tileMatrixSet));
        b.Append("&TILEMATRIX=").Append(Uri.EscapeDataString(tileMatrix));
        b.Append("&TILEROW=").Append(tileRow.ToString(Inv));
        b.Append("&TILECOL=").Append(tileCol.ToString(Inv));
        return b.ToString();
    }

    /// <summary>
    /// Przybliżenie mosaiki GetTile dla zasięgu świata w EPSG:2180 (Geoportal PUWG).
    /// Składa do 4×4 kafelków i zwraca pierwszy udany PNG gdy mosaika nie jest możliwa offline —
    /// pełna mosaika wymaga Skia composite; tu: pobiera jeden reprezentatywny kafelek środka
    /// albo używa WMS-compatible fallback przez wywołującego.
    /// </summary>
    public static async Task<byte[]> GetTilePngAsync(
        string endpoint,
        string layer,
        string tileMatrixSet,
        int zoomLevel,
        int tileRow,
        int tileCol,
        bool useCache,
        CancellationToken cancellationToken = default)
    {
        string url = BuildGetTileUrl(
            endpoint, layer, tileMatrixSet, zoomLevel.ToString(Inv), tileRow, tileCol);
        if (useCache && TileCache.TryGetValue(url, out byte[]? cached))
            return cached;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using HttpResponseMessage response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (useCache)
        {
            if (TileCache.Count > 128)
                TileCache.Clear();
            TileCache[url] = bytes;
        }

        return bytes;
    }

    /// <summary>
    /// Mapuje zasięg świata (EPSG:2180) na indeksy TILEROW/TILECOL dla zadanego zoomu
    /// (przybliżenie Geoportal StandardResolution / EPSG:2180).
    /// </summary>
    public static (int Row, int Col, int Zoom) WorldCenterToTile(
        double minX, double minY, double maxX, double maxY,
        int preferredZoom = 8)
    {
        // Zakres przybliżony PL (EPSG:2180): X 130000–900000, Y 100000–900000
        const double originX = 100000;
        const double originY = 100000;
        const double worldSize = 900000;
        int zoom = Math.Clamp(preferredZoom, 0, 18);
        int n = 1 << Math.Min(zoom, 12);
        double cx = (minX + maxX) * 0.5;
        double cy = (minY + maxY) * 0.5;
        double fx = (cx - originX) / worldSize;
        double fy = (cy - originY) / worldSize;
        int col = Math.Clamp((int)Math.Floor(fx * n), 0, n - 1);
        int row = Math.Clamp((int)Math.Floor((1.0 - fy) * n), 0, n - 1);
        return (row, col, zoom);
    }

    public static void ClearCache() => TileCache.Clear();
}
