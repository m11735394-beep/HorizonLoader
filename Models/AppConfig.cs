using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.IO;
using System.Runtime.CompilerServices;

namespace HorizonLoader.Models;

public sealed class InstalledModMeta
{
    public string Version { get; set; } = string.Empty;
    public DateTimeOffset? UpdatedAt { get; set; }
    public string InstallPath { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}

public sealed class CustomDashboardTileConfig
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ActionType { get; set; } = "Note";
    public string ActionValue { get; set; } = string.Empty;
    public int WidthUnits { get; set; } = 1;
}

public sealed class AppConfig : INotifyPropertyChanged
{
    public static string LauncherExecutablePath =>
        Environment.ProcessPath ??
        Assembly.GetEntryAssembly()?.Location ??
        typeof(AppConfig).Assembly.Location;

    // Read version information from the running HorizonLoader.exe so the About
    // panel and updater compare the version of the installed executable.
    public static string LauncherVersion => GetRunningExecutableVersion();

    private static string GetRunningExecutableVersion()
    {
        var executablePath = LauncherExecutablePath;
        if (!string.IsNullOrWhiteSpace(executablePath) &&
            string.Equals(
                Path.GetFileNameWithoutExtension(executablePath),
                "HorizonLoader",
                StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var fileVersion = FileVersionInfo.GetVersionInfo(executablePath);
                foreach (var candidate in new[] { fileVersion.ProductVersion, fileVersion.FileVersion })
                {
                    var match = Regex.Match(
                        candidate?.Trim() ?? string.Empty,
                        @"^[vV]?(?<version>\d+\.\d+\.\d+(?:\.\d+)?)(?:\+.*)?$");
                    if (match.Success &&
                        System.Version.TryParse(match.Groups["version"].Value, out var parsed))
                    {
                        return NormalizeLauncherVersion(parsed).ToString(3);
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("HorizonLoader: could not read executable version metadata: " + ex.Message);
            }
        }

        var assemblyVersion = (Assembly.GetEntryAssembly() ?? typeof(AppConfig).Assembly).GetName().Version;
        return assemblyVersion is null
            ? "0.0.0"
            : NormalizeLauncherVersion(assemblyVersion).ToString(3);
    }

    private static System.Version NormalizeLauncherVersion(System.Version version) =>
        new(
            version.Major,
            version.Minor,
            Math.Max(0, version.Build),
            Math.Max(0, version.Revision));

    public const string CurrentTestBuild = "V2024.11.26b_test";
    public const string LegacyBuild = "2023 Legacy";
    public const string LegacyMultiplayerBuild = "v2023.05.02d_nonVR_Multi";
    public const bool DefaultMinimizeToTrayOnClose = true;

    public static bool IsLegacyGameVersion(string? version) =>
        !string.IsNullOrWhiteSpace(version) &&
        (version.IndexOf("2023", StringComparison.OrdinalIgnoreCase) >= 0 ||
         version.IndexOf("legacy", StringComparison.OrdinalIgnoreCase) >= 0);

    public static bool IsCurrentTestGameVersion(string? version) =>
        !string.IsNullOrWhiteSpace(version) &&
        (version.IndexOf("2024", StringComparison.OrdinalIgnoreCase) >= 0 ||
         version.IndexOf("2025", StringComparison.OrdinalIgnoreCase) >= 0 ||
         version.IndexOf("2026", StringComparison.OrdinalIgnoreCase) >= 0 ||
         version.IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0);
    public const string AutoLaunchParametersMode = "Auto";
    public const string ManualLaunchParametersMode = "Manual";
    public const string DefaultCatalogUrl = "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/catalog.json";
    public const bool DefaultShowOnlineCounterInHeader = true;
    public static IReadOnlyList<string> DefaultNavItemsOrder { get; } =
        Array.AsReadOnly(new[] { "Home", "Catalog", "Installed", "Logs", "Settings" });
    public const string GitHubUrl = "https://github.com/m11735394-beep/HorizonLoader";

    private string _modsPath = string.Empty;
    private string _gamePath = string.Empty;
    private string _catalogUrl = DefaultCatalogUrl;
    private bool _useOnlineCatalog = true;
    private bool _autoCheckForUpdates = true;
    private string _targetGameVersion = CurrentTestBuild;
    private string _modLoaderStatus = "Not checked";
    private bool _modLoaderDetected;
    private string _detectedLoaderFile = string.Empty;
    private long _cacheSizeBytes;
    private bool _enableInGameMenu = true;
    private bool _enableLegacyCompatibilityEmulator = true;
    private string _language = "UA";
    private string _gitHubToken = string.Empty;
    private bool _autoTranslateDescriptions;
    private bool _enableUnityPerformanceMode;
    private string _performanceProfile = "Standard";
    private string _performanceTargetFrameRate = "Unlimited";
    private bool _performanceOptimizeVegetation = true;
    private bool _performanceOptimizeMirrors = true;
    private bool _performanceIncrementalGc = true;
    private bool _performanceDisablePostProcessing;
    private bool _performanceDisablePhysicsAutoSync;
    private bool _performanceHighProcessPriority;
    private int _renderScalePercent = 100;
    private bool _horizonOnlineEnabled = true;
    private bool _showOnlineCounterInHeader = DefaultShowOnlineCounterInHeader;
    private string _horizonOnlineSmoothing = "Medium";
    private string _clientSessionId = string.Empty;
    private string _launchParametersMode = AutoLaunchParametersMode;
    private string _manualLaunchArguments = string.Empty;
    private string _accentColor = "#F59E0B";
    private double _accentHue = 38.4d;
    private bool _tileDashboardMode;
    private bool _liveAnimatedBackground = true;
    private string _customBackgroundPath = string.Empty;
    private double _backgroundMediaOpacity = 30d;
    private double _cardBackdropOpacity = 82d;
    private bool _minimizeToTrayOnClose = DefaultMinimizeToTrayOnClose;
    private string _buildProfile = "За замовчуванням";
    private string _accentGradientColor1 = "#F59E0B";
    private string _accentGradientColor2 = "#EF4444";
    private bool _legacySupportEnabled;
    private bool _legacyAntiFallThroughMapEnabled;
    private bool _legacyAntiPartExplosionEnabled;
    private bool _legacyFuelWeightCalculationEnabled;
    private bool _legacyCustomRadioErrorGuardEnabled;
    private bool _legacySteeringInputRecoveryEnabled;
    private bool _legacyAntiCarStickEnabled;
    private bool _legacyAntiTrailerWhipEnabled;
    private List<string> _dashboardTileOrder = new()
    {
        "GameStatus", "InstalledMods", "Catalog", "HorizonCore", "FpsBoost", "Updates"
    };
    private Dictionary<string, int> _dashboardTileWidths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GameStatus"] = 1,
        ["InstalledMods"] = 1,
        ["Catalog"] = 1,
        ["HorizonCore"] = 1,
        ["FpsBoost"] = 1,
        ["Updates"] = 1
    };
    private List<CustomDashboardTileConfig> _customDashboardTiles = new();
    private Dictionary<string, InstalledModMeta> _installedModsMeta = new(StringComparer.OrdinalIgnoreCase);
    private bool _autoRepairEnabled = true;
    private Dictionary<string, int> _modRepairAttempts = new(StringComparer.OrdinalIgnoreCase);
    private bool _streamerMode;
    private string _creatorKey = string.Empty;
    private bool _isCreatorVerified;
    private string _creatorDisplayName = string.Empty;
    private string _creatorBadgeTitle = "Creator";
    private bool _autoStartWithWindows;
    private bool _startMinimizedToTray;
    private bool _minimizeToTrayOnGameLaunch;
    private bool _doubleClickActions;
    private bool _fastModDelete;
    private string _theme = "Dark";
    private string _accentMode = "Gradient";
    private string _catalogLayoutMode = "Grid";
    private bool _transparentIslands = true;
    private bool _notificationsEnabled = true;
    private bool _notificationSound = true;
    private bool _notifyNewVersion = true;
    private bool _notifyModInstallComplete = true;
    private bool _notifyModErrors = true;
    private string _customNotificationSoundPath = string.Empty;
    private bool _quietModeOnSettingsChanges;
    private string _navigationPosition = "Left";
    private string _navigationDisplayMode = "Compact";
    private string _navigationStyle = "Docked";
    private int _navigationStyleSchemaVersion;
    private double _navCustomXPercent = 0.02d;
    private double _navCustomYPercent = 0.5d;
    private double _interfaceCornerRadius = 12d;
    private List<string> _navItemsOrder = new() { "Home", "Catalog", "Installed", "Logs", "Settings" };

    public string ModsPath { get => _modsPath; set => Set(ref _modsPath, value ?? string.Empty); }
    public string GamePath { get => _gamePath; set => Set(ref _gamePath, value ?? string.Empty); }
    public string CatalogUrl { get => _catalogUrl; set => Set(ref _catalogUrl, value ?? string.Empty); }
    public bool UseOnlineCatalog { get => _useOnlineCatalog; set => Set(ref _useOnlineCatalog, value); }
    public bool AutoCheckForUpdates { get => _autoCheckForUpdates; set => Set(ref _autoCheckForUpdates, value); }
    public bool EnableInGameMenu { get => _enableInGameMenu; set => Set(ref _enableInGameMenu, value); }
    public bool EnableLegacyCompatibilityEmulator { get => _enableLegacyCompatibilityEmulator; set => Set(ref _enableLegacyCompatibilityEmulator, value); }
    public bool ShowOnlineCounterInHeader { get => _showOnlineCounterInHeader; set => Set(ref _showOnlineCounterInHeader, value); }
    public bool AutoRepairEnabled { get => _autoRepairEnabled; set => Set(ref _autoRepairEnabled, value); }
    public bool StreamerMode { get => _streamerMode; set => Set(ref _streamerMode, value); }
    public string CreatorKey { get => _creatorKey; set => Set(ref _creatorKey, value?.Trim() ?? string.Empty); }
    public bool IsCreatorVerified { get => _isCreatorVerified; set => Set(ref _isCreatorVerified, value); }
    public string CreatorDisplayName { get => _creatorDisplayName; set => Set(ref _creatorDisplayName, value?.Trim() ?? string.Empty); }
    public string CreatorBadgeTitle { get => _creatorBadgeTitle; set => Set(ref _creatorBadgeTitle, string.IsNullOrWhiteSpace(value) ? "Creator" : value.Trim()); }

    public bool AutoStartWithWindows { get => _autoStartWithWindows; set => Set(ref _autoStartWithWindows, value); }
    public bool StartMinimizedToTray { get => _startMinimizedToTray; set => Set(ref _startMinimizedToTray, value); }
    public bool MinimizeToTrayOnGameLaunch { get => _minimizeToTrayOnGameLaunch; set => Set(ref _minimizeToTrayOnGameLaunch, value); }
    public bool DoubleClickActions { get => _doubleClickActions; set => Set(ref _doubleClickActions, value); }
    public bool FastModDelete { get => _fastModDelete; set => Set(ref _fastModDelete, value); }
    public bool TransparentIslands { get => _transparentIslands; set => Set(ref _transparentIslands, value); }
    public bool NotificationsEnabled { get => _notificationsEnabled; set => Set(ref _notificationsEnabled, value); }
    public bool NotificationSound { get => _notificationSound; set => Set(ref _notificationSound, value); }
    public bool NotifyNewVersion { get => _notifyNewVersion; set => Set(ref _notifyNewVersion, value); }
    public bool NotifyModInstallComplete { get => _notifyModInstallComplete; set => Set(ref _notifyModInstallComplete, value); }
    public bool NotifyModErrors { get => _notifyModErrors; set => Set(ref _notifyModErrors, value); }
    public string CustomNotificationSoundPath
    {
        get => _customNotificationSoundPath;
        set => Set(ref _customNotificationSoundPath, string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim());
    }
    public bool QuietModeOnSettingsChanges { get => _quietModeOnSettingsChanges; set => Set(ref _quietModeOnSettingsChanges, value); }

    public string NavigationPosition
    {
        get => _navigationPosition;
        set
        {
            var normalized = value?.Trim() switch
            {
                "Right" => "Right",
                "Bottom" => "Bottom",
                "Top" => "Top",
                _ => "Left"
            };
            Set(ref _navigationPosition, normalized);
        }
    }

    public string NavigationDisplayMode
    {
        get => _navigationDisplayMode;
        set => Set(ref _navigationDisplayMode,
            string.Equals(value, "Expanded", StringComparison.OrdinalIgnoreCase) ? "Expanded" : "Compact");
    }

    public string NavigationStyle
    {
        get => _navigationStyle;
        set => Set(ref _navigationStyle,
            string.Equals(value, "Docked", StringComparison.OrdinalIgnoreCase) ? "Docked" : "Floating");
    }

    public List<string> NavItemsOrder
    {
        get => _navItemsOrder;
        set
        {
            var normalized = new List<string>(DefaultNavItemsOrder.Count);
            foreach (var item in value ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                var canonical = DefaultNavItemsOrder.FirstOrDefault(k =>
                    string.Equals(k, item.Trim(), StringComparison.OrdinalIgnoreCase));
                if (canonical is not null && !normalized.Any(x => string.Equals(x, canonical, StringComparison.OrdinalIgnoreCase)))
                    normalized.Add(canonical);
            }
            foreach (var item in DefaultNavItemsOrder)
                if (!normalized.Any(x => string.Equals(x, item, StringComparison.OrdinalIgnoreCase)))
                    normalized.Add(item);
            Set(ref _navItemsOrder, normalized);
        }
    }

    /// <summary>Horizontal position as a fraction of the available travel range (0..1).</summary>
    public int NavigationStyleSchemaVersion
    {
        get => _navigationStyleSchemaVersion;
        set => Set(ref _navigationStyleSchemaVersion, Math.Max(0, value));
    }

    public double NavCustomXPercent
    {
        get => _navCustomXPercent;
        set => Set(ref _navCustomXPercent, double.IsFinite(value) ? Math.Clamp(value, 0d, 1d) : 0.02d);
    }

    /// <summary>Vertical position as a fraction of the available travel range (0..1).</summary>
    public double NavCustomYPercent
    {
        get => _navCustomYPercent;
        set => Set(ref _navCustomYPercent, double.IsFinite(value) ? Math.Clamp(value, 0d, 1d) : 0.5d);
    }

    public double InterfaceCornerRadius
    {
        get => _interfaceCornerRadius;
        set => Set(ref _interfaceCornerRadius, double.IsFinite(value) ? Math.Clamp(value, 4d, 20d) : 12d);
    }

    public string Theme
    {
        get => _theme;
        set => Set(ref _theme, value?.Trim() switch
        {
            "System" => "System",
            "Light" => "Light",
            "OLED" => "OLED",
            _ => "Dark"
        });
    }

    public string AccentMode
    {
        get => _accentMode;
        set => Set(ref _accentMode, string.Equals(value, "Flat", StringComparison.OrdinalIgnoreCase) ? "Flat" : "Gradient");
    }

    public string CatalogLayoutMode
    {
        get => _catalogLayoutMode;
        set => Set(ref _catalogLayoutMode, string.Equals(value, "List", StringComparison.OrdinalIgnoreCase) ? "List" : "Grid");
    }

    public Dictionary<string, int> ModRepairAttempts
    {
        get => _modRepairAttempts;
        set
        {
            var normalized = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (value is not null)
            {
                foreach (var item in value)
                {
                    if (!string.IsNullOrWhiteSpace(item.Key))
                        normalized[item.Key.Trim()] = Math.Clamp(item.Value, 0, 2);
                }
            }

            _modRepairAttempts = normalized;
            OnPropertyChanged();
        }
    }
    public string Language
    {
        get => _language;
        set
        {
            var normalized = (value ?? string.Empty).Trim().Replace('_', '-').ToLowerInvariant();
            if (normalized is "ua" or "uk")
                normalized = "uk";

            if (normalized.Length > 35 ||
                !System.Text.RegularExpressions.Regex.IsMatch(
                    normalized,
                    "^[a-z]{2,3}(-[a-z0-9]{2,8})*$",
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            {
                normalized = "uk";
            }

            Set(ref _language, normalized);
        }
    }

    public bool AutoTranslateDescriptions { get => _autoTranslateDescriptions; set => Set(ref _autoTranslateDescriptions, value); }

    [JsonIgnore]
    public string GitHubToken
    {
        get => _gitHubToken;
        set => Set(ref _gitHubToken, value ?? string.Empty);
    }

    [JsonPropertyName("GitHubTokenProtected")]
    public string GitHubTokenProtected
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_gitHubToken))
                return string.Empty;

            try
            {
                var bytes = ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(_gitHubToken),
                    optionalEntropy: null,
                    DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(bytes);
            }
            catch
            {
                return string.Empty;
            }
        }
        set
        {
            _gitHubToken = TryUnprotectToken(value);
            OnPropertyChanged(nameof(GitHubToken));
        }
    }

    private static string TryUnprotectToken(string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
            return string.Empty;

        try
        {
            var bytes = ProtectedData.Unprotect(
                Convert.FromBase64String(protectedValue),
                optionalEntropy: null,
                DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return string.Empty;
        }
    }

    public bool EnableUnityPerformanceMode { get => _enableUnityPerformanceMode; set => Set(ref _enableUnityPerformanceMode, value); }

    public string PerformanceProfile
    {
        get => _performanceProfile;
        set
        {
            var normalized = string.Equals(value, "Balanced", StringComparison.OrdinalIgnoreCase)
                ? "Balanced"
                : string.Equals(value, "MaxFps", StringComparison.OrdinalIgnoreCase)
                    ? "MaxFps"
                    : "Standard";
            Set(ref _performanceProfile, normalized);
        }
    }

    public string PerformanceTargetFrameRate
    {
        get => _performanceTargetFrameRate;
        set
        {
            var normalized = value is "60" or "120" or "144" ? value : "Unlimited";
            Set(ref _performanceTargetFrameRate, normalized);
        }
    }

    public bool PerformanceOptimizeVegetation { get => _performanceOptimizeVegetation; set => Set(ref _performanceOptimizeVegetation, value); }
    public bool PerformanceOptimizeMirrors { get => _performanceOptimizeMirrors; set => Set(ref _performanceOptimizeMirrors, value); }
    public bool PerformanceIncrementalGc { get => _performanceIncrementalGc; set => Set(ref _performanceIncrementalGc, value); }
    public bool PerformanceDisablePostProcessing { get => _performanceDisablePostProcessing; set => Set(ref _performanceDisablePostProcessing, value); }
    public bool PerformanceDisablePhysicsAutoSync { get => _performanceDisablePhysicsAutoSync; set => Set(ref _performanceDisablePhysicsAutoSync, value); }
    public bool PerformanceHighProcessPriority { get => _performanceHighProcessPriority; set => Set(ref _performanceHighProcessPriority, value); }

    public bool HorizonOnlineEnabled { get => _horizonOnlineEnabled; set => Set(ref _horizonOnlineEnabled, value); }

    public string HorizonOnlineSmoothing
    {
        get => _horizonOnlineSmoothing;
        set
        {
            var normalized = value?.Trim() switch
            {
                "Disabled" => "Disabled",
                "Soft" => "Soft",
                "Aggressive" => "Aggressive",
                _ => "Medium"
            };
            Set(ref _horizonOnlineSmoothing, normalized);
        }
    }

public string ClientSessionId
    {
        get => _clientSessionId;
        set => Set(ref _clientSessionId, value?.Trim() ?? string.Empty);
    }

public int RenderScalePercent
    {
        get => _renderScalePercent;
        set => Set(ref _renderScalePercent, Math.Clamp(value, 50, 100));
    }

    public string LaunchParametersMode
    {
        get => _launchParametersMode;
        set => Set(
            ref _launchParametersMode,
            string.Equals(value, ManualLaunchParametersMode, StringComparison.OrdinalIgnoreCase)
                ? ManualLaunchParametersMode
                : AutoLaunchParametersMode);
    }

    public string ManualLaunchArguments
    {
        get => _manualLaunchArguments;
        set => Set(ref _manualLaunchArguments, value ?? string.Empty);
    }

    public string AccentColor
    {
        get => _accentColor;
        set
        {
            var normalized = NormalizeAccent(value);
            if (string.Equals(_accentColor, normalized, StringComparison.OrdinalIgnoreCase))
                return;

            _accentColor = normalized;
            OnPropertyChanged();

            var hue = HexToHue(normalized);
            if (Math.Abs(_accentHue - hue) > 0.01d)
            {
                _accentHue = hue;
                OnPropertyChanged(nameof(AccentHue));
            }
        }
    }

    public double AccentHue
    {
        get => _accentHue;
        set
        {
            var normalized = double.IsFinite(value) ? Math.Clamp(value, 0d, 360d) : 38.4d;
            if (Math.Abs(_accentHue - normalized) < 0.01d)
                return;

            _accentHue = normalized;
            OnPropertyChanged();

            var hex = HueToHex(normalized);
            if (!string.Equals(_accentColor, hex, StringComparison.OrdinalIgnoreCase))
            {
                _accentColor = hex;
                OnPropertyChanged(nameof(AccentColor));
            }

            if (!string.Equals(_accentGradientColor1, hex, StringComparison.OrdinalIgnoreCase))
            {
                _accentGradientColor1 = hex;
                OnPropertyChanged(nameof(AccentGradientColor1));
            }
        }
    }

    public string AccentGradientColor1
    {
        get => _accentGradientColor1;
        set
        {
            var normalized = NormalizeAccent(value);
            if (string.Equals(_accentGradientColor1, normalized, StringComparison.OrdinalIgnoreCase))
                return;

            _accentGradientColor1 = normalized;
            OnPropertyChanged();
        }
    }

    public string AccentGradientColor2
    {
        get => _accentGradientColor2;
        set
        {
            var normalized = NormalizeAccent(value);
            if (string.Equals(_accentGradientColor2, normalized, StringComparison.OrdinalIgnoreCase))
                return;

            _accentGradientColor2 = normalized;
            OnPropertyChanged();
        }
    }

    public bool TileDashboardMode { get => _tileDashboardMode; set => Set(ref _tileDashboardMode, value); }
    public string BuildProfile
    {
        get => _buildProfile;
        set => Set(ref _buildProfile, value is "Онлайн з другом" or "Максимальний тюнінг" ? value : "За замовчуванням");
    }
    public bool LiveAnimatedBackground { get => _liveAnimatedBackground; set => Set(ref _liveAnimatedBackground, value); }
    public string CustomBackgroundPath
    {
        get => _customBackgroundPath;
        set => Set(ref _customBackgroundPath, string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim());
    }
    public double BackgroundMediaOpacity
    {
        get => _backgroundMediaOpacity;
        set => Set(ref _backgroundMediaOpacity, double.IsFinite(value) ? Math.Clamp(value, 10d, 80d) : 30d);
    }
    public double CardBackdropOpacity
    {
        get => _cardBackdropOpacity;
        set => Set(ref _cardBackdropOpacity, double.IsFinite(value) ? Math.Clamp(value, 40d, 95d) : 82d);
    }
    public bool MinimizeToTrayOnClose { get => _minimizeToTrayOnClose; set => Set(ref _minimizeToTrayOnClose, value); }
    public bool LegacySupportEnabled { get => _legacySupportEnabled; set => Set(ref _legacySupportEnabled, value); }
    public bool LegacyAntiFallThroughMapEnabled { get => _legacyAntiFallThroughMapEnabled; set => Set(ref _legacyAntiFallThroughMapEnabled, value); }
    public bool LegacyAntiPartExplosionEnabled { get => _legacyAntiPartExplosionEnabled; set => Set(ref _legacyAntiPartExplosionEnabled, value); }
    public bool LegacyFuelWeightCalculationEnabled { get => _legacyFuelWeightCalculationEnabled; set => Set(ref _legacyFuelWeightCalculationEnabled, value); }
    public bool LegacyCustomRadioErrorGuardEnabled { get => _legacyCustomRadioErrorGuardEnabled; set => Set(ref _legacyCustomRadioErrorGuardEnabled, value); }
    public bool LegacySteeringInputRecoveryEnabled { get => _legacySteeringInputRecoveryEnabled; set => Set(ref _legacySteeringInputRecoveryEnabled, value); }
    public bool LegacyAntiCarStickEnabled { get => _legacyAntiCarStickEnabled; set => Set(ref _legacyAntiCarStickEnabled, value); }
    public bool LegacyAntiTrailerWhipEnabled { get => _legacyAntiTrailerWhipEnabled; set => Set(ref _legacyAntiTrailerWhipEnabled, value); }
    public List<string> DashboardTileOrder
    {
        get => _dashboardTileOrder;
        set
        {
            var normalized = (value ?? new List<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (ReferenceEquals(_dashboardTileOrder, normalized)) return;
            _dashboardTileOrder = normalized;
            OnPropertyChanged();
        }
    }

    public Dictionary<string, int> DashboardTileWidths
    {
        get => _dashboardTileWidths;
        set
        {
            var normalized = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (value is not null)
            {
                foreach (var item in value)
                {
                    if (!string.IsNullOrWhiteSpace(item.Key))
                        normalized[item.Key.Trim()] = Math.Clamp(item.Value, 1, 3);
                }
            }
            if (ReferenceEquals(_dashboardTileWidths, normalized)) return;
            _dashboardTileWidths = normalized;
            OnPropertyChanged();
        }
    }

    public List<CustomDashboardTileConfig> CustomDashboardTiles
    {
        get => _customDashboardTiles;
        set
        {
            var normalized = (value ?? new List<CustomDashboardTileConfig>())
                .Where(tile => tile is not null)
                .ToList();
            if (ReferenceEquals(_customDashboardTiles, normalized)) return;
            _customDashboardTiles = normalized;
            OnPropertyChanged();
        }
    }

    public Dictionary<string, InstalledModMeta> InstalledModsMeta
    {
        get => _installedModsMeta;
        set
        {
            var normalized = new Dictionary<string, InstalledModMeta>(StringComparer.OrdinalIgnoreCase);
            if (value is not null)
            {
                foreach (var item in value)
                {
                    if (!string.IsNullOrWhiteSpace(item.Key))
                        normalized[item.Key] = item.Value ?? new InstalledModMeta();
                }
            }
            if (ReferenceEquals(_installedModsMeta, normalized)) return;
            _installedModsMeta = normalized;
            OnPropertyChanged();
        }
    }

    public string TargetGameVersion
    {
        get => _targetGameVersion;
        set => Set(ref _targetGameVersion, value ?? CurrentTestBuild);
    }

    public bool ModLoaderDetected
    {
        get => _modLoaderDetected;
        set => Set(ref _modLoaderDetected, value);
    }

    public string ModLoaderStatus
    {
        get => _modLoaderStatus;
        set => Set(ref _modLoaderStatus, value ?? "Not checked");
    }

    public string DetectedLoaderFile
    {
        get => _detectedLoaderFile;
        set => Set(ref _detectedLoaderFile, value ?? string.Empty);
    }

    public long CacheSizeBytes
    {
        get => _cacheSizeBytes;
        set
        {
            if (Set(ref _cacheSizeBytes, value))
                OnPropertyChanged(nameof(CacheSizeText));
        }
    }

    public string CacheSizeText =>
        CacheSizeBytes <= 0 ? "0 MB" : $"{CacheSizeBytes / 1024d / 1024d:0.0} MB";

    public static string AppDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HorizonLoader");

    public static string ConfigPath => Path.Combine(AppDirectory, "config.json");
    public static string CacheDirectory => Path.Combine(AppDirectory, "cache");

    public static string DocumentsModsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TheLongDrive", "Mods");

    public int GetModRepairAttempts(string? modId)
    {
        var key = modId?.Trim() ?? string.Empty;
        return string.IsNullOrWhiteSpace(key) || !_modRepairAttempts.TryGetValue(key, out var attempts)
            ? 0
            : Math.Clamp(attempts, 0, 2);
    }

    public int RecordModRepairAttempt(string? modId)
    {
        var key = modId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
            return 0;
        var next = Math.Min(2, GetModRepairAttempts(key) + 1);
        _modRepairAttempts[key] = next;
        OnPropertyChanged(nameof(ModRepairAttempts));
        return next;
    }

    public void ResetModRepairAttempts()
    {
        if (_modRepairAttempts.Count == 0)
            return;
        _modRepairAttempts.Clear();
        OnPropertyChanged(nameof(ModRepairAttempts));
    }

    public void ResetModRepairAttempt(string? modId)
    {
        var key = modId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
            return;
        if (_modRepairAttempts.Remove(key))
            OnPropertyChanged(nameof(ModRepairAttempts));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private static string NormalizeAccent(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "#F59E0B";

        var text = value.Trim();
        if (!text.StartsWith("#", StringComparison.Ordinal))
            text = "#" + text;

        if (text.Length == 7 &&
            int.TryParse(text[1..], System.Globalization.NumberStyles.HexNumber, null, out _))
        {
            return text.ToUpperInvariant();
        }

        return "#F59E0B";
    }

    private static double HexToHue(string hex)
    {
        if (!int.TryParse(hex.TrimStart('#'), System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            return 38.4d;

        var r = ((rgb >> 16) & 0xFF) / 255d;
        var g = ((rgb >> 8) & 0xFF) / 255d;
        var b = (rgb & 0xFF) / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        if (delta < 0.00001d)
            return 0d;

        var hue = max switch
        {
            var m when Math.Abs(m - r) < 0.00001d => 60d * (((g - b) / delta) % 6d),
            var m when Math.Abs(m - g) < 0.00001d => 60d * (((b - r) / delta) + 2d),
            _ => 60d * (((r - g) / delta) + 4d)
        };

        return hue < 0d ? hue + 360d : hue;
    }

    private static string HueToHex(double hue)
    {
        var h = Math.Clamp(hue, 0d, 360d) / 60d;
        var s = 0.86d;
        var v = 0.96d;
        var c = v * s;
        var x = c * (1d - Math.Abs(h % 2d - 1d));
        var m = v - c;

        (double r, double g, double b) = h switch
        {
            < 1d => (c, x, 0d),
            < 2d => (x, c, 0d),
            < 3d => (0d, c, x),
            < 4d => (0d, x, c),
            < 5d => (x, 0d, c),
            _ => (c, 0d, x)
        };

        var ri = (int)Math.Round((r + m) * 255d);
        var gi = (int)Math.Round((g + m) * 255d);
        var bi = (int)Math.Round((b + m) * 255d);
        return $"#{ri:X2}{gi:X2}{bi:X2}";
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}