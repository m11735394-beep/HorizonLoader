using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using BepInEx;

namespace HorizonInGameMenu;

internal sealed class HorizonLegacyBugfixesProxy
{
    private const string ConfigFileName = "config.json";

    private static readonly IReadOnlyDictionary<string, string> ConfigKeys =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["AntiFallThroughMap"] = "LegacyAntiFallThroughMapEnabled",
            ["AntiPartExplosion"] = "LegacyAntiPartExplosionEnabled",
            ["FuelWeightCalculation"] = "LegacyFuelWeightCalculationEnabled",
            ["CustomRadioErrorGuard"] = "LegacyCustomRadioErrorGuardEnabled",
            ["SteeringInputRecovery"] = "LegacySteeringInputRecoveryEnabled",
            ["AntiCarStick"] = "LegacyAntiCarStickEnabled",
            ["AntiTrailerWhip"] = "LegacyAntiTrailerWhipEnabled"
        };

    private Type? _runtimeType;
    private MethodInfo? _setFixEnabled;
    private MethodInfo? _recoverSteeringInput;
    private MethodInfo? _separateNearbyVehicles;
    private HorizonLegacyBugfixesStatus _status = HorizonLegacyBugfixesStatus.Disabled;

    public HorizonLegacyBugfixesStatus Status => _status;

    public bool RuntimeAvailable =>
        _runtimeType is not null &&
        _setFixEnabled is not null;

    public void Refresh()
    {
        EnsureRuntimeMethods();

        // Config is the authoritative UI source. Reflection into HorizonCore is
        // optional and must never hide the seven controls while the runtime boots.
        _status = LoadConfigStatus();
    }

    public void SetEnabled(string key, bool enabled)
    {
        SetConfigBoolean(key, enabled);
        EnsureRuntimeMethods();

        try
        {
            _setFixEnabled?.Invoke(null, new object[] { key, enabled });
        }
        catch
        {
            // The config value is already persisted; HorizonCore will consume it
            // when its singleton component becomes available.
        }

        Refresh();
    }

    public void RecoverSteeringInput()
    {
        EnsureRuntimeMethods();
        try
        {
            _recoverSteeringInput?.Invoke(null, null);
        }
        catch
        {
        }
    }

    public void SeparateNearbyVehicles()
    {
        EnsureRuntimeMethods();
        try
        {
            _separateNearbyVehicles?.Invoke(null, null);
        }
        catch
        {
        }
    }

    private void EnsureRuntimeMethods()
    {
        if (_runtimeType is not null &&
            _setFixEnabled is not null &&
            _recoverSteeringInput is not null &&
            _separateNearbyVehicles is not null)
        {
            return;
        }

        var runtimeType = FindRuntimeType();
        if (runtimeType is null)
            return;

        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
        _runtimeType = runtimeType;
        _setFixEnabled = runtimeType.GetMethod("SetFixEnabled", flags);
        _recoverSteeringInput = runtimeType.GetMethod("RecoverSteeringInput", flags);
        _separateNearbyVehicles = runtimeType.GetMethod("SeparateNearbyVehicles", flags);
    }

    private static Type? FindRuntimeType()
    {
        try
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = assembly.GetType("HorizonCore.HorizonLegacyBugfixes", false);
                    if (type is not null)
                        return type;
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        var gameRoot = Paths.GameRootPath;
        var candidates = new[]
        {
            Path.Combine(gameRoot, "HorizonCore", "HorizonCore.Runtime.dll"),
            Path.Combine(gameRoot, "BepInEx", "plugins", "HorizonLoader", "HorizonCore.Runtime.dll")
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path))
                continue;

            try
            {
                var assembly = Assembly.LoadFrom(path);
                var type = assembly.GetType("HorizonCore.HorizonLegacyBugfixes", false);
                if (type is not null)
                    return type;
            }
            catch
            {
            }
        }

        return null;
    }

    private static HorizonLegacyBugfixesStatus LoadConfigStatus()
    {
        try
        {
            var path = GetConfigPath();
            if (!File.Exists(path))
                return HorizonLegacyBugfixesStatus.Disabled;

            var json = File.ReadAllText(path);
            return new HorizonLegacyBugfixesStatus(
                ReadBoolean(json, "LegacyAntiFallThroughMapEnabled"),
                ReadBoolean(json, "LegacyAntiPartExplosionEnabled"),
                ReadBoolean(json, "LegacyFuelWeightCalculationEnabled"),
                ReadBoolean(json, "LegacyCustomRadioErrorGuardEnabled"),
                ReadBoolean(json, "LegacySteeringInputRecoveryEnabled"),
                ReadBoolean(json, "LegacyAntiCarStickEnabled"),
                ReadBoolean(json, "LegacyAntiTrailerWhipEnabled"));
        }
        catch
        {
            return HorizonLegacyBugfixesStatus.Disabled;
        }
    }

    private static void SetConfigBoolean(string key, bool enabled)
    {
        if (!ConfigKeys.TryGetValue(key, out var configKey))
            return;

        try
        {
            var path = GetConfigPath();
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var json = File.Exists(path) ? File.ReadAllText(path) : "{}";
            if (string.IsNullOrWhiteSpace(json))
                json = "{}";

            var value = enabled ? "true" : "false";
            var pattern = "(\"" + Regex.Escape(configKey) + "\"\\s*:\\s*)(true|false)";

            if (Regex.IsMatch(json, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                json = Regex.Replace(
                    json,
                    pattern,
                    match => match.Groups[1].Value + value,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            else
            {
                var closingBrace = json.LastIndexOf('}');
                if (closingBrace < 0)
                {
                    json = "{\"" + configKey + "\":" + value + "}";
                }
                else
                {
                    var prefix = json.Substring(0, closingBrace).TrimEnd();
                    var comma = prefix.Length > 0 && prefix[prefix.Length - 1] != '{';
                    json = prefix +
                           (comma ? "," : string.Empty) +
                           "\"" + configKey + "\":" + value +
                           json.Substring(closingBrace);
                }
            }

            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, json);
                if (File.Exists(path))
                    File.Delete(path);
                File.Move(temporary, path);
            }
            finally
            {
                try
                {
                    if (File.Exists(temporary))
                        File.Delete(temporary);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    private static bool ReadBoolean(string json, string key)
    {
        var pattern = "\"" + Regex.Escape(key) + "\"\\s*:\\s*(true|false)";
        var match = Regex.Match(json, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success &&
               string.Equals(match.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetConfigPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader",
            ConfigFileName);
    }
}

internal sealed class HorizonLegacyBugfixesStatus
{
    public static HorizonLegacyBugfixesStatus Disabled { get; } =
        new HorizonLegacyBugfixesStatus(false, false, false, false, false, false, false);

    public bool AntiFallThroughMapEnabled { get; }
    public bool AntiPartExplosionEnabled { get; }
    public bool FuelWeightCalculationEnabled { get; }
    public bool CustomRadioErrorGuardEnabled { get; }
    public bool SteeringInputRecoveryEnabled { get; }
    public bool AntiCarStickEnabled { get; }
    public bool AntiTrailerWhipEnabled { get; }

    public HorizonLegacyBugfixesStatus(
        bool antiFallThroughMapEnabled,
        bool antiPartExplosionEnabled,
        bool fuelWeightCalculationEnabled,
        bool customRadioErrorGuardEnabled,
        bool steeringInputRecoveryEnabled,
        bool antiCarStickEnabled,
        bool antiTrailerWhipEnabled)
    {
        AntiFallThroughMapEnabled = antiFallThroughMapEnabled;
        AntiPartExplosionEnabled = antiPartExplosionEnabled;
        FuelWeightCalculationEnabled = fuelWeightCalculationEnabled;
        CustomRadioErrorGuardEnabled = customRadioErrorGuardEnabled;
        SteeringInputRecoveryEnabled = steeringInputRecoveryEnabled;
        AntiCarStickEnabled = antiCarStickEnabled;
        AntiTrailerWhipEnabled = antiTrailerWhipEnabled;
    }
}
