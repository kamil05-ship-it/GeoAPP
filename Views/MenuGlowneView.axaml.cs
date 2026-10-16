using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GeoAPP.ViewModels;
using System.Linq;

namespace GeoAPP.Views;

public partial class MenuGlowneView : UserControl
{
    public MenuGlowneView()
    {
        InitializeComponent();
    }

    private async void NowyProjekt_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Utwórz nowy projekt",
            DefaultExtension = "txt",
            SuggestedFileName = "NowyProjekt"
        });

        if (file != null && DataContext is MenuGlowneViewModel vm)
        {
            vm.UtworzNowyProjektZPliku(file.Path.LocalPath);
        }
    }

    private async void OtworzProjekt_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Otwórz projekt",
            AllowMultiple = false
        });

        if (files.Count >= 1 && DataContext is MenuGlowneViewModel vm)
        {
            vm.OtworzIstniejacyProjekt(files[0].Path.LocalPath);
        }
    }
}