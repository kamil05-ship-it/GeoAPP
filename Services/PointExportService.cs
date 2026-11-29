using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using CSMath;
using GeoAPP.Models;
using MaxRev.Gdal.Core;
using OSGeo.OGR;

namespace GeoAPP.Services;

public static class PointExportService
{
    public static void Export(
        string filePath,
        string format,
        IReadOnlyList<SurveyPoint> points,
        ACadVersion? cadVersion = null)
    {
        if (points.Count == 0)
            throw new InvalidDataException("Zaznacz co najmniej jeden punkt do eksportu.");

        switch (format)
        {
            case "Plik tekstowy (.txt)":
                WriteDelimitedText(filePath, points, '\t');
                break;
            case "Plik CSV (.csv)":
                WriteCsv(filePath, points);
                break;
            case "Plik DXF/DWG":
                WriteCad(filePath, points, cadVersion);
                break;
            case "GI2000 (.gi2000)":
                WriteGi2000(filePath, points);
                break;
            case "MIF (MapInfo 3.0)":
                WriteOgrDataset(filePath, "MapInfo File", points, OgrDatasetType.Attributes);
                break;
            case "DGN (MicroStation)":
                WriteOgrDataset(filePath, "DGN", points, OgrDatasetType.GeometryOnly);
                break;
            case "WMF":
                WriteWmf(filePath, points);
                break;
            case "EWMapa ASCII (.txt)":
                WriteDelimitedText(filePath, points, ';');
                break;
            case "Leica GSI":
                WriteGsi(filePath, points);
                break;
            case "SHP (QGIS, ArcGIS)":
                WriteOgrDataset(filePath, "ESRI Shapefile", points, OgrDatasetType.Attributes);
                break;
            default:
                throw new NotSupportedException($"Eksport formatu „{format}” nie jest obsługiwany.");
        }
    }

    private static void WriteDelimitedText(string filePath, IEnumerable<SurveyPoint> points, char separator)
    {
        using var writer = new StreamWriter(filePath, false, new UTF8Encoding(true));
        writer.WriteLine(string.Join(separator, ["NR", "X", "Y", "H", "Kod"]));
        foreach (SurveyPoint point in points)
        {
            writer.WriteLine(string.Join(separator,
                EscapeDelimited(point.Number, separator),
                FormatCoordinate(point.X),
                FormatCoordinate(point.Y),
                FormatCoordinate(point.H),
                EscapeDelimited(point.Code, separator)));
        }
    }

    private static void WriteCsv(string filePath, IEnumerable<SurveyPoint> points)
    {
        using var writer = new StreamWriter(filePath, false, new UTF8Encoding(true));
        writer.WriteLine("NR,X,Y,H,Kod");
        foreach (SurveyPoint point in points)
        {
            writer.WriteLine(string.Join(',',
                EscapeCsv(point.Number),
                FormatCoordinate(point.X),
                FormatCoordinate(point.Y),
                FormatCoordinate(point.H),
                EscapeCsv(point.Code)));
        }
    }

    private static void WriteGi2000(string filePath, IEnumerable<SurveyPoint> points)
    {
        using var writer = new StreamWriter(filePath, false, new UTF8Encoding(true));
        writer.WriteLine("#_SEPARATOR=;");
        writer.WriteLine("#_WERSJA=2000");
        writer.WriteLine("#PUNKTY_KAN=Kod;Dotychczasowy_numer;X_w_ukł_bieżącym;Y_w_ukł_bieżącym;H_w_ukł_bieżącym;Numer_operatu;");
        foreach (SurveyPoint point in points)
        {
            writer.WriteLine(string.Join(';',
                EscapeDelimited(point.Code, ';'),
                EscapeDelimited(point.Number, ';'),
                FormatCoordinate(point.X),
                FormatCoordinate(point.Y),
                FormatCoordinate(point.H),
                "") + ";");
        }
        writer.WriteLine("#KONIEC");
    }

    private static void WriteCad(
        string filePath,
        IEnumerable<SurveyPoint> points,
        ACadVersion? version = null)
    {
        string extension = Path.GetExtension(filePath);
        ACadVersion targetVersion = version ?? Services.Drawing.CadExportVersions.DefaultVersion;
        Services.Drawing.DrawingCadFileConverter.EnsureDwgVersionSupported(extension, targetVersion);
        var document = new CadDocument(targetVersion);
        document.Header.Version = targetVersion;
        var layers = new Dictionary<string, ACadSharp.Tables.Layer>(StringComparer.OrdinalIgnoreCase);
        foreach (SurveyPoint surveyPoint in points)
        {
            double x = ParseCoordinate(surveyPoint.X, "X");
            double y = ParseCoordinate(surveyPoint.Y, "Y");
            double z = string.IsNullOrWhiteSpace(surveyPoint.H) ? 0 : ParseCoordinate(surveyPoint.H, "H");
            string layerName = SanitizeLayerName(surveyPoint.Code);
            if (!layers.TryGetValue(layerName, out ACadSharp.Tables.Layer? layer))
            {
                document.Layers.Add(new ACadSharp.Tables.Layer(layerName));
                layer = document.Layers[layerName];
                layers.Add(layerName, layer);
            }
            Point point = new()
            {
                Location = new XYZ(x, y, z),
                Layer = layer
            };
            document.Entities.Add(point);
            document.Entities.Add(new TextEntity
            {
                InsertPoint = new XYZ(x + 0.5, y + 0.5, z),
                Height = 0.8,
                Value = string.Join(' ', new[] { surveyPoint.Number, surveyPoint.Code }
                    .Where(value => !string.IsNullOrWhiteSpace(value))),
                Layer = layer
            });
        }

        if (extension.Equals(".dwg", StringComparison.OrdinalIgnoreCase))
        {
            using var writer = new DwgWriter(filePath, document);
            writer.Write();
        }
        else
        {
            using var writer = new DxfWriter(filePath, document, false);
            writer.Write();
        }
    }

