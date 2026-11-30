using Avalonia.Controls;
using GeoAPP.ViewModels;

namespace GeoAPP.Views;

public partial class Modelowanie3DView : UserControl
{
    public Modelowanie3DView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => WireVm();
        Loaded += (_, _) => WireVm();
    }

    private Modelowanie3DViewModel? Vm => DataContext as Modelowanie3DViewModel;

    private void WireVm()
    {
        if (Vm is null) return;
        Vm.GetEngine = () => Viewport.Engine;
        Vm.RequestViewportRefresh = () =>
        {
            Viewport.InvalidateCloud();
            Viewport.InvalidateVisual();
        };
        Viewport.OverlayText = "Modelowanie 3D — LOD/frustum";
    }
}
