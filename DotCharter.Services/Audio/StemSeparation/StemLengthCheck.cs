using JuceSharp.AudioIo;

namespace DotCharter.Services.Audio.StemSeparation;

/// <summary>A stem whose length says it was separated from other audio than the song's.</summary>
public sealed record StemLengthMismatch(string Name, string Path, double StemSeconds, double SourceSeconds);

/// <summary>
///     Tells stems made from THIS audio apart from stems made from another version of it
///     (Add silence undone left 255.2 s guitar and piano stems beside a 254.2 s song).
///     Lengths come from the file headers, so a check costs a few reads, not a decode.
///     Same tolerance as <see cref="StemTimeBase" />.
/// </summary>
public static class StemLengthCheck
{
    /// <summary>
    ///     The file's length in seconds from its header, or <c>null</c> when it cannot be read.
    ///     A <c>.wav</c> is read here (stems always are WAV); anything else asks the native
    ///     decoder's header probe. A file that does not parse is unknown, never "wrong".
    /// </summary>
    public static double? ProbeSeconds(string path)
    {
        try
        {
            if (string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase))
                return WavSeconds(path);
            var (rate, _, frames) = JuceAudioDecoder.Probe(path);
            return rate > 0 && frames > 0 ? (double)frames / rate : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException or JuceSharp.JuceAudioException or DllNotFoundException
                                       or EntryPointNotFoundException or TypeInitializationException)
        {
            return null;
        }
    }

    /// <summary>RIFF/WAVE length: the data chunk's size over the format's bytes per second.</summary>
    internal static double? WavSeconds(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new BinaryReader(stream);
        if (stream.Length < 12 || reader.ReadUInt32() != 0x46464952 /* RIFF */) return null;
        reader.ReadUInt32();
        if (reader.ReadUInt32() != 0x45564157 /* WAVE */) return null;
        uint byteRate = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            var id = reader.ReadUInt32();
            long size = reader.ReadUInt32();
            var body = stream.Position;
            if (id == 0x20746D66 /* "fmt " */ && size >= 16)
            {
                reader.ReadUInt16();
                reader.ReadUInt16();
                reader.ReadUInt32();
                byteRate = reader.ReadUInt32();
            }
            else if (id == 0x61746164 /* data */)
            {
                // A streaming writer may leave the size unset; the bytes on disk are the truth.
                var available = stream.Length - body;
                if (size == uint.MaxValue || size > available) size = available;
                return byteRate > 0 && size > 0 ? (double)size / byteRate : null;
            }

            stream.Position = body + size + (size & 1);
        }

        return null;
    }

    /// <summary>
    ///     The stems whose length disagrees with <paramref name="sourcePath" />. When the
    ///     source itself cannot be measured nothing is reported: an unknown length is no
    ///     proof that a stem is wrong. A stem that cannot be measured is not reported either.
    /// </summary>
    public static IReadOnlyList<StemLengthMismatch> FindMismatches(
        IEnumerable<(string Name, string Path)> stems, string sourcePath, Func<string, double?> probeSeconds)
    {
        if (probeSeconds(sourcePath) is not { } sourceSeconds) return [];
        var mismatches = new List<StemLengthMismatch>();
        foreach (var (name, path) in stems)
        {
            if (probeSeconds(path) is not { } stemSeconds) continue;
            if (!StemTimeBase.Matches(stemSeconds, sourceSeconds))
                mismatches.Add(new StemLengthMismatch(name, path, stemSeconds, sourceSeconds));
        }

        return mismatches;
    }

    /// <summary>One log line naming every mismatched stem and both lengths.</summary>
    public static string Describe(IReadOnlyList<StemLengthMismatch> mismatches) =>
        string.Join(", ", mismatches.Select(m =>
            FormattableString.Invariant($"{m.Name} {m.StemSeconds:0.000} s vs audio {m.SourceSeconds:0.000} s")));
}
