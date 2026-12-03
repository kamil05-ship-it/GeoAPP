using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using GeoAPP.Models;
using GeoAPP.Services;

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

    public ObservableCollection<OperationHistoryEntry> OperationHistoryEntries { get; } = new();

    private bool _isOperationHistoryOpen;
    public bool IsOperationHistoryOpen
    {
        get => _isOperationHistoryOpen;
        private set => SetProperty(ref _isOperationHistoryOpen, value);
    }

    private OperationHistoryEntry? _selectedOperationHistoryEntry;
    public OperationHistoryEntry? SelectedOperationHistoryEntry
    {
        get => _selectedOperationHistoryEntry;
        set => SetProperty(ref _selectedOperationHistoryEntry, value);
    }

    private string _operationHistoryStatus = "";
    public string OperationHistoryStatus
    {
        get => _operationHistoryStatus;
        private set => SetProperty(ref _operationHistoryStatus, value);
    }

    public void OpenOperationHistory()
    {
        if (string.IsNullOrWhiteSpace(_aktualnaSciezkaPliku) || !File.Exists(_aktualnaSciezkaPliku))
        {
            OperationHistoryStatus = "Nie można otworzyć historii — projekt nie jest zapisany.";
            IsOperationHistoryOpen = true;
            return;
        }

        try
        {
            SelectedOperationHistoryEntry = null;
            OperationHistoryEntries.Clear();
            foreach (OperationHistoryEntry entry in ProjectArchiveStore.ReadOperationHistory(_aktualnaSciezkaPliku)
                         .OrderByDescending(entry => entry.TimestampUtc))
            {
                OperationHistoryEntries.Add(entry);
            }
            SelectedOperationHistoryEntry = OperationHistoryEntries.FirstOrDefault();
            OperationHistoryStatus = OperationHistoryEntries.Count == 0
                ? "Brak zapisanych operacji w tym projekcie."
                : "";
        }
        catch (Exception ex)
        {
            OperationHistoryStatus = $"Nie udało się wczytać historii operacji: {ex.Message}";
            ProjectStatus = OperationHistoryStatus;
        }

        IsOperationHistoryOpen = true;
    }

    public void CloseOperationHistory() => IsOperationHistoryOpen = false;

    private string _nazwaProjektu = "";
    public string NazwaProjektu
    {
        get => _nazwaProjektu;
        set
        {
            if (SetProperty(ref _nazwaProjektu, value))
            {
                OnPropertyChanged(nameof(ProjectHeaderText));
            }
        }
    }

    private bool _isSaveConfirmationVisible;
    public bool IsSaveConfirmationVisible
    {
        get => _isSaveConfirmationVisible;
        private set
        {
            if (SetProperty(ref _isSaveConfirmationVisible, value))
            {
                OnPropertyChanged(nameof(ProjectHeaderText));
            }
        }
    }

    public string ProjectHeaderText => IsSaveConfirmationVisible
        ? LocalizationService.Translate("Projekt zapisany")
        : string.IsNullOrEmpty(ProjectStatus) ? NazwaProjektu : ProjectStatus;

    private string _projectStatus = "";
    public string ProjectStatus
    {
        get => _projectStatus;
        private set
        {
            if (!SetProperty(ref _projectStatus, value)) return;
            OnPropertyChanged(nameof(ProjectHeaderText));
        }
    }

    // NOWA AKCJA: Wysyła sygnał do widoku, że trzeba otworzyć okno zapisu
    public Action? WymusZapisAkcja { get; set; }

    // ROZWIĄZANIE: Tworzymy instancję Menu Głównego tylko RAZ i trzymamy ją w pamięci
    private readonly MenuGlowneViewModel _menuGlowne;
    public bool IsFullScreen
    {
        get => _menuGlowne.IsFullScreen;
        set => _menuGlowne.IsFullScreen = value;
    }
    public double WindowWidth => _menuGlowne.WindowWidth;
    public double WindowHeight => _menuGlowne.WindowHeight;
    public string SelectedMonitorId
    {
        get => _menuGlowne.SelectedMonitorId;
        set => _menuGlowne.SelectedMonitorId = value;
    }
    public Action<bool>? OnFullScreenChanged { get; set; }
    public Action<double, double>? OnWindowResolutionChanged { get; set; }
    public Action<string>? OnMonitorChanged { get; set; }
    public void UpdateMonitors(IEnumerable<MonitorOption> monitors) => _menuGlowne.UpdateMonitors(monitors);
    public void SelectMonitorFromWindow(string monitorId) => _menuGlowne.SelectMonitorFromWindow(monitorId);
    public void SaveSettings() => _menuGlowne.FlushSettings();
    private readonly DispatcherTimer _saveConfirmationTimer = new()
    {
        Interval = TimeSpan.FromSeconds(3)
    };

    public InterfejsViewModel()
    {
        _saveConfirmationTimer.Tick += (_, _) =>
        {
            _saveConfirmationTimer.Stop();
            IsSaveConfirmationVisible = false;
            ProjectStatus = "";
        };

        // Konfigurujemy menu na starcie aplikacji
        _menuGlowne = new MenuGlowneViewModel();
        _menuGlowne.OnFullScreenChanged = isFullScreen => OnFullScreenChanged?.Invoke(isFullScreen);
        _menuGlowne.OnWindowResolutionChanged = (width, height) => OnWindowResolutionChanged?.Invoke(width, height);
        _menuGlowne.OnMonitorChanged = monitorId => OnMonitorChanged?.Invoke(monitorId);
        
  // Odbieramy nazwę, ścieżkę i moduł!
        _menuGlowne.OnProjectStartedWithModule = (nazwa, sciezka, indeksModulu) => 
        {
            NazwaProjektu = nazwa;
            _aktualnaSciezkaPliku = sciezka; // <--- TUTAJ ZAPISUJEMY ŚCIEŻKĘ!
            ProjectStatus = "";
            IsModuleMenuVisible = true;
            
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
        _menuGlowne.OnZapiszProjektRequested = () =>
        {
            if (ZapiszBiezacyProjekt())
            {
                _menuGlowne.ZamknijMenu();
            }
        };
        WrocDoMenu();
    }

    // Komenda do bindowania w XAML
    public void ZapiszProjekt()
    {
        ZapiszBiezacyProjekt();
    }

    public bool UtworzNowyProjekt(string sciezka)
    {
        bool created = _menuGlowne.UtworzNowyProjektZPliku(sciezka);
        if (!created)
        {
            ProjectStatus = _menuGlowne.ProjectStatus;
        }

        return created;
    }

    public void ZapiszProjektZMenu() => _menuGlowne.ZapiszProjekt();

    private bool ZapiszBiezacyProjekt()
    {
        if (!string.IsNullOrEmpty(_aktualnaSciezkaPliku) && File.Exists(_aktualnaSciezkaPliku))
        {
            try
            {
                ProjectArchiveStore.SaveModuleIndex(_aktualnaSciezkaPliku, SelectedModuleIndex);
                if (CurrentView is RysowanieViewModel rysowanie)
                    rysowanie.SaveDrawing();
                if (CurrentView is OperatyViewModel operaty)
                    operaty.SaveToProject();
                ProjectStatus = "";
                Console.WriteLine($"Projekt zapisany pomyślnie w: {_aktualnaSciezkaPliku}");
                IsSaveConfirmationVisible = true;
                _saveConfirmationTimer.Stop();
                _saveConfirmationTimer.Start();
                return true;
            }
            catch (Exception ex)
            {
                ProjectStatus = $"Nie udało się zapisać projektu: {ex.Message}";
                IsSaveConfirmationVisible = false;
                return false;
            }
        }
        else
        {
            WymusZapisAkcja?.Invoke();
            return false;
        }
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

     if (!string.IsNullOrEmpty(_aktualnaSciezkaPliku) && File.Exists(_aktualnaSciezkaPliku))
     {
         try
         {
             ProjectArchiveStore.SaveModuleIndex(_aktualnaSciezkaPliku, index);
             ProjectStatus = "";
         }
         catch (Exception ex)
         {
             ProjectStatus = $"Nie udało się zapisać wybranego modułu: {ex.Message}";
         }
     }
     else if (!string.IsNullOrEmpty(_aktualnaSciezkaPliku))
     {
         ProjectStatus = "Nie znaleziono pliku projektu. Użyj zapisu, aby wskazać nowy plik.";
     }

     if (index == 0) CurrentView = new ObliczeniaViewModel(_aktualnaSciezkaPliku);
     else if (index == 1)
     {
         var rysowanie = new RysowanieViewModel(_aktualnaSciezkaPliku);
         rysowanie.RequestOpenAnalizyParcelReport = OpenAnalizyParcelReportFromDrawing;
         CurrentView = rysowanie;
     }
     else if (index == 2) CurrentView = new OperatyViewModel(_aktualnaSciezkaPliku);
     else if (index == 3) CurrentView = new AnalizyPrzestrzenneViewModel(_aktualnaSciezkaPliku);
     else if (index == 4) CurrentView = new SkaneryViewModel(_aktualnaSciezkaPliku);
     else if (index == 5) CurrentView = new DronyViewModel(_aktualnaSciezkaPliku);
     else if (index == 6) CurrentView = new Modelowanie3DViewModel(_aktualnaSciezkaPliku);
     else if (index == 7) CurrentView = new GeoportaleViewModel(_aktualnaSciezkaPliku);
 }

    /// <summary>Rysowanie → Analizy: ten sam raport działek co w module Analizy (bez duplikacji silnika).</summary>
    private void OpenAnalizyParcelReportFromDrawing()
    {
        SelectedModuleIndex = 3;
        ChangeModule(3);
        if (CurrentView is AnalizyPrzestrzenneViewModel analizy)
            analizy.RunParcelReport();
    }
}