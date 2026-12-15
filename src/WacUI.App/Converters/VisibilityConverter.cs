using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WacUI.Converters;

/// <summary>
/// Visible for true / a non-empty string / any non-null object, Collapsed otherwise.
/// ConverterParameter "Invert" swaps the result.
/// </summary>
public sealed class VisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var visible = value switch
        {
            bool b => b,
            string s => s.Length > 0,
            int i => i != 0,
            null => false,
            _ => true,
        };

        if (parameter is "Invert")
        {
            visible = !visible;
        }

        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
