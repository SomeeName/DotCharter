using DotCharter.Services.Audio.LivePlay;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>What the game should have now: the tone key, and whether it is the NEXT tone sent ahead of its change.</summary>
public readonly record struct GameToneTarget(string ToneKey, bool Early);

/// <summary>
///     When to send the next chart tone to Rocksmith so that it is heard at the tone change, not a
///     build time after it. Pure and clock-free: the caller hands in its own clock's time
///     with every playhead tick, so tests drive it with a fake one.
///     <list type="bullet">
///         <item>The play rate comes from the ticks themselves (chart ms per wall ms), so a slowed
///         playback looks less far ahead in the chart. Until the rate is known (the first ticks
///         after a start, or after a pause) nothing is sent early.</item>
///         <item>A seek or a loop wrap (a backward jump, or a forward jump faster than any play
///         rate) asks for the tone at the new playhead at once.</item>
///         <item>No tick for <see cref="StallMs" /> means the playback stopped: <see cref="Idle" />
///         then asks for the tone at the playhead again, so a tone sent early is taken back.</item>
///         <item>Inside a repeating loop the look-ahead wraps to the loop start instead of looking
///         past the loop end.</item>
///     </list>
/// </summary>
public sealed class GameToneLookahead
{
    /// <summary>
    ///     How long before a tone change its tone is sent. Measured on the owner's machine (29 sends in one session):
    ///     the game applies a tone the moment it arrives, and from the send to the new tone being heard took
    ///     at least ~230 ms (the 40 ms debounce plus the fastest build the game logged, 187 ms) and ~0.8 s
    ///     at the median while the game's hidden frame cap was 10 frames/s. The lead stays below the FASTEST
    ///     of those, so the new tone is never heard before its change; with a slow build it lands later than
    ///     the change, but 200 ms earlier than without a lead.
    /// </summary>
    public const double LeadMs = 200;

    /// <summary>No playhead tick for this long means the playback stopped (ticks come at up to 60 Hz).</summary>
    public const double StallMs = 150;

    /// <summary>Faster than any play rate the editor offers: a forward jump beyond this is a seek.</summary>
    private const double MaxRate = 4;

    /// <summary>Tick jitter allowed before a forward jump counts as a seek.</summary>
    private const double JumpSlackMs = 60;

    /// <summary>The rate is measured over at least this much wall time.</summary>
    private const double RateWindowMinMs = 80;

    /// <summary>The rate window restarts after this long, so a speed change is followed.</summary>
    private const double RateWindowMaxMs = 500;

    /// <summary>Slower than this is not playing.</summary>
    private const double MinRate = 0.05;

    private bool _seen;
    private double _lastNow;
    private double _lastPlay;
    private double _anchorNow;
    private double _anchorPlay;
    private double _rate;

    /// <summary>The playhead is moving and its rate is known: the look-ahead is live.</summary>
    public bool IsPlaying => _seen && _rate >= MinRate;

    /// <summary>Forgets the ticks seen so far (the preview stopped or started again).</summary>
    public void Reset()
    {
        _seen = false;
        _rate = 0;
    }

    /// <summary>
    ///     A playhead tick: <c>nowMs</c> on the caller's clock, the playhead, the tone timeline, and the
    ///     repeating loop region (null when the transport does not loop).
    /// </summary>
    public GameToneTarget Observe(double nowMs, double playheadMs, RsToneSchedule schedule, LivePlayLoop? loop = null)
    {
        if (!_seen || nowMs - _lastNow > StallMs)
        {
            // A start, or a resume after a pause: the rate is not known yet.
            _rate = 0;
            Anchor(nowMs, playheadMs);
        }
        else
        {
            var wall = nowMs - _lastNow;
            var moved = playheadMs - _lastPlay;
            if (moved < 0 || moved > wall * MaxRate + JumpSlackMs)
            {
                // A seek or a loop wrap while playing: the rate stays, the window starts again.
                Anchor(nowMs, playheadMs);
            }
            else
            {
                _lastNow = nowMs;
                _lastPlay = playheadMs;
                var span = nowMs - _anchorNow;
                if (span >= RateWindowMinMs) _rate = (playheadMs - _anchorPlay) / span;
                if (span >= RateWindowMaxMs)
                {
                    _anchorNow = nowMs;
                    _anchorPlay = playheadMs;
                }
            }
        }

        return Target(playheadMs, schedule, loop);
    }

    /// <summary>No tick came for a while (the caller's timer): after <see cref="StallMs" /> the playback counts as stopped.</summary>
    public GameToneTarget Idle(double nowMs, RsToneSchedule schedule, LivePlayLoop? loop = null)
    {
        if (!_seen) return new GameToneTarget(schedule.BaseToneKey, false);
        if (nowMs - _lastNow >= StallMs) _rate = 0;
        return Target(_lastPlay, schedule, loop);
    }

    private void Anchor(double nowMs, double playheadMs)
    {
        _seen = true;
        _lastNow = _anchorNow = nowMs;
        _lastPlay = _anchorPlay = playheadMs;
    }

    private GameToneTarget Target(double playheadMs, RsToneSchedule schedule, LivePlayLoop? loop)
    {
        var now = schedule.ResolveAt(playheadMs);
        if (!IsPlaying) return new GameToneTarget(now, false);
        var ahead = playheadMs + LeadMs * Math.Min(_rate, MaxRate);
        var wraps = loop is { } region && region.EndMs > region.StartMs && playheadMs >= region.StartMs &&
                    playheadMs < region.EndMs && ahead >= region.EndMs;
        if (wraps) ahead = Math.Min(loop!.Value.StartMs + (ahead - loop.Value.EndMs), loop.Value.EndMs);
        var next = schedule.ResolveAt(ahead);
        return new GameToneTarget(next, !string.Equals(next, now, StringComparison.Ordinal));
    }
}
