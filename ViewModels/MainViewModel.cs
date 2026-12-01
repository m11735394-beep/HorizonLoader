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

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string selectedSection = "Catalog";
    [ObservableProperty] private AppConfig config = new();
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private string statusText = "Готово";

    public MainViewModel()
    {
        _imageCache = new ImageCacheService(new HttpClient(), AppConfig.CacheDirectory);
        ModsView = CollectionViewSource.GetDefaultView(Mods);
        ModsView.Filter = FilterMod;
        ModsView.SortDescriptions.Add(new SortDescription(nameof(ModItem.Name), ListSortDirection.Ascending));
    }

    partial void OnSearchTextChanged(string value) => ModsView.Refresh();

    private bool FilterMod(object obj)
    {
        if (obj is not ModItem mod) return false;
        if (SelectedSection == "Installed" && !mod.IsInstalled) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;

        var q = SearchText.Trim();
        return mod.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || mod.Author.Contains(q, StringComparison.OrdinalIgnoreCase)
            || mod.Category.Contains(q, StringComparison.OrdinalIgnoreCase)
            || mod.Description.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnSelectedSectionChanged(string value) => ModsView.Refresh();

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            Config = await _modService.LoadConfigAsync();
            Directory.CreateDirectory(Config.ModsPath);
            var catalog = await _modService.LoadCatalogAsync(Config, _shutdown.Token);
            Mods.Clear();
            foreach (var mod in catalog) Mods.Add(mod);
            await _modService.RefreshInstallationStateAsync(Mods, Config.ModsPath, _shutdown.Token);
            StatusText = $"Завантажено модів: {Mods.Count}";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { StatusText = ex.Message; }
        finally { IsLoading = false; }
    }

    [RelayCommand] private void ShowCatalog() => SelectedSection = "Catalog";
    [RelayCommand] private void ShowInstalled() => SelectedSection = "Installed";
    [RelayCommand] private void ShowSettings() => SelectedSection = "Settings";

    [RelayCommand]
    private async Task Download(ModItem? mod)
    {
        if (mod is null) return;
        try
        {
            await _modService.DownloadModAsync(mod, Config.ModsPath, _shutdown.Token);
            ModsView.Refresh();
            StatusText = $"Встановлено: {mod.Name}";
        }
        catch (Exception ex) { StatusText = ex.Message; }
    }

    [RelayCommand]
    private async Task Remove(ModItem? mod)
    {
        if (mod is null) return;
        try
        {
            await _modService.RemoveModAsync(mod, Config.ModsPath, _shutdown.Token);
            ModsView.Refresh();
            StatusText = $"Видалено: {mod.Name}";
        }
        catch (Exception ex) { StatusText = ex.Message; }
    }

    [RelayCommand]
    private async Task ToggleMod(ModItem? mod)
    {
        if (mod is null || !mod.IsInstalled) return;
        try
        {
            await _modService.SetModEnabledAsync(mod, Config.ModsPath, mod.IsEnabled, _shutdown.Token);
            StatusText = mod.IsEnabled ? $"Увімкнено: {mod.Name}" : $"Вимкнено: {mod.Name}";
        }
        catch (Exception ex) { StatusText = ex.Message; }
    }

    [RelayCommand]
    private Task LaunchGame() => _modService.LaunchGameAsync();

    [RelayCommand]
    private Task OpenModsFolder() => _modService.OpenModsFolderAsync(Config.ModsPath);

    [RelayCommand]
    private async Task SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Config.ModsPath);
            await _modService.SaveConfigAsync(Config);
            await _modService.RefreshInstallationStateAsync(Mods, Config.ModsPath, _shutdown.Token);
            StatusText = "Налаштування збережено";
            ModsView.Refresh();
        }
        catch (Exception ex) { StatusText = ex.Message; }
    }

    [RelayCommand]
    private async Task ClearCache()
    {
        await _imageCache.ClearCacheAsync();
        StatusText = "Кеш очищено";
    }

    public async Task<BitmapSource?> GetImageAsync(string url) => await _imageCache.GetImageAsync(url, _shutdown.Token);

    public void Dispose() => _shutdown.Cancel();
}
