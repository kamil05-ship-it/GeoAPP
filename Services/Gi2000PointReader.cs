using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models;

namespace GeoAPP.Services;

public static class Gi2000PointReader
{
    public static IReadOnlyList<SurveyPoint> ReadPoints(string contents)
    {
        string[] lines = contents.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);
        char? separator = null;
        string[]? headers = null;
        int? version = null;
        int codeIndex = -1;
        int numberIndex = -1;
        int xIndex = -1;
        int yIndex = -1;
        int hIndex = -1;
        var points = new List<SurveyPoint>();

        for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            string line = lines[lineIndex].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#_SEPARATOR=", StringComparison.OrdinalIgnoreCase))
            {
                string separatorValue = line["#_SEPARATOR=".Length..].Trim();
                if (separatorValue.Length != 1)
                    throw InvalidLine(lineIndex, "deklaracja separatora musi zawierać jeden znak");
                separator = separatorValue[0];
                continue;
            }

            if (line.StartsWith("#_WERSJA=", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(line["#_WERSJA=".Length..].Trim(), NumberStyles.None,
                        CultureInfo.InvariantCulture, out int parsedVersion))
                {
                    throw InvalidLine(lineIndex, "deklaracja wersji GI2000 jest nieprawidłowa");
                }
                version = parsedVersion;
                continue;
            }

            if (line.StartsWith("#PUNKTY_KAN", StringComparison.OrdinalIgnoreCase))
            {
                separator ??= ';';
                string headerLine = line["#PUNKTY_KAN".Length..].TrimStart('=', separator.Value, ' ', '\t');
                headers = headerLine.Split(separator.Value, StringSplitOptions.None)
                    .Select(header => header.Trim())
                    .ToArray();
                codeIndex = FindHeader(headers, "kod");
                numberIndex = FindHeader(headers, "dotychczasowy_numer", "numer", "nr");
                xIndex = FindHeader(headers, "x_w_ukl_biezacym", "x");
                yIndex = FindHeader(headers, "y_w_ukl_biezacym", "y");
                hIndex = FindHeader(headers, "h_w_ukl_biezacym", "h");
                if (numberIndex < 0 || xIndex < 0 || yIndex < 0)
                    throw InvalidLine(lineIndex, "nagłówek #PUNKTY_KAN nie zawiera wymaganych kolumn numeru, X i Y");
                continue;
            }

            if (line.StartsWith("#KONIEC", StringComparison.OrdinalIgnoreCase))
                break;
            if (line.StartsWith('#'))
                continue;
            if (headers is null || separator is null)
                throw InvalidLine(lineIndex, "rekord punktu wystąpił przed nagłówkiem #PUNKTY_KAN");

            string[] fields = line.Split(separator.Value, StringSplitOptions.None);
            int effectiveFieldCount = fields.Length;
            while (effectiveFieldCount > headers.Length && string.IsNullOrWhiteSpace(fields[effectiveFieldCount - 1]))
                effectiveFieldCount--;
            if (effectiveFieldCount < headers.Length)
                throw InvalidLine(lineIndex, $"rekord zawiera {effectiveFieldCount} pól, oczekiwano co najmniej {headers.Length}");

            string number = GetField(fields, numberIndex);
            string code = GetField(fields, codeIndex);
            string x = NormalizeCoordinate(GetField(fields, xIndex), lineIndex, "X");
            string y = NormalizeCoordinate(GetField(fields, yIndex), lineIndex, "Y");
            string h = hIndex < 0 || string.IsNullOrWhiteSpace(GetField(fields, hIndex))
                ? ""
                : NormalizeCoordinate(GetField(fields, hIndex), lineIndex, "H");
            if (string.IsNullOrWhiteSpace(number))
                throw InvalidLine(lineIndex, "brak dotychczasowego numeru punktu");

            points.Add(new SurveyPoint(number, x, y, h, code));
        }

        if (headers is null)
            throw new InvalidDataException("Plik nie zawiera sekcji #PUNKTY_KAN formatu GI2000.");
        if (version != 2000)
            throw new InvalidDataException("Plik nie deklaruje obsługiwanej wersji GI2000 (#_WERSJA=2000).");
        if (points.Count == 0)
            throw new InvalidDataException("W sekcji #PUNKTY_KAN nie znaleziono rekordów punktów.");

        return points;
    }

    private static int FindHeader(IEnumerable<string> headers, params string[] acceptedNames)
    {
        string[] normalizedAcceptedNames = acceptedNames.Select(NormalizeHeader).ToArray();
        return headers.Select((header, index) => (header, index))
            .Where(item => normalizedAcceptedNames.Contains(NormalizeHeader(item.header), StringComparer.Ordinal))
            .Select(item => item.index)
            .DefaultIfEmpty(-1)
            .First();
    }

    private static string NormalizeHeader(string value) =>
        string.Concat(value.Replace('ł', 'l').Replace('Ł', 'L').Normalize(NormalizationForm.FormD)
            .Where(character => char.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark &&
                                char.IsLetterOrDigit(character)))
            .ToLowerInvariant();

    private static string GetField(string[] fields, int index) =>
        index < 0 || index >= fields.Length ? "" : fields[index].Trim();

    private static string NormalizeCoordinate(string value, int lineIndex, string column)
    {
        string normalized = value.Trim();
        if (normalized.Length == 0 ||
            normalized.Contains(',') && normalized.Contains('.') ||
            !double.TryParse(normalized.Replace(',', '.'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double coordinate) ||
            !double.IsFinite(coordinate))
        {
            throw InvalidLine(lineIndex, $"nieprawidłowa współrzędna {column}: „{value}”");
        }

        return coordinate.ToString("R", CultureInfo.InvariantCulture);
    }

    private static InvalidDataException InvalidLine(int lineIndex, string reason) =>
        new($"Błąd w wierszu {lineIndex + 1}: {reason}.");
}
