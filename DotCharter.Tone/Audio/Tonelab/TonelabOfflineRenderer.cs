using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tone.Audio.Tonelab;

/// <summary>
///     The shipping <see cref="IGameToneRenderer" />: each tone goes to the game (<c>tone apply-file</c>), then the DI is
///     pushed through tonelab's exchange OFFLINE (<see cref="TonelabAudioRing" />) and the game's output is the render.
///     The game's own tone goes back at the end (<c>tone restore</c>).
///     <list type="bullet">
///         <item>A live preview that routes audio is paused for the batch (<see cref="ITonelabSession.TakeOverAudioAsync" />):
///         its route is taken back, and after the game's own tone is restored its tone is sent again and its route given back.
///         Never two users of the game's one tone and one exchange at once.</item>
///         <item>Each tone is rendered only once the game confirms it plays it (<see cref="ITonelabSession.LastToneLoadAsync" />);
///         otherwise it is refused <see cref="GameRenderRefusals.ToneNotLoaded" />, because the game may be playing its
///         fallback tone.</item>
///         <item>Refused for a game started with its own device (RS ASIO): its input is that device, not the exchange.</item>
///         <item>A route claimed DURING the batch marks the rest <see cref="GameRenderRefusals.Interrupted" />, and the
///         claim opens the insert as soon as the batch ends.</item>
///     </list>
///     The clip goes in only after the game says "active" and <see cref="SwitchSettle" /> has passed, never while the tone
///     is still loading.
///     Each render starts with <see cref="LeadIn" /> of silence (the previous tone's tails die out there, and the game's
///     own block offset falls inside it) and ends with <see cref="Tail" />; the lead-in is cut from the result.
/// </summary>
public sealed class TonelabOfflineRenderer : IGameToneRenderer
{
    private readonly ITonelabSession _session;
    private readonly IAppLogger? _logger;
    private readonly string? _fileDirectory;
    private readonly TimeProvider _time;

    /// <summary>The app's renderer over its one session.</summary>
    public TonelabOfflineRenderer(ITonelabSession session, IAppLogger? logger)
        : this(session, logger, null)
    {
    }

