using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.PublicationQa;

public static class VehicleAlsUasQa
{
    public sealed class DriveImport
    {
        public int LidarFrames { get; init; }
        public int ImuSamples { get; init; }
        public int GnssSamples { get; init; }
        public int ImageCount { get; init; }
        public bool HasPoseTruth { get; init; }
        public string Summary { get; init; } = "";
    }

    public static DriveImport ImportSyntheticDrive(int lidar, int imu, int gnss, int images, bool poseTruth) =>
        new()
        {
            LidarFrames = lidar,
            ImuSamples = imu,
            GnssSamples = gnss,
            ImageCount = images,
            HasPoseTruth = poseTruth,
            Summary =
                $"Przejazd: lidar={lidar}, IMU={imu}, GNSS={gnss}, obraz={images}, wzorzec pozy={(poseTruth ? "tak" : "brak")}"
        };

    public static string TwoNumberReport(double trajErrorM, double facadeSharpnessM) =>
        $"Pojazd: błąd trajektorii={trajErrorM:F3} m · ostrość elewacji={facadeSharpnessM:F3} m (dwie liczby).";

    public sealed class GnssQuality
    {
        public int GapCount { get; init; }
        public int JumpCount { get; init; }
        public bool Degraded { get; init; }
        public bool SnapAllowed { get; init; }
        public string Summary { get; init; } = "";
    }

    public static GnssQuality EvaluateGnss(IReadOnlyList<GpsTrackSample> track)
    {
        int gaps = 0, jumps = 0;
        for (int i = 1; i < track.Count; i++)
        {
            double dt = track[i].TimeSeconds - track[i - 1].TimeSeconds;
            if (dt > 2.5) gaps++;
            double dx = (track[i].LongitudeDeg - track[i - 1].LongitudeDeg) * 111320.0
                        * Math.Cos(track[i].LatitudeDeg * Math.PI / 180.0);
            double dy = (track[i].LatitudeDeg - track[i - 1].LatitudeDeg) * 110540.0;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (dt > 1e-3 && d / dt > 40) jumps++;
            else if (d > 15) jumps++;
        }
        bool deg = gaps > 0 || jumps > 0;
        return new GnssQuality
        {
            GapCount = gaps,
            JumpCount = jumps,
            Degraded = deg,
            SnapAllowed = !deg && track.Count >= 3,
            Summary = deg
                ? $"GNSS zdegradowany: luki={gaps}, skoki={jumps}. Cichy snap zabroniony."
                : $"GNSS OK: n={track.Count}. Snap tylko przy znanej jakości."
        };
    }

    public static bool AllowSilentSnap(GnssQuality q) => q.SnapAllowed;

    public static string ClassificationOrderNote(bool cloudSharp) =>
        cloudSharp
            ? "Kolejność: ostra chmura, potem klasyfikacja."
            : "Klasyfikacja wstrzymana: chmura nieostra (etykieta nie naprawia krawędzi).";

    public sealed class AlsStripMeta
    {
        public int StripId { get; init; }
        public string Crs { get; init; } = "";
        public string Summary { get; init; } = "";
    }

    public static List<AlsStripMeta> KeepStripMetadata(PointCloudBuffer cloud, string crs)
    {
        var ids = new SortedSet<int>();
        if (cloud.HasStation && cloud.Station is not null)
        {
            for (int i = 0; i < cloud.Count; i++)
                ids.Add(cloud.Station[i]);
        }
        if (ids.Count == 0)
            return [new AlsStripMeta { StripId = -1, Crs = crs, Summary = "Brak id pasa — tryb chmury złożonej, nie zgadywać pasów z metadanych." }];
        return ids.Select(id => new AlsStripMeta
        {
            StripId = id,
            Crs = crs,
            Summary = $"Pas {id} · układ {crs}"
        }).ToList();
    }