    private static void WriteOgrDataset(
        string filePath,
        string driverName,
        IReadOnlyList<SurveyPoint> points,
        OgrDatasetType datasetType)
    {
        GdalBase.ConfigureAll();
        Driver? driver = Ogr.GetDriverByName(driverName);
        if (driver is null)
            throw new NotSupportedException($"Sterownik GDAL „{driverName}” nie jest dostępny.");

        if (File.Exists(filePath))
            driver.DeleteDataSource(filePath);

        string[] creationOptions = [];
        if (driverName == "DGN")
        {
            string seedPath = Path.Combine(AppContext.BaseDirectory, "runtimes", "any", "native",
                "gdal-data", "seed_3d.dgn");
            if (!File.Exists(seedPath))
                throw new NotSupportedException("Brak pliku wzorcowego GDAL seed_3d.dgn wymaganego do tworzenia pliku DGN.");
            creationOptions = [$"SEED={seedPath}", "3D=YES"];
        }

        using DataSource output = driver.CreateDataSource(filePath, creationOptions);
        wkbGeometryType geometryType = wkbGeometryType.wkbPoint25D;
        using Layer layer = output.CreateLayer(Path.GetFileNameWithoutExtension(filePath), null, geometryType, []);

        if (datasetType == OgrDatasetType.Attributes)
            CreatePointFields(layer);

        foreach (SurveyPoint point in points)
        {
            using var feature = new Feature(layer.GetLayerDefn());
            using var geometry = new Geometry(geometryType);
            double x = ParseCoordinate(point.X, "X");
            double y = ParseCoordinate(point.Y, "Y");
            double h = string.IsNullOrWhiteSpace(point.H) ? 0 : ParseCoordinate(point.H, "H");
            geometry.AddPoint(x, y, h);
            feature.SetGeometry(geometry);
            if (datasetType == OgrDatasetType.Attributes)
            {
                feature.SetField("NUMBER", point.Number);
                feature.SetField("X", x);
                feature.SetField("Y", y);
                feature.SetField("HEIGHT", point.H);
                feature.SetField("CODE", point.Code);
            }
            layer.CreateFeature(feature);
        }
    }

    private static void CreatePointFields(Layer layer)
    {
        CreateStringField(layer, "NUMBER", 80);
        CreateRealField(layer, "X");
        CreateRealField(layer, "Y");
        CreateStringField(layer, "HEIGHT", 32);
        CreateStringField(layer, "CODE", 120);
    }

    private static void CreateStringField(Layer layer, string name, int width)
    {
        using var field = new FieldDefn(name, FieldType.OFTString);
        field.SetWidth(width);
        layer.CreateField(field, 1);
    }

    private static void CreateRealField(Layer layer, string name)
    {
        using var field = new FieldDefn(name, FieldType.OFTReal);
        field.SetPrecision(12);
        layer.CreateField(field, 1);
    }

    private static void WriteWmf(string filePath, IReadOnlyList<SurveyPoint> points)
    {
        var coordinates = points.Select(point => (
            X: ParseCoordinate(point.X, "X"),
            Y: ParseCoordinate(point.Y, "Y"))).ToArray();
        double minX = coordinates.Min(point => point.X);
        double maxX = coordinates.Max(point => point.X);
        double minY = coordinates.Min(point => point.Y);
        double maxY = coordinates.Max(point => point.Y);
        double width = Math.Max(maxX - minX, 1);
        double height = Math.Max(maxY - minY, 1);

        using var stream = File.Create(filePath);
        using var writer = new BinaryWriter(stream, Encoding.Unicode, leaveOpen: true);
        var records = new List<byte[]>();
        records.Add(CreateWmfRecord(0x0103, Word(8)));
        records.Add(CreateWmfRecord(0x020B, Word(0), Word(0)));
        records.Add(CreateWmfRecord(0x020C, Word(10000), Word(10000)));
        foreach ((double x, double y) in coordinates)
        {
            short mappedX = ToWmfCoordinate((x - minX) / width * 9800 + 100);
            short mappedY = ToWmfCoordinate(9900 - (y - minY) / height * 9800);
            records.Add(CreateWmfRecord(0x0418,
                Word(mappedY + 35), Word(mappedX + 35), Word(mappedY - 35), Word(mappedX - 35)));
        }
        records.Add(CreateWmfRecord(0, []));

        uint fileWords = (uint)(9 + records.Sum(record => record.Length / 2));
        uint maxRecordWords = (uint)records.Max(record => record.Length / 2);
        writer.Write((ushort)1);
        writer.Write((ushort)9);
        writer.Write((ushort)0x0300);
        writer.Write(fileWords);
        writer.Write((ushort)1);
        writer.Write(maxRecordWords);
        writer.Write((ushort)0);
        foreach (byte[] record in records)
            writer.Write(record);
    }

