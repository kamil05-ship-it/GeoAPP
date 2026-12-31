using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;
using LASzip.Net;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Odczyt/zapis LAZ (i LAS przez LASzip) z klasą ASPRS.
/// </summary>
public static class PointCloudLazIo
{
    public static async Task<PointCloudBuffer> LoadAsync(
        string path,
        IProgress<PointCloudLoadProgress>? progress = null,
        CancellationToken ct = default,
        Action<PointCloudBuffer>? onChunk = null,
        int everyNth = 1,
        int maxPoints = 0)
    {
        return await Task.Run(() => LoadSync(path, progress, ct, onChunk, everyNth, maxPoints), ct).ConfigureAwait(false);
    }

    /// <summary>Stream <c>gps_time</c> without building a full XYZ cloud. Public for PC stamp extract.</summary>
    public sealed class GpsTimeStats
    {
        public long PointCount { get; init; }
        public long NonZeroCount { get; init; }
        public double Min { get; init; }
        public double Max { get; init; }
        public double MedianPositiveDt { get; init; }
        public IReadOnlyList<double> SampleStamps { get; init; } = Array.Empty<double>();
    }

    /// <summary>
    /// Read raw <c>gps_time</c> min/max/median Δt. Does not convert units — the caller reports
    /// seconds vs nanoseconds from the measured median.
    /// </summary>
    public static GpsTimeStats ReadGpsTimeStats(string path, int maxDeltaSamples = 4000)
    {
        maxDeltaSamples = Math.Clamp(maxDeltaSamples, 16, 50_000);
        var zip = laszip.create();
        int err = zip.open_reader(path, out _);
        if (err != 0)
            throw new InvalidDataException($"LAZ/LAS open failed: {zip.get_error()}");
        try
        {
            var header = zip.get_header_pointer();
            zip.get_number_of_point(out long npoints);
            if (npoints <= 0)
                npoints = header.number_of_point_records;
            if (header.extended_number_of_point_records > 0)
                npoints = (long)header.extended_number_of_point_records;
            bool readUntilEof = npoints <= 1;

            long count = 0, nonZero = 0;
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            double prev = double.NaN;
            var dts = new List<double>(Math.Min(maxDeltaSamples, 4096));
            var sample = new List<double>(Math.Min(maxDeltaSamples, 4096));
            long i = 0;
            while (readUntilEof || i < npoints)
            {
                err = zip.read_point();
                if (err != 0) break;
                var pt = zip.get_point_pointer();
                double t = pt.gps_time;
                count++;
                if (t != 0)
                {
                    nonZero++;
                    if (t < min) min = t;
                    if (t > max) max = t;
                    if (sample.Count < maxDeltaSamples)
                        sample.Add(t);
                    if (!double.IsNaN(prev))
                    {
                        double d = t - prev;
                        if (d > 0 && dts.Count < maxDeltaSamples)
                            dts.Add(d);
                    }
                    prev = t;
                }
                i++;
                if (i > 500_000_000) break;
            }

            double medDt = 0;
            if (dts.Count > 0)
            {
                dts.Sort();
                medDt = dts[dts.Count / 2];
            }

            return new GpsTimeStats
            {
                PointCount = count,
                NonZeroCount = nonZero,
                Min = nonZero > 0 ? min : 0,
                Max = nonZero > 0 ? max : 0,
                MedianPositiveDt = medDt,
                SampleStamps = sample
            };
        }
        finally
        {
            zip.close_reader();
        }
    }

    /// <summary>Header point count for remesh stride sampling (full-file time coverage).</summary>
    public static long PeekPointCount(string path)
    {
        var zip = laszip.create();
        int err = zip.open_reader(path, out _);
        if (err != 0)
            throw new InvalidDataException($"LAZ/LAS open failed: {zip.get_error()}");
        try
        {
            var header = zip.get_header_pointer();
            zip.get_number_of_point(out long npoints);
            if (npoints <= 0)
                npoints = header.number_of_point_records;
            if (header.extended_number_of_point_records > 0)
                npoints = (long)header.extended_number_of_point_records;
            npoints = SanitizePointCount(path, header, npoints);
            return npoints <= 1 ? 0 : npoints;
        }
        finally
        {
            zip.close_reader();
        }
    }