    internal TonelabOfflineRenderer(ITonelabSession session, IAppLogger? logger, string? fileDirectory, TimeProvider? time = null)
    {
        _session = session;
        _logger = logger;
        _fileDirectory = fileDirectory;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>How often <see cref="WaitUntilReadyAsync" /> looks at the session.</summary>
    public static TimeSpan ReadyPoll { get; } = TimeSpan.FromMilliseconds(250);

    /// <summary>The renderer over the app's in-game preview session, or null when the app has none (a dialog-only container).</summary>
    public static TonelabOfflineRenderer? Over(ITonelabSession? session, IAppLogger? logger) => session is null ? null : new TonelabOfflineRenderer(session, logger);

    /// <summary>Silence before the take: the previous tone's reverb and delay die out and the game's latency lands here.</summary>
    public static TimeSpan LeadIn { get; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    ///     The wait between the game's "active" and the first input block. "active" comes from the game's tone thread once
    ///     the amp slot is built; its audio thread takes the new chain up only on a later block, and the offline exchange
    ///     runs faster than real time, so the lead-in's silence alone can pass before the switch. Takes made while the clip
    ///     went in right after <c>ok applied</c> played 2.5 to 3 s of a quiet, unprocessed path first. Whatever still comes
    ///     through before the switch is found in the take and left out of the measures (<c>GameToneSwitch</c>).
    /// </summary>
    public static TimeSpan SwitchSettle { get; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Silence after the take, so the take's own tail comes back.</summary>
    public static TimeSpan Tail { get; } = TimeSpan.FromMilliseconds(250);

    public int SampleRate => TonelabProtocol.SampleRate;

    public GameRenderAvailability Availability() =>
        _session.State != TonelabSessionState.Ready || _session.ProcessId is null ? new GameRenderAvailability(GameRenderRefusals.NotReady)
        : _session.GameHoldsAudioDevice ? new GameRenderAvailability(GameRenderRefusals.GameOwnDevice)
        : GameRenderAvailability.Ready;

    // ProbeAsync attaches to a game side that is already running and asks its status; it never launches one. A game
    // that is still starting is left to its own start.
    public async Task<GameRenderAvailability> ConnectAsync(CancellationToken ct)
    {
        if (_session.State == TonelabSessionState.Disconnected) await _session.ProbeAsync(ct).ConfigureAwait(false);
        return Availability();
    }

    public async Task<GameRenderAvailability> WaitUntilReadyAsync(TimeSpan limit, CancellationToken ct)
    {
        var start = _time.GetTimestamp();
        while ((_session.RecoveringToneLoad || _session.State == TonelabSessionState.Starting) && _time.GetElapsedTime(start) < limit)
            await Task.Delay(ReadyPoll, _time, ct).ConfigureAwait(false);
        return await ConnectAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<GameRenderResult>> RenderAsync(float[] di, IReadOnlyList<RsTone> tones, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(di);
        ArgumentNullException.ThrowIfNull(tones);
        if (Availability().Refusal is { } refusal) return All(tones.Count, GameRenderResult.Refused(refusal));
        using var lease = await _session.TakeOverAudioAsync(ct).ConfigureAwait(false);
        if (lease is null) return All(tones.Count, GameRenderResult.Refused(GameRenderRefusals.LivePreview));
        using var ring = TonelabAudioRing.TryOpen(TonelabProtocol.SharedMemoryNameFor(_session.ProcessId!.Value), out var fault);
        if (ring is null) return All(tones.Count, GameRenderResult.Refused(GameRenderRefusals.NoAudioRing, fault));

        var input = Padded(di);
        var results = new List<GameRenderResult>(tones.Count);
        using var files = _fileDirectory is null ? new TonelabToneFiles() : new TonelabToneFiles(_fileDirectory);
        var applied = false;
        try
        {
            foreach (var tone in tones)
            {
                ct.ThrowIfCancellationRequested();
                if (lease.Interrupted)
                {
                    results.Add(GameRenderResult.Refused(GameRenderRefusals.Interrupted));
                    continue;
                }

                var answer = await _session.ApplyToneFileAsync(files.Write(RsToneJsonWriter.Write(tone)), ct).ConfigureAwait(false);
                if (!answer.IsOk)
                {
                    results.Add(GameRenderResult.Refused(GameRenderRefusals.ToneRefused, $"{answer.Outcome} {answer.Detail}".Trim()));
                    continue;
                }

                applied = true;
                var load = await _session.LastToneLoadAsync().WaitAsync(ct).ConfigureAwait(false);
                if (load != TonelabToneLoadState.Active)
                {
                    results.Add(GameRenderResult.Refused(GameRenderRefusals.ToneNotLoaded, load == TonelabToneLoadState.Failed
                        ? $"the game did not load it within {TonelabToneLoadReports.LoadTimeout.TotalSeconds:0} s and plays its fallback tone"
                        : "the game did not confirm that it plays it"));
                    continue;
                }

                await Task.Delay(SwitchSettle, _time, ct).ConfigureAwait(false);
                // A blocking loop for as long as the game takes: its own thread, never a pool thread.
                var rendered = await Task.Factory.StartNew(() => ring.Render(input, ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)
                    .ConfigureAwait(false);
                results.Add(rendered is null ? GameRenderResult.Refused(GameRenderRefusals.Stalled)
                    : lease.Interrupted ? GameRenderResult.Refused(GameRenderRefusals.Interrupted)
                    : new GameRenderResult(rendered[Frames(LeadIn)..], null));
            }
        }
        finally
        {
            if (applied) await _session.RestoreToneAsync(CancellationToken.None).ConfigureAwait(false);
            await lease.ResumeAsync().ConfigureAwait(false);
        }

        _logger?.Info(AppLogCategory.Audio,
            $"tonelab: rendered {results.Count(r => r.Samples is not null)}/{tones.Count} tones offline through the game.");
        return results;
    }

    private static float[] Padded(float[] di)
    {
        var lead = Frames(LeadIn);
        var padded = new float[lead + di.Length + Frames(Tail)];
        Array.Copy(di, 0, padded, lead, di.Length);
        return padded;
    }

    private static int Frames(TimeSpan span) => (int)(span.TotalSeconds * TonelabProtocol.SampleRate);

    private static List<GameRenderResult> All(int count, GameRenderResult result) => Enumerable.Repeat(result, count).ToList();
}
