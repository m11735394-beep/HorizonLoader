using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed record GameInstallationInfo(
    string GamePath,
    GameEngineKind Engine,
    string GameVersion,
    string EngineVersion,
    IReadOnlyList<string> Evidence)
{
    public bool IsGodot2026 => Engine == GameEngineKind.Godot4;
    public bool IsUnity => Engine == GameEngineKind.Unity;
    public string EngineBadge => GameEngineInfo.GetBadge(Engine);
}

public sealed class GameVersionDetector
{
    private static readonly Regex VersionRegex = new(
        @"(?<!\d)(?<year>20\d{2})\.(?<month>\d{1,2})(?:\.(?<day>\d{1,2}))?(?:[a-z][A-Za-z0-9._-]*)?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public GameInstallationInfo Detect(string? gamePath)
    {
        var normalized = NormalizePath(gamePath);
        if (normalized is null || !Directory.Exists(normalized))
        {
            return new GameInstallationInfo(
                gamePath ?? string.Empty,
                GameEngineKind.Unknown,
                string.Empty,
                string.Empty,
                new[] { "Game directory is missing." });
        }

        var evidence = new List<string>();
        try
        {
            var unityPlayer = Path.Combine(normalized, "UnityPlayer.dll");
            var hasUnityPlayer = File.Exists(unityPlayer);
            var unityData = FindUnityDataDirectory(normalized);
            var hasManaged = unityData is not null &&
                             Directory.Exists(Path.Combine(unityData, "Managed"));

            if (hasUnityPlayer)
            {
                var unityVersion = ReadUnityPlayerVersion(unityPlayer);
                if (!string.IsNullOrWhiteSpace(unityVersion))
                    evidence.Add($"UnityPlayer.dll version: {unityVersion}");

                var buildMarker = ReadUnityBuildMarker(normalized);
                if (!string.IsNullOrWhiteSpace(buildMarker))
                    evidence.Add($"Unity build marker: {buildMarker}");

                var beta = IsModernUnity(unityVersion, buildMarker);
                evidence.Add(beta
                    ? "Modern Unity player detected; mapped to 2024 beta branch."
                    : "Legacy Unity player detected; mapped to 2023 Legacy branch.");

                return new GameInstallationInfo(
                    normalized,
                    GameEngineKind.Unity,
                    beta ? GameEngineInfo.UnityBetaBuild : GameEngineInfo.UnityLegacyBuild,
                    unityVersion,
                    evidence);
            }

            var godotMarkers = FindGodotMarkers(normalized);
            var godotPck = Directory.EnumerateFiles(normalized, "*.pck", SearchOption.TopDirectoryOnly)
                .Take(16)
                .ToArray();
            var tldPck = godotPck.Any(path =>
                Path.GetFileName(path).Equals("TheLongDrive.pck", StringComparison.OrdinalIgnoreCase));
            var tldExecutable = Directory.EnumerateFiles(normalized, "*.exe", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(path =>
                    Path.GetFileNameWithoutExtension(path).Contains("TheLongDrive", StringComparison.OrdinalIgnoreCase));

            if (!hasManaged && (tldPck || (tldExecutable is not null && godotMarkers.Count > 0)))
            {
                foreach (var pck in godotPck)
                    evidence.Add($"Godot PCK: {Path.GetFileName(pck)}");

                evidence.AddRange(godotMarkers);
                if (tldExecutable is not null)
                    evidence.Add($"Godot game executable: {Path.GetFileName(tldExecutable)}");

                return new GameInstallationInfo(
                    normalized,
                    GameEngineKind.Godot4,
                    GameEngineInfo.Godot2026Build,
                    DetectGodotVersion(normalized, tldExecutable),
                    evidence);
            }

            if (unityData is not null && hasManaged)
            {
                evidence.Add("Unity game data directory found without UnityPlayer.dll.");
                return new GameInstallationInfo(
                    normalized,
                    GameEngineKind.Unknown,
                    string.Empty,
                    string.Empty,
                    evidence);
            }

            return new GameInstallationInfo(
                normalized,
                GameEngineKind.Unknown,
                string.Empty,
                string.Empty,
                new[] { "No recognized Unity or Godot signature was found." });
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Game engine detection failed for '{normalized}': {ex.GetBaseException().Message}");
            evidence.Add($"Detection error: {ex.GetBaseException().Message}");
            return new GameInstallationInfo(
                normalized,
                GameEngineKind.Unknown,
                string.Empty,
                string.Empty,
                evidence);
        }
    }

    public static bool IsGodot2026(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        (value.Contains("Godot", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("new-test", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("godot2026", StringComparison.OrdinalIgnoreCase));

    public static GameEngineKind InferEngineFromCatalog(string? engine, string? supportedGameVersion, string? compatibility)
    {
        if (string.Equals(engine, "godot2026", StringComparison.OrdinalIgnoreCase))
            return GameEngineKind.Godot4;
        if (string.Equals(engine, "unity_beta", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(engine, "unity_legacy", StringComparison.OrdinalIgnoreCase))
            return GameEngineKind.Unity;

        var combined = $"{supportedGameVersion} {compatibility}";
        if (IsGodot2026(combined) ||
            combined.Contains(".pck", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("GDExtension", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("mod.json", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("main.gd", StringComparison.OrdinalIgnoreCase))
            return GameEngineKind.Godot4;

        return GameEngineKind.Unity;
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try { return Path.GetFullPath(path.Trim()); }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Game path normalization failed: {ex.GetBaseException().Message}");
            return null;
        }
    }

    private static string? FindUnityDataDirectory(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path, "*_Data", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(directory =>
                    File.Exists(Path.Combine(directory, "globalgamemanagers")) ||
                    Directory.Exists(Path.Combine(directory, "Managed")));
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Unity data directory detection failed: {ex.GetBaseException().Message}");
            return null;
        }
    }

    private static List<string> FindGodotMarkers(string path)
    {
        var markers = new List<string>();
        try
        {
            foreach (var name in new[]
            {
                "GodotSharp.dll",
                "godot.windows.opt.tools.x86_64.exe",
                "godot.windows.opt.x86_64.exe"
            })
            {
                if (File.Exists(Path.Combine(path, name)))
                    markers.Add($"Godot marker found: {name}");
            }

            foreach (var executable in Directory.EnumerateFiles(path, "*.exe", SearchOption.TopDirectoryOnly).Take(32))
            {
                var fileName = Path.GetFileName(executable);
                if (fileName.Contains("godot", StringComparison.OrdinalIgnoreCase))
                    markers.Add($"Godot executable marker: {fileName}");

                var signature = ReadAsciiSignature(executable, 2 * 1024 * 1024);
                if (signature.Contains("Godot Engine", StringComparison.OrdinalIgnoreCase))
                    markers.Add($"Godot engine signature found in: {fileName}");
            }
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Godot marker scan failed for '{path}': {ex.GetBaseException().Message}");
        }

        return markers.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string ReadUnityPlayerVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            foreach (var value in new[] { info.ProductVersion, info.FileVersion })
            {
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            }
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Unity version read failed: {ex.GetBaseException().Message}");
        }

        return string.Empty;
    }

    private static string ReadUnityBuildMarker(string gamePath)
    {
        var candidates = new[]
        {
            Path.Combine(gamePath, "TheLongDrive_Data", "globalgamemanagers"),
            Path.Combine(gamePath, "TheLongDrive_Data", "globalgamemanagers.assets")
        };

        foreach (var candidate in candidates)
        {
            if (!File.Exists(candidate))
                continue;

            try
            {
                using var stream = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var length = (int)Math.Min(stream.Length, 8 * 1024 * 1024);
                if (length <= 0)
                    continue;

                var bytes = new byte[length];
                var read = 0;
                while (read < length)
                {
                    var count = stream.Read(bytes, read, length - read);
                    if (count <= 0) break;
                    read += count;
                }

                var utf8 = Encoding.UTF8.GetString(bytes, 0, read);
                var ascii = Encoding.ASCII.GetString(bytes, 0, read);
                var text = utf8 + "\n" + ascii;

                var version = VersionRegex.Match(text);
                if (version.Success)
                    return version.Value;

                foreach (var token in new[] { "2024.11.26b_test", "2023.05.02d", "2023.05.02", "new-test" })
                {
                    if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
                        return token;
                }
            }
            catch (Exception ex)
            {
                LauncherLogger.Warning($"Unity build marker read failed for '{candidate}': {ex.GetBaseException().Message}");
            }
        }

        return string.Empty;
    }

    private static bool IsModernUnity(string unityVersion, string buildMarker)
    {
        if (ContainsModernMarker(buildMarker))
            return true;

        var match = Regex.Match(
            unityVersion ?? string.Empty,
            @"^(?<major>\d{4})\.(?<minor>\d+)",
            RegexOptions.CultureInvariant);

        return match.Success &&
               int.TryParse(match.Groups["major"].Value, out var year) &&
               year >= 2021;
    }

    private static bool ContainsModernMarker(string value) =>
        value.Contains("2024.11.26", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("2024", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("test", StringComparison.OrdinalIgnoreCase);

    private static string DetectGodotVersion(string gamePath, string? executablePath)
    {
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            var signature = ReadAsciiSignature(executablePath, 8 * 1024 * 1024);
            var version = Regex.Match(
                signature,
                @"Godot(?:\s+Engine)?[^0-9]{0,20}(?<version>4\.\d+(?:\.\d+)?)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            if (version.Success)
                return version.Groups["version"].Value;

            if (signature.Contains("4.8", StringComparison.OrdinalIgnoreCase))
                return "4.8";
        }

        var overridePath = Path.Combine(gamePath, "override.cfg");
        if (File.Exists(overridePath))
        {
            try
            {
                var text = File.ReadAllText(overridePath);
                if (text.Contains("gl_compatibility", StringComparison.OrdinalIgnoreCase))
                    return "4.x";
            }
            catch (Exception ex)
            {
                LauncherLogger.Warning($"Godot override.cfg read failed: {ex.GetBaseException().Message}");
            }
        }

        return "4.x";
    }

    private static string ReadAsciiSignature(string path, int maxBytes)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var length = (int)Math.Min(stream.Length, maxBytes);
            if (length <= 0)
                return string.Empty;

            var buffer = new byte[length];
            var read = stream.Read(buffer, 0, length);
            return Encoding.ASCII.GetString(buffer, 0, read);
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Binary signature read failed for '{path}': {ex.GetBaseException().Message}");
            return string.Empty;
        }
    }
}
