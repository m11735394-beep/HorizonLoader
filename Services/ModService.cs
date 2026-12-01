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
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader/1.0");
        return client;
    }

    public async Task<AppConfig> LoadConfigAsync()
    {
        Directory.CreateDirectory(AppConfig.AppDirectory);
        if (!File.Exists(AppConfig.ConfigPath))
            return new AppConfig { ModsPath = GetDefaultModsPath() };

        await using var stream = new FileStream(AppConfig.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read, 40960, true);
        var config = await JsonSerializer.DeserializeAsync<AppConfig>(stream, JsonOptions) ?? new AppConfig();
        if (string.IsNullOrWhiteSpace(config.ModsPath)) config.ModsPath = GetDefaultModsPath();
        return config;
    }

    public async Task SaveConfigAsync(AppConfig config)
    {
        Directory.CreateDirectory(AppConfig.AppDirectory);
        await using var stream = new FileStream(AppConfig.ConfigPath, FileMode.Create, FileAccess.Write, FileShare.None, 40960, true);
        await JsonSerializer.SerializeAsync(stream, config, JsonOptions);
    }

    public async Task<IReadOnlyList<ModItem>> LoadCatalogAsync(AppConfig config, CancellationToken ct = default)
    {
        if (config.UseOnlineCatalog && Uri.TryCreate(config.CatalogUrl, UriKind.Absolute, out _))
        {
            try
            {
                var json = await Http.GetStringAsync(config.CatalogUrl, ct);
                return JsonSerializer.Deserialize<List<ModItem>>(json, JsonOptions) ?? [];
            }
            catch { }
        }

        return JsonSerializer.Deserialize<List<ModItem>>(FallbackCatalog, JsonOptions) ?? [];
    }

    public async Task RefreshInstallationStateAsync(IEnumerable<ModItem> mods, string modsPath, CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            Directory.CreateDirectory(modsPath);
            var files = Directory.EnumerateFiles(modsPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var mod in mods)
            {
                ct.ThrowIfCancellationRequested();
                var enabled = Path.Combine(modsPath, mod.FileName);
                var disabled = enabled + ".disabled";
                mod.IsInstalled = files.Contains(enabled) || files.Contains(disabled);
                mod.IsEnabled = files.Contains(enabled);
            }
        }, ct);
    }

    public async Task DownloadModAsync(ModItem mod, string modsPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(mod.DownloadUrl) || string.IsNullOrWhiteSpace(mod.FileName))
            throw new InvalidOperationException($"Мод \"{mod.Name}\" не має коректного URL або імені файлу.");

        Directory.CreateDirectory(modsPath);
        mod.IsDownloading = true;
        mod.DownloadProgress = 0;

        try
        {
            using var response = await Http.GetAsync(mod.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength ?? mod.FileSize;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            var temp = Path.Combine(Path.GetTempPath(), $"HorizonLoader_{Guid.NewGuid():N}.download");

            try
            {
                await using (var destination = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                {
                    var buffer = new byte[131072];
                    long current = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        await destination.WriteAsync(buffer.AsMemory(0, read), ct);
                        current += read;
                        mod.SetDownloadProgress(current, total);
                    }
                }

                var destinationPath = GetSafeModPath(modsPath, mod.FileName);
                if (Path.GetExtension(temp).Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
                    mod.DownloadUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    await ExtractZipAsync(temp, modsPath, ct);
                }
                else
                {
                    File.Move(temp, destinationPath, true);
                }

                mod.IsInstalled = true;
                mod.IsEnabled = true;
                mod.DownloadProgress = 100;
            }
            finally
            {
                try { File.Delete(temp); } catch { }
            }
        }
        finally
        {
            mod.IsDownloading = false;
        }
    }

    private static async Task ExtractZipAsync(string archivePath, string modsPath, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            var root = Path.GetFullPath(modsPath);
            using var archive = ZipFile.OpenRead(archivePath);
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!target.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("ZIP містить небезпечний шлях.");

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, true);
            }
        }, ct);
    }

    public async Task RemoveModAsync(ModItem mod, string modsPath, CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            foreach (var path in new[]
            {
                GetSafeModPath(modsPath, mod.FileName),
                GetSafeModPath(modsPath, mod.FileName + ".disabled")
            })
            {
                if (File.Exists(path)) File.Delete(path);
            }
            mod.IsInstalled = false;
            mod.IsEnabled = false;
        }, ct);
    }

    public async Task SetModEnabledAsync(ModItem mod, string modsPath, bool enabled, CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            var active = GetSafeModPath(modsPath, mod.FileName);
            var disabled = GetSafeModPath(modsPath, mod.FileName + ".disabled");

            if (enabled && File.Exists(disabled)) File.Move(disabled, active, true);
            else if (!enabled && File.Exists(active)) File.Move(active, disabled, true);

            mod.IsEnabled = enabled;
        }, ct);
    }

    public Task OpenModsFolderAsync(string modsPath)
    {
        Directory.CreateDirectory(modsPath);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{modsPath}\"") { UseShellExecute = true });
        return Task.CompletedTask;
    }

    public Task LaunchGameAsync()
    {
        Process.Start(new ProcessStartInfo("steam://run/1017180") { UseShellExecute = true });
        return Task.CompletedTask;
    }

    public static string GetDefaultModsPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TheLongDrive", "Mods");

    private static string GetSafeModPath(string root, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) throw new ArgumentException("Порожнє ім'я файлу.", nameof(fileName));
        var fullRoot = Path.GetFullPath(root);
        var full = Path.GetFullPath(Path.Combine(fullRoot, fileName));
        if (!full.StartsWith(fullRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Некоректний шлях до моду.");
        return full;
    }

    private const string FallbackCatalog = """
[
  {
    "id": "example-mod",
    "name": "Example Mod",
    "version": "1.0.0",
    "author": "HorizonLoader",
    "description": "Демонстраційний запис каталогу. Замініть його власним catalog.json.",
    "category": "Example",
    "imageUrl": "",
    "downloadUrl": "",
    "fileName": "ExampleMod.dll",
    "fileSize": 0
  }
]
""";
}
