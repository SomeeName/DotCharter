using DotCharter.Tone.Audio.Engine;
using JuceSharp;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     With a speed change or a pitch shift the playhead ran ahead of the sound.
///     The engine's audible position takes off only the time stretcher's ready output;
///     the audio still inside the stretcher is reported separately (ABI v54,
///     <see cref="IJuceAudioSource.StretcherLatencySamples" />), and the playhead must
///     take it off too, as song time at the rate that audio was made at. These drive the
///     real readback pieces the position tick and the render read use with a fake engine
///     (an injected clock, no device): the engine reports the heard song plus the
///     stretcher's delay, as the native RT scenarios RtStretcherLatencyMatchesTheHeardSong*
///     measured it does.
/// </summary>
public sealed class StretcherLatencyPlayheadTests
{
    private const long TicksPerSecond = 1_000_000; // the injected clock counts microseconds
    private const int SampleRate = 48_000;
    private const double OutputLatencyMs = 6.0;    // device output latency (wall ms)
    private const double BlockMs = 256.0 * 1000.0 / SampleRate;
    private const double FrameMs = 1000.0 / 60.0;
    private const double TickMs = 4.0;

    // Rubber Band R3 at 48 kHz: half a window of input look-ahead (2048 samples, so
    // 2048 / rate output samples) plus a 2048-sample output delay, scaled by the pitch.
    private static int R3Latency(double rate, double semitones) =>
        rate == 1.0 && semitones == 0.0
            ? 0
            : (int)Math.Round(2048.0 / rate + 2048.0 / Math.Pow(2.0, semitones / 12.0));

    [Theory]
    [InlineData(0.1, 0.0)]
    [InlineData(0.5, 0.0)]
    [InlineData(1.0, 0.0)]
    [InlineData(1.5, 0.0)]
    [InlineData(1.0, 3.0)]  // pitch shift at normal speed: the stretcher runs, rate 1
    [InlineData(0.5, -2.0)]
    public void ThePlayhead_IsTheHeardSong_AtAnyRateAndPitch(double rate, double semitones)
    {
        var engine = new FakeEngine(1_000.0, rate, R3Latency(rate, semitones));
        engine.Run(0, 2_000);

        var worst = engine.WorstErrorMs(500, 2_000);
        // One device block of song is the engine's own resolution.
        Assert.True(worst <= BlockMs * rate + 0.01,
            $"rate {rate}, pitch {semitones}: the playhead was {worst:F2} ms of song off the heard sound "
            + $"(stretcher latency {engine.LatencySamples} samples = "
            + $"{engine.LatencySamples * 1000.0 / SampleRate * rate:F1} ms of song).");
    }

    /// <summary>
    ///     100 % to 50 %: the stretcher starts (latency 0 to ~6k samples) and the engine's
    ///     audible position jumps forward by what it now holds. The heard song does not
    ///     jump, so neither may the playhead: no frame moves back, and none moves forward by
    ///     more than one frame at the faster rate plus one block of song. Then back to
    ///     100 % the same way.
    /// </summary>
    [Theory]
    [InlineData(1.0, 0.5)]
    [InlineData(1.0, 1.5)]
    [InlineData(0.5, 1.5)]
    [InlineData(1.5, 0.1)]
    public void ARateChangeMidPlay_DoesNotMoveThePlayheadBackOrJumpIt(double from, double to)
    {
        var engine = new FakeEngine(2_000.0, from, R3Latency(from, 0.0));
        engine.Run(0, 1_000);
        engine.ChangeRate(1_000, to, R3Latency(to, 0.0));
        engine.Run(1_000, 2_000);

        var maxStep = FrameMs * Math.Max(from, to) + BlockMs * Math.Max(from, to) + 0.01;
        var (back, forward) = engine.WorstSteps(600, 2_000);
        Assert.True(back <= 1e-6, $"{from} -> {to}: the playhead moved back by {back:F2} ms.");
        Assert.True(forward <= maxStep, $"{from} -> {to}: the playhead jumped {forward:F2} ms in one frame (allowed {maxStep:F2}).");
        // Settled again once the change has played out of the device buffer.
        var settled = engine.WorstErrorMs(1_200, 2_000);
        Assert.True(settled <= BlockMs * Math.Max(from, to) + 0.01,
            $"{from} -> {to}: {settled:F2} ms of song off the heard sound after the change.");
    }

