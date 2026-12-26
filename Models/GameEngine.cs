namespace HorizonLoader.Models;

public enum GameEngineKind
{
    Unknown,
    Unity,
    Godot4
}

public static class GameEngineInfo
{
    public const string Godot2026Build = "2026 Godot Engine (new-test)";
    public const string UnityBetaBuild = "V2024.11.26b_test";
    public const string UnityLegacyBuild = "2023 Legacy";

    public static string GetBadge(GameEngineKind engine) => engine switch
    {
        GameEngineKind.Godot4 => "GODOT 4 [2026]",
        GameEngineKind.Unity => "UNITY",
        _ => "ENGINE: UNKNOWN"
    };

    public static string GetShortName(GameEngineKind engine) => engine switch
    {
        GameEngineKind.Godot4 => "Godot 4",
        GameEngineKind.Unity => "Unity",
        _ => "Unknown"
    };
}
