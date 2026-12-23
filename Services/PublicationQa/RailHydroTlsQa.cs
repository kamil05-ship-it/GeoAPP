using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.Monitoring;

namespace GeoAPP.Services.PublicationQa;

public static class RailHydroTlsQa
{
    public static string RailInputGate(PointCloudBuffer cloud, bool requireSharp)
    {
        bool classifiedRail = false;
        if (cloud.HasClassification)
        {
            for (int i = 0; i < cloud.Count; i++)
                if (cloud.Classification[i] == AsprsClassification.Rail) { classifiedRail = true; break; }
        }
        bool sharp = !requireSharp || PublicationQaReports.CloudLooksSharp(cloud, 0.35);
        if (!sharp)
            return "Detekcja szyn wstrzymana: najpierw ostrość i ciągłość, detekcja nie naprawia geometrii.";
        return classifiedRail
            ? "Wejście: chmura złożona + klasa Rail. Detekcja po geometrii."
            : "Wejście: chmura złożona (klasa Rail opcjonalna). Detekcja nie startuje jako naprawa geometrii.";
    }

    public sealed class RailContinuity
    {
        public int GapCount { get; init; }
        public int HeightJumpCount { get; init; }
        public string Summary { get; init; } = "";
    }

    public static RailContinuity MeasureContinuity(IReadOnlyList<(double s, double z)> railAlong)
    {
        int gaps = 0, jumps = 0;
        for (int i = 1; i < railAlong.Count; i++)
        {
            if (railAlong[i].s - railAlong[i - 1].s > 1.5) gaps++;
            if (Math.Abs(railAlong[i].z - railAlong[i - 1].z) > 0.08) jumps++;
        }
        return new RailContinuity
        {
            GapCount = gaps,
            HeightJumpCount = jumps,
            Summary = $"Ciągłość szyny: przerwy={gaps}, skoki H={jumps}"
        };
    }

    public sealed class TrackAxisGauge
    {
        public double MeanGaugeM { get; init; }
        public string Summary { get; init; } = "";
    }

