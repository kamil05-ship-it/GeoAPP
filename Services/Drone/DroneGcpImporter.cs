using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Import GCP nalotu: CSV id,X,Y,Z[,check|weight|note] albo punkty projektu (id,X,Y,H).
/// Osobno: pomiary na zdjęciach gcp_id,photo,u,v.
/// </summary>
public static class DroneGcpImporter
{
    public static async Task<List<DroneGcp>> LoadCsvAsync(string path, CancellationToken ct = default)
    {
        var lines = await File.ReadAllLinesAsync(path, ct).ConfigureAwait(false);
        return ParseGcpCsv(lines);
    }

    public static List<DroneGcp> ParseGcpCsv(IEnumerable<string> lines)
    {
        var raw = lines
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();
        if (raw.Count == 0) return [];

        string[] header = Split(raw[0]);
        bool hasHeader = header.Any(h =>
            h.Contains("id", StringComparison.OrdinalIgnoreCase)
            || h.Contains("x", StringComparison.OrdinalIgnoreCase)
            || h.Contains("geo", StringComparison.OrdinalIgnoreCase));

        int iId = IndexOf(header, "id", "name", "nr", "gcp");
        int iLon = IndexOf(header, "longitude", "lon", "lng");
        int iLat = IndexOf(header, "latitude", "lat");
        int iX = IndexOf(header, "geo_x", "x", "east", "y_geo"); // PL often X=north
        int iY = IndexOf(header, "geo_y", "y", "north", "x_geo");
        int iZ = IndexOf(header, "geo_z", "z", "h", "height", "alt", "elevation");
        bool geographic = iLon >= 0 && iLat >= 0;
        int iCheck = IndexOf(header, "check", "is_check", "checkpoint", "cp");
        int iWeight = IndexOf(header, "weight", "w");
        int iNote = IndexOf(header, "note", "notes", "remark");
        int iLx = IndexOf(header, "local_x", "lx");
        int iLy = IndexOf(header, "local_y", "ly");
        int iLz = IndexOf(header, "local_z", "lz");

        int start = hasHeader ? 1 : 0;
        if (!hasHeader)
        {
            iId = 0; iX = 1; iY = 2; iZ = 3; iCheck = 4;
        }

        var list = new List<DroneGcp>();
        for (int r = start; r < raw.Count; r++)
        {
            string[] cols = Split(raw[r]);
            if (cols.Length < 4) continue;
            string id = (iId >= 0 && iId < cols.Length ? cols[iId] : cols[0]).Trim();
            if (string.IsNullOrWhiteSpace(id)) continue;
            double x, y, z;
            double? lat = null, lon = null;
            if (geographic)
            {
                if (!TryD(cols, iLon, out double lonV) || !TryD(cols, iLat, out double latV)) continue;
                lon = lonV;
                lat = latV;
                x = lonV;
                y = latV;
                if (!TryD(cols, iZ >= 0 ? iZ : 3, out z)) continue;
            }
            else
            {
                if (!TryD(cols, iX >= 0 ? iX : 1, out x)) continue;
                if (!TryD(cols, iY >= 0 ? iY : 2, out y)) continue;
                if (!TryD(cols, iZ >= 0 ? iZ : 3, out z)) continue;
            }

            bool isCheck = false;
            if (iCheck >= 0 && iCheck < cols.Length)
            {
                string c = cols[iCheck].Trim();
                isCheck = c is "1" or "true" or "yes" or "check" or "cp"
                          || c.Equals("checkpoint", StringComparison.OrdinalIgnoreCase);
            }

            double w = 1.0;
            if (iWeight >= 0) TryD(cols, iWeight, out w);
            string note = iNote >= 0 && iNote < cols.Length ? cols[iNote].Trim() : "";

            var gcp = new DroneGcp
            {
                Id = id,
                GeoX = x,
                GeoY = y,
                GeoZ = z,
                LatitudeDeg = lat,
                LongitudeDeg = lon,
                Weight = w <= 0 ? 1 : w,
                IsCheckPoint = isCheck,
                Note = note
            };
            if (iLx >= 0 && TryD(cols, iLx, out double lx)
                && iLy >= 0 && TryD(cols, iLy, out double ly)
                && iLz >= 0 && TryD(cols, iLz, out double lz))
            {
                gcp.LocalX = lx;
                gcp.LocalY = ly;
                gcp.LocalZ = lz;
            }
            list.Add(gcp);
        }
        return list;
    }

    /// <summary>CSV z longitude/latitude → ENU kamer (X=wschód, Y=północ, Z=wysokość względem początku GNSS).</summary>
    public static int AssignGeographicToPhotoEnu(IList<DroneGcp> gcps, IReadOnlyList<DronePhoto> photos)
    {
        var frame = GnssLocalFrame.FromPhotos(photos);
        if (frame is null) return 0;
        int n = 0;
        foreach (var gcp in gcps)
        {
            if (gcp.LatitudeDeg is not double lat || gcp.LongitudeDeg is not double lon)
                continue;
            if (Math.Abs(gcp.GeoX - lon) > 1e-6 || Math.Abs(gcp.GeoY - lat) > 1e-6)
                continue;
            var (e, north, u) = frame.ToEnu(lat, lon, gcp.GeoZ);
            gcp.GeoX = e;
            gcp.GeoY = north;
            gcp.GeoZ = u;
            n++;
        }
        return n;
    }

