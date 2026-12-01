using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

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
    private static int _crashDialogShown;

    public App()
    {
        // Register before InitializeComponent/StartupUri processing so failures during
        // MainWindow creation are not lost before the first window becomes visible.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            base.OnStartup(e);

            // Create the first window explicitly. This keeps XAML/resource-loading
            // exceptions inside this try/catch instead of letting StartupUri fail silently.
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            ReportException("Application startup / MainWindow initialization", ex);
            Shutdown(-1);
        }
    }

    private void OnDispatcherUnhandledException(
        object sender,
        DispatcherUnhandledExceptionEventArgs e)
    {
        ReportException("DispatcherUnhandledException", e.Exception);

        // The user gets a visible error and a crash log instead of a silent exit.
        e.Handled = true;
    }

    private static void OnDomainUnhandledException(
        object sender,
        UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception
            ?? new Exception(e.ExceptionObject?.ToString() ?? "Unknown non-Exception failure.");

        ReportException(
            $"AppDomain.UnhandledException (IsTerminating={e.IsTerminating})",
            exception);
    }

    private static void OnUnobservedTaskException(
        object? sender,
        UnobservedTaskExceptionEventArgs e)
    {
        ReportException("TaskScheduler.UnobservedTaskException", e.Exception);
        e.SetObserved();
    }

    private static void ReportException(string source, Exception exception)
    {
        var timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz");
        var logEntry = new StringBuilder()
            .AppendLine($"[{timestamp}] {source}")
            .AppendLine(exception.ToString())
            .AppendLine(new string('-', 80))
            .ToString();

        string? logPath = null;

        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var logDirectory = string.IsNullOrWhiteSpace(localAppData)
                ? Path.GetTempPath()
                : Path.Combine(localAppData, "HorizonLoader");

            Directory.CreateDirectory(logDirectory);
            logPath = Path.Combine(logDirectory, "crash.log");
            File.AppendAllText(logPath, logEntry, Encoding.UTF8);
        }
        catch
        {
            try
            {
                logPath = Path.Combine(Path.GetTempPath(), "HorizonLoader-crash.log");
                File.AppendAllText(logPath, logEntry, Encoding.UTF8);
            }
            catch
            {
                logPath = null;
            }
        }

        if (Interlocked.Exchange(ref _crashDialogShown, 1) != 0)
            return;

        try
        {
            var logLocation = logPath is null
                ? "The crash log could not be written."
                : $"Crash log: {logPath}";

            MessageBox.Show(
                $"{source}\n\n{exception.GetType().Name}: {exception.Message}\n\n{logLocation}",
                "HorizonLoader — startup/runtime error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // Never allow the diagnostics UI itself to cause another crash.
        }
    }
}
