namespace DotCharter.Services.Online.AiApps;

/// <summary>What <see cref="IAiAppServer.Start" /> did.</summary>
public enum AiAppServerStart
{
    /// <summary>The server is open and waiting for AI apps.</summary>
    Started,

    /// <summary>It was open already.</summary>
    AlreadyRunning,

    /// <summary>Another DotCharter window already serves AI apps.</summary>
    InUse
}

/// <summary>An AI app connected now: its name and version from its first message, once it sent them.</summary>
public sealed record AiAppClient(string? Name, string? Version);

/// <summary>
///     The server AI apps (Claude Code, Claude Desktop, any MCP client) reach the open chart through.
///     Off until Settings ▸ Online &amp; AI turns it on (<c>AppConfig.McpEnabled</c>); while it is off
///     nothing is open for an AI app to connect to. The MCP implementation is
///     <c>DotCharter.Mcp/McpAppServer</c>; this interface keeps the settings page free of the MCP SDK.
/// </summary>
public interface IAiAppServer
{
    /// <summary>Whether the server is open.</summary>
    bool IsRunning { get; }

    /// <summary>The AI apps connected now, in the order they came.</summary>
    IReadOnlyList<AiAppClient> Clients { get; }

    /// <summary>The full path of the bridge exe an AI app starts (<c>DotCharter.McpBridge.exe</c>).</summary>
    string BridgePath { get; }

    /// <summary>Raised on a pool thread when an AI app connects, introduces itself or leaves.</summary>
    event EventHandler? ClientsChanged;

    /// <summary>Opens the server.</summary>
    AiAppServerStart Start();

    /// <summary>Closes the server and every connection on it.</summary>
    Task StopAsync();

    /// <summary>
    ///     Closes the server and every connection without telling the AI apps to leave: their bridges
    ///     wait and reconnect to the DotCharter that runs next, the same or an updated one.
    /// </summary>
    Task ReleaseAsync();

    /// <summary>Closes every connection; the server stays open for new ones.</summary>
    Task DisconnectAllAsync();
}

/// <summary>The one rule for turning the server on or off from the setting.</summary>
public static class AiAppServerSetting
{
    /// <summary>
    ///     Opens the server when <paramref name="enabled" /> and closes it otherwise. Returns what
    ///     <see cref="IAiAppServer.Start" /> said, or null when it turned the server off.
    /// </summary>
    public static async Task<AiAppServerStart?> ApplyAsync(this IAiAppServer server, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (enabled) return server.Start();
        await server.StopAsync().ConfigureAwait(false);
        return null;
    }

    /// <summary>
    ///     Closes the pipe as the first step of the app's shutdown, waiting at most
    ///     <paramref name="cap" />. A closing DotCharter that kept the pipe made every new window
    ///     report "another DotCharter already serves them", and AI apps hung on the old one.
    /// </summary>
    public static void ReleaseForShutdown(IAiAppServer? server, TimeSpan cap)
    {
        if (server is not { IsRunning: true }) return;
        if (!Task.Run(server.ReleaseAsync).Wait(cap))
        {
            throw new TimeoutException($"the AI apps pipe did not close within {cap.TotalSeconds:0} s");
        }
    }
}
