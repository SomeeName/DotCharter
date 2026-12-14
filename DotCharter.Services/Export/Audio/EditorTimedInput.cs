using JuceSharp.AudioIo;

namespace DotCharter.Services.Export.Audio;

/// <summary>
///     An ffmpeg input that puts every sound where the editor plays it.
/// </summary>
/// <remarks>
///     A chart is timed against what the editor plays, so a file ffmpeg re-encodes from a
///     lossy song (an added silence, a companion <c>song.ogg</c>, a packaged stem) must
///     start where the editor's decode starts. Both ffmpeg and the engine drop an MP3's
///     encoder delay, and encoding the editor's decode keeps any decoder difference that
///     remains out of the chart. A lossless file has no priming, so ffmpeg reads it directly; so does a format
///     the engine cannot read (Opus, AAC), where ffmpeg is the only decoder.
/// </remarks>
internal sealed class EditorTimedInput : IDisposable
{
    private static readonly HashSet<string> Lossless =
        new(StringComparer.OrdinalIgnoreCase) { ".wav", ".wave", ".flac", ".aif", ".aiff", ".aifc" };

    private readonly string? _temporary;

    private EditorTimedInput(string path, string? temporary)
    {
        Path = path;
        _temporary = temporary;
    }

    /// <summary>The file to hand ffmpeg as its input.</summary>
    public string Path { get; }

    /// <summary>True when <see cref="Path" /> is the editor's decode, not the source itself.</summary>
    public bool IsEditorDecode => _temporary != null;

    /// <summary>
    ///     The input for <paramref name="source" />: the file itself when it is lossless or
    ///     the engine cannot read it, otherwise a float WAVE of the editor's decode in the
    ///     temp folder, deleted on <see cref="Dispose" />.
    /// </summary>
    public static EditorTimedInput For(string source, Func<string, AudioBuffer?>? decode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (Lossless.Contains(System.IO.Path.GetExtension(source))) return new EditorTimedInput(source, null);

        var buffer = (decode ?? DecodeNative)(source);
        if (buffer is null || buffer.Channels <= 0 || buffer.SampleRate <= 0 || buffer.FrameCount == 0)
            return new EditorTimedInput(source, null);

        var temporary = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"dotcharter_editor_{Guid.NewGuid():N}.wav");
        try
        {
            using var writer = new WavWriter(temporary, buffer.SampleRate, buffer.Channels);
            writer.Write(buffer.Interleaved);
        }
        catch
        {
            BestEffortDelete.File(temporary);
            throw;
        }

        return new EditorTimedInput(temporary, temporary);
    }

    public void Dispose()
    {
        if (_temporary != null) BestEffortDelete.File(_temporary);
    }

    private static AudioBuffer? DecodeNative(string path)
    {
        try
        {
            return JuceAudioDecoder.Decode(path);
        }
        catch (Exception)
        {
            // No native DLL, or a format the engine cannot read: ffmpeg decodes the source itself.
            return null;
        }
    }
}
