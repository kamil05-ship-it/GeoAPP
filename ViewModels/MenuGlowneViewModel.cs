using System;
using System.Collections.ObjectModel;
using System.IO;

namespace GeoAPP.ViewModels;

public partial class MenuGlowneViewModel : ViewModelBase
{
    public Action<string>? OnProjectStarted { get; set; }

    public string AppVersion => "Wersja 0.0.5 (Alpha)";
    public string Changelog => "Nowości w tej wersji:\n• Dodano moduł Operaty...\n• Dodano siatkę ostatnich projektów.";

    private bool _pokazujeProjekty = true;
    public bool PokazujeProjekty
    {
        get => _pokazujeProjekty;
        set => SetProperty(ref _pokazujeProjekty, value);
    }

    private bool _pokazujeOpcje = false;
    public bool PokazujeOpcje
    {
        get => _pokazujeOpcje;
        set => SetProperty(ref _pokazujeOpcje, value);
    }

    public ObservableCollection<string> OstatnieProjekty { get; set; } = new ObservableCollection<string>();

    public void PokazStart()
    {
        PokazujeProjekty = true;
        PokazujeOpcje = false;
    }

    public void PokazOpcje()
    {
        PokazujeProjekty = false;
        PokazujeOpcje = true;
    }

    public void OtworzIstniejacyProjekt(string sciezka)
    {
        string nazwa = Path.GetFileNameWithoutExtension(sciezka);
        DodajDoOstatnich(nazwa);
        OnProjectStarted?.Invoke(nazwa);
    }

    public void UtworzNowyProjektZPliku(string sciezka)
    {
        string nazwa = Path.GetFileNameWithoutExtension(sciezka);
        File.WriteAllText(sciezka, $"Nazwa projektu: {nazwa}\nData utworzenia: {DateTime.Now}");
        DodajDoOstatnich(nazwa);
        OnProjectStarted?.Invoke(nazwa);
    }

    // Nowa komenda dla dynamicznych przycisków
    public void OtworzZListy(string nazwa)
    {
        DodajDoOstatnich(nazwa);
        OnProjectStarted?.Invoke(nazwa);
    }

    private void DodajDoOstatnich(string nazwa)
    {
        if (OstatnieProjekty.Contains(nazwa))
        {
            OstatnieProjekty.Remove(nazwa);
        }
        OstatnieProjekty.Insert(0, nazwa);

        // Limit do 13, bo 2 miejsca na siatce (max 15) zajmują przyciski Przeglądaj i Nowy
        if (OstatnieProjekty.Count > 13)
        {
            OstatnieProjekty.RemoveAt(OstatnieProjekty.Count - 1);
        }
    }
}