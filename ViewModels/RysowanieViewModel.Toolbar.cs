namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    private string _selectedToolbarCategory = "Widok";

    public string SelectedToolbarCategory
    {
        get => _selectedToolbarCategory;
        private set
        {
            if (!SetProperty(ref _selectedToolbarCategory, value)) return;
            OnPropertyChanged(nameof(IsToolbarWidok));
            OnPropertyChanged(nameof(IsToolbarGeometria));
            OnPropertyChanged(nameof(IsToolbarEdycja));
            OnPropertyChanged(nameof(IsToolbarWymiana));
            OnPropertyChanged(nameof(IsToolbarBranzowa));
            OnPropertyChanged(nameof(IsToolbarProjekt));
        }
    }

    public bool IsToolbarWidok
    {
        get => SelectedToolbarCategory == "Widok";
        set { if (value) SelectedToolbarCategory = "Widok"; }
    }
    public bool IsToolbarGeometria
    {
        get => SelectedToolbarCategory == "Geometria";
        set { if (value) SelectedToolbarCategory = "Geometria"; }
    }
    public bool IsToolbarEdycja
    {
        get => SelectedToolbarCategory == "Edycja";
        set { if (value) SelectedToolbarCategory = "Edycja"; }
    }
    public bool IsToolbarWymiana
    {
        get => SelectedToolbarCategory == "Wymiana";
        set { if (value) SelectedToolbarCategory = "Wymiana"; }
    }
    public bool IsToolbarBranzowa
    {
        get => SelectedToolbarCategory == "Branzowa";
        set { if (value) SelectedToolbarCategory = "Branzowa"; }
    }
    public bool IsToolbarProjekt
    {
        get => SelectedToolbarCategory == "Projekt";
        set { if (value) SelectedToolbarCategory = "Projekt"; }
    }
}
