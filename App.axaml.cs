using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GeoAPP.ViewModels;
using GeoAPP.Views;

namespace GeoAPP;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new Interfejs
            {
                DataContext = new InterfejsViewModel()
            };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            // Puste - usunęliśmy wywołanie MainView, ponieważ tworzymy tylko aplikację Desktopową (PC)
        }

        base.OnFrameworkInitializationCompleted();
    }
}