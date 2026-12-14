using System.Globalization;
using System.Text.RegularExpressions;
using DotCharter.Services.Audio.StemSeparation;
using DotCharter.Services.Audio.StemSeparation.Cache;
using DotCharter.Services.Export.Audio;
using DotCharter.Services.Import.Youtube;
using DotCharter.Services.Library;

namespace DotCharter.Services.Import.Audio;

/// <summary>One audio file the splice pads: a stem's name and its absolute path.</summary>
public sealed record SilenceSpliceFile(string Name, string Path);

/// <summary>What to pad, and where the padded copies go.</summary>
/// <param name="AudioPath">The song's working audio, absolute.</param>
/// <param name="Stems">The project's stems that exist on disk, absolute.</param>
/// <param name="OutputDirectory">The project folder: the padded song goes here and the padded
/// stems under its <c>stems/</c>.</param>
/// <param name="LeadingSeconds">Silence before the song. Negative cuts that much off its front instead
/// (Put the first beat at); the trailing amount must then be 0.</param>
/// <param name="TrailingSeconds">Silence after it.</param>
/// <param name="SongIdentity">The session's song identity; a library one (<c>lib:</c>) keys the stem cache
/// like a library song, anything else keys it by the padded audio.</param>
public sealed record SilenceSpliceRequest(
    string AudioPath,
    IReadOnlyList<SilenceSpliceFile> Stems,
    string OutputDirectory,
    double LeadingSeconds,
    double TrailingSeconds,
    string? SongIdentity = null);

/// <summary>
///     Lines up stems made from one side of an Add silence step with the audio of the other side.
/// </summary>
/// <param name="TargetAudioPath">The audio the stems must match, absolute; its stem cache is tried first.</param>
/// <param name="Stems">The stems to line up, absolute.</param>
/// <param name="OutputDirectory">The project folder: the new files go under its <c>stems/aligned-N</c>.</param>
/// <param name="LeadingSeconds">The silence the step put before the song.</param>
/// <param name="TrailingSeconds">The silence the step put after it.</param>
/// <param name="Pad">True to add the silence (the stems were made from the original audio), false to
/// cut it off (they were made from the padded audio).</param>
/// <param name="SongIdentity">The session's song identity, for the stem cache key.</param>
public sealed record StemAlignRequest(
    string TargetAudioPath,
    IReadOnlyList<SilenceSpliceFile> Stems,
    string OutputDirectory,
    double LeadingSeconds,
    double TrailingSeconds,
    bool Pad,
    string? SongIdentity = null);

/// <summary>One new path per requested stem, in the same order; null where that stem could not be lined up.</summary>
public sealed record StemAlignResult(IReadOnlyList<string?> Paths);

/// <summary>Why a splice wrote nothing.</summary>
public enum SilenceSpliceFailure
{
    None,

    /// <summary>The song needs a re-encode and ffmpeg was not found.</summary>
    NoFfmpeg,

    /// <summary>The song could not be padded.</summary>
    AudioFailed,

    /// <summary>A stem could not be padded, so neither was anything else.</summary>
    StemFailed
}

/// <summary>The padded copies, or why there are none.</summary>
public sealed record SilenceSpliceResult(
    string? AudioPath, IReadOnlyList<SilenceSpliceFile> Stems, SilenceSpliceFailure Failure)
{
    public bool Succeeded => Failure == SilenceSpliceFailure.None;

    public static SilenceSpliceResult Failed(SilenceSpliceFailure failure) => new(null, [], failure);
}

/// <summary>
/// Add silence as a real audio splice: writes NEW padded copies of the song and its stems
///     and leaves the originals where they are, so the undo step can point the project back at them.
/// </summary>
public interface IAudioSilenceSplicer
{
    Task<SilenceSpliceResult> SpliceAsync(SilenceSpliceRequest request, CancellationToken ct = default);

    /// <summary>
    ///     New copies of stems that match the other side of an Add silence step: a cached set made
    ///     from the target audio when there is one, else the stems padded or trimmed by the step's
    ///     silence. The originals are never touched.
    /// </summary>
    Task<StemAlignResult> AlignStemsAsync(StemAlignRequest request, CancellationToken ct = default);
}

