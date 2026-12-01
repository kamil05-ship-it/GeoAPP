using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeoAPP.Models;

namespace GeoAPP.Services;

/// <summary>
/// Raporty G-7 / szablony protokołów oraz eksport PDF / DOCX / RTF / CSV / XLSX (lite).
/// </summary>
public static class ProtocolDocumentExporter
{
    public static string BuildG7Protocol(
        string projectName,
        string operatorName,
        string instrument,
        IReadOnlyList<SurveyPoint> points,
        string? extraNotes = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════════════════");
        sb.AppendLine("  PROTOKOŁ POMIARÓW / KONTROLI — STYL G-7");
        sb.AppendLine("═══════════════════════════════════════════════════════");
        sb.AppendLine($"Data:        {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Projekt:     {projectName}");
        sb.AppendLine($"Wykonawca:   {operatorName}");
        sb.AppendLine($"Instrument:  {instrument}");
        sb.AppendLine();
        sb.AppendLine("1. ZAKRES");
        sb.AppendLine("   Protokół obejmuje wykaz punktów pomierzonych / skontrolowanych");
        sb.AppendLine("   wraz ze współrzędnymi i ewentualnymi uwagami kontroli.");
        sb.AppendLine();
        sb.AppendLine("2. WYKAZ PUNKTÓW");
        sb.AppendLine("   Nr        X [m]          Y [m]          H [m]       Kod");
        foreach (var p in points)
        {
            sb.AppendLine(
                $"   {p.Number,-8} {PadCoord(p.X),12}  {PadCoord(p.Y),12}  {PadCoord(p.H),10}  {p.Code}");
        }
        sb.AppendLine();
        sb.AppendLine("3. UWAGI");
        sb.AppendLine(string.IsNullOrWhiteSpace(extraNotes)
            ? "   (brak)"
            : "   " + extraNotes.Replace("\n", "\n   "));
        sb.AppendLine();
        sb.AppendLine("4. PODPISY");
        sb.AppendLine("   Wykonawca: ........................    Data: ............");
        sb.AppendLine("   Kontrolujący: .....................    Data: ............");
        return sb.ToString();
    }

    public static string BuildStationProtocolTemplate(
        string stationNumber,
        double? stationX,
        double? stationY,
        double? orientationGon,
        IReadOnlyList<(string Target, string Kind, double Value, double? Residual)> observations)
    {
        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════════════════");
        sb.AppendLine("  PROTOKOŁ STANOWISKA OSNÓWY");
        sb.AppendLine("═══════════════════════════════════════════════════════");
        sb.AppendLine($"Data: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Stanowisko: {stationNumber}");
        if (stationX is double sx && stationY is double sy)
            sb.AppendLine($"Współrzędne: X={sx:F4}  Y={sy:F4}");
        if (orientationGon is double oz)
            sb.AppendLine($"Orientacja: {oz:F4}ᵍ");
        sb.AppendLine();
        sb.AppendLine("Cel       Typ        Wartość      Residuum");
        foreach (var o in observations)
        {
            string v = o.Residual is double r ? r.ToString("F5", CultureInfo.InvariantCulture) : "—";
            sb.AppendLine($"{o.Target,-8} {o.Kind,-10} {o.Value,12:F5}  {v,10}");
        }
        sb.AppendLine();
        sb.AppendLine("Uwagi / warunki atmosferyczne: .................................");
        sb.AppendLine("Podpis: .................................");
        return sb.ToString();
    }

    public static string BuildTraverseProtocolTemplate(
        string traverseName,
        double angleMisclosureGon,
        double linearMisclosureMeters,
        double lengthMeters,
        IReadOnlyList<(string Number, double X, double Y)> stations)
    {
        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════════════════");
        sb.AppendLine("  PROTOKOŁ CIĄGU POLIGONOWEGO");
        sb.AppendLine("═══════════════════════════════════════════════════════");
        sb.AppendLine($"Data: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Ciąg: {traverseName}");
        sb.AppendLine($"Domknięcie kątowe:  {angleMisclosureGon:F4}ᵍ");
        sb.AppendLine($"Domknięcie liniowe: {linearMisclosureMeters:F4} m");
        sb.AppendLine($"Długość ciągu:     {lengthMeters:F3} m");
        sb.AppendLine();
        sb.AppendLine("Nr        X [m]          Y [m]");
        foreach (var s in stations)
            sb.AppendLine($"{s.Number,-8} {s.X,12:F4}  {s.Y,12:F4}");
        sb.AppendLine();
        sb.AppendLine("Klasa dokładności / ocena: .................................");
        sb.AppendLine("Podpis: .................................");
        return sb.ToString();
    }

