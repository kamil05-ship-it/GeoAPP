using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using GeoAPP.Models;

namespace GeoAPP.Services;

/// <summary>
/// Eksport/import formatów wymiennych: GeoLab-like, LandXML lite, konfigurowalny TXT/CSV, wyniki MNW.
/// </summary>
public static class SurveyFormatExchange
{
    public static void ExportGeoLab(
        string filePath,
        IReadOnlyList<SurveyPoint> points,
        IReadOnlyList<(string From, string To, string Kind, double Value, double Sigma)>? observations = null)
    {
        using var w = new StreamWriter(filePath, false, new UTF8Encoding(true));
        w.WriteLine("* GeoAPP → GeoLab-like observation/adjustment exchange");
        w.WriteLine($"* Date: {DateTime.Now:yyyy-MM-dd HH:mm}");
        w.WriteLine("* POINTS  Nr  X  Y  H  Code  Fixed");
        foreach (var p in points)
        {
            string h = string.IsNullOrWhiteSpace(p.H) ? "0" : p.H.Trim();
            w.WriteLine($"P {Esc(p.Number)} {Fmt(p.X)} {Fmt(p.Y)} {Fmt(h)} {Esc(p.Code)} 0");
        }

        if (observations is { Count: > 0 })
        {
            w.WriteLine("* OBS  Kind  From  To  Value  Sigma");
            foreach (var o in observations)
                w.WriteLine($"O {o.Kind} {Esc(o.From)} {Esc(o.To)} {o.Value.ToString("G17", CultureInfo.InvariantCulture)} {o.Sigma.ToString("G17", CultureInfo.InvariantCulture)}");
        }
    }

    /// <param name="parcels">
    /// Opcjonalne działki (nr + pierścień X/Y). Wypełnia węzeł LandXML Parcels
    /// (wcześniej pusty w eksporcie Obliczeń — luka WinKalk/C-Geo z audytu fazy 3).
    /// </param>
    public static void ExportLandXmlLite(
        string filePath,
        IReadOnlyList<SurveyPoint> points,
        IReadOnlyList<IReadOnlyList<string>>? alignmentsByPointNumbers = null,
        IReadOnlyList<(string Number, IReadOnlyList<(double X, double Y)> Ring)>? parcels = null)
    {
        XNamespace ns = "http://www.landxml.org/schema/LandXML-1.2";
        var cg = new XElement(ns + "CgPoints");
        foreach (var p in points)
        {
            double.TryParse(Normalize(p.X), NumberStyles.Float, CultureInfo.InvariantCulture, out double x);
            double.TryParse(Normalize(p.Y), NumberStyles.Float, CultureInfo.InvariantCulture, out double y);
            double.TryParse(Normalize(p.H), NumberStyles.Float, CultureInfo.InvariantCulture, out double z);
            // LandXML: northing easting elevation
            cg.Add(new XElement(ns + "CgPoint",
                new XAttribute("name", p.Number),
                new XAttribute("code", p.Code ?? ""),
                $"{x.ToString("G17", CultureInfo.InvariantCulture)} {y.ToString("G17", CultureInfo.InvariantCulture)} {z.ToString("G17", CultureInfo.InvariantCulture)}"));
        }

        var alignments = new XElement(ns + "Alignments");
        if (alignmentsByPointNumbers is not null)
        {
            int i = 1;
            foreach (var axis in alignmentsByPointNumbers)
            {
                var coords = new List<string>();
                foreach (string nr in axis)
                {
                    SurveyPoint? p = points.FirstOrDefault(pt =>
                        string.Equals(pt.Number, nr, StringComparison.OrdinalIgnoreCase));
                    if (p is null) continue;
                    double.TryParse(Normalize(p.X), NumberStyles.Float, CultureInfo.InvariantCulture, out double x);
                    double.TryParse(Normalize(p.Y), NumberStyles.Float, CultureInfo.InvariantCulture, out double y);
                    coords.Add($"{y.ToString("G17", CultureInfo.InvariantCulture)} {x.ToString("G17", CultureInfo.InvariantCulture)}");
                }
                if (coords.Count < 2) continue;
                alignments.Add(new XElement(ns + "Alignment",
                    new XAttribute("name", $"Oś{i}"),
                    new XElement(ns + "CoordGeom",
                        new XElement(ns + "Line",
                            new XElement(ns + "Start", coords[0]),
                            new XElement(ns + "End", coords[^1])))));
                i++;
            }
        }

        var parcelsEl = new XElement(ns + "Parcels");
        if (parcels is { Count: > 0 })
        {
            foreach (var (number, ring) in parcels)
            {
                if (ring.Count < 3) continue;
                var boundary = new XElement(ns + "Boundary");
                foreach ((double x, double y) in ring)
                {
                    boundary.Add(new XElement(ns + "P",
                        $"{x.ToString("G17", CultureInfo.InvariantCulture)} {y.ToString("G17", CultureInfo.InvariantCulture)}"));
                }

                parcelsEl.Add(new XElement(ns + "Parcel",
                    new XAttribute("name", string.IsNullOrWhiteSpace(number) ? "D" : number),
                    boundary));
            }
        }

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(ns + "LandXML",
                new XAttribute("version", "1.2"),
                new XAttribute("date", DateTime.Now.ToString("yyyy-MM-dd")),
                new XAttribute("time", DateTime.Now.ToString("HH:mm:ss")),
                new XElement(ns + "Units",
                    new XElement(ns + "Metric",
                        new XAttribute("linearUnit", "meter"),
                        new XAttribute("areaUnit", "squareMeter"))),
                cg,
                alignments,
                parcelsEl));

