using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace HorizonLoader;

public sealed class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var b = value is bool x && x;
        var v = !b;
        if (targetType == typeof(Visibility)) return v ? Visibility.Visible : Visibility.Collapsed;
        if (targetType == typeof(bool)) return v;
        return v;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (targetType == typeof(bool))
        {
            if (value is Visibility visibility) return visibility != Visibility.Visible;
            if (value is bool b) return !b;
        }
        return Binding.DoNothing;
    }
}

public sealed class SectionVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.Default;
        base.OnStartup(e);
    }
}