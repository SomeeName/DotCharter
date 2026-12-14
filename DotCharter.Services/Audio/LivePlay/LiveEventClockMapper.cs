// LiveEventClockMapper: dates a captured attack on the song's transport axis, through the engine's capture/host clock sync, the frozen end-of-song anchor and the input latency.

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>
///     Maps capture-stream positions (a detection event's attack, or a raw stream
///     position) to transport milliseconds for the Live Play worker. Reads the
///     engine's {captured samples ↔ host ticks} sync and the playback speed from
///     <paramref name="audio" />, and the frozen EOF mapping and clock from
///     <paramref name="completion" />. Allocation-free; worker-only.
///     <para>
///         <c>sampleRate</c> arguments are the analyzer's rate, 0 when
///         no analyzer exists (then nothing can be dated from the sync).
///     </para>
/// </summary>
public sealed class LiveEventClockMapper(IAudioPlaybackService audio, LivePlayCompletion completion)
{
    /// <summary>Maps an attack through capture sync or the frozen EOF anchor, including input latency.</summary>
    public double MapEvent(in LiveDetectionEvent ev, double playheadMs, int sampleRate, double latencyOffsetMs)
    {
        if (completion.IsPending) return completion.Map(ev.StreamSamplePosition);
        if (TryGetEventHostTicks(ev, sampleRate, out var eventTicks))
        {
            var ageMs = (completion.Clock.GetTimestamp() - eventTicks) * 1000.0 / completion.Clock.TimestampFrequency;
            // Capture age and input offset are wall time; LiveTimeMapping scales both.
            if (ageMs is >= 0 and <= LiveTimeMapping.MaxEventAgeMs)
                return LiveTimeMapping.ToTransportMs(playheadMs, ageMs, latencyOffsetMs, audio.PlaybackSpeed);
        }

        return LiveTimeMapping.ToTransportMs(playheadMs, latencyOffsetMs, audio.PlaybackSpeed);
    }

    /// <summary>Transport time of a raw capture-stream position, using the same
    /// {captured samples ↔ host ticks} sync + latency offset as detection events.
    /// Used once per transport segment to anchor the CQT feed's axis. False
    /// before the first block or when the sync is stale.</summary>
    public bool TryMapStreamPos(ulong streamPos, double playheadMs, int sampleRate, double latencyOffsetMs,
        out double ms)
    {
        if (completion.IsPending && !completion.NeedsCaptureAnchor)
        {
            ms = completion.Map(streamPos);
            return true;
        }
        if (completion.IsPending) playheadMs = completion.PendingPlayheadMs;
        ms = LiveTimeMapping.ToTransportMs(playheadMs, latencyOffsetMs, audio.PlaybackSpeed);
        if (sampleRate <= 0 ||
            !audio.TryGetInputCaptureSync(out var capturedSamples, out var syncTicks) ||
            capturedSamples < streamPos)
        {
            return false;
        }

        var eventTicks = syncTicks - (long)((capturedSamples - streamPos) / (double)sampleRate
                                             * completion.Clock.TimestampFrequency);
        var ageMs = (completion.Clock.GetTimestamp() - eventTicks) * 1000.0 / completion.Clock.TimestampFrequency;
        if (ageMs is >= 0 and <= LiveTimeMapping.MaxEventAgeMs)
        {
            ms = LiveTimeMapping.ToTransportMs(playheadMs, ageMs, latencyOffsetMs, audio.PlaybackSpeed);
            return true;
        }
        return false;
    }

    /// <summary>Host (Stopwatch) ticks of a detection event's attack, from
    /// the engine's capture/host clock sync. False before the first block.</summary>
    public bool TryGetEventHostTicks(in LiveDetectionEvent ev, int sampleRate, out long eventTicks)
    {
        eventTicks = 0;
        if (sampleRate <= 0 ||
            !audio.TryGetInputCaptureSync(out var capturedSamples, out var syncTicks) ||
            capturedSamples < ev.StreamSamplePosition)
        {
            return false;
        }

        var deltaTicks = (capturedSamples - ev.StreamSamplePosition) / (double)sampleRate
                         * completion.Clock.TimestampFrequency;
        eventTicks = syncTicks - (long)deltaTicks;
        return true;
    }
}
