using System.Text.Json.Serialization;

namespace HorizonLoader.Models;

public partial class ModItem
{
    [JsonPropertyName("engine")]
    public string Engine { get; set; } = string.Empty;

    [JsonPropertyName("compatibilityTags")]
    public List<string> CompatibilityTags { get; set; } = [];

    [JsonPropertyName("installationInstructions")]
    public string InstallationInstructions { get; set; } = string.Empty;

    [JsonIgnore]
    public GameEngineKind EngineKind =>
        Services.GameVersionDetector.InferEngineFromCatalog(
            Engine,
            SupportedGameVersion,
            Compatibility);

    [JsonIgnore]
    public string EngineBadgeText => GameEngineInfo.GetBadge(EngineKind);

    [JsonIgnore]
    public bool IsGodot2026Ready =>
        string.Equals(Engine, "godot2026", StringComparison.OrdinalIgnoreCase) ||
        EngineKind == GameEngineKind.Godot4;
}
