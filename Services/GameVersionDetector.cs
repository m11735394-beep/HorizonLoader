using System.IO;
using System.Diagnostics;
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

            var pckFiles = Directory.EnumerateFiles(normalized, "*.pck", SearchOption.TopDirectoryOnly)
                .Take(16)
                .ToArray();
            var godotMarkers = FindGodotMarkers(normalized);

            if (!hasUnityPlayer && (pckFiles.Length > 0 || godotMarkers.Count > 0 || !hasManaged))
            {
                if (pckFiles.Length > 0)
                    evidence.Add($"{pckFiles.Length} Godot PCK file(s) found.");
                evidence.AddRange(godotMarkers);
                if (!hasUnityPlayer)
                    evidence.Add("UnityPlayer.dll is absent.");
                if (!hasManaged)
                    evidence.Add("Unity managed data directory is absent.");

                return new GameInstallationInfo(
                    normalized,
                    GameEngineKind.Godot4,
                    GameEngineInfo.Godot2026Build,
                    DetectGodotVersion(normalized),
                    evidence);
            }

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

            return new GameInstallationInfo(
                normalized,
                GameEngineKind.Unknown,
                string.Empty,
                string.Empty,
                new[] { "No recognized Unity or Godot signature was found." });
        }
        catch (Exception ex)
        {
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
            combined.Contains("GDExtension", StringComparison.OrdinalIgnoreCase))
            return GameEngineKind.Godot4;

        return GameEngineKind.Unity;
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try { return Path.GetFullPath(path.Trim()); }
        catch { return null; }
    }

    private static string? FindUnityDataDirectory(string path) =>
        Directory.EnumerateDirectories(path, "*_Data", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(directory =>
                File.Exists(Path.Combine(directory, "globalgamemanagers")) ||
                Directory.Exists(Path.Combine(directory, "Managed")));

    private static List<string> FindGodotMarkers(string path)
    {
        var markers = new List<string>();

        try
        {
            foreach (var name in new[] { "GodotSharp.dll", "godot.windows.opt.tools.x86_64.exe", "godot.windows.opt.x86_64.exe" })
            {
                if (File.Exists(Path.Combine(path, name)))
                    markers.Add($"Godot marker found: {name}");
            }

            foreach (var executable in Directory.EnumerateFiles(path, "*.exe", SearchOption.TopDirectoryOnly).Take(32))
            {
                var fileName = Path.GetFileName(executable);
                if (fileName.Contains("godot", StringComparison.OrdinalIgnoreCase))
                    markers.Add($"Godot executable marker: {fileName}");
            }
        }
        catch
        {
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
        catch
        {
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
            catch
            {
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

    private static string DetectGodotVersion(string gamePath)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(gamePath, "*.exe", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(file);
                if (!name.Contains("godot", StringComparison.OrdinalIgnoreCase))
                    continue;

                var version = ReadUnityPlayerVersion(file);
                if (!string.IsNullOrWhiteSpace(version))
                    return version;
            }
        }
        catch
        {
        }

        return "4.x";
    }
}
