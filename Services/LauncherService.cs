using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text;
using System.Text.RegularExpressions;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public static class LauncherService
{
    private const int SteamProcessDetectionSeconds = 600;

    public const string BepInExDoorstopTargetAssembly =
        @"BepInEx\core\BepInEx.Preloader.dll";

    private static readonly Regex SectionRegex =
        new(@"^\s*\[(?<name>[^\]]+)\]\s*$", RegexOptions.Compiled);
    private static readonly Regex TargetAssemblyRegex =
        new(@"^\s*target_(?:assembly|Assembly)\s*=.*$|^\s*targetAssembly\s*=.*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TargetValueRegex =
        new(@"^\s*target_(?:assembly|Assembly)\s*=\s*(?<value>.*)$|^\s*targetAssembly\s*=\s*(?<value2>.*)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static void AttachPostGameAutoRepair(
        Process process,
        ModService modService,
        AppConfig config,
        IEnumerable<ModItem>? mods,
        string gamePath,
        string modsPath)
    {
        if (!config.AutoRepairEnabled || process is null)
            return;

        var snapshot = (mods ?? Enumerable.Empty<ModItem>()).ToArray();
        try
        {
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => _ = RunPostGameAutoRepairAsync(
                modService, config, snapshot, gamePath, modsPath);
        }
        catch { }
    }

    public static void MonitorSteamGameForAutoRepair(
        ModService modService,
        AppConfig config,
        IEnumerable<ModItem>? mods,
        string gamePath,
        string modsPath)
    {
        if (!config.AutoRepairEnabled)
            return;

        var snapshot = (mods ?? Enumerable.Empty<ModItem>()).ToArray();
        _ = Task.Run(async () =>
        {
            try
            {
                for (var attempt = 0; attempt < SteamProcessDetectionSeconds; attempt++)
                {
                    await Task.Delay(1000).ConfigureAwait(false);
                    foreach (var process in Process.GetProcessesByName("TheLongDrive"))
                    {
                        if (process.HasExited) { process.Dispose(); continue; }
                        AttachPostGameAutoRepair(process, modService, config, snapshot, gamePath, modsPath);
                        return;
                    }
                }
            }
            catch { }
        });
    }

    private static async Task RunPostGameAutoRepairAsync(
        ModService modService,
        AppConfig config,
        IReadOnlyList<ModItem> mods,
        string gamePath,
        string modsPath)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            await new ModAutoRepairService(modService).AnalyzeAndRepairAsync(config, mods);
        }
        catch { }
    }

    public static bool IsValidBepInExDoorstopConfig(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;

        try
        {
            if (new FileInfo(path).Length <= 0)
                return false;

            var lines = File.ReadAllLines(path, Encoding.UTF8);
            var section = string.Empty;
            var generalCount = 0;
            var unityDoorstopCount = 0;
            var generalOk = false;
            var unityDoorstopOk = false;
            var generalSeen = false;
            var unityDoorstopSeen = false;
            var unexpectedTarget = false;

            foreach (var line in lines)
            {
                var sectionMatch = SectionRegex.Match(line);
                if (sectionMatch.Success)
                {
                    section = sectionMatch.Groups["name"].Value.Trim();
                    generalSeen |= section.Equals("General", StringComparison.OrdinalIgnoreCase);
                    unityDoorstopSeen |= section.Equals("UnityDoorstop", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!TargetAssemblyRegex.IsMatch(line))
                    continue;

                var valueMatch = TargetValueRegex.Match(line);
                var value = valueMatch.Success
                    ? (valueMatch.Groups["value"].Success
                        ? valueMatch.Groups["value"].Value
                        : valueMatch.Groups["value2"].Value)
                    : string.Empty;
                value = value.Trim().Replace('/', '\\');

                if (section.Equals("General", StringComparison.OrdinalIgnoreCase))
                {
                    generalCount++;
                    generalOk = string.Equals(value, BepInExDoorstopTargetAssembly, StringComparison.OrdinalIgnoreCase);
                }
                else if (section.Equals("UnityDoorstop", StringComparison.OrdinalIgnoreCase))
                {
                    unityDoorstopCount++;
                    unityDoorstopOk = string.Equals(value, BepInExDoorstopTargetAssembly, StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    unexpectedTarget = true;
                }
            }

            return generalSeen &&
                   unityDoorstopSeen &&
                   generalCount == 1 &&
                   unityDoorstopCount == 1 &&
                   generalOk &&
                   unityDoorstopOk &&
                   !unexpectedTarget;
        }
        catch
        {
            return false;
        }
    }

    public static void EnsureBepInExDoorstopConfig(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            throw new InvalidOperationException("The game directory is not configured.");

        var fullGamePath = Path.GetFullPath(gamePath);
        Directory.CreateDirectory(fullGamePath);

        var path = Path.Combine(fullGamePath, "doorstop_config.ini");
        var existing = File.Exists(path)
            ? File.ReadAllText(path, Encoding.UTF8)
            : string.Empty;

        File.WriteAllText(
            path,
            NormalizeDoorstopConfig(existing),
            new UTF8Encoding(false));
    }

    private static string NormalizeDoorstopConfig(string existing)
    {
        if (string.IsNullOrWhiteSpace(existing))
        {
            return
                "[General]" + Environment.NewLine +
                "enabled = true" + Environment.NewLine +
                "target_assembly = " + BepInExDoorstopTargetAssembly + Environment.NewLine +
                "redirect_output_log = false" + Environment.NewLine +
                Environment.NewLine +
                "[UnityDoorstop]" + Environment.NewLine +
                "targetAssembly=" + BepInExDoorstopTargetAssembly + Environment.NewLine;
        }

        var sourceLines = existing
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n');

        var output = new List<string>(sourceLines.Length + 8);
        var currentSection = string.Empty;
        var generalSeen = false;
        var unityDoorstopSeen = false;
        var generalWritten = false;
        var unityDoorstopWritten = false;

        void AddCanonicalTargetForCurrentSection()
        {
            if (currentSection.Equals("General", StringComparison.OrdinalIgnoreCase) && !generalWritten)
            {
                output.Add("target_assembly = " + BepInExDoorstopTargetAssembly);
                generalWritten = true;
            }
            else if (currentSection.Equals("UnityDoorstop", StringComparison.OrdinalIgnoreCase) && !unityDoorstopWritten)
            {
                output.Add("targetAssembly=" + BepInExDoorstopTargetAssembly);
                unityDoorstopWritten = true;
            }
        }

        foreach (var line in sourceLines)
        {
            var sectionMatch = SectionRegex.Match(line);
            if (sectionMatch.Success)
            {
                AddCanonicalTargetForCurrentSection();
                currentSection = sectionMatch.Groups["name"].Value.Trim();
                output.Add(line);
                if (currentSection.Equals("General", StringComparison.OrdinalIgnoreCase))
                    generalSeen = true;
                if (currentSection.Equals("UnityDoorstop", StringComparison.OrdinalIgnoreCase))
                    unityDoorstopSeen = true;
                continue;
            }

            if (TargetAssemblyRegex.IsMatch(line))
                continue;

            output.Add(line);
        }

        AddCanonicalTargetForCurrentSection();

        if (!generalSeen)
        {
            output.InsertRange(0, new[]
            {
                "[General]",
                "enabled = true",
                "target_assembly = " + BepInExDoorstopTargetAssembly,
                "redirect_output_log = false",
                string.Empty
            });
        }
        else if (!generalWritten)
        {
            output.Insert(FindSectionEnd(output, "General"), "target_assembly = " + BepInExDoorstopTargetAssembly);
        }

        if (!unityDoorstopSeen)
        {
            while (output.Count > 0 && string.IsNullOrWhiteSpace(output[^1]))
                output.RemoveAt(output.Count - 1);
            if (output.Count > 0)
                output.Add(string.Empty);
            output.Add("[UnityDoorstop]");
            output.Add("targetAssembly=" + BepInExDoorstopTargetAssembly);
        }
        else if (!unityDoorstopWritten)
        {
            output.Insert(FindSectionEnd(output, "UnityDoorstop"), "targetAssembly=" + BepInExDoorstopTargetAssembly);
        }

        while (output.Count > 0 && string.IsNullOrWhiteSpace(output[^1]))
            output.RemoveAt(output.Count - 1);

        return string.Join(Environment.NewLine, output) + Environment.NewLine;
    }

    private static int FindSectionEnd(List<string> lines, string sectionName)
    {
        var start = lines.FindIndex(line =>
        {
            var match = SectionRegex.Match(line);
            return match.Success &&
                   string.Equals(match.Groups["name"].Value.Trim(), sectionName, StringComparison.OrdinalIgnoreCase);
        });

        if (start < 0)
            return lines.Count;

        for (var i = start + 1; i < lines.Count; i++)
        {
            if (SectionRegex.IsMatch(lines[i]))
                return i;
        }

        return lines.Count;
    }
}
