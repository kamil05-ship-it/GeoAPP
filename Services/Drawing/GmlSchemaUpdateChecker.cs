using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GeoAPP.Services.Drawing;

public sealed class GmlSchemaCheckResult
{
    public bool Checked { get; init; }
    public bool UpdateAvailable { get; init; }
    public bool OfflineOrFailed { get; init; }
    public string Message { get; init; } = "";
    public string? RemoteFingerprint { get; init; }
    public string? LocalFingerprint { get; init; }
    public DateTimeOffset? CheckedAt { get; init; }
}

/// <summary>
/// Przy otwarciu Rysowania sprawdza, czy schematy aplikacyjne GUGiK (strona BIP) się zmieniły.
/// Porównuje fingerprint (ETag / Last-Modified / hash treści) z lokalnym cache.
/// </summary>
public static class GmlSchemaUpdateChecker
{
    public const string SchemaPageUrl = "https://www.gov.pl/web/gugik/schematy-aplikacyjne";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(12)
    };

    static GmlSchemaUpdateChecker()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP/0.1 GmlSchemaCheck");
    }

    public static string CachePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoAPP",
            "gml-schema-cache.json");

    public static async Task<GmlSchemaCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, SchemaPageUrl);
            using HttpResponseMessage response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            string etag = response.Headers.ETag?.Tag ?? "";
            string lastMod = response.Content.Headers.LastModified?.UtcDateTime.ToString("O") ?? "";
            string hash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
            string fingerprint = $"{etag}|{lastMod}|{hash[..16]}";

            SchemaCache? local = ReadCache();
            bool updated = local is null ||
                           !string.Equals(local.Fingerprint, fingerprint, StringComparison.Ordinal);

            WriteCache(new SchemaCache
            {
                Fingerprint = fingerprint,
                CheckedAtUtc = DateTimeOffset.UtcNow,
                PageUrl = SchemaPageUrl,
                Notes = updated && local is not null
                    ? "Wykryto zmianę względem poprzedniego sprawdzenia."
                    : "Zapisano fingerprint schematów GUGiK."
            });

            if (local is null)
            {
                return new GmlSchemaCheckResult
                {
                    Checked = true,
                    UpdateAvailable = false,
                    Message = "Schematy GUGiK: zapisano lokalny fingerprint (pierwsze sprawdzenie).",
                    RemoteFingerprint = fingerprint,
                    CheckedAt = DateTimeOffset.UtcNow
                };
            }

            if (updated)
            {
                return new GmlSchemaCheckResult
                {
                    Checked = true,
                    UpdateAvailable = true,
                    Message =
                        "Uwaga: schematy/aplikacyjna baza GML na stronie GUGiK wygląda na zaktualizowaną. " +
                        "Sprawdź https://www.gov.pl/web/gugik/schematy-aplikacyjne",
                    RemoteFingerprint = fingerprint,
                    LocalFingerprint = local.Fingerprint,
                    CheckedAt = DateTimeOffset.UtcNow
                };
            }

            return new GmlSchemaCheckResult
            {
                Checked = true,
                UpdateAvailable = false,
                Message = "Schematy GUGiK: bez zmian względem ostatniego sprawdzenia.",
                RemoteFingerprint = fingerprint,
                LocalFingerprint = local.Fingerprint,
                CheckedAt = DateTimeOffset.UtcNow
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            SchemaCache? local = ReadCache();
            return new GmlSchemaCheckResult
            {
                Checked = false,
                OfflineOrFailed = true,
                Message = local is null
                    ? $"Schematy GUGiK: brak połączenia ({ex.Message})."
                    : $"Schematy GUGiK: offline — użyto cache z {local.CheckedAtUtc:yyyy-MM-dd}.",
                LocalFingerprint = local?.Fingerprint,
                CheckedAt = DateTimeOffset.UtcNow
            };
        }
    }

    private static SchemaCache? ReadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return null;
            string json = File.ReadAllText(CachePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<SchemaCache>(json);
        }
        catch
        {
            return null;
        }
    }

    private static void WriteCache(SchemaCache cache)
    {
        try
        {
            string? dir = Path.GetDirectoryName(CachePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(CachePath, JsonSerializer.Serialize(cache, new JsonSerializerOptions
            {
                WriteIndented = true
            }), Encoding.UTF8);
        }
        catch
        {
            // cache best-effort
        }
    }

    /// <summary>Kontrola dostępności endpointów z katalogu usług (HEAD/GET krótki).</summary>
    public static async Task<string> CheckCatalogEndpointsAsync(CancellationToken cancellationToken = default)
    {
        int ok = 0, fail = 0;
        var notes = new List<string>();
        foreach (NetworkServiceEntry entry in NetworkServiceCatalog.BuiltIn.Where(e => e.Kind != NetworkServiceKind.Wcs))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, entry.Endpoint);
                using HttpResponseMessage resp = await Http.SendAsync(req, cancellationToken).ConfigureAwait(false);
                if ((int)resp.StatusCode >= 200 && (int)resp.StatusCode < 500)
                {
                    ok++;
                }
                else
                {
                    fail++;
                    notes.Add($"{entry.Id}:{resp.StatusCode}");
                }
            }
            catch
            {
                // HEAD często blokowany — spróbuj GET capabilities lite
                try
                {
                    string probe = entry.Kind == NetworkServiceKind.Wfs
                        ? entry.Endpoint + (entry.Endpoint.Contains('?') ? '&' : '?') + "SERVICE=WFS&REQUEST=GetCapabilities"
                        : entry.Endpoint;
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    cts.CancelAfter(TimeSpan.FromSeconds(8));
                    using HttpResponseMessage resp = await Http.GetAsync(probe, cts.Token).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode) ok++;
                    else { fail++; notes.Add($"{entry.Id}:{resp.StatusCode}"); }
                }
                catch (Exception ex)
                {
                    fail++;
                    notes.Add($"{entry.Id}: {ex.GetType().Name}");
                }
            }
        }

        return fail == 0
            ? $"Endpointy katalogu: OK ({ok})."
            : $"Endpointy katalogu: OK={ok}, problemy={fail}" +
              (notes.Count > 0 ? " (" + string.Join("; ", notes.Take(4)) + ")" : "") + ".";
    }

    private sealed class SchemaCache
    {
        public string Fingerprint { get; set; } = "";
        public DateTimeOffset CheckedAtUtc { get; set; }
        public string PageUrl { get; set; } = "";
        public string? Notes { get; set; }
    }
}
