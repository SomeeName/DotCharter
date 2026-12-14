using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace DotCharter.Mcp;

/// <summary>
///     One served tool: its listing (name, description, input schema, hints) and its run, which takes the arguments as JSON
///     text and the client's name. <paramref name="Timed" />: the call waits at most the read timeout. <paramref name="Pages" />:
///     a read the server pages itself (<see cref="McpResultPager" />), because the tool has no cursor of its own.
///     <paramref name="Group" />: the tool group it comes from (<see cref="ToolGroups.McpToolGroups" />).
/// </summary>
internal sealed record McpToolEntry(Tool Tool, Func<string, string, Task<object>> Run, bool Timed, bool Pages = false, string Group = "")
{
    /// <summary>A read-only tool, timed and (unless its arguments carry a cursor) paged by the server.</summary>
    public static McpToolEntry Read<T>(string name, string description, Func<T, string, Task<object>> run) =>
        Entry(name, description, true, run);

    /// <summary>A tool that changes something: not timed, not paged, and it takes <c>requestId</c>.</summary>
    public static McpToolEntry Write<T>(string name, string description, Func<T, string, Task<object>> run) =>
        Entry(name, description, false, run);

    public static McpToolEntry Entry<T>(string name, string description, bool readOnly, Func<T, string, Task<object>> run, bool? timed = null) => new(
        new Tool
        {
            Name = name,
            Description = description,
            InputSchema = McpJson.SchemaOf<T>(),
            Annotations = new ToolAnnotations { ReadOnlyHint = readOnly, DestructiveHint = false, OpenWorldHint = false }
        },
        (arguments, source) => run(McpJson.Decode<T>(arguments), source), timed ?? readOnly,
        Pages: readOnly && timed != false && typeof(T).GetProperty("Cursor") is null);

    /// <summary>A tool whose arguments the group decodes itself (<paramref name="schema" /> is what the listing shows).</summary>
    public static McpToolEntry Raw(string name, string description, JsonElement schema, Func<string, string, Task<object>> run) => new(
        new Tool
        {
            Name = name,
            Description = description,
            InputSchema = schema,
            Annotations = new ToolAnnotations { ReadOnlyHint = false, DestructiveHint = false, OpenWorldHint = false }
        },
        run, false);
}
