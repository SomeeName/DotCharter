using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DotCharter.McpBridge;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace DotCharter.Mcp;

/// <summary>A connected AI app: its name and version from its <c>initialize</c> message, once sent.</summary>
public sealed record McpConnectedClient(string? Name, string? Version);

/// <summary>What <see cref="McpPipeHost.Start" /> did.</summary>
public enum McpPipeStart
{
    /// <summary>The pipe is open and waiting for bridges.</summary>
    Started,

    /// <summary>It was open already.</summary>
    AlreadyRunning,

    /// <summary>Another process (another DotCharter window) owns the pipe name.</summary>
    InUse
}

/// <summary>
///     Serves <see cref="DotCharterMcpServer" /> on a named pipe, one MCP server per connected
///     bridge (<c>DotCharter.McpBridge.exe</c>). No network listener: nothing binds a port.
///     <para>
///         The pipe is for the current user only. Its ACL allows the current user alone, denies
///         <c>NT AUTHORITY\NETWORK</c> so a remote SMB client cannot open it, and names the
///         current user as owner, which is what a client connecting with
///         <see cref="PipeOptions.CurrentUserOnly" /> checks. The server side builds that ACL
///         itself instead of passing <see cref="PipeOptions.CurrentUserOnly" />, because that
///         option replaces any ACL it is given and the network deny would be lost. The first
///         instance is created with <see cref="PipeOptions.FirstPipeInstance" />, so a second
///         DotCharter that tries to open the same name is told it is in use.
///     </para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class McpPipeHost : IDisposable, IAsyncDisposable
{
    /// <summary>The most bridges served at once; one past it is closed at once.</summary>
    public const int MaxClients = 8;

    /// <summary>
    ///     The longest wait for a bridge to read its goodbye. Only a bridge that does not read at all
    ///     costs the full wait; on a busy machine a slower one still gets its goodbye and exits instead
    ///     of waiting for an app that was turned off.
    /// </summary>
    public static readonly TimeSpan GoodbyeWait = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly List<Connection> _connections = [];
    private readonly ILoggerFactory? _loggers;
    private readonly DotCharterMcpServer _server;
    private Task? _accept;
    private NamedPipeServerStream? _listening;
    private CancellationTokenSource? _stop;

    /// <summary>A host on this process's pipe name (<see cref="McpPipeName" />).</summary>
    public McpPipeHost(DotCharterMcpServer server, ILoggerFactory? loggers = null)
        : this(server, McpPipeName.Resolve(), loggers)
    {
    }

    /// <summary>A host on the given pipe name.</summary>
    public McpPipeHost(DotCharterMcpServer server, string pipeName, ILoggerFactory? loggers = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        _server = server;
        _loggers = loggers;
        PipeName = pipeName;
    }

    /// <summary>The pipe's name (without <c>\\.\pipe\</c>).</summary>
    public string PipeName { get; }

    /// <summary>Whether the pipe is open.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate) return _stop is not null;
        }
    }

    /// <summary>The bridges connected now, in the order they came.</summary>
    public IReadOnlyList<McpConnectedClient> Clients
    {
        get
        {
            lock (_gate)
            {
                return [.. _connections.Select(c => new McpConnectedClient(c.Server.ClientInfo?.Name, c.Server.ClientInfo?.Version))];
            }
        }
    }

    /// <summary>Raised (on a pool thread) when a bridge connects, its client introduces itself, or it leaves.</summary>
    public event EventHandler? ClientsChanged;

    /// <summary>
    ///     Stops on a pool thread: the container may dispose this on the UI thread, and
    ///     <see cref="ReleaseAsync" />'s awaits would otherwise queue onto the thread this blocks.
    /// </summary>
    public void Dispose() => Task.Run(ReleaseAsync).GetAwaiter().GetResult();

    public async ValueTask DisposeAsync() => await ReleaseAsync();

    /// <summary>Opens the pipe. A name another process holds answers <see cref="McpPipeStart.InUse" />.</summary>
    public McpPipeStart Start()
    {
        lock (_gate)
        {
            if (_stop is not null) return McpPipeStart.AlreadyRunning;
            try
            {
                _listening = CreateInstance(true);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                return McpPipeStart.InUse;
            }

            _stop = new CancellationTokenSource();
            var token = _stop.Token;
            _accept = Task.Run(() => AcceptLoopAsync(token), CancellationToken.None);
            return McpPipeStart.Started;
        }
    }

    /// <summary>Closes the pipe and every bridge on it; each bridge is told goodbye first, so it exits.</summary>
    public Task StopAsync() => CloseAsync(goodbye: true);

    /// <summary>
    ///     Closes the pipe and every bridge on it without a goodbye, as the app does when it quits:
    ///     each bridge waits and reconnects to the DotCharter that runs next.
    /// </summary>
    public Task ReleaseAsync() => CloseAsync(goodbye: false);

    /// <summary>Closes every connected bridge, each told goodbye first so it exits; the pipe stays open for new ones.</summary>
    public Task DisconnectAllAsync() => CloseAllAsync(goodbye: true);

    private async Task CloseAsync(bool goodbye)
    {
        // The goodbye goes out while the servers still run: stopping cancels them.
        if (goodbye) await SayGoodbyeAsync();
        Task? accept;
        lock (_gate)
        {
            if (_stop is null) return;
            _stop.Cancel();
            _listening?.Dispose();
            _listening = null;
            accept = _accept;
            _accept = null;
        }

        if (accept is not null) await accept;
        await CloseAllAsync(goodbye: false);
        lock (_gate)
        {
            _stop?.Dispose();
            _stop = null;
        }
    }

    private async Task CloseAllAsync(bool goodbye)
    {
        Connection[] all;
        if (goodbye) await SayGoodbyeAsync();
        lock (_gate) all = [.. _connections];
        foreach (var c in all) c.Pipe.Dispose();
        foreach (var c in all) await c.Done;
    }

    /// <summary>The pipe's ACL: the current user alone, the network denied, the user as owner.</summary>
    internal static PipeSecurity CreateSecurity()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("The current Windows user has no SID.");
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(true, false);
        security.SetOwner(identity.Owner ?? user);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    private NamedPipeServerStream CreateInstance(bool first)
    {
        var options = PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        return NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, options, 0, 0, CreateSecurity());
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? waiting;
            lock (_gate) waiting = _listening;
            if (waiting is null) return;
            try
            {
                await waiting.WaitForConnectionAsync(token);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (IOException)
            {
                // The client left between connecting and being served; open a fresh instance.
                if (!Replace(waiting)) return;
                continue;
            }

            if (!Replace(waiting)) return;
            Serve(waiting, token);
        }
    }

    /// <summary>Opens the next listening instance in place of <paramref name="used" />; false once stopped.</summary>
    private bool Replace(NamedPipeServerStream used)
    {
        lock (_gate)
        {
            if (_stop is null || _stop.IsCancellationRequested || !ReferenceEquals(_listening, used)) return false;
            try
            {
                _listening = CreateInstance(false);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                _listening = null;
                return false;
            }

            return true;
        }
    }

    private void Serve(NamedPipeServerStream pipe, CancellationToken token)
    {
        lock (_gate)
        {
            if (_connections.Count >= MaxClients)
            {
                pipe.Dispose();
                return;
            }
        }

        // Say so again once the client's name is known: the status line and the log show it.
        var server = _server.Create(
            new StreamServerTransport(pipe, pipe, loggerFactory: _loggers),
            _loggers,
            () => ClientsChanged?.Invoke(this, EventArgs.Empty));
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = new Connection(pipe, server, done.Task);
        lock (_gate) _connections.Add(connection);
        ClientsChanged?.Invoke(this, EventArgs.Empty);
        _ = Task.Run(async () =>
        {
            try
            {
                await server.RunAsync(token);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
            {
                // The bridge or the host closed the pipe; that is how a connection ends.
            }
            finally
            {
                lock (_gate) _connections.Remove(connection);
                await server.DisposeAsync();
                await pipe.DisposeAsync();
                done.TrySetResult();
                ClientsChanged?.Invoke(this, EventArgs.Empty);
            }
        }, CancellationToken.None);
    }

    private async Task SayGoodbyeAsync()
    {
        Connection[] all;
        lock (_gate) all = [.. _connections];
        await Task.WhenAll(all.Select(SayGoodbyeToAsync));
    }

    // Bounded: a bridge that does not read within GoodbyeWait is closed all the same.
    private static async Task SayGoodbyeToAsync(Connection connection)
    {
        using var wait = new CancellationTokenSource(GoodbyeWait);
        try
        {
            await connection.Server.SendNotificationAsync(McpPipeName.GoodbyeMethod, wait.Token);
            await Task.Run(connection.Pipe.WaitForPipeDrain, wait.Token).WaitAsync(wait.Token);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            // The bridge is gone already or does not read; closing the pipe ends it either way.
        }
    }

    private sealed record Connection(NamedPipeServerStream Pipe, McpServer Server, Task Done);
}
