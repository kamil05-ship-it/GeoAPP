using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeoAPP.Models.Drone;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Jpeg;
using MetadataExtractor.Formats.Png;
using MetadataExtractor.Formats.Xmp;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Odczyt EXIF + GNSS z JPG/TIFF/PNG (MetadataExtractor).
/// Udoskonalenia: fallback XMP DJI, estymacja szerokości sensora, detekcja presetu kamery.
/// </summary>
public static class ExifGnssReader
{
    public static DronePhoto Read(string filePath)
    {
        var photo = new DronePhoto
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath)
        };

        try
        {
            IReadOnlyList<MetadataExtractor.Directory> directories =
                ImageMetadataReader.ReadMetadata(filePath);
            photo.HasExif = directories.Count > 0;

            var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            var gps = directories.OfType<GpsDirectory>().FirstOrDefault();
            var jpeg = directories.OfType<JpegDirectory>().FirstOrDefault();
            var png = directories.OfType<PngDirectory>().FirstOrDefault();

            if (ifd0 is not null)
            {
                if (ifd0.TryGetDateTime(ExifDirectoryBase.TagDateTime, out DateTime dt))
                    photo.CapturedAt = new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Local));
                if (ifd0.TryGetInt32(ExifDirectoryBase.TagOrientation, out int orient))
                    photo.Orientation = orient;
                photo.Make = ifd0.GetDescription(ExifDirectoryBase.TagMake)?.Trim();
                photo.Model = ifd0.GetDescription(ExifDirectoryBase.TagModel)?.Trim();
            }

            if (subIfd is not null)
            {
                if (subIfd.TryGetDouble(ExifDirectoryBase.TagFocalLength, out double fl))
                    photo.FocalLengthMm = fl;
                if (subIfd.TryGetInt32(ExifDirectoryBase.Tag35MMFilmEquivFocalLength, out int fl35))
                    photo.FocalLength35mm = fl35;
                if (subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out DateTime dto))
                    photo.CapturedAt = new DateTimeOffset(DateTime.SpecifyKind(dto, DateTimeKind.Local));
                if (subIfd.TryGetInt32(ExifDirectoryBase.TagExifImageWidth, out int w))
                    photo.WidthPx = w;
                if (subIfd.TryGetInt32(ExifDirectoryBase.TagExifImageHeight, out int h))
                    photo.HeightPx = h;
                try
                {
                    photo.LensModel = subIfd.GetDescription(ExifDirectoryBase.TagLensModel)?.Trim();
                }
                catch
                {
                    // TagLensModel nie zawsze dostępny
                }
            }

            if (photo.WidthPx <= 0 || photo.HeightPx <= 0)
            {
                if (jpeg is not null)
                {
                    if (jpeg.TryGetInt32(JpegDirectory.TagImageWidth, out int jw)) photo.WidthPx = jw;
                    if (jpeg.TryGetInt32(JpegDirectory.TagImageHeight, out int jh)) photo.HeightPx = jh;
                }
                _ = png; // PNG size często w IHDR — MetadataExtractor PngDirectory bywa ograniczone
            }

            if (gps is not null)
            {
                if (gps.TryGetGeoLocation(out GeoLocation loc) && !loc.IsZero)
                {
                    photo.LatitudeDeg = loc.Latitude;
                    photo.LongitudeDeg = loc.Longitude;
                    photo.HasGnss = true;
                    photo.GnssSource = "EXIF GPS";
                }

                if (gps.TryGetDouble(GpsDirectory.TagAltitude, out double alt))
                {
                    bool below = gps.TryGetByte(GpsDirectory.TagAltitudeRef, out byte aref) && aref == 1;
                    photo.AltitudeM = below ? -alt : alt;
                    photo.HasGnss = true;
                    photo.GnssSource ??= "EXIF GPS";
                }
            }

            TryApplyXmpDji(directories, photo);

            if (photo.FocalLengthMm is > 0 && photo.FocalLength35mm is > 0 && photo.WidthPx > 0)
            {
                photo.SensorWidthMm = 36.0 * photo.FocalLengthMm.Value / photo.FocalLength35mm.Value;
                if (photo.HeightPx > 0)
                    photo.SensorHeightMm = photo.SensorWidthMm * photo.HeightPx / photo.WidthPx;
            }

            // Preset kalibracji kamery (+ MS / AQ) — po estymacji EXIF, żeby mógł nadpisać sensor
            DroneCameraPresetDetector.DetectAndApply(photo, directories);

            BuildStatusNotes(photo);
        }
        catch (Exception ex)
        {
            photo.HasExif = false;
            photo.StatusNotes = "Błąd odczytu EXIF: " + ex.Message;
        }

        return photo;
    }

    private static void TryApplyXmpDji(IReadOnlyList<MetadataExtractor.Directory> directories, DronePhoto photo)
    {
        foreach (var dir in directories.OfType<XmpDirectory>())
        {
            try
            {
                var xmp = dir.XmpMeta;
                if (xmp is null) continue;

                string? absAlt = TryXmpString(xmp, "http://www.dji.com/drone-dji/1.0/", "AbsoluteAltitude")
                                 ?? TryXmpString(xmp, "drone-dji:", "AbsoluteAltitude");
                if (absAlt is not null
                    && double.TryParse(absAlt.Trim().TrimStart('+'), NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
                    && photo.AltitudeM is null)
                {
                    photo.AltitudeM = a;
                    photo.HasGnss = photo.HasGnss || photo.LatitudeDeg is not null;
                    photo.GnssSource = string.IsNullOrEmpty(photo.GnssSource) ? "XMP DJI" : photo.GnssSource + "+XMP";
                }

                string? lat = TryXmpString(xmp, "http://www.dji.com/drone-dji/1.0/", "GpsLatitude")
                              ?? TryXmpString(xmp, "drone-dji:", "GpsLatitude");
                string? lon = TryXmpString(xmp, "http://www.dji.com/drone-dji/1.0/", "GpsLongitude")
                              ?? TryXmpString(xmp, "drone-dji:", "GpsLongitude");
                if (lat is not null && lon is not null
                    && double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out double la)
                    && double.TryParse(lon, NumberStyles.Float, CultureInfo.InvariantCulture, out double lo)
                    && photo.LatitudeDeg is null)
                {
                    photo.LatitudeDeg = la;
                    photo.LongitudeDeg = lo;
                    photo.HasGnss = true;
                    photo.GnssSource = string.IsNullOrEmpty(photo.GnssSource) ? "XMP DJI" : photo.GnssSource + "+XMP";
                }

                TryAssignXmpDouble(xmp, "RelativeAltitude", v => photo.RelativeAltitudeM = v);
                TryAssignXmpDouble(xmp, "GimbalYawDegree", v => photo.GimbalYawDeg = v);
                TryAssignXmpDouble(xmp, "GimbalPitchDegree", v => photo.GimbalPitchDeg = v);
                TryAssignXmpDouble(xmp, "GimbalRollDegree", v => photo.GimbalRollDeg = v);
                TryAssignXmpDouble(xmp, "FlightYawDegree", v => photo.FlightYawDeg = v);

                string? droneModel = TryXmpString(xmp, "http://www.dji.com/drone-dji/1.0/", "DroneModel")
                                     ?? TryXmpString(xmp, "drone-dji:", "DroneModel");
                if (!string.IsNullOrWhiteSpace(droneModel))
                {
                    if (string.IsNullOrWhiteSpace(photo.AircraftModel))
                        photo.AircraftModel = droneModel.Trim();
                    if (string.IsNullOrWhiteSpace(photo.XmpCameraModel))
                        photo.XmpCameraModel = droneModel.Trim();
                }
            }
            catch
            {
                // XMP opcjonalne — nie blokuj importu
            }
        }
    }

    private static string? TryXmpString(XmpCore.IXmpMeta xmp, string nsOrPrefix, string prop)
    {
        try
        {
            if (nsOrPrefix.StartsWith("http", StringComparison.Ordinal))
                return xmp.GetPropertyString(nsOrPrefix, prop);
            return xmp.GetPropertyString("http://www.dji.com/drone-dji/1.0/", prop);
        }
        catch
        {
            return null;
        }
    }

    private static void TryAssignXmpDouble(XmpCore.IXmpMeta xmp, string prop, Action<double> assign)
    {
        string? raw = TryXmpString(xmp, "http://www.dji.com/drone-dji/1.0/", prop)
                      ?? TryXmpString(xmp, "drone-dji:", prop);
        if (raw is null) return;
        if (double.TryParse(raw.Trim().TrimStart('+'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
            && double.IsFinite(v))
            assign(v);
    }

    private static void BuildStatusNotes(DronePhoto photo)
    {
        var parts = new List<string>();
        if (!photo.HasExif) parts.Add("brak EXIF");
        if (!photo.HasGnss) parts.Add("brak GNSS");
        if (photo.WidthPx <= 0) parts.Add("brak rozmiaru");
        if (photo.FocalLengthMm is null) parts.Add("brak ogniskowej");
        if (!string.IsNullOrWhiteSpace(photo.CameraPresetName))
            parts.Add("kamera: " + photo.CameraPresetName);
        else if (photo.Make is not null || photo.Model is not null)
            parts.Add("brak presetu");
        if (!string.IsNullOrWhiteSpace(photo.AircraftModel))
            parts.Add("płatowiec: " + photo.AircraftModel);
        if (photo.ImagingKind == DroneImagingKind.Multispectral)
            parts.Add("MS");
        if (photo.ImagingKind == DroneImagingKind.Thermal)
            parts.Add("IR");
        if (photo.AuxiliarySensors.Count > 0)
            parts.Add("AQ×" + photo.AuxiliarySensors.Count);
        photo.StatusNotes = parts.Count == 0 ? "OK" : string.Join("; ", parts);
    }
}
