using System.Security.Cryptography;
using System.Text;
using ModelContextProtocol.Protocol;

namespace DotCharter.Mcp;

/// <summary>
///     Makes a resent change call safe. A call that names a <c>requestId</c> runs once per client: the same id
///     again gets the first call's answer (and waits for it while that call still runs), so a client whose call
///     timed out can send it again without making a second proposal. An id sent again with another tool or other
///     arguments is refused. A call that ended in a tool error changed nothing, so its id is freed for a retry.
///     The last <see cref="MaxIds" /> ids are kept for the app run, across reconnects of the same client.
/// </summary>
internal sealed class McpRequestIds
{
    /// <summary>How many ids are remembered; the oldest is forgotten first.</summary>
    public const int MaxIds = 512;

    /// <summary>The longest id a call may send.</summary>
    public const int MaxIdLength = 128;

    private readonly Dictionary<(string Source, string Id), Call> _calls = [];
    private readonly Queue<((string Source, string Id) Key, Call Call)> _order = new();
    private readonly Lock _gate = new();

    /// <summary>Runs <paramref name="run" /> unless this client already sent <paramref name="id" />; then the first answer.</summary>
    public async Task<CallToolResult> RunOnceAsync(string source, string id, string tool, string arguments, Func<Task<CallToolResult>> run)
    {
        if (id.Length is 0 or > MaxIdLength)
            throw new McpToolException($"malformed arguments: requestId must be 1 to {MaxIdLength} characters");

        var key = (source, id);
        var hash = Hash(tool, arguments);
        Call call;
        bool first;
        lock (_gate)
        {
            first = !_calls.TryGetValue(key, out var seen);
            if (!first && seen!.Hash != hash)
                throw new McpToolException($"requestId \"{id}\" was already used for another call; send a new id with a new request");
            call = seen ?? Remember(key, new Call(hash, new TaskCompletionSource<CallToolResult>(TaskCreationOptions.RunContinuationsAsynchronously)));
        }

        if (!first) return await call.Result.Task;
        try
        {
            var result = await run();
            if (result.IsError == true) Forget(key, call);
            call.Result.SetResult(result);
            return result;
        }
        catch (Exception e)
        {
            Forget(key, call);
            call.Result.SetException(e);
            throw;
        }
    }

    private Call Remember((string, string) key, Call call)
    {
        _calls[key] = call;
        _order.Enqueue((key, call));
        while (_order.Count > MaxIds)
        {
            // An id freed by a tool error and sent again is queued twice; only its newest entry still holds the call.
            var (oldKey, oldCall) = _order.Dequeue();
            if (_calls.TryGetValue(oldKey, out var held) && ReferenceEquals(held, oldCall)) _calls.Remove(oldKey);
        }

        return call;
    }

    private void Forget((string, string) key, Call call)
    {
        lock (_gate)
        {
            if (_calls.TryGetValue(key, out var held) && ReferenceEquals(held, call)) _calls.Remove(key);
        }
    }

    private static string Hash(string tool, string arguments) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tool + "\n" + arguments)));

    private sealed record Call(string Hash, TaskCompletionSource<CallToolResult> Result);
}
