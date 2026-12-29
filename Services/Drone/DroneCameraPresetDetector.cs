using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeoAPP.Models.Drone;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Xmp;
using XmpCore;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Detekcja presetu kalibracji kamery z Make/Model/Lens/XMP (+ opcjonalnie sidecar).
/// Multispectral (MicaSense, Sequoia, DJI MS…) jest częścią katalogu kamer.
/// Sensory AQ — osobny wynik (<see cref="DroneAuxiliarySensorHit"/>), nie skaner LiDAR.
/// </summary>
public static class DroneCameraPresetDetector
{
    /// <summary>
    /// Dopasuj preset do metadanych zdjęcia (bez mutacji). Preferuj dłuższe / bardziej specyficzne tokeny.
    /// </summary>
    public static DroneCameraPreset? Match(
        string? make,
        string? model,
        string? lensModel = null,
        string? xmpCameraModel = null,
        DroneImagingKind? preferKind = null,
        double? focalLengthMm = null)
    {
        string hay = Normalize($"{make} {model} {lensModel} {xmpCameraModel}");
        if (string.IsNullOrWhiteSpace(hay)) return null;

        DroneCameraPreset? best = null;
        int bestScore = 0;
        foreach (var preset in DroneCameraPresetCatalog.All)
        {
            int score = 0;
            foreach (string token in preset.MatchTokens)
            {
                string t = Normalize(token);
                if (t.Length == 0) continue;
                if (TokenHit(hay, t))
                    score = Math.Max(score, 10 + t.Length + (preset.ImagingKind == DroneImagingKind.Multispectral ? 5 : 0));
            }

            if (score == 0) continue;

            // Vendor hint
            if (!string.IsNullOrWhiteSpace(preset.Vendor)
                && TokenHit(hay, Normalize(preset.Vendor)))
                score += 2;

            if (preferKind is DroneImagingKind pref && preset.ImagingKind == pref)
                score += 8;
            else if (preferKind is DroneImagingKind prefOther && preset.ImagingKind != prefOther)
                score -= 4;

            // P1 / wymienne obiektywy: rozróżnij wariant po ogniskowej EXIF
            if (focalLengthMm is > 0 && preset.FocalLengthMm is > 0)
            {
                double dFl = Math.Abs(focalLengthMm.Value - preset.FocalLengthMm.Value);
                if (dFl < 1.0) score += 16;
                else if (dFl < 3.0) score += 4;
                else if (dFl > 8.0) score -= 6;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = preset;
            }
        }

        return bestScore >= 10 ? best : null;
    }

    /// <summary>Dopasuj płatowiec Enterprise/Matrice z XMP/EXIF (osobno od kalibracji kamery).</summary>
    public static DroneAircraftHit? MatchAircraft(
        string? make,
        string? model,
        string? xmpDroneModel = null,
        string? aircraftHint = null)
    {
        string hay = Normalize($"{make} {model} {xmpDroneModel} {aircraftHint}");
        if (string.IsNullOrWhiteSpace(hay)) return null;

        DroneAircraftHit? best = null;
        int bestScore = 0;
        foreach (var ac in DroneAircraftCatalog.All)
        {
            int score = 0;
            foreach (string token in ac.MatchTokens)
            {
                string t = Normalize(token);
                if (t.Length == 0) continue;
                if (TokenHit(hay, t))
                    score = Math.Max(score, 10 + t.Length);
            }
            if (score > bestScore)
            {
                bestScore = score;
                best = ac;
            }
        }

        return bestScore >= 10 ? best : null;
    }

