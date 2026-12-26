using System.IO;
using System.IO.Compression;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed record GodotModFile(
    string FullPath,
    string RelativePath,
    string FileName,
    bool IsEnabled,
    long Size);

public sealed class GodotModManager
{
    private readonly ModArchiveValidator _validator;

    public GodotModManager(ModArchiveValidator? validator = null)
    {
        _validator = validator ?? new ModArchiveValidator();
    }

    public static string ResolveModsPath(string? gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return string.Empty;

        var root = Path.GetFullPath(gamePath);
        var mods = Path.Combine(root, "mods");
        if (Directory.Exists(mods))
            return mods;

        var addons = Path.Combine(root, "addons");
        return Directory.Exists(addons) ? addons : mods;
    }

    public IReadOnlyList<GodotModFile> GetInstalledMods(string? gamePath)
    {
        var root = ResolveModsPath(gamePath);
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return Array.Empty<GodotModFile>();

        try
        {
            return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Where(IsSupportedModFile)
                .Select(path =>
                {
                    var relative = Path.GetRelativePath(root, path);
                    return new GodotModFile(
                        path,
                        relative,
                        Path.GetFileName(path),
                        !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase),
                        new FileInfo(path).Length);
                })
                .OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return Array.Empty<GodotModFile>();
        }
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

        var analysis = await _validator.AnalyzeAsync(source, fileName, cancellationToken).ConfigureAwait(false);
        if (!analysis.CanInstallOn(GameEngineKind.Godot4))
            throw new InvalidDataException(string.Join(Environment.NewLine, analysis.Warnings));

        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            throw new DirectoryNotFoundException("The Long Drive Godot installation directory was not found.");

        var modsRoot = ResolveModsPath(gamePath);
        Directory.CreateDirectory(modsRoot);

        if (Path.GetExtension(fileName).Equals(".pck", StringComparison.OrdinalIgnoreCase) ||
            Path.GetExtension(fileName).Equals(".gdextension", StringComparison.OrdinalIgnoreCase) ||
            Path.GetExtension(fileName).Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            var safeName = SanitizeFileName(Path.GetFileName(fileName));
            var target = GetUniqueTargetPath(Path.Combine(modsRoot, safeName));
            await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            if (source.CanSeek)
                source.Position = 0;
            await source.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            return ToModFile(modsRoot, target);
        }

        if (!Path.GetExtension(fileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Godot mods must be .pck, .gdextension, .dll or .zip archives.");

        var stagingDirectory = Path.Combine(
            Path.GetTempPath(),
            "HorizonLoader-Godot",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            if (source.CanSeek)
                source.Position = 0;
            var tempZip = Path.Combine(stagingDirectory, SanitizeFileName(fileName));
            await using (var temp = new FileStream(tempZip, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await source.CopyToAsync(temp, cancellationToken).ConfigureAwait(false);

            using var archive = ZipFile.OpenRead(tempZip);
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
                if (string.IsNullOrWhiteSpace(normalized))
                    continue;

                var destination = Path.GetFullPath(Path.Combine(modsRoot, normalized));
                var rootWithSeparator = Path.GetFullPath(modsRoot)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;

                if (!destination.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Unsafe ZIP path: {entry.FullName}");

                if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                {
                    Directory.CreateDirectory(destination);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                await using var entryStream = entry.Open();
                await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
                await entryStream.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }

            var installed = GetInstalledMods(gamePath)
                .OrderByDescending(item => item.FullPath, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (installed is not null)
                return installed;

            throw new InvalidDataException("The archive did not contain a recognizable Godot mod file.");
        }
        finally
        {
            try { Directory.Delete(stagingDirectory, true); } catch { }
        }
    }

    public GodotModFile SetEnabled(GodotModFile file, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(file);

        var current = file.FullPath;
        if (enabled)
        {
            if (!current.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                return file;

            var target = current[..^".disabled".Length];
            if (File.Exists(target))
                throw new IOException($"Cannot enable '{Path.GetFileName(current)}': target file already exists.");
            File.Move(current, target);
            return ToModFile(ResolveRoot(current), target);
        }

        if (current.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            return file;

        var targetDisabled = current + ".disabled";
        if (File.Exists(targetDisabled))
            File.Delete(targetDisabled);
        File.Move(current, targetDisabled);
        return ToModFile(ResolveRoot(targetDisabled), targetDisabled);
    }

    public static bool IsSupportedModFile(string path) =>
        path.EndsWith(".pck", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".pck.disabled", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gdextension", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gdextension.disabled", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase);

    private static GodotModFile ToModFile(string root, string path) =>
        new(
            path,
            Path.GetRelativePath(root, path),
            Path.GetFileName(path),
            !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase),
            new FileInfo(path).Length);

    private static string ResolveRoot(string path)
    {
        var directory = new DirectoryInfo(path);
        while (directory.Parent is not null &&
               !string.Equals(directory.Name, "mods", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(directory.Name, "addons", StringComparison.OrdinalIgnoreCase))
            directory = directory.Parent;

        return directory.FullName;
    }

    private static string GetUniqueTargetPath(string path)
    {
        if (!File.Exists(path))
            return path;

        var directory = Path.GetDirectoryName(path)!;
        var fileName = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);

        for (var index = 2; ; index++)
        {
            var candidate = Path.Combine(directory, $"{fileName}_{index}{extension}");
            if (!File.Exists(candidate))
                return candidate;
        }
    }

    private static string SanitizeFileName(string value)
    {
        var name = Path.GetFileName(value);
        foreach (var invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');
        return string.IsNullOrWhiteSpace(name) ? "mod.bin" : name;
    }
}
