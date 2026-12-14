using System.Security.Cryptography;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;

namespace DotCharter.McpBridge;

/// <summary>
///     The name of the pipe the app opens for AI apps and the bridge connects to. One rule for
///     both sides: <c>DotCharter.Mcp</c> compiles this file in by link.
///     <para>
///         The name is <c>DotCharter.Mcp.&lt;user SID&gt;</c>, so two users on one machine never
///         meet. When <c>DOTCHARTER_DATA_ROOT</c> redirects the app's data (every automated
///         launch and test run does), a tag of that folder is added, so such a run never takes
///         the pipe of the user's real app. <c>DOTCHARTER_MCP_PIPE</c> replaces the whole name;
///         it is for tests only.
///     </para>
/// </summary>
[SupportedOSPlatform("windows")]
internal static class McpPipeName
{
    /// <summary>The test-only variable that replaces the whole pipe name.</summary>
    public const string OverrideVariable = "DOTCHARTER_MCP_PIPE";

    /// <summary>The variable that redirects the app's data folders (<c>UserDataFolders.DataRootVariable</c>).</summary>
    public const string DataRootVariable = "DOTCHARTER_DATA_ROOT";

    /// <summary>
    ///     The notification the app sends on the pipe before it closes a bridge on purpose (Disconnect all,
    ///     AI apps turned off): that bridge exits. A pipe closed without it (the app quit or is updating)
    ///     is waited for, and the bridge reconnects to the app that comes back.
    /// </summary>
    public const string GoodbyeMethod = "notifications/dotcharter/goodbye";

    /// <summary>The start of every pipe name.</summary>
    public const string Prefix = "DotCharter.Mcp.";

    /// <summary>The pipe name for this process: its environment and its user.</summary>
    public static string Resolve() =>
        For(Environment.GetEnvironmentVariable(OverrideVariable), Environment.GetEnvironmentVariable(DataRootVariable),
            CurrentUserSid());

    /// <summary>The pipe name for an override, a data root and a user SID.</summary>
    public static string For(string? overrideName, string? dataRoot, string userSid)
    {
        if (!string.IsNullOrWhiteSpace(overrideName)) return overrideName.Trim();

        var name = Prefix + userSid;
        var root = NormalizeRoot(dataRoot);
        return root is null ? name : name + "." + RootTag(root);
    }

    /// <summary>The current user's SID, as <c>S-1-5-21-…</c>.</summary>
    public static string CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("The current Windows user has no SID.");
    }

    /// <summary>The data root as the app reads it (trimmed, unquoted, full path), or null when unset.</summary>
    internal static string? NormalizeRoot(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim().Trim('"');
        return trimmed.Length == 0 ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed));
    }

    /// <summary>Sixteen hex digits of the folder's SHA-256, case-blind like Windows paths.</summary>
    internal static string RootTag(string normalizedRoot) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedRoot.ToUpperInvariant())), 0, 8);
}
