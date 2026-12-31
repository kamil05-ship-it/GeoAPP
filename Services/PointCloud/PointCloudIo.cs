using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Asynchroniczny, progresywny loader chmur (XYZ/PTS/TXT, PLY, LAS nieskompresowany).
/// Ulepszenie: chunked callback — UI może streamować punkty zanim plik się domknie.
/// </summary>
public static class PointCloudIo
{
    public const int DefaultChunkSize = 50_000;

    public static async Task<PointCloudBuffer> LoadAsync(
        string path,
        IProgress<PointCloudLoadProgress>? progress = null,
        CancellationToken ct = default,
        Action<PointCloudBuffer>? onChunk = null,
        int everyNth = 1,
        int maxPoints = 0)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (IsPointCloudSidecar(path) || (ext is ".csv" or ".txt" && LooksLikeImuCsv(path)))
        {
            throw new InvalidDataException(
                "Plik wygląda na IMU/GNSS continuousScanning (imu*.csv), nie na chmurę XYZ. " +
                "Użyj „Składaj raw” na folderze lidar*.laz+imu*.csv — nie Import z CSV.");
        }

        return ext switch
        {
            ".laz" => await PointCloudLazIo.LoadAsync(path, progress, ct, onChunk, everyNth, maxPoints).ConfigureAwait(false),
            ".las" => await LoadLasAsync(path, progress, ct, onChunk, everyNth, maxPoints).ConfigureAwait(false),
            ".ply" => await LoadPlyAsync(path, progress, ct, onChunk).ConfigureAwait(false),
            ".xyz" or ".pts" or ".txt" or ".csv" => await LoadTextAsync(path, progress, ct, onChunk).ConfigureAwait(false),
            _ => await LoadTextAsync(path, progress, ct, onChunk).ConfigureAwait(false)
        };
    }

    /// <summary>
    /// Sidecar continuousScanning / sesja FOSS — nie wolno mergować jako XYZ (timestamp IMU ≈ 4e10 → bbox 1e12 m).
    /// </summary>
    public static bool IsPointCloudSidecar(string path)
    {
        string name = Path.GetFileName(path);
        if (string.IsNullOrEmpty(name)) return false;
        if (name.StartsWith("imu", StringComparison.OrdinalIgnoreCase) &&
            name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            return true;
        if (name.StartsWith("gnss", StringComparison.OrdinalIgnoreCase))
            return true;
        if (name.Equals("poses.reg", StringComparison.OrdinalIgnoreCase))
            return true;
        string ext = Path.GetExtension(name);
        return ext.Equals(".gnss", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".imu", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Wykrywa wiersze sesja FOSS IMU: <c>t_ns</c> + 6 floatów (t często &gt; 1e10).
    /// Kolejność triad bywa <c>ax ay az gx gy gz</c> albo <c>gx gy gz ax ay az</c> — układ mapuje ContinuousScanAssembler.
    /// </summary>
    public static bool LooksLikeImuCsv(string path)
    {
        try
        {
            foreach (var line in File.ReadLines(path).Take(12))
            {
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#' || line.StartsWith("//", StringComparison.Ordinal))
                    continue;
                var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 7) return false;
                if (!long.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long t)) return false;
                if (t < 1_000_000_000L) return false; // ns-ish timestamp
                for (int i = 1; i < 7; i++)
                {
                    if (!double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return false;
                    if (!double.IsFinite(v) || Math.Abs(v) > 200) return false; // accel/gyro, not meters-CRS
                }
                return true;
            }
        }
        catch
        {
            return false;
        }
        return false;
    }

    /// <summary>Zaznaczenie lidar*.laz + imu*.csv z jednego folderu continuousScanning.</summary>
    public static bool TryGetContinuousScanFolder(IReadOnlyList<string> paths, out string folder)
    {
        folder = "";
        if (paths.Count < 2) return false;
        int laz = 0, imu = 0;
        string? dir = null;
        foreach (var path in paths)
        {
            string name = Path.GetFileName(path);
            string? d = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(d)) return false;
            dir ??= d;
            if (!string.Equals(dir, d, StringComparison.OrdinalIgnoreCase)) return false;
            if (name.StartsWith("lidar", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".laz", StringComparison.OrdinalIgnoreCase))
                laz++;
            else if (name.StartsWith("imu", StringComparison.OrdinalIgnoreCase) &&
                     name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                imu++;
        }
        if (laz < 2 || imu < 1) return false;
        folder = dir!;
        return Directory.Exists(folder);
    }

    /// <summary>
    /// LAS: gęściej trzymaj wskazane klasy (np. ASPRS 4/5 drzewa), rzadziej resztę —
    /// trening minority-class bez jitter-oversample psującego cechy geometryczne.
    /// </summary>
    public static async Task<PointCloudBuffer> LoadLasPreferClassesAsync(
        string path,
        IReadOnlyCollection<byte> preferClasses,
        IProgress<PointCloudLoadProgress>? progress = null,
        CancellationToken ct = default,
        int preferEveryNth = 1,
        int restEveryNth = 40,
        int maxPreferPoints = 80_000,
        int maxRestPoints = 120_000)
    {
        if (preferClasses is null || preferClasses.Count == 0)
            return await LoadAsync(path, progress, ct, everyNth: restEveryNth,
                maxPoints: maxPreferPoints + maxRestPoints).ConfigureAwait(false);

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".las")
        {
            // LAZ / inne: gęstszy uniform subsample (brak stream-filter w LAZ IO).
            return await LoadAsync(path, progress, ct, everyNth: Math.Max(1, preferEveryNth),
                maxPoints: maxPreferPoints + maxRestPoints).ConfigureAwait(false);
        }

        preferEveryNth = Math.Max(1, preferEveryNth);
        restEveryNth = Math.Max(1, restEveryNth);
        var preferSet = preferClasses is HashSet<byte> hs
            ? hs
            : new HashSet<byte>(preferClasses);

        await using var fs = File.OpenRead(path);
        var header = new byte[375];
        int headerRead = await fs.ReadAsync(header.AsMemory(0, 375), ct).ConfigureAwait(false);
        if (headerRead < 227 || header[0] != (byte)'L' || header[1] != (byte)'A'
            || header[2] != (byte)'S' || header[3] != (byte)'F')
            throw new InvalidDataException("Nieprawidłowy nagłówek LAS.");

        uint pointOffset = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(96, 4));
        byte pointFormat = header[104];
        ushort pointLen = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(105, 2));
        uint legacyCount = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(107, 4));
        double xScale = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(131, 8));
        double yScale = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(139, 8));
        double zScale = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(147, 8));
        double xOffset = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(155, 8));
        double yOffset = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(163, 8));
        double zOffset = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(171, 8));

        ulong pointCount = legacyCount;
        byte verMajor = header[24];
        byte verMinor = header[25];
        if (verMajor == 1 && verMinor >= 4 && headerRead >= 375)
            pointCount = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(247, 8));

        if (pointFormat >= 128)
            return await PointCloudLazIo.LoadAsync(path, progress, ct, null, preferEveryNth,
                maxPreferPoints + maxRestPoints).ConfigureAwait(false);

        long fileLen = fs.Length;
        ulong est = pointLen > 0 && fileLen > pointOffset ? (ulong)((fileLen - pointOffset) / pointLen) : 0;
        if (est > 1 && (pointCount <= 1 || pointCount > est + 8))
            pointCount = est;

        var cloud = new PointCloudBuffer
        {
            Name = Path.GetFileNameWithoutExtension(path),
            SourcePath = path
        };
        cloud.EnsureCapacity(Math.Min(maxPreferPoints + maxRestPoints + 1024, 512_000));
        cloud.EnableClassificationChannel();
        fs.Seek(pointOffset, SeekOrigin.Begin);

        var pointBuf = new byte[pointLen];
        bool hasRgb = pointFormat is 2 or 3 or 5 or 7 or 8;
        bool hasGps = pointFormat is 1 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10;
        int preferKept = 0, restKept = 0;
        long preferSeen = 0, restSeen = 0;

        for (ulong i = 0; i < pointCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            int got = await fs.ReadAsync(pointBuf.AsMemory(0, pointLen), ct).ConfigureAwait(false);
            if (got < pointLen) break;

            byte returnFlags = pointBuf[14];
            byte clsByte = pointBuf[15];
            byte classification = (byte)(clsByte & 0x1F);
            if (pointFormat >= 6 && pointLen > 16)
                classification = pointBuf[16];

            bool prefer = preferSet.Contains(classification);
            if (prefer)
            {
                preferSeen++;
                if (preferKept >= maxPreferPoints) continue;
                if ((preferSeen - 1) % preferEveryNth != 0) continue;
            }
            else
            {
                restSeen++;
                if (restKept >= maxRestPoints) continue;
                if ((restSeen - 1) % restEveryNth != 0) continue;
            }

            int xi = BinaryPrimitives.ReadInt32LittleEndian(pointBuf.AsSpan(0, 4));
            int yi = BinaryPrimitives.ReadInt32LittleEndian(pointBuf.AsSpan(4, 4));
            int zi = BinaryPrimitives.ReadInt32LittleEndian(pointBuf.AsSpan(8, 4));
            ushort inten = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(12, 2));
            byte returnNumber;
            float scanAngleDeg = 0f;
            ushort pointSource = 0;
            if (pointFormat >= 6)
            {
                returnNumber = (byte)(returnFlags & 0x0F);
                if (pointLen >= 20)
                    scanAngleDeg = BinaryPrimitives.ReadInt16LittleEndian(pointBuf.AsSpan(18, 2)) * 0.006f;
                if (pointLen >= 22)
                    pointSource = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(20, 2));
            }
            else
            {
                returnNumber = (byte)(returnFlags & 0x07);
                if (pointLen >= 17)
                    scanAngleDeg = (sbyte)pointBuf[16];
                if (pointLen >= 20)
                    pointSource = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(18, 2));
            }

            double x = xi * xScale + xOffset;
            double y = yi * yScale + yOffset;
            double z = zi * zScale + zOffset;
            byte r = 200, g = 200, b = 200;
            if (hasRgb)
            {
                int rgbOff = pointFormat is 2 or 3 ? 20 : 30;
                if (rgbOff + 6 <= pointLen)
                {
                    ushort rr = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(rgbOff, 2));
                    ushort gg = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(rgbOff + 2, 2));
                    ushort bb = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(rgbOff + 4, 2));
                    r = (byte)(rr > 255 ? rr >> 8 : rr);
                    g = (byte)(gg > 255 ? gg >> 8 : gg);
                    b = (byte)(bb > 255 ? bb >> 8 : bb);
                }
            }

            double? gps = null;
            if (hasGps && pointLen >= 28)
            {
                int gpsOff = pointFormat is 1 or 3 ? 20 : 22;
                if (gpsOff + 8 <= pointLen)
                    gps = BinaryPrimitives.ReadDoubleLittleEndian(pointBuf.AsSpan(gpsOff, 8));
            }

            cloud.AddWorldPoint(
                x, y, z, inten, r, g, b, gps, classification,
                station: pointSource,
                returnNumber: returnNumber == 0 ? null : returnNumber,
                scanAngleDeg: scanAngleDeg);

            if (prefer) preferKept++; else restKept++;
            int kept = preferKept + restKept;
            if ((kept % DefaultChunkSize) == 0)
            {
                progress?.Report(new PointCloudLoadProgress(cloud.Count,
                    pointCount > 0 ? i / (double)pointCount : 0, path));
                await Task.Yield();
            }

            if (preferKept >= maxPreferPoints && restKept >= maxRestPoints)
                break;
        }

        cloud.Trim();
        progress?.Report(new PointCloudLoadProgress(cloud.Count, 1, path));
        return cloud;
    }

    public static async Task SaveXyzAsync(PointCloudBuffer cloud, string path, CancellationToken ct = default)
    {
        await using var writer = new StreamWriter(path, false, Encoding.UTF8);
        int n = cloud.Count;
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            double x = cloud.OriginX + cloud.X[i];
            double y = cloud.OriginY + cloud.Y[i];
            double z = cloud.OriginZ + cloud.Z[i];
            if (cloud.HasIntensity)
                await writer.WriteLineAsync($"{Inv(x)} {Inv(y)} {Inv(z)} {Inv(cloud.Intensity[i])}").ConfigureAwait(false);
            else
                await writer.WriteLineAsync($"{Inv(x)} {Inv(y)} {Inv(z)}").ConfigureAwait(false);
            if ((i & 0xFFFF) == 0)
                await Task.Yield();
        }
    }

    public static async Task SaveTrajectoryCsvAsync(IReadOnlyList<TrajectoryPose> poses, string path, CancellationToken ct = default)
    {
        await File.WriteAllTextAsync(path, SerializeTrajectoryCsv(poses), Encoding.UTF8, ct).ConfigureAwait(false);
    }

    public static string SerializeTrajectoryCsv(IReadOnlyList<TrajectoryPose> poses)
    {
        var sb = new StringBuilder();
        sb.AppendLine("time,x,y,z,yaw,pitch,roll,label");
        foreach (var p in poses)
        {
            sb.Append(Inv(p.Time)).Append(',')
                .Append(Inv(p.X)).Append(',')
                .Append(Inv(p.Y)).Append(',')
                .Append(Inv(p.Z)).Append(',')
                .Append(Inv(p.Yaw)).Append(',')
                .Append(Inv(p.Pitch)).Append(',')
                .Append(Inv(p.Roll)).Append(',')
                .Append(Escape(p.Label)).AppendLine();
        }
        return sb.ToString();
    }

    public static async Task<List<TrajectoryPose>> LoadTrajectoryCsvAsync(string path, CancellationToken ct = default)
    {
        string text = await File.ReadAllTextAsync(path, Encoding.UTF8, ct).ConfigureAwait(false);
        return ParseTrajectoryCsv(text);
    }

    public static List<TrajectoryPose> ParseTrajectoryCsv(string csv)
    {
        var list = new List<TrajectoryPose>();
        using var reader = new StringReader(csv);
        string? line;
        bool headerSkipped = false;
        while ((line = reader.ReadLine()) is not null)
        {
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (!headerSkipped && line.StartsWith("time", StringComparison.OrdinalIgnoreCase))
            {
                headerSkipped = true;
                continue;
            }
            headerSkipped = true;
            var parts = SplitCsv(line);
            if (parts.Length < 4) continue;
            if (!TryD(parts[0], out double t)) t = list.Count;
            if (!TryD(parts[1], out double x) || !TryD(parts[2], out double y) || !TryD(parts[3], out double z))
                continue;
            double yaw = 0, pitch = 0, roll = 0;
            if (parts.Length >= 5) TryD(parts[4], out yaw);
            if (parts.Length >= 6) TryD(parts[5], out pitch);
            if (parts.Length >= 7) TryD(parts[6], out roll);
            string label = parts.Length >= 8 ? parts[7].Trim() : "";
            list.Add(new TrajectoryPose
            {
                Time = t, X = x, Y = y, Z = z,
                Yaw = yaw, Pitch = pitch, Roll = roll, Label = label
            });
        }
        return list;
    }

    /// <summary>
    /// GCP CSV: id,local_x,local_y,local_z,geo_x,geo_y,geo_z[,weight]
    /// </summary>
    public static async Task<List<GroundControlPoint>> LoadGcpCsvAsync(string path, CancellationToken ct = default)
    {
        var list = new List<GroundControlPoint>();
        await using var fs = File.OpenRead(path);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string? line;
        bool headerSkipped = false;
        while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
        {
            ct.ThrowIfCancellationRequested();
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (!headerSkipped && line.Contains("local", StringComparison.OrdinalIgnoreCase))
            {
                headerSkipped = true;
                continue;
            }
            headerSkipped = true;
            var parts = SplitCsv(line);
            if (parts.Length < 7) continue;
            if (!TryD(parts[1], out double lx) || !TryD(parts[2], out double ly) || !TryD(parts[3], out double lz))
                continue;
            if (!TryD(parts[4], out double gx) || !TryD(parts[5], out double gy) || !TryD(parts[6], out double gz))
                continue;
            double w = 1.0;
            if (parts.Length >= 8) TryD(parts[7], out w);
            list.Add(new GroundControlPoint
            {
                Id = parts[0].Trim(),
                LocalX = lx, LocalY = ly, LocalZ = lz,
                GeoX = gx, GeoY = gy, GeoZ = gz,
                Weight = w <= 0 ? 1 : w
            });
        }
        return list;
    }

    public static async Task SaveGcpCsvAsync(IReadOnlyList<GroundControlPoint> gcps, string path, CancellationToken ct = default)
    {
        await using var writer = new StreamWriter(path, false, Encoding.UTF8);
        await writer.WriteLineAsync("id,local_x,local_y,local_z,geo_x,geo_y,geo_z,weight").ConfigureAwait(false);
        foreach (var g in gcps)
        {
            ct.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(
                $"{Escape(g.Id)},{Inv(g.LocalX)},{Inv(g.LocalY)},{Inv(g.LocalZ)},{Inv(g.GeoX)},{Inv(g.GeoY)},{Inv(g.GeoZ)},{Inv(g.Weight)}")
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Tarcze TLS CSV: id,station,scan_x,scan_y,scan_z[,control_x,control_y,control_z[,radius]]
    /// </summary>
    public static async Task<List<TlsSurveyTarget>> LoadTlsTargetsCsvAsync(string path, CancellationToken ct = default)
    {
        var list = new List<TlsSurveyTarget>();
        await using var fs = File.OpenRead(path);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string? line;
        bool headerSkipped = false;
        while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
        {
            ct.ThrowIfCancellationRequested();
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (!headerSkipped && line.Contains("scan", StringComparison.OrdinalIgnoreCase))
            {
                headerSkipped = true;
                continue;
            }
            headerSkipped = true;
            var parts = SplitCsv(line);
            if (parts.Length < 5) continue;
            if (!int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int station))
                continue;
            if (!TryD(parts[2], out double sx) || !TryD(parts[3], out double sy) || !TryD(parts[4], out double sz))
                continue;
            double? cx = null, cy = null, cz = null;
            double radius = 0.0725;
            if (parts.Length >= 8 && TryD(parts[5], out double gx) && TryD(parts[6], out double gy) && TryD(parts[7], out double gz))
            {
                cx = gx; cy = gy; cz = gz;
            }
            if (parts.Length >= 9) TryD(parts[8], out radius);
            list.Add(new TlsSurveyTarget
            {
                Id = parts[0].Trim(),
                StationIndex = station,
                StationLabel = $"st{station}",
                ScanX = sx, ScanY = sy, ScanZ = sz,
                ControlX = cx, ControlY = cy, ControlZ = cz,
                RadiusMeters = radius
            });
        }
        return list;
    }

    /// <summary>
    /// Lista kontrolna tarcz: id,a,b,h — bez współrzędnych skanera.
    /// Kolejność osi dopasowuje się później do bbox chmury.
    /// </summary>
    public static async Task<List<(string Id, double A, double B, double H)>> LoadTlsControlListAsync(
        string path, CancellationToken ct = default)
    {
        var list = new List<(string Id, double A, double B, double H)>();
        await using var fs = File.OpenRead(path);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string? line;
        while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
        {
            ct.ThrowIfCancellationRequested();
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = SplitCsv(line);
            if (parts.Length < 4) continue;
            if (parts[0].Contains("id", StringComparison.OrdinalIgnoreCase)) continue;
            if (!TryD(parts[1], out double a) || !TryD(parts[2], out double b) || !TryD(parts[3], out double h))
                continue;
            if (int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                continue;
            list.Add((parts[0].Trim(), a, b, h));
        }
        return list;
    }

    private static string[] SplitCsv(string line)
    {
        if (line.Contains(';') && !line.Contains(','))
            return line.Split(';');
        return line.Split(',');
    }

    private static bool TryD(string s, out double v) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    private static async Task<PointCloudBuffer> LoadTextAsync(
        string path, IProgress<PointCloudLoadProgress>? progress, CancellationToken ct, Action<PointCloudBuffer>? onChunk)
    {
        var cloud = new PointCloudBuffer
        {
            Name = Path.GetFileNameWithoutExtension(path),
            SourcePath = path
        };

        long fileLen = new FileInfo(path).Length;
        await using var fs = File.OpenRead(path);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
        string? line;
        long readBytes = 0;
        int lineNo = 0;
        int sinceChunk = 0;

        while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
        {
            lineNo++;
            readBytes += line.Length + 1;
            if (string.IsNullOrWhiteSpace(line) || line[0] == '#' || line.StartsWith("//", StringComparison.Ordinal))
                continue;

            if (!TryParseTextPoint(line, out double x, out double y, out double z, out float intensity, out byte r, out byte g, out byte b))
                continue;

            cloud.AddWorldPoint(x, y, z, intensity, r, g, b);
            sinceChunk++;
            if (sinceChunk >= DefaultChunkSize)
            {
                sinceChunk = 0;
                progress?.Report(new PointCloudLoadProgress(cloud.Count, fileLen > 0 ? readBytes / (double)fileLen : 0, path));
                onChunk?.Invoke(cloud);
                await Task.Yield();
            }
        }

        cloud.Trim();
        progress?.Report(new PointCloudLoadProgress(cloud.Count, 1, path));
        onChunk?.Invoke(cloud);
        return cloud;
    }

    private static bool TryParseTextPoint(string line, out double x, out double y, out double z, out float intensity, out byte r, out byte g, out byte b)
    {
        x = y = z = 0;
        intensity = 0;
        r = g = b = 200;
        var parts = line.Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return false;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)) return false;
        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) return false;
        if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z)) return false;
        if (parts.Length >= 4 && float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float inten))
            intensity = inten;
        if (parts.Length >= 6 &&
            byte.TryParse(parts[^3], NumberStyles.Integer, CultureInfo.InvariantCulture, out r) &&
            byte.TryParse(parts[^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out g) &&
            byte.TryParse(parts[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out b))
        {
            // ok
        }
        return true;
    }

    private static async Task<PointCloudBuffer> LoadPlyAsync(
        string path, IProgress<PointCloudLoadProgress>? progress, CancellationToken ct, Action<PointCloudBuffer>? onChunk)
    {
        // Uproszczony PLY: ASCII lub binary_little_endian z x y z [intensity|red green blue]
        await using var fs = File.OpenRead(path);
        using var headerReader = new StreamReader(fs, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        string? line;
        int vertexCount = 0;
        bool binary = false;
        bool little = true;
        var props = new List<string>();
        while ((line = await headerReader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
        {
            if (line.StartsWith("format binary_little_endian", StringComparison.OrdinalIgnoreCase))
            {
                binary = true;
                little = true;
            }
            else if (line.StartsWith("format binary_big_endian", StringComparison.OrdinalIgnoreCase))
            {
                binary = true;
                little = false;
            }
            else if (line.StartsWith("element vertex", StringComparison.OrdinalIgnoreCase))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 3) int.TryParse(p[2], out vertexCount);
            }
            else if (line.StartsWith("property", StringComparison.OrdinalIgnoreCase))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 3) props.Add(p[^1].ToLowerInvariant());
            }
            else if (line.StartsWith("end_header", StringComparison.OrdinalIgnoreCase))
                break;
        }

        long headerEnd = fs.Position;
        // StreamReader may have buffered past header — re-open from known approach:
        // For ASCII, continue with StreamReader; for binary, seek carefully.
        var cloud = new PointCloudBuffer
        {
            Name = Path.GetFileNameWithoutExtension(path),
            SourcePath = path
        };
        cloud.EnsureCapacity(Math.Max(vertexCount, 1024));

        if (!binary)
        {
            fs.Seek(0, SeekOrigin.Begin);
            using var full = new StreamReader(fs, Encoding.ASCII);
            while ((line = await full.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                if (line.StartsWith("end_header", StringComparison.OrdinalIgnoreCase))
                    break;
            }

            int loaded = 0;
            while (loaded < vertexCount && (line = await full.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                if (!TryParseTextPoint(line, out double x, out double y, out double z, out float intensity, out byte r, out byte g, out byte b))
                    continue;
                cloud.AddWorldPoint(x, y, z, intensity, r, g, b);
                loaded++;
                if ((loaded % DefaultChunkSize) == 0)
                {
                    progress?.Report(new PointCloudLoadProgress(loaded, vertexCount > 0 ? loaded / (double)vertexCount : 0, path));
                    onChunk?.Invoke(cloud);
                    await Task.Yield();
                }
            }
        }
        else
        {
            // Re-read header bytes to find end_header exactly
            fs.Seek(0, SeekOrigin.Begin);
            var buf = new byte[Math.Min(fs.Length, 1_000_000)];
            int nread = await fs.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
            string headerText = Encoding.ASCII.GetString(buf, 0, nread);
            int endIdx = headerText.IndexOf("end_header", StringComparison.OrdinalIgnoreCase);
            if (endIdx < 0) throw new InvalidDataException("PLY: brak end_header.");
            int dataStart = headerText.IndexOf('\n', endIdx);
            if (dataStart < 0) throw new InvalidDataException("PLY: uszkodzony nagłówek.");
            dataStart++;
            fs.Seek(dataStart, SeekOrigin.Begin);

            int stride = 0;
            var sizes = new List<int>();
            foreach (var propLine in headerText.Split('\n'))
            {
                if (!propLine.StartsWith("property", StringComparison.OrdinalIgnoreCase)) continue;
                var p = propLine.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 3) continue;
                int sz = PlyTypeSize(p[1]);
                sizes.Add(sz);
                stride += sz;
            }

            int ix = props.IndexOf("x");
            int iy = props.IndexOf("y");
            int iz = props.IndexOf("z");
            int ii = props.FindIndex(p => p is "intensity" or "scalar_intensity");
            int ir = props.IndexOf("red");
            int ig = props.IndexOf("green");
            int ib = props.IndexOf("blue");
            if (ix < 0 || iy < 0 || iz < 0)
                throw new InvalidDataException("PLY: brak właściwości x/y/z.");

            var pointBuf = new byte[stride];
            for (int i = 0; i < vertexCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                int got = await fs.ReadAsync(pointBuf.AsMemory(0, stride), ct).ConfigureAwait(false);
                if (got < stride) break;
                double x = ReadFloatProp(pointBuf, sizes, ix, little);
                double y = ReadFloatProp(pointBuf, sizes, iy, little);
                double z = ReadFloatProp(pointBuf, sizes, iz, little);
                float intensity = ii >= 0 ? (float)ReadFloatProp(pointBuf, sizes, ii, little) : 0f;
                byte r = ir >= 0 ? (byte)Math.Clamp(ReadIntProp(pointBuf, sizes, ir, little), 0, 255) : (byte)200;
                byte g = ig >= 0 ? (byte)Math.Clamp(ReadIntProp(pointBuf, sizes, ig, little), 0, 255) : (byte)200;
                byte b = ib >= 0 ? (byte)Math.Clamp(ReadIntProp(pointBuf, sizes, ib, little), 0, 255) : (byte)200;
                cloud.AddWorldPoint(x, y, z, intensity, r, g, b);
                if ((i % DefaultChunkSize) == 0)
                {
                    progress?.Report(new PointCloudLoadProgress(i + 1, vertexCount > 0 ? (i + 1) / (double)vertexCount : 0, path));
                    onChunk?.Invoke(cloud);
                    await Task.Yield();
                }
            }

            _ = headerEnd;
        }

        cloud.Trim();
        progress?.Report(new PointCloudLoadProgress(cloud.Count, 1, path));
        onChunk?.Invoke(cloud);
        return cloud;
    }

    private static int PlyTypeSize(string type) => type.ToLowerInvariant() switch
    {
        "char" or "int8" => 1,
        "uchar" or "uint8" => 1,
        "short" or "int16" => 2,
        "ushort" or "uint16" => 2,
        "int" or "int32" => 4,
        "uint" or "uint32" => 4,
        "float" or "float32" => 4,
        "double" or "float64" => 8,
        _ => 4
    };

    private static double ReadFloatProp(byte[] buf, List<int> sizes, int propIndex, bool little)
    {
        int offset = 0;
        for (int i = 0; i < propIndex; i++) offset += sizes[i];
        int sz = sizes[propIndex];
        ReadOnlySpan<byte> s = buf.AsSpan(offset, sz);
        if (sz == 4)
            return little ? BinaryPrimitives.ReadSingleLittleEndian(s) : BinaryPrimitives.ReadSingleBigEndian(s);
        if (sz == 8)
            return little ? BinaryPrimitives.ReadDoubleLittleEndian(s) : BinaryPrimitives.ReadDoubleBigEndian(s);
        return ReadIntProp(buf, sizes, propIndex, little);
    }

    private static int ReadIntProp(byte[] buf, List<int> sizes, int propIndex, bool little)
    {
        int offset = 0;
        for (int i = 0; i < propIndex; i++) offset += sizes[i];
        int sz = sizes[propIndex];
        ReadOnlySpan<byte> s = buf.AsSpan(offset, sz);
        return sz switch
        {
            1 => s[0],
            2 => little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s),
            4 => (int)(little ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s)),
            _ => 0
        };
    }

    private static async Task<PointCloudBuffer> LoadLasAsync(
        string path, IProgress<PointCloudLoadProgress>? progress, CancellationToken ct, Action<PointCloudBuffer>? onChunk,
        int everyNth = 1, int maxPoints = 0)
    {
        await using var fs = File.OpenRead(path);
        var header = new byte[375];
        int headerRead = await fs.ReadAsync(header.AsMemory(0, 375), ct).ConfigureAwait(false);
        if (headerRead < 227 || header[0] != (byte)'L' || header[1] != (byte)'A' || header[2] != (byte)'S' || header[3] != (byte)'F')
            throw new InvalidDataException("Nieprawidłowy nagłówek LAS.");

        uint pointOffset = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(96, 4));
        byte pointFormat = header[104];
        ushort pointLen = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(105, 2));
        uint legacyCount = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(107, 4));
        double xScale = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(131, 8));
        double yScale = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(139, 8));
        double zScale = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(147, 8));
        double xOffset = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(155, 8));
        double yOffset = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(163, 8));
        double zOffset = BinaryPrimitives.ReadDoubleLittleEndian(header.AsSpan(171, 8));

        ulong pointCount = legacyCount;
        byte verMajor = header[24];
        byte verMinor = header[25];
        if (verMajor == 1 && verMinor >= 4 && headerRead >= 375)
            pointCount = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(247, 8));

        // Skompresowany LAS → LASzip
        if (pointFormat >= 128)
            return await PointCloudLazIo.LoadAsync(path, progress, ct, onChunk, everyNth, maxPoints).ConfigureAwait(false);

        long fileLen = fs.Length;
        ulong est = pointLen > 0 && fileLen > pointOffset ? (ulong)((fileLen - pointOffset) / pointLen) : 0;
        if (est > 1 && (pointCount <= 1 || pointCount > est + 8))
            pointCount = est;

        everyNth = Math.Max(1, everyNth);
        if (maxPoints > 0 && pointCount > 0)
        {
            ulong keptIfNth = (pointCount + (ulong)everyNth - 1) / (ulong)everyNth;
            if (keptIfNth > (ulong)maxPoints)
            {
                ulong stride = (pointCount + (ulong)maxPoints - 1) / (ulong)maxPoints;
                if (stride > (ulong)everyNth)
                    everyNth = (int)Math.Min(int.MaxValue, (long)stride);
            }
        }
        var cloud = new PointCloudBuffer
        {
            Name = Path.GetFileNameWithoutExtension(path),
            SourcePath = path
        };
        long expect = (long)pointCount / everyNth;
        if (maxPoints > 0) expect = Math.Min(expect, maxPoints);
        cloud.EnsureCapacity((int)Math.Min(Math.Max(expect, 1024), int.MaxValue));
        cloud.EnableClassificationChannel();
        fs.Seek(pointOffset, SeekOrigin.Begin);

        var pointBuf = new byte[pointLen];
        bool hasRgb = pointFormat is 2 or 3 or 5 or 7 or 8;
        bool hasGps = pointFormat is 1 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10;
        long kept = 0;
        for (ulong i = 0; i < pointCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            int got = await fs.ReadAsync(pointBuf.AsMemory(0, pointLen), ct).ConfigureAwait(false);
            if (got < pointLen) break;
            if ((long)(i % (ulong)everyNth) != 0) continue;

            int xi = BinaryPrimitives.ReadInt32LittleEndian(pointBuf.AsSpan(0, 4));
            int yi = BinaryPrimitives.ReadInt32LittleEndian(pointBuf.AsSpan(4, 4));
            int zi = BinaryPrimitives.ReadInt32LittleEndian(pointBuf.AsSpan(8, 4));
            ushort inten = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(12, 2));
            byte returnFlags = pointBuf[14];
            byte clsByte = pointBuf[15];
            byte classification = (byte)(clsByte & 0x1F);
            byte returnNumber;
            float scanAngleDeg = 0f;
            ushort pointSource = 0;
            if (pointFormat >= 6)
            {
                returnNumber = (byte)(returnFlags & 0x0F);
                if (pointLen > 16)
                    classification = pointBuf[16]; // extended classification
                if (pointLen >= 20)
                    scanAngleDeg = BinaryPrimitives.ReadInt16LittleEndian(pointBuf.AsSpan(18, 2)) * 0.006f;
                if (pointLen >= 22)
                    pointSource = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(20, 2));
            }
            else
            {
                returnNumber = (byte)(returnFlags & 0x07);
                if (pointLen >= 17)
                    scanAngleDeg = (sbyte)pointBuf[16];
                if (pointLen >= 20)
                    pointSource = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(18, 2));
            }

            double x = xi * xScale + xOffset;
            double y = yi * yScale + yOffset;
            double z = zi * zScale + zOffset;
            byte r = 200, g = 200, b = 200;
            if (hasRgb)
            {
                int rgbOff = pointFormat is 2 or 3 ? 20 : 30;
                if (rgbOff + 6 <= pointLen)
                {
                    ushort rr = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(rgbOff, 2));
                    ushort gg = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(rgbOff + 2, 2));
                    ushort bb = BinaryPrimitives.ReadUInt16LittleEndian(pointBuf.AsSpan(rgbOff + 4, 2));
                    r = (byte)(rr > 255 ? rr >> 8 : rr);
                    g = (byte)(gg > 255 ? gg >> 8 : gg);
                    b = (byte)(bb > 255 ? bb >> 8 : bb);
                }
            }

            double? gps = null;
            if (hasGps && pointLen >= 28)
            {
                int gpsOff = pointFormat is 1 or 3 ? 20 : 22;
                if (gpsOff + 8 <= pointLen)
                    gps = BinaryPrimitives.ReadDoubleLittleEndian(pointBuf.AsSpan(gpsOff, 8));
            }

            cloud.AddWorldPoint(
                x, y, z, inten, r, g, b, gps, classification,
                station: pointSource,
                returnNumber: returnNumber == 0 ? null : returnNumber,
                scanAngleDeg: scanAngleDeg);
            kept++;
            if ((kept % DefaultChunkSize) == 0)
            {
                progress?.Report(new PointCloudLoadProgress(cloud.Count, pointCount > 0 ? i / (double)pointCount : 0, path));
                onChunk?.Invoke(cloud);
                await Task.Yield();
            }

            if (maxPoints > 0 && kept >= maxPoints)
                break;
        }

        cloud.Trim();
        progress?.Report(new PointCloudLoadProgress(cloud.Count, 1, path));
        onChunk?.Invoke(cloud);
        return cloud;
    }

    private static string Inv(double v) => v.ToString("G17", CultureInfo.InvariantCulture);
    private static string Escape(string s) => s.Replace(',', '_');
}

public readonly record struct PointCloudLoadProgress(int PointsLoaded, double Fraction, string Path);
