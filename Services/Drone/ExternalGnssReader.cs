using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Opcjonalny plik zewnętrzny RTK/PPK: CSV (filename/lat/lon/alt[/time]) lub DJI MRK (lite).
/// Dopasowanie po nazwie pliku lub kolejności czasowej.
/// </summary>
public static class ExternalGnssReader
{
    public readonly record struct GnssSample(
        string Key,
        double LatitudeDeg,
        double LongitudeDeg,
        double AltitudeM,
        DateTimeOffset? Time);

    public static IReadOnlyList<GnssSample> Load(string path)
    {
        string ext = Path.GetExtension(path);
        if (ext.Equals(".mrk", StringComparison.OrdinalIgnoreCase))
            return LoadMrk(path);
        return LoadCsv(path);
    }

    public static int ApplyToPhotos(IReadOnlyList<DronePhoto> photos, IReadOnlyList<GnssSample> samples)
    {
        if (photos.Count == 0 || samples.Count == 0) return 0;
        int applied = 0;

        var byName = samples
            .Where(s => !string.IsNullOrWhiteSpace(s.Key))
            .GroupBy(s => NormalizeKey(s.Key), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var photo in photos)
        {
            string key = NormalizeKey(photo.FileName);
            string stem = NormalizeKey(Path.GetFileNameWithoutExtension(photo.FileName));
            if (byName.TryGetValue(key, out var s) || byName.TryGetValue(stem, out s))
            {
                Apply(photo, s, "CSV/MRK name");
                applied++;
            }
        }

        if (applied > 0) return applied;

        // Fallback: sort by time and zip
        var timedPhotos = photos
            .Where(p => p.CapturedAt is not null)
            .OrderBy(p => p.CapturedAt)
            .ToList();
        var timedSamples = samples
            .Where(s => s.Time is not null)
            .OrderBy(s => s.Time)
            .ToList();
        if (timedPhotos.Count > 0 && timedSamples.Count > 0)
        {
            int n = Math.Min(timedPhotos.Count, timedSamples.Count);
            for (int i = 0; i < n; i++)
            {
                Apply(timedPhotos[i], timedSamples[i], "CSV/MRK time");
                applied++;
            }
            return applied;
        }

        // Last resort: sequential order
        int m = Math.Min(photos.Count, samples.Count);
        for (int i = 0; i < m; i++)
        {
            Apply(photos[i], samples[i], "CSV/MRK order");
            applied++;
        }
        return applied;
    }

    private static void Apply(DronePhoto photo, GnssSample s, string source)
    {
        photo.LatitudeDeg = s.LatitudeDeg;
        photo.LongitudeDeg = s.LongitudeDeg;
        photo.AltitudeM = s.AltitudeM;
        photo.HasGnss = true;
        photo.GnssSource = source;
        if (photo.StatusNotes is "brak GNSS" or "OK" || photo.StatusNotes.Contains("brak GNSS", StringComparison.Ordinal))
        {
            photo.StatusNotes = photo.HasExif ? "OK (GNSS zewnętrzne)" : "GNSS zewnętrzne (bez EXIF)";
        }
    }

