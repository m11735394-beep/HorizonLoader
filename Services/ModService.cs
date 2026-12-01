using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed class ModService
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader/2.0");
        return client;
    }

    public async Task<AppConfig> LoadConfigAsync()
    {
        Directory.CreateDirectory(AppConfig.AppDirectory);
        if (!File.Exists(AppConfig.ConfigPath))
            return CreateDefaultConfig();

        await using var stream = new FileStream(AppConfig.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read, 40960, true);
        var config = await JsonSerializer.DeserializeAsync<AppConfig>(stream, JsonOptions) ?? CreateDefaultConfig();

        if (string.IsNullOrWhiteSpace(config.ModsPath))
            config.ModsPath = ResolveModsPath(config.GamePath);

        if (string.IsNullOrWhiteSpace(config.GamePath))
            config.GamePath = FindGamePath();

        return config;
    }

    public async Task SaveConfigAsync(AppConfig config)
    {
        Directory.CreateDirectory(AppConfig.AppDirectory);
        await using var stream = new FileStream(AppConfig.ConfigPath, FileMode.Create, FileAccess.Write, FileShare.None, 40960, true);
        await JsonSerializer.SerializeAsync(stream, config, JsonOptions);
    }

    public async Task<IReadOnlyList<ModItem>> LoadCatalogAsync(
        AppConfig config,
        CancellationToken ct = default)
    {
        if (config.UseOnlineCatalog &&
            Uri.TryCreate(config.CatalogUrl, UriKind.Absolute, out _))
        {
            try
            {
                var json = await Http.GetStringAsync(config.CatalogUrl, ct);
                return JsonSerializer.Deserialize<List<ModItem>>(json, JsonOptions) ?? [];
            }
            catch
            {
            }
        }

        return JsonSerializer.Deserialize<List<ModItem>>(
                   FallbackCatalog,
                   JsonOptions) ?? [];
    }

    public async Task RefreshInstallationStateAsync(
        IEnumerable<ModItem> mods,
        string modsPath,
        CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            Directory.CreateDirectory(modsPath);

            var files = Directory
                .EnumerateFiles(
                    modsPath,
                    "*",
                    SearchOption.AllDirectories)
                .Select(Path.GetFileName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var mod in mods)
            {
                ct.ThrowIfCancellationRequested();

                mod.IsInstalled =
                    files.Contains(mod.FileName) ||
                    files.Contains(mod.FileName + ".disabled");

                mod.IsEnabled =
                    files.Contains(mod.FileName);
            }
        }, ct);
    }

    public async Task DownloadModAsync(
        ModItem mod,
        string modsPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(mod.DownloadUrl))
            throw new InvalidOperationException(
                $"Mod \"{mod.Name}\" has no download URL.");

        Directory.CreateDirectory(modsPath);

        mod.IsDownloading = true;
        mod.DownloadProgress = 0;

        try
        {
            using var response = await Http.GetAsync(
                mod.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                ct);

            response.EnsureSuccessStatusCode();

            var total =
                response.Content.Headers.ContentLength ??
                mod.FileSize;

            await using var source =
                await response.Content.ReadAsStreamAsync(ct);

            var temp = Path.Combine(
                Path.GetTempPath(),
                $"HorizonLoader_{Guid.NewGuid():N}.download");

            var stopwatch = Stopwatch.StartNew();

            try
            {
                await using (var destination = new FileStream(
                    temp,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    131072,
                    true))
                {
                    var buffer = new byte[131072];
                    long current = 0;
                    int read;

                    while ((read = await source.ReadAsync(
                               buffer,
                               ct)) > 0)
                    {
                        await destination.WriteAsync(
                            buffer.AsMemory(0, read),
                            ct);

                        current += read;

                        var seconds = Math.Max(
                            stopwatch.Elapsed.TotalSeconds,
                            0.001);

                        mod.SetDownloadProgress(
                            current,
                            total,
                            current / seconds);
                    }
                }

                if (Path.GetExtension(mod.DownloadUrl)
                        .StartsWith(
                            ".zip",
                            StringComparison.OrdinalIgnoreCase) ||
                    Path.GetExtension(temp)
                        .Equals(
                            ".zip",
                            StringComparison.OrdinalIgnoreCase) ||
                    mod.FileName.EndsWith(
                        ".zip",
                        StringComparison.OrdinalIgnoreCase))
                {
                    await InstallArchiveAsync(
                        temp,
                        modsPath,
                        ct);
                }
                else
                {
                    File.Move(
                        temp,
                        GetSafeModPath(
                            modsPath,
                            mod.FileName),
                        true);
                }

                mod.IsInstalled = true;
                mod.IsEnabled = true;
                mod.DownloadProgress = 100;
            }
            finally
            {
                try
                {
                    File.Delete(temp);
                }
                catch
                {
                }
            }
        }
        finally
        {
            mod.IsDownloading = false;
        }
    }

    private static async Task InstallArchiveAsync(
        string archivePath,
        string modsPath,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            var root = Path.GetFullPath(modsPath);

            using var archive = ZipFile.OpenRead(archivePath);

            var entries = archive.Entries
                .Where(e => !string.IsNullOrEmpty(e.Name))
                .ToList();

            var hasKnownRoot = entries.Any(e =>
                e.FullName.StartsWith(
                    "Mods/",
                    StringComparison.OrdinalIgnoreCase) ||
                e.FullName.StartsWith(
                    "BepInEx/",
                    StringComparison.OrdinalIgnoreCase) ||
                e.FullName.StartsWith(
                    "Assets/",
                    StringComparison.OrdinalIgnoreCase));

            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();

                var relative = entry.FullName
                    .Replace(
                        '/',
                        Path.DirectorySeparatorChar)
                    .TrimStart(
                        Path.DirectorySeparatorChar);

                if (hasKnownRoot)
                {
                    var first = relative.Split(
                        Path.DirectorySeparatorChar,
                        2)[0];

                    if (first.Equals(
                            "Mods",
                            StringComparison.OrdinalIgnoreCase) ||
                        first.Equals(
                            "BepInEx",
                            StringComparison.OrdinalIgnoreCase) ||
                        first.Equals(
                            "Assets",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        relative = relative[
                            (first.Length + 1)..];
                    }
                }

                if (string.IsNullOrWhiteSpace(relative))
                    continue;

                var target = Path.GetFullPath(
                    Path.Combine(root, relative));

                if (!target.StartsWith(
                        root.TrimEnd(
                            Path.DirectorySeparatorChar) +
                        Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "Archive contains an unsafe path.");
                }

                Directory.CreateDirectory(
                    Path.GetDirectoryName(target)!);

                entry.ExtractToFile(
                    target,
                    true);
            }
        }, ct);
    }

    public async Task RemoveModAsync(
        ModItem mod,
        string modsPath,
        CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            foreach (var path in new[]
            {
                GetSafeModPath(
                    modsPath,
                    mod.FileName),

                GetSafeModPath(
                    modsPath,
                    mod.FileName + ".disabled")
            })
            {
                if (File.Exists(path))
                    File.Delete(path);
            }

            mod.IsInstalled = false;
            mod.IsEnabled = false;
        }, ct);
    }

    public async Task SetModEnabledAsync(
        ModItem mod,
        string modsPath,
        bool enabled,
        CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            var active = GetSafeModPath(
                modsPath,
                mod.FileName);

            var disabled = GetSafeModPath(
                modsPath,
                mod.FileName + ".disabled");

            if (enabled && File.Exists(disabled))
                File.Move(
                    disabled,
                    active,
                    true);
            else if (!enabled && File.Exists(active))
                File.Move(
                    active,
                    disabled,
                    true);

            mod.IsEnabled = enabled;
        }, ct);
    }

    public Task OpenModsFolderAsync(string modsPath)
    {
        Directory.CreateDirectory(modsPath);

        Process.Start(
            new ProcessStartInfo(
                "explorer.exe",
                $"\"{modsPath}\"")
            {
                UseShellExecute = true
            });

        return Task.CompletedTask;
    }

    public Task LaunchGameAsync()
    {
        Process.Start(
            new ProcessStartInfo(
                "steam://run/1017180")
            {
                UseShellExecute = true
            });

        return Task.CompletedTask;
    }

    public static string FindGamePath()
    {
        var candidates = new[]
        {
            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.ProgramFilesX86),
                "Steam",
                "steamapps",
                "common",
                "The Long Drive"),

            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.ProgramFiles),
                "Steam",
                "steamapps",
                "common",
                "The Long Drive")
        };

        return candidates.FirstOrDefault(
                   Directory.Exists)
               ?? string.Empty;
    }

    public static string ResolveModsPath(string gamePath) =>
        !string.IsNullOrWhiteSpace(gamePath)
            ? Path.Combine(gamePath, "Mods")
            : AppConfig.DocumentsModsPath;

    private static AppConfig CreateDefaultConfig()
    {
        var gamePath = FindGamePath();

        return new AppConfig
        {
            GamePath = gamePath,
            ModsPath = ResolveModsPath(gamePath)
        };
    }

    private static string GetSafeModPath(
        string root,
        string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException(
                "Empty file name.",
                nameof(fileName));

        var fullRoot = Path.GetFullPath(root);

        var full = Path.GetFullPath(
            Path.Combine(
                fullRoot,
                fileName));

        if (!full.StartsWith(
                fullRoot.TrimEnd(
                    Path.DirectorySeparatorChar) +
                Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Invalid mod path.");
        }

        return full;
    }

    private const string FallbackCatalog = """
[
  {"id":"roadtrip-essentials","name":"Roadtrip Essentials","version":"2.4.0","author":"Horizon Community","description":"A polished collection of quality-of-life tweaks for long drives and the 2024 beta branch.","category":"Gameplay","imageUrl":"","downloadUrl":"","fileName":"RoadtripEssentials.dll","fileSize":1843200},
  {"id":"turbo-optimization","name":"Turbo Optimization","version":"1.8.2","author":"Horizon Labs","description":"Lightweight performance helpers focused on reducing hitching while keeping the vanilla feel.","category":"Optimization","imageUrl":"","downloadUrl":"","fileName":"TurboOptimization.dll","fileSize":921600},
  {"id":"desert-visuals","name":"Desert Visuals","version":"3.1.0","author":"DustWorks","description":"Crisper desert lighting, improved sky colors and restrained post-processing for the latest branch.","category":"Graphics","imageUrl":"","downloadUrl":"","fileName":"DesertVisuals.dll","fileSize":7340032},
  {"id":"garage-machines","name":"Garage Machines","version":"1.5.1","author":"OpenRoads","description":"Adds a curated set of drivable vehicle variants and tuning parts designed for long trips.","category":"Vehicles","imageUrl":"","downloadUrl":"","fileName":"GarageMachines.dll","fileSize":5242880},
  {"id":"survival-plus","name":"Survival Plus","version":"2.0.3","author":"Northbound","description":"More meaningful survival systems, balanced loot and configurable difficulty for experienced drivers.","category":"Gameplay","imageUrl":"","downloadUrl":"","fileName":"SurvivalPlus.dll","fileSize":2457600}
]
""";
}
