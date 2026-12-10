namespace GeoAPP.ViewModels;

public partial class GeoportaleViewModel
{
    private string _selectedToolbarCategory = "Roboty";

    public string SelectedToolbarCategory
    {
        get => _selectedToolbarCategory;
        private set
        {
            if (!SetProperty(ref _selectedToolbarCategory, value)) return;
            OnPropertyChanged(nameof(IsToolbarRoboty));
            OnPropertyChanged(nameof(IsToolbarPortal));
            OnPropertyChanged(nameof(IsToolbarSesja));
            OnPropertyChanged(nameof(IsToolbarPodklad));
        }
    }

    public bool IsToolbarRoboty
    {
        get => SelectedToolbarCategory == "Roboty";
        set { if (value) SelectedToolbarCategory = "Roboty"; }
    }
    public bool IsToolbarPortal
    {
        get => SelectedToolbarCategory == "Portal";
        set { if (value) SelectedToolbarCategory = "Portal"; }
    }
    public bool IsToolbarSesja
    {
        get => SelectedToolbarCategory == "Sesja";
        set { if (value) SelectedToolbarCategory = "Sesja"; }
    }
    public bool IsToolbarPodklad
    {
        get => SelectedToolbarCategory == "Podklad";
        set { if (value) SelectedToolbarCategory = "Podklad"; }
    }
}
