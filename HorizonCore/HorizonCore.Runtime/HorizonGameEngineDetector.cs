using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HorizonCore.Runtime;

public enum HorizonGameEngine
{
    Unknown,
    UnityBepInEx,
    Godot4
}

public sealed class HorizonGameEngineDetection
{
    public HorizonGameEngine Engine { get; init; }
    public string Version { get; init; } = string.Empty;
    public IReadOnlyList<string> Evidence { get; init; } = Array.Empty<string>();
}

public static class HorizonGameEngineDetector
{
    public static HorizonGameEngineDetection Detect(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            return new HorizonGameEngineDetection();

        try
        {
            var unityPlayer = File.Exists(Path.Combine(gamePath, "UnityPlayer.dll"));
            var pck = Directory.EnumerateFiles(gamePath, "*.pck", SearchOption.TopDirectoryOnly).Any();
            var managed = Directory.EnumerateDirectories(gamePath, "*_Data", SearchOption.TopDirectoryOnly)
                .Any(directory => Directory.Exists(Path.Combine(directory, "Managed")));

            if (!unityPlayer && (pck || !managed))
            {
                return new HorizonGameEngineDetection
                {
                    Engine = HorizonGameEngine.Godot4,
                    Version = "2026 / Godot 4",
                    Evidence = pck
                        ? new[] { "PCK content detected.", "UnityPlayer.dll is absent." }
                        : new[] { "Unity managed data is absent.", "UnityPlayer.dll is absent." }
                };
            }

            if (unityPlayer)
            {
                return new HorizonGameEngineDetection
                {
                    Engine = HorizonGameEngine.UnityBepInEx,
                    Version = "Unity",
                    Evidence = new[] { "UnityPlayer.dll detected." }
                };
            }
        }
        catch
        {
        }

        return new HorizonGameEngineDetection();
    }
}
