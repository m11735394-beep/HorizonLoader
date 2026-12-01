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

    public string FileSizeText => FileSize <= 0 ? "Розмір невідомий" :
        FileSize < 1024 * 1024 ? $"{FileSize / 1024d:0.0} KB" :
        $"{FileSize / 1024d / 1024d:0.0} MB";

    public string DownloadProgressText => $"{DownloadProgress:0}%";

    partial void OnFileSizeChanged(long value) => OnPropertyChanged(nameof(FileSizeText));

    public void SetDownloadProgress(long current, long total)
    {
        DownloadProgress = total > 0 ? Math.Clamp(current * 100d / total, 0, 100) : 0;
        OnPropertyChanged(nameof(DownloadProgressText));
    }
}
