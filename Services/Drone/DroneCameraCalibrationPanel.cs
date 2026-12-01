using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Panel kalibracyjny kamery: zbierz z EXIF/preset/pliku/szachownicy → edycja → apply na sesję.
/// </summary>
public static class DroneCameraCalibrationPanel
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static DroneCameraCalibrationPanelState FromPhoto(DronePhoto photo)
    {
        return new DroneCameraCalibrationPanelState
        {
            Source = photo.CalibrationManuallyOverridden ? "manual"
                : photo.CalibrationFromPreset ? "preset+exif" : "exif",
            FocalLengthMm = photo.FocalLengthMm,
            SensorWidthMm = photo.SensorWidthMm,
            SensorHeightMm = photo.SensorHeightMm,
            PixelPitchUm = photo.PixelPitchUm,
            PrincipalPointXPx = photo.PrincipalPointXPx ?? (photo.WidthPx > 0 ? photo.WidthPx * 0.5 : null),
            PrincipalPointYPx = photo.PrincipalPointYPx ?? (photo.HeightPx > 0 ? photo.HeightPx * 0.5 : null),
            K1 = photo.DistortionK1,
            K2 = photo.DistortionK2,
            K3 = photo.DistortionK3,
            P1 = photo.DistortionP1,
            P2 = photo.DistortionP2,
            ImageWidthPx = photo.WidthPx,
            ImageHeightPx = photo.HeightPx,
            PresetId = photo.CameraPresetId,
            PresetName = photo.CameraPresetName,
            Notes = photo.CalibrationLabel
        };
    }

    public static DroneCameraCalibrationPanelState FromExifBatch(IReadOnlyList<DronePhoto> photos)
    {
        var with = photos.Where(p => p.FocalLengthMm is > 0 || p.SensorWidthMm is > 0).ToList();
        if (with.Count == 0)
            return new DroneCameraCalibrationPanelState { Source = "empty", Notes = "Brak EXIF kalibracji." };

        var sample = with
            .GroupBy(p => p.CameraPresetId ?? "")
            .OrderByDescending(g => g.Count())
            .First()
            .First();
        var panel = FromPhoto(sample);
        panel.Source = "exif-batch";
        panel.Notes = $"z {with.Count}/{photos.Count} zdjęć · {sample.CalibrationLabel}";
        return panel;
    }

    public static DroneCameraCalibrationPanelState Merge(
        DroneCameraCalibrationPanelState primary,
        DroneCameraCalibrationPanelState overlay,
        bool overlayWins = true)
    {
        var dst = Clone(primary);
        if (overlayWins || dst.FocalLengthMm is null) dst.FocalLengthMm = overlay.FocalLengthMm ?? dst.FocalLengthMm;
        if (overlayWins || dst.SensorWidthMm is null) dst.SensorWidthMm = overlay.SensorWidthMm ?? dst.SensorWidthMm;
        if (overlayWins || dst.SensorHeightMm is null) dst.SensorHeightMm = overlay.SensorHeightMm ?? dst.SensorHeightMm;
        if (overlayWins || dst.PixelPitchUm is null) dst.PixelPitchUm = overlay.PixelPitchUm ?? dst.PixelPitchUm;
        if (overlayWins || dst.PrincipalPointXPx is null) dst.PrincipalPointXPx = overlay.PrincipalPointXPx ?? dst.PrincipalPointXPx;
        if (overlayWins || dst.PrincipalPointYPx is null) dst.PrincipalPointYPx = overlay.PrincipalPointYPx ?? dst.PrincipalPointYPx;
        if (overlayWins || dst.K1 is null) dst.K1 = overlay.K1 ?? dst.K1;
        if (overlayWins || dst.K2 is null) dst.K2 = overlay.K2 ?? dst.K2;
        if (overlayWins || dst.K3 is null) dst.K3 = overlay.K3 ?? dst.K3;
        if (overlayWins || dst.P1 is null) dst.P1 = overlay.P1 ?? dst.P1;
        if (overlayWins || dst.P2 is null) dst.P2 = overlay.P2 ?? dst.P2;
        if (overlay.ImageWidthPx > 0) dst.ImageWidthPx = overlay.ImageWidthPx;
        if (overlay.ImageHeightPx > 0) dst.ImageHeightPx = overlay.ImageHeightPx;
        dst.Source = $"{primary.Source}+{overlay.Source}";
        dst.Notes = string.Join(" · ", new[] { primary.Notes, overlay.Notes }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return dst;
    }

    public static int ApplyToPhotos(
        DroneCameraCalibrationPanelState panel,
        IList<DronePhoto> photos,
        bool markManual = true)
    {
        int n = 0;
        foreach (var photo in photos)
        {
            if (panel.FocalLengthMm is > 0) photo.FocalLengthMm = panel.FocalLengthMm;
            if (panel.SensorWidthMm is > 0) photo.SensorWidthMm = panel.SensorWidthMm;
            if (panel.SensorHeightMm is > 0) photo.SensorHeightMm = panel.SensorHeightMm;
            if (panel.PixelPitchUm is > 0) photo.PixelPitchUm = panel.PixelPitchUm;
            if (panel.PrincipalPointXPx is not null) photo.PrincipalPointXPx = panel.PrincipalPointXPx;
            if (panel.PrincipalPointYPx is not null) photo.PrincipalPointYPx = panel.PrincipalPointYPx;
            if (panel.K1 is not null) photo.DistortionK1 = panel.K1;
            if (panel.K2 is not null) photo.DistortionK2 = panel.K2;
            if (panel.K3 is not null) photo.DistortionK3 = panel.K3;
            if (panel.P1 is not null) photo.DistortionP1 = panel.P1;
            if (panel.P2 is not null) photo.DistortionP2 = panel.P2;
            if (panel.ImageWidthPx > 0 && photo.WidthPx <= 0) photo.WidthPx = panel.ImageWidthPx;
            if (panel.ImageHeightPx > 0 && photo.HeightPx <= 0) photo.HeightPx = panel.ImageHeightPx;
            if (!string.IsNullOrWhiteSpace(panel.PresetId))
            {
                photo.CameraPresetId = panel.PresetId;
                photo.CameraPresetName = panel.PresetName ?? panel.PresetId;
            }
            else if (string.IsNullOrWhiteSpace(photo.CameraPresetName))
            {
                photo.CameraPresetName = "Panel kalibracji";
                photo.CameraPresetId = "panel-calib";
            }
            photo.CalibrationFromPreset = true;
            if (markManual) photo.CalibrationManuallyOverridden = true;
            n++;
        }
        return n;
    }

    public static string BuildReport(
        DroneCameraCalibrationPanelState panel,
        double? rmsPx = null,
        int photoCount = 0)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Panel kalibracji kamery ===");
        sb.AppendLine("Źródło: " + panel.Source);
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"f={panel.FocalLengthMm:0.####} mm · sensor={panel.SensorWidthMm:0.###}×{panel.SensorHeightMm:0.###} mm");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"pitch={panel.PixelPitchUm:0.###} µm · cx={panel.PrincipalPointXPx:0.##} cy={panel.PrincipalPointYPx:0.##}");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"k1={panel.K1:0.######} k2={panel.K2:0.######} k3={panel.K3:0.######} p1={panel.P1:0.######} p2={panel.P2:0.######}");
        if (panel.ImageWidthPx > 0)
            sb.AppendLine($"obraz {panel.ImageWidthPx}×{panel.ImageHeightPx}");
        if (rmsPx is not null)
            sb.AppendLine(CultureInfo.InvariantCulture, $"RMS reproj={rmsPx.Value:F3} px");
        if (photoCount > 0)
            sb.AppendLine($"zastosowano na {photoCount} zdjęć");
        if (!string.IsNullOrWhiteSpace(panel.Notes))
            sb.AppendLine(panel.Notes);
        return sb.ToString();
    }

    /// <summary>Demo: EXIF → plik → szachownica → apply.</summary>
    public static (DroneCameraCalibrationPanelState Panel, string Report) RunDemoWorkflow()
    {
        using var bmp = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40);
        var detect = DroneChessboardCalibration.DetectFromBitmap(bmp, 9, 6, 0.05);
        if (!detect.Success)
        {
            // Fallback manual expected corners
            var expected = DroneChessboardCalibration.ExpectedCornersPx(640, 480, 9, 6, 40);
            detect = DroneChessboardCalibration.FromManualMarks(expected, 9, 6, 0.05);
        }

        var solve = DroneChessboardCalibration.SolveIntrinsics(
            [detect], 640, 480, sensorWidthMm: 13.2);

        var photo = new DronePhoto
        {
            FileName = "demo.jpg",
            WidthPx = 640,
            HeightPx = 480,
            FocalLengthMm = 8.8,
            SensorWidthMm = 13.2,
            SensorHeightMm = 8.8,
            Make = "DJI",
            Model = "FC6310R"
        };
        DroneCameraPresetDetector.DetectAndApply(photo);
        var fromExif = FromPhoto(photo);
        var merged = Merge(fromExif, solve.Panel, overlayWins: true);
        merged.Source = "demo:exif+chessboard";
        int n = ApplyToPhotos(merged, [photo]);
        string report = BuildReport(merged, solve.RmsReprojPx, n)
                        + Environment.NewLine + detect.Summary
                        + Environment.NewLine + solve.Summary;
        return (merged, report);
    }

    static DroneCameraCalibrationPanelState Clone(DroneCameraCalibrationPanelState s) => new()
    {
        Source = s.Source,
        FocalLengthMm = s.FocalLengthMm,
        SensorWidthMm = s.SensorWidthMm,
        SensorHeightMm = s.SensorHeightMm,
        PixelPitchUm = s.PixelPitchUm,
        PrincipalPointXPx = s.PrincipalPointXPx,
        PrincipalPointYPx = s.PrincipalPointYPx,
        K1 = s.K1,
        K2 = s.K2,
        K3 = s.K3,
        P1 = s.P1,
        P2 = s.P2,
        ImageWidthPx = s.ImageWidthPx,
        ImageHeightPx = s.ImageHeightPx,
        PresetId = s.PresetId,
        PresetName = s.PresetName,
        Notes = s.Notes
    };
}
