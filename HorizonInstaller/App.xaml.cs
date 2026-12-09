using System.Reflection;
using System.Windows;

namespace HorizonInstaller;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args ?? Array.Empty<string>();

        if (HasSwitch(args, "--verify-web-installer"))
        {
            var ok = InstallerServices.VerifyWebInstaller();
            Shutdown(ok ? 0 : 2);
            return;
        }

        var uninstall = HasSwitch(args, "--uninstall");
        var window = new InstallerWindow(uninstall);
        MainWindow = window;
        window.Show();
    }

    private static bool HasSwitch(IEnumerable<string> args, string value) =>
        args.Any(arg => string.Equals(arg.Trim(), value, StringComparison.OrdinalIgnoreCase));
}