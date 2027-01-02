using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using HorizonLoader.Models;
using HorizonLoader.Services;

namespace HorizonLoader.ViewModels;

public partial class MainViewModel
{
    private readonly GameVersionDetector _gameVersionDetector = new();
    private readonly ModArchiveValidator _godotArchiveValidator = new();
    private readonly GodotModManager _godotModManager = new();
    private readonly GodotOptimizationService _godotOptimizationService = new();
    private readonly ObservableCollection<GodotModFile> _godotInstalledMods = new();

    private GameInstallationInfo _detectedGameInstallation =
        new(string.Empty, GameEngineKind.Unknown, string.Empty, string.Empty, Array.Empty<string>());

    private GodotOptimizationSettings _godotOptimizationSettings = GodotOptimizationSettings.Default;
    private string _godotOptimizationPreset = "LegacyBalanced";
    private GodotRendererMode _godotRenderer = GodotRendererMode.CompatibilityOpenGl;
    private int _godotFpsLimit = MonitorFrequencyService.GetPrimaryMonitorFrequencyHz();

    public event Action? GodotOptimizationRequested;
    public event Action? GodotModsRequested;

    public GameEngineKind DetectedGameEngine => _detectedGameInstallation.Engine;
    public string EngineBadgeText => _detectedGameInstallation.EngineBadge;
    public string InstalledEngineVersionText =>
        string.IsNullOrWhiteSpace(_detectedGameInstallation.EngineVersion)
            ? GameEngineInfo.GetShortName(_detectedGameInstallation.Engine)
            : $"{GameEngineInfo.GetShortName(_detectedGameInstallation.Engine)} {_detectedGameInstallation.EngineVersion}";

    public bool IsGodot2026Detected =>
        _detectedGameInstallation.Engine == GameEngineKind.Godot4 ||
        GameVersionDetector.IsGodot2026(Config.TargetGameVersion);

    public string GodotOptimizationRenderer
    {
        get => _godotRenderer.ToString();
        set
        {
            var normalized = value?.Trim();
            var next = string.Equals(normalized, nameof(GodotRendererMode.VulkanForwardPlus), StringComparison.OrdinalIgnoreCase)
                ? GodotRendererMode.VulkanForwardPlus
                : GodotRendererMode.CompatibilityOpenGl;

            if (_godotRenderer == next)
                return;

            _godotRenderer = next;
            OnPropertyChanged();
        }
    }

    public string GodotOptimizationPreset
    {
        get => _godotOptimizationPreset;
        set
        {
            var normalized = value?.Trim() switch
            {
                "Cyber" => "Cyber",
                "Balanced" => "Balanced",
                "Quality" => "Quality",
                "LegacyBalanced" => "LegacyBalanced",
                _ => "LegacyBalanced"
            };

            if (string.Equals(_godotOptimizationPreset, normalized, StringComparison.OrdinalIgnoreCase))
                return;

            _godotOptimizationPreset = normalized;
            OnPropertyChanged();
        }
    }

    public int GodotFpsLimit
    {
        get => _godotFpsLimit;
        set
        {
            var normalized = Math.Clamp(value, 30, 500);
            if (_godotFpsLimit == normalized)
                return;
            _godotFpsLimit = normalized;
            OnPropertyChanged();
        }
    }

    public int DetectedMonitorFrequencyHz => MonitorFrequencyService.GetPrimaryMonitorFrequencyHz();

    public string GodotMonitorFrequencyText =>
        Language.Equals("en", StringComparison.OrdinalIgnoreCase)
            ? $"Detected monitor: {DetectedMonitorFrequencyHz} Hz"
            : $"Виявлено монітор: {DetectedMonitorFrequencyHz} Гц";

    public string GodotLaunchArgumentsText =>
        _godotOptimizationService.BuildLaunchPlan(
            new GodotOptimizationSettings(
                _godotRenderer,
                GodotFpsLimit,
                GodotOptimizationPreset,
                _godotOptimizationSettings.HighProcessPriority)).Arguments;

    public string GodotRendererDescription =>
        _godotRenderer == GodotRendererMode.CompatibilityOpenGl
            ? Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? "OpenGL / Compatibility • safest for older AMD/NVIDIA GPUs"
                : "OpenGL / Compatibility • стабільніший режим для старих AMD/NVIDIA"
            : Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? "Vulkan / Forward+ • recommended for modern GPUs"
                : "Vulkan / Forward+ • рекомендовано для сучасних відеокарт";

