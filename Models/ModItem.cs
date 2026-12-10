using CommunityToolkit.Mvvm.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using HorizonLoader.Models;

namespace HorizonLoader.Models;

public partial class ModItem : ObservableObject
{
    [ObservableProperty] private string id = string.Empty;
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string version = string.Empty;
    [ObservableProperty] private string author = string.Empty;
    [ObservableProperty] private string description = string.Empty;
    [ObservableProperty] private string category = string.Empty;
    [ObservableProperty] private string imageUrl = string.Empty;
    [ObservableProperty] private string bannerUrl = string.Empty;
    [ObservableProperty] private string downloadUrl = string.Empty;
    [ObservableProperty] private string fallbackUrl = string.Empty;
    [ObservableProperty] private string fileName = string.Empty;
    [ObservableProperty] private string installPath = string.Empty;
    [ObservableProperty] private string supportedGameVersion = AppConfig.CurrentTestBuild;
    [ObservableProperty] private long fileSize;
    [ObservableProperty] private string sourceUrl = string.Empty;
    [ObservableProperty] private string installMode = "Plugin";
    [ObservableProperty] private string compatibility = string.Empty;
    [ObservableProperty] private List<ModRelease> releases = [];
    [ObservableProperty] private List<string> screenshots = [];
    [ObservableProperty] private List<string> modelUrls = [];
    [ObservableProperty] private JsonElement tags = JsonDocument.Parse("[]").RootElement.Clone();
    [ObservableProperty] private bool isLiveDiscovery;
    [ObservableProperty] private bool isVerifiedCompatibility;
    [ObservableProperty] private bool isInstalled;
    [ObservableProperty] private bool isLocalOnly;
    [ObservableProperty] private bool isEnabled;
    [ObservableProperty] private bool isDownloading;
    [ObservableProperty] private double downloadProgress;
    [ObservableProperty] private double downloadSpeedBytesPerSecond;
    [property: JsonIgnore]
    [ObservableProperty] private string downloadStatus = string.Empty;
    [property: JsonIgnore]
    [ObservableProperty] private bool hasKnownDownloadSize;
    [ObservableProperty] private string language = "UA";
    [ObservableProperty] private int stars;
    [ObservableProperty] private DateTimeOffset? lastUpdated;
    [ObservableProperty] private string compatibilityStatus = "Немає файлів релізу";
    [ObservableProperty] private string compatibilityStatusKind = "Missing";
    [ObservableProperty] private bool canInstall = true;
    [ObservableProperty] private bool isVerifiedInGame;
    [ObservableProperty] private bool isFreshRelease;

    [JsonIgnore]
    private int _autoRepairAttempts;

    [JsonIgnore]
    public int AutoRepairAttempts
    {
        get => _autoRepairAttempts;
        set
        {
            var normalized = Math.Clamp(value, 0, 2);
            if (_autoRepairAttempts == normalized)
                return;
            _autoRepairAttempts = normalized;
            OnPropertyChanged(nameof(AutoRepairAttempts));
            OnPropertyChanged(nameof(IsAutoRepairBlocked));
            OnPropertyChanged(nameof(AutoRepairStatusText));
        }
    }

    [JsonIgnore]
    public bool IsAutoRepairBlocked => AutoRepairAttempts >= 2;

    [JsonIgnore]
    public string AutoRepairStatusText =>
        AutoRepairAttempts >= 2
            ? "Не вдалося відновити (можливо, для іншої версії гри)"
            : AutoRepairAttempts == 1
                ? "Авто-лікар: виконано спробу 1/2"
                : string.Empty;

    public string VerifiedBadgeText => Language == "EN" ? "Working (Verified)" : "Робочий (Перевірено)";
    public string FreshReleaseText => Language == "EN" ? "Fresh release" : "Свіжий реліз";

    [JsonIgnore]
    public bool RequiresAmt => (Description ?? string.Empty)
        .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
        .Any(line => line.TrimStart().StartsWith("!!", StringComparison.Ordinal));

