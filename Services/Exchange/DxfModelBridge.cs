using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Exchange;
using GeoAPP.Models.Modeling;

namespace GeoAPP.Services.Exchange;

/// <summary>
/// DXF ↔ model hooks: TIN/bryły jako 3DFACE (ASCII DXF), bez pełnego silnika DWG.
/// </summary>
public static class DxfModelBridge
{
    public sealed class ImportResult
    {
        public SurfaceModel? Surface { get; set; }
        public List<DrawingEntity> Footprints { get; init; } = [];
        public int FaceCount { get; set; }
        public List<string> Warnings { get; } = [];
    }

    public static void ExportTin(string filePath, SurfaceModel model, string layer = "TIN")
    {
        var sb = new StringBuilder();
        WriteHeader(sb);
        sb.AppendLine("0"); sb.AppendLine("SECTION");
        sb.AppendLine("2"); sb.AppendLine("ENTITIES");
        foreach (TinTriangle t in model.Triangles)
        {
            TinVertex a = model.Vertices[t.A];
            TinVertex b = model.Vertices[t.B];
            TinVertex c = model.Vertices[t.C];
            Write3dFace(sb, layer, a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z, c.X, c.Y, c.Z);
        }
        sb.AppendLine("0"); sb.AppendLine("ENDSEC");
        sb.AppendLine("0"); sb.AppendLine("EOF");
        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
    }

    public static void ExportSolids(string filePath, IReadOnlyList<BimSolid> solids, string layer = "BIM_SOLID")
    {
        var sb = new StringBuilder();
        WriteHeader(sb);
        sb.AppendLine("0"); sb.AppendLine("SECTION");
        sb.AppendLine("2"); sb.AppendLine("ENTITIES");
        foreach (BimSolid solid in solids)
        {
            SurfaceModel mesh = BimSolidBuilder.ToMesh(solid);
            string solidLayer = Sanitize(layer + "_" + solid.Kind);
            foreach (TinTriangle t in mesh.Triangles)
            {
                TinVertex a = mesh.Vertices[t.A];
                TinVertex b = mesh.Vertices[t.B];
                TinVertex c = mesh.Vertices[t.C];
                Write3dFace(sb, solidLayer, a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z, c.X, c.Y, c.Z);
            }
            // footprint polyline at bottom for map/DXF↔2D
            if (solid.Footprint.Count >= 2)
            {
                sb.AppendLine("0"); sb.AppendLine("LWPOLYLINE");
                sb.AppendLine("8"); sb.AppendLine(Sanitize(layer + "_FP"));
                sb.AppendLine("90"); sb.AppendLine(solid.Footprint.Count.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("70"); sb.AppendLine("1");
                sb.AppendLine("38"); sb.AppendLine(G(solid.BottomZ));
                foreach (MapVertex v in solid.Footprint)
                {
                    sb.AppendLine("10"); sb.AppendLine(G(v.X));
                    sb.AppendLine("20"); sb.AppendLine(G(v.Y));
                }
            }
        }
        sb.AppendLine("0"); sb.AppendLine("ENDSEC");
        sb.AppendLine("0"); sb.AppendLine("EOF");
        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
    }

    public static ImportResult Import(string filePath, string surfaceName = "DXF_TIN")
    {
        var result = new ImportResult();
        string[] lines = File.ReadAllLines(filePath);
        var model = new SurfaceModel { Name = surfaceName, SourceKind = "dxf-3dface" };
        var vtxKey = new Dictionary<string, int>(StringComparer.Ordinal);
        int i = 0;
        while (i < lines.Length - 1)
        {
            string code = lines[i].Trim();
            string value = lines[i + 1].Trim();
            if (code == "0" && value.Equals("3DFACE", StringComparison.OrdinalIgnoreCase))
            {
                var pts = new List<(double X, double Y, double Z)>();
                i += 2;
                while (i < lines.Length - 1)
                {
                    string c = lines[i].Trim();
                    string v = lines[i + 1].Trim();
                    if (c == "0") break;
                    if (c is "10" or "11" or "12" or "13")
                    {
                        double x = Parse(v);
                        double y = 0, z = 0;
                        // peek y/z groups: 20/30, 21/31, ...
                        int yCode = 20 + (c[1] - '0');
                        int zCode = 30 + (c[1] - '0');
                        // scan ahead within face for matching y/z
                        for (int j = i + 2; j < Math.Min(i + 40, lines.Length - 1); j += 2)
                        {
                            if (lines[j].Trim() == "0") break;
                            if (int.TryParse(lines[j].Trim(), out int gc))
                            {
                                if (gc == yCode) y = Parse(lines[j + 1].Trim());
                                if (gc == zCode) z = Parse(lines[j + 1].Trim());
                            }
                        }
                        pts.Add((x, y, z));
                    }
                    i += 2;
                }
                if (pts.Count >= 3)
                {
                    int[] idx = new int[3];
                    for (int k = 0; k < 3; k++)
                    {
                        string key = $"{G(pts[k].X)}|{G(pts[k].Y)}|{G(pts[k].Z)}";
                        if (!vtxKey.TryGetValue(key, out int vi))
                        {
                            vi = model.Vertices.Count;
                            model.Vertices.Add(new TinVertex { X = pts[k].X, Y = pts[k].Y, Z = pts[k].Z });
                            vtxKey[key] = vi;
                        }
                        idx[k] = vi;
                    }
                    model.Triangles.Add(new TinTriangle { A = idx[0], B = idx[1], C = idx[2] });
                    result.FaceCount++;
                }
                continue;
            }
            if (code == "0" && (value.Equals("LWPOLYLINE", StringComparison.OrdinalIgnoreCase) ||
                                 value.Equals("POLYLINE", StringComparison.OrdinalIgnoreCase)))
            {
                var verts = new List<MapVertex>();
                bool closed = false;
                i += 2;
                while (i < lines.Length - 1)
                {
                    string c = lines[i].Trim();
                    string v = lines[i + 1].Trim();
                    if (c == "0") break;
                    if (c == "70" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int flags))
                        closed = (flags & 1) != 0;
                    if (c == "10")
                    {
                        double x = Parse(v);
                        double y = 0;
                        if (i + 3 < lines.Length && lines[i + 2].Trim() == "20")
                            y = Parse(lines[i + 3].Trim());
                        verts.Add(new MapVertex(x, y));
                    }
                    i += 2;
                }
                if (verts.Count >= 2)
                {
                    result.Footprints.Add(new DrawingEntity
                    {
                        Kind = closed || verts.Count >= 3 ? DrawingEntityKind.Polygon : DrawingEntityKind.Polyline,
                        Vertices = verts,
                        ObjectCode = "DXF_MODEL_FP",
                        Text = "DXF_FP"
                    });
                }
                continue;
            }
            i += 2;
        }

        if (model.Triangles.Count > 0)
        {
            model.SourcePointCount = model.Vertices.Count;
            result.Surface = model;
        }
        else
            result.Warnings.Add("Brak 3DFACE w DXF");

        return result;
    }

