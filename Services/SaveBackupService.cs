using System.IO;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed record SaveBackupResult(
    bool Succeeded,
    int SourceDirectories,
    int FilesCopied,
    string BackupDirectory,
    IReadOnlyList<string> Warnings);

public sealed class SaveBackupService
{
    private const int MaxBackups = 5;

    public async Task<SaveBackupResult> BackupBeforeLaunchAsync(
        string? gamePath,
        string? branch,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(
            () => BackupCore(gamePath, branch, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    public IReadOnlyList<string> DiscoverSaveRoots(string? gamePath)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(documents))
        {
            result.Add(Path.Combine(documents, "TheLongDrive", "Saves"));
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            var godotRoot = Path.Combine(appData, "Godot", "app_userdata");
            result.Add(Path.Combine(godotRoot, "The Long Drive"));
            result.Add(Path.Combine(godotRoot, "TheLongDrive"));
            result.Add(Path.Combine(godotRoot, "The Long Drive", "Saves"));
        }

        if (!string.IsNullOrWhiteSpace(gamePath))
        {
            var normalized = Path.GetFullPath(gamePath);
            foreach (var relative in new[]
            {
                "Saves",
                "save",
                "saves",
                "user_data",
                "user",
                "userdata"
            })
            {
                result.Add(Path.Combine(normalized, relative));
            }
        }

        return result
            .Where(Directory.Exists)
            .Where(ContainsFiles)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private SaveBackupResult BackupCore(
        string? gamePath,
        string? branch,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var roots = DiscoverSaveRoots(gamePath);
        if (roots.Count == 0)
        {
            return new SaveBackupResult(
                false,
                0,
                0,
                string.Empty,
                new[] { "No save directory was found." });
        }

        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader",
            "SaveBackups",
            SanitizePathPart(string.IsNullOrWhiteSpace(branch) ? "Unknown" : branch));

        Directory.CreateDirectory(root);

        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss_fff");
        var target = Path.Combine(root, $"Backup_{stamp}");
        Directory.CreateDirectory(target);

        var warnings = new List<string>();
        var filesCopied = 0;

        foreach (var source in roots)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var sourceName = Path.GetFileName(
                    source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrWhiteSpace(sourceName))
                    sourceName = "SaveRoot";

                var targetRoot = GetUniqueDirectory(Path.Combine(target, SanitizePathPart(sourceName)));
                filesCopied += CopyDirectory(source, targetRoot, ct);
            }
            catch (Exception ex)
            {
                warnings.Add($"{source}: {ex.GetBaseException().Message}");
            }
        }

        PruneBackups(root, ct);

        var succeeded = filesCopied > 0;
        if (!succeeded)
        {
            try { Directory.Delete(target, true); } catch { }
        }

        return new SaveBackupResult(
            succeeded,
            roots.Count,
            filesCopied,
            succeeded ? target : string.Empty,
            warnings);
    }

    private static int CopyDirectory(string source, string target, CancellationToken ct)
    {
        Directory.CreateDirectory(target);
        var count = 0;

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, directory);
            Directory.CreateDirectory(Path.Combine(target, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, file);
            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, true);
            count++;
        }

        return count;
    }

    private static void PruneBackups(string root, CancellationToken ct)
    {
        var backups = Directory.EnumerateDirectories(root, "Backup_*", SearchOption.TopDirectoryOnly)
            .Select(path => new DirectoryInfo(path))
            .OrderByDescending(directory => directory.LastWriteTimeUtc)
            .Skip(MaxBackups)
            .ToList();

        foreach (var directory in backups)
        {
            ct.ThrowIfCancellationRequested();
            try { directory.Delete(true); } catch { }
        }
    }

    private static bool ContainsFiles(string directory)
    {
        try { return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Any(); }
        catch { return false; }
    }

    private static string GetUniqueDirectory(string path)
    {
        if (!Directory.Exists(path))
            return path;

        for (var index = 2; ; index++)
        {
            var candidate = path + "_" + index;
            if (!Directory.Exists(candidate))
                return candidate;
        }
    }

    private static string SanitizePathPart(string value)
    {
        var sanitized = value.Trim();
        foreach (var invalid in Path.GetInvalidFileNameChars())
            sanitized = sanitized.Replace(invalid, '_');
        return string.IsNullOrWhiteSpace(sanitized) ? "Unknown" : sanitized;
    }
}
