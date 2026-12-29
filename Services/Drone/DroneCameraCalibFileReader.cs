using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Import parametrów kalibracji kamery z pliku drona / kalibracja / kalibracja / GeoAPP JSON.
/// </summary>
public static class DroneCameraCalibFileReader
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static DroneCameraCalibFileResult Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return Fail("Plik kalibracji nie istnieje.");

        string ext = Path.GetExtension(path).ToLowerInvariant();
        string text = File.ReadAllText(path);

        return ext switch
        {
            ".json" => ParseJson(text, path),
            ".yaml" or ".yml" => ParseOpenCvYaml(text, path),
            ".xml" => ParseXml(text, path),
            ".txt" or ".csv" or ".ini" => ParseKeyValue(text, path),
            _ => TryAll(text, path)
        };
    }

    /// <summary>Szukaj sidecara kalibracji obok zdjęcia (camera.json, calib.yaml, *.cam.xml…).</summary>
    public static DroneCameraCalibFileResult? TryFindSidecar(string photoPath)
    {
        if (string.IsNullOrWhiteSpace(photoPath)) return null;
        string? dir = Path.GetDirectoryName(photoPath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;

        string stem = Path.GetFileNameWithoutExtension(photoPath);
        string[] candidates =
        [
            Path.Combine(dir, "camera.json"),
            Path.Combine(dir, "calib.json"),
            Path.Combine(dir, "calibration.json"),
            Path.Combine(dir, "camera.yaml"),
            Path.Combine(dir, "calib.yaml"),
            Path.Combine(dir, stem + ".json"),
            Path.Combine(dir, stem + ".yaml"),
            Path.Combine(dir, stem + "_calib.xml"),
            Path.Combine(dir, "camera.xml")
        ];

        foreach (string c in candidates)
        {
            if (!File.Exists(c)) continue;
            var r = Load(c);
            if (r.Success) return r;
        }

        return null;
    }

    static DroneCameraCalibFileResult ParseJson(string text, string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var panel = new DroneCameraCalibrationPanelState { Source = "file-json:" + Path.GetFileName(path) };

            panel.FocalLengthMm = GetD(root, "focal_length_mm", "focalLengthMm", "f_mm", "fx_mm");
            double? fxPx = GetD(root, "fx", "Fx", "f_px");
            double? fyPx = GetD(root, "fy", "Fy");
            panel.PrincipalPointXPx = GetD(root, "cx", "Cx", "principal_point_x", "ppx");
            panel.PrincipalPointYPx = GetD(root, "cy", "Cy", "principal_point_y", "ppy");
            panel.SensorWidthMm = GetD(root, "sensor_width_mm", "sensorWidthMm", "sensor_w");
            panel.SensorHeightMm = GetD(root, "sensor_height_mm", "sensorHeightMm", "sensor_h");
            panel.PixelPitchUm = GetD(root, "pixel_pitch_um", "pixelPitchUm");
            panel.K1 = GetD(root, "k1", "K1");
            panel.K2 = GetD(root, "k2", "K2");
            panel.K3 = GetD(root, "k3", "K3");
            panel.P1 = GetD(root, "p1", "P1");
            panel.P2 = GetD(root, "p2", "P2");
            panel.ImageWidthPx = (int)(GetD(root, "width", "image_width", "w") ?? 0);
            panel.ImageHeightPx = (int)(GetD(root, "height", "image_height", "h") ?? 0);

            if (panel.FocalLengthMm is null && fxPx is > 0 && panel.SensorWidthMm is > 0 && panel.ImageWidthPx > 0)
                panel.FocalLengthMm = fxPx.Value * panel.SensorWidthMm.Value / panel.ImageWidthPx;
            else if (panel.FocalLengthMm is null && fxPx is > 0)
            {
                panel.FocalLengthMm = fxPx;
                panel.Notes = "fx stored as FocalLengthMm (px) — podaj sensor_width_mm";
            }

            if (fyPx is > 0 && panel.Notes.Length == 0)
                panel.Notes = $"fy={fyPx.Value.ToString("F2", Inv)}";

            if (!HasAny(panel))
                return Fail("JSON bez rozpoznanych pól kalibracji.");

            return new DroneCameraCalibFileResult
            {
                Success = true,
                Format = "json",
                Summary = $"Kalibracja JSON: {panel.SummaryLabel}",
                Panel = panel
            };
        }
        catch (Exception ex)
        {
            return Fail("JSON: " + ex.Message);
        }
    }

    static DroneCameraCalibFileResult ParseOpenCvYaml(string text, string path)
    {
        // Minimal YAML: camera_matrix data: [fx,0,cx, 0,fy,cy, 0,0,1] + dist_coeffs
        var panel = new DroneCameraCalibrationPanelState { Source = "file-yaml:" + Path.GetFileName(path) };
        try
        {
            var nums = Regex.Matches(text, @"[-+]?\d*\.?\d+(?:[eE][-+]?\d+)?")
                .Select(m => double.Parse(m.Value, Inv))
                .ToList();

            // Heuristic: look for "data:" block after camera_matrix
            int camIdx = text.IndexOf("camera_matrix", StringComparison.OrdinalIgnoreCase);
            int distIdx = text.IndexOf("distortion", StringComparison.OrdinalIgnoreCase);
            if (camIdx < 0) camIdx = text.IndexOf("CameraMatrix", StringComparison.OrdinalIgnoreCase);

            if (camIdx >= 0)
            {
                string slice = text[camIdx..];
                var m = Regex.Matches(slice, @"[-+]?\d*\.?\d+(?:[eE][-+]?\d+)?")
                    .Select(x => double.Parse(x.Value, Inv))
                    .Take(12)
                    .ToList();
                // Often: rows, cols, then 9 matrix values — skip ints ≈ 3
                var mat = m.Where(v => Math.Abs(v) > 3.5 || v == 0).Take(9).ToList();
                if (mat.Count < 9) mat = m.SkipWhile(v => v is >= 1 and <= 4).Take(9).ToList();
                if (mat.Count >= 6)
                {
                    panel.FocalLengthMm = mat[0]; // fx px stored; convert later if sensor known
                    panel.PrincipalPointXPx = mat.Count > 2 ? mat[2] : null;
                    panel.PrincipalPointYPx = mat.Count > 5 ? mat[5] : null;
                    panel.Notes = $"kalibracja fx_px={mat[0].ToString("F2", Inv)} fy_px={(mat.Count > 4 ? mat[4] : mat[0]).ToString("F2", Inv)}";
                }
            }

            if (distIdx >= 0)
            {
                string slice = text[distIdx..];
                var d = Regex.Matches(slice, @"[-+]?\d*\.?\d+(?:[eE][-+]?\d+)?")
                    .Select(x => double.Parse(x.Value, Inv))
                    .Where(v => Math.Abs(v) < 10)
                    .Take(8)
                    .ToList();
                if (d.Count >= 1) panel.K1 = d[0];
                if (d.Count >= 2) panel.K2 = d[1];
                if (d.Count >= 3) panel.P1 = d[2];
                if (d.Count >= 4) panel.P2 = d[3];
                if (d.Count >= 5) panel.K3 = d[4];
            }

            // image_width / sensor
            panel.ImageWidthPx = (int)(FindKeyDouble(text, "image_width", "width") ?? 0);
            panel.ImageHeightPx = (int)(FindKeyDouble(text, "image_height", "height") ?? 0);
            panel.SensorWidthMm = FindKeyDouble(text, "sensor_width", "sensorWidthMm");

            if (panel.FocalLengthMm is > 0 && panel.SensorWidthMm is > 0 && panel.ImageWidthPx > 0)
                panel.FocalLengthMm = panel.FocalLengthMm.Value * panel.SensorWidthMm.Value / panel.ImageWidthPx;

            if (!HasAny(panel) && nums.Count >= 6)
            {
                panel.FocalLengthMm = nums[0];
                panel.PrincipalPointXPx = nums[2];
                panel.PrincipalPointYPx = nums[5];
            }

            if (!HasAny(panel))
                return Fail("YAML bez rozpoznanej macierzy kamery.");

            return new DroneCameraCalibFileResult
            {
                Success = true,
                Format = "opencv-yaml",
                Summary = $"Kalibracja YAML: {panel.SummaryLabel}",
                Panel = panel
            };
        }
        catch (Exception ex)
        {
            return Fail("YAML: " + ex.Message);
        }
    }

    static DroneCameraCalibFileResult ParseXml(string text, string path)
    {
        try
        {
            var doc = XDocument.Parse(text);
            var panel = new DroneCameraCalibrationPanelState { Source = "file-xml:" + Path.GetFileName(path) };

            // kalibracja / własny: <calibration> <f> <cx> <cy> <k1>…
            string? F(params string[] names)
            {
                foreach (string n in names)
                {
                    var el = doc.Descendants().FirstOrDefault(e =>
                        e.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase));
                    if (el is not null && double.TryParse(el.Value, NumberStyles.Float, Inv, out double v))
                        return el.Value;
                }
                return null;
            }

            if (double.TryParse(F("f", "focal", "fx"), NumberStyles.Float, Inv, out double f))
                panel.FocalLengthMm = f;
            if (double.TryParse(F("cx", "ppx"), NumberStyles.Float, Inv, out double cx))
                panel.PrincipalPointXPx = cx;
            if (double.TryParse(F("cy", "ppy"), NumberStyles.Float, Inv, out double cy))
                panel.PrincipalPointYPx = cy;
            if (double.TryParse(F("k1"), NumberStyles.Float, Inv, out double k1)) panel.K1 = k1;
            if (double.TryParse(F("k2"), NumberStyles.Float, Inv, out double k2)) panel.K2 = k2;
            if (double.TryParse(F("k3"), NumberStyles.Float, Inv, out double k3)) panel.K3 = k3;
            if (double.TryParse(F("p1"), NumberStyles.Float, Inv, out double p1)) panel.P1 = p1;
            if (double.TryParse(F("p2"), NumberStyles.Float, Inv, out double p2)) panel.P2 = p2;
            if (double.TryParse(F("width"), NumberStyles.Float, Inv, out double w))
                panel.ImageWidthPx = (int)w;
            if (double.TryParse(F("height"), NumberStyles.Float, Inv, out double h))
                panel.ImageHeightPx = (int)h;
            if (double.TryParse(F("sensor_width", "sensorWidth"), NumberStyles.Float, Inv, out double sw))
                panel.SensorWidthMm = sw;

            if (!HasAny(panel))
                return Fail("XML bez pól kalibracji.");

            return new DroneCameraCalibFileResult
            {
                Success = true,
                Format = "xml",
                Summary = $"Kalibracja XML: {panel.SummaryLabel}",
                Panel = panel
            };
        }
        catch (Exception ex)
        {
            return Fail("XML: " + ex.Message);
        }
    }

    static DroneCameraCalibFileResult ParseKeyValue(string text, string path)
    {
        var panel = new DroneCameraCalibrationPanelState { Source = "file-kv:" + Path.GetFileName(path) };
        foreach (string raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = raw.Trim();
            if (line.StartsWith('#') || line.StartsWith(';')) continue;
            int sep = line.IndexOfAny(['=', ':', ',']);
            if (sep <= 0) continue;
            string key = line[..sep].Trim().ToLowerInvariant();
            string val = line[(sep + 1)..].Trim().Trim('"');
            if (!double.TryParse(val, NumberStyles.Float, Inv, out double d)) continue;
            switch (key)
            {
                case "f" or "focal" or "focal_length_mm" or "f_mm":
                    panel.FocalLengthMm = d; break;
                case "cx" or "ppx": panel.PrincipalPointXPx = d; break;
                case "cy" or "ppy": panel.PrincipalPointYPx = d; break;
                case "k1": panel.K1 = d; break;
                case "k2": panel.K2 = d; break;
                case "k3": panel.K3 = d; break;
                case "p1": panel.P1 = d; break;
                case "p2": panel.P2 = d; break;
                case "sensor_width_mm" or "sensor_w": panel.SensorWidthMm = d; break;
                case "sensor_height_mm" or "sensor_h": panel.SensorHeightMm = d; break;
                case "width" or "image_width": panel.ImageWidthPx = (int)d; break;
                case "height" or "image_height": panel.ImageHeightPx = (int)d; break;
            }
        }

        if (!HasAny(panel))
            return Fail("TXT/CSV bez rozpoznanych kluczy.");

        return new DroneCameraCalibFileResult
        {
            Success = true,
            Format = "key-value",
            Summary = $"Kalibracja KV: {panel.SummaryLabel}",
            Panel = panel
        };
    }

    static DroneCameraCalibFileResult TryAll(string text, string path)
    {
        var j = ParseJson(text, path);
        if (j.Success) return j;
        var y = ParseOpenCvYaml(text, path);
        if (y.Success) return y;
        if (text.TrimStart().StartsWith('<'))
        {
            var x = ParseXml(text, path);
            if (x.Success) return x;
        }
        return ParseKeyValue(text, path);
    }

    static double? GetD(JsonElement root, params string[] keys)
    {
        foreach (string k in keys)
        {
            if (root.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.Number)
                return el.GetDouble();
        }
        return null;
    }

    static double? FindKeyDouble(string text, params string[] keys)
    {
        foreach (string k in keys)
        {
            var m = Regex.Match(text, $@"\b{Regex.Escape(k)}\b\s*[:=]\s*([-+]?\d*\.?\d+(?:[eE][-+]?\d+)?)",
                RegexOptions.IgnoreCase);
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out double v))
                return v;
        }
        return null;
    }

    static bool HasAny(DroneCameraCalibrationPanelState p) =>
        p.FocalLengthMm is > 0 || p.PrincipalPointXPx is not null || p.K1 is not null || p.SensorWidthMm is > 0;

    static DroneCameraCalibFileResult Fail(string msg) => new()
    {
        Success = false,
        Summary = msg
    };
}
