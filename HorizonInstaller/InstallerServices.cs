using System.IO;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace HorizonInstaller;

public static class InstallerServices
{
    private const string UninstallRegistryPath =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HorizonLoader";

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

    public static bool VerifyPayload()
    {
        try
        {
            using var stream = OpenPayload();
            if (stream is null)
                return false;

            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            return archive.Entries.Any(entry =>
                string.Equals(entry.FullName.Replace('/', '\\'), "HorizonLoader.exe", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public static void Install(
        string installDirectory,
        bool createDesktopShortcut,
        bool createStartMenuShortcut,
        Action<string>? status = null,
        IProgress<double>? progress = null)
    {
        if (!TryCloseLauncher(out var closeError))
            throw new InvalidOperationException(closeError);

        Directory.CreateDirectory(installDirectory);

        using var payload = OpenPayload()
            ?? throw new InvalidOperationException("The HorizonLoader payload is missing from this setup package.");

        using var archive = new ZipArchive(payload, ZipArchiveMode.Read, leaveOpen: false);
        var files = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name)).ToList();
        if (files.Count == 0)
            throw new InvalidOperationException("The HorizonLoader payload is empty.");

        long totalBytes = Math.Max(1L, files.Sum(entry => entry.Length));
        long processedBytes = 0;

        foreach (var entry in files)
        {
            var destination = GetSafeDestination(installDirectory, entry.FullName);
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(parent))
                Directory.CreateDirectory(parent);

            status?.Invoke($"Installing {entry.FullName}");
            using var source = entry.Open();
            using var target = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true);
            source.CopyTo(target);

            processedBytes += entry.Length;
            progress?.Report(Math.Min(1d, processedBytes / (double)totalBytes));
        }

        var currentInstaller = Process.GetCurrentProcess().MainModule?.FileName ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentInstaller))
            throw new InvalidOperationException("Could not resolve the current installer executable.");

        var uninstallPath = Path.Combine(installDirectory, InstallerFileName);
        if (!string.Equals(Path.GetFullPath(currentInstaller), Path.GetFullPath(uninstallPath), StringComparison.OrdinalIgnoreCase))
            File.Copy(currentInstaller, uninstallPath, overwrite: true);

        RegisterUninstall(installDirectory, uninstallPath);
        CreateOrRemoveShortcuts(installDirectory, createDesktopShortcut, createStartMenuShortcut);

        progress?.Report(1d);
        status?.Invoke("Installation complete");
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

    private static Stream? OpenPayload()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var name = GetInstallerPayloadResourceName();
        return string.IsNullOrWhiteSpace(name)
            ? null
            : assembly.GetManifestResourceStream(name);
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

    private static void RegisterUninstall(string installDirectory, string uninstallPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallRegistryPath);
        if (key is null)
            throw new InvalidOperationException("Could not register HorizonLoader in the current user uninstall registry.");

        var version = typeof(InstallerServices).Assembly.GetName().Version?.ToString(3) ?? "1.1.0";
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