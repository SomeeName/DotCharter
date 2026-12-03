using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DotCharter.Mcp;

/// <summary>
///     The JSON rules of every tool: camelCase names, enums as camelCase strings, and a strict
///     decode. An unknown field, a missing required field, a null where a value is needed or a
///     wrong type rejects the request; a bad request is never repaired.
/// </summary>
internal static class McpJson
{
    /// <summary>The serializer settings for arguments and results.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    /// <summary>The input schema the tool list shows for <typeparamref name="T" />.</summary>
    public static JsonElement SchemaOf<T>()
    {
        var node = JsonSchemaExporter.GetJsonSchemaAsNode(Options, typeof(T),
            new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true });
        if (node is JsonObject schema)
        {
            schema["type"] = "object";
            schema["additionalProperties"] = false;
            schema.TryAdd("properties", new JsonObject());
        }

        return JsonSerializer.SerializeToElement(node, Options);
    }

    /// <summary>The arguments as one JSON object (an absent argument list is the empty object).</summary>
    public static string ArgumentsText(IDictionary<string, JsonElement>? arguments)
    {
        var obj = new JsonObject();
        if (arguments is not null)
        {
            foreach (var (name, value) in arguments) obj[name] = JsonNode.Parse(value.GetRawText());
        }

        return obj.ToJsonString(Options);
    }

    /// <summary>Decodes the arguments strictly, or throws <see cref="McpToolException" /> saying what is wrong.</summary>
    public static T Decode<T>(string argumentsText)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(argumentsText, Options)
                   ?? throw new McpToolException("malformed arguments: expected an object");
        }
        catch (JsonException e)
        {
            throw new McpToolException("malformed arguments: " + FirstLine(e.Message));
        }
    }

    /// <summary>A value as JSON text.</summary>
    public static string Text<T>(T value) => JsonSerializer.Serialize(value, Options);

    private static string FirstLine(string message)
    {
        var end = message.IndexOfAny(['\r', '\n']);
        return end < 0 ? message : message[..end];
    }
}

/// <summary>A tool call the server answers with a tool error (a message for the model), never a crash.</summary>
internal sealed class McpToolException(string message) : Exception(message);
