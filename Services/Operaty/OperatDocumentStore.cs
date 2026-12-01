using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using GeoAPP.Models.Operaty;
using GeoAPP.Services;

namespace GeoAPP.Services.Operaty;

/// <summary>Zapis / odczyt operatów w archiwum .prj (operaty/index.json + operaty/{id}.json).</summary>
public static class OperatDocumentStore
{
    public const string IndexEntryName = "operaty/index.json";
    public const string DocumentsPrefix = "operaty/docs/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(OperatDocument doc) =>
        JsonSerializer.SerializeToUtf8Bytes(doc, JsonOptions);

    public static OperatDocument Deserialize(byte[] content)
    {
        if (content is null || content.Length == 0)
            return new OperatDocument();
        return JsonSerializer.Deserialize<OperatDocument>(content, JsonOptions) ?? new OperatDocument();
    }

    public static byte[] SerializeIndex(OperatIndex index) =>
        JsonSerializer.SerializeToUtf8Bytes(index, JsonOptions);

    public static OperatIndex DeserializeIndex(byte[]? content)
    {
        if (content is null || content.Length == 0)
            return new OperatIndex();
        try
        {
            return JsonSerializer.Deserialize<OperatIndex>(content, JsonOptions) ?? new OperatIndex();
        }
        catch (JsonException)
        {
            return new OperatIndex();
        }
    }

    public static OperatIndex ReadIndex(string projectPath) =>
        ProjectArchiveStore.ReadOperatIndex(projectPath);

    public static OperatDocument? ReadDocument(string projectPath, string id) =>
        ProjectArchiveStore.ReadOperatDocument(projectPath, id);

    public static void SaveDocument(string projectPath, OperatDocument doc)
    {
        doc.UpdatedAt = DateTimeOffset.Now;
        ProjectArchiveStore.SaveOperatDocument(projectPath, doc);
    }

    public static IReadOnlyList<OperatDocument> ReadAll(string projectPath)
    {
        OperatIndex index = ReadIndex(projectPath);
        var list = new List<OperatDocument>();
        foreach (OperatIndexEntry e in index.Items)
        {
            OperatDocument? d = ReadDocument(projectPath, e.Id);
            if (d is not null) list.Add(d);
        }
        return list;
    }

