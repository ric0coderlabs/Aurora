using System.Text.Json.Serialization;
using AuroraRgb.Profiles.Generic;
using AuroraRgb.Profiles.Minecraft.GSI.Nodes;

namespace AuroraRgb.Profiles.Minecraft.GSI;

[Newtonsoft.Json.JsonConverter(typeof(MinecraftLegacyStateConverter))]
public partial class GameStateMinecraft : GameState
{
    /// <summary>
    /// Provider node provides information about the data source so that Aurora can update the correct gamestate.
    /// </summary>
    [JsonPropertyName("provider")]
    public ProviderNode Provider { get; set; } = new();

    /// <summary>
    /// Player node provides information about the player (e.g. health and hunger).
    /// </summary>
    [JsonPropertyName("game")]
    public MinecraftGameNode Game { get; set; } = new();

    /// <summary>
    /// World node provides information about the world (e.g. rain intensity and time).
    /// </summary>
    [JsonPropertyName("world")]
    public MinecraftWorldNode World { get; set; } = new();

    /// <summary>
    /// Player node provides information about the player (e.g. health and hunger).
    /// </summary>
    [JsonPropertyName("player")]
    public MinecraftPlayerNode Player { get; set; } = new();
}