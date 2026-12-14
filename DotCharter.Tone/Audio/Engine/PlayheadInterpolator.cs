using System.Diagnostics;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     The playhead's audio clock behind <c>JuceAudioPlaybackService</c>'s 250 Hz position
///     tick and its per-frame <c>CurrentTimeMs</c> read. Pure: the clock is passed in as
///     <see cref="Stopwatch.GetTimestamp" /> ticks.
///     <para>
///         <b>No smoothing, no filter.</b> Every tick publishes the engine's own reading: the
///         audible position together with the host time it was true at — the render clock's
///         timestamp of the block boundary that position belongs to
///         (<c>JuceAudioEngine.TryGetRenderClock</c>). A read at any later moment is that
///         position plus the elapsed time since that block × the play rate. So the playhead is
///         always derived from the audio clock itself: it cannot lag behind it or drift away
///         from it over a long song, because each new block re-anchors it exactly. When the
///         engine has no render clock yet, the tick anchors on its own timestamp, which is off
///         by at most one device block and still never drifts.
///     </para>
///     <para>
///         A stalled device (no new block) does not let the playhead run on: extrapolation stops
///         <see cref="MaxExtrapolationMs" /> of wall time after the last block.
///     </para>
///     <para>
///         The state is ONE immutable sample published with a volatile write, so a render-thread
///         read can never pair a fresh position with a stale timestamp. Ticks serialize under a
///         lock (a 4 ms pool timer can overlap itself; the lock is never taken on an audio
///         thread), and a tick whose anchor is older than the published one is ignored.
///     </para>
///     <para>
///         Every <see cref="Reset" /> moves <see cref="Epoch" />, and the sample carries the epoch
///         it was made in. A tick that read the native position BEFORE a seek and reaches
///         <see cref="TryTick(double, long, long, double, long, out double)" /> after it is
///         refused instead of publishing the pre-seek position as the new burst's start, and
///         <see cref="PlayheadFloor" /> uses the epoch to tell a render read that straddled a
///         seek from one that did not.
///     </para>
/// </summary>
public sealed class PlayheadInterpolator
{
    /// <summary>Wall time after the last engine reading beyond which the playhead does not
    /// extrapolate: a device that stopped calling back must not leave it running.</summary>
    public const double MaxExtrapolationMs = 100.0;

    private sealed record Sample(double Ms, long Ticks, long Epoch);

    // The play rate over wall time: Old before ChangeTicks, New from then on. The song
    // clock is the integral of it, so a rate change bends the playhead instead of
    // stepping it, and the latency look-back still uses the rate that audio was made at.
    private sealed record SpeedLine(long ChangeTicks, double Old, double New);

    private readonly object _tickGate = new();
    private readonly double _msPerTick;
    private Sample? _last;
    private SpeedLine? _speed;
    private long _epoch;

    public PlayheadInterpolator() : this(Stopwatch.Frequency) { }

    /// <param name="ticksPerSecond">The resolution of the tick values passed in.</param>
    public PlayheadInterpolator(long ticksPerSecond)
    {
        if (ticksPerSecond <= 0) throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
        _msPerTick = 1000.0 / ticksPerSecond;
    }

    /// <summary>True between the first tick of a play burst and <see cref="Reset" />.</summary>
    public bool IsRunning => Volatile.Read(ref _last) != null;

    /// <summary>Moves on every <see cref="Reset" />. Read it BEFORE reading the native
    /// position a tick will feed, and hand it to <see cref="TryTick(double, long, long, double, long, out double)" />.</summary>
    public long Epoch => Interlocked.Read(ref _epoch);

    /// <summary>Forget the burst (pause, stop, seek) and move <see cref="Epoch" />, so a
    /// tick already in flight cannot publish.</summary>
    public void Reset()
    {
        lock (_tickGate)
        {
            Interlocked.Increment(ref _epoch);
            Volatile.Write(ref _last, null);
        }
    }

    /// <summary>
    ///     The play rate changes to <paramref name="newSpeed" /> at <paramref name="nowTicks" />.
    ///     Reads after it advance at the new rate from the position at that instant, and a
    ///     look-back across it (the output latency) still uses the old rate.
    /// </summary>
    public void ChangeSpeed(double newSpeed, long nowTicks)
    {
        if (newSpeed <= 0) newSpeed = 1.0;
        lock (_tickGate)
        {
            var line = _speed;
            var old = line == null ? newSpeed : RateAt(line, nowTicks, newSpeed);
            Volatile.Write(ref _speed, new SpeedLine(nowTicks, old, newSpeed));
        }
    }

    /// <summary>
    ///     The play rate at host time <paramref name="ticks" /> on the speed line: the rate audio
    ///     rendered then was made at. <paramref name="speed" /> (the current rate) when no change
    ///     is on the line.
    /// </summary>
    public double SpeedAt(long ticks, double speed)
    {
        if (speed <= 0) speed = 1.0;
        var line = Volatile.Read(ref _speed);
        if (line == null || Math.Abs(line.New - speed) > 1e-9) return speed;
        return RateAt(line, ticks, speed);
    }

