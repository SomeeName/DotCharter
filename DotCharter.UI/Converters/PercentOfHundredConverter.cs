using System.Globalization;
using Avalonia.Data.Converters;

namespace DotCharter.UI.Converters;

/// <summary>
/// A whole-number percent (0 to 100, the click volumes) as the same text the level rows get from
/// <c>{0:P0}</c>: one formatter, so "100%" and "100 %" are decided by the culture alone.
/// </summary>
public sealed class PercentOfHundredConverter : IValueConverter
{
    public static readonly PercentOfHundredConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is IConvertible number ? (number.ToDouble(CultureInfo.InvariantCulture) / 100.0).ToString("P0", culture) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
