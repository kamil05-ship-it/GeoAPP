using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Konfigurowalne listy słów kluczowych / fragmentów nazw warstw CAD (DROG, KRAW, CHOD, BUD, …)
/// + opcjonalny fuzzy. Plik: %LocalAppData%/GeoAPP/cad-gml-keywords.json (nadpisuje wbudowane).
/// </summary>
public static class CadGmlKeywordCatalog
{
    public sealed class KeywordRule
    {
        public string Note { get; set; } = "";
        public string? GmlCode { get; set; }
        public double Confidence { get; set; } = 0.8;
        public bool Import { get; set; } = true;
        public bool ImportHatchesAsSzafur { get; set; } = true;
        public string? SzafurHint { get; set; }
        /// <summary>Fragmenty / aliasy bez regex (Contains, case-insensitive po normalizacji).</summary>
        public List<string> Keywords { get; set; } = new();
        /// <summary>Dodatkowe wzorce regex (opcjonalne).</summary>
        public List<string> Regex { get; set; } = new();
        public int Priority { get; set; }
    }

    public sealed class CatalogFile
    {
        public string Version { get; set; } = "1";
        public List<KeywordRule> Rules { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static CatalogFile? _cached;
    private static DateTime _cachedUtc;

    public static string StorePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GeoAPP", "cad-gml-keywords.json");

    public static CatalogFile BuiltInDefaults() => new()
    {
        Version = "1",
        Rules =
        [
            Rule(100, "DEFPOINTS / system", null, 0.95, false, false, null,
                ["DEFPOINTS", "ASPK_", "GSTAR"], ["^0$"]),
            Rule(90, "Jezdnia / droga", "OT_Jezdnia", 0.92, true, true, "Pavement",
                ["DROG", "JEZDN", "ROAD", "STREET", "ULIC", "SKJZ", "SKDR", "NAWIERZCH", "ASFALT", "JEZD"]),
            Rule(88, "Krawężnik / curb", "OT_Komunikacja", 0.85, true, false, null,
                ["KRAW", "CURB", "BORDUR", "OBRZEZ", "OBRZEŻ", "KRAWĘZN", "KRAWEZN"]),
            Rule(87, "Chodnik", "OT_Chodnik", 0.9, true, true, "Pavement",
                ["CHOD", "SIDEWALK", "FOOTPATH", "WALKWAY", "PAVEMENT", "CHODN"]),
            Rule(86, "Budynek EGiB", "EGB_Budynek", 0.88, true, true, "Building",
                ["BUD", "BUILD", "HOUSE", "BUBD", "BUDYN", "KONTUR_BUD", "KONTURBUD"]),
            Rule(84, "Budynek BDOT", "OT_BudynekNiewykazanyWEGIB", 0.72, true, true, "Building",
                ["BDOT_BUD", "OT_BUD", "BLOK_BUD"]),
            Rule(85, "Działka", "EGB_DzialkaEwidencyjna", 0.9, true, false, null,
                ["DZIAL", "DZIAŁ", "PARCEL", "LOT", "EGIB_DZ", "DZIALK"]),
            Rule(80, "Ogrodzenie", "OT_Ogrodzenie", 0.85, true, false, null,
                ["OGR", "FENCE", "PLOT", "PŁOT", "OGRODZ"]),
            Rule(78, "Skarpa", "OT_Skarpa", 0.8, true, false, null,
                ["SKARP", "SLOP", "NASY"]),
            Rule(77, "Woda / ciek", "OT_Ciekwodny", 0.82, true, true, "Water",
                ["WODA", "WODY", "RZEK", "RIVER", "STREAM", "CIEK", "JEZIOR"]),
            Rule(76, "Rów", "OT_Row", 0.8, true, false, null,
                ["ROW", "RÓW", "DITCH"]),
            Rule(70, "Komunikacja", "OT_Komunikacja", 0.68, true, true, "Pavement",
                ["KOMUNIK", "TRAFFIC", "PARKING", "PLAC"]),
            Rule(75, "GESUT woda", "GES_PrzewodWodociagowy", 0.88, true, false, null,
                ["WODOCIAG", "WODOCIĄG", "GES_WOD", "WATER_PIPE", "WODA_PRZ"]),
            Rule(74, "GESUT kanal", "GES_PrzewodKanalizacyjny", 0.88, true, false, null,
                ["KANAL", "KANALIZ", "SEWER", "GES_KAN"]),
            Rule(73, "GESUT gaz", "GES_PrzewodGazowy", 0.88, true, false, null,
                ["GAZ", "GAS_PIPE", "GES_GAZ"]),
            Rule(72, "GESUT elektro", "GES_PrzewodElektroenergetyczny", 0.85, true, false, null,
                ["ELEK", "CABLE", "POWER", "ENERGET", "GES_EL"]),
            Rule(71, "GESUT telekom", "GES_PrzewodTelekomunikacyjny", 0.85, true, false, null,
                ["TELEKOM", "TEL", "FIBER", "SWIATLOW", "ŚWIATŁOW"]),
            Rule(69, "GESUT ciepło", "GES_PrzewodCieplowniczy", 0.85, true, false, null,
                ["CIEPL", "CIEPLOWN", "HEAT_PIPE", "GES_CIEP"]),
            Rule(68, "Studzienka", "GES_Studzienka", 0.8, true, false, null,
                ["STUDZ", "MANHOLE", "WLAZ", "WŁAZ"]),
            Rule(67, "Słup", "GES_Slup", 0.8, true, false, null,
                ["SLUP", "SŁUP", "POLE", "PILLAR"]),
            Rule(66, "Punkt wys.", "OT_PunktOOkreslonejWysokosci", 0.75, true, false, null,
                ["PUNKT_WYS", "HEIGHT_PT", "RZEDNA", "RZĘDNA"]),
            Rule(65, "Szafury / hatch", null, 0.72, true, true, "Diagonal45",
                ["SZAFURAMI", "SZRAFURAMI", "SZRAFUR", "SZAFUR", "SZRAF",
                    "HATCH", "KRESKOW", "WYPELN", "WYPEŁN", "HATCHING"]),
            Rule(60, "Tekst / opis", null, 0.6, true, false, null,
                ["TEKST", "TEXT", "OPIS", "LABEL", "ETYKIET"])
        ]
    };

    public static CatalogFile Load()
    {
        try
        {
            if (File.Exists(StorePath))
            {
                var info = new FileInfo(StorePath);
                if (_cached is not null && info.LastWriteTimeUtc == _cachedUtc)
                    return _cached;
                string json = File.ReadAllText(StorePath);
                var file = JsonSerializer.Deserialize<CatalogFile>(json, JsonOpts);
                if (file?.Rules is { Count: > 0 })
                {
                    _cached = file;
                    _cachedUtc = info.LastWriteTimeUtc;
                    return file;
                }
            }
        }
        catch
        {
            // fall through to built-in
        }

        return BuiltInDefaults();
    }

    public static void Save(CatalogFile catalog)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, JsonSerializer.Serialize(catalog, JsonOpts));
        _cached = catalog;
        _cachedUtc = DateTime.UtcNow;
    }

