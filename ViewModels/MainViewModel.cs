using System.Windows;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HorizonLoader.Models;
using HorizonLoader.Localization;
using HorizonLoader.Services;

namespace HorizonLoader.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly ModService _modService = new();
    private readonly IntegrityCheckService _integrityCheckService;
    private readonly ModAutoRepairService _modAutoRepairService;
    private readonly ImageCacheService _imageCache;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task<AppConfig> _configLoadTask;
    private readonly DispatcherTimer _catalogSearchDebounceTimer =
        new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly SemaphoreSlim _downloadOperationGate = new(1, 1);
    private readonly SemaphoreSlim _catalogRefreshGate = new(1, 1);
    private bool _configLoaded;
    private int _gameBranchDetectionGeneration;
    private CancellationTokenSource? _gameBranchDetectionCts;
    private string _lastDetectedGamePath = string.Empty;
    private ModItem? _trackedDownloadMod;
    private AppConfig? _observedConfig;
    private DateTime _lastSettingsChangeUtc = DateTime.MinValue;
    private readonly HashSet<string> _verifiedPluginKeys = new(StringComparer.OrdinalIgnoreCase);
    private double _lastDashboardUpdatePaint = -1d;

    public ObservableCollection<ModItem> Mods { get; } = [];
    public ObservableCollection<ModItem> PopularMods { get; } = [];
    public ObservableCollection<ModItem> InstalledMods { get; } = [];
    public ObservableCollection<ObservableCollection<ModItem>> CatalogRows { get; } = [];
    public ObservableCollection<DashboardTile> DashboardTiles { get; } = [];
    public ObservableCollection<IntegrityCheckService.IntegrityCheckItem> IntegrityResults { get; } = [];
    private bool _isIntegrityCheckRunning;
    private string _integritySummaryText = "Перевірку ще не запускали.";
    private bool _isAutoRepairRunning;
    private string _autoRepairSummaryText = "Авто-лікар ще не запускався.";

    public bool IsIntegrityCheckRunning
    {
        get => _isIntegrityCheckRunning;
        private set => SetProperty(ref _isIntegrityCheckRunning, value);
    }

    public bool IsAutoRepairRunning
    {
        get => _isAutoRepairRunning;
        private set => SetProperty(ref _isAutoRepairRunning, value);
    }

    public string AutoRepairSummaryText
    {
        get => _autoRepairSummaryText;
        private set => SetProperty(ref _autoRepairSummaryText, value);
    }

    public string CreatorVerificationText =>
        Config.IsCreatorVerified
            ? "★ " + (string.IsNullOrWhiteSpace(Config.CreatorDisplayName) ? "Creator" : Config.CreatorDisplayName) +
              " • " + (string.IsNullOrWhiteSpace(Config.CreatorBadgeTitle) ? "Creator" : Config.CreatorBadgeTitle)
            : "Ключ креатора не підтверджено";

    public string IntegritySummaryText
    {
        get => _integritySummaryText;
        private set => SetProperty(ref _integritySummaryText, value);
    }

    public ICollectionView ModsView { get; }
    public ICollectionView InstalledModsView { get; }

    public string[] Categories { get; } =
        ["All", "Vehicles", "Gameplay", "Optimization", "Graphics", "Weapons", "Core Loader"];

    public const string InstalledGameVersionFilter = "Installed version";
    public string[] GameVersions { get; } =
        ["All versions", InstalledGameVersionFilter, GameEngineInfo.Godot2026Build, AppConfig.CurrentTestBuild, AppConfig.LegacyBuild, AppConfig.LegacyMultiplayerBuild];

    private string _searchText = string.Empty;
    private int _catalogGridColumns = 4;
    private string _installedSearchText = string.Empty;
    private string _installedFilter = "All";
    private string _catalogViewMode = "Сітка";
    private string _catalogSort = "За назвою А–Я";
    public string InstalledSearchText
    {
        get => _installedSearchText;
        set { var normalized = value ?? string.Empty; if (string.Equals(_installedSearchText, normalized, StringComparison.Ordinal)) return; _installedSearchText = normalized; OnPropertyChanged(nameof(InstalledSearchText)); InstalledModsView.Refresh(); }
    }
    public string InstalledFilter
    {
        get => _installedFilter;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? "All" : value;
            if (string.Equals(_installedFilter, normalized, StringComparison.Ordinal))
                return;
            _installedFilter = normalized;
            OnPropertyChanged(nameof(InstalledFilter));
            InstalledModsView.Refresh();
        }
    }

    public string[] InstalledFilters { get; } = ["All", "Enabled", "Disabled", "Legacy2023", "Test2024", "Godot2026"];

    public string AllFilterText => Loc.T("CatalogFilterAll", Language);
    public string GameplayFilterText => Loc.T("CatalogFilterGameplay", Language);
    public string VehiclesFilterText => Loc.T("CatalogFilterVehicles", Language);
    public string GraphicsFilterText => Loc.T("CatalogFilterGraphics", Language);
    public string OptimizationFilterText => Loc.T("CatalogFilterOptimization", Language);
    public string WeaponsFilterText => Loc.T("CatalogFilterWeapons", Language);
    public string CoreLoaderFilterText => Loc.T("CatalogFilterCoreLoader", Language);
    public string AllVersionsFilterText => Loc.T("CatalogAllVersions", Language);
    public string InstalledVersionFilterText => Loc.T("CatalogInstalledVersion", Language);
    public string CurrentTestVersionFilterText => AppConfig.CurrentTestBuild;
    public string LegacyVersionFilterText => Loc.T("CatalogLegacyVersion", Language);
    public string CatalogStatusFilterTitle => Loc.T("CatalogStatusTitle", Language);
    public string CatalogStatusAllText => Loc.T("CatalogFilterAll", Language);
    public string CatalogStatusInstalledText => Loc.T("CatalogStatusInstalled", Language);
    public string CatalogStatusNotInstalledText => Loc.T("CatalogStatusNotInstalled", Language);
    public string CatalogSortFilterTitle => Loc.T("CatalogSortTitle", Language);
    public string CatalogViewFilterTitle => Loc.T("CatalogViewTitle", Language);
    public string EnabledFilterText => Loc.T("LibraryEnabled", Language);
    public string DisabledFilterText => Loc.T("LibraryDisabled", Language);
    public string LegacyInstalledFilterText => Loc.T("LibraryLegacyVersion", Language);
    public string CurrentInstalledFilterText => Loc.T("LibraryTestVersion", Language);

    // Keep stable internal values for configuration and filtering; localize only the visible labels.
    public string CatalogViewMode
    {
        get => _catalogViewMode == "Компактний список"
            ? Loc.T("CatalogViewCompactList", Language)
            : Loc.T("CatalogViewGrid", Language);
        set
        {
            var compact = string.Equals(value, "Компактний список", StringComparison.Ordinal) ||
                string.Equals(value, "CompactList", StringComparison.Ordinal) ||
                string.Equals(value, Loc.T("CatalogViewCompactList", Language), StringComparison.Ordinal);
            _catalogViewMode = compact ? "Компактний список" : "Сітка";
            OnPropertyChanged(nameof(CatalogViewMode));
            OnPropertyChanged(nameof(CatalogViewModeKey));
        }
    }
    public string CatalogViewModeKey => _catalogViewMode == "Компактний список" ? "CompactList" : "Grid";
    public int CatalogGridColumns => _catalogGridColumns;

    public void SetCatalogGridColumns(int columns)
    {
        var normalized = Math.Clamp(columns, 2, 4);
        if (_catalogGridColumns == normalized)
            return;

        _catalogGridColumns = normalized;
        OnPropertyChanged(nameof(CatalogGridColumns));
        RebuildCatalogRows();
    }

    public string[] CatalogViewModes =>
        [Loc.T("CatalogViewGrid", Language), Loc.T("CatalogViewCompactList", Language)];

    public string CatalogSort
    {
        get => _catalogSort == "Спочатку встановлені"
            ? Loc.T("CatalogSortInstalledFirst", Language)
            : Loc.T("CatalogSortNameAz", Language);
        set
        {
            var installedFirst = string.Equals(value, "Спочатку встановлені", StringComparison.Ordinal) ||
                string.Equals(value, "InstalledFirst", StringComparison.Ordinal) ||
                string.Equals(value, Loc.T("CatalogSortInstalledFirst", Language), StringComparison.Ordinal);
            _catalogSort = installedFirst ? "Спочатку встановлені" : "За назвою А–Я";
            OnPropertyChanged(nameof(CatalogSort));
            RebuildCatalogRows();
        }
    }
    public string[] CatalogSortOptions =>
        [Loc.T("CatalogSortNameAz", Language), Loc.T("CatalogSortInstalledFirst", Language)];
    public string[] BuildProfiles { get; } = ["За замовчуванням", "Онлайн з другом", "Максимальний тюнінг"];
    public string SelectedBuildProfile { get => Config.BuildProfile; set { Config.BuildProfile = value; OnPropertyChanged(nameof(SelectedBuildProfile)); } }

    public string SearchText
    {
        get => _searchText;
        set
        {
            var normalized = value ?? string.Empty;
            if (string.Equals(_searchText, normalized, StringComparison.Ordinal))
                return;

            _searchText = normalized;
            OnPropertyChanged(nameof(SearchText));
            _catalogSearchDebounceTimer.Stop();
            _catalogSearchDebounceTimer.Start();
        }
    }
    [ObservableProperty] private string selectedSection = "Home";
    [ObservableProperty] private AppConfig config = new();
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private bool isCatalogRefreshing;
    [ObservableProperty] private string statusText = "Готовий";
    [ObservableProperty] private string selectedCategory = "All";
    [ObservableProperty] private string selectedGameVersion = "All versions";
    [ObservableProperty] private string catalogStatusFilter = "All";
    [ObservableProperty] private string installedGameBranch = string.Empty;
    [ObservableProperty] private int installedCount;
    [ObservableProperty] private string toastText = string.Empty;
    [ObservableProperty] private bool isToastVisible;
    [ObservableProperty] private bool hasInstalledMods;
    [ObservableProperty] private string compatibilityWarningText = string.Empty;
    [ObservableProperty] private bool isCompatibilityWarningVisible;
    [ObservableProperty] private string customModUrl = string.Empty;
    [ObservableProperty] private string language = "uk";
    [ObservableProperty] private ModItem? toastUpdateMod;
    [ObservableProperty] private bool isUpdateToastVisible;
    [ObservableProperty] private bool isCheckingLauncherUpdate;
    [ObservableProperty] private bool isDownloadingLauncherUpdate;
    [ObservableProperty] private bool isDownloadBarVisible;
    [ObservableProperty] private string activeDownloadName = string.Empty;
    [ObservableProperty] private string activeDownloadStatus = string.Empty;
    [ObservableProperty] private double activeDownloadProgress;
    [ObservableProperty] private bool isDownloadProgressIndeterminate;
    [ObservableProperty] private string activeDownloadProgressText = string.Empty;
    [ObservableProperty] private bool hasLauncherUpdate;
    [ObservableProperty] private bool hasStagedLauncherUpdate;
    [ObservableProperty] private string launcherUpdateStatus = string.Empty;
    [ObservableProperty] private double launcherUpdateProgress;
    [ObservableProperty] private string launcherUpdateProgressText = string.Empty;
    [ObservableProperty] private bool isLauncherUpdateProgressVisible;
    private ModService.LauncherUpdateInfo? _availableLauncherUpdate;
    private OnlinePresenceService? _onlinePresence;
    private bool _disposed;
    [ObservableProperty] private int steamPlayers;
    [ObservableProperty] private string modPackCode = string.Empty;
    [ObservableProperty] private string modPackStatus = string.Empty;

    public string CurrentLauncherVersion { get; } = GetCurrentLauncherVersion();
    public string AppVersion => CurrentLauncherVersion;
    public string AppVersionBadgeText => CurrentLauncherVersion;
    public bool IsLauncherUpdateActionEnabled => !IsCheckingLauncherUpdate && !IsDownloadingLauncherUpdate;
    public bool IsLiveAnimatedBackground => Config.LiveAnimatedBackground;
    public bool IsManualLaunchParameters =>
        string.Equals(Config.LaunchParametersMode, AppConfig.ManualLaunchParametersMode, StringComparison.OrdinalIgnoreCase);

    public string AutoLaunchProfileText
    {
        get
        {
            var profile = _modService.GetAutoPerformanceProfile();
            var memory = FormatMemory(profile.TotalAvailableMemoryBytes);
            var profileName = profile.Key switch
            {
                "HighPerformance" => Language == "en" ? "High Performance" : "High Performance",
                "StablePerformance" => Language == "en" ? "Stable Performance" : "Стабільна продуктивність",
                _ => Language == "en" ? "Balanced" : "Збалансований"
            };

            return Language == "en"
                ? $"Detected: {profile.ProcessorCount} CPU threads, {memory} RAM — {profileName}"
                : $"Виявлено: {profile.ProcessorCount} потоків CPU, {memory} RAM — профіль {profileName}";
        }
    }

    private static string FormatMemory(long bytes)
    {
        if (bytes <= 0)
            return "RAM unknown";

        var gb = bytes / 1024d / 1024d / 1024d;
        return gb >= 10 ? $"{gb:0} ГБ" : $"{gb:0.0} ГБ";
    }
    public string InstalledGameBranchText
    {
        get
        {
            var ukrainian = string.Equals(Language, "uk", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(InstalledGameBranch))
                return ukrainian
                    ? "Автовизначено: версію не визначено"
                    : "Auto-detected: version not detected";

            if (InstalledGameBranch.Contains("2023", StringComparison.OrdinalIgnoreCase))
            {
                var version = InstalledGameBranch.Trim();
                var suffixIndex = version.IndexOf('_');
                if (suffixIndex >= 0)
                    version = version[..suffixIndex];

                if (string.Equals(version, AppConfig.LegacyBuild, StringComparison.OrdinalIgnoreCase))
                    version = "v2023.05.02d";
                else if (version.StartsWith("2023", StringComparison.OrdinalIgnoreCase) && version.Contains('.'))
                    version = "v" + version;

                if (!version.Contains('.'))
                    return ukrainian
                        ? "Автовизначено: 2023 Legacy"
                        : "Auto-detected: 2023 Legacy";

                return ukrainian
                    ? $"Автовизначено: {version} (2023 Legacy)"
                    : $"Auto-detected: {version} (2023 Legacy)";
            }

            return ukrainian
                ? "Автовизначено: 2024+"
                : "Auto-detected: 2024+";
        }
    }
    private int ActiveOnlineModCount =>
        InstalledMods.Count(mod => mod.IsInstalled && mod.IsEnabled);

    private bool HasLivePresence =>
        _onlinePresence is not null &&
        _onlinePresence.IsConfigured &&
        _onlinePresence.LastHeartbeatSucceeded;

    private bool IsHorizonCoreInstalled =>
        !string.IsNullOrWhiteSpace(Config.GamePath) &&
        File.Exists(Path.Combine(Config.GamePath, "HorizonCore", "HorizonCore.Runtime.dll"));

    private int LauncherPresenceCount => HasLivePresence
        ? Math.Max(1, _onlinePresence!.OnlineCount - _onlinePresence.InGameCount)
        : 1;

    public string HorizonOnlinePresenceText
    {
        get
        {
            if (HasLivePresence)
            {
                return Language == "en"
                    ? $"• Horizon online: {LauncherPresenceCount:N0} in launcher • {_onlinePresence!.InGameCount:N0} in game"
                    : $"• Онлайн у Horizon: {LauncherPresenceCount:N0} у лаунчері • {_onlinePresence!.InGameCount:N0} у грі";
            }

            return IsHorizonCoreInstalled
                ? (Language == "en"
                    ? $"• HorizonCore Ready • {ActiveOnlineModCount:N0} active mods"
                    : $"• HorizonCore Ready • {ActiveOnlineModCount:N0} модів активні")
                : (Language == "en"
                    ? $"• HorizonCore not installed • {ActiveOnlineModCount:N0} enabled mods"
                    : $"• HorizonCore не встановлено • {ActiveOnlineModCount:N0} модів увімкнено");
        }
    }

    public string GameModeStatusText
    {
        get
        {
            var mode = AppConfig.IsLegacyGameVersion(Config.TargetGameVersion)
                ? "2023 Legacy"
                : (string.IsNullOrWhiteSpace(Config.TargetGameVersion)
                    ? (Language == "en" ? "not selected" : "не вибрано")
                    : Config.TargetGameVersion);
            var onlineMode = Config.HorizonOnlineEnabled
                ? (Language == "en" ? "Active" : "Активний")
                : (Language == "en" ? "Disabled" : "Вимкнений");

            if (HasLivePresence)
            {
                return Language == "en"
                    ? $"Mode: {mode} • HorizonOnline: {onlineMode} • {LauncherPresenceCount:N0} in launcher • {_onlinePresence!.InGameCount:N0} in game"
                    : $"Режим: {mode} • HorizonOnline: {onlineMode} • {LauncherPresenceCount:N0} у лаунчері • {_onlinePresence!.InGameCount:N0} у грі";
            }

            var engineStatus = IsHorizonCoreInstalled
                ? (Language == "en" ? "HorizonCore Ready" : "HorizonCore Ready")
                : (Language == "en" ? "HorizonCore not installed" : "HorizonCore не встановлено");
            return Language == "en"
                ? $"Mode: {mode} • HorizonOnline: {onlineMode} • {engineStatus} • {ActiveOnlineModCount:N0} active mods"
                : $"Режим: {mode} • HorizonOnline: {onlineMode} • {engineStatus} • {ActiveOnlineModCount:N0} модів активні";
        }
    }

    public string HorizonOnlineEnabledText => Language == "en" ? "Enable HorizonOnline networking module" : "Увімкнути мережевий модуль HorizonOnline";
    public string HorizonOnlineCompactText
    {
        get
        {
            var launcherCount = LauncherPresenceCount;
            var gameCount = HasLivePresence ? Math.Max(0, _onlinePresence!.InGameCount) : 0;
            return Language == "en"
                ? $"Launcher: {launcherCount:N0} • Game: {gameCount:N0}"
                : $"Лаунчер: {launcherCount:N0} • Гра: {gameCount:N0}";
        }
    }

    public string HorizonOnlineDescriptionText => Language == "en"
        ? "Smooths remote players and vehicles only when a multiplayer session is detected. The module remains idle in single-player."
        : "Згладжує віддалених гравців і транспорт лише під час виявленої мультиплеєрної сесії. В одиночній грі модуль не втручається.";
    public string SteamPlayersText => SteamPlayers > 0
        ? (Language == "en" ? $"The Long Drive online: {SteamPlayers:N0} players" : $"Зараз у The Long Drive: {SteamPlayers:N0} гравців")
        : (Language == "en" ? "The Long Drive online: unavailable" : "Онлайн The Long Drive: дані недоступні");

    private static string GetCurrentLauncherVersion()
    {
        return "v" + AppConfig.LauncherVersion;
    }
    public string UpdateToastText => ToastUpdateMod is null ? string.Empty : $"Оновлення моду: {ToastUpdateMod.Name}";

    public event Action<ModItem>? ModDetailsRequested;

    private bool _isCatalogFiltersExpanded = true;
    public bool IsCatalogActive => SelectedSection == "Catalog";
    public bool IsCatalogFiltersVisible => IsCatalogActive && _isCatalogFiltersExpanded;
    public string NavHomeText => Loc.T("NavHome", Language);
    public string NavCatalogText => Loc.T("NavCatalog", Language);
    public string NavInstalledText => Loc.T("NavInstalled", Language);
    public string NavLogsText => Loc.T("NavLogs", Language);
    public string NavSettingsText => Loc.T("NavSettings", Language);
    public string OpenModsText => Loc.T("OpenMods", Language);
    public string HomeTitleText => Loc.T("HomeTitle", Language);
    public string HomeSubtitleText => Loc.T("HomeSubtitle", Language);
    public string LaunchGameText => Loc.T("LaunchGame", Language);
    public string LoaderStatusTitle => Loc.T("LoaderStatusTitle", Language);
    public string InstalledModsLabel => Loc.T("InstalledModsLabel", Language);
    public string ActiveLibraryText => Loc.T("ActiveLibrary", Language);
    public string CatalogLabel => Loc.T("CatalogLabel", Language);
    public string CuratedEntriesText => Loc.T("CuratedEntries", Language);
    public string DetailsButtonText => Loc.T("DetailsButton", Language);
    public string TargetBuildLabel => Loc.T("TargetBuildLabel", Language);
    public string TargetBuildDesc => Loc.T("TargetBuildDesc", Language);
    public string FeaturedModsText => Loc.T("FeaturedMods", Language);
    public string CatalogTitleText => Loc.T("CatalogTitle", Language);
    public string CatalogSubtitleText => Loc.T("CatalogSubtitle", Language);
    public string AddByUrlText => Loc.T("AddByUrl", Language);
    public string UrlHintText => Loc.T("UrlHint", Language);
    public string CompatibilityWarningTitle => Loc.T("CompatibilityWarningTitle", Language);
    public string InstalledPageLabel => Loc.T("InstalledPageLabel", Language);
    public string GameLogsTitleText => Loc.T("GameLogsTitle", Language);
    public string LogViewerTitleText => Loc.T("LogViewer", Language);
    public string DeleteModText => Loc.T("DeleteMod", Language);
    public string EnableAllText => Loc.T("EnableAll", Language);
    public string DisableAllText => Loc.T("DisableAll", Language);
    public string CopyLogText => Loc.T("CopyLog", Language);
    public string ClearLogViewText => Loc.T("ClearLogView", Language);
    public string OpenLogsFolderText => Loc.T("OpenLogsFolder", Language);
    public string WorkingText => Loc.T("Working", Language);
    public string InstalledBadgeText => Loc.T("InstalledBadge", Language);
    public string BuildProfileTitleText => Loc.T("BuildProfile", Language);
    public string ShareModPackText => Loc.T("ShareModPack", Language);

    public string InstalledTitleText => Loc.T("InstalledTitle", Language);
    public string InstalledSubtitleText => Loc.T("InstalledSubtitle", Language);
    public string NoModsText => Loc.T("NoMods", Language);
    public string SettingsTitleText => Loc.T("SettingsTitle", Language);
    public string SettingsSubtitleText => Loc.T("SettingsSubtitle", Language);
    public string PathsTitleText => Loc.T("PathsTitle", Language);
    public string PathsDescText => Loc.T("PathsDesc", Language);
    public string GameDirectoryText => Loc.T("GameDirectory", Language);
    public string ModsDirectoryText => Loc.T("ModsDirectory", Language);
    public string BrowseText => Loc.T("Browse", Language);
    public string AutoDetectText => Loc.T("AutoDetect", Language);
    public string PerformanceTitleText => Loc.T("PerformanceTitle", Language);
    public string PerformanceDescText => Loc.T("PerformanceDesc", Language);
    public string UseOnlineCatalogText => Loc.T("UseOnlineCatalog", Language);
    public string UpdatesText => Loc.T("Updates", Language);
    public string CompanionText => Loc.T("Companion", Language);
    public string CompanionDescText => Loc.T("CompanionDesc", Language);
    public string AutoTranslateDescriptionsText => Loc.T("AutoTranslateDescriptions", Language);
    public string CatalogUrlText => Loc.T("CatalogUrl", Language);
    public string RefreshCatalogText => Loc.T("RefreshCatalog", Language);
    public bool IsCatalogRefreshEnabled => !IsCatalogRefreshing;
    public string ImageCacheText => Loc.T("ImageCache", Language);
    public string ClearCacheText => Loc.T("ClearCache", Language);
    public string BackupText => Loc.T("Backup", Language);
    public string AboutTitleText => Loc.T("AboutTitle", Language);
    public string AboutDescText => Loc.T("AboutDesc", Language);
    public string GitHubText => Loc.T("GitHub", Language);
    public string CurrentLauncherVersionText => string.Format(
        Loc.T("CurrentLauncherVersion", Language),
        CurrentLauncherVersion);
    public string CheckLauncherUpdateText => Loc.T("CheckLauncherUpdate", Language);
    public string UpdateLauncherNowText => Loc.T("UpdateLauncherNow", Language);
    public string OpenLauncherUpdateFolderText => Loc.T("OpenLauncherUpdateFolder", Language);
    public string TargetCompatibilityText => Loc.T("TargetCompatibility", Language);
    public string SaveSettingsText => Loc.T("SaveSettings", Language);
    public string FiltersText => Loc.T("Filters", Language);
    public string CategoriesText => Loc.T("Categories", Language);
    public string GameBuildText => Loc.T("GameBuild", Language);
    public string LoaderText => Loc.T("Loader", Language);
    public string CurrentTargetText => Loc.T("CurrentTarget", Language);
    public string LegacyWarningText => Loc.T("LegacyWarning", Language);
    public string LanguageText => Loc.T("Language", Language);
    public string HorizonCoreInstallText => Loc.T("HorizonCoreInstall", Language);
    public string HorizonCoreInstallDescription => Loc.T("HorizonCoreInstallDescription", Language);
    public string IntegrityCheckTitleText => Loc.T("IntegrityCheckTitle", Language);
    public string IntegrityCheckDescriptionText => Loc.T("IntegrityCheckDescription", Language);
    public string VerifyIntegrityText => Loc.T("VerifyIntegrity", Language);

    public MainViewModel()
    {
        _integrityCheckService = new IntegrityCheckService(_modService);
        _modAutoRepairService = new ModAutoRepairService(_modService);
        _imageCache = new ImageCacheService(
            ModService.SharedHttpClient, AppConfig.CacheDirectory);

        ModsView = CollectionViewSource.GetDefaultView(Mods);
        ModsView.Filter = FilterMod;

        InstalledModsView = CollectionViewSource.GetDefaultView(InstalledMods);
        InstalledModsView.Filter = FilterInstalledMod;

        _catalogSearchDebounceTimer.Tick += CatalogSearchDebounceTimer_Tick;
        // Configuration I/O (including legacy-path detection and migration) runs
        // on a worker before initialization consumes it, never in the UI constructor.
        _configLoadTask = _modService.LoadConfigAsync(_shutdown.Token);
        ApplyAccentBrush();
    }

    partial void OnConfigChanged(AppConfig value)
    {
        if (_observedConfig is not null)
            _observedConfig.PropertyChanged -= Config_PropertyChanged;

        _observedConfig = value;
        _observedConfig.PropertyChanged += Config_PropertyChanged;
        CatalogViewMode = Config.CatalogLayoutMode == "List" ? "Компактний список" : "Сітка";
        ApplyAccentBrush();
        OnPropertyChanged(nameof(IsLiveAnimatedBackground));
    }

    private void Config_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppConfig.AccentColor)
            or nameof(AppConfig.AccentHue)
            or nameof(AppConfig.AccentGradientColor1)
            or nameof(AppConfig.AccentGradientColor2)
            or nameof(AppConfig.AccentMode))
        {
            ApplyAccentBrush();
        }

        if (e.PropertyName == nameof(AppConfig.CatalogLayoutMode))
            CatalogViewMode = Config.CatalogLayoutMode == "List" ? "Компактний список" : "Сітка";

        if (e.PropertyName is nameof(AppConfig.IsCreatorVerified) or
            nameof(AppConfig.CreatorDisplayName) or
            nameof(AppConfig.CreatorBadgeTitle))
            OnPropertyChanged(nameof(CreatorVerificationText));

        if (e.PropertyName == nameof(AppConfig.ModRepairAttempts))
            RefreshModRepairStatuses();

        if (e.PropertyName == nameof(AppConfig.TileDashboardMode))
            OnPropertyChanged(nameof(IsClassicDashboard));

        if (e.PropertyName == nameof(AppConfig.LiveAnimatedBackground))
            OnPropertyChanged(nameof(IsLiveAnimatedBackground));

