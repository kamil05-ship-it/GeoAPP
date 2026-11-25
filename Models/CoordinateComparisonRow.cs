using Avalonia.Media;

namespace GeoAPP.Models;

public sealed record CoordinateComparisonRow(
    string Field,
    string FirstValue,
    string SecondValue,
    string Difference,
    IBrush DifferenceBrush);
