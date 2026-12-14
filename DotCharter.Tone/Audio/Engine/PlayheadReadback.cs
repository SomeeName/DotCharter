using JuceSharp;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>Reads the audible clock, applies speed-scaled wall latency, and bounds it to the current media.</summary>
internal static class PlayheadReadback
{
    // Device latency and user delay are wall time; queued audio spans latency times speed in song time.
    internal static double CompensateLatency(double rawMs, double wallLatencyMs, double playbackSpeed)
    {
        var speed = playbackSpeed <= 0.0 ? 1.0 : playbackSpeed;
        var adj = rawMs - wallLatencyMs * speed;
        return adj < 0.0 ? 0.0 : adj;
    }

    /// <summary>
    ///     The song time the time stretcher's own delay spans:
    ///     <paramref name="samples" /> output samples at the device's
    ///     <paramref name="sampleRate" />, counted at <paramref name="playbackSpeed" />, the
    ///     rate the stretcher ran at when it reported them (the engine counts the delay in
    ///     output samples at that rate, so this gives back the song it holds exactly, a speed
    ///     change included). 0 without a delay or a known rate.
    /// </summary>
    internal static double StretcherLatencySongMs(int samples, int sampleRate, double playbackSpeed)
    {
        if (samples <= 0 || sampleRate <= 0) return 0.0;
        var speed = playbackSpeed <= 0.0 ? 1.0 : playbackSpeed;
        return samples * 1000.0 / sampleRate * speed;
    }

    /// <summary>
    ///     The song time coming out of the time stretcher now: the engine's audible position
    ///     minus the audio still inside the stretcher (ABI v54). The audible position takes off
    ///     only the stretcher's ready output, so at any speed but 100 % or with a pitch shift it
    ///     ran ahead of the sound. This is the position the engine is writing into the output,
    ///     so the playhead (one output latency later) and the click scheduler both anchor on it.
    /// </summary>
    internal static double EmittedMs(IJuceAudioSource src, int sampleRate, double playbackSpeed)
    {
        var audible = src.AudiblePosition.TotalMilliseconds;
        var emitted = audible - StretcherLatencySongMs(src.StretcherLatencySamples, sampleRate, playbackSpeed);
        return emitted < 0.0 ? 0.0 : emitted;
    }

    /// <summary>
    ///     The audio clock a position tick feeds the playhead: the song leaving the stretcher
    ///     (<see cref="EmittedMs" />) and the host time (<see cref="System.Diagnostics.Stopwatch" />
    ///     ticks) it was true at, the render clock's stamp of that block boundary. Without a
    ///     render clock (no engine, no block rendered yet) the position is read now and stamped
    ///     now, and without an engine there is no device rate to convert the stretcher's delay.
    /// </summary>
    internal static double ReadAudioClock(JuceAudioEngine? engine, IJuceAudioSource src, PlayheadInterpolator playhead,
        double playbackSpeed, out long hostTicks)
    {
        if (engine != null && TryReadRenderAnchor(engine, src, playhead, playbackSpeed, out _, out var rawMs, out hostTicks))
            return rawMs;
        hostTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        return EmittedMs(src, engine?.SampleRate ?? 0, playhead.SpeedAt(hostTicks, playbackSpeed));
    }

    /// <summary>
    ///     {render frame, host ticks, song position} as one consistent triple. All are
    ///     published inside a single audio callback, right after the transport pull, so
    ///     re-reading the frame counter detects a block that landed between the reads. The
    ///     position is the song leaving the stretcher (<see cref="EmittedMs" />): the audible
    ///     position and the stretcher's delay are read inside the same check, and the delay is
    ///     converted at the rate on <paramref name="playhead" />'s speed line at that block's
    ///     host time: right after a speed change the block in flight was still made at the old
    ///     rate, and so was the delay it reports. Bounded
    ///     retries; gives up rather than spin. A disposed source or engine throws
    ///     <see cref="ObjectDisposedException" /> to the caller.
    /// </summary>
    internal static bool TryReadRenderAnchor(JuceAudioEngine engine, IJuceAudioSource src, PlayheadInterpolator playhead,
        double playbackSpeed, out long frames, out double rawMs, out long hostTicks)
    {
        rawMs = 0.0;
        var sampleRate = engine.SampleRate;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (!engine.TryGetRenderClock(out frames, out hostTicks)) return false;
            rawMs = EmittedMs(src, sampleRate, playhead.SpeedAt(hostTicks, playbackSpeed));
            if (engine.TryGetRenderClock(out var frames2, out _) && frames2 == frames) return true;
        }

