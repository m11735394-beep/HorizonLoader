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
        60,
        "Cyber",
        true);
}

public sealed record GodotOptimizationReport(
    string Preset,
    int FilesChanged,
    int KeysChanged,
    IReadOnlyList<string> ChangedKeys,
    IReadOnlyList<string> Warnings);

public sealed class GodotOptimizationService
{
    private static readonly string[] SettingsFileNames =
    [
        "settings.cfg",
        "config.cfg",
        "settings.ini",
        "user_settings.cfg",
        "user_settings.ini",
        "settings.json",
        "config.json",
        "project.godot"
    ];

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> PresetValues =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Cyber"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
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
                ["anti_aliasing"] = "2",
                ["fps_limit"] = "60",
                ["max_fps"] = "60"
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
                ["anti_aliasing"] = "2",
                ["fps_limit"] = "60",
                ["max_fps"] = "60"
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
                ["anti_aliasing"] = "4",
                ["fps_limit"] = "120",
                ["max_fps"] = "120"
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

            var json = File.ReadAllText(SettingsPath);
            var value = JsonSerializer.Deserialize<GodotOptimizationSettings>(json);
            if (value is null)
                return GodotOptimizationSettings.Default;

            return value with
            {
                FpsLimit = Math.Clamp(value.FpsLimit <= 0
                    ? MonitorFrequencyService.NormalizeFpsLimit(MonitorFrequencyService.GetPrimaryMonitorFrequencyHz())
                    : value.FpsLimit, 30, 500),
                Preset = NormalizePreset(value.Preset)
            };
        }
        catch
        {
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
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    public GodotLaunchPlan BuildLaunchPlan(GodotOptimizationSettings settings, string? manualArguments = null) =>
        LaunchArgumentsBuilder.BuildGodotPlan(
            settings.Renderer,
            settings.FpsLimit,
            manualArguments);

    public async Task<GodotOptimizationReport> ApplyPresetAsync(
        string? gamePath,
        string preset,
        int fpsLimit,
        CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var changedKeys = new List<string>();
        var filesChanged = 0;
        var normalizedPreset = NormalizePreset(preset);
        if (!PresetValues.TryGetValue(normalizedPreset, out var values))
            values = PresetValues["Balanced"];

        var settingsFiles = DiscoverSettingsFiles(gamePath);
        foreach (var path in settingsFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
                var result = PatchText(text, values, Math.Clamp(fpsLimit, 30, 500));
                if (!result.Changed)
                    continue;

                var backupPath = path + ".horizon.bak";
                if (!File.Exists(backupPath))
                    File.Copy(path, backupPath, false);

                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                await File.WriteAllTextAsync(temp, result.Text, new UTF8Encoding(false), cancellationToken)
                    .ConfigureAwait(false);
                File.Move(temp, path, true);

                filesChanged++;
                changedKeys.AddRange(result.ChangedKeys.Select(key => $"{Path.GetFileName(path)}:{key}"));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                warnings.Add($"{path}: {ex.GetBaseException().Message}");
            }
        }

        if (settingsFiles.Count == 0)
            warnings.Add("No known Godot settings file was found. The launcher did not invent unknown keys.");

        if (filesChanged == 0)
            warnings.Add("No recognized Godot graphics keys were changed; the game's exact config schema may differ.");

        return new GodotOptimizationReport(
            normalizedPreset,
            filesChanged,
            changedKeys.Count,
            changedKeys,
            warnings);
    }

    public static IReadOnlyList<string> DiscoverSettingsFiles(string? gamePath)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            var godotRoot = Path.Combine(appData, "Godot", "app_userdata", "The Long Drive");
            AddKnownFiles(godotRoot, candidates);
            AddKnownFiles(Path.Combine(appData, "Godot", "app_userdata", "TheLongDrive"), candidates);

            // The current new-test build has also been observed using a compact
            // TLD settings directory directly under %APPDATA%. Treat it as a
            // discovered config location, while still only patching keys that
            // already exist in the file.
            var tldRoot = Path.Combine(appData, "TLD");
            AddKnownFiles(tldRoot, candidates);
        }

        if (!string.IsNullOrWhiteSpace(gamePath))
        {
            var root = Path.GetFullPath(gamePath);
            AddKnownFiles(root, candidates);
            AddKnownFiles(Path.Combine(root, "user"), candidates);
            AddKnownFiles(Path.Combine(root, "userdata"), candidates);
            AddKnownFiles(Path.Combine(root, "config"), candidates);
        }

        return candidates.Where(File.Exists).ToList();
    }

    private static void AddKnownFiles(string root, ISet<string> target)
    {
        try
        {
            if (!Directory.Exists(root))
                return;

            foreach (var name in SettingsFileNames)
            {
                var path = Path.Combine(root, name);
                if (File.Exists(path))
                    target.Add(path);
            }
        }
        catch
        {
        }
    }

    private static (string Text, bool Changed, IReadOnlyList<string> ChangedKeys) PatchText(
        string text,
        IReadOnlyDictionary<string, string> values,
        int fpsLimit)
    {
        var changed = new List<string>();
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var original = lines[i];
            if (string.IsNullOrWhiteSpace(original) || original.TrimStart().StartsWith("#", StringComparison.Ordinal))
                continue;

            var keyMatch = Regex.Match(
                original,
                @"^(?<indent>\s*)(?<key>""?[\w./-]+""?)(?<separator>\s*[:=]\s*)(?<value>.*?)(?<comment>\s*(?:#|;).*)?$",
                RegexOptions.CultureInvariant);

            if (!keyMatch.Success)
                continue;

            var keyPath = keyMatch.Groups["key"].Value;
            var canonical = keyPath.Split('/').Last().Trim('"', '\'');
            foreach (var pair in values)
            {
                if (!IsKeyAlias(canonical, pair.Key))
                    continue;

                var replacement = pair.Value;
                if (pair.Key.Equals("fps_limit", StringComparison.OrdinalIgnoreCase) ||
                    pair.Key.Equals("max_fps", StringComparison.OrdinalIgnoreCase))
                {
                    replacement = fpsLimit.ToString();
                }

                var current = keyMatch.Groups["value"].Value.Trim();
                if (string.Equals(Unquote(current), replacement, StringComparison.OrdinalIgnoreCase))
                    break;

                var quoted = current.StartsWith("\"", StringComparison.Ordinal) ||
                             current.StartsWith("'", StringComparison.Ordinal);
                if (quoted && !bool.TryParse(replacement, out _) && !int.TryParse(replacement, out _))
                    replacement = $"\"{replacement}\"";

                lines[i] =
                    keyMatch.Groups["indent"].Value +
                    keyPath +
                    keyMatch.Groups["separator"].Value +
                    replacement +
                    keyMatch.Groups["comment"].Value;

                changed.Add(canonical);
                break;
            }
        }

        return (
            string.Join(Environment.NewLine, lines),
            changed.Count > 0,
            changed.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static bool IsKeyAlias(string actual, string expected) =>
        Normalize(actual).Equals(Normalize(expected), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string value) =>
        value.Replace("-", string.Empty, StringComparison.Ordinal)
             .Replace("_", string.Empty, StringComparison.Ordinal)
             .Replace(" ", string.Empty, StringComparison.Ordinal)
             .ToLowerInvariant();

    private static string Unquote(string value) =>
        value.Trim().Trim('"', '\'');

    private static string NormalizePreset(string? preset) =>
        preset?.Trim() switch
        {
            "Cyber" => "Cyber",
            "Quality" => "Quality",
            _ => "Balanced"
        };
}
