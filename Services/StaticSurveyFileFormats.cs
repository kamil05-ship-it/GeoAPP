using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Formaty pomocnicze Statyki: wektory bazowe CSV oraz skrót opisu produktów ASG-EUPOS.
/// </summary>
public static class StaticSurveyFileFormats
{
    public const string ExpectedFormatsDocument = """
        Oczekiwane formaty (Statyka v1):
        1) Pomiar statyczny rover — RINEX Observation 2.x / 3.x (.obs, .25o, .rnx).
        2) Dane ASG-EUPOS — RINEX Observation stacji referencyjnej z tego samego okna czasu
           (pobrany z ASG-EUPOS: OBS / VRS / stacja fizyczna) albo plik wektorów bazowych.
        3) Wektory bazowe (wynik post-processingu) — CSV/TXT:
           From;To;dX;dY;sigmaX;sigmaY
           (separator ; lub ,, dX/dY w metrach w układzie lokalnym / PL).
           Opcjonalnie kolumny dN;dE (traktowane jak dX;dY).
        """;

    public readonly record struct BaselineRow(
        string From,
        string To,
        double DeltaX,
        double DeltaY,
        double SigmaX,
        double SigmaY);

    public static IReadOnlyList<BaselineRow> ReadBaselineCsv(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return ReadBaselineCsv(reader);
    }

    public static IReadOnlyList<BaselineRow> ReadBaselineCsv(TextReader reader)
    {
        var rows = new List<BaselineRow>();
        string? line;
        bool headerSkipped = false;
        while ((line = reader.ReadLine()) is not null)
        {
            line = line.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                continue;

            char sep = line.Contains(';') ? ';' : ',';
            string[] parts = line.Split(sep);
            if (parts.Length < 4)
                continue;

            if (!headerSkipped && LooksLikeHeader(parts))
            {
                headerSkipped = true;
                continue;
            }

            headerSkipped = true;
            string from = parts[0].Trim();
            string to = parts[1].Trim();
            if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
                continue;

            if (!TryParse(parts[2], out double dx) || !TryParse(parts[3], out double dy))
                continue;

            double sx = parts.Length > 4 && TryParse(parts[4], out double s1) && s1 > 0 ? s1 : 0.01;
            double sy = parts.Length > 5 && TryParse(parts[5], out double s2) && s2 > 0 ? s2 : 0.01;
            rows.Add(new BaselineRow(from, to, dx, dy, sx, sy));
        }

        if (rows.Count == 0)
            throw new InvalidOperationException(
                "Nie znaleziono wektorów w pliku. Oczekiwany CSV: From;To;dX;dY;sigmaX;sigmaY");

        return rows;
    }

    public static string DescribeRinexOverlap(
        RinexObservationReader.File rover,
        RinexObservationReader.File reference)
    {
        DateTimeOffset? roverStart = rover.Header.FirstObs ?? rover.Epochs.FirstOrDefault()?.Time;
        DateTimeOffset? roverEnd = rover.Header.LastObs ?? rover.Epochs.LastOrDefault()?.Time;
        DateTimeOffset? refStart = reference.Header.FirstObs ?? reference.Epochs.FirstOrDefault()?.Time;
        DateTimeOffset? refEnd = reference.Header.LastObs ?? reference.Epochs.LastOrDefault()?.Time;

        if (roverStart is null || roverEnd is null || refStart is null || refEnd is null)
            return "Brak pełnych znaczników czasu — sprawdź nagłówki RINEX.";

        DateTimeOffset overlapStart = roverStart > refStart ? roverStart.Value : refStart.Value;
        DateTimeOffset overlapEnd = roverEnd < refEnd ? roverEnd.Value : refEnd.Value;
        if (overlapEnd <= overlapStart)
            return "Brak wspólnego okna czasu między roverem a ASG-EUPOS.";

        TimeSpan overlap = overlapEnd - overlapStart;
        int roverInWindow = rover.Epochs.Count(e => e.Time >= overlapStart && e.Time <= overlapEnd);
        int refInWindow = reference.Epochs.Count(e => e.Time >= overlapStart && e.Time <= overlapEnd);
        return $"Wspólne okno: {overlapStart:u} – {overlapEnd:u} ({overlap.TotalMinutes:F1} min); " +
               $"epoki rover={roverInWindow}, ASG={refInWindow}.";
    }

    private static bool LooksLikeHeader(string[] parts)
    {
        string joined = string.Join(' ', parts).ToLowerInvariant();
        return joined.Contains("from") || joined.Contains("od") ||
               joined.Contains("dx") || joined.Contains("dn") ||
               joined.Contains("punkt");
    }

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
