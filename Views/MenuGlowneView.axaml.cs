using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GeoAPP.Services;
using GeoAPP.ViewModels;
using System.Linq;

namespace GeoAPP.Views;

public partial class MenuGlowneView : UserControl
{
    public MenuGlowneView()
    {
        InitializeComponent();
        LocalizationService.LanguageChanged += RefreshLocalizationOptions;
        WindowResolutionSelector.DropDownClosed += (_, _) =>
        {
            if (WindowResolutionSelector.SelectedItem is string resolution &&
                DataContext is MenuGlowneViewModel vm)
            {
                vm.SelectWindowResolution(resolution);
            }
        };
    }

    private void RefreshLocalizationOptions()
    {
        if (DataContext is MenuGlowneViewModel viewModel)
            viewModel.RefreshLocalizationOptions();
    }

    private async void NowyProjekt_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Utwórz nowy projekt",
            DefaultExtension = "prj",
            SuggestedFileName = "NowyProjekt",
            FileTypeChoices =
            [
                new FilePickerFileType("Projekt GeoAPP")
                {
                    Patterns = ["*.prj"]
                }
            ]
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
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Projekty GeoAPP")
                {
                    Patterns = ["*.prj", "*.txt"]
                },
                new FilePickerFileType("Wszystkie pliki")
                {
                    Patterns = ["*"]
                }
            ]
        });

        if (files.Count >= 1 && DataContext is MenuGlowneViewModel vm)
        {
            vm.OtworzIstniejacyProjekt(files[0].Path.LocalPath);
        }
    }
}