using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Ekw;
using GeoAPP.Services.Ekw;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Mapowanie atrybutów EGiB/GML → numer KW / stan prawny działki (pod e-KW i wydruk).
/// </summary>
public static class ParcelEkwHelpers
{
    private static readonly string[] KwAttrKeys =
    [
        "numerKW", "nrKW", "NRKW", "KW", "kw", "idKW", "numerKsiegiWieczystej",
        "numerKsiegi", "ksiegaWieczysta", "oznaczenieKW", "podstawa", "podstawaPrawna",
        "dokumentPodstawy", "oznKW"
    ];

    private static readonly string[] LegalAttrKeys =
    [
        "stanPrawny", "stan_prawny", "uregulowanie", "statusPrawny", "status",
        "podstawaDokumentowa", "uwagi", "opis", "oznaczenie"
    ];

    private static readonly Regex UnregulatedHint = new(
        @"nieuregulow|nie\s*uregulow|brak\s*KW|bez\s*KW|brak\s*podstaw|nieustalon",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static void ApplyEwidencjaAttrs(DrawingParcel parcel, IReadOnlyDictionary<string, string>? attrs)
    {
        if (attrs is null) return;
        foreach (var kv in attrs)
        {
            if (string.IsNullOrWhiteSpace(kv.Value)) continue;
            parcel.Attributes[kv.Key] = kv.Value;
        }

        string? kwRaw = FindAttr(attrs, KwAttrKeys);
        if (!string.IsNullOrWhiteSpace(kwRaw))
            parcel.KwNumber = EkwBrowseService.NormalizeKw(kwRaw);

        parcel.LegalStatus = DetectLegalStatus(parcel.KwNumber, attrs);
        if (parcel.LegalStatus == ParcelLegalStatus.DocumentBasis &&
            string.IsNullOrWhiteSpace(parcel.KwNumber))
        {
            // podstawa bez numeru KW — zostaw DocumentBasis, ale CanBrowse będzie false
        }
    }

    public static ParcelLegalStatus DetectLegalStatus(
        string? kwNumber,
        IReadOnlyDictionary<string, string>? attrs)
    {
        string blob = "";
        if (attrs is not null)
        {
            foreach (string key in LegalAttrKeys)
            {
                if (attrs.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v))
                    blob += " " + v;
            }

            foreach (var kv in attrs)
                blob += " " + kv.Value;
        }

        if (!string.IsNullOrWhiteSpace(blob) && UnregulatedHint.IsMatch(blob))
            return ParcelLegalStatus.Unregulated;

        string norm = EkwBrowseService.NormalizeKw(kwNumber);
        if (!string.IsNullOrWhiteSpace(norm) &&
            EkwBrowseService.TryParseKw(norm, out _, out _, out _))
            return ParcelLegalStatus.DocumentBasis;

        if (!string.IsNullOrWhiteSpace(kwNumber) &&
            !kwNumber.Contains('[') &&
            kwNumber.Trim().Length >= 4)
            return ParcelLegalStatus.DocumentBasis;

        return ParcelLegalStatus.Unknown;
    }

    public static string LegalStatusLabel(ParcelLegalStatus status) => status switch
    {
        ParcelLegalStatus.DocumentBasis => "Podstawa / KW",
        ParcelLegalStatus.Unregulated => "Nieuregulowany stan prawny",
        _ => "Brak KW"
    };

    public static ParcelPrintRow ToPrintRow(DrawingParcel parcel)
    {
        double area = parcel.Vertices.Count >= 3
            ? DrawingGeometry.PolygonArea(parcel.Vertices)
            : 0;
        string kw = EkwBrowseService.NormalizeKw(parcel.KwNumber);
        if (string.IsNullOrWhiteSpace(kw))
            kw = string.IsNullOrWhiteSpace(parcel.KwNumber) ? "—" : parcel.KwNumber.Trim();

        return new ParcelPrintRow
        {
            ParcelId = parcel.Id,
            Number = string.IsNullOrWhiteSpace(parcel.Number) ? "(bez nr)" : parcel.Number,
            KwNumber = kw,
            LegalStatus = parcel.LegalStatus,
            LegalStatusLabel = LegalStatusLabel(parcel.LegalStatus),
            CanBrowseEkw = EkwBrowseService.CanBrowse(parcel),
            AreaSquareMeters = area,
            Details = area > 0
                ? $"{area.ToString("F2", CultureInfo.InvariantCulture)} m²"
                : ""
        };
    }

    public static IReadOnlyList<ParcelPrintRow> BuildPrintRows(IEnumerable<DrawingParcel> parcels) =>
        parcels
            .OrderBy(p => p.Number, StringComparer.OrdinalIgnoreCase)
            .Select(ToPrintRow)
            .ToList();

    /// <summary>Parsuje GML działek (po pobraniu z geoportalu) → lista z KW.</summary>
    public static List<DrawingParcel> LoadParcelsFromGml(string gmlPathOrXml)
    {
        string xml = gmlPathOrXml;
        if (gmlPathOrXml.IndexOf('<') < 0 && System.IO.File.Exists(gmlPathOrXml))
            xml = System.IO.File.ReadAllText(gmlPathOrXml);

        (List<DrawingEntity> entities, List<DrawingParcel> parcels, _, _) =
            DrawingGmlExchange.ImportXml(xml);

        // Gdy GML wrzucił KW tylko do entities (nie-parcel path), spróbuj scalić po numerze.
        foreach (DrawingParcel p in parcels)
        {
            if (!string.IsNullOrWhiteSpace(p.KwNumber) &&
                p.LegalStatus != ParcelLegalStatus.Unknown)
                continue;
            DrawingEntity? match = entities.FirstOrDefault(e =>
                string.Equals(e.Text, p.Number, StringComparison.OrdinalIgnoreCase) ||
                (e.Attributes.TryGetValue("idDzialki", out string? id) &&
                 string.Equals(id, p.Number, StringComparison.OrdinalIgnoreCase)));
            if (match is not null)
                ApplyEwidencjaAttrs(p, match.Attributes);
        }

        return parcels;
    }

    private static string? FindAttr(IReadOnlyDictionary<string, string> attrs, IEnumerable<string> keys)
    {
        foreach (string key in keys)
        {
            if (attrs.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v))
                return v;
        }

        // case-insensitive partial: klucz zawiera "kw"
        foreach (var kv in attrs)
        {
            if (kv.Key.Contains("kw", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(kv.Value) &&
                kv.Value.Length >= 6)
                return kv.Value;
        }

        return null;
    }
}
