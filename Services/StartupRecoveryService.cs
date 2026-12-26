using System.IO;
using System.Text.Json;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed record SafeStartupReport(
    bool ConfigWasRecovered,
    bool CatalogWasInvalid,
    IReadOnlyList<string> Warnings);

public static class StartupRecoveryService
{
    public static SafeStartupReport PrepareSafeStartup()
    {
        var warnings = new List<string>();
        var configRecovered = false;
        var catalogInvalid = false;

        try
        {
            EnsureAppDirectory();
            var configPath = AppConfig.ConfigPath;

            if (File.Exists(configPath))
            {
                try
                {
                    using var stream = File.OpenRead(configPath);
                    using var document = JsonDocument.Parse(stream);

                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        throw new JsonException("Configuration root must be a JSON object.");
                }
                catch (Exception ex)
                {
                    configRecovered = true;
                    var backup = MakeRecoveryCopy(configPath, "config");
                    var recreated = TryCreateDefaultConfig(configPath, out var recreateError);

                    warnings.Add(
                        recreated
                            ? $"The saved configuration was invalid and has been replaced with a default configuration. Previous file: {backup}. Error: {ex.GetBaseException().Message}"
                            : $"The saved configuration was invalid and could not be replaced automatically. Previous file: {backup}. Error: {ex.GetBaseException().Message}. {recreateError}");
                }
            }
            else
            {
                if (TryCreateDefaultConfig(configPath, out var createError))
                    warnings.Add("A default configuration was created during safe startup.");
                else if (!string.IsNullOrWhiteSpace(createError))
                    warnings.Add("Default configuration could not be persisted during safe startup: " + createError);
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Configuration preflight was skipped: {ex.GetBaseException().Message}");
        }

        try
        {
            var catalogPath = Path.Combine(AppContext.BaseDirectory, "catalog.json");

            if (File.Exists(catalogPath))
            {
                try
                {
                    using var stream = File.OpenRead(catalogPath);
                    using var document = JsonDocument.Parse(stream);

                    if (document.RootElement.ValueKind != JsonValueKind.Array)
                        throw new JsonException("Catalog root must be a JSON array.");
                }
                catch (Exception ex)
                {
                    catalogInvalid = true;
                    var quarantine = MakeRecoveryCopy(catalogPath, "catalog");

                    Environment.SetEnvironmentVariable(
                        "HORIZON_LOADER_CATALOG_SAFE_MODE",
                        "1",
                        EnvironmentVariableTarget.Process);

                    warnings.Add(
                        $"The bundled catalog is invalid; online/cache fallback will be used. Quarantined copy: {quarantine}. Error: {ex.GetBaseException().Message}");
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Catalog preflight was skipped: {ex.GetBaseException().Message}");
        }

        return new SafeStartupReport(configRecovered, catalogInvalid, warnings);
    }

    private static void EnsureAppDirectory()
    {
        Directory.CreateDirectory(AppConfig.AppDirectory);
        Directory.CreateDirectory(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HorizonLoader"));
    }

    private static bool TryCreateDefaultConfig(string path, out string? error)
    {
        error = null;

        try
        {
            var config = CreateSafeDefaultConfig();
            var json = JsonSerializer.Serialize(
                config,
                new JsonSerializerOptions
                {
                    WriteIndented = true
                });

            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            try
            {
                File.WriteAllText(temporary, json);
                File.Move(temporary, path, true);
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

            return true;
        }
        catch (Exception ex)
        {
            error = ex.GetBaseException().Message;
            return false;
        }
    }

    private static AppConfig CreateSafeDefaultConfig()
    {
        var config = new AppConfig();

        if (string.IsNullOrWhiteSpace(config.ClientSessionId) ||
            !Guid.TryParse(config.ClientSessionId, out _))
        {
            config.ClientSessionId = Guid.NewGuid().ToString("N");
        }

        if (string.IsNullOrWhiteSpace(config.TargetGameVersion))
            config.TargetGameVersion = AppConfig.CurrentTestBuild;

        if (string.IsNullOrWhiteSpace(config.CatalogUrl))
            config.CatalogUrl = AppConfig.DefaultCatalogUrl;

        return config;
    }

    private static string MakeRecoveryCopy(string sourcePath, string prefix)
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader",
            "recovery");

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch
        {
            return sourcePath;
        }

        var name = $"{prefix}-invalid-{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.json";
        var target = Path.Combine(directory, name);

        try
        {
            File.Copy(sourcePath, target, false);
        }
        catch
        {
            target = sourcePath;
        }

        try
        {
            File.Delete(sourcePath);
        }
        catch
        {
        }

        return target;
    }
}