    [Theory]
    [InlineData(4096, 48_000, 0.5, 42.6667)]
    [InlineData(4096, 48_000, 1.5, 128.0)]
    [InlineData(0, 48_000, 0.5, 0.0)]
    [InlineData(4096, 0, 0.5, 0.0)]     // no device rate known: nothing to convert with
    [InlineData(-5, 48_000, 1.0, 0.0)]
    public void TheStretcherLatency_IsSongTimeAtThePlayRate(int samples, int sampleRate, double speed, double expected) =>
        Assert.Equal(expected, PlayheadReadback.StretcherLatencySongMs(samples, sampleRate, speed), 3);

    /// <summary>The rate a block was made at: the old rate before the change, the new one
    /// from it, and the current rate when nothing changed.</summary>
    [Fact]
    public void SpeedAt_IsTheRateOnTheSpeedLineAtThatTime()
    {
        var playhead = new PlayheadInterpolator(TicksPerSecond);
        Assert.Equal(1.5, playhead.SpeedAt(5_000, 1.5));
        playhead.ChangeSpeed(1.5, 0);
        playhead.ChangeSpeed(0.1, 1_000_000);
        Assert.Equal(1.5, playhead.SpeedAt(999_999, 0.1));
        Assert.Equal(0.1, playhead.SpeedAt(1_000_000, 0.1));
        Assert.Equal(0.1, playhead.SpeedAt(2_000_000, 0.1));
    }

    [Fact]
    public void TheEmittedPosition_NeverGoesBelowZero()
    {
        var src = new FakeSource { AudibleMs = 10, LatencySamples = 48_000 };
        Assert.Equal(0.0, PlayheadReadback.EmittedMs(src, SampleRate, 1.0));
    }

    /// <summary>
    ///     The engine in blocks: the heard song advances at the play rate; the engine's
    ///     audible position (read at each block boundary) is the song leaving the
    ///     stretcher one output latency from now, plus the stretcher's delay at the rate
    ///     it runs at. A rate change reaches the stretcher at the next block and the
    ///     speaker one output latency later.
    /// </summary>
    private sealed class FakeEngine
    {
        private readonly FakeSource _source = new();
        private readonly PlayheadInterpolator _playhead = new(TicksPerSecond);
        private readonly PlayheadFloor _floor = new();
        private readonly List<(double Wall, double Drawn, double Heard)> _frames = [];
        private readonly List<(double Wall, double Rate)> _rates = [];
        private readonly double _startSongMs;
        private int _latencySamples;
        private double _speed;

        public FakeEngine(double startSongMs, double rate, int latencySamples)
        {
            _startSongMs = startSongMs;
            _speed = rate;
            _latencySamples = latencySamples;
            _rates.Add((0.0, rate));
            _playhead.ChangeSpeed(rate, 0);
            _floor.Reset(startSongMs, _playhead.Epoch);
        }

        public int LatencySamples => _latencySamples;

        // The song leaving the stretcher at wall time t: the integral of the rates.
        private double EmittedAt(double wallMs)
        {
            var song = _startSongMs;
            for (var i = 0; i < _rates.Count; i++)
            {
                var from = _rates[i].Wall;
                var to = i + 1 < _rates.Count ? _rates[i + 1].Wall : double.MaxValue;
                if (wallMs <= from) break;
                song += (Math.Min(wallMs, to) - from) * _rates[i].Rate;
            }

            return song;
        }

        private double HeardAt(double wallMs) => EmittedAt(Math.Max(0, wallMs - OutputLatencyMs));

        private double BoundaryAt(double wallMs) => Math.Floor(wallMs / BlockMs) * BlockMs;

        private static long Ticks(double wallMs) => (long)Math.Round(wallMs * 1000);

