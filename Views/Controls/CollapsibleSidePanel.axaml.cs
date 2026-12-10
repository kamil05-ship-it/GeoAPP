using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace GeoAPP.Views.Controls;

/// <summary>
/// Shared right-hand status / info strip: vertical ScrollViewer + one-icon collapse/expand.
/// Used by Skanery, Modelowanie 3D, Drony, Analizy, Rysowanie.
/// Put children in <c>CollapsibleSidePanel.Body</c> (Avalonia 12 has no ContentPropertyAttribute).
/// </summary>
public partial class CollapsibleSidePanel : UserControl
{
    public const double DefaultExpandedWidth = 300;
    public const double DefaultCollapsedWidth = 32;

    public static readonly StyledProperty<object?> BodyProperty =
        AvaloniaProperty.Register<CollapsibleSidePanel, object?>(nameof(Body));

    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<CollapsibleSidePanel, string>(nameof(Title), "Status");

    public static readonly StyledProperty<bool> IsCollapsedProperty =
        AvaloniaProperty.Register<CollapsibleSidePanel, bool>(nameof(IsCollapsed));

    public static readonly StyledProperty<double> ExpandedWidthProperty =
        AvaloniaProperty.Register<CollapsibleSidePanel, double>(nameof(ExpandedWidth), DefaultExpandedWidth);

    public static readonly StyledProperty<double> CollapsedWidthProperty =
        AvaloniaProperty.Register<CollapsibleSidePanel, double>(nameof(CollapsedWidth), DefaultCollapsedWidth);

    public static readonly StyledProperty<IBrush?> PanelBackgroundProperty =
        AvaloniaProperty.Register<CollapsibleSidePanel, IBrush?>(nameof(PanelBackground));

    public object? Body
    {
        get => GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public bool IsCollapsed
    {
        get => GetValue(IsCollapsedProperty);
        set => SetValue(IsCollapsedProperty, value);
    }

    public double ExpandedWidth
    {
        get => GetValue(ExpandedWidthProperty);
        set => SetValue(ExpandedWidthProperty, value);
    }

    public double CollapsedWidth
    {
        get => GetValue(CollapsedWidthProperty);
        set => SetValue(CollapsedWidthProperty, value);
    }

    public IBrush? PanelBackground
    {
        get => GetValue(PanelBackgroundProperty);
        set => SetValue(PanelBackgroundProperty, value);
    }

    public CollapsibleSidePanel()
    {
        InitializeComponent();
        BodyProperty.Changed.AddClassHandler<CollapsibleSidePanel>((o, e) => o.OnBodyChanged(e));
        TitleProperty.Changed.AddClassHandler<CollapsibleSidePanel>((o, _) => o.ApplyChrome());
        IsCollapsedProperty.Changed.AddClassHandler<CollapsibleSidePanel>((o, _) => o.ApplyCollapsedState());
        ExpandedWidthProperty.Changed.AddClassHandler<CollapsibleSidePanel>((o, _) => o.ApplyCollapsedState());
        CollapsedWidthProperty.Changed.AddClassHandler<CollapsibleSidePanel>((o, _) => o.ApplyCollapsedState());
        PanelBackgroundProperty.Changed.AddClassHandler<CollapsibleSidePanel>((o, _) => o.ApplyChrome());
        Loaded += (_, _) =>
        {
            ApplyChrome();
            ApplyCollapsedState();
            SyncBody();
        };
    }

    private void OnBodyChanged(AvaloniaPropertyChangedEventArgs e) => SyncBody();

    private void SyncBody()
    {
        if (BodyHost is not null)
            BodyHost.Content = Body;
    }

    private void ApplyChrome()
    {
        if (TitleText is not null)
            TitleText.Text = Title;
        if (RootBorder is not null && PanelBackground is not null)
            RootBorder.Background = PanelBackground;
    }

    private void ApplyCollapsedState()
    {
        bool collapsed = IsCollapsed;
        Width = collapsed ? CollapsedWidth : ExpandedWidth;
        MinWidth = Width;
        MaxWidth = Width;

        if (ExpandedRoot is not null)
            ExpandedRoot.IsVisible = !collapsed;
        if (CollapsedRoot is not null)
            CollapsedRoot.IsVisible = collapsed;

        if (CollapseButton is not null)
            ToolTip.SetTip(CollapseButton, collapsed ? "Rozwiń panel statusu" : "Zwiń panel statusu");
        if (ExpandButton is not null)
            ToolTip.SetTip(ExpandButton, "Rozwiń panel statusu");
    }

    private void Toggle_Click(object? sender, RoutedEventArgs e)
    {
        IsCollapsed = !IsCollapsed;
    }
}
