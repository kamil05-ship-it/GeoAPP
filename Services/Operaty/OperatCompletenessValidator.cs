using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Operaty;

/// <summary>Walidacja kompletności paczki PODGiK przed statusem „Do podpisu”.</summary>
public static class OperatCompletenessValidator
{
    public static OperatCompletenessReport Validate(OperatDocument doc)
    {
        if (doc.Zakres == PodgikZakres.None)
        {
            return new OperatCompletenessReport
            {
                Zakres = PodgikZakres.None,
                IsComplete = true,
                Summary = "Brak profilu zakresu PODGiK — walidacja pominięta."
            };
        }

        OperatZakresProfile? profile = OperatZakresCatalog.Find(doc.Zakres);
        if (profile is null)
        {
            return new OperatCompletenessReport
            {
                Zakres = doc.Zakres,
                IsComplete = false,
                Summary = "Nieznany profil zakresu.",
                MissingMandatory = ["PROFIL"]
            };
        }

        var report = new OperatCompletenessReport { Zakres = doc.Zakres };
        var presentCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (OperatRequiredItem item in profile.RequiredItems.OrderBy(i => i.Order))
        {
            bool ok = IsSatisfied(doc, item);
            if (ok)
            {
                report.Present.Add($"{item.Code}: {item.Title}");
                presentCodes.Add(item.Code);
            }
            else if (item.Mandatory)
            {
                report.MissingMandatory.Add($"{item.Code}: {item.Title}");
            }
            else
            {
                report.MissingOptional.Add($"{item.Code}: {item.Title}");
            }
        }

        doc.PackageItemCodes = presentCodes.OrderBy(c => c).ToList();
        report.IsComplete = report.MissingMandatory.Count == 0;
        report.Summary = report.IsComplete
            ? $"Kompletne ({OperatZakresCatalog.Label(doc.Zakres)}): {report.Present.Count}/{profile.RequiredItems.Count} elementów."
            : $"Braki obowiązkowe ({report.MissingMandatory.Count}): {string.Join("; ", report.MissingMandatory)}";
        return report;
    }

    /// <summary>Blokuje przejście do „Do podpisu” gdy profil PODGiK jest niekompletny.</summary>
    public static bool CanSetDoPodpisu(OperatDocument doc, out OperatCompletenessReport report)
    {
        report = Validate(doc);
        if (doc.Zakres == PodgikZakres.None)
            return true;
        return report.IsComplete;
    }

    private static bool IsSatisfied(OperatDocument doc, OperatRequiredItem item)
    {
        bool sectionOk = HasSection(doc, item.Code);
        bool attachmentOk = HasAttachment(doc, item.Code);
        bool packageFlag = doc.PackageItemCodes.Any(c =>
            string.Equals(c, item.Code, StringComparison.OrdinalIgnoreCase));

        return item.Kind.ToLowerInvariant() switch
        {
            "section" => sectionOk || packageFlag,
            "attachment" => attachmentOk || packageFlag,
            "either" => sectionOk || attachmentOk || packageFlag,
            _ => sectionOk || attachmentOk || packageFlag
        };
    }

    private static bool HasSection(OperatDocument doc, string code)
    {
        foreach (OperatSection s in doc.Sections)
        {
            if (SectionMatches(s, code) && !IsPlaceholder(s.Body) &&
                (s.TableRows.Count > 0 || (s.Body?.Length ?? 0) > 40))
                return true;
        }
        return false;
    }

    private static bool HasAttachment(OperatDocument doc, string code)
    {
        foreach (OperatAttachment a in doc.Attachments)
        {
            if (AttachmentMatches(a, code))
                return true;
        }
        return false;
    }

    private static bool SectionMatches(OperatSection s, string code)
    {
        string t = (s.Title ?? "").ToLowerInvariant();
        string b = (s.Body ?? "").ToLowerInvariant();
        return code.ToUpperInvariant() switch
        {
            "META" => t.Contains("przedmiot") || t.Contains("karta") || t.Contains("wstęp") || t.Contains("tytuł"),
            "CRS" => t.Contains("układ") || t.Contains("crs") || t.Contains("skala"),
            "G7" => t.Contains("g-7") || t.Contains("protokół pomiar") || t.Contains("protokol pomiar"),
            "WYKAZ" => t.Contains("wykaz") || t.Contains("punkt"),
            "SZKIC" => t.Contains("szkic"),
            "SPIS" => t.Contains("spis"),
            "PODPIS" => t.Contains("podpis") || t.Contains("wniosk"),
            "KOMPOZYCJA" => t.Contains("kompozyc") || t.Contains("skala i kompozycja") || t.Contains("ramka"),
            "WYWIAD" => t.Contains("wywiad"),
            "DZIALKI" => t.Contains("dział") || t.Contains("dzial") || t.Contains("poligon"),
            "ZAKRES" => t.Contains("zakres pomiar"),
            "WYNIKI" => t.Contains("wynik") || t.Contains("tabel"),
            "POROWNANIE" => t.Contains("porówn") || t.Contains("porown") || t.Contains("projektem"),
            "MAPA" => t.Contains("mapa") || t.Contains("inwentaryzac"),
            _ => t.Contains(code, StringComparison.OrdinalIgnoreCase) ||
                 b.Contains("[code:" + code.ToLowerInvariant() + "]")
        };
    }

    private static bool AttachmentMatches(OperatAttachment a, string code)
    {
        string name = ((a.FileName ?? "") + " " + (a.Caption ?? "") + " " + (a.Kind ?? "")).ToLowerInvariant();
        string c = code.ToLowerInvariant();
        if (name.Contains(c)) return true;
        return code.ToUpperInvariant() switch
        {
            "SZKIC" => name.Contains("szkic") || name.Contains("sketch"),
            "WYWIAD" => name.Contains("wywiad") || name.Contains("interview"),
            "WYKAZ" => name.Contains("wykaz") || name.Contains("punkt") || name.EndsWith(".csv"),
            "MAPA" or "MAPA_PDF" => name.Contains("mapa") || name.EndsWith(".pdf") || name.EndsWith(".svg"),
            "GML" => name.Contains(".gml") || name.Contains(".dxf") || name.Contains("wymian"),
            "FOTO" => name.Contains("foto") || name.Contains(".jpg") || name.Contains(".png"),
            "DZIENNIK" => name.Contains("dziennik"),
            "G7" => name.Contains("g-7") || name.Contains("g7") || name.Contains("protokol"),
            _ => false
        };
    }

    private static bool IsPlaceholder(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return true;
        string t = body.Trim();
        return t.StartsWith("(Wstaw", StringComparison.OrdinalIgnoreCase) ||
               t.StartsWith("(Brak", StringComparison.OrdinalIgnoreCase) ||
               t == "…" || t == "...";
    }
}