        public void ChangeRate(double wallMs, double rate, int latencySamples)
        {
            // The managed setter: the playhead's speed line moves now; the engine
            // applies the new ratio at the next block boundary.
            _speed = rate;
            _playhead.ChangeSpeed(rate, Ticks(wallMs));
            var applied = BoundaryAt(wallMs) + BlockMs;
            _rates.Add((applied, rate));
            _pendingLatency = (applied, latencySamples);
        }

        private (double At, int Samples)? _pendingLatency;

        private void SyncSource(double boundary)
        {
            if (_pendingLatency is { } p && boundary >= p.At)
            {
                _latencySamples = p.Samples;
                _pendingLatency = null;
            }

            var rate = _rates.Last(r => r.Wall <= boundary).Rate;
            _source.LatencySamples = _latencySamples;
            _source.AudibleMs = EmittedAt(boundary) + _latencySamples * 1000.0 / SampleRate * rate;
        }

        public void Run(double fromWallMs, double untilWallMs)
        {
            var nextTick = fromWallMs;
            for (var t = fromWallMs; t < untilWallMs; t += FrameMs)
            {
                for (; nextTick <= t; nextTick += TickMs) Tick(nextTick);
                SyncSource(BoundaryAt(t));
                var drawn = PlayheadReadback.Read(_source, _playhead, _floor, _speed, 600_000,
                    ms => PlayheadReadback.CompensateLatency(ms, OutputLatencyMs, _speed), Ticks(t), OutputLatencyMs);
                _frames.Add((t, drawn, HeardAt(t)));
            }
        }

        // The position tick, as TransportClock.PositionTick runs it.
        private void Tick(double wallMs)
        {
            var boundary = BoundaryAt(wallMs);
            SyncSource(boundary);
            var epoch = _playhead.Epoch;
            // The block's delay was counted at the rate that block ran at: the speed line's
            // rate at its host time (PlayheadReadback.TryReadRenderAnchor does the same).
            var emitted = PlayheadReadback.EmittedMs(_source, SampleRate, _playhead.SpeedAt(Ticks(boundary), _speed));
            if (!_playhead.TryTick(emitted, Ticks(boundary), Ticks(wallMs), _speed, epoch, out _)) return;
            _playhead.TryReadAudible(Ticks(wallMs), _speed, OutputLatencyMs, out var heard, out _);
            PlayheadReadback.PublishTick(_floor, Math.Max(0, heard), epoch);
        }

        public double WorstErrorMs(double fromWallMs, double untilWallMs) =>
            _frames.Where(f => f.Wall >= fromWallMs && f.Wall < untilWallMs)
                .Max(f => Math.Abs(f.Drawn - f.Heard));

        public (double Back, double Forward) WorstSteps(double fromWallMs, double untilWallMs)
        {
            var frames = _frames.Where(f => f.Wall >= fromWallMs && f.Wall < untilWallMs).ToList();
            double back = 0, forward = 0;
            for (var i = 1; i < frames.Count; i++)
            {
                var step = frames[i].Drawn - frames[i - 1].Drawn;
                back = Math.Max(back, -step);
                forward = Math.Max(forward, step);
            }

            return (back, forward);
        }
    }

    private sealed class FakeSource : IJuceAudioSource
    {
        public double AudibleMs { get; set; }
        public int LatencySamples { get; set; }
        public TimeSpan AudiblePosition => TimeSpan.FromMilliseconds(AudibleMs);
        public int StretcherLatencySamples => LatencySamples;
        public TimeSpan Position => AudiblePosition;
        public TimeSpan Length => TimeSpan.FromMinutes(10);
        public float Volume { get; set; }
        public bool Mute { get; set; }
        public JuceLoopRegion? Loop { get; set; }
        public float TempoRatio { get; set; }
        public float PitchSemitones { get; set; }
        public float Pan { get; set; }
        public bool StemGrouped { get; set; }
        public bool IsDisposed => false;
        public void Play() { }
        public void Pause() { }
        public void Stop() { }
        public void Seek(TimeSpan position) { }
        public JucePreloadDigest GetPreloadDigest() => throw new NotSupportedException();
        public void Dispose() { }
    }
}
