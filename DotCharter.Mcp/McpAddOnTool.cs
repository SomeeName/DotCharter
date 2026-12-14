using System.Text.Json;

namespace DotCharter.Mcp;

/// <summary>
///     A tool an add-on serves beside the app's own (<see cref="DotCharterMcpServer.SetAddOnTools" />): its name,
///     its description, its input schema, whether it only reads, and what it answers for the arguments it is given.
///     Its errors are its own to word; it gets no requestId, scratch or paging fields.
/// </summary>
public sealed record McpAddOnTool(string Name, string Description, JsonElement InputSchema, bool ReadOnly, Func<JsonElement, Task<JsonElement>> Run);
