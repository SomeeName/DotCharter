using System.Text.Json;

namespace DotCharter.Services.Online.AiApps;

/// <summary>
///     The setup text Settings ▸ Online &amp; AI copies for an AI app, built around the real path of
///     the bridge exe, so a dev build and a portable install both get a snippet that works.
/// </summary>
public static class AiAppSnippets
{
    /// <summary>The server's name in the AI app's own list.</summary>
    public const string ServerName = "dotcharter";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The Claude Code command line: <c>claude mcp add dotcharter -- "&lt;bridge&gt;"</c>.</summary>
    public static string ClaudeCode(string bridgePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bridgePath);
        return $"claude mcp add {ServerName} -- \"{bridgePath}\"";
    }

    /// <summary>The <c>mcpServers</c> block for Claude Desktop's <c>claude_desktop_config.json</c>.</summary>
    public static string ClaudeDesktop(string bridgePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bridgePath);
        var block = new Dictionary<string, object>
        {
            ["mcpServers"] = new Dictionary<string, object> { [ServerName] = new Dictionary<string, string> { ["command"] = bridgePath } }
        };
        return JsonSerializer.Serialize(block, Indented).ReplaceLineEndings("\n");
    }
}
