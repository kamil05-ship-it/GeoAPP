using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace GeoAPP.Views;

public partial class Interfejs : Window
{
    public Interfejs()
    {
        InitializeComponent();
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
}