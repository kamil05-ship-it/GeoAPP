using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GeoAPP.ViewModels;

namespace GeoAPP.Views;

public partial class SkaneryView : UserControl
{
    public SkaneryView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => WireVm();
        Loaded += (_, _) => WireVm();
    }

    private SkaneryViewModel? Vm => DataContext as SkaneryViewModel;

    private void WireVm()
    {
        if (Vm is null) return;
        Vm.GetEngine = () => Viewport.Engine;
        Vm.RequestViewportRefresh = () =>
        {
            Viewport.InvalidateCloud();
            Viewport.InvalidateVisual();
        };
        Viewport.OverlayText = "Skanery — LOD/frustum aktywne";
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import chmury punktów",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Chmury punktów")
                {
                    Patterns = ["*.las", "*.ply", "*.xyz", "*.pts", "*.txt", "*.csv"]
                },
                new FilePickerFileType("Wszystkie") { Patterns = ["*.*"] }
            ]
        });

        string[] paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToArray();
        if (paths.Length > 0)
            await Vm.ImportFilesAsync(paths);
    }
}