    public static TrackAxisGauge AxisAndGauge(
        IReadOnlyList<(double x, double y)> left,
        IReadOnlyList<(double x, double y)> right)
    {
        int n = Math.Min(left.Count, right.Count);
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            double dx = right[i].x - left[i].x, dy = right[i].y - left[i].y;
            sum += Math.Sqrt(dx * dx + dy * dy);
        }
        double g = n > 0 ? sum / n : 0;
        return new TrackAxisGauge
        {
            MeanGaugeM = g,
            Summary = $"Oś toru z pary szyn; rozstaw średni {g:F3} m (n={n})."
        };
    }

    public static string CrossSection(double zLeft, double zRight) =>
        $"Przekrój: H lewa={zLeft:F3} m, prawa={zRight:F3} m, przechyłka={(zRight - zLeft) * 1000:F0} mm.";

    public static string TurnoutParallelism(double gaugeStart, double gaugeEnd) =>
        $"Rozjazd/łuk: rozstaw start={gaugeStart:F3} m, koniec={gaugeEnd:F3} m, Δ={Math.Abs(gaugeEnd - gaugeStart):F3} m.";

    public static string TrackParamReport(double gauge, int gaps, double heightJump) =>
        $"Parametr toru: rozstaw={gauge:F3} m, przerwy={gaps}, skok H={heightJump:F3} m (nie jedna ostrość chmury).";

    public static string ClearanceAndWireLayers(int clearanceHits, int wireHits) =>
        $"Warstwy kontroli: skrajnia n={clearanceHits}, przewód n={wireHits} (osobno od szyny).";

    public static int ClassifyWaterAndUnderMirror(PointCloudBuffer cloud, double waterZ)
    {
        cloud.EnableClassificationChannel();
        int n = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            double z = cloud.OriginZ + cloud.Z[i];
            if (z <= waterZ + 0.05)
            {
                cloud.SetClassification(i, AsprsClassification.Water);
                n++;
            }
        }
        return n;
    }

    public static bool DtmUsesPoint(byte cls) => cls != AsprsClassification.Water && cls != AsprsClassification.LowPointNoise;

    public static string HydroProductLabel(string kind) => kind switch
    {
        "bank" => "Produkt: brzeg (nie sama nazwa „chmura łodzi”).",
        "bottom" => "Produkt: dno (interpolacja sondowań).",
        "fusion" => "Produkt: fuzja brzeg+dno.",
        _ => "Produkt hydro: podaj brzeg / dno / fuzję."
    };

    public static string ShorelineSource(string source) =>
        source.Equals("ortho", StringComparison.OrdinalIgnoreCase)
            ? "Linia brzegowa: źródło ortofoto."
            : "Linia brzegowa: źródło MLS/chmura.";

    public static string BankImagePoseMode(bool gnssWeak) =>
        gnssWeak
            ? "Tryb pozy: obraz brzegu (GNSS oznaczony jako słaby)."
            : "Tryb pozy: GNSS.";

    public static double[,] InterpolateBottom(IReadOnlyList<(double x, double y, double z)> soundings, string method, int n = 8)
    {
        var grid = new double[n, n];
        for (int r = 0; r < n; r++)
        for (int c = 0; c < n; c++)
        {
            double x = c, y = r;
            if (method.Equals("IDW", StringComparison.OrdinalIgnoreCase))
            {
                double num = 0, den = 0;
                foreach (var s in soundings)
                {
                    double d2 = (s.x - x) * (s.x - x) + (s.y - y) * (s.y - y) + 1e-6;
                    double w = 1.0 / d2;
                    num += w * s.z; den += w;
                }
                grid[r, c] = den > 0 ? num / den : 0;
            }
            else
            {
                // nearest
                double best = double.PositiveInfinity, z = 0;
                foreach (var s in soundings)
                {
                    double d2 = (s.x - x) * (s.x - x) + (s.y - y) * (s.y - y);
                    if (d2 < best) { best = d2; z = s.z; }
                }
                grid[r, c] = z;
            }
        }
        return grid;
    }

    public static string BottomInterpReport(string method) =>
        $"Interpolacja dna: metoda={method} (wybór w raporcie).";

    public static string BottomPhotoRefusal(bool refractionCorrected) =>
        refractionCorrected
            ? "Fotogrametria dna: tor z poprawką załamania."
            : "Odmowa produktu dna ze zdjęć bez poprawek załamania.";

    public static string SfmWithoutGcpNotShoreTruth() =>
        "SfM bez GCP nie jest wzorcem brzegu (maska wody na orto nie zastępuje osnowy).";

    public sealed class TlsScannerCard
    {
        public string Declaration { get; init; } = "";
        public string Serial { get; init; } = "";
        public string CheckDate { get; init; } = "";
        public string KnownObjectResult { get; init; } = "";
        public string Summary { get; init; } = "";
    }

    public static TlsScannerCard BuildTlsCard(string declaration, string serial, string date, string result) =>
        new()
        {
            Declaration = declaration,
            Serial = serial,
            CheckDate = date,
            KnownObjectResult = result,
            Summary = $"Karta TLS: deklaracja={declaration}; egzemplarz={serial}; data={date}; znany obiekt={result}"
        };

    public static string StationPlanReport(int stations, double overlapPct, double density) =>
        $"Plan stanowisk: n={stations}, zakładka={overlapPct:F0}%, gęstość oczekiwana={density:F0} pkt/m² (przed importem).";

    public static string IncidenceWarning(double incidenceDeg, double thresholdDeg = 70) =>
        incidenceDeg > thresholdDeg
            ? $"Ostry kąt padania {incidenceDeg:F0}° > {thresholdDeg:F0}° — ostrzeżenie."
            : $"Kąt padania {incidenceDeg:F0}° w zakresie.";

    public enum EpochMetric { DeltaH, C2C, C2M, M3C2 }

    public static string EpochMetricReport(EpochMetric metric, double scannerSigmaM, double measuredM)
    {
        bool motion = Math.Abs(measuredM) > 3 * Math.Max(1e-4, scannerSigmaM);
        return $"Epoki: miara={metric}; próg z karty σ={scannerSigmaM:F3} m; wartość={measuredM:F3} m; " +
               (motion ? "powyżej szumu — możliwy ruch." : "w granicach szumu skanera.");
    }

    public static string PlaneCalibObservability(string scannerType, int planeCount)
    {
        bool panoramic = scannerType.Contains("panoram", StringComparison.OrdinalIgnoreCase)
                         || scannerType.Contains("BLK", StringComparison.OrdinalIgnoreCase);
        string model = panoramic ? "panoramiczny" : "hybrydowy";
        string obs = planeCount >= 3
            ? "kąty i zasięg obserwowalne"
            : "za mało płaszczyzn — część parametrów nieobserwowalna";
        return $"Kalibracja TLS ({model}): płaszczyzny={planeCount}; {obs}.";
    }

    public static string ErrorModelForType(string scannerType) =>
        scannerType.Contains("hybr", StringComparison.OrdinalIgnoreCase)
            ? "Model błędów: TLS hybrydowy (kamera+lidar) — inne parametry niż panoramiczny."
            : "Model błędów: TLS panoramiczny.";
}
