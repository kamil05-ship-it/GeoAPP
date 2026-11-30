using CommunityToolkit.Mvvm.ComponentModel;
using GeoAPP.Models.Drone;

namespace GeoAPP.ViewModels;

public partial class DroneGcpItem : ObservableObject
{
    public DroneGcp Model { get; }

    public DroneGcpItem(DroneGcp model)
    {
        Model = model;
        Refresh();
    }

    [ObservableProperty] private string _id = "";
    [ObservableProperty] private string _coordsLabel = "";
    [ObservableProperty] private string _roleLabel = "";
    [ObservableProperty] private string _obsLabel = "";
    [ObservableProperty] private bool _isCheckPoint;
    [ObservableProperty] private bool _isSelected;

    partial void OnIsCheckPointChanged(bool value)
    {
        Model.IsCheckPoint = value;
        RoleLabel = value ? "CHECK" : "CTRL";
    }

    public void Refresh()
    {
        Id = Model.Id;
        IsCheckPoint = Model.IsCheckPoint;
        RoleLabel = Model.IsCheckPoint ? "CHECK" : "CTRL";
        CoordsLabel =
            $"X={Model.GeoX:F3} Y={Model.GeoY:F3} Z={Model.GeoZ:F3}"
            + (Model.LocalX is not null
                ? $" · loc=({Model.LocalX:F2},{Model.LocalY:F2},{Model.LocalZ:F2})"
                : " · loc=?");
        ObsLabel = $"obs={Model.Observations.Count}";
    }
}
