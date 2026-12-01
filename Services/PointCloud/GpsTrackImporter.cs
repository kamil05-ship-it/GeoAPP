using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Import śladu GPS/GNSS: NMEA (RMC/GGA), GPX, CSV (time+lat+lon+alt).
/// Wspólny model <see cref="GpsTrackSample"/> do wyrównania trajektorii MLS/dron.
/// </summary>
public static class GpsTrackImporter
{
    public sealed class LoadResult
    {
        public required IReadOnlyList<GpsTrackSample> Samples { get; init; }
        public required string Format { get; init; }
        public string Summary => $"{Format}: {Samples.Count} pkt GNSS";
    }

    public static LoadResult Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new FileNotFoundException("Brak pliku śladu GPS.", path);

        string ext = Path.GetExtension(path);
        if (ext.Equals(".gpx", StringComparison.OrdinalIgnoreCase))
            return new LoadResult { Samples = LoadGpx(path), Format = "GPX" };

        if (ext.Equals(".nmea", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".gps", StringComparison.OrdinalIgnoreCase))
            return new LoadResult { Samples = LoadNmea(path), Format = "NMEA" };

        // Sniff: NMEA sentences vs CSV
        string head = ReadHead(path, 8 * 1024);
        if (LooksLikeNmea(head))
            return new LoadResult { Samples = LoadNmea(path), Format = "NMEA" };

        if (ext.Equals(".csv", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".tsv", StringComparison.OrdinalIgnoreCase)
            || LooksLikeCsvTrack(head))
            return new LoadResult { Samples = LoadCsv(path), Format = "CSV" };

