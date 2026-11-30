using CommunityToolkit.Mvvm.ComponentModel;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

/// <summary>Wiersz listy lokalnej biblioteki modeli użytkownika.</summary>
public partial class UserClassificationModelItem : ObservableObject
{
    public required UserClassificationModelLibrary.Entry Entry { get; init; }

    public string DisplayName => Entry.Name;
    public string DetailLine => Entry.SummaryLine;
    public string Id => Entry.Id;
}
