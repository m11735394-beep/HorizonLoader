using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using System.Windows.Data;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Markup;
using System.Windows.Threading;
using HorizonLoader.Services;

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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        SplashWindow? splash = null;
        try
        {
            splash = new SplashWindow();
            MainWindow = splash;
            splash.Show();

            // Build the main window and load local settings/catalog state while
            // the compact splash remains visible. The splash has a 1.2 s minimum.
            var startupViewModel = new ViewModels.MainViewModel();
            var window = new MainWindow(startupViewModel);
            _ = startupViewModel.CheckForLauncherUpdateInBackgroundAsync(force: true);
            _ = startupViewModel.RefreshSteamPlayersInBackgroundAsync();
            var initialization = window.InitializeBeforeDisplayAsync();
            await Task.WhenAll(initialization, Task.Delay(TimeSpan.FromMilliseconds(1200)));

            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Opacity = 0;
            window.Show();

            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.25))
            {
                FillBehavior = FillBehavior.HoldEnd,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            window.BeginAnimation(Window.OpacityProperty, fadeIn);

            await Task.Delay(260);
            if (splash.IsVisible)
                splash.Close();
        }
        catch (Exception ex)
        {
            try
            {
                if (splash?.IsVisible == true)
                    splash.Close();
            }
            catch { }

            ReportException("Application startup / MainWindow initialization", ex);
            await ShowEmergencyRecoveryAsync(ex);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (MainWindow?.DataContext is ViewModels.MainViewModel viewModel)
            viewModel.Dispose();

        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(
        object sender,
        DispatcherUnhandledExceptionEventArgs e)
    {
        ReportException("DispatcherUnhandledException", e.Exception);
        e.Handled = true;
        ShowEmergencyRecoveryDialog(e.Exception);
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
        try
        {
            if (Current.Dispatcher.HasShutdownStarted) return;
            Current.Dispatcher.BeginInvoke(new Action(() => ShowEmergencyRecoveryDialog(exception)));
        }
        catch { }
    }

    private static void OnUnobservedTaskException(
        object? sender,
        UnobservedTaskExceptionEventArgs e)
    {
        ReportException("TaskScheduler.UnobservedTaskException", e.Exception);
        e.SetObserved();
    }

    private static void ShowEmergencyRecoveryDialog(Exception exception)
    {
        try
        {
            if (Interlocked.CompareExchange(ref _crashDialogShown, 1, 0) != 0) return;
            new EmergencyRecoveryWindow(exception).ShowDialog();
        }
        catch { }
    }

    private static async Task ShowEmergencyRecoveryAsync(Exception exception)
    {
        if (Interlocked.CompareExchange(ref _crashDialogShown, 1, 0) != 0) return;
        try
        {
            var dialog = new EmergencyRecoveryWindow(exception);
            dialog.ShowDialog();
            await dialog.Completion;
        }
        catch { }
    }

    private static void ReportException(string source, Exception exception)
    {
        var timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz");
        var logBuilder = new StringBuilder()
            .AppendLine($"[{timestamp}] {source}")
            .AppendLine("=== FULL EXCEPTION ===")
            .AppendLine(exception.ToString());

        if (exception is XamlParseException xamlException)
        {
            logBuilder
                .AppendLine("=== XAML LOCATION ===")
                .AppendLine($"LineNumber: {xamlException.LineNumber}")
                .AppendLine($"LinePosition: {xamlException.LinePosition}")
                .AppendLine($"Message: {xamlException.Message}");
        }

        var innerIndex = 0;
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            innerIndex++;
            logBuilder
                .AppendLine($"=== INNER EXCEPTION {innerIndex} ===")
                .AppendLine(inner.ToString());
        }

        var logEntry = logBuilder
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

        // Logging must not claim the one-shot guard used by the recovery dialog.
        _ = logPath;
    }
}

internal sealed class EmergencyRecoveryWindow : Window
{
    private readonly TextBlock _status;
    private readonly Button _recover;
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Completion => _completion.Task;

    public EmergencyRecoveryWindow(Exception exception)
    {
        Title = "HorizonLoader — Emergency Crash Recovery";
        Width = 620;
        Height = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(11, 13, 18));
        Foreground = Brushes.White;
        ShowInTaskbar = true;

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock
        {
            Text = "HorizonLoader не зміг безпечно запуститися.",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11))
        });
        root.Children.Add(new TextBlock
        {
            Text = $"{exception.GetType().Name}: {exception.Message}",
            Margin = new Thickness(0, 12, 0, 4),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.White
        });
        root.Children.Add(new TextBlock
        {
            Text = "Можна завантажити останній офіційний реліз HorizonLoader і замінити файли через Windows Robocopy.",
            Margin = new Thickness(0, 0, 0, 14),
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(174, 183, 199))
        });
        _status = new TextBlock
        {
            Text = "Оберіть дію.",
            Margin = new Thickness(0, 0, 0, 14),
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36))
        };
        root.Children.Add(_status);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _recover = new Button { Content = "Перевірити та встановити екстрене оновлення", Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 0, 8, 0) };
        _recover.Click += Recover_Click;
        var close = new Button { Content = "ОК (Закрити)", Padding = new Thickness(14, 9, 14, 9) };
        close.Click += (_, _) => { _completion.TrySetResult(false); Close(); };
        buttons.Children.Add(_recover);
        buttons.Children.Add(close);
        root.Children.Add(buttons);
        Content = root;
    }

    private async void Recover_Click(object sender, RoutedEventArgs e)
    {
        _recover.IsEnabled = false;
        _status.Text = "Перевіряю останній офіційний реліз GitHub...";
        try
        {
            var service = new ModService();
            var update = await service.CheckForLauncherUpdateAsync();
            if (!update.IsUpdateAvailable)
            {
                _status.Text = $"Оновлення не потрібне. Поточна версія: {update.CurrentVersion}";
                _recover.IsEnabled = true;
                return;
            }

            _status.Text = $"Завантажую {update.LatestVersion}...";
            var staging = await service.DownloadAndStageLauncherUpdateAsync(update);
            service.StartRobocopyLauncherUpdate(staging);
            _status.Text = "Файли скопійовано. HorizonLoader автоматично перезапускається з оновленої папки.";
            _completion.TrySetResult(true);
            await Task.Delay(500);
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = $"Екстрене оновлення не вдалося: {ex.Message}";
            _recover.IsEnabled = true;
        }
    }
}
