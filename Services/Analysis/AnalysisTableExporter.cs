using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeoAPP.Models.Analysis;

namespace GeoAPP.Services.Analysis;

/// <summary>Eksport tabeli wyników analiz do CSV / XLSX (lite).</summary>
public static class AnalysisTableExporter
{
    private static readonly string[] Headers = ["Kategoria", "Nazwa", "Wartość", "Jednostka", "Szczegóły"];

    public static void ExportCsv(string filePath, IEnumerable<AnalysisResultRow> rows)
    {
        using var w = new StreamWriter(filePath, false, new UTF8Encoding(true));
        w.WriteLine(string.Join(';', Headers));
        foreach (AnalysisResultRow r in rows)
            w.WriteLine($"{Esc(r.Category)};{Esc(r.Name)};{Esc(r.Value)};{Esc(r.Unit)};{Esc(r.Details)}");
    }

    public static void ExportXlsx(string filePath, IEnumerable<AnalysisResultRow> rows)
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
              <sheets><sheet name="Analizy" sheetId="1" r:id="rId1"/></sheets>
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
        WriteXlsxRow(sheet, 1, Headers);
        int row = 2;
        foreach (AnalysisResultRow r in list)
        {
            WriteXlsxRow(sheet, row, [r.Category, r.Name, r.Value, r.Unit, r.Details]);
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
            sb.Append($"<c r=\"{col}{row}\" t=\"inlineStr\"><is><t>{XmlEsc(cells[i])}</t></is></c>");
        }

        sb.AppendLine("</row>");
    }

    private static void WriteZipEntry(ZipArchive zip, string name, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private static string Esc(string value)
    {
        if (value.Contains(';') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    private static string XmlEsc(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
