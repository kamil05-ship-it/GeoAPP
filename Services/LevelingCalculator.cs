using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>Niwelacja geometryczna: ciąg ze stanowiskami BS/FS + wyrównanie proporcjonalne do odległości.</summary>
public static class LevelingCalculator
{
    public readonly record struct Sight(
        string FromStation,
        string ToPoint,
        double Backsight,
        double Foresight,
        double DistanceMeters);

    public readonly record struct StationHeight(string Point, double H, double Correction, bool IsFixed);

    public readonly record struct Result(
        IReadOnlyList<StationHeight> Heights,
        double SumDeltaH,
        double Misclosure,
        double AdjustedMisclosure,
        double TotalDistance,
        string Summary,
        string Protocol);

    /// <summary>
    /// Oblicza ciąg niwelacyjny. Pierwszy punkt (start) ma znaną H.
    /// Przy <paramref name="endHeight"/> wyrównuje domknięcie proporcjonalnie do długości celowych.
    /// </summary>
    public static Result Calculate(
        string startPoint,
        double startHeight,
        IReadOnlyList<Sight> sights,
        string? endPoint = null,
        double? endHeight = null)
    {
        if (sights.Count == 0)
            throw new ArgumentException("Brak odczytów niwelacyjnych.");
        if (!double.IsFinite(startHeight))
            throw new ArgumentException("Wysokość początkowa jest nieprawidłowa.");

        var order = new List<string> { startPoint };
        var rawDelta = new Dictionary<string, double>(StringComparer.Ordinal) { [startPoint] = 0 };
        var distToPoint = new Dictionary<string, double>(StringComparer.Ordinal) { [startPoint] = 0 };
        double cumulativeDist = 0;
        double sumDh = 0;
        string current = startPoint;
        double currentH = startHeight;

        var protocol = new StringBuilder();
        protocol.AppendLine("Protokół niwelacji geometrycznej");
        protocol.AppendLine($"Start: {startPoint}  H={startHeight:F4} m");
        protocol.AppendLine("Stanowisko | Cel | BS | FS | ΔH | H | d");

        foreach (Sight sight in sights)
        {
            if (!(sight.DistanceMeters > 0) || !double.IsFinite(sight.Backsight) || !double.IsFinite(sight.Foresight))
                throw new ArgumentException(
                    $"Odczyt {sight.FromStation}→{sight.ToPoint}: BS/FS i odległość muszą być poprawne (d>0).");

            double dh = sight.Backsight - sight.Foresight;
            cumulativeDist += sight.DistanceMeters;
            sumDh += dh;
            currentH += dh;
            current = sight.ToPoint;
            order.Add(current);
            rawDelta[current] = currentH - startHeight;
            distToPoint[current] = cumulativeDist;

            protocol.AppendLine(
                $"{sight.FromStation} | {sight.ToPoint} | {sight.Backsight:F4} | {sight.Foresight:F4} | " +
                $"{dh:F4} | {currentH:F4} | {sight.DistanceMeters:F2}");
        }

        double misclosure = 0;
        bool closed = endPoint is not null && endHeight is not null;
        if (closed)
        {
            if (!string.Equals(current, endPoint, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"Koniec ciągu ({current}) ≠ punkt końcowy ({endPoint}).");
            misclosure = currentH - endHeight!.Value;
        }

        var heights = new List<StationHeight>();
        heights.Add(new StationHeight(startPoint, startHeight, 0, IsFixed: true));

        foreach (string point in order.Skip(1).Distinct(StringComparer.Ordinal))
        {
            double rawH = startHeight + rawDelta[point];
            double corr = 0;
            if (closed && cumulativeDist > 1e-9)
                corr = -misclosure * (distToPoint[point] / cumulativeDist);
            double h = rawH + corr;
            bool isEnd = closed && string.Equals(point, endPoint, StringComparison.Ordinal);
            heights.Add(new StationHeight(point, isEnd ? endHeight!.Value : h, corr, isEnd));
        }

        string summary = closed
            ? $"Niwelacja zamknięta — f_h={misclosure * 1000:F2} mm, L={cumulativeDist:F1} m, n={sights.Count}"
            : $"Niwelacja otwarta — ΣΔH={sumDh:F4} m, L={cumulativeDist:F1} m, n={sights.Count}";

        protocol.AppendLine(summary);
        if (closed)
            protocol.AppendLine($"Wyrównanie proporcjonalne do odległości (f_h rozłożone na L={cumulativeDist:F2} m).");

        return new Result(
            heights, sumDh, misclosure, closed ? 0 : misclosure, cumulativeDist, summary, protocol.ToString());
    }
}
