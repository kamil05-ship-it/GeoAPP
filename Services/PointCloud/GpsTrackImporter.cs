using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Import śladu GPS: NMEA (RMC/GGA), GPX (trkpt/rtept/wpt), CSV time+lat+lon[+alt].
/// </summary>
public static class GpsTrackImporter
{
    public sealed class ImportResult
    {
        public required IReadOnlyList<GpsTrackSample> Samples { get; init; }
        public required string Format { get; init; }
        public string Summary { get; init; } = "";
        public IReadOnlyList<string> LogLines { get; init; } = [];
    }

    public static async Task<ImportResult> ImportAsync(string path, CancellationToken ct = default)
    {
        return await Task.Run(() => Import(path), ct).ConfigureAwait(false);
    }

    public static ImportResult Import(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new FileNotFoundException("Brak pliku śladu GPS.", path);

        string ext = Path.GetExtension(path);
        var log = new List<string>();

        ImportResult result;
        if (ext.Equals(".gpx", StringComparison.OrdinalIgnoreCase)
            || LooksLikeGpx(path))
        {
            result = ImportGpx(path, log);
        }
        else if (ext.Equals(".nmea", StringComparison.OrdinalIgnoreCase)
                 || ext.Equals(".gps", StringComparison.OrdinalIgnoreCase)
                 || LooksLikeNmea(path))
        {
            result = ImportNmea(path, log);
        }
        else
        {
            // CSV / TXT — jeśli wygląda jak NMEA, traktuj jako NMEA
            string head = ReadHead(path, 8);
            if (head.Contains("$GP", StringComparison.OrdinalIgnoreCase)
                || head.Contains("$GN", StringComparison.OrdinalIgnoreCase)
                || head.Contains("$GL", StringComparison.OrdinalIgnoreCase))
                result = ImportNmea(path, log);
            else if (head.Contains("<gpx", StringComparison.OrdinalIgnoreCase))
                result = ImportGpx(path, log);
            else
                result = ImportCsv(path, log);
        }

        if (result.Samples.Count == 0)
            throw new InvalidOperationException($"Ślad GPS pusty ({result.Format}): {Path.GetFileName(path)}");

        log.Add(result.Summary);
        return new ImportResult
        {
            Samples = result.Samples,
            Format = result.Format,
            Summary = result.Summary,
            LogLines = log
        };
    }

    // ─── NMEA ───────────────────────────────────────────────────────────────

    public static ImportResult ImportNmea(string path, List<string>? log = null)
    {
        log ??= new List<string>();
        var byKey = new Dictionary<string, PartialNmea>(StringComparer.Ordinal);

        int rmc = 0, gga = 0, skipped = 0;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.Length < 6 || line[0] != '$') continue;
            // strip checksum
            int star = line.IndexOf('*');
            if (star > 0) line = line[..star];
            string[] f = line.Split(',');
            if (f.Length < 2) continue;

            string type = f[0];
            int dollar = type.IndexOf('$');
            if (dollar >= 0) type = type[(dollar + 1)..];
            // talker (GP/GN/GL/GA…) + sentence
            string sentence = type.Length >= 3 ? type[^3..] : type;

