using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.SongForm;
using DotCharter.Services.Audio.StemSeparation;
using DotCharter.Services.Editing.Tempo.RecordingAlignment;

namespace DotCharter.Services.Audio.Features;

/// <summary>The recording a feature read listens to: its name (<c>song</c> or the stem's) and its file.</summary>
public sealed record AudioFeatureSource(string Name, string Path);

/// <summary>
///     The audio features of the song and of the stems it already has, for the MCP's audio reads. The song is the audio
///     the transport plays; a stem is one the project declares that is on disk, resolved as the mixer resolves it
///     (<see cref="StemLoudnessReader.Locate" />). It never separates stems and never opens or writes the
///     <c>.dcstems</c> cache. Each file is decoded and read once per version (size and write time), and the last
///     <see cref="MaxCached" /> are kept, so paging through a song costs one decode. Opus stems are read too: these are
///     onsets and pitch for an agent to look at, not live note detection.
/// </summary>
public sealed class AudioFeatureStore(Func<string, (float[] Mono, int SampleRate)>? decode = null)
{
    /// <summary>The source name of the song's own audio.</summary>
    public const string Song = "song";

    /// <summary>How many read files are kept; the oldest goes first.</summary>
    public const int MaxCached = 6;

    private readonly Lock _gate = new();
    private readonly LinkedList<(string Key, AudioFeatureAnalyzer Features)> _cache = new();
    private readonly Func<string, (float[] Mono, int SampleRate)> _decode = decode ?? RecordingAlignmentAudio.DecodeMix;

    /// <summary>
    ///     The file behind <paramref name="source" />: <see cref="Song" /> (or empty) is <paramref name="songPath" />, any
    ///     other name a declared stem of that name (case-blind; <c>vocals</c> also finds <c>vocal</c>). Throws
    ///     <see cref="InvalidOperationException" /> with a plain reason when there is none.
    /// </summary>
    public static AudioFeatureSource Resolve(string? source, string? songPath, IReadOnlyList<Stem> declared, string? projectPath, string? audioFile)
    {
        var name = string.IsNullOrWhiteSpace(source) ? Song : source.Trim();
        if (string.Equals(name, Song, StringComparison.OrdinalIgnoreCase) || string.Equals(name, "mix", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrWhiteSpace(songPath) || !File.Exists(songPath)
                ? throw new InvalidOperationException("the song has no audio loaded")
                : new AudioFeatureSource(Song, songPath);
        }

        var (found, skipped) = StemLoudnessReader.Locate(declared, projectPath, audioFile);
        var match = found.FirstOrDefault(s => SameStem(s.Name, name));
        if (match is not null) return new AudioFeatureSource(match.Name, match.Path);
        if (skipped.FirstOrDefault(s => SameStem(s.Name, name)) is { } refused)
            throw new InvalidOperationException($"the \"{refused.Name}\" stem cannot be read: {refused.Reason}");
        var onDisk = found.Count == 0 ? "the song has no stems on disk" : $"the stems on disk are {string.Join(", ", found.Select(s => s.Name))}";
        throw new InvalidOperationException(
            $"no \"{name}\" stem: {onDisk}. Stems are never separated by this read; the separate_stems tool proposes separating them");
    }

    /// <summary>The features of <paramref name="path" />, read once per file version.</summary>
    public AudioFeatureAnalyzer Read(string path, CancellationToken cancellationToken = default)
    {
        var key = $"{Path.GetFullPath(path)}|{StemFolderProbe.Stamp(path)}";
        lock (_gate)
        {
            for (var node = _cache.First; node != null; node = node.Next)
            {
                if (node.Value.Key != key) continue;
                _cache.Remove(node);
                _cache.AddFirst(node);
                return node.Value.Features;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var (mono, rate) = _decode(path);
        var features = AudioFeatureAnalyzer.Analyze(mono, rate, cancellationToken);
        lock (_gate)
        {
            _cache.AddFirst((key, features));
            while (_cache.Count > MaxCached) _cache.RemoveLast();
        }

        return features;
    }

    private static bool SameStem(string declared, string asked)
    {
        var a = declared.Trim();
        return string.Equals(a, asked, StringComparison.OrdinalIgnoreCase)
               || string.Equals(a.TrimEnd('s', 'S'), asked.TrimEnd('s', 'S'), StringComparison.OrdinalIgnoreCase);
    }
}
