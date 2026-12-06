using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed class IntegrityCheckService
{
    private const string LatestReleaseApi =
        "https://api.github.com/repos/m11735394-beep/HorizonLoader/releases/latest";
    private const string ReleaseAssetName = "HorizonLoader-win-x64.zip";
    private const long MaxReleaseBytes = 1024L * 1024L * 1024L;

    private static readonly HashSet<string> LegacyZipModsThatRequireExtractedDll =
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

    public sealed record IntegrityCheckItem(
        string Name,
        string StatusKind,
        string StatusText,
        string Details);

    public sealed record IntegrityCheckReport(
        IReadOnlyList<IntegrityCheckItem> Items,
        int OkCount,
        int RestoredCount,
        int ErrorCount)
    {
        public bool Succeeded => ErrorCount == 0;
    }

    private static readonly HttpClient Http = CreateHttpClient();
    private readonly ModService _modService;

    public IntegrityCheckService(ModService modService)
    {
        _modService = modService ?? throw new ArgumentNullException(nameof(modService));
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(90)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader/1.1 IntegrityCheck");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public async Task<IntegrityCheckReport> VerifyAndRepairAsync(
        AppConfig config,
        IEnumerable<ModItem>? catalog,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        var items = new List<IntegrityCheckItem>();
        var allMods = (catalog ?? Array.Empty<ModItem>()).ToList();

        await VerifyLauncherConfigAsync(config, items, ct);

        var launcherRoot = AppContext.BaseDirectory;
        var horizonCoreDirectory = Path.Combine(launcherRoot, "HorizonCore");
        Directory.CreateDirectory(horizonCoreDirectory);

        var runtimeSource = Path.Combine(launcherRoot, "HorizonCore.Runtime.dll");
        var companionSource = Path.Combine(launcherRoot, "HorizonInGameMenu.dll");
        var runtimeNested = Path.Combine(horizonCoreDirectory, "HorizonCore.Runtime.dll");
        var preloaderSource = Path.Combine(horizonCoreDirectory, "HorizonCore.Preloader.dll");
        var backendArchive = Path.Combine(horizonCoreDirectory, "BepInEx.Backend.zip");

        if (!IsHealthyFile(runtimeSource) ||
            !IsHealthyFile(companionSource) ||
            !IsHealthyFile(preloaderSource) ||
            !IsHealthyFile(backendArchive))
        {
            try
            {
                await RestoreLauncherPayloadFromLatestReleaseAsync(launcherRoot, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                items.Add(Error(
                    "HorizonLoader payload",
                    "Не вдалося відновити локальний payload із останнього GitHub Release: " + ex.Message));
            }
        }

        runtimeSource = Path.Combine(launcherRoot, "HorizonCore.Runtime.dll");
        companionSource = Path.Combine(launcherRoot, "HorizonInGameMenu.dll");
        runtimeNested = Path.Combine(horizonCoreDirectory, "HorizonCore.Runtime.dll");
        preloaderSource = Path.Combine(horizonCoreDirectory, "HorizonCore.Preloader.dll");
        backendArchive = Path.Combine(horizonCoreDirectory, "BepInEx.Backend.zip");

        await VerifyAndRepairLauncherCopyAsync(
            "HorizonCore.Runtime.dll • launcher root",
            runtimeSource,
            runtimeSource,
            items,
            ct);

        if (!IsHealthyFile(runtimeSource) && IsHealthyFile(runtimeNested))
        {
            try
            {
                await CopyFileAtomicallyAsync(runtimeNested, runtimeSource, ct);
            }
            catch
            {
            }
        }

        await VerifyAndRepairLauncherCopyAsync(
            "HorizonCore.Runtime.dll • launcher HorizonCore",
            runtimeSource,
            runtimeNested,
            items,
            ct);

        await VerifyAndRepairLauncherCopyAsync(
            "HorizonInGameMenu.dll • launcher root",
            companionSource,
            companionSource,
            items,
            ct);

        var launcherPluginRuntime = Path.Combine(
            launcherRoot, "BepInEx", "plugins", "HorizonLoader", "HorizonCore.Runtime.dll");
        var launcherPluginCompanion = Path.Combine(
            launcherRoot, "BepInEx", "plugins", "HorizonLoader", "HorizonInGameMenu.dll");

        await VerifyAndRepairLauncherCopyAsync(
            "HorizonCore.Runtime.dll • launcher BepInEx/plugins/HorizonLoader",
            runtimeSource,
            launcherPluginRuntime,
            items,
            ct);

        await VerifyAndRepairLauncherCopyAsync(
            "HorizonInGameMenu.dll • launcher BepInEx/plugins/HorizonLoader",
            companionSource,
            launcherPluginCompanion,
            items,
            ct);

        await VerifyAndRepairLauncherCopyAsync(
            "HorizonCore.Preloader.dll • launcher HorizonCore",
            preloaderSource,
            preloaderSource,
            items,
            ct);

        if (string.IsNullOrWhiteSpace(config.GamePath) || !Directory.Exists(config.GamePath))
        {
            items.Add(Error(
                "The Long Drive game directory",
                "Папка гри не налаштована або не існує."));
        }
        else
        {
            await VerifyGameCoreAsync(
                config.GamePath,
                runtimeSource,
                companionSource,
                preloaderSource,
                backendArchive,
                items,
                ct);

            await VerifyInstalledModsAsync(
                config,
                allMods,
                items,
                ct);
        }

        var ok = items.Count(x => string.Equals(x.StatusKind, "OK", StringComparison.OrdinalIgnoreCase));
        var restored = items.Count(x => string.Equals(x.StatusKind, "Restored", StringComparison.OrdinalIgnoreCase));
        var errors = items.Count(x => string.Equals(x.StatusKind, "Error", StringComparison.OrdinalIgnoreCase));

        return new IntegrityCheckReport(items, ok, restored, errors);
    }

    private async Task VerifyLauncherConfigAsync(
        AppConfig config,
        ICollection<IntegrityCheckItem> items,
        CancellationToken ct)
    {
        try
        {
            if (IsHealthyFile(AppConfig.ConfigPath))
            {
                using var document = JsonDocument.Parse(
                    await File.ReadAllTextAsync(AppConfig.ConfigPath, Encoding.UTF8, ct));

                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    items.Add(Ok(
                        "config.json • launcher / overlay",
                        "config.json присутній, ненульового розміру та містить коректний JSON."));
                    return;
                }
            }

            await _modService.SaveConfigAsync(config);

            if (IsHealthyFile(AppConfig.ConfigPath))
            {
                items.Add(Restored(
                    "config.json • launcher / overlay",
                    "config.json був відсутній або пошкоджений і відновлений із поточних налаштувань без скидання параметрів."));
            }
            else
            {
                items.Add(Error(
                    "config.json • launcher / overlay",
                    "Не вдалося створити або відновити config.json."));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            items.Add(Error(
                "config.json • launcher / overlay",
                "Не вдалося перевірити або відновити config.json: " + ex.Message));
        }
    }

    private static async Task VerifyAndRepairLauncherCopyAsync(
        string displayName,
        string source,
        string target,
        ICollection<IntegrityCheckItem> items,
        CancellationToken ct)
    {
        if (string.Equals(
            Path.GetFullPath(source),
            Path.GetFullPath(target),
            StringComparison.OrdinalIgnoreCase))
        {
            items.Add(IsHealthyFile(target)
                ? Ok(displayName, "Файл присутній, розмір > 0.")
                : Error(displayName, "Еталонний файл у папці лаунчера відсутній або порожній."));
            return;
        }

        if (!IsHealthyFile(source))
        {
            items.Add(Error(
                displayName,
                "Локальний еталонний файл відсутній. Перевірка вже намагалася завантажити останній release."));
            return;
        }

        if (await FilesMatchAsync(source, target, ct))
        {
            items.Add(Ok(
                displayName,
                "Розмір і SHA-256 збігаються з еталоном лаунчера."));
            return;
        }

        try
        {
            await CopyFileAtomicallyAsync(source, target, ct);

            items.Add(await FilesMatchAsync(source, target, ct)
                ? Restored(
                    displayName,
                    "Файл був відсутній або пошкоджений і успішно синхронізований з еталоном лаунчера.")
                : Error(
                    displayName,
                    "Файл скопійовано, але повторна SHA-256 перевірка не пройшла."));
        }
        catch (Exception ex)
        {
            items.Add(Error(displayName, GetRepairFailureMessage(ex)));
        }
    }

    private static async Task VerifyGameCoreAsync(
        string gamePath,
        string runtimeSource,
        string companionSource,
        string preloaderSource,
        string backendArchive,
        ICollection<IntegrityCheckItem> items,
        CancellationToken ct)
    {
        var fullGamePath = Path.GetFullPath(gamePath);
        var horizonCore = Path.Combine(fullGamePath, "HorizonCore");
        var pluginRoot = Path.Combine(
            fullGamePath,
            "BepInEx",
            "plugins",
            "HorizonLoader");

        Directory.CreateDirectory(horizonCore);
        Directory.CreateDirectory(Path.Combine(fullGamePath, "HorizonMods", "plugins"));
        Directory.CreateDirectory(Path.Combine(fullGamePath, "HorizonMods", "assets"));

        await VerifyGameFileAsync(
            "HorizonCore.Runtime.dll • game HorizonCore",
            runtimeSource,
            Path.Combine(horizonCore, "HorizonCore.Runtime.dll"),
            items,
            ct);

        await VerifyGameFileAsync(
            "HorizonCore.Runtime.dll • game BepInEx/plugins/HorizonLoader",
            runtimeSource,
            Path.Combine(pluginRoot, "HorizonCore.Runtime.dll"),
            items,
            ct);

        await VerifyGameFileAsync(
            "HorizonInGameMenu.dll • game BepInEx/plugins/HorizonLoader",
            companionSource,
            Path.Combine(pluginRoot, "HorizonInGameMenu.dll"),
            items,
            ct);

        var preloaderTarget = Path.Combine(
            fullGamePath,
            "BepInEx",
            "patchers",
            "HorizonCore.Preloader.dll");
        var preloaderMatches = await FilesMatchAsync(preloaderSource, preloaderTarget, ct);

        if (preloaderMatches)
        {
            RemoveStaleDoorstopPreloaderCopy(horizonCore);
            items.Add(Ok(
                "HorizonCore.Preloader.dll • game",
                "Preloader присутній у BepInEx\\patchers; розмір і SHA-256 збігаються."));
        }

        if (!preloaderMatches)
        {
            try
            {
                await CopyFileAtomicallyAsync(preloaderSource, preloaderTarget, ct);
                preloaderMatches = await FilesMatchAsync(preloaderSource, preloaderTarget, ct);
                if (preloaderMatches)
                    RemoveStaleDoorstopPreloaderCopy(horizonCore);

                items.Add(preloaderMatches
                    ? Restored(
                        "HorizonCore.Preloader.dll • game",
                        "Preloader був відсутній/пошкоджений і відновлений у BepInEx\\patchers.")
                    : Error(
                        "HorizonCore.Preloader.dll • game",
                        "SHA-256 preloader після відновлення не збігається."));
            }
            catch (Exception ex)
            {
                items.Add(Error(
                    "HorizonCore.Preloader.dll • game",
                    GetRepairFailureMessage(ex)));
            }
        }

        await VerifyBepInExBackendAsync(
            fullGamePath,
            backendArchive,
            items,
            ct);
    }

    private static async Task VerifyGameFileAsync(
        string displayName,
        string source,
        string target,
        ICollection<IntegrityCheckItem> items,
        CancellationToken ct)
    {
        if (!IsHealthyFile(source))
        {
            items.Add(Error(
                displayName,
                "Локальний еталонний файл у папці лаунчера відсутній."));
            return;
        }

        if (await FilesMatchAsync(source, target, ct))
        {
            items.Add(Ok(
                displayName,
                "Розмір і SHA-256 збігаються з еталоном лаунчера."));
            return;
        }

        try
        {
            await CopyFileAtomicallyAsync(source, target, ct);

            items.Add(await FilesMatchAsync(source, target, ct)
                ? Restored(
                    displayName,
                    "Файл був відсутній або застарілий і успішно відновлений.")
                : Error(
                    displayName,
                    "Файл скопійовано, але повторна SHA-256 перевірка не пройшла."));
        }
        catch (Exception ex)
        {
            items.Add(Error(displayName, GetRepairFailureMessage(ex)));
        }
    }

    private static async Task VerifyBepInExBackendAsync(
        string gamePath,
        string backendArchive,
        ICollection<IntegrityCheckItem> items,
        CancellationToken ct)
    {
        var directories = new[]
        {
            ("BepInEx core", Path.Combine(gamePath, "BepInEx", "core")),
            ("BepInEx plugins", Path.Combine(gamePath, "BepInEx", "plugins")),
            ("BepInEx patchers", Path.Combine(gamePath, "BepInEx", "patchers")),
            ("BepInEx config", Path.Combine(gamePath, "BepInEx", "config"))
        };

        foreach (var (displayName, directory) in directories)
        {
            if (Directory.Exists(directory))
            {
                items.Add(Ok(
                    "BepInEx структура • " + displayName,
                    "Потрібна директорія присутня."));
                continue;
            }

            try
            {
                Directory.CreateDirectory(directory);
                items.Add(Restored(
                    "BepInEx структура • " + displayName,
                    "Відсутню директорію створено."));
            }
            catch (Exception ex)
            {
                items.Add(Error(
                    "BepInEx структура • " + displayName,
                    "Не вдалося створити директорію: " + ex.Message));
            }
        }

        if (!IsHealthyFile(backendArchive))
        {
            items.Add(Error(
                "BepInEx backend",
                "BepInEx.Backend.zip відсутній у локальному payload лаунчера."));
            return;
        }

        try
        {
            using var archive = ZipFile.OpenRead(backendArchive);

            await VerifyZipEntryAsync(
                archive,
                "winhttp.dll",
                Path.Combine(gamePath, "winhttp.dll"),
                "winhttp.dll",
                items,
                ct);

            await VerifyZipEntryAsync(
                archive,
                ".doorstop_version",
                Path.Combine(gamePath, ".doorstop_version"),
                ".doorstop_version",
                items,
                ct);

            await VerifyZipEntryAsync(
                archive,
                "BepInEx/core/BepInEx.dll",
                Path.Combine(gamePath, "BepInEx", "core", "BepInEx.dll"),
                "BepInEx.dll",
                items,
                ct);

            await VerifyZipEntryAsync(
                archive,
                "BepInEx/core/BepInEx.Preloader.dll",
                Path.Combine(gamePath, "BepInEx", "core", "BepInEx.Preloader.dll"),
                "BepInEx.Preloader.dll",
                items,
                ct);

            var doorstopConfig = Path.Combine(gamePath, "doorstop_config.ini");
            if (IsValidDoorstopConfig(doorstopConfig))
            {
                items.Add(Ok(
                    "doorstop_config.ini",
                    "Doorstop-конфіг присутній: [General] target_assembly = BepInEx\\core\\BepInEx.Preloader.dll; [UnityDoorstop] targetAssembly=BepInEx\\core\\BepInEx.Preloader.dll; у [UnityMono] targetAssembly відсутній."));
            }
            else
            {
                try
                {
                    WriteDoorstopConfig(doorstopConfig);
                    items.Add(Restored(
                        "doorstop_config.ini",
                        "Doorstop-конфіг був відсутній/некоректний і відновлений без скидання інших значень."));
                }
                catch (Exception ex)
                {
                    items.Add(Error(
                        "doorstop_config.ini",
                        GetRepairFailureMessage(ex)));
                }
            }
        }
        catch (Exception ex)
        {
            items.Add(Error(
                "BepInEx backend",
                "Не вдалося перевірити BepInEx.Backend.zip: " + ex.Message));
        }
    }

    private static async Task VerifyZipEntryAsync(
        ZipArchive archive,
        string entryName,
        string target,
        string displayName,
        ICollection<IntegrityCheckItem> items,
        CancellationToken ct)
    {
        var entry = FindZipEntry(archive, entryName);
        if (entry is null)
        {
            items.Add(Error(
                displayName,
                "Файл відсутній у BepInEx.Backend.zip."));
            return;
        }

        if (File.Exists(target) &&
            new FileInfo(target).Length == entry.Length &&
            await ZipEntryMatchesFileAsync(entry, target, ct))
        {
            items.Add(Ok(
                displayName,
                "Розмір і SHA-256 збігаються з BepInEx backend."));
            return;
        }

        try
        {
            await CopyZipEntryAtomicallyAsync(entry, target, ct);

            items.Add(await ZipEntryMatchesFileAsync(entry, target, ct)
                ? Restored(
                    displayName,
                    "Файл був відсутній або пошкоджений і відновлений із BepInEx.Backend.zip.")
                : Error(
                    displayName,
                    "Файл відновлено, але повторна SHA-256 перевірка не пройшла."));
        }
        catch (Exception ex)
        {
            items.Add(Error(displayName, GetRepairFailureMessage(ex)));
        }
    }

    private async Task VerifyInstalledModsAsync(
        AppConfig config,
        IReadOnlyCollection<ModItem> catalog,
        ICollection<IntegrityCheckItem> items,
        CancellationToken ct)
    {
        var enabledMods = catalog
            .Where(mod => IsEnabledInstalledMod(config, mod))
            .GroupBy(mod => string.IsNullOrWhiteSpace(mod.Id) ? mod.Name : mod.Id,
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        if (enabledMods.Count == 0)
        {
            items.Add(Ok(
                "Увімкнені моди",
                "У локальній бібліотеці немає увімкнених модів для перевірки."));
            return;
        }

        var candidateFiles = EnumerateModFiles(config).ToList();

        foreach (var mod in enabledMods)
        {
            ct.ThrowIfCancellationRequested();

            var candidates = FindModCandidates(mod, config, candidateFiles).ToList();
            var requiresExtractedDll = RequiresExtractedDll(mod);
            var expectedSize = requiresExtractedDll ? 0L : mod.FileSize;

            var valid = candidates.FirstOrDefault(path =>
                IsHealthyFile(path) &&
                (expectedSize <= 0 || new FileInfo(path).Length == expectedSize));

            if (valid is not null)
            {
                items.Add(Ok(
                    "Мод • " + mod.Name,
                    $"Файл присутній: {valid}. Розмір {new FileInfo(valid).Length:N0} байт."));
                continue;
            }

            try
            {
                await _modService.DownloadModAsync(
                    mod,
                    string.IsNullOrWhiteSpace(config.ModsPath)
                        ? ModService.ResolveModsPath(config.GamePath)
                        : config.ModsPath,
                    config.GamePath,
                    ct,
                    allowLegacy: true,
                    ensureLegacyLoaders: true,
                    targetGameVersion: config.TargetGameVersion,
                    ensureLegacyDependencies: true);

                candidateFiles = EnumerateModFiles(config).ToList();
                candidates = FindModCandidates(mod, config, candidateFiles).ToList();

                valid = candidates.FirstOrDefault(path =>
                    IsHealthyFile(path) &&
                    (requiresExtractedDll || mod.FileSize <= 0 || new FileInfo(path).Length == mod.FileSize));

                if (valid is not null)
                {
                    items.Add(Restored(
                        "Мод • " + mod.Name,
                        "Файл був відсутній/пошкоджений і автоматично завантажений із каталогу або mirror."));
                }
                else
                {
                    items.Add(Error(
                        "Мод • " + mod.Name,
                        "Завантаження завершилось, але встановлений файл не знайдено або має неправильний розмір."));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                items.Add(Error(
                    "Мод • " + mod.Name,
                    "Не вдалося відновити мод: " + ex.Message));
            }
        }

        await VerifyKnownLegacyDependenciesAsync(config, enabledMods, catalog, items, ct);
    }

    private async Task VerifyKnownLegacyDependenciesAsync(
        AppConfig config,
        IReadOnlyCollection<ModItem> enabledMods,
        IReadOnlyCollection<ModItem> catalog,
        ICollection<IntegrityCheckItem> items,
        CancellationToken ct)
    {
        var legacyTriggers = new[] { "BackpackMod", "PoliceMod" };
        if (!enabledMods.Any(mod =>
                legacyTriggers.Any(trigger =>
                    mod.Name.Contains(trigger, StringComparison.OrdinalIgnoreCase) ||
                    mod.FileName.Contains(trigger, StringComparison.OrdinalIgnoreCase))))
        {
            return;
        }

        if (!AppConfig.IsLegacyGameVersion(config.TargetGameVersion) &&
            !AppConfig.IsLegacyGameVersion(_modService.DetectInstalledGameBranch(config.GamePath)))
        {
            return;
        }

        try
        {
            var installed = await _modService.EnsureLegacyDependenciesAsync(
                catalog,
                config.GamePath,
                config.ModsPath,
                config.TargetGameVersion,
                ct);

            var dependencies = new[]
            {
                ("Залежність • __AMT.dll", "__AMT.dll", installed.Any(x => x.Contains("AMT", StringComparison.OrdinalIgnoreCase))),
                ("Залежність • RUNDEN_AI.dll", "RUNDEN_AI.dll", installed.Any(x => x.Contains("RUNDEN AI", StringComparison.OrdinalIgnoreCase)))
            };

            foreach (var (displayName, fileName, repaired) in dependencies)
            {
                var path = EnumerateModFiles(config)
                    .FirstOrDefault(file => string.Equals(
                        Path.GetFileName(file),
                        fileName,
                        StringComparison.OrdinalIgnoreCase));

                if (IsHealthyFile(path))
                {
                    items.Add(repaired
                        ? Restored(displayName, "Залежність автоматично відновлена.")
                        : Ok(displayName, "Необхідна залежність присутня."));
                }
                else
                {
                    items.Add(Error(
                        displayName,
                        "Необхідну залежність не знайдено після автоматичного відновлення."));
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            items.Add(Error(
                "Мод-залежності",
                "Не вдалося перевірити/відновити залежності: " + ex.Message));
        }
    }

    private static bool IsEnabledInstalledMod(AppConfig config, ModItem mod)
    {
        if (mod.IsInstalled && mod.IsEnabled)
            return true;

        return !string.IsNullOrWhiteSpace(mod.Id) &&
               config.InstalledModsMeta.TryGetValue(mod.Id, out var metadata) &&
               metadata is not null &&
               metadata.IsEnabled;
    }

    private static bool RequiresExtractedDll(ModItem mod)
    {
        if (mod is null || !string.Equals(
                Path.GetExtension(mod.FileName ?? string.Empty),
                ".zip",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return LegacyZipModsThatRequireExtractedDll.Contains(mod.Id ?? string.Empty) ||
               AppConfig.IsLegacyGameVersion(mod.SupportedGameVersion) ||
               string.Equals(mod.InstallMode, "ModsFolder", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> FindModCandidates(
        ModItem mod,
        AppConfig config,
        IReadOnlyCollection<string> files)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requiresExtractedDll = RequiresExtractedDll(mod);

        if (!string.IsNullOrWhiteSpace(mod.FileName))
        {
            var fileName = Path.GetFileName(
                mod.FileName.Replace('/', Path.DirectorySeparatorChar));

            if (!string.IsNullOrWhiteSpace(fileName) && !requiresExtractedDll)
                names.Add(fileName);

            var stem = Path.GetFileNameWithoutExtension(fileName);
            if (!string.IsNullOrWhiteSpace(stem))
            {
                names.Add(stem + ".dll");

                if (!requiresExtractedDll)
                    names.Add(stem + ".zip");
            }
        }

        var installedRootCandidates = new List<string>();

        if (!string.IsNullOrWhiteSpace(mod.Id) &&
            config.InstalledModsMeta.TryGetValue(mod.Id, out var metadata) &&
            metadata is not null &&
            !string.IsNullOrWhiteSpace(metadata.InstallPath))
        {
            var metadataPath = metadata.InstallPath;

            if (Path.IsPathRooted(metadataPath))
            {
                installedRootCandidates.Add(metadataPath);
            }
            else
            {
                var gameCandidate = Path.Combine(config.GamePath, metadataPath);
                var modsRoot = string.IsNullOrWhiteSpace(config.ModsPath)
                    ? ModService.ResolveModsPath(config.GamePath)
                    : config.ModsPath;
                installedRootCandidates.Add(Path.Combine(modsRoot, metadataPath));
                installedRootCandidates.Add(Path.Combine(AppConfig.DocumentsModsPath, metadataPath));
            }
        }

        if (requiresExtractedDll)
        {
            foreach (var root in installedRootCandidates)
            {
                if (!Directory.Exists(root))
                    continue;

                IEnumerable<string> extracted;
                try
                {
                    extracted = Directory.EnumerateFiles(
                        root,
                        "*.dll",
                        SearchOption.AllDirectories);
                }
                catch
                {
                    continue;
                }

                foreach (var file in extracted)
                {
                    if (!file.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        yield return file;
                }
            }

            var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var alias in new[]
                     {
                         mod.Id,
                         mod.Name,
                         Path.GetFileNameWithoutExtension(mod.FileName ?? string.Empty)
                     })
            {
                if (string.IsNullOrWhiteSpace(alias))
                    continue;

                var trimmed = alias.Trim();
                aliases.Add(trimmed);
                aliases.Add(SanitizeForPathMatch(trimmed));

                var compact = CompactPathToken(trimmed);
                if (!string.IsNullOrWhiteSpace(compact))
                    aliases.Add(compact);
            }

            foreach (var file in files)
            {
                if (!Path.GetExtension(file).Equals(
                        ".dll",
                        StringComparison.OrdinalIgnoreCase))
                    continue;

                var fileStem = Path.GetFileNameWithoutExtension(file);
                var compactFileStem = CompactPathToken(fileStem);
                if (names.Contains(Path.GetFileName(file)) ||
                    (!string.IsNullOrWhiteSpace(compactFileStem) && aliases.Contains(compactFileStem)))
                {
                    yield return file;
                    continue;
                }

                if (aliases.Count == 0)
                    continue;

                var parent = Path.GetDirectoryName(file) ?? string.Empty;
                var components = parent
                    .Split(
                        new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                        StringSplitOptions.RemoveEmptyEntries);

                if (components.Any(component =>
                    aliases.Contains(component) ||
                    aliases.Contains(CompactPathToken(component))))
                {
                    yield return file;
                }
            }
        }

        foreach (var root in installedRootCandidates)
        {
            if (!File.Exists(root))
                continue;

            if (Path.GetExtension(root).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                yield return root;
        }

        foreach (var file in files)
        {
            if (names.Contains(Path.GetFileName(file)))
                yield return file;
        }
    }

    private static string SanitizeForPathMatch(string value)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars())
            value = value.Replace(invalid, '_');

        return value.Trim();
    }

    private static string CompactPathToken(string value) =>
        new(value.Where(char.IsLetterOrDigit).ToArray());

    private static void RemoveStaleDoorstopPreloaderCopy(string horizonCoreDirectory)
    {
        try
        {
            var stale = Path.Combine(horizonCoreDirectory, "HorizonCore.Preloader.dll");
            if (File.Exists(stale))
                File.Delete(stale);
        }
        catch
        {
        }
    }

    private static IEnumerable<string> EnumerateModFiles(AppConfig config)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in new[]
                 {
                     config.ModsPath,
                     AppConfig.DocumentsModsPath,
                     string.IsNullOrWhiteSpace(config.GamePath)
                         ? string.Empty
                         : Path.Combine(config.GamePath, "BepInEx", "plugins"),
                     string.IsNullOrWhiteSpace(config.GamePath)
                         ? string.Empty
                         : Path.Combine(config.GamePath, "HorizonMods", "plugins"),
                     string.IsNullOrWhiteSpace(config.GamePath)
                         ? string.Empty
                         : Path.Combine(config.GamePath, "Mods")
                 })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                continue;

            string fullRoot;
            try
            {
                fullRoot = Path.GetFullPath(root);
            }
            catch
            {
                continue;
            }

            if (!roots.Add(fullRoot))
                continue;

            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(
                    fullRoot,
                    "*",
                    SearchOption.AllDirectories).ToList();
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                var extension = Path.GetExtension(file);
                if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }
        }
    }

    private static ZipArchiveEntry? FindZipEntry(ZipArchive archive, string relativeName)
    {
        var normalized = relativeName.Replace('\\', '/').TrimStart('/');

        return archive.Entries.FirstOrDefault(entry =>
                   string.Equals(
                       entry.FullName.Replace('\\', '/').TrimStart('/'),
                       normalized,
                       StringComparison.OrdinalIgnoreCase))
               ?? archive.Entries.FirstOrDefault(entry =>
                   entry.FullName.Replace('\\', '/').EndsWith(
                       "/" + normalized,
                       StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<bool> ZipEntryMatchesFileAsync(
        ZipArchiveEntry entry,
        string target,
        CancellationToken ct)
    {
        if (!File.Exists(target))
            return false;

        var info = new FileInfo(target);
        if (info.Length != entry.Length)
            return false;

        var sourceHash = await ComputeZipEntrySha256Async(entry, ct);
        var targetHash = await ComputeSha256Async(target, ct);
        return sourceHash.AsSpan().SequenceEqual(targetHash);
    }

    private static async Task CopyZipEntryAtomicallyAsync(
        ZipArchiveEntry entry,
        string destination,
        CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(destination);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("Цільова директорія недоступна.");

        Directory.CreateDirectory(directory);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            await using (var input = entry.Open())
            await using (var output = new FileStream(
                temp,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                65536,
                useAsync: true))
            {
                await input.CopyToAsync(output, 65536, ct);
                await output.FlushAsync(ct);
            }

            File.Move(temp, destination, true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static async Task<bool> FilesMatchAsync(
        string source,
        string target,
        CancellationToken ct)
    {
        if (!IsHealthyFile(source) || !IsHealthyFile(target))
            return false;

        var sourceInfo = new FileInfo(source);
        var targetInfo = new FileInfo(target);
        if (sourceInfo.Length != targetInfo.Length)
            return false;

        var sourceHash = await ComputeSha256Async(source, ct);
        var targetHash = await ComputeSha256Async(target, ct);
        return sourceHash.AsSpan().SequenceEqual(targetHash);
    }

    private static async Task CopyFileAtomicallyAsync(
        string source,
        string destination,
        CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(destination);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("Цільова директорія недоступна.");

        Directory.CreateDirectory(directory);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";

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
                temp,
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
            File.Move(temp, destination, true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static async Task<byte[]> ComputeSha256Async(
        string path,
        CancellationToken ct)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            65536,
            useAsync: true);

        using var sha256 = SHA256.Create();
        return await sha256.ComputeHashAsync(stream, ct);
    }

    private static async Task<byte[]> ComputeZipEntrySha256Async(
        ZipArchiveEntry entry,
        CancellationToken ct)
    {
        await using var stream = entry.Open();
        using var sha256 = SHA256.Create();
        return await sha256.ComputeHashAsync(stream, ct);
    }

    private static async Task RestoreLauncherPayloadFromLatestReleaseAsync(
        string launcherRoot,
        CancellationToken ct)
    {
        var assetUrl = await GetLatestReleaseAssetUrlAsync(ct);
        var temporaryZip = Path.Combine(
            Path.GetTempPath(),
            "HorizonLoaderIntegrity_" + Guid.NewGuid().ToString("N") + ".zip");

        try
        {
            using var response = await Http.GetAsync(
                assetUrl,
                HttpCompletionOption.ResponseHeadersRead,
                ct);

            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength is > MaxReleaseBytes)
                throw new InvalidDataException("GitHub Release перевищує допустимий розмір.");

            await using (var input = await response.Content.ReadAsStreamAsync(ct))
            await using (var output = new FileStream(
                temporaryZip,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                131072,
                useAsync: true))
            {
                await input.CopyToAsync(output, 131072, ct);
                await output.FlushAsync(ct);
            }

            using var archive = ZipFile.OpenRead(temporaryZip);
            foreach (var requested in new[]
                     {
                         "HorizonInGameMenu.dll",
                         "HorizonCore.Runtime.dll",
                         "HorizonCore/HorizonCore.Runtime.dll",
                         "HorizonCore/HorizonCore.Preloader.dll",
                         "HorizonCore/BepInEx.Backend.zip"
                     })
            {
                ct.ThrowIfCancellationRequested();

                var entry = FindZipEntry(archive, requested);
                if (entry is null || string.IsNullOrEmpty(entry.Name))
                    continue;

                var destination = Path.Combine(
                    launcherRoot,
                    requested.Replace('/', Path.DirectorySeparatorChar));

                await CopyZipEntryAtomicallyAsync(entry, destination, ct);
            }

            var rootRuntime = Path.Combine(launcherRoot, "HorizonCore.Runtime.dll");
            var nestedRuntime = Path.Combine(
                launcherRoot, "HorizonCore", "HorizonCore.Runtime.dll");

            if (!IsHealthyFile(rootRuntime) && IsHealthyFile(nestedRuntime))
            {
                await CopyFileAtomicallyAsync(nestedRuntime, rootRuntime, ct);
            }
        }
        finally
        {
            TryDelete(temporaryZip);
        }
    }

    private static async Task<string> GetLatestReleaseAssetUrlAsync(CancellationToken ct)
    {
        using var response = await Http.GetAsync(
            LatestReleaseApi,
            HttpCompletionOption.ResponseHeadersRead,
            ct);

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: ct);

        if (!document.RootElement.TryGetProperty("assets", out var assets) ||
            assets.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("GitHub Release не містить списку assets.");
        }

        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("name", out var nameElement) ||
                !string.Equals(
                    nameElement.GetString(),
                    ReleaseAssetName,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (asset.TryGetProperty("browser_download_url", out var urlElement))
            {
                var url = urlElement.GetString();
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                    uri.Scheme == Uri.UriSchemeHttps &&
                    uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
                    uri.AbsolutePath.StartsWith(
                        "/m11735394-beep/HorizonLoader/releases/download/",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return uri.ToString();
                }
            }
        }

        throw new InvalidDataException(
            "Останній GitHub Release не містить офіційного HorizonLoader-win-x64.zip.");
    }

    private static bool IsHealthyFile(string? path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) &&
                   File.Exists(path) &&
                   new FileInfo(path).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsValidDoorstopConfig(string path) =>
        LauncherService.IsValidBepInExDoorstopConfig(path);

    private static void WriteDoorstopConfig(string path)
    {
        var gamePath = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(gamePath))
            throw new InvalidOperationException("The game directory for doorstop_config.ini is unavailable.");

        LauncherService.EnsureBepInExDoorstopConfig(gamePath);
    }

    private static IntegrityCheckItem Ok(string name, string details) =>
        new(name, "OK", "[OK]", details);

    private static IntegrityCheckItem Restored(string name, string details) =>
        new(name, "Restored", "[Відновлено]", details);

    private static IntegrityCheckItem Error(string name, string details) =>
        new(name, "Error", "[Помилка]", details);

    private static string GetRepairFailureMessage(Exception ex)
    {
        if (ex is IOException || ex is UnauthorizedAccessException)
        {
            return "Не вдалося замінити файл. Ймовірно, гра зараз запущена та блокує DLL; закрий The Long Drive/BepInEx і повтори перевірку. " +
                   ex.Message;
        }

        return ex.Message;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}
