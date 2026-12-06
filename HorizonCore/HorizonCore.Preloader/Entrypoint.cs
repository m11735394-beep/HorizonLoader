using System;
using System.IO;
using BepInEx.Preloader.Core.Patching;

namespace HorizonCore.Preloader;

[PatcherPluginInfo(
    "m11735394-beep.horizoncore.preloader",
    "HorizonCore Preloader",
    "1.2.0")]
public sealed class Entrypoint : BasePatcher
{
    public override void Initialize()
    {
        WriteMarker("Initialize");
        Log.LogInfo("HorizonCore Preloader patcher initialized before Chainloader.");
    }

    public override void Finalizer()
    {
        WriteMarker("Finalizer");
        Log.LogInfo("HorizonCore Preloader patcher completed.");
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
