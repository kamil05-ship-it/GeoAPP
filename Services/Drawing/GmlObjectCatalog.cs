using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Katalog kodów obiektów z rozporządzeń BDOT500 / GESUT / EGiB (v1 — podzbiór praktyczny).
/// Nazwy elementów GML i przestrzeni nazw zgodne ze schematami aplikacyjnymi GUGiK.
/// </summary>
public static class GmlObjectCatalog
{
    public const string NsBdot500 = "urn:gugik:specyfikacje:gmlas:bazaDanychObiektowTopograficznych500:1.0";
    public const string NsGesut = "urn:gugik:specyfikacje:gmlas:geodezyjnaEwidencjaSieciUzbrojeniaTerenu:1.0";
    public const string NsEgib = "urn:gugik:specyfikacje:gmlas:ewidencjaGruntowIBudynkow:1.0";
    public const string NsGml = "http://www.opengis.net/gml/3.2";

    private static readonly Lazy<IReadOnlyList<GmlObjectDefinition>> AllLazy = new(Build);

    public static IReadOnlyList<GmlObjectDefinition> All => AllLazy.Value;

    public static IEnumerable<GmlObjectDefinition> ForDatabase(GmlDatabaseKind kind) =>
        All.Where(o => o.Database == kind);

    public static GmlObjectDefinition? Find(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        return All.FirstOrDefault(o =>
            o.Code.Equals(code, StringComparison.OrdinalIgnoreCase) ||
            o.GmlElementName.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    public static GmlDatabaseKind DetectDatabaseFromFeature(string elementName, string? namespaceUri)
    {
        if (!string.IsNullOrWhiteSpace(namespaceUri))
        {
            if (namespaceUri.Contains("bazaDanychObiektowTopograficznych", StringComparison.OrdinalIgnoreCase) ||
                namespaceUri.Contains("BDOT", StringComparison.OrdinalIgnoreCase))
                return GmlDatabaseKind.Bdot;
            if (namespaceUri.Contains("geodezyjnaEwidencjaSieciUzbrojeniaTerenu", StringComparison.OrdinalIgnoreCase) ||
                namespaceUri.Contains("GESUT", StringComparison.OrdinalIgnoreCase))
                return GmlDatabaseKind.Gesut;
            if (namespaceUri.Contains("ewidencjaGruntowIBudynkow", StringComparison.OrdinalIgnoreCase) ||
                namespaceUri.Contains("EGiB", StringComparison.OrdinalIgnoreCase) ||
                namespaceUri.Contains("egib", StringComparison.OrdinalIgnoreCase))
                return GmlDatabaseKind.Egib;
        }

        string n = elementName ?? "";
        if (n.StartsWith("GES_", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("SU_", StringComparison.OrdinalIgnoreCase))
            return GmlDatabaseKind.Gesut;
        if (n.StartsWith("EGB_", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("Dzialka", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("Budynek", StringComparison.OrdinalIgnoreCase) && n.StartsWith("EGB", StringComparison.OrdinalIgnoreCase))
        {
            if (n.Contains("Dzialka", StringComparison.OrdinalIgnoreCase))
                return GmlDatabaseKind.Dzialki;
            return GmlDatabaseKind.Egib;
        }

        if (n.StartsWith("OT_", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("BDZ_", StringComparison.OrdinalIgnoreCase))
            return GmlDatabaseKind.Bdot;

        if (n.Contains("Dzialka", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("Parcel", StringComparison.OrdinalIgnoreCase))
            return GmlDatabaseKind.Dzialki;

        return GmlDatabaseKind.Custom;
    }

    public static string LayerNameFor(GmlDatabaseKind kind) => kind switch
    {
        GmlDatabaseKind.Bdot => "BDOT",
        GmlDatabaseKind.Gesut => "GESUT",
        GmlDatabaseKind.Egib => "EGiB",
        GmlDatabaseKind.Dzialki => "Działki",
        GmlDatabaseKind.Custom => "Szkic",
        _ => "Warstwa"
    };

    public const string CatBdotBudynki = "BDOT — budynki";
    public const string CatBdotKomunikacja = "BDOT — komunikacja";
    public const string CatBdotHydro = "BDOT — hydro / rzeźba";
    public const string CatBdotPunkty = "BDOT — punkty";
    public const string CatBdot10k = "BDOT10k";
    public const string CatGesutPrzewody = "GESUT — przewody";
    public const string CatGesutUrzadzenia = "GESUT — urządzenia";
    public const string CatEgib = "EGiB";
    public const string CatDzialki = "Działki";

    public static IReadOnlyList<GmlObjectCategory> Categories { get; } =
    [
        new() { Id = CatBdotBudynki, DisplayName = CatBdotBudynki, Database = GmlDatabaseKind.Bdot },
        new() { Id = CatBdotKomunikacja, DisplayName = CatBdotKomunikacja, Database = GmlDatabaseKind.Bdot },
        new() { Id = CatBdotHydro, DisplayName = CatBdotHydro, Database = GmlDatabaseKind.Bdot },
        new() { Id = CatBdotPunkty, DisplayName = CatBdotPunkty, Database = GmlDatabaseKind.Bdot },
        new() { Id = CatBdot10k, DisplayName = CatBdot10k, Database = GmlDatabaseKind.Bdot },
        new() { Id = CatGesutPrzewody, DisplayName = CatGesutPrzewody, Database = GmlDatabaseKind.Gesut },
        new() { Id = CatGesutUrzadzenia, DisplayName = CatGesutUrzadzenia, Database = GmlDatabaseKind.Gesut },
        new() { Id = CatEgib, DisplayName = CatEgib, Database = GmlDatabaseKind.Egib },
        new() { Id = CatDzialki, DisplayName = CatDzialki, Database = GmlDatabaseKind.Dzialki },
        new() { Id = "szkic", DisplayName = "Szkic (bez obiektu)", Database = GmlDatabaseKind.Custom, IsSketch = true }
    ];

    public static IEnumerable<GmlObjectDefinition> ForCategory(string categoryId) =>
        All.Where(o => o.Category.Equals(categoryId, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<GmlObjectDefinition> Build()
    {
        var list = new List<GmlObjectDefinition>();

        // —— BDOT500 / mapa zasadnicza (kody klas OT_/BDZ_) ——
        Add(list, "OT_BudynekNiewykazanyWEGIB", "Budynek niewykazany w EGiB", GmlDatabaseKind.Bdot,
            CatBdotBudynki, DrawingGeometryKind.Area, "OT_BudynekNiewykazanyWEGIB", "bdz", NsBdot500,
            ("rodzajKST", "mieszkalny"), ("status", "istniejacy"));
        Add(list, "OT_BlokBudynku", "Blok budynku", GmlDatabaseKind.Bdot,
            CatBdotBudynki, DrawingGeometryKind.Area, "OT_BlokBudynku", "bdz", NsBdot500,
            ("rodzajBloku", "budynek"), ("status", "istniejacy"));
        Add(list, "OT_ObiektTrwaleZwiazanyZBudynkami", "Obiekt trwale związany z budynkami", GmlDatabaseKind.Bdot,
            CatBdotBudynki, DrawingGeometryKind.Mixed, "OT_ObiektTrwaleZwiazanyZBudynkami", "bdz", NsBdot500,
            ("rodzajObiektu", "taras"));
        Add(list, "OT_Budowla", "Budowla", GmlDatabaseKind.Bdot,
            CatBdotBudynki, DrawingGeometryKind.Area, "OT_Budowla", "bdz", NsBdot500,
            ("rodzajBudowli", "inna"));
        Add(list, "OT_Komunikacja", "Komunikacja (obrys)", GmlDatabaseKind.Bdot,
            CatBdotKomunikacja, DrawingGeometryKind.Area, "OT_Komunikacja", "bdz", NsBdot500);
        Add(list, "OT_Jezdnia", "Jezdnia", GmlDatabaseKind.Bdot,
            CatBdotKomunikacja, DrawingGeometryKind.Area, "OT_Jezdnia", "bdz", NsBdot500);
        Add(list, "OT_Chodnik", "Chodnik", GmlDatabaseKind.Bdot,
            CatBdotKomunikacja, DrawingGeometryKind.Area, "OT_Chodnik", "bdz", NsBdot500);
        Add(list, "OT_Ogrodzenie", "Ogrodzenie", GmlDatabaseKind.Bdot,
            CatBdotKomunikacja, DrawingGeometryKind.Line, "OT_Ogrodzenie", "bdz", NsBdot500,
            ("rodzajOgrodzenia", "trwale"));
        Add(list, "OT_Skarpa", "Skarpa", GmlDatabaseKind.Bdot,
            CatBdotHydro, DrawingGeometryKind.Line, "OT_Skarpa", "bdz", NsBdot500);
        Add(list, "OT_Ciekwodny", "Ciek wodny", GmlDatabaseKind.Bdot,
            CatBdotHydro, DrawingGeometryKind.Line, "OT_Ciekwodny", "bdz", NsBdot500);
        Add(list, "OT_Row", "Rów", GmlDatabaseKind.Bdot,
            CatBdotHydro, DrawingGeometryKind.Line, "OT_Row", "bdz", NsBdot500);
        Add(list, "OT_PunktOOkreslonejWysokosci", "Punkt o określonej wysokości", GmlDatabaseKind.Bdot,
            CatBdotPunkty, DrawingGeometryKind.Point, "OT_PunktOOkreslonejWysokosci", "bdz", NsBdot500);
        Add(list, "OT_SKJZ_L", "Jezdnia (oś) — BDOT10k", GmlDatabaseKind.Bdot,
            CatBdot10k, DrawingGeometryKind.Line, "OT_SKJZ_L", "ot",
            "urn:gugik:specyfikacje:gmlas:bazaDanychObiektowTopograficznych10k:2.0");
        Add(list, "OT_SKDR_L", "Droga — BDOT10k", GmlDatabaseKind.Bdot,
            CatBdot10k, DrawingGeometryKind.Line, "OT_SKDR_L", "ot",
            "urn:gugik:specyfikacje:gmlas:bazaDanychObiektowTopograficznych10k:2.0");
        Add(list, "OT_BUBD_A", "Budynek — BDOT10k", GmlDatabaseKind.Bdot,
            CatBdot10k, DrawingGeometryKind.Area, "OT_BUBD_A", "ot",
            "urn:gugik:specyfikacje:gmlas:bazaDanychObiektowTopograficznych10k:2.0");
        Add(list, "OT_PTTR_A", "Teren roślinności trawiastej — BDOT10k", GmlDatabaseKind.Bdot,
            CatBdot10k, DrawingGeometryKind.Area, "OT_PTTR_A", "ot",
            "urn:gugik:specyfikacje:gmlas:bazaDanychObiektowTopograficznych10k:2.0");

        // —— GESUT ——
        Add(list, "GES_PrzewodWodociagowy", "Przewód wodociągowy", GmlDatabaseKind.Gesut,
            CatGesutPrzewody, DrawingGeometryKind.Line, "GES_PrzewodWodociagowy", "ges", NsGesut,
            ("rodzajPrzewodu", "wodociagowy"), ("status", "istniejacy"));
        Add(list, "GES_PrzewodKanalizacyjny", "Przewód kanalizacyjny", GmlDatabaseKind.Gesut,
            CatGesutPrzewody, DrawingGeometryKind.Line, "GES_PrzewodKanalizacyjny", "ges", NsGesut,
            ("rodzajPrzewodu", "kanalizacyjny"), ("status", "istniejacy"));
        Add(list, "GES_PrzewodElektroenergetyczny", "Przewód elektroenergetyczny", GmlDatabaseKind.Gesut,
            CatGesutPrzewody, DrawingGeometryKind.Line, "GES_PrzewodElektroenergetyczny", "ges", NsGesut,
            ("rodzajPrzewodu", "elektroenergetyczny"));
        Add(list, "GES_PrzewodTelekomunikacyjny", "Przewód telekomunikacyjny", GmlDatabaseKind.Gesut,
            CatGesutPrzewody, DrawingGeometryKind.Line, "GES_PrzewodTelekomunikacyjny", "ges", NsGesut,
            ("rodzajPrzewodu", "telekomunikacyjny"));
        Add(list, "GES_PrzewodGazowy", "Przewód gazowy", GmlDatabaseKind.Gesut,
            CatGesutPrzewody, DrawingGeometryKind.Line, "GES_PrzewodGazowy", "ges", NsGesut,
            ("rodzajPrzewodu", "gazowy"));
        Add(list, "GES_PrzewodCieplowniczy", "Przewód ciepłowniczy", GmlDatabaseKind.Gesut,
            CatGesutPrzewody, DrawingGeometryKind.Line, "GES_PrzewodCieplowniczy", "ges", NsGesut,
            ("rodzajPrzewodu", "cieplowniczy"));
        Add(list, "GES_UrzadzenieTechniczneZwiazaneZSiecia", "Urządzenie techniczne sieci", GmlDatabaseKind.Gesut,
            CatGesutUrzadzenia, DrawingGeometryKind.Point, "GES_UrzadzenieTechniczneZwiazaneZSiecia", "ges", NsGesut);
        Add(list, "GES_Slup", "Słup / słupek", GmlDatabaseKind.Gesut,
            CatGesutUrzadzenia, DrawingGeometryKind.Point, "GES_Slup", "ges", NsGesut);
        Add(list, "GES_Studzienka", "Studzienka", GmlDatabaseKind.Gesut,
            CatGesutUrzadzenia, DrawingGeometryKind.Point, "GES_Studzienka", "ges", NsGesut);

        // —— EGiB ——
        Add(list, "EGB_Budynek", "Budynek (EGiB)", GmlDatabaseKind.Egib,
            CatEgib, DrawingGeometryKind.Area, "EGB_Budynek", "egb", NsEgib,
            ("statusBudynku", "istniejacy"));
        Add(list, "EGB_KonturBudynku", "Kontur budynku", GmlDatabaseKind.Egib,
            CatEgib, DrawingGeometryKind.Area, "EGB_KonturBudynku", "egb", NsEgib);
        Add(list, "EGB_KonturUzytkuGruntowego", "Kontur użytku gruntowego", GmlDatabaseKind.Egib,
            CatEgib, DrawingGeometryKind.Area, "EGB_KonturUzytkuGruntowego", "egb", NsEgib,
            ("OFU", "R"));
        Add(list, "EGB_PunktGraniczny", "Punkt graniczny", GmlDatabaseKind.Egib,
            CatEgib, DrawingGeometryKind.Point, "EGB_PunktGraniczny", "egb", NsEgib);
        Add(list, "EGB_ObrebEwidencyjny", "Obręb ewidencyjny", GmlDatabaseKind.Egib,
            CatEgib, DrawingGeometryKind.Area, "EGB_ObrebEwidencyjny", "egb", NsEgib);

        // —— Działki (EGiB) ——
        Add(list, "EGB_DzialkaEwidencyjna", "Działka ewidencyjna", GmlDatabaseKind.Dzialki,
            CatDzialki, DrawingGeometryKind.Area, "EGB_DzialkaEwidencyjna", "egb", NsEgib,
            ("idDzialki", ""));
        Add(list, "EGB_Dzialka", "Działka", GmlDatabaseKind.Dzialki,
            CatDzialki, DrawingGeometryKind.Area, "EGB_Dzialka", "egb", NsEgib);

        return list;
    }

    private static void Add(
        List<GmlObjectDefinition> list,
        string code,
        string name,
        GmlDatabaseKind db,
        string category,
        DrawingGeometryKind geom,
        string element,
        string prefix,
        string ns,
        params (string Key, string Value)[] attrs)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["kodObiektu"] = code,
            ["baza"] = db.ToString()
        };
        foreach ((string k, string v) in attrs)
            dict[k] = v;

        list.Add(new GmlObjectDefinition
        {
            Code = code,
            DisplayName = name,
            Database = db,
            Category = category,
            GeometryKind = geom,
            GmlElementName = element,
            NamespacePrefix = prefix,
            NamespaceUri = ns,
            DefaultAttributes = dict
        });
    }
}
