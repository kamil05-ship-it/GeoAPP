using System;

namespace GeoAPP.ViewModels;

public partial class InterfejsViewModel : ViewModelBase
{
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
        set
        {
            SetProperty(ref _selectedModuleIndex, value);
            ChangeModule(value);
        }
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

    // ROZWIĄZANIE: Tworzymy instancję Menu Głównego tylko RAZ i trzymamy ją w pamięci
    private readonly MenuGlowneViewModel _menuGlowne;

    public InterfejsViewModel()
    {
        // Konfigurujemy menu na starcie aplikacji
        _menuGlowne = new MenuGlowneViewModel();
        _menuGlowne.OnProjectStarted = (nazwa) => 
        {
            NazwaProjektu = nazwa;
            IsModuleMenuVisible = true;
            SelectedModuleIndex = 0; 
        };
        
        // Odpalamy menu
        WrocDoMenu();
    }

    public void WrocDoMenu()
    {
        IsModuleMenuVisible = false;
        SelectedModuleIndex = -1;
        NazwaProjektu = ""; 
        
        // Zamiast tworzyć "new MenuGlowneViewModel()", przywracamy to zapisane w pamięci!
        CurrentView = _menuGlowne;
    }

    private void ChangeModule(int index)
    {
        if (index == -1) return;

        if (index == 0) CurrentView = new ObliczeniaViewModel();
        else if (index == 1) CurrentView = new RysowanieViewModel();
        else if (index == 2) CurrentView = new OperatyViewModel();
        else if (index == 3) CurrentView = new AnalizyPrzestrzenneViewModel();
        else if (index == 4) CurrentView = new SkaneryViewModel();
        else if (index == 5) CurrentView = new DronyViewModel();
        else if (index == 6) CurrentView = new Modelowanie3DViewModel();
    }
}