    private static byte[] CreateWmfRecord(ushort function, params byte[][] parameters)
    {
        int length = sizeof(uint) + sizeof(ushort) + parameters.Sum(parameter => parameter.Length);
        using var stream = new MemoryStream(length);
        using var writer = new BinaryWriter(stream);
        writer.Write((uint)(length / 2));
        writer.Write(function);
        foreach (byte[] parameter in parameters)
            writer.Write(parameter);
        return stream.ToArray();
    }

    private static byte[] Word(short value)
    {
        byte[] bytes = BitConverter.GetBytes(value);
        return bytes;
    }

    private static short ToWmfCoordinate(double value) =>
        (short)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);

    private static void WriteGsi(string filePath, IEnumerable<SurveyPoint> points)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var writer = new StreamWriter(filePath, false, Encoding.GetEncoding(1250));
        int sequence = 0;
        foreach (SurveyPoint point in points)
        {
            if (sequence > 9999)
                throw new InvalidDataException("Leica GSI-16 obsługuje maksymalnie 10 000 rekordów w jednym pliku eksportu.");

            var words = new List<string>
            {
                $"*11{sequence:D4}+{EncodeGsiText(point.Number, "numer punktu")}",
                $"81..10{EncodeGsiCoordinate(point.X, "X")}",
                $"82..10{EncodeGsiCoordinate(point.Y, "Y")}"
            };
            if (!string.IsNullOrWhiteSpace(point.H))
                words.Add($"83..10{EncodeGsiCoordinate(point.H, "H")}");
            if (!string.IsNullOrWhiteSpace(point.Code))
                words.Add($"41....+{EncodeGsiText(point.Code, "kod")}");
            writer.WriteLine(string.Join(' ', words));
            sequence++;
        }
    }

    private static string EncodeGsiText(string value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException($"Pole {field} jest puste i nie może być zapisane w pliku Leica GSI.");

        string encoded = new string(value.Trim().Select(character =>
            char.IsWhiteSpace(character) ? '_' : char.IsControl(character) ? '_' : character).ToArray());
        if (encoded.Length > 16 || encoded.Contains('+') || encoded.Contains('*'))
            throw new InvalidDataException($"Pole {field} nie mieści się w słowie Leica GSI-16.");
        return encoded.PadLeft(16, '0');
    }

    private static string EncodeGsiCoordinate(string value, string column)
    {
        decimal coordinate = (decimal)ParseCoordinate(value, column);
        decimal scaled = decimal.Round(coordinate * 1000m, 0, MidpointRounding.AwayFromZero);
        string sign = scaled < 0 ? "-" : "+";
        string digits = Math.Abs(scaled).ToString("0000000000000000", CultureInfo.InvariantCulture);
        if (digits.Length > 16)
            throw new InvalidDataException($"Współrzędna {column} przekracza zakres pola Leica GSI-16.");
        return sign + digits;
    }

    private static double ParseCoordinate(string value, string column)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double coordinate) ||
            !double.IsFinite(coordinate))
            throw new FormatException($"Współrzędna {column} ma nieprawidłową wartość: „{value}”.");
        return coordinate;
    }

    private static string FormatCoordinate(string value) =>
        string.IsNullOrWhiteSpace(value) ? "" : ParseCoordinate(value, "punkt").ToString("R", CultureInfo.InvariantCulture);

    private static string EscapeCsv(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : $"\"{value.Replace("\"", "\"\"")}\"";

    private static string EscapeDelimited(string value, char separator) =>
        value.IndexOfAny([separator, '"', '\r', '\n']) < 0
            ? value
            : $"\"{value.Replace("\"", "\"\"")}\"";

    private static string SanitizeLayerName(string layerName)
    {
        if (string.IsNullOrWhiteSpace(layerName)) return "0";
        char[] invalidCharacters = ['<', '>', '/', '\\', '"', ':', ';', '?', '*', '|', '=', ',', '`'];
        string sanitized = new(layerName.Select(character =>
            invalidCharacters.Contains(character) || char.IsControl(character) ? '_' : character).ToArray());
        return sanitized.Length == 0 ? "0" : sanitized[..Math.Min(sanitized.Length, 255)];
    }

    private static byte[] Word(int value) => BitConverter.GetBytes((short)value);

    private enum OgrDatasetType
    {
        Attributes,
        GeometryOnly
    }
}
