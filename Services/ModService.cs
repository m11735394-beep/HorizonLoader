using System.Globalization;
using System.Text;
using System.Security.Cryptography;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed class ModService
{
    private static readonly Dictionary<string, string> _translationCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Task<string>> _githubReadmeCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<GitHubRelease?>> _githubReleaseCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim _githubDiscoveryGate = new(1, 1);
    private static readonly SemaphoreSlim _legacyRegistryGate = new(1, 1);
    private static readonly SemaphoreSlim _companionInstallGate = new(1, 1);

    private static readonly SemaphoreSlim _legacyDependencyInstallGate = new(1, 1);

    private sealed record LegacyDependencySpec(
        string Key,
        string DisplayName,
        string Version,
        string Id,
        string[] AssemblyNames,
        string[] FileNames,
        string[] TriggerFileNames,
        string DownloadUrl,
        string FallbackUrl);

    private static readonly IReadOnlyDictionary<string, LegacyDependencySpec> KnownLegacyDependencies =
        new Dictionary<string, LegacyDependencySpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["amt"] = new LegacyDependencySpec(
                "amt",
                "Advanced Modding Toolkit [AMT]",
                "0.14",
                "amt",
                new[] { "#!AMT", "AMT" },
                new[] { "#!AMT.dll", "AMT.dll", "__AMT.dll" },
                new[] { "BackpackMod.dll" },
                "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/mods_mirror/amt/__AMT.dll",
                "https://gitlab.com/KolbenLP/WorkshopTLDMods/-/raw/WorkshopDatabase8.6/__AMT.dll"),
            ["runden-ai"] = new LegacyDependencySpec(
                "runden-ai",
                "RUNDEN AI Traffic",
                "69.1",
                "ai-traffic",
                new[] { "RUNDEN_AI" },
                new[] { "RUNDEN_AI.dll" },
                new[] { "PoliceMod.zip", "PoliceMod.dll" },
                "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/mods_mirror/ai-traffic/RUNDEN_AI.dll",
                "https://gitlab.com/KolbenLP/WorkshopTLDMods/-/raw/WorkshopDatabase8.6/RUNDEN_AI.dll")
        };

    private readonly UpdateService _updateService = new();
    private static readonly ModArchiveValidator RemoteArchiveValidator = new();

    private static readonly SemaphoreSlim _bepInExInstallGate = new(1, 1);
    private const string HorizonCoreBackendArchiveName = "BepInEx.Backend.zip";
    private const string HorizonCoreBackendVersion = "5.4.23.2";
    private static readonly SemaphoreSlim _horizonCoreInstallGate = new(1, 1);
    private static readonly object _legacyLoaderRetrySync = new();
    private static readonly Dictionary<string, DateTimeOffset> _legacyLoaderRetryAfter = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan LegacyLoaderFailureCooldown = TimeSpan.FromMinutes(10);
    private static readonly SemaphoreSlim _configSaveGate = new(1, 1);
    private static readonly TimeSpan GitHubDiscoveryCacheDuration = TimeSpan.FromHours(1);
    private static readonly TimeSpan LegacyTldRegistryCacheDuration = TimeSpan.FromHours(1);
    private static readonly TimeSpan CommunityTldJsonCacheDuration = TimeSpan.FromHours(1);
    private static readonly TimeSpan CatalogCacheDuration = TimeSpan.FromHours(1);
    private const string LegacyTldRegistryUrl = "https://gitlab.com/KolbenLP/WorkshopTLDMods/-/raw/WorkshopDatabase8.6/Workshop/modlist_3.json";
    private const string LegacyTldRegistrySource = "https://gitlab.com/KolbenLP/WorkshopTLDMods/-/tree/WorkshopDatabase8.6/Workshop";
    private const string MirrorCatalogUrl = "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/catalog.json";
    private const string LegacyTldLoaderRawBaseUrl = "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/tools/tldmodloader/";
    private static readonly Dictionary<string, string> _githubBannerCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> _githubYouTubeCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<NexusModMetadata>> _nexusMetadataCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object _githubCacheLock = new();
    private static string _githubToken = string.Empty;
    public sealed record ModLoaderInfo(bool IsInstalled, string Status, string DetectedFile, bool IsBepInEx);
    public sealed record LauncherUpdateInfo(
        string CurrentVersion,
        string LatestVersion,
        string DownloadUrl,
        string ExpectedSha256,
        bool IsUpdateAvailable);
    public sealed record LauncherUpdateProgress(double Percent, string Status);

    public sealed record AutoPerformanceProfile(
        string Key,
        int ProcessorCount,
        long TotalAvailableMemoryBytes,
        ProcessPriorityClass PriorityClass,
        IntPtr ProcessorAffinity,
        long MinimumWorkingSetBytes);

    private sealed class ArchiveInstallManifest
    {
        public ArchiveInstallManifest() { }

        public string ModId { get; set; } = string.Empty;
        public string InstallRoot { get; set; } = string.Empty;
        public List<ArchiveInstallFile> Files { get; set; } = new();
    }

    private sealed class ArchiveInstallFile
    {
        public ArchiveInstallFile() { }

        public string RelativePath { get; set; } = string.Empty;
        public string? BackupPath { get; set; }
        public string? BackupDisabledPath { get; set; }
    }

    public string LastLoaderPreparationWarning { get; private set; } = string.Empty;
    public string LastDependencyPreparationWarning { get; private set; } = string.Empty;

    public static HttpClient SharedHttpClient => Http;
    private static readonly HttpClient Http = CreateHttpClient();
    // GitHub downloads are redirected manually so the User-Agent/Accept headers
    // survive CDN redirects while Authorization is restricted to GitHub itself.
    private static readonly HttpClient GitHubHttp = CreateGitHubHttpClient();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
        WriteIndented = true
    };
    private const string GitHubRequestUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) HorizonLoader/1.1";
    private const string GitHubDownloadAccept = "application/octet-stream,*/*";

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = 8,
            ConnectTimeout = TimeSpan.FromSeconds(15)
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(90)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader/1.1");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json, image/*, text/plain, */*");
        return client;
    }

    private static HttpClient CreateGitHubHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = 8,
            ConnectTimeout = TimeSpan.FromSeconds(15)
        };

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(90)
        };
    }

    public AppConfig LoadConfig()
    {
        Directory.CreateDirectory(AppConfig.AppDirectory);

        AppConfig? config = null;
        string? migratedFrom = null;
        if (File.Exists(AppConfig.ConfigPath))
        {
            try
            {
                var rawConfig = File.ReadAllText(AppConfig.ConfigPath);
                string? legacyGitHubToken = null;
                try
                {
                    using var document = JsonDocument.Parse(rawConfig);
                    if (document.RootElement.TryGetProperty("GitHubToken", out var legacyTokenElement) &&
                        legacyTokenElement.ValueKind == JsonValueKind.String)
                    {
                        legacyGitHubToken = legacyTokenElement.GetString();
                    }
                }
                catch
                {
                }

                config = JsonSerializer.Deserialize<AppConfig>(rawConfig, JsonOptions);
                if (config is not null &&
                    string.IsNullOrWhiteSpace(config.GitHubToken) &&
                    !string.IsNullOrWhiteSpace(legacyGitHubToken))
                {
                    config.GitHubToken = legacyGitHubToken;
                }
            }
            catch
            {
                // Keep the damaged file for manual recovery and fall back safely.
            }
        }
        else
        {
            var roamingConfig = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "HorizonLoader", "config.json");
            var legacyCandidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "config.json"),
                roamingConfig
            };

            foreach (var candidate in legacyCandidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(candidate) ||
                    string.Equals(Path.GetFullPath(candidate), Path.GetFullPath(AppConfig.ConfigPath), StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    var legacyJson = File.ReadAllText(candidate);
                    string? legacyGitHubToken = null;
                    try
                    {
                        using var document = JsonDocument.Parse(legacyJson);
                        if (document.RootElement.TryGetProperty("GitHubToken", out var legacyTokenElement) &&
                            legacyTokenElement.ValueKind == JsonValueKind.String)
                        {
                            legacyGitHubToken = legacyTokenElement.GetString();
                        }
                    }
                    catch
                    {
                    }

                    var migratedConfig = JsonSerializer.Deserialize<AppConfig>(legacyJson, JsonOptions);
                    if (migratedConfig is null) continue;

                    if (string.IsNullOrWhiteSpace(migratedConfig.GitHubToken) &&
                        !string.IsNullOrWhiteSpace(legacyGitHubToken))
                    {
                        migratedConfig.GitHubToken = legacyGitHubToken;
                    }

                    config = migratedConfig;
                    migratedFrom = candidate;
                    break;
                }
                catch
                {
                    // An unreadable old location must not prevent startup.
                }
            }
        }

        config ??= CreateDefaultConfig();

        // One stable anonymous identity is shared by the launcher and the game companion.
        if (!Guid.TryParse(config.ClientSessionId, out var clientSessionId))
            config.ClientSessionId = Guid.NewGuid().ToString("N");
        else
            config.ClientSessionId = clientSessionId.ToString("N");

        if (string.IsNullOrWhiteSpace(config.CatalogUrl) ||
            config.CatalogUrl.Contains("HorizonLoaderCatalog", StringComparison.OrdinalIgnoreCase) ||
            config.CatalogUrl.Contains("HorizonLoader-/main", StringComparison.OrdinalIgnoreCase))
        {
            config.CatalogUrl = AppConfig.DefaultCatalogUrl;
        }

        if (string.IsNullOrWhiteSpace(config.GamePath))
            config.GamePath = FindGamePath();

        if (!string.IsNullOrWhiteSpace(config.GamePath))
        {
            var detectedBuild = DetectInstalledGameBranch(config.GamePath);
            if (!string.IsNullOrWhiteSpace(detectedBuild))
                config.TargetGameVersion = detectedBuild;
        }

        if (string.IsNullOrWhiteSpace(config.TargetGameVersion))
            config.TargetGameVersion = AppConfig.CurrentTestBuild;

        // The 2024+ BepInEx layout always wins when the selected target is
        // current or BepInEx is physically installed in the game directory.
        // This also repairs stale 2023 Documents\\TheLongDrive\\Mods paths.
        if (GameVersionDetector.IsGodot2026(config.TargetGameVersion))
        {
            config.ModsPath = GodotModManager.ResolveModsPath(config.GamePath);
        }
        else if (AppConfig.IsCurrentTestGameVersion(config.TargetGameVersion) ||
                 HasBepInExInstallation(config.GamePath))
        {
            config.ModsPath = Path.Combine(config.GamePath, "BepInEx", "plugins");
        }
        else if (AppConfig.IsLegacyGameVersion(config.TargetGameVersion))
        {
            config.ModsPath = AppConfig.DocumentsModsPath;
        }
        else if (string.IsNullOrWhiteSpace(config.ModsPath))
        {
            config.ModsPath = ResolveModsPath(config.GamePath);
        }

        ConfigureGitHubToken(config.GitHubToken);

        // Write the canonical copy now, before any WPF controls are created.
        var temporaryPath = AppConfig.ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(config, JsonOptions), Encoding.UTF8);
            File.Move(temporaryPath, AppConfig.ConfigPath, true);

            if (!string.IsNullOrWhiteSpace(migratedFrom))
            {
                try { File.Delete(migratedFrom); } catch { }
            }
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
        }

        return config;
    }

    public Task<AppConfig> LoadConfigAsync(CancellationToken cancellationToken = default) =>
        Task.Run(LoadConfig, cancellationToken);

    public void SaveConfig(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        ConfigureGitHubToken(config.GitHubToken);
        var json = JsonSerializer.Serialize(config, JsonOptions);

        _configSaveGate.Wait();
        try
        {
            WriteConfigSnapshot(json);
        }
        finally
        {
            _configSaveGate.Release();
        }
    }

    public async Task SaveConfigAsync(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        ConfigureGitHubToken(config.GitHubToken);
        var json = JsonSerializer.Serialize(config, JsonOptions);

        await _configSaveGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await WriteConfigSnapshotAsync(json).ConfigureAwait(false);
        }
        finally
        {
            _configSaveGate.Release();
        }
    }

    private static void WriteConfigSnapshot(string json)
    {
        Directory.CreateDirectory(AppConfig.AppDirectory);
        var temporaryPath = AppConfig.ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
            File.Move(temporaryPath, AppConfig.ConfigPath, true);
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
        }
    }

    private static async Task WriteConfigSnapshotAsync(string json)
    {
        Directory.CreateDirectory(AppConfig.AppDirectory);
        var temporaryPath = AppConfig.ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, json, new UTF8Encoding(false)).ConfigureAwait(false);
            File.Move(temporaryPath, AppConfig.ConfigPath, true);
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
        }
    }

    private static async Task<List<ModItem>?> TryLoadCatalogCacheAsync(CancellationToken ct)
    {
        var cachePath = Path.Combine(AppConfig.CacheDirectory, "catalog_cache_v2.json");
        if (!File.Exists(cachePath)) return null;

        try
        {
            var json = await File.ReadAllTextAsync(cachePath, ct);
            var cached = await Task.Run(
                () => JsonSerializer.Deserialize<CatalogCacheV2>(json, JsonOptions), ct);

            if (cached is null ||
                cached.Items.Count == 0 ||
                cached.FetchedAtUtc > DateTimeOffset.UtcNow.AddMinutes(5) ||
                DateTimeOffset.UtcNow - cached.FetchedAtUtc >= CatalogCacheDuration)
            {
                return null;
            }

            return cached.Items;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private static List<ModItem> DeserializeCatalogItems(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("The bundled mod catalog root must be a JSON array.");

        var items = new List<ModItem>(document.RootElement.GetArrayLength());
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                continue;

            try
            {
                var item = entry.Deserialize<ModItem>(JsonOptions);
                if (item is not null &&
                    !string.IsNullOrWhiteSpace(item.Id) &&
                    !string.IsNullOrWhiteSpace(item.Name))
                {
                    items.Add(item);
                }
            }
            catch (JsonException)
            {
                // A malformed optional record must not hide every valid catalog item.
            }
            catch (NotSupportedException)
            {
                // Skip only the unsupported record and keep parsing the rest.
            }
        }

        return items;
    }

    /// <summary>
    /// Produces a stable comparison key for catalog names and local DLL names.
    /// It ignores known file extensions and trailing versions such as
    /// "(v2.5.0)" or "_2.5.0".
    /// </summary>
    private static string RemoveTrailingDisabledSuffixes(string? value)
    {
        var result = value?.Trim() ?? string.Empty;
        while (result.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            result = result[..^".disabled".Length];
        return result;
    }

    private static bool HasDisabledVariant(string activePath)
    {
        var candidate = activePath + ".disabled";
        while (File.Exists(candidate))
        {
            return true;
        }

        return false;
    }

    private static string? FindDisabledVariant(string activePath)
    {
        var canonical = activePath + ".disabled";
        if (File.Exists(canonical))
            return canonical;

        var candidate = canonical + ".disabled";
        string? found = null;
        while (File.Exists(candidate))
        {
            found = candidate;
            candidate += ".disabled";
        }

        return found;
    }

    public async Task<int> RepairLegacyDisabledSuffixesAsync(
        AppConfig config,
        CancellationToken ct = default)
    {
        if (config is null)
            throw new ArgumentNullException(nameof(config));

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            var roots = new[]
            {
                AppConfig.DocumentsModsPath,
                config.ModsPath
            }
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

            var enabledPaths = BuildConfiguredEnabledModPaths(config);
            var repaired = 0;

            foreach (var root in roots)
            {
                ct.ThrowIfCancellationRequested();

                if (!Directory.Exists(root))
                    continue;

                string[] files;
                try
                {
                    files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
                }
                catch
                {
                    continue;
                }

                foreach (var sourcePath in files)
                {
                    ct.ThrowIfCancellationRequested();

                    if (CountTrailingDisabledSuffixes(sourcePath) < 2)
                        continue;

                    try
                    {
                        var activePath = RemoveTrailingDisabledSuffixes(sourcePath);
                        var canonicalDisabledPath = activePath + ".disabled";
                        var normalizedActivePath = Path.GetFullPath(activePath);
                        var configuredEnabled = enabledPaths.Contains(normalizedActivePath);

                        if (configuredEnabled)
                        {
                            if (File.Exists(activePath))
                                continue;

                            File.Move(sourcePath, activePath);
                            repaired++;
                        }
                        else
                        {
                            if (File.Exists(canonicalDisabledPath))
                                continue;

                            File.Move(sourcePath, canonicalDisabledPath);
                            repaired++;
                        }
                    }
                    catch
                    {
                        // Never make launcher startup fail because one malformed
                        // disabled filename cannot be repaired.
                    }
                }
            }

            return repaired;
        }, ct);
    }

    private static HashSet<string> BuildConfiguredEnabledModPaths(AppConfig config)
    {
        var enabledPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in config.InstalledModsMeta)
        {
            var meta = entry.Value;
            if (meta is null || !meta.IsEnabled)
                continue;

            if (!string.IsNullOrWhiteSpace(meta.InstallPath))
            {
                try
                {
                    enabledPaths.Add(
                        Path.GetFullPath(RemoveTrailingDisabledSuffixes(meta.InstallPath)));
                }
                catch
                {
                }
            }

            var key = entry.Key ?? string.Empty;
            if (!key.StartsWith("local:", StringComparison.OrdinalIgnoreCase))
                continue;

            var localPath = key.Substring("local:".Length).Trim();
            if (string.IsNullOrWhiteSpace(localPath))
                continue;

            try
            {
                enabledPaths.Add(
                    Path.GetFullPath(RemoveTrailingDisabledSuffixes(localPath)));
            }
            catch
            {
            }
        }

        return enabledPaths;
    }

    private static int CountTrailingDisabledSuffixes(string? value)
    {
        var count = 0;
        var current = value?.Trim() ?? string.Empty;

        while (current.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
        {
            count++;
            current = current[..^".disabled".Length];
        }

        return count;
    }

    public static string NormalizeModKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var fileName = value.Trim().Replace('\\', '/');
        var lastSeparator = fileName.LastIndexOf('/');
        if (lastSeparator >= 0)
            fileName = fileName.Substring(lastSeparator + 1);

        if (fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            fileName = fileName.Substring(0, fileName.Length - ".disabled".Length);

        var extension = Path.GetExtension(fileName);
        if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".7z", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".rar", StringComparison.OrdinalIgnoreCase))
        {
            fileName = Path.GetFileNameWithoutExtension(fileName);
        }

        fileName = Regex.Replace(
            fileName,
            @"\s*[\(\[]\s*(?:20\d{2}\s*(?:legacy)?|legacy)\s*[\)\]]\s*$",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        fileName = Regex.Replace(
            fileName,
            @"\s*[\(\[]\s*v?(?:version[\s_-]*)?\d+(?:[._-]\d+){1,4}(?:[-+][a-z0-9.-]+)?\s*[\)\]]\s*$",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        fileName = Regex.Replace(
            fileName,
            @"(?:[\s_-]+)v?(?:version[\s_-]*)?\d+(?:[._-]\d+){1,4}(?:[-+][a-z0-9.-]+)?$",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return new string(fileName
            .ToLowerInvariant()
            .Where(char.IsLetterOrDigit)
            .ToArray());
    }

    private static string GetCatalogCompatibilityKey(ModItem mod)
    {
        var compatibility = !string.IsNullOrWhiteSpace(mod.Compatibility)
            ? mod.Compatibility
            : mod.SupportedGameVersion;
        if (string.IsNullOrWhiteSpace(compatibility))
            return "unknown";

        return new string(compatibility
            .Trim()
            .ToLowerInvariant()
            .Where(char.IsLetterOrDigit)
            .ToArray());
    }

    private static string GetCatalogFileKey(ModItem mod)
    {
        var fileName = mod.FileName;
        if (string.IsNullOrWhiteSpace(fileName) &&
            Uri.TryCreate(mod.DownloadUrl, UriKind.Absolute, out var downloadUri))
        {
            var extension = Path.GetExtension(downloadUri.AbsolutePath);
            if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                fileName = Path.GetFileName(Uri.UnescapeDataString(downloadUri.AbsolutePath));
            }
        }

        var extensionKey = !string.IsNullOrWhiteSpace(fileName) &&
                           fileName.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase)
            ? ".dll"
            : Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        var normalizedKey = NormalizeModKey(fileName);
        return string.IsNullOrWhiteSpace(normalizedKey)
            ? string.Empty
            : normalizedKey + "|" + extensionKey;
    }

    private static string GetCatalogDownloadKey(ModItem mod)
    {
        if (!Uri.TryCreate(mod.DownloadUrl?.Trim(), UriKind.Absolute, out var uri))
            return string.Empty;

        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/').ToLowerInvariant();
    }

    private static int GetCatalogQualityScore(ModItem mod)
    {
        var score = IsVerifiedMirrorCatalogItem(mod) ? 1_000_000 : 0;
        if (string.Equals(mod.Id, "m-ultitool-2023-legacy", StringComparison.OrdinalIgnoreCase))
            score += 2_000_000;
        if (IsHorizonMirrorFileUrl(mod.DownloadUrl))
            score += 10_000;
        if (HasDirectCatalogDownload(mod))
            score += 500;

        score += Math.Min((mod.Description ?? string.Empty).Trim().Length, 5_000);
        if (!string.IsNullOrWhiteSpace(mod.Author))
            score += 100;
        if (mod.FileSize > 0)
            score += 50;
        if (mod.IsVerifiedCompatibility)
            score += 25;

        return score;
    }

    private static List<ModItem> DeduplicateCatalogItems(IEnumerable<ModItem> source)
    {
        var items = source
            .Where(item => item is not null && !IsHiddenSystemCatalogItem(item))
            .ToList();
        if (items.Count < 2)
            return items;

        var parents = Enumerable.Range(0, items.Count).ToArray();

        int Find(int index)
        {
            if (parents[index] != index)
                parents[index] = Find(parents[index]);
            return parents[index];
        }

        void Union(int left, int right)
        {
            var leftRoot = Find(left);
            var rightRoot = Find(right);
            if (leftRoot != rightRoot)
                parents[rightRoot] = leftRoot;
        }

        var firstByIdentity = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void LinkIdentity(string identity, int index)
        {
            if (string.IsNullOrWhiteSpace(identity))
                return;

            if (firstByIdentity.TryGetValue(identity, out var previous))
                Union(index, previous);
            else
                firstByIdentity.Add(identity, index);
        }

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var normalizedName = NormalizeModKey(item.Name);
            if (!string.IsNullOrWhiteSpace(normalizedName))
            {
                LinkIdentity(
                    "name:" + normalizedName + "|compat:" + GetCatalogCompatibilityKey(item),
                    index);
            }

            var downloadKey = GetCatalogDownloadKey(item);
            if (!string.IsNullOrWhiteSpace(downloadKey))
                LinkIdentity("url:" + downloadKey, index);

            var fileKey = GetCatalogFileKey(item);
            if (!string.IsNullOrWhiteSpace(fileKey))
                LinkIdentity("file:" + fileKey, index);

            var itemId = item.Id ?? string.Empty;
            var compatibilityKey = GetCatalogCompatibilityKey(item);
            var isLegacySpawner =
                (string.Equals(itemId, "m-ultitool-2023-legacy", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(itemId, "spawnertld", StringComparison.OrdinalIgnoreCase)) &&
                (compatibilityKey.Contains("2023", StringComparison.OrdinalIgnoreCase) ||
                 compatibilityKey.Contains("legacy", StringComparison.OrdinalIgnoreCase));
            if (isLegacySpawner)
                LinkIdentity("family:legacy-spawnertld", index);
        }

        return Enumerable.Range(0, items.Count)
            .GroupBy(Find)
            .Select(group => group
                .OrderByDescending(index => GetCatalogQualityScore(items[index]))
                .ThenBy(index => index)
                .First())
            .OrderBy(index => index)
            .Select(index => items[index])
            .ToList();
    }

    private static bool IsHiddenSystemCatalogItem(ModItem item) =>
        string.Equals(item.Id, "bepinex5", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(item.Name, "BepInEx 5 Base Loader", StringComparison.OrdinalIgnoreCase);

    private static void MergeCatalogItems(
        List<ModItem> destination,
        IEnumerable<ModItem>? source,
        bool requireVerifiedMirror)
    {
        if (source is null)
            return;

        var known = new HashSet<string>(
            destination.Select(item => !string.IsNullOrWhiteSpace(item.Id)
                ? item.Id.Trim()
                : item.DownloadUrl.Trim()),
            StringComparer.OrdinalIgnoreCase);

        foreach (var item in source)
        {
            if (item is null ||
                IsHiddenSystemCatalogItem(item) ||
                (requireVerifiedMirror && !IsVerifiedMirrorCatalogItem(item)))
                continue;

            var key = !string.IsNullOrWhiteSpace(item.Id)
                ? item.Id.Trim()
                : item.DownloadUrl.Trim();
            if (string.IsNullOrWhiteSpace(key) || !known.Add(key))
                continue;

            destination.Add(item);
        }
    }

    private static async Task<List<ModItem>> TryLoadBundledCatalogAsync(CancellationToken ct)
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "catalog.json");
        if (!File.Exists(catalogPath))
            return [];

        try
        {
            var json = await File.ReadAllTextAsync(catalogPath, ct);
            return DeserializeCatalogItems(json)
                .Where(IsVerifiedMirrorCatalogItem)
                .ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("HorizonLoader: bundled catalog could not be loaded: " + ex.Message);
            return [];
        }
    }

    public async Task<IReadOnlyList<ModItem>> LoadCatalogCacheAsync(CancellationToken ct = default)
    {
        var catalog = new List<ModItem>();

        // The catalog beside HorizonLoader.exe is available immediately, even
        // while offline or while the one-hour network cache is empty/expired.
        var bundled = await TryLoadBundledCatalogAsync(ct);
        MergeCatalogItems(catalog, bundled, requireVerifiedMirror: true);

        var cached = await TryLoadCatalogCacheAsync(ct);
        MergeCatalogItems(catalog, cached, requireVerifiedMirror: true);

        if (catalog.Count == 0)
        {
            var embeddedFallback = DeserializeCatalogItems(FallbackCatalog);
            MergeCatalogItems(catalog, embeddedFallback, requireVerifiedMirror: false);
        }

        return DeduplicateCatalogItems(catalog);
    }

    private static async Task SaveCatalogCacheAsync(IReadOnlyList<ModItem> catalog, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(AppConfig.CacheDirectory);
            var path = Path.Combine(AppConfig.CacheDirectory, "catalog_cache_v2.json");
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var snapshot = new CatalogCacheV2
                {
                    FetchedAtUtc = DateTimeOffset.UtcNow,
                    Items = catalog.ToList()
                };

                await File.WriteAllTextAsync(
                    temporary,
                    JsonSerializer.Serialize(snapshot, JsonOptions),
                    ct);
                File.Move(temporary, path, true);
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            // A catalog cache is an optimization; the live catalog remains usable.
        }
    }

    public async Task<IReadOnlyList<ModItem>> LoadCatalogAsync(AppConfig config, CancellationToken ct = default)
    {
        var catalog = new List<ModItem>();
        if (config.UseOnlineCatalog)
        {
            // Our own mirror catalog is the primary source, regardless of a
            // previously customized catalog URL. A custom catalog is merged after it.
            var catalogUrls = new List<string> { MirrorCatalogUrl };
            if (Uri.TryCreate(config.CatalogUrl, UriKind.Absolute, out _) &&
                !string.Equals(config.CatalogUrl.TrimEnd('/'), MirrorCatalogUrl, StringComparison.OrdinalIgnoreCase))
            {
                catalogUrls.Add(config.CatalogUrl);
            }

            var knownCatalogItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var catalogUrl in catalogUrls)
            {
                try
                {
                    using var response = await SendGitHubGetAsync(
                        catalogUrl,
                        HttpCompletionOption.ResponseContentRead,
                        ct);
                    response.EnsureSuccessStatusCode();
                    var json = await response.Content.ReadAsStringAsync(ct);
                    var remoteItems = DeserializeCatalogItems(json);
                    var isFirstPartyCatalog = string.Equals(
                        catalogUrl.TrimEnd('/'),
                        MirrorCatalogUrl,
                        StringComparison.OrdinalIgnoreCase);

                    foreach (var item in remoteItems)
                    {
                        // Only show first-party binaries that the sync job actually
                        // downloaded, validated and published to mods_mirror/.
                        // Optional custom catalogs must at least provide a direct
                        // DLL/ZIP URL and cannot add repository-only placeholders.
                        if (IsHiddenSystemCatalogItem(item) ||
                            (isFirstPartyCatalog
                                ? !IsVerifiedMirrorCatalogItem(item)
                                : !HasDirectCatalogDownload(item)))
                            continue;

                        var key = !string.IsNullOrWhiteSpace(item.Id) ? item.Id : item.DownloadUrl;
                        if (!string.IsNullOrWhiteSpace(key) && knownCatalogItems.Add(key))
                            catalog.Add(item);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // The first-party mirror is preferred; a custom catalog is an optional supplement.
                }
            }
        }

        // Always merge the bundled first-party catalog. This both supplies an
        // offline fallback and prevents a partial/temporarily stale HTTP response
        // from hiding valid mods already shipped beside the executable.
        var bundledCatalog = await TryLoadBundledCatalogAsync(ct);
        MergeCatalogItems(catalog, bundledCatalog, requireVerifiedMirror: true);

        if (catalog.Count == 0)
        {
            var cachedCatalog = await TryLoadCatalogCacheAsync(ct);
            MergeCatalogItems(catalog, cachedCatalog, requireVerifiedMirror: true);
        }

        if (catalog.Count == 0)
        {
            var embeddedFallback = DeserializeCatalogItems(FallbackCatalog);
            MergeCatalogItems(catalog, embeddedFallback, requireVerifiedMirror: false);
        }

        // The first-party catalog is prevalidated by scripts/sync_mods.py.
        // Do not merge raw legacy/community/GitHub discovery feeds here: they are
        // metadata registries and may contain stale or already deleted download URLs.

        catalog = DeduplicateCatalogItems(catalog);

        var nexusMods = catalog.Where(m => IsNexusModsUrl(m.SourceUrl)).ToList();
        if (nexusMods.Count > 0)
        {
            using var nexusGate = new SemaphoreSlim(3, 3);
            await Task.WhenAll(nexusMods.Select(async mod =>
            {
                await nexusGate.WaitAsync(ct);
                try
                {
                    await GetNexusModMetadataAsync(mod, ct);
                    if (config.Language != "en" &&
                        config.AutoTranslateDescriptions &&
                        !string.IsNullOrWhiteSpace(mod.Description))
                    {
                        mod.Description = await TranslateToUkrainianAsync(mod.Description, ct);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }
                finally { nexusGate.Release(); }
            }));
        }

        foreach (var mod in catalog)
        {
            if (mod.IsLiveDiscovery)
                continue;

            if (AppConfig.IsLegacyGameVersion(mod.SupportedGameVersion))
            {
                mod.CompatibilityStatus = "Застарілий (2023)";
                mod.CompatibilityStatusKind = "Legacy";
                mod.CanInstall = !string.IsNullOrWhiteSpace(mod.DownloadUrl);
            }
            else if (mod.IsVerifiedCompatibility)
            {
                mod.CompatibilityStatus = "Робочий • V2024.11.26b";
                mod.CompatibilityStatusKind = "Current";
                mod.CanInstall = !string.IsNullOrWhiteSpace(mod.DownloadUrl);
            }
            else if (string.IsNullOrWhiteSpace(mod.DownloadUrl) &&
                     TryGetGitHubRepository(mod.SourceUrl, mod.Id) is null)
            {
                mod.CompatibilityStatus = "Немає файлів релізу";
                mod.CompatibilityStatusKind = "Missing";
                mod.CanInstall = false;
            }
        }

        await SaveCatalogCacheAsync(catalog, ct);
        return catalog;
    }

    /// <summary>
    /// Resolves a real preview image from the first usable README screenshot,
    /// then falls back to the repository's GitHub OpenGraph artwork.
    /// Returns an empty URL when neither remote image is available.
    /// </summary>
    public static bool IsNexusModsUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        return uri.Host.Equals("www.nexusmods.com", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("nexusmods.com", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class NexusModMetadata
    {
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string ImageUrl { get; init; } = string.Empty;
        public string Engine { get; init; } = "unknown";
        public string SupportedGameVersion { get; init; } = "Unverified";
        public IReadOnlyList<string> CompatibilityTags { get; init; } = Array.Empty<string>();
    }

    private async Task<NexusModMetadata> GetNexusModMetadataAsync(ModItem mod, CancellationToken ct)
    {
        if (!IsNexusModsUrl(mod.SourceUrl)) return new NexusModMetadata();

        var key = mod.SourceUrl.Trim();
        Task<NexusModMetadata> task;
        lock (_githubCacheLock)
        {
            if (!_nexusMetadataCache.TryGetValue(key, out task!))
            {
                task = FetchNexusModMetadataAsync(mod.SourceUrl);
                _nexusMetadataCache[key] = task;
            }
        }

        var metadata = await task.WaitAsync(ct);
        if (!string.IsNullOrWhiteSpace(metadata.Title)) mod.Name = metadata.Title;
        if (!string.IsNullOrWhiteSpace(metadata.Description)) mod.Description = metadata.Description;
        if (!string.IsNullOrWhiteSpace(metadata.ImageUrl)) mod.ImageUrl = metadata.ImageUrl;
        mod.Engine = metadata.Engine;
        mod.SupportedGameVersion = metadata.SupportedGameVersion;
        mod.Compatibility = string.Join(", ", metadata.CompatibilityTags);
        mod.CompatibilityTags = metadata.CompatibilityTags.ToList();
        mod.CanInstall = false;
        return metadata;
    }

    private static async Task<NexusModMetadata> FetchNexusModMetadataAsync(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/158.0 Safari/537.36");
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, CancellationToken.None);
        response.EnsureSuccessStatusCode();

        var html = await response.Content.ReadAsStringAsync(CancellationToken.None);
        var title = HtmlDecode(ExtractMetaContent(html, "og:title"));
        var image = ExtractMetaContent(html, "og:image");
        var description = HtmlDecode(ExtractMetaContent(html, "og:description"));

        if (string.IsNullOrWhiteSpace(description))
        {
            var match = Regex.Match(html, @"<div[^>]+class=[""'][^""']*(?:description|mod-description)[^""']*[""'][^>]*>([\s\S]*?)</div>",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (match.Success) description = HtmlDecode(StripHtml(match.Groups[1].Value));
        }

        var metadataText = $"{title}\n{description}\n{html}";
        var hasGodotScriptSignature =
            metadataText.Contains("mod.json", StringComparison.OrdinalIgnoreCase) &&
            metadataText.Contains("main.gd", StringComparison.OrdinalIgnoreCase);
        var hasGodotSignature =
            hasGodotScriptSignature ||
            metadataText.Contains("Godot 4.8", StringComparison.OrdinalIgnoreCase) ||
            metadataText.Contains("Godot 4", StringComparison.OrdinalIgnoreCase) ||
            metadataText.Contains("new-test", StringComparison.OrdinalIgnoreCase) ||
            metadataText.Contains("GDScript", StringComparison.OrdinalIgnoreCase);
        var hasUnitySignature =
            metadataText.Contains("BepInEx", StringComparison.OrdinalIgnoreCase) ||
            metadataText.Contains("UnityEngine", StringComparison.OrdinalIgnoreCase) ||
            metadataText.Contains("Unity 2023", StringComparison.OrdinalIgnoreCase) ||
            metadataText.Contains("Unity 2024", StringComparison.OrdinalIgnoreCase);

        var engine = hasGodotSignature
            ? "godot2026"
            : hasUnitySignature
                ? metadataText.Contains("2023", StringComparison.OrdinalIgnoreCase) ? "unity_legacy" : "unity_beta"
                : "unknown";

        var tags = new List<string>();
        if (engine == "godot2026")
        {
            tags.Add("Godot 4.8");
            tags.Add("new-test");
            if (hasGodotScriptSignature) tags.Add("mod.json + main.gd");
            if (metadataText.Contains(".pck", StringComparison.OrdinalIgnoreCase)) tags.Add("PCK");
        }
        else if (engine == "unity_legacy")
        {
            tags.Add("Unity");
            tags.Add("2023 Legacy");
            tags.Add("BepInEx");
        }
        else if (engine == "unity_beta")
        {
            tags.Add("Unity");
            tags.Add("2024 Beta");
        }
        else
        {
            tags.Add("Unverified");
        }

        return new NexusModMetadata
        {
            Title = title,
            Description = description,
            ImageUrl = IsUsableBannerUrl(image) ? image! : string.Empty,
            Engine = engine,
            SupportedGameVersion = engine == "godot2026"
                ? GameEngineInfo.Godot2026Build
                : engine == "unity_legacy"
                    ? GameEngineInfo.UnityLegacyBuild
                    : engine == "unity_beta"
                        ? GameEngineInfo.UnityBetaBuild
                        : "Unverified",
            CompatibilityTags = tags
        };
    }

    private static string ExtractMetaContent(string html, string property)
    {
        var pattern = $@"<meta[^>]+(?:property|name)\s*=\s*[""']{Regex.Escape(property)}[""'][^>]+content\s*=\s*[""']([^""']+)[""'][^>]*>";
        var match = Regex.Match(html, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (match.Success) return match.Groups[1].Value;

        pattern = $@"<meta[^>]+content\s*=\s*[""']([^""']+)[""'][^>]+(?:property|name)\s*=\s*[""']{Regex.Escape(property)}[""'][^>]*>";
        match = Regex.Match(html, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    private static string StripHtml(string value) =>
        Regex.Replace(value ?? string.Empty, "<[^>]+>", " ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string HtmlDecode(string value) =>
        System.Net.WebUtility.HtmlDecode(Regex.Replace(value ?? string.Empty, @"\s+", " ")).Trim();

    public async Task<string> ResolveModBannerUrlAsync(ModItem mod, CancellationToken ct = default)
    {
        if (mod is null) return string.Empty;
        var repository = TryGetGitHubRepository(mod.SourceUrl, mod.Id);
        var cacheKey = repository ?? mod.Id ?? mod.Name;
        lock (_githubCacheLock)
        {
            if (_githubBannerCache.TryGetValue(cacheKey, out var cached))
                return cached;
        }

        try
        {
            if (IsNexusModsUrl(mod.SourceUrl))
            {
                var nexus = await GetNexusModMetadataAsync(mod, ct);
                if (!string.IsNullOrWhiteSpace(nexus.ImageUrl))
                {
                    lock (_githubCacheLock) _githubBannerCache[cacheKey] = nexus.ImageUrl;
                    return nexus.ImageUrl;
                }
            }

            if (repository is not null)
            {
                var markdown = await GetGitHubReadmeMarkdownAsync(repository, ct);
                var screenshot = ExtractFirstREADMEImage(markdown);
                if (!string.IsNullOrWhiteSpace(screenshot))
                {
                    lock (_githubCacheLock) _githubBannerCache[cacheKey] = screenshot;
                    return screenshot;
                }

                // Repository OpenGraph artwork is a stable fallback when the
                // README contains no screenshots; no extra GitHub API call.
                var socialPreview = await SearchGitHubSocialPreviewAsync(repository, ct);
                if (!string.IsNullOrWhiteSpace(socialPreview))
                {
                    lock (_githubCacheLock) _githubBannerCache[cacheKey] = socialPreview;
                    return socialPreview;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        lock (_githubCacheLock) _githubBannerCache[cacheKey] = string.Empty;
        return string.Empty;
    }

    public async Task ResolveCatalogBannerUrlsSafeAsync(IList<ModItem> catalog, CancellationToken ct)
    {
        try
        {
            await ResolveCatalogBannerUrlsAsync(catalog, ct);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Remote previews are optional; vector artwork remains the fallback.
        }
    }

    private async Task ResolveCatalogBannerUrlsAsync(IList<ModItem> catalog, CancellationToken ct)
    {
        if (catalog.Count == 0) return;

        using var gate = new SemaphoreSlim(2, 2);
        var tasks = catalog.Select(async mod =>
        {
            await gate.WaitAsync(ct);
            try
            {
                if (IsUsableBannerUrl(mod.ImageUrl))
                    return;

                var resolved = await ResolveModBannerUrlAsync(mod, ct);
                mod.ImageUrl = resolved;
                mod.BannerUrl = resolved;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                mod.ImageUrl = string.Empty;
            }
            finally
            {
                gate.Release();
            }
        }).ToArray();

        await Task.WhenAll(tasks);
    }

    private static string? TryGetGitHubRepository(string? sourceUrl, string? id) =>
        TryGetGitHubRepository(sourceUrl, null, null, id);

    private static string? TryGetGitHubRepository(
        string? sourceUrl,
        string? downloadUrl,
        string? pageUrl,
        string? id)
    {
        var candidates = new[] { sourceUrl, downloadUrl, pageUrl, id };
        foreach (var candidateValue in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidateValue))
                continue;

            var candidate = candidateValue.Trim();
            if (candidate.StartsWith("github:", StringComparison.OrdinalIgnoreCase))
                candidate = candidate[7..];

            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
            {
                var host = uri.Host;
                string[] parts;

                if (host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
                {
                    parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 3 && parts[0].Equals("repos", StringComparison.OrdinalIgnoreCase))
                        return Uri.UnescapeDataString(parts[1]) + "/" + Uri.UnescapeDataString(parts[2]);
                    continue;
                }

                if (!host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
                    !host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase) &&
                    !host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
                    continue;

                parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 ||
                    parts[0].Equals("features", StringComparison.OrdinalIgnoreCase) ||
                    parts[0].Equals("topics", StringComparison.OrdinalIgnoreCase))
                    continue;

                return Uri.UnescapeDataString(parts[0]) + "/" + Uri.UnescapeDataString(parts[1]);
            }

            var repositoryParts = candidate.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (repositoryParts.Length == 2 &&
                repositoryParts.All(part => part.Length > 0 &&
                    part.All(character => char.IsLetterOrDigit(character) ||
                                          character is '-' or '_' or '.')))
            {
                return Uri.UnescapeDataString(repositoryParts[0]) + "/" +
                       Uri.UnescapeDataString(repositoryParts[1]);
            }
        }

        return null;
    }

    private static string? ToGitHubRepositoryUrl(string? repository) =>
        string.IsNullOrWhiteSpace(repository) ? null : "https://github.com/" + repository;

    private static string DecodeGitHubContent(string? content, string? encoding)
    {
        if (string.IsNullOrWhiteSpace(content)) return string.Empty;
        if (!string.Equals(encoding, "base64", StringComparison.OrdinalIgnoreCase)) return content;

        try
        {
            var normalized = Regex.Replace(content, @"\s+", string.Empty);
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(normalized));
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string? ExtractFirstREADMEImage(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return null;

        var patterns = new[]
        {
            @"!\[[^\]]*\]\((https?://[^)\s]+)\)",
            @"<img\b[^>]*\bsrc\s*=\s*[""'](https?://[^""']+)[""']"
        };

        foreach (var pattern in patterns)
        {
            foreach (Match match in Regex.Matches(markdown, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                var url = match.Groups[1].Value.Trim();
                if (IsUsableBannerUrl(url)) return url;
            }
        }

        return null;
    }

    private static bool IsUsableBannerUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return false;

        var host = uri.Host.ToLowerInvariant();
        if (host.Contains("shields.io") || host.Contains("badge.fury.io") ||
            host.Contains("img.shields.io") || host.Contains("badgen.net"))
            return false;

        var absolute = uri.AbsoluteUri.ToLowerInvariant();
        if (absolute.Contains("avatar_url") || absolute.Contains("avatar-") ||
            absolute.Contains("/avatar/") || absolute.Contains("/badge") ||
            absolute.Contains("/badges/"))
            return false;

        var extension = Path.GetExtension(uri.AbsolutePath);
        if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".webp", StringComparison.OrdinalIgnoreCase))
            return true;

        return host.Contains("githubusercontent.com") ||
               host.Contains("github.com") ||
               host.Contains("githubassets.com") ||
               host.Contains("user-images.githubusercontent.com") ||
               host.Contains("wikimedia.org") ||
               host.Contains("upload.wikimedia.org") ||
               host.Contains("opengraph.githubassets.com");
    }

    private static string GetImageSearchKeywords(ModItem mod)
    {
        var key = mod.Name.Replace("-", string.Empty).Replace("_", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
        if (key.Contains("busgut")) return "retro bus";
        if (key.Contains("rossa88")) return "sports car";
        if (key.Contains("terrainchoice")) return "desert highway";
        if (key.Contains("worldmap")) return "vintage map";

        var text = $"{mod.Name} {mod.Description}".ToLowerInvariant();
        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "for", "with", "from", "this", "that", "mod", "mods", "plugin", "game",
            "long", "drive", "bepinex", "loader", "version", "update", "support", "adds", "add", "new"
        };

        var words = Regex.Matches(text, @"[a-z0-9]{3,}")
            .Select(m => m.Value)
            .Where(w => !stopWords.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray();

        return words.Length == 0 ? string.Empty : string.Join(" ", words);
    }

    private static async Task<string?> SearchGitHubSocialPreviewAsync(string? repository, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(repository))
            return null;

        var endpoint = $"https://opengraph.githubassets.com/1/{repository}";
        try
        {
            using var response = await Http.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, ct);
            return response.IsSuccessStatusCode ? endpoint : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<string> GetModYouTubeUrlAsync(ModItem mod, CancellationToken ct = default)
    {
        if (mod is null) return string.Empty;
        var repository = TryGetGitHubRepository(mod.SourceUrl, mod.Id);
        var cacheKey = repository ?? mod.Id ?? mod.Name;
        lock (_githubCacheLock)
        {
            if (_githubYouTubeCache.TryGetValue(cacheKey, out var cached))
                return cached;
        }
        try
        {
            if (repository is not null)
            {
                var markdown = await GetGitHubReadmeMarkdownAsync(repository, ct);
                var youtube = ExtractFirstYouTubeUrl(markdown);
                if (!string.IsNullOrWhiteSpace(youtube))
                {
                    lock (_githubCacheLock) _githubYouTubeCache[cacheKey] = youtube;
                    return youtube;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        var fallback = "https://www.youtube.com/results?search_query=" +
                       Uri.EscapeDataString($"The Long Drive {mod.Name} mod").Replace("%20", "+");
        lock (_githubCacheLock) _githubYouTubeCache[cacheKey] = fallback;
        return fallback;
    }

    private static string? ExtractFirstYouTubeUrl(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return null;

        var patterns = new[]
        {
            @"https?://(?:www\.)?youtube\.com/watch\?v=[^\s<>\)\]]+",
            @"https?://(?:www\.)?youtube\.com/shorts/[^\s<>\)\]]+",
            @"https?://youtu\.be/[^\s<>\)\]]+"
        };

        foreach (var pattern in patterns)
        {
            foreach (Match match in Regex.Matches(markdown, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                var url = match.Value.TrimEnd('.', ',', ';', ')', ']', '"', '\'');
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                {
                    var host = uri.Host;
                    if (host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                        host.Equals("www.youtube.com", StringComparison.OrdinalIgnoreCase) ||
                        host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase))
                        return uri.ToString();
                }
            }
        }

        return null;
    }

    private static async Task<string?> SearchCommonsImageAsync(string keywords, CancellationToken ct)
    {
        var query = "filetype:bitmap " + keywords;
        var endpoint = "https://commons.wikimedia.org/w/api.php" +
                       "?action=query&generator=search" +
                       "&gsrnamespace=6&gsrlimit=8" +
                       "&gsrsearch=" + Uri.EscapeDataString(query) +
                       "&prop=imageinfo&iiprop=url&iiurlwidth=640&format=json";

        using var response = await Http.GetAsync(endpoint, ct);
        if (!response.IsSuccessStatusCode) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!document.RootElement.TryGetProperty("query", out var queryElement) ||
            !queryElement.TryGetProperty("pages", out var pages))
            return null;

        foreach (var page in pages.EnumerateObject())
        {
            if (!page.Value.TryGetProperty("title", out var titleElement)) continue;
            var title = titleElement.GetString() ?? string.Empty;
            var lowerTitle = title.ToLowerInvariant();
            if (lowerTitle.Contains("logo") || lowerTitle.Contains("icon") || lowerTitle.Contains("flag") ||
                lowerTitle.Contains("coat of arms") || lowerTitle.Contains("emblem")) continue;

            if (!page.Value.TryGetProperty("imageinfo", out var imageInfo) || imageInfo.GetArrayLength() == 0) continue;
            var info = imageInfo[0];
            var candidates = new[] { "thumburl", "url" };
            foreach (var field in candidates)
            {
                if (info.TryGetProperty(field, out var value))
                {
                    var url = value.GetString();
                    if (IsUsableBannerUrl(url)) return url;
                }
            }
        }

        return null;
    }

    private static IReadOnlyList<string> BuildGitHubDiscoveryEndpoints()
    {
        return new[]
        {
            "https://api.github.com/search/repositories?q=%22The+Long+Drive%22&sort=updated&per_page=100",
            "https://api.github.com/search/repositories?q=%22TheLongDrive%22&sort=updated&per_page=100",
            "https://api.github.com/search/repositories?q=topic:the-long-drive&per_page=100",
            "https://api.github.com/search/repositories?q=%22TLD%22+mod+OR+plugin+OR+loader&per_page=100"
        };
    }

    private static string GetCatalogIdentity(ModItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.SourceUrl))
        {
            var source = item.SourceUrl.Trim().TrimEnd('/');
            if (TryGetGitHubRepository(source, item.Id) is { } githubRepository)
                return "github:" + githubRepository;
            return source;
        }

        if (item.Id.StartsWith("github:", StringComparison.OrdinalIgnoreCase))
            return item.Id[7..].Trim().TrimEnd('/');

        if (item.Id.StartsWith("tldloader-json:", StringComparison.OrdinalIgnoreCase))
            return item.Id[15..].Trim();

        if (item.Id.StartsWith("tldloader:", StringComparison.OrdinalIgnoreCase))
            return "tldloader-name:" + item.Name.Trim();

        return item.Id?.Trim() ?? item.Name.Trim();
    }

    private static async Task<List<GitHubRepository>> GetGitHubDiscoveryRepositoriesAsync(CancellationToken ct)
    {
        await _githubDiscoveryGate.WaitAsync(ct);
        try
        {
            var cachePath = Path.Combine(AppConfig.CacheDirectory, "github-mod-discovery-v2.json");
            GitHubDiscoveryCache? cached = null;

            if (File.Exists(cachePath))
            {
                try
                {
                    var cachedJson = await File.ReadAllTextAsync(cachePath, ct);
                    cached = JsonSerializer.Deserialize<GitHubDiscoveryCache>(cachedJson, JsonOptions);
                    if (cached is not null &&
                        cached.FetchedAtUtc <= DateTimeOffset.UtcNow.AddMinutes(5) &&
                        DateTimeOffset.UtcNow - cached.FetchedAtUtc < GitHubDiscoveryCacheDuration)
                    {
                        return cached.Repositories ?? [];
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Invalid or old cache: refresh it from GitHub below.
                }
            }

            var endpoints = BuildGitHubDiscoveryEndpoints();

            // Three pages for each of three community-focused queries; cached for one hour.
            var responses = await Task.WhenAll(endpoints.Select(endpoint =>
                SearchGitHubRepositoriesSafeAsync(endpoint, ct)));

            if (responses.All(response => response is null))
                return cached?.Repositories ?? [];

            var repositories = responses
                .SelectMany(response => response?.Items ?? [])
                .Where(IsRelevantGitHubMod)
                .Where(repo => !IsHorizonLoaderRepository(repo))
                .GroupBy(GetRepositoryKey, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .Take(500)
                .ToList();

            var newCache = new GitHubDiscoveryCache
            {
                FetchedAtUtc = DateTimeOffset.UtcNow,
                Repositories = repositories
            };

            string? temporaryPath = null;
            try
            {
                Directory.CreateDirectory(AppConfig.CacheDirectory);
                temporaryPath = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var json = JsonSerializer.Serialize(newCache, JsonOptions);
                await File.WriteAllTextAsync(temporaryPath, json, ct);
                File.Move(temporaryPath, cachePath, true);
                temporaryPath = null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Discovery still works for this session if disk cache is unavailable.
            }
            finally
            {
                if (!string.IsNullOrWhiteSpace(temporaryPath))
                {
                    try { File.Delete(temporaryPath); } catch { }
                }
            }

            return repositories;
        }
        finally
        {
            _githubDiscoveryGate.Release();
        }
    }

    private async Task<IReadOnlyList<ModItem>> LoadCommunityTldJsonCatalogAsync(CancellationToken ct)
    {
        var cachePath = Path.Combine(AppConfig.CacheDirectory, "tldloader-community-json-v2.json");
        CommunityTldJsonCache? cached = null;

        if (File.Exists(cachePath))
        {
            try
            {
                var cachedJson = await File.ReadAllTextAsync(cachePath, ct);
                cached = JsonSerializer.Deserialize<CommunityTldJsonCache>(cachedJson, JsonOptions);

                if (cached is not null &&
                    cached.FetchedAtUtc <= DateTimeOffset.UtcNow.AddMinutes(5) &&
                    DateTimeOffset.UtcNow - cached.FetchedAtUtc < CommunityTldJsonCacheDuration)
                {
                    return cached.Mods ?? [];
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Invalid or expired community JSON cache: refresh it below.
            }
        }

        var registryUrls = new[]
        {
            "https://raw.githubusercontent.com/Gsjsjzhznsz/htmlTheLongDrivemodsChinesepatch/main/en-modlist_3.json",
            "https://raw.githubusercontent.com/Jods-Its/ModList-JSON/main/Jods-Its.JSON"
        };

        try
        {
            var responses = await Task.WhenAll(registryUrls.Select(async url =>
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.UserAgent.ParseAdd("HorizonLoader/1.0");
                    using var response = await Http.SendAsync(
                        request,
                        HttpCompletionOption.ResponseContentRead,
                        ct);
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsStringAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    return string.Empty;
                }
            }));

            var mods = new List<ModItem>();
            foreach (var json in responses)
                mods.AddRange(ParseCommunityTldJsonRegistry(json));

            mods = mods
                .GroupBy(GetCatalogIdentity, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .Take(500)
                .ToList();

            if (mods.Count == 0)
                return cached?.Mods ?? [];

            var snapshot = new CommunityTldJsonCache
            {
                FetchedAtUtc = DateTimeOffset.UtcNow,
                Mods = mods
            };

            string? temporaryPath = null;
            try
            {
                Directory.CreateDirectory(AppConfig.CacheDirectory);
                temporaryPath = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                await File.WriteAllTextAsync(
                    temporaryPath,
                    JsonSerializer.Serialize(snapshot, JsonOptions),
                    ct);
                File.Move(temporaryPath, cachePath, true);
                temporaryPath = null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Keep session data available even if the disk cache cannot be written.
            }
            finally
            {
                if (!string.IsNullOrWhiteSpace(temporaryPath))
                {
                    try { File.Delete(temporaryPath); } catch { }
                }
            }

            return snapshot.Mods;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return cached?.Mods ?? [];
        }
    }

    private static IReadOnlyList<ModItem> ParseCommunityTldJsonRegistry(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return [];

            var listProperty = document.RootElement.EnumerateObject().FirstOrDefault(property =>
                property.Value.ValueKind == JsonValueKind.Array &&
                (property.Name.Equals("Mods", StringComparison.OrdinalIgnoreCase) ||
                 property.Name.Equals("mods", StringComparison.OrdinalIgnoreCase)));

            if (listProperty.Value.ValueKind != JsonValueKind.Array)
                return [];

            var result = new List<ModItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in listProperty.Value.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;

                var name = FirstJsonString(entry, "Name", "name", "displayName", "title");
                var author = FirstJsonString(entry, "Author", "author", "creator");
                var version = FirstJsonString(entry, "Version", "version");
                var description = FirstJsonString(entry, "Description", "description", "desc");
                var downloadUrl = FirstJsonString(entry, "Link", "DownloadUrl", "DownloadURL", "downloadURL", "downloadUrl", "download", "url");
                var pageUrl = FirstJsonString(entry, "PageUrl", "pageUrl", "page_url", "modPageUrl", "mod_page_url");
                var repositoryUrl = FirstJsonString(entry, "RepositoryUrl", "repositoryUrl", "repository_url", "repoUrl", "repo_url", "modURL", "modUrl", "sourceUrl", "source", "repository");
                var sourceUrl = repositoryUrl ?? pageUrl;
                var imageUrl = FirstJsonString(entry, "PictureLink", "imageUrl", "image", "thumbnail", "icon");
                var fileName = FirstJsonString(entry, "FileName", "fileName", "filename");
                var category = FirstJsonString(entry, "Category", "category");

                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var repository = TryGetGitHubRepository(
                    repositoryUrl,
                    downloadUrl,
                    pageUrl,
                    FirstJsonString(entry, "id", "Id"));
                if (!string.IsNullOrWhiteSpace(repository))
                    sourceUrl = ToGitHubRepositoryUrl(repository);
                else if (string.IsNullOrWhiteSpace(sourceUrl))
                    sourceUrl = pageUrl ?? repositoryUrl ?? downloadUrl;

                if (string.IsNullOrWhiteSpace(downloadUrl) &&
                    string.IsNullOrWhiteSpace(sourceUrl))
                    continue;

                var identity = !string.IsNullOrWhiteSpace(downloadUrl)
                    ? downloadUrl!.Trim().TrimEnd('/')
                    : "tldloader-json-name:" + name.Trim();

                if (!seen.Add(identity))
                    continue;

                Uri? downloadUri = null;
                var isDirectFile = Uri.TryCreate(downloadUrl, UriKind.Absolute, out downloadUri) &&
                    (downloadUri.AbsolutePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                     downloadUri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

                if (string.IsNullOrWhiteSpace(fileName) && isDirectFile)
                    fileName = SanitizeFileName(Path.GetFileName(downloadUri!.AbsolutePath));

                var installMode = isDirectFile &&
                                  downloadUri!.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    ? "GameRoot"
                    : "Plugin";

                result.Add(new ModItem
                {
                    Id = "tldloader-json:" + identity,
                    Name = CleanDisplayName(name),
                    Version = string.IsNullOrWhiteSpace(version) ? "latest" : version,
                    Author = string.IsNullOrWhiteSpace(author) ? "TLDModLoader community" : author,
                    Description = string.IsNullOrWhiteSpace(description)
                        ? "Community The Long Drive mod registry entry."
                        : description,
                    Category = string.IsNullOrWhiteSpace(category)
                        ? GuessCategory(name + " " + description)
                        : category,
                    ImageUrl = IsUsableBannerUrl(imageUrl) ? imageUrl! : string.Empty,
                    DownloadUrl = downloadUrl ?? string.Empty,
                    SourceUrl = sourceUrl ?? string.Empty,
                    FileName = fileName ?? string.Empty,
                    InstallPath = isDirectFile && downloadUri!.AbsolutePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        ? fileName ?? string.Empty
                        : string.Empty,
                    InstallMode = installMode,
                    SupportedGameVersion = AppConfig.CurrentTestBuild,
                    IsLiveDiscovery = true,
                    IsVerifiedCompatibility = false,
                    CompatibilityStatus = "Сумісність не перевірена",
                    CompatibilityStatusKind = "Unknown",
                    CanInstall = isDirectFile || !string.IsNullOrWhiteSpace(repository)
                });
            }

            return result;
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ModItem>> LoadLegacyTldModLoaderCatalogAsync(CancellationToken ct)
    {
        await _legacyRegistryGate.WaitAsync(ct);
        try
        {
            var cachePath = Path.Combine(AppConfig.CacheDirectory, "tldmodloader-registry.json");
            TldModLoaderRegistryCache? cached = null;

            if (File.Exists(cachePath))
            {
                try
                {
                    var cachedJson = await File.ReadAllTextAsync(cachePath, ct);
                    cached = JsonSerializer.Deserialize<TldModLoaderRegistryCache>(cachedJson, JsonOptions);
                    if (cached is not null &&
                        cached.FetchedAtUtc <= DateTimeOffset.UtcNow.AddMinutes(5) &&
                        DateTimeOffset.UtcNow - cached.FetchedAtUtc < LegacyTldRegistryCacheDuration)
                    {
                        return cached.Mods ?? [];
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Invalid registry cache: refresh it from the public upstream.
                }
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, LegacyTldRegistryUrl);
                request.Headers.UserAgent.ParseAdd("HorizonLoader/1.0");
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
                response.EnsureSuccessStatusCode();

                var parsedMods = ParseLegacyTldRegistry(await response.Content.ReadAsStringAsync(ct));
                if (parsedMods.Count == 0)
                    return cached?.Mods ?? [];

                var snapshot = new TldModLoaderRegistryCache
                {
                    FetchedAtUtc = DateTimeOffset.UtcNow,
                    Mods = parsedMods.ToList()
                };

                string? temporaryPath = null;
                try
                {
                    Directory.CreateDirectory(AppConfig.CacheDirectory);
                    temporaryPath = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    await File.WriteAllTextAsync(
                        temporaryPath,
                        JsonSerializer.Serialize(snapshot, JsonOptions),
                        ct);
                    File.Move(temporaryPath, cachePath, true);
                    temporaryPath = null;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Registry data remains available for this session if disk caching fails.
                }
                finally
                {
                    if (!string.IsNullOrWhiteSpace(temporaryPath))
                    {
                        try { File.Delete(temporaryPath); } catch { }
                    }
                }

                return snapshot.Mods;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Preserve the last known registry if the upstream is temporarily unavailable.
                return cached?.Mods ?? [];
            }
        }
        finally
        {
            _legacyRegistryGate.Release();
        }
    }
    private static IReadOnlyList<ModItem> ParseLegacyTldRegistry(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var document = JsonDocument.Parse(json);
            var entries = new List<JsonElement>();
            CollectRegistryEntries(document.RootElement, entries);
            var result = new List<ModItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in entries)
            {
                var name = FirstJsonString(entry, "name", "title", "modName", "mod_name", "displayName", "file");
                var url = FirstJsonString(entry, "url", "download", "downloadUrl", "download_url", "link", "href", "fileUrl", "file_url");
                var pageUrl = FirstJsonString(entry, "PageUrl", "pageUrl", "page_url", "modURL", "modUrl", "sourceUrl", "source");
                var repositoryUrl = FirstJsonString(entry, "RepositoryUrl", "repositoryUrl", "repository_url", "repoUrl", "repo_url", "repository");
                var image = FirstJsonString(entry, "image", "imageUrl", "image_url", "picture", "thumbnail", "icon");
                var description = FirstJsonString(entry, "description", "desc", "text");
                var author = FirstJsonString(entry, "author", "creator", "username", "owner");

                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var linkCandidate = !string.IsNullOrWhiteSpace(url) ? url : pageUrl ?? repositoryUrl;
                if (!Uri.TryCreate(linkCandidate, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                    continue;

                var identity = uri.ToString().TrimEnd('/');
                if (!seen.Add(identity)) continue;

                var direct = uri.AbsolutePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                             uri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                var fileName = direct ? SanitizeFileName(Path.GetFileName(uri.AbsolutePath)) : string.Empty;
                var repository = TryGetGitHubRepository(repositoryUrl, url, pageUrl, null);
                var canonicalRepositoryUrl = ToGitHubRepositoryUrl(repository);

                result.Add(new ModItem
                {
                    Id = "tldloader:" + Guid.NewGuid().ToString("N"),
                    Name = CleanDisplayName(name),
                    Version = "Legacy",
                    Author = string.IsNullOrWhiteSpace(author) ? "TLDModLoader community" : author,
                    Description = string.IsNullOrWhiteSpace(description)
                        ? "Мод зі старого реєстру TLDModLoader (2023 Legacy)."
                        : description,
                    Category = GuessCategory(name + " " + description),
                    ImageUrl = IsUsableBannerUrl(image) ? image! : string.Empty,
                    DownloadUrl = direct ? uri.ToString() : string.Empty,
                    SourceUrl = canonicalRepositoryUrl ?? pageUrl ?? repositoryUrl ?? LegacyTldRegistrySource,
                    FileName = fileName,
                    InstallPath = direct && uri.AbsolutePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        ? fileName : string.Empty,
                    InstallMode = "ModsFolder",
                    SupportedGameVersion = AppConfig.LegacyBuild,
                    IsLiveDiscovery = true,
                    IsVerifiedCompatibility = false,
                    CompatibilityStatus = "Застарілий (2023)",
                    CompatibilityStatusKind = "Legacy",
                    CanInstall = direct || !string.IsNullOrWhiteSpace(repository)
                });
            }

            return result;
        }
        catch { return []; }
    }

    private static void CollectRegistryEntries(JsonElement element, ICollection<JsonElement> entries)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
                CollectRegistryEntries(child, entries);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object) return;

        var hasName = FirstJsonString(element, "name", "title", "modName", "mod_name", "displayName") is not null;
        var hasUrl = FirstJsonString(element,
            "url", "download", "downloadUrl", "download_url", "link", "href", "fileUrl", "file_url",
            "PageUrl", "pageUrl", "page_url", "RepositoryUrl", "repositoryUrl", "repository_url") is not null;
        if (hasName && hasUrl) entries.Add(element);

        foreach (var property in element.EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.Array || property.Value.ValueKind == JsonValueKind.Object)
                CollectRegistryEntries(property.Value, entries);
    }

    private static string? FirstJsonString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
            foreach (var property in element.EnumerateObject())
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String)
                    return property.Value.GetString();
        return null;
    }

    public async Task<IReadOnlyList<ModItem>> DiscoverLiveGitHubModsAsync(CancellationToken ct = default)
    {
        var repositories = await GetGitHubDiscoveryRepositoriesAsync(ct);
        var result = new List<ModItem>(repositories.Count);

        foreach (var repo in repositories)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(repo.FullName))
                continue;

            var evidence = string.Join(" ",
                repo.Name ?? string.Empty,
                repo.Description ?? string.Empty,
                string.Join(" ", repo.Topics ?? []));
            var supportedVersion = ClassifyGitHubGameVersion(repo, evidence);
            var current = string.Equals(supportedVersion, AppConfig.CurrentTestBuild, StringComparison.OrdinalIgnoreCase);
            var legacy = AppConfig.IsLegacyGameVersion(supportedVersion);

            result.Add(new ModItem
            {
                Id = "github:" + repo.FullName,
                Name = CleanDisplayName(repo.Name ?? repo.FullName.Split('/').Last()),
                Version = "latest",
                Author = repo.Owner?.Login ?? repo.FullName.Split('/')[0],
                Stars = repo.StargazersCount,
                LastUpdated = repo.UpdatedAt,
                Description = string.IsNullOrWhiteSpace(repo.Description)
                    ? "GitHub project. Open Details to load its README."
                    : repo.Description!,
                Category = GuessCategory((repo.Name ?? string.Empty) + " " + (repo.Description ?? string.Empty)),
                ImageUrl = string.Empty,
                DownloadUrl = string.Empty,
                SourceUrl = repo.HtmlUrl ?? "https://github.com/" + repo.FullName,
                FileName = string.Empty,
                InstallPath = string.Empty,
                InstallMode = "Plugin",
                SupportedGameVersion = supportedVersion,
                IsLiveDiscovery = true,
                IsVerifiedCompatibility = current,
                CompatibilityStatus = current
                    ? "Робочий • V2024.11.26b"
                    : legacy
                        ? "Застарілий (2023)"
                        : "Сумісність не перевірена",
                CompatibilityStatusKind = current ? "Current" : legacy ? "Legacy" : "Unknown",
                CanInstall = true
            });
        }

        return result;
    }

    private static async Task<GitHubRelease?> GetGitHubReleaseAsync(
        string repository,
        CancellationToken ct,
        bool preferLegacyRelease = false,
        bool preferCurrentRelease = false)
    {
        var cacheKey = repository + "|" +
            (preferLegacyRelease ? "legacy" : preferCurrentRelease ? "current" : "latest");
        Task<GitHubRelease?> task;
        lock (_githubCacheLock)
        {
            if (!_githubReleaseCache.TryGetValue(cacheKey, out task!))
            {
                task = FetchGitHubReleaseAsync(
                    repository,
                    preferLegacyRelease,
                    preferCurrentRelease);
                _githubReleaseCache[cacheKey] = task;
            }
        }

        return await task.WaitAsync(ct);
    }

    private static async Task<GitHubRelease?> FetchGitHubReleaseAsync(
        string repository,
        bool preferLegacyRelease,
        bool preferCurrentRelease)
    {
        if (string.IsNullOrWhiteSpace(repository))
            return null;

        var endpoint = (preferLegacyRelease || preferCurrentRelease)
            ? $"https://api.github.com/repos/{repository}/releases?per_page=100"
            : $"https://api.github.com/repos/{repository}/releases/latest";

        // Legacy and current-test paths intentionally enumerate releases instead
        // of using /releases/latest so the launcher can reject incompatible builds.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var response = await SendGitHubGetAsync(
                    endpoint,
                    HttpCompletionOption.ResponseHeadersRead,
                    CancellationToken.None,
                    "application/vnd.github+json",
                    "HorizonLoader/1.0");

                if ((int)response.StatusCode == 429 || response.StatusCode == HttpStatusCode.Forbidden)
                {
                    if (attempt == 0)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1.5));
                        continue;
                    }

                    return (preferLegacyRelease || preferCurrentRelease)
                        ? null
                        : await FetchGitHubReleaseFromWebAsync(repository);
                }

                response.EnsureSuccessStatusCode();

                if (preferLegacyRelease || preferCurrentRelease)
                {
                    await using var releasesStream = await response.Content.ReadAsStreamAsync();
                    var releases = await JsonSerializer.DeserializeAsync<List<GitHubRelease>>(
                        releasesStream,
                        JsonOptions);

                    return preferLegacyRelease
                        ? SelectLegacyGitHubRelease(releases)
                        : SelectCurrentGitHubRelease(releases);
                }

                await using var stream = await response.Content.ReadAsStreamAsync();
                return await JsonSerializer.DeserializeAsync<GitHubRelease>(stream, JsonOptions);
            }
            catch (HttpRequestException)
            {
                if (attempt == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1.5));
                    continue;
                }

                return (preferLegacyRelease || preferCurrentRelease)
                    ? null
                    : await FetchGitHubReleaseFromWebAsync(repository);
            }
            catch
            {
                return (preferLegacyRelease || preferCurrentRelease)
                    ? null
                    : await FetchGitHubReleaseFromWebAsync(repository);
            }
        }

        return (preferLegacyRelease || preferCurrentRelease)
            ? null
            : await FetchGitHubReleaseFromWebAsync(repository);
    }

    private static GitHubRelease? SelectLegacyGitHubRelease(
        IReadOnlyList<GitHubRelease>? releases)
    {
        if (releases is null || releases.Count == 0)
            return null;

        var cutoff = new DateTimeOffset(
            2024, 10, 1, 0, 0, 0, TimeSpan.Zero);

        return releases
            .Where(release => release is not null && !release.Draft && !release.Prerelease)
            .Select(release =>
            {
                var evidence = string.Join(
                    " ",
                    release.TagName ?? string.Empty,
                    release.Name ?? string.Empty);

                var explicitLegacy = ContainsLegacyReleaseMarker(evidence);
                var releaseDate = release.PublishedAt ?? release.CreatedAt;
                var beforeCutoff = releaseDate.HasValue && releaseDate.Value < cutoff;
                var score = explicitLegacy ? 300 : beforeCutoff ? 200 : 0;

                if (ContainsCurrentBuildMarker(evidence) && !explicitLegacy)
                    score -= 100;

                return new
                {
                    Release = release,
                    Score = score,
                    Date = releaseDate ?? DateTimeOffset.MinValue
                };
            })
            .Where(candidate => candidate.Score > 0)
            .OrderByDescending(candidate => candidate.Score)
            .ThenByDescending(candidate => candidate.Date)
            .Select(candidate => candidate.Release)
            .FirstOrDefault();
    }

    private static bool ContainsLegacyReleaseMarker(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        return text.Contains("2023", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("legacy", StringComparison.OrdinalIgnoreCase);
    }
    
    private static GitHubRelease? SelectCurrentGitHubRelease(
        IReadOnlyList<GitHubRelease>? releases)
    {
        if (releases is null || releases.Count == 0)
            return null;

        var stable = releases
            .Where(release => release is not null && !release.Draft && !release.Prerelease)
            .ToList();

        var explicitlyCurrent = stable
            .Where(release => ContainsCurrentBuildMarker(
                string.Join(
                    " ",
                    release.TagName ?? string.Empty,
                    release.Name ?? string.Empty,
                    release.Body ?? string.Empty)))
            .OrderByDescending(release => release.PublishedAt ?? release.CreatedAt ?? DateTimeOffset.MinValue)
            .ToList();

        if (explicitlyCurrent.Count > 0)
            return explicitlyCurrent[0];

        return stable
            .Where(release => !ContainsLegacyReleaseMarker(
                string.Join(
                    " ",
                    release.TagName ?? string.Empty,
                    release.Name ?? string.Empty,
                    release.Body ?? string.Empty)))
            .OrderByDescending(release => release.PublishedAt ?? release.CreatedAt ?? DateTimeOffset.MinValue)
            .FirstOrDefault();
    }

    private static async Task<GitHubRelease?> FetchGitHubReleaseFromWebAsync(string repository)
    {
        try
        {
            var url = $"https://github.com/{repository}/releases/latest";
            using var response = await SendGitHubGetAsync(
                url,
                HttpCompletionOption.ResponseContentRead,
                CancellationToken.None,
                "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/158.0 Safari/537.36");

            if ((int)response.StatusCode == 429)
                throw new InvalidOperationException(
                    "GitHub тимчасово обмежив запити (429). Зачекайте 2–3 хвилини або вкажіть GitHub Token у Налаштуваннях");

            response.EnsureSuccessStatusCode();

            var html = await response.Content.ReadAsStringAsync();

            var release = new GitHubRelease();
            var tagMatch = Regex.Match(
                html,
                @"/releases/tag/([^""'/?#<>]+)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            if (tagMatch.Success)
                release.TagName = Uri.UnescapeDataString(tagMatch.Groups[1].Value);

            var assetPattern =
                @"(?:(?:https?:)?//github\.com)?(?<path>/[^""'<>\s]+/releases/download/[^""'<>\s]+\.(?:dll|zip)(?:\?[^""'<>\s]*)?)";
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Match match in Regex.Matches(
                html,
                assetPattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                var path = System.Net.WebUtility.HtmlDecode(match.Groups["path"].Value);
                path = path.Replace("\\/", "/", StringComparison.Ordinal);
                if (!path.StartsWith("/", StringComparison.Ordinal))
                    path = "/" + path;

                var downloadUrl = "https://github.com" + path;
                var name = Path.GetFileName(new Uri(downloadUrl).AbsolutePath);
                if (string.IsNullOrWhiteSpace(name) || !seen.Add(downloadUrl))
                    continue;

                release.Assets.Add(new GitHubAsset
                {
                    Name = Uri.UnescapeDataString(name),
                    BrowserDownloadUrl = downloadUrl
                });
            }

            return release.Assets.Count == 0 ? null : release;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<(GitHubRelease? Release, GitHubAsset? Asset, bool IsCurrentBuild, bool IsLegacyBuild)>
        ResolveVerifiedGitHubAssetAsync(
            GitHubRepository repo,
            CancellationToken ct,
            bool preferLegacyRelease = false,
            bool preferCurrentRelease = false)
    {
        var repository = repo.FullName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(repository))
            return (null, null, false, false);

        var release = await GetGitHubReleaseAsync(
            repository,
            ct,
            preferLegacyRelease,
            preferCurrentRelease);

        var asset = release?.Assets?
            .Where(a => IsSupportedReleaseAsset(a.Name))
            .OrderByDescending(a => ScoreGitHubReleaseAsset(a.Name, preferLegacyRelease))
            .FirstOrDefault();

        var evidence = string.Join(" ",
            repo.Name ?? string.Empty,
            repo.Description ?? string.Empty,
            string.Join(" ", repo.Topics ?? []),
            release?.TagName ?? string.Empty,
            release?.Name ?? string.Empty,
            release?.Body ?? string.Empty,
            asset?.Name ?? string.Empty);

        return (release, asset,
            preferCurrentRelease || ContainsCurrentBuildMarker(evidence),
            ContainsLegacyBuildMarker(evidence));
    }

    private static bool IsSupportedReleaseAsset(string name) =>
        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".pck", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".gdextension", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsCurrentBuildMarker(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return text.Contains(AppConfig.CurrentTestBuild, StringComparison.OrdinalIgnoreCase) ||
               text.Contains("2024.11.26b", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("2024 beta", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("2024 test", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsLegacyBuildMarker(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return text.Contains("2023", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("legacy", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<GitHubSearchResponse?> SearchGitHubRepositoriesSafeAsync(
        string endpoint,
        CancellationToken ct)
    {
        try
        {
            return await GetGitHubJsonAsync<GitHubSearchResponse>(endpoint, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsRelevantGitHubMod(GitHubRepository repo)
    {
        if (string.IsNullOrWhiteSpace(repo.FullName))
            return false;

        var topicText = string.Join(" ", repo.Topics ?? []);
        var evidence = string.Join(" ",
            repo.FullName,
            repo.Name ?? string.Empty,
            repo.Description ?? string.Empty,
            topicText);

        if (evidence.Contains("The Long Dark", StringComparison.OrdinalIgnoreCase) ||
            evidence.Contains("TheLongDark", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if ((repo.Topics ?? []).Any(topic =>
                string.Equals(topic, "the-long-drive", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return ContainsLongDrive(evidence) ||
               evidence.Contains("TheLongDrive", StringComparison.OrdinalIgnoreCase) ||
               evidence.Contains("the-long-drive", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHorizonLoaderRepository(GitHubRepository repo) =>
        string.Equals(repo.FullName, "m11735394-beep/HorizonLoader", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(repo.Name, "HorizonLoader", StringComparison.OrdinalIgnoreCase);

    private static string GetRepositoryKey(GitHubRepository repo) =>
        !string.IsNullOrWhiteSpace(repo.FullName)
            ? repo.FullName.Trim().Trim('/')
            : repo.HtmlUrl?.Trim().TrimEnd('/') ?? repo.Name ?? Guid.NewGuid().ToString("N");

    private static bool ContainsLongDrive(string? text) => !string.IsNullOrWhiteSpace(text) && text.Contains("The Long Drive", StringComparison.OrdinalIgnoreCase);
    private static string CleanDisplayName(string name) => name.Replace('-', ' ').Replace('_', ' ').Trim();
    private static string GuessCategory(string text)
    {
        if (text.Contains("loader", StringComparison.OrdinalIgnoreCase) || text.Contains("bepinex", StringComparison.OrdinalIgnoreCase)) return "Core Loader";
        if (text.Contains("car", StringComparison.OrdinalIgnoreCase) || text.Contains("vehicle", StringComparison.OrdinalIgnoreCase) || text.Contains("trailer", StringComparison.OrdinalIgnoreCase)) return "Vehicles";
        if (text.Contains("performance", StringComparison.OrdinalIgnoreCase) || text.Contains("optimization", StringComparison.OrdinalIgnoreCase)) return "Optimization";
        if (text.Contains("graphics", StringComparison.OrdinalIgnoreCase) || text.Contains("terrain", StringComparison.OrdinalIgnoreCase)) return "Graphics";
        if (text.Contains("weapon", StringComparison.OrdinalIgnoreCase)) return "Weapons";
        return "Gameplay";
    }
    /// <summary>
    /// Detects the exact installed The Long Drive version from Unity's
    /// globalgamemanagers binary. File timestamps are deliberately ignored:
    /// Steam/archives can rewrite them without changing the actual game build.
    /// </summary>
    public string DetectInstalledGameBranch(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return string.Empty;

        try
        {
            var fullGamePath = Path.GetFullPath(gamePath);
            var detectedInstallation = new GameVersionDetector().Detect(fullGamePath);
            if (detectedInstallation.Engine == GameEngineKind.Godot4)
                return GameEngineInfo.Godot2026Build;

            var globalManagers = Path.Combine(
                fullGamePath,
                "TheLongDrive_Data",
                "globalgamemanagers");

            if (File.Exists(globalManagers))
            {
                try
                {
                    const int maxBytes = 16 * 1024 * 1024;
                    using var stream = new FileStream(
                        globalManagers,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite);

                    var length = (int)Math.Min(stream.Length, maxBytes);
                    if (length > 0)
                    {
                        var bytes = new byte[length];
                        var read = 0;
                        while (read < length)
                        {
                            var count = stream.Read(bytes, read, length - read);
                            if (count <= 0)
                                break;
                            read += count;
                        }

                        if (read > 0)
                        {
                            // Unity metadata is normally ASCII/UTF-8. Try both
                            // decodings so malformed bytes cannot prevent detection.
                            var ascii = Encoding.ASCII.GetString(bytes, 0, read);
                            var utf8 = Encoding.UTF8.GetString(bytes, 0, read);
                            var unicode = Encoding.Unicode.GetString(bytes, 0, read - (read % 2));

                            var version = FindEmbeddedGameVersion(ascii)
                                         ?? FindEmbeddedGameVersion(utf8)
                                         ?? FindEmbeddedGameVersion(unicode);

                            if (!string.IsNullOrWhiteSpace(version))
                                return version;
                        }
                    }
                }
                catch
                {
                    // Fall through to the Steam manifest fallback below.
                }
            }

            // Fallback for installations where globalgamemanagers cannot be
            // opened: only a non-empty BetaKey inside UserConfig means Beta.
            var gameDirectory = new DirectoryInfo(fullGamePath);
            var commonDirectory = gameDirectory.Parent;
            var steamAppsDirectory = commonDirectory?.Parent;

            if (steamAppsDirectory is not null &&
                steamAppsDirectory.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase))
            {
                var manifestPath = Path.Combine(
                    steamAppsDirectory.FullName,
                    "appmanifest_1017180.acf");

                if (File.Exists(manifestPath))
                {
                    var manifest = File.ReadAllText(manifestPath);
                    var userConfigMatch = Regex.Match(
                        manifest,
                        @"""UserConfig""\s*\{(?<block>.*?)\}",
                        RegexOptions.IgnoreCase |
                        RegexOptions.CultureInvariant |
                        RegexOptions.Singleline);

                    if (Regex.IsMatch(
                        manifest,
                        @"""buildid""\s*""11140900""",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    {
                        return AppConfig.LegacyMultiplayerBuild;
                    }

                    if (userConfigMatch.Success)
                    {
                        var betaMatch = Regex.Match(
                            userConfigMatch.Groups["block"].Value,
                            @"""BetaKey""\s*""(?<value>[^""]*)""",
                            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

                        if (betaMatch.Success &&
                            !string.IsNullOrWhiteSpace(betaMatch.Groups["value"].Value))
                        {
                            var betaKey = betaMatch.Groups["value"].Value;
                            return betaKey.IndexOf("old_multiplayer_test", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   betaKey.IndexOf("20230502d", StringComparison.OrdinalIgnoreCase) >= 0
                                ? AppConfig.LegacyMultiplayerBuild
                                : AppConfig.CurrentTestBuild;
                        }

                        return AppConfig.LegacyBuild;
                    }
                }
            }

            return string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string? FindEmbeddedGameVersion(string text)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var legacyMultiplayer = Regex.Match(
            text,
            @"v?2023\.05\.02d[_\-\s]*non[_\-\s]*VR[_\-\s]*Multi",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (legacyMultiplayer.Success)
            return AppConfig.LegacyMultiplayerBuild;

        var matches = Regex.Matches(
            text,
            @"v20\d{2}\.\d{2}\.\d{2}[a-zA-Z0-9_]*",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Prefer a real 2023/2024/2025 game build over unrelated version
        // strings that might occur earlier in Unity metadata.
        foreach (Match match in matches)
        {
            var value = match.Value;
            if (value.Contains("2023", StringComparison.OrdinalIgnoreCase) ||
                value.Contains("2024", StringComparison.OrdinalIgnoreCase) ||
                value.Contains("2025", StringComparison.OrdinalIgnoreCase) ||
                value.Contains("test", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return matches.Count > 0 ? matches[0].Value : null;
    }

    public ModLoaderInfo DetectModLoader(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            return new(false, "Game directory not found", string.Empty, false);

        var winHttp = Path.Combine(gamePath, "winhttp.dll");
        var tldLoaderFolder = Path.Combine(gamePath, "TLDModLoader");
        var activeLegacyEntryPoint = GetActiveLegacyTldLoaderEntryPoint(gamePath);
        var hasActiveTldLoader = !string.IsNullOrWhiteSpace(activeLegacyEntryPoint);

        // A managed TLDLoader.dll is only an installed payload, not proof that
        // the game can enter it. Require version.dll or a patched Assembly-CSharp
        // that contains an exact AssemblyRef to TLDLoader before reporting it.
        if (HasBepInExInstallation(gamePath))
        {
            var horizonCorePath = Path.Combine(
                gamePath,
                "HorizonCore",
                "HorizonCore.Preloader.dll");

            var status = File.Exists(horizonCorePath)
                ? "HorizonCore Engine active"
                : "HorizonCore Engine ready • auto-deploy on launch";

            return new(true, status,
                File.Exists(horizonCorePath) ? horizonCorePath : (activeLegacyEntryPoint ?? winHttp),
                true);
        }

        if (hasActiveTldLoader || Directory.Exists(tldLoaderFolder))
            return new(
                true,
                "HorizonCore Engine ready • legacy compatibility backend",
                Path.Combine(gamePath, "HorizonCore"),
                false);

        return new(false, "HorizonCore Engine not installed", string.Empty, false);
    }

    public void RefreshRuntimeStatus(AppConfig config)
    {
        var info = DetectModLoader(config.GamePath);
        config.ModLoaderDetected = info.IsInstalled;
        config.ModLoaderStatus = info.Status;
        config.DetectedLoaderFile = info.DetectedFile;
    }

    public Task<long> GetCacheSizeBytesAsync(CancellationToken ct = default) =>
        Task.Run(() =>
        {
            if (!Directory.Exists(AppConfig.CacheDirectory))
                return 0L;

            long total = 0;
            foreach (var file in Directory.EnumerateFiles(AppConfig.CacheDirectory, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                try { total += new FileInfo(file).Length; } catch { }
            }

            return total;
        }, ct);

    public Task<int> ClearGameTemporaryCacheAsync(string gamePath, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            var runningProcesses = Process.GetProcessesByName("TheLongDrive");
            var gameIsRunning = runningProcesses.Length > 0;
            foreach (var process in runningProcesses)
                process.Dispose();

            if (gameIsRunning)
                throw new InvalidOperationException("Закрий The Long Drive перед очищенням кешу.");

            var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(gamePath) && Directory.Exists(gamePath))
            {
                var dataDirectory = Path.Combine(gamePath, "TheLongDrive_Data");
                directories.Add(Path.Combine(dataDirectory, "Temp"));
                directories.Add(Path.Combine(dataDirectory, "Logs"));
                files.Add(Path.Combine(dataDirectory, "output_log.txt"));
            }

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                directories.Add(Path.Combine(localAppData, "D3DSCache"));
                directories.Add(Path.Combine(localAppData, "Unity", "cache"));
            }

            // Unity Player logs usually live below LocalLow/<Company>/<Product>.
            var localLow = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow");
            if (Directory.Exists(localLow))
            {
                try
                {
                    foreach (var companyDirectory in Directory.EnumerateDirectories(localLow))
                    {
                        foreach (var productDirectory in Directory.EnumerateDirectories(companyDirectory))
                        {
                            var productName = Path.GetFileName(productDirectory);
                            if (!productName.Contains("The Long Drive", StringComparison.OrdinalIgnoreCase) &&
                                !productName.Contains("TheLongDrive", StringComparison.OrdinalIgnoreCase))
                                continue;

                            files.Add(Path.Combine(productDirectory, "Player.log"));
                            files.Add(Path.Combine(productDirectory, "Player-prev.log"));
                            files.Add(Path.Combine(productDirectory, "output_log.txt"));
                        }
                    }
                }
                catch { }
            }

            var removed = 0;
            foreach (var directory in directories)
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(directory)) continue;

                try
                {
                    foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                    {
                        ct.ThrowIfCancellationRequested();
                        try { File.Delete(file); removed++; } catch { }
                    }

                    foreach (var child in Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories)
                                 .OrderByDescending(path => path.Length))
                    {
                        ct.ThrowIfCancellationRequested();
                        try { if (Directory.Exists(child)) Directory.Delete(child, false); } catch { }
                    }
                }
                catch { }
            }

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (File.Exists(file))
                    {
                        File.Delete(file);
                        removed++;
                    }
                }
                catch { }
            }

            return removed;
        }, ct);

    private static HashSet<string> BuildTrackedInstallRoots(
        string gamePath,
        IEnumerable<string>? knownInstalledPaths)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (knownInstalledPaths is null)
            return roots;

        foreach (var path in knownInstalledPaths)
        {
            if (string.IsNullOrWhiteSpace(path))
                continue;

            try
            {
                var normalized = path.Replace('/', Path.DirectorySeparatorChar);
                var fullPath = Path.GetFullPath(
                    Path.IsPathRooted(normalized)
                        ? normalized
                        : Path.Combine(gamePath ?? string.Empty, normalized));
                roots.Add(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
            catch
            {
                // Ignore malformed historical metadata instead of breaking the scan.
            }
        }

        return roots;
    }

    private static bool IsTrackedInstalledPath(
        string filePath,
        HashSet<string> trackedInstallRoots)
    {
        if (trackedInstallRoots.Count == 0)
            return false;

        var fullPath = Path.GetFullPath(filePath);
        var disabledSuffix = ".disabled";

        foreach (var root in trackedInstallRoots)
        {
            if (string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fullPath, root + disabledSuffix, StringComparison.OrdinalIgnoreCase))
                return true;

            var rootPrefix = root + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public async Task<IReadOnlyList<ModItem>> ScanLocalModsAsync(
        string gamePath,
        CancellationToken ct = default,
        IEnumerable<string>? knownInstalledPaths = null)
    {
        var trackedInstallRoots = BuildTrackedInstallRoots(gamePath, knownInstalledPaths);

        return await Task.Run(() =>
        {
            var roots = new List<string>();
            if (!string.IsNullOrWhiteSpace(gamePath))
            {
                roots.Add(Path.Combine(gamePath, "BepInEx", "plugins"));
                roots.Add(Path.Combine(gamePath, "HorizonMods", "plugins"));
                roots.Add(Path.Combine(gamePath, "Mods"));
            }

            roots.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "TheLongDrive", "Mods"));

            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(root)) continue;

                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    var lower = file.ToLowerInvariant();
                    if (!lower.EndsWith(".dll") && !lower.EndsWith(".dll.disabled"))
                        continue;

                    var fullPath = Path.GetFullPath(file);
                    if (IsTrackedInstalledPath(fullPath, trackedInstallRoots) ||
                        IsBuiltInCompanionFilePath(gamePath,
                            fullPath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                                ? fullPath[..^".disabled".Length]
                                : fullPath))
                    {
                        continue;
                    }

                    files.Add(fullPath);
                }
            }

            var result = new List<ModItem>();
            foreach (var file in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();

                var activePath = RemoveTrailingDisabledSuffixes(file);
                var fileName = Path.GetFileName(activePath);
                var disabled = HasDisabledVariant(activePath);

                result.Add(new ModItem
                {
                    Id = "local:" + activePath.ToLowerInvariant(),
                    Name = Path.GetFileNameWithoutExtension(fileName),
                    Version = "Local",
                    Author = "Local mod",
                    Description = "Локальний мод, знайдений HorizonLoader на диску.",
                    Category = "Local",
                    SourceUrl = "local:" + activePath,
                    DownloadUrl = string.Empty,
                    FileName = fileName,
                    InstallPath = activePath,
                    InstallMode = "Local",
                    SupportedGameVersion = "Local",
                    IsLiveDiscovery = false,
                    IsVerifiedCompatibility = false,
                    IsLocalOnly = true,
                    IsInstalled = true,
                    IsEnabled = !disabled,
                    CompatibilityStatus = "Локальний файл",
                    CompatibilityStatusKind = "Unknown",
                    CanInstall = true
                });
            }

            return (IReadOnlyList<ModItem>)result;
        }, ct);
    }

    public async Task RefreshInstallationStateAsync(
        IEnumerable<ModItem> mods,
        string modsPath,
        string gamePath,
        CancellationToken ct = default,
        string? targetGameVersion = null)
    {
        var snapshot = mods.ToList();

        var states = await Task.Run(() =>
        {
            if (!string.IsNullOrWhiteSpace(modsPath))
                Directory.CreateDirectory(modsPath);

            var result = new List<(ModItem Mod, bool IsInstalled, bool IsEnabled)>(snapshot.Count);
            foreach (var mod in snapshot)
            {
                ct.ThrowIfCancellationRequested();

                try
                {
                    if (IsArchivePackage(mod))
                {
                    var archiveState = GetArchiveInstallState(mod);
                    result.Add((mod, archiveState.IsInstalled, archiveState.IsEnabled));
                    continue;
                }

                var target = RemoveTrailingDisabledSuffixes(
                    ResolveInstallFilePath(mod, modsPath, gamePath, targetGameVersion));
                    var active = File.Exists(target);
                    var disabled = HasDisabledVariant(target);
                    result.Add((mod, active || disabled, active && !disabled));
                }
                catch
                {
                    result.Add((mod, false, false));
                }
            }

            return result;
        }, ct);

        // Update observable properties on the caller's context (the WPF UI thread).
        foreach (var state in states)
        {
            state.Mod.IsInstalled = state.IsInstalled;
            state.Mod.IsEnabled = state.IsEnabled;
        }
    }

    private static void ConfigureGitHubToken(string? token)
    {
        _githubToken = token?.Trim() ?? string.Empty;
    }

    private static bool IsGitHubHost(Uri uri) =>
        uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase);

    private static bool IsGitHubDownloadHost(Uri uri) =>
        IsGitHubHost(uri) ||
        uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static bool IsGitHubAuthorizationHost(Uri uri) =>
        uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase);

    private static bool IsRedirectStatus(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.MovedPermanently ||
        statusCode == HttpStatusCode.Redirect ||
        statusCode == HttpStatusCode.RedirectMethod ||
        statusCode == HttpStatusCode.TemporaryRedirect ||
        statusCode == HttpStatusCode.PermanentRedirect;

    private static bool IsHorizonMirrorFileUrl(string? value)
    {
        return Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) &&
               uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) &&
               uri.AbsolutePath.StartsWith(
                   "/m11735394-beep/HorizonLoader/main/mods_mirror/",
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVerifiedMirrorCatalogItem(ModItem item) =>
        item is not null &&
        IsHorizonMirrorFileUrl(item.DownloadUrl) &&
        IsDirectModFileUrl(item.DownloadUrl) &&
        item.FileSize > 0;

    private static bool HasDirectCatalogDownload(ModItem item) =>
        item is not null &&
        (IsDirectModFileUrl(item.DownloadUrl) || IsDirectModFileUrl(item.FallbackUrl));

    private static bool IsDirectModFileUrl(string? value)
    {
        return Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) &&
               (Path.GetExtension(uri.AbsolutePath).Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(uri.AbsolutePath).Equals(".zip", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<HttpResponseMessage> SendGitHubGetAsync(
        string url,
        HttpCompletionOption completionOption,
        CancellationToken ct,
        string? accept = null,
        string? userAgent = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var initialUri) ||
            (initialUri.Scheme != Uri.UriSchemeHttps && initialUri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("A valid absolute HTTP or HTTPS URL is required.");
        }

        var token = _githubToken?.Trim() ?? string.Empty;
        var useAuthorization = !string.IsNullOrWhiteSpace(token);
        var acceptHeader = string.IsNullOrWhiteSpace(accept) ? GitHubDownloadAccept : accept;

        // The User-Agent is deliberately fixed for every hop, including CDN
        // redirects. The optional legacy parameter remains for call compatibility.
        _ = userAgent;

        for (var authAttempt = 0; authAttempt < 2; authAttempt++)
        {
            var currentUri = initialUri;
            var retryWithoutAuthorization = false;

            for (var redirectCount = 0; redirectCount <= 10; redirectCount++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                request.Headers.UserAgent.ParseAdd(GitHubRequestUserAgent);
                request.Headers.Accept.ParseAdd(acceptHeader);
                // Revalidate release metadata instead of trusting a stale intermediary cache.
                request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
                {
                    NoCache = true,
                    NoStore = true
                };
                request.Headers.Pragma.ParseAdd("no-cache");

                var sentAuthorization = useAuthorization && IsGitHubAuthorizationHost(currentUri);
                if (sentAuthorization)
                {
                    request.Headers.Authorization =
                        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                }

                var response = await GitHubHttp.SendAsync(request, completionOption, ct);

                if (sentAuthorization && authAttempt == 0 &&
                    response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    response.Dispose();
                    useAuthorization = false;
                    retryWithoutAuthorization = true;
                    break;
                }

                if (IsRedirectStatus(response.StatusCode) &&
                    response.Headers.Location is not null)
                {
                    if (redirectCount == 10)
                    {
                        response.Dispose();
                        throw new HttpRequestException("GitHub download exceeded the maximum redirect count.");
                    }

                    var nextUri = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location
                        : new Uri(currentUri, response.Headers.Location);

                    if (nextUri.Scheme != Uri.UriSchemeHttps && nextUri.Scheme != Uri.UriSchemeHttp)
                    {
                        response.Dispose();
                        throw new HttpRequestException("GitHub returned an unsupported download redirect.");
                    }

                    // Dispose the redirect response and create a fresh request.
                    // The next hop receives the same User-Agent and Accept, but
                    // Authorization is added only for github.com/api.github.com.
                    response.Dispose();
                    currentUri = nextUri;
                    continue;
                }

                return response;
            }

            if (!retryWithoutAuthorization)
                break;
        }

        throw new InvalidOperationException("The GitHub request could not be completed.");
    }

    private static async Task<T?> GetGitHubJsonAsync<T>(string url, CancellationToken ct)
    {
        using var response = await SendGitHubGetAsync(
            url,
            HttpCompletionOption.ResponseHeadersRead,
            ct,
            "application/vnd.github+json",
            "HorizonLoader/1.0");
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, ct);
    }

    private static async Task<string> GetGitHubReadmeMarkdownAsync(string repository, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(repository))
            return string.Empty;
        Task<string> task;
        lock (_githubCacheLock)
        {
            if (!_githubReadmeCache.TryGetValue(repository, out task!))
            {
                task = FetchGitHubReadmeMarkdownAsync(repository);
                _githubReadmeCache[repository] = task;
            }
        }
        return await task.WaitAsync(ct);
    }

    private static async Task<string> FetchGitHubReadmeMarkdownAsync(string repository)
    {
        try
        {
            var readmeUrl = $"https://api.github.com/repos/{repository}/readme";
            var readme = await GetGitHubJsonAsync<GitHubReadmeResponse>(readmeUrl, CancellationToken.None);
            return DecodeGitHubContent(readme?.Content, readme?.Encoding);
        }
        catch { return string.Empty; }
    }

    private static readonly Dictionary<string, string> CurrentGitHubRepositoryOverrides =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["M-ultiTool"] = "OfficiallyM/M-ultiTool",
            ["M-ultiTool_v3.0.2"] = "OfficiallyM/M-ultiTool",
            ["TLD-MP"] = "TLD-RevaMP/TLD-RevaMP",
            ["TLD RevaMP Core"] = "TLD-RevaMP/TLD-RevaMP"
        };

    private static bool IsEmbeddedTldLoaderMod(ModItem mod)
    {
        return mod.Name.Equals("M-ultiTool", StringComparison.OrdinalIgnoreCase) ||
               mod.Name.Equals("M-ultiTool_v3.0.2", StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetPreferredCurrentGitHubRepository(ModItem mod)
    {
        foreach (var pair in CurrentGitHubRepositoryOverrides)
        {
            if (mod.Name.Equals(pair.Key, StringComparison.OrdinalIgnoreCase))
                return pair.Value;
        }

        return null;
    }

    private async Task<string> ResolveDownloadUrlAsync(
        ModItem mod,
        CancellationToken ct,
        bool preferLegacyRelease = false,
        bool preferCurrentRelease = false)
    {
        var preferredRepository = !preferLegacyRelease && preferCurrentRelease
            ? GetPreferredCurrentGitHubRepository(mod)
            : null;

        var direct = mod.DownloadUrl?.Trim() ?? string.Empty;
        var directIsReleasePage = false;
        var directIsGitHubReleaseAsset = TryGetGitHubReleaseRepository(
            direct,
            out var directReleaseRepository);

        if (Uri.TryCreate(direct, UriKind.Absolute, out var directUri) &&
            IsGitHubHost(directUri) &&
            !IsDirectModFileUrl(direct))
        {
            var parts = directUri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            directIsReleasePage = parts.Length == 2 ||
                (parts.Length >= 3 &&
                 parts[2].Equals("releases", StringComparison.OrdinalIgnoreCase) &&
                 (parts.Length == 3 ||
                  (parts.Length >= 4 && parts[3].Equals("latest", StringComparison.OrdinalIgnoreCase))));
        }

        // A catalog/community entry with an actual DLL/ZIP URL is already
        // resolved. Do not spend an API request looking up the latest release.
        if (!string.IsNullOrWhiteSpace(direct) &&
            (IsDirectModFileUrl(direct) ||
             ((!direct.StartsWith("https://api.github.com/", StringComparison.OrdinalIgnoreCase) &&
               !direct.StartsWith("http://api.github.com/", StringComparison.OrdinalIgnoreCase)) &&
              !directIsReleasePage)))
        {
            var isKnownCurrentRepository =
                !string.IsNullOrWhiteSpace(preferredRepository) &&
                (direct.Contains(preferredRepository, StringComparison.OrdinalIgnoreCase) ||
                 mod.SourceUrl.Contains(preferredRepository, StringComparison.OrdinalIgnoreCase));

            if ((!preferLegacyRelease && !preferCurrentRelease) ||
                (preferLegacyRelease && (!directIsGitHubReleaseAsset || string.IsNullOrWhiteSpace(directReleaseRepository))) ||
                (preferCurrentRelease && isKnownCurrentRepository))
            {
                return direct;
            }
        }

        var repository = preferredRepository
            ?? (!string.IsNullOrWhiteSpace(directReleaseRepository)
                ? directReleaseRepository
                : TryGetGitHubRepository(
                    mod.SourceUrl,
                    direct,
                    null,
                    mod.Id));

        if (repository is null)
        {
            var mirrorUrl = await FindGitHubMirrorDllUrlAsync(mod, ct);
            if (!string.IsNullOrWhiteSpace(mirrorUrl))
            {
                ConfigureRawDllMod(mod, mirrorUrl, "DLL знайдено через GitHub Search API");
                return mirrorUrl;
            }

            throw new InvalidOperationException($"Mod \"{mod.Name}\" has no GitHub repository or direct download URL.");
        }

        (GitHubRelease? Release, GitHubAsset? Asset, bool IsCurrentBuild, bool IsLegacyBuild) verification =
            (null, null, false, false);

        try
        {
            verification = await ResolveVerifiedGitHubAssetAsync(
                new GitHubRepository { FullName = repository, Name = mod.Name, Description = mod.Description },
                ct,
                preferLegacyRelease,
                preferCurrentRelease);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Release API/web lookup can fail with 404, 403 or 429. Try the
            // repository tree before giving up on an otherwise installable mod.
        }

        var asset = verification.Asset;
        if (asset is null || string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
        {
            if (preferLegacyRelease)
            {
                if (directIsGitHubReleaseAsset &&
                    ContainsLegacyReleaseMarker(direct))
                {
                    return direct;
                }

                throw new InvalidOperationException(
                    $"Для мода \"{mod.Name}\" не знайдено сумісний GitHub Release/asset для 2023 Legacy. " +
                    "Потрібен реліз із тегом 2023/legacy або випуск до 1 жовтня 2024 року.");
            }

            if (preferCurrentRelease)
            {
                throw new InvalidOperationException(
                    $"Для мода \"{mod.Name}\" не знайдено актуальний GitHub Release/asset для {AppConfig.CurrentTestBuild}. " +
                    "Стара версія з WorkshopTLDMods навмисно не використовується на 2024 test.");
            }

            var rawDllUrl = await FindGitHubRawDllUrlAsync(
                repository,
                ct,
                mod.FileName,
                mod.Name);

            if (string.IsNullOrWhiteSpace(rawDllUrl))
                rawDllUrl = await FindGitHubMirrorDllUrlAsync(mod, ct);

            if (string.IsNullOrWhiteSpace(rawDllUrl))
                throw new InvalidOperationException(GetDeletedGitHubModMessage());

            ConfigureRawDllMod(
                mod,
                rawDllUrl,
                "DLL знайдено в репозиторії або дзеркалі GitHub");
            return rawDllUrl;
        }

        var isZip = asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        mod.DownloadUrl = asset.BrowserDownloadUrl!;
        mod.FileName = SanitizeFileName(asset.Name);
        mod.Version = verification.Release?.TagName ?? mod.Version;
        mod.LastUpdated = verification.Release?.PublishedAt ?? mod.LastUpdated;
        mod.InstallMode = isZip ? "GameRoot" : "Plugin";
        mod.InstallPath = isZip ? string.Empty : "BepInEx/plugins/" + mod.FileName;

        if (verification.IsCurrentBuild)
        {
            mod.SupportedGameVersion = AppConfig.CurrentTestBuild;
            mod.IsVerifiedCompatibility = true;
            mod.CompatibilityStatusKind = "Current";
            mod.CompatibilityStatus = "Робочий • V2024.11.26b";
        }
        else if (verification.IsLegacyBuild)
        {
            mod.SupportedGameVersion = AppConfig.LegacyBuild;
            mod.IsVerifiedCompatibility = false;
            mod.CompatibilityStatusKind = "Legacy";
            mod.CompatibilityStatus = "Застарілий (2023)";
        }

        mod.CanInstall = true;
        return mod.DownloadUrl;
    }

    private async Task<(HttpResponseMessage Response, string Url)> GetModDownloadResponseAsync(
        string downloadUrl,
        ModItem mod,
        CancellationToken ct)
    {
        var directUrls = new List<string>();
        if (!string.IsNullOrWhiteSpace(downloadUrl))
            directUrls.Add(downloadUrl.Trim());

        // Older catalog entries may have a GitHub DownloadUrl and a distinct
        // working FallbackUrl. Always try that direct URL before repository search.
        if (IsDirectModFileUrl(mod.FallbackUrl) &&
            !directUrls.Contains(mod.FallbackUrl.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            directUrls.Add(mod.FallbackUrl.Trim());
        }

        if (directUrls.Count == 0)
            throw new InvalidOperationException($"Mod \"{mod.Name}\" has no direct DLL/ZIP download URL.");

        string? lastRateLimitedUrl = null;
        HttpStatusCode? rateLimitStatus = null;
        var sawNotFound = false;

        foreach (var candidateUrl in directUrls)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var response = await SendGitHubGetAsync(
                    candidateUrl,
                    HttpCompletionOption.ResponseHeadersRead,
                    ct,
                    GitHubDownloadAccept,
                    GitHubRequestUserAgent);

                if (response.IsSuccessStatusCode)
                    return (response, candidateUrl);

                var statusCode = response.StatusCode;
                if (statusCode != HttpStatusCode.NotFound &&
                    statusCode != HttpStatusCode.Forbidden &&
                    (int)statusCode != 429)
                {
                    return (response, candidateUrl);
                }

                response.Dispose();
                sawNotFound |= statusCode == HttpStatusCode.NotFound;

                if (statusCode == HttpStatusCode.Forbidden || (int)statusCode == 429)
                {
                    lastRateLimitedUrl = candidateUrl;
                    rateLimitStatus = statusCode;
                    if (attempt == 0)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1.5), ct);
                        continue;
                    }
                }

                break;
            }
        }

        // Only search GitHub repositories if one of the failed direct URLs is
        // actually hosted by GitHub. A GitLab 403/429 is not a GitHub search issue,
        // and the HorizonLoader mirror itself is not an upstream mod repository.
        var githubUrl = directUrls.FirstOrDefault(candidate =>
            Uri.TryCreate(candidate, UriKind.Absolute, out var candidateUri) &&
            IsGitHubDownloadHost(candidateUri));

        var repository = TryGetGitHubRepository(
            mod.SourceUrl,
            null,
            githubUrl,
            mod.Id);

        if (string.Equals(repository, "m11735394-beep/HorizonLoader", StringComparison.OrdinalIgnoreCase))
            repository = null;

        string? rawDllUrl = null;
        if (!string.IsNullOrWhiteSpace(repository))
        {
            rawDllUrl = await FindGitHubRawDllUrlAsync(
                repository,
                ct,
                mod.FileName,
                mod.Name);
        }

        if (string.IsNullOrWhiteSpace(rawDllUrl) && sawNotFound)
            rawDllUrl = await FindGitHubMirrorDllUrlAsync(mod, ct);

        if (!string.IsNullOrWhiteSpace(rawDllUrl) &&
            !directUrls.Contains(rawDllUrl, StringComparer.OrdinalIgnoreCase))
        {
            var rawResponse = await SendGitHubGetAsync(
                rawDllUrl,
                HttpCompletionOption.ResponseHeadersRead,
                ct,
                GitHubDownloadAccept,
                GitHubRequestUserAgent);

            if (rawResponse.IsSuccessStatusCode)
            {
                ConfigureRawDllMod(mod, rawDllUrl, "DLL знайдено в резервному джерелі GitHub");
                return (rawResponse, rawDllUrl);
            }

            rawResponse.Dispose();
        }

        if (lastRateLimitedUrl is not null &&
            Uri.TryCreate(lastRateLimitedUrl, UriKind.Absolute, out var limitedUri) &&
            !IsGitHubDownloadHost(limitedUri))
        {
            throw new InvalidOperationException(
                $"Сервер {limitedUri.Host} тимчасово обмежив завантаження ({(int)rateLimitStatus!.Value}). Резервне посилання також недоступне; спробуйте ще раз пізніше.");
        }

        if (rateLimitStatus == HttpStatusCode.Forbidden ||
            (rateLimitStatus.HasValue && (int)rateLimitStatus.Value == 429))
        {
            throw new InvalidOperationException(
                "GitHub тимчасово обмежив завантаження (403/429). Перевірте GitHub Token або спробуйте пізніше; резервні прямі посилання вже перевірені.");
        }

        if (sawNotFound)
            throw new InvalidOperationException(GetDeletedGitHubModMessage());

        throw new InvalidOperationException(
            $"Не вдалося завантажити мод \"{mod.Name}\": основне та резервне посилання недоступні.");
    }


    /// <summary>
    /// Detects classic 2023 Legacy mod dependencies from the installed Mods
    /// tree and installs missing first-party library payloads before TLDLoader
    /// starts. The resolver prefers the supplied catalog/bundled catalog and
    /// only falls back to the pinned first-party mirror URL when necessary.
    /// </summary>
    public async Task<IReadOnlyList<string>> EnsureLegacyDependenciesAsync(
        IEnumerable<ModItem>? catalog,
        string gamePath,
        string modsPath,
        string? targetGameVersion,
        CancellationToken ct = default)
    {
        LastDependencyPreparationWarning = string.Empty;

        var installedBranch = string.IsNullOrWhiteSpace(gamePath)
            ? string.Empty
            : DetectInstalledGameBranch(gamePath);
        if (!AppConfig.IsLegacyGameVersion(targetGameVersion) &&
            !AppConfig.IsLegacyGameVersion(installedBranch))
        {
            return Array.Empty<string>();
        }

        await _legacyDependencyInstallGate.WaitAsync(ct);
        try
        {
            var requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var catalogItems = (catalog ?? Array.Empty<ModItem>()).ToList();

            foreach (var mod in catalogItems.Where(IsCatalogOrLegacyDependencyTrigger))
            {
                foreach (var key in GetKnownLegacyDependencyKeys(mod))
                    requested.Add(key);
            }

            var installedFiles = EnumerateLegacyDependencyFiles(gamePath, modsPath).ToList();
            foreach (var file in installedFiles)
            {
                var fileName = Path.GetFileName(file);
                foreach (var spec in KnownLegacyDependencies.Values)
                {
                    if (spec.TriggerFileNames.Any(
                        trigger => string.Equals(trigger, fileName, StringComparison.OrdinalIgnoreCase)))
                    {
                        requested.Add(spec.Key);
                    }

                    if (Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
                        spec.AssemblyNames.Any(
                            assemblyName => ReferencesAssembly(file, assemblyName, exactName: true)))
                    {
                        requested.Add(spec.Key);
                    }
                }
            }

            if (requested.Count == 0)
                return Array.Empty<string>();

            var installedDependencies = new List<string>();
            var failedDependencies = new List<string>();

            foreach (var key in requested)
            {
                ct.ThrowIfCancellationRequested();

                if (!KnownLegacyDependencies.TryGetValue(key, out var spec))
                    continue;

                if (FindInstalledLegacyDependency(spec, gamePath, modsPath) is not null)
                    continue;

                ModItem? dependencyMod = FindLegacyDependencyCatalogItem(catalogItems, spec);
                if (dependencyMod is null)
                {
                    var bundledCatalog = await TryLoadBundledCatalogAsync(ct);
                    dependencyMod = FindLegacyDependencyCatalogItem(bundledCatalog, spec);
                }

                dependencyMod ??= CreateFallbackLegacyDependencyItem(spec);

                try
                {
                    await DownloadModAsync(
                        dependencyMod,
                        string.IsNullOrWhiteSpace(modsPath) ? AppConfig.DocumentsModsPath : modsPath,
                        gamePath,
                        ct,
                        allowLegacy: true,
                        ensureLegacyLoaders: false,
                        targetGameVersion: AppConfig.LegacyBuild,
                        ensureLegacyDependencies: false);

                    if (FindInstalledLegacyDependency(spec, gamePath, modsPath) is null)
                        throw new InvalidDataException(
                            "The dependency installer completed but the library file is still missing.");

                    installedDependencies.Add(spec.DisplayName);
                    Trace.TraceInformation(
                        "HorizonLoader: automatically installed legacy dependency " +
                        spec.DisplayName + " (" + string.Join(", ", spec.AssemblyNames) + ").");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failedDependencies.Add(spec.DisplayName + ": " + ex.Message);
                    Trace.TraceWarning(
                        "HorizonLoader: could not automatically install legacy dependency " +
                        spec.DisplayName + ": " + ex);
                }
            }

            if (failedDependencies.Count > 0)
            {
                LastDependencyPreparationWarning =
                    "Не вдалося автоматично встановити залежності: " +
                    string.Join("; ", failedDependencies);
            }

            return installedDependencies;
        }
        finally
        {
            _legacyDependencyInstallGate.Release();
        }
    }

    private static bool IsCatalogOrLegacyDependencyTrigger(ModItem mod)
    {
        if (mod is null)
            return false;

        return mod.IsInstalled ||
               AppConfig.IsLegacyGameVersion(mod.SupportedGameVersion) ||
               string.Equals(mod.InstallMode, "ModsFolder", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> GetKnownLegacyDependencyKeys(ModItem mod)
    {
        var id = mod.Id ?? string.Empty;
        var name = mod.Name ?? string.Empty;
        var fileName = mod.FileName ?? string.Empty;
        var description = mod.Description ?? string.Empty;
        var text = string.Join(" ", id, name, fileName, description);

        if (string.Equals(id, "backpackmod", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("BackpackMod.dll", StringComparison.OrdinalIgnoreCase) ||
            text.IndexOf("advanced modding toolkit", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("#!amt", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            yield return "amt";
        }

        if (string.Equals(id, "policemod", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("PoliceMod.zip", StringComparison.OrdinalIgnoreCase) ||
            text.IndexOf("runden_ai", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("ai traffic", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            yield return "runden-ai";
        }
    }

    private static IEnumerable<string> EnumerateLegacyDependencyFiles(
        string gamePath,
        string modsPath)
    {
        var roots = new[]
        {
            modsPath,
            AppConfig.DocumentsModsPath,
            string.IsNullOrWhiteSpace(gamePath) ? string.Empty : Path.Combine(gamePath, "BepInEx", "plugins")
        }
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .Select(path =>
        {
            try { return Path.GetFullPath(path); }
            catch { return string.Empty; }
        })
        .Where(Directory.Exists)
        .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var root in roots)
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                var extension = Path.GetExtension(file);
                if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }
        }
    }

    private static string? FindInstalledLegacyDependency(
        LegacyDependencySpec spec,
        string gamePath,
        string modsPath)
    {
        var candidates = new HashSet<string>(spec.FileNames, StringComparer.OrdinalIgnoreCase);
        foreach (var file in EnumerateLegacyDependencyFiles(gamePath, modsPath))
        {
            if (candidates.Contains(Path.GetFileName(file)))
                return file;
        }

        return null;
    }

    private static ModItem? FindLegacyDependencyCatalogItem(
        IEnumerable<ModItem> catalog,
        LegacyDependencySpec spec)
    {
        return catalog.FirstOrDefault(item =>
            string.Equals(item.Id, spec.Id, StringComparison.OrdinalIgnoreCase) ||
            spec.FileNames.Any(fileName =>
                string.Equals(fileName, item.FileName, StringComparison.OrdinalIgnoreCase)) ||
            item.Name.IndexOf(spec.DisplayName.Split(' ')[0], StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static ModItem CreateFallbackLegacyDependencyItem(LegacyDependencySpec spec)
    {
        return new ModItem
        {
            Id = spec.Id,
            Name = spec.DisplayName,
            Version = spec.Version,
            Author = spec.Key.Equals("amt", StringComparison.OrdinalIgnoreCase)
                ? "Rundens / Advanced Mod Tools"
                : "RUNDEN",
            Description = "Автоматично встановлювана бібліотека-залежність для класичних модів 2023 Legacy.",
            Category = "Modding Library / Dependency",
            DownloadUrl = spec.DownloadUrl,
            FallbackUrl = spec.FallbackUrl,
            SourceUrl = spec.FallbackUrl,
            FileName = spec.FileNames.Last(),
            InstallPath = string.Empty,
            InstallMode = "ModsFolder",
            SupportedGameVersion = AppConfig.LegacyBuild,
            Compatibility = AppConfig.LegacyBuild,
            IsVerifiedCompatibility = false,
            CanInstall = true
        };
    }

    public async Task DownloadModAsync(ModItem mod, string modsPath, string gamePath, CancellationToken ct = default, bool allowLegacy = false, bool ensureLegacyLoaders = true, string? targetGameVersion = null, bool ensureLegacyDependencies = true)
    {
        if (string.IsNullOrWhiteSpace(mod.DownloadUrl) &&
            TryGetGitHubRepository(mod.SourceUrl, mod.Id) is null)
            throw new InvalidOperationException($"Mod \"{mod.Name}\" has no download URL.");

        // A discovered GitHub result has no release URL until the user clicks
        // Install. Resolve it now and cache the release response by repository.
        var installedBranch = DetectInstalledGameBranch(gamePath);
        var preferLegacyRelease = AppConfig.IsLegacyGameVersion(installedBranch);
        var preferCurrentRelease = string.Equals(
            installedBranch,
            AppConfig.CurrentTestBuild,
            StringComparison.OrdinalIgnoreCase);
        var downloadUrl = await ResolveDownloadUrlAsync(
            mod,
            ct,
            preferLegacyRelease,
            preferCurrentRelease);
        mod.DownloadUrl = downloadUrl;

        if (IsCatalogForcedLegacyMod(mod))
            mod.InstallMode = "ModsFolder";

        if (AppConfig.IsLegacyGameVersion(mod.SupportedGameVersion) && !allowLegacy)
            throw new InvalidOperationException($"The mod \"{mod.Name}\" is marked {AppConfig.LegacyBuild} and is not safe for {AppConfig.CurrentTestBuild}.");

        if (AppConfig.IsLegacyGameVersion(DetectInstalledGameBranch(gamePath)) && ensureLegacyLoaders)
        {
            await EnsureLegacySupportAsync(Array.Empty<ModItem>(), gamePath, modsPath, ct);
        }

        if (!mod.IsCoreLoader &&
            IsBepInExInstallTarget(gamePath, modsPath, targetGameVersion) &&
            !HasBepInExInstallation(gamePath))
        {
            await EnsureBepInExInstallationAsync(
                gamePath,
                availableMods: null,
                targetGameVersion,
                ct);
        }

        if (mod.InstallMode == "Plugin" &&
            !DetectModLoader(gamePath).IsBepInEx &&
            !HasLegacyTldModLoader(gamePath))
        {
            throw new InvalidOperationException(
                "Для цього DLL потрібен активний HorizonCore Engine у The Long Drive.");
        }

        mod.IsDownloading = true;
        mod.DownloadProgress = 0;
        mod.HasKnownDownloadSize = false;
        mod.DownloadStatus = mod.Language == "en" ? "Preparing download..." : "Підготовка завантаження...";
        try
        {
            mod.DownloadStatus = mod.Language == "en" ? "Downloading files..." : "Завантаження файлів...";
            var downloadResponse = await GetModDownloadResponseAsync(downloadUrl, mod, ct);
            using var response = downloadResponse.Response;
            downloadUrl = downloadResponse.Url;
            response.EnsureSuccessStatusCode();
            const long maxModDownloadBytes = 1024L * 1024L * 1024L;
            if (response.Content.Headers.ContentLength is > maxModDownloadBytes)
                throw new InvalidDataException("The mod download exceeds the 1 GB safety limit.");
            var total = response.Content.Headers.ContentLength ?? mod.FileSize;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            var temp = Path.Combine(Path.GetTempPath(), $"HorizonLoader_{Guid.NewGuid():N}.download");
            var stopwatch = Stopwatch.StartNew();
            try
            {
                await using (var destination = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                {
                    var buffer = new byte[131072];
                    long current = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        current += read;
                        if (current > maxModDownloadBytes)
                            throw new InvalidDataException("The mod download exceeded the 1 GB safety limit.");

                        await destination.WriteAsync(buffer.AsMemory(0, read), ct);
                        var seconds = Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001);
                        mod.SetDownloadProgress(current, total, current / seconds);
                    }
                }
                var isArchive =
                    ModArchiveValidator.IsSupportedArchiveExtension(Path.GetExtension(new Uri(downloadUrl).AbsolutePath)) ||
                    ModArchiveValidator.IsSupportedArchiveExtension(Path.GetExtension(mod.FileName)) ||
                    string.Equals(response.Content.Headers.ContentType?.MediaType, "application/zip", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(response.Content.Headers.ContentType?.MediaType, "application/x-7z-compressed", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(response.Content.Headers.ContentType?.MediaType, "application/x-rar-compressed", StringComparison.OrdinalIgnoreCase);

                if (string.Equals(installedBranch, GameEngineInfo.Godot2026Build, StringComparison.OrdinalIgnoreCase) ||
                    GameVersionDetector.IsGodot2026(installedBranch) ||
                    new GameVersionDetector().Detect(gamePath).Engine == GameEngineKind.Godot4)
                {
                    var detectedFileName = Path.GetFileName(new Uri(downloadUrl).AbsolutePath);
                    if (string.IsNullOrWhiteSpace(detectedFileName) ||
                        !HasRecognizedGodotPackageExtension(detectedFileName))
                    {
                        detectedFileName = HasRecognizedGodotPackageExtension(mod.FileName)
                            ? mod.FileName
                            : isArchive
                                ? response.Content.Headers.ContentType?.MediaType?.Contains("7z", StringComparison.OrdinalIgnoreCase) == true
                                    ? "HorizonLoader_GodotMod.7z"
                                    : response.Content.Headers.ContentType?.MediaType?.Contains("rar", StringComparison.OrdinalIgnoreCase) == true
                                        ? "HorizonLoader_GodotMod.rar"
                                        : "HorizonLoader_GodotMod.zip"
                                : mod.FileName;
                    }

                    if (string.IsNullOrWhiteSpace(detectedFileName) ||
                        !Path.HasExtension(detectedFileName))
                        detectedFileName = "HorizonLoader_GodotMod.zip";

                    await using (var godotSource = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        var analysis = await RemoteArchiveValidator.AnalyzeAsync(
                            godotSource,
                            detectedFileName,
                            ct).ConfigureAwait(false);

                        if (!analysis.GodotReady || analysis.UnityOnly)
                        {
                            throw new InvalidOperationException(
                                "The selected mod is not a Godot 4 / 2026-ready package. Unity/BepInEx mods are blocked for the new-test branch." +
                                (analysis.Warnings.Count > 0
                                    ? Environment.NewLine + string.Join(Environment.NewLine, analysis.Warnings)
                                    : string.Empty));
                        }
                    }

                    await using (var godotInstallSource = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        var installed = await new GodotModManager(RemoteArchiveValidator).InstallAsync(
                            godotInstallSource,
                            detectedFileName,
                            gamePath,
                            ct).ConfigureAwait(false);

                        mod.InstallMode = "GodotMods";
                        mod.InstallPath = installed.FullPath;
                        mod.FileName = installed.FileName;
                    }

                    mod.IsInstalled = true;
                    mod.IsEnabled = true;
                    mod.DownloadProgress = 100;
                    mod.HasKnownDownloadSize = true;
                    mod.DownloadStatus = mod.Language == "en"
                        ? "Completed • Godot 2026"
                        : "Завершено • Godot 2026";

                    return;
                }

                if (isZip)
                {
                    mod.DownloadStatus = mod.Language == "en" ? "Extracting archive..." : "Розпакування архіву...";
                    mod.HasKnownDownloadSize = false;
                    var archiveReferences = GetArchiveAssemblyReferences(temp);
                    var legacyTldTarget =
                        AppConfig.IsLegacyGameVersion(installedBranch) ||
                        AppConfig.IsLegacyGameVersion(targetGameVersion) ||
                        IsCatalogForcedLegacyMod(mod) ||
                        archiveReferences.TldLoader;
                    if (legacyTldTarget)
                        mod.InstallMode = "ModsFolder";
                    else
                        mod.InstallMode = "GameRoot";
                    mod.InstallPath = string.Empty;
                    if (!mod.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        var archiveName = string.IsNullOrWhiteSpace(mod.FileName)
                            ? mod.Name + ".zip"
                            : mod.FileName;
                        mod.FileName = SanitizeFileName(Path.ChangeExtension(archiveName, ".zip"));
                    }

                    var archiveRoot = GetArchiveRoot(mod, gamePath, modsPath, targetGameVersion, temp);
                    Directory.CreateDirectory(archiveRoot);
                    await InstallArchiveAsync(temp, archiveRoot, mod, ct);
                    if (legacyTldTarget)
                    {
                        mod.DownloadStatus = mod.Language == "en"
                            ? "Preparing legacy mod assets..."
                            : "Підготовка ресурсів класичного мода...";
                        await EnsureLegacyAssetLayoutAsync(archiveRoot, mod, ct);
                    }
                    mod.InstallPath = Path.GetFullPath(archiveRoot);
                }
                else
                {
                    mod.DownloadStatus = mod.Language == "en" ? "Installing DLL..." : "Встановлення DLL...";
                    await InstallDllForDetectedLoaderAsync(temp, mod, gamePath, modsPath, targetGameVersion, ct);
                    if (AppConfig.IsLegacyGameVersion(installedBranch) ||
                        AppConfig.IsLegacyGameVersion(targetGameVersion) ||
                        IsCatalogForcedLegacyMod(mod) ||
                        ReferencesTldLoaderAssembly(temp))
                    {
                        EnsureLegacyAssetDirectories(mod);
                    }
                }
                mod.IsInstalled = true;
                mod.IsEnabled = true;
                mod.DownloadProgress = 100;
                mod.HasKnownDownloadSize = true;

                var legacyDependencyTarget =
                    AppConfig.IsLegacyGameVersion(installedBranch) ||
                    AppConfig.IsLegacyGameVersion(targetGameVersion) ||
                    IsCatalogForcedLegacyMod(mod);

                if (legacyDependencyTarget && ensureLegacyDependencies)
                {
                    var installedDependencies = await EnsureLegacyDependenciesAsync(
                        new[] { mod },
                        gamePath,
                        modsPath,
                        targetGameVersion ?? installedBranch ?? AppConfig.LegacyBuild,
                        ct);

                    mod.DownloadStatus = installedDependencies.Count > 0
                        ? (mod.Language == "en"
                            ? "Completed • dependencies repaired"
                            : "Завершено • залежності встановлено")
                        : (mod.Language == "en" ? "Completed" : "Завершено");
                }
                else
                {
                    mod.DownloadStatus = mod.Language == "en" ? "Completed" : "Завершено";
                }
            }
            finally { try { File.Delete(temp); } catch { } }
        }
        catch
        {
            mod.DownloadStatus = mod.Language == "en" ? "Installation failed" : "Помилка встановлення";
            throw;
        }
        finally { mod.IsDownloading = false; }
    }

    private static void EnsureLegacyAssetDirectories(ModItem mod)
    {
        var aliases = GetLegacyAssetFolderAliases(mod);
        var root = Path.Combine(AppConfig.DocumentsModsPath, "Assets");
        Directory.CreateDirectory(root);
        foreach (var alias in aliases)
            Directory.CreateDirectory(Path.Combine(root, alias));
    }

    private static async Task EnsureLegacyAssetLayoutAsync(
        string packageRoot,
        ModItem mod,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var aliases = GetLegacyAssetFolderAliases(mod);
            var modsAssetsRoot = Path.Combine(AppConfig.DocumentsModsPath, "Assets");
            Directory.CreateDirectory(modsAssetsRoot);
            var destinations = aliases
                .Select(alias => Path.Combine(modsAssetsRoot, alias))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            foreach (var destination in destinations)
                Directory.CreateDirectory(destination);

            var aliasSet = new HashSet<string>(aliases, StringComparer.OrdinalIgnoreCase);
            var assetDirectories = Directory.Exists(packageRoot)
                ? Directory.EnumerateDirectories(packageRoot, "*", SearchOption.AllDirectories)
                    .Where(directory =>
                    {
                        var name = Path.GetFileName(directory);
                        return name.Equals("Assets", StringComparison.OrdinalIgnoreCase) ||
                               name.Equals("AssetBundles", StringComparison.OrdinalIgnoreCase) ||
                               name.Equals("Bundles", StringComparison.OrdinalIgnoreCase) ||
                               name.Equals("Resources", StringComparison.OrdinalIgnoreCase);
                    })
                    .Prepend(packageRoot)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray()
                : Array.Empty<string>();

            const long maxSingleFileBytes = 1024L * 1024L * 1024L;
            long copiedBytes = 0;
            foreach (var assetDirectory in assetDirectories)
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(assetDirectory))
                    continue;

                var isPackageRoot = string.Equals(
                    Path.GetFullPath(assetDirectory).TrimEnd(Path.DirectorySeparatorChar),
                    Path.GetFullPath(packageRoot).TrimEnd(Path.DirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase);

                foreach (var source in Directory.EnumerateFiles(assetDirectory, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    if (isPackageRoot && !IsLegacyAssetBundleFile(source))
                        continue;

                    var info = new FileInfo(source);
                    if (!info.Exists || info.Length < 0 || info.Length > maxSingleFileBytes ||
                        copiedBytes + info.Length > 2L * 1024L * 1024L * 1024L)
                        continue;

                    var fullRoot = Path.GetFullPath(assetDirectory).TrimEnd(
                        Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    var fullSource = Path.GetFullPath(source);
                    if (!fullSource.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var relative = fullSource.Substring(fullRoot.Length);
                    var components = relative.Split(
                        new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                        StringSplitOptions.RemoveEmptyEntries);
                    if (components.Length == 0)
                        continue;

                    // Archives often ship Assets/<ModID>/<bundle>. Strip that first
                    // directory because the target already is Assets/<ModID>.
                    if (components.Length > 1 && aliasSet.Contains(components[0]))
                        relative = Path.Combine(components.Skip(1).ToArray());

                    foreach (var destination in destinations)
                    {
                        var target = Path.GetFullPath(Path.Combine(destination, relative));
                        var safePrefix = destination.TrimEnd(
                            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                            Path.DirectorySeparatorChar;
                        if (!target.StartsWith(safePrefix, StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (!string.Equals(fullSource, target, StringComparison.OrdinalIgnoreCase))
                        {
                            var targetDirectory = Path.GetDirectoryName(target);
                            if (string.IsNullOrWhiteSpace(targetDirectory))
                                continue;
                            Directory.CreateDirectory(targetDirectory);
                            File.Copy(fullSource, target, true);
                        }

                        // LoadBundle(mod, "name") expects the named bundle directly
                        // in Assets/<ModID>; preserve the original tree above and also
                        // provide a basename lookup for nested or extensionless bundles.
                        if (IsLegacyAssetBundleFile(fullSource))
                        {
                            var directTarget = Path.Combine(destination, Path.GetFileName(fullSource));
                            if (!string.Equals(fullSource, directTarget, StringComparison.OrdinalIgnoreCase))
                                File.Copy(fullSource, directTarget, true);
                        }
                    }

                    copiedBytes += info.Length;
                }
            }

            // Also scan the complete archive for bundles whose parent directory
            // is named after the mod instead of "Assets", or which are nested in
            // arbitrary package folders. Make them directly addressable by basename.
            if (Directory.Exists(packageRoot))
            {
                foreach (var source in Directory.EnumerateFiles(
                    packageRoot, "*", SearchOption.AllDirectories)
                    .OrderBy(file => file, StringComparer.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsLegacyAssetBundleFile(source))
                        continue;

                    var info = new FileInfo(source);
                    if (!info.Exists || info.Length < 0 || info.Length > maxSingleFileBytes ||
                        copiedBytes + info.Length > 2L * 1024L * 1024L * 1024L)
                        continue;

                    foreach (var destination in destinations)
                    {
                        var directTarget = Path.Combine(destination, Path.GetFileName(source));
                        if (string.Equals(
                            Path.GetFullPath(source),
                            Path.GetFullPath(directTarget),
                            StringComparison.OrdinalIgnoreCase))
                            continue;

                        File.Copy(source, directTarget, true);
                    }

                    copiedBytes += info.Length;
                }
            }

            // A surprising number of 2020-2023 archives put .unity3d or raw
            // UnityFS bundles beside the DLL or in the archive root, not under Assets.
            LoggerForLegacyAssetCopy(mod, copiedBytes, destinations);
        }, ct).ConfigureAwait(false);
    }

    private static void LoggerForLegacyAssetCopy(
        ModItem mod,
        long copiedBytes,
        IReadOnlyCollection<string> destinations)
    {
        // Kept local to ModService so install does not depend on the game runtime.
        System.Diagnostics.Debug.WriteLine(
            "HorizonLoader: prepared legacy assets for " + mod.Name +
            "; bytes mirrored=" + copiedBytes.ToString(CultureInfo.InvariantCulture) +
            "; aliases=" + string.Join(", ", destinations.Select(Path.GetFileName)));
    }

    private static string[] GetLegacyAssetFolderAliases(ModItem mod)
    {
        var candidates = new[]
        {
            mod.Id,
            mod.Name,
            GetArchivePackageFolderName(mod),
            Path.GetFileNameWithoutExtension(mod.FileName ?? string.Empty)
        };

        return candidates
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => SanitizeFileName(value.Trim()).Trim().TrimEnd('.', ' '))
            .Where(value => !string.IsNullOrWhiteSpace(value) && value != "." && value != "..")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsLegacyAssetBundleFile(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".unity3d", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".bundle", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".assetbundle", StringComparison.OrdinalIgnoreCase))
            return true;

        try
        {
            using var stream = File.OpenRead(path);
            var signature = new byte[16];
            var read = stream.Read(signature, 0, signature.Length);
            var header = Encoding.ASCII.GetString(signature, 0, read);
            return header.StartsWith("UnityFS", StringComparison.Ordinal) ||
                   header.StartsWith("UnityRaw", StringComparison.Ordinal) ||
                   header.StartsWith("UnityWeb", StringComparison.Ordinal) ||
                   header.StartsWith("UnityArchive", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsArchivePackage(ModItem mod) =>
        (string.Equals(mod.InstallMode, "GameRoot", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(mod.InstallMode, "ModsFolder", StringComparison.OrdinalIgnoreCase)) &&
        (mod.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
         mod.DownloadUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    private static string GetArchiveManifestDirectory(ModItem mod)
    {
        var key = string.IsNullOrWhiteSpace(mod.Id) ? mod.Name : mod.Id;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(AppConfig.AppDirectory, "InstallManifests", hash);
    }

    private static bool TryReadArchiveManifest(ModItem mod, out ArchiveInstallManifest? manifest)
    {
        manifest = null;
        var manifestPath = Path.Combine(GetArchiveManifestDirectory(mod), "manifest.json");
        if (!File.Exists(manifestPath))
            return false;

        try
        {
            var candidate = JsonSerializer.Deserialize<ArchiveInstallManifest>(
                File.ReadAllText(manifestPath), JsonOptions);
            if (candidate is null ||
                !string.Equals(candidate.ModId, mod.Id, StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(candidate.InstallRoot) ||
                candidate.Files.Count == 0)
            {
                return false;
            }

            manifest = candidate;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveArchiveFilePath(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            throw new InvalidDataException("Archive manifest contains an invalid relative path.");

        var fullRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var target = Path.GetFullPath(Path.Combine(
            fullRoot,
            relativePath.Replace('/', Path.DirectorySeparatorChar)));

        if (!target.StartsWith(
            fullRoot + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Archive manifest points outside the install directory.");
        }

        return target;
    }

    private static bool IsProtectedBepInExCoreArchiveFile(string installRoot, string relativePath)
    {
        try
        {
            var target = ResolveArchiveFilePath(installRoot, relativePath);
            var root = Path.GetFullPath(installRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var coreRoot = Path.Combine(root, "BepInEx", "core")
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            return target.StartsWith(coreRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsProtectedBepInExCoreFile(string gamePath, string filePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || string.IsNullOrWhiteSpace(filePath))
            return false;

        try
        {
            var coreRoot = Path.Combine(
                Path.GetFullPath(gamePath), "BepInEx", "core")
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var target = Path.GetFullPath(filePath);
            return target.StartsWith(coreRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsBuiltInCompanionFilePath(string gamePath, string? filePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || string.IsNullOrWhiteSpace(filePath))
            return false;

        try
        {
            var protectedPath = Path.GetFullPath(Path.Combine(
                gamePath, "BepInEx", "plugins", "HorizonLoader", "HorizonInGameMenu.dll"));
            return string.Equals(
                Path.GetFullPath(filePath),
                protectedPath,
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsProtectedBuiltInCompanionArchiveFile(string installRoot, string relativePath)
    {
        try
        {
            var target = ResolveArchiveFilePath(installRoot, relativePath);
            var protectedPath = Path.GetFullPath(Path.Combine(
                installRoot, "BepInEx", "plugins", "HorizonLoader", "HorizonInGameMenu.dll"));
            return string.Equals(target, protectedPath, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool RemoveArchiveInstall(ModItem mod)
    {
        if (!TryReadArchiveManifest(mod, out var manifest) || manifest is null)
            return false;

        var manifestDirectory = GetArchiveManifestDirectory(mod);
        var backupRoot = Path.GetFullPath(manifestDirectory)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var root = Path.GetFullPath(manifest.InstallRoot);
        var directoriesToClean = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in manifest.Files.AsEnumerable().Reverse())
        {
            if (IsProtectedBepInExCoreArchiveFile(root, item.RelativePath) ||
                IsProtectedBuiltInCompanionArchiveFile(root, item.RelativePath))
                continue;

            var target = ResolveArchiveFilePath(root, item.RelativePath);
            var disabledTarget = target + ".disabled";
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(parent))
                directoriesToClean.Add(parent);

            var hadActiveBackup = !string.IsNullOrWhiteSpace(item.BackupPath);
            var hadDisabledBackup = !string.IsNullOrWhiteSpace(item.BackupDisabledPath);
            var activeBackup = hadActiveBackup
                ? Path.GetFullPath(Path.Combine(manifestDirectory, item.BackupPath!))
                : null;
            var disabledBackup = hadDisabledBackup
                ? Path.GetFullPath(Path.Combine(manifestDirectory, item.BackupDisabledPath!))
                : null;

            if (hadActiveBackup)
            {
                if (activeBackup is not null &&
                    activeBackup.StartsWith(backupRoot, StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(activeBackup))
                {
                    if (File.Exists(disabledTarget))
                        File.Delete(disabledTarget);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(activeBackup, target, true);
                }
                // A missing backup is retained as-is to avoid destroying user data.
            }
            else if (File.Exists(target))
            {
                File.Delete(target);
            }

            if (hadDisabledBackup)
            {
                if (disabledBackup is not null &&
                    disabledBackup.StartsWith(backupRoot, StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(disabledBackup))
                {
                    if (!hadActiveBackup && File.Exists(target))
                        File.Delete(target);
                    Directory.CreateDirectory(Path.GetDirectoryName(disabledTarget)!);
                    File.Copy(disabledBackup, disabledTarget, true);
                }
                // A missing disabled backup is retained as-is to avoid destroying user data.
            }
            else if (File.Exists(disabledTarget))
            {
                File.Delete(disabledTarget);
            }
        }

        foreach (var directory in directoriesToClean.OrderByDescending(value => value.Length))
        {
            var current = directory;
            while (!string.Equals(current, root, StringComparison.OrdinalIgnoreCase) &&
                   current.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                   Directory.Exists(current) &&
                   !Directory.EnumerateFileSystemEntries(current).Any())
            {
                Directory.Delete(current);
                current = Path.GetDirectoryName(current) ?? root;
            }
        }

        if (Directory.Exists(manifestDirectory))
            Directory.Delete(manifestDirectory, true);

        return true;
    }

    private static (bool IsInstalled, bool IsEnabled) GetArchiveInstallState(ModItem mod)
    {
        if (!TryReadArchiveManifest(mod, out var manifest) || manifest is null)
            return (false, false);

        // The manifest records the exact installation root. Do not recompute
        // it from a stale catalog InstallMode or the user's newly selected mode.
        var installRoot = Path.GetFullPath(manifest.InstallRoot);
        var allFilesPresent = manifest.Files.All(file =>
        {
            var activePath = ResolveArchiveFilePath(installRoot, file.RelativePath);
            return File.Exists(activePath) || File.Exists(activePath + ".disabled");
        });

        // Assets/config/data remain at their original paths. The state of a
        // ZIP mod is determined by its primary and companion plugin DLLs.
        var pluginAssemblies = manifest.Files
            .Where(file => Path.GetExtension(file.RelativePath).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var enabled = pluginAssemblies.Count > 0 && pluginAssemblies.All(file =>
        {
            var activePath = ResolveArchiveFilePath(installRoot, file.RelativePath);
            return File.Exists(activePath) && !File.Exists(activePath + ".disabled");
        });

        return (manifest.Files.Count > 0 && allFilesPresent, enabled);
    }

    private static string GetArchivePackageFolderName(ModItem mod)
    {
        var archiveName = string.IsNullOrWhiteSpace(mod.FileName)
            ? mod.Name
            : mod.FileName;
        archiveName = (archiveName ?? string.Empty).Replace('\\', '/');
        var folderName = Path.GetFileNameWithoutExtension(archiveName);
        folderName = SanitizeFileName(folderName).Trim().TrimEnd('.', ' ');

        if (string.IsNullOrWhiteSpace(folderName) || folderName == "." || folderName == "..")
        {
            var identity = string.IsNullOrWhiteSpace(mod.Id) ? mod.Name : mod.Id;
            var hash = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(identity ?? "HorizonLoaderMod")));
            folderName = "HorizonMod-" + hash.Substring(0, 8);
        }

        return folderName.Length > 80 ? folderName.Substring(0, 80) : folderName;
    }

    private string GetArchiveRoot(
        ModItem mod,
        string gamePath,
        string modsPath,
        string? targetGameVersion,
        string archivePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            throw new InvalidOperationException("Set the The Long Drive game directory first.");

        var fullGamePath = Path.GetFullPath(gamePath);

        // Loader installers keep their own complete directory layout.
        if (mod.IsCoreLoader)
            return fullGamePath;

        var references = GetArchiveAssemblyReferences(archivePath);
        var packageFolder = GetArchivePackageFolderName(mod);

        // HARD RULE: legacy catalog metadata / ModsFolder or a TLDLoader reference
        // always installs into Documents\TheLongDrive\Mods, even when BepInEx
        // is installed or the selected target mode points at BepInEx.
        if (IsCatalogForcedLegacyMod(mod) ||
            references.TldLoader ||
            AppConfig.IsLegacyGameVersion(DetectInstalledGameBranch(fullGamePath)))
            return Path.Combine(AppConfig.DocumentsModsPath, packageFolder);

        if (IsBepInExInstallTarget(fullGamePath, modsPath, targetGameVersion) ||
            references.BepInEx)
        {
            return Path.Combine(fullGamePath, "BepInEx", "plugins", packageFolder);
        }

        // Preserve intentional game-root installers; other mod ZIPs get a
        // separate folder so their DLL dependencies and Assets stay together.
        if (string.Equals(mod.InstallMode, "GameRoot", StringComparison.OrdinalIgnoreCase))
            return fullGamePath;

        return Path.Combine(
            ResolveFallbackModRoot(fullGamePath, modsPath, targetGameVersion),
            packageFolder);
    }

    private async Task InstallArchiveAsync(
        string archivePath,
        string root,
        ModItem mod,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            var manifestDirectory = GetArchiveManifestDirectory(mod);
            var pendingDirectory = manifestDirectory + ".pending-" + Guid.NewGuid().ToString("N");
            var manifest = new ArchiveInstallManifest
            {
                ModId = mod.Id,
                InstallRoot = Path.GetFullPath(root)
            };

            // Remove only files previously installed by this same package, restoring
            // any files that the earlier archive version had replaced.
            RemoveArchiveInstall(mod);
            Directory.CreateDirectory(Path.Combine(pendingDirectory, "backups"));

            try
            {
                using (var signatureStream = File.OpenRead(archivePath))
                {
                    var firstByte = signatureStream.ReadByte();
                    var secondByte = signatureStream.ReadByte();
                    if (firstByte != 0x50 || secondByte != 0x4B)
                    {
                        throw new InvalidDataException(
                            "Помилка: завантажений файл пошкоджений або посилання застаріло (не ZIP-архів)");
                    }
                }

                using var archive = ZipFile.OpenRead(archivePath);
                // Extract every file entry, not only the primary plugin DLL:
                // companion libraries (UniverseLib/0Harmony), Assets, bundles,
                // configs and nested data are part of the mod package.
                var entries = archive.Entries
                    .Where(entry => !string.IsNullOrEmpty(entry.Name))
                    .ToList();

                var bepInExPrefixForNormalization =
                    "BepInEx" + Path.DirectorySeparatorChar + "plugins" + Path.DirectorySeparatorChar;
                var legacyPrefixForNormalization =
                    "Mods" + Path.DirectorySeparatorChar;

                var normalizedNames = entries
                    .Select(entry => entry.FullName.Replace('/', Path.DirectorySeparatorChar)
                        .TrimStart(Path.DirectorySeparatorChar))
                    .Select(path => path.StartsWith(bepInExPrefixForNormalization, StringComparison.OrdinalIgnoreCase)
                        ? path[bepInExPrefixForNormalization.Length..]
                        : path.StartsWith(legacyPrefixForNormalization, StringComparison.OrdinalIgnoreCase)
                            ? path[legacyPrefixForNormalization.Length..]
                            : path)
                    .ToList();

                string? wrapperRoot = null;
                if (normalizedNames.Count > 0)
                {
                    var firstComponents = normalizedNames
                        .Select(path => path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                        .Where(parts => parts.Length > 1)
                        .Select(parts => parts[0])
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    if (firstComponents.Count == 1 &&
                        !firstComponents[0].Equals("BepInEx", StringComparison.OrdinalIgnoreCase) &&
                        !firstComponents[0].Equals("Mods", StringComparison.OrdinalIgnoreCase))
                    {
                        var candidate = firstComponents[0] + Path.DirectorySeparatorChar;
                        if (normalizedNames.All(path => path.StartsWith(candidate, StringComparison.OrdinalIgnoreCase)))
                            wrapperRoot = candidate;
                    }
                }

                if (entries.Count > 20000)
                    throw new InvalidDataException("Archive contains too many files.");

                const long maxExpandedArchiveBytes = 1L * 1024L * 1024L * 1024L;
                const int maxArchiveFiles = 5000;
                long expandedArchiveBytes = 0;
                var extractedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var fileIndex = 0;
                foreach (var entry in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entries.Count > maxArchiveFiles)
                        throw new InvalidDataException("Archive contains too many files.");
                    expandedArchiveBytes += entry.Length;
                    if (expandedArchiveBytes > maxExpandedArchiveBytes)
                        throw new InvalidDataException("Archive expands beyond the 1 GB safety limit.");

                    var relative = entry.FullName
                        .Replace('/', Path.DirectorySeparatorChar)
                        .TrimStart(Path.DirectorySeparatorChar);

                    var bepInExPluginPrefix =
                        "BepInEx" + Path.DirectorySeparatorChar + "plugins" + Path.DirectorySeparatorChar;
                    if (relative.StartsWith(
                        bepInExPluginPrefix,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        // When the archive already contains a BepInEx/plugins
                        // prefix, strip it because the selected install root is
                        // already GamePath\\BepInEx\\plugins.
                        relative = relative[bepInExPluginPrefix.Length..];
                    }
                    else if (relative.StartsWith(
                        "Mods" + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        // Likewise, strip an explicit Mods/ prefix when the
                        // selected install root is Documents\\TheLongDrive\\Mods.
                        relative = relative[5..];
                    }

                    if (!string.IsNullOrWhiteSpace(wrapperRoot) &&
                        relative.StartsWith(wrapperRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        relative = relative[wrapperRoot.Length..];
                    }

                    if (string.IsNullOrWhiteSpace(relative))
                        throw new InvalidDataException("Archive contains an invalid empty relative file path.");

                    if (!extractedPaths.Add(relative))
                        throw new InvalidDataException("Archive contains duplicate file paths.");

                    var target = SafeCombineArchiveEntry(root, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                    string? backupRelativePath = null;
                    string? backupDisabledRelativePath = null;
                    var disabledTarget = target + ".disabled";

                    if (File.Exists(target))
                    {
                        backupRelativePath = Path.Combine("backups", fileIndex.ToString("D6", CultureInfo.InvariantCulture) + ".active.bak");
                        var backup = Path.Combine(pendingDirectory, backupRelativePath);
                        File.Copy(target, backup, true);
                    }

                    if (File.Exists(disabledTarget))
                    {
                        backupDisabledRelativePath = Path.Combine("backups", fileIndex.ToString("D6", CultureInfo.InvariantCulture) + ".disabled.bak");
                        var disabledBackup = Path.Combine(pendingDirectory, backupDisabledRelativePath);
                        File.Copy(disabledTarget, disabledBackup, true);
                    }

                    manifest.Files.Add(new ArchiveInstallFile
                    {
                        RelativePath = relative,
                        BackupPath = backupRelativePath,
                        BackupDisabledPath = backupDisabledRelativePath
                    });

                    entry.ExtractToFile(target, true);
                    fileIndex++;
                }

                if (manifest.Files.Count == 0)
                    throw new InvalidDataException("Archive contains no files.");

                File.WriteAllText(
                    Path.Combine(pendingDirectory, "manifest.json"),
                    JsonSerializer.Serialize(manifest, JsonOptions),
                    Encoding.UTF8);

                if (Directory.Exists(manifestDirectory))
                    Directory.Delete(manifestDirectory, true);

                Directory.CreateDirectory(Path.GetDirectoryName(manifestDirectory)!);
                Directory.Move(pendingDirectory, manifestDirectory);
            }
            catch
            {
                foreach (var item in manifest.Files.AsEnumerable().Reverse())
                {
                    try
                    {
                        if (IsProtectedBepInExCoreArchiveFile(root, item.RelativePath))
                            continue;

                        var target = ResolveArchiveFilePath(root, item.RelativePath);
                        if (!string.IsNullOrWhiteSpace(item.BackupPath))
                        {
                            var backup = Path.Combine(pendingDirectory, item.BackupPath);
                            if (File.Exists(backup))
                            {
                                if (File.Exists(target + ".disabled"))
                                    File.Delete(target + ".disabled");
                                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                                File.Copy(backup, target, true);
                            }
                        }
                        else if (File.Exists(target))
                        {
                            File.Delete(target);
                        }

                        if (!string.IsNullOrWhiteSpace(item.BackupDisabledPath))
                        {
                            var disabledBackup = Path.Combine(pendingDirectory, item.BackupDisabledPath);
                            if (File.Exists(disabledBackup))
                            {
                                if (string.IsNullOrWhiteSpace(item.BackupPath) && File.Exists(target))
                                    File.Delete(target);
                                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                                File.Copy(disabledBackup, target + ".disabled", true);
                            }
                        }
                        else if (File.Exists(target + ".disabled"))
                        {
                            File.Delete(target + ".disabled");
                        }
                    }
                    catch { }
                }

                try
                {
                    if (Directory.Exists(pendingDirectory))
                        Directory.Delete(pendingDirectory, true);
                }
                catch { }

                throw;
            }
        }, ct).ConfigureAwait(false);
    }

    public async Task RemoveModAsync(
        ModItem mod,
        string modsPath,
        string gamePath,
        CancellationToken ct = default,
        string? targetGameVersion = null)
    {
        await Task.Run(() =>
        {
            if (IsBuiltInCompanionFilePath(gamePath, mod.InstallPath))
                throw new InvalidOperationException(
                    "The built-in HorizonInGameMenu overlay is protected from mod removal. Manage it from Settings instead.");

            if (IsArchivePackage(mod))
            {
                if (!RemoveArchiveInstall(mod))
                    throw new InvalidOperationException(
                        "Archive installation tracking is missing. Reinstall this ZIP package once before removing it safely.");

                return;
            }

            var active = ResolveInstallFilePath(mod, modsPath, gamePath, targetGameVersion);
            if (IsBuiltInCompanionFilePath(gamePath, active))
                throw new InvalidOperationException(
                    "The built-in HorizonInGameMenu overlay is protected from mod removal. Manage it from Settings instead.");
            if (IsProtectedBepInExCoreFile(gamePath, active))
                throw new InvalidOperationException("BepInEx core files are protected and cannot be removed as ordinary mods.");

            foreach (var path in new[] { active, active + ".disabled" })
                if (File.Exists(path))
                    File.Delete(path);

        }, ct);

        mod.IsInstalled = false;
        mod.IsEnabled = false;
    }

    public async Task SetModEnabledAsync(
        ModItem mod,
        string modsPath,
        string gamePath,
        bool enabled,
        CancellationToken ct = default,
        string? targetGameVersion = null)
    {
        string? updatedInstallPath = null;

        await Task.Run(() =>
        {
            if (IsArchivePackage(mod))
            {
                if (!TryReadArchiveManifest(mod, out var manifest) || manifest is null)
                    throw new InvalidOperationException(
                        "Archive installation tracking is missing. Reinstall this ZIP package once before toggling it.");

                // Repair packages affected by older builds that appended
                // ".disabled" to Assets and config files alongside plugin DLLs.
                foreach (var item in manifest.Files.Where(file =>
                    !IsProtectedBepInExCoreArchiveFile(manifest.InstallRoot, file.RelativePath) &&
                    !Path.GetExtension(file.RelativePath).Equals(".dll", StringComparison.OrdinalIgnoreCase)))
                {
                    ct.ThrowIfCancellationRequested();
                    var dataPath = ResolveArchiveFilePath(manifest.InstallRoot, item.RelativePath);
                    var disabledDataPath = dataPath + ".disabled";
                    var hasData = File.Exists(dataPath);
                    var hasDisabledData = File.Exists(disabledDataPath);

                    if (hasData && hasDisabledData)
                        throw new IOException("Both active and disabled copies of archive data file exist: " + item.RelativePath);

                    if (!hasData && hasDisabledData)
                        File.Move(disabledDataPath, dataPath);
                }

                var paths = manifest.Files
                    .Where(file => !IsProtectedBepInExCoreArchiveFile(manifest.InstallRoot, file.RelativePath) &&
                        Path.GetExtension(file.RelativePath)
                            .Equals(".dll", StringComparison.OrdinalIgnoreCase))
                    .Select(file =>
                    {
                        var activePath = ResolveArchiveFilePath(manifest.InstallRoot, file.RelativePath);
                        return (Active: activePath, Disabled: activePath + ".disabled");
                    })
                    .ToList();

                if (paths.Count == 0 || paths.Any(path =>
                    File.Exists(path.Active) == File.Exists(path.Disabled)))
                {
                    throw new IOException(
                        "One or more archive DLLs are missing or exist in both enabled and disabled states. Reinstall this mod package to repair it.");
                }

                var changed = new List<(string Active, string Disabled)>();
                try
                {
                    foreach (var path in paths)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (enabled && File.Exists(path.Disabled))
                        {
                            File.Move(path.Disabled, path.Active);
                            changed.Add(path);
                        }
                        else if (!enabled && File.Exists(path.Active))
                        {
                            File.Move(path.Active, path.Disabled);
                            changed.Add(path);
                        }
                    }
                }
                catch
                {
                    foreach (var path in changed.AsEnumerable().Reverse())
                    {
                        try
                        {
                            if (enabled && File.Exists(path.Active) && !File.Exists(path.Disabled))
                                File.Move(path.Active, path.Disabled);
                            else if (!enabled && File.Exists(path.Disabled) && !File.Exists(path.Active))
                                File.Move(path.Disabled, path.Active);
                        }
                        catch { }
                    }
                    throw;
                }

                updatedInstallPath = Path.GetFullPath(manifest.InstallRoot);
                return;
            }

            var active = RemoveTrailingDisabledSuffixes(
                ResolveInstallFilePath(mod, modsPath, gamePath, targetGameVersion));
            if (IsProtectedBepInExCoreFile(gamePath, active))
                throw new InvalidOperationException("BepInEx core files are protected and cannot be toggled as ordinary mods.");

            var disabled = active + ".disabled";
            var existingDisabled = FindDisabledVariant(active);
            if (existingDisabled is not null &&
                !string.Equals(existingDisabled, disabled, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(disabled))
                    throw new IOException("Multiple disabled copies exist for this mod. Remove the duplicate .disabled files before toggling it.");

                File.Move(existingDisabled, disabled);
            }

            var hasActive = File.Exists(active);
            var hasDisabled = File.Exists(disabled);

            if (hasActive == hasDisabled)
                throw new IOException(hasActive
                    ? "Both enabled and disabled copies exist. Resolve the duplicate file before toggling this mod."
                    : "The installed mod file is missing. Refresh the library and reinstall the mod.");

            if (enabled && hasDisabled)
                File.Move(disabled, active);
            else if (!enabled && hasActive)
                File.Move(active, disabled);

            var expectedPath = enabled ? active : disabled;
            if (!File.Exists(expectedPath) || File.Exists(enabled ? disabled : active))
                throw new IOException("The mod file could not be switched to the requested state.");

            updatedInstallPath = mod.IsLocalOnly
                ? active
                : IsDllMod(mod)
                    ? GetInstalledPathForDisplay(gamePath, expectedPath)
                    : mod.InstallPath;
        }, ct);

        if (!string.IsNullOrWhiteSpace(updatedInstallPath))
            mod.InstallPath = updatedInstallPath;

        mod.IsEnabled = enabled;
    }

    public async Task<int> GetCurrentSteamPlayersAsync(CancellationToken ct = default)
    {
        const string endpoint = "https://api.steampowered.com/ISteamUserStats/GetNumberOfCurrentPlayers/v1/?appid=1017180";
        using var response = await Http.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return document.RootElement.TryGetProperty("response", out var payload) &&
               payload.TryGetProperty("player_count", out var count) &&
               count.TryGetInt32(out var players) ? Math.Max(0, players) : 0;
    }

    private async Task EnsureBepInExInstallationAsync(
        string gamePath,
        IEnumerable<ModItem>? availableMods,
        string? targetGameVersion,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            throw new DirectoryNotFoundException("The The Long Drive game directory is not available.");

        var fullGamePath = Path.GetFullPath(gamePath);
        if (HasBepInExInstallation(fullGamePath))
        {
            Directory.CreateDirectory(Path.Combine(fullGamePath, "BepInEx", "plugins"));
            EnsureBepInExConfiguration(fullGamePath);
            return;
        }

        await _bepInExInstallGate.WaitAsync(ct);
        try
        {
            // Another launch/install action may have repaired the package while
            // this request waited on the shared gate.
            if (HasBepInExInstallation(fullGamePath))
            {
                Directory.CreateDirectory(Path.Combine(fullGamePath, "BepInEx", "plugins"));
                EnsureBepInExConfiguration(fullGamePath);
                return;
            }

            var backendArchive = Path.Combine(
                AppContext.BaseDirectory,
                "HorizonCore",
                HorizonCoreBackendArchiveName);

            var backend = CreateHorizonCoreBackendPackage();
            if (File.Exists(backendArchive))
            {
                await InstallArchiveAsync(
                    backendArchive,
                    fullGamePath,
                    backend,
                    ct);
            }
            else
            {
                // Development/source builds may not contain the bundled backend yet.
                // Fall back to the verified first-party archive without exposing it
                // as a separate catalog/library item.
                await DownloadModAsync(
                    backend,
                    AppConfig.DocumentsModsPath,
                    fullGamePath,
                    ct,
                    allowLegacy: true,
                    ensureLegacyLoaders: false,
                    targetGameVersion: targetGameVersion);
            }

            if (!HasBepInExInstallation(fullGamePath))
            {
                throw new InvalidDataException(
                    "HorizonCore Engine backend installation did not produce the required runtime files.");
            }

            Directory.CreateDirectory(Path.Combine(fullGamePath, "BepInEx", "plugins"));
            EnsureBepInExConfiguration(fullGamePath);
            Trace.TraceInformation("HorizonLoader: repaired the HorizonCore Engine backend runtime.");
        }
        finally
        {
            _bepInExInstallGate.Release();
        }
    }

    public async Task EnsureLegacySupportAsync(
        IEnumerable<ModItem> catalog,
        string gamePath,
        string modsPath,
        CancellationToken ct = default)
    {
        LastLoaderPreparationWarning = string.Empty;
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            LastLoaderPreparationWarning = "Шлях до гри не налаштований; пропускаю підготовку завантажувачів.";
            return;
        }

        if (!AppConfig.IsLegacyGameVersion(DetectInstalledGameBranch(gamePath)))
            return;

        var fullGamePath = Path.GetFullPath(gamePath);
        var managedRoot = Path.Combine(fullGamePath, "TheLongDrive_Data", "Managed");
        var managedLoader = Path.Combine(managedRoot, "TLDLoader.dll");
        var coreBundle = Path.Combine(managedRoot, "TLDLoader_Core", "core.unity3d");

        var needsBepInEx = !HasBepInExInstallation(fullGamePath);
        var needsTldLoader = !File.Exists(managedLoader) || !File.Exists(coreBundle);

        // A complete TLDLoader install is detected entirely from Managed.
        // The official upstream release does not require a root version.dll.
        if (!needsBepInEx && !needsTldLoader)
        {
            Directory.CreateDirectory(Path.Combine(fullGamePath, "BepInEx", "plugins"));
            Directory.CreateDirectory(AppConfig.DocumentsModsPath);
            return;
        }

        var retryKey = fullGamePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        lock (_legacyLoaderRetrySync)
        {
            if (_legacyLoaderRetryAfter.TryGetValue(retryKey, out var retryAt))
            {
                if (retryAt > DateTimeOffset.UtcNow)
                {
                    LastLoaderPreparationWarning =
                        "Підготовку системного рушія тимчасово відкладено після попередньої помилки. " +
                        "Гру буде запущено без повторної спроби протягом 10 хвилин.";
                    return;
                }

                _legacyLoaderRetryAfter.Remove(retryKey);
            }
        }

        try
        {
            if (needsBepInEx)
                await EnsureBepInExInstallationAsync(
                    fullGamePath,
                    catalog,
                    AppConfig.LegacyBuild,
                    ct);

            needsTldLoader = !File.Exists(managedLoader) || !File.Exists(coreBundle);
            if (needsTldLoader)
                await InstallLegacyTldModLoaderAsync(fullGamePath, ct);

            if (!HasBepInExInstallation(fullGamePath) ||
                !HasLegacyTldModLoader(fullGamePath) ||
                !File.Exists(coreBundle))
            {
                throw new InvalidDataException(
                    "Не вдалося встановити HorizonCore Engine та необхідні сумісні runtime-компоненти.");
            }

            Directory.CreateDirectory(Path.Combine(fullGamePath, "BepInEx", "plugins"));
            Directory.CreateDirectory(AppConfig.DocumentsModsPath);
            await UnblockLegacyModsAsync(fullGamePath, ct);

            lock (_legacyLoaderRetrySync)
                _legacyLoaderRetryAfter.Remove(retryKey);
        }
        catch (Exception ex)
        {
            lock (_legacyLoaderRetrySync)
                _legacyLoaderRetryAfter[retryKey] = DateTimeOffset.UtcNow.Add(LegacyLoaderFailureCooldown);

            LastLoaderPreparationWarning =
                "Не вдалося підготувати Legacy-завантажувачі (" + ex.Message +
                "). Гру буде запущено без цієї підготовки; повторна спроба — не раніше ніж через 10 хвилин.";
            Trace.TraceWarning("HorizonLoader: Legacy loader preparation failed; continuing game launch. " + ex);
        }
    }

    private async Task InstallLegacyTldModLoaderAsync(string gamePath, CancellationToken ct)
    {
        var managedRoot = Path.Combine(gamePath, "TheLongDrive_Data", "Managed");
        var bundleRoot = Path.Combine(AppContext.BaseDirectory, "tools", "tldmodloader");
        Directory.CreateDirectory(managedRoot);

        await DeployLegacyTldLoaderPayloadAsync(gamePath, ct);

        // Copy the official managed assembly into Unity's Managed directory.
        await InstallOfficialLegacyLoaderAssetAsync(
            "TLDLoader.dll",
            Path.Combine(managedRoot, "TLDLoader.dll"),
            validatePeDll: true,
            ct);

        // Keep the upstream Unity resource directory layout intact under Managed.
        foreach (var directoryName in new[] { "TLDLoader_Core", "TLDLoader_Settings" })
        {
            ct.ThrowIfCancellationRequested();
            var sourceDirectory = Path.Combine(bundleRoot, directoryName);
            var destinationDirectory = Path.Combine(managedRoot, directoryName);
            if (Directory.Exists(sourceDirectory))
                CopyDirectoryRecursive(sourceDirectory, destinationDirectory, ct);
        }

        // Backward-compatible direct raw URLs for launcher builds published
        // before the vendored asset package was bundled with the executable.
        foreach (var relativePath in new[]
        {
            "TLDLoader_Core/core.unity3d",
            "TLDLoader_Settings/settingsui.unity3d"
        })
        {
            var destination = Path.Combine(
                managedRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(destination))
            {
                await InstallOfficialLegacyLoaderAssetAsync(
                    relativePath,
                    destination,
                    validatePeDll: false,
                    ct);
            }
        }
    }

    private static async Task DeployLegacyTldLoaderPayloadAsync(
        string gamePath,
        CancellationToken ct)
    {
        var sourceRoot = Path.Combine(AppContext.BaseDirectory, "tools", "tldmodloader");
        var destinationRoot = Path.Combine(gamePath, "HorizonCore", "TLDLoader");
        Directory.CreateDirectory(destinationRoot);

        foreach (var relativePath in new[]
        {
            "TLDLoader.dll",
            Path.Combine("TLDLoader_Core", "core.unity3d"),
            Path.Combine("TLDLoader_Settings", "settingsui.unity3d")
        })
        {
            ct.ThrowIfCancellationRequested();

            var source = Path.Combine(sourceRoot, relativePath);
            var destination = Path.Combine(destinationRoot, relativePath);
            if (!File.Exists(source))
                continue;

            var destinationDirectory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(destinationDirectory))
                Directory.CreateDirectory(destinationDirectory);

            await CopyFileAtomicallyAsync(source, destination, ct);
        }
    }

    /// <summary>
    /// Uses repo-vendored upstream assets first; older deployments can fetch
    /// the same raw.githubusercontent.com path as a direct fallback.
    /// </summary>
    private static async Task InstallOfficialLegacyLoaderAssetAsync(
        string relativePath,
        string destination,
        bool validatePeDll,
        CancellationToken ct)
    {
        var safeRelativePath = relativePath.Replace('\\', '/').TrimStart('/');
        if (safeRelativePath.Split('/').Any(part => part == ".."))
            throw new InvalidDataException("Invalid official TLDModLoader asset path.");

        var bundledPath = Path.Combine(
            AppContext.BaseDirectory,
            "tools",
            "tldmodloader",
            safeRelativePath.Replace('/', Path.DirectorySeparatorChar));

        var destinationDirectory = Path.GetDirectoryName(destination);
        if (string.IsNullOrWhiteSpace(destinationDirectory))
            throw new InvalidOperationException("Invalid legacy loader destination.");
        Directory.CreateDirectory(destinationDirectory);

        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (File.Exists(bundledPath))
            {
                File.Copy(bundledPath, temporary, true);
            }
            else
            {
                var encodedPath = string.Join(
                    "/",
                    safeRelativePath.Split('/').Select(Uri.EscapeDataString));
                var assetUrl = LegacyTldLoaderRawBaseUrl + encodedPath;
                using var response = await Http.GetAsync(
                    assetUrl,
                    HttpCompletionOption.ResponseHeadersRead,
                    ct);
                response.EnsureSuccessStatusCode();

                if (response.Content.Headers.ContentLength is > 100 * 1024 * 1024)
                    throw new InvalidDataException("The official TLDModLoader asset exceeds 100 MiB.");

                await using var input = await response.Content.ReadAsStreamAsync(ct);
                await using var output = new FileStream(
                    temporary,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    65536,
                    true);
                await input.CopyToAsync(output, ct);
                await output.FlushAsync(ct);
            }

            var length = new FileInfo(temporary).Length;
            if (length <= 0 || length > 100L * 1024 * 1024)
                throw new InvalidDataException("The official TLDModLoader asset has an invalid size: " + relativePath);

            if (validatePeDll && !IsValidPortableExecutableDll(await File.ReadAllBytesAsync(temporary, ct)))
                throw new InvalidDataException("The official loader file is not a valid PE DLL: " + relativePath);

            File.Move(temporary, destination, true);
            Trace.TraceInformation(
                "HorizonLoader: installed official KolbenLP asset " +
                relativePath + " -> " + destination);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
        }
    }

    private static bool IsValidPortableExecutableDll(byte[] bytes)
    {
        if (bytes is null || bytes.Length < 64 ||
            bytes[0] != (byte)'M' || bytes[1] != (byte)'Z')
        {
            return false;
        }

        var peOffset = BitConverter.ToInt32(bytes, 0x3C);
        return peOffset >= 0x40 &&
               peOffset <= bytes.Length - 24 &&
               bytes[peOffset] == (byte)'P' &&
               bytes[peOffset + 1] == (byte)'E' &&
               bytes[peOffset + 2] == 0 &&
               bytes[peOffset + 3] == 0;
    }

    private static bool ReferencesAssembly(
        Stream assemblyStream,
        string assemblyNamePrefix,
        bool exactName = false)
    {
        if (assemblyStream is null || !assemblyStream.CanRead || string.IsNullOrWhiteSpace(assemblyNamePrefix))
            return false;

        try
        {
            using var peReader = new PEReader(assemblyStream, PEStreamOptions.LeaveOpen);
            if (!peReader.HasMetadata)
                return false;

            var metadata = peReader.GetMetadataReader();
            foreach (var handle in metadata.AssemblyReferences)
            {
                var reference = metadata.GetAssemblyReference(handle);
                var name = metadata.GetString(reference.Name);
                if (exactName
                    ? string.Equals(name, assemblyNamePrefix, StringComparison.OrdinalIgnoreCase)
                    : name.StartsWith(assemblyNamePrefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (BadImageFormatException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (ArgumentException) { return false; }

        return false;
    }

    private static bool ReferencesAssembly(
        string assemblyPath,
        string assemblyNamePrefix,
        bool exactName = false)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath) || !File.Exists(assemblyPath))
            return false;

        try
        {
            using var stream = File.OpenRead(assemblyPath);
            return ReferencesAssembly(stream, assemblyNamePrefix, exactName);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool ReferencesBepInExAssembly(string assemblyPath) =>
        ReferencesAssembly(assemblyPath, "BepInEx");

    private static bool ReferencesTldLoaderAssembly(string assemblyPath) =>
        ReferencesAssembly(assemblyPath, "TLDLoader", exactName: true);

    private static (bool BepInEx, bool TldLoader) GetArchiveAssemblyReferences(string archivePath)
    {
        var result = (BepInEx: false, TldLoader: false);
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            foreach (var entry in archive.Entries)
            {
                if (!entry.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                    entry.Length <= 0 ||
                    entry.Length > 128L * 1024L * 1024L)
                    continue;

                using var entryStream = entry.Open();
                using var image = new MemoryStream((int)Math.Min(entry.Length, int.MaxValue));
                var buffer = new byte[81920];
                long copied = 0;
                int read;
                while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    copied += read;
                    if (copied > 128L * 1024L * 1024L)
                        break;
                    image.Write(buffer, 0, read);
                }

                if (copied > 128L * 1024L * 1024L)
                    continue;

                image.Position = 0;
                result.BepInEx |= ReferencesAssembly(image, "BepInEx");
                image.Position = 0;
                result.TldLoader |= ReferencesAssembly(image, "TLDLoader", exactName: true);
                if (result.BepInEx && result.TldLoader)
                    break;
            }
        }
        catch (InvalidDataException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return result;
    }

    private static string SafeCombineArchiveEntry(string root, string relative)
    {
        var rootFull = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var normalized = relative
            .Replace('/', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (normalized.Contains(':'))
            throw new InvalidDataException($"Недопустимий шлях в архіві: {relative}");

        var candidate = Path.GetFullPath(Path.Combine(rootFull, normalized));
        if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Небезпечний шлях в архіві: {relative}");

        return candidate;
    }

    private static bool IsDocumentsModsPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            return string.Equals(
                Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(AppConfig.DocumentsModsPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static bool IsBepInExPluginsPath(string? path, string gamePath)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            var fullPath = Path.GetFullPath(path)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.IsNullOrWhiteSpace(gamePath))
            {
                var expected = Path.GetFullPath(Path.Combine(gamePath, "BepInEx", "plugins"))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(fullPath, expected, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            var suffix = Path.DirectorySeparatorChar + "BepInEx" +
                Path.DirectorySeparatorChar + "plugins";
            return fullPath.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
                .EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static bool IsBepInExInstallTarget(
        string gamePath,
        string modsPath,
        string? targetGameVersion) =>
        AppConfig.IsCurrentTestGameVersion(targetGameVersion) ||
        IsBepInExPluginsPath(modsPath, gamePath);

    private static string ResolveFallbackModRoot(
        string gamePath,
        string modsPath,
        string? targetGameVersion)
    {
        if (!string.IsNullOrWhiteSpace(modsPath) && !IsDocumentsModsPath(modsPath))
            return Path.GetFullPath(modsPath);

        if (!AppConfig.IsLegacyGameVersion(targetGameVersion) &&
            HasBepInExInstallation(gamePath))
        {
            return Path.Combine(Path.GetFullPath(gamePath), "BepInEx", "plugins");
        }

        // A catalog InstallMode flag alone must never select the Documents path.
        return Path.Combine(Path.GetFullPath(gamePath), "Mods");
    }

    private async Task InstallDllForDetectedLoaderAsync(
        string source,
        ModItem mod,
        string gamePath,
        string modsPath,
        string? targetGameVersion,
        CancellationToken ct)
    {
        var fileName = !string.IsNullOrWhiteSpace(mod.FileName)
            ? SanitizeFileName(mod.FileName!)
            : SanitizeFileName(Path.GetFileName(new Uri(mod.DownloadUrl!).AbsolutePath));
        if (!fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            fileName += ".dll";

        var referencesBepInEx = ReferencesBepInExAssembly(source);
        var referencesTldLoader = ReferencesTldLoaderAssembly(source);

        string targetRoot;
        // HARD RULE: TLDLoader bytes or legacy catalog metadata always win.
        if (IsCatalogForcedLegacyMod(mod) || referencesTldLoader)
        {
            targetRoot = Path.GetFullPath(AppConfig.DocumentsModsPath);
        }
        else if (IsBepInExInstallTarget(gamePath, modsPath, targetGameVersion) ||
                 referencesBepInEx)
        {
            targetRoot = Path.Combine(
                Path.GetFullPath(gamePath),
                "BepInEx",
                "plugins",
                GetArchivePackageFolderName(mod));
        }
        else
        {
            targetRoot = ResolveFallbackModRoot(gamePath, modsPath, targetGameVersion);
        }

        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(targetRoot);
        var installedPath = Path.Combine(targetRoot, fileName);
        File.Copy(source, installedPath, true);
        mod.InstallPath = GetInstalledPathForDisplay(gamePath, installedPath);
    }

    public Task<int> UnblockLegacyModsAsync(string gamePath, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { AppConfig.DocumentsModsPath };
            if (!string.IsNullOrWhiteSpace(gamePath))
                roots.Add(Path.Combine(gamePath, "Mods"));

            var changed = 0;
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    var ext = Path.GetExtension(file);
                    if (!ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
                        !ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) &&
                        !ext.Equals(".disabled", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                        try { File.Delete(file + ":Zone.Identifier"); } catch { }
                        changed++;
                    }
                    catch { }
                }
            }
            return changed;
        }, ct);

    public sealed record ModPackItem(string Id, string Name, string Version, string SourceUrl, string DownloadUrl);
    public sealed record ModPackInfo(string GameVersion, IReadOnlyList<ModPackItem> Mods);

    public static string CreateModPackCode(IEnumerable<ModItem> installedMods, string gameVersion)
    {
        var payload = new ModPackInfo(gameVersion,
            installedMods.Where(mod => mod.IsInstalled && mod.IsEnabled)
                .Select(mod => new ModPackItem(mod.Id, mod.Name, mod.Version, mod.SourceUrl, mod.DownloadUrl)).ToList());
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, true))
        using (var writer = new StreamWriter(gzip, Encoding.UTF8, leaveOpen: true))
            writer.Write(json);
        return "HLD-PACK-" + Convert.ToBase64String(output.ToArray()).Replace("+", "-").Replace("/", "_").TrimEnd('=');
    }

    public static ModPackInfo ParseModPackCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || !code.StartsWith("HLD-PACK-", StringComparison.Ordinal))
            throw new InvalidDataException("Невірний код збірки HLD-PACK.");
        var encoded = code[9..].Replace("-", "+").Replace("_", "/");
        encoded = encoded.PadRight(encoded.Length + ((4 - encoded.Length % 4) % 4), '=');
        var bytes = Convert.FromBase64String(encoded);
        using var input = new MemoryStream(bytes);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        var payload = JsonSerializer.Deserialize<ModPackInfo>(reader.ReadToEnd(), JsonOptions);
        if (payload is null || payload.Mods.Count == 0)
            throw new InvalidDataException("Збірка не містить увімкнених модів.");
        return payload;
    }

    public async Task<bool> BackupSavesAsync(CancellationToken ct = default)
    {
        var result = await new SaveBackupService()
            .BackupBeforeLaunchAsync(null, "Shared", ct)
            .ConfigureAwait(false);
        return result.Succeeded;
    }

    public async Task<bool> BackupSavesAsync(
        string gamePath,
        string branch,
        CancellationToken ct = default)
    {
        var result = await new SaveBackupService()
            .BackupBeforeLaunchAsync(gamePath, branch, ct)
            .ConfigureAwait(false);
        return result.Succeeded;
    }

    public Task OpenBackupFolderAsync()
    {
        var backupRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader",
            "SaveBackups");

        Directory.CreateDirectory(backupRoot);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{backupRoot}\"")
        {
            UseShellExecute = true
        });
        return Task.CompletedTask;
    }

    private static void CopyDirectoryRecursive(string sourceDir, string targetDir, CancellationToken ct)
    {
        Directory.CreateDirectory(targetDir);

        foreach (var directory in Directory.EnumerateDirectories(sourceDir))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(directory);
            CopyDirectoryRecursive(directory, Path.Combine(targetDir, name), ct);
        }

        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.Combine(targetDir, Path.GetFileName(file));
            File.Copy(file, target, true);
        }
    }

    public Task OpenModsFolderAsync(string modsPath)
    {
        Directory.CreateDirectory(modsPath);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{modsPath}\"")
        {
            UseShellExecute = true
        });
        return Task.CompletedTask;
    }

    public Task OpenGameFolderAsync(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            throw new InvalidOperationException("The game folder is not configured.");

        Directory.CreateDirectory(gamePath);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{gamePath}\"")
        {
            UseShellExecute = true
        });
        return Task.CompletedTask;
    }

    public Task OpenExternalUrlAsync(string url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("The tile URL must be a valid HTTP or HTTPS address.");
        }

        Process.Start(new ProcessStartInfo(uri.ToString())
        {
            UseShellExecute = true
        });
        return Task.CompletedTask;
    }

    private const string LauncherReleasesApiUrl =
        "https://api.github.com/repos/m11735394-beep/HorizonLoader/releases?per_page=100";

    public async Task<LauncherUpdateInfo> CheckForLauncherUpdateAsync(CancellationToken ct = default)
    {
        // User-triggered and background checks are asynchronous; allow normal
        // GitHub latency rather than treating a two-second response as "latest".
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        var executablePath = AppConfig.LauncherExecutablePath;
        var currentVersion = ParseLauncherReleaseVersion(AppConfig.LauncherVersion);
        LauncherLogger.Info(
            $"Launcher update check started. Executable='{executablePath}', current={FormatLauncherVersion(currentVersion)}, endpoint='{LauncherReleasesApiUrl}'.");

        try
        {
            var releases = await GetGitHubJsonAsync<List<GitHubRelease>>(
                LauncherReleasesApiUrl,
                timeout.Token);
            if (releases is null || releases.Count == 0)
                throw new InvalidOperationException("GitHub returned an empty release list for HorizonLoader.");

            var latestCandidate = releases
                .Where(release => !release.Draft && !release.Prerelease)
                .Select(release =>
                {
                    var isValid = TryParseLauncherReleaseVersion(release.TagName, out var parsedVersion);
                    return new { Release = release, Version = isValid ? parsedVersion : null };
                })
                .Where(candidate => candidate.Version is not null)
                .OrderByDescending(candidate => candidate.Version)
                .ThenByDescending(candidate =>
                    candidate.Release.PublishedAt ?? candidate.Release.CreatedAt ?? DateTimeOffset.MinValue)
                .FirstOrDefault();

            if (latestCandidate is null || latestCandidate.Version is null)
                throw new InvalidOperationException("GitHub did not publish a stable HorizonLoader release with a valid semantic version.");

            var release = latestCandidate.Release;
            var latestVersion = latestCandidate.Version;
            var latestVersionText = FormatLauncherVersion(latestVersion);
            var isUpdateAvailable = latestVersion.CompareTo(currentVersion) > 0;

            var asset = release.Assets?.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, "HorizonLoader-win-x64.zip", StringComparison.OrdinalIgnoreCase));

            if (isUpdateAvailable && (asset is null || !IsOfficialLauncherAssetUrl(asset.BrowserDownloadUrl)))
                throw new InvalidOperationException("A newer release exists, but its official HorizonLoader-win-x64.zip asset is missing or invalid.");

            LauncherLogger.Info(
                $"GitHub update check result. Stable releases received={releases.Count(releaseItem => !releaseItem.Draft && !releaseItem.Prerelease)}; " +
                $"selected tag='{release.TagName}', parsed={latestVersionText}, published='{release.PublishedAt:O}', " +
                $"draft={release.Draft}, prerelease={release.Prerelease}, asset='{asset?.Name ?? "missing"}'; " +
                $"current={FormatLauncherVersion(currentVersion)}, updateAvailable={isUpdateAvailable}.");

            return new LauncherUpdateInfo(
                FormatLauncherVersion(currentVersion),
                latestVersionText,
                asset?.BrowserDownloadUrl ?? string.Empty,
                UpdateService.NormalizeSha256Digest(asset?.Digest) ?? string.Empty,
                isUpdateAvailable);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            var timeoutException = new TimeoutException("GitHub launcher update check exceeded 15 seconds.", ex);
            LauncherLogger.Error("Launcher update check timed out.", timeoutException);
            throw timeoutException;
        }
        catch (Exception ex)
        {
            LauncherLogger.Error(
                $"Launcher update check failed. Executable='{executablePath}', current={FormatLauncherVersion(currentVersion)}.",
                ex);
            throw;
        }
    }

    private static Version ParseLauncherReleaseVersion(string? tagName)
    {
        if (!TryParseLauncherReleaseVersion(tagName, out var parsed))
            throw new InvalidOperationException($"GitHub release tag '{tagName}' is not a valid three- or four-part numeric version.");

        return parsed;
    }

    private static bool TryParseLauncherReleaseVersion(string? tagName, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(tagName))
            return false;

        var match = Regex.Match(
            tagName.Trim(),
            @"^[vV]?(?<version>\d+\.\d+\.\d+(?:\.\d+)?)$");
        if (!match.Success || !Version.TryParse(match.Groups["version"].Value, out var parsed))
            return false;

        version = NormalizeLauncherVersion(parsed);
        return true;
    }

    private static Version NormalizeLauncherVersion(Version version) =>
        new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));

    private static string FormatLauncherVersion(Version version) =>
        $"v{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";

    private static bool IsOfficialLauncherAssetUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.StartsWith("/m11735394-beep/HorizonLoader/releases/download/", StringComparison.OrdinalIgnoreCase);

    public static string LauncherUpdateStagingDirectory
    {
        get
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
                throw new InvalidOperationException("The local application data folder is unavailable.");

            return Path.Combine(localAppData, "HorizonLoader", "UpdateStaging");
        }
    }

    private static string GetLauncherChecksumUrl(string downloadUrl)
    {
        var uri = new Uri(downloadUrl, UriKind.Absolute);
        return new Uri(uri, "SHA256SUMS.txt").AbsoluteUri;
    }

    private static string ExtractExpectedLauncherHash(string checksumText, string archiveFileName)
    {
        var checksumEntries = new List<(string Hash, string FileName)>();

        foreach (var rawLine in checksumText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            var match = Regex.Match(
                line,
                @"^(?<hash>[0-9a-fA-F]{64})\s+(?<name>.+)$",
                RegexOptions.CultureInvariant);
            if (!match.Success)
                continue;

            var fileName = match.Groups["name"].Value
                .Trim()
                .TrimStart('*', ' ', '\t')
                .Trim('"');

            var normalizedFileName = Path.GetFileName(
                fileName.Replace('/', Path.DirectorySeparatorChar)
                        .Replace('\\', Path.DirectorySeparatorChar));

            checksumEntries.Add((
                match.Groups["hash"].Value.ToLowerInvariant(),
                normalizedFileName));
        }

        var exact = checksumEntries.FirstOrDefault(entry =>
            string.Equals(entry.FileName, archiveFileName, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(exact.Hash))
            return exact.Hash;

        // Some checksum generators publish only one ZIP entry. In that case the
        // filename can differ from the GitHub release asset name, but the sole
        // ZIP checksum is still unambiguous and safe to verify against the archive.
        if (checksumEntries.Count == 1 &&
            checksumEntries[0].FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return checksumEntries[0].Hash;
        }

        throw new InvalidDataException("SHA256SUMS.txt does not contain a checksum for the launcher archive.");
    }

    private static async Task VerifyLauncherArchiveChecksumAsync(
        string downloadUrl,
        string archivePath,
        string? releaseDigest,
        CancellationToken ct)
    {
        var expected = string.Empty;
        try
        {
            var checksumUrl = GetLauncherChecksumUrl(downloadUrl);
            using var response = await SendGitHubGetAsync(
                checksumUrl,
                HttpCompletionOption.ResponseContentRead,
                ct);
            response.EnsureSuccessStatusCode();

            var checksumText = await response.Content.ReadAsStringAsync(ct);
            try
            {
                expected = ExtractExpectedLauncherHash(
                    checksumText,
                    Path.GetFileName(archivePath));
            }
            catch (InvalidDataException)
            {
                expected = string.Empty;
            }
        }
        catch (HttpRequestException)
        {
            // GitHub release asset digest is the authoritative fallback when
            // SHA256SUMS.txt is absent or temporarily unavailable.
        }

        if (string.IsNullOrWhiteSpace(expected))
            expected = UpdateService.NormalizeSha256Digest(releaseDigest) ?? string.Empty;

        if (string.IsNullOrWhiteSpace(expected))
            throw new InvalidDataException(
                "SHA256SUMS.txt does not contain a checksum for the launcher archive and the GitHub release asset has no usable SHA-256 digest.");

        await using var archiveStream = new FileStream(
            archivePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            131072, useAsync: true);
        using var sha256 = SHA256.Create();
        var actualBytes = await sha256.ComputeHashAsync(archiveStream, ct);
        var actual = Convert.ToHexString(actualBytes).ToLowerInvariant();

        if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(expected),
                Convert.FromHexString(actual)))
        {
            try { File.Delete(archivePath); } catch { }
            throw new InvalidDataException("Launcher update SHA-256 verification failed. The downloaded archive was deleted.");
        }
    }

    public async Task<string> DownloadAndStageLauncherUpdateAsync(
        LauncherUpdateInfo update,
        CancellationToken ct = default,
        IProgress<LauncherUpdateProgress>? progress = null)
    {
        if (update is null || !update.IsUpdateAvailable)
            throw new InvalidOperationException("There is no confirmed launcher update to install.");

        if (!IsOfficialLauncherAssetUrl(update.DownloadUrl))
            throw new InvalidOperationException("The launcher update URL is not an official HorizonLoader GitHub release asset.");

        var stagingDirectory = LauncherUpdateStagingDirectory;
        var archivePath = Path.Combine(
            Path.GetTempPath(),
            "HorizonLoaderUpdate_" + Guid.NewGuid().ToString("N") + ".zip");

        try
        {
            var stagingParent = Path.GetDirectoryName(stagingDirectory)
                ?? throw new InvalidOperationException("The update staging directory is invalid.");

            Directory.CreateDirectory(stagingParent);
            if (Directory.Exists(stagingDirectory))
                Directory.Delete(stagingDirectory, recursive: true);

            Directory.CreateDirectory(stagingDirectory);

            progress?.Report(new LauncherUpdateProgress(0, "Download: connecting to GitHub..."));

            using (var response = await SendGitHubGetAsync(
                       update.DownloadUrl,
                       HttpCompletionOption.ResponseHeadersRead,
                       ct))
            {
                response.EnsureSuccessStatusCode();

                const long maxArchiveSize = 1024L * 1024L * 1024L;
                if (response.Content.Headers.ContentLength is > maxArchiveSize)
                    throw new InvalidOperationException("The release archive is unexpectedly large.");

                var totalBytes = response.Content.Headers.ContentLength ?? 0L;
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var destination = new FileStream(
                    archivePath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    131072,
                    useAsync: true);

                var buffer = new byte[131072];
                long downloadedBytes = 0;
                int bytesRead;

                while ((bytesRead = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
                {
                    downloadedBytes += bytesRead;
                    if (downloadedBytes > maxArchiveSize)
                        throw new InvalidOperationException("The release archive exceeded the allowed download size.");

                    await destination.WriteAsync(buffer.AsMemory(0, bytesRead), ct);

                    var downloadPercent = totalBytes > 0
                        ? Math.Clamp(downloadedBytes * 70d / totalBytes, 0d, 70d)
                        : 0d;
                    var status = totalBytes > 0
                        ? $"Download: {downloadPercent:0}%"
                        : "Download: receiving release archive...";
                    progress?.Report(new LauncherUpdateProgress(downloadPercent, status));
                }
            }

            await VerifyLauncherArchiveChecksumAsync(
                update.DownloadUrl,
                archivePath,
                update.ExpectedSha256,
                ct);
            progress?.Report(new LauncherUpdateProgress(70, "Unpacking: validating release archive..."));

            using (var archive = ZipFile.OpenRead(archivePath))
            {
                var stagingRoot = Path.GetFullPath(stagingDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                long expandedBytes = 0;
                const long maxExpandedSize = 1L * 1024L * 1024L * 1024L;
                const int maxArchiveFiles = 5000;

                if (archive.Entries.Count > maxArchiveFiles)
                    throw new InvalidDataException("The release ZIP contains too many files.");

                foreach (var entry in archive.Entries)
                {
                    var entryPath = SafeCombineArchiveEntry(
                        stagingDirectory,
                        entry.FullName);

                    if (!entryPath.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The release ZIP contains an unsafe file path.");

                    var unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
                    if (unixFileType == 0xA000)
                        throw new InvalidDataException("The release ZIP contains an unsupported symbolic link.");

                    expandedBytes += entry.Length;
                    if (expandedBytes > maxExpandedSize)
                        throw new InvalidDataException("The release ZIP expands beyond the allowed size.");
                }

                var totalEntries = Math.Max(1, archive.Entries.Count);
                var completedEntries = 0;

                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();

                    var entryPath = SafeCombineArchiveEntry(
                        stagingDirectory,
                        entry.FullName);

                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                    {
                        Directory.CreateDirectory(entryPath);
                    }
                    else
                    {
                        var parent = Path.GetDirectoryName(entryPath);
                        if (!string.IsNullOrWhiteSpace(parent))
                            Directory.CreateDirectory(parent);

                        entry.ExtractToFile(entryPath, overwrite: true);
                    }

                    completedEntries++;
                    var unpackPercent = 70d + completedEntries * 27d / totalEntries;
                    progress?.Report(new LauncherUpdateProgress(
                        unpackPercent,
                        $"Unpacking: {completedEntries}/{totalEntries} files"));
                }
            }

            progress?.Report(new LauncherUpdateProgress(98, "Finalizing update package..."));

            if (!File.Exists(Path.Combine(stagingDirectory, "HorizonLoader.exe")) ||
                !File.Exists(Path.Combine(stagingDirectory, "HorizonInGameMenu.dll")) ||
                !File.Exists(Path.Combine(stagingDirectory, "HorizonCore", "HorizonCore.Runtime.dll")))
            {
                throw new InvalidDataException(
                    "The release ZIP is incomplete: HorizonLoader.exe, HorizonInGameMenu.dll or HorizonCore/HorizonCore.Runtime.dll is missing.");
            }

            progress?.Report(new LauncherUpdateProgress(100, "Update staged successfully."));
            return stagingDirectory;
        }
        catch
        {
            try
            {
                if (Directory.Exists(stagingDirectory))
                    Directory.Delete(stagingDirectory, recursive: true);
            }
            catch
            {
                // Cleanup is best-effort; preserve the original staging error.
            }

            throw;
        }
        finally
        {
            try
            {
                if (File.Exists(archivePath))
                    File.Delete(archivePath);
            }
            catch
            {
                // Temporary archive cleanup is best-effort.
            }
        }
    }

    /// <summary>
    /// Starts the external updater script. The script waits for this process to exit,
    /// copies the staged release with Robocopy, launches the updated executable with
    /// an explicit working directory, then cleans up the temporary updater.
    /// </summary>
    public string StartRobocopyLauncherUpdate(string stagingDirectory)
    {
        return _updateService.StartLauncherUpdate(stagingDirectory);
    }

    public Task OpenLauncherUpdateFolderAsync()
    {
        var stagingDirectory = LauncherUpdateStagingDirectory;
        if (!Directory.Exists(stagingDirectory))
            throw new DirectoryNotFoundException("The launcher update folder has not been created yet.");

        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{stagingDirectory}\"")
        {
            UseShellExecute = true
        });

        return Task.CompletedTask;
    }

    private static bool HasInstalledCompanion(string gamePath)
    {
        var canonical = Path.Combine(
            gamePath,
            "BepInEx",
            "plugins",
            "HorizonLoader",
            "HorizonInGameMenu.dll");
        var legacy = Path.Combine(
            gamePath,
            "BepInEx",
            "plugins",
            "HorizonInGameMenu.dll");

        return File.Exists(canonical) || File.Exists(legacy);
    }

    public async Task LaunchGameAsync(
        string gamePath,
        bool enableUnityPerformanceMode,
        string launchParametersMode = AppConfig.AutoLaunchParametersMode,
        string manualLaunchArguments = "",
        IEnumerable<ModItem>? availableMods = null,
        bool isLegacyGame = false,
        bool enableInGameMenu = true,
        CancellationToken ct = default,
        string performanceProfile = "Standard",
        HorizonLoader.Models.AppConfig? config = null)
    {
        LastLoaderPreparationWarning = string.Empty;
        var safeGamePath = gamePath!;
        var hasGameDirectory = !string.IsNullOrWhiteSpace(safeGamePath!) && Directory.Exists(safeGamePath!);

        var detectedInstallation = hasGameDirectory
            ? new GameVersionDetector().Detect(safeGamePath!)
            : new GameInstallationInfo(
                safeGamePath! ?? string.Empty,
                GameEngineKind.Unknown,
                string.Empty,
                string.Empty,
                Array.Empty<string>());
        var installedGameBranch = hasGameDirectory && !string.IsNullOrWhiteSpace(detectedInstallation.GameVersion)
            ? detectedInstallation.GameVersion
            : hasGameDirectory
                ? DetectInstalledGameBranch(safeGamePath!)
                : string.Empty;
        var godotTarget = hasGameDirectory &&
                          (detectedInstallation.Engine == GameEngineKind.Godot4 ||
                           GameVersionDetector.IsGodot2026(installedGameBranch));
        var legacyTarget = !godotTarget &&
                           (isLegacyGame || AppConfig.IsLegacyGameVersion(installedGameBranch));

        if (godotTarget)
        {
            try
            {
                Directory.CreateDirectory(GodotModManager.ResolveModsPath(safeGamePath!));
                await BackupSavesAsync(safeGamePath!, installedGameBranch, ct).ConfigureAwait(false);

                var godotOptimization = new GodotOptimizationService();
                var settings = godotOptimization.LoadSettings();
                using var optimizationCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                optimizationCts.CancelAfter(TimeSpan.FromSeconds(5));
                await godotOptimization.ApplyPresetAsync(
                    safeGamePath!,
                    settings.Preset,
                    settings.FpsLimit,
                    optimizationCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Trace.TraceWarning("HorizonLoader: Godot optimization was skipped after its 5-second launch budget.");
            }
            catch (Exception ex)
            {
                LastLoaderPreparationWarning =
                    "Godot optimization warning: " + ex.GetBaseException().Message;
                Trace.TraceWarning("HorizonLoader: non-fatal Godot preparation error: " + ex);
            }
        }

        if (hasGameDirectory && legacyTarget)
        {
            try
            {
                using var dependencyPreparationTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                dependencyPreparationTimeout.CancelAfter(TimeSpan.FromSeconds(45));

                await EnsureLegacyDependenciesAsync(
                    availableMods ?? Array.Empty<ModItem>(),
                    safeGamePath!,
                    ResolveModsPath(safeGamePath!),
                    installedGameBranch,
                    dependencyPreparationTimeout.Token);

                if (!string.IsNullOrWhiteSpace(LastDependencyPreparationWarning))
                    LastLoaderPreparationWarning = LastDependencyPreparationWarning;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                LastLoaderPreparationWarning =
                    "Автоматичне встановлення залежностей перевищило ліміт часу. Гру буде запущено.";
                Trace.TraceWarning("HorizonLoader: legacy dependency repair timed out; continuing game launch.");
            }
            catch (Exception ex)
            {
                LastLoaderPreparationWarning =
                    "Не вдалося автоматично підготувати залежності модів (" + ex.Message + "). Гру буде запущено.";
                Trace.TraceWarning("HorizonLoader: non-fatal Legacy dependency preparation error: " + ex);
            }

            try
            {
                using var loaderPreparationTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                loaderPreparationTimeout.CancelAfter(TimeSpan.FromSeconds(45));

                await EnsureLegacySupportAsync(
                    availableMods ?? Array.Empty<ModItem>(),
                    safeGamePath!,
                    ResolveModsPath(safeGamePath!),
                    loaderPreparationTimeout.Token);
            }
            catch (Exception ex)
            {
                var warning =
                    "Не вдалося підготувати мод-завантажувачі (" + ex.Message + "). Гру буде запущено.";
                LastLoaderPreparationWarning = string.IsNullOrWhiteSpace(LastLoaderPreparationWarning)
                    ? warning
                    : LastLoaderPreparationWarning + " " + warning;
                Trace.TraceWarning("HorizonLoader: non-fatal Legacy loader preparation error: " + ex);
            }
        }
        else if (!godotTarget && hasGameDirectory &&
                 (AppConfig.IsCurrentTestGameVersion(installedGameBranch) ||
                  File.Exists(Path.Combine(safeGamePath!, "winhttp.dll")) ||
                  Directory.Exists(Path.Combine(safeGamePath!, "BepInEx"))))
        {
            try
            {
                using var loaderPreparationTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                loaderPreparationTimeout.CancelAfter(TimeSpan.FromSeconds(45));

                await EnsureBepInExInstallationAsync(
                    safeGamePath!,
                    availableMods,
                    installedGameBranch,
                    loaderPreparationTimeout.Token);
            }
            catch (Exception ex)
            {
                // Keep game launch available, but report that mods cannot load until repaired.
                LastLoaderPreparationWarning =
                    "Не вдалося відновити HorizonCore Engine: " + ex.Message;
                Trace.TraceWarning("HorizonLoader: HorizonCore backend repair failed; continuing game launch without the system engine. " + ex);
            }
        }

        // Refresh the HorizonCore runtime and companion before launch, but never
        // block an otherwise runnable game because a DLL is already locked or an
        // older working copy cannot be replaced at this exact moment.
        if (hasGameDirectory && HasBepInExInstallation(safeGamePath!))
        {
            try
            {
                await DeployHorizonCoreAsync(safeGamePath!, ct);

                // Refresh an existing overlay even when its UI toggle is off,
                // preventing older BepInEx copies from lingering in the game folder.
                if (enableInGameMenu || HasInstalledCompanion(safeGamePath!))
                    await InstallCompanionAsync(safeGamePath!, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var warning =
                    "Не вдалося оновити HorizonCore Runtime/ігровий оверлей: " + ex.Message;
                LastLoaderPreparationWarning = string.IsNullOrWhiteSpace(LastLoaderPreparationWarning)
                    ? warning
                    : LastLoaderPreparationWarning + " " + warning;
                Trace.TraceWarning(
                    "HorizonLoader: launch asset deployment warning; continuing game launch. " + ex);
            }
            finally
            {
                VerifyHorizonLaunchDeployment(safeGamePath!, enableInGameMenu);
            }
        }

        var isManualMode = string.Equals(
            launchParametersMode,
            AppConfig.ManualLaunchParametersMode,
            StringComparison.OrdinalIgnoreCase);
        var manualArguments = isManualMode ? manualLaunchArguments?.Trim() ?? string.Empty : string.Empty;

        var performanceModeActive = enableUnityPerformanceMode &&
            !string.Equals(performanceProfile, "Standard", StringComparison.OrdinalIgnoreCase);
        var autoProfile = performanceModeActive && !isManualMode
            ? GetAutoPerformanceProfile()
            : null;

        GodotOptimizationSettings? godotSettings = null;
        GodotLaunchPlan? godotLaunchPlan = null;
        var effectiveLaunchArguments = manualArguments;

        if (godotTarget)
        {
            var godotOptimization = new GodotOptimizationService();
            godotSettings = godotOptimization.LoadSettings();
            godotLaunchPlan = godotOptimization.BuildLaunchPlan(
                godotSettings,
                manualArguments);
            effectiveLaunchArguments = godotLaunchPlan.Arguments;
        }

        if (hasGameDirectory)
        {
            // BepInEx.cfg is kept on the full disk-logging policy before launch.
            // This preserves all loader/mod events in BepInEx/LogOutput.log.
            ClearGameTemporaryLogs(safeGamePath!);

        }

        if (hasGameDirectory)
        {
            // Keep Steamworks pointed at The Long Drive's official AppID.
            // Rewrite any stale file value before starting the game.
            var steamAppIdPath = Path.Combine(safeGamePath!, "steam_appid.txt");
            if (!File.Exists(steamAppIdPath) ||
                !string.Equals(File.ReadAllText(steamAppIdPath).Trim(), "1017180", StringComparison.Ordinal))
            {
                File.WriteAllText(steamAppIdPath, "1017180", Encoding.ASCII);
            }
        }

        // Steam must receive a clean URI in Auto mode so it does not show the
        // "non-standard launch parameters" confirmation dialog. Manual mode is
        // the only path that can append //<arguments> to the Steam protocol.
        if (IsSteamLibraryPath(safeGamePath!))
        {
            LaunchThroughSteam(effectiveLaunchArguments);

            if (performanceModeActive || (godotTarget && godotSettings?.HighProcessPriority == true))
            {
                if (autoProfile is not null && !godotTarget)
                    _ = Task.Run(() => ApplyAutoPerformanceProfileToSteamLaunchedGameAsync(autoProfile));
                else
                    _ = Task.Run(ApplyHighPriorityToSteamLaunchedGameAsync);
            }

            return;
        }

        var executable = hasGameDirectory
            ? Path.Combine(safeGamePath!, "TheLongDrive.exe")
            : string.Empty;

        if (!string.IsNullOrWhiteSpace(executable) && File.Exists(executable))
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                WorkingDirectory = safeGamePath!,
                UseShellExecute = false
            };

            // Godot receives renderer arguments from the dedicated optimization
            // profile; Unity keeps the historic manual-only launch behavior.
            if (!string.IsNullOrWhiteSpace(effectiveLaunchArguments))
                startInfo.Arguments = effectiveLaunchArguments;

            var process = Process.Start(startInfo);
            if (process is not null && config is not null)
            {
                LauncherService.AttachPostGameAutoRepair(
                    process,
                    this,
                    config,
                    availableMods,
                    safeGamePath!,
                    ResolveModsPath(safeGamePath!));
            }

            if (process is not null && (performanceModeActive || (godotTarget && godotSettings?.HighProcessPriority == true)))
            {
                try
                {
                    if (autoProfile is not null && !godotTarget)
                        ApplyAutoPerformanceProfile(process, autoProfile);
                    else
                        process.PriorityClass = ProcessPriorityClass.High;
                }
                catch
                {
                    // Performance tuning is best-effort on restricted systems.
                }
            }

            return;
        }

        LaunchThroughSteam(effectiveLaunchArguments);
        if (config is not null)
        {
            LauncherService.MonitorSteamGameForAutoRepair(
                this,
                config,
                availableMods,
                safeGamePath!,
                ResolveModsPath(safeGamePath!));
        }
        return;
    }

    public AutoPerformanceProfile GetAutoPerformanceProfile()
    {
        var processorCount = Math.Max(1, Environment.ProcessorCount);
        var totalMemory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (totalMemory < 0)
            totalMemory = 0;

        var isHighPerformance =
            totalMemory >= 16L * 1024L * 1024L * 1024L &&
            processorCount >= 6;

        var isWeakOrMedium =
            totalMemory < 12L * 1024L * 1024L * 1024L ||
            processorCount <= 4;

        var key = isHighPerformance
            ? "HighPerformance"
            : isWeakOrMedium
                ? "StablePerformance"
                : "Balanced";

        var priority = isHighPerformance
            ? ProcessPriorityClass.High
            : ProcessPriorityClass.AboveNormal;

        var affinity = isHighPerformance
            ? GetAllProcessorAffinity(processorCount)
            : IntPtr.Zero;

        var minimumWorkingSet = isHighPerformance
            ? Math.Clamp(totalMemory / 4, 512L * 1024L * 1024L, 2L * 1024L * 1024L * 1024L)
            : 0L;

        return new AutoPerformanceProfile(
            key,
            processorCount,
            totalMemory,
            priority,
            affinity,
            minimumWorkingSet);
    }

    private static IntPtr GetAllProcessorAffinity(int processorCount)
    {
        var bitCount = IntPtr.Size * 8;
        if (processorCount <= 0 || processorCount > bitCount)
            return IntPtr.Zero;

        if (processorCount == bitCount)
            return IntPtr.Size == 8 ? new IntPtr(-1L) : new IntPtr(-1);

        var mask = (1UL << processorCount) - 1UL;
        return IntPtr.Size == 8
            ? new IntPtr(unchecked((long)mask))
            : new IntPtr(unchecked((int)mask));
    }

    private static void ApplyAutoPerformanceProfile(Process process, AutoPerformanceProfile profile)
    {
        process.Refresh();
        process.PriorityClass = profile.PriorityClass;

        try
        {
            process.PriorityBoostEnabled = true;
        }
        catch
        {
        }

        if (profile.ProcessorAffinity != IntPtr.Zero)
        {
            try { process.ProcessorAffinity = profile.ProcessorAffinity; }
            catch { }
        }

        if (profile.MinimumWorkingSetBytes > 0)
        {
            try { process.MinWorkingSet = new IntPtr(profile.MinimumWorkingSetBytes); }
            catch { }
        }
    }

    private static async Task ApplyAutoPerformanceProfileToSteamLaunchedGameAsync(
        AutoPerformanceProfile profile)
    {
        // Steam starts the game asynchronously; poll for TheLongDrive instead of
        // accidentally changing the Steam client's own priority.
        for (var attempt = 0; attempt < 120; attempt++)
        {
            Process[] gameProcesses;
            try
            {
                gameProcesses = Process.GetProcessesByName("TheLongDrive");
            }
            catch
            {
                return;
            }

            if (gameProcesses.Length > 0)
            {
                foreach (var gameProcess in gameProcesses)
                {
                    using (gameProcess)
                    {
                        try { ApplyAutoPerformanceProfile(gameProcess, profile); }
                        catch { }
                    }
                }

                return;
            }

            await Task.Delay(500).ConfigureAwait(false);
        }
    }

    private static bool IsSteamLibraryPath(string? gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return false;

        try
        {
            var pathSegments = Path.GetFullPath(gamePath).Split(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);

            return pathSegments.Any(segment =>
                string.Equals(segment, "steamapps", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private static void LaunchThroughSteam(string manualArguments = "")
    {
        var trimmedArguments = manualArguments?.Trim() ?? string.Empty;
        var url = string.IsNullOrWhiteSpace(trimmedArguments)
            ? "steam://rungameid/1017180"
            : "steam://rungameid/1017180//" + Uri.EscapeDataString(trimmedArguments);

        Process.Start(new ProcessStartInfo(url)
        {
            UseShellExecute = true
        });
    }

    private static async Task ApplyHighPriorityToSteamLaunchedGameAsync()
    {
        // Steam starts the game asynchronously; poll for its process instead
        // of accidentally raising the Steam client's own priority.
        for (var attempt = 0; attempt < 120; attempt++)
        {
            Process[] gameProcesses;
            try
            {
                gameProcesses = Process.GetProcessesByName("TheLongDrive");
            }
            catch
            {
                return;
            }

            if (gameProcesses.Length > 0)
            {
                foreach (var gameProcess in gameProcesses)
                {
                    using (gameProcess)
                    {
                        try { gameProcess.PriorityClass = ProcessPriorityClass.High; }
                        catch { /* Elevated process priority is optional on restricted systems. */ }
                    }
                }

                return;
            }

            await Task.Delay(500).ConfigureAwait(false);
        }
    }

    public static string FindGamePath()
    {
        var steamRoots = new List<string>
        {
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Steam"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Steam")
        };

        foreach (var registryKey in new[]
        {
            @"HKEY_CURRENT_USER\Software\Valve\Steam",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam"
        })
        {
            try
            {
                var registeredPath = Microsoft.Win32.Registry.GetValue(registryKey, "SteamPath", null) as string;
                if (!string.IsNullOrWhiteSpace(registeredPath))
                    steamRoots.Add(registeredPath.Replace('/', Path.DirectorySeparatorChar));
            }
            catch
            {
                // Registry access is optional; default and VDF library paths remain available.
            }
        }

        steamRoots = steamRoots
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var candidates = new List<string>();
        foreach (var steamRoot in steamRoots)
        {
            candidates.Add(Path.Combine(
                steamRoot, "steamapps", "common", "The Long Drive"));

            var libraryFile = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(libraryFile))
                continue;

            try
            {
                var contents = File.ReadAllText(libraryFile);
                foreach (Match match in Regex.Matches(
                    contents,
                    @"\x22path\x22\s*\x22(?<path>(?:\\.|[^\x22])*)\x22",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    var libraryPath = match.Groups["path"].Value.Replace("\\\\", "\\");
                    if (string.IsNullOrWhiteSpace(libraryPath))
                        continue;

                    candidates.Add(Path.Combine(
                        libraryPath, "steamapps", "common", "The Long Drive"));
                }
            }
            catch
            {
                // A malformed VDF must not block the normal Steam path candidates.
            }
        }

        return candidates
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(candidate =>
                Directory.Exists(candidate) &&
                File.Exists(Path.Combine(candidate, "TheLongDrive.exe")))
            ?? string.Empty;
    }

    public static string ResolveModsPath(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return AppConfig.DocumentsModsPath;

        var fullGamePath = Path.GetFullPath(gamePath);

        var detectedInstallation = new GameVersionDetector().Detect(fullGamePath);
        if (detectedInstallation.Engine == GameEngineKind.Godot4)
            return GodotModManager.ResolveModsPath(fullGamePath);

        // BepInEx is an explicit runtime layout signal. Prefer it even if
        // stale 2023 TLDLoader files are still present in TheLongDrive_Data.
        if (HasBepInExInstallation(fullGamePath))
            return Path.Combine(fullGamePath, "BepInEx", "plugins");

        if (IsLegacyGameInstallation(fullGamePath) || HasLegacyTldModLoader(fullGamePath))
            return AppConfig.DocumentsModsPath;

        return Path.Combine(fullGamePath, "Mods");
    }

    private static ModItem CreateHorizonCoreBackendPackage() =>
        new()
        {
            Id = "system:horizoncore-backend",
            Name = "HorizonCore Engine",
            Version = HorizonCoreBackendVersion,
            Author = "HorizonLoader",
            Description = "Internal runtime backend used by HorizonCore Engine.",
            Category = "Core Loader",
            DownloadUrl = "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/mods_mirror/bepinex5/BepInEx_win_x64_5.4.23.2.zip",
            SourceUrl = "https://github.com/m11735394-beep/HorizonLoader",
            FileName = HorizonCoreBackendArchiveName,
            InstallPath = string.Empty,
            InstallMode = "GameRoot",
            SupportedGameVersion = AppConfig.CurrentTestBuild,
            IsVerifiedCompatibility = true,
            CanInstall = true
        };

    public static bool HasBepInExInstallation(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            return false;

        try
        {
            var fullGamePath = Path.GetFullPath(gamePath);
            var winHttp = Path.Combine(fullGamePath, "winhttp.dll");
            var doorstopConfig = Path.Combine(fullGamePath, "doorstop_config.ini");
            var coreDirectory = Path.Combine(fullGamePath, "BepInEx", "core");
            var preloader = Path.Combine(coreDirectory, "BepInEx.Preloader.dll");
            var bepinexCore = Path.Combine(coreDirectory, "BepInEx.dll");

            return File.Exists(winHttp) &&
                   File.Exists(doorstopConfig) &&
                   Directory.Exists(coreDirectory) &&
                   (File.Exists(preloader) || File.Exists(bepinexCore));
        }
        catch
        {
            return false;
        }
    }

    private static AppConfig CreateDefaultConfig()
    {
        var gamePath = FindGamePath();

        return new AppConfig
        {
            GamePath = gamePath,
            ModsPath = ResolveModsPath(gamePath),
            CatalogUrl = AppConfig.DefaultCatalogUrl,
            TargetGameVersion = AppConfig.CurrentTestBuild
        };
    }

    private bool HasActiveBepInExPluginFolder(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            return false;

        // A plugins directory is valid only when Doorstop and the managed
        // BepInEx core/preloader are all present.
        return HasBepInExInstallation(gamePath) &&
               DetectModLoader(gamePath).IsBepInEx;
    }

    private static bool HasLegacyTldModLoader(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return false;

        var managedRoot = Path.Combine(gamePath, "TheLongDrive_Data", "Managed");
        return File.Exists(Path.Combine(managedRoot, "TLDLoader.dll")) &&
               Directory.Exists(Path.Combine(managedRoot, "TLDLoader_Core"));
    }

    private static string? GetActiveLegacyTldLoaderEntryPoint(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            return null;

        var managedRoot = Path.Combine(gamePath, "TheLongDrive_Data", "Managed");
        var tldLoaderAssembly = Path.Combine(managedRoot, "TLDLoader.dll");

        // An entry point without the managed loader payload cannot load TLDLoader.
        if (!File.Exists(tldLoaderAssembly))
            return null;

        var nativeEntryPoint = Path.Combine(gamePath, "version.dll");
        if (File.Exists(nativeEntryPoint))
            return nativeEntryPoint;

        var assemblyCSharp = Path.Combine(managedRoot, "Assembly-CSharp.dll");
        return ReferencesAssembly(assemblyCSharp, "TLDLoader", exactName: true)
            ? assemblyCSharp
            : null;
    }

    private static bool IsLegacyGameInstallation(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return false;

        try
        {
            var metadataPath = Path.Combine(gamePath, "TheLongDrive_Data", "globalgamemanagers");
            if (!File.Exists(metadataPath))
                return false;

            const int maxBytes = 16 * 1024 * 1024;
            using var stream = new FileStream(
                metadataPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var length = (int)Math.Min(stream.Length, maxBytes);
            if (length <= 0)
                return false;

            var bytes = new byte[length];
            var read = 0;
            while (read < length)
            {
                var count = stream.Read(bytes, read, length - read);
                if (count <= 0)
                    break;
                read += count;
            }

            if (read <= 0)
                return false;

            var version = FindEmbeddedGameVersion(Encoding.ASCII.GetString(bytes, 0, read))
                          ?? FindEmbeddedGameVersion(Encoding.UTF8.GetString(bytes, 0, read))
                          ?? FindEmbeddedGameVersion(Encoding.Unicode.GetString(bytes, 0, read - read % 2));
            return AppConfig.IsLegacyGameVersion(version);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsDllMod(ModItem mod)
    {
        if (!string.IsNullOrWhiteSpace(mod.FileName) &&
            Path.GetExtension(mod.FileName).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            return true;
        return Uri.TryCreate(mod.DownloadUrl, UriKind.Absolute, out var uri) &&
               Path.GetExtension(uri.AbsolutePath).Equals(".dll", StringComparison.OrdinalIgnoreCase);
    }

    public enum DllLoaderType { Unknown, BepInEx, TldModLoader, Hybrid }

    private static readonly HashSet<string> LegacyAssetsModsFolderIds =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "custom-posters",
            "electric-motors-mod",
            "fuelguages",
            "kuri-ares-gaz24volga",
            "kuri-portableradio",
            "policemod",
            "runden-turbo",
            "speedometer",
            "supercharger",
            "terrain-choice"
        };

    private static bool IsCatalogForcedLegacyMod(ModItem mod)
    {
        return string.Equals(mod.Compatibility, AppConfig.LegacyBuild, StringComparison.OrdinalIgnoreCase) ||
               LegacyAssetsModsFolderIds.Contains(mod.Id ?? string.Empty) ||
               string.Equals(mod.InstallMode, "ModsFolder", StringComparison.OrdinalIgnoreCase) ||
               AppConfig.IsLegacyGameVersion(mod.SupportedGameVersion);
    }

    public static DllLoaderType DetectDllLoaderType(string dllPath)
    {
        if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
            return DllLoaderType.Unknown;
        try
        {
            var bytes = File.ReadAllBytes(dllPath);
            var ascii = Encoding.ASCII.GetString(bytes);
            var utf16 = bytes.Length > 1 ? Encoding.Unicode.GetString(bytes, 0, bytes.Length - bytes.Length % 2) : string.Empty;
            var tld = ascii.IndexOf("TLDLoader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      utf16.IndexOf("TLDLoader", StringComparison.OrdinalIgnoreCase) >= 0;
            var bep = ascii.IndexOf("BepInEx", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      ascii.IndexOf("BaseUnityPlugin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      utf16.IndexOf("BepInEx", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      utf16.IndexOf("BaseUnityPlugin", StringComparison.OrdinalIgnoreCase) >= 0;
            if (tld && bep) return DllLoaderType.Hybrid;
            if (tld) return DllLoaderType.TldModLoader;
            if (bep) return DllLoaderType.BepInEx;
        }
        catch { }
        return DllLoaderType.Unknown;
    }

    private static string? TryResolveTrackedInstallPath(string gamePath, string? installPath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || string.IsNullOrWhiteSpace(installPath))
            return null;

        try
        {
            var normalized = installPath.Replace('/', Path.DirectorySeparatorChar);
            return Path.GetFullPath(
                Path.IsPathRooted(normalized)
                    ? normalized
                    : Path.Combine(gamePath, normalized));
        }
        catch
        {
            return null;
        }
    }

    private static string GetInstalledPathForDisplay(string gamePath, string physicalPath)
    {
        try
        {
            var fullGamePath = Path.GetFullPath(gamePath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fullPath = Path.GetFullPath(physicalPath);
            var prefix = fullGamePath + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return Path.GetRelativePath(fullGamePath, fullPath).Replace('\\', '/');

            return fullPath;
        }
        catch
        {
            return physicalPath;
        }
    }

    private string GetInstallRoot(
        ModItem mod,
        string modsPath,
        string gamePath,
        string? targetGameVersion)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            throw new InvalidOperationException("Set the The Long Drive game directory first.");

        var fullGamePath = Path.GetFullPath(gamePath);
        if (mod.IsCoreLoader)
            return fullGamePath;

        if (IsCatalogForcedLegacyMod(mod))
            return Path.GetFullPath(AppConfig.DocumentsModsPath);

        if (IsBepInExInstallTarget(fullGamePath, modsPath, targetGameVersion))
            return Path.Combine(fullGamePath, "BepInEx", "plugins");

        if (string.Equals(mod.InstallMode, "GameRoot", StringComparison.OrdinalIgnoreCase))
            return fullGamePath;

        if (string.Equals(mod.InstallMode, "ModsFolder", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(AppConfig.DocumentsModsPath);

        return ResolveFallbackModRoot(fullGamePath, modsPath, targetGameVersion);
    }

    private string ResolveInstallFilePath(
        ModItem mod,
        string modsPath,
        string gamePath,
        string? targetGameVersion)
    {
        if (mod.IsLocalOnly && !string.IsNullOrWhiteSpace(mod.InstallPath))
            return Path.GetFullPath(RemoveTrailingDisabledSuffixes(mod.InstallPath));

        if (IsDllMod(mod))
        {
            if (string.IsNullOrWhiteSpace(gamePath))
                throw new InvalidOperationException("Set the The Long Drive game directory first.");

            var fileName = !string.IsNullOrWhiteSpace(mod.FileName)
                ? SanitizeFileName(mod.FileName)
                : SanitizeFileName(Path.GetFileName(new Uri(mod.DownloadUrl).AbsolutePath));
            fileName = RemoveTrailingDisabledSuffixes(fileName);

            var trackedInstallPath = TryResolveTrackedInstallPath(gamePath, mod.InstallPath);
            if (trackedInstallPath is not null)
            {
                var normalizedTrackedInstallPath = RemoveTrailingDisabledSuffixes(trackedInstallPath);
                if (File.Exists(normalizedTrackedInstallPath) ||
                    HasDisabledVariant(normalizedTrackedInstallPath))
                {
                    return normalizedTrackedInstallPath;
                }
            }

            var pluginPath = Path.Combine(
                gamePath,
                "BepInEx",
                "plugins",
                GetArchivePackageFolderName(mod),
                fileName);
            var legacyPath = Path.Combine(AppConfig.DocumentsModsPath, fileName);

            if (IsCatalogForcedLegacyMod(mod))
                return legacyPath;

            if (IsBepInExInstallTarget(gamePath, modsPath, targetGameVersion))
                return pluginPath;

            // Keep track of a previously installed plugin after a mode switch.
            if (File.Exists(pluginPath))
                return pluginPath;

            if (AppConfig.IsLegacyGameVersion(targetGameVersion) &&
                File.Exists(legacyPath) &&
                ReferencesTldLoaderAssembly(legacyPath) &&
                !ReferencesBepInExAssembly(legacyPath))
            {
                return legacyPath;
            }

            return Path.Combine(
                ResolveFallbackModRoot(gamePath, modsPath, targetGameVersion),
                fileName);
        }

        var root = GetInstallRoot(mod, modsPath, gamePath, targetGameVersion);
        var relative = !string.IsNullOrWhiteSpace(mod.InstallPath) ? mod.InstallPath : mod.FileName;
        if (string.IsNullOrWhiteSpace(relative))
            throw new InvalidOperationException($"Mod \"{mod.Name}\" has no install path.");
        var target = Path.GetFullPath(Path.Combine(root, relative));
        target = RemoveTrailingDisabledSuffixes(target);
        var safeRoot = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(safeRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid mod install path.");
        return target;
    }

    public async Task<ModItem> AddModFromUrlAsync(
        string url,
        string modsPath,
        string gamePath,
        CancellationToken ct = default,
        Action<ModItem>? onDownloadStarted = null,
        string? targetGameVersion = null)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new InvalidOperationException("Enter a valid http:// or https:// URL.");
        if (IsNexusModsUrl(uri.ToString()))
        {
            var nexusMod = new ModItem
            {
                Id = "nexus:" + Guid.NewGuid().ToString("N"),
                Name = "Nexus Mods — The Long Drive",
                Version = "Nexus",
                Author = "Nexus Mods",
                Description = "Опис завантажується зі сторінки Nexus Mods.",
                Category = "Gameplay",
                SourceUrl = uri.ToString(),
                InstallMode = "External",
                SupportedGameVersion = "Unverified",
                IsLiveDiscovery = true,
                CanInstall = false
            };

            try { await GetNexusModMetadataAsync(nexusMod, ct); }
            catch (OperationCanceledException) { throw; }
            catch { }

            return nexusMod;
        }

        var installedBranch = DetectInstalledGameBranch(gamePath);
        var preferLegacyRelease = AppConfig.IsLegacyGameVersion(installedBranch);
        var preferCurrentRelease = string.Equals(
            installedBranch,
            AppConfig.CurrentTestBuild,
            StringComparison.OrdinalIgnoreCase);
        var resolved = await ResolveDownloadUrlAsync(
            uri.ToString(),
            ct,
            preferLegacyRelease,
            preferCurrentRelease);
        var sourcePath = new Uri(resolved).AbsolutePath;
        var sourceExtension = Path.GetExtension(sourcePath);
        var isGitHubHost = uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                           uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase);
        if (!isGitHubHost &&
            !sourceExtension.Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
            !sourceExtension.Equals(".zip", StringComparison.OrdinalIgnoreCase) &&
            !sourceExtension.Equals(".rar", StringComparison.OrdinalIgnoreCase) &&
            !sourceExtension.Equals(".7z", StringComparison.OrdinalIgnoreCase) &&
            !sourceExtension.Equals(".pck", StringComparison.OrdinalIgnoreCase) &&
            !sourceExtension.Equals(".gdextension", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only .dll, .zip, .rar, .7z, .pck, .gdextension or GitHub release/repository URLs are supported.");
        var fileName = Path.GetFileName(sourcePath);
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "HorizonLoaderMod.zip";
        var isArchive =
            fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);
        fileName = SanitizeFileName(fileName);

        await ValidateRemoteModPayloadAsync(
            resolved,
            fileName,
            gamePath,
            targetGameVersion,
            ct);
        var mod = new ModItem
        {
            Id = "url:" + Guid.NewGuid().ToString("N"), Name = Path.GetFileNameWithoutExtension(fileName), Version = "URL",
            Author = "External source", Description = "Added manually from a GitHub release or direct download URL.",
            Category = "Gameplay", SourceUrl = url.Trim(), DownloadUrl = resolved, FileName = fileName,
            InstallPath = isArchive ? string.Empty : "BepInEx/plugins/" + fileName, InstallMode = isArchive ? "GameRoot" : "Plugin",
            SupportedGameVersion = AppConfig.CurrentTestBuild, IsLiveDiscovery = true
        };
        onDownloadStarted?.Invoke(mod);
        await DownloadModAsync(mod, modsPath, gamePath, ct, targetGameVersion: targetGameVersion);
        return mod;
    }

    private static async Task ValidateRemoteModPayloadAsync(
        string resolvedUrl,
        string fileName,
        string gamePath,
        string? targetGameVersion,
        CancellationToken ct)
    {
        var extension = Path.GetExtension(fileName);
        if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".rar", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".7z", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".pck", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".gdextension", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            return;

        if (!Uri.TryCreate(resolvedUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new InvalidOperationException("The resolved mod download URL is invalid.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        using var response = await Http.GetAsync(
            uri,
            HttpCompletionOption.ResponseHeadersRead,
            timeout.Token).ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        const long maxValidationBytes = 256L * 1024L * 1024L;
        if (response.Content.Headers.ContentLength is > maxValidationBytes)
            throw new InvalidDataException("The mod archive is larger than the 256 MB safety validation limit.");

        await using var network = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        await using var memory = new MemoryStream();
        await network.CopyToAsync(memory, timeout.Token).ConfigureAwait(false);

        if (memory.Length > maxValidationBytes)
            throw new InvalidDataException("The mod archive exceeded the 256 MB safety validation limit.");

        var analysis = RemoteArchiveValidator.AnalyzeBytes(memory.ToArray(), fileName);
        if (analysis.IsCorrupt)
            throw new InvalidDataException(
                $"The downloaded mod archive is corrupt: {string.Join(" ", analysis.Warnings)}");

        if (analysis.HasPotentiallyDangerousFiles)
            throw new InvalidDataException(
                $"The downloaded mod archive contains unsafe files or paths: {string.Join(" ", analysis.Warnings)}");

        var detected = new GameVersionDetector().Detect(gamePath);
        var engine = detected.Engine != GameEngineKind.Unknown
            ? detected.Engine
            : GameVersionDetector.InferEngineFromCatalog(
                null,
                targetGameVersion ?? string.Empty,
                string.Empty);

        if (engine == GameEngineKind.Godot4 && analysis.UnityOnly && !analysis.GodotReady)
        {
            throw new InvalidOperationException(
                "This archive is Unity/BepInEx-only and is not compatible with The Long Drive 2026 Godot 4.");
        }

        if (engine == GameEngineKind.Unity && analysis.GodotReady && !analysis.UnityOnly)
        {
            throw new InvalidOperationException(
                "This archive targets Godot 4/2026 and is not compatible with the selected Unity build.");
        }
    }

    private static async Task<string> ResolveDownloadUrlAsync(
        string url,
        CancellationToken ct,
        bool preferLegacyRelease = false,
        bool preferCurrentRelease = false)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return url;

        var isGitHubHost = IsGitHubHost(uri);
        if (!isGitHubHost)
            return url;

        if ((preferLegacyRelease || preferCurrentRelease) &&
            TryGetGitHubReleaseRepository(url, out var directRepository))
        {
            var selectedRelease = await GetGitHubReleaseAsync(
                directRepository,
                ct,
                preferLegacyRelease,
                preferCurrentRelease);
            var selectedAsset = selectedRelease?.Assets?
                .Where(a => IsSupportedReleaseAsset(a.Name))
                .OrderByDescending(a => ScoreGitHubReleaseAsset(a.Name, preferLegacyRelease))
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(selectedAsset?.BrowserDownloadUrl))
                return selectedAsset.BrowserDownloadUrl!;

            if (preferLegacyRelease && ContainsLegacyReleaseMarker(url))
                return url;

            throw new InvalidOperationException(
                preferLegacyRelease
                    ? "Для 2023 Legacy не знайдено сумісний GitHub Release/asset."
                    : $"Для {AppConfig.CurrentTestBuild} не знайдено сумісний GitHub Release/asset.");
        }

        if (IsDirectModFileUrl(url))
        {
            if (!preferCurrentRelease)
                return url;

            if (!TryGetGitHubReleaseRepository(url, out var repositoryFromDirectAsset))
                return url;

            var currentRelease = await GetGitHubReleaseAsync(
                repositoryFromDirectAsset,
                ct,
                preferLegacyRelease: false,
                preferCurrentRelease: true);
            var currentAsset = currentRelease?.Assets?
                .Where(a => IsSupportedReleaseAsset(a.Name))
                .OrderByDescending(a => ScoreGitHubReleaseAsset(a.Name, false))
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(currentAsset?.BrowserDownloadUrl))
                return currentAsset.BrowserDownloadUrl!;

            throw new InvalidOperationException(
                $"Для {AppConfig.CurrentTestBuild} не знайдено актуальний GitHub Release/asset.");
        }

        var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return url;

        if (parts.Length == 2 ||
            (parts.Length >= 4 && string.Equals(parts[2], "releases", StringComparison.OrdinalIgnoreCase)))
        {
            var repository = parts[0] + "/" + parts[1];
            var release = await GetGitHubReleaseAsync(
                repository,
                ct,
                preferLegacyRelease,
                preferCurrentRelease);

            var asset = release?.Assets?
                .Where(a => IsSupportedReleaseAsset(a.Name))
                .OrderByDescending(a => ScoreGitHubReleaseAsset(a.Name, preferLegacyRelease))
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(asset?.BrowserDownloadUrl))
                return asset.BrowserDownloadUrl!;

            if (preferLegacyRelease)
                throw new InvalidOperationException(
                    "Для 2023 Legacy не знайдено сумісний GitHub Release/asset.");

            if (preferCurrentRelease)
                throw new InvalidOperationException(
                    $"Для {AppConfig.CurrentTestBuild} не знайдено актуальний GitHub Release/asset.");

            throw new InvalidOperationException("The GitHub release has no .dll or .zip asset.");
        }

        return url;
    }

    private static async Task<string?> FindGitHubRawDllUrlAsync(
        string repository,
        CancellationToken ct,
        string? expectedFileName = null,
        string? modName = null)
    {
        if (string.IsNullOrWhiteSpace(repository))
            return null;

        var parts = repository.Trim().Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 ||
            parts.Any(part => part is "." or ".." ||
                              part.Any(character => !(char.IsLetterOrDigit(character) ||
                                                      character is '-' or '_' or '.'))))
        {
            return null;
        }

        var owner = parts[0];
        var repoName = parts[1];

        foreach (var branch in new[] { "main", "master" })
        {
            ct.ThrowIfCancellationRequested();

            var treeUrl = $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repoName)}/git/trees/{branch}?recursive=1";
            GitHubTreeResponse? tree;

            try
            {
                using var response = await SendGitHubGetAsync(
                    treeUrl,
                    HttpCompletionOption.ResponseHeadersRead,
                    ct,
                    "application/vnd.github+json",
                    GitHubRequestUserAgent);

                if (!response.IsSuccessStatusCode)
                    continue;

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                tree = await JsonSerializer.DeserializeAsync<GitHubTreeResponse>(stream, JsonOptions, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Try the other conventional branch name.
                continue;
            }

            var candidates = (tree?.Tree ?? [])
                .Where(item =>
                    string.Equals(item.Type, "blob", StringComparison.OrdinalIgnoreCase) &&
                    item.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(item.Path) &&
                    !item.Path.Split('/').Any(segment => segment is "." or ".."))
                .ToList();

            if (candidates.Count == 0)
                continue;

            var selected = candidates
                .OrderByDescending(item => ScoreGitHubDllPath(
                    item.Path,
                    repoName,
                    expectedFileName,
                    modName))
                .ThenBy(item => item.Path.Length)
                .First();

            var encodedPath = string.Join(
                "/",
                selected.Path.Split('/').Select(Uri.EscapeDataString));

            return $"https://raw.githubusercontent.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repoName)}/{branch}/{encodedPath}";
        }

        return null;
    }

    private static int ScoreGitHubDllPath(
        string path,
        string repositoryName,
        string? expectedFileName = null,
        string? modName = null)
    {
        var fileName = Path.GetFileName(path);
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        var score = path.Contains('/') ? 0 : 1000;

        if (!string.IsNullOrWhiteSpace(expectedFileName))
        {
            if (string.Equals(fileName, Path.GetFileName(expectedFileName), StringComparison.OrdinalIgnoreCase))
                score += 2000;
            else if (string.Equals(baseName, Path.GetFileNameWithoutExtension(expectedFileName), StringComparison.OrdinalIgnoreCase))
                score += 1200;
        }

        if (!string.IsNullOrWhiteSpace(modName))
        {
            var normalizedName = Regex.Replace(modName, @"[^a-zA-Z0-9]+", string.Empty);
            var normalizedFile = Regex.Replace(baseName, @"[^a-zA-Z0-9]+", string.Empty);
            if (normalizedName.Length > 2 &&
                (normalizedFile.Contains(normalizedName, StringComparison.OrdinalIgnoreCase) ||
                 normalizedName.Contains(normalizedFile, StringComparison.OrdinalIgnoreCase)))
                score += 900;
        }

        if (string.Equals(baseName, repositoryName, StringComparison.OrdinalIgnoreCase))
            score += 300;
        else if (baseName.Contains(repositoryName, StringComparison.OrdinalIgnoreCase) ||
                 repositoryName.Contains(baseName, StringComparison.OrdinalIgnoreCase))
            score += 150;

        if (path.Contains("BepInEx", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("plugin", StringComparison.OrdinalIgnoreCase))
            score += 100;
        if (path.Contains("Release", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("publish", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("build", StringComparison.OrdinalIgnoreCase))
            score += 50;
        if (path.Contains("test", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("example", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("reference", StringComparison.OrdinalIgnoreCase))
            score -= 100;

        return score;
    }

    private static void ConfigureRawDllMod(ModItem mod, string rawDllUrl, string status)
    {
        mod.DownloadUrl = rawDllUrl;
        mod.FileName = SanitizeFileName(Path.GetFileName(new Uri(rawDllUrl).AbsolutePath));
        mod.InstallMode = "Plugin";
        mod.InstallPath = "BepInEx/plugins/" + mod.FileName;
        mod.IsVerifiedCompatibility = false;
        mod.CompatibilityStatusKind = "Unknown";
        mod.CompatibilityStatus = status;
        mod.CanInstall = true;
    }

    private static string GetDeletedGitHubModMessage() =>
        "Файл моду відсутній на основному та резервному джерелах (404). Спробуйте інший мод або додайте оновлене посилання через \"+ Додати за URL\"";

    private async Task<string?> FindGitHubMirrorDllUrlAsync(ModItem mod, CancellationToken ct)
    {
        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(mod.FileName) &&
            mod.FileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            fileNames.Add(Path.GetFileName(mod.FileName));

        if (Uri.TryCreate(mod.DownloadUrl, UriKind.Absolute, out var downloadUri))
        {
            var linkedFile = Path.GetFileName(downloadUri.AbsolutePath);
            if (linkedFile.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                fileNames.Add(Uri.UnescapeDataString(linkedFile));
        }

        foreach (var fileName in fileNames)
        {
            ct.ThrowIfCancellationRequested();
            var query = "filename:" + fileName + " extension:dll";
            var endpoint = "https://api.github.com/search/code?q=" +
                           Uri.EscapeDataString(query) + "&per_page=10";

            try
            {
                var response = await GetGitHubJsonAsync<GitHubCodeSearchResponse>(endpoint, ct);
                var selected = (response?.Items ?? [])
                    .Where(item => item.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                                   !string.IsNullOrWhiteSpace(item.Repository?.FullName))
                    .OrderByDescending(item =>
                        string.Equals(Path.GetFileName(item.Path), fileName, StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault();

                if (selected?.Repository?.FullName is { Length: > 0 } repositoryName &&
                    !string.IsNullOrWhiteSpace(selected.Path))
                {
                    var branch = string.IsNullOrWhiteSpace(selected.Repository.DefaultBranch)
                        ? "main"
                        : selected.Repository.DefaultBranch!;
                    var escapedPath = string.Join(
                        "/",
                        selected.Path.Split('/').Select(Uri.EscapeDataString));
                    return $"https://raw.githubusercontent.com/{repositoryName}/{Uri.EscapeDataString(branch)}/{escapedPath}";
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Code search can be unavailable for tokens without code-search permission.
            }
        }

        var searchTerms = new List<string>();
        if (!string.IsNullOrWhiteSpace(mod.Name))
            searchTerms.Add($"\"{mod.Name.Trim()}\" \"The Long Drive\"");
        if (fileNames.Count > 0)
            searchTerms.Add("\"" + Path.GetFileNameWithoutExtension(fileNames.First()) + "\" \"The Long Drive\"");

        foreach (var terms in searchTerms.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var endpoint = "https://api.github.com/search/" + "repositories?q=" +
                           Uri.EscapeDataString(terms) +
                           "&sort=updated&order=desc&per_page=10";

            GitHubSearchResponse? search;
            try
            {
                search = await GetGitHubJsonAsync<GitHubSearchResponse>(endpoint, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                continue;
            }

            foreach (var candidate in search?.Items ?? [])
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(candidate.FullName))
                    continue;

                var mirrorUrl = await FindGitHubRawDllUrlAsync(
                    candidate.FullName,
                    ct,
                    fileNames.FirstOrDefault(),
                    mod.Name);

                if (!string.IsNullOrWhiteSpace(mirrorUrl))
                    return mirrorUrl;
            }
        }

        return null;
    }

    private static int ScoreGitHubReleaseAsset(string name, bool preferLegacyRelease)
    {
        var score = ScoreReleaseAsset(name);

        if (preferLegacyRelease && ContainsLegacyReleaseMarker(name))
            score += 150;

        return score;
    }

    private static int ScoreReleaseAsset(string name)
    {
        var score = 0;
        if (name.Contains("win_x64", StringComparison.OrdinalIgnoreCase) || name.Contains("win-x64", StringComparison.OrdinalIgnoreCase)) score += 100;
        if (name.Contains("windows", StringComparison.OrdinalIgnoreCase)) score += 80;
        if (name.Contains("x64", StringComparison.OrdinalIgnoreCase)) score += 50;
        if (name.Contains("linux", StringComparison.OrdinalIgnoreCase) || name.Contains("macos", StringComparison.OrdinalIgnoreCase) || name.Contains("unix", StringComparison.OrdinalIgnoreCase)) score -= 100;
        if (name.Contains("arm64", StringComparison.OrdinalIgnoreCase) || name.Contains("x86", StringComparison.OrdinalIgnoreCase)) score -= 40;
        return score;
    }

    private static bool TryGetGitHubReleaseRepository(
        string? url,
        out string repository)
    {
        repository = string.Empty;
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) ||
            !IsGitHubHost(uri))
        {
            return false;
        }

        var parts = uri.AbsolutePath.Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length < 5 ||
            !parts[2].Equals("releases", StringComparison.OrdinalIgnoreCase) ||
            !parts[3].Equals("download", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        repository = parts[0] + "/" + parts[1];
        return true;
    }

    private static string SanitizeFileName(string fileName)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars()) fileName = fileName.Replace(invalid, '_');
        return fileName;
    }

    public async Task InstallHorizonCoreEngineAsync(
        string gamePath,
        string? targetGameVersion = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            throw new InvalidOperationException("Set the The Long Drive game directory first.");

        var version = string.IsNullOrWhiteSpace(targetGameVersion)
            ? AppConfig.CurrentTestBuild
            : targetGameVersion;

        await EnsureBepInExInstallationAsync(
            gamePath,
            availableMods: null,
            version,
            ct);
        await DeployHorizonCoreAsync(gamePath, ct, version);
        EnsureBepInExConfiguration(gamePath);
    }

    private static void VerifyHorizonLaunchDeployment(string gamePath, bool requireCompanion)
    {
        var runtimeSource = FindLauncherFile(
            "HorizonCore/HorizonCore.Runtime.dll",
            "HorizonCore/HorizonCore.Runtime/HorizonCore.Runtime.dll",
            "Runtime/HorizonCore.Runtime.dll",
            "Plugins/HorizonCore.Runtime.dll",
            "BepInEx/plugins/HorizonCore.Runtime.dll",
            "BepInEx/plugins/HorizonLoader/HorizonCore.Runtime.dll",
            "HorizonCore.Runtime.dll");

        if (!string.IsNullOrWhiteSpace(runtimeSource))
        {
            var runtimeTargets = new[]
            {
                Path.Combine(gamePath, "HorizonCore", "HorizonCore.Runtime.dll"),
                Path.Combine(gamePath, "BepInEx", "plugins", "HorizonLoader", "HorizonCore.Runtime.dll"),
                Path.Combine(gamePath, "BepInEx", "plugins", "HorizonCore.Runtime.dll")
            };

            if (!VerifyAnyMatchingTarget(runtimeSource, runtimeTargets, "HorizonCore.Runtime.dll"))
            {
                Trace.TraceWarning(
                    "HorizonLoader: no matching deployed HorizonCore.Runtime.dll was found; existing game copies were left intact.");
            }
        }
        else
        {
            Trace.TraceWarning(
                "HorizonLoader: no bundled HorizonCore.Runtime.dll source was found beside the launcher.");
        }

        if (!requireCompanion)
            return;

        var companionSource = FindLauncherFile(
            "HorizonInGameMenu.dll",
            "Runtime/HorizonInGameMenu.dll",
            "Plugins/HorizonInGameMenu.dll",
            "BepInEx/plugins/HorizonInGameMenu.dll",
            "BepInEx/plugins/HorizonLoader/HorizonInGameMenu.dll");

        if (!string.IsNullOrWhiteSpace(companionSource))
        {
            var companionTargets = new[]
            {
                Path.Combine(gamePath, "BepInEx", "plugins", "HorizonLoader", "HorizonInGameMenu.dll"),
                Path.Combine(gamePath, "BepInEx", "plugins", "HorizonInGameMenu.dll")
            };

            if (!VerifyAnyMatchingTarget(companionSource, companionTargets, "HorizonInGameMenu.dll"))
            {
                Trace.TraceWarning(
                    "HorizonLoader: no matching deployed HorizonInGameMenu.dll was found; existing game copies were left intact.");
            }
        }
        else
        {
            Trace.TraceWarning(
                "HorizonLoader: no bundled HorizonInGameMenu.dll source was found beside the launcher.");
        }
    }

    private static bool VerifyAnyMatchingTarget(
        string source,
        IEnumerable<string> targets,
        string displayName)
    {
        var foundAny = false;
        var allTargetsMatch = true;

        foreach (var target in targets)
        {
            if (!File.Exists(target))
                continue;

            foundAny = true;
            try
            {
                if (FilesHaveSameSha256(source, target))
                    continue;

                allTargetsMatch = false;
                Trace.TraceWarning(
                    "HorizonLoader: deployed " + displayName +
                    " target differs from the launcher bundle (SHA-256 mismatch): '" + target + "'.");
            }
            catch (Exception ex)
            {
                allTargetsMatch = false;
                Trace.TraceWarning(
                    "HorizonLoader: could not hash " + displayName + " target '" + target + "': " + ex.Message);
            }
        }

        return foundAny && allTargetsMatch;
    }

    private static string? FindLauncherFile(params string[] relativePaths)
    {
        var baseDirectory = AppContext.BaseDirectory;
        foreach (var relativePath in relativePaths)
        {
            var candidate = Path.Combine(baseDirectory, relativePath);
            try
            {
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
            }
        }

        return null;
    }

    private static bool FilesHaveSameSha256(string source, string destination)
    {
        var sourceInfo = new FileInfo(source);
        var destinationInfo = new FileInfo(destination);
        if (!sourceInfo.Exists || !destinationInfo.Exists ||
            sourceInfo.Length != destinationInfo.Length)
        {
            return false;
        }

        byte[] sourceHash;
        byte[] destinationHash;
        using (var sha256 = SHA256.Create())
        using (var sourceStream = File.OpenRead(source))
            sourceHash = sha256.ComputeHash(sourceStream);

        using (var sha256 = SHA256.Create())
        using (var destinationStream = File.OpenRead(destination))
            destinationHash = sha256.ComputeHash(destinationStream);

        return sourceHash.AsSpan().SequenceEqual(destinationHash);
    }

    public async Task DeployHorizonCoreAsync(
        string gamePath,
        CancellationToken ct = default,
        string? targetGameVersion = null)
    {
        await _horizonCoreInstallGate.WaitAsync(ct);
        try
        {
            if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
                throw new InvalidOperationException("The game directory is not configured.");

            var preloaderSource = FindLauncherFile(
                "HorizonCore/HorizonCore.Preloader.dll",
                "HorizonCore/HorizonCore.Preloader/HorizonCore.Preloader.dll",
                "Runtime/HorizonCore.Preloader.dll",
                "Plugins/HorizonCore.Preloader.dll",
                "BepInEx/plugins/HorizonCore.Preloader.dll",
                "BepInEx/plugins/HorizonLoader/HorizonCore.Preloader.dll",
                "HorizonCore.Preloader.dll");

            var runtimeSource = FindLauncherFile(
                "HorizonCore/HorizonCore.Runtime.dll",
                "HorizonCore/HorizonCore.Runtime/HorizonCore.Runtime.dll",
                "Runtime/HorizonCore.Runtime.dll",
                "Plugins/HorizonCore.Runtime.dll",
                "BepInEx/plugins/HorizonCore.Runtime.dll",
                "BepInEx/plugins/HorizonLoader/HorizonCore.Runtime.dll",
                "HorizonCore.Runtime.dll");

            var targetRoot = Path.Combine(gamePath, "HorizonCore");
            Directory.CreateDirectory(targetRoot);
            Directory.CreateDirectory(Path.Combine(gamePath, "HorizonMods", "plugins"));
            Directory.CreateDirectory(Path.Combine(gamePath, "HorizonMods", "assets"));

            var preloaderTarget = Path.Combine(
                gamePath,
                "BepInEx",
                "patchers",
                "HorizonCore.Preloader.dll");
            var stalePreloaderTarget = Path.Combine(targetRoot, "HorizonCore.Preloader.dll");
            var runtimeTarget = Path.Combine(targetRoot, "HorizonCore.Runtime.dll");
            var legacyTarget =
                AppConfig.IsLegacyGameVersion(targetGameVersion) ||
                AppConfig.IsLegacyGameVersion(DetectInstalledGameBranch(gamePath));

            if (!string.IsNullOrWhiteSpace(preloaderSource))
            {
                await CopyFileAtomicallyAsync(preloaderSource, preloaderTarget, ct);
                try
                {
                    if (File.Exists(stalePreloaderTarget))
                        File.Delete(stalePreloaderTarget);
                }
                catch
                {
                    Trace.TraceWarning(
                        "HorizonLoader: could not remove stale HorizonCore/HorizonCore.Preloader.dll.");
                }
            }
            else if (!File.Exists(preloaderTarget))
            {
                throw new FileNotFoundException(
                    "HorizonCore.Preloader.dll was not found beside HorizonLoader.exe or in a supported runtime/plugin folder.");
            }
            else
            {
                Trace.TraceWarning(
                    "HorizonLoader: bundled HorizonCore.Preloader.dll source is unavailable; keeping the existing BepInEx patcher.");
            }

            if (!string.IsNullOrWhiteSpace(runtimeSource))
            {
                await CopyFileAtomicallyAsync(runtimeSource, runtimeTarget, ct);

                // Keep a compatibility mirror in BepInEx/plugins/HorizonLoader.
                // The primary runtime remains under HorizonCore; the mirror is
                // used by older launcher layouts and by diagnostics/updaters.
                var pluginRuntimeTarget = Path.Combine(
                    gamePath,
                    "BepInEx",
                    "plugins",
                    "HorizonLoader",
                    "HorizonCore.Runtime.dll");
                try
                {
                    await CopyFileAtomicallyAsync(runtimeSource, pluginRuntimeTarget, ct);
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning(
                        "HorizonLoader: could not refresh the compatibility runtime mirror '" +
                        pluginRuntimeTarget + "'; keeping the primary HorizonCore copy. " + ex.Message);
                }

                // Refresh older flat BepInEx/plugins layouts only when such a copy already exists.
                var legacyPluginRuntimeTarget = Path.Combine(
                    gamePath,
                    "BepInEx",
                    "plugins",
                    "HorizonCore.Runtime.dll");
                if (File.Exists(legacyPluginRuntimeTarget))
                    await CopyFileAtomicallyAsync(runtimeSource, legacyPluginRuntimeTarget, ct);
            }
            else if (!File.Exists(runtimeTarget))
            {
                throw new FileNotFoundException(
                    "HorizonCore.Runtime.dll was not found beside HorizonLoader.exe or in a supported runtime/plugin folder.");
            }
            else
            {
                Trace.TraceWarning(
                    "HorizonLoader: bundled HorizonCore.Runtime.dll source is unavailable; keeping the existing game copy.");
            }

            if (legacyTarget)
                await DeployLegacyTldLoaderPayloadAsync(gamePath, ct);

            EnsureHorizonCoreDoorstopConfig(gamePath);
        }
        finally
        {
            _horizonCoreInstallGate.Release();
        }
    }

    private static async Task CopyFileAtomicallyAsync(
        string source,
        string destination,
        CancellationToken ct)
    {
        if (FilesHaveSameSha256(source, destination))
        {
            Trace.TraceInformation(
                "HorizonLoader: keeping existing '" + destination + "' because it already matches the bundled DLL.");
            return;
        }

        var destinationDirectory = Path.GetDirectoryName(destination);
        if (string.IsNullOrWhiteSpace(destinationDirectory))
            throw new InvalidOperationException("Destination directory is invalid.");

        Directory.CreateDirectory(destinationDirectory);

        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var input = new FileStream(
                source,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                65536,
                useAsync: true))
            await using (var output = new FileStream(
                temporary,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                65536,
                useAsync: true))
            {
                await input.CopyToAsync(output, 65536, ct);
                await output.FlushAsync(ct);
            }

            ct.ThrowIfCancellationRequested();

            try
            {
                File.Move(temporary, destination, true);
            }
            catch (IOException ex) when (File.Exists(destination))
            {
                Trace.TraceWarning(
                    "HorizonLoader: could not replace locked DLL '" + destination +
                    "'; keeping the existing working copy and continuing. " + ex.Message);
            }
            catch (UnauthorizedAccessException ex) when (File.Exists(destination))
            {
                Trace.TraceWarning(
                    "HorizonLoader: access to DLL '" + destination +
                    "' is currently blocked; keeping the existing working copy and continuing. " + ex.Message);
            }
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

    private static void EnsureHorizonCoreDoorstopConfig(string gamePath)
    {
        LauncherService.EnsureBepInExDoorstopConfig(gamePath);
    }

    public async Task InstallCompanionAsync(string gamePath, CancellationToken ct = default)
    {
        await _companionInstallGate.WaitAsync(ct);
        try
        {
            if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
                throw new InvalidOperationException("The game directory is not configured.");

            var source = FindLauncherFile(
                "HorizonInGameMenu.dll",
                "Runtime/HorizonInGameMenu.dll",
                "Plugins/HorizonInGameMenu.dll",
                "BepInEx/plugins/HorizonInGameMenu.dll",
                "BepInEx/plugins/HorizonLoader/HorizonInGameMenu.dll");

            if (string.IsNullOrWhiteSpace(source))
            {
                var existingCanonical = Path.Combine(
                    gamePath,
                    "BepInEx",
                    "plugins",
                    "HorizonLoader",
                    "HorizonInGameMenu.dll");
                var existingLegacy = Path.Combine(
                    gamePath,
                    "BepInEx",
                    "plugins",
                    "HorizonInGameMenu.dll");

                if (!File.Exists(existingCanonical) && !File.Exists(existingLegacy))
                {
                    throw new FileNotFoundException(
                        "HorizonInGameMenu.dll was not found beside HorizonLoader.exe or in a supported runtime/plugin folder.");
                }

                Trace.TraceWarning(
                    "HorizonLoader: bundled HorizonInGameMenu.dll source is unavailable; keeping the existing game copy.");
                return;
            }

            EnsureBepInExConfiguration(gamePath);

            var targetDir = Path.Combine(gamePath, "BepInEx", "plugins", "HorizonLoader");
            Directory.CreateDirectory(targetDir);

            var destination = Path.Combine(targetDir, "HorizonInGameMenu.dll");
            await CopyFileAtomicallyAsync(source, destination, ct);

            // Some older installs kept the companion directly under BepInEx/plugins.
            // Refresh that copy only when it already exists; do not create duplicate
            // plugin entries on clean installations.
            var legacyDestination = Path.Combine(
                gamePath,
                "BepInEx",
                "plugins",
                "HorizonInGameMenu.dll");
            if (File.Exists(legacyDestination) &&
                !string.Equals(legacyDestination, destination, StringComparison.OrdinalIgnoreCase))
            {
                await CopyFileAtomicallyAsync(source, legacyDestination, ct);
            }
        }
        finally
        {
            _companionInstallGate.Release();
        }
    }

    public bool EnsureBepInExConfiguration(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return false;

        try
        {
            return EnsureBepInExConfigurationFile(gamePath);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("HorizonLoader: could not enforce BepInEx.cfg settings: " + ex.Message);
            return false;
        }
    }

    private static bool EnsureBepInExConfigurationFile(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            return false;

        var configDirectory = Path.Combine(gamePath, "BepInEx", "config");
        Directory.CreateDirectory(configDirectory);

        var configPath = Path.Combine(configDirectory, "BepInEx.cfg");
        var lines = File.Exists(configPath)
            ? File.ReadAllLines(configPath).ToList()
            : new List<string>();

        EnsureBepInExConfigSetting(
            lines,
            "[Chainloader]",
            "HideManagerGameObject",
            "false");

        EnsureBepInExConfigSetting(
            lines,
            "[Logging.Disk]",
            "Enabled",
            "true");

        EnsureBepInExConfigSetting(
            lines,
            "[Logging.Disk]",
            "LogLevels",
            "Fatal, Error, Warning, Message, Info");

        File.WriteAllLines(configPath, lines);
        return true;
    }

    private static void EnsureBepInExConfigSetting(
        List<string> lines,
        string sectionName,
        string settingName,
        string value)
    {
        var sectionStart = lines.FindIndex(line =>
            string.Equals(line.Trim(), sectionName, StringComparison.OrdinalIgnoreCase));

        if (sectionStart < 0)
        {
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                lines.Add(string.Empty);

            lines.Add(sectionName);
            lines.Add(settingName + " = " + value);
            return;
        }

        var sectionEnd = lines.Count;
        for (var i = sectionStart + 1; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith("[", StringComparison.Ordinal) &&
                trimmed.EndsWith("]", StringComparison.Ordinal))
            {
                sectionEnd = i;
                break;
            }
        }

        for (var i = sectionStart + 1; i < sectionEnd; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith(settingName, StringComparison.OrdinalIgnoreCase) &&
                (trimmed.Length == settingName.Length ||
                 char.IsWhiteSpace(trimmed[settingName.Length]) ||
                 trimmed[settingName.Length] == '='))
            {
                lines[i] = settingName + " = " + value;
                return;
            }
        }

        lines.Insert(sectionEnd, settingName + " = " + value);
    }

    public async Task RemoveCompanionAsync(string gamePath, CancellationToken ct = default)
    {
        await _companionInstallGate.WaitAsync(ct);
        try
        {
            await Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(gamePath))
                    return;

                var target = Path.Combine(gamePath, "BepInEx", "plugins", "HorizonLoader", "HorizonInGameMenu.dll");
                if (File.Exists(target))
                    File.Delete(target);
            }, ct);
        }
        finally
        {
            _companionInstallGate.Release();
        }
    }

    private sealed class GitHubReadmeResponse
    {
        [JsonPropertyName("content")] public string? Content { get; set; }
        [JsonPropertyName("encoding")] public string? Encoding { get; set; }
    }
    public async Task<string> GetModReadmeTextAsync(ModItem mod, CancellationToken ct = default, bool translateToUkrainian = false)
    {
        if (mod is null) return string.Empty;
        if (IsNexusModsUrl(mod.SourceUrl))
        {
            var nexus = await GetNexusModMetadataAsync(mod, ct);
            return translateToUkrainian && !string.IsNullOrWhiteSpace(nexus.Description)
                ? await TranslateToUkrainianAsync(nexus.Description, ct)
                : nexus.Description;
        }

        var repository = TryGetGitHubRepository(mod.SourceUrl, mod.Id);
        if (repository is null) return string.Empty;
        try
        {
            var markdown = await GetGitHubReadmeMarkdownAsync(repository, ct);
            var cleaned = CleanReadmeMarkdown(markdown);
            return translateToUkrainian ? await TranslateToUkrainianAsync(cleaned, ct) : cleaned;
        }
        catch (OperationCanceledException) { throw; }
        catch { return string.Empty; }
    }

    public async Task<string> TranslateToUkrainianAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        lock (_translationCache)
        {
            if (_translationCache.TryGetValue(text, out var cached))
                return cached;
        }

        try
        {
            var endpoint = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=uk&dt=t&q=" +
                           Uri.EscapeDataString(text);
            using var response = await Http.GetAsync(endpoint, HttpCompletionOption.ResponseContentRead, ct)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            var translated = new StringBuilder();

            if (document.RootElement.ValueKind == JsonValueKind.Array &&
                document.RootElement.GetArrayLength() > 0 &&
                document.RootElement[0].ValueKind == JsonValueKind.Array)
            {
                foreach (var part in document.RootElement[0].EnumerateArray())
                {
                    if (part.ValueKind == JsonValueKind.Array && part.GetArrayLength() > 0)
                        translated.Append(part[0].GetString());
                }
            }

            var result = translated.ToString().Trim();
            if (string.IsNullOrWhiteSpace(result))
                return text;

            lock (_translationCache)
                _translationCache[text] = result;

            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return text;
        }
    }

    private static string CleanReadmeMarkdown(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;
        var text = markdown.Replace("\r\n", "\n").Replace("\r", "\n");
        text = Regex.Replace(text, @"<!--.*?-->", string.Empty, RegexOptions.Singleline);
        text = Regex.Replace(text, @"```[\s\S]*?```", string.Empty);
        text = Regex.Replace(text, @"<img\b[^>]*>", string.Empty, RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<[^>]+>", string.Empty);
        text = Regex.Replace(text, @"!\[([^\]]*)\]\([^\)]*\)", "$1");
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^\)]+\)", "$1");
        text = Regex.Replace(text, @"^\s{0,3}#{1,6}\s*", string.Empty, RegexOptions.Multiline);
        text = Regex.Replace(text, @"^\s*>\s?", string.Empty, RegexOptions.Multiline);
        text = Regex.Replace(text, @"^\s*[-*+]\s+", "• ", RegexOptions.Multiline);
        text = Regex.Replace(text, @"^\s*\d+[.)]\s+", "• ", RegexOptions.Multiline);
        text = Regex.Replace(text, @"[*_~`]", string.Empty);
        text = Regex.Replace(text, @"\s+\n", "\n");
        text = Regex.Replace(text, @"\n{3,}", "\n\n");
        return text.Trim();
    }

    private sealed class CatalogCacheV2
    {
        public CatalogCacheV2() { }

        [JsonPropertyName("fetched_at_utc")] public DateTimeOffset FetchedAtUtc { get; set; }
        [JsonPropertyName("items")] public List<ModItem> Items { get; set; } = [];
    }

    private sealed class CommunityTldJsonCache
    {
        public CommunityTldJsonCache() { }

        [JsonPropertyName("fetched_at_utc")] public DateTimeOffset FetchedAtUtc { get; set; }
        [JsonPropertyName("mods")] public List<ModItem> Mods { get; set; } = [];
    }

    private sealed class TldModLoaderRegistryCache
    {
        public TldModLoaderRegistryCache() { }

        [JsonPropertyName("fetched_at_utc")] public DateTimeOffset FetchedAtUtc { get; set; }
        [JsonPropertyName("mods")] public List<ModItem> Mods { get; set; } = [];
    }
    private sealed class GitHubDiscoveryCache
    {
        public GitHubDiscoveryCache() { }

        [JsonPropertyName("fetched_at_utc")] public DateTimeOffset FetchedAtUtc { get; set; }
        [JsonPropertyName("repositories")] public List<GitHubRepository> Repositories { get; set; } = [];
    }
    private sealed class GitHubSearchResponse { [JsonPropertyName("items")] public List<GitHubRepository> Items { get; set; } = []; }
    private sealed class GitHubCodeSearchResponse
    {
        [JsonPropertyName("items")] public List<GitHubCodeSearchItem> Items { get; set; } = [];
    }
    private sealed class GitHubCodeSearchItem
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;
        [JsonPropertyName("repository")] public GitHubRepository? Repository { get; set; }
    }
    private sealed class GitHubRepository
    {
        public GitHubRepository() { }

        [JsonPropertyName("full_name")] public string? FullName { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
        [JsonPropertyName("html_url")] public string? HtmlUrl { get; set; }
        [JsonPropertyName("avatar_url")] public string? AvatarUrl { get; set; }
        [JsonPropertyName("stargazers_count")] public int StargazersCount { get; set; }
        [JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; set; }
        [JsonPropertyName("pushed_at")] public DateTimeOffset? PushedAt { get; set; }
        [JsonPropertyName("default_branch")] public string? DefaultBranch { get; set; }
        [JsonPropertyName("topics")] public List<string> Topics { get; set; } = [];
        [JsonPropertyName("owner")] public GitHubOwner? Owner { get; set; }
    }
    private sealed class GitHubOwner
    {
        public GitHubOwner() { }
        [JsonPropertyName("login")] public string? Login { get; set; }
    }
    private sealed class GitHubRelease
    {
        [JsonPropertyName("tag_name")] public string? TagName { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("body")] public string? Body { get; set; }
        [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; set; }
        [JsonPropertyName("published_at")] public DateTimeOffset? PublishedAt { get; set; }
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
        [JsonPropertyName("assets")] public List<GitHubAsset> Assets { get; set; } = [];
    }
    private sealed class GitHubTreeResponse { [JsonPropertyName("tree")] public List<GitHubTreeItem> Tree { get; set; } = []; }
    private sealed class GitHubTreeItem
    {
        [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;
        [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
    }
    private sealed class GitHubAsset
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; set; }
        [JsonPropertyName("digest")] public string? Digest { get; set; }
    }
    private const string FallbackCatalog = """
[
  {
    "id": "busgut",
    "name": "BusGut",
    "version": "0.2.0",
    "author": "TLD-RevaMP",
    "description": "Turns the buses into useful cargo space while keeping the driver area intact.",
    "category": "Vehicles",
    "imageUrl": "",
    "downloadUrl": "https://github.com/TLD-RevaMP/TLD-Mods/releases/download/busgut-v0.2.0/BusGut-0.2.0.zip",
    "sourceUrl": "https://github.com/TLD-RevaMP/TLD-Mods/releases/tag/busgut-v0.2.0",
    "fileName": "BusGut-0.2.0.zip",
    "installPath": "",
    "installMode": "GameRoot",
    "supportedGameVersion": "V2024.11.26b_test",
    "fileSize": 0,
    "isVerifiedCompatibility": true
  },
  {
    "id": "mount-anything",
    "name": "MountAnything",
    "version": "0.2.2",
    "author": "TLD-RevaMP",
    "description": "Mount held items anywhere with a placement preview for precise builds.",
    "category": "Gameplay",
    "imageUrl": "",
    "downloadUrl": "https://github.com/TLD-RevaMP/TLD-Mods/releases/download/mountanything-v0.2.2/MountAnything-0.2.2.zip",
    "sourceUrl": "https://github.com/TLD-RevaMP/TLD-Mods/releases/tag/mountanything-v0.2.2",
    "fileName": "MountAnything-0.2.2.zip",
    "installPath": "",
    "installMode": "GameRoot",
    "supportedGameVersion": "V2024.11.26b_test",
    "fileSize": 0,
    "isVerifiedCompatibility": true
  },
  {
    "id": "rossa88",
    "name": "Rossa88",
    "version": "0.2.0",
    "author": "TLD-RevaMP",
    "description": "A late-80s mid-engined sports car with pop-up lights, built on the game's Car07.",
    "category": "Vehicles",
    "imageUrl": "",
    "downloadUrl": "https://github.com/TLD-RevaMP/TLD-Mods/releases/download/rossa88-v0.2.0/Rossa88-0.2.0.zip",
    "sourceUrl": "https://github.com/TLD-RevaMP/TLD-Mods/releases/tag/rossa88-v0.2.0",
    "fileName": "Rossa88-0.2.0.zip",
    "installPath": "",
    "installMode": "GameRoot",
    "supportedGameVersion": "V2024.11.26b_test",
    "fileSize": 0,
    "isVerifiedCompatibility": true
  },
  {
    "id": "terrain-choice",
    "name": "TerrainChoice",
    "version": "0.4.1",
    "author": "TLD-RevaMP",
    "description": "Choose crossroads, main road only or the old 2023 terrain for a new game.",
    "category": "Graphics",
    "imageUrl": "",
    "downloadUrl": "https://github.com/TLD-RevaMP/TLD-Mods/releases/download/terrainchoice-v0.4.1/TerrainChoice-0.4.1.zip",
    "sourceUrl": "https://github.com/TLD-RevaMP/TLD-Mods/releases/tag/terrainchoice-v0.4.1",
    "fileName": "TerrainChoice-0.4.1.zip",
    "installPath": "",
    "installMode": "GameRoot",
    "supportedGameVersion": "V2024.11.26b_test",
    "fileSize": 0,
    "isVerifiedCompatibility": true
  },
  {
    "id": "roadworthy",
    "name": "Roadworthy",
    "version": "0.3.0",
    "author": "jaylikesbunda",
    "description": "Multiplayer, performance and stability patch specifically built for game build 2024.11.26b_test.",
    "category": "Optimization",
    "imageUrl": "",
    "downloadUrl": "https://github.com/jaylikesbunda/TheLongDrive-Roadworthy/releases/latest",
    "sourceUrl": "https://github.com/jaylikesbunda/TheLongDrive-Roadworthy/releases/latest",
    "fileName": "TheLongDrive-Roadworthy.zip",
    "installPath": "",
    "installMode": "GameRoot",
    "supportedGameVersion": "V2024.11.26b_test",
    "fileSize": 0,
    "isVerifiedCompatibility": true
  },
  {
    "id": "legacy-world-map",
    "name": "World Map (Legacy)",
    "version": "0.2.2",
    "author": "Normal99",
    "description": "Carryable world map for the older 2023 branch. Kept separated to protect the 2024 test build.",
    "category": "Gameplay",
    "imageUrl": "",
    "downloadUrl": "https://github.com/Normal99/TLD-WorldMap/releases/latest",
    "sourceUrl": "https://github.com/Normal99/TLD-WorldMap/releases/latest",
    "fileName": "WorldMap.zip",
    "installPath": "BepInEx/plugins/WorldMap/WorldMap.dll",
    "installMode": "Plugin",
    "supportedGameVersion": "2023 Legacy",
    "fileSize": 0,
    "isVerifiedCompatibility": false
  },
  {
    "id": "tld-revamp",
    "name": "TLD RevaMP Core",
    "version": "latest",
    "author": "Normal99",
    "description": "Open-source BepInEx-based TLD core/multiplayer project for the beta branch.",
    "category": "Core Loader",
    "imageUrl": "",
    "downloadUrl": "https://github.com/Normal99/TLD-RevaMP/releases/latest",
    "sourceUrl": "https://github.com/Normal99/TLD-RevaMP/releases/latest",
    "fileName": "TLD-RevaMP.zip",
    "installPath": "",
    "installMode": "GameRoot",
    "supportedGameVersion": "V2024.11.26b_test",
    "fileSize": 0,
    "isVerifiedCompatibility": true
  }
]
""";
    private static string ClassifyGitHubGameVersion(GitHubRepository repo, string evidence)
    {
        var normalized = evidence ?? string.Empty;
        var modernMarker =
            normalized.Contains("beta", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("2024", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("2025", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("2026", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("v2024", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("bepinex", StringComparison.OrdinalIgnoreCase);

        if (modernMarker ||
            repo.PushedAt >= new DateTimeOffset(2024, 11, 1, 0, 0, 0, TimeSpan.Zero))
            return AppConfig.CurrentTestBuild;

        return AppConfig.LegacyBuild;
    }

    private static void ClearGameTemporaryLogs(string gamePath)
    {
        try
        {
            var candidates = new[]
            {
                Path.Combine(gamePath, "BepInEx", "LogOutput.log"),
                Path.Combine(gamePath, "Player.log"),
                Path.Combine(gamePath, "output_log.txt")
            };

            foreach (var file in candidates)
            {
                try { if (File.Exists(file)) File.Delete(file); } catch { }
            }

            // Unity cache cleanup is intentionally conservative.
            var temp = Path.Combine(gamePath, "BepInEx", "cache");
            if (Directory.Exists(temp))
            {
                foreach (var file in Directory.EnumerateFiles(temp, "*", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-2))
                            File.Delete(file);
                    }
                    catch { }
                }
            }
        }
        catch { }
    }


}