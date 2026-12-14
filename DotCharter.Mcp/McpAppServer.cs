using System.Runtime.Versioning;
using DotCharter.Services.Online.AiApps;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Mcp;

/// <summary>
///     The settings page's handle on <see cref="McpPipeHost" />: start, stop, disconnect, the
///     connected AI apps, and the bridge path the copy buttons print. It logs every start, stop,
///     connect and leave under <see cref="AppLogCategory.Mcp" />, with the client's name and version
///     and never the chart's contents. The app hands it the host to own (<c>ownsHost</c>), so
///     disposing it closes the pipe; a test that builds the host itself disposes it itself.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class McpAppServer : IAiAppServer, IDisposable, IAsyncDisposable
{
    /// <summary>The bridge exe's file name, beside the app's own files in <c>app\</c>.</summary>
    public const string BridgeFileName = "DotCharter.McpBridge.exe";

    private readonly McpPipeHost _host;
    private readonly IAppLogger? _logger;
    private readonly bool _ownsHost;
    private readonly object _gate = new();
    private List<AiAppClient> _seen = [];

    public McpAppServer(McpPipeHost host, IAppLogger? logger = null, string? bridgePath = null, bool ownsHost = false)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _logger = logger;
        _ownsHost = ownsHost;
        BridgePath = bridgePath ?? Path.Combine(AppContext.BaseDirectory, BridgeFileName);
        _host.ClientsChanged += OnClientsChanged;
    }

    public bool IsRunning => _host.IsRunning;

    public IReadOnlyList<AiAppClient> Clients => [.. _host.Clients.Select(c => new AiAppClient(c.Name, c.Version))];

    public string BridgePath { get; }

    public event EventHandler? ClientsChanged;

    public AiAppServerStart Start()
    {
        var result = _host.Start() switch
        {
            McpPipeStart.Started => AiAppServerStart.Started,
            McpPipeStart.AlreadyRunning => AiAppServerStart.AlreadyRunning,
            _ => AiAppServerStart.InUse
        };
        if (result == AiAppServerStart.InUse)
            _logger?.Warning(AppLogCategory.Mcp, "AI apps could not be turned on: another DotCharter already serves them.");
        else if (result == AiAppServerStart.Started)
            _logger?.Info(AppLogCategory.Mcp, $"AI apps turned on; waiting on pipe '{_host.PipeName}'.");
        return result;
    }

    public async Task StopAsync()
    {
        if (!_host.IsRunning) return;
        await _host.StopAsync().ConfigureAwait(false);
        _logger?.Info(AppLogCategory.Mcp, "AI apps turned off; the pipe is closed.");
    }

    public void Dispose()
    {
        _host.ClientsChanged -= OnClientsChanged;
        if (_ownsHost) _host.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        _host.ClientsChanged -= OnClientsChanged;
        if (_ownsHost) await _host.DisposeAsync().ConfigureAwait(false);
    }

    public async Task ReleaseAsync()
    {
        if (!_host.IsRunning) return;
        await _host.ReleaseAsync().ConfigureAwait(false);
        _logger?.Info(AppLogCategory.Mcp, "The pipe is closed for shutdown; connected AI apps reconnect to the next DotCharter.");
    }

    public async Task DisconnectAllAsync()
    {
        var count = _host.Clients.Count;
        await _host.DisconnectAllAsync().ConfigureAwait(false);
        _logger?.Info(AppLogCategory.Mcp, $"Disconnected {count} AI app(s) on request.");
    }

    private void OnClientsChanged(object? sender, EventArgs e)
    {
        var now = Clients.ToList();
        List<AiAppClient> before;
        lock (_gate)
        {
            before = _seen;
            _seen = now;
        }

        // A connection is logged once it has a name, so a client shows as "joined" after its handshake.
        foreach (var joined in now.Where(c => c.Name is not null).Except(before.Where(c => c.Name is not null)))
            _logger?.Info(AppLogCategory.Mcp, $"AI app connected: {joined.Name} {joined.Version}.");
        // A client that had no name yet and now has one is the same client, not one that left.
        var namedNow = now.Count(c => c.Name is not null) - before.Count(c => c.Name is not null);
        var renamed = Math.Max(0, namedNow);
        foreach (var left in before.Except(now).Where(c => c.Name is not null || renamed-- <= 0))
            _logger?.Info(AppLogCategory.Mcp, $"AI app left: {left.Name ?? DotCharterMcpServer.UnnamedClient} {left.Version}.");
        ClientsChanged?.Invoke(this, EventArgs.Empty);
    }
}
