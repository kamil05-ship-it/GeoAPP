using System;
using System.Collections.Generic;
using System.Globalization;
using GeoAPP.Models;

namespace GeoAPP.Services;

/// <summary>
/// Heuristic CRS / PUWG 2000 zone detection from surveying X(northing)/Y(easting).
/// </summary>
public static class CrsAutoDetectService
{
    public sealed record DetectionResult(
        CoordinateSystemOption? SuggestedCrs,
        int? SuggestedPuwg2000Zone,
        string Summary,
        double Confidence,
        IReadOnlyList<string> Notes);

    public sealed record ZoneCheckResult(
        bool IsMismatch,
        int? DetectedZone,
        CoordinateSystemOption? SuggestedCrs,
        string Message);

    private static readonly (int Zone, int Epsg, string Code, string Name)[] Puwg2000Zones =
    [
        (5, 2176, "EPSG:2176", "PL-2000 strefa 5"),
        (6, 2177, "EPSG:2177", "PL-2000 strefa 6"),
        (7, 2178, "EPSG:2178", "PL-2000 strefa 7"),
        (8, 2179, "EPSG:2179", "PL-2000 strefa 8")
    ];

    public static DetectionResult DetectFromCoordinates(
        IEnumerable<(double X, double Y)> coordinates)
    {
        var samples = new List<(double X, double Y)>();
        foreach ((double x, double y) in coordinates)
        {
            if (double.IsFinite(x) && double.IsFinite(y))
                samples.Add((x, y));
        }

        if (samples.Count == 0)
        {
            return new DetectionResult(
                null, null,
                "Brak poprawnych współrzędnych do wykrycia układu.",
                0,
                ["Podaj X/Y punktów."]);
        }

        int geoVotes = 0;
        int pl1992Votes = 0;
        int webMercVotes = 0;
        var zoneVotes = new Dictionary<int, int>();
        var notes = new List<string>();

        foreach ((double x, double y) in samples)
        {
            if (LooksGeographic(x, y))
            {
                geoVotes++;
                continue;
            }

            if (TryDetectPuwg2000Zone(y, x, out int zone))
            {
                zoneVotes[zone] = zoneVotes.GetValueOrDefault(zone) + 1;
                continue;
            }

            if (LooksPl1992(x, y))
            {
                pl1992Votes++;
                continue;
            }

            if (LooksWebMercator(x, y))
                webMercVotes++;
        }

        int total = samples.Count;
        int bestZone = 0;
        int bestZoneVotes = 0;
        foreach ((int zone, int votes) in zoneVotes)
        {
            if (votes > bestZoneVotes)
            {
                bestZoneVotes = votes;
                bestZone = zone;
            }
        }

        if (bestZoneVotes > 0 && bestZoneVotes >= geoVotes && bestZoneVotes >= pl1992Votes &&
            bestZoneVotes >= webMercVotes)
        {
            CoordinateSystemOption crs = CrsForPuwgZone(bestZone)!;
            double confidence = bestZoneVotes / (double)total;
            if (zoneVotes.Count > 1)
                notes.Add("Wykryto punkty z więcej niż jednej strefy PL-2000 — dominuje większość.");

            notes.Add($"Y w zakresie strefy {bestZone} (fałszywy wschód {bestZone}xxxxxx).");
            return new DetectionResult(
                crs,
                bestZone,
                $"Wykryto {crs.DisplayName} ({bestZoneVotes}/{total}).",
                confidence,
                notes);
        }

        if (geoVotes >= pl1992Votes && geoVotes >= webMercVotes && geoVotes > 0)
        {
            CoordinateSystemOption crs = CoordinateReferenceCatalog.FindCrs("EPSG:4326");
            return new DetectionResult(
                crs,
                null,
                $"Wykryto układ geograficzny WGS 84 ({geoVotes}/{total}).",
                geoVotes / (double)total,
                ["X≈φ, Y≈λ w zakresie Polski."]);
        }

        if (pl1992Votes >= webMercVotes && pl1992Votes > 0)
        {
            CoordinateSystemOption crs = CoordinateReferenceCatalog.FindCrs("EPSG:2180");
            return new DetectionResult(
                crs,
                null,
                $"Wykryto PL-1992 / EPSG:2180 ({pl1992Votes}/{total}).",
                pl1992Votes / (double)total,
                ["X/Y w typowym zakresie PL-1992 (~1e5–9e5)."]);
        }

        if (webMercVotes > 0)
        {
            CoordinateSystemOption crs = CoordinateReferenceCatalog.FindCrs("EPSG:3857");
            return new DetectionResult(
                crs,
                null,
                $"Wykryto Web Mercator / EPSG:3857 ({webMercVotes}/{total}).",
                webMercVotes / (double)total,
                ["Współrzędne wyglądają na metry Web Mercator."]);
        }

        return new DetectionResult(
            null,
            null,
            "Nie udało się jednoznacznie wykryć układu.",
            0,
            ["Sprawdź ręcznie układ źródłowy."]);
    }

