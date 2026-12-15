using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuroraRgb.Profiles.CSGO.GSI.Nodes.Converters;

// Property-level converter for GSI previously markers. A parameterless
// constructor allows System.Text.Json's source-generated context to use it.
public class PreviousNodeConverter<TValue> : JsonConverter<TValue>
    where TValue : class
{
    public override TValue? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null)
            return null;
        if (reader.TokenType == JsonTokenType.StartObject)
            return JsonSerializer.Deserialize<TValue>(ref reader, options);
        throw new JsonException("Invalid previous state node");
    }

    public override void Write(Utf8JsonWriter writer, TValue value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, options);
}
