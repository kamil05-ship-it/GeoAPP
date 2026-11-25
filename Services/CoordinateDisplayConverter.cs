using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace GeoAPP.Services;

public sealed class CoordinateDisplayConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string coordinate ? LocalizationService.FormatCoordinate(coordinate) : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value;
}
