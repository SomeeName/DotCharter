using DotCharter.Analysis.Form;
using DotCharter.Services.Audio.StemSeparation;
using DotCharter.Services.Export.Audio;

namespace DotCharter.Services.Audio.SongForm;

/// <summary>One stem on disk: the name the project gives it and its file.</summary>
public sealed record StemFile(string Name, string Path);

/// <summary>A stem that could not be read for loudness, and why, in plain words.</summary>
public sealed record StemSkipped(string Name, string Reason);

/// <summary>
///     The loudness of the stems a song already has, for the song form read. It only reads stems already on disk that the
///     project declares: it never separates and
///     never opens or writes the <c>.dcstems</c> cache. Each stem is decoded once and kept as 50 ms loudness frames, keyed
///     by its path, size and write time, so a second read of an unchanged stem costs nothing; a re-separated stem
///     (a new write time) is decoded again. Decoding an Opus stem here is fine: this is a loudness reading, not note
///     detection.
/// </summary>
public sealed class StemLoudnessReader(Func<string, PcmAudio>? load = null)
{
    /// <summary>How many decoded stems are kept; the oldest goes first.</summary>
    public const int MaxCached = 12;

    private readonly Lock _gate = new();
    private readonly LinkedList<(string Key, LoudnessFrames Frames)> _cache = new();
    private readonly Func<string, PcmAudio> _load = load ?? (path => PcmAudioLoader.Load(path, []));

    /// <summary>
    ///     The stems the project declares that exist on disk, in the project's order, resolved as the mixer resolves them
    ///     (<see cref="StemFolderProbe.ResolveStemPath" />); a stem declared with an offset is skipped, since its timing is
    ///     not the song's. Only declared stems: a <c>stems/</c> folder the project does not name yet is the mixer's to
    ///     adopt on open, and adopting it takes a lock file, which a read must not write.
    /// </summary>
    public static (IReadOnlyList<StemFile> Found, IReadOnlyList<StemSkipped> Skipped) Locate(IReadOnlyList<Stem> declared,
        string? projectPath, string? audioFile)
    {
        ArgumentNullException.ThrowIfNull(declared);
        var projectDir = Path.GetDirectoryName(projectPath ?? "") ?? "";
        var legacyDir = ProjectAudioLocator.ResolveOutputDirectory(projectPath, audioFile) ?? "";
        if (projectDir.Length == 0 && legacyDir.Length == 0) return ([], []);

        var found = new List<StemFile>();
        var skipped = new List<StemSkipped>();
        foreach (var stem in declared)
        {
            var path = StemFolderProbe.ResolveStemPath(projectDir, legacyDir, stem.Path);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                skipped.Add(new StemSkipped(stem.Name, "the file is not on disk"));
            else if (stem.Offset != 0)
                skipped.Add(new StemSkipped(stem.Name, "it is shifted against the song (offset), so its bars do not line up"));
            else
                found.Add(new StemFile(stem.Name, path));
        }

        return (found, skipped);
    }

    /// <summary>The stem's loudness frames, decoded once per file version.</summary>
    public LoudnessFrames Read(string path, CancellationToken cancellationToken = default)
    {
        var key = $"{Path.GetFullPath(path)}|{StemFolderProbe.Stamp(path)}";
        lock (_gate)
        {
            for (var node = _cache.First; node != null; node = node.Next)
            {
                if (node.Value.Key != key) continue;
                _cache.Remove(node);
                _cache.AddFirst(node);
                return node.Value.Frames;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var pcm = _load(path);
        var frames = LoudnessFrames.FromPcm(pcm.Samples, pcm.Channels, pcm.SampleRate);
        lock (_gate)
        {
            _cache.AddFirst((key, frames));
            while (_cache.Count > MaxCached) _cache.RemoveLast();
        }

        return frames;
    }
}
