using CommunityToolkit.Mvvm.ComponentModel;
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
    [ObservableProperty] private string downloadUrl = string.Empty;
    [ObservableProperty] private string fileName = string.Empty;
    [ObservableProperty] private string installPath = string.Empty;
    [ObservableProperty] private string supportedGameVersion = AppConfig.CurrentTestBuild;
    [ObservableProperty] private long fileSize;
    [ObservableProperty] private string sourceUrl = string.Empty;
    [ObservableProperty] private string installMode = "Plugin";
    [ObservableProperty] private bool isLiveDiscovery;
    [ObservableProperty] private bool isVerifiedCompatibility;
    [ObservableProperty] private bool isInstalled;
    [ObservableProperty] private bool isEnabled;
    [ObservableProperty] private bool isDownloading;
    [ObservableProperty] private double downloadProgress;
    [ObservableProperty] private double downloadSpeedBytesPerSecond;

    public string FileSizeText => FileSize <= 0
        ? "Size unknown"
        : FileSize < 1024 * 1024
            ? $"{FileSize / 1024d:0.0} KB"
            : $"{FileSize / 1024d / 1024d:0.0} MB";

    public string DownloadProgressText =>
        DownloadProgress <= 0 ? "Install" : $"{DownloadProgress:0}% • {FormatSpeed(DownloadSpeedBytesPerSecond)}";

    public string CompatibilityText => SupportedGameVersion;
    public bool IsCoreLoader => string.Equals(Category, "Core Loader", StringComparison.OrdinalIgnoreCase);
    public bool IsLegacy => string.Equals(SupportedGameVersion, AppConfig.LegacyBuild, StringComparison.OrdinalIgnoreCase);
    public string DownloadButtonText => IsDownloading ? DownloadProgressText : IsInstalled ? "Update" : "Install";

    partial void OnFileSizeChanged(long value) => OnPropertyChanged(nameof(FileSizeText));
    partial void OnSupportedGameVersionChanged(string value) => OnPropertyChanged(nameof(CompatibilityText));
    partial void OnIsDownloadingChanged(bool value) => OnPropertyChanged(nameof(DownloadButtonText));
    partial void OnIsInstalledChanged(bool value) => OnPropertyChanged(nameof(DownloadButtonText));
    partial void OnDownloadProgressChanged(double value) => OnPropertyChanged(nameof(DownloadProgressText));
    partial void OnDownloadSpeedBytesPerSecondChanged(double value) => OnPropertyChanged(nameof(DownloadProgressText));

    public void SetDownloadProgress(long current, long total, double bytesPerSecond = 0)
    {
        DownloadProgress = total > 0 ? Math.Clamp(current * 100d / total, 0, 100) : 0;
        DownloadSpeedBytesPerSecond = bytesPerSecond;
    }

    private static string FormatSpeed(double bytesPerSecond) =>
        bytesPerSecond <= 0 ? "— MB/s" : $"{bytesPerSecond / 1024d / 1024d:0.0} MB/s";
}
