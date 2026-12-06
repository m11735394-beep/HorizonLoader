using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HorizonLoader.Services;

public static class LauncherService
{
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
            var generalTargetCount = 0;
            var hasCorrectGeneralTarget = false;
            var hasGeneral = false;
            var hasNonGeneralTarget = false;

            foreach (var line in lines)
            {
                var sectionMatch = SectionRegex.Match(line);
                if (sectionMatch.Success)
                {
                    section = sectionMatch.Groups["name"].Value.Trim();
                    if (section.Equals("General", StringComparison.OrdinalIgnoreCase))
                        hasGeneral = true;
                    continue;
                }

                if (!TargetAssemblyRegex.IsMatch(line))
                    continue;

                var valueMatch = TargetValueRegex.Match(line);
                var value = valueMatch.Success
                    ? (valueMatch.Groups["value"].Success
                        ? valueMatch.Groups["value"].Value
                        : valueMatch.Groups["value2"].Value).Trim()
                    : string.Empty;

                if (!section.Equals("General", StringComparison.OrdinalIgnoreCase))
                {
                    hasNonGeneralTarget = true;
                    continue;
                }

                generalTargetCount++;
                hasCorrectGeneralTarget = string.Equals(
                    value.Replace('/', '\\').Trim(),
                    BepInExDoorstopTargetAssembly,
                    StringComparison.OrdinalIgnoreCase);
            }

            return hasGeneral &&
                   generalTargetCount == 1 &&
                   hasCorrectGeneralTarget &&
                   !hasNonGeneralTarget;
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

        var normalized = NormalizeDoorstopConfig(existing);
        File.WriteAllText(path, normalized, new UTF8Encoding(false));
    }

    private static string NormalizeDoorstopConfig(string existing)
    {
        if (string.IsNullOrWhiteSpace(existing))
        {
            return
                "[General]" + Environment.NewLine +
                "enabled = true" + Environment.NewLine +
                "target_assembly = " + BepInExDoorstopTargetAssembly + Environment.NewLine +
                "redirect_output_log = false" + Environment.NewLine;
        }

        var normalizedSource = existing
            .Replace("\r\n", "\n")
            .Replace('\r', '\n');

        var lines = normalizedSource.Split('\n');
        var output = new List<string>(lines.Length + 6);
        var currentSection = string.Empty;
        var generalSeen = false;

        foreach (var line in lines)
        {
            var sectionMatch = SectionRegex.Match(line);
            if (sectionMatch.Success)
            {
                currentSection = sectionMatch.Groups["name"].Value.Trim();
                output.Add(line);

                if (currentSection.Equals("General", StringComparison.OrdinalIgnoreCase) &&
                    !generalSeen)
                {
                    output.Add("target_assembly = " + BepInExDoorstopTargetAssembly);
                    generalSeen = true;
                }

                continue;
            }

            if (TargetAssemblyRegex.IsMatch(line))
            {
                // target_assembly is a [General] option only. Drop all stale
                // targetAssembly/target_assembly lines outside [General] and
                // replace the [General] value with the canonical BepInEx path.
                if (currentSection.Equals("General", StringComparison.OrdinalIgnoreCase))
                    continue;

                continue;
            }

            output.Add(line);
        }

        if (!generalSeen)
        {
            var prefix = new[]
            {
                "[General]",
                "enabled = true",
                "target_assembly = " + BepInExDoorstopTargetAssembly,
                "redirect_output_log = false",
                string.Empty
            };

            output.InsertRange(0, prefix);
        }

        while (output.Count > 0 && string.IsNullOrWhiteSpace(output[^1]))
            output.RemoveAt(output.Count - 1);

        return string.Join(Environment.NewLine, output) + Environment.NewLine;
    }
}
