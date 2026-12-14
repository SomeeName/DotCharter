using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tone.Audio.Tonelab;

/// <summary>
///     A live in-game preview paused for an offline render (<see cref="ITonelabSession.TakeOverAudioAsync" />). It holds
///     the previews' I/O turn (so a preview edit waits until the render is over), the owners whose route was taken back,
///     and the tone the previews last put in the game: the one they sent when it is known, else the game's own copy of it
///     (<c>tone dump</c>). <see cref="ResumeAsync" /> sends that tone again; disposing gives the I/O turn back.
/// </summary>
internal sealed class TonelabPausedPreview : IDisposable
{
    private readonly ITonelabSession _session;
    private readonly Action _release;
    private readonly RsTone? _tone;
    private readonly TonelabToneFiles _files = new();
    private readonly List<object> _owners = [];
    private string? _dumped;
    private int _disposed;

    private TonelabPausedPreview(ITonelabSession session, RsTone? tone, Action release)
    {
        _session = session;
        _tone = tone;
        _release = release;
    }

    /// <summary>The previews whose route was taken back.</summary>
    public IReadOnlyList<object> Owners => _owners;

    /// <summary>Waits until no preview write is running, then holds the turn.</summary>
    public static async Task<TonelabPausedPreview> PauseAsync(ITonelabSession session, CancellationToken ct)
    {
        var (tone, release) = await TonelabPreviewOwnership.For(session).PauseAsync(ct).ConfigureAwait(false);
        return new TonelabPausedPreview(session, tone, release);
    }

    public void TakeRoute(IEnumerable<object> owners) => _owners.AddRange(owners);

    /// <summary>When the previews' tone is not known, asks the game for a copy of the tone it plays now.</summary>
    public async Task KeepGameToneAsync(CancellationToken ct)
    {
        if (_tone is not null) return;
        var path = _files.Write("{}");
        var dumped = await _session.DumpToneAsync(path, ct).ConfigureAwait(false);
        if (dumped.IsOk) _dumped = path;
    }

    /// <summary>Sends the previews' tone again (after the render restored the game's own), so the player hears it as before.</summary>
    public async Task ResumeAsync(Func<string, CancellationToken, Task<TonelabResult>> apply, IAppLogger? logger)
    {
        var path = _tone is { } tone ? _files.Write(RsToneJsonWriter.Write(tone)) : _dumped;
        if (path is null)
        {
            logger?.Warning(AppLogCategory.Audio, "tonelab: the paused preview's tone is not known; it comes back with its next edit.");
            return;
        }

        var result = await apply(path, CancellationToken.None).ConfigureAwait(false);
        if (result.IsOk) TonelabPreviewOwnership.For(_session).Resumed(_tone);
        else logger?.Warning(AppLogCategory.Audio, $"tonelab: the paused preview's tone did not go back ({result.Outcome} {result.Detail}).");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _files.Dispose();
        _release();
    }
}