        frames = 0;
        hostTicks = 0;
        return false;
    }

    /// <summary>
    ///     Parks the playhead at <paramref name="ms" />: the burst is forgotten (a tick
    ///     already in flight is refused) and the floor holds the value as the position
    ///     until the next play burst moves past it. Seek, stop and pause all go through it.
    /// </summary>
    internal static void Park(PlayheadInterpolator playhead, PlayheadFloor floor, double ms)
    {
        playhead.Reset();
        floor.Reset(ms, playhead.Epoch);
    }

    /// <summary>
    ///     The position one position tick reports for its compensated
    ///     <paramref name="latMs" />. Floored like a render read:
    ///     after a park the transport resumes from the parked position, but its
    ///     first audio is heard one output latency later, so the compensated
    ///     reading starts BEHIND the parked value. Holding the parked value until
    ///     the audio catches up is what keeps Play from pulling the playhead back
    ///    . A tick whose epoch predates a park reports the parked value.
    /// </summary>
    internal static double PublishTick(PlayheadFloor floor, double latMs, long epoch) => floor.Clamp(latMs, epoch);

    internal static double Read(IJuceAudioSource? src, PlayheadInterpolator playhead, PlayheadFloor floor,
        double playbackSpeed, double lengthMs, Func<double, double> compensate, long nowTicks,
        double wallLatencyMs = double.NaN)
    {
        if (src == null) return floor.Ms;
        try
        {
            // Prefer the smooth interpolated clock so that consumers
            // polling at render rate (e.g. the chart playhead at 60+
            // FPS) get sub-tick precision instead of being snapped to
            // the 10 ms timer cadence. At high playback speeds (2x+)
            // a 10 ms snap would otherwise look visibly jittery.
            var speed = playbackSpeed <= 0 ? 1.0 : playbackSpeed;
            // With the wall latency known, the heard position is read off the audio
            // clock at the rates the queued audio was made at (a rate change bends
            // it instead of stepping it); otherwise latency × the current rate.
            var running = double.IsNaN(wallLatencyMs)
                ? playhead.TryExtrapolate(nowTicks, speed, out var extrap, out var epoch)
                : playhead.TryReadAudible(nowTicks, speed, wallLatencyMs, out extrap, out epoch);
            if (running)
            {
                var lat = double.IsNaN(wallLatencyMs) ? compensate(extrap) : Math.Max(0.0, extrap);
                var len = lengthMs;
                if (len > 0 && lat > len) lat = len;
                if (lat < 0) lat = 0;
                // Monotonic during playback: the timer's low-pass
                // already prevents back-correction, but defend
                // against the rare case where latency compensation
                // shifts (e.g. mirror device opens mid-playback).
                // Only within one epoch: a sample from before a seek
                // reports the seek's position instead.
                return floor.Clamp(lat, epoch);
            }
            // Paused, stopped or seeked: the position that was set IS the
            // position. The native transport sits where the next block will be
            // rendered from, so compensating it would draw the parked playhead
            // one output latency behind where it was left.
            if (floor.TryGetParked(epoch, out var parked)) return parked;
            // `epoch` was read before the native position below, so a
            // seek landing in between makes this reading the stale one.
            var raw = src.AudiblePosition.TotalMilliseconds;
            var adj = compensate(raw);
            var len2 = lengthMs;
            if (len2 > 0 && adj > len2) adj = len2;
            return floor.Publish(adj, epoch);
        }
        catch (ObjectDisposedException)
        {
            // Source was disposed by LoadAudioAsync/FreeAudio while a
            // UI/render-thread caller was reading CurrentTimeMs. Return
            // the last known good value; the next tick will pick up the
            // fresh source.
            return floor.Ms;
        }
        catch
        {
            return floor.Ms;
        }
    }

    // Output latency reported by the active device (samples) converted to ms
    // and combined with any user-tunable AudioDelayMs. Subtracted from the
    // raw audible position so the on-screen playhead matches what's hitting
    // the speakers right now (audio in the device buffer hasn't been heard
    // yet, so the playhead would otherwise lead the audio).
    //
    // Read on every 250 Hz position tick and once per frame by both renderers
    // (through CurrentTimeMs), so the two P/Invokes behind it are cached per
    // engine instance for OutputLatencyCache.RefreshInterval — a rebuilt engine
    // misses on its reference, and an in-place Reconfigure invalidates.
    internal static double EstimateOutputLatency(JuceAudioEngine? eng, OutputLatencyCache cache, long now)
    {
        if (eng == null) return 0.0;
        if (cache.TryGet(eng, now, out var cached)) return cached;
        try
        {
            var sr = eng.SampleRate;
            var ms = sr <= 0 ? 0.0 : eng.OutputLatencySamples * 1000.0 / sr;
            cache.Store(eng, now, ms);
            return ms;
        }
        catch { return 0.0; }
    }
}