    public string GodotOptimizationDescription =>
        Language.Equals("en", StringComparison.OrdinalIgnoreCase)
            ? "Real Godot 4.8 launch arguments, FPS targeting, override.cfg recovery and safe save/config backups."
            : "Реальні аргументи Godot 4.8, ліміт FPS, аварійне відновлення override.cfg та безпечні бекапи.";

    public string GodotModsDirectoryText =>
        string.IsNullOrWhiteSpace(Config.GamePath)
            ? (Language.Equals("en", StringComparison.OrdinalIgnoreCase) ? "Game path is not configured" : "Шлях до гри не налаштовано")
            : GodotModManager.ResolveModsPath(Config.GamePath);

    public string GodotSaveBackupText =>
        Language.Equals("en", StringComparison.OrdinalIgnoreCase)
            ? "Saves are backed up from Documents, Godot app_userdata and local game save folders before launch."
            : "Перед запуском створюються бекапи сейвів із Documents, Godot app_userdata та локальних папок.";

    public ObservableCollection<GodotModFile> GodotInstalledMods => _godotInstalledMods;

    public void InitializeGodotIntegration()
    {
        try
        {
            _detectedGameInstallation = _gameVersionDetector.Detect(Config.GamePath);

            if (_detectedGameInstallation.Engine == GameEngineKind.Godot4)
            {
                if (!string.Equals(Config.TargetGameVersion, GameEngineInfo.Godot2026Build, StringComparison.Ordinal))
                    Config.TargetGameVersion = GameEngineInfo.Godot2026Build;

                var modsPath = GodotModManager.ResolveModsPath(Config.GamePath);
                if (!string.IsNullOrWhiteSpace(modsPath) &&
                    !string.Equals(Config.ModsPath, modsPath, StringComparison.OrdinalIgnoreCase))
                {
                    Config.ModsPath = modsPath;
                }
            }

            _godotOptimizationSettings = _godotOptimizationService.LoadSettings();
            _godotRenderer = _godotOptimizationSettings.Renderer;
            _godotOptimizationPreset = _godotOptimizationSettings.Preset;
            _godotFpsLimit = _godotOptimizationSettings.FpsLimit;

            RefreshGodotInstalledMods();
            OnPropertyChanged(nameof(DetectedGameEngine));
            OnPropertyChanged(nameof(EngineBadgeText));
            OnPropertyChanged(nameof(InstalledEngineVersionText));
            OnPropertyChanged(nameof(IsGodot2026Detected));
            OnPropertyChanged(nameof(GodotModsDirectoryText));
            OnPropertyChanged(nameof(GodotMonitorFrequencyText));
            OnPropertyChanged(nameof(GodotLaunchArgumentsText));
            OnPropertyChanged(nameof(GodotRendererDescription));
            OnPropertyChanged(nameof(GodotSaveBackupText));
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Godot integration initialization skipped: {ex.Message}");
        }
    }

    public void RefreshGodotInstalledMods()
    {
        var mods = _godotModManager.GetInstalledMods(Config.GamePath);
        _godotInstalledMods.Clear();
        foreach (var mod in mods)
            _godotInstalledMods.Add(mod);
        OnPropertyChanged(nameof(GodotModsDirectoryText));
    }

    public void RefreshGodotCatalogView()
    {
        foreach (var mod in Mods)
        {
            if (string.IsNullOrWhiteSpace(mod.Engine))
            {
                var inferred = GameVersionDetector.InferEngineFromCatalog(
                    string.Empty,
                    mod.SupportedGameVersion,
                    mod.Compatibility);

                mod.Engine = inferred == GameEngineKind.Godot4 ? "godot2026" :
                    AppConfig.IsLegacyGameVersion(mod.SupportedGameVersion) ? "unity_legacy" : "unity_beta";
            }
        }
    }

    [RelayCommand]
    private void OpenGodotOptimization() => GodotOptimizationRequested?.Invoke();

    [RelayCommand]
    private void OpenGodotMods() => GodotModsRequested?.Invoke();