    /// <summary>Buduje dokument z wbudowanego szablonu.</summary>
    public static OperatDocument CreateFromTemplate(
        OperatType type,
        string title,
        string objectName,
        string client,
        string contractor,
        string crs,
        string heightSystem)
    {
        var doc = new OperatDocument
        {
            Title = string.IsNullOrWhiteSpace(title) ? DefaultTitle(type) : title.Trim(),
            Type = type,
            ObjectName = objectName ?? "",
            ClientName = client ?? "",
            ContractorName = contractor ?? "",
            CrsName = string.IsNullOrWhiteSpace(crs) ? "PL-2000" : crs,
            HeightSystem = string.IsNullOrWhiteSpace(heightSystem) ? "PL-EVRF2007-NH" : heightSystem,
            Status = OperatStatus.Szkic
        };
        doc.VersionHistory.Add(new OperatVersionEntry
        {
            Version = 1,
            Note = "Utworzono z szablonu",
            Status = OperatStatus.Szkic
        });

        switch (type)
        {
            case OperatType.Osnowa:
                AddSection(doc, "1. Przedmiot i zakres",
                    "Operat techniczny pomiaru / założenia osnowy geodezyjnej.\n" +
                    $"Obiekt: {doc.ObjectName}\nZleceniodawca: {doc.ClientName}\nWykonawca: {doc.ContractorName}");
                AddSection(doc, "2. Podstawa prawna i normy",
                    "Pomiar wykonano zgodnie z obowiązującymi przepisami oraz standardami technicznymi G-1 / G-7 (styl protokołu).");
                AddSection(doc, "3. Układ współrzędnych",
                    $"CRS: {doc.CrsName}\nUkład wysokościowy: {doc.HeightSystem}\nJednostka: {doc.LinearUnit}");
                AddSection(doc, "4. Protokół pomiarów (G-7)",
                    "(Wstaw wyniki z Obliczeń — protokół G-7 / stanowiska / ciąg.)");
                AddSection(doc, "5. Wykaz punktów",
                    "(Tabela punktów z projektu.)");
                AddSection(doc, "6. Wnioski i podpisy",
                    "Wykonawca: ........................    Data: ............\nKontrolujący: .....................    Data: ............");
                break;

            case OperatType.MapaSytuacyjna:
                AddSection(doc, "1. Przedmiot",
                    $"Mapa sytuacyjno-wysokościowa — obiekt: {doc.ObjectName}.");
                AddSection(doc, "2. Skala i kompozycja",
                    $"Skala: {doc.MapScale}\nRamka / legenda: (wstaw z Rysowania)");
                AddSection(doc, "3. Układ",
                    $"CRS: {doc.CrsName} · H: {doc.HeightSystem}");
                AddSection(doc, "4. Spis treści mapy",
                    "Warstwy sytuacyjne, wysokościowe, osnowa, legenda, tabela działek.");
                AddSection(doc, "5. Załączniki",
                    "Plik mapy / eksport PDF kompozycji.");
                break;

            case OperatType.Inwentaryzacja:
                AddSection(doc, "1. Przedmiot inwentaryzacji",
                    $"Inwentaryacja powykonawcza — {doc.ObjectName}.");
                AddSection(doc, "2. Zakres pomiaru",
                    "Obiekty pomierzone, porównanie z projektem (gdy dostępne).");
                AddSection(doc, "3. Wyniki i tabele",
                    "(Wstaw tabele z Analiz / Obliczeń.)");
                AddSection(doc, "4. Załączniki",
                    "Rysunki, protokoły, pliki wymienne.");
                break;

            case OperatType.Fotogrametria:
                AddSection(doc, "1. Nalot / sesja",
                    $"Operat fotogrametryczny — {doc.ObjectName}.\n(Metadane z modułu Drony.)");
                AddSection(doc, "2. Wyrównanie i GCP",
                    "Metoda wyrównania, residuals, check points.");
                AddSection(doc, "3. Produkty",
                    "Ortofoto, DSM/DTM, chmura, QA pokrycia/GSD.");
                AddSection(doc, "4. Układ",
                    $"CRS: {doc.CrsName} · H: {doc.HeightSystem}");
                AddSection(doc, "5. Załączniki",
                    "Raport QA, kamery CSV, GeoTIFF.");
                break;

            case OperatType.Wywiad:
                AddSection(doc, "1. Przedmiot wywiadu",
                    $"Mapa wywiadu / wywiad terenowy — obiekt: {doc.ObjectName}.\n" +
                    $"Zleceniodawca: {doc.ClientName}\nWykonawca: {doc.ContractorName}");
                AddSection(doc, "2. Układ i skala",
                    $"CRS: {doc.CrsName}\nH: {doc.HeightSystem}\nSkala: {doc.MapScale}");
                AddSection(doc, "3. Mapa wywiadu",
                    "(Wstaw kompozycję: istniejące / projektowane / kolizje z Rysowania.)");
                AddSection(doc, "4. Szkic polowy",
                    "(Auto-szkic z punktów i działek projektu.)");
                AddSection(doc, "5. Wnioski wywiadu",
                    "Kolizje do wyjaśnienia, braki w zasobie, ustalenia terenowe.");
                AddSection(doc, "6. Podpisy",
                    "Wykonawca: ........................    Data: ............");
                break;

            default:
                AddSection(doc, "1. Wstęp", "Własny szablon operatu.");
                break;
        }

        return doc;
    }

