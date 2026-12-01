using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.Modeling;

namespace GeoAPP.Services.Modeling;

/// <summary>Teksturowanie orto na mesh — UV z XY (P2 lite), OBJ+MTL.</summary>
public static class MeshTextureLite
{
    public sealed class TextureResult
    {
        public required SurfaceModel Model { get; init; }
        public string ObjPath { get; init; } = "";
        public string MtlPath { get; init; } = "";
        public string Summary { get; init; } = "";
    }

    public static SurfaceModel AssignPlanarUvs(SurfaceModel model, string? orthoPath = null)
    {
        if (model.Vertices.Count == 0)
            throw new InvalidOperationException("Brak wierzchołków do UV.");

        double minX = model.Vertices.Min(v => v.X);
        double maxX = model.Vertices.Max(v => v.X);
        double minY = model.Vertices.Min(v => v.Y);
        double maxY = model.Vertices.Max(v => v.Y);
        if (maxX - minX < 1e-9) maxX = minX + 1;
        if (maxY - minY < 1e-9) maxY = minY + 1;

        model.UvMinX = minX;
        model.UvMinY = minY;
        model.UvMaxX = maxX;
        model.UvMaxY = maxY;
        model.TexturePath = orthoPath;
        model.SchemaVersion = SurfaceModel.CurrentSchemaVersion;
        model.Notes = (model.Notes + " · UV planar XY" +
                       (string.IsNullOrWhiteSpace(orthoPath) ? "" : " + ortho")).Trim(' ', '·');
        return model;
    }

    public static TextureResult ExportTexturedObj(string directory, SurfaceModel model, string? orthoPath = null)
    {
        Directory.CreateDirectory(directory);
        model = AssignPlanarUvs(model, orthoPath ?? model.TexturePath);

        string baseName = Sanitize(model.Name);
        string objPath = Path.Combine(directory, baseName + "_tex.obj");
        string mtlPath = Path.Combine(directory, baseName + "_tex.mtl");
        string mtlName = Path.GetFileName(mtlPath);

        double minX = model.UvMinX!.Value, maxX = model.UvMaxX!.Value;
        double minY = model.UvMinY!.Value, maxY = model.UvMaxY!.Value;
        double sx = maxX - minX, sy = maxY - minY;

        var mtl = new StringBuilder();
        mtl.AppendLine("# GeoAPP mesh texture lite");
        mtl.AppendLine("newmtl ortho");
        mtl.AppendLine("Ka 1 1 1");
        mtl.AppendLine("Kd 1 1 1");
        if (!string.IsNullOrWhiteSpace(model.TexturePath) && File.Exists(model.TexturePath))
        {
            // skopiuj lokalnie jeśli poza katalogiem
            string texName = Path.GetFileName(model.TexturePath);
            string dest = Path.Combine(directory, texName);
            if (!PathsEqual(model.TexturePath, dest))
            {
                try { File.Copy(model.TexturePath, dest, overwrite: true); }
                catch { /* zostaw oryginalną ścieżkę w map_Kd */ texName = model.TexturePath; }
            }
            mtl.AppendLine($"map_Kd {texName}");
        }
        File.WriteAllText(mtlPath, mtl.ToString(), new UTF8Encoding(false));

        var obj = new StringBuilder();
        obj.AppendLine("# GeoAPP textured OBJ (planar UV)");
        obj.AppendLine($"mtllib {mtlName}");
        obj.AppendLine("usemtl ortho");
        foreach (TinVertex v in model.Vertices)
        {
            obj.AppendLine(string.Create(CultureInfo.InvariantCulture, $"v {v.X:G17} {v.Y:G17} {v.Z:G17}"));
            double u = (v.X - minX) / sx;
            double vv = (v.Y - minY) / sy;
            obj.AppendLine(string.Create(CultureInfo.InvariantCulture, $"vt {u:G9} {vv:G9}"));
        }
        foreach (TinTriangle t in model.Triangles)
        {
            int a = t.A + 1, b = t.B + 1, c = t.C + 1;
            obj.AppendLine($"f {a}/{a} {b}/{b} {c}/{c}");
        }
        File.WriteAllText(objPath, obj.ToString(), new UTF8Encoding(false));

        return new TextureResult
        {
            Model = model,
            ObjPath = objPath,
            MtlPath = mtlPath,
            Summary = $"Tekstura UV: {model.Vertices.Count} vt → {Path.GetFileName(objPath)}" +
                      (string.IsNullOrWhiteSpace(model.TexturePath) ? " (bez pliku orto)" : " + orto")
        };
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static string Sanitize(string name) =>
        string.Join("_", (name ?? "surface").Split(Path.GetInvalidFileNameChars()));
}