    public static void ExportText(string filePath, string content, string format)
    {
        format = format.Trim().ToUpperInvariant();
        switch (format)
        {
            case "RTF":
                File.WriteAllText(filePath, ToRtf(content), Encoding.UTF8);
                break;
            case "DOCX":
                WriteDocx(filePath, content);
                break;
            case "PDF":
                WriteSimplePdf(filePath, content);
                break;
            case "TXT":
            default:
                File.WriteAllText(filePath, content, new UTF8Encoding(true));
                break;
        }
    }

    public static void ExportObservationSheetCsv(
        string filePath,
        IEnumerable<(string Station, string Target, string Kind, string Value, string Result)> rows)
    {
        using var w = new StreamWriter(filePath, false, new UTF8Encoding(true));
        w.WriteLine("Stanowisko;Cel;Typ;Obserwacja;Wynik");
        foreach (var r in rows)
            w.WriteLine($"{Esc(r.Station)};{Esc(r.Target)};{Esc(r.Kind)};{Esc(r.Value)};{Esc(r.Result)}");
    }

    /// <summary>Minimalny arkusz XLSX (Sheet1) — wartości jako tekst.</summary>
    public static void ExportObservationSheetXlsx(
        string filePath,
        IEnumerable<(string Station, string Target, string Kind, string Value, string Result)> rows)
    {
        var list = rows.ToList();
        using var fs = File.Create(filePath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        WriteZipEntry(zip, "[Content_Types].xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
            </Types>
            """);
        WriteZipEntry(zip, "_rels/.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);
        WriteZipEntry(zip, "xl/workbook.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                      xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets><sheet name="Zestawienie" sheetId="1" r:id="rId1"/></sheets>
            </workbook>
            """);
        WriteZipEntry(zip, "xl/_rels/workbook.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
            </Relationships>
            """);

        var sheet = new StringBuilder();
        sheet.AppendLine("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sheet.AppendLine("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
        WriteXlsxRow(sheet, 1, ["Stanowisko", "Cel", "Typ", "Obserwacja", "Wynik"]);
        int row = 2;
        foreach (var r in list)
        {
            WriteXlsxRow(sheet, row, [r.Station, r.Target, r.Kind, r.Value, r.Result]);
            row++;
        }
        sheet.AppendLine("</sheetData></worksheet>");
        WriteZipEntry(zip, "xl/worksheets/sheet1.xml", sheet.ToString());
    }

    private static void WriteXlsxRow(StringBuilder sb, int row, IReadOnlyList<string> cells)
    {
        sb.Append($"<row r=\"{row}\">");
        for (int i = 0; i < cells.Count; i++)
        {
            string col = ((char)('A' + i)).ToString();
            string text = XmlEsc(cells[i]);
            sb.Append($"<c r=\"{col}{row}\" t=\"inlineStr\"><is><t>{text}</t></is></c>");
        }
        sb.AppendLine("</row>");
    }

    private static string ToRtf(string plain)
    {
        var sb = new StringBuilder();
        sb.Append(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Courier New;}}\f0\fs18 ");
        foreach (char c in plain)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case '{': sb.Append(@"\{"); break;
                case '}': sb.Append(@"\}"); break;
                case '\n': sb.Append(@"\par "); break;
                case '\r': break;
                default:
                    if (c > 127) sb.Append(@"\u" + (int)c + "?");
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('}');
        return sb.ToString();
    }

    private static void WriteDocx(string filePath, string content)
    {
        var paras = content.Replace("\r\n", "\n").Split('\n');
        var body = new StringBuilder();
        foreach (string line in paras)
        {
            body.Append("<w:p><w:r><w:rPr><w:rFonts w:ascii=\"Consolas\" w:hAnsi=\"Consolas\"/><w:sz w:val=\"18\"/></w:rPr>");
            body.Append($"<w:t xml:space=\"preserve\">{XmlEsc(line)}</w:t></w:r></w:p>");
        }

        using var fs = File.Create(filePath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        WriteZipEntry(zip, "[Content_Types].xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
            </Types>
            """);
        WriteZipEntry(zip, "_rels/.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
            </Relationships>
            """);
        WriteZipEntry(zip, "word/document.xml",
            $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body>{body}<w:sectPr/></w:body>
            </w:document>
            """);
    }

    /// <summary>Buduje bajty PDF eksportu (ten sam układ co podgląd Operaty PDF).</summary>
    public static byte[] BuildPdfBytes(string content) =>
        BuildSimplePdfBytes(content);

    private static void WriteSimplePdf(string filePath, string content) =>
        File.WriteAllBytes(filePath, BuildSimplePdfBytes(content));

    private static byte[] BuildSimplePdfBytes(string content)
    {
        // Minimalny PDF 1.4 — A4, Courier 9 pt, 40/800, TL=11, 70 linii/strona (jak OperatPdfExportPreview).
        const int maxLinesPerPage = 70;
        const int maxChars = 110;
        string[] raw = content.Replace("\r\n", "\n").Split('\n');
        var lines = new List<string>(raw.Length);
        foreach (string line in raw)
            lines.Add(Truncate(line, maxChars));
        if (lines.Count == 0) lines.Add("(pusty dokument)");

        int pageCount = Math.Max(1, (lines.Count + maxLinesPerPage - 1) / maxLinesPerPage);
        var pageStreams = new List<string>(pageCount);
        for (int p = 0; p < pageCount; p++)
        {
            int start = p * maxLinesPerPage;
            var slice = lines.Skip(start).Take(maxLinesPerPage).ToList();
            var stream = new StringBuilder();
            stream.AppendLine("BT /F1 9 Tf 40 800 Td 11 TL");
            for (int i = 0; i < slice.Count; i++)
            {
                if (i > 0) stream.AppendLine("T*");
                stream.AppendLine($"({PdfEsc(slice[i])}) Tj");
            }
            stream.AppendLine("ET");
            pageStreams.Add(stream.ToString());
        }

        // Object layout: 1=Catalog, 2=Pages, 3..=page dicts, then content streams, then font
        int fontObj = 3 + pageCount * 2;
        var objs = new List<byte[]>();
        objs.Add(Encoding.ASCII.GetBytes("1 0 obj<< /Type /Catalog /Pages 2 0 R >>endobj\n"));

        var kids = new StringBuilder();
        for (int p = 0; p < pageCount; p++)
        {
            if (p > 0) kids.Append(' ');
            kids.Append($"{3 + p} 0 R");
        }
        objs.Add(Encoding.ASCII.GetBytes(
            $"2 0 obj<< /Type /Pages /Kids [{kids}] /Count {pageCount} >>endobj\n"));

        for (int p = 0; p < pageCount; p++)
        {
            int contentObj = 3 + pageCount + p;
            objs.Add(Encoding.ASCII.GetBytes(
                $"{3 + p} 0 obj<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {contentObj} 0 R /Resources << /Font << /F1 {fontObj} 0 R >> >> >>endobj\n"));
        }

        for (int p = 0; p < pageCount; p++)
        {
            string streamText = pageStreams[p];
            objs.Add(Encoding.ASCII.GetBytes(
                $"{3 + pageCount + p} 0 obj<< /Length {Encoding.ASCII.GetByteCount(streamText)} >>stream\n{streamText}endstream\nendobj\n"));
        }

        objs.Add(Encoding.ASCII.GetBytes(
            $"{fontObj} 0 obj<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>endobj\n"));

        using var ms = new MemoryStream();
        void WriteStr(string s)
        {
            byte[] b = Encoding.ASCII.GetBytes(s);
            ms.Write(b, 0, b.Length);
        }
        WriteStr("%PDF-1.4\n");
        var offsets = new List<long> { 0 };
        foreach (byte[] obj in objs)
        {
            offsets.Add(ms.Position);
            ms.Write(obj, 0, obj.Length);
        }
        long xref = ms.Position;
        WriteStr($"xref\n0 {objs.Count + 1}\n");
        WriteStr("0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
            WriteStr($"{offsets[i]:D10} 00000 n \n");
        WriteStr($"trailer<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static void WriteZipEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(content.Replace("\r\n", "\n").TrimStart());
    }

    private static string PadCoord(string v) =>
        string.IsNullOrWhiteSpace(v) ? "—" : v.Trim();

    private static string Esc(string s) =>
        (s ?? "").Replace(";", ",").Replace("\n", " ");

    private static string XmlEsc(string s) =>
        (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string PdfEsc(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s)
        {
            if (c is '(' or ')' or '\\') sb.Append('\\').Append(c);
            else if (c < 32 || c > 126) sb.Append('?');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max];
}