    public static PointCloudBuffer LoadSync(
        string path,
        IProgress<PointCloudLoadProgress>? progress = null,
        CancellationToken ct = default,
        Action<PointCloudBuffer>? onChunk = null,
        int everyNth = 1,
        int maxPoints = 0)
    {
        everyNth = Math.Max(1, everyNth);
        var zip = laszip.create();
        int err = zip.open_reader(path, out bool compressed);
        if (err != 0)
            throw new InvalidDataException($"LAZ/LAS open failed: {zip.get_error()}");
        _ = compressed;

        try
        {
            var header = zip.get_header_pointer();
            zip.get_number_of_point(out long npoints);
            if (npoints <= 0)
                npoints = header.number_of_point_records;
            if (header.extended_number_of_point_records > 0)
                npoints = (long)header.extended_number_of_point_records;
            npoints = SanitizePointCount(path, header, npoints);
            // Nagłówek bywa uszkodzony (npr=1 przy pełnym pliku z bugiem update_inventory) — czytaj do EOF.
            bool readUntilEof = npoints <= 1;

            // maxPoints > 0 is a budget across the whole file, not a first-N truncate.
            // Raise everyNth so the stride covers the LAZ. Zero stays unlimited.
            // Do not size the cap from the 200 000 pts/s emission rate.
            if (!readUntilEof && maxPoints > 0 && npoints > 0)
            {
                long keptIfNth = (npoints + everyNth - 1) / everyNth;
                if (keptIfNth > maxPoints)
                {
                    long stride = (npoints + maxPoints - 1) / maxPoints;
                    if (stride > everyNth)
                        everyNth = (int)Math.Min(int.MaxValue, stride);
                }
            }

            long expected = readUntilEof ? 1024 : npoints / everyNth;
            if (maxPoints > 0) expected = Math.Min(expected, maxPoints);

            var cloud = new PointCloudBuffer
            {
                Name = Path.GetFileNameWithoutExtension(path),
                SourcePath = path
            };
            cloud.EnsureCapacity((int)Math.Min(Math.Max(expected, 1024), int.MaxValue));
            cloud.EnableClassificationChannel();

            var coords = new double[3];
            long kept = 0;
            long i = 0;
            while (readUntilEof || i < npoints)
            {
                ct.ThrowIfCancellationRequested();
                err = zip.read_point();
                if (err != 0) break;
                if ((i % everyNth) == 0)
                {
                    zip.get_coordinates(coords);
                    var pt = zip.get_point_pointer();
                    float intensity = pt.intensity;
                    byte cls = pt.classification;
                    if (header.point_data_format >= 6)
                        cls = pt.extended_classification != 0 ? pt.extended_classification : pt.classification;

                    byte r = 200, g = 200, b = 200;
                    if (pt.rgb is { Length: >= 3 })
                    {
                        r = ToByteColor(pt.rgb[0]);
                        g = ToByteColor(pt.rgb[1]);
                        b = ToByteColor(pt.rgb[2]);
                    }

                    double? time = pt.gps_time != 0 ? pt.gps_time : null;
                    byte ret = pt.extended_return_number != 0 ? pt.extended_return_number : pt.return_number;
                    float scan = pt.extended_scan_angle != 0
                        ? pt.extended_scan_angle * 0.006f
                        : pt.scan_angle_rank;
                    cloud.AddWorldPoint(
                        coords[0], coords[1], coords[2], intensity, r, g, b, time, cls,
                        station: pt.point_source_ID,
                        returnNumber: ret == 0 ? null : ret,
                        scanAngleDeg: scan);
                    kept++;

                    if ((kept % PointCloudIo.DefaultChunkSize) == 0)
                    {
                        double frac = !readUntilEof && npoints > 0 ? (i + 1) / (double)npoints : 0;
                        progress?.Report(new PointCloudLoadProgress(cloud.Count, frac, path));
                        onChunk?.Invoke(cloud);
                    }

                    if (maxPoints > 0 && kept >= maxPoints)
                        break;
                }
                i++;
                if (i > 500_000_000) break;
            }

            cloud.Trim();
            progress?.Report(new PointCloudLoadProgress(cloud.Count, 1, path));
            onChunk?.Invoke(cloud);
            return cloud;
        }
        finally
        {
            zip.close_reader();
        }
    }

    public static async Task SaveLazAsync(PointCloudBuffer cloud, string path, bool compress = true, CancellationToken ct = default)
    {
        await Task.Run(() => SaveLazSync(cloud, path, compress, ct), ct).ConfigureAwait(false);
    }

