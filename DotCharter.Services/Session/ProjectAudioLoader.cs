using System.Runtime.ExceptionServices;
using DotCharter.Tone.Audio;
using DotCharter.Services.Audio.StemSeparation.Cache;
using DotCharter.Services.Audio.Waveform;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.Library.Cache;
using DotCharter.Services.State;
using DotCharter.Localization;
using DotCharter.Services.Library;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Services.Session;

/// <summary>Loads song audio into the engine and publishes its waveform: file and library-song
/// loads, the audio-less silent transport, and putting the current playback back after an
/// abandoned load. Split out of <see cref="ProjectSessionService" />; owns no state of
/// its own beyond the shared <see cref="SessionGenerations" />.</summary>
internal sealed class ProjectAudioLoader
{
    private readonly IAudioPlaybackService _audioService;
    private readonly ProjectState _projectState;
    private readonly IEditorTransport _transport;
    private readonly IChartEditorSurface _chartEditor;
    private readonly ITempoService _tempoService;
    private readonly IAppLogger _logger;
    private readonly ILocalizationService _localization;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly WaveformDiskCache? _waveformCache;
    private readonly LibraryDeviceRateAudio? _deviceRateAudio;
    private readonly SilentTransportSession _silentTransport;
    private readonly SessionGenerations _gen;

    public ProjectAudioLoader(IAudioPlaybackService audioService, ProjectState projectState, IEditorTransport transport,
        IChartEditorSurface chartEditor, ITempoService tempoService, IAppLogger logger, ILocalizationService localization,
        IUiDispatcher uiDispatcher, WaveformDiskCache? waveformCache, LibraryDeviceRateAudio? deviceRateAudio,
        SilentTransportSession silentTransport, SessionGenerations generations)
    {
        _audioService = audioService;
        _projectState = projectState;
        _transport = transport;
        _chartEditor = chartEditor;
        _tempoService = tempoService;
        _logger = logger;
        _localization = localization;
        _uiDispatcher = uiDispatcher;
        _waveformCache = waveformCache;
        _deviceRateAudio = deviceRateAudio;
        _silentTransport = silentTransport;
        _gen = generations;
    }

    /// <summary>One queue serialises every audio open, attach and clear.</summary>
    internal AudioLoadQueue AudioLoads { get; } = new();

    /// <summary>
    ///     Loads the audio the project names (or a silent transport of its length when there is none),
    ///     returning the declared name when that file could not be found, else an empty string.
    /// </summary>
    internal async Task<string> LoadProjectAudioAsync(ChartProject project, string filePath)
    {
        if (!ReferenceEquals(project, _projectState.ActiveProject)) return "";
        var audioLoaded = false;
        // Set only when the project NAMES audio we could not find — an
        // audio-less chart (no reference at all) is a legitimate state and
        // must not be nagged about.
        var missingAudioName = "";
        if (!string.IsNullOrEmpty(project.AudioFileName))
        {
            var audioPath = ProjectAudioLocator.ResolveOrDefault(filePath, project.AudioFileName);
            if (File.Exists(audioPath))
            {
                _logger.Info(AppLogCategory.Project,
                    $"Project references audio '{project.AudioFileName}'. Loading from '{audioPath}'.");
                await LoadAudioFile(audioPath, false);
                audioLoaded = true;
            }
            else
            {
                _logger.Warning(AppLogCategory.Project,
                    $"Project references missing audio '{project.AudioFileName}' at '{audioPath}'.");
                missingAudioName = project.AudioFileName;
            }
        }

        if (!audioLoaded)
        {
            // Audio-less chart (RS1 chart-only import, missing/unresolvable
            // audio, or no reference at all): give it a silent transport of
            // the project's length so the playhead, scrubbing, count-in and
            // Play Mode work. CurrentAudioFileName is left as-is (the declared
            // name is preserved for save; empty stays empty), never the silent
            // file — so stem separation / detection never run against silence.
            var generation = Interlocked.Increment(ref _gen.AudioLoad);
            await RunOwnedAudioLoadAsync(project, generation,
                () => _silentTransport.LoadForProjectAsync(project, () => OwnsAudioLoad(project, generation)));
        }

        return missingAudioName;
    }

