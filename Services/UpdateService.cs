using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace HorizonLoader.Services;

public sealed class UpdateService
{
    private static readonly TimeSpan ProcessLaunchGrace = TimeSpan.FromMilliseconds(150);

    public static string? NormalizeSha256Digest(string? value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            normalized = normalized.Substring("sha256:".Length).Trim();

        return normalized.Length == 64 && normalized.All(Uri.IsHexDigit)
            ? normalized.ToLowerInvariant()
            : null;
    }

    public string StartLauncherUpdate(string stagingDirectory)
    {
        if (string.IsNullOrWhiteSpace(stagingDirectory))
            throw new ArgumentException("The update staging directory is required.", nameof(stagingDirectory));

        var sourceDirectory = Path.GetFullPath(stagingDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var targetDirectory = Path.GetFullPath(AppContext.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (string.Equals(sourceDirectory, targetDirectory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The update source and installation directories must be different.");

        var stagedExecutable = Path.Combine(sourceDirectory, "HorizonLoader.exe");
        var stagedOverlay = Path.Combine(sourceDirectory, "HorizonInGameMenu.dll");
        var stagedRuntime = Path.Combine(sourceDirectory, "HorizonCore.Runtime.dll");
        if (!File.Exists(stagedExecutable) || !File.Exists(stagedOverlay))
            throw new InvalidDataException("The staged release is incomplete.");

        // Current releases always ship the runtime beside HorizonLoader.exe. A
        // legacy/malformed release must still be installable, however, because
        // ModService can continue with the existing game runtime copy.
        if (!File.Exists(stagedRuntime))
        {
            Trace.TraceWarning(
                "HorizonLoader updater: staged HorizonCore.Runtime.dll is missing; preserving the existing runtime on the next game launch.");
        }

        // The executable launched after copying must be the file in the real install
        // directory, never the executable inside the temporary staging directory.
        var targetExecutable = Path.Combine(targetDirectory, "HorizonLoader.exe");

        var updaterRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader");
        Directory.CreateDirectory(updaterRoot);

        var logPath = Path.Combine(
            updaterRoot,
            "update-robocopy-" + Guid.NewGuid().ToString("N") + ".log");
        var currentProcessId = Environment.ProcessId;

        var script = BuildPowerShellScript(
            sourceDirectory,
            targetDirectory,
            targetExecutable,
            logPath,
            currentProcessId);

        // Windows PowerShell 5.1 may read UTF-8 script files without a BOM using
        // the active ANSI code page. Pass the entire script as Base64 UTF-16LE
        // (-EncodedCommand) so Cyrillic and spaced paths are preserved exactly.
        var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

        try
        {
            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe");
            if (!File.Exists(powershell))
                powershell = "powershell.exe";

            var startInfo = new ProcessStartInfo
            {
                FileName = powershell,
                WorkingDirectory = updaterRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            startInfo.ArgumentList.Add("-NoLogo");
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-EncodedCommand");
            startInfo.ArgumentList.Add(encodedCommand);

            var updaterProcess = Process.Start(startInfo)
                ?? throw new InvalidOperationException("The launcher updater process could not be started.");

            updaterProcess.Dispose();
            Thread.Sleep(ProcessLaunchGrace);
            return logPath;
        }
        catch
        {
            throw;
        }
    }

    private static string BuildPowerShellScript(
        string sourceDirectory,
        string targetDirectory,
        string targetExecutable,
        string logPath,
        int parentProcessId)
    {
        var source = PsQuote(sourceDirectory);
        var target = PsQuote(targetDirectory);
        var executable = PsQuote(targetExecutable);
        var log = PsQuote(logPath);

        var script = new StringBuilder(4096);
        script.AppendLine("$ErrorActionPreference = 'Stop'");
        script.AppendLine("$SourceDir = " + source);
        script.AppendLine("$TargetDir = " + target);
        script.AppendLine("$TargetExe = " + executable);
        script.AppendLine("$LogPath = " + log);
        script.AppendLine("$ParentPid = " + parentProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        script.AppendLine();
        script.AppendLine("New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null");
        script.AppendLine();
        script.AppendLine("while (Get-Process -Id $ParentPid -ErrorAction SilentlyContinue) {");
        script.AppendLine("    Start-Sleep -Milliseconds 250");
        script.AppendLine("}");
        script.AppendLine();
        script.AppendLine("$robocopy = Join-Path $env:SystemRoot 'System32\\robocopy.exe'");
        script.AppendLine("if (-not (Test-Path -LiteralPath $robocopy)) {");
        script.AppendLine("    throw 'robocopy.exe was not found.'");
        script.AppendLine("}");
        script.AppendLine();
        script.AppendLine("& $robocopy $SourceDir $TargetDir /E /COPY:DAT /DCOPY:DAT /R:60 /W:1 /XJ /NFL /NDL /NJH /NJS /NP \"/LOG:$LogPath\"");
        script.AppendLine("$robocopyExitCode = $LASTEXITCODE");
        script.AppendLine();
        script.AppendLine("if ($robocopyExitCode -ge 8) {");
        script.AppendLine("    Add-Content -LiteralPath $LogPath -Value (\"HorizonLoader updater: robocopy failed with exit code \" + $robocopyExitCode)");
        script.AppendLine("    throw \"Robocopy failed with exit code $robocopyExitCode.\"");
        script.AppendLine("}");
        script.AppendLine();
        // Keep the one-second settling delay after Robocopy and before restart.
        script.AppendLine("Start-Sleep -Milliseconds 1000");
        script.AppendLine();
        script.AppendLine("if (-not (Test-Path -LiteralPath $TargetExe)) {");
        script.AppendLine("    throw 'Updated HorizonLoader.exe was not found in the target directory.'");
        script.AppendLine("}");
        script.AppendLine();
        script.AppendLine("Start-Process -FilePath $TargetExe -WorkingDirectory $TargetDir | Out-Null");
        script.AppendLine();
        // Give the new launcher time to initialize before removing its staged source.
        script.AppendLine("Start-Sleep -Milliseconds 500");
        script.AppendLine("Remove-Item -LiteralPath $SourceDir -Recurse -Force -ErrorAction SilentlyContinue");
        return script.ToString();
    }

    private static string PsQuote(string value) =>
        "'" + value.Replace("'", "''") + "'";
}
