using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GeoAPP.ViewModels;

namespace GeoAPP.Views;

public partial class Interfejs : Window
{
    public Interfejs()
    {
        InitializeComponent();

        // Tworzymy główny ViewModel dla okna
        var vm = new InterfejsViewModel();
        DataContext = vm;

        // Podpinamy się pod sygnał z ViewModelu: jeśli użytkownik kliknie moduł jako "Niezapisany projekt", otwiera się okno zapisu
        vm.WymusZapisAkcja = async () =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Zapisz projekt przed kontynuowaniem",
                DefaultExtension = "txt",
                SuggestedFileName = "MójProjekt"
            });

           if (file != null)
             {
                 vm.NazwaProjektu = file.Name; // lub ścieżka
                 // vm.UstawSciezkePliku(file.Path.LocalPath); -> przekaż ścieżkę do ViewModelu, żeby odtąd zapisywał tam moduły!
             }
        };
    }

    private void TopBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    // Krawędzie do powiększania
    private void ResizeRight_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.East, e); }
    
    private void ResizeBottom_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.South, e); }
    
    private void ResizeBottomRight_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.SouthEast, e); }

    private void ResizeLeft_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.West, e); }
    
    private void ResizeBottomLeft_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.SouthWest, e); }

    private async void ComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is InterfejsViewModel vm)
        {
            // JEŚLI menu modułów jest ukryte (czyli jesteśmy w Menu Głównym), 
            // ignorujemy zmianę indeksu, żeby nie wywoływać zapisu na starcie.
            if (!vm.IsModuleMenuVisible) return;

            // Jeśli projekt jest niezapisany
            if (string.IsNullOrWhiteSpace(vm.NazwaProjektu) || vm.NazwaProjektu.Trim().Equals("Niezapisany projekt", System.StringComparison.OrdinalIgnoreCase))
            {
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Zapisz projekt przed kontynuowaniem",
                    DefaultExtension = "txt",
                    SuggestedFileName = "MójProjekt"
                });

                if (file != null)
                {
                    vm.NazwaProjektu = file.Path.LocalPath;
                }
                else
                {
                    // Jeśli użytkownik anulował zapis, możemy np. cofnąć go z powrotem do menu
                    vm.WrocDoMenu();
                    return;
                }
            }

            // Wywołujemy zmianę modułu na podstawie wybranego indeksu
            if (sender is ComboBox cb && cb.SelectedIndex != -1)
            {
                vm.ChangeModule(cb.SelectedIndex);
            }
        }
    }
}