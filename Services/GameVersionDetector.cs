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
    private static readonly string[] GodotGameMarkers =
    [
        "2026 Godot Engine",
        "new-test",
        "godot2026"
    ];

    private static readonly string[] UnityBetaBuildMarkers =
    [
        "2024.11.26b_test",
        "2024.11.26",
        "2024-11-26"
    ];

    private static readonly string[] UnityLegacyBuildMarkers =
    [
        "2023.05.02d",
        "2023.05.02",
        "2023-05-02"
    ];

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

            var pckFiles = Directory.EnumerateFiles(
                    normalized,
                    "*.pck",
                    SearchOption.TopDirectoryOnly)
                .Take(16)
                .ToArray();

            var godotMarkers = FindGodotMarkers(normalized);

            // Do not infer Godot solely from the absence of Unity's Managed folder.
            // A broken/partial/unknown game installation can legitimately have no
            // Managed directory. A Godot classification requires an actual Godot
            // signature such as a PCK, project.godot, or known Godot executable.
            if (!hasUnityPlayer && (pckFiles.Length > 0 || godotMarkers.Count > 0))
            {
                if (pckFiles.Length > 0)
                    evidence.Add($"{pckFiles.Length} Godot PCK file(s) found.");

                evidence.AddRange(godotMarkers);
                evidence.Add("UnityPlayer.dll is absent.");

                return new GameInstallationInfo(
                    normalized,
                    GameEngineKind.Godot4,
                    GameEngineInfo.Godot2026Build,
                    DetectGodotVersion(normalized),
                    evidence);
            }

            if (hasUnityPlayer)
            {
                var unityVersion = ReadFileVersion(unityPlayer);
                if (!string.IsNullOrWhiteSpace(unityVersion))
                    evidence.Add($"UnityPlayer.dll version: {unityVersion}");

                var buildMarker = ReadUnityBuildMarker(normalized);
                if (!string.IsNullOrWhiteSpace(buildMarker))
                    evidence.Add($"Unity game build marker: {buildMarker}");

                var branch = DetectUnityBranch(unityVersion, buildMarker);
                evidence.Add(branch == GameEngineInfo.UnityBetaBuild
                    ? "2024 Unity beta branch detected."
                    : "Unity installation mapped to 2023 Legacy by safe fallback.");

                return new GameInstallationInfo(
                    normalized,
                    GameEngineKind.Unity,
                    branch,
                    unityVersion,
                    evidence);
            }

            evidence.Add("No recognized UnityPlayer.dll or Godot signature was found.");

            return new GameInstallationInfo(
                normalized,
                GameEngineKind.Unknown,
                string.Empty,
                string.Empty,
                evidence);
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

    public static GameEngineKind InferEngineFromCatalog(
        string? engine,
        string? supportedGameVersion,
        string? compatibility)
    {
        if (string.Equals(engine, "godot2026", StringComparison.OrdinalIgnoreCase))
            return GameEngineKind.Godot4;

        if (string.Equals(engine, "unity_beta", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(engine, "unity_legacy", StringComparison.OrdinalIgnoreCase))
        {
            return GameEngineKind.Unity;
        }

        var combined = $"{supportedGameVersion} {compatibility}";

        if (IsGodot2026(combined) ||
            combined.Contains(".pck", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("GDExtension", StringComparison.OrdinalIgnoreCase))
        {
            return GameEngineKind.Godot4;
        }

        if (combined.Contains("Unity", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("BepInEx", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("TLDLoader", StringComparison.OrdinalIgnoreCase))
        {
            return GameEngineKind.Unity;
        }

        return GameEngineKind.Unknown;
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return null;
        }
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
            foreach (var name in new[]
                     {
                         "project.godot",
                         "GodotSharp.dll",
                         "godot.windows.opt.tools.x86_64.exe",
                         "godot.windows.opt.x86_64.exe"
                     })
            {
                if (File.Exists(Path.Combine(path, name)))
                    markers.Add($"Godot marker found: {name}");
            }

            foreach (var executable in Directory.EnumerateFiles(
                         path,
                         "*.exe",
                         SearchOption.TopDirectoryOnly).Take(64))
            {
                var fileName = Path.GetFileName(executable);

                if (fileName.Contains("godot", StringComparison.OrdinalIgnoreCase))
                    markers.Add($"Godot executable marker: {fileName}");

                try
                {
                    var product = FileVersionInfo.GetVersionInfo(executable).ProductName;
                    var description = FileVersionInfo.GetVersionInfo(executable).FileDescription;

                    if ((product?.Contains("Godot", StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (description?.Contains("Godot", StringComparison.OrdinalIgnoreCase) ?? false))
                    {
                        markers.Add($"Godot PE metadata marker: {fileName}");
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return markers
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ReadFileVersion(string path)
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
                using var stream = new FileStream(
                    candidate,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite);

                var length = (int)Math.Min(stream.Length, 16 * 1024 * 1024);
                if (length <= 0)
                    continue;

                var bytes = new byte[length];
                var read = 0;

                while (read < length)
                {
                    var count = stream.Read(bytes, read, length - read);
                    if (count <= 0)
                        break;

                    read += count;
                }

                if (read <= 0)
                    continue;

                var utf8 = Encoding.UTF8.GetString(bytes, 0, read);
                var ascii = Encoding.ASCII.GetString(bytes, 0, read);
                var text = utf8 + "\n" + ascii;

                // Exact known TLD build markers must win over generic Unity
                // version strings embedded elsewhere in the file.
                foreach (var token in UnityBetaBuildMarkers)
                {
                    if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
                        return token;
                }

                foreach (var token in UnityLegacyBuildMarkers)
                {
                    if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
                        return token;
                }

                var version = VersionRegex.Match(text);
                if (version.Success)
                    return version.Value;
            }
            catch
            {
            }
        }

        return string.Empty;
    }

    private static string DetectUnityBranch(string unityVersion, string buildMarker)
    {
        if (UnityBetaBuildMarkers.Any(
                token => buildMarker.Contains(token, StringComparison.OrdinalIgnoreCase)))
        {
            return GameEngineInfo.UnityBetaBuild;
        }

        if (UnityLegacyBuildMarkers.Any(
                token => buildMarker.Contains(token, StringComparison.OrdinalIgnoreCase)))
        {
            return GameEngineInfo.UnityLegacyBuild;
        }

        // Safe fallback for unofficial/partial installations:
        // only a clear 2024+ Unity player is promoted to the beta branch.
        var match = Regex.Match(
            unityVersion ?? string.Empty,
            @"^(?<major>\d{4})\.(?<minor>\d+)",
            RegexOptions.CultureInvariant);

        if (match.Success &&
            int.TryParse(match.Groups["major"].Value, out var year) &&
            year >= 2024)
        {
            return GameEngineInfo.UnityBetaBuild;
        }

        return GameEngineInfo.UnityLegacyBuild;
    }

    private static string DetectGodotVersion(string gamePath)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(
                         gamePath,
                         "*.exe",
                         SearchOption.TopDirectoryOnly)
                     .Take(64))
            {
                var info = FileVersionInfo.GetVersionInfo(file);

                foreach (var candidate in new[]
                         {
                             info.ProductVersion,
                             info.FileVersion
                         })
                {
                    if (!string.IsNullOrWhiteSpace(candidate) &&
                        candidate.Any(char.IsDigit))
                    {
                        return candidate.Trim();
                    }
                }
            }
        }
        catch
        {
        }

        return "4.x";
    }
}
