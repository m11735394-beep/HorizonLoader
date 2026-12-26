using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using Forms = System.Windows.Forms;
using DrawingIcon = System.Drawing.Icon;
using Point = System.Windows.Point;
using Brush = System.Windows.Media.Brush;
using Image = System.Windows.Controls.Image;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using DragEventArgs = System.Windows.DragEventArgs;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using System.Windows.Documents;
using HorizonLoader.Localization;
using HorizonLoader.Models;
using HorizonLoader.Services;
using HorizonLoader.ViewModels;

namespace HorizonLoader;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private ModItem? _selectedMod;
    private CancellationTokenSource? _detailsCts;
    private string _detailsVideoUrl = string.Empty;
    private bool _startupInitializationStarted;
    private Task? _startupInitializationTask;
    private Point? _dashboardDragStartPoint;
    private string? _dashboardDragTileId;
    private Storyboard? _liveBackgroundStoryboard;
    private readonly DispatcherTimer _gameLogTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _gameProcessTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _paletteAppearanceTimer = new() { Interval = TimeSpan.FromMilliseconds(35) };
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ContextMenuStrip? _trayMenu;
    private Forms.ToolStripMenuItem? _trayOpenItem;
    private Forms.ToolStripMenuItem? _trayLaunchItem;
    private Forms.ToolStripMenuItem? _trayExitItem;
    private bool _allowProcessClose;
    private bool _gameWasRunning;
    private bool _ecoModeActive;
    private bool _wallpaperVideoOpened;
    private int _wallpaperLoadVersion;
    private int _storageRefreshGeneration;
    private int _installedFilesRefreshGeneration;
    private string _logPath = string.Empty;
    private long _logPosition;
    private static readonly Regex LogLevelRegex = new(
        @"^\[(?<level>Fatal|Error|Warning|Message|Info|Debug)\s*:",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private const int MaxLogParagraphs = 2000;
    private readonly CloudLanguageService _cloudLanguageService = new();
    private readonly ObservableCollection<CloudLanguageOption> _cloudLanguages = new();
    private readonly ObservableCollection<InstalledModFileInfo> _installedModFiles = new();
    private readonly List<CloudLanguageInfo> _cloudLanguageCatalog = new();
    private readonly Dictionary<TextBlock, Brush> _settingsOriginalTextBrushes = new();
    private readonly Dictionary<Button, (Brush? Background, Brush? Foreground, Brush? BorderBrush)> _settingsOriginalButtonBrushes = new();
    private Button[] _settingsNavButtons = Array.Empty<Button>();
    private bool _isUpdatingAccentFields;
    private bool _isDraggingPalette;
    private bool _isDraggingColorShade;
    private bool _isDraggingHueSpectrum;
    private bool _paletteAppearancePending;
    private readonly List<BitmapSource> _detailsGalleryImages = [];
    private int _lightboxIndex;
    private ScrollViewer? _smoothScrollViewer;
    private double _smoothScrollStartOffset;
    private double _smoothScrollTargetOffset;
    private long _smoothScrollStartedAt;
    private bool _smoothScrollActive;
    private int _settingsScrollRestoreVersion;
    private bool _isDraggingNavigation;
    private string? _activeDockZone;
    private string _colorPickerTarget = "Accent1";
    private double _colorPickerHue;
    private double _colorPickerSaturation;
    private double _colorPickerValue;
    private bool _isSettingsConfigHandlerAttached;
    private string _settingsSaveStatus = string.Empty;
    private string _settingsActiveTab = "General";

    public event PropertyChangedEventHandler? PropertyChanged;
    private int _homeCardColumns = 3;

    public int HomeCardColumns
    {
        get => _homeCardColumns;
        private set
        {
            if (_homeCardColumns == value)
                return;
            _homeCardColumns = value;
            OnPropertyChanged(nameof(HomeCardColumns));
        }
    }


    public ObservableCollection<CloudLanguageOption> CloudLanguages => _cloudLanguages;
    public ObservableCollection<InstalledModFileInfo> InstalledModFiles => _installedModFiles;

    private string SettingsLanguage => DataContext is MainViewModel vm ? vm.Language : "uk";
    public string SettingsNavTitle => LocalizationService.T("SettingsNavTitle", SettingsLanguage);
    public string SettingsAutoStartText => LocalizationService.T("SettingsAutoStart", SettingsLanguage);
    public string SettingsStartTrayText => LocalizationService.T("SettingsStartTray", SettingsLanguage);
    public string SettingsCloseTrayText => LocalizationService.T("SettingsCloseTray", SettingsLanguage);
    public string SettingsGameTrayText => LocalizationService.T("SettingsGameTray", SettingsLanguage);
    public string SettingsDoubleClickText => LocalizationService.T("SettingsDoubleClick", SettingsLanguage);
    public string SettingsStreamerText => LocalizationService.T("SettingsStreamer", SettingsLanguage);
    public string SettingsCustomColorText => LocalizationService.T("SettingsCustomColor", SettingsLanguage);
    public string SettingsAccentEditFirstText => LocalizationService.T("SettingsAccentEditFirst", SettingsLanguage);
    public string SettingsAccentEditSecondText => LocalizationService.T("SettingsAccentEditSecond", SettingsLanguage);
    public string CatalogSearchPlaceholderText => LocalizationService.T("CatalogSearchPlaceholder", SettingsLanguage);
    public string CatalogUrlPlaceholderText => LocalizationService.T("CatalogUrlPlaceholder", SettingsLanguage);
    public string LightboxCloseText => LocalizationService.T("LightboxClose", SettingsLanguage);
    public string SettingsTransparentText => LocalizationService.T("SettingsTransparent", SettingsLanguage);
    public string SettingsAutoSearchSteamText => LocalizationService.T("SettingsAutoSearchSteam", SettingsLanguage);
    public string SettingsOverlayText => LocalizationService.T("SettingsOverlay", SettingsLanguage);
    public string SettingsFastDeleteText => LocalizationService.T("SettingsFastDelete", SettingsLanguage);
    public string SettingsOpenFolderText => LocalizationService.T("SettingsOpenFolder", SettingsLanguage);
    public string SettingsScanNowText => LocalizationService.T("SettingsScanNow", SettingsLanguage);
    public string SettingsSystemNotificationsText => LocalizationService.T("SettingsSystemNotifications", SettingsLanguage);
    public string SettingsNotificationSoundText => LocalizationService.T("SettingsNotificationSound", SettingsLanguage);
    public string CustomNotificationSoundStatusText
    {
        get
        {
            if (DataContext is not MainViewModel vm || string.IsNullOrWhiteSpace(vm.Config.CustomNotificationSoundPath))
                return LocalizationService.T("SettingsSoundDefault", SettingsLanguage);
            if (!File.Exists(vm.Config.CustomNotificationSoundPath))
                return LocalizationService.T("SettingsSoundMissing", SettingsLanguage);
            return string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                LocalizationService.T("SettingsSoundCustom", SettingsLanguage),
                Path.GetFileName(vm.Config.CustomNotificationSoundPath));
        }
    }
    public string SettingsNavPositionHintText => LocalizationService.T("SettingsNavPositionHint", SettingsLanguage);
    public string SettingsNotifyNewVersionText => LocalizationService.T("SettingsNotifyNewVersion", SettingsLanguage);
    public string SettingsNotifyModInstallText => LocalizationService.T("SettingsNotifyModInstall", SettingsLanguage);
    public string SettingsNotifyModErrorsText => LocalizationService.T("SettingsNotifyModErrors", SettingsLanguage);
    public string SettingsSaveText => LocalizationService.T("SettingsSave", SettingsLanguage);
    public string SettingsSaveStatus
    {
        get => _settingsSaveStatus;
        private set
        {
            if (string.Equals(_settingsSaveStatus, value, StringComparison.Ordinal))
                return;
            _settingsSaveStatus = value;
            OnPropertyChanged(nameof(SettingsSaveStatus));
        }
    }

    private void OnPropertyChanged(string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void ApplyLocalizationToUi()
    {
        if (DataContext is not MainViewModel vm)
            return;

        var language = LocalizationService.Normalize(vm.Language);
        LocalizationService.SetCurrentLanguage(language);
        vm.RefreshAllLocalizedTexts();
        OnPropertyChanged(string.Empty);
        LocalizationService.ApplyToVisualTree(this, language);
        UpdateTrayLocalization();
        SelectSettingsTab(_settingsActiveTab);
        RefreshCloudLanguageStatuses();
        RebuildNavigationOrderEditor();
    }

    // Preserve the public refresh entry point expected by startup and settings refresh paths.
    private void RefreshAllLocalizedTexts() => ApplyLocalizationToUi();

    private void RefreshSettingsBindings() => OnPropertyChanged(string.Empty);

    private const string DefaultTldBannerUrl = "https://cdn.akamai.steamstatic.com/steam/apps/1017180/header.jpg";
    private double _lightboxZoom = 1d;
    private bool _lightboxDragging;
    private Point _lightboxLastPoint;
    private double _modelYaw;
    private double _modelPitch;
    private double _modelDistance = 5d;
    private bool _modelStudioLightingEnabled = true;
    private Vector3D _modelTarget = new(0, 0, 0);
    private bool _modelOrbiting;
    private bool _modelPanning;
    private Point _modelLastPoint;
    public MainWindow() : this(new MainViewModel())
    {
    }

    public MainWindow(MainViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();

        if (viewModel is MainViewModel godotViewModel)
            AttachGodotIntegration(godotViewModel);
        MainWindowRootBorder.Opacity = 0;
        MainWindowContentScale.ScaleX = 0.985d;
        MainWindowContentScale.ScaleY = 0.985d;
        _settingsNavButtons = new[]
        {
            SettingsNavGeneral, SettingsNavAppearance, SettingsNavGame,
            SettingsNavStorage, SettingsNavPrivacy, SettingsNavNotifications,
            SettingsNavAbout
        };
        InitializeSystemTray();
        SelectSettingsTab("General");
        UpdateOperatingSystemLabels();
        ApplyNavigationOrder();
        RebuildNavigationOrderEditor();
        ApplySettingsAppearance();
        _gameLogTimer.Tick += (_, _) => RefreshGameLogViewer();
        _gameProcessTimer.Tick += (_, _) => UpdateGameRuntimeState();
        _paletteAppearanceTimer.Tick += PaletteAppearanceTimer_Tick;
        StateChanged += (_, _) =>
        {
            ApplyAdaptiveWindowBounds(initialPlacement: false);
            UpdateEcoMode();
            UpdateWallpaperPlaybackState();
        };

        SizeChanged += MainWindow_SizeChanged;
        IsVisibleChanged += (_, _) =>
        {
            UpdateEcoMode();
            UpdateWallpaperPlaybackState();
        };

        Loaded += (_, _) =>
        {
            ApplyAdaptiveWindowBounds(initialPlacement: true);
            ApplyResponsiveHomeLayout();
            ApplyResponsiveCatalogColumns();

            if (DataContext is MainViewModel vm)
            {
                vm.PropertyChanged += ViewModel_PropertyChanged;
                vm.ModDetailsRequested += Vm_ModDetailsRequested;
            }
        };

        // Show and animate the first frame before config, disk scans or network work.
        ContentRendered += async (_, _) =>
        {
            AnimateWindowContentEntry();
            try
            {
                if (DataContext is MainViewModel startupViewModel)
                {
                    _ = startupViewModel.CheckForLauncherUpdateInBackgroundAsync(force: true);
                    _ = LoadCloudLanguagesAsync();
                }

                await InitializeBeforeDisplayAsync();
                if (DataContext is MainViewModel vm)
                {
                    if (!_isSettingsConfigHandlerAttached)
                    {
                        vm.Config.PropertyChanged += SettingsConfig_PropertyChanged;
                        _isSettingsConfigHandlerAttached = true;
                    }

                    SyncGitHubTokenInput();
                    if (CreatorKeyPasswordBox is not null)
                        CreatorKeyPasswordBox.Password = vm.Config.CreatorKey ?? string.Empty;

                    ApplyWindowsStartupSetting();
                    await LoadCustomWallpaperAsync();
                    ApplyNavigationLayout();
                    ApplySettingsAppearance();
                    _ = InitializeSettingsAfterLoadAsync(vm);
                    _ = RefreshSettingsInstalledModFilesAsync();
                    RefreshSettingsStorageOverview();
                    _gameLogTimer.Start();
                    _gameProcessTimer.Start();
                    UpdateGameRuntimeState();

                    AnimatePageEnter(vm.SelectedSection);
                    ApplyLiveBackgroundAnimation(vm.IsLiveAnimatedBackground);
                    if (vm.Config.StartMinimizedToTray)
                        HideToTray();
                }
            }
            catch (Exception ex)
            {
                SettingsSaveStatus = "Startup initialization failed: " + ex.GetBaseException().Message;
            }
        };

        Closing += MainWindow_Closing;

        Closed += (_, _) =>
        {
            _detailsCts?.Cancel();
            _detailsCts?.Dispose();
            _detailsCts = null;
            _paletteAppearanceTimer.Stop();

            if (DataContext is MainViewModel vm)
            {
                vm.PropertyChanged -= ViewModel_PropertyChanged;
                vm.ModDetailsRequested -= Vm_ModDetailsRequested;
                DetachGodotIntegration(vm);
                if (_isSettingsConfigHandlerAttached)
                {
                    vm.Config.PropertyChanged -= SettingsConfig_PropertyChanged;
                    _isSettingsConfigHandlerAttached = false;
                }
                vm.Dispose();
            }

            _gameLogTimer.Stop();
            _gameProcessTimer.Stop();
            StopSmoothScroll();
            _trayIcon?.Dispose();
            _trayIcon = null;
            _trayMenu?.Dispose();
            _trayMenu = null;
            _liveBackgroundStoryboard?.Remove(this);
            _liveBackgroundStoryboard = null;
            try
            {
                CustomWallpaperVideo.Stop();
                CustomWallpaperVideo.Source = null;
            }
            catch
            {
            }
            _wallpaperVideoOpened = false;
        };
    }

    private void AnimateWindowContentEntry()
    {
        if (MainWindowRootBorder is null || MainWindowContentScale is null)
            return;

        MainWindowRootBorder.BeginAnimation(UIElement.OpacityProperty, null);
        MainWindowContentScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        MainWindowContentScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        MainWindowRootBorder.Opacity = 0;
        MainWindowContentScale.ScaleX = 0.985d;
        MainWindowContentScale.ScaleY = 0.985d;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        MainWindowRootBorder.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd
            });
        MainWindowContentScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.985d, 1d, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd
            });
        MainWindowContentScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.985d, 1d, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd
            });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        try
        {
            var style = GetWindowLongPtrCompat(hwnd, GwlStyle).ToInt64();
            var requiredStyles = WsCaption | WsThickFrame | WsMinimizeBox | WsMaximizeBox;
            var nativeWindowStyle = (style & ~WsPopup) | requiredStyles;
            if (style != nativeWindowStyle)
                SetWindowLongPtrCompat(hwnd, GwlStyle, new IntPtr(nativeWindowStyle));

            _ = SetWindowPos(
                hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);

            // DWM keeps the native minimize/maximize/snap animations while its
            // non-client colors match our custom dark frame instead of white.
            SetDwmColor(hwnd, DwmwaBorderColor, 0x00342A24u);
            SetDwmColor(hwnd, DwmwaCaptionColor, 0x001A110Bu);
            SetDwmColor(hwnd, DwmwaTextColor, 0x00F6F4F3u);

            // Windows 11 owns the native non-client rounded corners. Keep DWM
            // composition enabled so snap/minimize/maximize animations remain native.
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                const uint dwmWindowCornerRound = 2u;
                var cornerPreference = dwmWindowCornerRound;
                var result = DwmSetWindowAttribute(
                    hwnd, DwmwaWindowCornerPreference, ref cornerPreference, sizeof(uint));
                if (result < 0)
                {
                    System.Diagnostics.Trace.TraceWarning(
                        "HorizonLoader: DWM rounded-window preference was rejected (HRESULT 0x" +
                        result.ToString("X8") + ").");
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or
                                   BadImageFormatException or ExternalException)
        {
            System.Diagnostics.Trace.TraceWarning("HorizonLoader: native window chrome setup failed: " + ex.Message);
        }
    }

    private const int GwlStyle = -16;
    private const long WsPopup = 0x80000000L;
    private const long WsCaption = 0x00C00000L;
    private const long WsThickFrame = 0x00040000L;
    private const long WsMinimizeBox = 0x00020000L;
    private const long WsMaximizeBox = 0x00010000L;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref uint value, int valueSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(
        IntPtr process, IntPtr minimumWorkingSetSize, IntPtr maximumWorkingSetSize);

    private static IntPtr GetWindowLongPtrCompat(IntPtr hwnd, int index) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hwnd, index)
            : new IntPtr(GetWindowLong32(hwnd, index));

    private static void SetWindowLongPtrCompat(IntPtr hwnd, int index, IntPtr value)
    {
        if (IntPtr.Size == 8)
            _ = SetWindowLongPtr64(hwnd, index, value);
        else
            _ = SetWindowLong32(hwnd, index, value.ToInt32());
    }

    private static void SetDwmColor(IntPtr hwnd, int attribute, uint color)
    {
        _ = DwmSetWindowAttribute(hwnd, attribute, ref color, sizeof(uint));
    }

    private static void TrimCurrentProcessWorkingSet()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized);
            using var process = Process.GetCurrentProcess();
            _ = SetProcessWorkingSetSize(process.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // Working-set trimming is an optional eco optimization.
        }
    }

    private async Task InitializeSettingsAfterLoadAsync(MainViewModel vm)
    {
        try
        {
            await LoadConfiguredCloudLanguageAsync(vm);
            if (Dispatcher.HasShutdownStarted)
                return;

            RefreshAllLocalizedTexts();
        }
        catch (Exception ex)
        {
            SettingsSaveStatus = "Не вдалося підготувати мовний пакет: " + ex.GetBaseException().Message;
        }
    }

    internal Task InitializeBeforeDisplayAsync()
    {
        if (_startupInitializationStarted && _startupInitializationTask is not null)
            return _startupInitializationTask;

        _startupInitializationStarted = true;
        var initializationTask = DataContext is MainViewModel vm
            ? vm.InitializeAsync()
            : Task.CompletedTask;
        _startupInitializationTask = initializationTask;
        return initializationTask;
    }

    private async void ModCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (FindVisualParent<Button>(e.OriginalSource as DependencyObject) is not null)
            return;

        if (sender is FrameworkElement element && element.DataContext is ModItem mod)
        {
            e.Handled = true;
            if (DataContext is MainViewModel vm && vm.Config.DoubleClickActions)
            {
                if (e.ClickCount >= 2 && !mod.IsInstalled && mod.CanInstall)
                    await vm.DownloadCommand.ExecuteAsync(mod);

                return;
            }

            await OpenModDetailsAsync(mod);
        }
    }

    private async void Vm_ModDetailsRequested(ModItem mod)
    {
        await OpenModDetailsAsync(mod);
    }

    private void ModDownload_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ModItem mod } || !mod.IsExternalInstallOnly ||
            !Uri.TryCreate(mod.SourceUrl, UriKind.Absolute, out var sourceUri) ||
            (sourceUri.Scheme != Uri.UriSchemeHttps && sourceUri.Scheme != Uri.UriSchemeHttp) ||
            (!sourceUri.Host.Equals("nexusmods.com", StringComparison.OrdinalIgnoreCase) &&
             !sourceUri.Host.EndsWith(".nexusmods.com", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(sourceUri.AbsoluteUri) { UseShellExecute = true });
        }
        catch { }
    }

    private async void ModDetails_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ModItem mod })
            await OpenModDetailsAsync(mod);
    }

    private async Task OpenModDetailsAsync(ModItem mod)
    {
        if (DataContext is not MainViewModel vm)
            return;

        _detailsCts?.Cancel();
        _detailsCts?.Dispose();
        _detailsCts = new CancellationTokenSource();
        var ct = _detailsCts.Token;
        _selectedMod = mod;
        _detailsVideoUrl = string.Empty;

        ModDetailsTitle.Text = mod.Name;
        ModDetailsAuthor.Text = $"{mod.Author}  •  {(string.IsNullOrWhiteSpace(mod.FileName) ? mod.Version : mod.FileName)}";
        ModDetailsFallbackAuthor.Text = ModDetailsAuthor.Text;
        ModDetailsCategory.Text = mod.Category;
        ModDetailsCompatibility.Text = mod.CompatibilityText;
        ModDetailsStars.Text = mod.StarsText;
        ModDetailsUpdated.Text = $"Оновлено: {mod.LastUpdatedText}";
        var releaseInfo = (mod.Releases ?? [])
            .Where(r => !string.IsNullOrWhiteSpace(r.Version))
            .OrderByDescending(r => ParseReleaseVersion(r.Version))
            .ThenByDescending(r => r.ReleaseDate ?? DateTimeOffset.MinValue)
            .FirstOrDefault();

        if (releaseInfo is not null || (!mod.IsMissingRelease && !string.IsNullOrWhiteSpace(mod.Version)))
        {
            var displayVersion = releaseInfo?.DisplayVersion;
            if (string.IsNullOrWhiteSpace(displayVersion))
                displayVersion = string.IsNullOrWhiteSpace(mod.Version) ? "latest" : mod.Version;

            ModDetailsStatus.Text = vm.Language == "EN"
                ? $"{displayVersion} • Ready to install"
                : $"{displayVersion} • Готовий до встановлення";
            ModDetailsStatusBadge.Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x16, 0x80, 0x3C));
        }
        else
        {
            ModDetailsStatus.Text = mod.CompatibilityStatus;
            ModDetailsStatusBadge.Background = mod.CompatibilityStatusKind switch
            {
                "Current" => new SolidColorBrush(Color.FromArgb(0xCC, 0x16, 0x80, 0x3C)),
                "Legacy" => new SolidColorBrush(Color.FromArgb(0xCC, 0xA6, 0x6A, 0x00)),
                _ => new SolidColorBrush(Color.FromArgb(0xCC, 0x4B, 0x55, 0x63))
            };
        }
        ModDetailsInstallButton.IsEnabled = mod.CanInstall || mod.IsExternalInstallOnly;
        ModDetailsInstallButton.Content = mod.IsExternalInstallOnly
            ? "Відкрити на Nexus Mods"
            : mod.IsInstalled ? "Оновити" : "Встановити";
        ModDetailsRemoveButton.IsEnabled = mod.IsInstalled;
        ModDetailsDescription.Text = string.IsNullOrWhiteSpace(mod.Description)
            ? "Опис README завантажується…"
            : mod.Description;
        ModDetailsLoading.Visibility = Visibility.Visible;
        ModDetailsBanner.Source = null;
        ModDetailsBannerHost.Visibility = Visibility.Collapsed;
        ModDetailsTextHeader.Visibility = Visibility.Visible;
        ModDetailsFallbackTitle.Text = mod.Name;
        ModDetailsVideoPreview.Source = null;
        LightboxImage.Source = null;
        ModDetailsReleasesPanel.Children.Clear();
        ModDetailsScreenshotsPanel.Children.Clear();
        ModDetailsScreenshotsScroll.ScrollToLeftEnd();
        ModDetailsScreenshotsScroll.Visibility = Visibility.Collapsed;
        _detailsGalleryImages.Clear();
        ModDetailsMediaTitle.Visibility = Visibility.Collapsed;
        ModDetailsMediaHint.Visibility = Visibility.Collapsed;
        ModDetailsModelPanel.Visibility = Visibility.Collapsed;
        ModDetailsModelVisual.Content = null;
        ResetModelCamera();
        ResetLightbox();
        PopulateReleaseList(mod);
        ModDetailsVideoPreviewButton.IsEnabled = false;
        ModDetailsVideoPanel.Visibility = Visibility.Collapsed;
        ModDetailsVideoStatus.Text = "Пошук відео в README…";
        ModDetailsVideoButton.IsEnabled = false;
        ModDetailsOverlay.Visibility = Visibility.Visible;
        ModDetailsOverlay.Opacity = 0;
        ModDetailsScale.ScaleX = 0.96;
        ModDetailsScale.ScaleY = 0.96;

        var detailsIn = new Storyboard();
        var opacityAnimation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180));
        Storyboard.SetTarget(opacityAnimation, ModDetailsOverlay);
        Storyboard.SetTargetProperty(opacityAnimation, new PropertyPath("Opacity"));
        detailsIn.Children.Add(opacityAnimation);

        var scaleX = new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(scaleX, ModDetailsScale);
        Storyboard.SetTargetProperty(scaleX, new PropertyPath("ScaleX"));
        detailsIn.Children.Add(scaleX);

        var scaleY = new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(scaleY, ModDetailsScale);
        Storyboard.SetTargetProperty(scaleY, new PropertyPath("ScaleY"));
        detailsIn.Children.Add(scaleY);
        detailsIn.Begin();

        try
        {
            // All three operations share the cached README request. No details
            // metadata is fetched while the catalog itself is being populated.
            var readmeTask = vm.GetModReadmeTextAsync(mod, ct, vm.Language != "EN" && vm.Config.AutoTranslateDescriptions);
            var bannerTask = vm.ResolveModBannerUrlAsync(mod, ct);
            var videoTask = vm.GetModYouTubeUrlAsync(mod, ct);
            await Task.WhenAll(readmeTask, bannerTask, videoTask);
            ct.ThrowIfCancellationRequested();

            var readme = await readmeTask;
            var bannerUrl = await bannerTask;
            _detailsVideoUrl = await videoTask;

            if (!string.IsNullOrWhiteSpace(readme))
            {
                ModDetailsDescription.Text = readme;
            }
            else if (!string.IsNullOrWhiteSpace(mod.Description))
            {
                ModDetailsDescription.Text = vm.Language == "EN" || !vm.Config.AutoTranslateDescriptions
                    ? mod.Description
                    : await vm.TranslateToUkrainianAsync(mod.Description, ct);
            }
            else
            {
                ModDetailsDescription.Text = vm.Language == "EN"
                    ? "No README or short description is available for this repository."
                    : "Для цього репозиторію немає доступного README або короткого опису.";
            }

            BitmapSource? bannerImage = null;
            string? selectedBannerUrl = null;

            foreach (var candidate in new[] { mod.ImageUrl, mod.BannerUrl, bannerUrl }
                .Where(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                              (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                bannerImage = await vm.GetImageAsync(candidate, 960, ct);
                if (bannerImage is not null)
                {
                    selectedBannerUrl = candidate;
                    break;
                }
            }

            if (bannerImage is null)
            {
                bannerImage = await vm.GetImageAsync(DefaultTldBannerUrl, 960, ct);
                selectedBannerUrl = DefaultTldBannerUrl;
            }

            if (bannerImage is not null)
            {
                ModDetailsBanner.Source = bannerImage;
                ModDetailsBannerHost.Visibility = Visibility.Visible;
                ModDetailsTextHeader.Visibility = Visibility.Collapsed;
                if (!string.IsNullOrWhiteSpace(selectedBannerUrl))
                    mod.ImageUrl = selectedBannerUrl;
            }

            await PopulateDetailsMediaAsync(mod, bannerImage, vm, ct);

            if (!string.IsNullOrWhiteSpace(_detailsVideoUrl))
            {
                var isSearch = _detailsVideoUrl.Contains("/results?search_query=", StringComparison.OrdinalIgnoreCase);
                ModDetailsVideoStatus.Text = isSearch
                    ? "Автор не додав відео в README — відкриється пошук на YouTube."
                    : "Знайдено відео в README моду.";

                System.Windows.Media.Imaging.BitmapSource? videoImage = null;
                var videoId = ExtractYouTubeVideoId(_detailsVideoUrl);
                if (!string.IsNullOrWhiteSpace(videoId))
                {
                    videoImage = await vm.GetImageAsync($"https://i.ytimg.com/vi/{videoId}/hqdefault.jpg", 640, ct);
                }

                // If README has no YouTube ID, use the repository's actual OG
                // or README image rather than leaving a black empty video tile.
                if (videoImage is null)
                    videoImage = bannerImage;

                if (videoImage is not null)
                {
                    ModDetailsVideoPreview.Source = videoImage;
                    ModDetailsVideoPreviewButton.IsEnabled = true;
                    ModDetailsVideoPanel.Visibility = Visibility.Visible;
                }

                ModDetailsVideoButton.IsEnabled = true;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!ct.IsCancellationRequested && !string.IsNullOrWhiteSpace(mod.Description))
            {
                ModDetailsDescription.Text = vm.Language == "EN"
                    ? mod.Description
                    : await vm.TranslateToUkrainianAsync(mod.Description, ct);
            }
            else if (!ct.IsCancellationRequested)
            {
                ModDetailsDescription.Text = vm.Language == "EN"
                    ? "Could not load this repository's README."
                    : "Не вдалося завантажити README цього репозиторію.";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                ModDetailsLoading.Visibility = Visibility.Collapsed;
        }
    }

    private static Version ParseReleaseVersion(string? label)
    {
        var match = System.Text.RegularExpressions.Regex.Match(label ?? string.Empty, @"v?(\d+(?:\.\d+){0,3})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return Version.TryParse(match.Success ? match.Groups[1].Value : "0.0", out var version) ? version : new Version(0, 0);
    }

    private void PopulateReleaseList(ModItem mod)
    {
        var releases = (mod.Releases ?? []).OrderByDescending(r => ParseReleaseVersion(r.Version)).ThenByDescending(r => r.ReleaseDate ?? DateTimeOffset.MinValue).ToList();
        if (releases.Count == 0)
        {
            releases.Add(new ModRelease { Version = mod.Version, FileSize = mod.FileSize, SupportedGameVersion = mod.SupportedGameVersion, Compatibility = mod.Compatibility, DownloadUrl = mod.DownloadUrl, FallbackUrl = mod.FallbackUrl, FileName = mod.FileName, InstallMode = mod.InstallMode, SourceUrl = mod.SourceUrl });
        }
        foreach (var release in releases)
        {
            var row = new Border { Background = new SolidColorBrush(Color.FromRgb(22, 27, 38)), BorderBrush = new SolidColorBrush(Color.FromRgb(48, 56, 73)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6) };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var info = new StackPanel();
            info.Children.Add(new TextBlock { Text = $"{release.DisplayVersion}  •  {release.DisplayCompatibility}", Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold });
            info.Children.Add(new TextBlock { Text = $"{release.DisplayDate}  •  {release.FileSizeText}  •  {release.InstallMode}", Foreground = new SolidColorBrush(Color.FromRgb(145, 157, 177)), FontSize = 9, Margin = new Thickness(0, 3, 0, 0) });
            grid.Children.Add(info);
            var button = new Button
            {
                Content = "Встановити цю версію",
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(12, 0, 0, 0),
                MinHeight = 34,
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Tag = mod,
                DataContext = release,
                IsEnabled = !string.IsNullOrWhiteSpace(release.DownloadUrl)
            };
            button.Click += ModReleaseInstall_Click;
            Grid.SetColumn(button, 1);
            grid.Children.Add(button);
            row.Child = grid;
            ModDetailsReleasesPanel.Children.Add(row);
        }
    }

    private async void ModReleaseInstall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not ModItem mod || button.DataContext is not ModRelease release || DataContext is not MainViewModel vm)
            return;
        await vm.InstallModReleaseAsync(mod, release);
        ModDetailsInstallButton.Content = mod.IsInstalled ? "Оновити" : "Встановити";
    }

    private async Task PopulateDetailsMediaAsync(ModItem mod, BitmapSource? fallbackBanner, MainViewModel vm, CancellationToken ct)
    {
        var urls = (mod.Screenshots ?? []).Where(x => Uri.TryCreate(x, UriKind.Absolute, out _)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var url in urls)
        {
            var image = await vm.GetImageAsync(url, 720, ct);
            if (image is null) continue;
            AddDetailsImage(image);
        }
        if (ModDetailsScreenshotsPanel.Children.Count == 0 && fallbackBanner is not null)
            AddDetailsImage(fallbackBanner);

        if (ModDetailsScreenshotsPanel.Children.Count == 0)
        {
            var fallback = new Border { Width = 120, Height = 76, Background = mod.CategoryAccentBrush, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 8, 8) };
            fallback.Child = new System.Windows.Shapes.Path { Data = Geometry.Parse(mod.CategoryIconGeometry), Fill = Brushes.White, Width = 34, Height = 34, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            ModDetailsScreenshotsPanel.Children.Add(fallback);
        }

        ModDetailsScreenshotsScroll.Visibility = ModDetailsScreenshotsPanel.Children.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        ModDetailsMediaHint.Visibility = _detailsGalleryImages.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        ModDetailsMediaTitle.Visibility = Visibility.Visible;

        var modelUrl = (mod.ModelUrls ?? []).FirstOrDefault(IsSupportedModelUrl);
        if (string.IsNullOrWhiteSpace(modelUrl) && IsSupportedModelUrl(mod.DownloadUrl)) modelUrl = mod.DownloadUrl;
        if (!string.IsNullOrWhiteSpace(modelUrl))
            await LoadModelAsync(modelUrl, ct);
    }

    private void AddDetailsImage(BitmapSource image)
    {
        _detailsGalleryImages.Add(image);
        var button = new Button
        {
            Width = 170,
            Height = 100,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 8, 0),
            Background = new SolidColorBrush(Color.FromRgb(23, 28, 39)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(48, 56, 73)),
            BorderThickness = new Thickness(1),
            Tag = image,
            ToolTip = "Натисніть на фото, щоб відкрити на весь екран"
        };
        button.Content = new Image { Source = image, Stretch = Stretch.UniformToFill };
        LocalizationService.ApplyToVisualTree(button, SettingsLanguage);
        button.Click += DetailsImage_Click;
        ModDetailsScreenshotsPanel.Children.Add(button);
    }

    private void DetailsImage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BitmapSource image })
            OpenLightbox(image);
    }

    private void OpenLightbox(BitmapSource image)
    {
        var index = _detailsGalleryImages.FindIndex(candidate => ReferenceEquals(candidate, image));
        if (index < 0)
        {
            _detailsGalleryImages.Add(image);
            index = _detailsGalleryImages.Count - 1;
        }

        _lightboxIndex = index;
        UpdateLightboxImage();
        PhotoLightboxOverlay.Visibility = Visibility.Visible;
        Keyboard.Focus(PhotoLightboxOverlay);
    }

    private void UpdateLightboxImage()
    {
        if (_detailsGalleryImages.Count == 0)
            return;

        _lightboxIndex = Math.Clamp(_lightboxIndex, 0, _detailsGalleryImages.Count - 1);
        LightboxImage.Source = _detailsGalleryImages[_lightboxIndex];
        LightboxImageCounter.Text = $"{_lightboxIndex + 1} / {_detailsGalleryImages.Count}";
        var hasNavigation = _detailsGalleryImages.Count > 1;
        LightboxPreviousButton.Visibility = hasNavigation ? Visibility.Visible : Visibility.Collapsed;
        LightboxNextButton.Visibility = hasNavigation ? Visibility.Visible : Visibility.Collapsed;
        ResetLightbox();
    }

    private void NavigateLightbox(int offset)
    {
        if (_detailsGalleryImages.Count <= 1)
            return;

        _lightboxIndex = (_lightboxIndex + offset + _detailsGalleryImages.Count) % _detailsGalleryImages.Count;
        UpdateLightboxImage();
    }

    private void LightboxPrevious_Click(object sender, RoutedEventArgs e) => NavigateLightbox(-1);
    private void LightboxNext_Click(object sender, RoutedEventArgs e) => NavigateLightbox(1);

    private void ResetLightbox()
    {
        _lightboxZoom = 1d;
        _lightboxDragging = false;
        if (LightboxScale is not null) { LightboxScale.ScaleX = 1; LightboxScale.ScaleY = 1; }
        if (LightboxTranslate is not null) { LightboxTranslate.X = 0; LightboxTranslate.Y = 0; }
    }
    private void SetLightboxZoom(double value)
    {
        _lightboxZoom = Math.Clamp(value, 0.5, 4d);
        LightboxScale.ScaleX = _lightboxZoom; LightboxScale.ScaleY = _lightboxZoom;
    }
    private void LightboxZoomIn_Click(object sender, RoutedEventArgs e) => SetLightboxZoom(_lightboxZoom + 0.25);
    private void LightboxZoomOut_Click(object sender, RoutedEventArgs e) => SetLightboxZoom(_lightboxZoom - 0.25);
    private void LightboxZoomReset_Click(object sender, RoutedEventArgs e) => ResetLightbox();

    private void CloseLightbox()
    {
        PhotoLightboxOverlay.Visibility = Visibility.Collapsed;
        LightboxImage.Source = null;
        ResetLightbox();
        if (ModDetailsOverlay.Visibility == Visibility.Visible)
            Keyboard.Focus(ModDetailsOverlay);
        else
            Focus();
    }

    private void LightboxClose_Click(object sender, RoutedEventArgs e) => CloseLightbox();

    private void PhotoLightboxOverlay_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        CloseLightbox();
        e.Handled = true;
    }

    private void Lightbox_BackgroundMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (FindVisualParent<Image>(source) is null &&
            FindVisualParent<Button>(source) is null)
        {
            CloseLightbox();
            e.Handled = true;
        }
    }

    private void MainWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0 || (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            return;

        var source = e.OriginalSource as DependencyObject;
        // Preserve wheel gestures owned by the 3D model viewport and editable
        // text controls instead of stealing them for page scrolling.
        if (FindVisualParent<Viewport3D>(source) is not null ||
            FindVisualParent<TextBox>(source) is not null)
            return;

        var viewer = FindVisualParent<ScrollViewer>(source);
        if (viewer is null || viewer.ScrollableHeight <= 0)
            return;

        var baseTarget = _smoothScrollActive && ReferenceEquals(_smoothScrollViewer, viewer)
            ? _smoothScrollTargetOffset
            : viewer.VerticalOffset;

        _smoothScrollViewer = viewer;
        _smoothScrollStartOffset = viewer.VerticalOffset;
        _smoothScrollTargetOffset = Math.Clamp(
            baseTarget - (e.Delta / 120d) * 96d,
            0d,
            viewer.ScrollableHeight);
        _smoothScrollStartedAt = Stopwatch.GetTimestamp();

        if (!_smoothScrollActive)
        {
            _smoothScrollActive = true;
            CompositionTarget.Rendering += SmoothScroll_Rendering;
        }

        e.Handled = true;
    }

    private void SmoothScroll_Rendering(object? sender, EventArgs e)
    {
        var viewer = _smoothScrollViewer;
        if (!_smoothScrollActive || viewer is null || !viewer.IsLoaded)
        {
            StopSmoothScroll();
            return;
        }

        var elapsed = (Stopwatch.GetTimestamp() - _smoothScrollStartedAt) / (double)Stopwatch.Frequency;
        var progress = Math.Clamp(elapsed / 0.22d, 0d, 1d);
        var easedProgress = 1d - Math.Pow(1d - progress, 3d);
        var offset = _smoothScrollStartOffset +
                     (_smoothScrollTargetOffset - _smoothScrollStartOffset) * easedProgress;

        viewer.ScrollToVerticalOffset(offset);
        if (progress >= 1d)
        {
            viewer.ScrollToVerticalOffset(_smoothScrollTargetOffset);
            StopSmoothScroll();
        }
    }

    private void StopSmoothScroll()
    {
        if (_smoothScrollActive)
            CompositionTarget.Rendering -= SmoothScroll_Rendering;

        _smoothScrollActive = false;
        _smoothScrollViewer = null;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (PhotoLightboxOverlay.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
                CloseLightbox();
            else if (e.Key == Key.Left)
                NavigateLightbox(-1);
            else if (e.Key == Key.Right)
                NavigateLightbox(1);
            else
                return;

            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && ModDetailsOverlay.Visibility == Visibility.Visible)
        {
            CloseModDetails();
            e.Handled = true;
        }
    }

    private void LightboxImage_MouseWheel(object sender, MouseWheelEventArgs e) { SetLightboxZoom(_lightboxZoom + (e.Delta > 0 ? 0.2 : -0.2)); e.Handled = true; }
    private void LightboxImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { _lightboxDragging = true; _lightboxLastPoint = e.GetPosition(this); LightboxImage.CaptureMouse(); }
    private void LightboxImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) { _lightboxDragging = false; LightboxImage.ReleaseMouseCapture(); }
    private void LightboxImage_MouseMove(object sender, MouseEventArgs e) { if (!_lightboxDragging) return; var p=e.GetPosition(this); LightboxTranslate.X += p.X-_lightboxLastPoint.X; LightboxTranslate.Y += p.Y-_lightboxLastPoint.Y; _lightboxLastPoint=p; }

    private static bool IsSupportedModelUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        var extension = Path.GetExtension(uri.AbsolutePath);
        return extension.Equals(".obj", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".gltf", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".glb", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".fbx", StringComparison.OrdinalIgnoreCase);
    }

    private async Task LoadModelAsync(string url, CancellationToken ct)
    {
        try
        {
            var bytes = await ModService.SharedHttpClient.GetByteArrayAsync(url, ct);
            var extension = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
            Model3D? model = extension switch
            {
                ".obj" => ParseObj(Encoding.UTF8.GetString(bytes)),
                ".fbx" => ParseAsciiFbx(Encoding.UTF8.GetString(bytes)),
                ".glb" => await ParseGlbAsync(bytes, url, ct),
                ".gltf" => await ParseGltfAsync(bytes, null, url, ct),
                _ => null
            };
            if (model is null) return;
            ModDetailsModelVisual.Content = model;
            ModDetailsModelPanel.Visibility = Visibility.Visible;
            ResetModelCamera();
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private static Model3D? ParseObj(string text)
    {
        var vertices = new List<Point3D>();
        var mesh = new MeshGeometry3D();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("v ", StringComparison.Ordinal))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 4 &&
                    double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) &&
                    double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) &&
                    double.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z))
                    vertices.Add(new Point3D(x, y, z));
            }
            else if (line.StartsWith("f ", StringComparison.Ordinal))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 4) continue;
                var ids = new List<int>();
                foreach (var part in parts.Skip(1))
                {
                    var token = part.Split('/')[0];
                    if (!int.TryParse(token, out var index)) continue;
                    if (index < 0) index = vertices.Count + index + 1;
                    if (index > 0 && index <= vertices.Count) ids.Add(index - 1);
                }
                AddPolygon(mesh, vertices, ids);
            }
        }
        return CreateNormalizedModel(mesh);
    }

    private static Model3D? ParseAsciiFbx(string text)
    {
        var vertexValues = ReadFbxArray(text, "Vertices");
        var polygonValues = ReadFbxArray(text, "PolygonVertexIndex");
        if (vertexValues.Count < 9 || polygonValues.Count < 3) return null;
        var vertices = new List<Point3D>();
        for (var i = 0; i + 2 < vertexValues.Count; i += 3)
            vertices.Add(new Point3D(vertexValues[i], vertexValues[i + 1], vertexValues[i + 2]));

        var mesh = new MeshGeometry3D();
        var polygon = new List<int>();
        foreach (var encoded in polygonValues)
        {
            var raw = (int)encoded;
            var isLast = raw < 0;
            var index = isLast ? -raw - 1 : raw;
            if (index >= 0 && index < vertices.Count) polygon.Add(index);
            if (isLast)
            {
                AddPolygon(mesh, vertices, polygon);
                polygon.Clear();
            }
        }
        return CreateNormalizedModel(mesh);
    }

    private static List<double> ReadFbxArray(string text, string arrayName)
    {
        var marker = arrayName + ":";
        var start = text.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) return [];
        var dataStart = text.IndexOf("a:", start, StringComparison.Ordinal);
        if (dataStart < 0) return [];
        dataStart += 2;
        var end = text.IndexOf('}', dataStart);
        if (end < 0) return [];
        var values = new List<double>();
        foreach (var token in text.Substring(dataStart, end - dataStart).Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (double.TryParse(token.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
                values.Add(value);
        return values;
    }

    private static void AddPolygon(MeshGeometry3D mesh, IReadOnlyList<Point3D> vertices, IReadOnlyList<int> indices)
    {
        if (indices.Count < 3) return;
        for (var i = 1; i + 1 < indices.Count; i++)
        {
            var a = indices[0]; var b = indices[i]; var d = indices[i + 1];
            if (a < 0 || b < 0 || d < 0 || a >= vertices.Count || b >= vertices.Count || d >= vertices.Count) continue;
            var offset = mesh.Positions.Count;
            mesh.Positions.Add(vertices[a]); mesh.Positions.Add(vertices[b]); mesh.Positions.Add(vertices[d]);
            mesh.TriangleIndices.Add(offset); mesh.TriangleIndices.Add(offset + 1); mesh.TriangleIndices.Add(offset + 2);
        }
    }

    private static Model3D? CreateNormalizedModel(MeshGeometry3D mesh)
    {
        if (mesh.Positions.Count == 0) return null;
        var minX = mesh.Positions.Min(p => p.X); var maxX = mesh.Positions.Max(p => p.X);
        var minY = mesh.Positions.Min(p => p.Y); var maxY = mesh.Positions.Max(p => p.Y);
        var minZ = mesh.Positions.Min(p => p.Z); var maxZ = mesh.Positions.Max(p => p.Z);
        var center = new Vector3D((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2);
        var span = Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ));
        var scale = span > 0 ? 3.0 / span : 1;
        for (var i = 0; i < mesh.Positions.Count; i++)
        {
            var p = mesh.Positions[i];
            mesh.Positions[i] = new Point3D((p.X - center.X) * scale, (p.Y - center.Y) * scale, (p.Z - center.Z) * scale);
        }
        return new GeometryModel3D(mesh, new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(190, 198, 210))));
    }

    private async Task<Model3D?> ParseGlbAsync(byte[] bytes, string sourceUrl, CancellationToken ct)
    {
        if (bytes.Length < 20 || !bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0x67, 0x6C, 0x54, 0x46 })) return null;
        var offset = 12;
        byte[]? jsonBytes = null;
        byte[]? binaryChunk = null;
        while (offset + 8 <= bytes.Length)
        {
            var length = BitConverter.ToInt32(bytes, offset); var type = BitConverter.ToUInt32(bytes, offset + 4); offset += 8;
            if (length < 0 || offset + length > bytes.Length) return null;
            if (type == 0x4E4F534A) jsonBytes = bytes.AsSpan(offset, length).ToArray();
            else if (type == 0x004E4942) binaryChunk = bytes.AsSpan(offset, length).ToArray();
            offset += length;
        }
        return jsonBytes is null ? null : await ParseGltfAsync(jsonBytes, binaryChunk, sourceUrl, ct);
    }

    private async Task<Model3D?> ParseGltfAsync(byte[] jsonBytes, byte[]? binaryChunk, string sourceUrl, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(jsonBytes);
        var root = document.RootElement;
        var buffers = new List<byte[]>();
        if (root.TryGetProperty("buffers", out var bufferArray) && bufferArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var buffer in bufferArray.EnumerateArray())
            {
                if (!buffer.TryGetProperty("uri", out var uriValue))
                {
                    if (binaryChunk is null) return null;
                    buffers.Add(binaryChunk);
                    continue;
                }
                var uri = uriValue.GetString() ?? string.Empty;
                if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    var comma = uri.IndexOf(',');
                    if (comma < 0 || !uri.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
                    buffers.Add(Convert.FromBase64String(uri.Substring(comma + 1)));
                }
                else
                {
                    var bufferUri = new Uri(new Uri(sourceUrl), uri);
                    buffers.Add(await ModService.SharedHttpClient.GetByteArrayAsync(bufferUri, ct));
                }
            }
        }

        if (!root.TryGetProperty("accessors", out var accessors) || !root.TryGetProperty("bufferViews", out var views) ||
            !root.TryGetProperty("meshes", out var meshes) || meshes.ValueKind != JsonValueKind.Array)
            return null;

        var mesh = new MeshGeometry3D();
        foreach (var sourceMesh in meshes.EnumerateArray())
        {
            if (!sourceMesh.TryGetProperty("primitives", out var primitives) || primitives.ValueKind != JsonValueKind.Array) continue;
            foreach (var primitive in primitives.EnumerateArray())
            {
                if (primitive.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4) continue;
                if (!primitive.TryGetProperty("attributes", out var attributes) || !attributes.TryGetProperty("POSITION", out var positionIndex)) continue;
                var positionAccessor = accessors[positionIndex.GetInt32()];
                if (!TryReadGltfAccessor(positionAccessor, views, buffers, 3, out var points)) continue;
                var localBase = mesh.Positions.Count;
                foreach (var point in points) mesh.Positions.Add(point);

                var indices = new List<int>();
                if (primitive.TryGetProperty("indices", out var indexValue))
                {
                    if (!TryReadGltfIndices(accessors[indexValue.GetInt32()], views, buffers, out indices)) continue;
                }
                else
                {
                    indices.AddRange(Enumerable.Range(0, points.Count));
                }
                for (var i = 0; i + 2 < indices.Count; i += 3)
                {
                    var a = indices[i]; var b = indices[i + 1]; var d = indices[i + 2];
                    if (a < 0 || b < 0 || d < 0 || a >= points.Count || b >= points.Count || d >= points.Count) continue;
                    mesh.TriangleIndices.Add(localBase + a); mesh.TriangleIndices.Add(localBase + b); mesh.TriangleIndices.Add(localBase + d);
                }
            }
        }
        return CreateNormalizedModel(mesh);
    }

    private static bool TryReadGltfAccessor(JsonElement accessor, JsonElement views, IReadOnlyList<byte[]> buffers, int components, out List<Point3D> points)
    {
        points = [];
        if (accessor.GetProperty("componentType").GetInt32() != 5126 || accessor.GetProperty("type").GetString() != "VEC3") return false;
        var view = views[accessor.GetProperty("bufferView").GetInt32()];
        var bufferIndex = view.GetProperty("buffer").GetInt32(); if (bufferIndex < 0 || bufferIndex >= buffers.Count) return false;
        var data = buffers[bufferIndex]; var viewOffset = view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0;
        var accessorOffset = accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0;
        var stride = view.TryGetProperty("byteStride", out var strideValue) ? strideValue.GetInt32() : components * 4;
        var count = accessor.GetProperty("count").GetInt32();
        if (count < 1 || count > 2_000_000 || stride < components * 4) return false;
        for (var i = 0; i < count; i++)
        {
            var offset = viewOffset + accessorOffset + i * stride;
            if (offset < 0 || offset + 12 > data.Length) return false;
            points.Add(new Point3D(BitConverter.ToSingle(data, offset), BitConverter.ToSingle(data, offset + 4), BitConverter.ToSingle(data, offset + 8)));
        }
        return true;
    }

    private static bool TryReadGltfIndices(JsonElement accessor, JsonElement views, IReadOnlyList<byte[]> buffers, out List<int> indices)
    {
        indices = [];
        var componentType = accessor.GetProperty("componentType").GetInt32();
        var componentSize = componentType switch { 5121 => 1, 5123 => 2, 5125 => 4, _ => 0 };
        if (componentSize == 0 || accessor.GetProperty("type").GetString() != "SCALAR") return false;
        var view = views[accessor.GetProperty("bufferView").GetInt32()];
        var bufferIndex = view.GetProperty("buffer").GetInt32(); if (bufferIndex < 0 || bufferIndex >= buffers.Count) return false;
        var data = buffers[bufferIndex]; var offset = (view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
        var count = accessor.GetProperty("count").GetInt32(); if (count < 1 || count > 6_000_000 || offset < 0 || offset + (long)count * componentSize > data.Length) return false;
        for (var i = 0; i < count; i++)
        {
            var at = offset + i * componentSize;
            var value = componentType switch { 5121 => data[at], 5123 => BitConverter.ToUInt16(data, at), 5125 => (int)BitConverter.ToUInt32(data, at), _ => 0 };
            indices.Add(value);
        }
        return true;
    }

    private void UpdateModelCamera()
    {
        var yaw=_modelYaw*Math.PI/180d; var pitch=_modelPitch*Math.PI/180d; var cp=Math.Cos(pitch); var dir=new Vector3D(Math.Sin(yaw)*cp,Math.Sin(pitch),Math.Cos(yaw)*cp); var pos=new Point3D(_modelTarget.X-dir.X*_modelDistance,_modelTarget.Y-dir.Y*_modelDistance,_modelTarget.Z-dir.Z*_modelDistance); ModDetailsCamera.Position=pos; ModDetailsCamera.LookDirection=new Vector3D(dir.X*_modelDistance,dir.Y*_modelDistance,dir.Z*_modelDistance);
    }
    private void ResetModelCamera(){_modelYaw=0;_modelPitch=8;_modelDistance=5;_modelTarget=new Vector3D(0,0,0);UpdateModelCamera();}
    private void ModelStudioLight_Click(object sender, RoutedEventArgs e)
    {
        _modelStudioLightingEnabled = !_modelStudioLightingEnabled;
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight { Color = _modelStudioLightingEnabled ? Color.FromRgb(112, 117, 127) : Color.FromRgb(42, 46, 54) });
        if (_modelStudioLightingEnabled)
        {
            lights.Children.Add(new DirectionalLight { Color = Colors.White, Direction = new Vector3D(-1, -1, -2) });
            lights.Children.Add(new DirectionalLight { Color = Color.FromRgb(175, 199, 255), Direction = new Vector3D(1, -0.5, 1) });
        }
        ModDetailsStudioLights.Content = lights;
        ModDetailsStudioLightButton.Content = _modelStudioLightingEnabled ? "Студійне світло: ON" : "Студійне світло: OFF";
    }

    private void ModelCamera_Click(object sender, RoutedEventArgs e){var tag=(sender as Button)?.Tag?.ToString();switch(tag){case "Front":_modelYaw=0;_modelPitch=8;break;case "Side":_modelYaw=90;_modelPitch=8;break;case "Back":_modelYaw=180;_modelPitch=8;break;case "Top":_modelYaw=0;_modelPitch=85;break;default:ResetModelCamera();return;}UpdateModelCamera();}
    private void ModelViewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e){_modelOrbiting=true;_modelLastPoint=e.GetPosition((IInputElement)sender);((UIElement)sender).CaptureMouse();}
    private void ModelViewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e){_modelOrbiting=false;((UIElement)sender).ReleaseMouseCapture();}
    private void ModelViewport_MouseRightButtonDown(object sender, MouseButtonEventArgs e){_modelPanning=true;_modelLastPoint=e.GetPosition((IInputElement)sender);((UIElement)sender).CaptureMouse();}
    private void ModelViewport_MouseRightButtonUp(object sender, MouseButtonEventArgs e){_modelPanning=false;((UIElement)sender).ReleaseMouseCapture();}
    private void ModelViewport_MouseMove(object sender, MouseEventArgs e){if(!_modelOrbiting&&!_modelPanning)return;var p=e.GetPosition((IInputElement)sender);var dx=p.X-_modelLastPoint.X;var dy=p.Y-_modelLastPoint.Y;_modelLastPoint=p;if(_modelOrbiting){_modelYaw+=dx*0.5;_modelPitch=Math.Clamp(_modelPitch-dy*0.5,-85,85);}else{_modelTarget.X-=dx*0.005*_modelDistance;_modelTarget.Y+=dy*0.005*_modelDistance;}UpdateModelCamera();}
    private void ModelViewport_MouseWheel(object sender, MouseWheelEventArgs e){_modelDistance=Math.Clamp(_modelDistance*(e.Delta>0?0.9:1.1),1.2,20);UpdateModelCamera();}


    private async void ModDetailsVideo_Click(object sender, RoutedEventArgs e)
    {
        await OpenDetailsVideoAsync();
    }

    private async void ModDetailsVideoPreview_Click(object sender, RoutedEventArgs e)
    {
        await OpenDetailsVideoAsync();
    }

    private async Task OpenDetailsVideoAsync()
    {
        if (_selectedMod is null || DataContext is not MainViewModel vm)
            return;

        try
        {
            if (string.IsNullOrWhiteSpace(_detailsVideoUrl))
            {
                _detailsVideoUrl = await vm.GetModYouTubeUrlAsync(
                    _selectedMod, _detailsCts?.Token ?? CancellationToken.None);
            }

            if (!Uri.TryCreate(_detailsVideoUrl, UriKind.Absolute, out var videoUri) ||
                videoUri.Scheme != Uri.UriSchemeHttps ||
                !(videoUri.Host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                  videoUri.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
                  videoUri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            Process.Start(new ProcessStartInfo(videoUri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private static string? ExtractYouTubeVideoId(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;

        if (uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.Trim('/').Split('/')[0];

        if (uri.AbsolutePath.Equals("/watch", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pieces = part.Split('=', 2);
                if (pieces.Length == 2 && pieces[0].Equals("v", StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(pieces[1]);
            }
        }

        if (uri.AbsolutePath.StartsWith("/shorts/", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault();

        return null;
    }

    private void DismissUpdateToast_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.IsUpdateToastVisible = false;
            vm.ToastUpdateMod = null;
        }
    }

    private void CloseModDetails_Click(object sender, RoutedEventArgs e) => CloseModDetails();

    private void ModDetailsOverlay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ModDetailsOverlay))
            CloseModDetails();
    }

    private void ModDetailsPanel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) =>
        e.Handled = true;

    private async void ModDetailsInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod?.IsExternalInstallOnly == true)
        {
            if (Uri.TryCreate(_selectedMod.SourceUrl, UriKind.Absolute, out var nexusUri) &&
                (nexusUri.Scheme == Uri.UriSchemeHttps || nexusUri.Scheme == Uri.UriSchemeHttp) &&
                (nexusUri.Host.Equals("nexusmods.com", StringComparison.OrdinalIgnoreCase) ||
                 nexusUri.Host.EndsWith(".nexusmods.com", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(nexusUri.AbsoluteUri) { UseShellExecute = true });
                }
                catch { }
            }

            return;
        }
        if (_selectedMod is null || DataContext is not MainViewModel vm)
            return;

        if (!_selectedMod.CanInstall)
            return;

        await vm.DownloadCommand.ExecuteAsync(_selectedMod);
        ModDetailsInstallButton.Content = _selectedMod.IsInstalled ? "Оновити" : "Встановити";
        ModDetailsRemoveButton.IsEnabled = _selectedMod.IsInstalled;
    }

    private async void ModDetailsRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod is null || DataContext is not MainViewModel vm)
            return;

        await vm.RemoveCommand.ExecuteAsync(_selectedMod);
        ModDetailsRemoveButton.IsEnabled = _selectedMod.IsInstalled;
        ModDetailsInstallButton.Content = _selectedMod.IsInstalled ? "Оновити" : "Встановити";
    }

    private void ModDetailsGitHub_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod is null ||
            !Uri.TryCreate(_selectedMod.SourceUrl, UriKind.Absolute, out var sourceUri) ||
            sourceUri.Scheme != Uri.UriSchemeHttps ||
            !(sourceUri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
              sourceUri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(sourceUri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void CloseModDetails()
    {
        _detailsCts?.Cancel();
        ModDetailsOverlay.Visibility = Visibility.Collapsed;
        _selectedMod = null;
    }

    private static T? FindVisualParent<T>(DependencyObject? source) where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = current.GetSafeParent();
        }
        return null;
    }

    private void InitializeSystemTray()
    {
        if (_trayIcon is not null)
            return;

        _trayMenu = new Forms.ContextMenuStrip();
        _trayOpenItem = new Forms.ToolStripMenuItem();
        _trayLaunchItem = new Forms.ToolStripMenuItem();
        _trayExitItem = new Forms.ToolStripMenuItem();

        _trayOpenItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(ShowFromTray));
        _trayLaunchItem.Click += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
                vm.LaunchGameCommand.Execute(null);
        };
        _trayExitItem.Click += (_, _) => ExitCompletely();

        _trayMenu.Items.AddRange(new Forms.ToolStripItem[]
        {
            _trayOpenItem,
            _trayLaunchItem,
            new Forms.ToolStripSeparator(),
            _trayExitItem
        });

        var icon = TryGetApplicationIcon();
        _trayIcon = new Forms.NotifyIcon
        {
            Text = LocalizationService.T("TrayTooltip", "uk"),
            Icon = icon,
            ContextMenuStrip = _trayMenu,
            Visible = false
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(ShowFromTray));
    }

    private static DrawingIcon TryGetApplicationIcon()
    {
        try
        {
            var executable = Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(executable) && File.Exists(executable))
            {
                var icon = DrawingIcon.ExtractAssociatedIcon(executable);
                if (icon is not null)
                    return icon;
            }
        }
        catch
        {
        }

        return System.Drawing.SystemIcons.Application;
    }

    private void UpdateTrayLocalization()
    {
        if (_trayIcon is null || _trayMenu is null)
            return;

        var language = DataContext is MainViewModel vm ? vm.Language : "uk";
        _trayIcon.Text = LocalizationService.T("TrayTooltip", language);
        if (_trayOpenItem is not null)
            _trayOpenItem.Text = LocalizationService.T("TrayOpen", language);
        if (_trayLaunchItem is not null)
            _trayLaunchItem.Text = LocalizationService.T("TrayLaunch", language);
        if (_trayExitItem is not null)
            _trayExitItem.Text = LocalizationService.T("TrayExit", language);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowProcessClose)
            return;

        if (DataContext is MainViewModel vm && vm.Config.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            HideToTray();
        }
    }

    private void HideToTray()
    {
        if (_trayIcon is null)
            InitializeSystemTray();

        if (_trayIcon is not null)
        {
            UpdateTrayLocalization();
            _trayIcon.Visible = true;
        }

        ShowInTaskbar = false;
        Hide();
        UpdateEcoMode();
        UpdateWallpaperPlaybackState();
    }

    private void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        if (_trayIcon is not null)
            _trayIcon.Visible = false;
        AnimateWindowContentEntry();
        UpdateEcoMode();
        UpdateWallpaperPlaybackState();
    }

    private void ExitCompletely()
    {
        if (DataContext is MainViewModel vm)
            vm.LeaveOnlineNow();

        _allowProcessClose = true;
        if (_trayIcon is not null)
            _trayIcon.Visible = false;

        Close();
    }

    private void UpdateGameRuntimeState()
    {
        var gameRunning = false;
        try
        {
            var processes = Process.GetProcessesByName("TheLongDrive");
            gameRunning = processes.Length > 0;
            foreach (var process in processes)
                process.Dispose();
        }
        catch
        {
        }

        if (gameRunning != _gameWasRunning)
        {
            _gameWasRunning = gameRunning;
            if (gameRunning &&
                DataContext is MainViewModel vm &&
                vm.Config.MinimizeToTrayOnGameLaunch &&
                IsVisible)
            {
                HideToTray();
            }
        }

        UpdateEcoMode();
        UpdateWallpaperPlaybackState();
    }

    private void UpdateEcoMode()
    {
        var shouldBeIdle = _gameWasRunning ||
                           !IsVisible ||
                           WindowState == WindowState.Minimized;
        if (shouldBeIdle == _ecoModeActive)
            return;

        _ecoModeActive = shouldBeIdle;
        if (shouldBeIdle)
        {
            _liveBackgroundStoryboard?.Pause(this);
            LiveBackgroundLayer.Visibility = Visibility.Collapsed;
            _gameLogTimer.Stop();
            _gameProcessTimer.Interval = TimeSpan.FromSeconds(5);
            _ = Task.Run(TrimCurrentProcessWorkingSet);
        }
        else
        {
            _gameProcessTimer.Interval = TimeSpan.FromSeconds(2);
            _gameLogTimer.Interval = TimeSpan.FromSeconds(1);
            if (!_gameLogTimer.IsEnabled)
                _gameLogTimer.Start();

            if (DataContext is MainViewModel vm && vm.IsLiveAnimatedBackground)
                ApplyLiveBackgroundAnimation(true);
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

        if (MaximizeButton is not null)
            MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void Close_Click(object sender, RoutedEventArgs e) =>
        Close();

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel vm)
            return;

        if (e.PropertyName == nameof(MainViewModel.SelectedSection))
            Dispatcher.BeginInvoke(new Action(() => AnimatePageEnter(vm.SelectedSection)));

        if (e.PropertyName == nameof(MainViewModel.IsLiveAnimatedBackground))
            ApplyLiveBackgroundAnimation(vm.IsLiveAnimatedBackground);

        if (e.PropertyName == nameof(MainViewModel.Language))
            RefreshAllLocalizedTexts();
    }

    private void ApplyLiveBackgroundAnimation(bool enabled)
    {
        _liveBackgroundStoryboard?.Remove(this);
        _liveBackgroundStoryboard = null;

        if (!enabled || _ecoModeActive)
        {
            LiveBackgroundLayer.Visibility = Visibility.Collapsed;
            return;
        }

        LiveBackgroundLayer.Visibility = Visibility.Visible;
        var storyboard = (Storyboard)FindResource("LiveBackgroundStoryboard");
        _liveBackgroundStoryboard = storyboard.Clone();
        _liveBackgroundStoryboard.Begin(this, true);
    }

    private void AnimatePageEnter(string section)
    {
        FrameworkElement target = section switch
        {
            "Catalog" => CatalogPage,
            "Installed" => InstalledPage,
            "Settings" => SettingsPage,
            _ => HomePage
        };

        var storyboard = (Storyboard)FindResource("PageEnterAnimation");
        var animation = storyboard.Clone();
        target.Opacity = 0;
        if (target.RenderTransform is TranslateTransform translate)
            translate.Y = 10;
        animation.Begin(target, true);
    }

    private void SettingsNav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string section })
            SelectSettingsTab(section);
    }

    private void SelectSettingsTab(string section, bool scrollToTop = true)
    {
        _settingsActiveTab = section;
        var panels = new (string Key, UIElement Panel)[]
        {
            ("General", SettingsPanelGeneral), ("Appearance", SettingsPanelAppearance),
            ("Game", SettingsPanelGame), ("Storage", SettingsPanelStorage),
            ("Privacy", SettingsPanelPrivacy), ("Notifications", SettingsPanelNotifications),
            ("About", SettingsPanelAbout)
        };
        foreach (var (key, panel) in panels)
            panel.Visibility = string.Equals(key, section, StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;

        var isLight = IsSettingsLightTheme();
        var navVm = DataContext as MainViewModel;
        var navFirst = navVm is not null
            ? ParseHexColor(navVm.Config.AccentGradientColor1, System.Windows.Media.Color.FromRgb(44, 199, 201))
            : System.Windows.Media.Color.FromRgb(44, 199, 201);
        var navSecond = navVm is not null
            ? ParseHexColor(navVm.Config.AccentGradientColor2, navFirst)
            : navFirst;
        var navBrush = CreateAccentBrush(navFirst, navSecond, navVm?.Config.AccentMode);
        var navForeground = CreateAccentForeground(navFirst, navSecond, navVm?.Config.AccentMode);

        foreach (var button in _settingsNavButtons)
        {
            var selected = string.Equals(button.Tag?.ToString(), section, StringComparison.OrdinalIgnoreCase);
            button.Background = selected
                ? navBrush
                : new SolidColorBrush(isLight
                    ? System.Windows.Media.Color.FromRgb(241, 245, 249)
                    : System.Windows.Media.Color.FromArgb(0, 13, 20, 33));
            button.BorderBrush = selected
                ? navBrush
                : new SolidColorBrush(isLight
                    ? System.Windows.Media.Color.FromRgb(203, 213, 225)
                    : System.Windows.Media.Color.FromRgb(32, 43, 61));
            button.Foreground = selected
                ? navForeground
                : new SolidColorBrush(isLight
                    ? System.Windows.Media.Color.FromRgb(71, 85, 105)
                    : System.Windows.Media.Color.FromRgb(167, 180, 200));
        }

        var titleKey = section switch
        {
            "Appearance" => "SettingsTabAppearance", "Game" => "SettingsTabGame",
            "Storage" => "SettingsTabStorage", "Privacy" => "SettingsTabPrivacy",
            "Notifications" => "SettingsTabNotifications", "About" => "SettingsTabAbout",
            _ => "SettingsTabGeneral"
        };
        var descriptionKey = section switch
        {
            "Appearance" => "SettingsDescAppearance", "Game" => "SettingsDescGame",
            "Storage" => "SettingsDescStorage", "Privacy" => "SettingsDescPrivacy",
            "Notifications" => "SettingsDescNotifications", "About" => "SettingsDescAbout",
            _ => "SettingsDescGeneral"
        };
        SettingsSectionTitle.Text = LocalizationService.T(titleKey, SettingsLanguage);
        SettingsSectionDescription.Text = LocalizationService.T(descriptionKey, SettingsLanguage);
        if (scrollToTop)
            SettingsContentScroll.ScrollToTop();
        if (section == "Appearance") UpdateColorPickerFromTarget();

        if (section == "Storage")
        {
            RefreshSettingsInstalledModFiles();
            RefreshSettingsStorageOverview();
        }
    }

    private void SettingsConfig_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        vm.MarkSettingsChange();

        if (e.PropertyName == nameof(AppConfig.AutoStartWithWindows))
            ApplyWindowsStartupSetting();

        if (e.PropertyName is nameof(AppConfig.Theme) or nameof(AppConfig.AccentColor)
            or nameof(AppConfig.AccentMode) or nameof(AppConfig.AccentGradientColor1)
            or nameof(AppConfig.AccentGradientColor2) or nameof(AppConfig.TransparentIslands)
            or nameof(AppConfig.CardBackdropOpacity) or nameof(AppConfig.InterfaceCornerRadius))
        {
            if (_isDraggingPalette &&
                (e.PropertyName is nameof(AppConfig.AccentColor)
                    or nameof(AppConfig.AccentMode)
                    or nameof(AppConfig.AccentGradientColor1)
                    or nameof(AppConfig.AccentGradientColor2)))
            {
                QueuePaletteAppearanceRefresh();
            }
            else
            {
                ApplySettingsAppearance();
            }
        }

        if (e.PropertyName is nameof(AppConfig.NavigationPosition)
            or nameof(AppConfig.NavigationDisplayMode)
            or nameof(AppConfig.NavigationStyle))
        {
            ApplyNavigationLayout();
        }
        if (e.PropertyName == nameof(AppConfig.NavItemsOrder))
        {
            ApplyNavigationOrder();
            RebuildNavigationOrderEditor();
        }

        if (!_isDraggingNavigation &&
            (e.PropertyName is nameof(AppConfig.NavCustomXPercent) or nameof(AppConfig.NavCustomYPercent)))
        {
            ApplySavedNavigationPosition();
            ApplyNavigationContentInset();
        }

        if (e.PropertyName == nameof(AppConfig.CustomNotificationSoundPath))
            OnPropertyChanged(nameof(CustomNotificationSoundStatusText));

        if (e.PropertyName == nameof(AppConfig.CustomBackgroundPath))
        {
            _ = LoadCustomWallpaperAsync();
            ApplySettingsAppearance();
        }
        else if (e.PropertyName == nameof(AppConfig.BackgroundMediaOpacity))
        {
            ApplyWallpaperMediaOpacity();
        }

        if (e.PropertyName is nameof(AppConfig.ModsPath) or nameof(AppConfig.CacheSizeBytes)
            or nameof(AppConfig.GamePath))
        {
            RefreshSettingsStorageOverview();
            RefreshSettingsInstalledModFiles();
        }

        if (e.PropertyName is nameof(AppConfig.NotificationsEnabled)
            or nameof(AppConfig.NotificationSound)
            or nameof(AppConfig.NotifyNewVersion)
            or nameof(AppConfig.NotifyModInstallComplete)
            or nameof(AppConfig.NotifyModErrors))
        {
            SettingsSaveStatus = "Notification preferences saved automatically.";
        }
        else
        {
            SettingsSaveStatus = "Зміни автоматично збережено в config.json.";
        }

        RefreshSettingsBindings();
    }

    private void ApplyNavigationOrder()
    {
        if (MainNavigationStack is null || DataContext is not MainViewModel vm) return;
        var buttons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase)
        {
            ["Home"] = MainNavHomeButton, ["Catalog"] = MainNavCatalogButton,
            ["Installed"] = MainNavInstalledButton, ["Logs"] = MainNavLogsButton,
            ["Settings"] = MainNavSettingsButton
        };
        MainNavigationStack.Children.Clear();
        foreach (var key in vm.Config.NavItemsOrder)
            if (buttons.Remove(key, out var button)) MainNavigationStack.Children.Add(button);
        foreach (var key in AppConfig.DefaultNavItemsOrder)
            if (buttons.Remove(key, out var button)) MainNavigationStack.Children.Add(button);
    }

    private void RebuildNavigationOrderEditor()
    {
        if (NavigationOrderList is null || DataContext is not MainViewModel vm) return;
        NavigationOrderList.Children.Clear();
        for (var i = 0; i < vm.Config.NavItemsOrder.Count; i++)
        {
            var key = vm.Config.NavItemsOrder[i];
            var locKey = key switch
            {
                "Home" => "NavHome", "Catalog" => "NavCatalog", "Installed" => "NavInstalled",
                "Logs" => "NavLogs", "Settings" => "NavSettings", _ => "NavHome"
            };
            var label = new TextBlock
            {
                Text = LocalizationService.T(locKey, SettingsLanguage), FontSize = 12,
                FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(label);
            var up = new Button
            {
                Content = "↑", Width = 30, Height = 28, Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 5, 0), Tag = $"{key}|-1",
                ToolTip = LocalizationService.T("SettingsMoveUp", SettingsLanguage), IsEnabled = i > 0
            };
            up.SetResourceReference(Control.BackgroundProperty, "InputBackground");
            up.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
            up.SetResourceReference(Control.BorderBrushProperty, "BorderSubtleBrush");
            up.Click += NavigationOrderMove_Click; Grid.SetColumn(up, 1); grid.Children.Add(up);
            var down = new Button
            {
                Content = "↓", Width = 30, Height = 28, Padding = new Thickness(0),
                Tag = $"{key}|1", ToolTip = LocalizationService.T("SettingsMoveDown", SettingsLanguage),
                IsEnabled = i < vm.Config.NavItemsOrder.Count - 1
            };
            down.SetResourceReference(Control.BackgroundProperty, "InputBackground");
            down.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
            down.SetResourceReference(Control.BorderBrushProperty, "BorderSubtleBrush");
            down.Click += NavigationOrderMove_Click; Grid.SetColumn(down, 2); grid.Children.Add(down);
            var row = new Border
            {
                CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 4, 6, 4), Margin = new Thickness(0, 0, 0, 6), Child = grid
            };
            row.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
            row.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
            NavigationOrderList.Children.Add(row);
        }
    }

    private void NavigationOrderMove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string moveTag } || DataContext is not MainViewModel vm) return;
        var parts = moveTag.Split('|');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var offset)) return;
        var order = vm.Config.NavItemsOrder.ToList();
        var index = order.FindIndex(x => string.Equals(x, parts[0], StringComparison.OrdinalIgnoreCase));
        var next = index + offset;
        if (index < 0 || next < 0 || next >= order.Count) return;
        (order[index], order[next]) = (order[next], order[index]);
        vm.Config.NavItemsOrder = order;
    }

    private void ApplyNavigationLayout()
    {
        if (DataContext is not MainViewModel vm ||
            NavigationWorkingArea is null ||
            MainSidebarLayoutGrid is null)
            return;

        var horizontal = vm.Config.NavigationPosition is "Top" or "Bottom";
        var expanded = vm.Config.NavigationDisplayMode == "Expanded";
        var docked = vm.Config.NavigationStyle == "Docked";
        var radius = Math.Clamp(vm.Config.InterfaceCornerRadius, 4d, 20d);
        var areaWidth = Math.Max(1d, NavigationWorkingArea.ActualWidth);
        var areaHeight = Math.Max(1d, NavigationWorkingArea.ActualHeight);

        const double buttonBaseHeight = 48d;
        const double buttonGap = 4d;
        var buttonBaseWidth = expanded ? (horizontal ? 112d : 130d) : 48d;
        var preferredWidth = horizontal
            ? 40d + 36d + (5d * (buttonBaseWidth + buttonGap)) + 50d + 18d
            : expanded ? 150d : 72d;
        var preferredHeight = horizontal
            ? 72d
            : 48d + 32d + (5d * (buttonBaseHeight + buttonGap)) + 54d;

        var scale = 1d;
        if (areaWidth > 1d && areaHeight > 1d)
        {
            scale = Math.Min(1d, Math.Min(
                areaWidth / Math.Max(1d, preferredWidth),
                areaHeight / Math.Max(1d, preferredHeight)));
        }
        scale = Math.Clamp(scale, 0.05d, 1d);

        var scaledButtonWidth = buttonBaseWidth * scale;
        var scaledButtonHeight = (horizontal ? 44d : buttonBaseHeight) * scale;
        var gap = buttonGap * scale;
        var panelWidth = docked && horizontal
            ? areaWidth
            : Math.Min(areaWidth, preferredWidth * scale);
        var panelHeight = docked && !horizontal
            ? areaHeight
            : Math.Min(areaHeight, preferredHeight * scale);
        var orientationChanged = (MainNavigationStack.Orientation == Orientation.Horizontal) != horizontal;

        Grid.SetColumn(MainSidebar, horizontal
            ? 1
            : vm.Config.NavigationPosition == "Right" ? 2 : 0);
        Grid.SetRow(MainSidebar, vm.Config.NavigationPosition switch
        {
            "Top" => 0,
            "Bottom" => 2,
            _ => 1
        });
        MainSidebar.Width = panelWidth;
        MainSidebar.Height = panelHeight;
        MainSidebar.Margin = horizontal
            ? new Thickness(0d, 6d, 0d, 6d)
            : new Thickness(0d);
        MainSidebar.Padding = horizontal
            ? new Thickness(8d * scale, 4d * scale, 8d * scale, 4d * scale)
            : new Thickness(0d);
        MainSidebar.HorizontalAlignment = HorizontalAlignment.Left;
        MainSidebar.VerticalAlignment = VerticalAlignment.Top;
        MainSidebar.BorderThickness = docked && !horizontal
            ? vm.Config.NavigationPosition == "Right" ? new Thickness(1d, 0d, 0d, 0d) : new Thickness(0d, 0d, 1d, 0d)
            : new Thickness(1d);
        MainSidebar.CornerRadius = docked
            ? vm.Config.NavigationPosition switch
            {
                "Left" => new CornerRadius(0d, radius, radius, 0d),
                "Right" => new CornerRadius(radius, 0d, 0d, radius),
                "Top" => new CornerRadius(0d, 0d, radius, radius),
                _ => new CornerRadius(radius, radius, 0d, 0d)
            }
            : new CornerRadius(radius);
        MainSidebar.Effect = docked
            ? null
            : new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 18d,
                ShadowDepth = 3d,
                Opacity = 0.22d,
                Color = System.Windows.Media.Color.FromRgb(0, 0, 0)
            };

        MainSidebarLayoutGrid.RowDefinitions.Clear();
        MainSidebarLayoutGrid.ColumnDefinitions.Clear();

        if (horizontal)
        {
            MainSidebarLayoutGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1d, GridUnitType.Star) });
            MainSidebarLayoutGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40d * scale) });
            MainSidebarLayoutGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36d * scale) });
            MainSidebarLayoutGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            MainSidebarLayoutGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50d * scale) });

            Grid.SetRow(MainNavigationLogo, 0);
            Grid.SetColumn(MainNavigationLogo, 0);
            Grid.SetRow(NavigationDragHandle, 0);
            Grid.SetColumn(NavigationDragHandle, 1);
            Grid.SetRow(MainNavigationStack, 0);
            Grid.SetColumn(MainNavigationStack, 2);
            Grid.SetRow(MainNavigationFolderButton, 0);
            Grid.SetColumn(MainNavigationFolderButton, 3);

            MainNavigationLogo.Width = 36d * scale;
            MainNavigationLogo.Height = 36d * scale;
            MainNavigationLogo.Margin = new Thickness(2d * scale);
            NavigationDragHandle.Width = 32d;
            NavigationDragHandle.Height = 32d;
            NavigationDragHandle.Padding = new Thickness(0d);
            NavigationDragHandle.Margin = new Thickness(0d);
            NavigationDragHandle.HorizontalAlignment = HorizontalAlignment.Center;
            NavigationDragHandle.VerticalAlignment = VerticalAlignment.Center;
            MainNavigationStack.Orientation = Orientation.Horizontal;
            MainNavigationStack.Margin = new Thickness(0d);
            MainNavigationStack.HorizontalAlignment = HorizontalAlignment.Center;
            MainNavigationStack.VerticalAlignment = VerticalAlignment.Center;
        }
        else
        {
            MainSidebarLayoutGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1d, GridUnitType.Star) });
            MainSidebarLayoutGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48d * scale) });
            MainSidebarLayoutGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32d * scale) });
            MainSidebarLayoutGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1d, GridUnitType.Star) });
            MainSidebarLayoutGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52d * scale) });

            Grid.SetRow(MainNavigationLogo, 0);
            Grid.SetColumn(MainNavigationLogo, 0);
            Grid.SetRow(NavigationDragHandle, 1);
            Grid.SetColumn(NavigationDragHandle, 0);
            Grid.SetRow(MainNavigationStack, 2);
            Grid.SetColumn(MainNavigationStack, 0);
            Grid.SetRow(MainNavigationFolderButton, 3);
            Grid.SetColumn(MainNavigationFolderButton, 0);

            MainNavigationLogo.Width = 42d * scale;
            MainNavigationLogo.Height = 42d * scale;
            MainNavigationLogo.Margin = new Thickness(0d);
            NavigationDragHandle.Width = 32d;
            NavigationDragHandle.Height = 32d;
            NavigationDragHandle.Padding = new Thickness(0d);
            NavigationDragHandle.Margin = new Thickness(0d);
            NavigationDragHandle.HorizontalAlignment = HorizontalAlignment.Center;
            NavigationDragHandle.VerticalAlignment = VerticalAlignment.Center;
            MainNavigationStack.Orientation = Orientation.Vertical;
            MainNavigationStack.Margin = new Thickness(4d * scale, 0d, 4d * scale, 0d);
            MainNavigationStack.HorizontalAlignment = HorizontalAlignment.Center;
            MainNavigationStack.VerticalAlignment = VerticalAlignment.Center;
        }

        var labels = new[]
        {
            MainNavHomeLabel, MainNavCatalogLabel, MainNavInstalledLabel,
            MainNavLogsLabel, MainNavSettingsLabel
        };
        foreach (var label in labels)
        {
            label.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            label.Margin = new Thickness(7d * scale, 0d, 0d, 0d);
            label.FontSize = 12d * scale;
        }

        var buttons = new[]
        {
            MainNavHomeButton, MainNavCatalogButton, MainNavInstalledButton,
            MainNavLogsButton, MainNavSettingsButton
        };
        foreach (var button in buttons)
        {
            var previousWidth = button.ActualWidth;
            var previousHeight = button.ActualHeight;
            button.BeginAnimation(FrameworkElement.WidthProperty, null);
            button.BeginAnimation(FrameworkElement.HeightProperty, null);
            button.Width = scaledButtonWidth;
            button.Height = scaledButtonHeight;
            if (orientationChanged && previousWidth > 0d && Math.Abs(previousWidth - scaledButtonWidth) > 0.5d)
            {
                button.BeginAnimation(FrameworkElement.WidthProperty,
                    new DoubleAnimation(previousWidth, scaledButtonWidth, new Duration(TimeSpan.FromMilliseconds(150d)))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
            }
            if (orientationChanged && previousHeight > 0d && Math.Abs(previousHeight - scaledButtonHeight) > 0.5d)
            {
                button.BeginAnimation(FrameworkElement.HeightProperty,
                    new DoubleAnimation(previousHeight, scaledButtonHeight, new Duration(TimeSpan.FromMilliseconds(150d)))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
            }

            button.Padding = expanded
                ? new Thickness(9d * scale, 7d * scale, 9d * scale, 7d * scale)
                : new Thickness(0d);
            button.Margin = horizontal
                ? new Thickness(gap / 2d, 0d, gap / 2d, 0d)
                : new Thickness(0d, gap / 2d, 0d, gap / 2d);
            button.HorizontalAlignment = HorizontalAlignment.Center;
            button.VerticalAlignment = VerticalAlignment.Center;
            button.HorizontalContentAlignment = expanded
                ? HorizontalAlignment.Left
                : HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
        }

        MainNavigationFolderButton.Width = 48d * scale;
        MainNavigationFolderButton.Height = 48d * scale;
        MainNavigationFolderButton.Padding = new Thickness(0d);
        MainNavigationFolderButton.Margin = new Thickness(0d);
        MainNavigationFolderButton.HorizontalAlignment = HorizontalAlignment.Center;
        MainNavigationFolderButton.VerticalAlignment = VerticalAlignment.Center;
        Panel.SetZIndex(MainSidebar, 0);

        ApplyNavigationContentInset();
        ApplyAppearancePreviewLayout();
    }

    private void ApplySavedNavigationPosition()
    {
        if (DataContext is MainViewModel)
            ApplyNavigationLayout();
    }

    private void NavigationWorkingArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyNavigationLayout();
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyResponsiveHomeLayout();
        ApplyResponsiveCatalogColumns();
    }

    private void ApplyResponsiveHomeLayout()
    {
        var width = MainContentHost?.ActualWidth ?? ActualWidth;
        HomeCardColumns = width < 860d ? 2 : 3;
    }

    private void CatalogResultsHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyResponsiveCatalogColumns();
    }

    private void ApplyResponsiveCatalogColumns()
    {
        if (DataContext is not MainViewModel vm || CatalogResultsHost is null)
            return;

        var width = CatalogResultsHost.ActualWidth;
        if (width <= 0d)
            return;

        var columns = width < 780d ? 2 : width < 1200d ? 3 : 4;
        vm.SetCatalogGridColumns(columns);
    }

    private Rect GetCurrentMonitorWorkAreaDip()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                var screen = Forms.Screen.FromHandle(hwnd);
                var source = PresentationSource.FromVisual(this);
                if (source?.CompositionTarget is not null)
                {
                    var transform = source.CompositionTarget.TransformFromDevice;
                    var topLeft = transform.Transform(new Point(screen.WorkingArea.Left, screen.WorkingArea.Top));
                    var bottomRight = transform.Transform(new Point(screen.WorkingArea.Right, screen.WorkingArea.Bottom));
                    return new Rect(topLeft, bottomRight);
                }
            }
        }
        catch
        {
        }

        return SystemParameters.WorkArea;
    }

    private void ApplyAdaptiveWindowBounds(bool initialPlacement)
    {
        var workArea = GetCurrentMonitorWorkAreaDip();
        var availableWidth = Math.Max(1d, workArea.Width - 24d);
        var availableHeight = Math.Max(1d, workArea.Height - 24d);

        MinWidth = Math.Min(920d, availableWidth);
        MinHeight = Math.Min(580d, availableHeight);
        MaxWidth = Math.Max(MinWidth, workArea.Width);
        MaxHeight = Math.Max(MinHeight, workArea.Height);

        if (WindowState == WindowState.Maximized)
            return;

        if (initialPlacement)
        {
            Width = Math.Clamp(workArea.Width * 0.72d, MinWidth, MaxWidth);
            Height = Math.Clamp(workArea.Height * 0.78d, MinHeight, MaxHeight);
            Left = workArea.Left + Math.Max(0d, (workArea.Width - Width) / 2d);
            Top = workArea.Top + Math.Max(0d, (workArea.Height - Height) / 2d);
            return;
        }

        Width = Math.Min(Width, MaxWidth);
        Height = Math.Min(Height, MaxHeight);

        if (Left + Width > workArea.Right)
            Left = Math.Max(workArea.Left, workArea.Right - Width);
        if (Top + Height > workArea.Bottom)
            Top = Math.Max(workArea.Top, workArea.Bottom - Height);
        if (Left < workArea.Left)
            Left = workArea.Left;
        if (Top < workArea.Top)
            Top = workArea.Top;
    }

    private void ApplyNavigationContentInset()
    {
        if (MainContentHost is null)
            return;

        MainContentHost.Margin = new Thickness(0d);
    }

    private void ApplyAppearancePreviewLayout()
    {
        if (AppearancePreviewLayout is null || DataContext is not MainViewModel vm)
            return;

        var position = vm.Config.NavigationPosition;
        var horizontal = position is "Top" or "Bottom";
        var isLightPreview = vm.Config.Theme switch
        {
            "Light" => true,
            "Dark" or "OLED" => false,
            _ => IsSettingsLightTheme()
        };
        AppearancePreviewThemeText.Text = vm.Config.Theme switch
        {
            "System" => isLightPreview ? "SYSTEM · LIGHT" : "SYSTEM · DARK",
            "Light" => "LIGHT",
            "OLED" => "OLED BLACK",
            _ => "DARK SPACE"
        };
        AppearancePreviewDockText.Text = position switch
        {
            "Right" => "RIGHT DOCK",
            "Top" => "TOP BAR",
            "Bottom" => "BOTTOM DOCK",
            _ => "LEFT DOCK"
        };

        var badgeBackground = new SolidColorBrush(isLightPreview
            ? System.Windows.Media.Color.FromRgb(226, 232, 240)
            : System.Windows.Media.Color.FromRgb(30, 41, 59));
        var badgeForeground = new SolidColorBrush(isLightPreview
            ? System.Windows.Media.Color.FromRgb(51, 65, 85)
            : System.Windows.Media.Color.FromRgb(203, 213, 225));
        AppearancePreviewThemeBadge.Background = badgeBackground;
        AppearancePreviewDockBadge.Background = badgeBackground;
        AppearancePreviewThemeText.Foreground = badgeForeground;
        AppearancePreviewDockText.Foreground = badgeForeground;

        SettingsPreviewCard.Background = vm.Config.Theme == "OLED"
            ? Brushes.Black
            : isLightPreview
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 250, 252))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(14, 23, 39));
        AppearancePreviewSidebar.Background = isLightPreview
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 27, 43));
        AppearancePreviewContent.Background = isLightPreview
            ? Brushes.White
            : vm.Config.Theme == "OLED"
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 8, 10))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(21, 34, 53));

        AppearancePreviewLayout.ColumnDefinitions.Clear();
        AppearancePreviewLayout.RowDefinitions.Clear();

        if (horizontal)
        {
            AppearancePreviewLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1d, GridUnitType.Star) });
            if (position == "Top")
            {
                AppearancePreviewLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30d) });
                AppearancePreviewLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1d, GridUnitType.Star) });
                Grid.SetRow(AppearancePreviewSidebar, 0);
                Grid.SetRow(AppearancePreviewContent, 1);
            }
            else
            {
                AppearancePreviewLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1d, GridUnitType.Star) });
                AppearancePreviewLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30d) });
                Grid.SetRow(AppearancePreviewContent, 0);
                Grid.SetRow(AppearancePreviewSidebar, 1);
            }

            Grid.SetColumn(AppearancePreviewSidebar, 0);
            Grid.SetColumn(AppearancePreviewContent, 0);
            AppearancePreviewSidebar.Width = double.NaN;
            AppearancePreviewSidebar.Height = 30d;
            AppearancePreviewSidebar.Padding = new Thickness(6d, 2d, 6d, 2d);
            AppearancePreviewNavStack.Orientation = Orientation.Horizontal;
            AppearancePreviewNavStack.HorizontalAlignment = HorizontalAlignment.Stretch;
            AppearancePreviewNavStack.VerticalAlignment = VerticalAlignment.Center;
            AppearancePreviewNavItem1.Width = 22d;
            AppearancePreviewNavItem2.Width = 22d;
            AppearancePreviewNavItem3.Width = 22d;
            AppearancePreviewNavItem4.Width = 22d;
        }
        else
        {
            AppearancePreviewLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1d, GridUnitType.Star) });
            AppearancePreviewLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54d) });
            AppearancePreviewLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1d, GridUnitType.Star) });

            Grid.SetRow(AppearancePreviewSidebar, 0);
            Grid.SetRow(AppearancePreviewContent, 0);
            Grid.SetColumn(AppearancePreviewSidebar, position == "Left" ? 0 : 1);
            Grid.SetColumn(AppearancePreviewContent, position == "Left" ? 1 : 0);
            AppearancePreviewSidebar.Width = 54d;
            AppearancePreviewSidebar.Height = double.NaN;
            AppearancePreviewSidebar.Padding = new Thickness(5d, 4d, 5d, 4d);
            AppearancePreviewNavStack.Orientation = Orientation.Vertical;
            AppearancePreviewNavStack.HorizontalAlignment = HorizontalAlignment.Stretch;
            AppearancePreviewNavStack.VerticalAlignment = VerticalAlignment.Center;
            AppearancePreviewNavItem1.Width = double.NaN;
            AppearancePreviewNavItem2.Width = double.NaN;
            AppearancePreviewNavItem3.Width = double.NaN;
            AppearancePreviewNavItem4.Width = double.NaN;
        }
    }

    private void ScheduleSettingsScrollRestore(double offset)
    {
        var generation = ++_settingsScrollRestoreVersion;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            if (generation != _settingsScrollRestoreVersion ||
                SettingsContentScroll is null ||
                !SettingsContentScroll.IsLoaded)
                return;

            SettingsContentScroll.ScrollToVerticalOffset(
                Math.Clamp(offset, 0d, SettingsContentScroll.ScrollableHeight));
        }));
    }

    private void Preview_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        // Hovering/changing a LIVE PREVIEW child must not steal scroll position.
        e.Handled = true;
    }

    private void NavigationDragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel || sender is not Button handle)
            return;

        _isDraggingNavigation = handle.CaptureMouse();
        if (!_isDraggingNavigation)
            return;

        _activeDockZone = null;
        UpdateDockZoneHighlight(null);
        e.Handled = true;
    }

    private void NavigationDragHandle_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingNavigation || e.LeftButton != MouseButtonState.Pressed ||
            NavigationWorkingArea is null)
            return;

        var pointer = e.GetPosition(NavigationWorkingArea);
        _activeDockZone = GetDockZoneAt(pointer, requireDropZone: true);
        UpdateDockZoneHighlight(_activeDockZone);
        e.Handled = true;
    }

    private string? GetDockZoneAt(Point pointer, bool requireDropZone)
    {
        var width = Math.Max(1d, NavigationWorkingArea.ActualWidth);
        var height = Math.Max(1d, NavigationWorkingArea.ActualHeight);
        var distances = new[]
        {
            (Position: "Left", Distance: Math.Max(0d, pointer.X)),
            (Position: "Right", Distance: Math.Max(0d, width - pointer.X)),
            (Position: "Top", Distance: Math.Max(0d, pointer.Y)),
            (Position: "Bottom", Distance: Math.Max(0d, height - pointer.Y))
        };
        var nearest = distances.MinBy(item => item.Distance);
        return requireDropZone && nearest.Distance > 90d ? null : nearest.Position;
    }

    private void NavigationDragHandle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        FinishNavigationDrag(e);
    }

    private void FinishNavigationDrag(MouseButtonEventArgs e)
    {
        if (!_isDraggingNavigation)
            return;

        _isDraggingNavigation = false;
        if (NavigationDragHandle?.IsMouseCaptured == true)
            NavigationDragHandle.ReleaseMouseCapture();

        if (DataContext is MainViewModel vm && NavigationWorkingArea is not null)
        {
            vm.Config.NavigationPosition = _activeDockZone ??
                GetDockZoneAt(e.GetPosition(NavigationWorkingArea), requireDropZone: false) ??
                vm.Config.NavigationPosition;
            vm.Config.NavigationStyle = "Docked";
            ApplyNavigationLayout();
        }

        ApplyNavigationContentInset();
        _activeDockZone = null;
        UpdateDockZoneHighlight(null);
        e.Handled = true;
    }

    private void UpdateDockZoneHighlight(string? position)
    {
        var isDragging = _isDraggingNavigation;
        DockZoneRight.Visibility = isDragging ? Visibility.Visible : Visibility.Collapsed;
        DockZoneTop.Visibility = isDragging ? Visibility.Visible : Visibility.Collapsed;
        DockZoneBottom.Visibility = isDragging ? Visibility.Visible : Visibility.Collapsed;
        DockZoneLeft.Visibility = isDragging ? Visibility.Visible : Visibility.Collapsed;
        foreach (var zone in new[] { DockZoneLeft, DockZoneRight, DockZoneTop, DockZoneBottom })
        {
            zone.Background = (Brush)FindResource("AccentBrush");
            zone.Opacity = position is null ? 0.18d : 0.12d;
        }

        var activeZone = position switch
        {
            "Left" => DockZoneLeft,
            "Right" => DockZoneRight,
            "Top" => DockZoneTop,
            "Bottom" => DockZoneBottom,
            _ => null
        };
        if (activeZone is not null)
            activeZone.Opacity = 0.5d;
    }

    private void SettingsNavPosition_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string position } && DataContext is MainViewModel vm)
        {
            vm.Config.NavigationPosition = position;
            ApplyNavigationLayout();
        }
    }

    private void ResetInterfaceLayout_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        vm.Config.NavigationPosition = "Left";
        vm.Config.NavigationDisplayMode = "Compact";
        vm.Config.NavigationStyle = "Floating";
        vm.Config.NavCustomXPercent = 0.02d;
        vm.Config.NavCustomYPercent = 0.5d;
        vm.Config.InterfaceCornerRadius = 12d;
        vm.Config.NavItemsOrder = AppConfig.DefaultNavItemsOrder.ToList();
        ApplyNavigationOrder();
        RebuildNavigationOrderEditor();
        ApplyNavigationLayout();
        ApplySettingsAppearance();
    }

    private void ChooseNotificationSound_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = LocalizationService.T("SettingsChooseSound", SettingsLanguage),
            Filter = "Audio files (*.wav;*.mp3)|*.wav;*.mp3|WAV audio (*.wav)|*.wav|MP3 audio (*.mp3)|*.mp3",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        vm.Config.CustomNotificationSoundPath = dialog.FileName;
        OnPropertyChanged(nameof(CustomNotificationSoundStatusText));
    }

    private void PreviewNotificationSound_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var path = vm.Config.CustomNotificationSoundPath;
        if (!string.IsNullOrWhiteSpace(path) && !File.Exists(path))
            SettingsSaveStatus = LocalizationService.T("SettingsSoundMissing", SettingsLanguage);

        NotificationSoundService.Play(path);
    }

    private void ResetNotificationSound_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        vm.Config.CustomNotificationSoundPath = string.Empty;
        OnPropertyChanged(nameof(CustomNotificationSoundStatusText));
        NotificationSoundService.Play();
    }

    private void ApplyWindowsStartupSetting()
    {
        if (DataContext is not MainViewModel vm)
            return;

        const string runKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(runKeyPath);
            if (key is null)
                throw new InvalidOperationException("Windows startup registration is unavailable.");

            if (vm.Config.AutoStartWithWindows)
            {
                var executable = Environment.ProcessPath ??
                    Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(executable))
                    throw new InvalidOperationException("Could not resolve HorizonLoader.exe.");

                key.SetValue("HorizonLoader", $"\"{executable}\"");
            }
            else
            {
                key.DeleteValue("HorizonLoader", throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            SettingsSaveStatus = "Startup setting could not be applied: " + ex.Message;
        }
    }

    private async void SettingsSave_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        SettingsSaveButton.IsEnabled = false;
        SettingsSaveStatus = "Збереження налаштувань...";
        try
        {
            ApplyWindowsStartupSetting();
            await vm.SaveSettingsCommand.ExecuteAsync(null);
            SettingsSaveStatus = LocalizationService.T("SettingsSaved", SettingsLanguage);
        }
        catch (Exception ex)
        {
            SettingsSaveStatus = "Не вдалося зберегти: " + ex.GetBaseException().Message;
        }
        finally
        {
            SettingsSaveButton.IsEnabled = true;
        }
    }

    private async Task LoadConfiguredCloudLanguageAsync(MainViewModel vm)
    {
        var code = LocalizationService.Normalize(vm.Language);
        var ukrainian = new CloudLanguageInfo { Code = "uk", NativeName = "Українська", EnglishName = "Ukrainian", Embedded = true };
        var english = new CloudLanguageInfo { Code = "en", NativeName = "English", EnglishName = "English", Embedded = true };
        await _cloudLanguageService.CacheBuiltInLanguageAsync(
            ukrainian, LocalizationService.ExportTranslations("uk"));
        await _cloudLanguageService.CacheBuiltInLanguageAsync(
            english, LocalizationService.ExportTranslations("en"));

        if (LocalizationService.SupportedLanguages.Contains(code, StringComparer.OrdinalIgnoreCase))
        {
            var embedded = new CloudLanguageInfo { Code = code, NativeName = code, EnglishName = code, Embedded = true };
            await _cloudLanguageService.CacheBuiltInLanguageAsync(
                embedded, LocalizationService.ExportTranslations(code));
            return;
        }

        try
        {
            await _cloudLanguageService.TryLoadCachedLanguageAsync(code);
        }
        catch
        {
            // A delayed cache read must never replace a newer user selection.
            if (!string.Equals(LocalizationService.Normalize(vm.Language), code, StringComparison.OrdinalIgnoreCase))
                return;

            vm.Language = "en";
            vm.Config.Language = "en";
            var fallback = new CloudLanguageInfo { Code = "en", NativeName = "English", EnglishName = "English", Embedded = true };
            await _cloudLanguageService.CacheBuiltInLanguageAsync(
                fallback, LocalizationService.ExportTranslations("en"));
        }
    }

    private async Task LoadCloudLanguagesAsync()
    {
        if (CloudLanguageStatus is null)
            return;

        CloudLanguageStatus.Text = "Підключення до каталогу мов GitHub...";
        try
        {
            var languages = await _cloudLanguageService.GetCatalogAsync();
            _cloudLanguageCatalog.Clear();
            _cloudLanguageCatalog.AddRange(languages);
            RebuildCloudLanguageList();
            CloudLanguageStatus.Text = $"Доступно мов: {languages.Count}. Завантажені пакети працюють офлайн.";
        }
        catch (Exception ex)
        {
            CloudLanguageStatus.Text = "Каталог мов недоступний. Перевір інтернет або спробуй пізніше. " +
                                       ex.GetBaseException().Message;
            RefreshCloudLanguageStatuses();
        }
    }

    private void RebuildCloudLanguageList()
    {
        var search = CloudLanguageSearchBox?.Text?.Trim() ?? string.Empty;
        var language = SettingsLanguage;
        var filtered = _cloudLanguageCatalog.Where(item =>
            string.IsNullOrWhiteSpace(search) ||
            item.Code.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            item.NativeName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            item.EnglishName.Contains(search, StringComparison.OrdinalIgnoreCase));

        CloudLanguages.Clear();
        foreach (var item in filtered)
        {
            var builtIn = item.Embedded ||
                LocalizationService.SupportedLanguages.Contains(item.Code, StringComparer.OrdinalIgnoreCase);
            var downloaded = _cloudLanguageService.IsLanguageCached(item.Code) ||
                LocalizationService.IsCloudLanguageLoaded(item.Code);
            var isSelected = string.Equals(item.Code, language, StringComparison.OrdinalIgnoreCase);
            CloudLanguages.Add(new CloudLanguageOption
            {
                Info = item,
                StatusText = builtIn
                    ? LocalizationService.T("SettingsBuiltIn", language)
                    : downloaded
                        ? LocalizationService.T("SettingsDownloaded", language)
                        : LocalizationService.T("SettingsDownload", language),
                ActionText = builtIn || downloaded
                    ? (isSelected ? "✓ " : "Use")
                    : LocalizationService.T("SettingsDownload", language),
                IsActionEnabled = !isSelected,
                IsEmbedded = builtIn
            });
        }
    }

    private void RefreshCloudLanguageStatuses() => RebuildCloudLanguageList();

    private void CloudLanguageSearch_TextChanged(object sender, TextChangedEventArgs e) =>
        RebuildCloudLanguageList();

    private async void RefreshCloudLanguages_Click(object sender, RoutedEventArgs e) =>
        await LoadCloudLanguagesAsync();

    private async void CloudLanguageAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CloudLanguageOption option } || DataContext is not MainViewModel vm)
            return;

        try
        {
            if (option.IsEmbedded)
            {
                await _cloudLanguageService.CacheBuiltInLanguageAsync(
                    option.Info, LocalizationService.ExportTranslations(option.Code));
            }
            else if (!_cloudLanguageService.IsLanguageCached(option.Code) &&
                     !LocalizationService.IsCloudLanguageLoaded(option.Code))
            {
                CloudLanguageStatus.Text = $"Завантаження {option.NativeName}...";
                var progress = new Progress<double>(value =>
                    CloudLanguageStatus.Text = $"Завантаження {option.NativeName}: {value:P0}");
                await _cloudLanguageService.DownloadLanguageAsync(option.Info, progress: progress);
            }
            else
            {
                await _cloudLanguageService.LoadCachedLanguageAsync(option.Info);
            }

            vm.Language = option.Code;
            vm.Config.Language = option.Code;
            await vm.SaveSettingsCommand.ExecuteAsync(null);
            RefreshAllLocalizedTexts();
            CloudLanguageStatus.Text = $"Мову змінено: {option.NativeName}. Пакет доступний офлайн.";
            RebuildCloudLanguageList();
        }
        catch (Exception ex)
        {
            CloudLanguageStatus.Text = "Не вдалося завантажити мовний пакет: " + ex.GetBaseException().Message;
            MessageBox.Show(this, CloudLanguageStatus.Text, "HorizonLoader",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ThemePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string theme } && DataContext is MainViewModel vm)
        {
            vm.Config.Theme = theme;
            ApplySettingsAppearance();
        }
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string color } || DataContext is not MainViewModel vm)
            return;

        vm.Config.AccentColor = color;
        vm.Config.AccentGradientColor1 = color;
        vm.Config.AccentGradientColor2 = color;
        vm.Config.AccentMode = "Flat";
        _isUpdatingAccentFields = true;
        AccentHex1Box.Text = color;
        AccentHex2Box.Text = color;
        _isUpdatingAccentFields = false;
        ApplySettingsAppearance();
    }

    private void CustomAccentColor_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        using var dialog = new Forms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.ColorTranslator.FromHtml(
                IsValidHex(vm.Config.AccentGradientColor1)
                    ? vm.Config.AccentGradientColor1
                    : "#2CC7C9")
        };

        if (dialog.ShowDialog() != Forms.DialogResult.OK)
            return;

        var hex = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        vm.Config.AccentColor = hex;
        vm.Config.AccentGradientColor1 = hex;
        if (vm.Config.AccentMode == "Flat")
            vm.Config.AccentGradientColor2 = hex;

        _isUpdatingAccentFields = true;
        AccentHex1Box.Text = vm.Config.AccentGradientColor1;
        AccentHex2Box.Text = vm.Config.AccentGradientColor2;
        _isUpdatingAccentFields = false;
        ApplySettingsAppearance();
    }

    private void ColorPickerTarget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string target }) return;
        _colorPickerTarget = string.Equals(target, "Accent2", StringComparison.OrdinalIgnoreCase) ? "Accent2" : "Accent1";
        UpdateColorPickerFromTarget();
    }

    private void ColorShadeSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement surface)
            return;

        _isDraggingPalette = true;
        _isDraggingColorShade = surface.CaptureMouse();
        UpdatePickerSaturationValue(surface, e.GetPosition(surface));
        CommitPickedColor();
        e.Handled = true;
    }

    private void ColorShadeSurface_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingColorShade ||
            e.LeftButton != MouseButtonState.Pressed ||
            sender is not FrameworkElement surface)
            return;

        UpdatePickerSaturationValue(surface, e.GetPosition(surface));
        CommitPickedColor();
        e.Handled = true;
    }

    private void ColorShadeSurface_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        FinishPaletteDragAsync();
    }

    private void HueSpectrumSlider_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement slider)
            return;

        _isDraggingPalette = true;
        _isDraggingHueSpectrum = slider.CaptureMouse();
        UpdateHueFromPointer(slider, e.GetPosition(slider));
        CommitPickedColor();
        e.Handled = true;
    }

    private void HueSpectrumSlider_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingHueSpectrum ||
            e.LeftButton != MouseButtonState.Pressed ||
            sender is not FrameworkElement slider)
            return;

        UpdateHueFromPointer(slider, e.GetPosition(slider));
        CommitPickedColor();
        e.Handled = true;
    }

    private void HueSpectrumSlider_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        FinishPaletteDragAsync();
    }

    private void ColorPickerSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateColorPickerVisuals();
    }

    private void UpdateHueFromPointer(FrameworkElement surface, Point point)
    {
        var width = Math.Max(1d, surface.ActualWidth);
        var normalized = Math.Clamp(point.X / width, 0d, 1d);
        _colorPickerHue = 360d * normalized;
        UpdateColorPickerVisuals();
    }

    private void MainWindow_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingPalette)
            FinishPaletteDragAsync();

        if (_isDraggingNavigation)
            FinishNavigationDrag(e);
    }

    private void UpdatePickerSaturationValue(FrameworkElement surface, Point point)
    {
        var width = Math.Max(1d, surface.ActualWidth);
        var height = Math.Max(1d, surface.ActualHeight);
        _colorPickerSaturation = Math.Clamp(point.X / width, 0d, 1d);
        _colorPickerValue = 1d - Math.Clamp(point.Y / height, 0d, 1d);
        UpdateColorPickerVisuals();
    }

    private void UpdateColorPickerFromTarget()
    {
        // During pointer drag the HSV coordinates are authoritative; do not
        // recalculate them from the just-updated HEX fields.
        if (_isDraggingPalette || DataContext is not MainViewModel vm || ColorShadeSurface is null)
            return;

        var hex = _colorPickerTarget == "Accent2" ? vm.Config.AccentGradientColor2 : vm.Config.AccentGradientColor1;
        var color = ParseHexColor(hex, System.Windows.Media.Color.FromRgb(44, 199, 201));
        ColorToHsv(color, out _colorPickerHue, out _colorPickerSaturation, out _colorPickerValue);
        ColorPickerTargetText.Text = _colorPickerTarget == "Accent2" ? "HEX 2" : "HEX 1";
        UpdateColorPickerVisuals();
    }

    private void UpdateColorPickerVisuals()
    {
        if (ColorShadeSurface is null) return;
        ColorShadeHueLayer.Fill = new SolidColorBrush(HsvToColor(_colorPickerHue, 1d, 1d));
        var width = Math.Max(1d, ColorShadeSurface.ActualWidth);
        var height = Math.Max(1d, ColorShadeSurface.ActualHeight);
        var shadeInsetX = Math.Min(2d, Math.Max(0d, (width - ColorShadeThumb.Width) / 2d));
        var shadeInsetY = Math.Min(2d, Math.Max(0d, (height - ColorShadeThumb.Height) / 2d));
        Canvas.SetLeft(ColorShadeThumb, Math.Clamp(
            _colorPickerSaturation * width - ColorShadeThumb.Width / 2d,
            shadeInsetX,
            Math.Max(shadeInsetX, width - ColorShadeThumb.Width - shadeInsetX)));
        Canvas.SetTop(ColorShadeThumb, Math.Clamp(
            (1d - _colorPickerValue) * height - ColorShadeThumb.Height / 2d,
            shadeInsetY,
            Math.Max(shadeInsetY, height - ColorShadeThumb.Height - shadeInsetY)));

        var hueWidth = Math.Max(1d, HueSpectrumSurface?.ActualWidth ?? 188d);
        var hueHeight = Math.Max(1d, HueSpectrumSurface?.ActualHeight ?? 32d);
        var hueInset = Math.Min(2d, Math.Max(0d, (hueWidth - HueSpectrumThumb.Width) / 2d));
        Canvas.SetLeft(HueSpectrumThumb, Math.Clamp(
            (_colorPickerHue / 360d) * hueWidth - HueSpectrumThumb.Width / 2d,
            hueInset,
            Math.Max(hueInset, hueWidth - HueSpectrumThumb.Width - hueInset)));
        Canvas.SetTop(HueSpectrumThumb, Math.Clamp(
            (hueHeight - HueSpectrumThumb.Height) / 2d,
            0d,
            Math.Max(0d, hueHeight - HueSpectrumThumb.Height)));

        var brush = new SolidColorBrush(HsvToColor(_colorPickerHue, _colorPickerSaturation, _colorPickerValue));
        if (_colorPickerTarget == "Accent1") AccentPreview1Ellipse.Fill = brush;
        else AccentPreview2Ellipse.Fill = brush;
        ColorPickerCurrentPreview.Background = brush;
    }

    private void CommitPickedColor()
    {
        CommitPickedColor(ColorToHex(HsvToColor(_colorPickerHue, _colorPickerSaturation, _colorPickerValue)));
    }

    private void CommitPickedColor(string hex)
    {
        if (DataContext is not MainViewModel vm || !IsValidHex(hex))
            return;

        if (_colorPickerTarget == "Accent2")
            vm.Config.AccentGradientColor2 = hex;
        else
        {
            vm.Config.AccentGradientColor1 = hex;
            vm.Config.AccentColor = hex;
        }

        _isUpdatingAccentFields = true;
        try
        {
            AccentHex1Box.Text = vm.Config.AccentGradientColor1;
            AccentHex2Box.Text = vm.Config.AccentGradientColor2;
        }
        finally
        {
            _isUpdatingAccentFields = false;
        }

        if (_isDraggingPalette)
            QueuePaletteAppearanceRefresh();
        else
            ApplySettingsAppearance();
    }

    private void QueuePaletteAppearanceRefresh()
    {
        _paletteAppearancePending = true;
        if (!_paletteAppearanceTimer.IsEnabled)
            _paletteAppearanceTimer.Start();
    }

    private void PaletteAppearanceTimer_Tick(object? sender, EventArgs e)
    {
        if (!_paletteAppearancePending)
        {
            _paletteAppearanceTimer.Stop();
            return;
        }

        _paletteAppearancePending = false;
        ApplyPaletteAppearanceLightweight();
    }

    private async void FinishPaletteDragAsync()
    {
        if (!_isDraggingPalette)
            return;

        _isDraggingColorShade = false;
        _isDraggingHueSpectrum = false;
        _isDraggingPalette = false;

        _paletteAppearanceTimer.Stop();
        _paletteAppearancePending = false;

        if (ColorShadeSurface.IsMouseCaptured)
            ColorShadeSurface.ReleaseMouseCapture();
        if (HueSpectrumSurface.IsMouseCaptured)
            HueSpectrumSurface.ReleaseMouseCapture();

        ApplySettingsAppearance();
        if (DataContext is MainViewModel vm)
        {
            try
            {
                await vm.SaveSettingsCommand.ExecuteAsync(null);
            }
            catch (Exception ex)
            {
                SettingsSaveStatus = "Не вдалося зберегти колір: " + ex.GetBaseException().Message;
            }
        }
    }

    private void ApplyPaletteAppearanceLightweight()
    {
        if (DataContext is not MainViewModel vm)
            return;

        var first = ParseHexColor(vm.Config.AccentGradientColor1, System.Windows.Media.Color.FromRgb(44, 199, 201));
        var second = ParseHexColor(vm.Config.AccentGradientColor2, first);
        var isLight = IsSettingsLightTheme();
        var accentBrush = CreateAccentBrush(first, second, vm.Config.AccentMode);
        var accentForeground = CreateAccentForeground(first, second, vm.Config.AccentMode);

        Application.Current.Resources["AccentBrush"] = accentBrush;
        Application.Current.Resources["AccentGradientBrush"] = accentBrush;
        Application.Current.Resources["SliderTrackBrush"] = new SolidColorBrush(
            isLight ? System.Windows.Media.Color.FromRgb(203, 213, 225) : System.Windows.Media.Color.FromRgb(51, 65, 85));

        AppearancePreviewAccent.Background = accentBrush;
        AppearancePreviewPlayButton.Background = accentBrush;
        SettingsSaveButton.Background = accentBrush;
        SettingsSaveButton.BorderBrush = accentBrush;
        SettingsSaveButton.Foreground = accentForeground;

        foreach (var button in FindVisualChildren<Button>(SettingsPage))
        {
            if (button.Tag is string themeTag &&
                (themeTag is "System" or "Light" or "Dark" or "OLED") &&
                string.Equals(themeTag, vm.Config.Theme, StringComparison.OrdinalIgnoreCase))
            {
                button.Background = accentBrush;
                button.BorderBrush = accentBrush;
                button.Foreground = accentForeground;
            }
        }

        foreach (var button in _settingsNavButtons)
        {
            if (string.Equals(button.Tag?.ToString(), _settingsActiveTab, StringComparison.OrdinalIgnoreCase))
            {
                button.Background = accentBrush;
                button.BorderBrush = accentBrush;
                button.Foreground = accentForeground;
            }
        }
    }

    private static string ColorToHex(System.Windows.Media.Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static void ColorToHsv(System.Windows.Media.Color color, out double hue, out double saturation, out double value)
    {
        var r = color.R / 255d; var g = color.G / 255d; var b = color.B / 255d;
        var max = Math.Max(r, Math.Max(g, b)); var min = Math.Min(r, Math.Min(g, b)); var delta = max - min;
        hue = 0d;
        if (delta > 0.000001d)
        {
            hue = max == r ? 60d * (((g - b) / delta) % 6d)
                : max == g ? 60d * (((b - r) / delta) + 2d)
                : 60d * (((r - g) / delta) + 4d);
            if (hue < 0d) hue += 360d;
        }
        saturation = max <= 0d ? 0d : delta / max;
        value = max;
    }

    private static System.Windows.Media.Color HsvToColor(double hue, double saturation, double value)
    {
        hue = ((hue % 360d) + 360d) % 360d;
        saturation = Math.Clamp(saturation, 0d, 1d); value = Math.Clamp(value, 0d, 1d);
        var c = value * saturation; var x = c * (1d - Math.Abs((hue / 60d % 2d) - 1d)); var m = value - c;
        double r,g,b;
        if (hue < 60d) (r,g,b)=(c,x,0d);
        else if (hue < 120d) (r,g,b)=(x,c,0d);
        else if (hue < 180d) (r,g,b)=(0d,c,x);
        else if (hue < 240d) (r,g,b)=(0d,x,c);
        else if (hue < 300d) (r,g,b)=(x,0d,c);
        else (r,g,b)=(c,0d,x);
        return System.Windows.Media.Color.FromRgb((byte)Math.Round((r+m)*255d),(byte)Math.Round((g+m)*255d),(byte)Math.Round((b+m)*255d));
    }

    private void ChooseWallpaper_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Оберіть відео або фото для фону",
            Filter =
                "Media files|*.mp4;*.webm;*.mov;*.wmv;*.png;*.jpg;*.jpeg|" +
                "Video files|*.mp4;*.webm;*.mov;*.wmv|" +
                "Image files|*.png;*.jpg;*.jpeg",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
            vm.Config.CustomBackgroundPath = dialog.FileName;
    }

    private void ResetWallpaper_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.Config.CustomBackgroundPath = string.Empty;
    }

    private async Task LoadCustomWallpaperAsync()
    {
        if (DataContext is not MainViewModel vm ||
            CustomWallpaperImage is null ||
            CustomWallpaperVideo is null)
            return;

        var requestVersion = Interlocked.Increment(ref _wallpaperLoadVersion);
        var path = vm.Config.CustomBackgroundPath?.Trim() ?? string.Empty;
        _wallpaperVideoOpened = false;

        try
        {
            CustomWallpaperVideo.Pause();
            CustomWallpaperVideo.Stop();
            CustomWallpaperVideo.Source = null;
        }
        catch
        {
        }

        CustomWallpaperImage.Source = null;
        CustomWallpaperImage.Visibility = Visibility.Collapsed;
        CustomWallpaperVideo.Visibility = Visibility.Collapsed;
        ApplyWallpaperMediaOpacity();

        if (string.IsNullOrWhiteSpace(path))
        {
            if (WallpaperStatusText is not null)
                WallpaperStatusText.Text = LocalizationService.T("SettingsWallpaperNone", SettingsLanguage);
            UpdateWallpaperPlaybackState();
            return;
        }

        var extension = Path.GetExtension(path);
        try
        {
            // Disk existence checks and image decoding run off the dispatcher.
            var fileExists = await Task.Run(() => File.Exists(path));
            if (requestVersion != Volatile.Read(ref _wallpaperLoadVersion) ||
                !string.Equals(path, vm.Config.CustomBackgroundPath, StringComparison.OrdinalIgnoreCase))
                return;

            if (!fileExists)
            {
                if (WallpaperStatusText is not null)
                    WallpaperStatusText.Text = LocalizationService.T("SettingsWallpaperFileMissing", SettingsLanguage);
                UpdateWallpaperPlaybackState();
                return;
            }

            if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            {
                var decodeWidth = (int)Math.Clamp(
                    WallpaperBackgroundLayer.ActualWidth > 0
                        ? WallpaperBackgroundLayer.ActualWidth * 1.5d
                        : 1600d,
                    640d,
                    2560d);

                var image = await Task.Run(() =>
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = decodeWidth;
                    bitmap.UriSource = new Uri(Path.GetFullPath(path), UriKind.Absolute);
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap;
                });

                if (requestVersion != Volatile.Read(ref _wallpaperLoadVersion) ||
                    !string.Equals(path, vm.Config.CustomBackgroundPath, StringComparison.OrdinalIgnoreCase))
                    return;

                CustomWallpaperImage.Source = image;
                CustomWallpaperImage.Visibility = Visibility.Visible;
                if (WallpaperStatusText is not null)
                    WallpaperStatusText.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture, LocalizationService.T("SettingsWallpaperPhoto", SettingsLanguage), Path.GetFileName(path));
            }
            else if (extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".webm", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".mov", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".wmv", StringComparison.OrdinalIgnoreCase))
            {
                CustomWallpaperVideo.Source = new Uri(Path.GetFullPath(path), UriKind.Absolute);
                CustomWallpaperVideo.Visibility = Visibility.Visible;
                if (WallpaperStatusText is not null)
                    WallpaperStatusText.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture, LocalizationService.T("SettingsWallpaperVideo", SettingsLanguage), Path.GetFileName(path));
            }
            else if (WallpaperStatusText is not null)
            {
                WallpaperStatusText.Text = LocalizationService.T("SettingsWallpaperUnsupported", SettingsLanguage);
            }
        }
        catch (Exception ex)
        {
            if (requestVersion == Volatile.Read(ref _wallpaperLoadVersion))
            {
                CustomWallpaperImage.Source = null;
                CustomWallpaperImage.Visibility = Visibility.Collapsed;
                CustomWallpaperVideo.Visibility = Visibility.Collapsed;
                if (WallpaperStatusText is not null)
                    WallpaperStatusText.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture, LocalizationService.T("SettingsWallpaperLoadError", SettingsLanguage), ex.GetBaseException().Message);
            }
        }

        if (requestVersion == Volatile.Read(ref _wallpaperLoadVersion))
            UpdateWallpaperPlaybackState();
    }

    private void ApplyWallpaperMediaOpacity()
    {
        if (DataContext is not MainViewModel vm)
            return;

        var opacity = Math.Clamp(vm.Config.BackgroundMediaOpacity, 10d, 80d) / 100d;
        if (CustomWallpaperImage is not null)
            CustomWallpaperImage.Opacity = opacity;
        if (CustomWallpaperVideo is not null)
            CustomWallpaperVideo.Opacity = opacity;
    }

    private void UpdateWallpaperPlaybackState()
    {
        if (CustomWallpaperVideo is null)
            return;

        var canPlay = IsVisible &&
                      WindowState != WindowState.Minimized &&
                      !_gameWasRunning &&
                      _wallpaperVideoOpened &&
                      CustomWallpaperVideo.Source is not null &&
                      CustomWallpaperVideo.Visibility == Visibility.Visible;

        try
        {
            if (canPlay)
                CustomWallpaperVideo.Play();
            else
                CustomWallpaperVideo.Pause();
        }
        catch
        {
            // A missing decoder or a media transition must not affect the launcher UI.
        }
    }

    private void CustomWallpaperVideo_MediaOpened(object sender, RoutedEventArgs e)
    {
        _wallpaperVideoOpened = true;
        ApplyWallpaperMediaOpacity();
        UpdateWallpaperPlaybackState();
    }

    private void CustomWallpaperVideo_MediaEnded(object sender, RoutedEventArgs e)
    {
        try
        {
            CustomWallpaperVideo.Position = TimeSpan.Zero;
            UpdateWallpaperPlaybackState();
        }
        catch
        {
        }
    }

    private void CustomWallpaperVideo_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        _wallpaperVideoOpened = false;
        try
        {
            CustomWallpaperVideo.Pause();
            CustomWallpaperVideo.Source = null;
        }
        catch
        {
        }

        CustomWallpaperVideo.Visibility = Visibility.Collapsed;
        if (WallpaperStatusText is not null)
            WallpaperStatusText.Text = LocalizationService.T("SettingsWallpaperCodecError", SettingsLanguage);
    }

    private void AccentHex_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingAccentFields || DataContext is not MainViewModel vm)
            return;

        var changed = false;
        if (sender == AccentHex1Box && IsValidHex(AccentHex1Box.Text))
        {
            vm.Config.AccentGradientColor1 = AccentHex1Box.Text;
            vm.Config.AccentColor = AccentHex1Box.Text;
            changed = true;
        }
        else if (sender == AccentHex2Box && IsValidHex(AccentHex2Box.Text))
        {
            vm.Config.AccentGradientColor2 = AccentHex2Box.Text;
            changed = true;
        }

        if (changed)
            ApplySettingsAppearance();
    }

    private static bool IsValidHex(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        System.Text.RegularExpressions.Regex.IsMatch(
            value.Trim(),
            "^#[0-9A-Fa-f]{6}$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private bool IsSettingsLightTheme()
    {
        if (DataContext is not MainViewModel vm) return false;
        if (vm.Config.Theme == "Light") return true;
        if (vm.Config.Theme != "System") return false;
        if (SystemParameters.HighContrast) return true;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return Convert.ToInt32(key?.GetValue("AppsUseLightTheme") ?? 0) == 1;
        }
        catch { return false; }
    }

    private void ApplySettingsAppearance()
    {
        if (DataContext is not MainViewModel vm || AppearancePreviewAccent is null ||
            SettingsPreviewCard is null || SettingsPage is null)
            return;

        var preservedScrollOffset = SettingsContentScroll?.VerticalOffset ?? 0d;
        var cornerRadius = Math.Clamp(vm.Config.InterfaceCornerRadius, 4d, 20d);
        var dynamicCornerRadius = new CornerRadius(cornerRadius);
        var buttonCornerRadius = new CornerRadius(Math.Max(4d, cornerRadius * 0.7d));
        var inputCornerRadius = new CornerRadius(Math.Max(4d, cornerRadius * 0.6d));
        Resources["UiCornerRadius"] = dynamicCornerRadius;
        Resources["UiButtonCornerRadius"] = buttonCornerRadius;
        Resources["UiInputCornerRadius"] = inputCornerRadius;
        if (Application.Current is not null)
        {
            Application.Current.Resources["UiCornerRadius"] = dynamicCornerRadius;
            Application.Current.Resources["UiButtonCornerRadius"] = buttonCornerRadius;
            Application.Current.Resources["UiInputCornerRadius"] = inputCornerRadius;
        }

        MainWindowRootBorder.CornerRadius = dynamicCornerRadius;
        var navigationIsDocked = vm.Config.NavigationStyle == "Docked";
        var navigationIsHorizontal = vm.Config.NavigationPosition is "Top" or "Bottom";
        MainSidebar.CornerRadius = navigationIsHorizontal
            ? dynamicCornerRadius
            : navigationIsDocked
            ? vm.Config.NavigationPosition switch
            {
                "Left" => new CornerRadius(0d, cornerRadius, cornerRadius, 0d),
                "Right" => new CornerRadius(cornerRadius, 0d, 0d, cornerRadius),
                "Top" => new CornerRadius(0d, 0d, cornerRadius, cornerRadius),
                _ => new CornerRadius(cornerRadius, cornerRadius, 0d, 0d)
            }
            : new CornerRadius(cornerRadius);
        SettingsPreviewCard.CornerRadius = new CornerRadius(cornerRadius);

        var first = ParseHexColor(vm.Config.AccentGradientColor1, System.Windows.Media.Color.FromRgb(44, 199, 201));
        var second = ParseHexColor(vm.Config.AccentGradientColor2, first);
        Brush accentBrush = CreateAccentBrush(first, second, vm.Config.AccentMode);
        var accentForeground = CreateAccentForeground(first, second, vm.Config.AccentMode);
        AppearancePreviewAccent.Background = accentBrush;
        AppearancePreviewPlayButton.Background = accentBrush;
        AppearancePreviewFrame.BorderBrush = accentBrush;
        AppearancePreviewFrame.CornerRadius = new CornerRadius(Math.Max(4d, cornerRadius - 2d));
        AppearancePreviewFrame.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 20d,
            ShadowDepth = 2d,
            Opacity = 0.30d,
            Color = first
        };
        SettingsPreviewCard.BorderBrush = accentBrush;
        SettingsPreviewCard.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 24d,
            ShadowDepth = 5d,
            Opacity = 0.25d,
            Color = first
        };
        AppearancePreviewPlayButton.Background = accentBrush;
        AppearancePreviewPlayButton.BorderBrush = accentBrush;
        AppearancePreviewPlayButton.Foreground = accentForeground;

        foreach (var previewCard in new[] { AppearancePreviewModCard1, AppearancePreviewModCard2, AppearancePreviewModCard3 })
            previewCard.CornerRadius = new CornerRadius(Math.Max(4d, cornerRadius - 5d));

        var isLight = IsSettingsLightTheme();
        foreach (var button in FindVisualChildren<Button>(SettingsPage))
        {
            if (!_settingsOriginalButtonBrushes.ContainsKey(button))
                _settingsOriginalButtonBrushes[button] =
                    (button.Background, button.Foreground, button.BorderBrush);
        }

        var hasWallpaper = !string.IsNullOrWhiteSpace(vm.Config.CustomBackgroundPath) &&
                           File.Exists(vm.Config.CustomBackgroundPath);
        var cardOpacity = Math.Clamp(vm.Config.CardBackdropOpacity, 88d, 95d) / 100d;
        var cardAlpha = hasWallpaper
            ? (byte)Math.Max(232, (int)Math.Round(cardOpacity * 255d))
            : (byte)255;
        var cardBackgroundColor = isLight
            ? System.Windows.Media.Color.FromArgb(232, 255, 255, 255)
            : vm.Config.Theme == "OLED"
                ? System.Windows.Media.Color.FromArgb(232, 0, 0, 0)
                : System.Windows.Media.Color.FromArgb(232, 21, 25, 35);
        var panelBackgroundColor = isLight ? System.Windows.Media.Color.FromRgb(248, 250, 252) :
            vm.Config.Theme == "OLED" ? Colors.Black : System.Windows.Media.Color.FromRgb(16, 19, 26);
        var primaryTextColor = isLight ? System.Windows.Media.Color.FromRgb(15, 23, 42) : System.Windows.Media.Color.FromRgb(243, 244, 246);
        var secondaryTextColor = isLight ? System.Windows.Media.Color.FromRgb(71, 85, 105) : System.Windows.Media.Color.FromRgb(156, 163, 175);
        var borderSubtleColor = isLight ? System.Windows.Media.Color.FromRgb(203, 213, 225) :
            vm.Config.Theme == "OLED" ? System.Windows.Media.Color.FromRgb(55, 65, 81) : System.Windows.Media.Color.FromRgb(51, 65, 85);
        SetThemeBrushResource("CardBackgroundBrush", cardBackgroundColor);
        SetThemeBrushResource("PanelBackgroundBrush", panelBackgroundColor);
        SetThemeBrushResource("PrimaryTextBrush", primaryTextColor);
        SetThemeBrushResource("SecondaryTextBrush", secondaryTextColor);
        SetThemeBrushResource("BorderSubtleBrush", borderSubtleColor);

        var background = vm.Config.Theme switch
        {
            "OLED" => System.Windows.Media.Color.FromRgb(0, 0, 0),
            "Light" => System.Windows.Media.Color.FromRgb(248, 250, 252),
            "System" when isLight => System.Windows.Media.Color.FromRgb(248, 250, 252),
            "System" when SystemParameters.HighContrast => SystemColors.WindowColor,
            _ => System.Windows.Media.Color.FromRgb(11, 18, 32)
        };
        Background = new SolidColorBrush(background);
        if (Application.Current is not null)
        {
            Application.Current.Resources["Bg"] = new SolidColorBrush(background);
            Application.Current.Resources["InputBackground"] = new SolidColorBrush(
                isLight ? System.Windows.Media.Color.FromRgb(255, 255, 255) : System.Windows.Media.Color.FromRgb(19, 27, 46));
            Application.Current.Resources["InputForeground"] = new SolidColorBrush(
                isLight ? System.Windows.Media.Color.FromRgb(15, 23, 42) : System.Windows.Media.Color.FromRgb(243, 244, 246));
            Application.Current.Resources["InputBorder"] = new SolidColorBrush(
                isLight ? System.Windows.Media.Color.FromRgb(203, 213, 225) : System.Windows.Media.Color.FromRgb(34, 50, 74));
            Application.Current.Resources["InputFocusBackground"] = new SolidColorBrush(
                isLight ? System.Windows.Media.Color.FromRgb(255, 255, 255) : System.Windows.Media.Color.FromRgb(19, 31, 52));
            Application.Current.Resources["InputHoverBackground"] = new SolidColorBrush(
                isLight ? System.Windows.Media.Color.FromRgb(226, 232, 240) : System.Windows.Media.Color.FromRgb(31, 36, 48));
            Application.Current.Resources["InputSelectedBackground"] = new SolidColorBrush(
                isLight ? System.Windows.Media.Color.FromRgb(219, 234, 254) : System.Windows.Media.Color.FromRgb(42, 28, 10));
            Application.Current.Resources["InputPlaceholderForeground"] = new SolidColorBrush(
                isLight ? System.Windows.Media.Color.FromRgb(100, 116, 139) : System.Windows.Media.Color.FromRgb(203, 213, 225));
            Application.Current.Resources["AccentBrush"] = accentBrush;
            Application.Current.Resources["AccentGradientBrush"] = accentBrush;
            Application.Current.Resources["SliderTrackBrush"] = new SolidColorBrush(
                isLight ? System.Windows.Media.Color.FromRgb(203, 213, 225) : System.Windows.Media.Color.FromRgb(51, 65, 85));
            if (isLight)
            {
                Application.Current.Resources["Sidebar"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(255,255,255));
                Application.Current.Resources["Card"] = new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha,255,255,255));
                Application.Current.Resources["CardAlt"] = new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha,248,250,252));
                Application.Current.Resources["Border"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(226,232,240));
                Application.Current.Resources["Text"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(15,23,42));
                Application.Current.Resources["Muted"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(71,85,105));
                var lightCardBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 255, 255, 255));
                var lightElevatedBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 255, 255, 255));
                Application.Current.Resources["GlassCardBrush"] = lightCardBrush;
                Application.Current.Resources["GlassElevatedBrush"] = lightElevatedBrush;
                Application.Current.Resources["WindowAtmosphereBrush"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248,250,252));
            }
            else
            {
                Application.Current.Resources["Sidebar"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(16,19,26));
                Application.Current.Resources["Card"] = new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha,15,23,42));
                Application.Current.Resources["CardAlt"] = new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha,15,23,42));
                Application.Current.Resources["Border"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(51,65,85));
                Application.Current.Resources["Text"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(243,244,246));
                Application.Current.Resources["Muted"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(156,163,175));
                var darkCardBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 15, 23, 42));
                var darkElevatedBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 15, 23, 42));
                Application.Current.Resources["GlassCardBrush"] = darkCardBrush;
                Application.Current.Resources["GlassElevatedBrush"] = darkElevatedBrush;
                Application.Current.Resources["WindowAtmosphereBrush"] = new LinearGradientBrush(
                    System.Windows.Media.Color.FromRgb(8,12,20),
                    System.Windows.Media.Color.FromRgb(12,19,32),
                    45d);
            }
        }

        MainWindowRootBorder.Background = hasWallpaper ? Brushes.Transparent : new SolidColorBrush(background);
        MainWindowRootBorder.BorderBrush = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(226,232,240))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(36,42,52));
        MainSidebar.Background = hasWallpaper
            ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(isLight ? (byte)226 : (byte)194, isLight ? (byte)255 : (byte)16, isLight ? (byte)255 : (byte)19, isLight ? (byte)255 : (byte)26))
            : new SolidColorBrush(panelBackgroundColor);
        MainSidebar.BorderBrush = new SolidColorBrush(borderSubtleColor);
        if (navigationIsHorizontal)
        {
            if (!hasWallpaper) MainSidebar.Background = new SolidColorBrush(panelBackgroundColor);
            MainSidebar.BorderThickness = new Thickness(1d);
            MainSidebar.Padding = new Thickness(12d, 6d, 12d, 6d);
            MainSidebar.HorizontalAlignment = HorizontalAlignment.Center;
            MainSidebar.VerticalAlignment = VerticalAlignment.Center;
        }
        else
        {
            MainSidebar.BorderThickness = navigationIsDocked
                ? vm.Config.NavigationPosition == "Right" ? new Thickness(1d, 0d, 0d, 0d) : new Thickness(0d, 0d, 1d, 0d)
                : new Thickness(1d);
            MainSidebar.Padding = new Thickness(0d);
            MainSidebar.HorizontalAlignment = HorizontalAlignment.Stretch;
            MainSidebar.VerticalAlignment = VerticalAlignment.Stretch;
        }
        MainHeader.Background = hasWallpaper
            ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(isLight ? (byte)226 : (byte)190, isLight ? (byte)255 : (byte)11, isLight ? (byte)255 : (byte)17, isLight ? (byte)255 : (byte)26))
            : new SolidColorBrush(panelBackgroundColor);
        MainContentHost.Background = hasWallpaper ? Brushes.Transparent : new SolidColorBrush(background);

        if (WallpaperDarkOverlay is not null)
            WallpaperDarkOverlay.Opacity = hasWallpaper ? (isLight ? 0.30d : 0.58d) : 0d;
        ApplyWallpaperMediaOpacity();

        SettingsPreviewCard.Background = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 250, 252))
            : vm.Config.Theme == "OLED" ? Brushes.Black : new SolidColorBrush(System.Windows.Media.Color.FromRgb(14, 23, 39));
        AppearancePreviewSidebar.Background = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 27, 43));
        AppearancePreviewContent.Background = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 255, 255))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(21, 34, 53));
        AppearancePreviewSidebar.CornerRadius = new CornerRadius(Math.Max(4d, cornerRadius - 3d));
        AppearancePreviewContent.CornerRadius = new CornerRadius(Math.Max(4d, cornerRadius - 3d));
        SettingsNavigationCard.Background = hasWallpaper
            ? isLight
                ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 255, 255, 255))
                : vm.Config.Theme == "OLED"
                    ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 0, 0, 0))
                    : new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 15, 23, 42))
            : isLight
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 250, 252))
                : vm.Config.Theme == "OLED" ? Brushes.Black : new SolidColorBrush(System.Windows.Media.Color.FromRgb(13, 20, 33));
        SettingsNavigationCard.BorderBrush = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85));

        var cardStyle = TryFindResource("SettingsModernCard") as Style;
        foreach (var card in FindVisualChildren<Border>(SettingsPage))
        {
            if (!ReferenceEquals(card.Style, cardStyle)) continue;
            card.Background = isLight
                ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 255, 255, 255))
                : vm.Config.Theme == "OLED"
                    ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 0, 0, 0))
                    : new SolidColorBrush(System.Windows.Media.Color.FromArgb(cardAlpha, 15, 23, 42));
            card.BorderBrush = isLight
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85));
            card.CornerRadius = new CornerRadius(cornerRadius);
        }

        foreach (var textBlock in FindVisualChildren<TextBlock>(SettingsPage))
        {
            if (!isLight)
            {
                if (_settingsOriginalTextBrushes.TryGetValue(textBlock, out var originalForeground))
                {
                    textBlock.Foreground = originalForeground;
                    _settingsOriginalTextBrushes.Remove(textBlock);
                }

                continue;
            }

            if (textBlock.Foreground is not SolidColorBrush brush)
                continue;

            var maximum = Math.Max((int)brush.Color.R, Math.Max((int)brush.Color.G, (int)brush.Color.B));
            var minimum = Math.Min((int)brush.Color.R, Math.Min((int)brush.Color.G, (int)brush.Color.B));
            if ((maximum - minimum) / (double)Math.Max(1, maximum) < 0.28 && maximum > 105)
            {
                if (!_settingsOriginalTextBrushes.ContainsKey(textBlock))
                    _settingsOriginalTextBrushes[textBlock] = textBlock.Foreground;

                textBlock.Foreground = new SolidColorBrush(maximum > 205
                    ? System.Windows.Media.Color.FromRgb(15, 23, 42)
                    : System.Windows.Media.Color.FromRgb(71, 85, 105));
            }
        }

        var inputBackgroundBrush = new SolidColorBrush(isLight
            ? System.Windows.Media.Color.FromRgb(255, 255, 255)
            : System.Windows.Media.Color.FromRgb(19, 27, 46));
        var inputForegroundBrush = new SolidColorBrush(isLight
            ? System.Windows.Media.Color.FromRgb(15, 23, 42)
            : System.Windows.Media.Color.FromRgb(243, 244, 246));
        var inputBorderBrush = new SolidColorBrush(isLight
            ? System.Windows.Media.Color.FromRgb(203, 213, 225)
            : System.Windows.Media.Color.FromRgb(34, 50, 74));
        foreach (var input in FindVisualChildren<TextBox>(SettingsPage))
        {
            input.Background = inputBackgroundBrush;
            input.Foreground = inputForegroundBrush;
            input.BorderBrush = inputBorderBrush;
            input.CaretBrush = new SolidColorBrush(first);
        }
        foreach (var comboBox in FindVisualChildren<ComboBox>(SettingsPage))
        {
            comboBox.Background = inputBackgroundBrush;
            comboBox.Foreground = inputForegroundBrush;
            comboBox.BorderBrush = inputBorderBrush;
        }
        foreach (var checkBox in FindVisualChildren<CheckBox>(SettingsPage))
        {
            checkBox.Foreground = inputForegroundBrush;
            checkBox.Background = inputBackgroundBrush;
            checkBox.BorderBrush = inputBorderBrush;
        }
        var accentButtonStyle = TryFindResource("AccentButton") as Style;
        foreach (var button in FindVisualChildren<Button>(SettingsPage))
        {
            if (button.Tag is string tag &&
                (tag.StartsWith("#", StringComparison.Ordinal) || tag is "Accent1" or "Accent2"))
                continue;

            var isThemePreset = button.Tag is string themeTag &&
                (themeTag is "System" or "Light" or "Dark" or "OLED");
            var isSelectedTheme = isThemePreset &&
                string.Equals(button.Tag?.ToString(), vm.Config.Theme, StringComparison.OrdinalIgnoreCase);
            var isAccentButton = ReferenceEquals(button, SettingsSaveButton) ||
                (accentButtonStyle is not null && ReferenceEquals(button.Style, accentButtonStyle));

            if (isSelectedTheme || isAccentButton)
            {
                button.Background = accentBrush;
                button.BorderBrush = accentBrush;
                button.Foreground = accentForeground;
                continue;
            }

            if (isLight)
            {
                button.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(241, 245, 249));
                button.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225));
                button.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
            }
            else if (_settingsOriginalButtonBrushes.TryGetValue(button, out var original))
            {
                button.Background = original.Background;
                button.Foreground = original.Foreground;
                button.BorderBrush = original.BorderBrush;
            }
        }
        SettingsSaveStatusPanel.Background = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 255, 255))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(13, 20, 33));
        SettingsSaveStatusPanel.BorderBrush = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(36, 50, 72));
        SettingsSaveButton.Background = accentBrush;
        SettingsSaveButton.BorderBrush = accentBrush;
        SettingsSaveButton.Foreground = accentForeground;

        SettingsAccentTitleBlock.Foreground = new SolidColorBrush(primaryTextColor);
        SettingsAccentTitleBlock.Visibility = Visibility.Visible;
        var swatches = new[]
        {
            (AccentSwatchIndigo, "#6366F1"), (AccentSwatchOrange, "#F97316"),
            (AccentSwatchYellow, "#EAB308"), (AccentSwatchGreen, "#22C55E"),
            (AccentSwatchCyan, "#06B6D4"), (AccentSwatchBlue, "#3B82F6"),
            (AccentSwatchPink, "#EC4899")
        };
        foreach (var (swatch, hex) in swatches)
        {
            swatch.Background = new SolidColorBrush(ParseHexColor(hex, first));
            swatch.Visibility = Visibility.Visible; swatch.Opacity = 1d; swatch.IsHitTestVisible = true;
        }
        ColorPickerTargetText.Foreground = new SolidColorBrush(primaryTextColor);
        ColorPickerTargetText.Visibility = Visibility.Visible;

        SettingsNavTitleBlock.Foreground = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42)) : Brushes.White;
        SettingsSectionTitle.Foreground = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42)) : Brushes.White;
        SettingsSectionDescription.Foreground = isLight
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(71, 85, 105))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));

        if (!_isUpdatingAccentFields)
        {
            _isUpdatingAccentFields = true;
            AccentHex1Box.Text = vm.Config.AccentGradientColor1;
            AccentHex2Box.Text = vm.Config.AccentGradientColor2;
            _isUpdatingAccentFields = false;
        }
        if (AccentPreview1Ellipse is not null) AccentPreview1Ellipse.Fill = new SolidColorBrush(first);
        if (AccentPreview2Ellipse is not null) AccentPreview2Ellipse.Fill = new SolidColorBrush(second);
        if (ColorPickerCurrentPreview is not null)
            ColorPickerCurrentPreview.Background = new SolidColorBrush(_colorPickerTarget == "Accent2" ? second : first);
        UpdateColorPickerFromTarget();

        ApplyAppearancePreviewLayout();
        UpdateWallpaperPlaybackState();
        SelectSettingsTab(_settingsActiveTab, scrollToTop: false);
        ScheduleSettingsScrollRestore(preservedScrollOffset);
    }

    private void SetThemeBrushResource(string key, System.Windows.Media.Color color)
    {
        Resources[key] = new SolidColorBrush(color);
        if (Application.Current is not null)
            Application.Current.Resources[key] = new SolidColorBrush(color);
    }

    private static Brush CreateAccentBrush(
        System.Windows.Media.Color first,
        System.Windows.Media.Color second,
        string? mode)
    {
        return string.Equals(mode, "Flat", StringComparison.OrdinalIgnoreCase)
            ? new SolidColorBrush(first)
            : new LinearGradientBrush(first, second, 0d);
    }

    private static SolidColorBrush CreateAccentForeground(
        System.Windows.Media.Color first,
        System.Windows.Media.Color second,
        string? mode)
    {
        var sample = string.Equals(mode, "Flat", StringComparison.OrdinalIgnoreCase)
            ? first
            : System.Windows.Media.Color.FromRgb(
                (byte)((first.R + second.R) / 2),
                (byte)((first.G + second.G) / 2),
                (byte)((first.B + second.B) / 2));
        var luma = (0.2126d * sample.R + 0.7152d * sample.G + 0.0722d * sample.B) / 255d;
        return new SolidColorBrush(luma >= 0.64d
            ? System.Windows.Media.Color.FromRgb(15, 23, 42)
            : Colors.White);
    }

    private static System.Windows.Media.Color ParseHexColor(string? value, System.Windows.Media.Color fallback)
    {
        if (!IsValidHex(value))
            return fallback;

        try
        {
            return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(value)!;
        }
        catch
        {
            return fallback;
        }
    }

    private void AutoSearchSteam_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.AutoDetectGameCommand.Execute(null);
    }

    private void OpenModsFolderFromSettings_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;
        OpenFolderInExplorer(vm.Config.ModsPath);
    }

    private static void OpenFolderInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = true,
                ArgumentList = { path }
            });
        }
        catch
        {
            // A missing shell or folder permission must not terminate the launcher.
        }
    }

    private void RefreshSettingsStorage_Click(object sender, RoutedEventArgs e)
    {
        RefreshSettingsInstalledModFiles();
        RefreshSettingsStorageOverview();
    }

    private void RefreshSettingsStorageOverview()
    {
        if (DataContext is not MainViewModel vm || StorageSummaryText is null)
            return;

        var generation = Interlocked.Increment(ref _storageRefreshGeneration);
        var modsPath = vm.Config.ModsPath;
        _ = RefreshSettingsStorageOverviewAsync(modsPath, generation);
    }

    private async Task RefreshSettingsStorageOverviewAsync(string? modsPath, int generation)
    {
        var metrics = await Task.Run(() =>
        {
            var modsBytes = GetDirectorySize(modsPath);
            var cacheBytes = GetDirectorySize(AppConfig.CacheDirectory);
            long freeBytes = 0;
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(
                    string.IsNullOrWhiteSpace(modsPath) ? AppConfig.AppDirectory : modsPath));
                if (!string.IsNullOrWhiteSpace(root))
                {
                    var drive = new DriveInfo(root);
                    if (drive.IsReady)
                        freeBytes = drive.AvailableFreeSpace;
                }
            }
            catch
            {
            }

            return (Mods: modsBytes, Cache: cacheBytes, Free: freeBytes);
        });

        if (Dispatcher.HasShutdownStarted ||
            generation != Volatile.Read(ref _storageRefreshGeneration) ||
            StorageSummaryText is null)
            return;

        StorageSummaryText.Text =
            $"Моди: {FormatBytes(metrics.Mods)}  •  Кеш зображень: {FormatBytes(metrics.Cache)}  •  Вільно: {FormatBytes(metrics.Free)}";

        StorageModsColumn.Width = new GridLength(Math.Max(0.01d, metrics.Mods), GridUnitType.Star);
        StorageCacheColumn.Width = new GridLength(Math.Max(0.01d, metrics.Cache), GridUnitType.Star);
        StorageFreeColumn.Width = new GridLength(Math.Max(0.01d, metrics.Free), GridUnitType.Star);
    }

    private static long GetDirectorySize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return 0;

        long bytes = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { bytes += new FileInfo(file).Length; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch
        {
        }

        return bytes;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024L * 1024L)
            return $"{bytes / 1024d:0.0} KB";
        if (bytes < 1024L * 1024L * 1024L)
            return $"{bytes / 1024d / 1024d:0.0} MB";
        return $"{bytes / 1024d / 1024d / 1024d:0.00} GB";
    }

    private void RefreshSettingsInstalledModFiles() =>
        _ = RefreshSettingsInstalledModFilesAsync();

    private async Task RefreshSettingsInstalledModFilesAsync()
    {
        if (DataContext is not MainViewModel vm)
            return;

        var generation = Interlocked.Increment(ref _installedFilesRefreshGeneration);
        var root = vm.Config.ModsPath;
        var files = await Task.Run(() =>
        {
            var result = new List<InstalledModFileInfo>();
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                return result;

            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*.dll", SearchOption.AllDirectories)
                             .Take(1500)
                             .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        var info = new FileInfo(file);
                        result.Add(new InstalledModFileInfo
                        {
                            Name = info.Name,
                            FullPath = info.FullName,
                            Path = Path.GetRelativePath(root, info.FullName),
                            SizeText = FormatBytes(info.Length)
                        });
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
            catch
            {
            }

            return result;
        });

        if (Dispatcher.HasShutdownStarted ||
            generation != Volatile.Read(ref _installedFilesRefreshGeneration))
            return;

        InstalledModFiles.Clear();
        foreach (var file in files)
            InstalledModFiles.Add(file);

        NoInstalledModFilesText.Visibility = InstalledModFiles.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void DeleteInstalledModFile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: InstalledModFileInfo file })
            return;

        if (DataContext is not MainViewModel vm)
            return;

        if (!vm.Config.FastModDelete)
        {
            var answer = MessageBox.Show(
                this,
                $"Видалити файл мода {file.Name}?",
                "HorizonLoader",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;
        }

        try
        {
            File.Delete(file.FullPath);
            RefreshSettingsInstalledModFiles();
            RefreshSettingsStorageOverview();
            SettingsSaveStatus = $"Видалено: {file.Name}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "HorizonLoader", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ScanModsSafety_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        SettingsScanStatus.Text = "Сканування структури папки модів...";
        try
        {
            var root = vm.Config.ModsPath;
            var report = await Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                    return "Папка модів не знайдена.";

                var duplicates = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                var suspicious = new List<string>();
                var dllCount = 0;

                foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Take(4000))
                {
                    var extension = Path.GetExtension(path);
                    if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                        extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) ||
                        extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
                        extension.Equals(".ps1", StringComparison.OrdinalIgnoreCase) ||
                        extension.Equals(".vbs", StringComparison.OrdinalIgnoreCase) ||
                        extension.Equals(".scr", StringComparison.OrdinalIgnoreCase))
                    {
                        suspicious.Add(Path.GetRelativePath(root, path));
                    }

                    if (!extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
                        continue;

                    dllCount++;
                    using var stream = File.OpenRead(path);
                    if (stream.Length < 2 || stream.ReadByte() != 'M' || stream.ReadByte() != 'Z')
                    {
                        suspicious.Add(Path.GetRelativePath(root, path) + " (invalid PE header)");
                        continue;
                    }

                    stream.Position = 0;
                    var hash = Convert.ToHexString(SHA256.HashData(stream));
                    if (!duplicates.TryGetValue(hash, out var files))
                        duplicates[hash] = files = new List<string>();
                    files.Add(Path.GetRelativePath(root, path));
                }

                var duplicateGroups = duplicates.Values.Count(files => files.Count > 1);
                return $"DLL: {dllCount} • груп дублікатів: {duplicateGroups} • підозрілих / сторонніх файлів: {suspicious.Count}" +
                       (suspicious.Count == 0
                           ? "\nСтруктурних відхилень не знайдено."
                           : "\n" + string.Join("\n", suspicious.Take(12)));
            });

            SettingsScanStatus.Text = report + "\nЦе структурна перевірка, не повноцінний антивірус.";
        }
        catch (Exception ex)
        {
            SettingsScanStatus.Text = "Перевірка завершилась помилкою: " + ex.GetBaseException().Message;
        }
    }

    private void OpenLauncherLogs_Click(object sender, RoutedEventArgs e)
    {
        var logsDirectory = Path.Combine(AppConfig.AppDirectory, "logs");
        Directory.CreateDirectory(logsDirectory);

        if (DataContext is MainViewModel vm && !string.IsNullOrWhiteSpace(vm.Config.GamePath))
        {
            var gameLog = Path.Combine(vm.Config.GamePath, "BepInEx", "LogOutput.log");
            if (File.Exists(gameLog))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(gameLog) { UseShellExecute = true });
                    return;
                }
                catch
                {
                }
            }
        }

        OpenFolderInExplorer(logsDirectory);
    }

    private void CopyLauncherLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var report = new StringBuilder();
            report.AppendLine("HorizonLoader diagnostics");
            var launcherVersionText = DataContext is MainViewModel currentVersionVm ? currentVersionVm.CurrentLauncherVersionText : "unknown";
            report.AppendLine($"Version: {launcherVersionText}");
            if (DataContext is MainViewModel currentVm)
            {
                report.AppendLine($"Game path: {currentVm.Config.GamePath}");
                report.AppendLine($"Mods path: {currentVm.Config.ModsPath}");
                report.AppendLine($"Target branch: {currentVm.Config.TargetGameVersion}");
                report.AppendLine($"Loader: {currentVm.Config.ModLoaderStatus}");
                var logPath = Path.Combine(currentVm.Config.GamePath ?? string.Empty, "BepInEx", "LogOutput.log");
                if (File.Exists(logPath))
                {
                    report.AppendLine();
                    report.AppendLine("BepInEx LogOutput.log (last 100 KB)");
                    var info = new FileInfo(logPath);
                    var start = Math.Max(0L, info.Length - 100 * 1024);
                    using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                    stream.Position = start;
                    using var reader = new StreamReader(stream, Encoding.UTF8, true);
                    report.Append(reader.ReadToEnd());
                }
            }

            Clipboard.SetText(report.ToString());
            SettingsSaveStatus = "Діагностику скопійовано в буфер обміну.";
        }
        catch (Exception ex)
        {
            SettingsSaveStatus = "Не вдалося скопіювати діагностику: " + ex.Message;
        }
    }

    private void UpdateOperatingSystemLabels()
    {
        var isWindows11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
        var os = isWindows11 ? "Windows 11" : "Windows 10";
        SettingsOsFooter.Text = $"{os} • {(Environment.Is64BitProcess ? "x64" : "x86")}";
        SettingsOsValue.Text = os;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject? parent)
        where T : DependencyObject
    {
        if (parent is null)
            yield break;

        foreach (var child in parent.GetSafeVisualChildren())
        {
            if (child is T typedChild)
                yield return typedChild;

            foreach (var descendant in FindVisualChildren<T>(child))
                yield return descendant;
        }
    }

    public sealed class CloudLanguageOption
    {
        public CloudLanguageInfo Info { get; init; } = new();
        public string Code => Info.Code;
        public string NativeName => Info.NativeName;
        public string EnglishName => Info.EnglishName;
        public string StatusText { get; init; } = string.Empty;
        public string ActionText { get; init; } = string.Empty;
        public bool IsActionEnabled { get; init; }
        public bool IsEmbedded { get; init; }
    }

    public sealed class InstalledModFileInfo
    {
        public string Name { get; init; } = string.Empty;
        public string FullPath { get; init; } = string.Empty;
        public string Path { get; init; } = string.Empty;
        public string SizeText { get; init; } = string.Empty;
    }

    private void BrowseGame_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Оберіть папку гри The Long Drive",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            vm.Config.GamePath = dialog.FolderName;
            vm.Config.ModsPath = ModService.ResolveModsPath(dialog.FolderName);
            vm.SaveSettingsCommand.Execute(null);
        }
    }

    private void BrowseMods_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Оберіть папку модів",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            vm.Config.ModsPath = dialog.FolderName;
            vm.SaveSettingsCommand.Execute(null);
        }
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.OpenBackupFolderCommand.Execute(null);
    }

    private void SyncGitHubTokenInput()
    {
        if (DataContext is not MainViewModel vm)
            return;

        var token = vm.Config.GitHubToken ?? string.Empty;
        GitHubTokenPasswordBox.Password = token;
        GitHubTokenVisibleTextBox.Text = token;
    }

    private void GitHubTokenPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm &&
            !GitHubTokenVisibleTextBox.IsVisible)
            vm.Config.GitHubToken = GitHubTokenPasswordBox.Password;
    }

    private void GitHubTokenVisibleTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (DataContext is MainViewModel vm &&
            GitHubTokenVisibleTextBox.Visibility == Visibility.Visible)
            vm.Config.GitHubToken = GitHubTokenVisibleTextBox.Text;
    }

    private void ToggleGitHubTokenVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (GitHubTokenVisibleTextBox.Visibility == Visibility.Visible)
        {
            GitHubTokenVisibleTextBox.Visibility = Visibility.Collapsed;
            GitHubTokenPasswordBox.Visibility = Visibility.Visible;
        }
        else
        {
            GitHubTokenVisibleTextBox.Text = GitHubTokenPasswordBox.Password;
            GitHubTokenPasswordBox.Visibility = Visibility.Collapsed;
            GitHubTokenVisibleTextBox.Visibility = Visibility.Visible;
        }
    }

    private void CreatorKeyPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm &&
            !string.Equals(vm.Config.CreatorKey, CreatorKeyPasswordBox?.Password, StringComparison.Ordinal))
        {
            vm.Config.CreatorKey = CreatorKeyPasswordBox?.Password ?? string.Empty;
        }
    }

    private void ClearGitHubToken_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.Config.GitHubToken = string.Empty;

        GitHubTokenPasswordBox.Password = string.Empty;
        GitHubTokenVisibleTextBox.Text = string.Empty;
    }

    private void ClearInstalledSearch_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.InstalledSearchText = string.Empty;
    }

    private static Brush BrushForLogLine(string line)
    {
        var match = LogLevelRegex.Match(line);
        var level = match.Success ? match.Groups["level"].Value : string.Empty;

        if (level.Equals("Fatal", StringComparison.OrdinalIgnoreCase) ||
            level.Equals("Error", StringComparison.OrdinalIgnoreCase))
            return Brushes.IndianRed;
        if (level.Equals("Warning", StringComparison.OrdinalIgnoreCase))
            return Brushes.Gold;
        if (level.Equals("Debug", StringComparison.OrdinalIgnoreCase))
            return Brushes.Gray;
        if (!match.Success && line.Contains("Exception", StringComparison.OrdinalIgnoreCase))
            return Brushes.IndianRed;
        return Brushes.LightGray;
    }

    private void RefreshGameLogViewer()
    {
        if (DataContext is not MainViewModel vm || vm.SelectedSection != "Logs" || GameLogViewer is null)
            return;

        var path = Path.Combine(vm.Config.GamePath ?? string.Empty, "BepInEx", "LogOutput.log");
        if (!File.Exists(path))
        {
            if (GameLogViewer.Document.Blocks.Count == 0)
                GameLogViewer.Document.Blocks.Add(
                    new Paragraph(new Run("Файл логу ще не створено — запусти гру.") { Foreground = Brushes.Gray })
                    { Margin = new Thickness(0) });
            _logPath = string.Empty;
            _logPosition = 0;
            return;
        }

        try
        {
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            if (!string.Equals(path, _logPath, StringComparison.OrdinalIgnoreCase) ||
                stream.Length < _logPosition)
            {
                _logPath = path;
                _logPosition = Math.Max(0L, stream.Length - 256 * 1024);
                GameLogViewer.Document.Blocks.Clear();

                stream.Position = _logPosition;
                using var initialReader = new StreamReader(stream, Encoding.UTF8, true, 4096, leaveOpen: true);
                var initialText = initialReader.ReadToEnd();
                foreach (var line in initialText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).TakeLast(900))
                    GameLogViewer.Document.Blocks.Add(
                        new Paragraph(new Run(line) { Foreground = BrushForLogLine(line) })
                        { Margin = new Thickness(0) });

                _logPosition = stream.Length;
                if (GameLogViewer.Document.Blocks.Count > 0)
                    GameLogViewer.ScrollToEnd();
                return;
            }

            if (stream.Length == _logPosition)
                return;

            var atBottom = GameLogViewer.VerticalOffset + GameLogViewer.ViewportHeight >=
                           GameLogViewer.ExtentHeight - 4;

            stream.Position = _logPosition;
            using var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, leaveOpen: true);
            var text = reader.ReadToEnd();
            var lastNewLine = text.LastIndexOf('\n');
            if (lastNewLine < 0)
                return;

            var remainder = text[(lastNewLine + 1)..];
            text = text[..(lastNewLine + 1)];
            _logPosition = stream.Position - Encoding.UTF8.GetByteCount(remainder);

            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                GameLogViewer.Document.Blocks.Add(
                    new Paragraph(new Run(line) { Foreground = BrushForLogLine(line) })
                    { Margin = new Thickness(0) });

            while (GameLogViewer.Document.Blocks.Count > MaxLogParagraphs)
                GameLogViewer.Document.Blocks.Remove(GameLogViewer.Document.Blocks.FirstBlock);

            if (atBottom)
                GameLogViewer.ScrollToEnd();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void ClearGameLogView_Click(object sender, RoutedEventArgs e)
    {
        GameLogViewer.Document.Blocks.Clear();
        _logPath = string.Empty;
        _logPosition = 0;
    }

    private void OpenGameLogsFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var path = Path.Combine(vm.Config.GamePath ?? string.Empty, "BepInEx");
        try
        {
            if (!Directory.Exists(path))
                return;

            var startInfo = new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add(path);
            Process.Start(startInfo);
        }
        catch { }
    }

    private void CopyGameLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = new TextRange(GameLogViewer.Document.ContentStart, GameLogViewer.Document.ContentEnd).Text;
            Clipboard.SetText(text ?? string.Empty);
            if (DataContext is MainViewModel vm)
                vm.StatusText = "Лог скопійовано в буфер обміну.";
        }
        catch { }
    }

    private void DismissCompatibilityWarning_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.DismissCompatibilityWarningCommand.Execute(null);
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppConfig.GitHubUrl)
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Do not let an unavailable shell/browser take down the launcher.
        }
    }

    private void Toggle_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox checkBox ||
            checkBox.DataContext is not ModItem mod ||
            DataContext is not MainViewModel vm ||
            !mod.IsInstalled)
        {
            return;
        }

        mod.IsEnabled = true;
        vm.ToggleModCommand.Execute(mod);
    }

    private void Toggle_Unchecked(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox checkBox ||
            checkBox.DataContext is not ModItem mod ||
            DataContext is not MainViewModel vm ||
            !mod.IsInstalled)
        {
            return;
        }

        mod.IsEnabled = false;
        vm.ToggleModCommand.Execute(mod);
    }

    private void AccentPreset_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || sender is not Button button || button.Tag is not string tag)
            return;

        var colors = tag.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var color1 = colors.Length > 0 ? colors[0] : "#F59E0B";
        var color2 = colors.Length > 1 ? colors[1] : color1;

        vm.Config.AccentGradientColor1 = color1;
        vm.Config.AccentGradientColor2 = color2;
        vm.Config.AccentColor = color1;
    }

    private async void DashboardTileResize_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm ||
            sender is not Button button ||
            button.DataContext is not MainViewModel.DashboardTile tile ||
            !int.TryParse(button.Tag?.ToString(), out var width))
            return;

        await vm.ResizeDashboardTileAsync(tile.Id, width);
    }

    private async void DashboardTileDelete_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm ||
            sender is not Button button ||
            button.DataContext is not MainViewModel.DashboardTile tile ||
            !tile.IsCustom)
            return;

        await vm.DeleteCustomDashboardTileAsync(tile.Id);
    }

    private static ComboBoxItem CreateDarkComboBoxItem(string content, object tag)
    {
        return new ComboBoxItem
        {
            Content = content,
            Tag = tag,
            Foreground = Brushes.WhiteSmoke,
            Background = new SolidColorBrush(Color.FromRgb(22, 27, 38))
        };
    }

    private async void CreateDashboardTile_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var dialog = new Window
        {
            Owner = this,
            Width = 520,
            Height = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            Background = new SolidColorBrush(Color.FromRgb(11, 13, 18)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(42, 52, 69)),
            BorderThickness = new Thickness(1),
            ShowInTaskbar = false
        };

        var root = new StackPanel { Margin = new Thickness(22) };
        root.Children.Add(new TextBlock
        {
            Text = "Створити власну плитку",
            Foreground = Brushes.White,
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 16)
        });

        root.Children.Add(new TextBlock { Text = "Заголовок", Foreground = Brushes.LightGray, FontSize = 10 });
        var titleBox = new TextBox { Style = (Style)FindResource("DarkTextBoxStyle") };
        root.Children.Add(titleBox);

        root.Children.Add(new TextBlock { Text = "Опис / нотатка", Foreground = Brushes.LightGray, FontSize = 10, Margin = new Thickness(0, 12, 0, 0) });
        var descriptionBox = new TextBox
        {
            Style = (Style)FindResource("DarkTextBoxStyle"),
            Height = 86,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top
        };
        root.Children.Add(descriptionBox);

        root.Children.Add(new TextBlock { Text = "Дія при кліку", Foreground = Brushes.LightGray, FontSize = 10, Margin = new Thickness(0, 12, 0, 0) });
        var actionBox = new ComboBox
        {
            Height = 38,
            Foreground = Brushes.WhiteSmoke,
            Background = new SolidColorBrush(Color.FromRgb(15, 18, 25)),
            SelectedIndex = 0
        };
        actionBox.Items.Add(CreateDarkComboBoxItem("Просто нотатка", "Note"));
        actionBox.Items.Add(CreateDarkComboBoxItem("Відкрити папку гри", "GameFolder"));
        actionBox.Items.Add(CreateDarkComboBoxItem("Відкрити папку модів", "ModsFolder"));
        actionBox.Items.Add(CreateDarkComboBoxItem("Відкрити посилання", "Url"));
        root.Children.Add(actionBox);

        root.Children.Add(new TextBlock { Text = "Посилання", Foreground = Brushes.LightGray, FontSize = 10, Margin = new Thickness(0, 12, 0, 0) });
        var urlBox = new TextBox { Style = (Style)FindResource("DarkTextBoxStyle"), IsEnabled = false };
        root.Children.Add(urlBox);

        root.Children.Add(new TextBlock { Text = "Початковий розмір", Foreground = Brushes.LightGray, FontSize = 10, Margin = new Thickness(0, 12, 0, 0) });
        var widthBox = new ComboBox
        {
            Height = 38,
            Foreground = Brushes.WhiteSmoke,
            Background = new SolidColorBrush(Color.FromRgb(15, 18, 25)),
            SelectedIndex = 0
        };
        widthBox.Items.Add(CreateDarkComboBoxItem("1x", 1));
        widthBox.Items.Add(CreateDarkComboBoxItem("2x", 2));
        widthBox.Items.Add(CreateDarkComboBoxItem("3x", 3));
        root.Children.Add(widthBox);

        actionBox.SelectionChanged += (_, _) =>
        {
            urlBox.IsEnabled = actionBox.SelectedItem is ComboBoxItem item &&
                               string.Equals(item.Tag?.ToString(), "Url", StringComparison.OrdinalIgnoreCase);
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        var cancel = new Button { Content = "Скасувати", Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = "Створити", Padding = new Thickness(16, 8, 16, 8) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        root.Children.Add(buttons);
        cancel.Click += (_, _) => dialog.Close();
        save.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(titleBox.Text))
            {
                MessageBox.Show(dialog, "Вкажіть заголовок плитки.", "HorizonLoader", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var action = (actionBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Note";
            var url = urlBox.Text.Trim();

            if (action == "Url" &&
                (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                 (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
            {
                MessageBox.Show(dialog, "Вкажіть коректне HTTP/HTTPS-посилання.", "HorizonLoader", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var width = (widthBox.SelectedItem as ComboBoxItem)?.Tag is int value ? value : 1;
            await vm.AddCustomDashboardTileAsync(new CustomDashboardTileConfig
            {
                Title = titleBox.Text,
                Description = descriptionBox.Text,
                ActionType = action,
                ActionValue = url,
                WidthUnits = width
            });
            dialog.Close();
        };

        dialog.Content = root;
        dialog.ShowDialog();
    }

    private void DashboardTile_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dashboardDragStartPoint = null;
        _dashboardDragTileId = null;

        var originalSource = e.OriginalSource as DependencyObject;
        if (FindVisualParent<Button>(originalSource) is not null)
            return;

        var tileElement = FindVisualParent<FrameworkElement>(originalSource);
        if (tileElement?.DataContext is not MainViewModel.DashboardTile tile)
            return;

        _dashboardDragStartPoint = e.GetPosition(DashboardTilesPanel);
        _dashboardDragTileId = tile.Id;
    }

    private void DashboardTile_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _dashboardDragStartPoint = null;
        _dashboardDragTileId = null;
    }

    private void DashboardTile_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed ||
            _dashboardDragStartPoint is not Point startPoint ||
            string.IsNullOrWhiteSpace(_dashboardDragTileId))
        {
            return;
        }

        var currentPosition = e.GetPosition(DashboardTilesPanel);
        if (Math.Abs(currentPosition.X - startPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(currentPosition.Y - startPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var tileId = _dashboardDragTileId;
        _dashboardDragStartPoint = null;
        _dashboardDragTileId = null;
        DragDrop.DoDragDrop(DashboardTilesPanel, tileId, DragDropEffects.Move);
    }

    private async void DashboardTiles_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !e.Data.GetDataPresent(typeof(string)))
            return;

        var id = e.Data.GetData(typeof(string)) as string;
        if (string.IsNullOrWhiteSpace(id))
            return;

        var target = FindVisualParent<FrameworkElement>(e.OriginalSource as DependencyObject);
        var targetTile = target?.DataContext as MainViewModel.DashboardTile;
        if (targetTile is null || string.Equals(targetTile.Id, id, StringComparison.OrdinalIgnoreCase))
            return;

        var items = vm.DashboardTiles.ToList();
        var sourceIndex = items.FindIndex(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
        var targetIndex = items.FindIndex(t => string.Equals(t.Id, targetTile.Id, StringComparison.OrdinalIgnoreCase));
        if (sourceIndex < 0 || targetIndex < 0)
            return;

        var item = vm.DashboardTiles[sourceIndex];
        vm.DashboardTiles.RemoveAt(sourceIndex);
        if (sourceIndex < targetIndex)
            targetIndex--;
        targetIndex = Math.Clamp(targetIndex, 0, vm.DashboardTiles.Count);
        vm.DashboardTiles.Insert(targetIndex, item);
        await vm.SaveDashboardTileOrderAsync();
        e.Handled = true;
    }

}

public static class ImageCache
{
    private static readonly ConditionalWeakTable<Image, ImageLoadState> LoadStates = new();

    public static readonly DependencyProperty UrlProperty =
        DependencyProperty.RegisterAttached(
            "Url",
            typeof(string),
            typeof(ImageCache),
            new PropertyMetadata(string.Empty, OnUrlChanged));

    public static void SetUrl(DependencyObject element, string value) =>
        element.SetValue(UrlProperty, value);

    public static string GetUrl(DependencyObject element) =>
        (string)element.GetValue(UrlProperty);

    private static void OnUrlChanged(
        DependencyObject d,
        DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
            return;

        var state = LoadStates.GetValue(image, static _ => new ImageLoadState());
        var url = e.NewValue as string;
        CancellationTokenSource? cancellation = null;
        CancellationTokenSource? previousCancellation;
        bool previousRequestWasWaitingForLoaded;
        long requestVersion;

        lock (state.Sync)
        {
            requestVersion = ++state.Version;
            previousCancellation = state.Cancellation;
            previousRequestWasWaitingForLoaded = state.PendingLoadedHandler is not null;
            state.Cancellation = null;

            if (state.PendingLoadedHandler is not null)
            {
                image.Loaded -= state.PendingLoadedHandler;
                state.PendingLoadedHandler = null;
            }

            if (!string.IsNullOrWhiteSpace(url))
            {
                cancellation = new CancellationTokenSource();
                state.Cancellation = cancellation;
            }
        }

        previousCancellation?.Cancel();
        // A request waiting for Loaded has no async continuation that can dispose
        // its CTS, so release it here. Active requests dispose theirs in finally.
        if (previousRequestWasWaitingForLoaded)
            previousCancellation?.Dispose();

        image.BeginAnimation(UIElement.OpacityProperty, null);
        image.Source = null;
        image.Opacity = 0;

        if (string.IsNullOrWhiteSpace(url) || cancellation is null)
            return;

        if (Window.GetWindow(image) is null)
        {
            RoutedEventHandler? loaded = null;
            loaded = async (_, _) =>
            {
                image.Loaded -= loaded;
                var isCurrent = false;
                lock (state.Sync)
                {
                    if (ReferenceEquals(state.PendingLoadedHandler, loaded))
                        state.PendingLoadedHandler = null;
                    isCurrent = state.Version == requestVersion;
                }

                if (!isCurrent)
                {
                    cancellation.Cancel();
                    cancellation.Dispose();
                    return;
                }

                await LoadRemoteImageAsync(
                    image, url, state, requestVersion, cancellation);
            };

            lock (state.Sync)
            {
                if (state.Version != requestVersion)
                {
                    cancellation.Cancel();
                    cancellation.Dispose();
                    return;
                }

                state.PendingLoadedHandler = loaded;
            }

            image.Loaded += loaded;
            return;
        }

        _ = LoadRemoteImageAsync(image, url, state, requestVersion, cancellation);
    }

    private static async Task LoadRemoteImageAsync(
        Image image,
        string url,
        ImageLoadState state,
        long requestVersion,
        CancellationTokenSource cancellation)
    {
        try
        {
            var window = Window.GetWindow(image);
            if (window?.DataContext is not MainViewModel vm)
                return;

            // All catalog/library covers use the same bounded decode dimensions.
            var bitmap = await vm.GetImageAsync(url, 360, cancellation.Token);
            if (bitmap is null || cancellation.IsCancellationRequested)
                return;

            lock (state.Sync)
            {
                if (state.Version != requestVersion)
                    return;
            }

            if (!image.Dispatcher.CheckAccess())
            {
                await image.Dispatcher.InvokeAsync(() =>
                    ApplyImage(image, bitmap, state, requestVersion, cancellation.Token));
            }
            else
            {
                ApplyImage(image, bitmap, state, requestVersion, cancellation.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Optional preview failures never hide the vector fallback.
        }
        finally
        {
            lock (state.Sync)
            {
                if (ReferenceEquals(state.Cancellation, cancellation))
                    state.Cancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private static void ApplyImage(
        Image image,
        BitmapSource bitmap,
        ImageLoadState state,
        long requestVersion,
        CancellationToken cancellationToken)
    {
        lock (state.Sync)
        {
            if (state.Version != requestVersion || cancellationToken.IsCancellationRequested)
                return;
        }

        image.Source = bitmap;
        image.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(160),
                FillBehavior = FillBehavior.HoldEnd
            });
    }

    private sealed class ImageLoadState
    {
        public object Sync { get; } = new();
        public long Version { get; set; }
        public CancellationTokenSource? Cancellation { get; set; }
        public RoutedEventHandler? PendingLoadedHandler { get; set; }
    }
}
