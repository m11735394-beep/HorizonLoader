using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed record GodotOptimizationSettings(
    GodotRendererMode Renderer,
    int FpsLimit,
    string Preset,
    bool HighProcessPriority)
{
    public static GodotOptimizationSettings Default => new(
        GodotRendererMode.CompatibilityOpenGl,
        MonitorFrequencyService.GetPrimaryMonitorFrequencyHz(),
        "LegacyBalanced",
        true);
}

public sealed record GodotOptimizationReport(
    string Preset,
    int FilesChanged,
    int KeysChanged,
    IReadOnlyList<string> ChangedKeys,
    IReadOnlyList<string> Warnings);

public sealed record GodotVulkanFixReport(
    bool OverrideCreated,
    string OverridePath,
    string BackupPath,
    IReadOnlyList<string> ChangedSettings,
    IReadOnlyList<string> Warnings);

public sealed class GodotOptimizationService
{
    private const string OverrideFileName = "override.cfg";

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> OptionalTldPresetValues =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["LegacyBalanced"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["heathaze"] = "false",
                ["heat_haze"] = "false",
                ["car_smoke"] = "false",
                ["tyremarks"] = "false",
                ["tyre_marks"] = "false",
                ["volumetric_fog"] = "false",
                ["ssr"] = "false",
                ["ssao"] = "false",
                ["shadow_distance"] = "75",
                ["mirror_resolution"] = "half",
                ["mirrors_resolution"] = "half",
                ["mirror_update_interval"] = "4",
                ["mirror_update_every_nth_frame"] = "4",
                ["msaa"] = "2",
                ["anti_aliasing"] = "2"
            },
            ["Balanced"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["heathaze"] = "false",
                ["heat_haze"] = "false",
                ["car_smoke"] = "false",
                ["tyremarks"] = "false",
                ["tyre_marks"] = "false",
                ["volumetric_fog"] = "false",
                ["ssr"] = "false",
                ["ssao"] = "false",
                ["shadow_distance"] = "100",
                ["mirror_resolution"] = "half",
                ["mirrors_resolution"] = "half",
                ["mirror_update_interval"] = "2",
                ["mirror_update_every_nth_frame"] = "2",
                ["msaa"] = "2",
                ["anti_aliasing"] = "2"
            },
            ["Quality"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["heathaze"] = "true",
                ["heat_haze"] = "true",
                ["car_smoke"] = "true",
                ["tyremarks"] = "true",
                ["tyre_marks"] = "true",
                ["volumetric_fog"] = "true",
                ["ssr"] = "true",
                ["ssao"] = "true",
                ["shadow_distance"] = "175",
                ["mirror_resolution"] = "full",
                ["mirrors_resolution"] = "full",
                ["mirror_update_interval"] = "1",
                ["mirror_update_every_nth_frame"] = "1",
                ["msaa"] = "4",
                ["anti_aliasing"] = "4"
            }
        };

    public static string SettingsPath =>
        Path.Combine(AppConfig.AppDirectory, "godot_optimization.json");

    public GodotOptimizationSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return GodotOptimizationSettings.Default;

            var value = JsonSerializer.Deserialize<GodotOptimizationSettings>(File.ReadAllText(SettingsPath));
            if (value is null)
                return GodotOptimizationSettings.Default;

            return value with
            {
                FpsLimit = Math.Clamp(
                    value.FpsLimit <= 0 ? MonitorFrequencyService.GetPrimaryMonitorFrequencyHz() : value.FpsLimit,
                    30,
                    500),
                Preset = NormalizePreset(value.Preset)
            };
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Godot optimization profile load failed: {ex.GetBaseException().Message}");
            return GodotOptimizationSettings.Default;
        }
    }

    public async Task SaveSettingsAsync(
        GodotOptimizationSettings settings,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(AppConfig.AppDirectory);
        var normalized = settings with
        {
            FpsLimit = Math.Clamp(settings.FpsLimit, 30, 500),
            Preset = NormalizePreset(settings.Preset)
        };

        var temp = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(
                temp,
                JsonSerializer.Serialize(normalized, new JsonSerializerOptions { WriteIndented = true }),
                Encoding.UTF8,
                cancellationToken).ConfigureAwait(false);
            File.Move(temp, SettingsPath, true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
            catch (Exception ex)
            {
                LauncherLogger.Warning($"Temporary optimization profile cleanup failed: {ex.GetBaseException().Message}");
            }
        }
    }

    public GodotLaunchPlan BuildLaunchPlan(GodotOptimizationSettings settings, string? manualArguments = null) =>
        LaunchArgumentsBuilder.BuildGodotPlan(settings.Renderer, settings.FpsLimit, manualArguments);

    public async Task<GodotOptimizationReport> ApplyPresetAsync(
        string? gamePath,
        string preset,
        int fpsLimit,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            return new GodotOptimizationReport(
                NormalizePreset(preset),
                0,
                0,
                Array.Empty<string>(),
                new[] { "The Long Drive game path is not configured or does not exist." });
        }

        var warnings = new List<string>();
        var changedKeys = new List<string>();
        var normalizedPreset = NormalizePreset(preset);
        var normalizedFps = Math.Clamp(fpsLimit, 30, 500);
        var overridePath = Path.Combine(Path.GetFullPath(gamePath), OverrideFileName);

        try
        {
            var existing = File.Exists(overridePath)
                ? await File.ReadAllTextAsync(overridePath, cancellationToken).ConfigureAwait(false)
                : string.Empty;

            var backupPath = overridePath + ".horizon.bak";
            if (File.Exists(overridePath) && !File.Exists(backupPath))
                File.Copy(overridePath, backupPath, false);

            var text = EnsureSetting(existing, "application/run/max_fps", normalizedFps.ToString(), changedKeys);
            text = EnsureSetting(text, "display/window/vsync/vsync_mode", "0", changedKeys);
            text = EnsureSetting(text, "rendering/renderer/rendering_method", "gl_compatibility", changedKeys);
            text = EnsureSetting(text, "rendering/renderer/rendering_method.mobile", "gl_compatibility", changedKeys);

            if (OptionalTldPresetValues.TryGetValue(normalizedPreset, out var optionalValues))
            {
                var existingSettingFiles = DiscoverSettingsFiles(gamePath);
                foreach (var path in existingSettingFiles.Where(path => !path.Equals(overridePath, StringComparison.OrdinalIgnoreCase)))
                {
                    try
                    {
                        var source = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
                        var result = PatchExistingTldKeys(source, optionalValues);
                        if (!result.Changed)
                            continue;

                        var backup = path + ".horizon.bak";
                        if (!File.Exists(backup))
                            File.Copy(path, backup, false);

                        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                        await File.WriteAllTextAsync(temp, result.Text, new UTF8Encoding(false), cancellationToken)
                            .ConfigureAwait(false);
                        File.Move(temp, path, true);
                        changedKeys.AddRange(result.ChangedKeys.Select(k => $"{Path.GetFileName(path)}:{k}"));
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"{path}: {ex.GetBaseException().Message}");
                    }
                }
            }

            if (changedKeys.Count > 0)
            {
                var temp = overridePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                await File.WriteAllTextAsync(temp, text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
                File.Move(temp, overridePath, true);
                changedKeys.AddRange(new[] { "application/run/max_fps", "display/window/vsync/vsync_mode", "rendering/renderer/rendering_method" }.Where(k => !changedKeys.Contains(k, StringComparer.OrdinalIgnoreCase)));
            }

            return new GodotOptimizationReport(
                normalizedPreset,
                File.Exists(overridePath) ? 1 : 0,
                changedKeys.Count,
                changedKeys.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                warnings);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            warnings.Add(ex.GetBaseException().Message);
            LauncherLogger.Error("Godot optimization preset application failed.", ex);
            return new GodotOptimizationReport(
                normalizedPreset,
                0,
                changedKeys.Count,
                changedKeys,
                warnings);
        }
    }

    public async Task<GodotVulkanFixReport> FixVulkanCrashAsync(
        string? gamePath,
        CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var changed = new List<string>();

        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            return new GodotVulkanFixReport(
                false,
                string.Empty,
                string.Empty,
                changed,
                new[] { "The Long Drive game path is not configured or does not exist." });
        }

        var root = Path.GetFullPath(gamePath);
        var overridePath = Path.Combine(root, OverrideFileName);
        var backupPath = overridePath + ".horizon.vulkan.bak";

        try
        {
            var existing = File.Exists(overridePath)
                ? await File.ReadAllTextAsync(overridePath, cancellationToken).ConfigureAwait(false)
                : string.Empty;

            if (File.Exists(overridePath) && !File.Exists(backupPath))
                File.Copy(overridePath, backupPath, false);

            var text = EnsureSetting(existing, "rendering/renderer/rendering_method", "gl_compatibility", changed);
            text = EnsureSetting(text, "rendering/renderer/rendering_method.mobile", "gl_compatibility", changed);
            text = EnsureSetting(text, "display/window/vsync/vsync_mode", "0", changed);

            var temp = overridePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllTextAsync(temp, text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            File.Move(temp, overridePath, true);

            return new GodotVulkanFixReport(
                true,
                overridePath,
                File.Exists(backupPath) ? backupPath : string.Empty,
                changed.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                warnings);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LauncherLogger.Error("Godot Vulkan crash recovery failed.", ex);
            warnings.Add(ex.GetBaseException().Message);
            return new GodotVulkanFixReport(
                false,
                overridePath,
                File.Exists(backupPath) ? backupPath : string.Empty,
                changed,
                warnings);
        }
    }

    public static IReadOnlyList<string> DiscoverSettingsFiles(string? gamePath)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        if (!string.IsNullOrWhiteSpace(appData))
        {
            AddKnownFiles(Path.Combine(appData, "Godot", "app_userdata", "The Long Drive"), candidates);
            AddKnownFiles(Path.Combine(appData, "Godot", "app_userdata", "TheLongDrive"), candidates);
        }

        if (!string.IsNullOrWhiteSpace(gamePath))
        {
            try
            {
                var root = Path.GetFullPath(gamePath);
                AddKnownFiles(root, candidates);
                AddKnownFiles(Path.Combine(root, "user"), candidates);
                AddKnownFiles(Path.Combine(root, "userdata"), candidates);
                AddKnownFiles(Path.Combine(root, "config"), candidates);
            }
            catch (Exception ex)
            {
                LauncherLogger.Warning($"Godot settings path normalization failed: {ex.GetBaseException().Message}");
            }
        }

        return candidates.Where(File.Exists).ToList();
    }

    private static void AddKnownFiles(string root, ISet<string> target)
    {
        try
        {
            if (!Directory.Exists(root))
                return;

            foreach (var name in new[]
                     {
                         "settings.cfg", "config.cfg", "settings.ini", "user_settings.cfg", "user_settings.ini",
                         "settings.json", "config.json", "project.godot", OverrideFileName
                     })
            {
                var path = Path.Combine(root, name);
                if (File.Exists(path))
                    target.Add(path);
            }
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Godot settings scan failed for '{root}': {ex.GetBaseException().Message}");
        }
    }

    private static string EnsureSetting(
        string text,
        string keyPath,
        string value,
        ICollection<string> changedKeys)
    {
        var normalized = text.Replace("
", "
", StringComparison.Ordinal);
        var lines = normalized.Split('
').ToList();
        var slash = keyPath.IndexOf('/');
        if (slash <= 0)
            throw new ArgumentException("Invalid project setting path.", nameof(keyPath));

        var section = keyPath[..slash];
        var key = keyPath[(slash + 1)..];
        var sectionStart = lines.FindIndex(line =>
            line.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase));

        if (sectionStart < 0)
        {
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                lines.Add(string.Empty);
            lines.Add($"[{section}]");
            lines.Add($"{key}={FormatValue(value, key)}");
            changedKeys.Add(keyPath);
            return string.Join(Environment.NewLine, lines);
        }

        var end = lines.Count;
        for (var i = sectionStart + 1; i < lines.Count; i++)
        {
            if (lines[i].TrimStart().StartsWith("[", StringComparison.Ordinal))
            {
                end = i;
                break;
            }
        }

        for (var i = sectionStart + 1; i < end; i++)
        {
            var match = Regex.Match(lines[i], $@"^(?<indent>\s*){Regex.Escape(key)}\s*=\s*(?<value>.*)$");
            if (!match.Success)
                continue;

            var current = Unquote(match.Groups["value"].Value.Trim());
            if (string.Equals(current, value, StringComparison.OrdinalIgnoreCase))
                return string.Join(Environment.NewLine, lines);

            lines[i] = $"{match.Groups["indent"].Value}{key}={FormatValue(value, key)}";
            changedKeys.Add(keyPath);
            return string.Join(Environment.NewLine, lines);
        }

        lines.Insert(end, $"{key}={FormatValue(value, key)}");
        changedKeys.Add(keyPath);
        return string.Join(Environment.NewLine, lines);
    }

    private static string FormatValue(string value, string key) =>
        key.EndsWith("rendering_method", StringComparison.OrdinalIgnoreCase)
            ? $"\"{value}\""
            : value;

    private static (string Text, bool Changed, IReadOnlyList<string> ChangedKeys) PatchExistingTldKeys(
        string text,
        IReadOnlyDictionary<string, string> values)
    {
        var changed = new List<string>();
        var lines = text.Replace("
", "
", StringComparison.Ordinal).Split('
').ToList();

        for (var i = 0; i < lines.Count; i++)
        {
            var original = lines[i];
            var match = Regex.Match(
                original,
                @"^(?<indent>\s*)(?<key>""?[w./-]+""?)\s*[:=]\s*(?<value>.*?)(?<comment>\s*(?:#|;).*)?$",
                RegexOptions.CultureInvariant);

            if (!match.Success)
                continue;

            var actualKey = match.Groups["key"].Value.Trim('"', ''');
            var canonical = actualKey.Split('/').Last();
            var pair = values.FirstOrDefault(p => Normalize(p.Key).Equals(Normalize(canonical), StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(pair.Key))
                continue;

            var current = Unquote(match.Groups["value"].Value.Trim());
            if (string.Equals(current, pair.Value, StringComparison.OrdinalIgnoreCase))
                continue;

            var replacement = pair.Value;
            if (bool.TryParse(pair.Value, out _ ) || int.TryParse(pair.Value, out _))
                replacement = pair.Value;
            else
                replacement = $"\"{pair.Value}\"";

            lines[i] = $"{match.Groups["indent"].Value}{actualKey}={replacement}{match.Groups["comment"].Value}";
            changed.Add(canonical);
        }

        return (string.Join(Environment.NewLine, lines), changed.Count > 0, changed.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static string Normalize(string value) =>
        value.Replace("-", string.Empty, StringComparison.Ordinal)
             .Replace("_", string.Empty, StringComparison.Ordinal)
             .Replace(" ", string.Empty, StringComparison.Ordinal)
             .ToLowerInvariant();

    private static string Unquote(string value) => value.Trim().Trim('"', '\'');
    private static string NormalizePreset(string? preset) =>
        preset?.Trim() switch
        {
            "Cyber" => "Cyber",
            "Quality" => "Quality",
            "Balanced" => "Balanced",
            "LegacyBalanced" => "LegacyBalanced",
            _ => "LegacyBalanced"
        };
}
