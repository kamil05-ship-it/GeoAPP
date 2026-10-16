using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace GeoAPP.ViewModels;

public partial class MenuGlowneViewModel : ViewModelBase
{
    public Action<string>? OnProjectStarted { get; set; }
public Action? OnMenuClosed { get; set; }

    public void ZamknijMenu()
    {
        OnMenuClosed?.Invoke();
    }
  private string _appVersion = "Wersja Nieznana";
    public string AppVersion
    {
        get => _appVersion;
        set => SetProperty(ref _appVersion, value);
    }
    public string OpisProgramu => "GeoAPP to profesjonalne oprogramowanie geodezyjne wspierające obliczenia, rysowanie CAD oraz analizę danych przestrzennych i modeli 3D.";

    private string _changelog = "";
    public string Changelog
    {
        get => _changelog;
        set => SetProperty(ref _changelog, value);
    }
   private bool _pokazujeProjekty = true;
    public bool PokazujeProjekty 
    { 
        get => _pokazujeProjekty; 
        set => SetProperty(ref _pokazujeProjekty, value); 
    }
   

    private bool _pokazujeUstawienia = false;
    public bool PokazujeUstawienia 
    {
        get => _pokazujeUstawienia; 
        set => SetProperty(ref _pokazujeUstawienia, value);
    }

    private bool _pokazujeOProgramie = false;
    public bool PokazujeOProgramie 
    { 
        get => _pokazujeOProgramie; 
        set => SetProperty(ref _pokazujeOProgramie, value); 
    }

    public ObservableCollection<string> OstatnieProjekty { get; set; } = new ObservableCollection<string>();

    public void PokazStart()
    {
        PokazujeProjekty = true;
        PokazujeUstawienia = false;
        PokazujeOProgramie = false;
    }

    public void PokazUstawienia()
    {
        PokazujeProjekty = false;
        PokazujeUstawienia = true;
        PokazujeOProgramie = false;
    }

    public void PokazOProgramie()
    {
        PokazujeProjekty = false;
        PokazujeUstawienia = false;
        PokazujeOProgramie = true;
    }

    public Action<string, int>? OnProjectStartedWithModule { get; set; }

    public void OtworzIstniejacyProjekt(string sciezka)
    {
        string nazwa = Path.GetFileNameWithoutExtension(sciezka);
        int zaprogramowanyModul = 0; // Domyślnie 0, jeśli plik jest stary lub pusty

        try
        {
            if (File.Exists(sciezka))
            {
                var linijki = File.ReadAllLines(sciezka);
                if (linijki.Length > 0 && int.TryParse(linijki[0], out int odczytanyIndeks))
                {
                    zaprogramowanyModul = odczytanyIndeks;
                }
            }
        }
        catch { /* W razie problemów zostaje 0 */ }

        DodajDoOstatnich(nazwa);
        OnProjectStartedWithModule?.Invoke(nazwa, zaprogramowanyModul);
    }

    public void UtworzNowyProjektZPliku(string sciezka)
    {
        string nazwa = Path.GetFileNameWithoutExtension(sciezka);
        // W 1 linijce zapisujemy domyślny indeks modułu (0), a niżej resztę danych
        File.WriteAllText(sciezka, $"0\nNazwa projektu: {nazwa}\nData utworzenia: {DateTime.Now}");
        DodajDoOstatnich(nazwa);
        OnProjectStartedWithModule?.Invoke(nazwa, 0); // Nowy projekt zawsze startuje od modułu 0
    }

    public void OtworzZListy(string nazwa)
    {
        DodajDoOstatnich(nazwa);
        OnProjectStartedWithModule?.Invoke(nazwa, 0);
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
   public MenuGlowneViewModel()
    {
        WczytajChangelog();
    }

    private void WczytajChangelog()
    {
        string sciezka = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Changelog.txt");
        if (File.Exists(sciezka))
        {
            var linie = File.ReadAllLines(sciezka);
            if (linie.Length > 0)
            {
                // Wyciąga wersję z 1 linijki (z "Nowości w wersji 0.0.6:" robi "Wersja 0.0.6")
                AppVersion = linie[0].Replace("Nowości w ", "").Replace(":", "").Replace("wersji", "Wersja").Trim();
                
                // Resztę pliku (od 2. linijki w dół) ładuje jako treść zmian
                Changelog = string.Join(Environment.NewLine, linie.Skip(1)).Trim();
            }
        }
        else
        {
            AppVersion = "Brak wersji";
            Changelog = "Brak pliku Changelog.txt. Utwórz go w głównym folderze programu.";
        }
    }
    }