    private static void WriteHeader(StringBuilder sb)
    {
        sb.AppendLine("0"); sb.AppendLine("SECTION");
        sb.AppendLine("2"); sb.AppendLine("HEADER");
        sb.AppendLine("9"); sb.AppendLine("$ACADVER");
        sb.AppendLine("1"); sb.AppendLine("AC1015");
        sb.AppendLine("0"); sb.AppendLine("ENDSEC");
        sb.AppendLine("0"); sb.AppendLine("SECTION");
        sb.AppendLine("2"); sb.AppendLine("TABLES");
        sb.AppendLine("0"); sb.AppendLine("ENDSEC");
    }

    private static void Write3dFace(
        StringBuilder sb, string layer,
        double x1, double y1, double z1,
        double x2, double y2, double z2,
        double x3, double y3, double z3,
        double x4, double y4, double z4)
    {
        sb.AppendLine("0"); sb.AppendLine("3DFACE");
        sb.AppendLine("8"); sb.AppendLine(layer);
        sb.AppendLine("10"); sb.AppendLine(G(x1));
        sb.AppendLine("20"); sb.AppendLine(G(y1));
        sb.AppendLine("30"); sb.AppendLine(G(z1));
        sb.AppendLine("11"); sb.AppendLine(G(x2));
        sb.AppendLine("21"); sb.AppendLine(G(y2));
        sb.AppendLine("31"); sb.AppendLine(G(z2));
        sb.AppendLine("12"); sb.AppendLine(G(x3));
        sb.AppendLine("22"); sb.AppendLine(G(y3));
        sb.AppendLine("32"); sb.AppendLine(G(z3));
        sb.AppendLine("13"); sb.AppendLine(G(x4));
        sb.AppendLine("23"); sb.AppendLine(G(y4));
        sb.AppendLine("33"); sb.AppendLine(G(z4));
    }

    private static double Parse(string s) =>
        double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;

    private static string G(double d) => d.ToString("G17", CultureInfo.InvariantCulture);

    private static string Sanitize(string name)
    {
        var chars = name.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray();
        string s = new(chars);
        return string.IsNullOrWhiteSpace(s) ? "0" : s[..Math.Min(s.Length, 32)];
    }
}