    /// <summary>Zapisuje wbudowany katalog, jeśli brak pliku użytkownika.</summary>
    public static string EnsureUserEditableCopy()
    {
        if (!File.Exists(StorePath))
            Save(BuiltInDefaults());
        return StorePath;
    }

    public static CadGmlLayerMapping Propose(string sourceLayer)
    {
        string name = sourceLayer?.Trim() ?? "";
        string norm = Normalize(name);
        CatalogFile catalog = Load();
        KeywordRule? best = null;
        string matchKind = "";
        string matchedToken = "";
        double bestFuzzy = 0;

        foreach (KeywordRule rule in catalog.Rules.OrderByDescending(r => r.Priority))
        {
            foreach (string kw in rule.Keywords)
            {
                string k = Normalize(kw);
                if (k.Length == 0) continue;
                if (norm.Contains(k, StringComparison.Ordinal))
                {
                    best = rule;
                    matchKind = "keyword";
                    matchedToken = kw;
                    goto Found;
                }
            }

            foreach (string rx in rule.Regex)
            {
                try
                {
                    if (Regex.IsMatch(norm, rx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    {
                        best = rule;
                        matchKind = "regex";
                        matchedToken = rx;
                        goto Found;
                    }
                }
                catch
                {
                    // ignore bad regex in user file
                }
            }
        }

        // Fuzzy: porównaj tokeny warstwy z keywordami (Levenshtein ≤1 dla krótkich, ≤2 dla ≥5)
        var tokens = Tokenize(norm);
        foreach (KeywordRule rule in catalog.Rules.OrderByDescending(r => r.Priority))
        {
            foreach (string kw in rule.Keywords)
            {
                string k = Normalize(kw);
                if (k.Length < 3) continue;
                foreach (string tok in tokens)
                {
                    if (tok.Length < 3) continue;
                    int dist = Levenshtein(tok, k);
                    int maxLen = Math.Max(tok.Length, k.Length);
                    double sim = 1.0 - dist / (double)maxLen;
                    int allowed = k.Length >= 5 ? 2 : 1;
                    if (dist <= allowed && sim > bestFuzzy && sim >= 0.72)
                    {
                        bestFuzzy = sim;
                        best = rule;
                        matchKind = "fuzzy";
                        matchedToken = $"{tok}~{kw}";
                    }
                }
            }
        }

    Found:
        if (best is null)
        {
            return new CadGmlLayerMapping
            {
                SourceLayer = name,
                Import = true,
                GmlObjectCode = "",
                HeuristicNote = "auto: brak dopasowania",
                Confidence = 0.2,
                ImportHatchesAsSzafur = true
            };
        }

        double conf = best.Confidence;
        if (matchKind == "fuzzy")
            conf = Math.Min(conf, 0.55 + bestFuzzy * 0.3);

        return new CadGmlLayerMapping
        {
            SourceLayer = name,
            Import = best.Import,
            GmlObjectCode = best.GmlCode ?? "",
            HeuristicNote = $"auto:{matchKind}:{matchedToken} → {best.Note}",
            Confidence = conf,
            ImportHatchesAsSzafur = best.ImportHatchesAsSzafur,
            SzafurPatternHint = best.SzafurHint ?? ""
        };
    }

    public static List<CadGmlLayerMapping> ProposeAll(IEnumerable<string> sourceLayers) =>
        sourceLayers
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .Select(Propose)
            .ToList();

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

    private static KeywordRule Rule(
        int priority, string note, string? gml, double conf, bool import, bool hatch, string? szafur,
        string[] keywords, string[]? regex = null) => new()
    {
        Priority = priority,
        Note = note,
        GmlCode = gml,
        Confidence = conf,
        Import = import,
        ImportHatchesAsSzafur = hatch,
        SzafurHint = szafur,
        Keywords = keywords.ToList(),
        Regex = (regex ?? []).ToList()
    };

    internal static string Normalize(string s)
    {
        s = s.Trim().ToUpperInvariant();
        s = s.Replace('Ł', 'L').Replace('Ą', 'A').Replace('Ę', 'E')
            .Replace('Ó', 'O').Replace('Ś', 'S').Replace('Ć', 'C')
            .Replace('Ń', 'N').Replace('Ż', 'Z').Replace('Ź', 'Z');
        // branżowe separatory → spacje do tokenizacji, ale Contains działa na całości
        return s;
    }

    private static List<string> Tokenize(string norm) =>
        Regex.Split(norm, @"[^A-Z0-9]+")
            .Where(t => t.Length >= 3)
            .Distinct()
            .ToList();

    private static int Levenshtein(string a, string b)
    {
        int n = a.Length, m = b.Length;
        var d = new int[n + 1, m + 1];
        for (int i = 0; i <= n; i++) d[i, 0] = i;
        for (int j = 0; j <= m; j++) d[0, j] = j;
        for (int i = 1; i <= n; i++)
        for (int j = 1; j <= m; j++)
        {
            int cost = a[i - 1] == b[j - 1] ? 0 : 1;
            d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
        }

        return d[n, m];
    }
}
