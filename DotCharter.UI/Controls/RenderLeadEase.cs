namespace DotCharter.UI.Controls;

/// <summary>
///     How much of the visual lead (<see cref="VisualLeadTiming" />) a render clock
/// applies this frame — ONE rule for the 2D timeline and the 3D highway:
///     <list type="bullet">
///         <item>while PAUSED, exactly 0: a parked playhead is drawn at its own time.
///         Adding the live lead while paused redrew every idle frame at a slightly
///         different time, because the present pump moves the lead's EMA after every
///         frame: the 3D highway crept and flickered while paused.</item>
///         <item>on the paused→playing edge, the lead eases IN over <see cref="RampMs" />
///         wall-ms as <c>lead × (1 − (1 − t)²)</c>;</item>
///         <item>after that, the live lead (the caller scales it for speed).</item>
///     </list>
///     <para>
///         <b>Why in, not out.</b> The editor pauses AT the position it drew,
///         lead included (<c>TimelineViewMath.ResolvePausePlayheadMs</c>), so the
///         paused playhead already sits where the last playing frame put it. Easing
///         the lead OUT on pause would slide the picture back by the lead, up to 50 ms,
///         on every pause. Play starts from that parked position,
///         and the audio clock holds it until the song is actually heard
///         (<c>PlayheadReadback.PublishTick</c>), so the lead has to come in from
///         zero, or the first playing frame would jump forward by it.
///     </para>
///     One instance per render clock, used only on that clock's thread; the tick is
///     passed in, so it is pure under test.
/// </summary>
public sealed class RenderLeadEase
{
    /// <summary>Wall-clock length of the ease-in after Play.</summary>
    public const int RampMs = 120;

    private long _rampStartTick;
    private bool _ramping;
    private bool _wasPlaying;

    /// <summary>True while the ease-in after Play is running.</summary>
    public bool IsEasing => _ramping;

    /// <summary>The lead (ms) to add to the render clock this frame.</summary>
    /// <param name="isPlaying">Whether the transport is playing now.</param>
    /// <param name="liveLeadMs">The lead playback would use now (already speed-scaled
    /// where the caller's clock needs it).</param>
    /// <param name="nowTickMs">Wall clock, ms (<c>Environment.TickCount64</c>).</param>
    public double Resolve(bool isPlaying, double liveLeadMs, long nowTickMs)
    {
        double applied;
        if (!isPlaying)
        {
            _ramping = false;
            applied = 0;
        }
        else
        {
            if (!_wasPlaying)
            {
                _ramping = true;
                _rampStartTick = nowTickMs;
            }

            applied = liveLeadMs;
            if (_ramping)
            {
                var elapsed = nowTickMs - _rampStartTick;
                if (elapsed >= RampMs)
                {
                    _ramping = false;
                }
                else
                {
                    var rest = 1 - Math.Max(0, elapsed) / (double)RampMs;
                    applied = liveLeadMs * (1 - rest * rest);
                }
            }
        }

        _wasPlaying = isPlaying;
        return applied;
    }
}
