using System.IO;
using System.Windows;
using System.Windows.Threading;
using HorizonLoader.Services;
using HorizonLoader.ViewModels;

namespace HorizonLoader;

public partial class App : Application
{
    private SplashWindow? _splashWindow;
    private bool _startupCompleted;
    private bool _initializationFailed;
    private bool _crashDialogShown;

    public App()
    {
        RegisterGlobalExceptionHandlers();

        try
        {
            InitializeComponent();
        }
        catch (Exception ex)
        {
            _initializationFailed = true;
            HandleFatalException(ex, "App constructor / InitializeComponent");
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            base.OnStartup(e);

            if (_initializationFailed)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(-1);
                return;
            }

            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            NormalizeWorkingDirectory();

            var recovery = StartupRecoveryService.PrepareSafeStartup();
            foreach (var warning in recovery.Warnings)
            {
                System.Diagnostics.Trace.TraceWarning(
                    "HorizonLoader startup recovery: " + warning);
            }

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

            if (IsStartupSmokeTestEnabled())
                _ = RunStartupSmokeTestAsync(window);
        }
        catch (Exception ex)
        {
            HandleStartupFailure(
                ex,
                "Creating MainWindow/MainViewModel");
        }
    }

    private static bool IsStartupSmokeTestEnabled() =>
        string.Equals(
            Environment.GetEnvironmentVariable("HORIZON_LOADER_STARTUP_SMOKE"),
            "1",
            StringComparison.Ordinal);

    private async Task RunStartupSmokeTestAsync(MainWindow window)
    {
        try
        {
            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(12));

            var initializationMethod = window.GetType().GetMethod(
                "InitializeBeforeDisplayAsync",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic);

            if (initializationMethod is null)
                throw new MissingMethodException(
                    "MainWindow.InitializeBeforeDisplayAsync was not found.");

            var initializationResult = initializationMethod.Invoke(window, null) as Task
                ?? Task.CompletedTask;

            await initializationResult
                .WaitAsync(timeout.Token)
                .ConfigureAwait(true);

            if (Dispatcher.HasShutdownStarted)
                return;

            Shutdown(0);
        }
        catch (OperationCanceledException)
        {
            var exception = new TimeoutException(
                "HorizonLoader startup smoke test exceeded the 12-second initialization budget.");

            var path = CrashLogger.Write(
                exception,
                "HORIZON_LOADER_STARTUP_SMOKE");

            CloseSplash();
            Environment.ExitCode = 1;
            System.Diagnostics.Trace.TraceError(
                "HorizonLoader startup smoke test timed out. Log: " + path);
            Shutdown(1);
        }
        catch (Exception ex)
        {
            var path = CrashLogger.Write(
                ex,
                "HORIZON_LOADER_STARTUP_SMOKE");

            CloseSplash();
            ShowCrashDialog(ex, path);
            Environment.ExitCode = 1;
            Shutdown(1);
        }
    }

    private static void NormalizeWorkingDirectory()
    {
        try
        {
            var baseDirectory = AppContext.BaseDirectory;

            if (!string.IsNullOrWhiteSpace(baseDirectory) &&
                Directory.Exists(baseDirectory))
            {
                Environment.CurrentDirectory = baseDirectory;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning(
                "HorizonLoader: could not normalize the working directory: " +
                ex.GetBaseException().Message);
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(
        object sender,
        DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var path = CrashLogger.Write(
                e.Exception,
                "DispatcherUnhandledException",
                $"Handled on UI thread: {e.Dispatcher?.Thread?.ManagedThreadId}");

            e.Handled = true;

            if (!_startupCompleted)
            {
                HandleStartupFailure(
                    e.Exception,
                    "DispatcherUnhandledException during startup",
                    path);
                return;
            }

            ShowCrashDialog(e.Exception, path);
        }
        catch
        {
            e.Handled = true;
        }
    }

    private void OnUnhandledException(
        object? sender,
        UnhandledExceptionEventArgs e)
    {
        try
        {
            var exception = e.ExceptionObject as Exception ??
                            new Exception(
                                Convert.ToString(e.ExceptionObject) ??
                                "Unknown unhandled exception.");

            var path = CrashLogger.Write(
                exception,
                "AppDomain.CurrentDomain.UnhandledException",
                $"IsTerminating={e.IsTerminating}");

            ShowCrashDialog(exception, path);
        }
        catch
        {
        }
    }

    private void OnUnobservedTaskException(
        object? sender,
        UnobservedTaskExceptionEventArgs e)
    {
        try
        {
            var path = CrashLogger.Write(
                e.Exception,
                "TaskScheduler.UnobservedTaskException",
                "The exception was marked observed so the finalizer thread cannot terminate the process.");

            e.SetObserved();

            // Do not perform arbitrary WPF work on the finalizer thread.
            if (!Dispatcher.HasShutdownStarted)
            {
                _ = Dispatcher.BeginInvoke(
                    DispatcherPriority.ApplicationIdle,
                    new Action(() =>
                    {
                        try
                        {
                            ShowCrashDialog(e.Exception, path);
                        }
                        catch
                        {
                        }
                    }));
            }
        }
        catch
        {
            try { e.SetObserved(); } catch { }
        }
    }

    private void HandleStartupFailure(
        Exception exception,
        string source,
        string? existingLogPath = null)
    {
        try
        {
            var path = existingLogPath ?? CrashLogger.Write(exception, source);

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

    private void HandleFatalException(Exception exception, string source)
    {
        var path = CrashLogger.Write(exception, source);
        ShowCrashDialog(exception, path);

        try
        {
            Environment.ExitCode = -1;
        }
        catch
        {
        }
    }

    private void ShowCrashDialog(Exception exception, string logPath)
    {
        if (_crashDialogShown)
            return;

        _crashDialogShown = true;

        try
        {
            var message =
                "HorizonLoader не зміг продовжити роботу." +
                Environment.NewLine + Environment.NewLine +
                exception.GetBaseException().Message +
                Environment.NewLine + Environment.NewLine +
                "Повний звіт збережено у:" +
                Environment.NewLine +
                logPath +
                Environment.NewLine + Environment.NewLine +
                "Пошкоджені налаштування, каталог і кеш обробляються у Safe Mode автоматично.";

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
