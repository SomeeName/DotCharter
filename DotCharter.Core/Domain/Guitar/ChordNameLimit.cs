using System.Text;

namespace DotCharter.Core.Domain.Guitar;

/// <summary>
///     The one chord-name length limit. The Rocksmith chord-template record holds a name in a fixed
///     32-byte field whose last byte stays 0, and the export contract keeps names to 30 characters. Everything
///     that limits or cuts a chord name (proposals, MCP steps, imports, the export projection, the
///     validation rule) uses this, so a name that passes one place is never cut silently in another.
/// </summary>
public static class ChordNameLimit
{
    /// <summary>The most UTF-8 bytes of a chord name the export keeps.</summary>
    public const int MaxBytes = 30;

    /// <summary>True when the export would cut <paramref name="name" />.</summary>
    public static bool Exceeds(string? name) => name != null && Encoding.UTF8.GetByteCount(name) > MaxBytes;

    /// <summary>The name as exported: cut to <see cref="MaxBytes" /> bytes on a code-point boundary.</summary>
    public static string Export(string? name)
    {
        if (string.IsNullOrEmpty(name) || !Exceeds(name)) return name ?? "";
        var builder = new StringBuilder();
        var bytes = 0;
        foreach (var rune in name.EnumerateRunes())
        {
            bytes += rune.Utf8SequenceLength;
            if (bytes > MaxBytes) break;
            builder.Append(rune.ToString());
        }

        return builder.ToString();
    }
}
