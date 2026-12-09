using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Katalog ośrodków PODGiK (powiat / miejski) + typowe listy dokumentów do pobrania.
/// Katalog lokalny ośrodków. Live pobieranie WWW: <see cref="PodgikLiveDownloadService"/>.
/// </summary>
public static class PodgikOfficeCatalog
{
    private static readonly Lazy<IReadOnlyList<PodgikOffice>> LazyAll = new(BuildCatalog);

    public static IReadOnlyList<PodgikOffice> All => LazyAll.Value;

    public static PodgikOffice? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null :
        All.FirstOrDefault(o => o.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<PodgikOffice> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return All;
        string q = query.Trim();
        return All.Where(o =>
            o.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            o.City.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            o.Wojewodztwo.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            o.TerytPowiat.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            o.Id.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static string FormatDocumentList(PodgikOffice office)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"OŚRODEK: {office.Name}");
        sb.AppendLine($"Rodzaj: {(office.Kind == PodgikOfficeKind.Miejski ? "miejski" : "powiatowy")}");
        sb.AppendLine($"TERYT powiat: {office.TerytPowiat}");
        sb.AppendLine($"Województwo: {office.Wojewodztwo} · {office.City}");
        if (!string.IsNullOrWhiteSpace(office.WebsiteHint))
            sb.AppendLine($"WWW (hint): {office.WebsiteHint}");
        if (!string.IsNullOrWhiteSpace(office.EmailHint))
            sb.AppendLine($"E-mail (hint): {office.EmailHint}");
        sb.AppendLine();
        sb.AppendLine("Dokumenty / materiały do zamówienia lub pobrania:");
        sb.AppendLine("Kod;Tytuł;Format;Opłata;Uwagi");
        foreach (var d in office.Documents)
        {
            sb.AppendLine($"{d.Code};{d.Title};{d.Format};{(d.TypicallyFeeBased ? "tak" : "nie")};{d.Notes}");
        }
        return sb.ToString();
    }

    private static IReadOnlyList<PodgikOffice> BuildCatalog()
    {
        var common = StandardDocuments();
        return new List<PodgikOffice>
        {
            Office("podgik-warszawa", "Miejski Ośrodek Dokumentacji Geodezyjnej i Kartograficznej m.st. Warszawy",
                PodgikOfficeKind.Miejski, "1465", "mazowieckie", "Warszawa",
                "https://www.um.warszawa.pl/", "modgik@um.warszawa.pl", common),
            Office("podgik-krakow", "Miejski Ośrodek Dokumentacji Geodezyjnej i Kartograficznej w Krakowie",
                PodgikOfficeKind.Miejski, "1261", "małopolskie", "Kraków",
                "https://www.bip.krakow.pl/", "", common),
            Office("podgik-wroclaw", "Miejski Ośrodek Dokumentacji Geodezyjnej i Kartograficznej we Wrocławiu",
                PodgikOfficeKind.Miejski, "0264", "dolnośląskie", "Wrocław",
                "https://www.wroclaw.pl/", "", common),
            Office("podgik-poznan", "Miejski Ośrodek Dokumentacji Geodezyjnej i Kartograficznej w Poznaniu",
                PodgikOfficeKind.Miejski, "3064", "wielkopolskie", "Poznań",
                "https://www.poznan.pl/", "", common),
            Office("podgik-gdansk", "Miejski Ośrodek Dokumentacji Geodezyjnej i Kartograficznej w Gdańsku",
                PodgikOfficeKind.Miejski, "2261", "pomorskie", "Gdańsk",
                "https://www.gdansk.pl/", "", common),
            Office("podgik-lodz", "Miejski Ośrodek Dokumentacji Geodezyjnej i Kartograficznej w Łodzi",
                PodgikOfficeKind.Miejski, "1061", "łódzkie", "Łódź",
                "https://uml.lodz.pl/", "", common),
            Office("podgik-lublin", "Miejski Ośrodek Dokumentacji Geodezyjnej i Kartograficznej w Lublinie",
                PodgikOfficeKind.Miejski, "0663", "lubelskie", "Lublin",
                "https://lublin.eu/", "", common),
            Office("podgik-katowice", "Miejski Ośrodek Dokumentacji Geodezyjnej i Kartograficznej w Katowicach",
                PodgikOfficeKind.Miejski, "2469", "śląskie", "Katowice",
                "https://www.katowice.eu/", "", common),
            Office("podgik-pow-warszawski-zach", "PODGiK Powiat Warszawski Zachodni",
                PodgikOfficeKind.Powiatowy, "1432", "mazowieckie", "Ożarów Mazowiecki",
                "", "", common),
            Office("podgik-pow-piaseczynski", "PODGiK Powiat Piaseczyński",
                PodgikOfficeKind.Powiatowy, "1418", "mazowieckie", "Piaseczno",
                "", "", common),
            Office("podgik-pow-krakowski", "PODGiK Powiat Krakowski",
                PodgikOfficeKind.Powiatowy, "1206", "małopolskie", "Kraków (powiat)",
                "", "", common),
            Office("podgik-pow-wroclawski", "PODGiK Powiat Wrocławski",
                PodgikOfficeKind.Powiatowy, "0223", "dolnośląskie", "Wrocław (powiat)",
                "", "", common),
            Office("podgik-pow-poznanski", "PODGiK Powiat Poznański",
                PodgikOfficeKind.Powiatowy, "3021", "wielkopolskie", "Poznań (powiat)",
                "", "", common),
            Office("podgik-pow-gdanski", "PODGiK Powiat Gdański",
                PodgikOfficeKind.Powiatowy, "2204", "pomorskie", "Pruszcz Gdański",
                "", "", common),
            Office("podgik-pow-bielski", "PODGiK Powiat Bielski (śląskie)",
                PodgikOfficeKind.Powiatowy, "2401", "śląskie", "Bielsko-Biała (powiat)",
                "", "", common),
            Office("podgik-demo", "PODGiK DEMO (GeoAPP smoke)",
                PodgikOfficeKind.Powiatowy, "0000", "demo", "Demo",
                "https://example.local/podgik", "demo@geoapp.local", common),
        };
    }

