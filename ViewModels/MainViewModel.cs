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
    public ObservableCollection<ModItem> PopularMods { get; } = [];
    public ObservableCollection<ModItem> InstalledMods { get; } = [];
    public ICollectionView ModsView { get; }
    public ICollectionView InstalledModsView { get; }

    public string[] Categories { get; } = ["All","Vehicles","Gameplay","Optimization","Graphics","Weapons"];

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string selectedSection = "Home";
    [ObservableProperty] private AppConfig config = new();
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private string statusText = "Ready";
    [ObservableProperty] private string selectedCategory = "All";
    [ObservableProperty] private int installedCount;
    [ObservableProperty] private string toastText = string.Empty;
    [ObservableProperty] private bool isToastVisible;
    [ObservableProperty] private bool hasInstalledMods;

    public MainViewModel()
    {
        _imageCache = new ImageCacheService(new HttpClient(), AppConfig.CacheDirectory);
        ModsView = CollectionViewSource.GetDefaultView(Mods);
        ModsView.Filter = FilterMod;
        InstalledModsView = CollectionViewSource.GetDefaultView(InstalledMods);
    }

    partial void OnSearchTextChanged(string value) => ModsView.Refresh();
    partial void OnSelectedSectionChanged(string value) { ModsView.Refresh(); InstalledModsView.Refresh(); }
    partial void OnSelectedCategoryChanged(string value) => ModsView.Refresh();

    private bool FilterMod(object obj)
    {
        if (obj is not ModItem mod) return false;
        if (SelectedCategory != "All" && !string.Equals(mod.Category, SelectedCategory, StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;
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
            var catalog = await _modService.LoadCatalogAsync(Config, _shutdown.Token);
            Mods.Clear();
            foreach (var mod in catalog) Mods.Add(mod);
            await _modService.RefreshInstallationStateAsync(Mods, Config.ModsPath, Config.GamePath, _shutdown.Token);
            RebuildDerivedLists();
            StatusText = $"Catalog ready • {Mods.Count} mods";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StatusText = $"Catalog error • {ex.Message}";
            _ = ShowToastAsync($"Catalog error: {ex.Message}");
        }
        finally { IsLoading = false; }
    }

    private void RebuildDerivedLists()
    {
        InstalledMods.Clear();
        foreach (var mod in Mods.Where(m => m.IsInstalled)) InstalledMods.Add(mod);
        PopularMods.Clear();
        foreach (var mod in Mods.Take(3)) PopularMods.Add(mod);
        InstalledCount = InstalledMods.Count;
        HasInstalledMods = InstalledMods.Count > 0;
        ModsView.Refresh();
        InstalledModsView.Refresh();
    }

    [RelayCommand] private void ShowHome() => SelectedSection = "Home";
    [RelayCommand] private void ShowCatalog() => SelectedSection = "Catalog";
    [RelayCommand] private void ShowInstalled() => SelectedSection = "Installed";
    [RelayCommand] private void ShowSettings() => SelectedSection = "Settings";
    [RelayCommand] private Task OpenModsFolder() => _modService.OpenModsFolderAsync(Config.ModsPath);
    [RelayCommand] private Task LaunchGame() => _modService.LaunchGameAsync();

    [RelayCommand]
    private async Task Download(ModItem? mod)
    {
        if (mod is null) return;
        try
        {
            await _modService.DownloadModAsync(mod, Config.ModsPath, Config.GamePath, _shutdown.Token);
            RebuildDerivedLists();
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
    private async Task Remove(ModItem? mod)
    {
        if (mod is null) return;
        try
        {
            await _modService.RemoveModAsync(mod, Config.ModsPath, Config.GamePath, _shutdown.Token);
            RebuildDerivedLists();
            StatusText = $"Removed • {mod.Name}";
            _ = ShowToastAsync($"Removed {mod.Name}");
        }
        catch (Exception ex) { StatusText = $"Remove failed • {ex.Message}"; _ = ShowToastAsync($"Remove failed: {ex.Message}"); }
    }

    [RelayCommand]
    private async Task ToggleMod(ModItem? mod)
    {
        if (mod is null || !mod.IsInstalled) return;
        try
        {
            await _modService.SetModEnabledAsync(mod, Config.ModsPath, Config.GamePath, mod.IsEnabled, _shutdown.Token);
            StatusText = mod.IsEnabled ? $"Enabled • {mod.Name}" : $"Disabled • {mod.Name}";
        }
        catch (Exception ex) { StatusText = ex.Message; _ = ShowToastAsync($"Toggle failed: {ex.Message}"); }
    }

    [RelayCommand]
    private async Task SaveSettings()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(Config.CatalogUrl))
                Config.CatalogUrl = "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader-/main/catalog.json";
            if (string.IsNullOrWhiteSpace(Config.ModsPath))
                Config.ModsPath = ModService.ResolveModsPath(Config.GamePath);
            Directory.CreateDirectory(Config.ModsPath);
            await _modService.SaveConfigAsync(Config);
            await _modService.RefreshInstallationStateAsync(Mods, Config.ModsPath, Config.GamePath, _shutdown.Token);
            RebuildDerivedLists();
            StatusText = "Settings saved";
            _ = ShowToastAsync("Settings saved");
        }
        catch (Exception ex) { StatusText = $"Save failed • {ex.Message}"; _ = ShowToastAsync($"Save failed: {ex.Message}"); }
    }

    [RelayCommand]
    private void AutoDetectGame()
    {
        Config.GamePath = ModService.FindGamePath();
        Config.ModsPath = ModService.ResolveModsPath(Config.GamePath);
        StatusText = string.IsNullOrWhiteSpace(Config.GamePath) ? "Steam game folder not found" : "The Long Drive folder detected";
        _ = ShowToastAsync(StatusText);
    }

    [RelayCommand]
    private async Task ClearCache()
    {
        await _imageCache.ClearCacheAsync();
        StatusText = "Image cache cleared";
        _ = ShowToastAsync(StatusText);
    }

    public async Task<BitmapSource?> GetImageAsync(string url) => await _imageCache.GetImageAsync(url, 640, _shutdown.Token);

    private async Task ShowToastAsync(string message)
    {
        ToastText = message;
        IsToastVisible = true;
        try { await Task.Delay(2800, _shutdown.Token); } catch (OperationCanceledException) { }
        if (!_shutdown.IsCancellationRequested) IsToastVisible = false;
    }

    public void Dispose() => _shutdown.Cancel();
}