using System.IO;

namespace HorizonLoader.Models;

public sealed class AppConfig
{
    public string ModsPath { get; set; } = string.Empty;
    public string GamePath { get; set; } = string.Empty;
    public string CatalogUrl { get; set; } =
        "https://raw.githubusercontent.com/HorizonLoader/HorizonLoaderCatalog/main/catalog.json";
    public bool UseOnlineCatalog { get; set; } = true;
    public bool AutoCheckForUpdates { get; set; } = true;

    public static string AppDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HorizonLoader");

    public static string ConfigPath => Path.Combine(AppDirectory, "config.json");
    public static string CacheDirectory => Path.Combine(AppDirectory, "cache");

    public static string DocumentsModsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TheLongDrive", "Mods");
}