    /// <summary>Tworzy operat z profilu zakresu PODGiK (1 / 2 / 4).</summary>
    public static OperatDocument CreateFromZakres(
        PodgikZakres zakres,
        string title,
        string objectName,
        string client,
        string contractor,
        string crs,
        string heightSystem)
    {
        OperatZakresProfile? profile = OperatZakresCatalog.Find(zakres)
            ?? throw new ArgumentException("Nieobsługiwany zakres PODGiK: " + zakres);

        OperatDocument doc = CreateFromTemplate(
            profile.PreferredOperatType,
            string.IsNullOrWhiteSpace(title) ? profile.Name : title,
            objectName, client, contractor, crs, heightSystem);
        doc.Zakres = zakres;
        doc.Notes = (doc.Notes + "\n" + profile.Description).Trim();

        // Uzupełnij sekcje typowe dla profilu, jeśli szablon ich nie ma
        EnsureSection(doc, "Spis treści paczki PODGiK",
            BuildPackageToc(profile));
        if (zakres == PodgikZakres.Zakres2)
            EnsureSection(doc, "Mapa wywiadu",
                "(Wstaw mapę wywiadu — istniejące / projektowane / kolizje.)");
        if (zakres is PodgikZakres.Zakres1 or PodgikZakres.Zakres2 or PodgikZakres.Zakres4)
            EnsureSection(doc, "Szkic polowy (auto)",
                "(Wygeneruj auto-szkic z punktów i działek.)");
        if (zakres == PodgikZakres.Zakres4)
            EnsureSection(doc, "Porównanie z projektem",
                "Porównanie stanu pomierzonego z dokumentacją projektową (do uzupełnienia).");

        return doc;
    }

