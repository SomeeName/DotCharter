using DotCharter.Tone.Audio.Engine;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The transport (#1755): what a seek, a pause and a stop tell the MIDI flush and the position report, and the
///     speed it never lets reach zero. Driven without an engine or a song, so nothing is ever played.
/// </summary>
public sealed class TransportClockTests : IDisposable
{
    private readonly TransportClock _transport;
    private readonly List<double?> _flushes = [];
    private readonly List<double> _positions = [];

    public TransportClockTests()
    {
        var logger = new FakeAppLogger();
        var host = new AudioEngineHost(logger, null, FakeLocalization.KeysOnly());
        var stems = new StemPlayer(host.Gate, new object(), logger, () => host.Current, () => { }, () => null, () => false,
            () => new StemPlayer.GroupSettings(0f, 0f, 1f), () => { }, () => { });
        _transport = new TransportClock(host, new OutputLatencyCache(), () => null, stems, logger, () => false,
            _flushes.Add, _positions.Add);
    }

    public void Dispose() => _transport.DisposeTimer();

    [Fact]
    public void A_seek_counts_flushes_the_midi_at_its_target_and_reports_it()
    {
        _transport.SeekTo(1500);

        Assert.Equal(1, _transport.SeekGeneration);
        Assert.Equal([1500d], _flushes);
        Assert.Equal([1500d], _positions);
        Assert.Equal(1500, _transport.RawPlayheadMs);
    }

    [Fact]
    public void A_pause_parks_the_playhead_without_counting_as_a_seek()
    {
        _transport.PauseAt(500);

        Assert.Equal(0, _transport.SeekGeneration);
        Assert.False(_transport.IsPlaying);
        Assert.Equal([500d], _positions);
    }

    [Fact]
    public void A_stop_parks_at_zero_and_flushes_there()
    {
        _transport.SeekTo(900);

        _transport.Stop();

        Assert.Equal(0d, _flushes[^1]);
        Assert.Equal(0d, _positions[^1]);
        Assert.Equal(0, _transport.RawPlayheadMs);
        Assert.False(_transport.IsPlaying);
    }

    [Theory]
    [InlineData(0.0, 1.0)]
    [InlineData(-2.0, 1.0)]
    [InlineData(0.5, 0.5)]
    public void The_speed_never_drops_to_zero_or_below(double requested, double expected)
    {
        _transport.PlaybackSpeed = requested;

        Assert.Equal(expected, _transport.PlaybackSpeed);
        Assert.Equal((float)expected, _transport.TempoRatio);
    }

    [Fact]
    public void Play_without_a_song_or_stems_stays_stopped()
    {
        _transport.Play();

        Assert.False(_transport.IsPlaying);
    }
}
