using System;
using System.IO;
using System.Linq;

namespace GeoAPP.ViewModels;

public partial class InterfejsViewModel : ViewModelBase
{
   private string _aktualnaSciezkaPliku = "";
   private ViewModelBase? _poprzedniWidok;
    private ViewModelBase _currentView = null!;
    public ViewModelBase CurrentView
    {
        get => _currentView;
        set => SetProperty(ref _currentView, value);
    }

    private int _selectedModuleIndex;
    public int SelectedModuleIndex
    {
        get => _selectedModuleIndex;
        set => SetProperty(ref _selectedModuleIndex, value);
    }


    private bool _isModuleMenuVisible = false;
    public bool IsModuleMenuVisible
    {
        get => _isModuleMenuVisible;
        set => SetProperty(ref _isModuleMenuVisible, value);
    }

    private string _nazwaProjektu = "";
    public string NazwaProjektu
    {
        get => _nazwaProjektu;
        set => SetProperty(ref _nazwaProjektu, value);
    }

    // NOWA AKCJA: Wysyła sygnał do widoku, że trzeba otworzyć okno zapisu
    public Action? WymusZapisAkcja { get; set; }

    // ROZWIĄZANIE: Tworzymy instancję Menu Głównego tylko RAZ i trzymamy ją w pamięci
    private readonly MenuGlowneViewModel _menuGlowne;

    public InterfejsViewModel()
    {
        // Konfigurujemy menu na starcie aplikacji
        _menuGlowne = new MenuGlowneViewModel();
        
       // Nowa subskrypcja przyjmująca nazwę i zapamiętany moduł
     _menuGlowne.OnProjectStartedWithModule = (nazwa, indeksModulu) => 
     {
         NazwaProjektu = nazwa;
         IsModuleMenuVisible = true;

         // Ustawiamy odczytany z pliku moduł
         SelectedModuleIndex = indeksModulu;
         ChangeModule(indeksModulu); 

         _poprzedniWidok = null; 
     };

        // Co się dzieje po kliknięciu czerwonej kropki
        _menuGlowne.OnMenuClosed = () =>
        {
            IsModuleMenuVisible = true;
            if (string.IsNullOrEmpty(NazwaProjektu))
            {
                NazwaProjektu = "Niezapisany projekt";
            }
            
            // Jeśli mamy zapamiętany stan (moduł), wracamy dokładnie do niego!
            if (_poprzedniWidok != null)
            {
                CurrentView = _poprzedniWidok;
            }
            else
            {
                // W przeciwnym razie ładujemy czysty moduł
                if (SelectedModuleIndex == -1) 
                {
                    SelectedModuleIndex = 0;
                }
                else
                {
                    ChangeModule(SelectedModuleIndex);
                }
            }
        };
        WrocDoMenu();
    }

    public void WrocDoMenu()
    {
        // Jeśli nie jesteśmy w menu, zapamiętujemy nasz moduł (otwarty projekt)
        if (CurrentView != _menuGlowne)
        {
            _poprzedniWidok = CurrentView;
        }

        CurrentView = _menuGlowne;
        IsModuleMenuVisible = false;
        _menuGlowne.PokazStart(); // Upewniamy się, że otwiera się 1 zakładka
    }

    public void OtworzUstawienia()
    {
        if (CurrentView != _menuGlowne)
        {
            _poprzedniWidok = CurrentView;
        }

        CurrentView = _menuGlowne;
        IsModuleMenuVisible = false;
        _menuGlowne.PokazUstawienia();
    }
    public void ChangeModule(int index)
 {
     if (index == -1) return;

     // Jeśli mamy zapisaną ścieżkę do pliku projektu, aktualizujemy 1 linijkę!
     if (!string.IsNullOrEmpty(_aktualnaSciezkaPliku) && File.Exists(_aktualnaSciezkaPliku))
     {
         try
         {
             var linijki = File.ReadAllLines(_aktualnaSciezkaPliku).ToList();
             if (linijki.Count > 0)
             {
                 linijki[0] = index.ToString(); // Podmieniamy pierwszą linijkę na aktualny indeks modułu
             }
             else
             {
                 linijki.Add(index.ToString());
             }
             File.WriteAllLines(_aktualnaSciezkaPliku, linijki);
         }
         catch { /* Obsługa błędów zapisu */ }
     }

     if (index == 0) CurrentView = new ObliczeniaViewModel();
     else if (index == 1) CurrentView = new RysowanieViewModel();
     else if (index == 2) CurrentView = new OperatyViewModel();
     else if (index == 3) CurrentView = new AnalizyPrzestrzenneViewModel();
     else if (index == 4) CurrentView = new SkaneryViewModel();
     else if (index == 5) CurrentView = new DronyViewModel();
     else if (index == 6) CurrentView = new Modelowanie3DViewModel();
 }
}