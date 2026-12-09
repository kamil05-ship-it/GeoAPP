using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Heurystyki nazwy warstwy CAD → kod GML (BDOT/GESUT/EGiB) + szafury.
/// Pierwsza wersja: regex PL/EN; użytkownik poprawia w UI review.
/// </summary>
public static class CadGmlLayerHeuristics
{
    private sealed record Rule(
        string Note,
        string? GmlCode,
        double Confidence,
        bool Import,
        bool ImportHatchesAsSzafur,
        string? SzafurHint,
        params string[] Patterns);

    private static readonly Rule[] Rules =
    [
        new("DEFPOINTS / system", null, 0.95, false, false, null,
            @"^defpoints$", @"^0$", @"^aspk_", @"^gstar"),
        new("Jezdnia / droga", "OT_Jezdnia", 0.9, true, true, "Pavement",
            @"jezdn", @"\bdrog", @"\broad\b", @"\bstreet\b", @"\bulic", @"skjz", @"skdr", @"nawierzchn"),
        new("Krawężnik / curb", "OT_Komunikacja", 0.75, true, false, null,
            @"kraw[eę][zż]nik", @"\bcurb\b", @"bordur", @"obrze[zż]"),
        new("Chodnik", "OT_Chodnik", 0.88, true, true, "Pavement",
            @"chodnik", @"sidewalk", @"footpath", @"walkway", @"pavement"),
        new("Budynek EGiB", "EGB_Budynek", 0.85, true, true, "Building",
            @"budyn", @"\bbuild", @"\bhouse\b", @"kontur.?bud", @"bubd"),
        new("Budynek BDOT", "OT_BudynekNiewykazanyWEGIB", 0.7, true, true, "Building",
            @"bdot.?bud", @"ot_bud"),
        new("Działka", "EGB_DzialkaEwidencyjna", 0.9, true, false, null,
            @"dzia[lł]k", @"\bparcel\b", @"\blot\b", @"egib.?dz"),
        new("Ogrodzenie", "OT_Ogrodzenie", 0.85, true, false, null,
            @"ogrodzen", @"\bfence\b", @"\bwall\b", @"p[lł]ot"),
        new("Skarpa", "OT_Skarpa", 0.8, true, false, null,
            @"skarp", @"\bslop", @"nasyp"),
        new("Woda / ciek", "OT_Ciekwodny", 0.82, true, true, "Water",
            @"\bwod[ay]\b", @"rzek", @"\briver\b", @"\bstream\b", @"ciek", @"jezior"),
        new("Rów", "OT_Row", 0.8, true, false, null,
            @"\br[oó]w\b", @"\bditch\b", @"\brow\b"),
        new("Komunikacja (obrys)", "OT_Komunikacja", 0.65, true, true, "Pavement",
            @"komunik", @"\btraffic\b", @"\bparking\b", @"plac"),
        new("GESUT woda", "GES_PrzewodWodociagowy", 0.88, true, false, null,
            @"wodoci[aą]g", @"\bwater.?pipe", @"ges.?wod", @"woda.?prz"),
        new("GESUT kanal", "GES_PrzewodKanalizacyjny", 0.88, true, false, null,
            @"kanaliz", @"\bsewer\b", @"ges.?kan"),
        new("GESUT gaz", "GES_PrzewodGazowy", 0.88, true, false, null,
            @"\bgaz\b", @"\bgas.?pipe", @"ges.?gaz"),
        new("GESUT elektro", "GES_PrzewodElektroenergetyczny", 0.85, true, false, null,
            @"elektro", @"\bcable\b", @"\bpower\b", @"energet", @"ges.?el"),
        new("GESUT telekom", "GES_PrzewodTelekomunikacyjny", 0.85, true, false, null,
            @"telekom", @"\btel\b", @"\bfiber\b", @"\bświatłow"),
        new("GESUT ciepło", "GES_PrzewodCieplowniczy", 0.85, true, false, null,
            @"ciep[lł]own", @"\bheat.?pipe", @"ges.?ciep"),
        new("Studzienka", "GES_Studzienka", 0.8, true, false, null,
            @"studzien", @"\bmanhole\b", @"\bwłaz"),
        new("Słup", "GES_Slup", 0.8, true, false, null,
            @"\bs[lł]up", @"\bpole\b", @"\bpillar\b"),
        new("Punkt wys.", "OT_PunktOOkreslonejWysokosci", 0.75, true, false, null,
            @"punkt.?wys", @"\bheight.?pt", @"rz[eę]dna"),
        new("Szafury / hatch", null, 0.7, true, true, "Diagonal45",
            @"szafur", @"\bhatch\b", @"kreskow", @"wype[lł]n", @"hatching"),
        new("Tekst / opis", null, 0.6, true, false, null,
            @"tekst", @"\btext\b", @"opis", @"\blabel\b", @"etykiet")
    ];

