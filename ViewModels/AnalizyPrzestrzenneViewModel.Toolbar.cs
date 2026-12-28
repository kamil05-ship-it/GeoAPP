namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private string _selectedToolbarCategory = "Widok";

    public string SelectedToolbarCategory
    {
        get => _selectedToolbarCategory;
        private set
        {
            if (!SetProperty(ref _selectedToolbarCategory, value)) return;
            OnPropertyChanged(nameof(IsToolbarWidok));
            OnPropertyChanged(nameof(IsToolbarPomiary));
            OnPropertyChanged(nameof(IsToolbarZapytania));
            OnPropertyChanged(nameof(IsToolbarGeoproc));
            OnPropertyChanged(nameof(IsToolbarStatystyki));
            OnPropertyChanged(nameof(IsToolbarFaza6));
            OnPropertyChanged(nameof(IsToolbarWrapup));
            OnPropertyChanged(nameof(IsToolbarOvernight));
            OnPropertyChanged(nameof(IsToolbarAtrybuty));
            OnPropertyChanged(nameof(IsToolbarWyniki));
            OnPropertyChanged(nameof(IsToolbarWyswietlanie));
        }
    }

    public bool IsToolbarWidok
    {
        get => SelectedToolbarCategory == "Widok";
        set { if (value) SelectedToolbarCategory = "Widok"; }
    }
    public bool IsToolbarPomiary
    {
        get => SelectedToolbarCategory == "Pomiary";
        set { if (value) SelectedToolbarCategory = "Pomiary"; }
    }
    public bool IsToolbarZapytania
    {
        get => SelectedToolbarCategory == "Zapytania";
        set { if (value) SelectedToolbarCategory = "Zapytania"; }
    }
    public bool IsToolbarGeoproc
    {
        get => SelectedToolbarCategory == "Geoproc";
        set { if (value) SelectedToolbarCategory = "Geoproc"; }
    }
    public bool IsToolbarStatystyki
    {
        get => SelectedToolbarCategory == "Statystyki";
        set { if (value) SelectedToolbarCategory = "Statystyki"; }
    }
    public bool IsToolbarFaza6
    {
        get => SelectedToolbarCategory == "Faza6";
        set { if (value) SelectedToolbarCategory = "Faza6"; }
    }
    public bool IsToolbarWrapup
    {
        get => SelectedToolbarCategory == "Wrapup";
        set { if (value) SelectedToolbarCategory = "Wrapup"; }
    }
    public bool IsToolbarOvernight
    {
        get => SelectedToolbarCategory == "Overnight";
        set { if (value) SelectedToolbarCategory = "Overnight"; }
    }
    public bool IsToolbarAtrybuty
    {
        get => SelectedToolbarCategory == "Atrybuty";
        set { if (value) SelectedToolbarCategory = "Atrybuty"; }
    }
    public bool IsToolbarWyniki
    {
        get => SelectedToolbarCategory == "Wyniki";
        set { if (value) SelectedToolbarCategory = "Wyniki"; }
    }
    public bool IsToolbarWyswietlanie
    {
        get => SelectedToolbarCategory == "Wyswietlanie";
        set { if (value) SelectedToolbarCategory = "Wyswietlanie"; }
    }
}
