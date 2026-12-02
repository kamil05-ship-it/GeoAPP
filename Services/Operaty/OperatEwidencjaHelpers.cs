using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Helpery fill-in ewidencji PL: obręby, numery ewidencyjne, powiaty/gminy/jednostki,
/// placeholdery działki / KW / miejscowości.
/// </summary>
public static class OperatEwidencjaHelpers
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Buduje / uzupełnia identyfikatory z luźnych pól + placeholdery.</summary>
    public static OperatEwidencjaIds Normalize(OperatEwidencjaIds raw)
    {
        var ids = new OperatEwidencjaIds
        {
            Wojewodztwo = Clean(raw.Wojewodztwo),
            Powiat = Clean(raw.Powiat),
            Gmina = Clean(raw.Gmina),
            JednostkaEwidencyjna = Clean(raw.JednostkaEwidencyjna),
            ObrebId = Clean(raw.ObrebId),
            ObrebName = Clean(raw.ObrebName),
            NumerDzialki = Clean(raw.NumerDzialki),
            KwNumber = NormalizeKw(raw.KwNumber),
            Miejscowosc = Clean(raw.Miejscowosc),
            Ulica = Clean(raw.Ulica)
        };

        if (string.IsNullOrWhiteSpace(ids.JednostkaEwidencyjna) &&
            !string.IsNullOrWhiteSpace(ids.Gmina))
            ids.JednostkaEwidencyjna = ids.Gmina;

        if (string.IsNullOrWhiteSpace(ids.ObrebId) && !string.IsNullOrWhiteSpace(ids.ObrebName))
            ids.ObrebId = SuggestObrebCode(ids.JednostkaEwidencyjna, ids.ObrebName);

        ids.IdentyfikatorDzialki = BuildDzialkaId(ids);
        ids.AdresPlaceholder = BuildAddressPlaceholder(ids);
        return ids;
    }

    public static string BuildDzialkaId(OperatEwidencjaIds ids)
    {
        string je = string.IsNullOrWhiteSpace(ids.JednostkaEwidencyjna) ? "XXXX" : ids.JednostkaEwidencyjna;
        string ob = string.IsNullOrWhiteSpace(ids.ObrebId) ? "XXXX.X" : ids.ObrebId;
        string nr = string.IsNullOrWhiteSpace(ids.NumerDzialki) ? "[nr-działki]" : ids.NumerDzialki;
        // Format zbliżony do id EGiB: TERYT.obre.b.nr — placeholdery w nawiasach gdy brak
        if (je.Contains('X') || ob.Contains('X') || nr.StartsWith('['))
            return $"{je}.{ob}.{nr}";
        return $"{je}.{ob}.{nr}";
    }

    public static string SuggestObrebCode(string jednostka, string obrebName)
    {
        string je = string.IsNullOrWhiteSpace(jednostka) ? "000000_0" : jednostka.Replace(' ', '_');
        // Prosty kod obrębu: JE.1 / JE.2 … na podstawie hasha nazwy (deterministyczny placeholder)
        int n = Math.Abs(obrebName.GetHashCode(StringComparison.OrdinalIgnoreCase)) % 90 + 1;
        return $"{je}.{n}";
    }

    public static string NormalizeKw(string? kw)
    {
        if (string.IsNullOrWhiteSpace(kw)) return "[KW/…/…/…]";
        string s = kw.Trim().ToUpperInvariant();
        s = Regex.Replace(s, @"\s+", "");
        if (s.StartsWith('[') || s.Contains("KW", StringComparison.Ordinal))
            return s;
        return "KW/" + s;
    }

    public static string BuildAddressPlaceholder(OperatEwidencjaIds ids)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(ids.Ulica)) parts.Add(ids.Ulica);
        if (!string.IsNullOrWhiteSpace(ids.Miejscowosc)) parts.Add(ids.Miejscowosc);
        else parts.Add("[miejscowość]");
        if (!string.IsNullOrWhiteSpace(ids.Gmina)) parts.Add("gm. " + ids.Gmina);
        if (!string.IsNullOrWhiteSpace(ids.Powiat)) parts.Add("pow. " + ids.Powiat);
        if (!string.IsNullOrWhiteSpace(ids.Wojewodztwo)) parts.Add("woj. " + ids.Wojewodztwo);
        return string.Join(", ", parts);
    }

    public static string FormatFillInBlock(OperatEwidencjaIds raw)
    {
        var ids = Normalize(raw);
        var sb = new StringBuilder();
        sb.AppendLine("IDENTYFIKATORY EWIDENCYJNE (fill-in)");
        sb.AppendLine($"Województwo: {OrPh(ids.Wojewodztwo, "[województwo]")}");
        sb.AppendLine($"Powiat: {OrPh(ids.Powiat, "[powiat]")}");
        sb.AppendLine($"Gmina: {OrPh(ids.Gmina, "[gmina]")}");
        sb.AppendLine($"Jednostka ewidencyjna: {OrPh(ids.JednostkaEwidencyjna, "[jednostka ewid.]")}");
        sb.AppendLine($"Obręb (id): {OrPh(ids.ObrebId, "[obręb id]")}");
        sb.AppendLine($"Obręb (nazwa): {OrPh(ids.ObrebName, "[obręb nazwa]")}");
        sb.AppendLine($"Nr działki: {OrPh(ids.NumerDzialki, "[nr działki]")}");
        sb.AppendLine($"Identyfikator działki: {ids.IdentyfikatorDzialki}");
        sb.AppendLine($"KW: {ids.KwNumber}");
        sb.AppendLine($"Miejscowość: {OrPh(ids.Miejscowosc, "[miejscowość]")}");
        sb.AppendLine($"Adres: {ids.AdresPlaceholder}");
        return sb.ToString();
    }

    /// <summary>Demo / smoke: komplet przykładowych pól PL.</summary>
    public static OperatEwidencjaIds CreateDemoIds() => Normalize(new OperatEwidencjaIds
    {
        Wojewodztwo = "mazowieckie",
        Powiat = "piaseczyński",
        Gmina = "Lesznowola",
        JednostkaEwidencyjna = "141804_2",
        ObrebName = "Łazy",
        NumerDzialki = "123/4",
        KwNumber = "WA1P/00012345/6",
        Miejscowosc = "Łazy",
        Ulica = "ul. Polna"
    });

    /// <summary>Wstawia sekcję ewidencji do operatu.</summary>
    public static void InsertIntoOperat(OperatDocument doc, OperatEwidencjaIds ids)
    {
        string body = FormatFillInBlock(ids);
        var existing = doc.Sections.FirstOrDefault(s =>
            s.Title.Contains("ewidenc", StringComparison.OrdinalIgnoreCase) ||
            s.Title.Contains("Obręb", StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            doc.Sections.Insert(Math.Min(1, doc.Sections.Count), new OperatSection
            {
                Title = "Dane ewidencyjne (obręb / działka / KW)",
                Body = body,
                Order = 1
            });
            Renumber(doc);
        }
        else
        {
            existing.Body = body;
        }
        doc.UpdatedAt = DateTimeOffset.Now;
    }

    public static void Renumber(OperatDocument doc)
    {
        for (int i = 0; i < doc.Sections.Count; i++)
            doc.Sections[i].Order = i + 1;
    }

    private static string Clean(string? s) => (s ?? "").Trim();
    private static string OrPh(string v, string ph) => string.IsNullOrWhiteSpace(v) ? ph : v;
}
