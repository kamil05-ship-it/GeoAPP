namespace GeoAPP.ViewModels;

public partial class OperatyViewModel
{
    private string _selectedToolbarCategory = "Dokument";

    public string SelectedToolbarCategory
    {
        get => _selectedToolbarCategory;
        private set
        {
            if (!SetProperty(ref _selectedToolbarCategory, value)) return;
            OnPropertyChanged(nameof(IsToolbarDokument));
            OnPropertyChanged(nameof(IsToolbarWstawki));
            OnPropertyChanged(nameof(IsToolbarEksport));
            OnPropertyChanged(nameof(IsToolbarSzablony));
            OnPropertyChanged(nameof(IsToolbarPodgik));
            OnPropertyChanged(nameof(IsToolbarAuto));
        }
    }

    public bool IsToolbarDokument
    {
        get => SelectedToolbarCategory == "Dokument";
        set { if (value) SelectedToolbarCategory = "Dokument"; }
    }
    public bool IsToolbarWstawki
    {
        get => SelectedToolbarCategory == "Wstawki";
        set { if (value) SelectedToolbarCategory = "Wstawki"; }
    }
    public bool IsToolbarEksport
    {
        get => SelectedToolbarCategory == "Eksport";
        set { if (value) SelectedToolbarCategory = "Eksport"; }
    }
    public bool IsToolbarSzablony
    {
        get => SelectedToolbarCategory == "Szablony";
        set { if (value) SelectedToolbarCategory = "Szablony"; }
    }
    public bool IsToolbarPodgik
    {
        get => SelectedToolbarCategory == "Podgik";
        set { if (value) SelectedToolbarCategory = "Podgik"; }
    }
    public bool IsToolbarAuto
    {
        get => SelectedToolbarCategory == "Auto";
        set { if (value) SelectedToolbarCategory = "Auto"; }
    }
}
