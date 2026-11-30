using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GeoAPP.Models.Analysis;

/// <summary>Wiersz tabeli wyników analiz przestrzennych.</summary>
public sealed class AnalysisResultRow : INotifyPropertyChanged
{
    private bool _isHighlighted;

    public string Category { get; init; } = "";
    public string Name { get; init; } = "";
    public string Value { get; init; } = "";
    public string Unit { get; init; } = "";
    public string Details { get; init; } = "";
    public string? EntityId { get; init; }
    public string? ParcelId { get; init; }
    public string? PointNumber { get; init; }
    public double? NumericValue { get; init; }

    public bool IsHighlighted
    {
        get => _isHighlighted;
        set
        {
            if (_isHighlighted == value) return;
            _isHighlighted = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
