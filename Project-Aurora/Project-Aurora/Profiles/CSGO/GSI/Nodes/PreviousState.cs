using System.Text.Json.Serialization;
using AuroraRgb.Profiles.CSGO.GSI.Nodes.Converters;

namespace AuroraRgb.Profiles.CSGO.GSI.Nodes;

public class PreviousState
{
    public static readonly PreviousState Default = new();

    /// <summary>
    /// Information about the current round
    /// </summary>
    [JsonPropertyName("round")]
    [JsonConverter(typeof(PreviousNodeConverter<RoundNode>))]
    public RoundNode Round { get; set => field = value ?? new(); } = new();

    [JsonPropertyName("player")]
    [JsonConverter(typeof(PreviousNodeConverter<PlayerNode>))]
    public PlayerNode Player { get; set => field = value ?? new(); } = new();
}