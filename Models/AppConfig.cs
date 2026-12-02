using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace HorizonLoader.Models;

public sealed class InstalledModMeta
{
    public string Version { get; set; } = string.Empty;
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class AppConfig : INotifyPropertyChanged
{
    public const string CurrentTestBuild = "V2024.11.26b_test";
    public const string LegacyBuild = "2023 Legacy";
    public const string DefaultCatalogUrl = "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/catalog.json";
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
    private string _language = "UA";
    private string _gitHubToken = string.Empty;
    private bool _enableUnityPerformanceMode;
    private bool _optimizeBepInExLogging;
    private bool _hasOriginalBepInExDiskLogLevels;
    private string _originalBepInExDiskLogLevels = string.Empty;
    private string _accentColor = "#F59E0B";
    private bool _tileDashboardMode;
    private List<string> _dashboardTileOrder = new()
    {
        "GameStatus", "InstalledMods", "Catalog", "BepInEx", "FpsBoost", "Updates"
    };

    public string ModsPath { get => _modsPath; set => Set(ref _modsPath, value ?? string.Empty); }
    public string GamePath { get => _gamePath; set => Set(ref _gamePath, value ?? string.Empty); }
    public string CatalogUrl { get => _catalogUrl; set => Set(ref _catalogUrl, value ?? string.Empty); }
    public bool UseOnlineCatalog { get => _useOnlineCatalog; set => Set(ref _useOnlineCatalog, value); }
    public bool AutoCheckForUpdates { get => _autoCheckForUpdates; set => Set(ref _autoCheckForUpdates, value); }
    public bool EnableInGameMenu { get => _enableInGameMenu; set => Set(ref _enableInGameMenu, value); }
    public string Language { get => _language; set => Set(ref _language, string.Equals(value, "EN", StringComparison.OrdinalIgnoreCase) ? "EN" : "UA"); }
    public string GitHubToken { get => _gitHubToken; set => Set(ref _gitHubToken, value ?? string.Empty); }
    public bool EnableUnityPerformanceMode { get => _enableUnityPerformanceMode; set => Set(ref _enableUnityPerformanceMode, value); }
    public bool OptimizeBepInExLogging { get => _optimizeBepInExLogging; set => Set(ref _optimizeBepInExLogging, value); }
    public bool HasOriginalBepInExDiskLogLevels { get => _hasOriginalBepInExDiskLogLevels; set => Set(ref _hasOriginalBepInExDiskLogLevels, value); }
    public string OriginalBepInExDiskLogLevels { get => _originalBepInExDiskLogLevels; set => Set(ref _originalBepInExDiskLogLevels, value ?? string.Empty); }
    public string AccentColor { get => _accentColor; set => Set(ref _accentColor, NormalizeAccent(value)); }
    public bool TileDashboardMode { get => _tileDashboardMode; set => Set(ref _tileDashboardMode, value); }
    public List<string> DashboardTileOrder { get => _dashboardTileOrder; set => _dashboardTileOrder = value ?? new List<string>(); }

    public Dictionary<string, InstalledModMeta> InstalledModsMeta { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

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
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HorizonLoader");

    public static string ConfigPath => Path.Combine(AppDirectory, "config.json");
    public static string CacheDirectory => Path.Combine(AppDirectory, "cache");

    public static string DocumentsModsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TheLongDrive", "Mods");

    public event PropertyChangedEventHandler? PropertyChanged;

    private static string NormalizeAccent(string? value)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "#F59E0B", "#10B981", "#3B82F6", "#8B5CF6", "#EC4899"
        };
        return value is not null && allowed.Contains(value) ? value.ToUpperInvariant() : "#F59E0B";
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