    private static IReadOnlyList<GnssSample> LoadCsv(string path)
    {
        var lines = File.ReadAllLines(path)
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#'))
            .ToList();
        if (lines.Count == 0) return [];

        string[] header = SplitCsv(lines[0]);
        bool hasHeader = header.Any(h =>
            h.Contains("lat", StringComparison.OrdinalIgnoreCase)
            || h.Contains("lon", StringComparison.OrdinalIgnoreCase)
            || h.Contains("file", StringComparison.OrdinalIgnoreCase)
            || h.Contains("name", StringComparison.OrdinalIgnoreCase));

        int iFile = IndexOf(header, "file", "filename", "name", "image", "photo");
        int iLat = IndexOf(header, "lat", "latitude", "phi", "y");
        int iLon = IndexOf(header, "lon", "lng", "longitude", "lambda", "x");
        int iAlt = IndexOf(header, "alt", "altitude", "height", "h", "z", "elev");
        int iTime = IndexOf(header, "time", "timestamp", "datetime", "date");

        int start = hasHeader ? 1 : 0;
        if (!hasHeader)
        {
            // Assume: filename,lat,lon,alt[,time]
            iFile = 0; iLat = 1; iLon = 2; iAlt = 3; iTime = 4;
        }

        var list = new List<GnssSample>();
        for (int r = start; r < lines.Count; r++)
        {
            string[] cols = SplitCsv(lines[r]);
            if (cols.Length < 3) continue;

            string key = iFile >= 0 && iFile < cols.Length ? cols[iFile].Trim() : $"row{r}";
            if (!TryParseD(cols, iLat >= 0 ? iLat : 1, out double lat)) continue;
            if (!TryParseD(cols, iLon >= 0 ? iLon : 2, out double lon)) continue;
            double alt = 0;
            if (iAlt >= 0) TryParseD(cols, iAlt, out alt);
            DateTimeOffset? t = null;
            if (iTime >= 0 && iTime < cols.Length
                && DateTimeOffset.TryParse(cols[iTime], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dto))
                t = dto;

            list.Add(new GnssSample(key, lat, lon, alt, t));
        }
        return list;
    }

    /// <summary>DJI MRK lite: kolumny indeks, czas[s], lat, lon, ellipsoidal height…</summary>
    private static IReadOnlyList<GnssSample> LoadMrk(string path)
    {
        var list = new List<GnssSample>();
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            string[] parts = line.Split([',', '\t', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5) continue;
            // Common DJI MRK: idx time lat_deg lat_dir lon_deg lon_dir ...
            // Simplified numeric: idx time lat lon alt
            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec))
                continue;

            int latIdx = 2, lonIdx = 3, altIdx = 4;
            if (parts.Length >= 8
                && (parts[3] is "N" or "S" or "n" or "s"))
            {
                latIdx = 2; lonIdx = 4; altIdx = 6;
            }

            if (!TryParseD(parts, latIdx, out double lat)) continue;
            if (!TryParseD(parts, lonIdx, out double lon)) continue;
            TryParseD(parts, altIdx, out double alt);
            if (parts.Length > latIdx + 1 && parts[latIdx + 1] is "S" or "s") lat = -Math.Abs(lat);
            if (parts.Length > lonIdx + 1 && parts[lonIdx + 1] is "W" or "w") lon = -Math.Abs(lon);

            var t = DateTimeOffset.UnixEpoch.AddSeconds(sec);
            list.Add(new GnssSample(parts[0], lat, lon, alt, t));
        }
        return list;
    }

    private static string NormalizeKey(string s) =>
        Path.GetFileName(s.Trim()).ToLowerInvariant();

    private static int IndexOf(string[] header, params string[] names)
    {
        for (int i = 0; i < header.Length; i++)
        {
            string h = header[i].Trim().Trim('"').ToLowerInvariant();
            foreach (string n in names)
            {
                if (h == n || h.Contains(n, StringComparison.Ordinal))
                    return i;
            }
        }
        return -1;
    }

    private static bool TryParseD(string[] cols, int i, out double v)
    {
        v = 0;
        if (i < 0 || i >= cols.Length) return false;
        return double.TryParse(cols[i].Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    private static string[] SplitCsv(string line)
    {
        var result = new List<string>();
        var field = new System.Text.StringBuilder();
        bool q = false;
        foreach (char c in line)
        {
            if (c == '"') { q = !q; continue; }
            if ((c == ',' || c == ';' || c == '\t') && !q)
            {
                result.Add(field.ToString());
                field.Clear();
            }
            else field.Append(c);
        }
        result.Add(field.ToString());
        return result.ToArray();
    }
}
