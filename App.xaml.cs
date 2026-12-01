using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace HorizonLoader;

public sealed class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var boolValue = value is bool b && b;
        var inverted = !boolValue;

        if (targetType == typeof(Visibility))
            return inverted ? Visibility.Visible : Visibility.Collapsed;

        if (targetType == typeof(bool))
            return inverted;

        return inverted;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (targetType == typeof(bool))
        {
            if (value is Visibility visibility)
                return visibility != Visibility.Visible;

            if (value is bool boolValue)
                return !boolValue;
        }

        return Binding.DoNothing;
    }
}

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.Default;
        base.OnStartup(e);
    }
}
