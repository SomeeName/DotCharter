using System.Text;
using System.Text.Json;

namespace DotCharter.McpBridge;

/// <summary>
///     The top-level fields of one JSON-RPC message that the bridge looks at: its method, its id as raw
///     JSON and its result as raw JSON. Read with <see cref="Utf8JsonReader" />, so nothing is bound by
///     reflection and the NativeAOT build stays warning-free.
/// </summary>
internal readonly record struct JsonRpcLine(string? Method, string? Id, ReadOnlyMemory<byte> Result)
{
    /// <summary>A request: it has a method and an id.</summary>
    public bool IsRequest => Method is not null && Id is not null;

    /// <summary>An answer: it has an id and no method.</summary>
    public bool IsAnswer => Method is null && Id is not null;

    /// <summary>The fields of <paramref name="line" />; all empty when it is not a JSON object.</summary>
    public static JsonRpcLine Read(ReadOnlyMemory<byte> line)
    {
        try
        {
            var reader = new Utf8JsonReader(line.Span);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return default;
            string? method = null, id = null;
            ReadOnlyMemory<byte> result = default;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();
                var start = (int)reader.TokenStartIndex;
                reader.Skip();
                var value = line[start..(int)reader.BytesConsumed];
                switch (name)
                {
                    case "method" when reader.TokenType == JsonTokenType.String:
                        method = reader.GetString();
                        break;
                    case "id" when reader.TokenType is JsonTokenType.String or JsonTokenType.Number:
                        id = Encoding.UTF8.GetString(value.Span);
                        break;
                    case "result":
                        result = value;
                        break;
                }
            }

            return new JsonRpcLine(method, id, result);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    /// <summary><paramref name="line" /> (a JSON object) with its <c>id</c> replaced by the string <paramref name="id" />.</summary>
    public static byte[] WithId(ReadOnlyMemory<byte> line, string id)
    {
        using var doc = JsonDocument.Parse(line);
        var answer = new MemoryStream();
        using (var json = new Utf8JsonWriter(answer))
        {
            json.WriteStartObject();
            foreach (var field in doc.RootElement.EnumerateObject())
            {
                if (field.NameEquals("id")) json.WriteString("id", id);
                else field.WriteTo(json);
            }

            json.WriteEndObject();
        }

        return answer.ToArray();
    }
}

/// <summary>
///     Splits a stream into lines (the stdio transport puts one JSON-RPC message on each). A line
///     comes back without its line end; null means the stream ended.
/// </summary>
internal sealed class LineReader(Stream stream, byte[]? seed = null)
{
    /// <summary>The longest line read before the stream is treated as broken.</summary>
    public const int MaxLineBytes = 64 * 1024 * 1024;

    private byte[] _buffer = seed is { Length: > 0 } ? [.. seed, .. new byte[64 * 1024]] : new byte[64 * 1024];
    private int _start;
    private int _end = seed?.Length ?? 0;

    public async Task<byte[]?> ReadLineAsync(CancellationToken token)
    {
        var searched = _start;
        while (true)
        {
            var at = Array.IndexOf(_buffer, (byte)'\n', searched, _end - searched);
            if (at >= 0)
            {
                var line = _buffer[_start..(at > _start && _buffer[at - 1] == '\r' ? at - 1 : at)];
                _start = at + 1;
                return line;
            }

            searched = _end;
            if (_end == _buffer.Length) searched -= Compact();
            var read = await stream.ReadAsync(_buffer.AsMemory(_end), token);
            if (read == 0)
            {
                if (_start == _end) return null;
                var rest = _buffer[_start.._end];
                _start = _end;
                return rest;
            }

            _end += read;
        }
    }

    // Moves the unread part to the front, growing the buffer when it is full; returns how far it moved.
    private int Compact()
    {
        var moved = _start;
        var length = _end - _start;
        if (length == _buffer.Length)
        {
            if (length >= MaxLineBytes) throw new IOException($"a message is over {MaxLineBytes} bytes with no line end");
            Array.Resize(ref _buffer, Math.Min(_buffer.Length * 2, MaxLineBytes));
        }
        else
        {
            Array.Copy(_buffer, _start, _buffer, 0, length);
        }

        _start = 0;
        _end = length;
        return moved;
    }
}