        doc.Save(filePath);
    }

    /// <summary>
    /// Konfigurowalny eksport TXT/CSV — kolejność kolumn z listy kluczy: NR,X,Y,H,Kod,Crs,HeightSystem.
    /// </summary>
    public static void ExportConfigurableText(
        string filePath,
        IReadOnlyList<SurveyPoint> points,
        IReadOnlyList<string> columns,
        char separator,
        bool includeHeader,
        bool decimalComma)
    {
        if (columns.Count == 0)
            throw new ArgumentException("Wybierz co najmniej jedną kolumnę.");

        using var w = new StreamWriter(filePath, false, new UTF8Encoding(true));
        if (includeHeader)
            w.WriteLine(string.Join(separator, columns));

        foreach (var p in points)
        {
            var cells = columns.Select(c => FormatColumn(p, c, decimalComma, separator));
            w.WriteLine(string.Join(separator, cells));
        }
    }

    /// <summary>
    /// Import TXT/CSV z konfigurowalną mapą kolumn (0-based). Brakujące → null.
    /// </summary>
    public static IReadOnlyList<SurveyPoint> ImportConfigurableText(
        string filePath,
        char separator,
        bool hasHeader,
        int colNr,
        int colX,
        int colY,
        int? colH,
        int? colCode,
        bool decimalComma)
    {
        var lines = File.ReadAllLines(filePath, Encoding.UTF8)
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#'))
            .ToList();
        if (hasHeader && lines.Count > 0) lines.RemoveAt(0);

        var result = new List<SurveyPoint>();
        foreach (string line in lines)
        {
            string[] parts = Split(line, separator);
            string nr = Get(parts, colNr);
            string x = Get(parts, colX);
            string y = Get(parts, colY);
            if (string.IsNullOrWhiteSpace(nr) || string.IsNullOrWhiteSpace(x) || string.IsNullOrWhiteSpace(y))
                continue;
            string h = colH is int ch ? Get(parts, ch) : "";
            string code = colCode is int cc ? Get(parts, cc) : "";
            if (decimalComma)
            {
                x = x.Replace(',', '.');
                y = y.Replace(',', '.');
                h = h.Replace(',', '.');
            }
            result.Add(new SurveyPoint(nr.Trim(), Normalize(x), Normalize(y), Normalize(h), code.Trim()));
        }
        return result;
    }

    public static void ExportMnwResults(
        string filePath,
        NetworkLeastSquaresAdjuster.Result adjustment,
        IReadOnlyList<ClassicalReportBuilder.ErrorEllipse> ellipses)
    {
        using var w = new StreamWriter(filePath, false, new UTF8Encoding(true));
        w.WriteLine("# GeoAPP MNW exchange");
        w.WriteLine($"# m0={adjustment.Sigma0.ToString("G17", CultureInfo.InvariantCulture)}");
        w.WriteLine($"# n={adjustment.ObservationCount} u={adjustment.UnknownCount} r={adjustment.Redundancy}");
        w.WriteLine("SECTION POINTS");
        w.WriteLine("Nr;X;Y;dX;dY;Fixed");
        foreach (var p in adjustment.Points)
        {
            w.WriteLine(string.Join(';',
                p.Number,
                p.X.ToString("G17", CultureInfo.InvariantCulture),
                p.Y.ToString("G17", CultureInfo.InvariantCulture),
                p.Dx.ToString("G17", CultureInfo.InvariantCulture),
                p.Dy.ToString("G17", CultureInfo.InvariantCulture),
                p.IsFixed ? "1" : "0"));
        }
        w.WriteLine("SECTION ELLIPSES");
        w.WriteLine("Nr;a;b;phi_rad;mX;mY;mP");
        foreach (var e in ellipses)
        {
            w.WriteLine(string.Join(';',
                e.PointNumber,
                e.SemiMajorMeters.ToString("G17", CultureInfo.InvariantCulture),
                e.SemiMinorMeters.ToString("G17", CultureInfo.InvariantCulture),
                e.OrientationRadians.ToString("G17", CultureInfo.InvariantCulture),
                e.Mx.ToString("G17", CultureInfo.InvariantCulture),
                e.My.ToString("G17", CultureInfo.InvariantCulture),
                e.Mp.ToString("G17", CultureInfo.InvariantCulture)));
        }
        w.WriteLine("SECTION RESIDUALS");
        w.WriteLine("Station;Target;Kind;v;sigma");
        foreach (var r in adjustment.Residuals)
        {
            string kind = r.Kind switch
            {
                NetworkLeastSquaresAdjuster.ObservationKind.Distance => "DIST",
                NetworkLeastSquaresAdjuster.ObservationKind.HorizontalAngle => "ANGLE",
                NetworkLeastSquaresAdjuster.ObservationKind.Direction => "DIR",
                _ => "UNK"
            };
            w.WriteLine(string.Join(';',
                r.Station, r.Target, kind,
                r.Correction.ToString("G17", CultureInfo.InvariantCulture),
                r.Sigma.ToString("G17", CultureInfo.InvariantCulture)));
        }
        w.WriteLine("SECTION QXX");
        w.WriteLine("# Diagonal approx from ellipses mX^2 / mY^2 (pełna Qxx w kolejnych wersjach)");
        foreach (var e in ellipses)
        {
            w.WriteLine($"{e.PointNumber};Qxx={e.Mx * e.Mx:G17};Qyy={e.My * e.My:G17};Qxy=0");
        }
    }

    private static string FormatColumn(SurveyPoint p, string col, bool decimalComma, char sep)
    {
        string raw = col.Trim().ToUpperInvariant() switch
        {
            "NR" or "NUMBER" => p.Number,
            "X" => p.X,
            "Y" => p.Y,
            "H" or "Z" => p.H,
            "KOD" or "CODE" => p.Code,
            "CRS" => p.CrsCode ?? "",
            "HEIGHTSYSTEM" or "GEOID" => p.HeightSystem ?? "",
            _ => ""
        };
        if (decimalComma && col.Trim().ToUpperInvariant() is "X" or "Y" or "H" or "Z")
            raw = raw.Replace('.', ',');
        if (raw.Contains(sep) || raw.Contains('"'))
            return $"\"{raw.Replace("\"", "\"\"")}\"";
        return raw;
    }

    private static string[] Split(string line, char sep)
    {
        var parts = new List<string>();
        var cur = new StringBuilder();
        bool inQuotes = false;
        foreach (char c in line)
        {
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (c == sep && !inQuotes) { parts.Add(cur.ToString()); cur.Clear(); continue; }
            cur.Append(c);
        }
        parts.Add(cur.ToString());
        return parts.ToArray();
    }

    private static string Get(string[] parts, int i) =>
        i >= 0 && i < parts.Length ? parts[i].Trim() : "";

    private static string Normalize(string v) =>
        (v ?? "").Trim().Replace(',', '.');

    private static string Fmt(string v)
    {
        if (double.TryParse(Normalize(v), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            return d.ToString("G17", CultureInfo.InvariantCulture);
        return "0";
    }

    private static string Esc(string s) =>
        (s ?? "").Replace(' ', '_');
}
