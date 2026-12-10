namespace GeoAPP.ViewModels;

public partial class Modelowanie3DViewModel
{
    private string _selectedToolbarCategory = "Wejscie";

    public string SelectedToolbarCategory
    {
        get => _selectedToolbarCategory;
        private set
        {
            if (!SetProperty(ref _selectedToolbarCategory, value)) return;
            OnPropertyChanged(nameof(IsToolbarWejscie));
            OnPropertyChanged(nameof(IsToolbarAi));
            OnPropertyChanged(nameof(IsToolbarAsBuilt));
            OnPropertyChanged(nameof(IsToolbarAnaliza));
            OnPropertyChanged(nameof(IsToolbarEksport));
            OnPropertyChanged(nameof(IsToolbarCadLib));
            OnPropertyChanged(nameof(IsToolbarMonitoring));
            OnPropertyChanged(nameof(IsToolbarWyswietlanie));
        }
    }

    public bool IsToolbarWejscie
    {
        get => SelectedToolbarCategory == "Wejscie";
        set { if (value) SelectedToolbarCategory = "Wejscie"; }
    }
    public bool IsToolbarAi
    {
        get => SelectedToolbarCategory == "Ai";
        set { if (value) SelectedToolbarCategory = "Ai"; }
    }
    public bool IsToolbarAsBuilt
    {
        get => SelectedToolbarCategory == "AsBuilt";
        set { if (value) SelectedToolbarCategory = "AsBuilt"; }
    }
    public bool IsToolbarAnaliza
    {
        get => SelectedToolbarCategory == "Analiza";
        set { if (value) SelectedToolbarCategory = "Analiza"; }
    }
    public bool IsToolbarEksport
    {
        get => SelectedToolbarCategory == "Eksport";
        set { if (value) SelectedToolbarCategory = "Eksport"; }
    }
    public bool IsToolbarCadLib
    {
        get => SelectedToolbarCategory == "CadLib";
        set { if (value) SelectedToolbarCategory = "CadLib"; }
    }
    public bool IsToolbarMonitoring
    {
        get => SelectedToolbarCategory == "Monitoring";
        set { if (value) SelectedToolbarCategory = "Monitoring"; }
    }
    public bool IsToolbarWyswietlanie
    {
        get => SelectedToolbarCategory == "Wyswietlanie";
        set { if (value) SelectedToolbarCategory = "Wyswietlanie"; }
    }
}
