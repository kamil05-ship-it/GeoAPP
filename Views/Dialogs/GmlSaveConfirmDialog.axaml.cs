using Avalonia.Controls;
using Avalonia.Interactivity;

namespace GeoAPP.Views.Dialogs;

public partial class GmlSaveConfirmDialog : Window
{
    public bool ShouldSave { get; private set; }

    public GmlSaveConfirmDialog()
    {
        InitializeComponent();
        MessageText.Text = "Zakończyć rysowanie i zapisać obiekt GML?";
    }

    public GmlSaveConfirmDialog(string message) : this()
    {
        MessageText.Text = message;
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        ShouldSave = true;
        Close(true);
    }

    private void Discard_Click(object? sender, RoutedEventArgs e)
    {
        ShouldSave = false;
        Close(false);
    }
}
