using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace GeoAPP.Views.Controls;

public enum IntersectionSchemeKind
{
    Distance,
    Angular,
    DistanceAngle
}

/// <summary>
/// Shows a scheme illustration for a wcięcie dialog.
/// Images live in Assets/IntersectionSchemes/ and can be replaced in place (same filenames).
/// </summary>
public partial class IntersectionSchemeDiagram : UserControl
{
    public const string AssetFolder = "avares://GeoAPP/Assets/IntersectionSchemes/";

    public static readonly StyledProperty<IntersectionSchemeKind> SchemeProperty =
        AvaloniaProperty.Register<IntersectionSchemeDiagram, IntersectionSchemeKind>(
            nameof(Scheme),
            IntersectionSchemeKind.Distance);

    public IntersectionSchemeKind Scheme
    {
        get => GetValue(SchemeProperty);
        set => SetValue(SchemeProperty, value);
    }

    public IntersectionSchemeDiagram()
    {
        InitializeComponent();
        ApplyScheme(Scheme);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SchemeProperty)
            ApplyScheme((IntersectionSchemeKind)change.NewValue!);
    }

    private void ApplyScheme(IntersectionSchemeKind kind)
    {
        if (SchemeImage is null || CaptionText is null)
            return;

        var (fileName, caption) = kind switch
        {
            IntersectionSchemeKind.Distance => (
                "wciecie-liniowe.png",
                "Schemat: punkt P leży w przecięciu okręgów o promieniach dA (od A) i dB (od B)."),
            IntersectionSchemeKind.Angular => (
                "wciecie-katowe.png",
                "Schemat: punkt P tworzy z bazą AB kąty α przy A oraz β przy B."),
            IntersectionSchemeKind.DistanceAngle => (
                "wciecie-liniowo-katowe.png",
                "Schemat: punkt P wyznaczany odległością d i kątem α względem bazy A→B."),
            _ => ("wciecie-liniowe.png", "")
        };

        CaptionText.Text = caption;
        SchemeImage.Source = LoadBitmap(AssetFolder + fileName);
    }

    private static Bitmap? LoadBitmap(string uri)
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(uri));
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }
}
