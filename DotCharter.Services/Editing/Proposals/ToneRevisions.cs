using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     A tone's revision: a number read off its contents, so any change to its key, name or body gives another one.
///     52 bits, so a JSON reader that keeps numbers as doubles quotes it back exactly.
/// </summary>
public static class ToneRevisions
{
    /// <summary>The revision of one tone.</summary>
    public static long Of(ToneDefinition tone)
    {
        ArgumentNullException.ThrowIfNull(tone);
        return Hash([tone]);
    }

    /// <summary>The revision of the project's whole tone list.</summary>
    public static long OfAll(ChartProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Hash(project.ToneDefinitions);
    }

    private static long Hash(IEnumerable<ToneDefinition> tones)
    {
        var text = new StringBuilder();
        foreach (var tone in tones)
        {
            foreach (var part in new[] { tone.Key, tone.Name, tone.Json })
                text.Append(CultureInfo.InvariantCulture, $"{part.Length}:{part}");
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
        return (long)(BinaryPrimitives.ReadUInt64BigEndian(hash) >> 12);
    }
}
