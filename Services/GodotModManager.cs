using System.Text.Json;
using HorizonLoader.Models;
using SharpCompress.Readers;

namespace HorizonLoader.Services;

public sealed record GodotModFile(
    string FullPath,
    string RelativePath,
    string FileName,
    bool IsEnabled,
    long Size)
{
    public bool IsFolder => Directory.Exists(FullPath);
    public bool IsScriptMod => IsFolder;
    public string Format { get; init; } = string.Empty;
    public string ModId { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;
}

public sealed class GodotModManager
{
    private const long MaxPackageBytes = 512L * 1024L * 1024L;
    private readonly ModArchiveValidator _validator;

    public GodotModManager(ModArchiveValidator? validator = null)
    {
        _validator = validator ?? new ModArchiveValidator();
    }

    public static string ResolveModsPath(string? gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return string.Empty;

        return Path.Combine(Path.GetFullPath(gamePath), "Mods");
    }

    public static string ResolveDisabledModsPath(string? gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return string.Empty;

        return Path.Combine(Path.GetFullPath(gamePath), "Mods_Disabled");
    }

    public IReadOnlyList<GodotModFile> GetInstalledMods(string? gamePath)
    {
        var enabledRoot = ResolveModsPath(gamePath);
        var disabledRoot = ResolveDisabledModsPath(gamePath);
        if (string.IsNullOrWhiteSpace(enabledRoot))
            return Array.Empty<GodotModFile>();

        var result = new List<GodotModFile>();
        ScanScriptMods(enabledRoot, true, result);
        ScanScriptMods(disabledRoot, false, result);
        ScanPckAndExtensionFiles(enabledRoot, true, result);
        ScanPckAndExtensionFiles(disabledRoot, false, result);
        return result
            .OrderBy(x => x.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<ModArchiveAnalysis> AnalyzeAsync(
        Stream archive,
        string fileName,
        CancellationToken cancellationToken = default) =>
        await _validator.AnalyzeAsync(archive, fileName, cancellationToken).ConfigureAwait(false);

    public async Task<GodotModFile> InstallAsync(
        Stream source,
        string fileName,
        string gamePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            throw new DirectoryNotFoundException("The Long Drive Godot installation directory was not found.");

        var normalizedGamePath = Path.GetFullPath(gamePath);
        Directory.CreateDirectory(ResolveModsPath(normalizedGamePath));

        var tempRoot = Path.Combine(Path.GetTempPath(), "HorizonLoader-Godot", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var archivePath = Path.Combine(tempRoot, SanitizeFileName(fileName));

        try
        {
            if (source.CanSeek)
                source.Position = 0;

            await using (var output = new FileStream(
                archivePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                131072,
                useAsync: true))
            {
                await source.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }

            var size = new FileInfo(archivePath).Length;
            if (size > MaxPackageBytes)
                throw new InvalidDataException("The Godot mod package exceeds the 512 MB safety limit.");

            ModArchiveAnalysis analysis;
            await using (var analysisStream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                analysis = await _validator.AnalyzeAsync(analysisStream, fileName, cancellationToken).ConfigureAwait(false);

            if (!analysis.CanInstallOn(GameEngineKind.Godot4))
                throw new InvalidDataException(
                    string.Join(Environment.NewLine, analysis.Warnings.Prepend(analysis.Summary)));

            var installed = new List<GodotModFile>();

            var extension = Path.GetExtension(fileName);
            if (extension.Equals(".pck", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".gdextension", StringComparison.OrdinalIgnoreCase))
            {
                var targetName = SanitizeFileName(Path.GetFileName(fileName));
                var target = GetUniqueFile(Path.Combine(ResolveModsPath(normalizedGamePath), targetName));
                await CopyFileAsync(archivePath, target, cancellationToken).ConfigureAwait(false);
                installed.Add(ToFileRecord(target, ResolveModsPath(normalizedGamePath), true, Path.GetExtension(target).TrimStart('.').ToUpperInvariant()));
            }
            else if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                if (!analysis.HasTldModLoader)
                    throw new InvalidDataException("Only the known TLD Mod Loader installer/DLL may be installed directly to the game root.");

                var target = Path.Combine(normalizedGamePath, SanitizeFileName(Path.GetFileName(fileName)));
                await CopyFileAsync(archivePath, target, cancellationToken).ConfigureAwait(false);
                installed.Add(new GodotModFile(
                    target,
                    Path.GetRelativePath(normalizedGamePath, target),
                    Path.GetFileName(target),
                    true,
                    new FileInfo(target).Length)
                {
                    Format = "TLD Mod Loader"
                });
            }
            else
            {
                installed.AddRange(await InstallArchiveContentsAsync(
                    archivePath,
                    normalizedGamePath,
                    analysis,
                    cancellationToken).ConfigureAwait(false));
            }

            if (installed.Count == 0)
                throw new InvalidDataException("The package did not contain a recognizable Godot mod.");

            return installed[0];
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (Exception ex)
            {
                LauncherLogger.Warning($"Temporary Godot mod cleanup failed: {ex.GetBaseException().Message}");
            }
        }
    }

    public GodotModFile SetEnabled(GodotModFile file, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (file.IsFolder)
        {
            var gameRoot = FindGameRootFromModPath(file.FullPath);
            if (string.IsNullOrWhiteSpace(gameRoot))
                throw new InvalidOperationException("Could not resolve the game root for this Godot mod.");

            var enabledRoot = ResolveModsPath(gameRoot);
            var disabledRoot = ResolveDisabledModsPath(gameRoot);
            var sourceRoot = file.FullPath.StartsWith(disabledRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(file.FullPath, disabledRoot, StringComparison.OrdinalIgnoreCase)
                ? disabledRoot
                : enabledRoot;
            var targetRoot = enabled ? enabledRoot : disabledRoot;

            if (string.Equals(sourceRoot, targetRoot, StringComparison.OrdinalIgnoreCase))
                return file;

            var relative = Path.GetRelativePath(sourceRoot, file.FullPath);
            var target = Path.Combine(targetRoot, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (Directory.Exists(target))
                throw new IOException($"Cannot change mod state because the target already exists: {target}");

            Directory.Move(file.FullPath, target);
            return ToFileRecord(target, targetRoot, enabled, file.Format);
        }

        if (enabled)
        {
            if (!file.FullPath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                return file;

            var target = file.FullPath[..^".disabled".Length];
            if (File.Exists(target))
                throw new IOException($"Cannot enable '{Path.GetFileName(file.FullPath)}': target file already exists.");

            File.Move(file.FullPath, target);
            return ToFileRecord(target, Path.GetDirectoryName(target)!, true, Path.GetExtension(target).TrimStart('.').ToUpperInvariant());
        }

        if (file.FullPath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            return file;

        var disabled = file.FullPath + ".disabled";
        if (File.Exists(disabled))
            throw new IOException($"Cannot disable '{Path.GetFileName(file.FullPath)}': disabled target already exists.");

        File.Move(file.FullPath, disabled);
        return ToFileRecord(disabled, Path.GetDirectoryName(disabled)!, false, Path.GetExtension(file.FullPath).TrimStart('.').ToUpperInvariant());
    }

    public static bool IsSupportedModFile(string path) =>
        path.EndsWith(".pck", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".pck.disabled", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gdextension", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gdextension.disabled", StringComparison.OrdinalIgnoreCase);

    private static void ScanScriptMods(string root, bool enabled, ICollection<GodotModFile> result)
    {
        if (!Directory.Exists(root))
            return;

        try
        {
            foreach (var modJsonPath in Directory.EnumerateFiles(root, "mod.json", SearchOption.AllDirectories))
            {
                var directory = Path.GetDirectoryName(modJsonPath);
                if (string.IsNullOrWhiteSpace(directory))
                    continue;

                var mainGd = Path.Combine(directory, "main.gd");
                if (!File.Exists(mainGd))
                    continue;

                var metadata = ReadModMetadata(modJsonPath);
                var relative = Path.GetRelativePath(root, directory);
                if (relative == ".")
                    continue;

                var size = GetDirectorySize(directory);
                var displayName = string.IsNullOrWhiteSpace(metadata.Name)
                    ? new DirectoryInfo(directory).Name
                    : metadata.Name;

                result.Add(new GodotModFile(
                    directory,
                    relative,
                    displayName,
                    enabled,
                    size)
                {
                    Format = "GDScript",
                    ModId = metadata.Id,
                    Version = metadata.Version,
                    Author = metadata.Author
                });
            }
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Godot mod scan failed for '{root}': {ex.GetBaseException().Message}");
        }
    }

    private static void ScanPckAndExtensionFiles(string root, bool enabled, ICollection<GodotModFile> result)
    {
        if (!Directory.Exists(root))
            return;

        try
        {
            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly))
            {
                if (!IsSupportedModFile(path))
                    continue;

                result.Add(ToFileRecord(
                    path,
                    root,
                    enabled,
                    Path.GetExtension(RemoveDisabledSuffix(path)).TrimStart('.').ToUpperInvariant()));
            }
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Godot PCK/GDExtension scan failed for '{root}': {ex.GetBaseException().Message}");
        }
    }

    private static GodotModFile ToFileRecord(string path, string root, bool enabled, string format) =>
        new(
            path,
            Path.GetRelativePath(root, path),
            Path.GetFileName(path),
            enabled,
            File.Exists(path) ? new FileInfo(path).Length : GetDirectorySize(path))
        {
            Format = format
        };

    private static string FindGameRootFromModPath(string path)
    {
        var info = new DirectoryInfo(path);
        if (info.Parent is null)
            return string.Empty;

        var current = info;
        while (current.Parent is not null)
        {
            if (string.Equals(current.Name, "Mods", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(current.Name, "Mods_Disabled", StringComparison.OrdinalIgnoreCase))
                return current.Parent.FullName;

            current = current.Parent;
        }

        return string.Empty;
    }

    private static async Task<List<GodotModFile>> InstallArchiveContentsAsync(
        string archivePath,
        string gamePath,
        ModArchiveAnalysis analysis,
        CancellationToken cancellationToken)
    {
        var installed = new List<GodotModFile>();
        var modsRoot = ResolveModsPath(gamePath);
        var loaderEntries = new HashSet<string>(analysis.LoaderEntries, StringComparer.OrdinalIgnoreCase);

        using (var stream = File.OpenRead(archivePath))
        using (var reader = ReaderFactory.Open(stream))
        {
            while (reader.MoveToNextEntry())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (reader.Entry.IsDirectory)
                    continue;

                var normalized = NormalizeArchivePath(reader.Entry.Key);
                if (string.IsNullOrWhiteSpace(normalized))
                    continue;

                if (!loaderEntries.Contains(normalized))
                    continue;

                var target = Path.Combine(gamePath, Path.GetFileName(normalized));
                if (!IsKnownTldLoaderFile(Path.GetFileName(normalized)))
                    continue;

                await CopyReaderEntryAsync(reader, target, cancellationToken).ConfigureAwait(false);
                installed.Add(new GodotModFile(
                    target,
                    Path.GetRelativePath(gamePath, target),
                    Path.GetFileName(target),
                    true,
                    new FileInfo(target).Length)
                {
                    Format = "TLD Mod Loader"
                });
            }
        }

        foreach (var root in analysis.GodotModRoots)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var displayName = await ReadArchiveModNameAsync(archivePath, root, cancellationToken).ConfigureAwait(false);
            var folderName = SanitizeFileName(
                string.IsNullOrWhiteSpace(displayName)
                    ? LastPathSegment(root)
                    : displayName);
            if (string.IsNullOrWhiteSpace(folderName))
                folderName = "GodotMod";

            var targetFolder = GetUniqueDirectory(Path.Combine(modsRoot, folderName));
            Directory.CreateDirectory(targetFolder);

            using var stream = File.OpenRead(archivePath);
            using var reader = ReaderFactory.Open(stream);
            var prefix = string.IsNullOrWhiteSpace(root) ? string.Empty : root.TrimEnd('/') + "/";

            while (reader.MoveToNextEntry())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (reader.Entry.IsDirectory)
                    continue;

                var normalized = NormalizeArchivePath(reader.Entry.Key);
                if (string.IsNullOrWhiteSpace(normalized))
                    continue;

                if (!string.IsNullOrWhiteSpace(prefix))
                {
                    if (!normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    normalized = normalized[prefix.Length..];
                }

                if (string.IsNullOrWhiteSpace(normalized) || IsUnsafeRelativePath(normalized))
                    throw new InvalidDataException($"Unsafe archive path inside Godot mod: {reader.Entry.Key}");

                var target = Path.GetFullPath(Path.Combine(targetFolder, normalized.Replace('/', Path.DirectorySeparatorChar)));
                var rootWithSeparator = targetFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!target.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Archive path escaped the mod directory: {reader.Entry.Key}");

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await CopyReaderEntryAsync(reader, target, cancellationToken).ConfigureAwait(false);
            }

            var record = GetInstalledMods(gamePath)
                .FirstOrDefault(x => string.Equals(x.FullPath, targetFolder, StringComparison.OrdinalIgnoreCase));
            if (record is not null)
                installed.Add(record);
        }

        if (analysis.GodotModRoots.Count == 0)
        {
            using var stream = File.OpenRead(archivePath);
            using var reader = ReaderFactory.Open(stream);
            while (reader.MoveToNextEntry())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (reader.Entry.IsDirectory)
                    continue;

                var normalized = NormalizeArchivePath(reader.Entry.Key);
                if (!Path.GetExtension(normalized).Equals(".pck", StringComparison.OrdinalIgnoreCase) &&
                    !Path.GetExtension(normalized).Equals(".gdextension", StringComparison.OrdinalIgnoreCase))
                    continue;

                var target = GetUniqueFile(Path.Combine(modsRoot, Path.GetFileName(normalized)));
                await CopyReaderEntryAsync(reader, target, cancellationToken).ConfigureAwait(false);
                installed.Add(ToFileRecord(target, modsRoot, true, Path.GetExtension(target).TrimStart('.').ToUpperInvariant()));
            }
        }

        return installed;
    }

    private static async Task<string> ReadArchiveModNameAsync(
        string archivePath,
        string root,
        CancellationToken cancellationToken)
    {
        using var stream = File.OpenRead(archivePath);
        using var reader = ReaderFactory.Open(stream);
        var prefix = string.IsNullOrWhiteSpace(root) ? string.Empty : root.TrimEnd('/') + "/";

        while (reader.MoveToNextEntry())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.Entry.IsDirectory)
                continue;

            var normalized = NormalizeArchivePath(reader.Entry.Key);
            if (!normalized.Equals(
                    string.IsNullOrWhiteSpace(prefix) ? "mod.json" : prefix + "mod.json",
                    StringComparison.OrdinalIgnoreCase))
                continue;

            await using var entry = reader.OpenEntryStream();
            using var buffer = new MemoryStream();
            await entry.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (buffer.Length > 2 * 1024 * 1024)
                break;

            try
            {
                using var document = JsonDocument.Parse(buffer.ToArray());
                var rootElement = document.RootElement;
                return GetJsonString(rootElement, "name") ??
                       GetJsonString(rootElement, "id") ??
                       string.Empty;
            }
            catch (JsonException)
            {
                break;
            }
        }

        return string.Empty;
    }

    private static async Task CopyReaderEntryAsync(
        SharpCompress.Readers.IReader reader,
        string target,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await using var input = reader.OpenEntryStream();
        await using var output = new FileStream(
            target,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            131072,
            useAsync: true);
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }

    private static async Task CopyFileAsync(string source, string target, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var output = new FileStream(
            target,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            131072,
            useAsync: true);
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }

    private static (string Id, string Name, string Version, string Author) ReadModMetadata(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            return (
                GetJsonString(root, "id") ?? string.Empty,
                GetJsonString(root, "name") ?? string.Empty,
                GetJsonString(root, "version") ?? string.Empty,
                GetJsonString(root, "author") ?? string.Empty);
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Could not read Godot mod metadata '{path}': {ex.GetBaseException().Message}");
            return (string.Empty, string.Empty, string.Empty, string.Empty);
        }
    }

    private static string? GetJsonString(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long GetDirectorySize(string path)
    {
        try
        {
            if (File.Exists(path))
                return new FileInfo(path).Length;
            if (!Directory.Exists(path))
                return 0;

            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Select(file =>
                {
                    try { return new FileInfo(file).Length; }
                    catch (Exception ex)
                    {
                        LauncherLogger.Warning($"Could not read file size for '{file}': {ex.GetBaseException().Message}");
                        return 0L;
                    }
                })
                .Sum();
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Could not calculate Godot mod size for '{path}': {ex.GetBaseException().Message}");
            return 0;
        }
    }

    private static string RemoveDisabledSuffix(string path) =>
        path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
            ? path[..^".disabled".Length]
            : path;

    private static string GetUniqueFile(string path)
    {
        if (!File.Exists(path))
            return path;

        var directory = Path.GetDirectoryName(path)!;
        var baseName = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);

        for (var i = 2; i < 10_000; i++)
        {
            var candidate = Path.Combine(directory, $"{baseName}_{i}{extension}");
            if (!File.Exists(candidate))
                return candidate;
        }

        throw new IOException($"Could not allocate a unique target file for '{path}'.");
    }

    private static string GetUniqueDirectory(string path)
    {
        if (!Directory.Exists(path))
            return path;

        for (var i = 2; i < 10_000; i++)
        {
            var candidate = path + "_" + i;
            if (!Directory.Exists(candidate))
                return candidate;
        }

        throw new IOException($"Could not allocate a unique target directory for '{path}'.");
    }

    private static string LastPathSegment(string value) =>
        value.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "GodotMod";

    private static string SanitizeFileName(string value)
    {
        var name = Path.GetFileName(value.Trim());
        foreach (var invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');
        return string.IsNullOrWhiteSpace(name) ? "GodotMod" : name;
    }

    private static string NormalizeArchivePath(string? path) =>
        (path ?? string.Empty).Replace('\\', '/').TrimStart('/');

    private static bool IsUnsafeRelativePath(string path) =>
        string.IsNullOrWhiteSpace(path) ||
        path.Equals("..", StringComparison.Ordinal) ||
        path.Contains("../", StringComparison.Ordinal) ||
        Path.IsPathRooted(path) ||
        (path.Length >= 2 && path[1] == ':') ||
        path.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(p => p.Equals("..", StringComparison.Ordinal));

    private static bool IsKnownTldLoaderFile(string? fileName)
    {
        var name = Path.GetFileName(fileName ?? string.Empty);
        return name.Equals("TLDModLoaderSetup.exe", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("TLDModLoader.dll", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("TLDModLoader.Core.dll", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("libwebrtc_native.dll", StringComparison.OrdinalIgnoreCase);
    }
}
