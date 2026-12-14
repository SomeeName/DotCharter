namespace DotCharter.Presentation.Screens.Editor.Inspector;

/// <summary>
///     Who sent a proposal, as the AI proposals list shows it. An MCP client names itself with an id such as
///     "claude-code"; a known one reads as the app's name ("Claude Code"), any other stays as it came, in muted text.
/// </summary>
public sealed record ProposalAuthor(string Text, bool IsKnown)
{
    // Client ids as the apps send them in the MCP handshake (clientInfo.name), lower case. Product names, not translated.
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["claude-code"] = "Claude Code",
        ["claude-ai"] = "Claude Desktop",
        ["claude-desktop"] = "Claude Desktop",
        ["codex"] = "Codex",
        ["codex-mcp-client"] = "Codex",
        ["cursor"] = "Cursor",
        ["cursor-vscode"] = "Cursor",
        ["visual studio code"] = "VS Code",
        ["vscode"] = "VS Code",
        ["windsurf"] = "Windsurf",
        ["windsurf-client"] = "Windsurf",
        ["gemini-cli"] = "Gemini CLI",
        ["gemini-cli-mcp-client"] = "Gemini CLI",
        ["cline"] = "Cline",
        ["continue"] = "Continue",
        ["zed"] = "Zed",
        ["goose"] = "Goose",
        ["mcp-inspector"] = "MCP Inspector"
    };

    /// <summary>The author for <paramref name="clientId" />: a known app's name, else the id itself (trimmed).</summary>
    public static ProposalAuthor Of(string? clientId)
    {
        var id = clientId?.Trim() ?? "";
        return Known.TryGetValue(id, out var name) ? new ProposalAuthor(name, true) : new ProposalAuthor(id, false);
    }
}
