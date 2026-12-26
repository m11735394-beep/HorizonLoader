using System.Windows;
using System.Windows.Threading;
using HorizonLoader.Services;
using HorizonLoader.ViewModels;

namespace HorizonLoader;

public partial class App : Application
{
    private SplashWindow? _splashWindow;
    private bool _startupCompleted;

    public App()
    {
        RegisterGlobalExceptionHandlers();

        try
        {
            InitializeComponent();
        }
        catch (Exception ex)
        {
            var path = CrashLogger.Write(ex, "App constructor / InitializeComponent");
            ShowCrashDialog(ex, path);
            Environment.ExitCode = -1;
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            NormalizeWorkingDirectory();

            var recovery = StartupRecoveryService.PrepareSafeStartup();
            foreach (var warning in recovery.Warnings)
                System.Diagnostics.Trace.TraceWarning("HorizonLoader startup recovery: " + warning);

            _splashWindow = new SplashWindow();
            _splashWindow.Show();

            Dispatcher.BeginInvoke(
                DispatcherPriority.ApplicationIdle,
                new Action(StartMainWindowSafely));
        }
        catch (Exception ex)
        {
            HandleStartupFailure(ex, "App.OnStartup");
        }
    }

    private void StartMainWindowSafely()
    {
        if (_startupCompleted)
            return;

        try
        {
            var viewModel = new MainViewModel();
            var window = new MainWindow(viewModel);

            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;

            window.Show();
            window.Activate();
            window.Focus();

            _startupCompleted = true;
            CloseSplash();
        }
        catch (Exception ex)
        {
            HandleStartupFailure(ex, "Creating MainWindow/MainViewModel");
        }
    }

    private static void NormalizeWorkingDirectory()
    {
        try
        {
            var baseDirectory = AppContext.BaseDirectory;
            if (!string.IsNullOrWhiteSpace(baseDirectory) && Directory.Exists(baseDirectory))
                Environment.CurrentDirectory = baseDirectory;
        }
        catch
        {
            // The process can still run with the inherited working directory.
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var path = CrashLogger.Write(
                e.Exception,
                "DispatcherUnhandledException",
                $"Handled on UI thread: {e.Dispatcher?.Thread?.ManagedThreadId}");
            e.Handled = true;
            ShowCrashDialog(e.Exception, path);
        }
        catch
        {
            e.Handled = true;
        }
    }

    private void OnUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        try
        {
            if (e.ExceptionObject is Exception exception)
            {
                var path = CrashLogger.Write(
                    exception,
                    "AppDomain.CurrentDomain.UnhandledException",
                    $"IsTerminating={e.IsTerminating}");
                if (!e.IsTerminating)
                    ShowCrashDialog(exception, path);
            }
            else
            {
                var exception = new Exception(Convert.ToString(e.ExceptionObject));
                var path = CrashLogger.Write(
                    exception,
                    "AppDomain.CurrentDomain.UnhandledException",
                    $"IsTerminating={e.IsTerminating}");
                if (!e.IsTerminating)
                    ShowCrashDialog(exception, path);
            }
        }
        catch
        {
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        try
        {
            CrashLogger.Write(
                e.Exception,
                "TaskScheduler.UnobservedTaskException",
                "The exception was marked observed so the finalizer thread cannot terminate the process.");
            e.SetObserved();
        }
        catch
        {
            try { e.SetObserved(); } catch { }
        }
    }

    private void HandleStartupFailure(Exception exception, string source)
    {
        try
        {
            var path = CrashLogger.Write(exception, source);
            CloseSplash();
            ShowCrashDialog(exception, path);
        }
        finally
        {
            try
            {
                Shutdown(-1);
            }
            catch
            {
                Environment.ExitCode = -1;
            }
        }
    }

    private void ShowCrashDialog(Exception exception, string logPath)
    {
        try
        {
            var message =
                "HorizonLoader не зміг продовжити запуск." +
                Environment.NewLine + Environment.NewLine +
                exception.GetBaseException().Message +
                Environment.NewLine + Environment.NewLine +
                "Повний звіт збережено у:" +
                Environment.NewLine +
                logPath +
                Environment.NewLine + Environment.NewLine +
                "Після перезапуску пошкоджені налаштування та кеш обробляються у Safe Mode автоматично.";

            MessageBox.Show(
                message,
                "HorizonLoader — помилка запуску",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
        }
    }

    private void CloseSplash()
    {
        try
        {
            var splash = _splashWindow;
            _splashWindow = null;
            splash?.Close();
        }
        catch
        {
        }
    }
}
