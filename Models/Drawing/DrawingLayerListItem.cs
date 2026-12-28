using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoAPP.Models.Drawing;

public partial class DrawingLayerListItem : ObservableObject
{
    public DrawingLayer Layer { get; }

    public DrawingLayerListItem(DrawingLayer layer)
    {
        Layer = layer;
    }

    public string Id => Layer.Id;
    public string Name
    {
        get => Layer.Name;
        set
        {
            if (Layer.Name == value) return;
            Layer.Name = value;
            OnPropertyChanged();
        }
    }

    public bool IsVisible
    {
        get => Layer.IsVisible;
        set
        {
            if (Layer.IsVisible == value) return;
            Layer.IsVisible = value;
            OnPropertyChanged();
        }
    }

    public bool IsLocked
    {
        get => Layer.IsLocked;
        set
        {
            if (Layer.IsLocked == value) return;
            Layer.IsLocked = value;
            OnPropertyChanged();
        }
    }

    public string GeometryLabel
    {
        get
        {
            string geom = Layer.GeometryKind switch
            {
                DrawingGeometryKind.Point => "Punktowa",
                DrawingGeometryKind.Line => "Liniowa",
                DrawingGeometryKind.Area => "Powierzchniowa",
                _ => "Mieszana"
            };
            string? db = Layer.GmlDatabase switch
            {
                GmlDatabaseKind.Bdot => "BDOT",
                GmlDatabaseKind.Gesut => "GESUT",
                GmlDatabaseKind.Egib => "EGiB",
                GmlDatabaseKind.Dzialki => "działki",
                GmlDatabaseKind.Custom => Layer.AllowsFreeGeometry ? "szkic" : null,
                _ => null
            };
            return db is null ? geom : $"{geom} · {db}";
        }
    }

    public string? GroupName => Layer.GroupName;
    public string StrokeColor
    {
        get => Layer.Style.StrokeColor;
        set
        {
            Layer.Style.StrokeColor = value;
            OnPropertyChanged();
        }
    }

    public double StrokeWidth
    {
        get => Layer.Style.StrokeWidth;
        set
        {
            Layer.Style.StrokeWidth = value;
            OnPropertyChanged();
        }
    }

    public bool FillEnabled
    {
        get => Layer.Style.FillEnabled;
        set
        {
            Layer.Style.FillEnabled = value;
            OnPropertyChanged();
        }
    }

    public string FillColor
    {
        get => Layer.Style.FillColor;
        set
        {
            Layer.Style.FillColor = value;
            OnPropertyChanged();
        }
    }

    public string Symbol
    {
        get => Layer.Style.Symbol;
        set
        {
            Layer.Style.Symbol = value;
            OnPropertyChanged();
        }
    }

    public double Opacity
    {
        get => Layer.Opacity;
        set
        {
            double clamped = Math.Clamp(value, 0, 1);
            if (Math.Abs(Layer.Opacity - clamped) < 1e-9) return;
            Layer.Opacity = clamped;
            OnPropertyChanged();
        }
    }

    public bool IsProjectPointsLayer => Layer.IsProjectPointsLayer;
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    private bool _isSelected;
}