    /// <summary>One tick whose reading was taken at <paramref name="nowTicks" /> (no
    /// render clock): the position to report now.</summary>
    public double Tick(double nativeMs, long nowTicks, double speed)
    {
        lock (_tickGate) return TickLocked(nativeMs, nowTicks, nowTicks, speed);
    }

    /// <summary><see cref="TryTick(double, long, long, double, long, out double)" /> for a
    /// reading taken at <paramref name="nowTicks" />.</summary>
    public bool TryTick(double nativeMs, long nowTicks, double speed, long epoch, out double reportMs) =>
        TryTick(nativeMs, nowTicks, nowTicks, speed, epoch, out reportMs);

    /// <summary>
    ///     Publishes the engine reading <paramref name="nativeMs" />, true at host time
    ///     <paramref name="anchorTicks" />, and returns the position at
    ///     <paramref name="nowTicks" />. Refused (false, nothing published) when a
    ///     <see cref="Reset" /> has happened since <paramref name="epoch" /> was read: the
    ///     reading may predate the seek that reset the burst.
    /// </summary>
    public bool TryTick(double nativeMs, long anchorTicks, long nowTicks, double speed, long epoch,
        out double reportMs)
    {
        lock (_tickGate)
        {
            if (epoch != Interlocked.Read(ref _epoch))
            {
                reportMs = 0;
                return false;
            }

            reportMs = TickLocked(nativeMs, anchorTicks, nowTicks, speed);
            return true;
        }
    }

    private double TickLocked(double nativeMs, long anchorTicks, long nowTicks, double speed)
    {
        var last = _last;
        // An overlapped tick, or one that read an older block, must not replace a newer reading.
        if (last == null || anchorTicks >= last.Ticks)
            Volatile.Write(ref _last, last = new Sample(nativeMs, anchorTicks, Interlocked.Read(ref _epoch)));
        return At(last, nowTicks, speed);
    }

    /// <summary>
    ///     The position at <paramref name="nowTicks" />: the last engine reading advanced by the
    ///     elapsed time × speed, from ONE consistent sample. False while not running.
    /// </summary>
    public bool TryExtrapolate(long nowTicks, double speed, out double ms) =>
        TryExtrapolate(nowTicks, speed, out ms, out _);

    /// <summary><see cref="TryExtrapolate(long, double, out double)" />, plus the
    /// <see cref="Epoch" /> the sample it extrapolated from was made in.</summary>
    public bool TryExtrapolate(long nowTicks, double speed, out double ms, out long epoch)
    {
        var last = Volatile.Read(ref _last);
        if (last == null)
        {
            ms = 0;
            epoch = Epoch;
            return false;
        }

        ms = At(last, nowTicks, speed);
        epoch = last.Epoch;
        return true;
    }

    /// <summary>
    ///     The song time being HEARD at <paramref name="nowTicks" />: the song time the engine
    ///     was writing <paramref name="latencyWallMs" /> of wall time ago, at the rates it was
    ///     written at. With a steady rate this is the reading minus latency × rate. False while
    ///     not running.
    /// </summary>
    public bool TryReadAudible(long nowTicks, double speed, double latencyWallMs, out double ms, out long epoch)
    {
        var last = Volatile.Read(ref _last);
        if (last == null)
        {
            ms = 0;
            epoch = Epoch;
            return false;
        }

        ms = At(last, nowTicks, speed, -Math.Max(0.0, latencyWallMs));
        epoch = last.Epoch;
        return true;
    }

    /// <summary>The song time that plays out over <paramref name="wallMs" /> of wall time
    /// starting at the audible instant (now minus <paramref name="latencyWallMs" />): what a
    /// renderer adds to the heard position to lead it by a presentation latency.</summary>
    public double AudibleSpanMs(long nowTicks, double speed, double latencyWallMs, double wallMs)
    {
        var from = TicksToMs(nowTicks) - Math.Max(0.0, latencyWallMs);
        return Integral(Volatile.Read(ref _speed), speed, from, from + wallMs);
    }

    private double At(Sample sample, long nowTicks, double speed, double offsetWallMs = 0.0)
    {
        var elapsedMs = Math.Clamp((nowTicks - sample.Ticks) * _msPerTick, 0.0, MaxExtrapolationMs);
        var from = TicksToMs(sample.Ticks);
        return sample.Ms + Integral(Volatile.Read(ref _speed), speed, from, from + elapsedMs + offsetWallMs);
    }

    private double TicksToMs(long ticks) => ticks * _msPerTick;

    // The song ms between two wall instants (ms on the tick axis), b may precede a.
    private double Integral(SpeedLine? line, double speed, double a, double b)
    {
        if (speed <= 0) speed = 1.0;
        if (line == null || Math.Abs(line.New - speed) > 1e-9) return speed * (b - a);
        var change = TicksToMs(line.ChangeTicks);
        return line.New * (b - a) + (line.Old - line.New) * (Math.Min(b, change) - Math.Min(a, change));
    }

    private double RateAt(SpeedLine line, long ticks, double fallback) =>
        ticks * _msPerTick < TicksToMs(line.ChangeTicks) ? line.Old : line.New > 0 ? line.New : fallback;
}
