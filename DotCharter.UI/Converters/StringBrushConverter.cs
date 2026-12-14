using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using DotCharter.UI.Controls.Themes;

namespace DotCharter.UI.Converters;

/// <summary>A string's colour from its index (lowest string 0) and the arrangement's colour layout, for text that names a string.</summary>
public sealed class StringBrushConverter : IMultiValueConverter
{
    public static readonly StringBrushConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [int index, Core.Fretboard.StringColorLayout layout] ? ChartTheme.StringBrushFor(index, layout) : Brushes.Transparent;
}
