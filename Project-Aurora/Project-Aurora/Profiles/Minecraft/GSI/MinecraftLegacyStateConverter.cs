using System;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace AuroraRgb.Profiles.Minecraft.GSI;

/// <summary>
/// The legacy GSI endpoint uses Newtonsoft with a snake_case resolver,
/// while Minecraft's typed wire contract uses explicit System.Text.Json
/// names. Honor both without changing CLR paths or other games.
/// </summary>
internal sealed class MinecraftLegacyStateConverter : Newtonsoft.Json.JsonConverter<GameStateMinecraft>
{
    public override bool CanWrite => false;

    public override GameStateMinecraft? ReadJson(JsonReader reader, Type objectType,
        GameStateMinecraft? existingValue, bool hasExistingValue, Newtonsoft.Json.JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null) return null;
        var json = JObject.Load(reader);
        Normalize(json, typeof(GameStateMinecraft), serializer.ContractResolver);
        var state = hasExistingValue && existingValue != null ? existingValue : new GameStateMinecraft();
        using var normalized = json.CreateReader();
        serializer.Populate(normalized, state);
        return state;
    }

    private static void Normalize(JObject json, Type type, IContractResolver resolver)
    {
        if (resolver.ResolveContract(type) is not JsonObjectContract contract) return;
        foreach (var member in contract.Properties)
        {
            if (member.Ignored || member.UnderlyingName == null || member.PropertyName == null ||
                member.PropertyType == null) continue;
            var property = type.GetProperty(member.UnderlyingName, BindingFlags.Instance | BindingFlags.Public);
            var wireName = property?.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name;
            var existing = json.Property(member.PropertyName, StringComparison.OrdinalIgnoreCase);
            var wire = wireName == null ? null : json.Property(wireName, StringComparison.OrdinalIgnoreCase);
            // Prefer the explicit wire contract if both spellings occur.
            if (wire != null && !ReferenceEquals(existing, wire))
            {
                existing?.Remove();
                var token = wire.Value;
                wire.Remove();
                json.Add(member.PropertyName, token);
            }
            var value = json.GetValue(member.PropertyName, StringComparison.OrdinalIgnoreCase);
            if (value is JObject child)
                Normalize(child, member.PropertyType, resolver);
            else if (value is JArray array && member.PropertyType.IsArray &&
                     member.PropertyType.GetElementType() is { } elementType)
                foreach (var element in array.OfType<JObject>())
                    Normalize(element, elementType, resolver);
        }
    }

    public override void WriteJson(JsonWriter writer, GameStateMinecraft? value,
        Newtonsoft.Json.JsonSerializer serializer) => throw new NotSupportedException();
}
