namespace GeoAPP.ViewModels;

public partial class DronyViewModel
{
    private string _selectedToolbarCategory = "Dane";

    public string SelectedToolbarCategory
    {
        get => _selectedToolbarCategory;
        private set
        {
            if (!SetProperty(ref _selectedToolbarCategory, value)) return;
            OnPropertyChanged(nameof(IsToolbarDane));
            OnPropertyChanged(nameof(IsToolbarSfm));
            OnPropertyChanged(nameof(IsToolbarGeoref));
            OnPropertyChanged(nameof(IsToolbarDense));
            OnPropertyChanged(nameof(IsToolbarPlan));
            OnPropertyChanged(nameof(IsToolbarSensory));
            OnPropertyChanged(nameof(IsToolbarJob));
        }
    }

    public bool IsToolbarDane
    {
        get => SelectedToolbarCategory == "Dane";
        set { if (value) SelectedToolbarCategory = "Dane"; }
    }
    public bool IsToolbarSfm
    {
        get => SelectedToolbarCategory == "Sfm";
        set { if (value) SelectedToolbarCategory = "Sfm"; }
    }
    public bool IsToolbarGeoref
    {
        get => SelectedToolbarCategory == "Georef";
        set { if (value) SelectedToolbarCategory = "Georef"; }
    }
    public bool IsToolbarDense
    {
        get => SelectedToolbarCategory == "Dense";
        set { if (value) SelectedToolbarCategory = "Dense"; }
    }
    public bool IsToolbarPlan
    {
        get => SelectedToolbarCategory == "Plan";
        set { if (value) SelectedToolbarCategory = "Plan"; }
    }
    public bool IsToolbarSensory
    {
        get => SelectedToolbarCategory == "Sensory";
        set { if (value) SelectedToolbarCategory = "Sensory"; }
    }
    public bool IsToolbarJob
    {
        get => SelectedToolbarCategory == "Job";
        set { if (value) SelectedToolbarCategory = "Job"; }
    }
}
