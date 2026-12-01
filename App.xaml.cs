using System.Windows;
using System.Windows.Data;

namespace HorizonLoader;

public sealed class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is bool b && !b ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is Visibility v && v == Visibility.Collapsed;
}

public partial class App : Application
{
}
