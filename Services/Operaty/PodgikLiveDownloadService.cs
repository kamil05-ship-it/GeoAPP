using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Live pobieranie materiałów ośrodka: GET WWW ośrodka, ekstrakcja linków,
/// pobranie bezpłatnych dokumentów gdy URL absolutny; zapis HTML + manifest.
/// Nie omija paywalli / e-usług wymagających logowania.
/// </summary>
public static class PodgikLiveDownloadService
{
    private static readonly HttpClient Http = CreateClient();

    public sealed class Result
    {
        public bool Success { get; set; }
        public string Summary { get; set; } = "";
        public string OutputDirectory { get; set; } = "";
        public List<string> Files { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        public int LinksFound { get; set; }
        public int Downloaded { get; set; }
    }

    public static async Task<Result> DownloadOfficeMaterialsAsync(
        PodgikOffice office,
        string outputDirectory,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var files = new List<string>();
        var warnings = new List<string>();
        int linksFound = 0;
        int downloaded = 0;

        string manifestPath = Path.Combine(outputDirectory, "podgik_live_manifest.txt");
        var manifest = new StringBuilder();
        manifest.AppendLine($"PODGiK live download — {office.Name}");
        manifest.AppendLine($"Id: {office.Id}");
        manifest.AppendLine($"WWW: {office.WebsiteHint}");
        manifest.AppendLine($"UTC: {DateTime.UtcNow:o}");
        manifest.AppendLine();

        if (string.IsNullOrWhiteSpace(office.WebsiteHint))
        {
            warnings.Add("Brak WebsiteHint — tylko lokalna lista dokumentów.");
            string listPath = Path.Combine(outputDirectory, "dokumenty_katalog.txt");
            File.WriteAllText(listPath, PodgikOfficeCatalog.FormatDocumentList(office), Encoding.UTF8);
            files.Add(listPath);
            manifest.AppendLine("Brak URL — zapisano katalog lokalny.");
            File.WriteAllText(manifestPath, manifest.ToString(), Encoding.UTF8);
            files.Add(manifestPath);
            return new Result
            {
                Success = true,
                Summary = "Brak WWW ośrodka — zapisano lokalny katalog dokumentów.",
                OutputDirectory = outputDirectory,
                Files = files,
                Warnings = warnings
            };
        }

        string baseUrl = office.WebsiteHint.Trim();
        if (!baseUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            baseUrl = "https://" + baseUrl;

        string htmlPath = Path.Combine(outputDirectory, "portal.html");
        string html;
        try
        {
            using var resp = await Http.GetAsync(baseUrl, ct).ConfigureAwait(false);
            html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            File.WriteAllText(htmlPath, html, Encoding.UTF8);
            files.Add(htmlPath);
            manifest.AppendLine($"GET {baseUrl} → {(int)resp.StatusCode}");
            if (!resp.IsSuccessStatusCode)
                warnings.Add($"HTTP {(int)resp.StatusCode} dla {baseUrl}");
        }
        catch (Exception ex)
        {
            warnings.Add("Pobranie WWW: " + ex.Message);
            html = "";
            manifest.AppendLine("GET FAILED: " + ex.Message);
        }

        var absoluteLinks = ExtractLinks(html, baseUrl).ToList();
        linksFound = absoluteLinks.Count;
        string linksPath = Path.Combine(outputDirectory, "links.txt");
        File.WriteAllLines(linksPath, absoluteLinks.Take(500), Encoding.UTF8);
        files.Add(linksPath);
        manifest.AppendLine($"Linki absolutne: {linksFound}");

        // Bezpłatne dokumenty z katalogu — dopasuj po tytule/kodzie do linków
        var freeDocs = office.Documents.Where(d => !d.TypicallyFeeBased).ToList();
        int idx = 0;
        foreach (PodgikDownloadableDocument doc in freeDocs)
        {
            ct.ThrowIfCancellationRequested();
            string? match = absoluteLinks.FirstOrDefault(u =>
                u.Contains(doc.Code, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(doc.Title) &&
                 u.Contains(SanitizeForUrlMatch(doc.Title), StringComparison.OrdinalIgnoreCase)) ||
                LooksLikeDocument(u, doc.Format));
            if (match is null) continue;

            try
            {
                string ext = GuessExtension(match, doc.Format);
                string dest = Path.Combine(outputDirectory, $"{++idx:00}_{SanitizeFile(doc.Code)}{ext}");
                using var resp = await Http.GetAsync(match, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    warnings.Add($"{doc.Code}: HTTP {(int)resp.StatusCode}");
                    continue;
                }

                await using Stream s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fs = File.Create(dest);
                await s.CopyToAsync(fs, ct).ConfigureAwait(false);
                files.Add(dest);
                downloaded++;
                manifest.AppendLine($"DL {doc.Code} ← {match}");
            }
            catch (Exception ex)
            {
                warnings.Add($"{doc.Code}: {ex.Message}");
            }
        }

        // Zawsze zapisz lokalny katalog + wskazówki e-usług
        string catPath = Path.Combine(outputDirectory, "dokumenty_katalog.txt");
        File.WriteAllText(catPath, PodgikOfficeCatalog.FormatDocumentList(office), Encoding.UTF8);
        files.Add(catPath);

        string tipsPath = Path.Combine(outputDirectory, "e-uslugi_tips.txt");
        File.WriteAllText(tipsPath,
            "Materiały płatne / wymagające logowania (GML EGiB, mapa zasadnicza) zamów w e-usłudze ośrodka.\n" +
            $"Portal: {baseUrl}\n" +
            "GeoAPP pobiera tylko publiczne linki z WWW + bezpłatne pozycje katalogu.\n",
            Encoding.UTF8);
        files.Add(tipsPath);

        foreach (string w in warnings)
            manifest.AppendLine("WARN: " + w);
        File.WriteAllText(manifestPath, manifest.ToString(), Encoding.UTF8);
        files.Add(manifestPath);

        return new Result
        {
            Success = true,
            Summary =
                $"Live PODGiK {office.City}: linki={linksFound}, pobrano={downloaded}, ostrzeżenia={warnings.Count}",
            OutputDirectory = outputDirectory,
            Files = files,
            Warnings = warnings,
            LinksFound = linksFound,
            Downloaded = downloaded
        };
    }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GeoAPP/0.8.9 (+https://github.com/kamil05-ship-it/GeoAPP)");
        c.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,*/*");
        return c;
    }

    private static IEnumerable<string> ExtractLinks(string html, string baseUrl)
    {
        if (string.IsNullOrEmpty(html)) yield break;
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? baseUri))
            yield break;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(html, @"href\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase))
        {
            string raw = m.Groups[1].Value.Trim();
            if (raw.StartsWith('#') || raw.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!Uri.TryCreate(baseUri, raw, out Uri? abs))
                continue;
            if (abs.Scheme is not ("http" or "https")) continue;
            string s = abs.GetLeftPart(UriPartial.Path);
            if (abs.Query.Length > 0) s += abs.Query;
            if (seen.Add(s))
                yield return s;
        }
    }

    private static bool LooksLikeDocument(string url, string formatHint)
    {
        string u = url.ToLowerInvariant();
        if (u.Contains(".pdf") || u.Contains(".gml") || u.Contains(".dxf") ||
            u.Contains(".zip") || u.Contains(".xml") || u.Contains(".csv"))
            return true;
        string f = (formatHint ?? "").ToLowerInvariant();
        if (f.Contains("pdf") && u.Contains("pdf")) return true;
        if (f.Contains("gml") && u.Contains("gml")) return true;
        return false;
    }

    private static string GuessExtension(string url, string formatHint)
    {
        string path = url.Split('?')[0];
        string ext = Path.GetExtension(path);
        if (!string.IsNullOrWhiteSpace(ext) && ext.Length <= 6) return ext;
        string f = (formatHint ?? "").ToUpperInvariant();
        if (f.Contains("PDF")) return ".pdf";
        if (f.Contains("GML")) return ".gml";
        if (f.Contains("DXF")) return ".dxf";
        if (f.Contains("XML")) return ".xml";
        return ".bin";
    }

    private static string SanitizeFile(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            s = s.Replace(c, '_');
        return string.IsNullOrWhiteSpace(s) ? "doc" : s.Trim();
    }

    private static string SanitizeForUrlMatch(string title)
    {
        var sb = new StringBuilder();
        foreach (char c in title.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (c is ' ' or '-' or '_') sb.Append('-');
        }

        return sb.ToString();
    }
}
