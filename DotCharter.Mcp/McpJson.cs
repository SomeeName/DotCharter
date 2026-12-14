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
        // A chart step's op may stand anywhere in it.
        AllowOutOfOrderMetadataProperties = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    /// <summary>The end of a refusal for a call the served tool list does not know, or one with an older argument shape.</summary>
    public const string ReloadHint = "if your tool list is from before DotCharter was updated or restarted, reload it (tools/list) and try again";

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

    /// <summary><paramref name="schema" /> with an optional string field <paramref name="name" /> added.</summary>
    public static JsonElement WithStringField(JsonElement schema, string name)
    {
        var node = JsonNode.Parse(schema.GetRawText())!.AsObject();
        node["properties"]!.AsObject()[name] = new JsonObject { ["type"] = "string" };
        return JsonSerializer.SerializeToElement(node, Options);
    }

    /// <summary>
    ///     Takes the string field <paramref name="name" /> out of <paramref name="arguments" /> (an object's JSON) and returns
    ///     it; null when the call did not send it.
    /// </summary>
    public static string? TakeString(ref string arguments, string name)
    {
        if (JsonNode.Parse(arguments) is not JsonObject args || !args.TryGetPropertyValue(name, out var field)) return null;
        if (field is not JsonValue value || !value.TryGetValue<string>(out var text))
            throw new McpToolException($"malformed arguments: {name} must be a string");
        args.Remove(name);
        arguments = args.ToJsonString(Options);
        return text;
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
            // The path names the field at fault ($.steps[1].tempo) when the message itself does not.
            var message = FirstLine(e.Message);
            throw new McpToolException("malformed arguments: " + message +
                (e.Path is { Length: > 1 } path && !message.Contains(path, StringComparison.Ordinal) ? $" (at {path})" : "") + "; " + ReloadHint);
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
