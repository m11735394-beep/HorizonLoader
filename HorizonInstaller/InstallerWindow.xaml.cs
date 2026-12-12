using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HorizonInstaller;

public partial class InstallerWindow : Window
{
    private readonly bool _uninstallMode;
    private readonly DispatcherTimer _featureTimer = new() { Interval = TimeSpan.FromSeconds(3.5) };
    private readonly DispatcherTimer _starTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly List<(Ellipse Ellipse, double Phase)> _stars = new();
    private readonly (string Badge, string TitleKey, string DescriptionKey)[] _features =
    {
        ("01", "featureTitle1", "featureDescription1"),
        ("02", "featureTitle2", "featureDescription2"),
        ("03", "featureTitle3", "featureDescription3"),
        ("04", "featureTitle4", "featureDescription4"),
        ("05", "featureTitle5", "featureDescription5"),
        ("06", "featureTitle6", "featureDescription6"),
        ("07", "featureTitle7", "featureDescription7"),
        ("08", "featureTitle8", "featureDescription8")
    };
    private System.Windows.Controls.Button[] _featureDotButtons = Array.Empty<System.Windows.Controls.Button>();

    private string _language = InstallerLocalization.DetectSystemLanguage();
    private string _installDirectory = InstallerServices.DefaultInstallDirectory;
    private int _featureIndex;

    public InstallerWindow(bool uninstallMode)
    {
        InitializeComponent();

        _featureDotButtons = new[]
        {
            FeatureDot1, FeatureDot2, FeatureDot3, FeatureDot4,
            FeatureDot5, FeatureDot6, FeatureDot7, FeatureDot8
        };

        _uninstallMode = uninstallMode;
        _featureTimer.Tick += FeatureTimer_Tick;
        _starTimer.Tick += StarTimer_Tick;
        Closed += (_, _) =>
        {
            _featureTimer.Stop();
            _starTimer.Stop();
            _featureTimer.Tick -= FeatureTimer_Tick;
            _starTimer.Tick -= StarTimer_Tick;
            _stars.Clear();
            StarsCanvas.Children.Clear();
        };
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PopulateLanguages();
        SeedStars();
        ApplyLanguage();
        ShowInitialPanel();
        if (!_uninstallMode)
            _featureTimer.Start();
        _starTimer.Start();
    }

    private void PopulateLanguages()
    {
        LanguageBox.Items.Clear();

        foreach (var language in InstallerLocalization.GetLanguages())
            LanguageBox.Items.Add(new LanguageOptionItem(language.Code, language.Name));

        var selected = LanguageBox.Items
            .OfType<LanguageOptionItem>()
            .FirstOrDefault(item => string.Equals(item.Code, _language, StringComparison.OrdinalIgnoreCase));

        LanguageBox.SelectedItem = selected ?? LanguageBox.Items[0];
    }

    private void ApplyLanguage()
    {
        BrandTitle.Text = InstallerLocalization.Get(_language, "title");
        BrandSubtitle.Text = InstallerLocalization.Get(_language, "subtitle") +
                     " • v" + InstallerServices.InstallerVersion;
        WelcomeTitle.Text = InstallerLocalization.Get(_language, "welcome");
        WelcomeHint.Text = InstallerLocalization.Get(_language, "welcomeHint");
        InstallPathLabel.Text = InstallerLocalization.Get(_language, "installPath");
        ChangeFolderButton.Content = InstallerLocalization.Get(_language, "change");
        DesktopShortcutCheck.Content = InstallerLocalization.Get(_language, "desktop");
        StartMenuShortcutCheck.Content = InstallerLocalization.Get(_language, "startMenu");
        InstallButton.Content = InstallerLocalization.Get(_language, "install");
        FeatureHeader.Text = InstallerLocalization.Get(_language, "features");
        DoneTitle.Text = InstallerLocalization.Get(_language, "readyTitle");
        DoneText.Text = InstallerLocalization.Get(_language, "readyText");
        LaunchButton.Content = InstallerLocalization.Get(_language, "launch");
        DoneCloseButton.Content = InstallerLocalization.Get(_language, "close");
        ProgressTitle.Text = InstallerLocalization.Get(_language, "installing");
        ProgressHint.Text = InstallerLocalization.Get(_language, "progress");
        UninstallTitle.Text = InstallerLocalization.Get(_language, "uninstallTitle");
        UninstallText.Text = InstallerLocalization.Get(_language, "uninstallText");
        RemoveUserDataCheck.Content = InstallerLocalization.Get(_language, "removeUserData");
        UninstallButton.Content = InstallerLocalization.Get(_language, "uninstall");
        UninstallCancelButton.Content = InstallerLocalization.Get(_language, "cancel");
        InstallPathBox.Text = _installDirectory;
        UpdateFeatureCard(animate: false);
    }

