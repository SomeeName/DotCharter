using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace DotCharter.UI.Converters;

/// <summary>A pixel count from a view model as a fixed row or column size (the view models hold no Avalonia layout types).</summary>
public sealed class PixelsToGridLengthConverter : IValueConverter
{
    public static readonly PixelsToGridLengthConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is IConvertible number ? new GridLength(number.ToDouble(CultureInfo.InvariantCulture)) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