    /// <summary>Import pomiarów: gcp_id,photo|filename,u,v</summary>
    public static async Task<int> LoadObservationsCsvAsync(
        string path,
        IList<DroneGcp> gcps,
        IReadOnlyList<DronePhoto> photos,
        CancellationToken ct = default)
    {
        var lines = await File.ReadAllLinesAsync(path, ct).ConfigureAwait(false);
        return ApplyObservationsCsv(lines, gcps, photos);
    }

    public static int ApplyObservationsCsv(
        IEnumerable<string> lines,
        IList<DroneGcp> gcps,
        IReadOnlyList<DronePhoto> photos)
    {
        var byId = gcps.ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
        var photoByName = photos.ToDictionary(
            p => Path.GetFileName(p.FileName),
            p => p,
            StringComparer.OrdinalIgnoreCase);
        var photoByStem = photos.ToDictionary(
            p => Path.GetFileNameWithoutExtension(p.FileName),
            p => p,
            StringComparer.OrdinalIgnoreCase);

        var raw = lines.Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();
        if (raw.Count == 0) return 0;

        string[] header = Split(raw[0]);
        bool hasHeader = header.Any(h =>
            h.Contains("gcp", StringComparison.OrdinalIgnoreCase)
            || h.Contains("photo", StringComparison.OrdinalIgnoreCase)
            || h.Contains("u", StringComparison.OrdinalIgnoreCase));

        int iGcp = IndexOf(header, "gcp", "gcp_id", "id", "point");
        int iPhoto = IndexOf(header, "photo", "filename", "file", "image", "name");
        int iU = IndexOf(header, "u", "x", "col", "px");
        int iV = IndexOf(header, "v", "y", "row", "py");
        int start = hasHeader ? 1 : 0;
        if (!hasHeader) { iGcp = 0; iPhoto = 1; iU = 2; iV = 3; }

        int added = 0;
        for (int r = start; r < raw.Count; r++)
        {
            string[] cols = Split(raw[r]);
            if (cols.Length < 4) continue;
            string gcpId = cols[iGcp >= 0 ? iGcp : 0].Trim();
            string photoKey = cols[iPhoto >= 0 ? iPhoto : 1].Trim();
            if (!TryD(cols, iU >= 0 ? iU : 2, out double u)) continue;
            if (!TryD(cols, iV >= 0 ? iV : 3, out double v)) continue;
            if (!byId.TryGetValue(gcpId, out var gcp)) continue;

            string file = Path.GetFileName(photoKey);
            string stem = Path.GetFileNameWithoutExtension(photoKey);
            DronePhoto? photo = null;
            if (photoByName.TryGetValue(file, out var byName))
                photo = byName;
            else if (photoByStem.TryGetValue(stem, out var byStem))
                photo = byStem;
            else
                photo = photos.FirstOrDefault(p => p.Id.Equals(photoKey, StringComparison.OrdinalIgnoreCase));
            if (photo is null) continue;

            // replace existing obs for same photo
            gcp.Observations.RemoveAll(o =>
                o.PhotoId == photo.Id
                || o.FileName.Equals(photo.FileName, StringComparison.OrdinalIgnoreCase));
            gcp.Observations.Add(new DroneGcpObservation
            {
                PhotoId = photo.Id,
                FileName = photo.FileName,
                U = u,
                V = v
            });
            added++;
        }
        return added;
    }

    /// <summary>Mapuj punkty projektu (id, X, Y, H) na GCP — wszystkie jako control (check=false).</summary>
    public static List<DroneGcp> FromProjectPoints(
        IEnumerable<(string Id, double X, double Y, double H)> points,
        IEnumerable<string>? checkIds = null)
    {
        var checks = new HashSet<string>(checkIds ?? [], StringComparer.OrdinalIgnoreCase);
        return points.Select(p => new DroneGcp
        {
            Id = p.Id,
            GeoX = p.X,
            GeoY = p.Y,
            GeoZ = p.H,
            IsCheckPoint = checks.Contains(p.Id),
            Note = "projekt"
        }).ToList();
    }

    private static int IndexOf(string[] header, params string[] names)
    {
        for (int i = 0; i < header.Length; i++)
        {
            string h = header[i].Trim().Trim('"').ToLowerInvariant();
            foreach (string n in names)
            {
                if (h == n) return i;
            }
        }
        // soft contains (prefer exact first)
        for (int i = 0; i < header.Length; i++)
        {
            string h = header[i].Trim().Trim('"').ToLowerInvariant();
            foreach (string n in names)
            {
                if (n.Length >= 3 && h.Contains(n, StringComparison.Ordinal)) return i;
            }
        }
        return -1;
    }

    private static bool TryD(string[] cols, int i, out double v)
    {
        v = 0;
        if (i < 0 || i >= cols.Length) return false;
        return double.TryParse(cols[i].Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    private static string[] Split(string line)
    {
        var result = new List<string>();
        var field = new System.Text.StringBuilder();
        bool q = false;
        foreach (char c in line)
        {
            if (c == '"') { q = !q; continue; }
            if ((c == ',' || c == ';' || c == '\t') && !q)
            {
                result.Add(field.ToString());
                field.Clear();
            }
            else field.Append(c);
        }
        result.Add(field.ToString());
        return result.ToArray();
    }
}