    /// <summary>
    /// Zastosuj kalibrację z presetu do zdjęcia.
    /// EXIF focal zachowujemy jeśli obecne; sensor/pitch/PP/distortion/RS uzupełniamy z presetu.
    /// </summary>
    public static void ApplyCalibration(
        DronePhoto photo,
        DroneCameraPreset preset,
        bool forceOverwrite = false)
    {
        if (photo.CalibrationManuallyOverridden && !forceOverwrite)
            return;

        photo.CameraPresetId = preset.Id;
        photo.CameraPresetName = preset.DisplayName;
        photo.CameraPresetSource = DescribeMatchFields(photo, preset);
        photo.ImagingKind = preset.ImagingKind;
        photo.CalibrationFromPreset = true;
        if (!string.IsNullOrWhiteSpace(preset.BandSummary))
            photo.BandSummary = preset.BandSummary;

        if (forceOverwrite || photo.FocalLengthMm is null or <= 0)
        {
            if (preset.FocalLengthMm is > 0)
                photo.FocalLengthMm = preset.FocalLengthMm;
        }
        if (forceOverwrite || photo.FocalLength35mm is null or <= 0)
        {
            if (preset.FocalLength35mm is > 0)
                photo.FocalLength35mm = preset.FocalLength35mm;
        }

        // Sensor size: preferuj katalog nad estymacją z 35mm equiv
        if (forceOverwrite || photo.SensorWidthMm is null or <= 0 || ShouldReplaceEstimatedSensor(photo, preset))
        {
            if (preset.SensorWidthMm is > 0)
                photo.SensorWidthMm = preset.SensorWidthMm;
            if (preset.SensorHeightMm is > 0)
                photo.SensorHeightMm = preset.SensorHeightMm;
        }
        else if (photo.SensorHeightMm is null or <= 0 && preset.SensorHeightMm is > 0)
        {
            photo.SensorHeightMm = preset.SensorHeightMm;
        }

        if (forceOverwrite || photo.PixelPitchUm is null or <= 0)
        {
            if (preset.PixelPitchUm is > 0)
                photo.PixelPitchUm = preset.PixelPitchUm;
            else if (preset.SensorWidthMm is > 0 && (photo.WidthPx > 0 || preset.DefaultWidthPx is > 0))
            {
                int w = photo.WidthPx > 0 ? photo.WidthPx : preset.DefaultWidthPx!.Value;
                photo.PixelPitchUm = preset.SensorWidthMm.Value * 1000.0 / w;
            }
        }

        if (forceOverwrite || photo.PrincipalPointXPx is null)
        {
            double cx = (photo.WidthPx > 0 ? photo.WidthPx : preset.DefaultWidthPx ?? 0) * 0.5
                        + preset.PrincipalPointOffsetXPx;
            if (cx > 0) photo.PrincipalPointXPx = cx;
        }
        if (forceOverwrite || photo.PrincipalPointYPx is null)
        {
            double cy = (photo.HeightPx > 0 ? photo.HeightPx : preset.DefaultHeightPx ?? 0) * 0.5
                        + preset.PrincipalPointOffsetYPx;
            if (cy > 0) photo.PrincipalPointYPx = cy;
        }

        photo.DistortionModel = preset.DistortionModel;
        if (forceOverwrite || photo.DistortionK1 is null) photo.DistortionK1 = preset.K1;
        if (forceOverwrite || photo.DistortionK2 is null) photo.DistortionK2 = preset.K2;
        if (forceOverwrite || photo.DistortionK3 is null) photo.DistortionK3 = preset.K3;
        if (forceOverwrite || photo.DistortionP1 is null) photo.DistortionP1 = preset.P1;
        if (forceOverwrite || photo.DistortionP2 is null) photo.DistortionP2 = preset.P2;

        if (forceOverwrite || photo.RollingShutter is null)
            photo.RollingShutter = preset.RollingShutter;
        if (forceOverwrite || photo.RollingShutterReadoutMs is null)
            photo.RollingShutterReadoutMs = preset.RollingShutterReadoutMs;

        if (photo.WidthPx <= 0 && preset.DefaultWidthPx is > 0)
            photo.WidthPx = preset.DefaultWidthPx.Value;
        if (photo.HeightPx <= 0 && preset.DefaultHeightPx is > 0)
            photo.HeightPx = preset.DefaultHeightPx.Value;
    }

