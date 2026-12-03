using DotCharter.Tone.Audio.Diagnostics;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The dropout detector turns the engine's render clock ({rendered frames,
///     QPC tick}) plus a managed QPC "now" into stall edges. These pin the
///     staleness maths and the gap-edge state machine with injected clocks —
///     no device, no threads.
/// </summary>
public class AudioDropoutDetectorTests
{
    private const long Tps = 10_000_000; // 10 MHz QPC-like clock: 1 tick = 100 ns
    private const int SampleRate = 48_000;
    private const int Block = 256; // 48k/256 => 5.333 ms block period, threshold = max(12, 16) = 16 ms

    private static long Ms(double ms) => (long)(ms * Tps / 1000.0);

    [Fact]
    public void HealthyCallback_FreshPublish_NeverFlagsAGap()
    {
        var d = new AudioDropoutDetector();
        // Callback published 2 ms ago — well under one block period.
        var host = Ms(1000);
        var now = host + Ms(2);
        var poll = d.Observe(true, host, now, Tps, SampleRate, Block);

        Assert.False(poll.InGap);
        Assert.False(poll.GapStarted);
        Assert.Equal(2.0, poll.StalenessMs, 3);
    }

    [Fact]
    public void StaleCallback_BeyondThreshold_StartsThenEndsAGap()
    {
        var d = new AudioDropoutDetector();
        var host = Ms(1000);

        // 40 ms since the last publish — the audio thread is clearly stalled.
        var start = d.Observe(true, host, host + Ms(40), Tps, SampleRate, Block);
        Assert.True(start.GapStarted);
        Assert.True(start.InGap);
        Assert.Null(start.Dropout);
        Assert.Equal(40.0, start.StalenessMs, 2);

        // A fresh publish resolves it.
        var newHost = host + Ms(45);
        var end = d.Observe(true, newHost, newHost + Ms(1), Tps, SampleRate, Block);
        Assert.NotNull(end.Dropout);
        Assert.False(end.InGap);
        Assert.False(end.GapStarted);
    }

    [Fact]
    public void GapStartIsRaisedExactlyOnce_WhileTheStallPersists()
    {
        var d = new AudioDropoutDetector();
        var host = Ms(1000);

        var first = d.Observe(true, host, host + Ms(30), Tps, SampleRate, Block);
        var second = d.Observe(true, host, host + Ms(50), Tps, SampleRate, Block);

        Assert.True(first.GapStarted);
        Assert.False(second.GapStarted); // still the same gap
        Assert.True(second.InGap);
        Assert.True(second.StalenessMs > first.StalenessMs);
    }

    [Fact]
    public void JustUnderTheThreshold_IsNotAGap()
    {
        var d = new AudioDropoutDetector();
        var host = Ms(1000);
        // Threshold at 48k/256 is 16 ms (3 * 5.333). 15 ms is jitter, not a stall.
        var poll = d.Observe(true, host, host + Ms(15), Tps, SampleRate, Block);
        Assert.False(poll.InGap);
        Assert.Equal(16.0, poll.ThresholdMs, 1);
    }

    [Fact]
    public void InvalidClock_DropsAnActiveGap_AndReportsNothing()
    {
        var d = new AudioDropoutDetector();
        var host = Ms(1000);
        var start = d.Observe(true, host, host + Ms(40), Tps, SampleRate, Block);
        Assert.True(start.InGap);

        // Device closed between devices: clock invalid.
        var closed = d.Observe(false, 0, 0, Tps, SampleRate, Block);
        Assert.Null(closed.Dropout);
        Assert.False(closed.InGap);
        Assert.Equal(0, closed.StalenessMs);
    }

    [Fact]
    public void ClockSkew_NegativeStaleness_IsClampedToZero()
    {
        var d = new AudioDropoutDetector();
        var host = Ms(1000);
        var poll = d.Observe(true, host, host - Ms(1), Tps, SampleRate, Block);
        Assert.Equal(0, poll.StalenessMs);
        Assert.False(poll.InGap);
    }

    [Fact]
    public void SmallBlock_ThresholdRespectsTheFloor_NotThreeBlockPeriods()
    {
        var d = new AudioDropoutDetector();
        var host = Ms(1000);
        // 64-frame block at 48k = 1.33 ms; 3x = 4 ms, but the 12 ms floor wins.
        var poll = d.Observe(true, host, host + Ms(5), Tps, SampleRate, blockFrames: 64);
        Assert.Equal(AudioDropoutDetector.GapFloorMs, poll.ThresholdMs, 3);
        Assert.False(poll.InGap); // 5 ms < 12 ms floor
    }

    // A device stop used to show up as "Audio dropout ... at 0 Hz / 0 frames".
    [Fact]
    public void RunningClock_ThenStoppedDevice_ReportsNoDropout()
    {
        var d = new AudioDropoutDetector();
        var host = Ms(1000);
        var dropouts = 0;

        // Healthy, then the callback goes quiet as the device shuts downâ€¦
        Count(d.Observe(true, host, host + Ms(2), Tps, SampleRate, Block));
        Count(d.Observe(true, host, host + Ms(40), Tps, SampleRate, Block));
        Count(d.Observe(true, host, host + Ms(400), Tps, SampleRate, Block));
        // â€¦and the device is gone: no clock, no rate, no block size.
        Count(d.Observe(false, 0, 0, Tps, 0, 0));
        Count(d.Observe(false, 0, 0, Tps, 0, 0));

        Assert.Equal(0, dropouts);
        return;

        void Count(AudioDropoutDetector.Poll poll)
        {
            if (poll.Dropout is not null) dropouts++;
        }
    }

    [Fact]
    public void RunningClock_ThenEngineRebuiltAtANewConfig_ReportsNoDropout()
    {
        var d = new AudioDropoutDetector();
        var host = Ms(1000);
        d.Observe(true, host, host + Ms(40), Tps, SampleRate, Block);

        // The rebuilt engine runs at 44.1 kHz / 512 and publishes fresh blocks.
        var newHost = host + Ms(300);
        var poll = d.Observe(true, newHost, newHost + Ms(1), Tps, 44_100, 512);

        Assert.Null(poll.Dropout);
        Assert.False(poll.InGap);
    }

    [Fact]
    public void RealStall_ThenClockResumes_ReportsOneDropoutAtTheRunningConfig()
    {
        var d = new AudioDropoutDetector();
        var host = Ms(1000);
        var dropouts = new List<AudioDropoutDetector.Dropout>();

        Collect(d.Observe(true, host, host + Ms(2), Tps, SampleRate, Block));
        Collect(d.Observe(true, host, host + Ms(30), Tps, SampleRate, Block));
        Collect(d.Observe(true, host, host + Ms(55), Tps, SampleRate, Block));
        var newHost = host + Ms(60);
        Collect(d.Observe(true, newHost, newHost + Ms(1), Tps, SampleRate, Block));
        Collect(d.Observe(true, newHost + Ms(5), newHost + Ms(6), Tps, SampleRate, Block));

        var dropout = Assert.Single(dropouts);
        Assert.Equal(SampleRate, dropout.SampleRate);
        Assert.Equal(Block, dropout.BlockFrames);
        Assert.Equal(55.0, dropout.WorstStalenessMs, 2);
        Assert.Equal(5.333, dropout.BlockPeriodMs, 2);
        Assert.Contains("48000 Hz / 256 frames", AudioDropoutDetector.Describe(dropout));
        return;

        void Collect(AudioDropoutDetector.Poll poll)
        {
            if (poll.Dropout is { } found) dropouts.Add(found);
        }
    }
}
