using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Marionette;

/// <summary>JSON options used everywhere (clips, network bridge, saved poses).
/// Quaternion = [x,y,z,w], Vector3 = [x,y,z].</summary>
public static class RigJson
{
    public static readonly JsonSerializerOptions Options = Create();

    public static JsonSerializerOptions Create(bool indented = false)
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = indented,
            IncludeFields = true,
        };
        o.Converters.Add(new QuaternionArrayConverter());
        o.Converters.Add(new Vector3ArrayConverter());
        return o;
    }
}

public sealed class QuaternionArrayConverter : JsonConverter<Quaternion>
{
    public override Quaternion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Quaternion must be [x,y,z,w].");
        var v = new float[4];
        for (int i = 0; i < 4; i++)
        {
            reader.Read();
            v[i] = reader.GetSingle();
        }
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray) throw new JsonException("Quaternion must be [x,y,z,w].");
        return new Quaternion(v[0], v[1], v[2], v[3]);
    }

    public override void Write(Utf8JsonWriter writer, Quaternion value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteNumberValue(value.Z);
        writer.WriteNumberValue(value.W);
        writer.WriteEndArray();
    }
}

public sealed class Vector3ArrayConverter : JsonConverter<Vector3>
{
    public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Vector3 must be [x,y,z].");
        var v = new float[3];
        for (int i = 0; i < 3; i++)
        {
            reader.Read();
            v[i] = reader.GetSingle();
        }
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray) throw new JsonException("Vector3 must be [x,y,z].");
        return new Vector3(v[0], v[1], v[2]);
    }

    public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteNumberValue(value.Z);
        writer.WriteEndArray();
    }
}