    /// <summary>Same identity rule as the stem cache
    /// (MainWindowViewModel.BuildStemCacheIdentity): PSARC library songs key
    /// on their stable song identity, everything else on the audio path.</summary>
    internal StemCacheIdentity BuildWaveformCacheIdentity(string audioPath)
    {
        var songId = _projectState.CurrentSongIdentity;
        return LibrarySongIdentity.IsLibrary(songId)
            ? StemCacheIdentity.ForLibrary(songId, audioPath)
            : StemCacheIdentity.ForAudioFile(audioPath);
    }

    internal bool OwnsAudioLoad(ChartProject? project, int generation) =>
        !_gen.Disposed && ReferenceEquals(project, _projectState.ActiveProject) && generation == Volatile.Read(ref _gen.AudioLoad);

    public Task LoadAudioFile(string filePath, bool generateBeats = true, bool preferMemoryPlayback = false)
    {
        var project = _projectState.ActiveProject;
        var generation = Interlocked.Increment(ref _gen.AudioLoad);
        return RunOwnedAudioLoadAsync(project, generation,
            () => LoadAudioFileCoreAsync(filePath, generateBeats, preferMemoryPlayback, project, generation));
    }

    internal Task RunOwnedAudioLoadAsync(ChartProject? project, int generation, Func<Task> load) => AudioLoads.RunAsync(async () =>
    {
        if (!OwnsAudioLoad(project, generation)) return;
        try
        {
            await load();
        }
        finally
        {
            if (!OwnsAudioLoad(project, generation)) await RestoreCurrentPlaybackAsync();
        }
    });

    internal void ClearPlaybackAudio() => AudioSessionNotifications.Clear(_audioService, _projectState, _uiDispatcher, () => _gen.Disposed);

    internal async Task ClearAudioAsync(int generation)
    {
        try
        {
            await AudioLoads.RunAsync(() =>
            {
                if (!_gen.Disposed && generation == Volatile.Read(ref _gen.AudioLoad)) ClearPlaybackAudio();
                return Task.CompletedTask;
            });
        }
        catch (Exception ex)
        {
            _logger.Warning(AppLogCategory.Audio, "Could not clear playback", ex);
        }
    }

    internal async Task RestoreCurrentPlaybackAsync()
    {
        if (_gen.Disposed) return;
        _audioService.FreeMasterAudio();
        _silentTransport.Stop();
        _projectState.WaveformData = WaveformSamples.Empty;
        _projectState.TotalAudioLengthMs = 0;
        if (_projectState.ActiveProject is not { } project ||
            Volatile.Read(ref _gen.LastFreeAudio) == Volatile.Read(ref _gen.AudioLoad))
        {
            return;
        }
        var reference = project.AudioFileName;
        try
        {
            var path = ProjectAudioLocator.ResolveOrDefault(_projectState.CurrentProjectPath, reference);
            bool IsCurrent() => !_gen.Disposed && ReferenceEquals(project, _projectState.ActiveProject) &&
                Volatile.Read(ref _gen.LastFreeAudio) != Volatile.Read(ref _gen.AudioLoad) &&
                ((string.IsNullOrEmpty(reference) && string.IsNullOrEmpty(project.AudioFileName)) || OwnsDeclaredAudio(project, path));
            if (!string.IsNullOrEmpty(reference) && File.Exists(path))
            {
                await LoadAudioFileCoreAsync(path, false, LibrarySongIdentity.IsLibrary(_projectState.CurrentSongIdentity),
                    project, Volatile.Read(ref _gen.AudioLoad), restoring: true);
            }
            else
            {
                await _silentTransport.LoadForProjectAsync(project, IsCurrent);
            }
            if (!IsCurrent()) _audioService.FreeMasterAudio();
        }
        catch (Exception ex)
        {
            _audioService.FreeMasterAudio();
            _logger.Warning(AppLogCategory.Audio, "Could not reload the previous audio after an abandoned attachment.", ex);
        }
    }

    internal bool OwnsDeclaredAudio(ChartProject? project, string path) =>
        !_gen.Disposed && project != null && ReferenceEquals(project, _projectState.ActiveProject) &&
        Volatile.Read(ref _gen.LastFreeAudio) != Volatile.Read(ref _gen.AudioLoad) &&
        string.Equals(Path.GetFullPath(path),
            Path.GetFullPath(ProjectAudioLocator.ResolveOrDefault(_projectState.CurrentProjectPath, project.AudioFileName)),
            StringComparison.OrdinalIgnoreCase);