    [JsonIgnore]
    public string CardDescription => string.Join(
        Environment.NewLine,
        (Description ?? string.Empty)
            .Split(new[] { '\r', '\n' })
            .Where(line => !line.TrimStart().StartsWith("!!", StringComparison.Ordinal))
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line)));

    public string FileSizeText => FileSize <= 0
        ? (Language == "EN" ? "Size unknown" : "Розмір невідомий")
        : FileSize < 1024 * 1024
            ? $"{FileSize / 1024d:0.0} KB"
            : $"{FileSize / 1024d / 1024d:0.0} MB";

    public string DownloadProgressText =>
        DownloadProgress <= 0 ? (Language == "EN" ? "Install" : "Встановити") : $"{DownloadProgress:0}% • {FormatSpeed(DownloadSpeedBytesPerSecond)}";

    public string CompatibilityText => string.Equals(SupportedGameVersion, "Unverified", StringComparison.OrdinalIgnoreCase)
        ? (Language == "EN" ? "Unverified" : "Не перевірено")
        : SupportedGameVersion;
    public string StarsText => Stars > 0 ? $"★ {Stars:N0}" : "★ —";
    public string LastUpdatedText => LastUpdated.HasValue
        ? LastUpdated.Value.LocalDateTime.ToString("dd.MM.yyyy")
        : (Language == "EN" ? "Unknown" : "Невідомо");
    public bool IsCurrentBuildCompatible => string.Equals(CompatibilityStatusKind, "Current", StringComparison.OrdinalIgnoreCase);
    public bool IsLegacyCompatible => string.Equals(CompatibilityStatusKind, "Legacy", StringComparison.OrdinalIgnoreCase);
    public bool IsMissingRelease => string.Equals(CompatibilityStatusKind, "Missing", StringComparison.OrdinalIgnoreCase);
    public bool CanInstallOrRemove => CanInstall || IsInstalled || IsExternalInstallOnly;
    public bool IsNexusMod => SourceUrl.Contains("nexusmods.com/thelongdrive/mods/", StringComparison.OrdinalIgnoreCase);
    public bool IsExternalInstallOnly => IsNexusMod && string.IsNullOrWhiteSpace(DownloadUrl);

    public string EnabledText => Language == "EN" ? "Enabled" : "Увімкнено";
    public bool IsCoreLoader => string.Equals(Category, "Core Loader", StringComparison.OrdinalIgnoreCase);
    public bool IsLegacy => AppConfig.IsLegacyGameVersion(SupportedGameVersion);

    [JsonIgnore]
    public string VersionBadgeText => IsLegacy ? "2023 Legacy" : "2024+";

    [JsonIgnore]
    public Brush CategoryAccentBrush => GetCategoryBrush(Category);

    private static readonly IReadOnlyDictionary<string, Brush> CategoryBrushes = CreateCategoryBrushes();

    private static IReadOnlyDictionary<string, Brush> CreateCategoryBrushes()
    {
        var map = new Dictionary<string, Brush>(StringComparer.OrdinalIgnoreCase)
        {
            ["Core Loader"] = FrozenBrush(245, 158, 11),
            ["Vehicles"] = FrozenBrush(56, 189, 248),
            ["Gameplay"] = FrozenBrush(167, 139, 250),
            ["Graphics"] = FrozenBrush(34, 211, 238),
            ["Optimization"] = FrozenBrush(52, 211, 153),
            ["Weapons"] = FrozenBrush(248, 113, 113)
        };
        return map;
    }

    private static Brush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Brush GetCategoryBrush(string? category) =>
        !string.IsNullOrWhiteSpace(category) && CategoryBrushes.TryGetValue(category, out var brush)
            ? brush
            : CategoryBrushes["Gameplay"];

    public string DownloadButtonText => IsExternalInstallOnly
        ? (Language == "EN" ? "Open on Nexus Mods" : "Відкрити на Nexus Mods")
        : IsDownloading ? DownloadProgressText : IsInstalled ? (Language == "EN" ? "Installed" : "Встановлено") : (Language == "EN" ? "Install" : "Встановити");

    partial void OnFileSizeChanged(long value) => OnPropertyChanged(nameof(FileSizeText));
    partial void OnSupportedGameVersionChanged(string value)
    {
        OnPropertyChanged(nameof(CompatibilityText));
        OnPropertyChanged(nameof(IsLegacy));
        OnPropertyChanged(nameof(VersionBadgeText));
    }
    partial void OnCategoryChanged(string value) => OnPropertyChanged(nameof(CategoryAccentBrush));
    partial void OnImageUrlChanged(string value)
    {
        // ImageUrl is intentionally empty when all remote sources fail.
        // The card template then keeps the category vector artwork visible.
    }

    partial void OnIsDownloadingChanged(bool value) => OnPropertyChanged(nameof(DownloadButtonText));

    partial void OnDescriptionChanged(string value)
    {
        OnPropertyChanged(nameof(RequiresAmt));
        OnPropertyChanged(nameof(CardDescription));
    }

    partial void OnDownloadProgressChanged(double value) => OnPropertyChanged(nameof(DownloadProgressText));
    partial void OnDownloadSpeedBytesPerSecondChanged(double value) => OnPropertyChanged(nameof(DownloadProgressText));
    partial void OnStarsChanged(int value) => OnPropertyChanged(nameof(StarsText));
    partial void OnLastUpdatedChanged(DateTimeOffset? value) => OnPropertyChanged(nameof(LastUpdatedText));
    partial void OnCompatibilityStatusChanged(string value) => OnPropertyChanged(nameof(CompatibilityStatus));
    partial void OnCompatibilityStatusKindChanged(string value)
    {
        OnPropertyChanged(nameof(IsCurrentBuildCompatible));
        OnPropertyChanged(nameof(IsLegacyCompatible));
        OnPropertyChanged(nameof(IsMissingRelease));
    }
    partial void OnCanInstallChanged(bool value) => OnPropertyChanged(nameof(CanInstallOrRemove));
    partial void OnIsVerifiedInGameChanged(bool value) => OnPropertyChanged(nameof(VerifiedBadgeText));
    partial void OnIsFreshReleaseChanged(bool value) => OnPropertyChanged(nameof(FreshReleaseText));
    partial void OnIsInstalledChanged(bool value)
    {
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(CanInstallOrRemove));
    }

    partial void OnLanguageChanged(string value)
    {
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(FileSizeText));
        OnPropertyChanged(nameof(EnabledText));
        OnPropertyChanged(nameof(CompatibilityText));
    }

    public string CategoryIconGeometry => Category switch
    {
        "Core Loader" => "M12,2 L14.2,7.1 L19.6,7.8 L15.7,11.5 L16.8,17 L12,14.4 L7.2,17 L8.3,11.5 L4.4,7.8 L9.8,7.1 Z M10,10 A2,2 0 1 0 14,10 A2,2 0 1 0 10,10",
        "Vehicles" => "M3,15 L5,8 L7,6 L17,6 L19,8 L21,15 L21,18 L18,18 A2,2 0 1 1 14,18 L10,18 A2,2 0 1 1 6,18 L3,18 Z M7,9 L17,9 L18,13 L6,13 Z",
        "Gameplay" => "M7,6 H17 A3,3 0 0 1 20,9 V15 A3,3 0 0 1 17,18 H7 A3,3 0 0 1 4,15 V9 A3,3 0 0 1 7,6 Z M8,9 V15 M5,12 H11 M14,10 A1,1 0 1 0 16,10 A1,1 0 1 0 14,10 M17,13 A1,1 0 1 0 19,13 A1,1 0 1 0 17,13",
        "Graphics" => "M12,2 L14.5,8 L21,8.8 L16,13 L17.5,19.5 L12,16 L6.5,19.5 L8,13 L3,8.8 L9.5,8 Z",
        "Optimization" => "M10,2 H14 L15,5 L18,6 L21,4 L24,7 L22,10 L23,13 L26,14 V18 L23,19 L22,22 L24,25 L21,28 L18,26 L15,27 L14,30 H10 L9,27 L6,26 L3,28 L0,25 L2,22 L1,19 L-2,18 V14 L1,13 L2,10 L0,7 L3,4 L6,6 L9,5 Z M10,11 A2,2 0 1 0 14,11 A2,2 0 1 0 10,11",
        _ => "M12,2 L14.5,8 L21,8.8 L16,13 L17.5,19.5 L12,16 L6.5,19.5 L8,13 L3,8.8 L9.5,8 Z"
    };

    public void SetDownloadProgress(long current, long total, double bytesPerSecond = 0)
    {
        HasKnownDownloadSize = total > 0;
        DownloadProgress = total > 0 ? Math.Clamp(current * 100d / total, 0, 100) : 0;
        DownloadSpeedBytesPerSecond = bytesPerSecond;
    }

    private static string FormatSpeed(double bytesPerSecond) =>
        bytesPerSecond <= 0 ? "— MB/s" : $"{bytesPerSecond / 1024d / 1024d:0.0} MB/s";
}

