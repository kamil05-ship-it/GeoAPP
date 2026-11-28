using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Uproszczony odczyt plików obserwacyjnych RINEX 2.x / 3.x (nagłówek + epoki).
/// Wystarczający do importu pomiaru statycznego i dopasowania czasu ASG-EUPOS.
/// </summary>
public static class RinexObservationReader
{
    public sealed record Header(
        string Version,
        string MarkerName,
        string MarkerNumber,
        string ReceiverType,
        string AntennaType,
        double? ApproxX,
        double? ApproxY,
        double? ApproxZ,
        DateTimeOffset? FirstObs,
        DateTimeOffset? LastObs,
        IReadOnlyList<string> ObservationTypes);

    public sealed record Epoch(
        DateTimeOffset Time,
        int SatelliteCount,
        IReadOnlyList<string> Satellites,
        bool IsPowerFailure);

    public sealed record File(
        string Path,
        Header Header,
        IReadOnlyList<Epoch> Epochs);

    public static File Read(string path, int maxEpochs = 50_000)
    {
        using var stream = System.IO.File.OpenRead(path);
        using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: true);
        return Read(reader, path, maxEpochs);
    }

    public static File Read(TextReader reader, string path = "", int maxEpochs = 50_000)
    {
        var lines = new List<string>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
            lines.Add(line);

        int endHeader = lines.FindIndex(l =>
            l.Length >= 60 && l.AsSpan(60).Trim().StartsWith("END OF HEADER", StringComparison.Ordinal));
        if (endHeader < 0)
            throw new InvalidOperationException("Brak END OF HEADER — to nie wygląda na plik RINEX Observation.");

        Header header = ParseHeader(lines.Take(endHeader + 1).ToList());
        bool isRinex3 = header.Version.StartsWith('3') || header.Version.StartsWith("3.");

        var epochs = new List<Epoch>();
        int i = endHeader + 1;
        while (i < lines.Count && epochs.Count < maxEpochs)
        {
            string epochLine = lines[i];
            if (string.IsNullOrWhiteSpace(epochLine))
            {
                i++;
                continue;
            }

            if (isRinex3)
            {
                if (!TryParseRinex3Epoch(epochLine, out DateTimeOffset time, out int satCount, out bool powerFail))
                {
                    i++;
                    continue;
                }

                var sats = new List<string>(satCount);
                int consumed = 0;
                int row = i + 1;
                while (consumed < satCount && row < lines.Count)
                {
                    string satLine = lines[row];
                    if (satLine.Length >= 3)
                        sats.Add(satLine.Substring(0, 3).Trim());
                    // RINEX 3: jeden satelita = jedna (lub więcej) linia obserwacji
                    row++;
                    consumed++;
                }

                epochs.Add(new Epoch(time, satCount, sats, powerFail));
                i = row;
            }
            else
            {
                if (!TryParseRinex2Epoch(epochLine, out DateTimeOffset time, out int satCount, out bool powerFail, out List<string> satsOnHeader))
                {
                    i++;
                    continue;
                }

                var sats = new List<string>(satsOnHeader);
                int headerExtra = Math.Max(0, (satCount - 1) / 12); // kontynuacje listy PRN
                int obsTypes = Math.Max(1, header.ObservationTypes.Count);
                int linesPerSat = (obsTypes + 4) / 5; // RINEX 2: 5 obs / linia
                int dataStart = i + 1 + headerExtra;
                // Jeśli satelity nie zmieściły się w pierwszej linii — dopełnij
                for (int h = 1; h <= headerExtra && i + h < lines.Count; h++)
                    AppendRinex2Satellites(lines[i + h], sats);

                int dataEnd = dataStart + satCount * linesPerSat;
                epochs.Add(new Epoch(time, satCount, sats.Take(satCount).ToList(), powerFail));
                i = Math.Max(dataEnd, i + 1);
            }
        }

        return new File(path, header, epochs);
    }

    private static Header ParseHeader(IReadOnlyList<string> headerLines)
    {
        string version = "2.11";
        string markerName = "";
        string markerNumber = "";
        string receiverType = "";
        string antennaType = "";
        double? approxX = null, approxY = null, approxZ = null;
        DateTimeOffset? firstObs = null, lastObs = null;
        var obsTypes = new List<string>();

        foreach (string raw in headerLines)
        {
            string label = raw.Length >= 60 ? raw[60..].Trim() : "";
            string content = raw.Length >= 60 ? raw[..60] : raw;

            switch (label)
            {
                case "RINEX VERSION / TYPE":
                    version = content.Length >= 9 ? content[..9].Trim() : content.Trim();
                    break;
                case "MARKER NAME":
                    markerName = content.Trim();
                    break;
                case "MARKER NUMBER":
                    markerNumber = content.Trim();
                    break;
                case "REC # / TYPE / VERS":
                    receiverType = content.Length >= 40 ? content[20..40].Trim() : content.Trim();
                    break;
                case "ANT # / TYPE":
                    antennaType = content.Length >= 40 ? content[20..40].Trim() : content.Trim();
                    break;
                case "APPROX POSITION XYZ":
                    if (TryParseTriplet(content, out double x, out double y, out double z))
                    {
                        approxX = x;
                        approxY = y;
                        approxZ = z;
                    }
                    break;
                case "# / TYPES OF OBSERV":
                    ParseRinex2ObsTypes(content, headerLines, raw, obsTypes);
                    break;
                case "SYS / # / OBS TYPES":
                    // RINEX 3 — zbierz typy z pierwszej linii systemu
                    foreach (string token in content.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(2))
                    {
                        if (token.Length >= 2)
                            obsTypes.Add(token);
                    }
                    break;
                case "TIME OF FIRST OBS":
                    firstObs = TryParseHeaderTime(content);
                    break;
                case "TIME OF LAST OBS":
                    lastObs = TryParseHeaderTime(content);
                    break;
            }
        }

        return new Header(
            version, markerName, markerNumber, receiverType, antennaType,
            approxX, approxY, approxZ, firstObs, lastObs, obsTypes);
    }

    private static void ParseRinex2ObsTypes(
        string content,
        IReadOnlyList<string> headerLines,
        string currentRaw,
        List<string> obsTypes)
    {
        // Pierwsze 6 znaków = liczba typów
        if (!int.TryParse(content.AsSpan(0, Math.Min(6, content.Length)).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
            return;

        void AddFrom(string c)
        {
            for (int i = 6; i + 6 <= c.Length && obsTypes.Count < count; i += 6)
            {
                string t = c.Substring(i, 6).Trim();
                if (!string.IsNullOrEmpty(t))
                    obsTypes.Add(t);
            }
        }

        AddFrom(content);
        // kontynuacje w kolejnych liniach nagłówka (rzadkie)
        int idx = headerLines.ToList().FindIndex(l => ReferenceEquals(l, currentRaw) || l == currentRaw);
        for (int j = idx + 1; j < headerLines.Count && obsTypes.Count < count; j++)
        {
            string label = headerLines[j].Length >= 60 ? headerLines[j][60..].Trim() : "";
            if (label is not ("# / TYPES OF OBSERV" or ""))
                break;
            AddFrom(headerLines[j].Length >= 60 ? headerLines[j][..60] : headerLines[j]);
        }
    }

    private static bool TryParseTriplet(string content, out double x, out double y, out double z)
    {
        x = y = z = 0;
        string[] parts = content.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return false;
        return TryParseDouble(parts[0], out x) && TryParseDouble(parts[1], out y) && TryParseDouble(parts[2], out z);
    }

    private static DateTimeOffset? TryParseHeaderTime(string content)
    {
        string[] parts = content.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 6) return null;
        if (!int.TryParse(parts[0], out int year) ||
            !int.TryParse(parts[1], out int month) ||
            !int.TryParse(parts[2], out int day) ||
            !int.TryParse(parts[3], out int hour) ||
            !int.TryParse(parts[4], out int minute) ||
            !TryParseDouble(parts[5], out double second))
            return null;

        year = NormalizeYear(year);
        int sec = (int)Math.Floor(second);
        int ms = (int)Math.Round((second - sec) * 1000);
        try
        {
            return new DateTimeOffset(year, month, day, hour, minute, sec, ms, TimeSpan.Zero);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseRinex3Epoch(
        string line,
        out DateTimeOffset time,
        out int satCount,
        out bool powerFail)
    {
        time = default;
        satCount = 0;
        powerFail = false;
        if (line.Length < 32 || line[0] != '>')
            return false;

        // > YYYY MM DD HH MM SS.sssssss  E  NN
        string[] parts = line[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 8) return false;
        if (!int.TryParse(parts[0], out int year) ||
            !int.TryParse(parts[1], out int month) ||
            !int.TryParse(parts[2], out int day) ||
            !int.TryParse(parts[3], out int hour) ||
            !int.TryParse(parts[4], out int minute) ||
            !TryParseDouble(parts[5], out double second) ||
            !int.TryParse(parts[7], out satCount))
            return false;

        powerFail = parts.Length > 6 && parts[6] is "1" or "6";
        int sec = (int)Math.Floor(second);
        int ms = (int)Math.Round((second - sec) * 1000);
        try
        {
            time = new DateTimeOffset(year, month, day, hour, minute, sec, ms, TimeSpan.Zero);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryParseRinex2Epoch(
        string line,
        out DateTimeOffset time,
        out int satCount,
        out bool powerFail,
        out List<string> sats)
    {
        time = default;
        satCount = 0;
        powerFail = false;
        sats = [];
        if (line.Length < 32) return false;

        // yy mm dd hh mm ss.sssssss  E  NN satlist
        try
        {
            int year = int.Parse(line.AsSpan(1, 2).Trim(), CultureInfo.InvariantCulture);
            int month = int.Parse(line.AsSpan(4, 2).Trim(), CultureInfo.InvariantCulture);
            int day = int.Parse(line.AsSpan(7, 2).Trim(), CultureInfo.InvariantCulture);
            int hour = int.Parse(line.AsSpan(10, 2).Trim(), CultureInfo.InvariantCulture);
            int minute = int.Parse(line.AsSpan(13, 2).Trim(), CultureInfo.InvariantCulture);
            double second = double.Parse(line.AsSpan(15, 11).Trim(), CultureInfo.InvariantCulture);
            int flag = line.Length > 28 ? int.Parse(line.AsSpan(28, 1).Trim(), CultureInfo.InvariantCulture) : 0;
            satCount = int.Parse(line.AsSpan(29, 3).Trim(), CultureInfo.InvariantCulture);
            powerFail = flag is 1 or 6;
            year = NormalizeYear(year);
            int sec = (int)Math.Floor(second);
            int ms = (int)Math.Round((second - sec) * 1000);
            time = new DateTimeOffset(year, month, day, hour, minute, sec, ms, TimeSpan.Zero);
            AppendRinex2Satellites(line, sats);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void AppendRinex2Satellites(string line, List<string> sats)
    {
        // satelity zaczynają się od kolumny 32 (0-based)
        if (line.Length <= 32) return;
        string satPart = line[32..];
        for (int i = 0; i + 3 <= satPart.Length; i += 3)
        {
            string prn = satPart.Substring(i, 3).Trim();
            if (!string.IsNullOrEmpty(prn))
                sats.Add(prn);
        }
    }

    private static int NormalizeYear(int year)
    {
        if (year >= 100) return year;
        return year >= 80 ? 1900 + year : 2000 + year;
    }

    private static bool TryParseDouble(string text, out double value) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
