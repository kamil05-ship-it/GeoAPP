using System.Globalization;
using System.IO;
using System.Text;
using GeoAPP.Models.Modeling;

namespace GeoAPP.Services.Modeling;

public static class MeshExport
{
    public static void WriteObj(string path, SurfaceModel model)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# GeoAPP surface OBJ");
        sb.AppendLine($"# {model.Name} tris={model.Triangles.Count}");
        foreach (TinVertex v in model.Vertices)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"v {v.X:G17} {v.Y:G17} {v.Z:G17}"));
        foreach (TinTriangle t in model.Triangles)
            sb.AppendLine($"f {t.A + 1} {t.B + 1} {t.C + 1}");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    public static void WritePly(string path, SurfaceModel model)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ply");
        sb.AppendLine("format ascii 1.0");
        sb.AppendLine($"element vertex {model.Vertices.Count}");
        sb.AppendLine("property float x");
        sb.AppendLine("property float y");
        sb.AppendLine("property float z");
        sb.AppendLine($"element face {model.Triangles.Count}");
        sb.AppendLine("property list uchar int vertex_indices");
        sb.AppendLine("end_header");
        foreach (TinVertex v in model.Vertices)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{v.X:G9} {v.Y:G9} {v.Z:G9}"));
        foreach (TinTriangle t in model.Triangles)
            sb.AppendLine($"3 {t.A} {t.B} {t.C}");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
}
