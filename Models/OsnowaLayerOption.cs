using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoAPP.Models;

public sealed partial class OsnowaLayerOption : ObservableObject
{
    public OsnowaLayerOption(string id, string title, bool isSelected = true)
    {
        Id = id;
        Title = title;
        _isSelected = isSelected;
    }

    public string Id { get; }
    public string Title { get; }

    [ObservableProperty]
    private bool _isSelected;
}
