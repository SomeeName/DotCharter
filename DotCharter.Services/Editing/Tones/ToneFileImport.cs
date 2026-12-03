using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Editing.Tones;

/// <summary>Reads a DLC Builder tone file from disk (the file I/O the Tone designer view model may not do itself).</summary>
public static class ToneFileImport
{
    /// <summary>
    ///     Whether the file is binary, so a job for the package reader: every tone file and project is text, whatever the
    ///     file is called. A zero byte near the start says so, unless a UTF-16 byte-order mark explains it.
    /// </summary>
    public static async Task<bool> IsBinaryAsync(string path, CancellationToken cancellationToken = default)
    {
        var head = new byte[64];
        await using var stream = File.OpenRead(path);
        var length = await stream.ReadAtLeastAsync(head, head.Length, false, cancellationToken).ConfigureAwait(false);
        return head.AsSpan(0, length).Contains((byte)0) && (head[0], head[1]) is not ((0xFF, 0xFE) or (0xFE, 0xFF));
    }

    /// <summary>The tones in the file; <see cref="FormatException" /> when it is not a tone file, <see cref="IOException" /> when it cannot be read.</summary>
    public static async Task<IReadOnlyList<RsToneFileTone>> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        return RsToneFileReader.Read(text, RsToneFileReader.FallbackKeyFor(path));
    }
}