    [RelayCommand]
    private async Task ApplyGodotOptimizationPreset()
    {
        try
        {
            if (string.Equals(GodotOptimizationPreset, "LegacyBalanced", StringComparison.OrdinalIgnoreCase))
                _godotRenderer = GodotRendererMode.CompatibilityOpenGl;

            var report = await _godotOptimizationService.ApplyPresetAsync(
                Config.GamePath,
                GodotOptimizationPreset,
                GodotFpsLimit,
                _shutdown.Token);

            StatusText = report.KeysChanged > 0
                ? Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                    ? $"Godot preset applied • {report.KeysChanged} setting(s)"
                    : $"Пресет Godot застосовано • змінено параметрів: {report.KeysChanged}"
                : Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                    ? "No recognized Godot settings were changed."
                    : "Не знайдено відомих параметрів конфігурації Godot для зміни.";

            OnPropertyChanged(nameof(GodotOptimizationRenderer));
            OnPropertyChanged(nameof(GodotLaunchArgumentsText));

            foreach (var warning in report.Warnings.Take(2))
                _ = ShowToastAsync(warning);

            await SaveGodotOptimizationSettingsAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusText = Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? $"Godot optimization failed • {ex.Message}"
                : $"Помилка оптимізації Godot • {ex.Message}";
            _ = ShowToastAsync(StatusText);
        }
    }

    [RelayCommand]
    private async Task FixGodotVulkanCrash()
    {
        try
        {
            var report = await _godotOptimizationService.FixVulkanCrashAsync(
                Config.GamePath,
                _shutdown.Token).ConfigureAwait(false);

            StatusText = report.OverrideCreated
                ? Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                    ? "Vulkan recovery applied • Godot will start with Compatibility / OpenGL on the next launch."
                    : "Відновлення Vulkan застосовано • наступний запуск піде через Compatibility / OpenGL."
                : Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                    ? string.Join(" ", report.Warnings)
                    : $"Помилка аварійного відновлення Vulkan: {string.Join(" ", report.Warnings)}";

            if (report.OverrideCreated)
                _ = ShowToastAsync(StatusText);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusText = Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? $"Vulkan recovery failed • {ex.Message}"
                : $"Помилка відновлення Vulkan • {ex.Message}";
            _ = ShowToastAsync(StatusText);
        }
    }

    [RelayCommand]
    private async Task SaveGodotOptimizationSettings()
    {
        await SaveGodotOptimizationSettingsAsync().ConfigureAwait(false);
        StatusText = Language.Equals("en", StringComparison.OrdinalIgnoreCase)
            ? "Godot performance profile saved."
            : "Профіль продуктивності Godot збережено.";
    }

    private async Task SaveGodotOptimizationSettingsAsync()
    {
        _godotOptimizationSettings = new GodotOptimizationSettings(
            _godotRenderer,
            GodotFpsLimit,
            GodotOptimizationPreset,
            _godotOptimizationSettings.HighProcessPriority);

        try
        {
            await _godotOptimizationService
                .SaveSettingsAsync(_godotOptimizationSettings, _shutdown.Token)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Godot optimization profile save failed: {ex.GetBaseException().Message}");
        }

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            OnPropertyChanged(nameof(GodotRendererDescription));
            OnPropertyChanged(nameof(GodotLaunchArgumentsText));
        });
    }

    [RelayCommand]
    private async Task RefreshGodotMods()
    {
        var gamePath = Config.GamePath;
        var mods = await Task.Run(() => _godotModManager.GetInstalledMods(gamePath), _shutdown.Token)
            .ConfigureAwait(false);

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            _godotInstalledMods.Clear();
            foreach (var mod in mods)
                _godotInstalledMods.Add(mod);
            OnPropertyChanged(nameof(GodotModsDirectoryText));
        });
    }

    [RelayCommand]
    private void ToggleGodotMod(GodotModFile? mod)
    {
        if (mod is null)
            return;

        try
        {
            var updated = _godotModManager.SetEnabled(mod, !mod.IsEnabled);
            var existing = _godotInstalledMods.FirstOrDefault(x =>
                string.Equals(x.FullPath, mod.FullPath, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                var index = _godotInstalledMods.IndexOf(existing);
                _godotInstalledMods[index] = updated;
            }
            else
            {
                _godotInstalledMods.Add(updated);
            }
        }
        catch (Exception ex)
        {
            StatusText = Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? $"Could not change mod state • {ex.Message}"
                : $"Не вдалося змінити стан мода • {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task OpenGodotModsFolder()
    {
        try
        {
            var modsPath = GodotModManager.ResolveModsPath(Config.GamePath);
            if (string.IsNullOrWhiteSpace(modsPath))
                throw new InvalidOperationException(Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                    ? "The game path is not configured."
                    : "Шлях до гри не налаштовано.");

            await _modService.OpenModsFolderAsync(modsPath);
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }
}
