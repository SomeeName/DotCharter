using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Tests.Services.Audio.LivePlay;

/// <summary>
///     Dating a captured attack on the transport axis: the age comes from the
///     engine's {captured samples ↔ host ticks} sync and the event's OWN stream
///     position, and without an analyzer or a sync the mapper falls back to the
///     playhead minus the latency offset.
/// </summary>
public sealed class LiveEventClockMapperTests
{
    private const int Sr = 48_000;
    private const long Frequency = 1_000_000; // 1 µs ticks
    private const long SyncTicks = 5_000_000;
    private const ulong Captured = 96_000;
    private const double Playhead = 10_000;
    private const double Offset = 12;

    [Fact]
    public void TheHostTicks_AreTheSyncTicks_MinusTheSamplesSinceTheAttack()
    {
        var (mapper, _) = NewMapper(nowTicks: SyncTicks);

        Assert.True(mapper.TryGetEventHostTicks(Event(Captured - 480), Sr, out var ticks));
        Assert.Equal(SyncTicks - 10_000, ticks); // 480 samples = 10 ms
    }

    [Fact]
    public void AnEvent_IsDatedByItsAge_SinceTheAttack()
    {
        // The sync was taken 10 ms ago and the attack sat 10 ms before it: 20 ms old.
        var (mapper, audio) = NewMapper(nowTicks: SyncTicks + 10_000);
        audio.PlaybackSpeed = 1.0;

        var ms = mapper.MapEvent(Event(Captured - 480), Playhead, Sr, Offset);

        Assert.Equal(LiveTimeMapping.ToTransportMs(Playhead, 20.0, Offset, 1.0), ms, 6);
        Assert.NotEqual(LiveTimeMapping.ToTransportMs(Playhead, Offset, 1.0), ms, 6);
    }

    [Fact]
    public void WithoutAnAnalyzer_TheEventFallsBackToThePlayhead()
    {
        var (mapper, _) = NewMapper(nowTicks: SyncTicks + 10_000);

        Assert.False(mapper.TryGetEventHostTicks(Event(Captured - 480), 0, out _));
        Assert.Equal(LiveTimeMapping.ToTransportMs(Playhead, Offset, 1.0),
            mapper.MapEvent(Event(Captured - 480), Playhead, 0, Offset), 6);
    }

    [Fact]
    public void AStreamPosition_IsMappedLikeAnEvent()
    {
        var (mapper, _) = NewMapper(nowTicks: SyncTicks + 10_000);

        Assert.True(mapper.TryMapStreamPos(Captured - 480, Playhead, Sr, Offset, out var ms));
        Assert.Equal(LiveTimeMapping.ToTransportMs(Playhead, 20.0, Offset, 1.0), ms, 6);
    }

    [Fact]
    public void AStreamPosition_AheadOfTheSync_IsRefused()
    {
        var (mapper, _) = NewMapper(nowTicks: SyncTicks);

        Assert.False(mapper.TryMapStreamPos(Captured + 1, Playhead, Sr, Offset, out var ms));
        Assert.Equal(LiveTimeMapping.ToTransportMs(Playhead, Offset, 1.0), ms, 6);
    }

    private static LiveDetectionEvent Event(ulong streamPos) =>
        new(false, streamPos, streamPos / (double)Sr, [new LivePitch(45, 0, 1)], 110, [], 0, 1, 1, 0, 1,
            LiveTechniqueFlags.None);

    private static (LiveEventClockMapper Mapper, SyncedAudio Audio) NewMapper(long nowTicks)
    {
        var audio = new SyncedAudio();
        var completion = new LivePlayCompletion { Clock = new FixedClock(nowTicks) };
        return (new LiveEventClockMapper(audio, completion), audio);
    }

    private sealed class SyncedAudio : FakeAudioPlaybackService
    {
        public override bool TryGetInputCaptureSync(out ulong capturedSamples, out long hostTicks)
        {
            capturedSamples = Captured;
            hostTicks = SyncTicks;
            return true;
        }
    }

    private sealed class FixedClock(long now) : TimeProvider
    {
        public override long TimestampFrequency => Frequency;

        public override long GetTimestamp() => now;
    }
}