    /// <summary>
    /// Pełna detekcja + aplikacja na zdjęciu (po odczycie EXIF/XMP directories).
    /// </summary>
    public static DroneCameraPreset? DetectAndApply(
        DronePhoto photo,
        IReadOnlyList<MetadataExtractor.Directory>? directories = null,
        bool forceOverwrite = false)
    {
        if (directories is not null)
            EnrichFromXmp(directories, photo);

        DroneImagingKind? prefer = null;
        if (photo.ImagingKind == DroneImagingKind.Multispectral)
            prefer = DroneImagingKind.Multispectral;
        else if (photo.ImagingKind == DroneImagingKind.Thermal)
            prefer = DroneImagingKind.Thermal;
        else if (LooksMultispectral(photo))
            prefer = DroneImagingKind.Multispectral;
        else if (LooksThermal(photo))
            prefer = DroneImagingKind.Thermal;

        // Płatowiec (Matrice 300/400…) — przed match kamerą, żeby nie mylić z M30
        var aircraft = MatchAircraft(photo.Make, photo.Model, photo.AircraftModel, photo.XmpCameraModel);
        if (aircraft is not null)
            photo.AircraftModel = aircraft.DisplayName;

        var preset = Match(photo.Make, photo.Model, photo.LensModel, photo.XmpCameraModel, prefer, photo.FocalLengthMm);
        if (preset is null && directories is not null)
        {
            // Soft fallback: szukaj tokenów w surowym XMP dump
            string blob = CollectXmpBlob(directories);
            if (!string.IsNullOrWhiteSpace(blob))
                preset = Match(photo.Make, blob, photo.LensModel, photo.XmpCameraModel, prefer, photo.FocalLengthMm);
        }

        if (preset is not null)
        {
            ApplyCalibration(photo, preset, forceOverwrite);
            photo.CameraPresetSource = DescribeMatchFields(photo, preset);
        }

        // Kanał MS (filename / preset) — po kalibracji
        if (photo.ImagingKind == DroneImagingKind.Multispectral
            || LooksMultispectral(photo)
            || prefer == DroneImagingKind.Multispectral)
        {
            DroneMsChannelDetector.DetectFromPhoto(photo, preset);
        }

        // Sensory pomocnicze (AQ / lux / LiDAR payload hint) — nie mylić z sesją TLS/MLS
        var aux = DetectAuxiliarySensors(photo, directories, photo.FilePath);
        if (aux.Count > 0)
        {
            photo.AuxiliarySensors = aux;
        }

        return preset;
    }

