using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoAPP.Models.PointCloud;

/// <summary>Przełącznik widoczności klasy ASPRS w trybie kolorowania „Klasyfikacja”.</summary>
public partial class ClassVisibilityItem : ObservableObject
{
    public byte Code { get; }
    public string Name { get; }
    public byte R { get; }
    public byte G { get; }
    public byte B { get; }

    [ObservableProperty] private bool _isVisible = true;

    public ClassVisibilityItem(ClassificationPaletteItem palette)
    {
        Code = palette.Code;
        Name = palette.Name;
        R = palette.R;
        G = palette.G;
        B = palette.B;
    }

    public string SwatchHex => $"#{R:X2}{G:X2}{B:X2}";
}