            if (sentence.Equals("RMC", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParseRmc(f, out var partial)) { skipped++; continue; }
                string key = partial.TimeKey;
                if (!byKey.TryGetValue(key, out var existing))
                    byKey[key] = partial;
                else
                    Merge(existing, partial);
                rmc++;
            }
            else if (sentence.Equals("GGA", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParseGga(f, out var partial)) { skipped++; continue; }
                string key = partial.TimeKey;
                if (!byKey.TryGetValue(key, out var existing))
                    byKey[key] = partial;
                else
                    Merge(existing, partial);
                gga++;
            }
        }

        var samples = new List<GpsTrackSample>();
        foreach (var p in byKey.Values.OrderBy(x => x.SortKey))
        {
            if (!p.HasLatLon) continue;
            double tSec = p.Utc?.ToUnixTimeMilliseconds() / 1000.0
                          ?? p.DaySeconds;
            samples.Add(new GpsTrackSample
            {
                TimeSeconds = tSec,
                LatitudeDeg = p.Lat,
                LongitudeDeg = p.Lon,
                AltitudeM = p.Alt,
                Utc = p.Utc,
                Source = "NMEA",
                FixQuality = p.FixQuality
            });
        }

        // If all times are day-seconds only (no date), keep relative — OK for alignment.
        // Ensure strictly increasing unique times when duplicates collapse.
        samples = DedupTime(samples);

        string summary = $"NMEA: {samples.Count} próbek (RMC={rmc}, GGA={gga}, skip={skipped})";
        log.Add(summary);
        return new ImportResult { Samples = samples, Format = "NMEA", Summary = summary, LogLines = log };
    }

    private sealed class PartialNmea
    {
        public string TimeKey = "";
        public double DaySeconds;
        public double SortKey;
        public double Lat;
        public double Lon;
        public double Alt;
        public bool HasLatLon;
        public int FixQuality;
        public DateTimeOffset? Utc;
        public bool HasDate;
    }

    private static void Merge(PartialNmea dst, PartialNmea src)
    {
        if (src.HasLatLon)
        {
            dst.Lat = src.Lat;
            dst.Lon = src.Lon;
            dst.HasLatLon = true;
        }
        if (src.Alt != 0 || dst.Alt == 0) dst.Alt = src.Alt;
        if (src.FixQuality > dst.FixQuality) dst.FixQuality = src.FixQuality;
        if (src.HasDate)
        {
            dst.Utc = src.Utc;
            dst.HasDate = true;
            dst.SortKey = src.SortKey;
            dst.DaySeconds = src.DaySeconds;
        }
        else if (!dst.HasDate && src.Utc is not null)
            dst.Utc = src.Utc;
    }

    private static bool TryParseRmc(string[] f, out PartialNmea p)
    {
        // $GPRMC,hhmmss.ss,A,llll.ll,a,yyyyy.yy,a,x.x,x.x,ddmmyy,...
        p = new PartialNmea();
        if (f.Length < 10) return false;
        string status = f[2];
        if (status.Equals("V", StringComparison.OrdinalIgnoreCase)) return false;
        if (!TryParseNmeaTime(f[1], out double daySec, out int hh, out int mm, out double ss)) return false;
        if (!TryParseNmeaLatLon(f, 3, 4, 5, 6, out double lat, out double lon)) return false;

        DateTimeOffset? utc = null;
        bool hasDate = false;
        if (f.Length > 9 && f[9].Length >= 6
            && int.TryParse(f[9].AsSpan(0, 2), out int dd)
            && int.TryParse(f[9].AsSpan(2, 2), out int mo)
            && int.TryParse(f[9].AsSpan(4, 2), out int yy))
        {
            int year = yy >= 80 ? 1900 + yy : 2000 + yy;
            try
            {
                int sec = (int)ss;
                int ms = (int)Math.Round((ss - sec) * 1000);
                utc = new DateTimeOffset(year, mo, dd, hh, mm, sec, ms, TimeSpan.Zero);
                hasDate = true;
            }
            catch { /* invalid date */ }
        }

        // Merge key = NMEA time-of-day so RMC+GGA collate; SortKey prefers full UTC when known.
        p.TimeKey = f[1];
        p.DaySeconds = daySec;
        p.SortKey = utc?.ToUnixTimeMilliseconds() / 1000.0 ?? daySec;
        p.Lat = lat;
        p.Lon = lon;
        p.HasLatLon = true;
        p.Utc = utc;
        p.HasDate = hasDate;
        p.FixQuality = status.Equals("A", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        return true;
    }

    private static bool TryParseGga(string[] f, out PartialNmea p)
    {
        // $GPGGA,hhmmss.ss,llll.ll,a,yyyyy.yy,a,q,sats,hdop,alt,M,...
        p = new PartialNmea();
        if (f.Length < 10) return false;
        if (!TryParseNmeaTime(f[1], out double daySec, out int hh, out int mm, out double ss)) return false;
        if (!TryParseNmeaLatLon(f, 2, 3, 4, 5, out double lat, out double lon)) return false;
        int.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fix);
        if (fix == 0) return false;
        double alt = 0;
        TryParseInv(f[9], out alt);

        p.TimeKey = f[1];
        p.DaySeconds = daySec;
        p.SortKey = daySec;
        p.Lat = lat;
        p.Lon = lon;
        p.Alt = alt;
        p.HasLatLon = true;
        p.FixQuality = fix;
        // time-only — date filled later from RMC merge when available
        try
        {
            int sec = (int)ss;
            int ms = (int)Math.Round((ss - sec) * 1000);
            p.Utc = new DateTimeOffset(1970, 1, 1, hh, mm, sec, ms, TimeSpan.Zero);
        }
        catch { }
        return true;
    }

    private static bool TryParseNmeaTime(string s, out double daySec, out int hh, out int mm, out double ss)
    {
        daySec = 0; hh = 0; mm = 0; ss = 0;
        if (string.IsNullOrWhiteSpace(s) || s.Length < 6) return false;
        if (!int.TryParse(s.AsSpan(0, 2), out hh)) return false;
        if (!int.TryParse(s.AsSpan(2, 2), out mm)) return false;
        if (!TryParseInv(s[4..], out ss)) return false;
        daySec = hh * 3600 + mm * 60 + ss;
        return true;
    }

    private static bool TryParseNmeaLatLon(
        string[] f, int latIdx, int nsIdx, int lonIdx, int ewIdx,
        out double lat, out double lon)
    {
        lat = lon = 0;
        if (latIdx >= f.Length || lonIdx >= f.Length) return false;
        if (!TryParseInv(f[latIdx], out double latRaw)) return false;
        if (!TryParseInv(f[lonIdx], out double lonRaw)) return false;
        lat = DmToDecimal(latRaw);
        lon = DmToDecimal(lonRaw);
        if (nsIdx < f.Length && f[nsIdx].Equals("S", StringComparison.OrdinalIgnoreCase))
            lat = -Math.Abs(lat);
        if (ewIdx < f.Length && f[ewIdx].Equals("W", StringComparison.OrdinalIgnoreCase))
            lon = -Math.Abs(lon);
        if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) return false;
        return true;
    }

    private static double DmToDecimal(double dm)
    {
        double abs = Math.Abs(dm);
        double deg = Math.Floor(abs / 100.0);
        double min = abs - deg * 100.0;
        double dec = deg + min / 60.0;
        return dm < 0 ? -dec : dec;
    }

    // ─── GPX ────────────────────────────────────────────────────────────────

    public static ImportResult ImportGpx(string path, List<string>? log = null)
    {
        log ??= new List<string>();
        XDocument doc = XDocument.Load(path);
        XNamespace? ns = doc.Root?.Name.Namespace;
        var samples = new List<GpsTrackSample>();

        void AddPts(IEnumerable<XElement> pts, string kind)
        {
            foreach (var pt in pts)
            {
                if (!TryAttr(pt, "lat", out double lat) || !TryAttr(pt, "lon", out double lon))
                    continue;
                double ele = 0;
                var eleEl = ns is null
                    ? pt.Element("ele")
                    : pt.Element(ns + "ele") ?? pt.Elements().FirstOrDefault(e => e.Name.LocalName == "ele");
                if (eleEl is not null) TryParseInv(eleEl.Value, out ele);

                DateTimeOffset? utc = null;
                double tSec;
                var timeEl = ns is null
                    ? pt.Element("time")
                    : pt.Element(ns + "time") ?? pt.Elements().FirstOrDefault(e => e.Name.LocalName == "time");
                if (timeEl is not null
                    && DateTimeOffset.TryParse(timeEl.Value, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto))
                {
                    utc = dto;
                    tSec = dto.ToUnixTimeMilliseconds() / 1000.0;
                }
                else
                {
                    tSec = samples.Count;
                }

                samples.Add(new GpsTrackSample
                {
                    TimeSeconds = tSec,
                    LatitudeDeg = lat,
                    LongitudeDeg = lon,
                    AltitudeM = ele,
                    Utc = utc,
                    Source = "GPX:" + kind
                });
            }
        }

        IEnumerable<XElement> Local(string name) =>
            doc.Descendants().Where(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));

        AddPts(Local("trkpt"), "trkpt");
        if (samples.Count == 0) AddPts(Local("rtept"), "rtept");
        if (samples.Count == 0) AddPts(Local("wpt"), "wpt");

        samples = DedupTime(samples.OrderBy(s => s.TimeSeconds).ToList());
        string summary = $"GPX: {samples.Count} punktów ({Path.GetFileName(path)})";
        log.Add(summary);
        return new ImportResult { Samples = samples, Format = "GPX", Summary = summary, LogLines = log };
    }

    private static bool TryAttr(XElement el, string name, out double v)
    {
        v = 0;
        var a = el.Attribute(name);
        return a is not null && TryParseInv(a.Value, out v);
    }

    // ─── CSV ────────────────────────────────────────────────────────────────

    public static ImportResult ImportCsv(string path, List<string>? log = null)
    {
        log ??= new List<string>();
        var lines = File.ReadAllLines(path)
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#'))
            .ToList();
        if (lines.Count == 0)
            return new ImportResult { Samples = [], Format = "CSV", Summary = "CSV pusty", LogLines = log };

        string[] header = SplitCsv(lines[0]);
        bool hasHeader = header.Any(h =>
        {
            string n = NormHeader(h);
            return n is "lat" or "latitude" or "lon" or "lng" or "longitude"
                or "time" or "gps_time" or "timestamp" or "datetime"
                or "alt" or "altitude" or "elev" or "elevation" or "height";
        });

        int iTime = IndexOf(header, "time", "gps_time", "timestamp", "datetime", "date", "utc", "t");
        int iLat = IndexOf(header, "lat", "latitude", "phi", "y_lat");
        int iLon = IndexOf(header, "lon", "lng", "longitude", "lambda", "x_lon");
        int iAlt = IndexOf(header, "alt", "altitude", "elev", "elevation", "height", "h", "z");

        int start = hasHeader ? 1 : 0;
        if (!hasHeader)
        {
            // time,lat,lon[,alt]
            iTime = 0; iLat = 1; iLon = 2; iAlt = 3;
        }
        else if (iLat < 0 || iLon < 0)
        {
            throw new InvalidOperationException(
                "CSV GPS wymaga kolumn lat/lon (lub nagłówków latitude/longitude).");
        }

        var samples = new List<GpsTrackSample>();
        for (int r = start; r < lines.Count; r++)
        {
            string[] cols = SplitCsv(lines[r]);
            if (cols.Length < 3) continue;
            if (!TryParseD(cols, iLat >= 0 ? iLat : 1, out double lat)) continue;
            if (!TryParseD(cols, iLon >= 0 ? iLon : 2, out double lon)) continue;
            if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) continue;
            double alt = 0;
            if (iAlt >= 0) TryParseD(cols, iAlt, out alt);

            double tSec;
            DateTimeOffset? utc = null;
            int ti = iTime >= 0 ? iTime : 0;
            if (ti < cols.Length && TryParseTimeCell(cols[ti], out tSec, out utc))
            {
                // ok
            }
            else
            {
                tSec = samples.Count;
            }

            samples.Add(new GpsTrackSample
            {
                TimeSeconds = tSec,
                LatitudeDeg = lat,
                LongitudeDeg = lon,
                AltitudeM = alt,
                Utc = utc,
                Source = "CSV"
            });
        }

        samples = DedupTime(samples.OrderBy(s => s.TimeSeconds).ToList());
        string summary = $"CSV: {samples.Count} próbek ({Path.GetFileName(path)})";
        log.Add(summary);
        return new ImportResult { Samples = samples, Format = "CSV", Summary = summary, LogLines = log };
    }

    private static bool TryParseTimeCell(string raw, out double tSec, out DateTimeOffset? utc)
    {
        tSec = 0;
        utc = null;
        string s = raw.Trim().Trim('"');
        if (s.Length == 0) return false;

        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double num)
            && !s.Contains('/') && !s.Contains('-') && s.Length < 16)
        {
            // numeric seconds (unix or relative)
            tSec = num;
            if (num > 1e9 && num < 2e10) // likely unix seconds
                utc = DateTimeOffset.FromUnixTimeSeconds((long)num);
            else if (num > 1e12 && num < 2e13) // unix ms
            {
                utc = DateTimeOffset.FromUnixTimeMilliseconds((long)num);
                tSec = num / 1000.0;
            }
            return true;
        }

        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto)
            || DateTimeOffset.TryParse(s, CultureInfo.GetCultureInfo("pl-PL"),
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dto))
        {
            utc = dto;
            tSec = dto.ToUnixTimeMilliseconds() / 1000.0;
            return true;
        }
        return false;
    }

    // ─── helpers ────────────────────────────────────────────────────────────

    private static List<GpsTrackSample> DedupTime(List<GpsTrackSample> samples)
    {
        if (samples.Count == 0) return samples;
        var ordered = samples.OrderBy(s => s.TimeSeconds).ToList();
        var outList = new List<GpsTrackSample>(ordered.Count) { ordered[0] };
        for (int i = 1; i < ordered.Count; i++)
        {
            if (Math.Abs(ordered[i].TimeSeconds - outList[^1].TimeSeconds) < 1e-6)
            {
                // keep later (prefer GGA alt already merged)
                outList[^1] = ordered[i];
            }
            else outList.Add(ordered[i]);
        }
        return outList;
    }

    private static bool LooksLikeNmea(string path)
    {
        string head = ReadHead(path, 5);
        return head.Contains('$') && (head.Contains("RMC") || head.Contains("GGA"));
    }

    private static bool LooksLikeGpx(string path)
    {
        string head = ReadHead(path, 5);
        return head.Contains("<gpx", StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadHead(string path, int lines)
    {
        var sb = new StringBuilder();
        int n = 0;
        foreach (string line in File.ReadLines(path))
        {
            sb.AppendLine(line);
            if (++n >= lines) break;
        }
        return sb.ToString();
    }

    private static string NormHeader(string h) =>
        h.Trim().Trim('"').ToLowerInvariant().Replace(' ', '_');

    private static int IndexOf(string[] header, params string[] names)
    {
        for (int i = 0; i < header.Length; i++)
        {
            string h = NormHeader(header[i]);
            foreach (string n in names)
            {
                if (h == n || h.Contains(n, StringComparison.Ordinal))
                    return i;
            }
        }
        return -1;
    }

    private static bool TryParseInv(string s, out double v) =>
        double.TryParse(s.Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    private static bool TryParseD(string[] cols, int i, out double v)
    {
        v = 0;
        if (i < 0 || i >= cols.Length) return false;
        return TryParseInv(cols[i], out v);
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