    private static string BuildPackageToc(OperatZakresProfile profile)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Profil: {profile.Name} ({profile.Code})");
        sb.AppendLine(profile.Description);
        sb.AppendLine();
        sb.AppendLine("Wymagane elementy paczki:");
        foreach (OperatRequiredItem item in profile.RequiredItems.OrderBy(i => i.Order))
        {
            string flag = item.Mandatory ? "[obowiązkowy]" : "[opcjonalny]";
            sb.AppendLine($"  {item.Order}. {item.Code} — {item.Title} {flag} → {item.SuggestedFileName}");
        }
        return sb.ToString();
    }

    private static void EnsureSection(OperatDocument doc, string title, string body)
    {
        if (doc.Sections.Any(s => string.Equals(s.Title, title, StringComparison.OrdinalIgnoreCase) ||
                                  s.Title.Contains(title, StringComparison.OrdinalIgnoreCase)))
            return;
        AddSection(doc, title, body);
    }

    public static OperatDocument CloneAsCustomTemplate(OperatDocument source, string newTitle)
    {
        var clone = Deserialize(Serialize(source));
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Title = string.IsNullOrWhiteSpace(newTitle) ? source.Title + " (szablon)" : newTitle.Trim();
        clone.Type = OperatType.Custom;
        clone.Status = OperatStatus.Szkic;
        clone.Version = 1;
        clone.CreatedAt = DateTimeOffset.Now;
        clone.UpdatedAt = DateTimeOffset.Now;
        clone.VersionHistory = new List<OperatVersionEntry>
        {
            new() { Version = 1, Note = "Zapisano jako własny szablon", Status = OperatStatus.Szkic }
        };
        return clone;
    }

    /// <summary>Składa pełny tekst operatu (do podglądu / eksportu).</summary>
    public static string ComposePlainText(OperatDocument doc)
    {
        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════════════════");
        sb.AppendLine($"  {doc.Title.ToUpperInvariant()}");
        sb.AppendLine("═══════════════════════════════════════════════════════");
        sb.AppendLine($"Typ:          {TypeLabel(doc.Type)}");
        sb.AppendLine($"Status:       {StatusLabel(doc.Status)}");
        sb.AppendLine($"Wersja:       {doc.Version}");
        sb.AppendLine($"Zakres PODGiK:{OperatZakresCatalog.Label(doc.Zakres)}");
        if (!string.IsNullOrWhiteSpace(doc.WorkNoticeNumber))
            sb.AppendLine($"Zgłoszenie:   {doc.WorkNoticeNumber}");
        sb.AppendLine($"Data pomiaru: {doc.SurveyDate}");
        sb.AppendLine($"Obiekt:       {doc.ObjectName}");
        sb.AppendLine($"Zleceniodawca:{doc.ClientName}");
        sb.AppendLine($"Wykonawca:    {doc.ContractorName}");
        sb.AppendLine($"CRS:          {doc.CrsName}");
        sb.AppendLine($"Wysokości:    {doc.HeightSystem}");
        sb.AppendLine($"Jednostka:    {doc.LinearUnit}");
        if (!string.IsNullOrWhiteSpace(doc.MapScale))
            sb.AppendLine($"Skala mapy:   {doc.MapScale}");
        if (!string.IsNullOrWhiteSpace(doc.MapFrameNote))
            sb.AppendLine($"Ramka:        {doc.MapFrameNote}");
        if (!string.IsNullOrWhiteSpace(doc.MapLegendNote))
            sb.AppendLine($"Legenda:      {doc.MapLegendNote}");
        sb.AppendLine();
        sb.AppendLine("—— SPIS TREŚCI ——");
        foreach (OperatSection s in doc.Sections.OrderBy(x => x.Order))
            sb.AppendLine($"  · {s.Title}");
        sb.AppendLine();

        foreach (OperatSection s in doc.Sections.OrderBy(x => x.Order))
        {
            sb.AppendLine("───────────────────────────────────────────────────────");
            sb.AppendLine(s.Title);
            sb.AppendLine("───────────────────────────────────────────────────────");
            sb.AppendLine(s.Body ?? "");
            if (s.TableRows.Count > 0)
            {
                sb.AppendLine();
                foreach (string row in s.TableRows)
                    sb.AppendLine("  " + row);
            }
            sb.AppendLine();
        }

        if (doc.Attachments.Count > 0)
        {
            sb.AppendLine("—— ZAŁĄCZNIKI ——");
            foreach (OperatAttachment a in doc.Attachments.OrderBy(x => x.Number))
                sb.AppendLine($"  Zał. {a.Number}. {a.FileName} — {a.Caption} ({a.Kind})");
            sb.AppendLine();
        }

        if (doc.VersionHistory.Count > 0)
        {
            sb.AppendLine("—— HISTORIA WERSJI ——");
            foreach (OperatVersionEntry v in doc.VersionHistory.OrderBy(x => x.Version))
                sb.AppendLine($"  v{v.Version} · {v.SavedAt:yyyy-MM-dd HH:mm} · {StatusLabel(v.Status)} · {v.Note}");
        }

        if (!string.IsNullOrWhiteSpace(doc.Notes))
        {
            sb.AppendLine();
            sb.AppendLine("Uwagi: " + doc.Notes);
        }

        return sb.ToString();
    }

    public static string TypeLabel(OperatType t) => t switch
    {
        OperatType.Osnowa => "Osnowa",
        OperatType.MapaSytuacyjna => "Mapa sytuacyjna",
        OperatType.Inwentaryzacja => "Inwentaryzacja",
        OperatType.Fotogrametria => "Fotogrametria / nalot",
        OperatType.Wywiad => "Mapa wywiadu",
        _ => "Własny"
    };

    public static string StatusLabel(OperatStatus s) => s switch
    {
        OperatStatus.DoPodpisu => "Do podpisu",
        OperatStatus.Archiwum => "Archiwum",
        _ => "Szkic"
    };

    private static string DefaultTitle(OperatType type) => type switch
    {
        OperatType.Osnowa => "Operat osnowy geodezyjnej",
        OperatType.MapaSytuacyjna => "Operat mapy sytuacyjnej",
        OperatType.Inwentaryzacja => "Operat inwentaryzacji",
        OperatType.Fotogrametria => "Operat fotogrametryczny",
        OperatType.Wywiad => "Mapa wywiadu",
        _ => "Operat techniczny"
    };

    private static void AddSection(OperatDocument doc, string title, string body)
    {
        doc.Sections.Add(new OperatSection
        {
            Title = title,
            Body = body,
            Order = doc.Sections.Count + 1
        });
    }
}
