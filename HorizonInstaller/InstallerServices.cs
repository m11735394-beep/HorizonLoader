using System.IO;
using System.Net.Http;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace HorizonInstaller;

public static class InstallerServices
{
    public static string InstallerVersion =>
        typeof(InstallerServices).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private const string UninstallRegistryPath =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HorizonLoader";

    private const string LatestReleaseApiUrl =
        "https://api.github.com/repos/m11735394-beep/HorizonLoader/releases/latest";

    private const string ReleaseAssetName = "HorizonLoader-win-x64.zip";

    private static readonly HttpClient GitHubClient = CreateGitHubClient();

    public static string DefaultInstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HorizonLoader");

    public static string UserDataDirectory => DefaultInstallDirectory;

    public static string UserConfigPath => Path.Combine(UserDataDirectory, "config.json");

    public static string UserCacheDirectory => Path.Combine(UserDataDirectory, "cache");

    public static string InstallerFileName => "Uninstall.exe";

    public static string GetInstallerPayloadResourceName()
    {
        var assembly = Assembly.GetExecutingAssembly();
        return assembly.GetManifestResourceNames()
            .FirstOrDefault(name => string.Equals(name, "HorizonPayload.zip", StringComparison.OrdinalIgnoreCase))
            ?? string.Empty;
    }

    public static bool VerifyWebInstaller()
    {
        return GetInstallerPayloadResourceName().Length == 0 &&
               Uri.TryCreate(LatestReleaseApiUrl, UriKind.Absolute, out var uri) &&
               uri.Scheme == Uri.UriSchemeHttps;
    }

    public static async Task InstallAsync(
        string installDirectory,
        bool createDesktopShortcut,
        bool createStartMenuShortcut,
        string language,
        IProgress<InstallerProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryCloseLauncher(out var closeError))
            throw new InvalidOperationException(closeError);

        var temporaryArchive = Path.Combine(
            Path.GetTempPath(),
            "HorizonLoader-" + Guid.NewGuid().ToString("N") + ".zip");