    public static void SaveLazSync(PointCloudBuffer cloud, string path, bool compress = true, CancellationToken ct = default)
    {
        var zip = laszip.create();
        var header = zip.get_header_pointer();
        header.setDefault();
        bool needLas14 = NeedsExtendedClassification(cloud);
        header.version_major = 1;
        header.version_minor = needLas14 ? (byte)4 : (byte)2;
        if (needLas14)
        {
            header.header_size = 375;
            header.offset_to_point_data = 375;
            header.point_data_format = cloud.HasRgb ? (byte)7 : (byte)6;
            header.point_data_record_length = cloud.HasRgb ? (ushort)36 : (ushort)30;
        }
        else
        {
            header.point_data_format = 1;
            header.point_data_record_length = 28;
        }
        header.x_scale_factor = 0.001;
        header.y_scale_factor = 0.001;
        header.z_scale_factor = 0.001;

        if (cloud.Bounds.IsValid)
        {
            header.x_offset = Math.Floor(cloud.Bounds.MinX);
            header.y_offset = Math.Floor(cloud.Bounds.MinY);
            header.z_offset = Math.Floor(cloud.Bounds.MinZ);
            header.min_x = cloud.Bounds.MinX;
            header.min_y = cloud.Bounds.MinY;
            header.min_z = cloud.Bounds.MinZ;
            header.max_x = cloud.Bounds.MaxX;
            header.max_y = cloud.Bounds.MaxY;
            header.max_z = cloud.Bounds.MaxZ;
        }
        else
        {
            header.x_offset = cloud.OriginX;
            header.y_offset = cloud.OriginY;
            header.z_offset = cloud.OriginZ;
        }

        header.number_of_point_records = (uint)Math.Min(cloud.Count, uint.MaxValue);

        int err = zip.open_writer(path, compress);
        if (err != 0)
            throw new InvalidDataException($"LAZ write open failed: {zip.get_error()}");

        try
        {
            var coords = new double[3];
            for (int i = 0; i < cloud.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                coords[0] = cloud.OriginX + cloud.X[i];
                coords[1] = cloud.OriginY + cloud.Y[i];
                coords[2] = cloud.OriginZ + cloud.Z[i];
                zip.set_coordinates(coords);
                var pt = zip.get_point_pointer();
                pt.intensity = (ushort)Math.Clamp(cloud.Intensity[i], 0, 65535);
                byte cls = cloud.HasClassification ? cloud.Classification[i] : AsprsClassification.Unclassified;
                pt.classification = cls;
                if (needLas14)
                    pt.extended_classification = cls;
                if (cloud.HasTime && cloud.Time is not null)
                    pt.gps_time = cloud.Time[i];
                err = zip.write_point();
                if (err != 0)
                    throw new InvalidDataException($"LAZ write point failed: {zip.get_error()}");
            }
            // Unofficial.laszip: update_inventory() potrafi zepsuć number_of_point_records (=1).
            // Ustawiamy licznik i bbox ręcznie; bez update_inventory.
            uint n = (uint)Math.Min(Math.Max(cloud.Count, 0), uint.MaxValue);
            header.number_of_point_records = n;
            header.extended_number_of_point_records = needLas14 ? n : 0;
            if (cloud.Bounds.IsValid)
            {
                header.min_x = cloud.Bounds.MinX;
                header.min_y = cloud.Bounds.MinY;
                header.min_z = cloud.Bounds.MinZ;
                header.max_x = cloud.Bounds.MaxX;
                header.max_y = cloud.Bounds.MaxY;
                header.max_z = cloud.Bounds.MaxZ;
            }
        }
        finally
        {
            zip.close_writer();
        }
    }

    /// <summary>
    /// RealWorks potrafi zostawić liczbę punktów 0 albo śmieciowy extended count.
    /// Wtedy bierzemy liczbę rekordów z rozmiaru pliku.
    /// </summary>
    private static long SanitizePointCount(string path, laszip_header header, long npoints)
    {
        long rec = header.point_data_record_length;
        long offset = header.offset_to_point_data;
        long size = 0;
        try { size = new FileInfo(path).Length; }
        catch { return npoints; }
        long est = rec > 0 && size > offset ? (size - offset) / rec : 0;
        if (est <= 1) return npoints;
        if (npoints <= 1 || npoints > est + 8)
            return est;
        return npoints;
    }

    private static byte ToByteColor(ushort v) => (byte)(v > 255 ? v >> 8 : v);

    /// <summary>LAS 1.2 stores classification in 5 bits; codes 32+ need LAS 1.4.</summary>
    private static bool NeedsExtendedClassification(PointCloudBuffer cloud)
    {
        if (!cloud.HasClassification) return false;
        for (int i = 0; i < cloud.Count; i++)
        {
            if (cloud.Classification[i] > 31)
                return true;
        }
        return false;
    }
}