    internal Task GrowSilentAudioAsync(double length)
    {
        var project = _projectState.ActiveProject;
        var generation = Volatile.Read(ref _gen.AudioLoad);
        return RunOwnedAudioLoadAsync(project, generation, async () =>
        {
            if (_silentTransport.LengthMs > 0) await _silentTransport.LoadAsync(length, () => OwnsAudioLoad(project, generation));
        });
    }

    internal async Task LoadAudioFileCoreAsync(string filePath, bool generateBeats, bool preferMemoryPlayback,
        ChartProject? project, int generation, bool restoring = false)
    {
        bool MayPublish() => restoring ? OwnsDeclaredAudio(project, filePath) : OwnsAudioLoad(project, generation);
        if (!MayPublish()) return;
        _silentTransport.Stop();
        _audioService.FreeMasterAudio();
        _projectState.TotalAudioLengthMs = 0;
        _projectState.WaveformData = WaveformSamples.Empty;
        _projectState.Report(CommandResult.Done("Status_DecodingAudio", Path.GetFileName(filePath)));
        _logger.Info(AppLogCategory.Audio, $"Decoding audio '{filePath}'. GenerateBeats={generateBeats}, MemoryPlayback={preferMemoryPlayback}.");
        // Run audio decode + waveform generation concurrently: the waveform
        // pass reads the file independently and doesn't need the engine
        // source, so on a 3-minute song this roughly halves the cold-load
        // time perceived by the user.
        Task loadTask;
        // Library songs hand the engine the file's BYTES rather than its path,
        // so the engine never holds the cached WAV open (and never needs to:
        // it decodes the song into RAM and frees the blob). The bytes live in
        // NATIVE memory, freed the moment the engine's open returns:
        // as a managed byte[] they were ~50 MB of large-object heap per song
        // that the GC handed back to the OS only much later, if at all.
        //
        // a cached song may already be stored at the device's rate (it skips
        // the per-open upsample). One made for ANOTHER rate, or a damaged one, is
        // re-derived from its .wem first (a whole-song decode: off this thread), so
        // the engine converts at load as before.
        NativeFileBuffer? fileBytes = null;
        var deviceRate = _audioService.ActiveSampleRate;
        var deviceRateAudio = _deviceRateAudio;
        if (preferMemoryPlayback && File.Exists(filePath))
        {
            if (deviceRateAudio != null)
                await Task.Run(() => deviceRateAudio.PrepareForOpen(filePath, deviceRate));
            fileBytes = await NativeFileBuffer.ReadAsync(filePath);
        }
        if (!MayPublish())
        {
            fileBytes?.Release();
            return;
        }
        if (fileBytes != null)
        {
            var hint = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
            loadTask = _audioService.LoadAudioFromMemoryAsync(fileBytes.Memory, hint, filePath);
        }
        else
        {
            loadTask = _audioService.LoadAudioAsync(filePath);
        }

        // Decode/cache independently of the engine; the generation check below
        // prevents an older waveform from settling over a newer load.
        var identity = BuildWaveformCacheIdentity(filePath);
        var waveTask = Task.Run(async () =>
        {
            var cached = _waveformCache?.TryLoad(identity, filePath);
            if (cached != null)
            {
                _logger.Info(AppLogCategory.Audio, $"Waveform served from disk cache for '{filePath}'.");
                return cached;
            }

            var generated = await _audioService.GenerateWaveformAsync(filePath);
            if (generated.HasData) _waveformCache?.Save(identity, filePath, generated);
            return generated;
        });
        Exception? openFailure = null;
        try
        {
            await loadTask;
        }
        catch (Exception ex) when (fileBytes != null && deviceRateAudio != null)
        {
            openFailure = ex;
        }
        finally
        {
            // The engine's open has returned (or failed): it has its own copy.
            fileBytes?.Release();
        }
        if (openFailure != null)
        {
            // the engine refuses a damaged device-rate file rather than play
            // it wrong. Re-derive the original and open that; anything else fails
            // exactly as it did.
            if (!await Task.Run(() => deviceRateAudio!.RecoverAfterFailedOpen(filePath)))
                ExceptionDispatchInfo.Capture(openFailure).Throw();
            _logger.Warning(AppLogCategory.Audio,
                $"Re-opening '{filePath}' from its re-derived original failed", openFailure);
            await OpenLibraryBytesAsync(filePath);
        }
        var convertForRate = fileBytes != null
            ? await SettleDeviceRateAsync(filePath, deviceRate)
            : 0;
        AwaitingWaveformForTesting?.Invoke();
        var waveform = await waveTask;
        if (!MayPublish())
        {
            _audioService.FreeMasterAudio();
            return;
        }
        PublishLoadedAudio(filePath, waveform, generateBeats);
        // The background conversion replaces the file after the waveform reader has closed it.
        if (convertForRate > 0) _ = deviceRateAudio!.ScheduleConversion(filePath, convertForRate);
    }