        try
        {
            ReportProgress(progress, 0.01d, InstallerLocalization.Get(language, "connecting"));

            var release = await GetLatestReleaseAssetAsync(cancellationToken).ConfigureAwait(false);
            await DownloadReleaseAssetAsync(
                release.DownloadUri,
                release.TagName,
                release.Size,
                temporaryArchive,
                language,
                progress,
                cancellationToken).ConfigureAwait(false);

            Directory.CreateDirectory(installDirectory);
            ReportProgress(progress, 0.78d, InstallerLocalization.Get(language, "extracting"));

            await ExtractArchiveAsync(
                temporaryArchive,
                installDirectory,
                language,
                progress,
                cancellationToken).ConfigureAwait(false);

            ReportProgress(progress, 0.96d, InstallerLocalization.Get(language, "finalizing"));

            var currentInstaller = Process.GetCurrentProcess().MainModule?.FileName ?? Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentInstaller))
                throw new InvalidOperationException("Could not resolve the current installer executable.");

            var uninstallPath = Path.Combine(installDirectory, InstallerFileName);
            if (!string.Equals(
                    Path.GetFullPath(currentInstaller),
                    Path.GetFullPath(uninstallPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(currentInstaller, uninstallPath, overwrite: true);
            }

            RegisterUninstall(installDirectory, uninstallPath, release.TagName);
            CreateOrRemoveShortcuts(installDirectory, createDesktopShortcut, createStartMenuShortcut);
            ReportProgress(progress, 1d, InstallerLocalization.Get(language, "installComplete"));
        }
        finally
        {
            TryDeleteFile(temporaryArchive);
        }
    }

    private static HttpClient CreateGitHubClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression =
                DecompressionMethods.GZip |
                DecompressionMethods.Deflate |
                DecompressionMethods.Brotli
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonInstaller");
        client.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static async Task<(string TagName, Uri DownloadUri, long Size)> GetLatestReleaseAssetAsync(
        CancellationToken cancellationToken)
    {
        using var response = await GitHubClient.GetAsync(
            LatestReleaseApiUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var responseStream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(
            responseStream,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var root = document.RootElement;
        var tagName = root.TryGetProperty("tag_name", out var tagElement)
            ? tagElement.GetString() ?? "latest"
            : "latest";

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("GitHub did not return a release asset list.");

        JsonElement selectedAsset = default;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.TryGetProperty("name", out var nameElement) &&
                string.Equals(nameElement.GetString(), ReleaseAssetName, StringComparison.OrdinalIgnoreCase))
            {
                selectedAsset = asset;
                break;
            }
        }

        if (selectedAsset.ValueKind == JsonValueKind.Undefined)
            throw new FileNotFoundException(
                $"The latest GitHub release does not contain {ReleaseAssetName}. Please try again later.");

        var downloadUrl = selectedAsset.TryGetProperty("browser_download_url", out var urlElement)
            ? urlElement.GetString()
            : null;
        var size = selectedAsset.TryGetProperty("size", out var sizeElement) &&
                   sizeElement.TryGetInt64(out var parsedSize)
            ? parsedSize
            : 0L;

        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var downloadUri) ||
            downloadUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidDataException("GitHub returned an invalid release download URL.");
        }

        if (size <= 0)
            throw new InvalidDataException("GitHub returned an invalid release archive size.");

        return (tagName, downloadUri, size);
    }

    private static async Task DownloadReleaseAssetAsync(
        Uri downloadUri,
        string tagName,
        long expectedSize,
        string destinationPath,
        string language,
        IProgress<InstallerProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, downloadUri);
        using var response = await GitHubClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var totalBytes = expectedSize > 0
            ? expectedSize
            : response.Content.Headers.ContentLength ?? 0L;
        if (totalBytes <= 0)
            throw new InvalidDataException("GitHub did not provide the release archive size.");

        var template = InstallerLocalization.Get(language, "downloading");
        var downloadedBytes = 0L;
        var buffer = new byte[128 * 1024];

        await using var source = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        await using var target = new FileStream(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            buffer.Length,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
                break;

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            downloadedBytes += read;

            var ratio = Math.Clamp(downloadedBytes / (double)totalBytes, 0d, 1d);
            var status = string.Format(
                CultureInfo.InvariantCulture,
                template,
                tagName,
                downloadedBytes / (1024d * 1024d),
                totalBytes / (1024d * 1024d));
            ReportProgress(progress, 0.03d + ratio * 0.70d, status);
        }

        await target.FlushAsync(cancellationToken).ConfigureAwait(false);
        if (downloadedBytes != totalBytes)
        {
            throw new InvalidDataException(
                $"The downloaded release archive is incomplete ({downloadedBytes} of {totalBytes} bytes).");
        }
    }

    private static async Task ExtractArchiveAsync(
        string archivePath,
        string installDirectory,
        string language,
        IProgress<InstallerProgress>? progress,
        CancellationToken cancellationToken)
    {
        await using var archiveStream = new FileStream(
            archivePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: false);

        var files = archive.Entries
            .Where(entry => !string.IsNullOrEmpty(entry.Name))
            .ToList();
        if (files.Count == 0 ||
            !files.Any(entry => string.Equals(
                entry.FullName.Replace('/', '\\'),
                "HorizonLoader.exe",
                StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException(
                "The downloaded release archive is empty or does not contain HorizonLoader.exe.");
        }

        var totalBytes = Math.Max(1L, files.Sum(entry => entry.Length));
        long processedBytes = 0;
        var status = InstallerLocalization.Get(language, "extracting");
        var buffer = new byte[128 * 1024];

        foreach (var entry in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = GetSafeDestination(installDirectory, entry.FullName);
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(parent))
                Directory.CreateDirectory(parent);

            await using var source = entry.Open();
            await using var target = new FileStream(
                destination,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                buffer.Length,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            long entryBytes = 0;
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                    break;

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                entryBytes += read;
            }

            processedBytes += entryBytes;
            ReportProgress(
                progress,
                0.78d + (0.16d * Math.Clamp(processedBytes / (double)totalBytes, 0d, 1d)),
                status);
        }
    }

    private static void ReportProgress(
        IProgress<InstallerProgress>? progress,
        double fraction,
        string status)
    {
        progress?.Report(new InstallerProgress(Math.Clamp(fraction, 0d, 1d), status));
    }

    public static void Uninstall(
        string installDirectory,
        bool removeUserData,
        IProgress<double>? progress = null,
        Action<string>? status = null)
    {
        if (!TryCloseLauncher(out var closeError))
            throw new InvalidOperationException(closeError);

        RemoveShortcuts(installDirectory);
        RemoveUninstallRegistryEntry();

        var normalizedInstall = Path.GetFullPath(installDirectory).TrimEnd(Path.DirectorySeparatorChar);
        var normalizedData = Path.GetFullPath(UserDataDirectory).TrimEnd(Path.DirectorySeparatorChar);

        string? preserveRoot = null;
        string? preserveConfig = null;
        string? preserveCache = null;

        if (!removeUserData &&
            string.Equals(normalizedInstall, normalizedData, StringComparison.OrdinalIgnoreCase))
        {
            preserveRoot = Path.Combine(Path.GetTempPath(), "HorizonLoader-Preserve-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(preserveRoot);

            if (File.Exists(UserConfigPath))
            {
                preserveConfig = Path.Combine(preserveRoot, "config.json");
                Directory.Move(UserConfigPath, preserveConfig);
            }

            if (Directory.Exists(UserCacheDirectory))
            {
                preserveCache = Path.Combine(preserveRoot, "cache");
                Directory.Move(UserCacheDirectory, preserveCache);
            }
        }
        else if (removeUserData)
        {
            TryDeleteFile(UserConfigPath);
            TryDeleteDirectory(UserCacheDirectory);
        }

        status?.Invoke("Removing HorizonLoader files");
        progress?.Report(0.12d);

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        psi.ArgumentList.Add("/c");

        if (removeUserData || !string.Equals(normalizedInstall, normalizedData, StringComparison.OrdinalIgnoreCase))
        {
            psi.ArgumentList.Add($"timeout /t 2 /nobreak >nul & rmdir /s /q \"{normalizedInstall}\"");
        }
        else
        {
            if (preserveRoot is null)
                throw new InvalidOperationException("Failed to prepare user data preservation.");

            var restoreCommands = $"if not exist \"{normalizedInstall}\" mkdir \"{normalizedInstall}\"";
            if (preserveConfig is not null)
                restoreCommands += $" & move /Y \"{preserveConfig}\" \"{UserConfigPath}\" >nul";
            if (preserveCache is not null)
                restoreCommands += $" & move /Y \"{preserveCache}\" \"{UserCacheDirectory}\" >nul";

            restoreCommands += $" & rmdir /s /q \"{preserveRoot}\"";
            psi.ArgumentList.Add($"timeout /t 2 /nobreak >nul & rmdir /s /q \"{normalizedInstall}\" & {restoreCommands}");
        }

        Process.Start(psi);
        progress?.Report(1d);
        status?.Invoke("Uninstall scheduled");
    }

    public static bool TryChooseFolder(string initialPath, out string selectedPath)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "HorizonLoader",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(initialPath)
                ? initialPath
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ShowNewFolderButton = true
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK &&
            !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            selectedPath = dialog.SelectedPath;
            return true;
        }

        selectedPath = initialPath;
        return false;
    }

    private static string GetSafeDestination(string root, string relativePath)
    {
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var normalizedRelative = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var destination = Path.GetFullPath(Path.Combine(normalizedRoot, normalizedRelative));

        if (!destination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Unsafe payload path: {relativePath}");

        return destination;
    }

    private static void RegisterUninstall(string installDirectory, string uninstallPath, string? releaseTag = null)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallRegistryPath);
        if (key is null)
            throw new InvalidOperationException("Could not register HorizonLoader in the current user uninstall registry.");

        var version = !string.IsNullOrWhiteSpace(releaseTag)
            ? releaseTag.TrimStart('v', 'V')
            : InstallerVersion;
        var launcherPath = Path.Combine(installDirectory, "HorizonLoader.exe");

        key.SetValue("DisplayName", "HorizonLoader");
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "HorizonLoader Open Source");
        key.SetValue("InstallLocation", installDirectory);
        key.SetValue("DisplayIcon", launcherPath);
        key.SetValue("UninstallString", $"\"{uninstallPath}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{uninstallPath}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void RemoveUninstallRegistryEntry()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistryPath, throwOnMissingSubKey: false);
        }
        catch
        {
            // Best effort cleanup; the installer must never fail only because HKCU cleanup was blocked.
        }
    }

    private static void CreateOrRemoveShortcuts(
        string installDirectory,
        bool desktopShortcut,
        bool startMenuShortcut)
    {
        RemoveShortcuts(installDirectory);

        var target = Path.Combine(installDirectory, "HorizonLoader.exe");
        if (!File.Exists(target))
            return;

        if (desktopShortcut)
        {
            CreateShortcut(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "HorizonLoader.lnk"),
                target,
                installDirectory);
        }

        if (startMenuShortcut)
        {
            var programs = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                "Programs",
                "HorizonLoader");
            Directory.CreateDirectory(programs);

            CreateShortcut(
                Path.Combine(programs, "HorizonLoader.lnk"),
                target,
                installDirectory);
        }
    }

    private static void RemoveShortcuts(string installDirectory)
    {
        TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "HorizonLoader.lnk"));

        var startMenuDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            "Programs",
            "HorizonLoader");

        TryDeleteFile(Path.Combine(startMenuDirectory, "HorizonLoader.lnk"));
        TryDeleteDirectory(startMenuDirectory);
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDirectory)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows Script Host is unavailable; shortcuts could not be created.");

        object? shell = null;
        object? shortcut = null;

        try
        {
            shell = Activator.CreateInstance(shellType)
                ?? throw new InvalidOperationException("Could not create WScript.Shell.");

            shortcut = shellType.InvokeMember(
                "CreateShortcut",
                System.Reflection.BindingFlags.InvokeMethod,
                binder: null,
                target: shell,
                args: new object[] { shortcutPath });

            var shortcutObject = shortcut ?? throw new InvalidOperationException("Could not create the desktop shortcut.");
            var shortcutType = shortcutObject.GetType();
            shortcutType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcutObject, new object[] { targetPath });
            shortcutType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcutObject, new object[] { workingDirectory });
            shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcutObject, new object[] { targetPath + ",0" });
            shortcutType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, shortcutObject, new object[] { "HorizonLoader — Mod Manager for The Long Drive" });
            shortcutType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcutObject, Array.Empty<object>());
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut))
                Marshal.FinalReleaseComObject(shortcut);
            if (shell is not null && Marshal.IsComObject(shell))
                Marshal.FinalReleaseComObject(shell);
        }
    }

    private static bool TryCloseLauncher(out string error)
    {
        var processes = Process.GetProcessesByName("HorizonLoader");
        foreach (var process in processes)
        {
            try
            {
                if (process.HasExited)
                    continue;

                _ = process.CloseMainWindow();
                if (!process.WaitForExit(2500))
                {
                    error = "Please close HorizonLoader first, then run the setup again.";
                    return false;
                }
            }
            finally
            {
                process.Dispose();
            }
        }

        error = string.Empty;
        return true;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best effort cleanup.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }
}

public sealed record InstallerProgress(double Fraction, string Status);
