using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Avalonia.Media.Imaging;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

public static class MapPlotExporter
{
    public readonly record struct PlotOptions(
        PlotPaperSize Paper,
        PlotOrientation Orientation,
        string Title,
        string CrsCode,
        double ScaleDenominator,
        bool ShowLegend,
        bool ShowNorthArrow,
        bool ShowScaleBar,
        IReadOnlyList<(string Name, string Color)> LegendItems);

    public static (int WidthMm, int HeightMm) PaperSizeMm(PlotPaperSize paper, PlotOrientation orientation)
    {
        (int w, int h) = paper == PlotPaperSize.A3 ? (297, 420) : (210, 297);
        return orientation == PlotOrientation.Landscape ? (h, w) : (w, h);
    }

    public static void ExportPng(string path, Bitmap bitmap) => bitmap.Save(path);

    public static void ExportSvg(string path, int widthPx, int heightPx, string title, double scaleDenom) =>
        ExportSvg(path, widthPx, heightPx, title, scaleDenom, document: null, viewport: null, projectPoints: null);

    /// <summary>
    /// Eksport SVG z geometrią warstw (linie/poligony/działki/punkty) w układzie ekranu viewportu.
    /// </summary>
    public static void ExportSvg(
        string path,
        int widthPx,
        int heightPx,
        string title,
        double scaleDenom,
        DrawingDocument? document,
        MapViewport? viewport,
        IReadOnlyList<MapVertex>? projectPoints)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{widthPx}\" height=\"{heightPx}\" viewBox=\"0 0 {widthPx} {heightPx}\">");
        sb.AppendLine("<rect width=\"100%\" height=\"100%\" fill=\"#1E2D24\"/>");

        if (document is not null && viewport is not null)
        {
            double oldW = viewport.PixelWidth, oldH = viewport.PixelHeight;
            viewport.SetPixelSize(widthPx, heightPx);

            var szafurPatterns = document.Entities
                .Where(DrawingSzafurService.IsSzafur)
                .Select(DrawingSzafurService.GetPattern)
                .Distinct()
                .ToList();
            if (szafurPatterns.Count > 0)
                sb.Append(DrawingSzafurService.BuildSvgPatternDefs(szafurPatterns));

            foreach (DrawingParcel parcel in document.Parcels)
            {
                if (parcel.Vertices.Count < 3) continue;
                string pts = string.Join(" ", parcel.Vertices.Select(v =>
                {
                    var s = viewport.WorldToScreen(v);
                    return $"{F(s.X)},{F(s.Y)}";
                }));
                sb.AppendLine($"<polygon points=\"{pts}\" fill=\"#22EF5350\" stroke=\"#EF5350\" stroke-width=\"1.5\"/>");
                if (!string.IsNullOrWhiteSpace(parcel.Number))
                {
                    double cx = parcel.Vertices.Average(v => v.X);
                    double cy = parcel.Vertices.Average(v => v.Y);
                    var c = viewport.WorldToScreen(cx, cy);
                    sb.AppendLine($"<text x=\"{F(c.X)}\" y=\"{F(c.Y)}\" fill=\"#FFCDD2\" font-size=\"11\">{Escape(parcel.Number)}</text>");
                }
            }

            var layers = document.Layers.Where(l => l.IsVisible).OrderBy(l => l.DrawOrder).ToList();
            foreach (DrawingLayer layer in layers)
            {
                if (layer.IsProjectPointsLayer) continue;
                string stroke = layer.Style.StrokeColor;
                string fill = layer.Style.FillEnabled ? layer.Style.FillColor : "none";
                double sw = Math.Max(0.5, layer.Style.StrokeWidth);
                foreach (DrawingEntity e in document.Entities.Where(en => en.LayerId == layer.Id))
                    AppendEntitySvg(sb, viewport, e, stroke, fill, sw);
            }

            if (projectPoints is { Count: > 0 })
            {
                foreach (MapVertex p in projectPoints)
                {
                    var s = viewport.WorldToScreen(p);
                    sb.AppendLine($"<circle cx=\"{F(s.X)}\" cy=\"{F(s.Y)}\" r=\"3\" fill=\"#FFEB3B\" stroke=\"#F9A825\" stroke-width=\"1\"/>");
                }
            }

            viewport.SetPixelSize(oldW, oldH);
        }

        sb.AppendLine($"<rect x=\"20\" y=\"20\" width=\"{widthPx - 40}\" height=\"{heightPx - 80}\" fill=\"none\" stroke=\"#ECEFF1\" stroke-width=\"2\"/>");
        sb.AppendLine($"<text x=\"30\" y=\"{heightPx - 40}\" fill=\"#ECEFF1\" font-family=\"sans-serif\" font-size=\"18\">{Escape(title)}</text>");
        sb.AppendLine($"<text x=\"30\" y=\"{heightPx - 18}\" fill=\"#B0BEC5\" font-family=\"sans-serif\" font-size=\"14\">1:{scaleDenom:0}</text>");
        sb.AppendLine("<polygon points=\"40,60 40,100 55,85\" fill=\"#ECEFF1\"/>");
        sb.AppendLine("<text x=\"36\" y=\"55\" fill=\"#ECEFF1\" font-size=\"12\">N</text>");
        sb.AppendLine("</svg>");
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    private static void AppendEntitySvg(
        StringBuilder sb,
        MapViewport viewport,
        DrawingEntity entity,
        string stroke,
        string fill,
        double strokeWidth)
    {
        switch (entity.Kind)
        {
            case DrawingEntityKind.Point when entity.Vertices.Count >= 1:
            {
                var s = viewport.WorldToScreen(entity.Vertices[0]);
                sb.AppendLine($"<circle cx=\"{F(s.X)}\" cy=\"{F(s.Y)}\" r=\"2.5\" fill=\"{stroke}\" />");
                break;
            }
            case DrawingEntityKind.Line when entity.Vertices.Count >= 2:
            case DrawingEntityKind.Polyline when entity.Vertices.Count >= 2:
            case DrawingEntityKind.Dimension when entity.Vertices.Count >= 2:
            {
                string pts = string.Join(" ", entity.Vertices.Select(v =>
                {
                    var s = viewport.WorldToScreen(v);
                    return $"{F(s.X)},{F(s.Y)}";
                }));
                sb.AppendLine($"<polyline points=\"{pts}\" fill=\"none\" stroke=\"{stroke}\" stroke-width=\"{F(strokeWidth)}\"/>");
                if (!string.IsNullOrWhiteSpace(entity.Text))
                {
                    MapVertex mid = entity.Vertices.Count >= 3 &&
                                    string.Equals(entity.DimensionKind, "Angle", StringComparison.OrdinalIgnoreCase)
                        ? entity.Vertices[1]
                        : DrawingGeometry.Midpoint(entity.Vertices[0], entity.Vertices[1]);
                    var m = viewport.WorldToScreen(mid);
                    sb.AppendLine($"<text x=\"{F(m.X + 4)}\" y=\"{F(m.Y - 4)}\" fill=\"#ECEFF1\" font-size=\"11\">{Escape(entity.Text)}</text>");
                }
                break;
            }
            case DrawingEntityKind.Polygon when entity.Vertices.Count >= 3:
            case DrawingEntityKind.Rectangle when entity.Vertices.Count >= 3:
            {
                string pts = string.Join(" ", entity.Vertices.Select(v =>
                {
                    var s = viewport.WorldToScreen(v);
                    return $"{F(s.X)},{F(s.Y)}";
                }));
                if (DrawingSzafurService.IsSzafur(entity))
                {
                    var pat = DrawingSzafurService.GetPattern(entity);
                    string hatchFill = $"url(#{DrawingSzafurService.PatternId(pat)})";
                    sb.AppendLine($"<polygon points=\"{pts}\" fill=\"{hatchFill}\" stroke=\"{stroke}\" stroke-width=\"{F(strokeWidth)}\"/>");
                }
                else
                {
                    sb.AppendLine($"<polygon points=\"{pts}\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"{F(strokeWidth)}\"/>");
                }

                break;
            }
            case DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double r:
            {
                var c = viewport.WorldToScreen(entity.Vertices[0]);
                double pr = r / Math.Max(1e-9, viewport.MetersPerPixel);
                sb.AppendLine($"<circle cx=\"{F(c.X)}\" cy=\"{F(c.Y)}\" r=\"{F(pr)}\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"{F(strokeWidth)}\"/>");
                break;
            }
            case DrawingEntityKind.Text when entity.Vertices.Count >= 1:
            {
                var s = viewport.WorldToScreen(entity.Vertices[0]);
                sb.AppendLine($"<text x=\"{F(s.X)}\" y=\"{F(s.Y)}\" fill=\"{stroke}\" font-size=\"12\">{Escape(entity.Text ?? "")}</text>");
                break;
            }
        }
    }

    public static void ExportPdf(string path, byte[] pngMapBytes, PlotOptions options)
    {
        (int widthMm, int heightMm) = PaperSizeMm(options.Paper, options.Orientation);
        double pageW = widthMm / 25.4 * 72.0;
        double pageH = heightMm / 25.4 * 72.0;
        double margin = 36;
        double frameX = margin;
        double frameY = margin + 48;
        double frameW = pageW - margin * 2;
        double frameH = pageH - margin * 2 - 72;

        (int imgW, int imgH, byte[] rgb) = DecodePngToRgb(pngMapBytes);
        byte[] compressed = ZlibCompress(rgb);

        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(pageW)} {F(pageH)}] /Resources << /ProcSet [/PDF /Text /ImageC] /Font << /F1 4 0 R >> /XObject << /Im0 5 0 R >> >> /Contents 6 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>")
        };

        var imgObj = new MemoryStream();
        byte[] header = Encoding.ASCII.GetBytes(
            $"<< /Type /XObject /Subtype /Image /Width {imgW} /Height {imgH} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {compressed.Length} >>\nstream\n");
        imgObj.Write(header);
        imgObj.Write(compressed);
        imgObj.Write(Encoding.ASCII.GetBytes("\nendstream"));
        objects.Add(imgObj.ToArray());

        var content = new StringBuilder();
        content.AppendLine("q");
        content.AppendLine($"{F(frameW)} 0 0 {F(frameH)} {F(frameX)} {F(frameY)} cm");
        content.AppendLine("/Im0 Do");
        content.AppendLine("Q");
        content.AppendLine("q");
        content.AppendLine("2 w");
        content.AppendLine($"{F(frameX)} {F(frameY)} {F(frameW)} {F(frameH)} re S");
        content.AppendLine("Q");
        content.AppendLine("BT");
        content.AppendLine("/F1 14 Tf");
        content.AppendLine($"{F(margin)} {F(pageH - 28)} Td");
        content.AppendLine($"({EscapePdf(options.Title)}) Tj");
        content.AppendLine("ET");
        content.AppendLine("BT");
        content.AppendLine("/F1 10 Tf");
        content.AppendLine($"{F(margin)} {F(margin + 20)} Td");
        content.AppendLine($"({EscapePdf($"1:{options.ScaleDenominator:0}  |  {options.CrsCode}")}) Tj");
        content.AppendLine("ET");

        if (options.ShowNorthArrow)
        {
            double nx = frameX + frameW - 28;
            double ny = frameY + frameH - 40;
            content.AppendLine("q 1.5 w");
            content.AppendLine($"{F(nx)} {F(ny)} m {F(nx)} {F(ny + 24)} l S");
            content.AppendLine($"{F(nx - 5)} {F(ny + 16)} m {F(nx)} {F(ny + 24)} l {F(nx + 5)} {F(ny + 16)} l S");
            content.AppendLine("Q");
            content.AppendLine("BT /F1 9 Tf");
            content.AppendLine($"{F(nx - 4)} {F(ny + 28)} Td (N) Tj ET");
        }

        if (options.ShowScaleBar)
        {
            double barX = frameX + 12;
            double barY = frameY + 12;
            double barLen = Math.Min(120, frameW * 0.25);
            content.AppendLine("q 1.2 w");
            content.AppendLine($"{F(barX)} {F(barY)} m {F(barX + barLen)} {F(barY)} l S");
            content.AppendLine($"{F(barX)} {F(barY - 4)} m {F(barX)} {F(barY + 4)} l S");
            content.AppendLine($"{F(barX + barLen)} {F(barY - 4)} m {F(barX + barLen)} {F(barY + 4)} l S");
            content.AppendLine("Q");
        }

        if (options.ShowLegend && options.LegendItems.Count > 0)
        {
            double lx = frameX + 12;
            double ly = frameY + frameH - 18;
            content.AppendLine("BT /F1 9 Tf");
            content.AppendLine($"{F(lx)} {F(ly)} Td ({EscapePdf("Legenda:")}) Tj ET");
            int i = 0;
            foreach ((string name, string _) in options.LegendItems.Take(8))
            {
                i++;
                content.AppendLine("BT /F1 8 Tf");
                content.AppendLine($"{F(lx)} {F(ly - i * 12)} Td ({EscapePdf("- " + name)}) Tj ET");
            }
        }

        byte[] contentBytes = Encoding.ASCII.GetBytes(content.ToString());
        var contentObj = new MemoryStream();
        contentObj.Write(Encoding.ASCII.GetBytes($"<< /Length {contentBytes.Length} >>\nstream\n"));
        contentObj.Write(contentBytes);
        contentObj.Write(Encoding.ASCII.GetBytes("\nendstream"));
        objects.Add(contentObj.ToArray());

        WritePdf(path, objects);
    }

    private static (int Width, int Height, byte[] Rgb) DecodePngToRgb(byte[] png)
    {
        if (png.Length < 8 || png[0] != 137)
            throw new InvalidDataException("Oczekiwano PNG.");

        int offset = 8;
        int width = 0, height = 0, bitDepth = 8, colorType = 2;
        using var idat = new MemoryStream();
        while (offset + 8 <= png.Length)
        {
            int len = ReadInt(png, offset);
            string type = Encoding.ASCII.GetString(png, offset + 4, 4);
            int dataStart = offset + 8;
            if (type == "IHDR")
            {
                width = ReadInt(png, dataStart);
                height = ReadInt(png, dataStart + 4);
                bitDepth = png[dataStart + 8];
                colorType = png[dataStart + 9];
            }
            else if (type == "IDAT")
            {
                idat.Write(png, dataStart, len);
            }
            else if (type == "IEND") break;

            offset = dataStart + len + 4;
        }

        if (width <= 0 || height <= 0 || bitDepth != 8)
            throw new InvalidDataException("Nieobsługiwany PNG.");

        int bpp = colorType switch
        {
            0 => 1,
            2 => 3,
            4 => 2,
            6 => 4,
            _ => throw new NotSupportedException($"PNG colorType {colorType}")
        };

        byte[] inflated = ZlibDecompress(idat.ToArray());
        int stride = width * bpp;
        var rgb = new byte[width * height * 3];
        byte[]? prev = null;
        int src = 0;
        for (int y = 0; y < height; y++)
        {
            byte filter = inflated[src++];
            var row = new byte[stride];
            Buffer.BlockCopy(inflated, src, row, 0, stride);
            src += stride;
            Unfilter(filter, row, prev, bpp);
            for (int x = 0; x < width; x++)
            {
                int di = (y * width + x) * 3;
                int si = x * bpp;
                switch (bpp)
                {
                    case 1:
                        rgb[di] = rgb[di + 1] = rgb[di + 2] = row[si];
                        break;
                    case 2:
                        rgb[di] = rgb[di + 1] = rgb[di + 2] = row[si];
                        break;
                    default:
                        rgb[di] = row[si];
                        rgb[di + 1] = row[si + 1];
                        rgb[di + 2] = row[si + 2];
                        break;
                }
            }

            prev = row;
        }

        return (width, height, rgb);
    }

    private static void Unfilter(byte filter, byte[] row, byte[]? prev, int bpp)
    {
        for (int i = 0; i < row.Length; i++)
        {
            byte left = i >= bpp ? row[i - bpp] : (byte)0;
            byte up = prev is not null ? prev[i] : (byte)0;
            byte upLeft = prev is not null && i >= bpp ? prev[i - bpp] : (byte)0;
            row[i] = filter switch
            {
                0 => row[i],
                1 => (byte)(row[i] + left),
                2 => (byte)(row[i] + up),
                3 => (byte)(row[i] + ((left + up) / 2)),
                4 => (byte)(row[i] + Paeth(left, up, upLeft)),
                _ => row[i]
            };
        }
    }

    private static byte Paeth(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        if (pb <= pc) return b;
        return c;
    }

    private static int ReadInt(byte[] data, int offset) =>
        (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

    private static byte[] ZlibCompress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(data);
        return output.ToArray();
    }

    private static byte[] ZlibDecompress(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }

    private static void WritePdf(string path, List<byte[]> objects)
    {
        using var fs = File.Create(path);
        void WriteStr(string s) => fs.Write(Encoding.ASCII.GetBytes(s));

        WriteStr("%PDF-1.4\n");
        var offsets = new List<long> { 0 };
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(fs.Position);
            WriteStr($"{i + 1} 0 obj\n");
            fs.Write(objects[i]);
            WriteStr("\nendobj\n");
        }

        long xref = fs.Position;
        WriteStr($"xref\n0 {objects.Count + 1}\n");
        WriteStr("0000000000 65535 f \n");
        for (int i = 1; i <= objects.Count; i++)
            WriteStr($"{offsets[i]:D10} 00000 n \n");
        WriteStr($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static string EscapePdf(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text)
        {
            if (c is '(' or ')' or '\\') sb.Append('\\');
            sb.Append(c > 127 ? '?' : c);
        }

        return sb.ToString();
    }

    private static string Escape(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
}
