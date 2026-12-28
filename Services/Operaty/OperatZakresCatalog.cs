using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Operaty;

/// <summary>
/// Profile zakresów 1 / 2 / 4 — wymagane załączniki, kolejność, mapowanie na typ operatu.
/// Wzorzec praktyki ośrodków (obliczenia/obliczenia), nie 1:1 port.
/// </summary>
public static class OperatZakresCatalog
{
    public static IReadOnlyList<OperatZakresProfile> All { get; } =
    [
        BuildZakres1(),
        BuildZakres2(),
        BuildZakres4()
    ];

    public static OperatZakresProfile? Find(PodgikZakres zakres) =>
        All.FirstOrDefault(p => p.Zakres == zakres);

    public static OperatZakresProfile? FindByCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        string c = code.Trim();
        return All.FirstOrDefault(p =>
            string.Equals(p.Code, c, System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Name, c, System.StringComparison.OrdinalIgnoreCase));
    }

    public static PodgikZakres Parse(string? label) => label switch
    {
        "1" or "Zakres 1" or "Z1" or "Osnowa (zakres 1)" => PodgikZakres.Zakres1,
        "2" or "Zakres 2" or "Z2" or "Mapa (zakres 2)" => PodgikZakres.Zakres2,
        "4" or "Zakres 4" or "Z4" or "Inwentaryzacja (zakres 4)" => PodgikZakres.Zakres4,
        _ => PodgikZakres.None
    };

    public static string Label(PodgikZakres z) => z switch
    {
        PodgikZakres.Zakres1 => "Zakres 1 — osnowa",
        PodgikZakres.Zakres2 => "Zakres 2 — mapa sytuacyjno-wysokościowa",
        PodgikZakres.Zakres4 => "Zakres 4 — inwentaryzacja powykonawcza",
        _ => "Bez profilu PODGiK"
    };

    private static OperatZakresProfile BuildZakres1() => new()
    {
        Zakres = PodgikZakres.Zakres1,
        Code = "Z1",
        Name = "Zakres 1 — osnowa geodezyjna",
        Description =
            "Paczka typowa dla założenia / pomiaru osnowy poziomej lub wysokościowej: " +
            "protokół G-7, wykaz współrzędnych, szkic sieci, metadane CRS.",
        PreferredOperatType = OperatType.Osnowa,
        RequiredItems =
        [
            Item("META", "Karta tytułowa / metadane", "section", true, 1, "01_karta_tytulowa.txt"),
            Item("CRS", "Układ współrzędnych i wysokościowy", "section", true, 2, "02_uklad_crs.txt"),
            Item("G7", "Protokół pomiarów (G-7)", "section", true, 3, "03_protokol_g7.txt"),
            Item("WYKAZ", "Wykaz punktów / współrzędnych", "either", true, 4, "04_wykaz_punktow.csv"),
            Item("SZKIC", "Szkic polowy / szkic sieci", "either", true, 5, "05_szkic_polowy.svg"),
            Item("SPIS", "Spis treści operatu", "section", true, 6, "06_spis_tresci.txt"),
            Item("DZIENNIK", "Dziennik obserwacji (opcjonalnie)", "attachment", false, 7, "07_dziennik.txt"),
            Item("PODPIS", "Wnioski i podpisy", "section", true, 8, "08_podpisy.txt")
        ]
    };

    private static OperatZakresProfile BuildZakres2() => new()
    {
        Zakres = PodgikZakres.Zakres2,
        Code = "Z2",
        Name = "Zakres 2 — mapa sytuacyjno-wysokościowa",
        Description =
            "Paczka typowa dla pomiaru sytuacyjno-wysokościowego: kompozycja mapy, " +
            "mapa wywiadu, szkic polowy, tabela działek, wykaz punktów.",
        PreferredOperatType = OperatType.MapaSytuacyjna,
        RequiredItems =
        [
            Item("META", "Karta tytułowa / metadane", "section", true, 1, "01_karta_tytulowa.txt"),
            Item("CRS", "Układ i skala mapy", "section", true, 2, "02_uklad_skala.txt"),
            Item("KOMPOZYCJA", "Kompozycja mapy (ramka / legenda)", "section", true, 3, "03_kompozycja_mapy.txt"),
            Item("WYWIAD", "Mapa wywiadu", "either", true, 4, "04_mapa_wywiadu.svg"),
            Item("SZKIC", "Szkic polowy", "either", true, 5, "05_szkic_polowy.svg"),
            Item("DZIALKI", "Tabela działek / poligonów", "section", true, 6, "06_tabela_dzialek.csv"),
            Item("WYKAZ", "Wykaz punktów", "either", true, 7, "07_wykaz_punktow.csv"),
            Item("MAPA_PDF", "Eksport mapy PDF (opcjonalnie)", "attachment", false, 8, "08_mapa.pdf"),
            Item("PODPIS", "Wnioski i podpisy", "section", true, 9, "09_podpisy.txt")
        ]
    };

    private static OperatZakresProfile BuildZakres4() => new()
    {
        Zakres = PodgikZakres.Zakres4,
        Code = "Z4",
        Name = "Zakres 4 — inwentaryzacja powykonawcza",
        Description =
            "Paczka typowa dla inwentaryzacji powykonawczej obiektów / sieci: " +
            "zakres pomiaru, porównanie z projektem, szkic, mapa inwentaryzacyjna, pliki wymienne.",
        PreferredOperatType = OperatType.Inwentaryzacja,
        RequiredItems =
        [
            Item("META", "Karta tytułowa / metadane", "section", true, 1, "01_karta_tytulowa.txt"),
            Item("ZAKRES", "Zakres pomiaru inwentaryzacyjnego", "section", true, 2, "02_zakres_pomiaru.txt"),
            Item("WYNIKI", "Wyniki i tabele", "section", true, 3, "03_wyniki_tabele.txt"),
            Item("POROWNANIE", "Porównanie z projektem", "section", true, 4, "04_porownanie_projekt.txt"),
            Item("SZKIC", "Szkic polowy", "either", true, 5, "05_szkic_polowy.svg"),
            Item("MAPA", "Mapa inwentaryzacyjna / kompozycja", "either", true, 6, "06_mapa_inwentaryzacyjna.svg"),
            Item("WYKAZ", "Wykaz punktów pomierzonych", "either", true, 7, "07_wykaz_punktow.csv"),
            Item("GML", "Plik wymienny GML/DXF (opcjonalnie)", "attachment", false, 8, "08_wymiana.gml"),
            Item("FOTO", "Dokumentacja fotograficzna (opcjonalnie)", "attachment", false, 9, "09_foto"),
            Item("PODPIS", "Wnioski i podpisy", "section", true, 10, "10_podpisy.txt")
        ]
    };

    private static OperatRequiredItem Item(
        string code, string title, string kind, bool mandatory, int order, string file) => new()
    {
        Code = code,
        Title = title,
        Kind = kind,
        Mandatory = mandatory,
        Order = order,
        SuggestedFileName = file
    };
}