public sealed class ModRelease
{
    [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
    [JsonPropertyName("releaseDate")] public DateTimeOffset? ReleaseDate { get; set; }
    [JsonPropertyName("fileSize")] public long FileSize { get; set; }
    [JsonPropertyName("supportedGameVersion")] public string SupportedGameVersion { get; set; } = string.Empty;
    [JsonPropertyName("compatibility")] public string Compatibility { get; set; } = string.Empty;
    [JsonPropertyName("downloadUrl")] public string DownloadUrl { get; set; } = string.Empty;
    [JsonPropertyName("fallbackUrl")] public string FallbackUrl { get; set; } = string.Empty;
    [JsonPropertyName("fileName")] public string FileName { get; set; } = string.Empty;
    [JsonPropertyName("installMode")] public string InstallMode { get; set; } = "Plugin";
    [JsonPropertyName("sourceUrl")] public string SourceUrl { get; set; } = string.Empty;
    [JsonPropertyName("imageUrl")] public string ImageUrl { get; set; } = string.Empty;
    [JsonIgnore] public string DisplayVersion
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Version)) return "latest";
            var match = System.Text.RegularExpressions.Regex.Match(Version, @"v?\d+(?:\.\d+){1,4}(?:[-+][a-z0-9.-]+)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return match.Success ? "v" + match.Value.TrimStart('v', 'V') : Version;
        }
    }
    [JsonIgnore] public string DisplayCompatibility =>
        SupportedGameVersion.Contains("2023", StringComparison.OrdinalIgnoreCase) || SupportedGameVersion.Contains("Legacy", StringComparison.OrdinalIgnoreCase)
            ? "2023 Legacy"
            : SupportedGameVersion.Contains("2024", StringComparison.OrdinalIgnoreCase) || SupportedGameVersion.Contains("Test", StringComparison.OrdinalIgnoreCase)
                ? "2024 Test"
                : SupportedGameVersion;
    [JsonIgnore] public string DisplayDate => ReleaseDate.HasValue ? ReleaseDate.Value.LocalDateTime.ToString("dd.MM.yyyy") : "—";
    [JsonIgnore] public string FileSizeText => FileSize <= 0 ? "—" : FileSize < 1024 * 1024 ? $"{FileSize / 1024d:0.0} KB" : $"{FileSize / 1024d / 1024d:0.0} MB";
}