if (e.PropertyName == nameof(AppConfig.HorizonOnlineEnabled) ||
            e.PropertyName == nameof(AppConfig.HorizonOnlineSmoothing) ||
            e.PropertyName == nameof(AppConfig.TargetGameVersion) ||
            e.PropertyName == nameof(AppConfig.ModLoaderDetected))
        {
            OnPropertyChanged(nameof(HorizonOnlinePresenceText));
            OnPropertyChanged(nameof(GameModeStatusText));
        }

        if (e.PropertyName is nameof(AppConfig.LaunchParametersMode)
            or nameof(AppConfig.ManualLaunchArguments)
            or nameof(AppConfig.EnableUnityPerformanceMode))
        {
            OnPropertyChanged(nameof(IsManualLaunchParameters));
            OnPropertyChanged(nameof(AutoLaunchProfileText));
        }

        if (e.PropertyName is nameof(AppConfig.DashboardTileWidths)
            or nameof(AppConfig.CustomDashboardTiles)
            or nameof(AppConfig.DashboardTileOrder))
        {
            RebuildDashboardTiles();
        }

        if (e.PropertyName == nameof(AppConfig.GamePath))
        {
            _ = DetectConfiguredGameBranchAsync(Config.GamePath);
        }
        else if (e.PropertyName == nameof(AppConfig.TargetGameVersion))
        {
            SyncModsPathWithGameTarget(force: true);
        }

        if (e.PropertyName is nameof(AppConfig.TargetGameVersion) or nameof(AppConfig.GamePath))
        {
            OnPropertyChanged(nameof(HorizonOnlinePresenceText));
            OnPropertyChanged(nameof(GameModeStatusText));
            OnPropertyChanged(nameof(InstalledGameBranchText));
        }

        // Persist every setting as soon as its backing AppConfig property changes.
        // SaveConfig uses an atomic temp-file replacement under LocalAppData.
        PersistConfigChange();
    }

    private void PersistConfigChange()
    {
        try
        {
            _modService.SaveConfig(Config);
        }
        catch (Exception ex)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is not null && !dispatcher.HasShutdownStarted)
            {
                var message = $"Не вдалося зберегти налаштування: {ex.Message}";
                _ = dispatcher.BeginInvoke(new Action(() => StatusText = message));
            }
        }
    }

    public bool IsClassicDashboard => !Config.TileDashboardMode;

    private void ApplyAccentBrush()
    {
        if (Application.Current is null) return;

        try
        {
            var color1 = (Color)System.Windows.Media.ColorConverter.ConvertFromString(Config.AccentGradientColor1);
            var color2 = (Color)System.Windows.Media.ColorConverter.ConvertFromString(Config.AccentGradientColor2);

            var solid = new SolidColorBrush(color1);
            solid.Freeze();

            var gradient = new LinearGradientBrush(color1, color2, 45d)
            {
                MappingMode = BrushMappingMode.RelativeToBoundingBox,
                SpreadMethod = GradientSpreadMethod.Pad
            };
            gradient.Freeze();

            var activeBrush = Config.AccentMode == "Flat" ? (Brush)solid : gradient;
            Application.Current.Resources["AccentBrush"] = activeBrush;
            Application.Current.Resources["AccentGradientBrush"] = activeBrush;
        }
        catch
        {
        }
    }

    private void CatalogSearchDebounceTimer_Tick(object? sender, EventArgs e)
    {
        _catalogSearchDebounceTimer.Stop();
        ApplyCatalogFilter();
    }

    private void ApplyCatalogFilter()
    {
        // Catalog renders grouped CatalogRows; refresh once after the user pauses
        // typing so virtualized rows are not rebuilt for every keystroke.
        ModsView.Refresh();
        RebuildCatalogRows();
    }

    partial void OnSelectedSectionChanged(string value)
    {
        ModsView.Refresh();
        InstalledModsView.Refresh();
        OnPropertyChanged(nameof(IsCatalogActive));
        OnPropertyChanged(nameof(IsCatalogFiltersVisible));

        if (value == "Installed")
            _ = LoadInstalledModsAsync();
    }

    partial void OnLanguageChanged(string value)
    {
        Config.Language = value;
        RefreshAllLocalizedTexts();
    }

    public void RefreshAllLocalizedTexts()
    {
        LocalizationService.SetCurrentLanguage(Language);
        foreach (var mod in Mods)
            mod.Language = Language;
        foreach (var mod in PopularMods)
            mod.Language = Language;
        foreach (var mod in InstalledMods)
            mod.Language = Language;

        RefreshLocalizedProperties();
        OnPropertyChanged(nameof(AutoLaunchProfileText));
        ModsView.Refresh();
        InstalledModsView.Refresh();
        RebuildCatalogRows();
        RebuildDashboardTiles();
        OnPropertyChanged(string.Empty);
    }

    partial void OnSelectedCategoryChanged(string value)
    {
        ModsView.Refresh();
        RebuildCatalogRows();
    }

    partial void OnSelectedGameVersionChanged(string value)
    {
        ModsView.Refresh();
        RebuildCatalogRows();
    }

    partial void OnCatalogStatusFilterChanged(string value)
    {
        ModsView.Refresh();
        RebuildCatalogRows();
    }

    partial void OnToastUpdateModChanged(ModItem? value) => OnPropertyChanged(nameof(UpdateToastText));

    private void RefreshLocalizedProperties()
    {
        foreach (var name in new[] { nameof(AllFilterText), nameof(GameplayFilterText), nameof(VehiclesFilterText), nameof(GraphicsFilterText), nameof(OptimizationFilterText), nameof(WeaponsFilterText), nameof(CoreLoaderFilterText), nameof(AllVersionsFilterText), nameof(InstalledVersionFilterText), nameof(CurrentTestVersionFilterText), nameof(LegacyVersionFilterText), nameof(CatalogStatusFilterTitle), nameof(CatalogStatusAllText), nameof(CatalogStatusInstalledText), nameof(CatalogStatusNotInstalledText), nameof(CatalogSortFilterTitle), nameof(CatalogViewFilterTitle), nameof(EnabledFilterText), nameof(DisabledFilterText), nameof(LegacyInstalledFilterText), nameof(CurrentInstalledFilterText), nameof(NavHomeText), nameof(NavCatalogText), nameof(NavInstalledText), nameof(NavLogsText), nameof(NavSettingsText), nameof(OpenModsText), nameof(HomeTitleText), nameof(HomeSubtitleText), nameof(LaunchGameText), nameof(LoaderStatusTitle), nameof(InstalledModsLabel), nameof(ActiveLibraryText), nameof(CatalogLabel), nameof(CuratedEntriesText), nameof(TargetBuildLabel), nameof(TargetBuildDesc), nameof(FeaturedModsText), nameof(CatalogTitleText), nameof(CatalogSubtitleText), nameof(AddByUrlText), nameof(RefreshCatalogText), nameof(UrlHintText), nameof(CompatibilityWarningTitle), nameof(InstalledTitleText), nameof(InstalledSubtitleText), nameof(NoModsText), nameof(SettingsTitleText), nameof(SettingsSubtitleText), nameof(PathsTitleText), nameof(PathsDescText), nameof(GameDirectoryText), nameof(ModsDirectoryText), nameof(BrowseText), nameof(AutoDetectText), nameof(PerformanceTitleText), nameof(PerformanceDescText), nameof(UseOnlineCatalogText), nameof(UpdatesText), nameof(CompanionText), nameof(CompanionDescText), nameof(CatalogUrlText), nameof(AutoTranslateDescriptionsText), nameof(ImageCacheText), nameof(ClearCacheText), nameof(BackupText), nameof(AboutTitleText), nameof(AboutDescText), nameof(GitHubText), nameof(CurrentLauncherVersionText), nameof(CheckLauncherUpdateText), nameof(UpdateLauncherNowText), nameof(OpenLauncherUpdateFolderText), nameof(TargetCompatibilityText), nameof(SaveSettingsText), nameof(FiltersText), nameof(CategoriesText), nameof(GameBuildText), nameof(LoaderText), nameof(CurrentTargetText), nameof(LegacyWarningText), nameof(LanguageText), nameof(HorizonCoreInstallText), nameof(HorizonCoreInstallDescription), nameof(IntegrityCheckTitleText), nameof(IntegrityCheckDescriptionText), nameof(VerifyIntegrityText), nameof(InstalledPageLabel), nameof(GameLogsTitleText), nameof(LogViewerTitleText), nameof(DeleteModText), nameof(EnableAllText), nameof(DisableAllText), nameof(CopyLogText), nameof(ClearLogViewText), nameof(OpenLogsFolderText), nameof(WorkingText), nameof(InstalledBadgeText), nameof(BuildProfileTitleText), nameof(ShareModPackText), nameof(DetailsButtonText), nameof(GameModeStatusText), nameof(HorizonOnlinePresenceText), nameof(HorizonOnlineEnabledText), nameof(HorizonOnlineDescriptionText), nameof(HorizonOnlineCompactText), nameof(InstalledGameBranchText) }) OnPropertyChanged(name);
    }

    private static bool IsBuiltInCompanionEntry(ModItem mod)
    {
        static bool IsCompanionFileName(string? value) =>
            string.Equals(
                Path.GetFileNameWithoutExtension(value ?? string.Empty),
                "HorizonInGameMenu",
                StringComparison.OrdinalIgnoreCase);

        return string.Equals(
                   mod.Name?.Trim(),
                   "HorizonInGameMenu",
                   StringComparison.OrdinalIgnoreCase) ||
               IsCompanionFileName(mod.FileName) ||
               IsCompanionFileName(mod.InstallPath);
    }

    private static bool HasWebUrl(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private bool FilterInstalledMod(object obj)
    {
        if (obj is not ModItem mod) return false;
        if (!string.IsNullOrWhiteSpace(InstalledSearchText))
        {
            var q = InstalledSearchText.Trim();
            if (!(mod.Name ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !(mod.Author ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !(mod.Description ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !(mod.FileName ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return InstalledFilter switch
        {
            "Enabled" => mod.IsEnabled,
            "Disabled" => !mod.IsEnabled,
            "Legacy2023" => mod.IsLegacy,
            "Test2024" => !mod.IsLegacy && !mod.IsGodot2026Ready && AppConfig.IsCurrentTestGameVersion(mod.SupportedGameVersion),
            "Godot2026" => mod.IsGodot2026Ready,
            _ => true
        };
    }

    [RelayCommand]
    private void EnableAllInstalledMods()
    {
        foreach (var mod in InstalledMods.ToList()) { mod.IsEnabled = true; ToggleModCommand.Execute(mod); }
    }

    [RelayCommand]
    private void DisableAllInstalledMods()
    {
        foreach (var mod in InstalledMods.ToList()) { mod.IsEnabled = false; ToggleModCommand.Execute(mod); }
    }

    private bool FilterMod(object obj)
    {
        if (obj is not ModItem mod)
            return false;

        // The built-in overlay is deployed from the local DLL beside the launcher.
        // It is not a downloadable catalog mod and must not appear as a dead-end card.
        if (IsBuiltInCompanionEntry(mod) &&
            !HasWebUrl(mod.DownloadUrl) &&
            !HasWebUrl(mod.SourceUrl) &&
            !HasWebUrl(mod.FallbackUrl))
            return false;

        if (SelectedCategory != "All" &&
            !string.Equals(mod.Category, SelectedCategory, StringComparison.OrdinalIgnoreCase))
            return false;

        if (SelectedGameVersion.Contains("Godot", StringComparison.OrdinalIgnoreCase) &&
            mod.EngineKind != GameEngineKind.Godot4 &&
            !mod.IsCoreLoader)
            return false;

        if (SelectedGameVersion != "All versions")
        {
            var version = mod.SupportedGameVersion ?? string.Empty;
            if (SelectedGameVersion == InstalledGameVersionFilter)
            {
                // An undetected game branch means no version restriction.
                // Never return true here: text search still has to run below.
                if (!string.IsNullOrWhiteSpace(InstalledGameBranch))
                {
                    var matchesInstalledBranch =
                        GameVersionDetector.IsGodot2026(InstalledGameBranch)
                            ? mod.EngineKind == GameEngineKind.Godot4 || mod.IsCoreLoader
                            : AppConfig.IsCurrentTestGameVersion(InstalledGameBranch)
                                ? version.Contains("2024", StringComparison.OrdinalIgnoreCase) || mod.IsCoreLoader
                                : AppConfig.IsLegacyGameVersion(InstalledGameBranch)
                                    ? version.Contains("2023", StringComparison.OrdinalIgnoreCase) ||
                                      version.Contains("Legacy", StringComparison.OrdinalIgnoreCase) || mod.IsCoreLoader
                                    : true;

                    if (!matchesInstalledBranch)
                        return false;
                }
            }
            else
            {
                if (SelectedGameVersion.Contains("2024", StringComparison.OrdinalIgnoreCase) &&
                    !version.Contains("2024", StringComparison.OrdinalIgnoreCase))
                    return false;

                if ((SelectedGameVersion.Contains("2023", StringComparison.OrdinalIgnoreCase) ||
                     SelectedGameVersion.Contains("Legacy", StringComparison.OrdinalIgnoreCase)) &&
                    !version.Contains("2023", StringComparison.OrdinalIgnoreCase) &&
                    !version.Contains("Legacy", StringComparison.OrdinalIgnoreCase) &&
                    !mod.IsCoreLoader)
                    return false;
            }
        }

        if (CatalogStatusFilter == "Installed" && !mod.IsInstalled)
            return false;
        if (CatalogStatusFilter == "NotInstalled" && mod.IsInstalled)
            return false;

        if (string.IsNullOrWhiteSpace(SearchText))
            return true;

        var query = SearchText.Trim();
        var tags = mod.Tags.ValueKind == System.Text.Json.JsonValueKind.Undefined
            ? string.Empty
            : mod.Tags.ToString();

        return (mod.Name ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)
            || (mod.Author ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)
            || (mod.Description ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)
            || tags.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (mod.Category ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)
            || (mod.Compatibility ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)
            || (mod.SupportedGameVersion ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;

        try
        {
            // Yield once so the first WPF frame is presented before config parsing,
            // path discovery, local mod scans or cache maintenance can run.
            await Task.Yield();
            Config = await _configLoadTask.WaitAsync(_shutdown.Token);
            _configLoaded = true;
            if (Config.NavigationStyleSchemaVersion < 1)
            {
                Config.NavigationStyle = "Docked";
                Config.NavigationStyleSchemaVersion = 1;
            }
            Language = Config.Language;
            InitializeGodotIntegration();

            _onlinePresence = new OnlinePresenceService(
                "launcher",
                Config.ClientSessionId);
            _onlinePresence.StatusChanged += OnlinePresence_StatusChanged;
            _onlinePresence.Start();

            // Cache cleanup is best-effort and intentionally does not gate startup.
            _ = _imageCache.CleanupExpiredCacheFilesAsync(
                TimeSpan.FromDays(14), _shutdown.Token);

            var startupDetection = await Task.Run(() =>
            {
                var engineDetection = _gameVersionDetector.Detect(Config.GamePath);
                var legacyOrBetaBranch = _modService.DetectInstalledGameBranch(Config.GamePath);
                var hasBepInEx = !string.IsNullOrWhiteSpace(Config.GamePath) &&
                                  ModService.HasBepInExInstallation(Config.GamePath);

                return (
                    Engine: engineDetection,
                    Branch: legacyOrBetaBranch,
                    HasBepInEx: hasBepInEx);
            }, _shutdown.Token);

            var detectedBranch = startupDetection.Engine.Engine == GameEngineKind.Godot4
                ? GameEngineInfo.Godot2026Build
                : !string.IsNullOrWhiteSpace(startupDetection.Branch)
                    ? startupDetection.Branch
                    : startupDetection.HasBepInEx
                        ? AppConfig.CurrentTestBuild
                        : AppConfig.LegacyBuild;

            InstalledGameBranch = detectedBranch;
            _detectedGameInstallation = startupDetection.Engine;
            _lastDetectedGamePath = Config.GamePath;
            Config.TargetGameVersion = detectedBranch;

            if (startupDetection.Engine.Engine == GameEngineKind.Godot4)
            {
                Config.ModsPath = GodotModManager.ResolveModsPath(Config.GamePath);
            }
            SyncModsPathWithGameTarget(force: true);
            if (!string.IsNullOrWhiteSpace(Config.ModsPath))
                await Task.Run(
                    () => Directory.CreateDirectory(Config.ModsPath),
                    _shutdown.Token);

            var repairedLegacyDisabledFiles =
                await _modService.RepairLegacyDisabledSuffixesAsync(Config, _shutdown.Token);

            if (repairedLegacyDisabledFiles > 0)
            {
                StatusText = Language == "en"
                    ? $"Repaired {repairedLegacyDisabledFiles} legacy mod filename(s)"
                    : $"Виправлено імен модів: {repairedLegacyDisabledFiles}";
            }

            await Task.Run(() => _modService.RefreshRuntimeStatus(Config), _shutdown.Token);

            var cachedCatalog = await Task.Run(
                async () => await _modService.LoadCatalogCacheAsync(_shutdown.Token).ConfigureAwait(false),
                _shutdown.Token);
            Mods.Clear();
            foreach (var mod in cachedCatalog)
            {
                mod.Language = Language;
                ApplyInstalledModMetadata(mod);
                Mods.Add(mod);
            }

            await MergeLocalModsAsync();
            await ApplyVerifiedModsAsync(_shutdown.Token);
            await _modService.RefreshInstallationStateAsync(
                Mods, Config.ModsPath, Config.GamePath, _shutdown.Token,
                targetGameVersion: Config.TargetGameVersion);

            RefreshGodotCatalogView();
            RebuildDerivedLists();
            RebuildDashboardTiles();
            OnPropertyChanged(nameof(InstalledGameBranchText));
            OnPropertyChanged(nameof(EngineBadgeText));
            await _modService.SaveConfigAsync(Config);
            StatusText = Config.ModLoaderDetected
                ? (Language == "en" ? $"Ready • {Config.ModLoaderStatus}" : $"Готовий • {Config.ModLoaderStatus}")
                : (Language == "en" ? "Ready • install a compatible mod loader before installing mods" : "Готовий • спочатку встанови сумісний завантажувач модів");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            StatusText = $"Startup error • {ex.Message}";
            _ = ShowToastAsync($"Startup error: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }

        // Network discovery, catalog persistence, update checks, disk-size scans and
        // companion deployment start only after ContentRendered and never gate the UI.
        _ = RefreshCatalogInBackgroundAsync();
        _ = RefreshCacheSizeInBackgroundAsync();
        _ = InstallCompanionInBackgroundAsync();
        _ = RefreshSteamPlayersInBackgroundAsync();
    }

    private async Task RefreshCatalogInBackgroundAsync()
    {
        var refreshGateEntered = false;
        try
        {
            await _catalogRefreshGate.WaitAsync(_shutdown.Token);
            refreshGateEntered = true;
            var refreshedInstallation = await Task.Run(
                () => _gameVersionDetector.Detect(Config.GamePath),
                _shutdown.Token);

            if (refreshedInstallation.Engine == GameEngineKind.Godot4)
            {
                InstalledGameBranch = GameEngineInfo.Godot2026Build;
                _detectedGameInstallation = refreshedInstallation;

                var godotModsPath = GodotModManager.ResolveModsPath(Config.GamePath);
                if (!string.Equals(Config.ModsPath, godotModsPath, StringComparison.OrdinalIgnoreCase))
                    Config.ModsPath = godotModsPath;

                if (!string.Equals(Config.TargetGameVersion, InstalledGameBranch, StringComparison.Ordinal))
                    Config.TargetGameVersion = InstalledGameBranch;

                await _modService.SaveConfigAsync(Config);
            }
            else
            {
                var unityBranch = await Task.Run(
                    () => _modService.DetectInstalledGameBranch(Config.GamePath),
                    _shutdown.Token);

                if (!string.IsNullOrWhiteSpace(unityBranch) &&
                    !string.Equals(Config.TargetGameVersion, unityBranch, StringComparison.Ordinal))
                {
                    InstalledGameBranch = unityBranch;
                    Config.TargetGameVersion = unityBranch;
                    await _modService.SaveConfigAsync(Config);
                }
            }

            OnPropertyChanged(nameof(InstalledGameBranchText));

            var catalogConfig = new AppConfig
            {
                CatalogUrl = Config.CatalogUrl,
                UseOnlineCatalog = Config.UseOnlineCatalog,
                Language = Language,
                GitHubToken = Config.GitHubToken
            };

            var catalog = (await Task.Run(
                () => _modService.LoadCatalogAsync(catalogConfig, _shutdown.Token),
                _shutdown.Token)).ToList();

            await MergeLiveDiscoveryAsync(catalog, _shutdown.Token);

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var localMods = Mods.Where(mod => mod.IsLocalOnly).ToList();
                Mods.Clear();

                foreach (var mod in catalog)
                {
                    mod.Language = Language;
                    ApplyInstalledModMetadata(mod);
                    Mods.Add(mod);
                }

                foreach (var mod in localMods)
                {
                    if (!Mods.Any(existing => string.Equals(existing.Id, mod.Id, StringComparison.OrdinalIgnoreCase)))
                        Mods.Add(mod);
                }
            });

            var installedSnapshot = await Application.Current.Dispatcher.InvokeAsync(() => Mods.ToList());
            await _modService.RefreshInstallationStateAsync(
                installedSnapshot, Config.ModsPath, Config.GamePath, _shutdown.Token,
                targetGameVersion: Config.TargetGameVersion);

            await ApplyVerifiedModsAsync(_shutdown.Token);
            await _modService.ResolveCatalogBannerUrlsSafeAsync(
                installedSnapshot.Where(mod => !mod.IsLocalOnly).Take(30).ToList(),
                _shutdown.Token);
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                RefreshGodotCatalogView();
                RebuildDerivedLists();
                RebuildDashboardTiles();
                OnPropertyChanged(nameof(EngineBadgeText));
            });
            if (Config.AutoCheckForUpdates)
            {
                var updateTask = await Application.Current.Dispatcher.InvokeAsync(CheckForModUpdatesAsync);
                await updateTask;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                StatusText = Language == "en"
                    ? $"Catalog refresh failed • {ex.Message}"
                    : $"Не вдалося оновити каталог • {ex.Message}";
            });
        }
        finally
        {
            if (refreshGateEntered)
                _catalogRefreshGate.Release();
        }
    }

    private async Task RefreshCacheSizeInBackgroundAsync()
    {
        try
        {
            var size = await _modService.GetCacheSizeBytesAsync(_shutdown.Token);
            await Application.Current.Dispatcher.InvokeAsync(() => Config.CacheSizeBytes = size);
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private async Task InstallCompanionInBackgroundAsync()
    {
        if (string.IsNullOrWhiteSpace(Config.GamePath) ||
            !ModService.HasBepInExInstallation(Config.GamePath))
        {
            return;
        }

        // This runs after ContentRendered and refreshes the runtime before the game is launched.
        try
        {
            await _modService.DeployHorizonCoreAsync(
                Config.GamePath,
                _shutdown.Token,
                Config.TargetGameVersion);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
                StatusText = $"Runtime sync warning • {ex.Message}");
        }

        var canonicalCompanion = Path.Combine(
            Config.GamePath,
            "BepInEx",
            "plugins",
            "HorizonLoader",
            "HorizonInGameMenu.dll");
        var legacyCompanion = Path.Combine(
            Config.GamePath,
            "BepInEx",
            "plugins",
            "HorizonInGameMenu.dll");

        // Do not install a never-enabled overlay, but refresh any existing copy,
        // even if the setting was subsequently turned off.
        if (!Config.EnableInGameMenu &&
            !File.Exists(canonicalCompanion) &&
            !File.Exists(legacyCompanion))
        {
            return;
        }

        try
        {
            await _modService.InstallCompanionAsync(Config.GamePath, _shutdown.Token);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
                StatusText = $"Companion unavailable • {ex.Message}");
        }
    }

    private async Task LoadInstalledModsAsync()
    {
        try
        {
            await MergeLocalModsAsync();
            await _modService.RefreshInstallationStateAsync(
                Mods, Config.ModsPath, Config.GamePath, _shutdown.Token,
                targetGameVersion: Config.TargetGameVersion);
            RebuildDerivedLists();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StatusText = $"Local mod scan failed • {ex.Message}";
        }
    }

    private async Task MergeLocalModsAsync()
    {
        // Resolve catalog installation state before scanning, otherwise a DLL
        // already represented by an installed catalog card is added again as "Local".
        await _modService.RefreshInstallationStateAsync(
            Mods, Config.ModsPath, Config.GamePath, _shutdown.Token,
            targetGameVersion: Config.TargetGameVersion);

        var installedCatalogMods = Mods
            .Where(mod => !mod.IsLocalOnly &&
                          (mod.IsInstalled || Config.InstalledModsMeta.ContainsKey(mod.Id)))
            .Concat(InstalledMods.Where(mod => !mod.IsLocalOnly))
            .GroupBy(mod => mod.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        var installedCatalogPaths = installedCatalogMods
            .Select(mod => mod.InstallPath)
            .Concat(Mods
                .Where(mod => !mod.IsLocalOnly &&
                              Config.InstalledModsMeta.ContainsKey(mod.Id))
                .Select(mod => mod.InstallPath))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => path!)
            .ToArray();

        var installedFileKeys = new HashSet<string>(
            installedCatalogMods
                .Select(GetNormalizedModFileKey)
                .Where(key => !string.IsNullOrWhiteSpace(key)),
            StringComparer.OrdinalIgnoreCase);

        // Existing local entries participate in the same identity set too.
        // This prevents another scan root from adding the same DLL as a second
        // "• Local" card when the file exists in more than one folder.
        foreach (var existingLocalMod in Mods.Where(mod => mod.IsLocalOnly))
        {
            var existingKey = GetNormalizedModFileKey(existingLocalMod);
            if (!string.IsNullOrWhiteSpace(existingKey))
                installedFileKeys.Add(existingKey);
        }

        var localMods = await _modService.ScanLocalModsAsync(
            Config.GamePath,
            _shutdown.Token,
            installedCatalogPaths);

        var localById = new HashSet<string>(
            Mods.Where(mod => mod.IsLocalOnly).Select(mod => mod.Id),
            StringComparer.OrdinalIgnoreCase);

        var catalogPreviewSources = Mods.Where(mod => !mod.IsLocalOnly).ToList();

        foreach (var mod in localMods)
        {
            mod.Language = Language;
            ApplyCatalogPreviewMetadata(mod, catalogPreviewSources);
            var fileKey = GetNormalizedModFileKey(mod);
            if (!string.IsNullOrWhiteSpace(fileKey) && !installedFileKeys.Add(fileKey))
                continue;

            if (localById.Add(mod.Id))
                Mods.Add(mod);
        }
    }

    private static void ApplyCatalogPreviewMetadata(ModItem localMod, IReadOnlyList<ModItem> catalogMods)
    {
        if (localMod is null || catalogMods.Count == 0)
            return;

        var localKey = GetNormalizedModFileKey(localMod);
        var identityText = string.Join(" | ", localMod.Id, localMod.FileName, localMod.InstallPath, localMod.SourceUrl);
        var match = catalogMods.FirstOrDefault(candidate =>
            (!string.IsNullOrWhiteSpace(localKey) &&
             string.Equals(localKey, GetNormalizedModFileKey(candidate), StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(candidate.Id) && identityText.Contains(candidate.Id, StringComparison.OrdinalIgnoreCase)) ||
            string.Equals(candidate.Name?.Trim(), localMod.Name?.Trim(), StringComparison.OrdinalIgnoreCase));

        if (match is null)
            return;

        if (!string.IsNullOrWhiteSpace(match.ImageUrl)) localMod.ImageUrl = match.ImageUrl;
        if (!string.IsNullOrWhiteSpace(match.BannerUrl)) localMod.BannerUrl = match.BannerUrl;
        if (!string.IsNullOrWhiteSpace(match.Author)) localMod.Author = match.Author;
        if (!string.IsNullOrWhiteSpace(match.Category)) localMod.Category = match.Category;
        if (!string.IsNullOrWhiteSpace(match.SupportedGameVersion)) localMod.SupportedGameVersion = match.SupportedGameVersion;
        if (!string.IsNullOrWhiteSpace(match.Version) && string.Equals(localMod.Version, "Local", StringComparison.OrdinalIgnoreCase))
            localMod.Version = match.Version;
        if (!string.IsNullOrWhiteSpace(match.Description) &&
            string.Equals(localMod.Description, "Локальний мод, знайдений HorizonLoader на диску.", StringComparison.Ordinal))
            localMod.Description = match.Description;
    }

    private static string GetNormalizedModFileKey(ModItem mod)
    {
        static bool IsDllFile(string? value) =>
            !string.IsNullOrWhiteSpace(value) &&
            (value.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
             value.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase));

        // Prefer the actual installed DLL path; archive paths are directories.
        var fileName = IsDllFile(mod.InstallPath)
            ? Path.GetFileName(mod.InstallPath)
            : string.Empty;

        if (string.IsNullOrWhiteSpace(fileName) && IsDllFile(mod.FileName))
            fileName = Path.GetFileName(mod.FileName);

        if (string.IsNullOrWhiteSpace(fileName) &&
            Uri.TryCreate(mod.DownloadUrl, UriKind.Absolute, out var downloadUri) &&
            Path.GetExtension(downloadUri.AbsolutePath).Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            fileName = Path.GetFileName(Uri.UnescapeDataString(downloadUri.AbsolutePath));
        }

        if (string.IsNullOrWhiteSpace(fileName))
            fileName = mod.Name;

        return ModService.NormalizeModKey(fileName);
    }

    private void RemoveDuplicateLocalMods()
    {
        var knownFileKeys = new HashSet<string>(
            Mods.Where(mod => !mod.IsLocalOnly &&
                              (mod.IsInstalled || Config.InstalledModsMeta.ContainsKey(mod.Id)))
                .Select(GetNormalizedModFileKey)
                .Where(key => !string.IsNullOrWhiteSpace(key)),
            StringComparer.OrdinalIgnoreCase);

        for (var index = Mods.Count - 1; index >= 0; index--)
        {
            var mod = Mods[index];
            if (!mod.IsLocalOnly)
                continue;

            var key = GetNormalizedModFileKey(mod);
            if (string.IsNullOrWhiteSpace(key))
                continue;

            if (!knownFileKeys.Add(key))
                Mods.RemoveAt(index);
        }
    }

    private void RebuildCatalogRows()
    {
        // Keep the actual collection view sorted as well as the legacy row
        // projection so both grid and compact-list layouts share one ordering.
        using (ModsView.DeferRefresh())
        {
            ModsView.SortDescriptions.Clear();
            if (_catalogSort == "Спочатку встановлені")
            {
                ModsView.SortDescriptions.Add(
                    new SortDescription(nameof(ModItem.IsInstalled), ListSortDirection.Descending));
            }

            ModsView.SortDescriptions.Add(
                new SortDescription(nameof(ModItem.Name), ListSortDirection.Ascending));
        }

        CatalogRows.Clear();
        var filtered = ModsView.Cast<ModItem>().ToList();
        var columns = Math.Clamp(_catalogGridColumns, 2, 4);
        for (var i = 0; i < filtered.Count; i += columns)
        {
            var row = new ObservableCollection<ModItem>();
            var end = Math.Min(i + columns, filtered.Count);
            for (var j = i; j < end; j++)
                row.Add(filtered[j]);
            CatalogRows.Add(row);
        }
    }

    private void RebuildDashboardTiles()
    {
        DashboardTiles.Clear();

        var latestInstalled = InstalledMods.FirstOrDefault();
        var recommended = PopularMods.Take(2)
            .Select(m => m.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToList();

        var source = new Dictionary<string, DashboardTile>(StringComparer.OrdinalIgnoreCase)
        {
            ["GameStatus"] = new DashboardTile(
                "GameStatus", Language == "en" ? "Game Status" : "Статус гри",
                Config.ModLoaderStatus,
                string.IsNullOrWhiteSpace(Config.GamePath) ? "The Long Drive folder is not configured." : Config.GamePath,
                Language == "en" ? "Launch game" : "Запустити гру", "LaunchGame",
                Language == "en" ? "Open settings" : "Налаштування", "OpenSettings",
                false, GetDashboardTileWidth("GameStatus")),

            ["InstalledMods"] = new DashboardTile(
                "InstalledMods", Language == "en" ? "Installed Mods" : "Встановлені моди",
                InstalledCount.ToString(),
                latestInstalled is null
                    ? (Language == "en" ? "No installed mods yet." : "Встановлених модів поки немає.")
                    : (Language == "en" ? $"First in library: {latestInstalled.Name}" : $"Перший у бібліотеці: {latestInstalled.Name}"),
                Language == "en" ? "Toggle first" : "Перемкнути перший", "ToggleLatest",
                Language == "en" ? "Backup saves" : "Бекап сейвів", "BackupSaves",
                false, GetDashboardTileWidth("InstalledMods")),

            ["Catalog"] = new DashboardTile(
                "Catalog", Language == "en" ? "Catalog" : "Каталог", Mods.Count.ToString(),
                recommended.Count == 0
                    ? (Language == "en" ? "Recommended mods appear here." : "Тут з'являться рекомендовані моди.")
                    : (Language == "en" ? "Recommended: " + string.Join(", ", recommended) : "Рекомендовані: " + string.Join(", ", recommended)),
                Language == "en" ? "Open catalog" : "Відкрити каталог", "OpenCatalog",
                Language == "en" ? "Recommended mods" : "Рекомендовані", "RecommendedMods",
                false, GetDashboardTileWidth("Catalog")),

            ["HorizonCore"] = new DashboardTile(
                "HorizonCore", "HorizonCore Engine",
                Config.ModLoaderDetected ? (Language == "en" ? "Ready" : "Готово") : (Language == "en" ? "Not installed" : "Не встановлено"),
                string.IsNullOrWhiteSpace(Config.DetectedLoaderFile) ? "HorizonCore" : Config.DetectedLoaderFile,
                Language == "en" ? "Installed mods" : "Встановлені моди", "OpenInstalled",
                Language == "en" ? "Open settings" : "Налаштування", "OpenSettings",
                false, GetDashboardTileWidth("HorizonCore")),

            ["FpsBoost"] = new DashboardTile(
                "FpsBoost", "FPS Boost",
                IsGodot2026Detected ? GodotOptimizationPreset : (Config.EnableUnityPerformanceMode ? "ON" : "OFF"),
                IsGodot2026Detected
                    ? GodotOptimizationDescription
                    : (Language == "en" ? "Unity Performance Pack • high priority • D3D11" : "Unity Performance Pack • високий пріоритет • D3D11"),
                IsGodot2026Detected
                    ? (Language == "en" ? "Open Godot optimization" : "Відкрити оптимізацію Godot")
                    : (Language == "en" ? "Toggle FPS Boost" : "Перемкнути FPS Boost"),
                IsGodot2026Detected ? "OpenGodotOptimization" : "ToggleFps",
                Language == "en" ? "Open settings" : "Налаштування", "OpenSettings",
                false, GetDashboardTileWidth("FpsBoost")),

            ["Updates"] = new DashboardTile(
                "Updates", Language == "en" ? "Updates" : "Оновлення",
                HasLauncherUpdate && _availableLauncherUpdate is not null ? _availableLauncherUpdate.LatestVersion : CurrentLauncherVersion,
                string.IsNullOrWhiteSpace(LauncherUpdateStatus)
                    ? (Language == "en" ? "Launcher and catalog are up to date." : "Лаунчер і каталог актуальні.")
                    : LauncherUpdateStatus,
                HasLauncherUpdate
                    ? (Language == "en" ? "Update now" : "Оновити зараз")
                    : (Language == "en" ? "Check updates" : "Перевірити оновлення"),
                HasLauncherUpdate ? "UpdateLauncher" : "CheckUpdates",
                Language == "en" ? "Open settings" : "Налаштування", "OpenSettings",
                false, GetDashboardTileWidth("Updates"))
        };

        foreach (var custom in Config.CustomDashboardTiles ?? new List<CustomDashboardTileConfig>())
        {
            if (string.IsNullOrWhiteSpace(custom.Id) || source.ContainsKey(custom.Id))
                continue;

            source[custom.Id] = new DashboardTile(
                custom.Id,
                string.IsNullOrWhiteSpace(custom.Title) ? "Custom tile" : custom.Title.Trim(),
                GetCustomActionValue(custom.ActionType),
                custom.Description ?? string.Empty,
                GetCustomActionText(custom.ActionType),
                "Custom:" + custom.Id,
                string.Empty,
                string.Empty,
                true,
                GetDashboardTileWidth(custom.Id, custom.WidthUnits));
        }

        var order = Config.DashboardTileOrder?.Count > 0 ? Config.DashboardTileOrder : source.Keys.ToList();

        foreach (var id in order.Where(source.ContainsKey))
            DashboardTiles.Add(source[id]);

        foreach (var tile in source.Values.Where(tile => !order.Contains(tile.Id, StringComparer.OrdinalIgnoreCase)))
            DashboardTiles.Add(tile);
    }

    private int GetDashboardTileWidth(string id, int fallback = 1)
    {
        if (Config.DashboardTileWidths is not null &&
            Config.DashboardTileWidths.TryGetValue(id, out var configured))
            return Math.Clamp(configured, 1, 3);

        return Math.Clamp(fallback, 1, 3);
    }

    private static string GetCustomActionValue(string actionType) =>
        actionType switch
        {
            "GameFolder" => "GAME",
            "ModsFolder" => "MODS",
            "Url" => "LINK",
            _ => "NOTE"
        };

    private string GetCustomActionText(string actionType) =>
        actionType switch
        {
            "GameFolder" => Language == "en" ? "Open game folder" : "Папка гри",
            "ModsFolder" => Language == "en" ? "Open mods folder" : "Папка модів",
            "Url" => Language == "en" ? "Open link" : "Відкрити посилання",
            _ => Language == "en" ? "Show note" : "Показати нотатку"
        };

    [RelayCommand]
    private async Task DashboardAction(string? action)
    {
        switch (action)
        {
            case "LaunchGame":
                await LaunchGame();
                break;
            case "OpenSettings":
                ShowSettings();
                break;
            case "ToggleLatest":
                await ToggleLatestInstalledMod();
                break;
            case "BackupSaves":
                await BackupSaves();
                break;
            case "OpenCatalog":
            case "RecommendedMods":
                ShowCatalog();
                break;
            case "OpenInstalled":
                ShowInstalled();
                break;
            case "ToggleFps":
                Config.EnableUnityPerformanceMode = !Config.EnableUnityPerformanceMode;
                await _modService.SaveConfigAsync(Config);
                RebuildDashboardTiles();
                break;
            case "OpenGodotOptimization":
                OpenGodotOptimizationCommand.Execute(null);
                break;
            case "OpenGodotMods":
                OpenGodotModsCommand.Execute(null);
                break;
            case "CheckUpdates":
                await CheckForLauncherUpdate();
                break;
            case "UpdateLauncher":
                await UpdateLauncherNow();
                break;
        }

        if (!string.IsNullOrWhiteSpace(action) &&
            action.StartsWith("Custom:", StringComparison.OrdinalIgnoreCase))
        {
            await ExecuteCustomDashboardTileAsync(action["Custom:".Length..]);
        }
    }

    private async Task ExecuteCustomDashboardTileAsync(string id)
    {
        var tile = Config.CustomDashboardTiles?.FirstOrDefault(x =>
            string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        if (tile is null)
            return;

        try
        {
            switch (tile.ActionType)
            {
                case "GameFolder":
                    await _modService.OpenGameFolderAsync(Config.GamePath);
                    break;
                case "ModsFolder":
                    await _modService.OpenModsFolderAsync(Config.ModsPath);
                    break;
                case "Url":
                    await _modService.OpenExternalUrlAsync(tile.ActionValue);
                    break;
                default:
                    StatusText = string.IsNullOrWhiteSpace(tile.Description)
                        ? (Language == "en" ? "Custom note opened." : "Власну нотатку відкрито.")
                        : tile.Description;
                    _ = ShowToastAsync(StatusText);
                    break;
            }
        }
        catch (Exception ex)
        {
            StatusText = Language == "en"
                ? $"Custom tile failed • {ex.Message}"
                : $"Не вдалося виконати плитку • {ex.Message}";
            _ = ShowToastAsync(StatusText);
        }
    }

    private async Task ToggleLatestInstalledMod()
    {
        var mod = InstalledMods.FirstOrDefault();
        if (mod is null)
        {
            _ = ShowToastAsync(Language == "en" ? "No installed mods to toggle." : "Немає встановлених модів для перемикання.");
            return;
        }

        try
        {
            var requestedEnabled = !mod.IsEnabled;
            await _modService.SetModEnabledAsync(
                mod, Config.ModsPath, Config.GamePath, requestedEnabled, _shutdown.Token,
                targetGameVersion: Config.TargetGameVersion);
            RememberInstalledMod(mod);
            await _modService.SaveConfigAsync(Config);
            RebuildDerivedLists();
            StatusText = mod.IsEnabled
                ? $"Enabled • {mod.Name}"
                : $"Disabled • {mod.Name}";
            _ = ShowToastAsync(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = Language == "en"
                ? $"Could not toggle {mod.Name}: {ex.Message}"
                : $"Не вдалося перемкнути {mod.Name}: {ex.Message}";
            _ = ShowToastAsync(StatusText);
        }
    }

    [RelayCommand]
    private async Task BackupSaves()
    {
        try
        {
            var created = await _modService.BackupSavesAsync(_shutdown.Token);
            StatusText = created
                ? (Language == "en" ? "Save backup created." : "Бекап сейвів створено.")
                : (Language == "en" ? "No save folder found; the game has no local saves to back up." : "Папку сейвів не знайдено — локальних сейвів для копіювання немає.");
            _ = ShowToastAsync(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = Language == "en" ? $"Backup failed • {ex.Message}" : $"Бекап не створено • {ex.Message}";
            _ = ShowToastAsync(StatusText);
        }
    }

    public async Task SaveDashboardTileOrderAsync()
    {
        Config.DashboardTileOrder = DashboardTiles.Select(x => x.Id).ToList();
        await _modService.SaveConfigAsync(Config);
    }

    public async Task AddCustomDashboardTileAsync(CustomDashboardTileConfig tile)
    {
        if (tile is null || string.IsNullOrWhiteSpace(tile.Title))
            throw new InvalidOperationException("A custom tile needs a title.");

        var id = "Custom-" + Guid.NewGuid().ToString("N");
        tile.Id = id;
        tile.Title = tile.Title.Trim();
        tile.Description = tile.Description?.Trim() ?? string.Empty;
        tile.ActionType = string.IsNullOrWhiteSpace(tile.ActionType) ? "Note" : tile.ActionType;
        tile.ActionValue = tile.ActionValue?.Trim() ?? string.Empty;
        tile.WidthUnits = Math.Clamp(tile.WidthUnits, 1, 3);

        Config.CustomDashboardTiles ??= new List<CustomDashboardTileConfig>();
        Config.DashboardTileWidths ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Config.CustomDashboardTiles.Add(tile);
        Config.DashboardTileWidths[id] = tile.WidthUnits;
        Config.DashboardTileOrder ??= new List<string>();
        Config.DashboardTileOrder.Add(id);

        await _modService.SaveConfigAsync(Config);
        RebuildDashboardTiles();
    }

    public async Task ResizeDashboardTileAsync(string id, int widthUnits)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;

        widthUnits = Math.Clamp(widthUnits, 1, 3);
        Config.DashboardTileWidths ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Config.DashboardTileWidths[id] = widthUnits;

        var custom = Config.CustomDashboardTiles?.FirstOrDefault(x =>
            string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        if (custom is not null)
            custom.WidthUnits = widthUnits;

        await _modService.SaveConfigAsync(Config);
        RebuildDashboardTiles();
    }

    public async Task DeleteCustomDashboardTileAsync(string id)
    {
        var custom = Config.CustomDashboardTiles?.FirstOrDefault(x =>
            string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        if (custom is null)
            return;

        Config.CustomDashboardTiles ??= new List<CustomDashboardTileConfig>();
        Config.CustomDashboardTiles.Remove(custom);
        Config.DashboardTileWidths?.Remove(id);
        Config.DashboardTileOrder?.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));

        await _modService.SaveConfigAsync(Config);
        RebuildDashboardTiles();
    }

    [RelayCommand]
    private void OpenDashboardTile(string? id)
    {
        SelectedSection = id switch
        {
            "Catalog" => "Catalog",
            "InstalledMods" => "Installed",
            _ => "Home"
        };
    }

    private async Task ApplyVerifiedModsAsync(CancellationToken ct)
    {
        _verifiedPluginKeys.Clear();
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader", "verified_mods.json");

        foreach (var mod in Mods)
        {
            mod.IsFreshRelease = mod.LastUpdated.HasValue &&
                mod.LastUpdated.Value >= new DateTimeOffset(2024, 11, 1, 0, 0, 0, TimeSpan.Zero) &&
                mod.LastUpdated.Value <= DateTimeOffset.UtcNow.AddDays(1);
        }

        if (!File.Exists(path))
            return;

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 40960, true);
            var entries = await JsonSerializer.DeserializeAsync<List<VerifiedModRecord>>(stream, cancellationToken: ct) ?? [];
            foreach (var entry in entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.Guid)) _verifiedPluginKeys.Add(entry.Guid);
                if (!string.IsNullOrWhiteSpace(entry.Name)) _verifiedPluginKeys.Add(entry.Name);
            }

            foreach (var mod in Mods)
            {
                mod.IsVerifiedInGame =
                    _verifiedPluginKeys.Contains(mod.Name) ||
                    _verifiedPluginKeys.Any(key => mod.Id.Contains(key, StringComparison.OrdinalIgnoreCase));

                mod.IsFreshRelease = mod.LastUpdated.HasValue &&
                    mod.LastUpdated.Value >= new DateTimeOffset(2024, 11, 1, 0, 0, 0, TimeSpan.Zero) &&
                    mod.LastUpdated.Value <= DateTimeOffset.UtcNow.AddDays(1);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    private void RebuildDerivedLists()
    {
        RemoveDuplicateLocalMods();
        InstalledMods.Clear();

        foreach (var mod in Mods.Where(m => m.IsInstalled))
            InstalledMods.Add(mod);

        PopularMods.Clear();

        foreach (var mod in Mods.Take(3))
            PopularMods.Add(mod);

        InstalledCount = InstalledMods.Count;
        HasInstalledMods = InstalledMods.Count > 0;

        ModsView.Refresh();
        InstalledModsView.Refresh();
        RefreshModRepairStatuses();
        RebuildCatalogRows();
        RebuildDashboardTiles();
        OnPropertyChanged(nameof(HorizonOnlinePresenceText));
        OnPropertyChanged(nameof(GameModeStatusText));
    }

    private void RefreshModRepairStatuses()
    {
        foreach (var mod in Mods)
        {
            var key = ModAutoRepairService.GetRepairKey(mod);
            mod.AutoRepairAttempts = string.IsNullOrWhiteSpace(key) ? 0 : Config.GetModRepairAttempts(key);
        }
    }

    [RelayCommand]
    private void ResetModRepairAttempts()
    {
        Config.ResetModRepairAttempts();
        RefreshModRepairStatuses();
        AutoRepairSummaryText = "Лічильник спроб авто-відновлення скинуто.";
        _ = _modService.SaveConfigAsync(Config);
    }

    [RelayCommand]
    private void ResetModRepairAttempt(ModItem? mod)
    {
        if (mod is null) return;
        Config.ResetModRepairAttempt(ModAutoRepairService.GetRepairKey(mod));
        mod.AutoRepairAttempts = 0;
        AutoRepairSummaryText = "Лічильник для \"" + mod.Name + "\" скинуто.";
        _ = _modService.SaveConfigAsync(Config);
    }

    [RelayCommand]
    private async Task AutoRepairMods()
    {
        if (IsAutoRepairRunning) return;
        IsAutoRepairRunning = true;
        AutoRepairSummaryText = "Аналізую BepInEx\\LogOutput.log та логи модів...";
        try
        {
            var report = await _modAutoRepairService.AnalyzeAndRepairAsync(Config, Mods.ToList(), _shutdown.Token);
            RefreshModRepairStatuses();
            await _modService.RefreshInstallationStateAsync(
                Mods, Config.ModsPath, Config.GamePath, _shutdown.Token,
                targetGameVersion: Config.TargetGameVersion);
            RebuildDerivedLists();
            AutoRepairSummaryText = "Авто-лікар: " + report.RepairedCount + " відновлено • " + report.ErrorCount +
                " помилок • " + report.BlockedCount + " зупинено після ліміту";
            StatusText = AutoRepairSummaryText;
            if (Config.NotifyModErrors && report.ErrorCount > 0)
                _ = ShowToastAsync(AutoRepairSummaryText, importantNotification: true);
        }
        catch (OperationCanceledException) { AutoRepairSummaryText = "Перевірку та відновлення скасовано."; }
        catch (Exception ex)
        {
            AutoRepairSummaryText = "Авто-лікар: помилка • " + ex.Message;
            StatusText = AutoRepairSummaryText;
            _ = ShowToastAsync(StatusText);
        }
        finally { IsAutoRepairRunning = false; }
    }

    [RelayCommand]
    private async Task ActivateCreatorKey()
    {
        var key = Config.CreatorKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
        {
            StatusText = "Введи ключ креатора.";
            _ = ShowToastAsync(StatusText);
            return;
        }

        try
        {
            // Do not impose a client-side key format: the verification service is authoritative.
            var verification = await CreatorService.VerifyKeyAsync(key, _shutdown.Token);
            if (verification.IsVerified)
            {
                Config.IsCreatorVerified = true;
                Config.CreatorDisplayName = string.IsNullOrWhiteSpace(verification.DisplayName)
                    ? "Creator"
                    : verification.DisplayName;
                Config.CreatorBadgeTitle = string.IsNullOrWhiteSpace(verification.BadgeTitle)
                    ? "Creator"
                    : verification.BadgeTitle;
                await _modService.SaveConfigAsync(Config);
                StatusText = "★ " + Config.CreatorDisplayName + " підтверджено. Creator Studio активовано.";
                _ = ShowToastAsync(StatusText);
                return;
            }

            Config.IsCreatorVerified = false;
            Config.CreatorDisplayName = string.Empty;
            Config.CreatorBadgeTitle = "Creator";
            await _modService.SaveConfigAsync(Config);
            StatusText = string.IsNullOrWhiteSpace(verification.Message)
                ? "Сервер не підтвердив ключ креатора."
                : verification.Message;
            _ = ShowToastAsync(StatusText);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            // The launcher is closing; do not overwrite the previously persisted state.
        }
        catch (Exception ex)
        {
            // Creator verification is authoritative on the server; no local/offline fallback is allowed.
            Config.IsCreatorVerified = false;
            Config.CreatorDisplayName = string.Empty;
            Config.CreatorBadgeTitle = "Creator";
            try { await _modService.SaveConfigAsync(Config); }
            catch { /* Preserve the original verification failure message. */ }
            StatusText = "Не вдалося завершити перевірку ключа: " + ex.Message;
            _ = ShowToastAsync(StatusText);
        }
    }

    [RelayCommand]
    private async Task ResetCreatorKey()
    {
        Config.CreatorKey = string.Empty;
        Config.IsCreatorVerified = false;
        Config.CreatorDisplayName = string.Empty;
        Config.CreatorBadgeTitle = "Creator";
        await _modService.SaveConfigAsync(Config);
        StatusText = "Ключ креатора скинуто. Потрібна повторна серверна активація.";
        _ = ShowToastAsync(StatusText);
    }

    [RelayCommand]
    private void OpenModDetails(ModItem? mod)
    {
        if (mod is not null)
            ModDetailsRequested?.Invoke(mod);
    }

    [RelayCommand] private void SelectCategory(string? key) => SelectedCategory = string.IsNullOrWhiteSpace(key) ? "All" : key;

    [RelayCommand] private void SelectGameVersion(string? key) => SelectedGameVersion = string.IsNullOrWhiteSpace(key) ? "All versions" : key;

    [RelayCommand]
    private void SelectCatalogStatus(string? key)
    {
        CatalogStatusFilter = key is "Installed" or "NotInstalled" ? key : "All";
    }

    [RelayCommand] private void SelectInstalledFilter(string? key) => InstalledFilter = string.IsNullOrWhiteSpace(key) ? "All" : key;

    [RelayCommand]
    private void ToggleCatalogFilters()
    {
        _isCatalogFiltersExpanded = !_isCatalogFiltersExpanded;
        OnPropertyChanged(nameof(IsCatalogFiltersVisible));
    }

    [RelayCommand] private void ShowHome() => SelectedSection = "Home";
    [RelayCommand] private void ShowCatalog() => SelectedSection = "Catalog";

    private bool CanRefreshCatalog() => !IsCatalogRefreshing && !_shutdown.IsCancellationRequested;

    partial void OnIsCatalogRefreshingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsCatalogRefreshEnabled));
        RefreshCatalogCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRefreshCatalog))]
    private async Task RefreshCatalogAsync()
    {
        IsCatalogRefreshing = true;
        try
        {
            await RefreshCatalogInBackgroundAsync();
        }
        finally
        {
            IsCatalogRefreshing = false;
        }
    }
    [RelayCommand] private void ShowInstalled() => SelectedSection = "Installed";
    [RelayCommand] private void ShowLogs() => SelectedSection = "Logs";
    [RelayCommand] private void ShowSettings() => SelectedSection = "Settings";

    [RelayCommand]
    private async Task CheckForLauncherUpdate()
    {
        IsCheckingLauncherUpdate = true;
        HasLauncherUpdate = false;
        _availableLauncherUpdate = null;
        LauncherUpdateStatus = Language == "en"
            ? "Checking the official GitHub release..."
            : "Перевіряю офіційний реліз GitHub...";

        try
        {
            var update = await _modService.CheckForLauncherUpdateAsync(_shutdown.Token);
            if (update.IsUpdateAvailable)
            {
                _availableLauncherUpdate = update;
                HasLauncherUpdate = true;
                LauncherUpdateStatus = Language == "en"
                    ? $"Available new version: {update.LatestVersion}"
                    : $"Доступна нова версія: {update.LatestVersion}";
            }
            else
            {
                LauncherUpdateStatus = Language == "en"
                    ? $"You are using the latest version ({update.CurrentVersion})."
                    : $"У тебе найновіша версія ({update.CurrentVersion}).";
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LauncherLogger.Error("Manual launcher update check failed.", ex);
            HasLauncherUpdate = false;
            LauncherUpdateStatus = Language == "en"
                ? $"Update check failed: {ex.Message}"
                : $"Не вдалося перевірити оновлення: {ex.Message}";
        }
        finally
        {
            IsCheckingLauncherUpdate = false;
            RebuildDashboardTiles();
        }
    }

    [RelayCommand]
    private async Task UpdateLauncherNow()
    {
        var update = _availableLauncherUpdate;
        if (update is null || !update.IsUpdateAvailable || IsDownloadingLauncherUpdate)
            return;

        IsDownloadingLauncherUpdate = true;
        HasStagedLauncherUpdate = false;
        IsLauncherUpdateProgressVisible = true;
        LauncherUpdateProgress = 0;
        LauncherUpdateProgressText = Language == "en" ? "Preparing update..." : "Готую оновлення...";
        ActiveDownloadName = $"HorizonLoader {update.LatestVersion}";
        ActiveDownloadStatus = Language == "en" ? "Preparing update..." : "Підготовка оновлення...";
        ActiveDownloadProgress = 0;
        ActiveDownloadProgressText = "0%";
        IsDownloadProgressIndeterminate = false;
        IsDownloadBarVisible = true;
        LauncherUpdateStatus = Language == "en"
            ? $"Downloading {update.LatestVersion}..."
            : $"Завантажую {update.LatestVersion}...";
        RebuildDashboardTiles();

        var progress = new Progress<ModService.LauncherUpdateProgress>(ReportLauncherUpdateProgress);

        try
        {
            var stagingDirectory = await _modService.DownloadAndStageLauncherUpdateAsync(
                update,
                _shutdown.Token,
                progress);

            var robocopyLog = _modService.StartRobocopyLauncherUpdate(stagingDirectory);
            HasLauncherUpdate = false;
            HasStagedLauncherUpdate = true;
            LauncherUpdateProgress = 100;
            LauncherUpdateProgressText = Language == "en"
                ? "100% • staged; copying files..."
                : "100% • підготовлено; копіюю файли...";
            ActiveDownloadProgress = 100;
            ActiveDownloadProgressText = "100%";
            ActiveDownloadStatus = Language == "en" ? "Staged • closing..." : "Підготовлено • закриваюсь...";
            LauncherUpdateStatus = Language == "en"
                ? $"Update is being installed. HorizonLoader will close and restart automatically.{Environment.NewLine}Log: {robocopyLog}"
                : $"Оновлення встановлюється. HorizonLoader закриється та автоматично запуститься знову.{Environment.NewLine}Журнал: {robocopyLog}";
            RebuildDashboardTiles();

            // The external updater waits for this process to exit, copies the new files,
            // starts HorizonLoader.exe with its installation directory as WorkingDirectory,
            // and removes its temporary script after the new process has started.
            Application.Current?.Shutdown();
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            IsLauncherUpdateProgressVisible = false;
            IsDownloadBarVisible = false;
            LauncherUpdateStatus = Language == "en"
                ? $"Launcher update failed: {ex.Message}"
                : $"Не вдалося оновити лаунчер: {ex.Message}";
            if (Config.NotifyNewVersion)
                _ = ShowToastAsync(LauncherUpdateStatus);
        }
        finally
        {
            IsDownloadingLauncherUpdate = false;
        }
    }

    private void ReportLauncherUpdateProgress(ModService.LauncherUpdateProgress update)
    {
        var percent = Math.Clamp(update.Percent, 0d, 100d);
        LauncherUpdateProgress = percent;
        LauncherUpdateProgressText = update.Status;
        ActiveDownloadProgress = percent;
        ActiveDownloadProgressText = $"{percent:0}%";
        ActiveDownloadStatus = update.Status;
        IsDownloadProgressIndeterminate = false;
        IsDownloadBarVisible = true;

        if (percent >= 100d || _lastDashboardUpdatePaint < 0d || Math.Abs(percent - _lastDashboardUpdatePaint) >= 2d)
        {
            _lastDashboardUpdatePaint = percent;
            RebuildDashboardTiles();
        }

        LauncherUpdateStatus = update.Status;
    }

    [RelayCommand]
    private async Task OpenLauncherUpdateFolder()
    {
        try
        {
            await _modService.OpenLauncherUpdateFolderAsync();
        }
        catch (Exception ex)
        {
            LauncherUpdateStatus = Language == "en"
                ? $"Could not open update folder: {ex.Message}"
                : $"Не вдалося відкрити папку оновлення: {ex.Message}";
            _ = ShowToastAsync(LauncherUpdateStatus);
        }
    }

    partial void OnIsCheckingLauncherUpdateChanged(bool value) =>
        OnPropertyChanged(nameof(IsLauncherUpdateActionEnabled));

    partial void OnIsDownloadingLauncherUpdateChanged(bool value) =>
        OnPropertyChanged(nameof(IsLauncherUpdateActionEnabled));

    [RelayCommand]
    private void ShareModPack()
    {
        try
        {
            var code = ModService.CreateModPackCode(Mods, Config.TargetGameVersion);
            Clipboard.SetText(code);
            ModPackCode = code;
            ModPackStatus = $"HLD-PACK скопійовано • {Mods.Count(mod => mod.IsInstalled && mod.IsEnabled)} увімкнених модів.";
        }
        catch (Exception ex) { ModPackStatus = $"Не вдалося створити збірку: {ex.Message}"; }
    }

    [RelayCommand]
    private async Task ImportModPack()
    {
        try
        {
            var code = string.IsNullOrWhiteSpace(ModPackCode) ? Clipboard.GetText() : ModPackCode.Trim();
            var pack = ModService.ParseModPackCode(code);
            var names = string.Join(", ", pack.Mods.Select(item => item.Name).Where(name => !string.IsNullOrWhiteSpace(name)));
            ModPackStatus = $"Збірка {pack.GameVersion}: {names}";

            foreach (var entry in pack.Mods)
            {
                var mod = Mods.FirstOrDefault(candidate =>
                    string.Equals(candidate.Id, entry.Id, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(entry.SourceUrl) &&
                     string.Equals(candidate.SourceUrl, entry.SourceUrl, StringComparison.OrdinalIgnoreCase)));

                if (mod is null)
                {
                    mod = new ModItem
                    {
                        Id = entry.Id, Name = entry.Name, Version = entry.Version,
                        SourceUrl = entry.SourceUrl, DownloadUrl = entry.DownloadUrl,
                        SupportedGameVersion = pack.GameVersion, Language = Language, CanInstall = true
                    };
                    Mods.Add(mod);
                }

                if (!mod.IsInstalled)
                    await Download(mod);
                if (mod.IsInstalled && !mod.IsEnabled)
                {
                    await _modService.SetModEnabledAsync(
                        mod, Config.ModsPath, Config.GamePath, true, _shutdown.Token,
                        targetGameVersion: Config.TargetGameVersion);
                    RememberInstalledMod(mod);
                }
            }

            RebuildDerivedLists();
            await _modService.SaveConfigAsync(Config);
            ModPackStatus = $"Збірку встановлено: {pack.Mods.Count} модів.";
        }
        catch (Exception ex)
        {
            ModPackStatus = $"Не вдалося завантажити збірку: {ex.Message}";
            _ = ShowToastAsync(ModPackStatus);
        }
    }

    [RelayCommand]
    private async Task OpenModsFolder()
    {
        try
        {
            await _modService.OpenModsFolderAsync(Config.ModsPath);
        }
        catch (Exception ex)
        {
            StatusText = Language == "en"
                ? $"Could not open mods folder: {ex.Message}"
                : $"Не вдалося відкрити папку модів: {ex.Message}";
            _ = ShowToastAsync(StatusText);
        }
    }

    [RelayCommand]
    private async Task LaunchGame()
    {
        try
        {
            if (!GameVersionDetector.IsGodot2026(Config.TargetGameVersion))
                _modService.EnsureBepInExConfiguration(Config.GamePath);
            await _modService.SaveConfigAsync(Config);

            var backupCreated = await _modService.BackupSavesAsync(_shutdown.Token);

            await _modService.LaunchGameAsync(
                Config.GamePath,
                Config.EnableUnityPerformanceMode,
                Config.LaunchParametersMode,
                Config.ManualLaunchArguments,
                Mods,
                AppConfig.IsLegacyGameVersion(Config.TargetGameVersion),
                Config.EnableInGameMenu,
                ct: _shutdown.Token,
                performanceProfile: Config.PerformanceProfile,
                config: Config);

            var launchStatus = backupCreated
                ? (Language == "en" ? "Save backup created • launching game" : "Бекап сейвів створено • запускаю гру")
                : (Language == "en" ? "No local saves found • launching game" : "Локальних сейвів не знайдено • запускаю гру");

            StatusText = string.IsNullOrWhiteSpace(_modService.LastLoaderPreparationWarning)
                ? launchStatus
                : launchStatus + " • " + _modService.LastLoaderPreparationWarning;

            if (!string.IsNullOrWhiteSpace(_modService.LastLoaderPreparationWarning))
                _ = ShowToastAsync(_modService.LastLoaderPreparationWarning);
        }
        catch (Exception ex)
        {
            StatusText = Language == "en" ? $"Launch failed • {ex.Message}" : $"Не вдалося запустити • {ex.Message}";
            _ = ShowToastAsync(StatusText);
        }
    }

    [RelayCommand]
    private async Task InstallHorizonCoreEngine()
    {
        if (string.IsNullOrWhiteSpace(Config.GamePath))
        {
            StatusText = Language == "en"
                ? "Set the The Long Drive game directory first."
                : "Спочатку вкажи папку The Long Drive.";
            _ = ShowToastAsync(StatusText);
            return;
        }

        try
        {
            await _modService.InstallHorizonCoreEngineAsync(
                Config.GamePath,
                Config.TargetGameVersion,
                _shutdown.Token);
            _modService.RefreshRuntimeStatus(Config);
            RebuildDashboardTiles();
            OnPropertyChanged(nameof(HorizonOnlinePresenceText));
            OnPropertyChanged(nameof(GameModeStatusText));

            StatusText = Language == "en"
                ? "HorizonCore Engine installed and ready."
                : "HorizonCore Engine встановлено та готовий до роботи.";
            _ = ShowToastAsync(StatusText);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusText = Language == "en"
                ? $"HorizonCore Engine installation failed • {ex.Message}"
                : $"Не вдалося встановити HorizonCore Engine • {ex.Message}";
            _ = ShowToastAsync(StatusText);
        }
    }

    [RelayCommand]
    private async Task OpenBackupFolder()
    {
        try
        {
            await _modService.OpenBackupFolderAsync();
        }
        catch (Exception ex)
        {
            StatusText = Language == "en"
                ? $"Could not open backup folder: {ex.Message}"
                : $"Не вдалося відкрити папку бекапів: {ex.Message}";
            _ = ShowToastAsync(StatusText);
        }
    }

    public async Task InstallModReleaseAsync(ModItem parent, ModRelease release)
    {
        if (parent is null || release is null || string.IsNullOrWhiteSpace(release.DownloadUrl))
            return;

        var selected = new ModItem
        {
            Id = parent.Id,
            Name = parent.Name,
            Version = release.Version,
            Author = parent.Author,
            Description = parent.Description,
            Category = parent.Category,
            ImageUrl = release.ImageUrl.Length > 0 ? release.ImageUrl : parent.ImageUrl,
            BannerUrl = parent.BannerUrl,
            DownloadUrl = release.DownloadUrl,
            FallbackUrl = release.FallbackUrl,
            FileName = release.FileName,
            InstallPath = parent.InstallPath,
            SupportedGameVersion = release.SupportedGameVersion.Length > 0 ? release.SupportedGameVersion : parent.SupportedGameVersion,
            FileSize = release.FileSize,
            SourceUrl = release.SourceUrl.Length > 0 ? release.SourceUrl : parent.SourceUrl,
            InstallMode = release.InstallMode.Length > 0 ? release.InstallMode : parent.InstallMode,
            Compatibility = release.Compatibility.Length > 0 ? release.Compatibility : parent.Compatibility,
            CanInstall = true,
            Language = Language
        };

        await DownloadCommand.ExecuteAsync(selected);
        if (selected.IsInstalled)
        {
            parent.Version = release.Version;
            parent.FileSize = release.FileSize;
            parent.DownloadUrl = release.DownloadUrl;
            parent.FileName = release.FileName;
            parent.SupportedGameVersion = selected.SupportedGameVersion;
            parent.InstallMode = selected.InstallMode;
            parent.Compatibility = selected.Compatibility;
            ApplyInstalledModMetadata(parent);
            RebuildDerivedLists();
        }
    }

    [RelayCommand]
    private async Task Download(ModItem? mod)
    {
        if (mod is null || mod.IsExternalInstallOnly)
            return;

        if (!mod.CanInstall)
        {
            StatusText = $"Install blocked • {mod.CompatibilityStatus}";
            _ = ShowToastAsync($"Install blocked: {mod.Name} has no .dll/.zip release asset.");
            return;
        }

        if (!AppConfig.IsLegacyGameVersion(Config.TargetGameVersion) &&
            AppConfig.IsLegacyGameVersion(mod.SupportedGameVersion))
        {
            CompatibilityWarningText =
                $"“{mod.Name}” is marked {AppConfig.LegacyBuild}. " +
                $"The selected target is {AppConfig.CurrentTestBuild}; " +
                "the engine and file layout changed, so this legacy package is blocked for the current target. " +
                "Choose a mod explicitly verified for the current 2024 test build.";

            IsCompatibilityWarningVisible = true;
            return;
        }

        if (!_downloadOperationGate.Wait(0))
        {
            StatusText = Language == "en"
                ? "Another mod download is already running."
                : "Інше завантаження мода вже виконується.";
            _ = ShowToastAsync(StatusText);
            return;
        }

        BeginDownloadTracking(mod);
        try
        {
            await _modService.DownloadModAsync(
                mod, Config.ModsPath, Config.GamePath, _shutdown.Token,
                allowLegacy: AppConfig.IsLegacyGameVersion(Config.TargetGameVersion),
                targetGameVersion: Config.TargetGameVersion);

            RebuildDerivedLists();
            RememberInstalledMod(mod);
            await _modService.SaveConfigAsync(Config);
            StatusText = $"Installed • {mod.Name}";
            if (Config.NotifyModInstallComplete)
                _ = ShowToastAsync($"Installed {mod.Name}", importantNotification: true);
        }
        catch (Exception ex)
        {
            StatusText = $"Install failed • {ex.Message}";
            _ = ShowToastAsync($"Install failed: {ex.Message}");
        }
        finally
        {
            EndDownloadTracking();
            _downloadOperationGate.Release();
        }
    }

    [RelayCommand]
    private async Task AddModFromUrl()
    {
        var url = CustomModUrl.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            StatusText = "Paste a GitHub release or direct .dll/.zip URL first";
            return;
        }

        if (!_downloadOperationGate.Wait(0))
        {
            StatusText = Language == "en"
                ? "Another mod download is already running."
                : "Інше завантаження мода вже виконується.";
            _ = ShowToastAsync(StatusText);
            return;
        }

        BeginDownloadTracking(null, Language == "en" ? "Preparing URL download..." : "Підготовка завантаження за URL...");
        try
        {
            var mod = await _modService.AddModFromUrlAsync(
                url,
                Config.ModsPath,
                Config.GamePath,
                _shutdown.Token,
                resolvedMod =>
                {
                    resolvedMod.Language = Language;
                    BeginDownloadTracking(resolvedMod);
                },
                targetGameVersion: Config.TargetGameVersion);
            Mods.Add(mod);
            CustomModUrl = string.Empty;
            RebuildDerivedLists();

            if (mod.IsExternalInstallOnly)
            {
                StatusText = Language == "en"
                    ? "Nexus Mods page added to the catalog"
                    : "Сторінку Nexus Mods додано до каталогу";
                _ = ShowToastAsync(StatusText);
                return;
            }

            RememberInstalledMod(mod);
            await _modService.SaveConfigAsync(Config);
            StatusText = $"Installed • {mod.Name}";
            if (Config.NotifyModInstallComplete)
                _ = ShowToastAsync($"Installed {mod.Name}", importantNotification: true);
        }
        catch (Exception ex)
        {
            StatusText = $"URL install failed • {ex.Message}";
            _ = ShowToastAsync($"URL install failed: {ex.Message}");
        }
        finally
        {
            EndDownloadTracking();
            _downloadOperationGate.Release();
        }
    }

    [RelayCommand]
    private async Task Remove(ModItem? mod)
    {
        if (mod is null)
            return;

        if (!Config.FastModDelete)
        {
            var answer = MessageBox.Show(
                $"Видалити мод «{mod.Name}»? Файли мода буде видалено.",
                "HorizonLoader", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;
        }

        try
        {
            await _modService.RemoveModAsync(
                mod, Config.ModsPath, Config.GamePath, _shutdown.Token,
                targetGameVersion: Config.TargetGameVersion);

            RebuildDerivedLists();
            Config.InstalledModsMeta.Remove(mod.Id);
            await _modService.SaveConfigAsync(Config);
            StatusText = $"Removed • {mod.Name}";
            _ = ShowToastAsync($"Removed {mod.Name}");
        }
        catch (Exception ex)
        {
            StatusText = $"Remove failed • {ex.Message}";
            _ = ShowToastAsync($"Remove failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task UpdateToastMod()
    {
        var mod = ToastUpdateMod;
        if (mod is null)
            return;

        try
        {
            await Download(mod);
            ToastUpdateMod = null;
            IsUpdateToastVisible = false;
            await _modService.SaveConfigAsync(Config);
        }
        catch
        {
            // Download already reports the failure in the normal toast.
        }
    }

    private async Task CheckForModUpdatesAsync()
    {
        if (Mods.Count == 0)
            return;

        var changed = false;
        foreach (var mod in Mods.Where(m => m.IsInstalled))
        {
            if (!Config.InstalledModsMeta.TryGetValue(mod.Id, out var meta))
            {
                Config.InstalledModsMeta[mod.Id] = new InstalledModMeta
                {
                    Version = mod.Version,
                    UpdatedAt = mod.LastUpdated
                };
                changed = true;
                continue;
            }

            if (!IsNewerModVersion(mod, meta))
                continue;

            ToastUpdateMod = mod;
            IsUpdateToastVisible = true;
            OnPropertyChanged(nameof(UpdateToastText));
            break;
        }

        if (changed)
            await _modService.SaveConfigAsync(Config);
    }

    private static bool IsNewerModVersion(ModItem mod, InstalledModMeta meta)
    {
        if (!string.Equals(mod.Version, meta.Version, StringComparison.OrdinalIgnoreCase))
        {
            var current = NormalizeVersion(mod.Version);
            var installed = NormalizeVersion(meta.Version);
            if (current is not null && installed is not null)
                return current > installed;

            return !string.Equals(mod.Version, meta.Version, StringComparison.OrdinalIgnoreCase);
        }

        return mod.LastUpdated.HasValue &&
               meta.UpdatedAt.HasValue &&
               mod.LastUpdated.Value > meta.UpdatedAt.Value;
    }

    private static Version? NormalizeVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = value.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        return Version.TryParse(text, out var version) ? version : null;
    }

    private void RememberInstalledMod(ModItem mod)
    {
        Config.InstalledModsMeta[mod.Id] = new InstalledModMeta
        {
            Version = mod.Version,
            UpdatedAt = mod.LastUpdated,
            InstallPath = mod.InstallPath ?? string.Empty,
            IsEnabled = mod.IsEnabled
        };
    }

    private void ApplyInstalledModMetadata(ModItem mod)
    {
        if (mod is null ||
            !Config.InstalledModsMeta.TryGetValue(mod.Id, out var metadata) ||
            metadata is null)
            return;

        if (!string.IsNullOrWhiteSpace(metadata.InstallPath))
            mod.InstallPath = metadata.InstallPath;

        mod.IsEnabled = metadata.IsEnabled;
    }

    [RelayCommand]
    private async Task ToggleMod(ModItem? mod)
    {
        if (mod is null || !mod.IsInstalled)
            return;

        var requestedEnabled = mod.IsEnabled;
        try
        {
            await _modService.SetModEnabledAsync(
                mod, Config.ModsPath, Config.GamePath, requestedEnabled, _shutdown.Token,
                targetGameVersion: Config.TargetGameVersion);

            // Refresh existing records too: the active/disabled path changed on disk.
            RememberInstalledMod(mod);
            await _modService.SaveConfigAsync(Config);
            RebuildDerivedLists();

            var restartHint = Language == "en"
                ? "Changes take effect after restarting the game."
                : "Зміни набудуть чинності після перезапуску гри";
            StatusText = (requestedEnabled ? $"Enabled • {mod.Name}" : $"Disabled • {mod.Name}") +
                " • " + restartHint;
            _ = ShowToastAsync(StatusText);
        }
        catch (Exception ex)
        {
            try
            {
                await _modService.RefreshInstallationStateAsync(
                    Mods, Config.ModsPath, Config.GamePath, _shutdown.Token,
                    targetGameVersion: Config.TargetGameVersion);
                RebuildDerivedLists();
            }
            catch { }

            StatusText = ex.Message;
            _ = ShowToastAsync($"Toggle failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task VerifyIntegrity()
    {
        if (IsIntegrityCheckRunning)
            return;

        IsIntegrityCheckRunning = true;
        IntegrityResults.Clear();
        IntegritySummaryText = Language == "en"
            ? "Checking HorizonLoader, game core and enabled mods…"
            : "Перевіряю HorizonLoader, ядро гри та увімкнені моди…";

        try
        {
            var report = await _integrityCheckService.VerifyAndRepairAsync(
                Config,
                Mods.ToList(),
                _shutdown.Token);

            var autoRepairReport = await _modAutoRepairService.AnalyzeAndRepairAsync(
                Config,
                Mods.ToList(),
                _shutdown.Token);
            RefreshModRepairStatuses();

            foreach (var item in report.Items)
                IntegrityResults.Add(item);

            IntegritySummaryText = Language == "en"
                ? $"Done • {report.OkCount} OK • {report.RestoredCount} repaired • {report.ErrorCount} errors"
                : $"Готово • {report.OkCount} OK • {report.RestoredCount} відновлено • {report.ErrorCount} помилок";

            StatusText = report.Succeeded
                ? (report.RestoredCount > 0
                    ? $"Перевірка завершена • відновлено {report.RestoredCount}"
                    : "Перевірка завершена • помилок не знайдено")
                : $"Перевірка завершена • помилок: {report.ErrorCount}";

            try
            {
                await _modService.RefreshInstallationStateAsync(
                    Mods,
                    Config.ModsPath,
                    Config.GamePath,
                    _shutdown.Token,
                    targetGameVersion: Config.TargetGameVersion);
                RebuildDerivedLists();
            }
            catch
            {
            }

            _ = ShowToastAsync(StatusText);
        }
        catch (OperationCanceledException)
        {
            IntegritySummaryText = Language == "en"
                ? "Integrity check was cancelled."
                : "Перевірку цілісності скасовано.";
        }
        catch (Exception ex)
        {
            IntegritySummaryText = Language == "en"
                ? $"Integrity check failed • {ex.Message}"
                : $"Перевірка цілісності завершилась помилкою • {ex.Message}";
            StatusText = IntegritySummaryText;
            _ = ShowToastAsync(StatusText);
        }
        finally
        {
            IsIntegrityCheckRunning = false;
        }
    }

    [RelayCommand]
    private async Task SaveSettings()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(Config.CatalogUrl) ||
                Config.CatalogUrl.Contains("HorizonLoader-", StringComparison.OrdinalIgnoreCase))
            {
                Config.CatalogUrl = AppConfig.DefaultCatalogUrl;
            }

            if (!string.Equals(_lastDetectedGamePath, Config.GamePath, StringComparison.OrdinalIgnoreCase))
                await DetectConfiguredGameBranchAsync(Config.GamePath, debounce: false);
            SyncModsPathWithGameTarget(force: true);
            OnPropertyChanged(nameof(InstalledGameBranchText));

            await Task.Run(() => Directory.CreateDirectory(Config.ModsPath), _shutdown.Token);

            _modService.RefreshRuntimeStatus(Config);
            _modService.EnsureBepInExConfiguration(Config.GamePath);

            if (Config.EnableInGameMenu && _modService.DetectModLoader(Config.GamePath).IsBepInEx)
                await _modService.InstallCompanionAsync(Config.GamePath, _shutdown.Token);
            else if (!Config.EnableInGameMenu && !string.IsNullOrWhiteSpace(Config.GamePath))
                await _modService.RemoveCompanionAsync(Config.GamePath, _shutdown.Token);

            await _modService.SaveConfigAsync(Config);

            await _modService.RefreshInstallationStateAsync(
                Mods, Config.ModsPath, Config.GamePath, _shutdown.Token,
                targetGameVersion: Config.TargetGameVersion);

            RebuildDerivedLists();

            StatusText = "Settings saved";
            _ = ShowToastAsync("Settings saved");
        }
        catch (Exception ex)
        {
            StatusText = $"Save failed • {ex.Message}";
            _ = ShowToastAsync($"Save failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task AutoDetectGame()
    {
        Config.GamePath = await Task.Run(ModService.FindGamePath, _shutdown.Token);
        if (string.IsNullOrWhiteSpace(Config.GamePath))
        {
            InstalledGameBranch = string.Empty;
            Config.TargetGameVersion = AppConfig.CurrentTestBuild;
            StatusText = Language == "en"
                ? "Steam game folder not found in the default or configured Steam libraries."
                : "Папку гри не знайдено у стандартній або додаткових бібліотеках Steam.";
            _ = ShowToastAsync(StatusText);
            return;
        }

        try
        {
            await DetectConfiguredGameBranchAsync(Config.GamePath, debounce: false);
            await Task.Run(() => Directory.CreateDirectory(Config.ModsPath), _shutdown.Token);
            await _modService.SaveConfigAsync(Config);
            _modService.RefreshRuntimeStatus(Config);
            StatusText = Language == "en"
                ? $"The Long Drive detected and saved • {Config.ModLoaderStatus}"
                : $"The Long Drive знайдено й шлях збережено • {Config.ModLoaderStatus}";
        }
        catch (Exception ex)
        {
            StatusText = Language == "en"
                ? $"Game detected, but the path could not be saved: {ex.Message}"
                : $"Гру знайдено, але шлях не вдалося зберегти: {ex.Message}";
        }

        _ = ShowToastAsync(StatusText);
    }

    private async Task DetectConfiguredGameBranchAsync(string gamePath, bool debounce = true)
    {
        var generation = Interlocked.Increment(ref _gameBranchDetectionGeneration);
        _gameBranchDetectionCts?.Cancel();
        _gameBranchDetectionCts?.Dispose();

        using var detectionCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _gameBranchDetectionCts = detectionCts;
        var token = detectionCts.Token;

        try
        {
            // GamePath is bound with UpdateSourceTrigger=PropertyChanged. Debounce
            // typing so only the final path starts a binary metadata scan.
            if (debounce)
                await Task.Delay(TimeSpan.FromMilliseconds(350), token);
            var detection = await Task.Run(() =>
            {
                var branch = _modService.DetectInstalledGameBranch(gamePath);
                var hasBepInEx = !string.IsNullOrWhiteSpace(gamePath) &&
                                  ModService.HasBepInExInstallation(gamePath);
                return (Branch: branch, HasBepInEx: hasBepInEx);
            }, token);
            var detected = detection.Branch;

            if (token.IsCancellationRequested ||
                generation != Volatile.Read(ref _gameBranchDetectionGeneration) ||
                !string.Equals(Config.GamePath, gamePath, StringComparison.OrdinalIgnoreCase))
                return;

            InstalledGameBranch = detected;
            _lastDetectedGamePath = gamePath;
            Config.TargetGameVersion = !string.IsNullOrWhiteSpace(detected)
                ? detected
                : detection.HasBepInEx
                    ? AppConfig.CurrentTestBuild
                    : AppConfig.LegacyBuild;

            SyncModsPathWithGameTarget(force: true);
            OnPropertyChanged(nameof(InstalledGameBranchText));
            OnPropertyChanged(nameof(GameModeStatusText));
            ModsView.Refresh();
            RebuildCatalogRows();
            await _modService.SaveConfigAsync(Config);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusText = Language == "en"
                ? $"Automatic game version detection failed: {ex.Message}"
                : $"Не вдалося автоматично визначити версію гри: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_gameBranchDetectionCts, detectionCts))
                _gameBranchDetectionCts = null;
        }
    }

    private void SyncModsPathWithGameTarget(bool force = false)
    {
        if (string.IsNullOrWhiteSpace(Config.GamePath))
            return;

        // The detected game build is authoritative. Loader files are used only
        // as a fallback when no Unity/Steam build metadata was available.
        var desired = GameVersionDetector.IsGodot2026(Config.TargetGameVersion)
            ? GodotModManager.ResolveModsPath(Config.GamePath)
            : AppConfig.IsCurrentTestGameVersion(Config.TargetGameVersion)
                ? Path.Combine(Config.GamePath, "BepInEx", "plugins")
                : AppConfig.DocumentsModsPath;

        if (force || !string.Equals(Config.ModsPath, desired, StringComparison.OrdinalIgnoreCase))
            Config.ModsPath = desired;
    }

    [RelayCommand]
    private async Task ClearGameCache()
    {
        var answer = MessageBox.Show(
            Language == "en"
                ? "Clear DirectX/Unity cache and game logs? Temporary game files will be deleted and recreated as needed."
                : "Очистити кеш DirectX / Unity та логи гри? Тимчасові файли буде видалено й створено знову за потреби.",
            "HorizonLoader", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            var removed = await _modService.ClearGameTemporaryCacheAsync(
                Config.GamePath, _shutdown.Token);
            StatusText = Language == "en"
                ? $"Game cache cleaned • {removed} files removed"
                : $"Кеш гри очищено • видалено файлів: {removed}";
            _ = ShowToastAsync(StatusText);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StatusText = ex.Message;
            _ = ShowToastAsync(StatusText);
        }
    }

    [RelayCommand]
    private async Task ClearCache()
    {
        var answer = MessageBox.Show(
            Language == "en"
                ? "Clear the image cache? Cached files will be deleted."
                : "Очистити кеш зображень? Файли кешу буде видалено.",
            "HorizonLoader",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        await _imageCache.ClearCacheAsync();
        Config.CacheSizeBytes = 0;
        StatusText = Language == "en" ? "Image cache cleared" : "Кеш зображень очищено";
        _ = ShowToastAsync(StatusText);
    }

    [RelayCommand]
    private void DismissCompatibilityWarning()
    {
        IsCompatibilityWarningVisible = false;
        CompatibilityWarningText = string.Empty;
    }

    private void BeginDownloadTracking(ModItem? mod, string? fallbackName = null)
    {
        if (_trackedDownloadMod is not null)
            _trackedDownloadMod.PropertyChanged -= TrackedDownload_PropertyChanged;

        _trackedDownloadMod = mod;
        if (_trackedDownloadMod is not null)
            _trackedDownloadMod.PropertyChanged += TrackedDownload_PropertyChanged;

        IsDownloadBarVisible = true;
        ActiveDownloadName = mod?.Name ??
            fallbackName ??
            (Language == "en" ? "Preparing download..." : "Підготовка завантаження...");
        ActiveDownloadProgress = mod?.DownloadProgress ?? 0;
        IsDownloadProgressIndeterminate = mod is null || !mod.HasKnownDownloadSize;
        ActiveDownloadProgressText = mod?.HasKnownDownloadSize == true
            ? $"{mod.DownloadProgress:0}%"
            : "—";
        ActiveDownloadStatus = string.IsNullOrWhiteSpace(mod?.DownloadStatus)
            ? (Language == "en" ? "Preparing..." : "Підготовка...")
            : mod.DownloadStatus;
    }

    private void TrackedDownload_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ModItem mod || !ReferenceEquals(mod, _trackedDownloadMod))
            return;

        void Update()
        {
            if (!ReferenceEquals(mod, _trackedDownloadMod))
                return;

            if (e.PropertyName is null ||
                e.PropertyName == nameof(ModItem.Name))
                ActiveDownloadName = mod.Name;

            if (e.PropertyName is null ||
                e.PropertyName == nameof(ModItem.DownloadProgress) ||
                e.PropertyName == nameof(ModItem.HasKnownDownloadSize))
            {
                ActiveDownloadProgress = Math.Clamp(mod.DownloadProgress, 0, 100);
                IsDownloadProgressIndeterminate = !mod.HasKnownDownloadSize;
                ActiveDownloadProgressText = mod.HasKnownDownloadSize
                    ? $"{mod.DownloadProgress:0}%"
                    : "—";
            }

            if (e.PropertyName is null ||
                e.PropertyName == nameof(ModItem.DownloadStatus))
                ActiveDownloadStatus = mod.DownloadStatus;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            Update();
        else
            _ = dispatcher.InvokeAsync(Update);
    }

    private void EndDownloadTracking()
    {
        if (_trackedDownloadMod is not null)
            _trackedDownloadMod.PropertyChanged -= TrackedDownload_PropertyChanged;

        _trackedDownloadMod = null;
        IsDownloadBarVisible = false;
        ActiveDownloadName = string.Empty;
        ActiveDownloadStatus = string.Empty;
        ActiveDownloadProgress = 0;
        ActiveDownloadProgressText = string.Empty;
        IsDownloadProgressIndeterminate = false;
    }

    public async Task<BitmapSource?> GetImageAsync(string url, int decodePixelWidth = 360, CancellationToken? cancellationToken = null) =>
        await _imageCache.GetImageAsync(url, decodePixelWidth, cancellationToken ?? _shutdown.Token);

    public void LeaveOnlineNow() => _onlinePresence?.LeaveNow();

    public async Task RefreshSteamPlayersInBackgroundAsync()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            try
            {
                var count = await _modService.GetCurrentSteamPlayersAsync(_shutdown.Token);
                await Application.Current.Dispatcher.InvokeAsync(() => SteamPlayers = count);
            }
            catch (OperationCanceledException) { break; }
            catch { }

            try { await Task.Delay(TimeSpan.FromSeconds(60), _shutdown.Token); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task CheckForLauncherUpdateInBackgroundAsync(bool force = false)
    {
        if (!force && !Config.AutoCheckForUpdates) return;
        try
        {
            var update = await _modService.CheckForLauncherUpdateAsync(_shutdown.Token);
            if (!update.IsUpdateAvailable) return;
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                _availableLauncherUpdate = update;
                HasLauncherUpdate = true;
                LauncherUpdateStatus = Language == "en"
                    ? $"Available new version: {update.LatestVersion}"
                    : $"Доступний новий реліз: {update.LatestVersion}";
                RebuildDashboardTiles();
                if (Config.NotificationsEnabled && Config.NotifyNewVersion)
                    _ = ShowToastAsync(LauncherUpdateStatus, importantNotification: true);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LauncherLogger.Warning("Background launcher update check failed.", ex);
        }
    }

    public Task<string> GetModReadmeTextAsync(ModItem mod, CancellationToken ct = default, bool translateToUkrainian = false) =>
        _modService.GetModReadmeTextAsync(mod, ct, translateToUkrainian);

    public Task<string> ResolveModBannerUrlAsync(ModItem mod, CancellationToken ct = default) =>
        _modService.ResolveModBannerUrlAsync(mod, ct);

    public Task<string> GetModYouTubeUrlAsync(ModItem mod, CancellationToken ct = default) =>
        _modService.GetModYouTubeUrlAsync(mod, ct);

    public Task<string> TranslateToUkrainianAsync(string text, CancellationToken ct = default) =>
        _modService.TranslateToUkrainianAsync(text, ct);

    public void MarkSettingsChange() => _lastSettingsChangeUtc = DateTime.UtcNow;

    private async Task ShowToastAsync(string message, bool importantNotification = false)
    {
        if (!Config.NotificationsEnabled)
            return;

        var settingsQuietWindow = Config.QuietModeOnSettingsChanges &&
            DateTime.UtcNow - _lastSettingsChangeUtc < TimeSpan.FromMilliseconds(1400);
        if (importantNotification && Config.NotificationSound && !settingsQuietWindow)
            NotificationSoundService.Play(Config.CustomNotificationSoundPath);

        ToastText = message;
        IsToastVisible = true;

        try
        {
            await Task.Delay(2800, _shutdown.Token);
        }
        catch (OperationCanceledException)
        {
        }

        if (!_shutdown.IsCancellationRequested)
            IsToastVisible = false;
    }

    private void OnlinePresence_StatusChanged()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            OnPropertyChanged(nameof(HorizonOnlinePresenceText));
            OnPropertyChanged(nameof(HorizonOnlineCompactText));
            OnPropertyChanged(nameof(GameModeStatusText));
            return;
        }

        if (!dispatcher.HasShutdownStarted)
        {
            _ = dispatcher.BeginInvoke(new Action(() =>
            {
                OnPropertyChanged(nameof(HorizonOnlinePresenceText));
                OnPropertyChanged(nameof(HorizonOnlineCompactText));
                OnPropertyChanged(nameof(GameModeStatusText));
            }));
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _gameBranchDetectionCts?.Cancel();
        _gameBranchDetectionCts?.Dispose();
        _gameBranchDetectionCts = null;
        _catalogSearchDebounceTimer.Stop();
        // Do not overwrite a valid profile with constructor defaults when the app
        // is closed before background configuration loading has finished.
        if (_configLoaded)
            PersistConfigChange();
        _shutdown.Cancel();
        if (_onlinePresence is not null)
        {
            _onlinePresence.StatusChanged -= OnlinePresence_StatusChanged;
            _onlinePresence.Dispose();
            _onlinePresence = null;
        }
    }

    public sealed class DashboardTile
    {
        public string Id { get; }
        public string Title { get; }
        public string Value { get; }
        public string Description { get; }
        public string PrimaryActionText { get; }
        public string PrimaryActionId { get; }
        public string SecondaryActionText { get; }
        public string SecondaryActionId { get; }
        public bool IsCustom { get; }
        public int WidthUnits { get; }
        public double Width => WidthUnits switch
        {
            3 => 966d,
            2 => 648d,
            _ => 330d
        };

        public DashboardTile(
            string id,
            string title,
            string value,
            string description,
            string primaryActionText,
            string primaryActionId,
            string secondaryActionText,
            string secondaryActionId,
            bool isCustom,
            int widthUnits)
        {
            Id = id;
            Title = title;
            Value = value;
            Description = description;
            PrimaryActionText = primaryActionText;
            PrimaryActionId = primaryActionId;
            SecondaryActionText = secondaryActionText;
            SecondaryActionId = secondaryActionId;
            IsCustom = isCustom;
            WidthUnits = Math.Clamp(widthUnits, 1, 3);
        }
    }
    private sealed class VerifiedModRecord
    {
        public string Guid { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public DateTimeOffset VerifiedAtUtc { get; set; }
    }
}