    private static PodgikOffice Office(
        string id, string name, PodgikOfficeKind kind, string teryt, string woj, string city,
        string www, string email, IReadOnlyList<PodgikDownloadableDocument> docs) => new()
    {
        Id = id,
        Name = name,
        Kind = kind,
        TerytPowiat = teryt,
        Wojewodztwo = woj,
        City = city,
        WebsiteHint = www,
        EmailHint = email,
        Documents = docs.Select(CloneDoc).ToList()
    };

    private static PodgikDownloadableDocument CloneDoc(PodgikDownloadableDocument d) => new()
    {
        Code = d.Code,
        Title = d.Title,
        Format = d.Format,
        Notes = d.Notes,
        TypicallyFeeBased = d.TypicallyFeeBased
    };

    private static List<PodgikDownloadableDocument> StandardDocuments() =>
    [
        new() { Code = "EGIB-DZ", Title = "Wypis / wyrys z EGiB (działka)", Format = "PDF/GML", Notes = "granice, nr, powierzchnia" },
        new() { Code = "EGIB-BUD", Title = "Wypis budynki / lokale", Format = "PDF", Notes = "opcjonalnie" },
        new() { Code = "MAPA-ZAS", Title = "Mapa zasadnicza (wycinek)", Format = "DXF/PDF/GML", Notes = "aktualność wg ośrodka" },
        new() { Code = "OSNOWA", Title = "Punkty osnowy / katalog", Format = "CSV/PDF", Notes = "klasa / dokładność" },
        new() { Code = "GESUT", Title = "Sieci uzbrojenia (GESUT)", Format = "GML/DXF", Notes = "warstwy branżowe" },
        new() { Code = "BDOT", Title = "BDOT500 / obiekty", Format = "GML", Notes = "gdy dostępne" },
        new() { Code = "ORTO", Title = "Ortofotomapa / NMT wycinek", Format = "GeoTIFF", Notes = "często GUGiK / geoportal" },
        new() { Code = "ZGL-PRACA", Title = "Formularz zgłoszenia pracy geodezyjnej", Format = "PDF/XML", TypicallyFeeBased = false, Notes = "e-usługa ośrodka" },
        new() { Code = "OPERAT-WZOR", Title = "Wymagania / spis załączników operatu", Format = "PDF", TypicallyFeeBased = false, Notes = "zakres 1/2/4" },
        new() { Code = "KW-HINT", Title = "Informacja o KW (hint / odsyłacz)", Format = "PDF/URL", Notes = "KW w sądzie — placeholder" },
    ];
}
