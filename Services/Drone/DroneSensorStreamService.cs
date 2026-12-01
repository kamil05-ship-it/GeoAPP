using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Import i analizy strumieni lux / jakości powietrza z sidecara misji.
/// Osobno od kalibracji kamery i od skanerów TLS/MLS.
/// </summary>
public static class DroneSensorStreamService
{
    public static async Task<DroneSensorStream> LoadAsync(string path, CancellationToken ct = default)
    {
        return await Task.Run(() => Load(path), ct).ConfigureAwait(false);
    }

    public static DroneSensorStream Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Brak pliku strumienia sensora", path);

        string ext = Path.GetExtension(path).ToLowerInvariant();
        var stream = new DroneSensorStream
        {
            DisplayName = Path.GetFileName(path),
            SourcePath = path
        };

        if (ext is ".json")
            ParseJson(File.ReadAllText(path), stream);
        else
            ParseCsv(File.ReadAllText(path), stream);

        InferKind(stream);
        return stream;
    }

    public static DroneSensorStreamAnalysis Analyse(
        DroneSensorStream stream,
        double pm25Threshold = 25,
        double pm10Threshold = 50)
    {
        var samples = stream.Samples;
        if (samples.Count == 0)
        {
            return new DroneSensorStreamAnalysis
            {
                Success = false,
                Summary = "Brak próbek w strumieniu sensora.",
                SampleCount = 0
            };
        }

        var lux = samples.Where(s => s.Lux is double).Select(s => s.Lux!.Value).ToList();
        var irr = samples.Where(s => s.IrradianceWm2 is double).Select(s => s.IrradianceWm2!.Value).ToList();
        var pm25 = samples.Where(s => s.Pm25 is double).Select(s => s.Pm25!.Value).ToList();
        var pm10 = samples.Where(s => s.Pm10 is double).Select(s => s.Pm10!.Value).ToList();
        var no2 = samples.Where(s => s.No2 is double).Select(s => s.No2!.Value).ToList();
        var co2 = samples.Where(s => s.Co2 is double).Select(s => s.Co2!.Value).ToList();

        int geo = samples.Count(s =>
            (s.X is double && s.Y is double)
            || (s.LatitudeDeg is double && s.LongitudeDeg is double));

        var result = new DroneSensorStreamAnalysis
        {
            Success = true,
            SampleCount = samples.Count,
            GeotaggedCount = geo,
            Pm25Threshold = pm25Threshold,
            Pm10Threshold = pm10Threshold,
            LuxMin = lux.Count > 0 ? lux.Min() : null,
            LuxMax = lux.Count > 0 ? lux.Max() : null,
            LuxMean = lux.Count > 0 ? lux.Average() : null,
            IrradianceMean = irr.Count > 0 ? irr.Average() : null,
            Pm25Min = pm25.Count > 0 ? pm25.Min() : null,
            Pm25Max = pm25.Count > 0 ? pm25.Max() : null,
            Pm25Mean = pm25.Count > 0 ? pm25.Average() : null,
            Pm25Exceedances = pm25.Count(v => v > pm25Threshold),
            Pm10Min = pm10.Count > 0 ? pm10.Min() : null,
            Pm10Max = pm10.Count > 0 ? pm10.Max() : null,
            Pm10Mean = pm10.Count > 0 ? pm10.Average() : null,
            Pm10Exceedances = pm10.Count(v => v > pm10Threshold),
            No2Mean = no2.Count > 0 ? no2.Average() : null,
            Co2Mean = co2.Count > 0 ? co2.Average() : null
        };

        // Hotspoty: top PM2.5 / niskie lux z lokalizacją
        foreach (var s in samples
                     .Where(s => s.Pm25 is double && (s.X is double || s.LongitudeDeg is double))
                     .OrderByDescending(s => s.Pm25)
                     .Take(5))
        {
            double x = s.X ?? s.LongitudeDeg ?? 0;
            double y = s.Y ?? s.LatitudeDeg ?? 0;
            result.Hotspots.Add((x, y, s.Pm25!.Value, "PM2.5"));
        }
        foreach (var s in samples
                     .Where(s => s.Lux is double && (s.X is double || s.LongitudeDeg is double))
                     .OrderBy(s => s.Lux)
                     .Take(3))
        {
            double x = s.X ?? s.LongitudeDeg ?? 0;
            double y = s.Y ?? s.LatitudeDeg ?? 0;
            result.Hotspots.Add((x, y, s.Lux!.Value, "lux-low"));
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Sensor stream: {stream.DisplayName} · kind={stream.Kind} · n={samples.Count} geo={geo}");
        if (result.LuxMean is double lx)
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"lux: min={result.LuxMin:F1} mean={lx:F1} max={result.LuxMax:F1}");
        if (result.IrradianceMean is double ir)
            sb.AppendLine(CultureInfo.InvariantCulture, $"irradiance mean={ir:F2} W/m²");
        if (result.Pm25Mean is double p25)
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"PM2.5: mean={p25:F1} [{result.Pm25Min:F1}…{result.Pm25Max:F1}] exceed>{pm25Threshold}={result.Pm25Exceedances}");
        if (result.Pm10Mean is double p10)
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"PM10: mean={p10:F1} exceed>{pm10Threshold}={result.Pm10Exceedances}");
        if (result.No2Mean is double n) sb.AppendLine(CultureInfo.InvariantCulture, $"NO2 mean={n:F2}");
        if (result.Co2Mean is double c) sb.AppendLine(CultureInfo.InvariantCulture, $"CO2 mean={c:F0}");
        foreach (var h in result.Hotspots.Take(5))
            sb.AppendLine(CultureInfo.InvariantCulture, $"hotspot {h.Metric}={h.Value:F2} @ ({h.X:F5},{h.Y:F5})");

        result.ReportText = sb.ToString();
        result.Summary = Summarize(result, stream);
        return result;
    }

    public static DroneSensorStream CreateSyntheticDemo()
    {
        var stream = new DroneSensorStream
        {
            DisplayName = "synthetic AQ+lux",
            Kind = DroneAuxiliarySensorKind.AirQuality,
            SourcePath = "synthetic://sensors"
        };
        var rng = new Random(7);
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-20);
        for (int i = 0; i < 40; i++)
        {
            double f = i / 39.0;
            stream.Samples.Add(new DroneSensorSample
            {
                Time = t0.AddSeconds(i * 30),
                X = 100 + f * 80,
                Y = 200 + Math.Sin(f * Math.PI) * 30,
                Z = 80,
                Lux = 40_000 + rng.NextDouble() * 20_000 - (f > 0.7 ? 25_000 : 0),
                IrradianceWm2 = 700 + rng.NextDouble() * 200,
                Pm25 = 8 + f * 30 + rng.NextDouble() * 4,
                Pm10 = 12 + f * 40 + rng.NextDouble() * 5,
                No2 = 10 + rng.NextDouble() * 8,
                Co2 = 420 + rng.NextDouble() * 40,
                Source = "synthetic"
            });
        }
        return stream;
    }

    private static string Summarize(DroneSensorStreamAnalysis a, DroneSensorStream stream)
    {
        var parts = new List<string> { $"{a.SampleCount} próbek" };
        if (a.LuxMean is double lx) parts.Add($"lux̄={lx:F0}");
        if (a.Pm25Mean is double p) parts.Add($"PM2.5̄={p:F1} (>{a.Pm25Threshold}:{a.Pm25Exceedances})");
        if (a.Pm10Exceedances > 0) parts.Add($"PM10 exceed={a.Pm10Exceedances}");
        return $"{stream.Kind}: " + string.Join(" · ", parts);
    }

    private static void InferKind(DroneSensorStream stream)
    {
        bool aq = stream.Samples.Any(s =>
            s.Pm25 is not null || s.Pm10 is not null || s.No2 is not null || s.O3 is not null
            || s.Co2 is not null || s.So2 is not null || s.Voc is not null);
        bool lux = stream.Samples.Any(s => s.Lux is not null || s.IrradianceWm2 is not null);
        if (aq && lux) stream.Kind = DroneAuxiliarySensorKind.AirQuality;
        else if (aq) stream.Kind = DroneAuxiliarySensorKind.AirQuality;
        else if (lux) stream.Kind = DroneAuxiliarySensorKind.LightIntensity;
        else stream.Kind = DroneAuxiliarySensorKind.Unknown;
    }

    private static void ParseCsv(string text, DroneSensorStream stream)
    {
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2) return;
        string[] header = SplitCsv(lines[0]).Select(h => h.Trim().ToLowerInvariant()).ToArray();
        int Idx(params string[] names)
        {
            for (int i = 0; i < header.Length; i++)
                if (names.Any(n => header[i] == n || header[i].Contains(n, StringComparison.Ordinal)))
                    return i;
            return -1;
        }

        int iTime = Idx("time", "timestamp", "utc");
        int iLat = Idx("lat", "latitude");
        int iLon = Idx("lon", "lng", "longitude");
        int iAlt = Idx("alt", "altitude", "height");
        int iX = Idx("x", "easting");
        int iY = Idx("y", "northing");
        int iLux = Idx("lux", "illuminance");
        int iIrr = Idx("irradiance", "wm2", "w/m");
        int iPm25 = Idx("pm2.5", "pm25", "pm_2_5");
        int iPm10 = Idx("pm10", "pm_10");
        int iNo2 = Idx("no2");
        int iO3 = Idx("o3", "ozone");
        int iCo2 = Idx("co2");
        int iSo2 = Idx("so2");
        int iVoc = Idx("voc", "tvoc");

        for (int li = 1; li < lines.Length; li++)
        {
            string[] cols = SplitCsv(lines[li]);
            if (cols.Length == 0) continue;
            var s = new DroneSensorSample { Source = stream.SourcePath };
            if (iTime >= 0 && iTime < cols.Length && DateTimeOffset.TryParse(cols[iTime], CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var t))
                s.Time = t;
            s.LatitudeDeg = ReadD(cols, iLat);
            s.LongitudeDeg = ReadD(cols, iLon);
            s.AltitudeM = ReadD(cols, iAlt);
            s.X = ReadD(cols, iX);
            s.Y = ReadD(cols, iY);
            s.Lux = ReadD(cols, iLux);
            s.IrradianceWm2 = ReadD(cols, iIrr);
            s.Pm25 = ReadD(cols, iPm25);
            s.Pm10 = ReadD(cols, iPm10);
            s.No2 = ReadD(cols, iNo2);
            s.O3 = ReadD(cols, iO3);
            s.Co2 = ReadD(cols, iCo2);
            s.So2 = ReadD(cols, iSo2);
            s.Voc = ReadD(cols, iVoc);
            if (s.Lux is null && s.Pm25 is null && s.Pm10 is null && s.IrradianceWm2 is null
                && s.No2 is null && s.Co2 is null)
                continue;
            stream.Samples.Add(s);
        }
    }

    private static void ParseJson(string text, DroneSensorStream stream)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        JsonElement arr;
        if (root.ValueKind == JsonValueKind.Array) arr = root;
        else if (root.TryGetProperty("samples", out arr) || root.TryGetProperty("sensors", out arr)
                 || root.TryGetProperty("data", out arr) || root.TryGetProperty("readings", out arr))
        { }
        else
        {
            // pojedynczy obiekt misji z polami AQ
            TryAddJsonSample(root, stream);
            return;
        }

        if (arr.ValueKind != JsonValueKind.Array) return;
        foreach (var el in arr.EnumerateArray())
            TryAddJsonSample(el, stream);
    }

    private static void TryAddJsonSample(JsonElement el, DroneSensorStream stream)
    {
        if (el.ValueKind != JsonValueKind.Object) return;
        var s = new DroneSensorSample { Source = stream.SourcePath };
        s.Lux = GetNum(el, "lux", "illuminance");
        s.IrradianceWm2 = GetNum(el, "irradiance", "irradiance_wm2", "wm2");
        s.Pm25 = GetNum(el, "pm2.5", "pm25", "PM2_5");
        s.Pm10 = GetNum(el, "pm10", "PM10");
        s.No2 = GetNum(el, "no2", "NO2");
        s.O3 = GetNum(el, "o3", "O3");
        s.Co2 = GetNum(el, "co2", "CO2");
        s.So2 = GetNum(el, "so2", "SO2");
        s.Voc = GetNum(el, "voc", "tvoc");
        s.LatitudeDeg = GetNum(el, "lat", "latitude");
        s.LongitudeDeg = GetNum(el, "lon", "lng", "longitude");
        s.AltitudeM = GetNum(el, "alt", "altitude");
        s.X = GetNum(el, "x", "easting");
        s.Y = GetNum(el, "y", "northing");
        if (TryGetString(el, out string? ts, "time", "timestamp")
            && DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t))
            s.Time = t;

        string? type = null;
        if (TryGetString(el, out type, "type", "sensor", "kind")
            && type is not null
            && type.Contains("air", StringComparison.OrdinalIgnoreCase))
        {
            // ok
        }

        if (s.Lux is null && s.Pm25 is null && s.Pm10 is null && s.IrradianceWm2 is null
            && s.No2 is null && s.Co2 is null && s.O3 is null)
            return;
        stream.Samples.Add(s);
    }

    private static double? GetNum(JsonElement el, params string[] names)
    {
        foreach (string name in names)
        {
            if (!el.TryGetProperty(name, out var p)) continue;
            if (p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out double d)) return d;
            if (p.ValueKind == JsonValueKind.String
                && double.TryParse(p.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                return d;
        }
        // case-insensitive walk
        foreach (var prop in el.EnumerateObject())
        {
            foreach (string name in names)
            {
                if (!prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out double d))
                    return d;
            }
        }
        return null;
    }

    private static bool TryGetString(JsonElement el, out string? value, params string[] names)
    {
        value = null;
        foreach (string name in names)
        {
            if (el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String)
            {
                value = p.GetString();
                return !string.IsNullOrWhiteSpace(value);
            }
        }
        return false;
    }

    private static double? ReadD(string[] cols, int idx)
    {
        if (idx < 0 || idx >= cols.Length) return null;
        if (double.TryParse(cols[idx].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            return d;
        return null;
    }

    private static string[] SplitCsv(string line)
    {
        // prosty CSV (bez zagnieżdżonych cudzysłowów złożonych)
        if (!line.Contains('"'))
            return line.Split(',', ';');
        var list = new List<string>();
        var sb = new StringBuilder();
        bool q = false;
        foreach (char c in line)
        {
            if (c == '"') { q = !q; continue; }
            if (!q && (c == ',' || c == ';'))
            {
                list.Add(sb.ToString());
                sb.Clear();
                continue;
            }
            sb.Append(c);
        }
        list.Add(sb.ToString());
        return list.ToArray();
    }
}