    public static DetectionResult DetectFromSurveyPoints(IEnumerable<SurveyPoint> points)
    {
        var coords = new List<(double X, double Y)>();
        foreach (SurveyPoint point in points)
        {
            if (TryParse(point.X, out double x) && TryParse(point.Y, out double y))
                coords.Add((x, y));
        }

        return DetectFromCoordinates(coords);
    }

    /// <summary>
    /// When user selected a PL-2000 zone, verify whether Y implies another zone.
    /// </summary>
    public static ZoneCheckResult CheckPuwg2000Zone(
        int selectedEpsg,
        IEnumerable<(double X, double Y)> coordinates)
    {
        int? selectedZone = ZoneFromEpsg(selectedEpsg);
        if (selectedZone is null)
            return new ZoneCheckResult(false, null, null, "");

        var zoneVotes = new Dictionary<int, int>();
        int considered = 0;
        foreach ((double x, double y) in coordinates)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y))
                continue;
            if (!TryDetectPuwg2000Zone(y, x, out int zone))
                continue;
            considered++;
            zoneVotes[zone] = zoneVotes.GetValueOrDefault(zone) + 1;
        }

        if (considered == 0)
            return new ZoneCheckResult(false, null, null, "");

        int detectedZone = 0;
        int bestVotes = 0;
        foreach ((int zone, int votes) in zoneVotes)
        {
            if (votes > bestVotes)
            {
                bestVotes = votes;
                detectedZone = zone;
            }
        }

        if (detectedZone == selectedZone.Value)
        {
            return new ZoneCheckResult(
                false,
                detectedZone,
                CrsForPuwgZone(detectedZone),
                $"Strefa PL-2000 zgodna: {detectedZone}.");
        }

        CoordinateSystemOption? suggested = CrsForPuwgZone(detectedZone);
        string message = suggested is null
            ? $"Wybrano strefę {selectedZone}, a współrzędne wskazują strefę {detectedZone}."
            : $"Wybrano strefę {selectedZone}, a Y wskazuje strefę {detectedZone} ({suggested.DisplayName}).";

        return new ZoneCheckResult(true, detectedZone, suggested, message);
    }

    public static ZoneCheckResult CheckPuwg2000Zone(
        int selectedEpsg,
        IEnumerable<SurveyPoint> points)
    {
        var coords = new List<(double X, double Y)>();
        foreach (SurveyPoint point in points)
        {
            if (TryParse(point.X, out double x) && TryParse(point.Y, out double y))
                coords.Add((x, y));
        }

        return CheckPuwg2000Zone(selectedEpsg, coords);
    }

    public static bool TryDetectPuwg2000Zone(double yEasting, double xNorthing, out int zone)
    {
        zone = 0;
        // PL-2000 false easting embeds zone digit in millions; northing ~5.4e6–6.2e6 for Poland.
        if (xNorthing is < 5_200_000 or > 6_400_000)
            return false;

        int digit = (int)Math.Floor(yEasting / 1_000_000.0);
        if (digit is < 5 or > 8)
            return false;

        // Easting residual around false easting ±500 km (zone width ~3°).
        double residual = yEasting - digit * 1_000_000.0 - 500_000.0;
        if (Math.Abs(residual) > 520_000)
            return false;

        zone = digit;
        return true;
    }

    public static int? ZoneFromEpsg(int epsg) => epsg switch
    {
        2176 => 5,
        2177 => 6,
        2178 => 7,
        2179 => 8,
        _ => null
    };

    public static CoordinateSystemOption? CrsForPuwgZone(int zone)
    {
        foreach ((int z, int epsg, string code, string name) in Puwg2000Zones)
        {
            if (z == zone)
                return new CoordinateSystemOption(code, name, epsg);
        }

        return null;
    }

    public static bool LooksGeographic(double x, double y) =>
        x is >= 48.5 and <= 55.5 && y is >= 13.5 and <= 25.5;

    public static bool LooksPl1992(double x, double y) =>
        x is >= 80_000 and <= 950_000 &&
        y is >= 80_000 and <= 950_000;

    public static bool LooksWebMercator(double x, double y) =>
        // Surveying order X=northing, Y=easting — rough Poland bbox in EPSG:3857.
        x is >= 6_200_000 and <= 7_400_000 &&
        y is >= 1_500_000 and <= 2_900_000;

    private static bool TryParse(string? value, out double number)
    {
        number = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        string normalized = value.Trim();
        if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
            double.IsFinite(number))
            return true;

        // Accept PL comma decimal without requiring LocalizationService settings.
        if (normalized.Contains(',') && !normalized.Contains('.'))
        {
            normalized = normalized.Replace(',', '.');
            return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
                   double.IsFinite(number);
        }

        return false;
    }
}
