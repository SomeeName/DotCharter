using System.Globalization;
using Avalonia.Data.Converters;

namespace DotCharter.UI.Converters;

/// <summary>True when a bound enum value's name is the <c>ConverterParameter</c> ("Bend"): lights the option that holds it.</summary>
public sealed class EnumNameEqualsConverter : IValueConverter
{
    public static readonly EnumNameEqualsConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Enum e && string.Equals(e.ToString(), parameter as string, StringComparison.Ordinal);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