    /// <summary>Test seam: runs as a load starts waiting for its waveform.</summary>
    internal Action? AwaitingWaveformForTesting { get; set; }

    internal void PublishLoadedAudio(string filePath, WaveformSamples waveform, bool generateBeats)
    {
        _projectState.TotalAudioLengthMs = _audioService.GetTotalAudioLengthMs();
        _logger.Info(AppLogCategory.Audio,
            $"Audio decoded. Path='{filePath}', totalLengthMs={_projectState.TotalAudioLengthMs:0.###}.");
        _projectState.WaveformData = waveform;
        _logger.Info(AppLogCategory.Audio,
            $"Waveform generated for '{filePath}'. BaseBlocks={(_projectState.WaveformData?.Mipmaps.Length > 0 ? _projectState.WaveformData.Mipmaps[0].Length : 0)}.");
        _transport.SeekTo(0);

        if (generateBeats)
        {
            _tempoService.GenerateInitialBeats(_chartEditor.Beats, _projectState.TotalAudioLengthMs, _transport.Bpm);
            _logger.Info(AppLogCategory.Audio,
                $"Generated initial beats after audio load. Beat count={_chartEditor.Beats.Count}, bpm={_transport.Bpm:0.###}.");
        }

        _silentTransport.Stop();
        _projectState.Report(CommandResult.Done("Status_LoadedAudio", Path.GetFileName(filePath)));
        var project = _projectState.ActiveProject;
        var generation = Volatile.Read(ref _gen.AudioLoad);
        AudioSessionNotifications.Loaded(_projectState, _uiDispatcher, () => OwnsAudioLoad(project, generation));
    }

    /// <summary>
    /// After a library song's open: the device can change rate between the
    /// pick and the open (a device change, the NAM 48 kHz request). A song stored
    /// at the OLD rate would then play through the transport's own linear
    /// resampler, so it is re-derived and re-opened, and the engine converts at
    /// load as it always did. Returns the rate the engine runs at NOW, which the
    /// song is then converted to in the background (0: no conversion service).
    /// </summary>
    internal async Task<int> SettleDeviceRateAsync(string filePath, int pickedRate)
    {
        var deviceRateAudio = _deviceRateAudio;
        if (deviceRateAudio == null) return 0;
        var rate = _audioService.ActiveSampleRate;
        if (rate != pickedRate &&
            await Task.Run(() => deviceRateAudio.PrepareForOpen(filePath, rate)).ConfigureAwait(false))
        {
            _logger.Info(AppLogCategory.Audio,
                $"Device rate moved {pickedRate} -> {rate} Hz during the open; re-opening '{filePath}'.");
            await OpenLibraryBytesAsync(filePath).ConfigureAwait(false);
        }

        return rate;
    }

    /// <summary>Reads a library song's bytes into native memory and opens them, as
    /// <see cref="LoadAudioFile"/> does, releasing the bytes once the engine has its
    /// own copy.</summary>
    internal async Task OpenLibraryBytesAsync(string filePath)
    {
        var bytes = await NativeFileBuffer.ReadAsync(filePath).ConfigureAwait(false);
        if (bytes == null)
        {
            await _audioService.LoadAudioAsync(filePath).ConfigureAwait(false);
            return;
        }

        try
        {
            await _audioService.LoadAudioFromMemoryAsync(bytes.Memory,
                Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant(), filePath).ConfigureAwait(false);
        }
        finally
        {
            bytes.Release();
        }
    }

    public Task LoadSilentTransportAsync(double projectLengthMs)
    {
        var project = _projectState.ActiveProject;
        var generation = Interlocked.Increment(ref _gen.AudioLoad);
        return RunOwnedAudioLoadAsync(project, generation,
            () => _silentTransport.LoadAsync(projectLengthMs, () => OwnsAudioLoad(project, generation)));
    }

    private string L(string key) => _localization[key];

    private string L(string key, params object[] args) => _localization.Format(key, args);
}
