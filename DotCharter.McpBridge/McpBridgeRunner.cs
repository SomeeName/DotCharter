using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text.Json;

namespace DotCharter.McpBridge;

/// <summary>The bridge's exit codes.</summary>
public static class BridgeExitCode
{
    /// <summary>The client or the app closed the connection.</summary>
    public const int Ok = 0;

    /// <summary>No pipe: the app is not running, or AI apps are off in its settings.</summary>
    public const int NotRunning = 2;

    /// <summary>The pipe exists but refused this user.</summary>
    public const int AccessRefused = 3;

    /// <summary>The client's first message was too long to be a request.</summary>
    public const int BadInput = 4;
}

/// <summary>
///     Copies bytes between the AI app (stdin/stdout) and DotCharter's pipe. It connects on the
///     client's first message; with no pipe to reach, it answers that message with a JSON-RPC
///     error in plain words and exits. When either side closes, it exits.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class McpBridgeRunner
{
    /// <summary>The answer when no pipe can be reached.</summary>
    public const string NotRunningMessage =
        "DotCharter is not running, or AI apps are off in DotCharter's Settings > Online & AI.";

    /// <summary>The answer when the pipe refuses this user.</summary>
    public const string RefusedMessage =
        "DotCharter's pipe refused this connection: it belongs to another Windows user.";

    /// <summary>The longest first message the bridge reads before it gives up looking for its end.</summary>
    public const int MaxFirstMessageBytes = 1024 * 1024;

    private const int ServerError = -32000;

    public static async Task<int> RunAsync(Stream input, Stream output, TextWriter log, string pipeName, TimeSpan connectTimeout)
    {
        var first = await ReadFirstMessageAsync(input);
        if (first is null) return BridgeExitCode.Ok;
        if (first.Value.LineLength < 0)
        {
            log.WriteLine($"DotCharter MCP bridge: the first message is over {MaxFirstMessageBytes} bytes with no line end.");
            return BridgeExitCode.BadInput;
        }

        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var refused = await ConnectAsync(pipe, connectTimeout);
        if (refused is not null)
        {
            var (code, message) = refused.Value;
            log.WriteLine("DotCharter MCP bridge: " + message);
            await AnswerErrorAsync(output, first.Value.Bytes.AsMemory(0, first.Value.LineLength), message);
            return code;
        }

        await pipe.WriteAsync(first.Value.Bytes);
        await pipe.FlushAsync();
        var up = input.CopyToAsync(pipe);
        var down = CopyAndFlushAsync(pipe, output);
        await Task.WhenAny(up, down);
        return BridgeExitCode.Ok;
    }

    private static async Task<(int Code, string Message)?> ConnectAsync(NamedPipeClientStream pipe, TimeSpan timeout)
    {
        try
        {
            await pipe.ConnectAsync((int)timeout.TotalMilliseconds);
            return null;
        }
        catch (TimeoutException)
        {
            return (BridgeExitCode.NotRunning, NotRunningMessage);
        }
        catch (UnauthorizedAccessException)
        {
            return (BridgeExitCode.AccessRefused, RefusedMessage);
        }
        catch (IOException)
        {
            return (BridgeExitCode.NotRunning, NotRunningMessage);
        }
    }

    /// <summary>
    ///     Reads until the first line end. <c>Bytes</c> is everything read (it may hold the start
    ///     of the next message); <c>LineLength</c> is the first line's length, or -1 when the cap
    ///     came first. Null when stdin closed before any byte.
    /// </summary>
    internal static async Task<(byte[] Bytes, int LineLength)?> ReadFirstMessageAsync(Stream input)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (buffer.Length < MaxFirstMessageBytes)
        {
            var read = await input.ReadAsync(chunk);
            if (read == 0) break;
            var end = Array.IndexOf(chunk, (byte)'\n', 0, read);
            var before = (int)buffer.Length;
            buffer.Write(chunk, 0, read);
            if (end >= 0) return (buffer.ToArray(), before + end);
        }

        if (buffer.Length == 0) return null;
        return buffer.Length >= MaxFirstMessageBytes ? (buffer.ToArray(), -1) : (buffer.ToArray(), (int)buffer.Length);
    }

    /// <summary>A JSON-RPC error for the request in <paramref name="request" />, one line.</summary>
    internal static byte[] ErrorFor(ReadOnlyMemory<byte> request, string message)
    {
        var id = RequestId(request);
        var answer = new MemoryStream();
        using (var json = new Utf8JsonWriter(answer))
        {
            json.WriteStartObject();
            json.WriteString("jsonrpc", "2.0");
            json.WritePropertyName("id");
            if (id is null) json.WriteNullValue();
            else json.WriteRawValue(id, skipInputValidation: false);
            json.WriteStartObject("error");
            json.WriteNumber("code", ServerError);
            json.WriteString("message", message);
            json.WriteEndObject();
            json.WriteEndObject();
        }

        answer.WriteByte((byte)'\n');
        return answer.ToArray();
    }

    private static async Task AnswerErrorAsync(Stream output, ReadOnlyMemory<byte> request, string message)
    {
        if (RequestId(request) is null) return;
        await output.WriteAsync(ErrorFor(request, message));
        await output.FlushAsync();
    }

    /// <summary>The request's <c>id</c> as raw JSON, or null for a notification or text that is not JSON.</summary>
    private static string? RequestId(ReadOnlyMemory<byte> request)
    {
        try
        {
            using var doc = JsonDocument.Parse(request);
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty("id", out var id) &&
                   id.ValueKind is JsonValueKind.String or JsonValueKind.Number
                ? id.GetRawText()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task CopyAndFlushAsync(Stream from, Stream to)
    {
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await from.ReadAsync(buffer)) > 0)
        {
            await to.WriteAsync(buffer.AsMemory(0, read));
            await to.FlushAsync();
        }
    }
}
