using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.StemSeparation;
using DotCharter.Services.Editing.Tempo.RecordingAlignment;

namespace DotCharter.Services.Audio.Features;

/// <summary>
///     The analyses of the stems a song already has (<see cref="StemAnalysis" />: the pitch track, the plucks and a copy
///     for fine pitch), shared by every stem check (notes against the stem, pitch probes, gaps, sustain and technique hints). A stem is found as the other audio reads find it
///     (<see cref="AudioFeatureStore.Resolve" />: declared, on disk, not shifted), so it never separates stems and never
///     opens or writes the <c>.dcstems</c> cache. Each analysis is computed once per stem file version (size and write time)
///     and options, and the last <see cref="MaxCached" /> are kept; a second read is a lookup. An Opus file is refused:
///     those are playback files, and a note check reads the decoded WAV stems.
/// </summary>
public sealed class StemPitchTrackStore(Func<string, (float[] Mono, int SampleRate)>? decode = null)
{
    /// <summary>How many tracks are kept; the oldest goes first.</summary>
    public const int MaxCached = 4;

    private readonly Lock _gate = new();
    private readonly LinkedList<(string Key, StemAnalysis Analysis)> _cache = new();
    private readonly Func<string, (float[] Mono, int SampleRate)> _decode = decode ?? RecordingAlignmentAudio.DecodeMix;

    /// <summary>
    ///     The stem file named <paramref name="stem" /> (required: a note check listens to one instrument, never the mix).
    ///     Throws <see cref="InvalidOperationException" /> with a plain reason when there is none or it is an Opus file.
    /// </summary>
    public static AudioFeatureSource Resolve(string? stem, IReadOnlyList<Stem> declared, string? projectPath, string? audioFile)
    {
        var name = stem?.Trim() ?? "";
        if (name.Length == 0 || name.Equals(AudioFeatureStore.Song, StringComparison.OrdinalIgnoreCase) || name.Equals("mix", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("name a stem (such as bass or guitar); notes are checked against one instrument, never the mix");
        var found = AudioFeatureStore.Resolve(stem, null, declared, projectPath, audioFile);
        return string.Equals(Path.GetExtension(found.Path), ".opus", StringComparison.OrdinalIgnoreCase)
            ? throw new InvalidOperationException($"the \"{found.Name}\" stem is an Opus playback file; notes are checked only against decoded stems")
            : found;
    }

    /// <summary>The pitch track of <paramref name="path" /> with <paramref name="options" />, computed once per file version.</summary>
    public StemPitchTrack Read(string path, StemPitchTrackOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadAnalysis(path, options, cancellationToken).Pitch;

    /// <summary>The whole analysis of <paramref name="path" /> with <paramref name="options" />, computed once per file version.</summary>
    public StemAnalysis ReadAnalysis(string path, StemPitchTrackOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= StemPitchTrackOptions.Default;
        var key = $"{Path.GetFullPath(path)}|{StemFolderProbe.Stamp(path)}|{options}";
        lock (_gate)
        {
            for (var node = _cache.First; node != null; node = node.Next)
            {
                if (node.Value.Key != key) continue;
                _cache.Remove(node);
                _cache.AddFirst(node);
                return node.Value.Analysis;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var (mono, rate) = _decode(path);
        var analysis = StemAnalysis.Analyze(mono, rate, options, cancellationToken);
        lock (_gate)
        {
            _cache.AddFirst((key, analysis));
            while (_cache.Count > MaxCached) _cache.RemoveLast();
        }

        return analysis;
    }
}
