using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GeoAPP.Services;

public static class OpenDocumentSpreadsheetReader
{
    private static readonly XNamespace TableNamespace = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace TextNamespace = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace OfficeNamespace = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private const int MaximumExpandedRows = 1_000_000;
    private const int MaximumExpandedColumns = 10_000;

    public static string ReadFirstSheet(Stream odsStream)
    {
        using var archive = new ZipArchive(odsStream, ZipArchiveMode.Read, leaveOpen: true);
        ZipArchiveEntry contentEntry = archive.GetEntry("content.xml")
            ?? throw new InvalidDataException("Plik ODS nie zawiera dokumentu content.xml.");

        using Stream contentStream = contentEntry.Open();
        using XmlReader xmlReader = XmlReader.Create(contentStream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        });
        XDocument document = XDocument.Load(xmlReader);
        XElement? firstTable = document.Descendants(TableNamespace + "table").FirstOrDefault();
        if (firstTable is null)
            throw new InvalidDataException("W pliku ODS nie znaleziono arkusza.");

        var output = new StringBuilder();
        int rowCount = 0;
        foreach (XElement row in firstTable.Elements().Where(element =>
                     element.Name == TableNamespace + "table-row" ||
                     element.Name == TableNamespace + "table-header-rows" ||
                     element.Name == TableNamespace + "table-rows")
                 .SelectMany(element => element.Name == TableNamespace + "table-row"
                     ? [element]
                     : element.Elements(TableNamespace + "table-row")))
        {
            int repeatedRows = GetRepeatCount(row, TableNamespace + "number-rows-repeated", MaximumExpandedRows);
            string[] cells = ReadRow(row);
            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            for (int repeat = 0; repeat < repeatedRows; repeat++)
            {
                if (++rowCount > MaximumExpandedRows)
                    throw new InvalidDataException("Arkusz ODS zawiera zbyt wiele wierszy do zaimportowania.");

                if (output.Length > 0) output.Append('\n');
                for (int column = 0; column < cells.Length; column++)
                {
                    if (column > 0) output.Append('\t');
                    AppendQuotedField(output, cells[column]);
                }
            }
        }

        return output.ToString();
    }

    private static string[] ReadRow(XElement row)
    {
        var cells = new List<string>();
        foreach (XElement cell in row.Elements().Where(element =>
                     element.Name == TableNamespace + "table-cell" ||
                     element.Name == TableNamespace + "covered-table-cell"))
        {
            int repeats = GetRepeatCount(cell, TableNamespace + "number-columns-repeated", MaximumExpandedColumns);
            string value = cell.Name == TableNamespace + "covered-table-cell" ? "" : GetCellValue(cell);
            if (cells.Count + repeats > MaximumExpandedColumns)
                throw new InvalidDataException("Wiersz arkusza ODS zawiera zbyt wiele kolumn do zaimportowania.");

            for (int repeat = 0; repeat < repeats; repeat++)
                cells.Add(value);
        }

        return cells.ToArray();
    }

    private static string GetCellValue(XElement cell)
    {
        string? valueType = (string?)cell.Attribute(OfficeNamespace + "value-type");
        string? value = (string?)cell.Attribute(OfficeNamespace + "value");
        if (valueType is "float" or "currency" or "percentage" && value is not null)
            return value;

        XElement[] paragraphs = cell.Elements(TextNamespace + "p").ToArray();
        if (paragraphs.Length > 0)
            return string.Join(' ', paragraphs.Select(paragraph => string.Concat(
                paragraph.DescendantNodes().Select(node => node switch
                {
                    XText text => text.Value,
                    XElement element when element.Name == TextNamespace + "s" =>
                        new string(' ', GetRepeatCount(element, TextNamespace + "c", MaximumExpandedColumns)),
                    XElement element when element.Name == TextNamespace + "tab" => "\t",
                    XElement element when element.Name == TextNamespace + "line-break" => " ",
                    _ => ""
                }))));

        return value ?? "";
    }

    private static int GetRepeatCount(XElement element, XName attributeName, int maximum)
    {
        string? repeatText = (string?)element.Attribute(attributeName);
        if (repeatText is null) return 1;
        if (!int.TryParse(repeatText, NumberStyles.None, CultureInfo.InvariantCulture, out int repeat) ||
            repeat < 1 || repeat > maximum)
            throw new InvalidDataException($"Plik ODS zawiera nieprawidłową wartość powtórzenia: {repeatText}.");
        return repeat;
    }

    private static void AppendQuotedField(StringBuilder output, string value) =>
        output.Append('"').Append(value.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
}
