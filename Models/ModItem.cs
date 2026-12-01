using CommunityToolkit.Mvvm.ComponentModel;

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
    [ObservableProperty] private long fileSize;
    [ObservableProperty] private bool isInstalled;
    [ObservableProperty] private bool isEnabled;
    [ObservableProperty] private bool isDownloading;
    [ObservableProperty] private double downloadProgress;
    [ObservableProperty] private double downloadSpeedBytesPerSecond;

    public string FileSizeText => FileSize <= 0 ? "Size unknown" :
        FileSize < 1024 * 1024 ? $"{FileSize / 1024d:0.0} KB" :
        $"{FileSize / 1024d / 1024d:0.0} MB";

    public string DownloadProgressText =>
        DownloadProgress <= 0 ? "Install" :
        $"{DownloadProgress:0}% • {FormatSpeed(DownloadSpeedBytesPerSecond)}";

    public string CompatibilityText => "TLD Beta 2024+";
    public string DownloadButtonText => IsDownloading ? DownloadProgressText : IsInstalled ? "Update" : "Install";

    partial void OnFileSizeChanged(long value) => OnPropertyChanged(nameof(FileSizeText));
    partial void OnIsDownloadingChanged(bool value) => OnPropertyChanged(nameof(DownloadButtonText));
    partial void OnIsInstalledChanged(bool value) => OnPropertyChanged(nameof(DownloadButtonText));
    partial void OnDownloadProgressChanged(double value) => OnPropertyChanged(nameof(DownloadProgressText));
    partial void OnDownloadSpeedBytesPerSecondChanged(double value) => OnPropertyChanged(nameof(DownloadProgressText));

    public void SetDownloadProgress(long current, long total, double bytesPerSecond = 0)
    {
        DownloadProgress = total > 0 ? Math.Clamp(current * 100d / total, 0, 100) : 0;
        DownloadSpeedBytesPerSecond = bytesPerSecond;
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return "— MB/s";
        return $"{bytesPerSecond / 1024d / 1024d:0.0} MB/s";
    }
}
