using System;
using System.IO;
using System.Reflection;

namespace Doorstop;

public static class Entrypoint
{
    public static void Start()
    {
        var gameRoot = ResolveGameRoot();
        var horizonRoot = Path.Combine(gameRoot, "HorizonCore");
        Directory.CreateDirectory(horizonRoot);

        try
        {
            var coreDirectory = Path.Combine(gameRoot, "BepInEx", "core");
            AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
            {
                try
                {
                    var simpleName = new AssemblyName(args.Name).Name;
                    if (string.IsNullOrWhiteSpace(simpleName))
                        return null;

                    var candidate = Path.Combine(coreDirectory, simpleName + ".dll");
                    return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
                }
                catch
                {
                    return null;
                }
            };

            foreach (var fileName in new[]
            {
                "BepInEx.Unity.Mono.Preloader.dll",
                "BepInEx.Preloader.dll",
                "BepInEx.dll"
            })
            {
                var path = Path.Combine(coreDirectory, fileName);
                if (!File.Exists(path))
                    continue;

                var assembly = Assembly.LoadFrom(path);

                var doorstopEntrypoint = assembly.GetType("Doorstop.Entrypoint", false);
                var start = doorstopEntrypoint?.GetMethod(
                    "Start",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (start is not null)
                {
                    start.Invoke(null, null);
                    return;
                }

                var preloaderEntrypoint = assembly.GetType("BepInEx.Preloader.Entrypoint", false);
                var main = preloaderEntrypoint?.GetMethod(
                    "Main",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (main is not null)
                {
                    main.Invoke(null, null);
                    return;
                }
            }

            throw new FileNotFoundException(
                "HorizonCore could not locate a compatible BepInEx preloader entrypoint in BepInEx\\core.");
        }
        catch (Exception ex)
        {
            var logPath = Path.Combine(horizonRoot, "preloader.log");
            try
            {
                File.AppendAllText(
                    logPath,
                    "[" + DateTimeOffset.Now.ToString("O") + "] " + ex + Environment.NewLine);
            }
            catch
            {
                // Never prevent Doorstop from returning control to Unity because logging failed.
            }
        }
    }

    private static string ResolveGameRoot()
    {
        try
        {
            var processPath = Environment.GetEnvironmentVariable("DOORSTOP_PROCESS_PATH");
            if (!string.IsNullOrWhiteSpace(processPath))
            {
                var directory = Path.GetDirectoryName(processPath);
                if (!string.IsNullOrWhiteSpace(directory))
                    return Path.GetFullPath(directory);
            }
        }
        catch
        {
        }

        return AppDomain.CurrentDomain.BaseDirectory;
    }
}