    public static string AlsModeNote(bool hasStripsAndTrajectory) =>
        hasStripsAndTrajectory
            ? "ALS tryb A: pasy źródłowe + trajektoria (model pomiaru)."
            : "ALS tryb B: chmura już złożona — ICP na pasach wyciętych (jawny tryb).";

    public sealed class StripOverlapStats
    {
        public double DeltaZM { get; init; }
        public double DeltaXyM { get; init; }
        public string Summary { get; init; } = "";
    }

    public static StripOverlapStats OverlapStats(PointCloudBuffer a, PointCloudBuffer b)
    {
        double dz = PointCloudProcessingPipeline.EstimateGroundVerticalOffset(a, b);
        double dx = PointCloudProcessingPipeline.EstimateGroundAxisOffset(a, b, 0);
        double dy = PointCloudProcessingPipeline.EstimateGroundAxisOffset(a, b, 1);
        double dxy = Math.Sqrt(dx * dx + dy * dy);
        return new StripOverlapStats
        {
            DeltaZM = dz,
            DeltaXyM = dxy,
            Summary = $"Nachodzenie pasów: ΔZ={dz:F3} m, ΔXY={dxy:F3} m"
        };
    }

    public static string DensityMapBeforeDsm(PointCloudBuffer strip, double cellM = 1.0)
    {
        var d = PublicationQaReports.MeasureDensityAndCoverage(strip, cellM);
        string warn = d.HoleFraction > 0.15 ? " UWAGA: dziura — zakaz cichego wygładzenia." : "";
        return $"Mapa gęstości pasa: {d.MeanDensityPerM2:F0} pkt/m², luki {d.HoleFraction:P0}.{warn}";
    }

    public static string DtmFilterReport(string method, double cellM, double radiusM) =>
        $"DTM filtr={method}; komórka={cellM:F2} m; promień={radiusM:F1} m (parametry w raporcie produktu).";

    public static double HorizontalEdgeMeasure(PointCloudBuffer roof)
    {
        if (roof.Count < 8) return double.NaN;
        float minX = roof.X[0], maxX = roof.X[0];
        for (int i = 1; i < roof.Count; i++)
        {
            if (roof.X[i] < minX) minX = roof.X[i];
            if (roof.X[i] > maxX) maxX = roof.X[i];
        }
        return maxX - minX;
    }

    public static string PhotoVsLidarFlight(bool lidarPayload) =>
        lidarPayload
            ? "Nalot lidarowy UAS: osobny raport (wysokość, gęstość, boresight). Nie ten sam tor co ALS samolotu."
            : "Nalot zdjęciowy: orto/DSM ze zdjęć, osobny model błędów.";

    public static string LidarDensityVsHeight(double aglM, double densityPerM2) =>
        $"Gęstość lidarowa {densityPerM2:F0} pkt/m² przy AGL {aglM:F0} m; DTM z jawną rozdzielczością.";

    public static string ForestTrunkWarning(bool canopyOnly) =>
        canopyOnly
            ? "Las: brak punktów na pniu to ograniczenie widoku, nie błąd LIO."
            : "Pokrycie pni obecne.";

    public static double DetectStripLayering(PointCloudBuffer stripA, PointCloudBuffer stripB)
    {
        // Mean plane Z disagreement on overlap.
        double za = 0, zb = 0;
        int na = 0, nb = 0;
        for (int i = 0; i < stripA.Count; i++) { za += stripA.Z[i]; na++; }
        for (int i = 0; i < stripB.Count; i++) { zb += stripB.Z[i]; nb++; }
        if (na == 0 || nb == 0) return double.NaN;
        return Math.Abs(za / na - zb / nb);
    }

    public static string BoresightOnPlanes(int planeCount, double layeringM) =>
        planeCount >= 2
            ? $"Boresight na {planeCount} płaszczyznach czułych (rozwarstwienie {layeringM:F3} m), nie na całym nalocie z roślinnością."
            : "Za mało płaszczyzn obserwowalnych — nie estymować boresight na roślinności.";
}