    public static CadGmlLayerMapping Propose(string sourceLayer)
    {
        string name = sourceLayer?.Trim() ?? "";
        string norm = Normalize(name);
        foreach (Rule rule in Rules)
        {
            foreach (string pat in rule.Patterns)
            {
                if (!Regex.IsMatch(norm, pat, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    continue;

                return new CadGmlLayerMapping
                {
                    SourceLayer = name,
                    Import = rule.Import,
                    GmlObjectCode = rule.GmlCode ?? "",
                    HeuristicNote = $"auto: {rule.Note}",
                    Confidence = rule.Confidence,
                    ImportHatchesAsSzafur = rule.ImportHatchesAsSzafur,
                    SzafurPatternHint = rule.SzafurHint ?? ""
                };
            }
        }

        return new CadGmlLayerMapping
        {
            SourceLayer = name,
            Import = true,
            GmlObjectCode = "",
            HeuristicNote = "auto: brak dopasowania",
            Confidence = 0.2,
            ImportHatchesAsSzafur = true,
            SzafurPatternHint = ""
        };
    }

    public static List<CadGmlLayerMapping> ProposeAll(IEnumerable<string> sourceLayers) =>
        sourceLayers
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .Select(Propose)
            .ToList();

    /// <summary>Nałóż zapisany preset (po SourceLayer); reszta z heurystyki.</summary>
    public static List<CadGmlLayerMapping> ProposeWithPreset(
        IEnumerable<string> sourceLayers,
        CadGmlMappingPreset? preset)
    {
        var proposed = ProposeAll(sourceLayers);
        if (preset?.Rows is not { Count: > 0 })
            return proposed;

        var byName = preset.Rows
            .Where(r => !string.IsNullOrWhiteSpace(r.SourceLayer))
            .GroupBy(r => r.SourceLayer, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (CadGmlLayerMapping row in proposed)
        {
            if (!byName.TryGetValue(row.SourceLayer, out CadGmlLayerMapping? saved))
                continue;
            row.Import = saved.Import;
            row.GmlObjectCode = saved.GmlObjectCode ?? "";
            row.ImportHatchesAsSzafur = saved.ImportHatchesAsSzafur;
            if (!string.IsNullOrWhiteSpace(saved.SzafurPatternHint))
                row.SzafurPatternHint = saved.SzafurPatternHint;
            row.HeuristicNote = $"preset: {preset.Name}";
            row.Confidence = Math.Max(row.Confidence, 0.92);
        }

        return proposed;
    }

    private static string Normalize(string s)
    {
        s = s.Trim().ToLowerInvariant();
        s = s.Replace('ł', 'l').Replace('ą', 'a').Replace('ę', 'e')
            .Replace('ó', 'o').Replace('ś', 's').Replace('ć', 'c')
            .Replace('ń', 'n').Replace('ż', 'z').Replace('ź', 'z');
        return s;
    }
}
