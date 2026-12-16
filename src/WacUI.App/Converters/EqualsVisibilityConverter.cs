using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WacUI.Converters;

/// <summary>Visible when the value (an enum, for instance) reads as ConverterParameter, Collapsed otherwise.</summary>
public sealed class EqualsVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter as string, StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
