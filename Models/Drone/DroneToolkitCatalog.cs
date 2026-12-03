using System.Collections.Generic;

namespace GeoAPP.Models.Drone;

/// <summary>
/// Fala narzędzi Drony (fotogrametria) — poza Etapami A–K checklisty.
/// Własna C#; wzorce Metashape / ODM / Pix4D, nie port 1:1.
/// </summary>
public enum DroneToolId
{
    FlightAltitudeStats = 1,
    PerPhotoGsdEstimate = 2,
    FootprintConvexHull = 3,
    HeadingContinuityCheck = 4,
    PhotoIntervalStats = 5,
    GnssQualitySummary = 6,
    DisableOutsideAabb = 7,
    CameraModelGroupReport = 8,
    ExportCamerasBundler = 9,
    ExportCamerasOdm = 10,
    ScaleBarFromTwoGcps = 11,
    MarkerProjectionTable = 12,
    OptimizeCamerasGcpWeights = 13,
    DemHoleFillRatio = 14,
    ContourIntervalSuggest = 15,
    StockpileVolumeAabb = 16,
    TwoFlightDsmDiff = 17,
    RegionCropSession = 18,
    FlightPlanGsdPolish = 19,
    ThermalBandNote = 20,
    MsIndexBatchSummary = 21,
    OrthoCutlineFootprints = 22,
    TiePointImageCountFilter = 23,
    CameraCalibChartsTxt = 24,
}

public sealed record DroneToolEntry(DroneToolId Id, string Name, string Tip);

public static class DroneToolkitCatalog
{
    public static IReadOnlyList<DroneToolEntry> All { get; } =
    [
        new(DroneToolId.FlightAltitudeStats, "Alt. stats", "Statystyki wysokości GNSS/kamer"),
        new(DroneToolId.PerPhotoGsdEstimate, "GSD/photo", "Szacunek GSD per zdjęcie"),
        new(DroneToolId.FootprintConvexHull, "Hull footprints", "Convex hull footprintów na mapę"),
        new(DroneToolId.HeadingContinuityCheck, "Heading Δ", "Ciągłość kursu kamer (skoki yaw)"),
        new(DroneToolId.PhotoIntervalStats, "Interval Δt", "Interwał czasowy między zdjęciami"),
        new(DroneToolId.GnssQualitySummary, "GNSS QA", "Pokrycie GNSS / braki EXIF"),
        new(DroneToolId.DisableOutsideAabb, "Disable AABB", "Odrzuć zdjęcia poza AABB sparse"),
        new(DroneToolId.CameraModelGroupReport, "Cam groups", "Grupowanie modeli kamer"),
        new(DroneToolId.ExportCamerasBundler, "Bundler out", "Eksport kamer Bundler (.out lite)"),
        new(DroneToolId.ExportCamerasOdm, "ODM cams", "Eksport kamer OpenDroneMap JSON"),
        new(DroneToolId.ScaleBarFromTwoGcps, "Scale bar 2GCP", "Scale bar z dystansu 2 GCP"),
        new(DroneToolId.MarkerProjectionTable, "Marker table", "Tabela projekcji markerów GCP"),
        new(DroneToolId.OptimizeCamerasGcpWeights, "GCP weights", "Wagi GCP → refine kamer (lite)"),
        new(DroneToolId.DemHoleFillRatio, "DEM holes", "Udział dziur DEM / fill ratio"),
        new(DroneToolId.ContourIntervalSuggest, "Contour ΔH", "Sugestia interwału warstwic"),
        new(DroneToolId.StockpileVolumeAabb, "Stockpile V", "Objętość hałdy z AABB DSM"),
        new(DroneToolId.TwoFlightDsmDiff, "ΔDSM 2 flights", "Różnica dwóch nalotów (ΔZ)"),
        new(DroneToolId.RegionCropSession, "Crop region", "Przytnij sesję do AABB sparse"),
        new(DroneToolId.FlightPlanGsdPolish, "Plan GSD", "Kalkulator GSD planu lotu"),
        new(DroneToolId.ThermalBandNote, "Thermal note", "Detekcja pasma termalnego / IR"),
        new(DroneToolId.MsIndexBatchSummary, "MS batch", "Podsumowanie indeksów MS"),
        new(DroneToolId.OrthoCutlineFootprints, "Cutlines", "Cutline orto z footprintów"),
        new(DroneToolId.TiePointImageCountFilter, "Tie filter", "Filtr tie-points po #obrazów"),
        new(DroneToolId.CameraCalibChartsTxt, "Calib charts", "Wykresy kalibracji (TXT ASCII)"),
    ];

    public static int Count => All.Count;
}