    public static List<DroneAuxiliarySensorHit> DetectAuxiliarySensors(
        DronePhoto photo,
        IReadOnlyList<MetadataExtractor.Directory>? directories,
        string? filePath)
    {
        var hits = new List<DroneAuxiliarySensorHit>();
        string hay = Normalize($"{photo.Make} {photo.Model} {photo.LensModel} {photo.XmpCameraModel}");
        string xmp = directories is null ? "" : CollectXmpBlob(directories);
        string all = Normalize(hay + " " + xmp);

        TryAddAq(hits, all, "sniffer4d", "Sniffer4D air quality", "EXIF/XMP");
        TryAddAq(hits, all, "scentroid", "Scentroid air quality", "EXIF/XMP");
        TryAddAq(hits, all, "air quality", "Air quality payload", "EXIF/XMP");
        TryAddAq(hits, all, "airquality", "Air quality payload", "EXIF/XMP");
        TryAddAq(hits, all, "aq sensor", "Air quality sensor", "EXIF/XMP");
        TryAddAq(hits, all, "gas sensor", "Gas sensor payload", "EXIF/XMP");
        TryAddAq(hits, all, "multipler", "DJI/partner AQ (Multipler)", "EXIF/XMP");
        TryAddAq(hits, all, "pm2.5", "Particulate matter (PM2.5)", "EXIF/XMP");
        TryAddAq(hits, all, "pm10", "Particulate matter (PM10)", "EXIF/XMP");

        TryAddLight(hits, all, "sunshine sensor", "Sunshine / irradiance sensor", "EXIF/XMP");
        TryAddLight(hits, all, "irradiance", "Irradiance light sensor", "EXIF/XMP");
        TryAddLight(hits, all, "illuminance", "Illuminance (lux) sensor", "EXIF/XMP");
        TryAddLight(hits, all, " lux", "Light intensity (lux)", "EXIF/XMP");
        TryAddLight(hits, all, "dls", "MicaSense DLS light sensor", "EXIF/XMP");

        var lidar = DroneLidarPayloadCatalog.Match(photo.Make, photo.Model, photo.XmpCameraModel, photo.AircraftModel);
        if (lidar is not null)
        {
            hits.Add(new DroneAuxiliarySensorHit
            {
                Id = "lidar-" + lidar.Id,
                DisplayName = lidar.DisplayName,
                Kind = DroneAuxiliarySensorKind.LidarPayload,
                Source = "payload-catalog",
                Detail = "Drone-mounted LiDAR (not TLS/MLS scanner session)"
            });
        }

        // Sidecar / mission metadata obok pliku
        if (!string.IsNullOrWhiteSpace(filePath))
            ScanSidecars(filePath, hits);

        return hits
            .GroupBy(h => h.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    public static double EstimateGsdCm(DronePhoto photo, double altitudeAglM)
    {
        if (altitudeAglM <= 0) return 0;
        if (photo.PixelPitchUm is > 0 && photo.FocalLengthMm is > 0)
        {
            // GSD [cm] = (pixel_mm * H) / f * 100
            double pixelMm = photo.PixelPitchUm.Value / 1000.0;
            return pixelMm * altitudeAglM / photo.FocalLengthMm.Value * 100.0;
        }
        if (photo.SensorWidthMm is > 0 && photo.WidthPx > 0 && photo.FocalLengthMm is > 0)
        {
            double pixelMm = photo.SensorWidthMm.Value / photo.WidthPx;
            return pixelMm * altitudeAglM / photo.FocalLengthMm.Value * 100.0;
        }
        return 0;
    }

    public static string DescribeMatchFields(DronePhoto photo, DroneCameraPreset preset)
    {
        var parts = new List<string>();
        AddFieldHit(parts, "Make", photo.Make, preset);
        AddFieldHit(parts, "Model", photo.Model, preset);
        AddFieldHit(parts, "LensModel", photo.LensModel, preset);
        AddFieldHit(parts, "XmpCameraModel", photo.XmpCameraModel, preset);
        if (parts.Count == 0)
            return "EXIF/XMP";
        return string.Join(", ", parts);
    }

    private static void AddFieldHit(List<string> parts, string field, string? value, DroneCameraPreset preset)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        string hay = Normalize(value);
        foreach (string token in preset.MatchTokens)
        {
            string t = Normalize(token);
            if (t.Length == 0) continue;
            if (!TokenHit(hay, t) && !TokenHit(Normalize($"{preset.Vendor} {value}"), t))
                continue;
            parts.Add($"{field}={value.Trim()}");
            return;
        }
    }

    private static bool ShouldReplaceEstimatedSensor(DronePhoto photo, DroneCameraPreset preset)
    {
        // ExifGnssReader ustawia fallback 13.2 mm — jeśli mamy konkretny preset, nadpisz.
        if (preset.SensorWidthMm is not > 0) return false;
        if (photo.SensorWidthMm is null) return true;
        // Jeśli szerokość sensora wygląda na domyślny 1" fallback przy innym modelu — zamień.
        if (Math.Abs(photo.SensorWidthMm.Value - 13.2) < 0.05
            && Math.Abs(preset.SensorWidthMm.Value - 13.2) > 0.2)
            return true;
        return false;
    }

    private static bool LooksMultispectral(DronePhoto photo)
    {
        string hay = Normalize($"{photo.Make} {photo.Model} {photo.LensModel} {photo.XmpCameraModel} {photo.FileName}");
        return hay.Contains("rededge", StringComparison.Ordinal)
               || hay.Contains("sequoia", StringComparison.Ordinal)
               || hay.Contains("micasense", StringComparison.Ordinal)
               || hay.Contains("multispectral", StringComparison.Ordinal)
               || hay.Contains("altum", StringComparison.Ordinal)
               || hay.Contains("slantrange", StringComparison.Ordinal)
               || hay.Contains("sentera", StringComparison.Ordinal)
               || Regex.IsMatch(hay, @"\b(nir|rededge|re_|_nir|_red)\b");
    }

    private static bool LooksThermal(DronePhoto photo)
    {
        string hay = Normalize($"{photo.Make} {photo.Model} {photo.LensModel} {photo.XmpCameraModel} {photo.FileName}");
        if (hay.Contains("infraredcamera", StringComparison.Ordinal)
            || hay.Contains("thermal", StringComparison.Ordinal)
            || hay.Contains("lwir", StringComparison.Ordinal))
            return true;
        // Typowe rozdzielczości radiometrycznych JPEG DJI
        if (photo.WidthPx == 640 && photo.HeightPx is 512 or 480)
            return true;
        if (photo.WidthPx == 1280 && photo.HeightPx == 1024)
            return true;
        return false;
    }

    private static void EnrichFromXmp(IReadOnlyList<MetadataExtractor.Directory> directories, DronePhoto photo)
    {
        foreach (var dir in directories.OfType<XmpDirectory>())
        {
            try
            {
                var xmp = dir.XmpMeta;
                if (xmp is null) continue;

                string? droneModel = TryXmp(xmp, "http://www.dji.com/drone-dji/1.0/", "DroneModel");
                if (!string.IsNullOrWhiteSpace(droneModel))
                {
                    if (string.IsNullOrWhiteSpace(photo.AircraftModel))
                        photo.AircraftModel = droneModel.Trim();
                    if (string.IsNullOrWhiteSpace(photo.XmpCameraModel))
                        photo.XmpCameraModel = droneModel.Trim();
                }

                string? camModel = TryXmp(xmp, "http://ns.adobe.com/tiff/1.0/", "Model")
                                   ?? TryXmp(xmp, "http://ns.adobe.com/exif/1.0/", "LensModel");
                if (!string.IsNullOrWhiteSpace(camModel) && string.IsNullOrWhiteSpace(photo.XmpCameraModel))
                    photo.XmpCameraModel = camModel.Trim();

                string? lens = TryXmp(xmp, "http://ns.adobe.com/exif/1.0/", "LensModel")
                               ?? TryXmp(xmp, "http://ns.adobe.com/exifEX/1.0/", "LensModel");
                if (!string.IsNullOrWhiteSpace(lens) && string.IsNullOrWhiteSpace(photo.LensModel))
                    photo.LensModel = lens.Trim();

                string? imageSource = TryXmp(xmp, "http://www.dji.com/drone-dji/1.0/", "ImageSource");
                if (!string.IsNullOrWhiteSpace(imageSource)
                    && imageSource.Contains("Infrared", StringComparison.OrdinalIgnoreCase))
                {
                    photo.ImagingKind = DroneImagingKind.Thermal;
                }

                // Multispectral hints from XMP
                string blob = CollectXmpBlob(directories);
                if (LooksMultispectral(new DronePhoto
                    {
                        Make = photo.Make,
                        Model = photo.Model,
                        XmpCameraModel = blob
                    }))
                {
                    photo.ImagingKind = DroneImagingKind.Multispectral;
                }
                else if (LooksThermal(new DronePhoto
                    {
                        Make = photo.Make,
                        Model = photo.Model,
                        XmpCameraModel = blob,
                        WidthPx = photo.WidthPx,
                        HeightPx = photo.HeightPx
                    }))
                {
                    if (photo.ImagingKind != DroneImagingKind.Multispectral)
                        photo.ImagingKind = DroneImagingKind.Thermal;
                }
            }
            catch
            {
                // XMP opcjonalne
            }
        }

        var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        if (subIfd is not null && string.IsNullOrWhiteSpace(photo.LensModel))
        {
            try
            {
                photo.LensModel = subIfd.GetDescription(ExifDirectoryBase.TagLensModel)?.Trim();
            }
            catch
            {
                // ignore
            }
        }
    }

    /// <summary>
    /// Token hit z granicami słów — „m30” nie łapie „m300”, „matrice 30” nie łapie „matrice 300”.
    /// Compact (bez spacji) dla EXIF typu ZenmuseP1 vs token „zenmuse p1”.
    /// </summary>
    private static bool TokenHit(string hayNormalized, string tokenNormalized)
    {
        if (string.IsNullOrEmpty(tokenNormalized)) return false;

        string pattern = $@"(?:^|\s){Regex.Escape(tokenNormalized)}(?:$|\s)";
        if (Regex.IsMatch(hayNormalized, pattern, RegexOptions.CultureInvariant))
            return true;

        string hayC = Compact(hayNormalized);
        string tokC = Compact(tokenNormalized);
        // Sklejone kody EXIF (zenmusep1, zh20t, ep800) — bez short-prefix false positive
        if (tokC.Length >= 5 && hayC.Contains(tokC, StringComparison.Ordinal))
        {
            int idx = 0;
            while ((idx = hayC.IndexOf(tokC, idx, StringComparison.Ordinal)) >= 0)
            {
                bool leftOk = idx == 0 || !char.IsLetterOrDigit(hayC[idx - 1]);
                int end = idx + tokC.Length;
                bool rightOk = end >= hayC.Length || !char.IsLetterOrDigit(hayC[end]);
                if (leftOk && rightOk) return true;
                idx++;
            }
        }

        return false;
    }

    private static string Compact(string s) => s.Replace(" ", "", StringComparison.Ordinal);

    private static string CollectXmpBlob(IReadOnlyList<MetadataExtractor.Directory> directories)
    {
        var sb = new StringBuilder();
        foreach (var dir in directories.OfType<XmpDirectory>())
        {
            try
            {
                if (dir.XmpMeta is null) continue;
                foreach (var prop in dir.GetXmpProperties())
                    sb.Append(' ').Append(prop.Key).Append('=').Append(prop.Value);
            }
            catch
            {
                // ignore
            }
        }
        return sb.ToString();
    }

    private static string? TryXmp(IXmpMeta xmp, string ns, string prop)
    {
        try { return xmp.GetPropertyString(ns, prop); }
        catch { return null; }
    }

    private static void TryAddAq(List<DroneAuxiliarySensorHit> hits, string hay, string token, string name, string source)
    {
        string t = Normalize(token);
        if (t.Length == 0 || !hay.Contains(t, StringComparison.Ordinal)) return;
        hits.Add(new DroneAuxiliarySensorHit
        {
            Id = "aq-" + t.Replace(' ', '-'),
            DisplayName = name,
            Kind = DroneAuxiliarySensorKind.AirQuality,
            Source = source,
            Detail = token
        });
    }

    private static void TryAddLight(List<DroneAuxiliarySensorHit> hits, string hay, string token, string name, string source)
    {
        string t = Normalize(token);
        if (t.Length == 0 || !hay.Contains(t, StringComparison.Ordinal)) return;
        hits.Add(new DroneAuxiliarySensorHit
        {
            Id = "lux-" + t.Replace(' ', '-'),
            DisplayName = name,
            Kind = DroneAuxiliarySensorKind.LightIntensity,
            Source = source,
            Detail = token
        });
    }

    private static void ScanSidecars(string imagePath, List<DroneAuxiliarySensorHit> hits)
    {
        try
        {
            string? dir = Path.GetDirectoryName(imagePath);
            string stem = Path.GetFileNameWithoutExtension(imagePath);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem)) return;

            string[] candidates =
            [
                Path.Combine(dir, stem + "_aq.json"),
                Path.Combine(dir, stem + ".aq.json"),
                Path.Combine(dir, stem + "_airquality.csv"),
                Path.Combine(dir, "mission.json"),
                Path.Combine(dir, "flight_log.json"),
                Path.Combine(dir, "sensors.json")
            ];

            foreach (string path in candidates)
            {
                if (!File.Exists(path)) continue;
                string text;
                try
                {
                    text = File.ReadAllText(path);
                    if (text.Length > 512_000) text = text[..512_000];
                }
                catch
                {
                    continue;
                }

                string n = Normalize(text);
                if (n.Contains("pm2.5", StringComparison.Ordinal)
                    || n.Contains("pm10", StringComparison.Ordinal)
                    || n.Contains("airquality", StringComparison.Ordinal)
                    || n.Contains("air_quality", StringComparison.Ordinal)
                    || n.Contains("sniffer4d", StringComparison.Ordinal)
                    || n.Contains("scentroid", StringComparison.Ordinal)
                    || n.Contains("\"no2\"", StringComparison.Ordinal)
                    || n.Contains("\"o3\"", StringComparison.Ordinal)
                    || n.Contains("\"co2\"", StringComparison.Ordinal)
                    || n.Contains("\"so2\"", StringComparison.Ordinal))
                {
                    hits.Add(new DroneAuxiliarySensorHit
                    {
                        Id = "aq-sidecar-" + Path.GetFileName(path).ToLowerInvariant(),
                        DisplayName = "Air quality (sidecar/mission)",
                        Kind = DroneAuxiliarySensorKind.AirQuality,
                        Source = Path.GetFileName(path),
                        Detail = path
                    });
                }

                if (n.Contains("irradiance", StringComparison.Ordinal)
                    || n.Contains("illuminance", StringComparison.Ordinal)
                    || n.Contains("sunshine", StringComparison.Ordinal)
                    || n.Contains("\"lux\"", StringComparison.Ordinal)
                    || n.Contains(" light sensor", StringComparison.Ordinal)
                    || n.Contains("dls", StringComparison.Ordinal))
                {
                    hits.Add(new DroneAuxiliarySensorHit
                    {
                        Id = "lux-sidecar-" + Path.GetFileName(path).ToLowerInvariant(),
                        DisplayName = "Light / irradiance (sidecar)",
                        Kind = DroneAuxiliarySensorKind.LightIntensity,
                        Source = Path.GetFileName(path),
                        Detail = path
                    });
                }

                if (n.Contains("rededge", StringComparison.Ordinal)
                    || n.Contains("micasense", StringComparison.Ordinal)
                    || n.Contains("sequoia", StringComparison.Ordinal)
                    || n.Contains("multispectral", StringComparison.Ordinal))
                {
                    hits.Add(new DroneAuxiliarySensorHit
                    {
                        Id = "ms-sidecar-" + Path.GetFileName(path).ToLowerInvariant(),
                        DisplayName = "Multispectral payload (mission meta)",
                        Kind = DroneAuxiliarySensorKind.MultispectralPayload,
                        Source = Path.GetFileName(path),
                        Detail = path
                    });
                }

                if (n.Contains("lidar", StringComparison.Ordinal)
                    || n.Contains("zenmuse l1", StringComparison.Ordinal)
                    || n.Contains("zenmuse l2", StringComparison.Ordinal)
                    || n.Contains("livox", StringComparison.Ordinal))
                {
                    hits.Add(new DroneAuxiliarySensorHit
                    {
                        Id = "lidar-sidecar-" + Path.GetFileName(path).ToLowerInvariant(),
                        DisplayName = "Drone LiDAR payload (mission meta)",
                        Kind = DroneAuxiliarySensorKind.LidarPayload,
                        Source = Path.GetFileName(path),
                        Detail = path
                    });
                }
            }
        }
        catch
        {
            // sidecary opcjonalne
        }
    }

    private static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c == '.' || c == '+')
                sb.Append(c);
            else
                sb.Append(' ');
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }
}
