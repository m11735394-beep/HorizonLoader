using System;
using System.Collections.Generic;
using System.IO;
using Mono.Cecil;

namespace HorizonCore.Preloader;

public static class Entrypoint
{
    public static IEnumerable<string> TargetDLLs => Array.Empty<string>();

    public static void Initialize()
    {
        WriteMarker("Initialize");
    }

    public static void Patch(ref AssemblyDefinition assembly)
    {
        // BepInEx 5 contract requires a static Patch method. HorizonCore currently
        // uses the preloader only as an early lifecycle marker; runtime compatibility
        // work is performed by HorizonCore.Runtime after Chainloader startup.
    }

    public static void Finish()
    {
        WriteMarker("Finish");
    }

    private static void WriteMarker(string phase)
    {
        try
        {
            var gameRoot = AppDomain.CurrentDomain.BaseDirectory;
            var horizonRoot = Path.Combine(gameRoot, "HorizonCore");
            Directory.CreateDirectory(horizonRoot);
            File.AppendAllText(
                Path.Combine(horizonRoot, "preloader.log"),
                "[" + DateTimeOffset.Now.ToString("O") + "] " +
                phase + " HorizonCore.Preloader" + Environment.NewLine);
        }
        catch
        {
        }
    }
}
