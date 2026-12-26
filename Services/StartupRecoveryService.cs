using System.IO;
using System.Text.Json;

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
            var configPath = Models.AppConfig.ConfigPath;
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
                    warnings.Add(
                        $"The saved configuration was reset because it was invalid. Previous file: {backup}. Error: {ex.GetBaseException().Message}");
                }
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

    private static string MakeRecoveryCopy(string sourcePath, string prefix)
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader",
            "recovery");
        Directory.CreateDirectory(directory);

        var name = $"{prefix}-invalid-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.json";
        var target = Path.Combine(directory, name);

        try
        {
            File.Copy(sourcePath, target, false);
            File.Delete(sourcePath);
            return target;
        }
        catch
        {
            return sourcePath;
        }
    }
}