/// <summary>
///     The splice. A WAVE is padded in place of a re-encode (<see cref="WavSilencePadder" />), so a
///     stem stays lossless; anything else goes through ffmpeg with the new-project bake's filter
///     (<see cref="ImportAudioPreparer.BuildSilenceFilter" />): the song to Vorbis, a stem to float
///     WAVE. All or nothing: a stem that fails takes every file this run wrote with it. The padded
///     stems are then saved to the stem cache under the padded song's key, so the never-regenerate
///     rule holds for the new audio too.
/// </summary>
public sealed partial class AudioSilenceSplicer(
    IConfigurationService? config,
    StemCacheStore? stemCache,
    IAppLogger? logger,
    Func<string?>? resolveFfmpeg = null,
    Func<string, IReadOnlyList<string>, bool>? runEncode = null) : IAudioSilenceSplicer
{
    private static readonly TimeSpan EncodeTimeout = TimeSpan.FromMinutes(5);

    public async Task<SilenceSpliceResult> SpliceAsync(SilenceSpliceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await Task.Run(() => Splice(request), ct).ConfigureAwait(false);
        if (result.Succeeded && result.Stems.Count > 0)
            await SaveStemsToCacheAsync(request.SongIdentity, result, ct).ConfigureAwait(false);
        return result;
    }

    private SilenceSpliceResult Splice(SilenceSpliceRequest request)
    {
        if (request.LeadingSeconds < 0 && request.TrailingSeconds != 0) return SilenceSpliceResult.Failed(SilenceSpliceFailure.AudioFailed);
        var filter = request.LeadingSeconds < 0
            ? BuildLeadTrimFilter(-request.LeadingSeconds)
            : ImportAudioPreparer.BuildSilenceFilter(request.LeadingSeconds, request.TrailingSeconds);
        if (filter is null) return SilenceSpliceResult.Failed(SilenceSpliceFailure.AudioFailed);

        var slot = NextSlot(request.OutputDirectory, request.AudioPath, request.Stems.Count > 0, File.Exists, Directory.Exists);
        var written = new List<string>();
        try
        {
            var audio = PadOne(request.LeadingSeconds, request.TrailingSeconds, request.AudioPath, slot.AudioStem,
                asStem: false, filter, written);
            if (audio.Failure != SilenceSpliceFailure.None) return Cleanup(written, audio.Failure);

            var stems = new List<SilenceSpliceFile>(request.Stems.Count);
            if (request.Stems.Count > 0) Directory.CreateDirectory(slot.StemDirectory);
            foreach (var stem in request.Stems)
            {
                var target = Path.Combine(slot.StemDirectory, Path.GetFileNameWithoutExtension(stem.Path));
                var padded = PadOne(request.LeadingSeconds, request.TrailingSeconds, stem.Path, target, asStem: true,
                    filter, written);
                if (padded.Failure != SilenceSpliceFailure.None)
                {
                    logger?.Warning(AppLogCategory.Audio, $"Add silence: the stem '{stem.Path}' could not be padded.");
                    return Cleanup(written, padded.Failure == SilenceSpliceFailure.NoFfmpeg
                        ? SilenceSpliceFailure.NoFfmpeg
                        : SilenceSpliceFailure.StemFailed);
                }

                stems.Add(new SilenceSpliceFile(stem.Name, padded.Path!));
            }

            logger?.Info(AppLogCategory.Audio,
                $"Add silence: wrote '{audio.Path}' and {stems.Count} stem(s), lead {request.LeadingSeconds:0.###} s, " +
                $"trail {request.TrailingSeconds:0.###} s. The originals are kept for undo.");
            return new SilenceSpliceResult(audio.Path, stems, SilenceSpliceFailure.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.Warning(AppLogCategory.Audio, "Add silence failed", ex);
            return Cleanup(written, SilenceSpliceFailure.AudioFailed);
        }

        SilenceSpliceResult Cleanup(List<string> files, SilenceSpliceFailure failure)
        {
            foreach (var file in files) BestEffortDelete.File(file);
            if (Directory.Exists(slot.StemDirectory) && !Directory.EnumerateFileSystemEntries(slot.StemDirectory).Any())
                BestEffortDelete.Directory(slot.StemDirectory);
            return SilenceSpliceResult.Failed(failure);
        }
    }

    /// <summary>The ffmpeg filter that cuts the first <paramref name="seconds" /> off a file and starts
    /// what is left at 0:00. Pure.</summary>
    public static string BuildLeadTrimFilter(double seconds) =>
        $"atrim=start={Math.Max(0, seconds).ToString("0.######", CultureInfo.InvariantCulture)},asetpts=PTS-STARTPTS";

    /// <summary>Pads one file to <paramref name="targetWithoutExtension" /> plus the extension it ends up with;
    /// a negative <paramref name="leadingSeconds" /> cuts that much off its front.</summary>
    private (string? Path, SilenceSpliceFailure Failure) PadOne(double leadingSeconds, double trailingSeconds,
        string source, string targetWithoutExtension, bool asStem, string filter, List<string> written)
    {
        if (string.Equals(Path.GetExtension(source), ".wav", StringComparison.OrdinalIgnoreCase))
        {
            var wav = targetWithoutExtension + ".wav";
            var rewritten = leadingSeconds < 0
                ? WavSilencePadder.TryTrim(source, wav, -leadingSeconds, 0)
                : WavSilencePadder.TryPad(source, wav, leadingSeconds, trailingSeconds);
            if (rewritten)
            {
                written.Add(wav);
                return (wav, SilenceSpliceFailure.None);
            }
        }

        var ffmpeg = (resolveFfmpeg ?? DefaultResolveFfmpeg)();
        if (string.IsNullOrEmpty(ffmpeg)) return (null, SilenceSpliceFailure.NoFfmpeg);

        var target = targetWithoutExtension + (asStem ? ".wav" : ".ogg");
        // ffmpeg pads the editor's decode, not the file: it would drop an MP3's priming
        // samples and move the song 39 ms against its chart.
        using var input = EditorTimedInput.For(source);
        var args = asStem
            ? BuildStemEncodeArgs(input.Path, target, filter)
            : ImportAudioPreparer.BuildEncodeArgs(input.Path, target, filter);
        written.Add(target);
        var ok = (runEncode ?? DefaultRunEncode)(ffmpeg, args);
        return ok && File.Exists(target) && new FileInfo(target).Length > 0
            ? (target, SilenceSpliceFailure.None)
            : (null, SilenceSpliceFailure.AudioFailed);
    }

    /// <summary>ffmpeg arguments that pad a stem into float WAVE: lossless for every source depth,
    /// and the format the stem tools read.</summary>
    public static IReadOnlyList<string> BuildStemEncodeArgs(string sourcePath, string targetWavPath, string filter) =>
    [
        "-hide_banner", "-loglevel", "error", "-y",
        "-i", sourcePath,
        .. FfmpegAudioOnly.Args,
        "-af", filter,
        "-c:a", "pcm_f32le",
        targetWavPath
    ];

    /// <summary>Where one splice writes.</summary>
    /// <param name="AudioStem">The padded song's path without its extension.</param>
    /// <param name="StemDirectory">The folder its padded stems go in.</param>
    public sealed record SpliceSlot(string AudioStem, string StemDirectory);

    /// <summary>
    ///     The first free <c>&lt;song&gt;-silenceN</c> beside the project with a free
    ///     <c>stems/silence-N</c>: a second splice never overwrites the first, whose files the undo
    ///     history still points at. A <c>-silenceN</c> already on the name is replaced, not stacked.
    /// </summary>
    public static SpliceSlot NextSlot(string outputDirectory, string audioPath, bool hasStems,
        Func<string, bool> fileExists, Func<string, bool> directoryExists)
    {
        var root = SilenceSuffix().Replace(Path.GetFileNameWithoutExtension(audioPath), string.Empty);
        if (root.Length == 0) root = "song";
        for (var n = 1; ; n++)
        {
            var stem = Path.Combine(outputDirectory, root + "-silence" + n.ToString(CultureInfo.InvariantCulture));
            var stems = Path.Combine(outputDirectory, "stems", "silence-" + n.ToString(CultureInfo.InvariantCulture));
            if (fileExists(stem + ".wav") || fileExists(stem + ".ogg")) continue;
            if (hasStems && directoryExists(stems)) continue;
            return new SpliceSlot(stem, stems);
        }
    }

    public async Task<StemAlignResult> AlignStemsAsync(StemAlignRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // A step that CUT silence off the front: lining up with its other side pads where it would cut.
        if (request.LeadingSeconds < 0 && request.TrailingSeconds == 0)
            request = request with { LeadingSeconds = -request.LeadingSeconds, Pad = !request.Pad };
        var directory = NextAlignDirectory(request.OutputDirectory, Directory.Exists);
        var cached = await TryLoadCachedAsync(request, directory, ct).ConfigureAwait(false);
        return await Task.Run(() => AlignFiles(request, directory, cached), ct).ConfigureAwait(false);
    }

    /// <summary>The first free <c>stems/aligned-N</c> under <paramref name="outputDirectory" />.</summary>
    public static string NextAlignDirectory(string outputDirectory, Func<string, bool> directoryExists)
    {
        for (var n = 1; ; n++)
        {
            var directory = Path.Combine(outputDirectory, "stems", "aligned-" + n.ToString(CultureInfo.InvariantCulture));
            if (!directoryExists(directory)) return directory;
        }
    }

    /// <summary>The stems a separation of the target audio left in the cache, by name; null on a miss.</summary>
    private async Task<IReadOnlyList<StemTrack>?> TryLoadCachedAsync(StemAlignRequest request, string directory,
        CancellationToken ct)
    {
        if (stemCache is null) return null;
        try
        {
            var identity = LibrarySongIdentity.IsLibrary(request.SongIdentity)
                ? StemCacheIdentity.ForLibrary(request.SongIdentity, request.TargetAudioPath)
                : StemCacheIdentity.ForAudioFile(request.TargetAudioPath);
            return await new StemCacheCoordinator(stemCache, logger)
                .TryLoadCachedAsync(identity, request.TargetAudioPath, directory, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.Warning(AppLogCategory.Audio, "Add silence: the stem cache could not be read; trimming or padding instead.", ex);
            return null;
        }
    }

    private StemAlignResult AlignFiles(StemAlignRequest request, string directory, IReadOnlyList<StemTrack>? cached)
    {
        var filter = ImportAudioPreparer.BuildSilenceFilter(request.LeadingSeconds, request.TrailingSeconds);
        var paths = new List<string?>(request.Stems.Count);
        foreach (var stem in request.Stems)
        {
            var hit = cached?.FirstOrDefault(t => string.Equals(t.Name, stem.Name, StringComparison.OrdinalIgnoreCase));
            if (hit != null && File.Exists(hit.Path))
            {
                paths.Add(hit.Path);
                continue;
            }

            paths.Add(AlignOne(request, stem, directory, filter));
        }

        logger?.Info(AppLogCategory.Audio,
            $"Add silence: lined up {paths.Count(p => p != null)} of {paths.Count} stem(s) with '{request.TargetAudioPath}' " +
            $"({(request.Pad ? "padded" : "trimmed")}, {cached?.Count ?? 0} from the stem cache). The originals are kept.");
        return new StemAlignResult(paths);
    }

    private string? AlignOne(StemAlignRequest request, SilenceSpliceFile stem, string directory, string? filter)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var target = Path.Combine(directory, Path.GetFileNameWithoutExtension(stem.Path));
            if (!request.Pad)
            {
                // A stem is a WAVE (separation, the cache and Add silence all write one); anything
                // else is reported rather than guessed at.
                var wav = target + ".wav";
                return WavSilencePadder.TryTrim(stem.Path, wav, request.LeadingSeconds, request.TrailingSeconds) ? wav : null;
            }

            if (filter is null) return null;
            var padded = PadOne(request.LeadingSeconds, request.TrailingSeconds, stem.Path, target, asStem: true, filter, []);
            return padded.Path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.Warning(AppLogCategory.Audio, $"Add silence: the stem '{stem.Path}' could not be lined up.", ex);
            return null;
        }
    }

    [GeneratedRegex(@"-silence\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex SilenceSuffix();

    private async Task SaveStemsToCacheAsync(string? songIdentity, SilenceSpliceResult result, CancellationToken ct)
    {
        if (stemCache is null || result.AudioPath is null) return;
        try
        {
            var identity = LibrarySongIdentity.IsLibrary(songIdentity)
                ? StemCacheIdentity.ForLibrary(songIdentity, result.AudioPath)
                : StemCacheIdentity.ForAudioFile(result.AudioPath);
            // Keyed like every other save (StemCacheSource): the padded audio has no
            // .wem beside it, so this is its own bytes.
            var source = StemCacheSource.ResolveForStore(stemCache, identity, result.AudioPath);
            if (source is null) return;
            var tracks = result.Stems.Select(s => new StemTrack { Name = s.Name, Path = s.Path }).ToList();
            await stemCache.SaveAsync(source.Key, identity, source.Signature, tracks, modelId: string.Empty,
                appVersion: string.Empty, ct, StemAudioSignature.ComputeFullFileHash(source.SignedPath)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The padded stems are in the project either way; only a later re-open from the cache misses.
            logger?.Warning(AppLogCategory.Audio, "Add silence: the padded stems were not cached.", ex);
        }
    }

    private string? DefaultResolveFfmpeg()
    {
        var configured = config?.LoadAppConfig().FfmpegPath;
        return MediaToolResolver.Resolve("ffmpeg", AppContext.BaseDirectory,
            string.IsNullOrWhiteSpace(configured) ? null : configured,
            MediaToolResolver.CurrentPathDirs(), File.Exists, OperatingSystem.IsWindows());
    }

    private static bool DefaultRunEncode(string ffmpeg, IReadOnlyList<string> args) =>
        MediaProcess.Run(ffmpeg, args, EncodeTimeout).Succeeded;
}
