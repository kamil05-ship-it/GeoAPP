using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoAPP.ViewModels;

public partial class SkaneryViewModel
{
    private string _selectedToolbarCategory = "Dane";

    public string SelectedToolbarCategory
    {
        get => _selectedToolbarCategory;
        private set
        {
            if (!SetProperty(ref _selectedToolbarCategory, value)) return;
            OnPropertyChanged(nameof(IsToolbarDane));
            OnPropertyChanged(nameof(IsToolbarPipeline));
            OnPropertyChanged(nameof(IsToolbarGeoref));
            OnPropertyChanged(nameof(IsToolbarKlasyfikacja));
            OnPropertyChanged(nameof(IsToolbarTrening));
            OnPropertyChanged(nameof(IsToolbarSkladanie));
            OnPropertyChanged(nameof(IsToolbarWidok));
            OnPropertyChanged(nameof(IsToolbarRgbAi));
            OnPropertyChanged(nameof(IsToolbarToolkit));
            OnPropertyChanged(nameof(IsToolbarCzyszczenie));
            OnPropertyChanged(nameof(IsToolbarWyswietlanie));
        }
    }

    public bool IsToolbarDane
    {
        get => SelectedToolbarCategory == "Dane";
        set { if (value) SelectedToolbarCategory = "Dane"; }
    }

    public bool IsToolbarPipeline
    {
        get => SelectedToolbarCategory == "Pipeline";
        set { if (value) SelectedToolbarCategory = "Pipeline"; }
    }

    public bool IsToolbarGeoref
    {
        get => SelectedToolbarCategory == "Georef";
        set { if (value) SelectedToolbarCategory = "Georef"; }
    }

    public bool IsToolbarKlasyfikacja
    {
        get => SelectedToolbarCategory == "Klasyfikacja";
        set { if (value) SelectedToolbarCategory = "Klasyfikacja"; }
    }

    public bool IsToolbarTrening
    {
        get => SelectedToolbarCategory == "Trening";
        set { if (value) SelectedToolbarCategory = "Trening"; }
    }

    public bool IsToolbarSkladanie
    {
        get => SelectedToolbarCategory == "Skladanie";
        set { if (value) SelectedToolbarCategory = "Skladanie"; }
    }

    public bool IsToolbarWidok
    {
        get => SelectedToolbarCategory == "Widok";
        set { if (value) SelectedToolbarCategory = "Widok"; }
    }

    public bool IsToolbarRgbAi
    {
        get => SelectedToolbarCategory == "RgbAi";
        set { if (value) SelectedToolbarCategory = "RgbAi"; }
    }

    public bool IsToolbarToolkit
    {
        get => SelectedToolbarCategory == "Toolkit";
        set { if (value) SelectedToolbarCategory = "Toolkit"; }
    }

    public bool IsToolbarCzyszczenie
    {
        get => SelectedToolbarCategory == "Czyszczenie";
        set { if (value) SelectedToolbarCategory = "Czyszczenie"; }
    }

    public bool IsToolbarWyswietlanie
    {
        get => SelectedToolbarCategory == "Wyswietlanie";
        set { if (value) SelectedToolbarCategory = "Wyswietlanie"; }
    }
}
