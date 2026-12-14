using DotCharter.Tone.Audio.Engine;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The playhead's audio clock behind the 250 Hz position tick and the per-frame
///     <c>CurrentTimeMs</c> read, driven with a fake clock so the whole thing is
///     deterministic: no timer, no engine, no wall clock.
///     <para>
///         The model of the native side: JUCE renders one 256-frame block every 5.33
///         wall-ms at 48 kHz; at tempo 2.0 each block consumes 10.67 song-ms. The render
///         clock stamps each block boundary with the host time, and <c>AudiblePosition</c>
///         is the song time at that boundary until the next block. The timer wakes every
///         4 ms with ±0.6 ms of pool jitter.
///     </para>
/// </summary>
public sealed class PlayheadInterpolatorTests
{
    private const long TicksPerSecond = 10_000_000; // 100 ns, like Stopwatch on Windows
    private const double TicksPerMs = TicksPerSecond / 1000.0;
    private const double BlockWallMs = 256 * 1000.0 / 48_000;

    private static long Ticks(double wallMs) => (long)Math.Round(wallMs * TicksPerMs);

    // The last block boundary at or before wall time t, and the song time there.
    private static (double SongMs, double BoundaryWallMs) BlockAt(double wallMs, double speed)
    {
        var boundary = Math.Floor(wallMs / BlockWallMs) * BlockWallMs;
        return (boundary * speed, boundary);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    [InlineData(0.5)]
    public void AnchoredOnTheRenderClock_EveryReadIsTheAudioClockExactly(double speed)
    {
        var interp = new PlayheadInterpolator(TicksPerSecond);
        var rng = new Random(20261204);
        var wallMs = 0.0;
        var worst = 0.0;
        for (var i = 0; i < 2_500; i++) // ~10 s of playback at 250 Hz
        {
            var (song, boundary) = BlockAt(wallMs, speed);
            Assert.True(interp.TryTick(song, Ticks(boundary), Ticks(wallMs), speed, interp.Epoch, out var report));
            worst = Math.Max(worst, Math.Abs(report - wallMs * speed));
            // A render read between ticks, too.
            var frameWall = wallMs + 2.1;
            Assert.True(interp.TryExtrapolate(Ticks(frameWall), speed, out var read));
            worst = Math.Max(worst, Math.Abs(read - frameWall * speed));
            wallMs += 4.0 + (rng.NextDouble() - 0.5) * 1.2;
        }

        // Nothing but tick rounding: no buffer staircase, no filter lag.
        Assert.True(worst < 0.001, $"worst |read - audio clock| = {worst:F4} ms");
    }

    [Fact]
    public void WithoutARenderClock_TheErrorIsBoundedByOneBlock_AndNeverGrows()
    {
        const double speed = 2.0;
        var interp = new PlayheadInterpolator(TicksPerSecond);
        var worst = 0.0;
        for (var wallMs = 0.0; wallMs < 600_000; wallMs += 4.0) // ten minutes
        {
            var report = interp.Tick(BlockAt(wallMs, speed).SongMs, Ticks(wallMs), speed);
            worst = Math.Max(worst, Math.Abs(report - wallMs * speed));
        }

        Assert.True(worst <= BlockWallMs * speed + 1e-6, $"worst error {worst:F2} ms");
    }

    [Fact]
    public void ExtrapolateBetweenTicks_IsTheReadingPlusElapsedTimesSpeed()
    {
        const double speed = 2.0;
        var interp = new PlayheadInterpolator(TicksPerSecond);
        var last = interp.Tick(2_000, Ticks(1_000), speed);
        Assert.Equal(2_000, last, 9);
        Assert.True(interp.TryExtrapolate(Ticks(1_002.5), speed, out var frame));
        Assert.Equal(2_005, frame, 6);
    }

    [Fact]
    public void AStalledDevice_StopsTheExtrapolation()
    {
        var interp = new PlayheadInterpolator(TicksPerSecond);
        interp.Tick(1_000, Ticks(0), 1.0);
        Assert.True(interp.TryExtrapolate(Ticks(5_000), 1.0, out var read));
        Assert.Equal(1_000 + PlayheadInterpolator.MaxExtrapolationMs, read, 6);
    }

    [Fact]
    public void AnOverlappedTickWithAnOlderReading_DoesNotReplaceTheNewerOne()
    {
        var interp = new PlayheadInterpolator(TicksPerSecond);
        Assert.True(interp.TryTick(1_008, Ticks(1_008), Ticks(1_009), 1.0, interp.Epoch, out _));
        // A pool thread that read the previous block, but got the lock after.
        Assert.True(interp.TryTick(1_002, Ticks(1_002), Ticks(1_009), 1.0, interp.Epoch, out var stale));
        Assert.Equal(1_009, stale, 6);
        Assert.True(interp.TryExtrapolate(Ticks(1_010), 1.0, out var after));
        Assert.Equal(1_010, after, 6);
    }

    [Fact]
    public void Reset_StopsTheBurst_AndTheNextTickStartsFromItsReading()
    {
        var interp = new PlayheadInterpolator(TicksPerSecond);
        interp.Tick(0, Ticks(0), 1.0);
        interp.Reset();
        Assert.False(interp.IsRunning);
        Assert.False(interp.TryExtrapolate(Ticks(12), 1.0, out _));
        Assert.Equal(7_000, interp.Tick(7_000, Ticks(12), 1.0), 9);
    }
}
