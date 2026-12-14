using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace DotCharter.McpBridge;

/// <summary>
///     One AI app's connection through the bridge, message by message. It passes every line through
///     unchanged and remembers what a reconnect needs: the client's <c>initialize</c> and the tool
///     list the client last got. When the app closes the pipe without saying goodbye (it quit or is
///     updating), the bridge waits for it to come back, replays the handshake, and tells the client
///     <c>notifications/tools/list_changed</c> when the new app serves a different tool list.
///     When the app says goodbye first (Disconnect all, AI apps turned off), the bridge exits.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class BridgeSession(Stream input, Stream output, TextWriter log, string pipeName)
{
    /// <summary>The answer to a request while the app is away.</summary>
    public const string AwayMessage =
        "DotCharter closed. This connection comes back by itself when DotCharter runs again with AI apps on " +
        "(Settings > Online & AI); then reload the tool list if you are told it changed, and try again.";

    /// <summary>The notification the client gets when the app it reaches now serves a different tool list.</summary>
    public const string ListChangedLine = """{"jsonrpc":"2.0","method":"notifications/tools/list_changed"}""";

    private const string InitializedLine = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";
    private const string OwnIdPrefix = "dotcharter-bridge-";

    private readonly SemaphoreSlim _toClient = new(1, 1);
    private readonly SemaphoreSlim _toApp = new(1, 1);
    private readonly object _gate = new();
    private readonly HashSet<string> _pending = [];
    private readonly HashSet<string> _listRequests = [];
    private byte[]? _initialize;
    private bool _initialized;
    private string? _toolsSeen;
    private string? _relistId;
    private int _ownIds;
    private NamedPipeClientStream? _pipe;
    private bool _exeFreed;

    /// <summary>How often the bridge looks for the app again while it is away.</summary>
    public TimeSpan RetryEvery { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>The bridge exe, renamed aside while the app is away so an update can replace it.</summary>
    public string? ExePath { get; init; } = Environment.ProcessPath;

    /// <summary>Relays until the client closes stdin or the app says goodbye. <paramref name="first" /> is what stdin gave so far.</summary>
    public async Task<int> RunAsync(NamedPipeClientStream pipe, byte[] first)
    {
        _pipe = pipe;
        using var stop = new CancellationTokenSource();
        var up = FromClientAsync(new LineReader(input, first), stop.Token);
        var down = FromAppAsync(pipe, stop.Token);
        await Task.WhenAny(up, down);
        await stop.CancelAsync();
        lock (_gate) _pipe?.Dispose();
        // Not the client side: a read from stdin ignores cancellation, and the process ends anyway.
        await Quietly(down);
        return BridgeExitCode.Ok;
    }

    private async Task FromClientAsync(LineReader client, CancellationToken token)
    {
        while (await client.ReadLineAsync(token) is { } line)
        {
            if (line.Length == 0) continue;
            var message = JsonRpcLine.Read(line);
            lock (_gate)
            {
                if (message.Method == "initialize") _initialize = line;
                if (message.Method == "notifications/initialized") _initialized = true;
                if (message.IsRequest) _pending.Add(message.Id!);
                if (message.IsRequest && message.Method == "tools/list") _listRequests.Add(message.Id!);
            }

            if (await ToAppAsync(line, token) || !message.IsRequest) continue;
            lock (_gate) Forget(message.Id!);
            await ToClientAsync(McpBridgeRunner.ErrorWithId(message.Id, AwayMessage), token);
        }
    }

    // One connection after another until the app says goodbye or the session stops.
    private async Task FromAppAsync(NamedPipeClientStream pipe, CancellationToken token)
    {
        while (true)
        {
            var goodbye = await RelayFromAppAsync(pipe, token);
            lock (_gate)
            {
                _pipe = null;
                _relistId = null;
            }

            await pipe.DisposeAsync();
            if (goodbye || token.IsCancellationRequested) return;
            await AnswerPendingAsync(token);
            if (!_exeFreed) _exeFreed = BridgeExeRelease.MoveAside(ExePath, Environment.ProcessId, log) is not null;
            var next = await ReconnectAsync(token);
            if (next is null) return;
            await HandshakeAsync(next, token);
            pipe = next;
        }
    }

    // True when the app said goodbye before it closed the pipe.
    private async Task<bool> RelayFromAppAsync(NamedPipeClientStream pipe, CancellationToken token)
    {
        var app = new LineReader(pipe);
        try
        {
            while (await app.ReadLineAsync(token) is { } line)
            {
                if (line.Length == 0) continue;
                var message = JsonRpcLine.Read(line);
                if (message.Method == McpPipeName.GoodbyeMethod) return true;
                if (message.IsAnswer && message.Id!.StartsWith("\"" + OwnIdPrefix, StringComparison.Ordinal))
                {
                    await OwnAnswerAsync(message, token);
                    continue;
                }

                if (message.IsAnswer)
                {
                    lock (_gate)
                    {
                        if (_listRequests.Contains(message.Id!) && !message.Result.IsEmpty) _toolsSeen = Fingerprint(message.Result);
                        Forget(message.Id!);
                    }
                }

                await ToClientAsync(line, token);
            }
        }
        catch (IOException)
        {
            // The app went away mid-line.
        }

        return false;
    }

    // The answer to the bridge's own initialize (dropped) or tools/list (compared with what the client saw).
    private async Task OwnAnswerAsync(JsonRpcLine message, CancellationToken token)
    {
        bool changed;
        lock (_gate)
        {
            if (message.Id != _relistId || message.Result.IsEmpty) return;
            _relistId = null;
            changed = _toolsSeen is not null && _toolsSeen != Fingerprint(message.Result);
        }

        if (!changed) return;
        log.WriteLine("DotCharter MCP bridge: the app's tool list changed; telling the client.");
        await ToClientAsync(Encoding.UTF8.GetBytes(ListChangedLine), token);
    }

    private async Task<NamedPipeClientStream?> ReconnectAsync(CancellationToken token)
    {
        log.WriteLine("DotCharter MCP bridge: DotCharter closed the pipe; waiting for it to come back.");
        while (!token.IsCancellationRequested)
        {
            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.ConnectAsync(50, token);
                log.WriteLine("DotCharter MCP bridge: reconnected.");
                return pipe;
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                await pipe.DisposeAsync();
            }

            try
            {
                await Task.Delay(RetryEvery, token);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        return null;
    }

    // The new app gets the client's own initialize (under the bridge's id) and, when the client has
    // seen a tool list, the bridge asks for the new one to compare. Client lines wait until this is sent.
    private async Task HandshakeAsync(NamedPipeClientStream pipe, CancellationToken token)
    {
        var lines = new List<byte[]>();
        lock (_gate)
        {
            if (_initialize is not null) lines.Add(JsonRpcLine.WithId(_initialize, NewOwnId()));
            if (_initialized) lines.Add(Encoding.UTF8.GetBytes(InitializedLine));
            if (_toolsSeen is not null)
            {
                var id = NewOwnId();
                _relistId = "\"" + id + "\"";
                lines.Add(Encoding.UTF8.GetBytes($$"""{"jsonrpc":"2.0","id":"{{id}}","method":"tools/list"}"""));
            }
        }

        await _toApp.WaitAsync(token);
        try
        {
            foreach (var line in lines) await WriteLineAsync(pipe, line, token);
            lock (_gate) _pipe = pipe;
        }
        catch (IOException)
        {
            // Gone again at once; the relay sees the closed pipe and waits once more.
            lock (_gate) _pipe = pipe;
        }
        finally
        {
            _toApp.Release();
        }
    }

    private async Task AnswerPendingAsync(CancellationToken token)
    {
        string[] pending;
        lock (_gate)
        {
            pending = [.. _pending];
            _pending.Clear();
            _listRequests.Clear();
        }

        foreach (var id in pending) await ToClientAsync(McpBridgeRunner.ErrorWithId(id, AwayMessage), token);
    }

    // False when no app is connected or the write failed.
    private async Task<bool> ToAppAsync(byte[] line, CancellationToken token)
    {
        await _toApp.WaitAsync(token);
        try
        {
            NamedPipeClientStream? pipe;
            lock (_gate) pipe = _pipe;
            if (pipe is null) return false;
            await WriteLineAsync(pipe, line, token);
            return true;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            return false;
        }
        finally
        {
            _toApp.Release();
        }
    }

    private async Task ToClientAsync(byte[] line, CancellationToken token)
    {
        await _toClient.WaitAsync(token);
        try
        {
            await WriteLineAsync(output, line, token);
        }
        finally
        {
            _toClient.Release();
        }
    }

    private static async Task WriteLineAsync(Stream to, byte[] line, CancellationToken token)
    {
        var withEnd = line.Length > 0 && line[^1] == '\n' ? line : [.. line, (byte)'\n'];
        await to.WriteAsync(withEnd, token);
        await to.FlushAsync(token);
    }

    private void Forget(string id)
    {
        _pending.Remove(id);
        _listRequests.Remove(id);
    }

    private string NewOwnId() => OwnIdPrefix + ++_ownIds;

    private static string Fingerprint(ReadOnlyMemory<byte> result) => Convert.ToHexString(SHA256.HashData(result.Span));

    private static async Task Quietly(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The session is over; how each side stopped does not matter.
        }
    }
}
