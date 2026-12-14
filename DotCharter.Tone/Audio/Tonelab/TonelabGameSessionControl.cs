namespace DotCharter.Tone.Audio.Tonelab;

/// <summary>Where the in-game tone session is: its state, and why the last start failed (None when it did not).</summary>
public sealed record GameSessionStatus(
    TonelabSessionState State,
    GameToneLaunchFailure Failure,
    bool CanLaunch,
    bool Restarting,
    int LaunchAttempt,
    int MaxLaunchAttempts,
    TonelabResult? VersionRefusal)
{
    public bool IsReady => State == TonelabSessionState.Ready;
}

/// <summary>
///     Starts and ends the in-game tone session for a caller outside the Tone Designer (the MCP tools): the same
///     <see cref="ITonelabSession.LaunchAsync" /> the designer's Start Rocksmith runs (the launcher, its mirror, its build
///     check and its failure reasons), then a wait until the game is ready. It starts the game only, never DotCharter.
/// </summary>
public interface IGameToneSession
{
    GameSessionStatus Status();

    /// <summary>Attaches to a running game, or starts one through the launcher, and waits up to <paramref name="limit" /> for it.</summary>
    Task<GameSessionStatus> StartAsync(TimeSpan limit, CancellationToken ct);

    /// <summary>Ends the session the way the app does on close: a game DotCharter started is quit, one the user started is only let go.</summary>
    Task<GameSessionStatus> EndAsync(CancellationToken ct);
}

/// <summary>The app's <see cref="IGameToneSession" /> over its one <see cref="ITonelabSession" />.</summary>
public sealed class TonelabGameSessionControl : IGameToneSession
{
    private readonly ITonelabSession _session;
    private readonly TimeProvider _time;

    internal TonelabGameSessionControl(ITonelabSession session, TimeProvider? time = null)
    {
        _session = session;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>How often a start looks at the session while the game boots.</summary>
    public static TimeSpan Poll { get; } = TimeSpan.FromMilliseconds(250);

    /// <summary>The control over the app's session, or null when the app has none.</summary>
    public static TonelabGameSessionControl? Over(ITonelabSession? session) => session is null ? null : new TonelabGameSessionControl(session);

    public GameSessionStatus Status() => new(_session.State, _session.LastLaunchFailure, _session.CanLaunch,
        _session.RecoveringToneLoad || _session.RestartingAfterExit, _session.LaunchAttempt, _session.MaxLaunchAttempts,
        _session.LastStatus?.Result is { Outcome: TonelabOutcome.UnsupportedVersion } old ? old : null);

    public async Task<GameSessionStatus> StartAsync(TimeSpan limit, CancellationToken ct)
    {
        if (_session.State == TonelabSessionState.Disconnected && !_session.RecoveringToneLoad)
        {
            // As the designer: a game that already runs is attached first; only without one is it started.
            var state = await Task.Run(() => _session.ProbeAsync(ct), ct).ConfigureAwait(false);
            if (state == TonelabSessionState.Disconnected && _session.CanLaunch) await Task.Run(() => _session.LaunchAsync(ct), ct).ConfigureAwait(false);
        }

        var start = _time.GetTimestamp();
        while ((_session.State == TonelabSessionState.Starting || _session.RecoveringToneLoad) && _time.GetElapsedTime(start) < limit)
            await Task.Delay(Poll, _time, ct).ConfigureAwait(false);
        return Status();
    }

    public async Task<GameSessionStatus> EndAsync(CancellationToken ct)
    {
        if (_session.State != TonelabSessionState.Disconnected || _session.ProcessId is not null)
            await Task.Run(() => _session.QuitAsync(ct), ct).ConfigureAwait(false);
        return Status();
    }
}
