using System.Runtime.CompilerServices;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tone.Audio.Tonelab;

/// <summary>
///     One game's preview owners, its restore point and the tone it last accepted, ordered with every
///     preview write. Every preview diffs against THAT tone (<see cref="ApplyAsync" />), not against what it
///     sent itself, so a knob edit stays a knob command when another preview sent the tone, and a preview
///     asking for the tone the game already has sends nothing (so the Tone Designer and the editor no
///     longer both send).
/// </summary>
internal sealed class TonelabPreviewOwnership
{
    private static readonly ConditionalWeakTable<ITonelabSession, Lazy<TonelabPreviewOwnership>> Sessions = [];
    private readonly ITonelabSession _session;
    private readonly object _sync = new();
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly HashSet<object> _owners = new(ReferenceEqualityComparer.Instance);
    private object? _current;
    private RsTone? _gameTone;
    private bool _restore;
    private long _epoch;
    private long _revision;

    private TonelabPreviewOwnership(ITonelabSession session)
    {
        _session = session;
        session.StateChanged += OnStateChanged;
    }

    public static TonelabPreviewOwnership For(ITonelabSession session) => Sessions.GetValue(session, static s => new Lazy<TonelabPreviewOwnership>(() => new(s))).Value;

    public static long RevisionFor(ITonelabSession session)
    {
        var state = For(session);
        lock (state._sync) return state._revision;
    }

    public static ITonelabAudioLease? TryLease(ITonelabSession session, Func<Action, ITonelabAudioLease> create)
    {
        var state = For(session);
        lock (state._sync)
        {
            if (state._owners.Count > 0 || !state._operations.Wait(0)) return null;
            // The renderer applies its own tones and restores: the game's tone is not known after it.
            state._gameTone = null;
            try
            {
                return create(() => state._operations.Release());
            }
            catch
            {
                state._operations.Release();
                throw;
            }
        }
    }

    /// <summary>
    ///     Waits for the session's I/O turn and keeps it for an offline render that pauses a live preview: answers the tone
    ///     the previews last put in the game (null when unknown) and the call that gives the turn back. The game's tone is
    ///     not known while the render runs.
    /// </summary>
    public async Task<(RsTone? Tone, Action Release)> PauseAsync(CancellationToken ct)
    {
        await _operations.WaitAsync(ct).ConfigureAwait(false);
        lock (_sync)
        {
            var tone = _gameTone;
            _gameTone = null;
            return (tone, () => _operations.Release());
        }
    }

    /// <summary>The paused previews' tone is in the game again (null: sent from the game's own copy, so not known here).</summary>
    public void Resumed(RsTone? tone)
    {
        lock (_sync)
        {
            if (_owners.Count > 0) _gameTone = tone;
        }
    }

    /// <summary>
    ///     Reserves ownership before waiting for the session's I/O turn, including a pending first reply.
    ///     <paramref name="send" /> gets the tone the game holds (null when unknown: send the whole tone) and
    ///     returns null when nothing the game hears changed; that still claims the tone and its route.
    /// </summary>
    public async Task<TonelabResult?> ApplyAsync(object owner, RsTone tone, Func<bool> canSend, Func<RsTone?, Task<TonelabResult?>> send,
        IAppLogger logger)
    {
        long epoch;
        lock (_sync)
        {
            if (_session.State != TonelabSessionState.Ready) return TonelabResult.NotConnected("no ready preview session");
            epoch = _epoch;
            _owners.Add(owner);
            _revision++;
        }

        await _operations.WaitAsync().ConfigureAwait(false);
        try
        {
            RsTone? gameTone;
            lock (_sync)
            {
                if (!IsCurrent(epoch)) return TonelabResult.NotConnected("preview session changed");
                gameTone = _gameTone;
            }

            // Stop has reserved this owner's local release turn; skip its canceled queued write.
            if (!canSend()) return null;
            TonelabResult? result;
            try
            {
                result = await send(gameTone).ConfigureAwait(false);
            }
            catch
            {
                lock (_sync) _gameTone = null;
                await ReleaseCoreAsync(owner, epoch).ConfigureAwait(false);
                throw;
            }

            lock (_sync)
            {
                if (!IsCurrent(epoch)) return TonelabResult.NotConnected("preview session changed");
                if (result is null && gameTone is null) return null;
                if (result is null || result.IsOk)
                {
                    _restore = true;
                    _current = owner;
                    _gameTone = tone;
                }
                else
                {
                    _current = null;
                    _gameTone = null;
                    // A timeout can follow a command the game accepted but whose reply was lost.
                    if (result.Outcome is TonelabOutcome.Timeout or TonelabOutcome.Malformed or TonelabOutcome.NotConnected) _restore = true;
                }
            }

            if (result is null || result.IsOk)
            {
                // The game holds this owner's tone (sent now or already there): its audio goes through the game.
                _session.RouteAudio(owner, true);
                lock (_sync)
                {
                    if (IsCurrent(epoch)) return result;
                }

                _session.RouteAudio(owner, false);
                return TonelabResult.NotConnected("preview session changed");
            }

            var restored = await ReleaseCoreAsync(owner, epoch).ConfigureAwait(false);
            if (restored is { IsOk: false })
                logger.Warning(AppLogCategory.Audio, $"tonelab: preview failure restore failed ({restored.Outcome} {restored.Detail}).");
            return result;
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<TonelabResult?> ReleaseAsync(object owner)
    {
        long epoch;
        lock (_sync) epoch = _epoch;
        await _operations.WaitAsync().ConfigureAwait(false);
        try
        {
            return await ReleaseCoreAsync(owner, epoch).ConfigureAwait(false);
        }
        finally
        {
            _operations.Release();
        }
    }

    private async Task<TonelabResult?> ReleaseCoreAsync(object owner, long epoch)
    {
        bool restore;
        lock (_sync)
        {
            if (!IsCurrent(epoch) || !_owners.Remove(owner)) return null;
            if (ReferenceEquals(_current, owner)) _current = null;
            restore = _owners.Count == 0 && _restore;
            if (restore)
            {
                _restore = false;
                _gameTone = null;
            }
        }

        _session.RouteAudio(owner, false);
        return restore ? await _session.RestoreToneAsync().ConfigureAwait(false) : null;
    }

    /// <summary>Called only while holding the ownership lock; session state reads take no session lock.</summary>
    private bool IsCurrent(long epoch) => epoch == _epoch && _session.State == TonelabSessionState.Ready;

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (_session.State == TonelabSessionState.Ready) return;
        object[] owners;
        lock (_sync)
        {
            _epoch++;
            _revision++;
            owners = [.. _owners];
            _owners.Clear();
            _current = null;
            _restore = false;
            _gameTone = null;
        }

        foreach (var owner in owners) _session.RouteAudio(owner, false);
    }
}