        // Fallback: try NMEA then CSV
        var nmea = LoadNmea(path);
        if (nmea.Count > 0)
            return new LoadResult { Samples = nmea, Format = "NMEA" };
        return new LoadResult { Samples = LoadCsv(path), Format = "CSV" };
    }

    public static IReadOnlyList<GpsTrackSample> LoadNmea(string path)
    {
        var byTime = new SortedDictionary<double, GpsTrackSample>();
        DateTime? lastDate = null;
        double lastTimeOfDay = double.NaN;

        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.Length < 6 || line[0] != '$') continue;
            int star = line.IndexOf('*');
            string body = star > 0 ? line[..star] : line;
            string[] f = body.Split(',');
            if (f.Length < 2) continue;
            string type = f[0];
            // $GPRMC / $GNRMC / $GLRMC / $BDRMC …
            bool isRmc = type.Length >= 6 && type.EndsWith("RMC", StringComparison.OrdinalIgnoreCase);
            bool isGga = type.Length >= 6 && type.EndsWith("GGA", StringComparison.OrdinalIgnoreCase);
            if (!isRmc && !isGga) continue;

            if (isRmc)
            {
                // RMC: time, status, lat, N/S, lon, E/W, sog, cog, date, …
                if (f.Length < 10) continue;
                if (!string.Equals(f[2], "A", StringComparison.OrdinalIgnoreCase)) continue;
                if (!TryParseLatLon(f, 3, 4, 5, 6, out double lat, out double lon)) continue;
                if (!TryParseNmeaTimeOfDay(f[1], out double tod)) continue;
                DateTime? date = TryParseNmeaDate(f[9]);
                if (date is not null) lastDate = date;
                lastTimeOfDay = tod;
                double t = ComposeUnixSeconds(lastDate, tod);
                byTime[t] = new GpsTrackSample(t, lat, lon, byTime.TryGetValue(t, out var prev) ? prev.AltitudeM : 0,
                    "RMC", ToUtc(lastDate, tod));
            }
            else // GGA
            {
                // GGA: time, lat, N/S, lon, E/W, quality, sats, hdop, alt, …
                if (f.Length < 10) continue;
                if (!int.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int q) || q <= 0)
                    continue;
                if (!TryParseLatLon(f, 2, 3, 4, 5, out double lat, out double lon)) continue;
                if (!TryParseNmeaTimeOfDay(f[1], out double tod)) continue;
                double alt = 0;
                double.TryParse(f[9], NumberStyles.Float, CultureInfo.InvariantCulture, out alt);
                lastTimeOfDay = tod;
                double t = ComposeUnixSeconds(lastDate, tod);
                if (byTime.TryGetValue(t, out var prev))
                    byTime[t] = prev with { AltitudeM = alt, Label = "GGA", LatitudeDeg = lat, LongitudeDeg = lon };
                else
                    byTime[t] = new GpsTrackSample(t, lat, lon, alt, "GGA", ToUtc(lastDate, tod));
            }
        }

        // If no date was ever seen, re-base times to start at 0 (relative TOD)
        var list = byTime.Values.ToList();
        if (list.Count == 0) return list;
        if (lastDate is null && !double.IsNaN(lastTimeOfDay))
        {
            double t0 = list[0].TimeSeconds;
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                list[i] = s with { TimeSeconds = s.TimeSeconds - t0 };
            }
        }
        return list;
    }

    public static IReadOnlyList<GpsTrackSample> LoadGpx(string path)
    {
        XDocument doc = XDocument.Load(path);
        XNamespace ns = doc.Root?.Name.Namespace ?? XNamespace.None;
        var list = new List<GpsTrackSample>();

        IEnumerable<XElement> pts = doc.Descendants(ns + "trkpt")
            .Concat(doc.Descendants(ns + "rtept"))
            .Concat(doc.Descendants(ns + "wpt"));

        foreach (var pt in pts)
        {
            if (!double.TryParse((string?)pt.Attribute("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lat))
                continue;
            if (!double.TryParse((string?)pt.Attribute("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
                continue;
            double alt = 0;
            string? ele = pt.Element(ns + "ele")?.Value;
            if (!string.IsNullOrWhiteSpace(ele))
                double.TryParse(ele, NumberStyles.Float, CultureInfo.InvariantCulture, out alt);

            DateTimeOffset? utc = null;
            double t;
            string? timeStr = pt.Element(ns + "time")?.Value;
            if (!string.IsNullOrWhiteSpace(timeStr)
                && DateTimeOffset.TryParse(timeStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
            {
                utc = dto.ToUniversalTime();
                t = dto.ToUnixTimeMilliseconds() / 1000.0;
            }
            else
            {
                t = list.Count;
            }

            string name = pt.Element(ns + "name")?.Value ?? "GPX";
            list.Add(new GpsTrackSample(t, lat, lon, alt, name, utc));
        }

        if (list.Count > 1 && list.All(s => s.Utc is null))
        {
            // sequential indices already set
        }
        else if (list.Count > 1)
        {
            list = list.OrderBy(s => s.TimeSeconds).ToList();
        }
        return list;
    }

    public static IReadOnlyList<GpsTrackSample> LoadCsv(string path)
    {
        var lines = File.ReadAllLines(path)
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#'))
            .ToList();
        if (lines.Count == 0) return [];

        string[] header = SplitCsv(lines[0]);
        bool hasHeader = header.Any(h =>
            h.Contains("lat", StringComparison.OrdinalIgnoreCase)
            || h.Contains("lon", StringComparison.OrdinalIgnoreCase)
            || h.Contains("time", StringComparison.OrdinalIgnoreCase));

        // Exact / careful tokens first — avoid Contains("h") matching random headers.
        int iTime = IndexOfExactOrContains(header, exact: ["time", "timestamp", "datetime", "gps_time", "tow", "sow"], contains: ["timestamp", "datetime", "gps_time"]);
        int iLat = IndexOfExactOrContains(header, exact: ["lat", "latitude", "phi"], contains: ["latitude"]);
        int iLon = IndexOfExactOrContains(header, exact: ["lon", "lng", "longitude", "lambda"], contains: ["longitude"]);
        int iAlt = IndexOfExactOrContains(header, exact: ["alt", "altitude", "height", "elev", "z"], contains: ["altitude", "height", "elev"]);
        int iLabel = IndexOfExactOrContains(header, exact: ["id", "name", "label", "key"], contains: ["name", "label"]);

        int start = hasHeader ? 1 : 0;
        if (!hasHeader)
        {
            // time,lat,lon,alt[,label]  OR  lat,lon,alt
            if (header.Length >= 4)
            {
                iTime = 0; iLat = 1; iLon = 2; iAlt = 3; iLabel = 4;
            }
            else
            {
                iTime = -1; iLat = 0; iLon = 1; iAlt = 2;
            }
        }

        var list = new List<GpsTrackSample>();
        for (int r = start; r < lines.Count; r++)
        {
            string[] cols = SplitCsv(lines[r]);
            if (cols.Length < 2) continue;
            int latIdx = iLat >= 0 ? iLat : 0;
            int lonIdx = iLon >= 0 ? iLon : 1;
            if (!TryParseD(cols, latIdx, out double lat) || !TryParseD(cols, lonIdx, out double lon))
                continue;
            if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) continue;
            double alt = 0;
            if (iAlt >= 0) TryParseD(cols, iAlt, out alt);

            double t;
            DateTimeOffset? utc = null;
            if (iTime >= 0 && iTime < cols.Length && !string.IsNullOrWhiteSpace(cols[iTime]))
            {
                string ts = cols[iTime].Trim().Trim('"');
                // Najpierw liczba (gps_time / sekundy) — DateTimeOffset.TryParse("3.5") łapie jako datę!
                if (double.TryParse(ts, NumberStyles.Float, CultureInfo.InvariantCulture, out double sec)
                    && !ts.Contains('/') && !ts.Contains('-') && !ts.Contains(':')
                    && ts.Count(c => c is 'T' or 't' or 'Z' or 'z') == 0)
                {
                    t = sec;
                }
                else if (DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
                {
                    utc = dto.ToUniversalTime();
                    t = dto.ToUnixTimeMilliseconds() / 1000.0;
                }
                else t = list.Count;
            }
            else t = list.Count;

            string label = iLabel >= 0 && iLabel < cols.Length ? cols[iLabel].Trim() : $"row{r}";
            list.Add(new GpsTrackSample(t, lat, lon, alt, label, utc));
        }

        return list.OrderBy(s => s.TimeSeconds).ToList();
    }

    private static string ReadHead(string path, int maxBytes)
    {
        using var fs = File.OpenRead(path);
        int n = (int)Math.Min(maxBytes, fs.Length);
        var buf = new byte[n];
        int read = fs.Read(buf, 0, n);
        return Encoding.UTF8.GetString(buf, 0, read);
    }

    private static bool LooksLikeNmea(string head) =>
        head.Contains("$GP", StringComparison.OrdinalIgnoreCase)
        || head.Contains("$GN", StringComparison.OrdinalIgnoreCase)
        || head.Contains("$GL", StringComparison.OrdinalIgnoreCase)
        || head.Contains("$BD", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeCsvTrack(string head)
    {
        string first = head.Split('\n', 2)[0];
        return first.Contains("lat", StringComparison.OrdinalIgnoreCase)
               && (first.Contains("lon", StringComparison.OrdinalIgnoreCase)
                   || first.Contains("lng", StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryParseLatLon(string[] f, int latIdx, int nsIdx, int lonIdx, int ewIdx,
        out double lat, out double lon)
    {
        lat = lon = 0;
        if (!TryParseNmeaCoord(f[latIdx], out lat)) return false;
        if (!TryParseNmeaCoord(f[lonIdx], out lon)) return false;
        if (f.Length > nsIdx && f[nsIdx] is "S" or "s") lat = -Math.Abs(lat);
        if (f.Length > ewIdx && f[ewIdx] is "W" or "w") lon = -Math.Abs(lon);
        return Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;
    }

    /// <summary>NMEA ddmm.mmmm → decimal degrees.</summary>
    private static bool TryParseNmeaCoord(string raw, out double deg)
    {
        deg = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return false;
        double abs = Math.Abs(v);
        double d = Math.Floor(abs / 100.0);
        double m = abs - d * 100.0;
        deg = d + m / 60.0;
        if (v < 0) deg = -deg;
        return true;
    }

    private static bool TryParseNmeaTimeOfDay(string raw, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length < 6) return false;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return false;
        int hh = (int)(v / 10000);
        int mm = (int)((v - hh * 10000) / 100);
        double ss = v - hh * 10000 - mm * 100;
        if (hh is < 0 or > 23 || mm is < 0 or > 59) return false;
        seconds = hh * 3600 + mm * 60 + ss;
        return true;
    }

    private static DateTime? TryParseNmeaDate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length < 6) return null;
        if (!int.TryParse(raw.AsSpan(0, 2), out int dd)) return null;
        if (!int.TryParse(raw.AsSpan(2, 2), out int mm)) return null;
        if (!int.TryParse(raw.AsSpan(4, 2), out int yy)) return null;
        // NMEA ddMMyy: 80–99 → 1980–1999, 00–79 → 2000–2079.
        // Dla smoke/Unix-epoch (1970) i tak lepiej trzymać czas względny — patrz LoadNmea.
        int year = yy >= 80 ? 1900 + yy : 2000 + yy;
        try { return new DateTime(year, mm, dd, 0, 0, 0, DateTimeKind.Utc); }
        catch { return null; }
    }

    private static double ComposeUnixSeconds(DateTime? date, double timeOfDaySec)
    {
        if (date is null) return timeOfDaySec;
        return new DateTimeOffset(date.Value, TimeSpan.Zero).ToUnixTimeSeconds() + timeOfDaySec;
    }

    private static DateTimeOffset? ToUtc(DateTime? date, double timeOfDaySec)
    {
        if (date is null) return null;
        return new DateTimeOffset(date.Value, TimeSpan.Zero).AddSeconds(timeOfDaySec);
    }

    private static int IndexOfExactOrContains(string[] header, string[] exact, string[] contains)
    {
        for (int i = 0; i < header.Length; i++)
        {
            string h = header[i].Trim().Trim('"').ToLowerInvariant();
            foreach (string n in exact)
                if (h == n) return i;
        }
        for (int i = 0; i < header.Length; i++)
        {
            string h = header[i].Trim().Trim('"').ToLowerInvariant();
            foreach (string n in contains)
                if (h.Contains(n, StringComparison.Ordinal)) return i;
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
        var field = new StringBuilder();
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
