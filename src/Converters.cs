using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Minzero;

/// true → Visible; with the parameter "not", the other way round.
public class BoolVis : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        var on = value is bool b && b;
        if (parameter as string == "not") on = !on;
        return on ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
