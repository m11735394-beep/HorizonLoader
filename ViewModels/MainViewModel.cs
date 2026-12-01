```csharp
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HorizonLoader.Models;
using HorizonLoader.Services;

namespace HorizonLoader.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly ModService _modService = new();
    private readonly ImageCacheService _imageCache;
    private readonly CancellationTokenSource _shutdown = new();

    public ObservableCollection<ModItem> Mods { get; } = [];
    public ICollectionView ModsView { get; }

    public string[] Categories { get; } =
        ["All", "Vehicles", "Gameplay", "Optimization", "Graphics", "Weapons"];

    public string[] SortOptions { get; } =
        ["Popular", "Newest", "Installed", "Name"];

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string selectedSection = "Catalog";
    [ObservableProperty] private AppConfig config = new();
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private string statusText = "Ready";
    [ObservableProperty] private string selectedCategory = "All";
    [ObservableProperty] private string selectedSort = "Popular";
    [ObservableProperty] private int installedCount;
    [ObservableProperty] private string toastText = string.Empty;
    [ObservableProperty] private bool isToastVisible;

    public MainViewModel()
    {
        _imageCache = new ImageCacheService(
            new HttpClient(),
            AppConfig.CacheDirectory);

        ModsView = CollectionViewSource.GetDefaultView(Mods);
        ModsView.Filter = FilterMod;

        ApplySort();
    }

    partial void OnSearchTextChanged(string value) =>
        ModsView.Refresh();

    partial void OnSelectedSectionChanged(string value) =>
        ModsView.Refresh();

    partial void OnSelectedCategoryChanged(string value) =>
        ModsView.Refresh();

    partial void OnSelectedSortChanged(string value) =>
        ApplySort();

    private void ApplySort()
    {
        ModsView.SortDescriptions.Clear();

        var property = SelectedSort switch
        {
            "Installed" => nameof(ModItem.IsInstalled),
            "Newest" => nameof(ModItem.Version),
            _ => nameof(ModItem.Name)
        };

        ModsView.SortDescriptions.Add(
            new SortDescription(
                property,
                SelectedSort == "Installed"
                    ? ListSortDirection.Descending
                    : ListSortDirection.Ascending));

        ModsView.Refresh();
    }

    private bool FilterMod(object obj)
    {
        if (obj is not ModItem mod)
            return false;

        if (SelectedSection == "Installed" && !mod.IsInstalled)
            return false;

        if (SelectedCategory != "All" &&
            !string.Equals(
                mod.Category,
                SelectedCategory,
                StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.IsNullOrWhiteSpace(SearchText))
            return true;

        var q = SearchText.Trim();

        return mod.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || mod.Author.Contains(q, StringComparison.OrdinalIgnoreCase)
            || mod.Category.Contains(q, StringComparison.OrdinalIgnoreCase)
            || mod.Description.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;

        try
        {
            Config = await _modService.LoadConfigAsync();

            Directory.CreateDirectory(Config.ModsPath);

            var catalog = await _modService.LoadCatalogAsync(
                Config,
                _shutdown.Token);

            Mods.Clear();

            foreach (var mod in catalog)
                Mods.Add(mod);

            await _modService.RefreshInstallationStateAsync(
                Mods,
                Config.ModsPath,
                _shutdown.Token);

            UpdateInstalledCount();

            StatusText = $"Catalog ready • {Mods.Count} mods";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusText = $"Network error • {ex.Message}";
            _ = ShowToastAsync($"Network error: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void ShowCatalog() =>
        SelectedSection = "Catalog";

    [RelayCommand]
    private void ShowInstalled() =>
        SelectedSection = "Installed";

    [RelayCommand]
    private void ShowSettings() =>
        SelectedSection = "Settings";

    [RelayCommand]
    private Task OpenModsFolder() =>
        _modService.OpenModsFolderAsync(Config.ModsPath);

    [RelayCommand]
    private Task LaunchGame() =>
        _modService.LaunchGameAsync();

    [RelayCommand]
    private async Task Download(ModItem? mod)
    {
        if (mod is null)
            return;

        try
        {
            await _modService.DownloadModAsync(
                mod,
                Config.ModsPath,
                _shutdown.Token);

            UpdateInstalledCount();
            ModsView.Refresh();

            StatusText = $"Installed • {mod.Name}";
            _ = ShowToastAsync($"Installed {mod.Name}");
        }
        catch (Exception ex)
        {
            StatusText = $"Install failed • {ex.Message}";
            _ = ShowToastAsync($"Install failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task UpdateAll()
    {
        var targets = Mods
            .Where(m => m.IsInstalled)
            .ToList();

        if (targets.Count == 0)
        {
            StatusText = "No installed mods to update";
            return;
        }

        foreach (var mod in targets)
        {
            if (_shutdown.IsCancellationRequested)
                break;

            await Download(mod);
        }

        StatusText = $"Updated {targets.Count} installed mods";
    }

    [RelayCommand]
    private async Task Remove(ModItem? mod)
    {
        if (mod is null)
            return;

        try
        {
            await _modService.RemoveModAsync(
                mod,
                Config.ModsPath,
                _shutdown.Token);

            UpdateInstalledCount();
            ModsView.Refresh();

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
    private async Task ToggleMod(ModItem? mod)
    {
        if (mod is null || !mod.IsInstalled)
            return;

        try
        {
            await _modService.SetModEnabledAsync(
                mod,
                Config.ModsPath,
                mod.IsEnabled,
                _shutdown.Token);

            StatusText = mod.IsEnabled
                ? $"Enabled • {mod.Name}"
                : $"Disabled • {mod.Name}";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    [RelayCommand]
    private async Task SaveSettings()
    {
        try
        {
            Config.ModsPath = string.IsNullOrWhiteSpace(Config.ModsPath)
                ? ModService.ResolveModsPath(Config.GamePath)
                : Config.ModsPath;

            Directory.CreateDirectory(Config.ModsPath);

            await _modService.SaveConfigAsync(Config);

            await _modService.RefreshInstallationStateAsync(
                Mods,
                Config.ModsPath,
                _shutdown.Token);

            UpdateInstalledCount();
            ModsView.Refresh();

            StatusText = "Settings saved";
            _ = ShowToastAsync("Settings saved");
        }
        catch (Exception ex)
        {
            StatusText = $"Save failed • {ex.Message}";
        }
    }

    [RelayCommand]
    private void AutoDetectGame()
    {
        Config.GamePath = ModService.FindGamePath();
        Config.ModsPath = ModService.ResolveModsPath(Config.GamePath);

        StatusText = string.IsNullOrWhiteSpace(Config.GamePath)
            ? "Steam game folder not found"
            : "The Long Drive folder detected";
    }

    [RelayCommand]
    private async Task ClearCache()
    {
        await _imageCache.ClearCacheAsync();
        StatusText = "Image cache cleared";
    }

    public async Task<BitmapSource?> GetImageAsync(string url) =>
        await _imageCache.GetImageAsync(
            url,
            640,
            _shutdown.Token);

    private void UpdateInstalledCount() =>
        InstalledCount = Mods.Count(m => m.IsInstalled);

    private async Task ShowToastAsync(string message)
    {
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

    public void Dispose() =>
        _shutdown.Cancel();
}
```