    private void ShowInitialPanel()
    {
        InstallSetupPanel.Visibility = _uninstallMode ? Visibility.Collapsed : Visibility.Visible;
        ProgressPanel.Visibility = Visibility.Collapsed;
        DonePanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        UninstallPanel.Visibility = _uninstallMode ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_installDirectory))
            return;

        InstallButton.IsEnabled = false;
        ChangeFolderButton.IsEnabled = false;
        LanguageBox.IsEnabled = false;
        DesktopShortcutCheck.IsEnabled = false;
        StartMenuShortcutCheck.IsEnabled = false;

        ShowPanel(ProgressPanel);
        SetProgress(0);
        ProgressStatus.Text = InstallerLocalization.Get(_language, "connecting");

        try
        {
            var progress = new Progress<InstallerProgress>(update =>
            {
                ProgressStatus.Text = update.Status;
                SetProgress(update.Fraction);
            });

            await InstallerServices.InstallAsync(
                _installDirectory,
                DesktopShortcutCheck.IsChecked == true,
                StartMenuShortcutCheck.IsChecked == true,
                _language,
                progress);

            ShowPanel(DonePanel);
        }
        catch (Exception ex)
        {
            InstallButton.IsEnabled = true;
            ChangeFolderButton.IsEnabled = true;
            LanguageBox.IsEnabled = true;
            DesktopShortcutCheck.IsEnabled = true;
            StartMenuShortcutCheck.IsEnabled = true;

            ErrorTitle.Text = InstallerLocalization.Get(_language, "errorTitle");
            ErrorMessage.Text = InstallerLocalization.Get(_language, "downloadError");
            ErrorDetails.Text = ex.GetBaseException().Message;
            RetryInstallButton.Content = InstallerLocalization.Get(_language, "retry");
            ErrorCloseButton.Content = InstallerLocalization.Get(_language, "close");
            ShowPanel(ErrorPanel);
        }
    }

    private void RetryInstallButton_Click(object sender, RoutedEventArgs e)
    {
        InstallButton_Click(sender, e);
    }

    private void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        _featureTimer.Stop();
        UninstallButton.IsEnabled = false;
        UninstallCancelButton.IsEnabled = false;
        LanguageBox.IsEnabled = false;

        try
        {
            var progress = new Progress<double>(SetProgress);

            ShowPanel(ProgressPanel);
            ProgressTitle.Text = InstallerLocalization.Get(_language, "uninstallTitle");
            ProgressHint.Text = InstallerLocalization.Get(_language, "uninstallText");
            ProgressFeatureTitle.Text = InstallerLocalization.Get(_language, "uninstall");
            ProgressFeatureText.Text = InstallerLocalization.Get(_language, "removeUserData");
            ProgressStatus.Text = "Removing HorizonLoader…";
            SetProgress(0);

            InstallerServices.Uninstall(
                ResolveInstallDirectory(),
                RemoveUserDataCheck.IsChecked == true,
                progress,
                status => Dispatcher.Invoke(() => ProgressStatus.Text = status));

            Close();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                ex.Message,
                InstallerLocalization.Get(_language, "errorTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            UninstallButton.IsEnabled = true;
            UninstallCancelButton.IsEnabled = true;
            LanguageBox.IsEnabled = true;
            ShowPanel(UninstallPanel);
        }
    }

    private void ChangeFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (!InstallerServices.TryChooseFolder(_installDirectory, out var selected))
            return;

        _installDirectory = selected;
        InstallPathBox.Text = selected;
    }

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageBox.SelectedItem is LanguageOptionItem item)
        {
            _language = item.Code;
            ApplyLanguage();
        }
    }

    private void FeatureTimer_Tick(object? sender, EventArgs e)
    {
        _featureIndex = (_featureIndex + 1) % _features.Length;
        UpdateFeatureCard(animate: true);
    }

    private void FeatureDot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button ||
            !int.TryParse(button.Tag?.ToString(), out var selectedIndex) ||
            selectedIndex < 0 ||
            selectedIndex >= _features.Length)
        {
            return;
        }

        _featureIndex = selectedIndex;
        UpdateFeatureCard(animate: true);
        _featureTimer.Stop();
        _featureTimer.Start();
    }

    private void UpdateFeatureCard(bool animate)
    {
        if (!IsLoaded || _features.Length == 0)
            return;

        var (badge, titleKey, descriptionKey) = _features[_featureIndex];
        FeatureBadge.Text = badge;
        FeatureTitle.Text = InstallerLocalization.Get(_language, titleKey);
        FeatureDescription.Text = InstallerLocalization.Get(_language, descriptionKey);
        ProgressFeatureTitle.Text = InstallerLocalization.Get(_language, titleKey);
        ProgressFeatureText.Text = InstallerLocalization.Get(_language, descriptionKey);

        for (var index = 0; index < _featureDotButtons.Length; index++)
            _featureDotButtons[index].Background = index == _featureIndex ? AccentBrush() : MutedDotBrush();

        if (!animate)
            return;

        FeatureCard.Opacity = 0.45;
        FeatureTranslate.X = 14;

        var opacity = new DoubleAnimation(1, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        FeatureCard.BeginAnimation(OpacityProperty, opacity);

        var slide = new DoubleAnimation(0, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        FeatureTranslate.BeginAnimation(TranslateTransform.XProperty, slide);
    }

    private void StarTimer_Tick(object? sender, EventArgs e)
    {
        var t = DateTime.UtcNow.TimeOfDay.TotalSeconds;

        foreach (var (ellipse, phase) in _stars)
            ellipse.Opacity = 0.25 + (0.55 * (0.5 + 0.5 * Math.Sin(t * 0.9 + phase)));
    }

    private void SeedStars()
    {
        if (_stars.Count > 0)
            return;

        var random = new Random(173);
        for (var i = 0; i < 46; i++)
        {
            var size = 1d + random.NextDouble() * 2.4d;
            var ellipse = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(180, 184, 216, 255)),
                Opacity = 0.35 + random.NextDouble() * 0.3
            };

            Canvas.SetLeft(ellipse, random.NextDouble() * Math.Max(1, ActualWidth - 20));
            Canvas.SetTop(ellipse, random.NextDouble() * Math.Max(1, ActualHeight - 80));
            StarsCanvas.Children.Add(ellipse);
            _stars.Add((ellipse, random.NextDouble() * Math.PI * 2d));
        }
    }

    private void ShowPanel(UIElement panel)
    {
        InstallSetupPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Collapsed;
        DonePanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        UninstallPanel.Visibility = Visibility.Collapsed;
        panel.Visibility = Visibility.Visible;
    }

    private void SetProgress(double value)
    {
        value = Math.Clamp(value, 0d, 1d);
        var width = ProgressTrack.ActualWidth;
        if (width > 0)
            ProgressFill.Width = width * value;
        ProgressPercent.Text = $"{Math.Round(value * 100):0}%";
    }

    private string ResolveInstallDirectory()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HorizonLoader");
            var value = key?.GetValue("InstallLocation") as string;

            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }
        catch
        {
            // Fall back to the executable directory.
        }

        return AppContext.BaseDirectory.TrimEnd(System.IO.Path.DirectorySeparatorChar);
    }

    private SolidColorBrush AccentBrush() =>
        new(System.Windows.Media.Color.FromRgb(44, 199, 201));

    private SolidColorBrush MutedDotBrush() =>
        new(System.Windows.Media.Color.FromRgb(51, 69, 94));

    private void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        var launcher = System.IO.Path.Combine(_installDirectory, "HorizonLoader.exe");
        if (File.Exists(launcher))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = launcher,
                WorkingDirectory = _installDirectory,
                UseShellExecute = true
            });
        }

        Close();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
            DragMove();
    }

    private sealed record LanguageOptionItem(string Code, string Name)
    {
        public override string ToString() => Name;
    }
}